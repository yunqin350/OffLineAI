package com.offlineai.mobile;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.EOFException;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.RandomAccessFile;
import java.io.Reader;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.URL;
import java.net.URLDecoder;
import java.nio.charset.Charset;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;

/**
 * 手机版本地服务：提供与桌面版一致的 Web UI、模型目录 / 下载 / 导入、云端服务商代理，
 * 并把推理相关请求反向代理到内置 llama-server。
 */
public final class HubServer {
    public static final String APP_VERSION = "1.1.2";
    private static final Charset UTF8 = Charset.forName("UTF-8");

    public interface Host {
        File modelsDir();
        File dataDir();
        InputStream openAsset(String path) throws IOException;
        Map<String, Object> collectSystemInfo();
        int llamaPort();
        void onExitRequested();
        void log(String msg);
    }

    public static final class HubException extends Exception {
        public final int status;
        public HubException(int status, String msg) { super(msg); this.status = status; }
    }

    private static final class DownloadJob {
        String file;
        String url;
        volatile boolean running;
        volatile boolean done;
        volatile boolean cancel;
        volatile long received;
        volatile long total;
        volatile long speed;
        long lastRec;
        long lastTime;
        String error = "";
    }

    private final Host host;
    private final int port;
    private final ServerSocket serverSocket;
    private volatile boolean running = true;
    private final Object cloudLock = new Object();
    private final ConcurrentHashMap<String, DownloadJob> downloads = new ConcurrentHashMap<String, DownloadJob>();
    private volatile byte[] cachedIndex;

    public HubServer(Host host) throws IOException {
        this.host = host;
        ServerSocket ss = null;
        int boundPort = 0;
        for (int cand = 18080; cand < 18160; cand++) {
            try {
                ServerSocket s = new ServerSocket();
                s.setReuseAddress(true);
                s.bind(new InetSocketAddress("127.0.0.1", cand), 64);
                ss = s;
                boundPort = cand;
                break;
            } catch (IOException ignored) { }
        }
        if (ss == null) throw new IOException("无法绑定本地服务端口");
        this.serverSocket = ss;
        this.port = boundPort;
    }

    public int getPort() { return port; }

    public void start() {
        Thread t = new Thread(new Runnable() {
            @Override public void run() { acceptLoop(); }
        }, "hub-accept");
        t.setDaemon(true);
        t.start();
    }

    public void stop() {
        running = false;
        try { serverSocket.close(); } catch (IOException ignored) { }
    }

    private void acceptLoop() {
        while (running) {
            try {
                final Socket sock = serverSocket.accept();
                Thread t = new Thread(new Runnable() {
                    @Override public void run() { handleSocket(sock); }
                }, "hub-request");
                t.setDaemon(true);
                t.start();
            } catch (IOException e) {
                if (!running) break;
            } catch (Throwable t) {
                host.log("hub accept error: " + t);
            }
        }
    }

    private void handleSocket(Socket sock) {
        try {
            sock.setSoTimeout(45000);
            BufferedInputStream in = new BufferedInputStream(sock.getInputStream(), 65536);
            OutputStream out = sock.getOutputStream();
            String reqLine = readLine(in);
            if (reqLine == null || reqLine.length() == 0) return;
            String[] parts = reqLine.split(" ");
            if (parts.length < 2) return;
            String method = parts[0].toUpperCase(Locale.US);
            String target = parts[1];
            String path = target;
            String query = "";
            int qi = target.indexOf('?');
            if (qi >= 0) { path = target.substring(0, qi); query = target.substring(qi + 1); }
            HashMap<String, String> headers = new HashMap<String, String>();
            String line;
            while ((line = readLine(in)) != null && line.length() > 0) {
                int ci = line.indexOf(':');
                if (ci > 0) headers.put(line.substring(0, ci).trim().toLowerCase(Locale.US), line.substring(ci + 1).trim());
            }
            long contentLength = -1;
            String cl = headers.get("content-length");
            if (cl != null) {
                try { contentLength = Long.parseLong(cl.trim()); } catch (Exception ignored) { }
            }
            String te = headers.get("transfer-encoding");
            boolean chunked = te != null && te.toLowerCase(Locale.US).contains("chunked");
            try {
                dispatch(sock, method, path, query, headers, in, out, contentLength, chunked);
            } catch (HubException he) {
                sendJson(out, he.status, Json.map("ok", false, "error", he.getMessage()));
            } catch (Exception e) {
                host.log("hub error " + path + ": " + e);
                try { sendJson(out, 500, Json.map("ok", false, "error", "服务出错：" + cleanError(e.getMessage()))); } catch (Exception ignored) { }
            }
        } catch (Exception ignored) {
        } finally {
            try { sock.close(); } catch (Exception ignored) { }
        }
    }

    private void dispatch(Socket sock, String method, String path, String query, Map<String, String> headers,
                          InputStream in, OutputStream out, long contentLength, boolean chunked) throws Exception {
        if (method.equals("OPTIONS")) {
            sendBytes(out, 204, "text/plain; charset=utf-8", new byte[0]);
            return;
        }
        if (path.equals("/") || path.equals("/index.html") || path.equals("/webui/") || path.equals("/webui/index.html")) {
            byte[] data = cachedIndex;
            if (data == null) {
                InputStream is = host.openAsset("webui/index.html");
                if (is == null) throw new HubException(404, "找不到界面文件");
                try { data = readAll(is); } finally { try { is.close(); } catch (Exception ignored) { } }
                cachedIndex = data;
            }
            sendBytes(out, 200, "text/html; charset=utf-8", data);
            return;
        }
        if (path.equals("/webui/hub-config.js") || path.equals("/hub-config.js")) {
            String js = "window.__OFFLINE_AI_HUB__ = \"http://127.0.0.1:" + port + "\";\n";
            sendBytes(out, 200, "application/javascript; charset=utf-8", js.getBytes(UTF8));
            return;
        }
        if (path.equals("/favicon.ico")) {
            sendBytes(out, 204, "image/x-icon", new byte[0]);
            return;
        }
        if (path.equals("/api/health")) {
            sendJson(out, 200, Json.map("ok", true, "app", "OffLineAI", "version", APP_VERSION,
                    "edition", "android", "editionName", "手机版", "hubPort", port));
            return;
        }
        if (path.equals("/api/system")) {
            Map<String, Object> info = host.collectSystemInfo();
            if (info == null) info = new LinkedHashMap<String, Object>();
            info.put("ok", true);
            info.put("hubPort", port);
            sendJson(out, 200, info);
            return;
        }
        if (path.equals("/api/models")) {
            sendJson(out, 200, buildModelsInfo());
            return;
        }
        if (path.equals("/api/download") && method.equals("POST")) {
            handleDownloadStart(in, out, contentLength, chunked);
            return;
        }
        if (path.equals("/api/download/cancel") && method.equals("POST")) {
            Map<String, Object> body = readJsonBody(in, contentLength);
            String file = safeFileName(Json.str(body, "file"));
            DownloadJob job = downloads.get(file);
            if (job != null) job.cancel = true;
            sendJson(out, 200, Json.map("ok", true));
            return;
        }
        if (path.equals("/api/import") && method.equals("POST")) {
            handleImport(in, out, query, headers, contentLength, chunked);
            return;
        }
        if (path.equals("/api/cloud")) {
            if (method.equals("POST")) {
                handleCloudSave(in, out, contentLength);
            } else {
                synchronized (cloudLock) {
                    sendJson(out, 200, Json.map("ok", true, "providers", sanitizeProviders(loadCloudUnlocked())));
                }
            }
            return;
        }
        if (path.equals("/api/cloud/chat") && method.equals("POST")) {
            handleCloudChat(in, out, contentLength);
            return;
        }
        if (path.equals("/api/update/check")) {
            sendJson(out, 200, Json.map(
                    "ok", true, "currentVersion", APP_VERSION, "edition", "android", "editionName", "手机版",
                    "latestVersion", APP_VERSION, "hasUpdate", false, "assetName", "", "assetSize", 0L,
                    "downloadable", false, "releaseUrl", "https://github.com/yunqin350/OffLineAI/releases/latest",
                    "notes", ""));
            return;
        }
        if (path.equals("/api/update/status")) {
            sendJson(out, 200, Json.map("ok", true, "phase", "idle", "downloaded", 0L, "total", 0L,
                    "percent", 0, "version", "", "error", "", "message", "", "assetName", ""));
            return;
        }
        if (path.startsWith("/api/update/") || path.equals("/api/app/restart")) {
            throw new HubException(409, "手机版请通过安装新版本 APK 更新");
        }
        if (path.equals("/api/app/exit") && method.equals("POST")) {
            sendJson(out, 200, Json.map("ok", true));
            Thread t = new Thread(new Runnable() {
                @Override public void run() {
                    try { Thread.sleep(250); } catch (Exception ignored) { }
                    host.onExitRequested();
                }
            });
            t.setDaemon(true);
            t.start();
            return;
        }
        if (path.startsWith("/api/")) {
            throw new HubException(404, "接口不存在");
        }
        // 其余请求（/models*、/models/load、/v1/*、/health 等）代理到内置 llama-server
        proxyToLlama(method, path, query, headers, in, out, contentLength, chunked);
    }

    /* ---------------- 静态响应工具 ---------------- */

    private static String readLine(InputStream in) throws IOException {
        ByteArrayOutputStream buf = new ByteArrayOutputStream();
        int c;
        while ((c = in.read()) != -1) {
            if (c == '\n') break;
            if (c == '\r') continue;
            buf.write(c);
            if (buf.size() > 65536) break;
        }
        if (c == -1 && buf.size() == 0) return null;
        return new String(buf.toByteArray(), UTF8);
    }

    private static byte[] readAll(InputStream is) throws IOException {
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
        return bos.toByteArray();
    }

    private static String reason(int code) {
        switch (code) {
            case 200: return "OK";
            case 204: return "No Content";
            case 400: return "Bad Request";
            case 404: return "Not Found";
            case 409: return "Conflict";
            case 422: return "Unprocessable Entity";
            case 500: return "Internal Server Error";
            case 502: return "Bad Gateway";
            default: return "OK";
        }
    }

    private static void sendBytes(OutputStream out, int code, String contentType, byte[] data) throws IOException {
        StringBuilder sb = new StringBuilder();
        sb.append("HTTP/1.1 ").append(code).append(' ').append(reason(code)).append("\r\n");
        sb.append("Content-Type: ").append(contentType).append("\r\n");
        sb.append("Content-Length: ").append(data.length).append("\r\n");
        sb.append("Cache-Control: no-store, no-cache, must-revalidate\r\n");
        sb.append("Pragma: no-cache\r\n");
        sb.append("Connection: close\r\n\r\n");
        out.write(sb.toString().getBytes(UTF8));
        if (data.length > 0) out.write(data);
        out.flush();
    }

    private static void sendJson(OutputStream out, int code, Object obj) throws IOException {
        sendBytes(out, code, "application/json; charset=utf-8", Json.stringify(obj).getBytes(UTF8));
    }

    private static void sendStreamHeaders(OutputStream out, int code, String contentType) throws IOException {
        StringBuilder sb = new StringBuilder();
        sb.append("HTTP/1.1 ").append(code).append(' ').append(reason(code)).append("\r\n");
        sb.append("Content-Type: ").append(contentType).append("\r\n");
        sb.append("Cache-Control: no-cache\r\n");
        sb.append("Connection: close\r\n");
        sb.append("X-Accel-Buffering: no\r\n\r\n");
        out.write(sb.toString().getBytes(UTF8));
        out.flush();
    }

    private static String cleanError(String msg) {
        if (msg == null) return "未知错误";
        String s = msg.replace('\r', ' ').replace('\n', ' ').trim();
        if (s.length() > 400) s = s.substring(0, 400) + "…";
        return s;
    }

    /* ---------------- 请求体读取 ---------------- */

    private static byte[] readBody(InputStream in, long contentLength, boolean chunked) throws IOException {
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        if (contentLength >= 0) {
            long remain = contentLength;
            byte[] buf = new byte[8192];
            while (remain > 0) {
                int n = in.read(buf, 0, (int) Math.min(buf.length, remain));
                if (n <= 0) break;
                bos.write(buf, 0, n);
                remain -= n;
                if (bos.size() > 8 * 1024 * 1024) break;
            }
        } else if (chunked) {
            while (true) {
                String line = readLine(in);
                if (line == null) break;
                int semi = line.indexOf(';');
                if (semi >= 0) line = line.substring(0, semi);
                line = line.trim();
                if (line.length() == 0) continue;
                int size;
                try { size = Integer.parseInt(line, 16); } catch (Exception e) { break; }
                if (size <= 0) { readLine(in); break; }
                byte[] buf = new byte[size];
                int off = 0;
                while (off < size) {
                    int n = in.read(buf, off, size - off);
                    if (n <= 0) break;
                    off += n;
                }
                bos.write(buf, 0, off);
                readLine(in);
                if (bos.size() > 8 * 1024 * 1024) break;
            }
        }
        return bos.toByteArray();
    }

    private static Map<String, Object> readJsonBody(InputStream in, long contentLength) throws IOException, HubException {
        byte[] raw = readBody(in, contentLength, false);
        if (raw.length == 0) return new LinkedHashMap<String, Object>();
        Map<String, Object> m = Json.parseObject(new String(raw, UTF8));
        if (m == null) throw new HubException(400, "请求格式不正确");
        return m;
    }

    private static Map<String, String> parseQuery(String q) {
        Map<String, String> out = new LinkedHashMap<String, String>();
        if (q == null || q.length() == 0) return out;
        String[] pairs = q.split("&");
        for (String pair : pairs) {
            if (pair.length() == 0) continue;
            int eq = pair.indexOf('=');
            String k = eq >= 0 ? pair.substring(0, eq) : pair;
            String v = eq >= 0 ? pair.substring(eq + 1) : "";
            try {
                k = URLDecoder.decode(k, "UTF-8");
                v = URLDecoder.decode(v, "UTF-8");
            } catch (Exception ignored) { }
            out.put(k, v);
        }
        return out;
    }

    /* ---------------- 模型目录 ---------------- */

    private File catalogFile() { return new File(host.modelsDir(), "catalog.json"); }

    @SuppressWarnings("unchecked")
    private List<Map<String, Object>> loadCatalog() {
        List<Map<String, Object>> list = new ArrayList<Map<String, Object>>();
        File f = catalogFile();
        if (!f.exists()) return list;
        try {
            byte[] raw = readAll(new FileInputStream(f));
            Map<String, Object> root = Json.parseObject(new String(raw, UTF8));
            if (root == null) return list;
            Object arrObj = root.get("models");
            if (!(arrObj instanceof List)) return list;
            for (Object o : (List<Object>) arrObj) {
                if (o instanceof Map) list.add((Map<String, Object>) o);
            }
        } catch (Exception ignored) { }
        return list;
    }

    private static String safeFileName(String raw) {
        if (raw == null) return "";
        String s = raw.replace('\\', '/');
        int slash = s.lastIndexOf('/');
        if (slash >= 0) s = s.substring(slash + 1);
        s = s.trim();
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (c < 32 || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || c == '/') sb.append('_');
            else sb.append(c);
        }
        return sb.toString().trim();
    }

    private static String guessQuant(String name) {
        String s = name.toUpperCase(Locale.US);
        String[] keys = { "Q8_K", "Q6_K", "Q5_K_M", "Q5_K_S", "Q5_0", "Q4_K_M", "Q4_K_S", "Q4_0", "Q3_K_M", "Q3_K_S", "Q2_K", "IQ4_XS", "IQ3_XXS", "F16", "BF16", "F32" };
        for (String k : keys) if (s.contains(k)) return k;
        return "GGUF";
    }

    private Map<String, Object> downloadSnapshot(DownloadJob job) {
        double percent = 0;
        if (job.total > 0) percent = Math.round(job.received * 1000.0 / job.total) / 10.0;
        if (percent > 100) percent = 100;
        double speedMB = Math.round(job.speed / 10485.76) / 100.0;
        return Json.map("running", job.running, "done", job.done, "received", job.received,
                "total", job.total, "percent", percent, "speedMB", speedMB, "error", job.error == null ? "" : job.error);
    }

    private Map<String, Object> buildModelsInfo() {
        List<Object> result = new ArrayList<Object>();
        List<String> known = new ArrayList<String>();
        File modelsDir = host.modelsDir();
        List<Map<String, Object>> catalog = loadCatalog();
        for (Map<String, Object> raw : catalog) {
            Map<String, Object> e = new LinkedHashMap<String, Object>(raw);
            String file = safeFileName(Json.str(e, "file"));
            if (file.length() == 0) continue;
            known.add(file.toLowerCase(Locale.US));
            String id = file;
            int dot = id.lastIndexOf('.');
            if (dot > 0) id = id.substring(0, dot);
            File full = new File(modelsDir, file);
            boolean downloaded = full.exists();
            long size = Json.lng(e, "sizeBytes", 0);
            if (downloaded) size = full.length();
            e.put("id", id);
            e.put("file", file);
            e.put("downloaded", downloaded);
            e.put("sizeBytes", size);
            e.put("local", false);
            DownloadJob job = downloads.get(file);
            if (job != null) e.put("download", downloadSnapshot(job));
            result.add(e);
        }
        if (modelsDir.exists()) {
            File[] files = modelsDir.listFiles();
            List<File> locals = new ArrayList<File>();
            if (files != null) {
                for (File f : files) {
                    if (!f.isFile()) continue;
                    String fn = f.getName();
                    if (!fn.toLowerCase(Locale.US).endsWith(".gguf")) continue;
                    if (!known.contains(fn.toLowerCase(Locale.US))) locals.add(f);
                }
            }
            java.util.Collections.sort(locals, new java.util.Comparator<File>() {
                @Override public int compare(File a, File b) { return a.getName().compareToIgnoreCase(b.getName()); }
            });
            for (File f : locals) {
                String fn = f.getName();
                String id = fn;
                int dot = id.lastIndexOf('.');
                if (dot > 0) id = id.substring(0, dot);
                long size = f.length();
                double sizeGb = size / 1073741824.0;
                int minRam = (int) Math.ceil(sizeGb * 1.5 + 0.5);
                if (minRam < 2) minRam = 2;
                Map<String, Object> e = Json.map(
                        "id", id, "file", fn, "name", id, "tag", "本地", "tier", "local",
                        "desc", "本地导入的 GGUF 模型。", "params", "—", "quant", guessQuant(fn),
                        "sizeBytes", size, "minRamGB", minRam, "recRamGB", minRam + 2, "ctx", 4096,
                        "license", "—", "source", "本地导入", "url", "", "downloaded", true, "local", true);
                DownloadJob job = downloads.get(fn);
                if (job != null) e.put("download", downloadSnapshot(job));
                result.add(e);
            }
        }
        return Json.map("ok", true, "models", result, "hubPort", port);
    }

    /* ---------------- 模型下载 ---------------- */

    private void handleDownloadStart(InputStream in, OutputStream out, long contentLength, boolean chunked) throws Exception {
        byte[] raw = readBody(in, contentLength, chunked);
        Map<String, Object> body = raw.length > 0 ? Json.parseObject(new String(raw, UTF8)) : null;
        if (body == null) throw new HubException(400, "请求格式不正确");
        String file = safeFileName(Json.str(body, "file"));
        if (file.length() == 0) throw new HubException(400, "缺少模型文件名");
        Map<String, Object> entry = null;
        for (Map<String, Object> e : loadCatalog()) {
            if (safeFileName(Json.str(e, "file")).equalsIgnoreCase(file)) { entry = e; break; }
        }
        if (entry == null) throw new HubException(404, "目录中没有这个模型");
        String url = Json.str(entry, "url").trim();
        if (url.length() == 0) throw new HubException(400, "这个模型没有下载地址");
        File modelsDir = host.modelsDir();
        if (!modelsDir.exists()) modelsDir.mkdirs();
        File full = new File(modelsDir, file);
        if (full.exists()) { sendJson(out, 200, Json.map("ok", true, "already", true)); return; }
        DownloadJob existing = downloads.get(file);
        if (existing != null && existing.running) { sendJson(out, 200, Json.map("ok", true)); return; }
        final DownloadJob job = new DownloadJob();
        job.file = file;
        job.url = url;
        job.total = Json.lng(entry, "sizeBytes", 0);
        downloads.put(file, job);
        Thread t = new Thread(new Runnable() {
            @Override public void run() { runDownload(job); }
        }, "download-" + file);
        t.setDaemon(true);
        t.start();
        sendJson(out, 200, Json.map("ok", true));
    }

    private HttpURLConnection openDownload(String url, long startAt) throws IOException {
        HttpURLConnection conn = (HttpURLConnection) new URL(url).openConnection();
        conn.setRequestMethod("GET");
        conn.setInstanceFollowRedirects(true);
        conn.setConnectTimeout(20000);
        conn.setReadTimeout(60000);
        conn.setRequestProperty("User-Agent", "offline-ai/2.0");
        if (startAt > 0) conn.setRequestProperty("Range", "bytes=" + startAt + "-");
        return conn;
    }

    private void runDownload(DownloadJob job) {
        String part = new File(host.modelsDir(), job.file + ".download").getAbsolutePath();
        try {
            synchronized (job) { job.running = true; job.error = ""; job.done = false; }
            File partFile = new File(part);
            long existing = partFile.exists() ? partFile.length() : 0;
            if (job.total > 0 && existing > job.total) { partFile.delete(); existing = 0; }
            HttpURLConnection conn = openDownload(job.url, existing);
            int code = conn.getResponseCode();
            if (existing > 0 && code != 206) {
                try { conn.disconnect(); } catch (Exception ignored) { }
                existing = 0;
                conn = openDownload(job.url, 0);
                code = conn.getResponseCode();
            }
            if (code != 200 && code != 206) {
                try { conn.disconnect(); } catch (Exception ignored) { }
                throw new IOException("下载服务器返回 HTTP " + code);
            }
            long total = job.total;
            long respLen = conn.getContentLengthLong();
            if (total <= 0 && respLen > 0) total = existing + respLen;
            synchronized (job) {
                job.received = existing;
                job.total = total;
                job.speed = 0;
                job.lastRec = existing;
                job.lastTime = System.nanoTime();
            }
            InputStream net = conn.getInputStream();
            FileOutputStream fs = new FileOutputStream(partFile, existing > 0);
            try {
                byte[] buf = new byte[131072];
                int n;
                long rec = existing;
                while ((n = net.read(buf)) > 0) {
                    if (job.cancel) throw new IOException("已取消");
                    fs.write(buf, 0, n);
                    rec += n;
                    long now = System.nanoTime();
                    long elapsed = now - job.lastTime;
                    if (elapsed >= 350000000L) {
                        double secs = elapsed / 1000000000.0;
                        synchronized (job) {
                            job.speed = (long) ((rec - job.lastRec) / secs);
                            job.received = rec;
                            if (job.total > 0 && rec > job.total) job.total = rec;
                            job.lastRec = rec;
                            job.lastTime = now;
                        }
                    }
                }
                fs.flush();
                synchronized (job) { job.received = rec; }
            } finally {
                try { net.close(); } catch (Exception ignored) { }
                try { fs.close(); } catch (Exception ignored) { }
                try { conn.disconnect(); } catch (Exception ignored) { }
            }
            long actual = partFile.length();
            if (job.total > 0 && actual != job.total) {
                throw new IOException("文件不完整（" + actual + " / " + job.total + " 字节）");
            }
            File finalFile = new File(host.modelsDir(), job.file);
            if (finalFile.exists()) finalFile.delete();
            if (!partFile.renameTo(finalFile)) {
                copyFile(partFile, finalFile);
                partFile.delete();
            }
            synchronized (job) {
                job.received = actual;
                job.total = actual;
                job.speed = 0;
                job.done = true;
                job.running = false;
                job.error = "";
            }
            host.log("download done: " + job.file + " " + actual);
        } catch (Exception ex) {
            boolean cancelled = job.cancel;
            synchronized (job) {
                job.running = false;
                job.done = false;
                job.speed = 0;
                job.error = cancelled ? "已取消" : cleanError(ex.getMessage());
            }
            host.log("download fail: " + job.file + " " + ex);
        }
    }

    private static void copyFile(File src, File dst) throws IOException {
        FileInputStream in = new FileInputStream(src);
        FileOutputStream out = new FileOutputStream(dst);
        try {
            byte[] buf = new byte[131072];
            int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            out.flush();
        } finally {
            try { in.close(); } catch (Exception ignored) { }
            try { out.close(); } catch (Exception ignored) { }
        }
    }

    /* ---------------- 导入模型 ---------------- */

    private void handleImport(InputStream in, OutputStream out, String query, Map<String, String> headers,
                              long contentLength, boolean chunked) throws Exception {
        if (contentLength >= 0 && contentLength <= 4) throw new HubException(400, "模型文件为空");
        Map<String, String> q = parseQuery(query);
        String name = q.containsKey("name") ? q.get("name") : "";
        if (name == null || name.length() == 0) {
            String hv = headers.get("x-file-name");
            if (hv != null) {
                try { name = URLDecoder.decode(hv, "UTF-8"); } catch (Exception e) { name = hv; }
            }
        }
        name = safeFileName(name);
        if (name.length() == 0) name = "imported-model.gguf";
        if (!name.toLowerCase(Locale.US).endsWith(".gguf")) name += ".gguf";
        File modelsDir = host.modelsDir();
        if (!modelsDir.exists()) modelsDir.mkdirs();
        File target = new File(modelsDir, name);
        if (target.exists()) {
            String base = name.substring(0, name.length() - 5);
            for (int i = 2; i < 1000; i++) {
                File cand = new File(modelsDir, base + "_" + i + ".gguf");
                if (!cand.exists()) { target = cand; name = cand.getName(); break; }
            }
        }
        File tmp = new File(modelsDir, ".import-" + UUID.randomUUID().toString().replace("-", "") + ".part");
        long received = 0;
        int magicLen = 0;
        byte[] magic = new byte[4];
        try {
            FileOutputStream fs = new FileOutputStream(tmp);
            try {
                byte[] buf = new byte[131072];
                if (contentLength >= 0) {
                    long remaining = contentLength;
                    while (remaining > 0) {
                        int want = (int) Math.min(buf.length, remaining);
                        int n = in.read(buf, 0, want);
                        if (n <= 0) break;
                        if (magicLen < 4) {
                            int cp = Math.min(4 - magicLen, n);
                            System.arraycopy(buf, 0, magic, magicLen, cp);
                            magicLen += cp;
                        }
                        fs.write(buf, 0, n);
                        remaining -= n;
                        received += n;
                    }
                } else if (chunked) {
                    while (true) {
                        String line = readLine(in);
                        if (line == null) break;
                        int semi = line.indexOf(';');
                        if (semi >= 0) line = line.substring(0, semi);
                        line = line.trim();
                        if (line.length() == 0) continue;
                        int size;
                        try { size = Integer.parseInt(line, 16); } catch (Exception e) { break; }
                        if (size <= 0) { readLine(in); break; }
                        int remain = size;
                        while (remain > 0) {
                            int n = in.read(buf, 0, Math.min(buf.length, remain));
                            if (n <= 0) break;
                            if (magicLen < 4) {
                                int cp = Math.min(4 - magicLen, n);
                                System.arraycopy(buf, 0, magic, magicLen, cp);
                                magicLen += cp;
                            }
                            fs.write(buf, 0, n);
                            remain -= n;
                            received += n;
                        }
                        readLine(in);
                    }
                } else {
                    throw new HubException(400, "上传未完成，请重试");
                }
                fs.flush();
            } finally {
                try { fs.close(); } catch (Exception ignored) { }
            }
            if (contentLength >= 0 && received != contentLength) throw new HubException(400, "上传未完成，请重试");
            if (magicLen < 4 || magic[0] != 0x47 || magic[1] != 0x47 || magic[2] != 0x55 || magic[3] != 0x46) {
                throw new HubException(400, "不是有效的 GGUF 模型文件");
            }
            validateGgufFile(tmp);
            if (target.exists()) target.delete();
            if (!tmp.renameTo(target)) {
                copyFile(tmp, target);
                tmp.delete();
            }
            String id = name;
            if (id.toLowerCase(Locale.US).endsWith(".gguf")) id = id.substring(0, id.length() - 5);
            sendJson(out, 200, Json.map("ok", true, "file", name, "id", id));
        } catch (Exception e) {
            try { if (tmp.exists()) tmp.delete(); } catch (Exception ignored) { }
            throw e;
        }
    }

    /* ---------------- GGUF 文件头校验 ---------------- */

    private static final long MIN_GGUF_BYTES = 1024L * 1024L;
    private static final long MAX_GGUF_TENSORS = 500000L;
    private static final long MAX_GGUF_META = 200000L;
    private static final long MAX_GGUF_KEY_BYTES = 1024L * 1024L;

    private static void validateGgufFile(File file) throws HubException {
        long size = file.length();
        if (size < MIN_GGUF_BYTES) {
            throw new HubException(400, "不是有效的 GGUF 模型文件：文件过小，可能未下载完整");
        }
        RandomAccessFile raf = null;
        try {
            raf = new RandomAccessFile(file, "r");
            byte[] magic = new byte[4];
            raf.readFully(magic);
            if (magic[0] != 0x47 || magic[1] != 0x47 || magic[2] != 0x55 || magic[3] != 0x46) {
                throw new HubException(400, "不是有效的 GGUF 模型文件：缺少 GGUF 文件头");
            }
            long version = readU32(raf);
            if (version != 2 && version != 3) {
                throw new HubException(400, "不是有效的 GGUF 模型文件：GGUF 版本不受支持");
            }
            long tensorCount = readU64(raf);
            long metaCount = readU64(raf);
            if (tensorCount <= 0) throw new HubException(400, "不是有效的 GGUF 模型文件：不包含模型张量");
            if (tensorCount > MAX_GGUF_TENSORS || metaCount < 0 || metaCount > MAX_GGUF_META) {
                throw new HubException(400, "不是有效的 GGUF 模型文件：文件头数据异常");
            }
            long alignment = 0;
            for (long i = 0; i < metaCount; i++) {
                long keyLen = readU64(raf);
                if (keyLen <= 0 || keyLen > MAX_GGUF_KEY_BYTES) throw new HubException(400, "不是有效的 GGUF 模型文件：元数据损坏");
                String key = readGgufString(raf, keyLen);
                long type = readU32(raf);
                if ((type == 4 || type == 10) && "general.alignment".equals(key)) {
                    alignment = (type == 4) ? readU32(raf) : readU64(raf);
                } else {
                    skipGgufValue(raf, type, 0, size);
                }
            }
            long maxTensorOffset = 0;
            for (long i = 0; i < tensorCount; i++) {
                long nameLen = readU64(raf);
                if (nameLen <= 0 || nameLen > MAX_GGUF_KEY_BYTES) throw new HubException(400, "不是有效的 GGUF 模型文件：张量信息损坏");
                skipGgufBytes(raf, nameLen, size);
                long nDims = readU32(raf);
                if (nDims <= 0 || nDims > 8) throw new HubException(400, "不是有效的 GGUF 模型文件：张量维度异常");
                for (long d = 0; d < nDims; d++) readU64(raf);
                readU32(raf); // ggml 数据类型
                long offset = readU64(raf);
                if (offset > maxTensorOffset) maxTensorOffset = offset;
            }
            long headerEnd = raf.getFilePointer();
            if (headerEnd <= 0 || headerEnd >= size) throw new HubException(400, "不是有效的 GGUF 模型文件：文件头不完整");
            if (alignment < 1 || alignment > 65536 || (alignment & (alignment - 1)) != 0) alignment = 32;
            long dataStart = ((headerEnd + alignment - 1) / alignment) * alignment;
            if (dataStart >= size) throw new HubException(400, "不是有效的 GGUF 模型文件：缺少模型数据");
            if (maxTensorOffset >= size - dataStart) throw new HubException(400, "不是有效的 GGUF 模型文件：模型数据不完整");
        } catch (HubException he) {
            throw he;
        } catch (EOFException eof) {
            throw new HubException(400, "不是有效的 GGUF 模型文件：文件头不完整");
        } catch (Exception e) {
            throw new HubException(400, "不是有效的 GGUF 模型文件");
        } finally {
            if (raf != null) try { raf.close(); } catch (Exception ignored) { }
        }
    }

    private static int readGgufByte(RandomAccessFile raf) throws IOException {
        int b = raf.read();
        if (b < 0) throw new EOFException();
        return b;
    }

    private static long readU32(RandomAccessFile raf) throws IOException {
        return (long) readGgufByte(raf)
                | ((long) readGgufByte(raf) << 8)
                | ((long) readGgufByte(raf) << 16)
                | ((long) readGgufByte(raf) << 24);
    }

    private static long readU64(RandomAccessFile raf) throws IOException {
        long lo = readU32(raf);
        long hi = readU32(raf);
        if (hi > 0x7fffffffL) throw new IOException("uint64 too large");
        return (hi << 32) | lo;
    }

    private static String readGgufString(RandomAccessFile raf, long len) throws IOException {
        if (len < 0 || len > MAX_GGUF_KEY_BYTES) throw new IOException("key too long");
        byte[] b = new byte[(int) len];
        raf.readFully(b);
        return new String(b, UTF8);
    }

    private static void skipGgufBytes(RandomAccessFile raf, long count, long fileSize) throws IOException {
        long pos = raf.getFilePointer();
        if (count < 0 || count > fileSize - pos) throw new EOFException();
        raf.seek(pos + count);
    }

    private static void skipGgufValue(RandomAccessFile raf, long type, int depth, long fileSize) throws IOException {
        if (depth > 8) throw new IOException("array nesting too deep");
        if (type == 0 || type == 1 || type == 7) { skipGgufBytes(raf, 1, fileSize); return; }
        if (type == 2 || type == 3) { skipGgufBytes(raf, 2, fileSize); return; }
        if (type == 4 || type == 5 || type == 6) { skipGgufBytes(raf, 4, fileSize); return; }
        if (type == 10 || type == 11 || type == 12) { skipGgufBytes(raf, 8, fileSize); return; }
        if (type == 8) {
            long len = readU64(raf);
            skipGgufBytes(raf, len, fileSize);
            return;
        }
        if (type == 9) {
            long elemType = readU32(raf);
            long count = readU64(raf);
            if (count < 0 || count > fileSize) throw new IOException("array too large");
            long elemSize = 0;
            if (elemType == 0 || elemType == 1 || elemType == 7) elemSize = 1;
            else if (elemType == 2 || elemType == 3) elemSize = 2;
            else if (elemType == 4 || elemType == 5 || elemType == 6) elemSize = 4;
            else if (elemType == 10 || elemType == 11 || elemType == 12) elemSize = 8;
            if (elemSize > 0) {
                long pos = raf.getFilePointer();
                if (count > (fileSize - pos) / elemSize) throw new EOFException();
                skipGgufBytes(raf, count * elemSize, fileSize);
                return;
            }
            if (elemType != 8 && elemType != 9) throw new IOException("bad array type");
            long pos = raf.getFilePointer();
            if (count > (fileSize - pos) / 8 + 1) throw new EOFException();
            for (long i = 0; i < count; i++) skipGgufValue(raf, elemType, depth + 1, fileSize);
            return;
        }
        throw new IOException("bad value type");
    }

    /* ---------------- 在线服务商 ---------------- */

    private File cloudFile() { return new File(host.dataDir(), "cloud.json"); }

    @SuppressWarnings("unchecked")
    private List<Map<String, Object>> loadCloudUnlocked() {
        List<Map<String, Object>> list = new ArrayList<Map<String, Object>>();
        File f = cloudFile();
        if (!f.exists()) return list;
        try {
            Map<String, Object> root = Json.parseObject(new String(readAll(new FileInputStream(f)), UTF8));
            if (root == null) return list;
            Object arr = root.get("providers");
            if (!(arr instanceof List)) return list;
            for (Object o : (List<Object>) arr) {
                if (o instanceof Map) list.add((Map<String, Object>) o);
            }
        } catch (Exception ignored) { }
        return list;
    }

    private void saveCloudUnlocked(List<Map<String, Object>> list) throws IOException {
        File dir = host.dataDir();
        if (!dir.exists()) dir.mkdirs();
        Map<String, Object> root = Json.map("providers", list);
        String text = Json.stringify(root);
        File f = cloudFile();
        File tmp = new File(dir, "cloud.json.tmp");
        FileOutputStream fs = new FileOutputStream(tmp);
        try { fs.write(text.getBytes(UTF8)); fs.flush(); } finally { fs.close(); }
        if (f.exists()) f.delete();
        if (!tmp.renameTo(f)) { copyFile(tmp, f); tmp.delete(); }
    }

    private List<Object> sanitizeProviders(List<Map<String, Object>> list) {
        List<Object> out = new ArrayList<Object>();
        for (Map<String, Object> p : list) {
            String key = Json.str(p, "apiKey");
            String masked = "";
            if (key.length() > 0) {
                if (key.length() <= 4) masked = "••••";
                else masked = "••••" + key.substring(key.length() - 4);
            }
            out.add(Json.map(
                    "id", Json.str(p, "id"),
                    "name", Json.str(p, "name"),
                    "baseUrl", Json.str(p, "baseUrl"),
                    "model", Json.str(p, "model"),
                    "ctx", Json.lng(p, "ctx", 0),
                    "hasKey", key.length() > 0,
                    "keyMasked", masked));
        }
        return out;
    }

    private void handleCloudSave(InputStream in, OutputStream out, long contentLength) throws Exception {
        Map<String, Object> body = readJsonBody(in, contentLength);
        String action = Json.str(body, "action");
        synchronized (cloudLock) {
            List<Map<String, Object>> list = loadCloudUnlocked();
            if (action.equals("delete")) {
                String id = Json.str(body, "id");
                List<Map<String, Object>> next = new ArrayList<Map<String, Object>>();
                for (Map<String, Object> p : list) {
                    if (!Json.str(p, "id").equals(id)) next.add(p);
                }
                list = next;
                saveCloudUnlocked(list);
            } else if (action.equals("add")) {
                String name = Json.str(body, "name").trim();
                String baseUrl = Json.str(body, "baseUrl").trim();
                String apiKey = Json.str(body, "apiKey").trim();
                String model = Json.str(body, "model").trim();
                int ctx = (int) Json.lng(body, "ctx", 0);
                if (baseUrl.length() == 0) throw new HubException(400, "请填写 API 地址");
                if (!baseUrl.toLowerCase(Locale.US).startsWith("http://") && !baseUrl.toLowerCase(Locale.US).startsWith("https://"))
                    throw new HubException(400, "API 地址需以 http:// 或 https:// 开头");
                while (baseUrl.endsWith("/")) baseUrl = baseUrl.substring(0, baseUrl.length() - 1);
                if (model.length() == 0) throw new HubException(400, "请填写模型名称");
                if (name.length() == 0) {
                    try { name = new URL(baseUrl).getHost(); } catch (Exception e) { name = "在线模型"; }
                }
                Map<String, Object> p = Json.map(
                        "id", UUID.randomUUID().toString().replace("-", "").substring(0, 12),
                        "name", name, "baseUrl", baseUrl, "apiKey", apiKey, "model", model,
                        "ctx", ctx < 0 ? 0 : ctx);
                list.add(p);
                saveCloudUnlocked(list);
            } else {
                throw new HubException(400, "未知操作");
            }
            sendJson(out, 200, Json.map("ok", true, "providers", sanitizeProviders(list)));
        }
    }

    private static String extractErrorMessage(String text) {
        if (text == null || text.length() == 0) return "";
        try {
            Map<String, Object> root = Json.parseObject(text);
            if (root != null) {
                Object eo = root.get("error");
                if (eo instanceof Map) {
                    Object m = ((Map<?, ?>) eo).get("message");
                    if (m != null) return String.valueOf(m);
                } else if (eo instanceof String) {
                    return (String) eo;
                }
                if (root.containsKey("message")) return Json.str(root, "message");
            }
        } catch (Exception ignored) { }
        return "";
    }

    private void handleCloudChat(InputStream in, OutputStream out, long contentLength) throws Exception {
        Map<String, Object> body = readJsonBody(in, contentLength);
        String id = Json.str(body, "id");
        Map<String, Object> provider = null;
        synchronized (cloudLock) {
            for (Map<String, Object> p : loadCloudUnlocked()) {
                if (Json.str(p, "id").equals(id)) { provider = p; break; }
            }
        }
        if (provider == null) throw new HubException(404, "未找到这个在线服务商，请重新添加");
        String baseUrl = Json.str(provider, "baseUrl").trim();
        while (baseUrl.endsWith("/")) baseUrl = baseUrl.substring(0, baseUrl.length() - 1);
        String apiKey = Json.str(provider, "apiKey");
        String model = Json.str(provider, "model");
        String url = baseUrl.toLowerCase(Locale.US).endsWith("/chat/completions") ? baseUrl : baseUrl + "/chat/completions";

        List<Object> msgs = new ArrayList<Object>();
        Object rawMsgs = body.get("messages");
        if (rawMsgs instanceof List) {
            for (Object o : (List<?>) rawMsgs) {
                if (!(o instanceof Map)) continue;
                @SuppressWarnings("unchecked") Map<String, Object> md = (Map<String, Object>) o;
                String role = Json.str(md, "role");
                if (role.length() == 0) continue;
                msgs.add(Json.map("role", role, "content", Json.str(md, "content")));
            }
        }
        if (msgs.isEmpty()) throw new HubException(400, "消息为空");
        double temperature = Json.dbl(body, "temperature", 0.7);
        double topP = Json.dbl(body, "top_p", 0.9);
        int maxTokens = (int) Json.lng(body, "max_tokens", 0);
        if (maxTokens <= 0) maxTokens = 1024;
        boolean withUsage = true;
        Object rawInclude = body.get("include_usage");
        if (rawInclude instanceof Boolean && !((Boolean) rawInclude)) withUsage = false;

        boolean headersSent = false;
        for (int attempt = 0; attempt < 2; attempt++) {
            Map<String, Object> payload = Json.map(
                    "model", model, "messages", msgs, "stream", true,
                    "temperature", temperature, "top_p", topP, "max_tokens", maxTokens);
            if (withUsage) payload.put("stream_options", Json.map("include_usage", true));
            byte[] reqBytes = Json.stringify(payload).getBytes(UTF8);
            HttpURLConnection conn = null;
            headersSent = false;
            try {
                conn = (HttpURLConnection) new URL(url).openConnection();
                conn.setRequestMethod("POST");
                conn.setConnectTimeout(15000);
                conn.setReadTimeout(300000);
                conn.setDoOutput(true);
                conn.setRequestProperty("Content-Type", "application/json");
                conn.setRequestProperty("Accept", "text/event-stream");
                conn.setRequestProperty("User-Agent", "offline-ai/2.0");
                if (apiKey.length() > 0) conn.setRequestProperty("Authorization", "Bearer " + apiKey);
                conn.setFixedLengthStreamingMode(reqBytes.length);
                OutputStream os = conn.getOutputStream();
                try { os.write(reqBytes); os.flush(); } finally { try { os.close(); } catch (Exception ignored) { } }
                int status = conn.getResponseCode();
                if (status < 200 || status >= 300) {
                    InputStream es = conn.getErrorStream();
                    String errText = es != null ? new String(readAll(es), UTF8) : "";
                    if (es != null) try { es.close(); } catch (Exception ignored) { }
                    String parsed = extractErrorMessage(errText);
                    String msg = parsed.length() > 0 ? parsed : ("HTTP " + status);
                    if (attempt == 0 && withUsage && (status == 400 || status == 422)) {
                        withUsage = false;
                        continue;
                    }
                    throw new HubException(status, cleanError(msg));
                }
                InputStream src = conn.getInputStream();
                sendStreamHeaders(out, 200, "text/event-stream; charset=utf-8");
                headersSent = true;
                byte[] buf = new byte[4096];
                int n;
                try {
                    while ((n = src.read(buf)) > 0) {
                        out.write(buf, 0, n);
                        out.flush();
                    }
                } finally {
                    try { src.close(); } catch (Exception ignored) { }
                }
                break;
            } catch (HubException he) {
                throw he;
            } catch (Exception ex) {
                if (!headersSent) {
                    if (attempt == 0 && withUsage) {
                        // 部分服务不支持 stream_options，重试一次
                        withUsage = false;
                        continue;
                    }
                    throw new HubException(502, cleanError(ex.getMessage()));
                }
                break;
            } finally {
                if (conn != null) try { conn.disconnect(); } catch (Exception ignored) { }
            }
        }
    }

    /* ---------------- 反向代理 llama-server ---------------- */

    private void proxyToLlama(String method, String path, String query, Map<String, String> headers,
                              InputStream in, OutputStream out, long contentLength, boolean chunked) throws IOException {
        String target = "http://127.0.0.1:" + host.llamaPort() + path + (query.length() > 0 ? "?" + query : "");
        HttpURLConnection conn = null;
        try {
            byte[] body = null;
            if (contentLength > 0) body = readBody(in, contentLength, chunked);
            else if (chunked) body = readBody(in, -1, true);
            conn = (HttpURLConnection) new URL(target).openConnection();
            conn.setRequestMethod(method);
            conn.setConnectTimeout(3000);
            conn.setReadTimeout(300000);
            conn.setInstanceFollowRedirects(false);
            String ct = headers.get("content-type");
            if (ct != null) conn.setRequestProperty("Content-Type", ct);
            String accept = headers.get("accept");
            if (accept != null) conn.setRequestProperty("Accept", accept);
            if (body != null) {
                conn.setDoOutput(true);
                conn.setFixedLengthStreamingMode(body.length);
                OutputStream os = conn.getOutputStream();
                try { os.write(body); os.flush(); } finally { try { os.close(); } catch (Exception ignored) { } }
            }
            int code = conn.getResponseCode();
            InputStream src = code >= 400 ? conn.getErrorStream() : conn.getInputStream();
            String respCt = conn.getContentType();
            if (respCt == null || respCt.length() == 0) respCt = "application/json; charset=utf-8";
            sendStreamHeaders(out, code, respCt);
            if (src != null) {
                byte[] buf = new byte[8192];
                int n;
                try {
                    while ((n = src.read(buf)) > 0) {
                        out.write(buf, 0, n);
                        out.flush();
                    }
                } finally {
                    try { src.close(); } catch (Exception ignored) { }
                }
            }
        } catch (IOException ex) {
            try {
                sendJson(out, 502, Json.map("error", Json.map("message", "本地推理服务未启动，请重新打开 OffLineAI。")));
            } catch (IOException ignored) { }
        } finally {
            if (conn != null) try { conn.disconnect(); } catch (Exception ignored) { }
        }
    }
}

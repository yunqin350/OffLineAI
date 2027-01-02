package com.offlineai.mobile;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.ActivityManager;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.Handler;
import android.os.Looper;
import android.os.StatFs;
import android.provider.MediaStore;
import android.text.TextUtils;
import android.util.Log;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.Charset;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * OffLineAI 手机版主界面：原生启动进度页 + 本地 Hub + 内置 llama-server + WebView 复用桌面版界面。
 */
public final class MainActivity extends Activity {
    private static final String TAG = "OffLineAI";
    private static final Charset UTF8 = Charset.forName("UTF-8");
    private static final int WHITE = 0xFFFFFFFF;
    private static final int INK = 0xFF111111;
    private static final int MUTED = 0xFF8A8A8A;
    private static final int LIGHT_MUTED = 0xFFA0A0A0;
    private static final int REQ_FILE_CHOOSER = 9001;

    private FrameLayout root;
    private FrameLayout splash;
    private TextView splashStatus;
    private TextView splashPct;
    private TextView splashTip;
    private StartupBar splashBar;
    private WebView webView;
    private boolean webShown = false;

    private File modelsDir;
    private File logsDir;
    private File llamaLog;
    private int hubPort = 18080;
    private final int llamaPort = 18090;

    private HubServer hub;
    private Process llamaProc;
    private volatile int llamaExitCode = Integer.MIN_VALUE;
    private ValueCallback<Uri[]> filePathCallback;
    private final Handler uiHandler = new Handler(Looper.getMainLooper());

    private final HubServer.Host host = new HubServer.Host() {
        @Override public File modelsDir() { return modelsDir; }
        @Override public File dataDir() { return getFilesDir(); }
        @Override public InputStream openAsset(String path) throws IOException { return getAssets().open(path); }
        @Override public Map<String, Object> collectSystemInfo() { return buildSystemInfo(); }
        @Override public int llamaPort() { return llamaPort; }
        @Override public void onExitRequested() {
            runOnUiThread(new Runnable() {
                @Override public void run() {
                    finishAffinity();
                }
            });
        }
        @Override public void log(String msg) { writeLog(msg); }
    };

    @SuppressLint("SetJavaScriptEnabled")
    @Override protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Window w = getWindow();
        w.setStatusBarColor(WHITE);
        w.setNavigationBarColor(WHITE);
        if (Build.VERSION.SDK_INT >= 26) {
            w.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        }
        w.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);

        File ext = getExternalFilesDir(null);
        File base = ext != null ? ext : getFilesDir();
        modelsDir = new File(base, "models");
        logsDir = new File(getFilesDir(), "logs");
        llamaLog = new File(logsDir, "llama.log");

        buildInterface();
        setContentView(root);
        startRuntime();
    }

    /* ---------------- 界面 ---------------- */

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }

    private TextView textView(String text, float sp, int color, int style) {
        TextView tv = new TextView(this);
        tv.setText(text);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        tv.setTextColor(color);
        tv.setIncludeFontPadding(false);
        if (style != 0) tv.setTypeface(Typeface.create("sans-serif", style));
        else tv.setTypeface(Typeface.create("sans-serif", Typeface.NORMAL));
        return tv;
    }

    private void buildInterface() {
        root = new FrameLayout(this);
        root.setBackgroundColor(WHITE);

        webView = new WebView(this);
        webView.setVisibility(View.INVISIBLE);
        webView.setBackgroundColor(WHITE);
        webView.setVerticalScrollBarEnabled(false);
        webView.setHorizontalScrollBarEnabled(false);
        webView.setOverScrollMode(View.OVER_SCROLL_NEVER);
        WebSettings ws = webView.getSettings();
        ws.setJavaScriptEnabled(true);
        ws.setDomStorageEnabled(true);
        ws.setDatabaseEnabled(true);
        ws.setAllowFileAccess(false);
        ws.setAllowContentAccess(true);
        ws.setUseWideViewPort(true);
        ws.setLoadWithOverviewMode(true);
        ws.setSupportZoom(false);
        ws.setBuiltInZoomControls(false);
        ws.setDisplayZoomControls(false);
        ws.setTextZoom(100);
        ws.setSupportMultipleWindows(false);
        ws.setJavaScriptCanOpenWindowsAutomatically(false);
        ws.setMixedContentMode(WebSettings.MIXED_CONTENT_ALWAYS_ALLOW);
        ws.setMediaPlaybackRequiresUserGesture(false);
        ws.setCacheMode(WebSettings.LOAD_NO_CACHE);
        webView.addJavascriptInterface(new AndroidBridge(), "OfflineAIAndroid");
        webView.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return handleExternalUrl(request != null && request.getUrl() != null ? request.getUrl().toString() : null);
            }
            @Override public boolean shouldOverrideUrlLoading(WebView view, String url) {
                return handleExternalUrl(url);
            }
            @Override public void onPageFinished(WebView view, String url) {
                revealWebView();
            }
        });
        webView.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback, FileChooserParams params) {
                if (filePathCallback != null) {
                    try { filePathCallback.onReceiveValue(null); } catch (Exception ignored) { }
                }
                filePathCallback = callback;
                try {
                    Intent intent = params != null ? params.createIntent() : null;
                    if (intent == null) {
                        intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                        intent.addCategory(Intent.CATEGORY_OPENABLE);
                        intent.setType("*/*");
                    }
                    startActivityForResult(Intent.createChooser(intent, "选择 GGUF 模型文件"), REQ_FILE_CHOOSER);
                    return true;
                } catch (Exception e) {
                    filePathCallback = null;
                    try { callback.onReceiveValue(null); } catch (Exception ignored) { }
                    toast("无法打开文件选择器");
                    return false;
                }
            }
        });
        root.addView(webView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        splash = new FrameLayout(this);
        splash.setBackgroundColor(WHITE);
        splash.setClickable(true);
        root.addView(splash, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setGravity(Gravity.CENTER_HORIZONTAL);
        FrameLayout.LayoutParams clp = new FrameLayout.LayoutParams(dp(292), ViewGroup.LayoutParams.WRAP_CONTENT);
        clp.gravity = Gravity.CENTER;
        clp.topMargin = -dp(26);
        splash.addView(col, clp);

        ImageView logo = new ImageView(this);
        logo.setImageResource(R.drawable.splash_logo);
        logo.setScaleType(ImageView.ScaleType.FIT_CENTER);
        LinearLayout.LayoutParams llp = new LinearLayout.LayoutParams(dp(78), dp(78));
        col.addView(logo, llp);

        TextView title = textView("OffLineAI", 30, 0xFF0D0D0D, Typeface.BOLD);
        title.setLetterSpacing(-0.02f);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        tlp.topMargin = dp(14);
        col.addView(title, tlp);

        TextView sub = textView("开源免费离线 AI 启动器", 12, MUTED, Typeface.NORMAL);
        sub.setLetterSpacing(0.12f);
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        slp.topMargin = dp(8);
        col.addView(sub, slp);

        View spacer = new View(this);
        col.addView(spacer, new LinearLayout.LayoutParams(1, dp(46)));

        LinearLayout statusRow = new LinearLayout(this);
        statusRow.setOrientation(LinearLayout.HORIZONTAL);
        statusRow.setGravity(Gravity.CENTER_VERTICAL);
        LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        col.addView(statusRow, rlp);

        splashStatus = textView("正在启动", 14, 0xFF333333, Typeface.NORMAL);
        splashStatus.setSingleLine(true);
        splashStatus.setEllipsize(TextUtils.TruncateAt.END);
        LinearLayout.LayoutParams stlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        statusRow.addView(splashStatus, stlp);

        splashPct = textView("0%", 14, INK, Typeface.BOLD);
        LinearLayout.LayoutParams ptlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        ptlp.leftMargin = dp(12);
        statusRow.addView(splashPct, ptlp);

        splashBar = new StartupBar(this);
        LinearLayout.LayoutParams blp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(8));
        blp.topMargin = dp(11);
        col.addView(splashBar, blp);

        splashTip = textView("", 12, LIGHT_MUTED, Typeface.NORMAL);
        splashTip.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams tiplp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        tiplp.topMargin = dp(13);
        col.addView(splashTip, tiplp);

        TextView footer = textView("手机版 · v" + HubServer.APP_VERSION, 11, LIGHT_MUTED, Typeface.NORMAL);
        footer.setLetterSpacing(0.06f);
        footer.setGravity(Gravity.CENTER);
        FrameLayout.LayoutParams flp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        flp.gravity = Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL;
        flp.bottomMargin = dp(34);
        splash.addView(footer, flp);
    }

    private void postSplash(final int pct, final String status, final String tip) {
        uiHandler.post(new Runnable() {
            @Override public void run() {
                if (isFinishing() || splash == null) return;
                splashStatus.setText(status);
                splashPct.setText(pct + "%");
                splashBar.animateTo(pct);
                if (tip != null) splashTip.setText(tip);
            }
        });
    }

    private void revealWebView() {
        uiHandler.post(new Runnable() {
            @Override public void run() {
                if (webShown || splash == null || webView == null) return;
                webShown = true;
                webView.setAlpha(0f);
                webView.setVisibility(View.VISIBLE);
                webView.animate().alpha(1f).setDuration(220).start();
                splash.animate().alpha(0f).setDuration(220).setStartDelay(60).withEndAction(new Runnable() {
                    @Override public void run() { splash.setVisibility(View.GONE); }
                }).start();
            }
        });
    }

    private void showFatal(final String message) {
        uiHandler.post(new Runnable() {
            @Override public void run() {
                if (isFinishing() || splash == null) return;
                splashStatus.setText("启动失败");
                splashPct.setText("");
                splashTip.setText(message + "\n点击屏幕重试");
                splash.setOnClickListener(new View.OnClickListener() {
                    @Override public void onClick(View v) { recreate(); }
                });
            }
        });
    }

    private void toast(final String msg) {
        uiHandler.post(new Runnable() {
            @Override public void run() {
                try { Toast.makeText(MainActivity.this, msg, Toast.LENGTH_SHORT).show(); } catch (Exception ignored) { }
            }
        });
    }

    private boolean handleExternalUrl(String url) {
        if (url == null) return false;
        if (url.startsWith("http://127.0.0.1:") || url.startsWith("http://localhost:") || url.startsWith("about:blank")) return false;
        if (url.startsWith("http://") || url.startsWith("https://")) {
            try {
                Intent intent = new Intent(Intent.ACTION_VIEW, Uri.parse(url));
                intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                startActivity(intent);
            } catch (Exception e) {
                toast("没有可用的浏览器");
            }
            return true;
        }
        return true;
    }

    @Override protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (requestCode == REQ_FILE_CHOOSER) {
            Uri[] result = null;
            if (resultCode == RESULT_OK && data != null) {
                if (data.getClipData() != null) {
                    int count = data.getClipData().getItemCount();
                    result = new Uri[count];
                    for (int i = 0; i < count; i++) result[i] = data.getClipData().getItemAt(i).getUri();
                } else if (data.getData() != null) {
                    result = new Uri[] { data.getData() };
                }
            }
            if (filePathCallback != null) {
                try { filePathCallback.onReceiveValue(result); } catch (Exception ignored) { }
            }
            filePathCallback = null;
            return;
        }
        super.onActivityResult(requestCode, resultCode, data);
    }

    /* ---------------- 启动流程 ---------------- */

    private void startRuntime() {
        Thread t = new Thread(new Runnable() {
            @Override public void run() {
                try {
                    postSplash(3, "正在启动本地服务", "准备运行环境");
                    prepareRuntime();
                    hub = new HubServer(host);
                    hubPort = hub.getPort();
                    hub.start();
                    postSplash(10, "正在启动本地服务", "");
                    startLlama();
                    boolean llamaOk = waitLlamaHealth(20000);
                    if (!llamaOk) {
                        writeLog("llama-server not healthy, continue with hub only");
                        postSplash(24, "正在检查本地模型", "本地推理服务未就绪，仍可使用在线模型");
                    } else {
                        postSplash(24, "正在检查本地模型", "");
                    }
                    String pick = chooseModel();
                    if (llamaOk && pick != null) {
                        postSplash(30, "正在加载 " + prettyModelName(pick), "首次加载需要一些时间，请稍候");
                        boolean loaded = loadModelAndWait(pick);
                        if (!loaded) {
                            writeLog("model load failed or timeout: " + pick);
                            postSplash(88, "模型未加载", "进入后可在模型页重试");
                        } else {
                            postSplash(90, "模型已就绪", "");
                        }
                    } else if (pick == null) {
                        postSplash(88, "正在打开界面", "");
                    }
                    postSplash(96, "正在打开界面", "");
                    final String url = "http://127.0.0.1:" + hubPort + "/";
                    uiHandler.post(new Runnable() {
                        @Override public void run() {
                            if (isFinishing()) return;
                            splashStatus.setText("正在打开界面");
                            splashPct.setText("100%");
                            splashBar.animateTo(100);
                            webView.loadUrl(url);
                            webView.postDelayed(new Runnable() {
                                @Override public void run() { revealWebView(); }
                            }, 3500);
                        }
                    });
                } catch (final Exception e) {
                    writeLog("startup failed: " + e);
                    showFatal("启动失败：" + (e.getMessage() == null ? "未知错误" : e.getMessage()));
                }
            }
        }, "offlineai-startup");
        t.start();
    }

    private void prepareRuntime() throws IOException {
        if (!modelsDir.exists()) modelsDir.mkdirs();
        if (!logsDir.exists()) logsDir.mkdirs();
        // 同步内置模型目录
        InputStream is = getAssets().open("models/catalog.json");
        byte[] asset;
        try { asset = readAllBytes(is); } finally { try { is.close(); } catch (Exception ignored) { } }
        File cf = new File(modelsDir, "catalog.json");
        boolean same = false;
        if (cf.exists()) {
            try { same = Arrays.equals(readAllBytes(new FileInputStream(cf)), asset); } catch (Exception ignored) { }
        }
        if (!same) {
            File tmp = new File(modelsDir, "catalog.json.tmp");
            FileOutputStream fos = new FileOutputStream(tmp);
            try { fos.write(asset); fos.flush(); } finally { fos.close(); }
            if (cf.exists()) cf.delete();
            if (!tmp.renameTo(cf)) { copyBytes(tmp, cf); tmp.delete(); }
        }
        // 清理上次异常退出可能遗留的临时导入文件
        File[] files = modelsDir.listFiles();
        if (files != null) {
            for (File f : files) {
                if (f.isFile() && f.getName().startsWith(".import-") && f.getName().endsWith(".part")) {
                    try { f.delete(); } catch (Exception ignored) { }
                }
            }
        }
    }

    private void startLlama() {
        try {
            File nativeDir = new File(getApplicationInfo().nativeLibraryDir);
            File bin = new File(nativeDir, "libllama_server.so");
            writeLog("nativeDir=" + nativeDir.getAbsolutePath() + " bin=" + bin.exists());
            if (!bin.exists()) {
                writeLog("llama-server binary missing");
                return;
            }
            if (!bin.canExecute()) bin.setExecutable(true, false);
            List<String> cmd = new ArrayList<String>();
            cmd.add(bin.getAbsolutePath());
            cmd.add("--models-dir");
            cmd.add(modelsDir.getAbsolutePath());
            cmd.add("--models-max");
            cmd.add("1");
            cmd.add("--host");
            cmd.add("127.0.0.1");
            cmd.add("--port");
            cmd.add(String.valueOf(llamaPort));
            cmd.add("--ctx-size");
            cmd.add("4096");
            ProcessBuilder pb = new ProcessBuilder(cmd);
            pb.directory(nativeDir);
            pb.redirectErrorStream(true);
            Map<String, String> env = pb.environment();
            env.put("LD_LIBRARY_PATH", nativeDir.getAbsolutePath());
            env.put("HOME", getFilesDir().getAbsolutePath());
            env.put("TMPDIR", getCacheDir().getAbsolutePath());
            llamaProc = pb.start();
            final Process proc = llamaProc;
            final InputStream outStream = proc.getInputStream();
            Thread logThread = new Thread(new Runnable() {
                @Override public void run() {
                    FileOutputStream fos = null;
                    try {
                        if (logsDir.exists() || logsDir.mkdirs()) {
                            if (llamaLog.length() > 1024 * 1024) { try { llamaLog.delete(); } catch (Exception ignored) { } }
                            fos = new FileOutputStream(llamaLog, true);
                            fos.write(("\n--- " + new java.util.Date() + " llama-server start ---\n").getBytes(UTF8));
                        }
                    } catch (Exception ignored) { }
                    byte[] buf = new byte[4096];
                    try {
                        int n;
                        while ((n = outStream.read(buf)) > 0) {
                            if (fos != null) {
                                try { fos.write(buf, 0, n); fos.flush(); } catch (Exception ignored) { }
                            }
                        }
                    } catch (Exception ignored) {
                    } finally {
                        if (fos != null) try { fos.close(); } catch (Exception ignored) { }
                    }
                }
            }, "llama-log");
            logThread.setDaemon(true);
            logThread.start();
            Thread watch = new Thread(new Runnable() {
                @Override public void run() {
                    try { llamaExitCode = proc.waitFor(); } catch (Exception e) { llamaExitCode = -1; }
                    writeLog("llama-server exited code=" + llamaExitCode);
                }
            }, "llama-watch");
            watch.setDaemon(true);
            watch.start();
        } catch (Exception e) {
            writeLog("startLlama failed: " + e);
        }
    }

    private boolean llamaAlive() {
        if (llamaProc == null) return false;
        try { llamaProc.exitValue(); return false; } catch (IllegalThreadStateException e) { return true; }
    }

    private boolean waitLlamaHealth(int timeoutMs) {
        long start = System.currentTimeMillis();
        while (System.currentTimeMillis() - start < timeoutMs) {
            if (!llamaAlive()) return false;
            HttpURLConnection c = null;
            try {
                URL u = new URL("http://127.0.0.1:" + llamaPort + "/health");
                c = (HttpURLConnection) u.openConnection();
                c.setConnectTimeout(800);
                c.setReadTimeout(800);
                int code = c.getResponseCode();
                InputStream is = code < 400 ? c.getInputStream() : c.getErrorStream();
                String body = is != null ? new String(readAllBytes(is), UTF8) : "";
                if (code == 200 && body.contains("ok")) return true;
            } catch (Exception ignored) {
            } finally {
                if (c != null) try { c.disconnect(); } catch (Exception ignored) { }
            }
            try { Thread.sleep(300); } catch (InterruptedException e) { break; }
        }
        return false;
    }

    private String chooseModel() {
        File[] files = modelsDir.listFiles();
        if (files == null) return null;
        List<String> names = new ArrayList<String>();
        for (File f : files) {
            if (f.isFile() && f.getName().toLowerCase(Locale.US).endsWith(".gguf")) names.add(f.getName());
        }
        if (names.isEmpty()) return null;
        for (String pref : new String[] { "qwen2.5-1.5b-instruct-q4_k_m.gguf", "qwen2.5-0.5b-instruct-q4_k_m.gguf", "deepseek-r1-distill-qwen-1.5b-q4_k_m.gguf" }) {
            for (String n : names) if (n.equalsIgnoreCase(pref)) return n;
        }
        java.util.Collections.sort(names, String.CASE_INSENSITIVE_ORDER);
        return names.get(0);
    }

    private String prettyModelName(String ggufName) {
        String s = ggufName;
        if (s.toLowerCase(Locale.US).endsWith(".gguf")) s = s.substring(0, s.length() - 5);
        s = s.replaceAll("(?i)-q4_k_m", "").replaceAll("(?i)-q8_0", "").replace("-instruct", "").replace("-Instruct", "");
        return s;
    }

    private boolean loadModelAndWait(final String ggufName) {
        final String id = ggufName.toLowerCase(Locale.US).endsWith(".gguf") ? ggufName.substring(0, ggufName.length() - 5) : ggufName;
        try { httpGetString("http://127.0.0.1:" + llamaPort + "/models?reload=1"); } catch (Exception ignored) { }
        final boolean[] postDone = new boolean[] { false };
        final String[] postError = new String[] { "" };
        Thread poster = new Thread(new Runnable() {
            @Override public void run() {
                try {
                    String payload = Json.stringify(Json.map("model", id));
                    HttpURLConnection c = (HttpURLConnection) new URL("http://127.0.0.1:" + llamaPort + "/models/load").openConnection();
                    c.setRequestMethod("POST");
                    c.setConnectTimeout(3000);
                    c.setReadTimeout(300000);
                    c.setDoOutput(true);
                    c.setRequestProperty("Content-Type", "application/json");
                    byte[] b = payload.getBytes(UTF8);
                    c.setFixedLengthStreamingMode(b.length);
                    OutputStream os = c.getOutputStream();
                    try { os.write(b); os.flush(); } finally { try { os.close(); } catch (Exception ignored) { } }
                    int code = c.getResponseCode();
                    InputStream is = code < 400 ? c.getInputStream() : c.getErrorStream();
                    String resp = is != null ? new String(readAllBytes(is), UTF8) : "";
                    if (code >= 400) postError[0] = "HTTP " + code + " " + resp;
                    c.disconnect();
                } catch (Exception e) {
                    postError[0] = String.valueOf(e.getMessage());
                } finally {
                    postDone[0] = true;
                }
            }
        }, "llama-load-request");
        poster.setDaemon(true);
        poster.start();

        boolean sawLoading = false;
        int staticPolls = 0;
        long start = System.currentTimeMillis();
        while (System.currentTimeMillis() - start < 150000) {
            try {
                String body = httpGetString("http://127.0.0.1:" + llamaPort + "/models");
                Map<String, Object> rootObj = Json.parseObject(body);
                if (rootObj != null) {
                    Object listObj = rootObj.containsKey("data") ? rootObj.get("data") : rootObj.get("models");
                    if (listObj instanceof List) {
                        for (Object o : (List<?>) listObj) {
                            if (!(o instanceof Map)) continue;
                            @SuppressWarnings("unchecked") Map<String, Object> e = (Map<String, Object>) o;
                            if (!String.valueOf(e.get("id")).equals(id)) continue;
                            String st = "";
                            Object so = e.get("status");
                            if (so instanceof Map) st = String.valueOf(((Map<?, ?>) so).get("value"));
                            else if (so != null) st = String.valueOf(so);
                            if ("loaded".equals(st)) {
                                postSplash(90, "模型已就绪", "");
                                return true;
                            }
                            if ("loading".equals(st)) { sawLoading = true; staticPolls = 0; }
                            else if ("failed".equals(st) || "error".equals(st)) return false;
                            else if ("unloaded".equals(st) && sawLoading) {
                                staticPolls++;
                                if (staticPolls >= 4) return false;
                            }
                        }
                    }
                }
            } catch (Exception ignored) { }
            if (postDone[0] && postError[0] != null && postError[0].length() > 0) {
                if (postError[0].toLowerCase(Locale.US).contains("already")) return true;
                writeLog("load request error: " + postError[0]);
                if (System.currentTimeMillis() - start > 1500) return false;
            }
            long elapsed = System.currentTimeMillis() - start;
            int pct = 30 + (int) Math.min(58, elapsed / 1000.0 * 1.1);
            postSplash(pct, "正在加载 " + prettyModelName(ggufName), "首次加载需要一些时间，请稍候");
            try { Thread.sleep(450); } catch (InterruptedException e) { break; }
        }
        return false;
    }

    private static String httpGetString(String url) throws IOException {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(1500);
        c.setReadTimeout(3000);
        try {
            int code = c.getResponseCode();
            InputStream is = code < 400 ? c.getInputStream() : c.getErrorStream();
            String body = is != null ? new String(readAllBytes(is), UTF8) : "";
            if (code >= 400) throw new IOException("HTTP " + code + " " + body);
            return body;
        } finally {
            try { c.disconnect(); } catch (Exception ignored) { }
        }
    }

    /* ---------------- 系统信息 ---------------- */

    private Map<String, Object> buildSystemInfo() {
        double totalGb = 0, availGb = 0;
        try {
            ActivityManager am = (ActivityManager) getSystemService(Context.ACTIVITY_SERVICE);
            ActivityManager.MemoryInfo mi = new ActivityManager.MemoryInfo();
            am.getMemoryInfo(mi);
            totalGb = round1(mi.totalMem / 1073741824.0);
            availGb = round1(mi.availMem / 1073741824.0);
        } catch (Exception ignored) { }
        String cpu = readCpuName();
        int cores = Runtime.getRuntime().availableProcessors();
        double diskGb = 0;
        try {
            StatFs sf = new StatFs((modelsDir != null && modelsDir.exists() ? modelsDir : getFilesDir()).getAbsolutePath());
            diskGb = round1(sf.getAvailableBytes() / 1073741824.0);
        } catch (Exception ignored) { }
        Map<String, Object> info = new LinkedHashMap<String, Object>();
        String primaryAbi = "";
        StringBuilder abiList = new StringBuilder();
        try {
            String[] abis = Build.SUPPORTED_ABIS;
            if (abis != null) {
                for (int i = 0; i < abis.length; i++) {
                    String a = abis[i];
                    if (a == null || a.length() == 0) continue;
                    if (primaryAbi.length() == 0) primaryAbi = a;
                    if (abiList.length() > 0) abiList.append(',');
                    abiList.append(a);
                }
            }
        } catch (Exception ignored) { }
        info.put("ramTotalGB", totalGb);
        info.put("ramAvailGB", availGb);
        info.put("cpuName", cpu);
        info.put("cpuAbi", primaryAbi);
        info.put("supportedAbis", abiList.toString());
        info.put("cores", cores);
        info.put("gpuName", "");
        info.put("gpuMemGB", 0);
        info.put("diskFreeGB", diskGb);
        info.put("hubPort", hubPort);
        return info;
    }

    private static double round1(double v) {
        return Math.round(v * 10.0) / 10.0;
    }

    private static String readCpuName() {
        String cpu = "";
        BufferedReader br = null;
        try {
            br = new BufferedReader(new InputStreamReader(new FileInputStream("/proc/cpuinfo"), UTF8));
            String line;
            while ((line = br.readLine()) != null) {
                int ci = line.indexOf(':');
                if (ci <= 0) continue;
                String k = line.substring(0, ci).trim().toLowerCase(Locale.US);
                String v = line.substring(ci + 1).trim();
                if (v.length() == 0) continue;
                if (k.equals("hardware") || k.equals("model name") || k.equals("processor") && !v.startsWith("AArch64")) {
                    cpu = v;
                    if (k.equals("hardware") || k.equals("model name")) break;
                }
            }
        } catch (Exception ignored) {
        } finally {
            if (br != null) try { br.close(); } catch (Exception ignored) { }
        }
        if (cpu.length() == 0) cpu = Build.HARDWARE;
        if (cpu == null) cpu = "";
        if (cpu.length() > 80) cpu = cpu.substring(0, 80);
        return cpu;
    }

    /* ---------------- 文件读写与日志 ---------------- */

    private static byte[] readAllBytes(InputStream is) throws IOException {
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
        return bos.toByteArray();
    }

    private static void copyBytes(File src, File dst) throws IOException {
        FileInputStream in = new FileInputStream(src);
        FileOutputStream out = new FileOutputStream(dst);
        try {
            byte[] buf = new byte[8192];
            int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            out.flush();
        } finally {
            try { in.close(); } catch (Exception ignored) { }
            try { out.close(); } catch (Exception ignored) { }
        }
    }

    private void writeLog(String msg) {
        try {
            Log.i(TAG, String.valueOf(msg));
        } catch (Exception ignored) { }
        try {
            if (logsDir != null && (logsDir.exists() || logsDir.mkdirs())) {
                File lf = new File(logsDir, "app.log");
                FileOutputStream fos = new FileOutputStream(lf, true);
                try {
                    String line = new java.util.Date() + "  " + msg + "\n";
                    fos.write(line.getBytes(UTF8));
                    fos.flush();
                } finally { fos.close(); }
            }
        } catch (Exception ignored) { }
    }

    /* ---------------- JS 桥 ---------------- */

    private final class AndroidBridge {
        @JavascriptInterface
        public String saveFile(String name, String mime, String content) {
            try {
                if (name == null || name.length() == 0) name = "offlineai-export.txt";
                if (mime == null || mime.length() == 0) mime = "text/plain;charset=utf-8";
                byte[] data = (content == null ? "" : content).getBytes(UTF8);
                if (Build.VERSION.SDK_INT >= 29) {
                    ContentValues cv = new ContentValues();
                    cv.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
                    cv.put(MediaStore.MediaColumns.MIME_TYPE, mime);
                    cv.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS);
                    cv.put(MediaStore.MediaColumns.IS_PENDING, 1);
                    Uri uri = getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv);
                    if (uri == null) throw new IOException("无法创建文件");
                    OutputStream os = null;
                    try {
                        os = getContentResolver().openOutputStream(uri);
                        if (os == null) throw new IOException("无法写入文件");
                        os.write(data);
                        os.flush();
                    } finally {
                        if (os != null) try { os.close(); } catch (Exception ignored) { }
                    }
                    ContentValues done = new ContentValues();
                    done.put(MediaStore.MediaColumns.IS_PENDING, 0);
                    getContentResolver().update(uri, done, null, null);
                    return "已导出到 下载/" + name;
                } else {
                    File dir = getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS);
                    if (dir == null) dir = new File(getFilesDir(), "exports");
                    if (!dir.exists()) dir.mkdirs();
                    File f = new File(dir, name);
                    FileOutputStream fos = new FileOutputStream(f);
                    try { fos.write(data); fos.flush(); } finally { fos.close(); }
                    return "已导出到 " + f.getAbsolutePath();
                }
            } catch (Exception e) {
                return "导出失败：" + (e.getMessage() == null ? "未知错误" : e.getMessage());
            }
        }

        @JavascriptInterface
        public String readClipboard() {
            try {
                android.content.ClipboardManager cm = (android.content.ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                if (cm != null && cm.hasPrimaryClip() && cm.getPrimaryClip() != null && cm.getPrimaryClip().getItemCount() > 0) {
                    CharSequence cs = cm.getPrimaryClip().getItemAt(0).coerceToText(MainActivity.this);
                    return cs == null ? "" : cs.toString();
                }
            } catch (Exception ignored) { }
            return "";
        }

        @JavascriptInterface
        public void copyToClipboard(String text) {
            try {
                android.content.ClipboardManager cm = (android.content.ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                if (cm != null) cm.setPrimaryClip(android.content.ClipData.newPlainText("OffLineAI", text == null ? "" : text));
            } catch (Exception ignored) { }
        }

        @JavascriptInterface
        public void openExternal(final String url) {
            uiHandler.post(new Runnable() {
                @Override public void run() {
                    try { handleExternalUrl(url); } catch (Exception ignored) { }
                }
            });
        }

        @JavascriptInterface
        public String getVersionName() {
            return HubServer.APP_VERSION;
        }
    }

    /* ---------------- 生命周期 ---------------- */

    @Override public void onBackPressed() {
        if (webView == null || webShown == false) {
            super.onBackPressed();
            return;
        }
        webView.evaluateJavascript("(function(){try{return !!(window.__offlineaiHandleBack && window.__offlineaiHandleBack());}catch(e){return false;}})()", new ValueCallback<String>() {
            @Override public void onReceiveValue(String value) {
                boolean handled = "true".equals(value);
                if (!handled) {
                    moveTaskToBack(true);
                }
            }
        });
    }

    @Override protected void onPause() {
        super.onPause();
        if (webView != null) webView.onPause();
    }

    @Override protected void onResume() {
        super.onResume();
        if (webView != null) webView.onResume();
    }

    @Override protected void onDestroy() {
        if (isFinishing()) {
            stopServices();
        }
        super.onDestroy();
    }

    private void stopServices() {
        try { if (hub != null) hub.stop(); } catch (Exception ignored) { }
        try {
            if (llamaProc != null) {
                llamaProc.destroy();
                final Process p = llamaProc;
                Thread t = new Thread(new Runnable() {
                    @Override public void run() {
                        try {
                            Thread.sleep(1200);
                            if (p.isAlive()) p.destroyForcibly();
                        } catch (Exception ignored) { }
                    }
                });
                t.setDaemon(true);
                t.start();
            }
        } catch (Exception ignored) { }
    }
}

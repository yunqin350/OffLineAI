using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Management;
using Microsoft.Win32;

namespace PocketAI
{
    public class HubException : Exception
    {
        public int Code;
        public HubException(int code, string message) : base(message) { Code = code; }
    }

    public class DownloadJob
    {
        public string File = "";
        public string Url = "";
        public string Error = "";
        public long Total;
        public long Received;
        public double Speed;
        public bool Running;
        public bool Done;
        public bool Cancel;
        public long LastRec;
        public DateTime LastTime;
    }

    /// <summary>
    /// offline ai 本机助手服务：监听 127.0.0.1 随机端口，向网页提供硬件信息、模型下载/导入、
    /// 云端模型配置与本机 CORS 代理（不经过 llama-server，也不对外网开放）。
    /// </summary>
    public class Hub
    {
        private readonly string appDir;
        private readonly string modelsDir;
        private readonly string catalogPath;
        private readonly string cloudPath;
        private TcpListener listener;
        private volatile bool running;
        private int port;
        private readonly JavaScriptSerializer js = new JavaScriptSerializer();
        private readonly ConcurrentDictionary<string, DownloadJob> downloads = new ConcurrentDictionary<string, DownloadJob>(StringComparer.OrdinalIgnoreCase);
        private readonly object cloudLock = new object();
        private readonly object panelLock = new object();
        private readonly object logExportLock = new object();
        private string lastLogExportPath = "";
        private readonly PluginManager pluginManager;
        private readonly object sysCacheLock = new object();
        private readonly object updateLock = new object();
        private Dictionary<string, object> updateLatest = null;
        private volatile string updatePhase = "idle";
        private long updateDownloaded = 0;
        private long updateTotal = 0;
        private string updateError = "";
        private string updateInstallerPath = "";
        private string updateVersionText = "";
        private string updateAssetName = "";
        private string updateMessage = "";
        public Action ExitRequested;

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public Hub(string appDir)
        {
            this.appDir = appDir;
            this.modelsDir = Path.Combine(appDir, "models");
            this.catalogPath = Path.Combine(modelsDir, "catalog.json");
            this.cloudPath = Path.Combine(appDir, "cloud.json");
            this.pluginManager = new PluginManager(appDir);
            js.MaxJsonLength = 16 * 1024 * 1024;
            js.RecursionLimit = 100;
            try
            {
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.DefaultConnectionLimit = 16;
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)(3072 | 768);
            }
            catch (Exception) { }
        }

        public int Port { get { return port; } }

        public bool Start()
        {
            for (int p = 18080; p < 18160; p++)
            {
                try
                {
                    TcpListener l = new TcpListener(IPAddress.Loopback, p);
                    l.Start(64);
                    listener = l;
                    port = p;
                    running = true;
                    Thread t = new Thread(AcceptLoop);
                    t.IsBackground = true;
                    t.Name = "offline-ai-hub";
                    t.Start();
                    return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            foreach (KeyValuePair<string, DownloadJob> kv in downloads)
            {
                lock (kv.Value) { kv.Value.Cancel = true; }
            }
        }

        private void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate(object o) { HandleClient((TcpClient)o); }, client);
                }
                catch (Exception)
                {
                    if (!running) break;
                }
            }
        }

        private class HttpReq
        {
            public string Method = "";
            public string Path = "";
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public long ContentLength;
            public BufferedStream Reader;
            public NetworkStream Raw;
        }

        private void HandleClient(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = 30000;
                    client.SendTimeout = 300000;
                    NetworkStream raw = client.GetStream();
                    BufferedStream bs = new BufferedStream(raw, 16384);
                    string line = ReadLine(bs, 8192);
                    if (line == null) return;
                    string[] parts = line.Split(' ');
                    if (parts.Length < 2)
                    {
                        SendJson(raw, 400, Msg("请求格式有误"));
                        return;
                    }
                    HttpReq req = new HttpReq();
                    req.Method = parts[0].ToUpperInvariant();
                    req.Raw = raw;
                    req.Reader = bs;
                    string target = parts[1];
                    int q = target.IndexOf('?');
                    string rawPath = q >= 0 ? target.Substring(0, q) : target;
                    string rawQuery = q >= 0 ? target.Substring(q + 1) : "";
                    req.Path = Uri.UnescapeDataString(rawPath);
                    if (rawQuery.Length > 0)
                    {
                        foreach (string pair in rawQuery.Split('&'))
                        {
                            if (pair.Length == 0) continue;
                            int eq = pair.IndexOf('=');
                            string k = eq >= 0 ? pair.Substring(0, eq) : pair;
                            string v = eq >= 0 ? pair.Substring(eq + 1) : "";
                            req.Query[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
                        }
                    }
                    while (true)
                    {
                        string hl = ReadLine(bs, 16384);
                        if (hl == null || hl.Length == 0) break;
                        int c = hl.IndexOf(':');
                        if (c > 0) req.Headers[hl.Substring(0, c).Trim()] = hl.Substring(c + 1).Trim();
                    }
                    long cl = 0;
                    string clText;
                    if (req.Headers.TryGetValue("content-length", out clText))
                    {
                        long.TryParse(clText, out cl);
                    }
                    req.ContentLength = cl;
                    if (req.Headers.ContainsKey("expect") && req.Headers["expect"].ToLowerInvariant().Contains("100-continue"))
                    {
                        byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                        raw.Write(cont, 0, cont.Length);
                        raw.Flush();
                    }
                    Route(req);
                }
            }
            catch (HubException hex)
            {
                try { SendJson(client.GetStream(), hex.Code, Msg(hex.Message)); } catch (Exception) { }
            }
            catch (Exception) { }
        }

        private string ReadLine(BufferedStream s, int maxLen)
        {
            MemoryStream ms = new MemoryStream();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
                if (b == 10) break;
                if (b != 13) ms.WriteByte((byte)b);
                if (ms.Length > maxLen) throw new HubException(431, "请求头过长");
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private void Route(HttpReq req)
        {
            string m = req.Method;
            string p = req.Path;
            if (m == "OPTIONS")
            {
                SendBytes(req.Raw, 204, "text/plain; charset=utf-8", new byte[0], null);
                return;
            }
            try
            {
                if (m == "GET" && p == "/api/health")
                {
                    SendJson(req.Raw, 200, D("ok", true, "app", "OffLineAI", "version", AppInfo.Version, "edition", AppInfo.Edition, "editionName", AppInfo.EditionName, "hubPort", port));
                    return;
                }
                if (m == "GET" && p == "/api/update/check")
                {
                    HandleUpdateCheck(req);
                    return;
                }
                if (m == "POST" && p == "/api/update/download")
                {
                    HandleUpdateDownload(req);
                    return;
                }
                if (m == "GET" && p == "/api/update/status")
                {
                    SendJson(req.Raw, 200, BuildUpdateStatus());
                    return;
                }
                if (m == "POST" && p == "/api/update/apply")
                {
                    HandleUpdateApply(req);
                    return;
                }
                if (m == "POST" && p == "/api/app/exit")
                {
                    HandleAppExit(req);
                    return;
                }
                if (m == "POST" && p == "/api/app/restart")
                {
                    HandleAppRestart(req);
                    return;
                }
                if (m == "GET" && p == "/api/plugins")
                {
                    SendJson(req.Raw, 200, D("ok", true, "plugins", pluginManager.List()));
                    return;
                }
                if (m == "POST" && p == "/api/plugins/import")
                {
                    HandlePluginImport(req);
                    return;
                }
                if (m == "POST" && p == "/api/plugins/github")
                {
                    HandlePluginGithub(req);
                    return;
                }
                if (m == "POST" && p == "/api/plugins/delete")
                {
                    HandlePluginDelete(req);
                    return;
                }
                if (m == "POST" && p == "/api/plugins/toggle")
                {
                    HandlePluginToggle(req);
                    return;
                }
                if (m == "GET" && p == "/api/memory")
                {
                    HandleMemory(req);
                    return;
                }
                if (m == "GET" && p == "/api/logs/preview")
                {
                    HandleLogsPreview(req);
                    return;
                }
                if (m == "POST" && p == "/api/logs/export")
                {
                    HandleLogsExport(req);
                    return;
                }
                if (m == "POST" && p == "/api/logs/reveal")
                {
                    HandleLogsReveal(req);
                    return;
                }
                if (m == "GET" && p == "/api/default-model")
                {
                    HandleDefaultModelGet(req);
                    return;
                }
                if (m == "POST" && p == "/api/default-model")
                {
                    HandleDefaultModelSave(req);
                    return;
                }
                if (m == "GET" && p == "/api/system")
                {
                    SendJson(req.Raw, 200, BuildSystemInfo());
                    return;
                }
                if (m == "GET" && (p == "/webui/index.html" || p == "/webui/" || p == "/webui/hub-config.js"))
                {
                    string rel = p == "/webui/hub-config.js" ? "hub-config.js" : "index.html";
                    string full = Path.Combine(appDir, "webui", rel);
                    if (!File.Exists(full)) { SendJson(req.Raw, 404, Msg("未找到页面")); return; }
                    string ct = rel.EndsWith(".js") ? "application/javascript; charset=utf-8" : "text/html; charset=utf-8";
                    SendBytes(req.Raw, 200, ct, File.ReadAllBytes(full), null);
                    return;
                }
                if (m == "GET" && p == "/api/models")
                {
                    SendJson(req.Raw, 200, BuildModelsInfo());
                    return;
                }
                if (m == "POST" && p == "/api/download")
                {
                    HandleDownloadStart(req);
                    return;
                }
                if (m == "POST" && p == "/api/download/cancel")
                {
                    HandleDownloadCancel(req);
                    return;
                }
                if (m == "POST" && p == "/api/import")
                {
                    HandleImport(req);
                    return;
                }
                if (m == "GET" && p == "/api/cloud")
                {
                    lock (cloudLock) { SendJson(req.Raw, 200, D("ok", true, "providers", SanitizeProviders(LoadCloudUnlocked()))); }
                    return;
                }
                if (m == "POST" && p == "/api/cloud")
                {
                    HandleCloudSave(req);
                    return;
                }
                if (m == "POST" && p == "/api/cloud/chat")
                {
                    HandleCloudChat(req);
                    return;
                }
                SendJson(req.Raw, 404, Msg("未找到接口"));
            }
            catch (HubException hex)
            {
                SendJson(req.Raw, hex.Code, Msg(hex.Message));
            }
            catch (Exception ex)
            {
                SendJson(req.Raw, 500, Msg("本机服务出错：" + ex.Message));
            }
        }

        private Dictionary<string, object> ReadJsonBody(HttpReq req)
        {
            if (req.ContentLength > 4 * 1024 * 1024) throw new HubException(413, "请求体过大");
            byte[] data = new byte[(int)Math.Max(0, req.ContentLength)];
            int off = 0;
            while (off < data.Length)
            {
                int n = req.Reader.Read(data, off, data.Length - off);
                if (n <= 0) break;
                off += n;
            }
            if (off == 0) return new Dictionary<string, object>();
            string text = Encoding.UTF8.GetString(data, 0, off);
            try
            {
                Dictionary<string, object> d = js.DeserializeObject(text) as Dictionary<string, object>;
                return d ?? new Dictionary<string, object>();
            }
            catch (Exception) { throw new HubException(400, "请求内容不是有效的 JSON"); }
        }

        /* ---------------- 版本检查与更新 ---------------- */

        private static int[] ParseVersion(string s)
        {
            if (s == null) return new int[] { 0, 0, 0, 0 };
            s = s.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            string[] parts = s.Split('.');
            int[] v = new int[] { 0, 0, 0, 0 };
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                int n = 0;
                int.TryParse(parts[i], out n);
                v[i] = n;
            }
            return v;
        }

        private static int CompareVersions(string a, string b)
        {
            int[] va = ParseVersion(a);
            int[] vb = ParseVersion(b);
            for (int i = 0; i < 4; i++)
            {
                if (va[i] != vb[i]) return va[i] < vb[i] ? -1 : 1;
            }
            return 0;
        }

        private string UpdateApiUrl()
        {
            string env = "";
            try { env = Environment.GetEnvironmentVariable("OFFLINEAI_UPDATE_API") ?? ""; } catch (Exception) { }
            if (env.Trim().Length > 0) return env.Trim();
            return AppInfo.ReleaseApiUrl;
        }

        private Dictionary<string, object> FetchLatestRelease()
        {
            HttpWebRequest hreq = (HttpWebRequest)WebRequest.Create(UpdateApiUrl());
            hreq.Method = "GET";
            hreq.UserAgent = "OffLineAI-Updater/" + AppInfo.Version + " (" + AppInfo.Edition + ")";
            hreq.Accept = "application/vnd.github+json";
            hreq.Timeout = 8000;
            hreq.ReadWriteTimeout = 8000;
            hreq.AllowAutoRedirect = true;
            hreq.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (HttpWebResponse resp = (HttpWebResponse)hreq.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string text = sr.ReadToEnd();
                Dictionary<string, object> rel = js.DeserializeObject(text) as Dictionary<string, object>;
                if (rel == null) throw new Exception("更新服务器返回了无法识别的数据");
                return rel;
            }
        }

        private void HandleUpdateCheck(HttpReq req)
        {
            try
            {
                Dictionary<string, object> rel = FetchLatestRelease();
                string tag = ToStr(rel.ContainsKey("tag_name") ? rel["tag_name"] : "");
                string latest = tag.Trim();
                if (latest.StartsWith("v", StringComparison.OrdinalIgnoreCase)) latest = latest.Substring(1);
                string releaseUrl = ToStr(rel.ContainsKey("html_url") ? rel["html_url"] : "");
                string notes = ToStr(rel.ContainsKey("body") ? rel["body"] : "");
                string publishedAt = ToStr(rel.ContainsKey("published_at") ? rel["published_at"] : "");
                bool hasUpdate = latest.Length > 0 && CompareVersions(latest, AppInfo.Version) > 0;
                string assetName = "", assetUrl = "";
                long assetSize = 0;
                object rawAssets = rel.ContainsKey("assets") ? rel["assets"] : null;
                IEnumerable assets = rawAssets as IEnumerable;
                if (assets != null && !(rawAssets is string))
                {
                    foreach (object ao in assets)
                    {
                        Dictionary<string, object> ad = ao as Dictionary<string, object>;
                        if (ad == null) continue;
                        string an = ToStr(ad.ContainsKey("name") ? ad["name"] : "");
                        if (an.Equals(AppInfo.UpdateAsset, StringComparison.OrdinalIgnoreCase))
                        {
                            assetName = an;
                            assetUrl = ToStr(ad.ContainsKey("browser_download_url") ? ad["browser_download_url"] : "");
                            assetSize = ToLong(ad.ContainsKey("size") ? ad["size"] : 0);
                            break;
                        }
                    }
                    if (assetUrl.Length == 0 && AppInfo.Edition == "pc")
                    {
                        // 兼容旧版通用安装包名称
                        foreach (object ao in assets)
                        {
                            Dictionary<string, object> ad = ao as Dictionary<string, object>;
                            if (ad == null) continue;
                            string an = ToStr(ad.ContainsKey("name") ? ad["name"] : "");
                            if (an.Equals("OffLineAI-Setup.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                assetName = an;
                                assetUrl = ToStr(ad.ContainsKey("browser_download_url") ? ad["browser_download_url"] : "");
                                assetSize = ToLong(ad.ContainsKey("size") ? ad["size"] : 0);
                                break;
                            }
                        }
                    }
                }
                Dictionary<string, object> info = D(
                    "version", latest,
                    "tag", tag,
                    "releaseUrl", releaseUrl,
                    "notes", notes,
                    "publishedAt", publishedAt,
                    "assetName", assetName,
                    "assetUrl", assetUrl,
                    "assetSize", assetSize,
                    "hasUpdate", hasUpdate
                );
                lock (updateLock) { updateLatest = info; }
                SendJson(req.Raw, 200, D(
                    "ok", true,
                    "currentVersion", AppInfo.Version,
                    "edition", AppInfo.Edition,
                    "editionName", AppInfo.EditionName,
                    "latestVersion", latest,
                    "hasUpdate", hasUpdate,
                    "assetName", assetName,
                    "assetSize", assetSize,
                    "downloadable", assetUrl.Length > 0,
                    "releaseUrl", releaseUrl,
                    "notes", notes
                ));
            }
            catch (WebException wex)
            {
                SendJson(req.Raw, 502, Msg("无法连接更新服务器，请检查网络后重试。（" + wex.Message + "）"));
            }
            catch (Exception ex)
            {
                SendJson(req.Raw, 502, Msg("检查更新失败：" + ex.Message));
            }
        }

        private void HandleUpdateDownload(HttpReq req)
        {
            Dictionary<string, object> info = null;
            lock (updateLock) { info = updateLatest; }
            if (info == null) throw new HubException(409, "请先检查更新");
            bool has = info.ContainsKey("hasUpdate") && info["hasUpdate"] is bool && (bool)info["hasUpdate"];
            string assetUrl = ToStr(info.ContainsKey("assetUrl") ? info["assetUrl"] : "");
            string assetName = ToStr(info.ContainsKey("assetName") ? info["assetName"] : "");
            if (!has) throw new HubException(409, "当前已是最新版本，无需更新");
            if (assetUrl.Length == 0) throw new HubException(409, "新版本暂未提供当前版本的安装包");
            string ver = ToStr(info.ContainsKey("version") ? info["version"] : "");
            lock (updateLock)
            {
                if (updatePhase == "downloading" || updatePhase == "ready" || updatePhase == "applying")
                {
                    SendJson(req.Raw, 200, D("ok", true, "already", true));
                    return;
                }
                updatePhase = "downloading";
                updateDownloaded = 0;
                updateTotal = info.ContainsKey("assetSize") ? ToLong(info["assetSize"]) : 0;
                updateError = "";
                updateVersionText = ver;
                updateAssetName = assetName;
                updateInstallerPath = "";
                updateMessage = "正在下载更新…";
            }
            Thread t = new Thread(delegate() { UpdateDownloadThread(assetUrl, assetName, ver); });
            t.IsBackground = true;
            t.Start();
            SendJson(req.Raw, 200, D("ok", true));
        }

        private void UpdateDownloadThread(string url, string assetName, string version)
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "offlineai-update");
            string finalPath = Path.Combine(tmpDir, "OffLineAI-" + AppInfo.Edition + "-" + version + "-" + assetName);
            string partPath = finalPath + ".download";
            try
            {
                Directory.CreateDirectory(tmpDir);
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch (Exception) { }
                HttpWebRequest hreq = (HttpWebRequest)WebRequest.Create(url);
                hreq.Method = "GET";
                hreq.UserAgent = "OffLineAI-Updater/" + AppInfo.Version;
                hreq.Timeout = 20000;
                hreq.ReadWriteTimeout = 30000;
                hreq.AllowAutoRedirect = true;
                using (HttpWebResponse resp = (HttpWebResponse)hreq.GetResponse())
                using (Stream rs = resp.GetResponseStream())
                using (FileStream fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long total = resp.ContentLength;
                    if (total > 0) { lock (updateLock) { updateTotal = total; } }
                    byte[] buf = new byte[64 * 1024];
                    long got = 0;
                    int n;
                    while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        got += n;
                        lock (updateLock) { updateDownloaded = got; }
                    }
                }
                try { if (File.Exists(finalPath)) File.Delete(finalPath); } catch (Exception) { }
                File.Move(partPath, finalPath);
                lock (updateLock)
                {
                    updateInstallerPath = finalPath;
                    updateDownloaded = updateTotal > 0 ? updateTotal : new FileInfo(finalPath).Length;
                    updatePhase = "ready";
                    updateMessage = "下载完成，正在启动安装程序…";
                }
            }
            catch (Exception ex)
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch (Exception) { }
                lock (updateLock)
                {
                    updatePhase = "error";
                    updateError = "下载更新失败：" + ex.Message;
                    updateMessage = "";
                }
            }
        }

        private Dictionary<string, object> BuildUpdateStatus()
        {
            lock (updateLock)
            {
                int percent = updateTotal > 0 ? (int)Math.Min(100, updateDownloaded * 100 / updateTotal) : 0;
                return D("ok", true, "phase", updatePhase, "downloaded", updateDownloaded, "total", updateTotal,
                    "percent", percent, "version", updateVersionText, "error", updateError,
                    "message", updateMessage, "assetName", updateAssetName);
            }
        }

        private void HandleUpdateApply(HttpReq req)
        {
            string installer = "";
            lock (updateLock)
            {
                if (updatePhase != "ready" || string.IsNullOrEmpty(updateInstallerPath) || !File.Exists(updateInstallerPath))
                    throw new HubException(409, "更新尚未下载完成");
                installer = updateInstallerPath;
                updatePhase = "applying";
                updateMessage = "正在安装更新…";
            }
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "offlineai-update");
                Directory.CreateDirectory(dir);
                string ps1 = Path.Combine(dir, "apply-update.ps1");
                string exePath = Path.Combine(appDir, "offline ai.exe");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Start-Sleep -Seconds 2");
                sb.AppendLine("try { Start-Process -FilePath '" + installer.Replace("'", "''") + "' -ArgumentList '/SILENT','/NORESTART' -Wait } catch { }");
                sb.AppendLine("try { Start-Process -FilePath '" + exePath.Replace("'", "''") + "' } catch { }");
                File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                lock (updateLock) { updatePhase = "ready"; updateError = "无法启动更新程序：" + ex.Message; }
                throw new HubException(500, "无法启动更新程序：" + ex.Message);
            }
            SendJson(req.Raw, 200, D("ok", true, "message", "正在安装更新，程序即将退出并重新启动"));
            Thread.Sleep(400);
            Action cb = ExitRequested;
            if (cb != null) { try { cb(); } catch (Exception) { } }
        }

        private void HandleAppExit(HttpReq req)
        {
            SendJson(req.Raw, 200, D("ok", true));
            Thread.Sleep(250);
            Action cb = ExitRequested;
            if (cb != null) { try { cb(); } catch (Exception) { } }
        }

        private void HandleAppRestart(HttpReq req)
        {
            string exe = "";
            try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch (Exception) { exe = Path.Combine(appDir, "offline ai.exe"); }
            int pid = Process.GetCurrentProcess().Id;
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "offlineai-restart");
                Directory.CreateDirectory(dir);
                string ps1 = Path.Combine(dir, "restart-" + Guid.NewGuid().ToString("N") + ".ps1");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
                sb.AppendLine("try { Wait-Process -Id " + pid + " -Timeout 15 } catch { }");
                sb.AppendLine("Start-Sleep -Milliseconds 300");
                sb.AppendLine("try { Start-Process -FilePath '" + exe.Replace("'", "''") + "' -WorkingDirectory '" + appDir.Replace("'", "''") + "' } catch { }");
                File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                throw new HubException(500, "无法启动重启：" + ex.Message);
            }
            SendJson(req.Raw, 200, D("ok", true));
            Thread.Sleep(250);
            Action cb = ExitRequested;
            if (cb != null) { try { cb(); } catch (Exception) { } }
        }

        /* ---------------- 插件文件管理 ---------------- */

        private string PluginFileNameFromReq(HttpReq req)
        {
            string name = "";
            string qv;
            if (req.Query.TryGetValue("name", out qv)) name = qv;
            if (string.IsNullOrEmpty(name))
            {
                string hv;
                if (req.Headers.TryGetValue("x-file-name", out hv))
                {
                    try { name = Uri.UnescapeDataString(hv); } catch (Exception) { name = hv; }
                }
            }
            return Path.GetFileName((name ?? "").Replace('\\', '/')).Trim();
        }

        private void HandlePluginImport(HttpReq req)
        {
            string name = PluginFileNameFromReq(req);
            if (name.Length == 0) name = "plugin.zip";
            Dictionary<string, object> plugin = pluginManager.ImportUpload(name, req.Reader, req.ContentLength);
            SendJson(req.Raw, 200, D("ok", true, "plugin", plugin));
        }

        private void HandlePluginGithub(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string repo = ToStr(body.ContainsKey("repo") ? body["repo"] : null).Trim();
            if (repo.Length == 0) throw new HubException(400, "请输入 GitHub 仓库名，例如 owner/repo");
            Dictionary<string, object> plugin = pluginManager.ImportGithub(repo);
            SendJson(req.Raw, 200, D("ok", true, "plugin", plugin));
        }

        private void HandlePluginDelete(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = ToStr(body.ContainsKey("id") ? body["id"] : null).Trim();
            if (id.Length == 0) throw new HubException(400, "缺少插件 ID");
            pluginManager.Delete(id);
            SendJson(req.Raw, 200, D("ok", true));
        }

        private void HandlePluginToggle(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = ToStr(body.ContainsKey("id") ? body["id"] : null).Trim();
            if (id.Length == 0) throw new HubException(400, "缺少插件 ID");
            bool enabled = true;
            if (body.ContainsKey("enabled") && body["enabled"] != null)
            {
                object raw = body["enabled"];
                if (raw is bool) enabled = (bool)raw;
                else if (string.Equals(ToStr(raw), "false", StringComparison.OrdinalIgnoreCase)) enabled = false;
            }
            Dictionary<string, object> plugin = pluginManager.Toggle(id, enabled);
            SendJson(req.Raw, 200, D("ok", true, "plugin", plugin));
        }

        /* ---------------- 硬件信息 ---------------- */

        private Dictionary<string, object> BuildSystemInfo()
        {
            double totalGb = 0, availGb = 0;
            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref mem))
                {
                    totalGb = Math.Round(mem.ullTotalPhys / 1073741824.0, 1);
                    availGb = Math.Round(mem.ullAvailPhys / 1073741824.0, 1);
                }
            }
            catch (Exception) { }
            string cpu = "";
            string gpu = "";
            double gpuGb = 0;
            string key = SystemFingerprint(totalGb);
            lock (sysCacheLock)
            {
                Dictionary<string, object> devices = LoadSysCacheDevices();
                object rawEntry;
                Dictionary<string, object> entry = devices.TryGetValue(key, out rawEntry) ? rawEntry as Dictionary<string, object> : null;
                bool hit = entry != null && entry.ContainsKey("cpuName") && entry.ContainsKey("gpuName") && entry.ContainsKey("gpuMemGB");
                if (hit)
                {
                    cpu = Convert.ToString(entry["cpuName"]) ?? "";
                    gpu = Convert.ToString(entry["gpuName"]) ?? "";
                    try { gpuGb = Convert.ToDouble(entry["gpuMemGB"], CultureInfo.InvariantCulture); } catch (Exception) { gpuGb = 0; }
                }
                else
                {
                    try { cpu = Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "")); }
                    catch (Exception) { }
                    cpu = (cpu ?? "").Trim();
                    ProbeGpu(out gpu, out gpuGb);
                    Dictionary<string, object> ne = new Dictionary<string, object>();
                    ne["cpuName"] = cpu;
                    ne["gpuName"] = gpu ?? "";
                    ne["gpuMemGB"] = gpuGb;
                    ne["cores"] = Environment.ProcessorCount;
                    ne["ramTotalGB"] = totalGb;
                    ne["cachedAt"] = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss");
                    devices[key] = ne;
                    SaveSysCacheDevices(devices);
                }
            }
            double diskGb = 0;
            try
            {
                string rootPath = Path.GetPathRoot(appDir);
                if (!string.IsNullOrEmpty(rootPath)) diskGb = Math.Round(new DriveInfo(rootPath).AvailableFreeSpace / 1073741824.0, 1);
            }
            catch (Exception) { }
            return D(
                "ok", true,
                "ramTotalGB", totalGb,
                "ramAvailGB", availGb,
                "cpuName", cpu ?? "",
                "cores", Environment.ProcessorCount,
                "gpuName", gpu ?? "",
                "gpuMemGB", gpuGb,
                "diskFreeGB", diskGb,
                "hubPort", port
            );
        }

        private void HandleMemory(HttpReq req)
        {
            double totalGb = 0, availGb = 0;
            int loadPct = -1;
            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref mem))
                {
                    totalGb = Math.Round(mem.ullTotalPhys / 1073741824.0, 2);
                    availGb = Math.Round(mem.ullAvailPhys / 1073741824.0, 2);
                    loadPct = (int)mem.dwMemoryLoad;
                }
            }
            catch (Exception) { }
            SendJson(req.Raw, 200, D("ok", true, "ramTotalGB", totalGb, "ramAvailGB", availGb, "ramUsedPct", loadPct));
        }

        private string ReadLogTail(string path, int maxBytes)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    bool cut = len > maxBytes;
                    if (cut) fs.Seek(len - maxBytes, SeekOrigin.Begin);
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        string text = sr.ReadToEnd();
                        if (cut) text = "……（仅保留末尾 " + (maxBytes / 1024) + " KB）\r\n" + text;
                        return text;
                    }
                }
            }
            catch (Exception ex) { return "（读取失败：" + ex.Message + "）"; }
        }

        private string BuildLogBundleText(out int fileCount)
        {
            string logsDir = Path.Combine(appDir, "logs");
            List<string> files = new List<string>();
            try
            {
                if (Directory.Exists(logsDir))
                {
                    foreach (string f in Directory.GetFiles(logsDir))
                    {
                        string ext = Path.GetExtension(f);
                        if (string.Equals(ext, ".log", StringComparison.OrdinalIgnoreCase)) files.Add(f);
                    }
                    files.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception) { }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("OffLineAI 日志");
            sb.AppendLine("版本：v" + AppInfo.Version + " · " + AppInfo.EditionName);
            sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("应用目录：" + appDir);
            foreach (string f in files)
            {
                try
                {
                    FileInfo fi = new FileInfo(f);
                    sb.AppendLine();
                    sb.AppendLine("===== " + fi.Name + "（" + fi.Length + " 字节，" + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") + "） =====");
                    sb.AppendLine(ReadLogTail(f, 512 * 1024));
                }
                catch (Exception ex) { sb.AppendLine("（读取 " + Path.GetFileName(f) + " 失败：" + ex.Message + "）"); }
            }
            if (files.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("（暂无日志文件）");
            }
            fileCount = files.Count;
            return sb.ToString();
        }

        private void HandleLogsPreview(HttpReq req)
        {
            int fileCount;
            string content = BuildLogBundleText(out fileCount);
            SendJson(req.Raw, 200, D("ok", true, "content", content, "fileCount", fileCount));
        }

        private void HandleLogsExport(HttpReq req)
        {
            string logsDir = Path.Combine(appDir, "logs");
            int fileCount;
            string content = BuildLogBundleText(out fileCount);
            string dir = "";
            try { dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch (Exception) { }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = logsDir;
            Directory.CreateDirectory(dir);
            string baseName = "OffLineAI-日志-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string target = Path.Combine(dir, baseName + ".txt");
            int n = 2;
            while (File.Exists(target)) { target = Path.Combine(dir, baseName + "-" + n + ".txt"); n++; }
            File.WriteAllText(target, content, new UTF8Encoding(true));
            lock (logExportLock) { lastLogExportPath = target; }
            SendJson(req.Raw, 200, D("ok", true, "path", target, "fileName", Path.GetFileName(target), "dir", dir, "fileCount", fileCount));
        }

        private void HandleLogsReveal(HttpReq req)
        {
            string path;
            lock (logExportLock) { path = lastLogExportPath; }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new HubException(400, "请先导出日志");
            try
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex) { throw new HubException(500, "打开文件夹失败：" + ex.Message); }
            SendJson(req.Raw, 200, D("ok", true));
        }

        private void HandleDefaultModelGet(HttpReq req)
        {
            string kind = "", id = "", source = "";
            lock (panelLock)
            {
                string panelPath = Path.Combine(appDir, "panel.json");
                if (File.Exists(panelPath))
                {
                    try
                    {
                        Dictionary<string, object> p = js.DeserializeObject(File.ReadAllText(panelPath, Encoding.UTF8)) as Dictionary<string, object>;
                        if (p != null)
                        {
                            kind = ToStr(p.ContainsKey("kind") ? p["kind"] : null).Trim().ToLowerInvariant();
                            id = ToStr(p.ContainsKey("id") ? p["id"] : null).Trim();
                            if ((kind == "local" || kind == "cloud") && id.Length > 0) source = "panel";
                            else { kind = ""; id = ""; }
                        }
                    }
                    catch (Exception) { kind = ""; id = ""; }
                }
                if (source.Length == 0)
                {
                    try
                    {
                        string cp = Path.Combine(appDir, "config.json");
                        if (File.Exists(cp))
                        {
                            Dictionary<string, object> cj = js.DeserializeObject(File.ReadAllText(cp, Encoding.UTF8)) as Dictionary<string, object>;
                            string model = cj != null && cj.ContainsKey("model") ? ToStr(cj["model"]).Trim() : "";
                            if (model.Length > 0)
                            {
                                kind = "local";
                                id = Path.GetFileNameWithoutExtension(model);
                                source = "config";
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }
            SendJson(req.Raw, 200, D("ok", true, "kind", kind, "id", id, "source", source));
        }

        private void HandleDefaultModelSave(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string kind = ToStr(body.ContainsKey("kind") ? body["kind"] : null).Trim().ToLowerInvariant();
            string id = ToStr(body.ContainsKey("id") ? body["id"] : null).Trim();
            if (kind != "local" && kind != "cloud") throw new HubException(400, "模型类型无效");
            if (id.Length == 0) throw new HubException(400, "请选择模型");
            string canonicalId = "";
            if (kind == "local")
            {
                Dictionary<string, object> info = BuildModelsInfo();
                IEnumerable arr = info.ContainsKey("models") ? info["models"] as IEnumerable : null;
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> m = o as Dictionary<string, object>;
                        if (m == null) continue;
                        string mid = ToStr(m.ContainsKey("id") ? m["id"] : null);
                        bool downloaded = m.ContainsKey("downloaded") && m["downloaded"] is bool && (bool)m["downloaded"];
                        if (downloaded && string.Equals(mid, id, StringComparison.OrdinalIgnoreCase)) { canonicalId = mid; break; }
                    }
                }
                if (canonicalId.Length == 0) throw new HubException(400, "所选离线模型尚未安装");
            }
            else
            {
                lock (cloudLock)
                {
                    foreach (Dictionary<string, object> p in LoadCloudUnlocked())
                    {
                        string pid = ToStr(p.ContainsKey("id") ? p["id"] : null);
                        if (string.Equals(pid, id, StringComparison.OrdinalIgnoreCase)) { canonicalId = pid; break; }
                    }
                }
                if (canonicalId.Length == 0) throw new HubException(400, "所选在线服务商不存在");
            }
            lock (panelLock)
            {
                Dictionary<string, object> outObj = new Dictionary<string, object>();
                string panelPath = Path.Combine(appDir, "panel.json");
                try
                {
                    if (File.Exists(panelPath))
                    {
                        Dictionary<string, object> old = js.DeserializeObject(File.ReadAllText(panelPath, Encoding.UTF8)) as Dictionary<string, object>;
                        if (old != null) outObj = old;
                    }
                }
                catch (Exception) { }
                outObj.Remove("openWeb");
                outObj["kind"] = kind;
                outObj["id"] = canonicalId;
                string tmp = panelPath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(outObj), new UTF8Encoding(false));
                if (File.Exists(panelPath)) File.Delete(panelPath);
                File.Move(tmp, panelPath);
            }
            SendJson(req.Raw, 200, D("ok", true, "kind", kind, "id", canonicalId));
        }

        private string SysCachePath()
        {
            return Path.Combine(Path.Combine(appDir, "cache"), "system-cache.json");
        }

        private static string SystemFingerprint(double totalGb)
        {
            string guid = "";
            try { guid = Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", "")) ?? ""; }
            catch (Exception) { }
            if (guid.Length == 0)
            {
                try { guid = Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Cryptography", "MachineGuid", "")) ?? ""; }
                catch (Exception) { }
            }
            if (guid.Length == 0)
            {
                try { guid = Path.GetPathRoot(Environment.SystemDirectory ?? "C:\\") ?? "C"; }
                catch (Exception) { }
            }
            string raw = guid + "|" + Environment.MachineName + "|" + Environment.ProcessorCount.ToString() + "|" + totalGb.ToString("0.0", CultureInfo.InvariantCulture);
            try
            {
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                    StringBuilder sb = new StringBuilder(h.Length * 2);
                    for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch (Exception) { return raw.GetHashCode().ToString("x8"); }
        }

        private Dictionary<string, object> LoadSysCacheDevices()
        {
            try
            {
                string path = SysCachePath();
                if (!File.Exists(path)) return new Dictionary<string, object>();
                Dictionary<string, object> root = js.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                if (root != null && root.ContainsKey("devices"))
                {
                    Dictionary<string, object> devices = root["devices"] as Dictionary<string, object>;
                    if (devices != null) return devices;
                }
            }
            catch (Exception) { }
            return new Dictionary<string, object>();
        }

        private void SaveSysCacheDevices(Dictionary<string, object> devices)
        {
            try
            {
                string dir = Path.Combine(appDir, "cache");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["version"] = 1;
                root["devices"] = devices;
                string path = SysCachePath();
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, js.Serialize(root), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception) { }
        }

        private static void ProbeGpu(out string gpu, out double gpuGb)
        {
            gpu = "";
            gpuGb = 0;
            try
            {
                // NVIDIA 显卡优先用 nvidia-smi 读取真实显存（WMI AdapterRAM 对 4GB 以上显卡会截断）。
                ProcessStartInfo psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=name,memory.total --format=csv,noheader,nounits");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process np = Process.Start(psi))
                {
                    if (np != null)
                    {
                        string line = np.StandardOutput.ReadLine();
                        if (!np.WaitForExit(1500)) { try { np.Kill(); } catch (Exception) { } }
                        if (!string.IsNullOrEmpty(line))
                        {
                            string[] parts = line.Split(',');
                            double mb;
                            if (parts.Length >= 2 && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mb) && mb > 0)
                            {
                                gpu = parts[0].Trim();
                                gpuGb = Math.Round(mb / 1024.0, 1);
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
            if (gpuGb <= 0)
            {
                try
                {
                    using (ManagementObjectSearcher gs = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController"))
                    {
                        foreach (ManagementObject mo in gs.Get())
                        {
                            string nm = Convert.ToString(mo["Name"]) ?? "";
                            nm = nm.Trim();
                            if (nm.Length == 0 || nm.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double bytes = 0;
                            try { bytes = Convert.ToDouble(mo["AdapterRAM"]); } catch (Exception) { }
                            double g = bytes > 0 ? Math.Round(bytes / 1073741824.0, 1) : 0;
                            if (gpu.Length == 0 || g > gpuGb) { gpu = nm; gpuGb = g; }
                        }
                    }
                }
                catch (Exception) { }
            }
        }

        /* ---------------- 模型目录 ---------------- */

        private List<Dictionary<string, object>> LoadCatalog()
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            if (!File.Exists(catalogPath)) return list;
            try
            {
                string txt = File.ReadAllText(catalogPath, Encoding.UTF8);
                Dictionary<string, object> root = js.DeserializeObject(txt) as Dictionary<string, object>;
                if (root == null) return list;
                object[] arr = root.ContainsKey("models") ? root["models"] as object[] : null;
                if (arr == null) return list;
                foreach (object o in arr)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    if (e != null) list.Add(e);
                }
            }
            catch (Exception) { }
            return list;
        }

        private Dictionary<string, object> DownloadSnapshot(DownloadJob job)
        {
            lock (job)
            {
                double percent = 0;
                if (job.Total > 0) percent = Math.Round(job.Received * 100.0 / job.Total, 1);
                if (percent > 100) percent = 100;
                return D(
                    "running", job.Running,
                    "done", job.Done,
                    "received", job.Received,
                    "total", job.Total,
                    "percent", percent,
                    "speedMB", Math.Round(job.Speed / 1048576.0, 2),
                    "error", job.Error ?? ""
                );
            }
        }

        private Dictionary<string, object> BuildModelsInfo()
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<Dictionary<string, object>> catalog = LoadCatalog();
            foreach (Dictionary<string, object> raw in catalog)
            {
                Dictionary<string, object> e = new Dictionary<string, object>(raw, StringComparer.OrdinalIgnoreCase);
                string file = SafeFile(e, "file");
                if (file.Length == 0) continue;
                known.Add(file);
                string id = Path.GetFileNameWithoutExtension(file);
                string full = Path.Combine(modelsDir, file);
                bool downloaded = File.Exists(full);
                long size = ToLong(e.ContainsKey("sizeBytes") ? e["sizeBytes"] : null);
                if (downloaded)
                {
                    try { size = new FileInfo(full).Length; } catch (Exception) { }
                }
                e["id"] = id;
                e["file"] = file;
                e["downloaded"] = downloaded;
                e["sizeBytes"] = size;
                e["local"] = false;
                DownloadJob job;
                if (downloads.TryGetValue(file, out job))
                {
                    e["download"] = DownloadSnapshot(job);
                }
                result.Add(e);
            }
            if (Directory.Exists(modelsDir))
            {
                List<string> locals = new List<string>();
                try
                {
                    foreach (string f in Directory.GetFiles(modelsDir, "*.gguf", SearchOption.TopDirectoryOnly))
                    {
                        string fn = Path.GetFileName(f);
                        if (!known.Contains(fn)) locals.Add(f);
                    }
                }
                catch (Exception) { }
                locals.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string f in locals)
                {
                    string fn = Path.GetFileName(f);
                    long size = 0;
                    try { size = new FileInfo(f).Length; } catch (Exception) { }
                    double sizeGb = size / 1073741824.0;
                    int minRam = (int)Math.Ceiling(sizeGb * 1.5 + 0.5);
                    if (minRam < 2) minRam = 2;
                    string quant = GuessQuant(fn);
                    Dictionary<string, object> e = D(
                        "id", Path.GetFileNameWithoutExtension(fn),
                        "file", fn,
                        "name", Path.GetFileNameWithoutExtension(fn),
                        "tag", "本地",
                        "tier", "local",
                        "desc", "本地导入的 GGUF 模型。",
                        "params", "—",
                        "quant", quant,
                        "sizeBytes", size,
                        "minRamGB", minRam,
                        "recRamGB", minRam + 2,
                        "ctx", 4096,
                        "license", "—",
                        "source", "本地导入",
                        "url", "",
                        "downloaded", true,
                        "local", true
                    );
                    DownloadJob job;
                    if (downloads.TryGetValue(fn, out job)) e["download"] = DownloadSnapshot(job);
                    result.Add(e);
                }
            }
            return D("ok", true, "models", result, "hubPort", port);
        }

        private string GuessQuant(string name)
        {
            string s = name.ToUpperInvariant();
            string[] keys = new string[] { "Q8_K", "Q6_K", "Q5_K_M", "Q5_K_S", "Q5_0", "Q4_K_M", "Q4_K_S", "Q4_0", "Q3_K_M", "Q3_K_S", "Q2_K", "IQ4_XS", "IQ3_XXS", "F16", "BF16", "F32" };
            foreach (string k in keys) { if (s.Contains(k)) return k; }
            return "GGUF";
        }

        private string SafeFile(Dictionary<string, object> e, string key)
        {
            string file = ToStr(e.ContainsKey(key) ? e[key] : null).Trim();
            file = Path.GetFileName(file.Replace('\\', '/'));
            if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
            return file;
        }

        /* ---------------- 下载 ---------------- */

        private void HandleDownloadStart(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string file = Path.GetFileName(ToStr(body.ContainsKey("file") ? body["file"] : null).Trim());
            if (file.Length == 0) throw new HubException(400, "缺少模型文件名");
            Dictionary<string, object> entry = null;
            foreach (Dictionary<string, object> e in LoadCatalog())
            {
                if (string.Equals(SafeFile(e, "file"), file, StringComparison.OrdinalIgnoreCase)) { entry = e; break; }
            }
            if (entry == null) throw new HubException(404, "目录中没有这个模型");
            string url = ToStr(entry.ContainsKey("url") ? entry["url"] : null).Trim();
            if (url.Length == 0) throw new HubException(400, "这个模型没有下载地址");
            string full = Path.Combine(modelsDir, file);
            if (File.Exists(full)) { SendJson(req.Raw, 200, D("ok", true, "already", true)); return; }
            DownloadJob existing;
            if (downloads.TryGetValue(file, out existing))
            {
                lock (existing) { if (existing.Running) { SendJson(req.Raw, 200, D("ok", true)); return; } }
            }
            if (!Directory.Exists(modelsDir)) Directory.CreateDirectory(modelsDir);
            DownloadJob job = new DownloadJob();
            job.File = file;
            job.Url = url;
            job.Total = ToLong(entry.ContainsKey("sizeBytes") ? entry["sizeBytes"] : null);
            downloads[file] = job;
            Thread t = new Thread(delegate() { RunDownload(job); });
            t.IsBackground = true;
            t.Name = "download-" + file;
            t.Start();
            SendJson(req.Raw, 200, D("ok", true));
        }

        private void HandleDownloadCancel(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string file = Path.GetFileName(ToStr(body.ContainsKey("file") ? body["file"] : null).Trim());
            DownloadJob job;
            if (file.Length > 0 && downloads.TryGetValue(file, out job))
            {
                lock (job) { if (job.Running) job.Cancel = true; }
            }
            SendJson(req.Raw, 200, D("ok", true));
        }

        private void RunDownload(DownloadJob job)
        {
            string part = Path.Combine(modelsDir, job.File + ".download");
            try
            {
                lock (job) { job.Running = true; job.Error = ""; job.Done = false; }
                long existing = 0;
                if (File.Exists(part)) existing = new FileInfo(part).Length;
                if (job.Total > 0 && existing > job.Total) { File.Delete(part); existing = 0; }

                HttpWebResponse resp = OpenDownloadResponse(job.Url, existing);
                if (existing > 0 && resp.StatusCode != HttpStatusCode.PartialContent)
                {
                    resp.Close();
                    existing = 0;
                    resp = OpenDownloadResponse(job.Url, 0);
                }
                if (resp.StatusCode != HttpStatusCode.OK && resp.StatusCode != HttpStatusCode.PartialContent)
                {
                    resp.Close();
                    throw new Exception("下载服务器返回 HTTP " + (int)resp.StatusCode);
                }
                long total = job.Total;
                if (total <= 0 && resp.ContentLength > 0) total = existing + resp.ContentLength;
                lock (job)
                {
                    job.Received = existing;
                    job.Total = total;
                    job.Speed = 0;
                    job.LastRec = existing;
                    job.LastTime = DateTime.UtcNow;
                }
                using (resp)
                using (Stream net = resp.GetResponseStream())
                using (FileStream fs = new FileStream(part, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 262144))
                {
                    byte[] buf = new byte[262144];
                    int n;
                    long lastFlush = 0;
                    while ((n = net.Read(buf, 0, buf.Length)) > 0)
                    {
                        lock (job) { if (job.Cancel) throw new Exception("已取消"); }
                        fs.Write(buf, 0, n);
                        long rec = fs.Position;
                        DateTime now = DateTime.UtcNow;
                        if ((now - job.LastTime).TotalMilliseconds >= 350)
                        {
                            double secs = (now - job.LastTime).TotalSeconds;
                            if (secs <= 0) secs = 0.001;
                            lock (job)
                            {
                                job.Speed = (rec - job.LastRec) / secs;
                                job.Received = rec;
                                if (job.Total > 0 && rec > job.Total) job.Total = rec;
                                job.LastRec = rec;
                                job.LastTime = now;
                            }
                        }
                        lastFlush = rec;
                    }
                    fs.Flush();
                    lock (job) { job.Received = lastFlush; }
                }
                long actual = new FileInfo(part).Length;
                if (job.Total > 0 && actual != job.Total)
                {
                    throw new Exception("文件不完整（" + actual + " / " + job.Total + " 字节）");
                }
                string final = Path.Combine(modelsDir, job.File);
                if (File.Exists(final)) File.Delete(final);
                File.Move(part, final);
                lock (job)
                {
                    job.Received = actual;
                    job.Total = actual;
                    job.Speed = 0;
                    job.Done = true;
                    job.Running = false;
                    job.Error = "";
                }
            }
            catch (Exception ex)
            {
                lock (job)
                {
                    bool cancelled;
                    try { cancelled = job.Cancel; } catch (Exception) { cancelled = false; }
                    job.Running = false;
                    job.Done = false;
                    job.Speed = 0;
                    job.Error = cancelled ? "已取消" : ex.Message;
                }
            }
        }

        private HttpWebResponse OpenDownloadResponse(string url, long startAt)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "offline-ai/2.0";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AutomaticDecompression = DecompressionMethods.None;
            if (startAt > 0) req.AddRange(startAt);
            return (HttpWebResponse)req.GetResponse();
        }

        /* ---------------- 导入模型 ---------------- */

        private void HandleImport(HttpReq req)
        {
            if (req.ContentLength <= 4) throw new HubException(400, "模型文件为空");
            string name = "";
            string qv;
            if (req.Query.TryGetValue("name", out qv)) name = qv;
            if (string.IsNullOrEmpty(name))
            {
                string hv;
                if (req.Headers.TryGetValue("x-file-name", out hv))
                {
                    try { name = Uri.UnescapeDataString(hv); } catch (Exception) { name = hv; }
                }
            }
            name = Path.GetFileName((name ?? "").Replace('\\', '/')).Trim();
            if (name.Length == 0) name = "imported-model.gguf";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (!name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) name += ".gguf";
            if (!Directory.Exists(modelsDir)) Directory.CreateDirectory(modelsDir);
            string target = Path.Combine(modelsDir, name);
            if (File.Exists(target))
            {
                string baseName = Path.GetFileNameWithoutExtension(name);
                string ext = Path.GetExtension(name);
                for (int i = 2; i < 1000; i++)
                {
                    string cand = Path.Combine(modelsDir, baseName + "_" + i + ext);
                    if (!File.Exists(cand)) { target = cand; break; }
                }
            }
            string tmp = Path.Combine(modelsDir, ".import-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                long remaining = req.ContentLength;
                long received = 0;
                byte[] buf = new byte[131072];
                byte[] magic = new byte[4];
                int magicLen = 0;
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 262144))
                {
                    while (remaining > 0)
                    {
                        int want = (int)Math.Min(buf.Length, remaining);
                        int n = req.Reader.Read(buf, 0, want);
                        if (n <= 0) break;
                        if (magicLen < 4)
                        {
                            int copy = Math.Min(4 - magicLen, n);
                            Buffer.BlockCopy(buf, 0, magic, magicLen, copy);
                            magicLen += copy;
                        }
                        fs.Write(buf, 0, n);
                        remaining -= n;
                        received += n;
                    }
                    fs.Flush();
                }
                if (received != req.ContentLength) throw new HubException(400, "上传未完成，请重试");
                ValidateGgufFile(tmp);
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
                string id = Path.GetFileNameWithoutExtension(target);
                SendJson(req.Raw, 200, D("ok", true, "file", Path.GetFileName(target), "id", id));
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                throw;
            }
        }

        /* ---------------- GGUF 文件头校验 ---------------- */

        private const long MIN_GGUF_BYTES = 1024L * 1024L;
        private const long MAX_GGUF_TENSORS = 500000L;
        private const long MAX_GGUF_META = 200000L;
        private const long MAX_GGUF_KEY_BYTES = 1024L * 1024L;

        private sealed class GgufCursor
        {
            private readonly Stream stream;
            private readonly long size;

            public GgufCursor(Stream stream, long size)
            {
                this.stream = stream;
                this.size = size;
            }

            public long Position { get { return stream.Position; } }

            public long Remaining { get { return size - stream.Position; } }

            public int ReadByteExact()
            {
                int b = stream.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                return b;
            }

            public byte[] ReadBytesExact(int count)
            {
                if (count < 0 || count > size - stream.Position) throw new EndOfStreamException();
                byte[] buffer = new byte[count];
                int read = 0;
                while (read < count)
                {
                    int n = stream.Read(buffer, read, count - read);
                    if (n <= 0) throw new EndOfStreamException();
                    read += n;
                }
                return buffer;
            }

            public long ReadU32()
            {
                uint value = (uint)ReadByteExact();
                value |= ((uint)ReadByteExact()) << 8;
                value |= ((uint)ReadByteExact()) << 16;
                value |= ((uint)ReadByteExact()) << 24;
                return (long)value;
            }

            public long ReadU64()
            {
                long lo = ReadU32();
                long hi = ReadU32();
                if (hi > 0x7fffffffL) throw new IOException("uint64 too large");
                return (hi * 4294967296L) + lo;
            }

            public void Skip(long count)
            {
                if (count < 0 || count > size - stream.Position) throw new EndOfStreamException();
                stream.Seek(count, SeekOrigin.Current);
            }
        }

        private static void ValidateGgufFile(string path)
        {
            long size = new FileInfo(path).Length;
            if (size < MIN_GGUF_BYTES)
            {
                throw new HubException(400, "不是有效的 GGUF 模型文件：文件过小，可能未下载完整");
            }
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
                {
                    GgufCursor cur = new GgufCursor(fs, size);
                    byte[] magic = cur.ReadBytesExact(4);
                    if (magic[0] != 0x47 || magic[1] != 0x47 || magic[2] != 0x55 || magic[3] != 0x46)
                    {
                        throw new HubException(400, "不是有效的 GGUF 模型文件：缺少 GGUF 文件头");
                    }
                    long version = cur.ReadU32();
                    if (version != 2 && version != 3)
                    {
                        throw new HubException(400, "不是有效的 GGUF 模型文件：GGUF 版本不受支持");
                    }
                    long tensorCount = cur.ReadU64();
                    long metaCount = cur.ReadU64();
                    if (tensorCount <= 0) throw new HubException(400, "不是有效的 GGUF 模型文件：不包含模型张量");
                    if (tensorCount > MAX_GGUF_TENSORS || metaCount < 0 || metaCount > MAX_GGUF_META)
                    {
                        throw new HubException(400, "不是有效的 GGUF 模型文件：文件头数据异常");
                    }
                    long alignment = 0;
                    for (long i = 0; i < metaCount; i++)
                    {
                        long keyLen = cur.ReadU64();
                        if (keyLen <= 0 || keyLen > MAX_GGUF_KEY_BYTES) throw new HubException(400, "不是有效的 GGUF 模型文件：元数据损坏");
                        string key = Encoding.UTF8.GetString(cur.ReadBytesExact((int)keyLen));
                        long type = cur.ReadU32();
                        if ((type == 4 || type == 10) && key == "general.alignment")
                        {
                            alignment = (type == 4) ? cur.ReadU32() : cur.ReadU64();
                        }
                        else
                        {
                            SkipGgufValue(cur, type, 0);
                        }
                    }
                    long maxTensorOffset = 0;
                    for (long i = 0; i < tensorCount; i++)
                    {
                        long nameLen = cur.ReadU64();
                        if (nameLen <= 0 || nameLen > MAX_GGUF_KEY_BYTES) throw new HubException(400, "不是有效的 GGUF 模型文件：张量信息损坏");
                        cur.Skip(nameLen);
                        long nDims = cur.ReadU32();
                        if (nDims <= 0 || nDims > 8) throw new HubException(400, "不是有效的 GGUF 模型文件：张量维度异常");
                        for (long d = 0; d < nDims; d++) cur.ReadU64();
                        cur.ReadU32();
                        long offset = cur.ReadU64();
                        if (offset > maxTensorOffset) maxTensorOffset = offset;
                    }
                    long headerEnd = cur.Position;
                    if (headerEnd <= 0 || headerEnd >= size) throw new HubException(400, "不是有效的 GGUF 模型文件：文件头不完整");
                    if (alignment < 1 || alignment > 65536 || (alignment & (alignment - 1)) != 0) alignment = 32;
                    long dataStart = ((headerEnd + alignment - 1) / alignment) * alignment;
                    if (dataStart >= size) throw new HubException(400, "不是有效的 GGUF 模型文件：缺少模型数据");
                    if (maxTensorOffset >= size - dataStart) throw new HubException(400, "不是有效的 GGUF 模型文件：模型数据不完整");
                }
            }
            catch (HubException)
            {
                throw;
            }
            catch (EndOfStreamException)
            {
                throw new HubException(400, "不是有效的 GGUF 模型文件：文件头不完整");
            }
            catch (Exception)
            {
                throw new HubException(400, "不是有效的 GGUF 模型文件");
            }
        }

        private static void SkipGgufBytes(GgufCursor cur, long count)
        {
            cur.Skip(count);
        }

        private static void SkipGgufValue(GgufCursor cur, long type, int depth)
        {
            if (depth > 8) throw new IOException("array nesting too deep");
            if (type == 0 || type == 1 || type == 7) { cur.Skip(1); return; }
            if (type == 2 || type == 3) { cur.Skip(2); return; }
            if (type == 4 || type == 5 || type == 6) { cur.Skip(4); return; }
            if (type == 10 || type == 11 || type == 12) { cur.Skip(8); return; }
            if (type == 8)
            {
                long len = cur.ReadU64();
                cur.Skip(len);
                return;
            }
            if (type == 9)
            {
                long elemType = cur.ReadU32();
                long count = cur.ReadU64();
                long elemSize = 0;
                if (elemType == 0 || elemType == 1 || elemType == 7) elemSize = 1;
                else if (elemType == 2 || elemType == 3) elemSize = 2;
                else if (elemType == 4 || elemType == 5 || elemType == 6) elemSize = 4;
                else if (elemType == 10 || elemType == 11 || elemType == 12) elemSize = 8;
                if (elemSize > 0)
                {
                    if (count > cur.Remaining / elemSize) throw new EndOfStreamException();
                    cur.Skip(count * elemSize);
                    return;
                }
                if (elemType != 8 && elemType != 9) throw new IOException("bad array type");
                if (count > cur.Remaining / 8 + 1) throw new EndOfStreamException();
                for (long i = 0; i < count; i++) SkipGgufValue(cur, elemType, depth + 1);
                return;
            }
            throw new IOException("bad value type");
        }

        /* ---------------- 云端服务商 ---------------- */

        private List<Dictionary<string, object>> LoadCloudUnlocked()
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            if (!File.Exists(cloudPath)) return list;
            try
            {
                string txt = File.ReadAllText(cloudPath, Encoding.UTF8);
                Dictionary<string, object> root = js.DeserializeObject(txt) as Dictionary<string, object>;
                if (root == null) return list;
                object[] arr = root.ContainsKey("providers") ? root["providers"] as object[] : null;
                if (arr == null) return list;
                foreach (object o in arr)
                {
                    Dictionary<string, object> p = o as Dictionary<string, object>;
                    if (p != null) list.Add(p);
                }
            }
            catch (Exception) { }
            return list;
        }

        private void SaveCloudUnlocked(List<Dictionary<string, object>> list)
        {
            Dictionary<string, object> root = D("providers", list.ToArray());
            string tmp = cloudPath + ".tmp";
            File.WriteAllText(tmp, js.Serialize(root), new UTF8Encoding(false));
            if (File.Exists(cloudPath)) File.Delete(cloudPath);
            File.Move(tmp, cloudPath);
        }

        private List<Dictionary<string, object>> SanitizeProviders(List<Dictionary<string, object>> list)
        {
            List<Dictionary<string, object>> outList = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> p in list)
            {
                string key = ToStr(p.ContainsKey("apiKey") ? p["apiKey"] : null);
                string masked = "";
                if (key.Length > 0)
                {
                    if (key.Length <= 4) masked = "••••";
                    else masked = "••••" + key.Substring(key.Length - 4);
                }
                outList.Add(D(
                    "id", ToStr(p.ContainsKey("id") ? p["id"] : null),
                    "name", ToStr(p.ContainsKey("name") ? p["name"] : null),
                    "baseUrl", ToStr(p.ContainsKey("baseUrl") ? p["baseUrl"] : null),
                    "model", ToStr(p.ContainsKey("model") ? p["model"] : null),
                    "ctx", ToLong(p.ContainsKey("ctx") ? p["ctx"] : null),
                    "hasKey", key.Length > 0,
                    "keyMasked", masked
                ));
            }
            return outList;
        }

        private void HandleCloudSave(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string action = ToStr(body.ContainsKey("action") ? body["action"] : null);
            lock (cloudLock)
            {
                List<Dictionary<string, object>> list = LoadCloudUnlocked();
                if (action == "delete")
                {
                    string id = ToStr(body.ContainsKey("id") ? body["id"] : null);
                    List<Dictionary<string, object>> next = new List<Dictionary<string, object>>();
                    foreach (Dictionary<string, object> p in list)
                    {
                        if (!string.Equals(ToStr(p.ContainsKey("id") ? p["id"] : null), id, StringComparison.Ordinal)) next.Add(p);
                    }
                    list = next;
                    SaveCloudUnlocked(list);
                }
                else if (action == "add")
                {
                    string name = ToStr(body.ContainsKey("name") ? body["name"] : null).Trim();
                    string baseUrl = ToStr(body.ContainsKey("baseUrl") ? body["baseUrl"] : null).Trim();
                    string apiKey = ToStr(body.ContainsKey("apiKey") ? body["apiKey"] : null).Trim();
                    string model = ToStr(body.ContainsKey("model") ? body["model"] : null).Trim();
                    int ctx = (int)ToLong(body.ContainsKey("ctx") ? body["ctx"] : null);
                    if (baseUrl.Length == 0) throw new HubException(400, "请填写 API 地址");
                    if (!baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new HubException(400, "API 地址需以 http:// 或 https:// 开头");
                    baseUrl = baseUrl.TrimEnd('/');
                    if (model.Length == 0) throw new HubException(400, "请填写模型名称");
                    if (name.Length == 0)
                    {
                        try { name = new Uri(baseUrl).Host; } catch (Exception) { name = "在线模型"; }
                    }
                    Dictionary<string, object> p = D(
                        "id", Guid.NewGuid().ToString("N").Substring(0, 12),
                        "name", name,
                        "baseUrl", baseUrl,
                        "apiKey", apiKey,
                        "model", model,
                        "ctx", ctx < 0 ? 0 : ctx
                    );
                    list.Add(p);
                    SaveCloudUnlocked(list);
                }
                else
                {
                    throw new HubException(400, "未知操作");
                }
                SendJson(req.Raw, 200, D("ok", true, "providers", SanitizeProviders(list)));
            }
        }

        private void HandleCloudChat(HttpReq req)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = ToStr(body.ContainsKey("id") ? body["id"] : null);
            Dictionary<string, object> provider = null;
            lock (cloudLock)
            {
                foreach (Dictionary<string, object> p in LoadCloudUnlocked())
                {
                    if (string.Equals(ToStr(p.ContainsKey("id") ? p["id"] : null), id, StringComparison.Ordinal)) { provider = p; break; }
                }
            }
            if (provider == null) throw new HubException(404, "未找到这个在线服务商，请重新添加");

            string baseUrl = ToStr(provider.ContainsKey("baseUrl") ? provider["baseUrl"] : null).TrimEnd('/');
            string apiKey = ToStr(provider.ContainsKey("apiKey") ? provider["apiKey"] : null);
            string model = ToStr(provider.ContainsKey("model") ? provider["model"] : null);
            string url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + "/chat/completions";

            List<object> msgs = new List<object>();
            object[] rawMsgs = body.ContainsKey("messages") ? body["messages"] as object[] : null;
            if (rawMsgs != null)
            {
                foreach (object o in rawMsgs)
                {
                    Dictionary<string, object> md = o as Dictionary<string, object>;
                    if (md == null) continue;
                    string role = ToStr(md.ContainsKey("role") ? md["role"] : null);
                    string content = ToStr(md.ContainsKey("content") ? md["content"] : null);
                    if (role.Length == 0) continue;
                    msgs.Add(D("role", role, "content", content));
                }
            }
            if (msgs.Count == 0) throw new HubException(400, "消息为空");

            double temperature = ToDouble(body.ContainsKey("temperature") ? body["temperature"] : null, 0.7);
            double topP = ToDouble(body.ContainsKey("top_p") ? body["top_p"] : null, 0.9);
            int maxTokens = (int)ToLong(body.ContainsKey("max_tokens") ? body["max_tokens"] : null);
            if (maxTokens <= 0) maxTokens = 1024;
            Dictionary<string, object> payload = D(
                "model", model,
                "messages", msgs.ToArray(),
                "stream", true,
                "temperature", temperature,
                "top_p", topP,
                "max_tokens", maxTokens
            );
            bool withUsage = true;
            object rawInclude = body.ContainsKey("include_usage") ? body["include_usage"] : null;
            if (rawInclude is bool && !(bool)rawInclude) withUsage = false;

            bool headersSent = false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (withUsage) payload["stream_options"] = D("include_usage", true);
                else payload.Remove("stream_options");
                byte[] reqBytes = Encoding.UTF8.GetBytes(js.Serialize(payload));
                HttpWebRequest hreq = null;
                headersSent = false;
                try
                {
                    hreq = (HttpWebRequest)WebRequest.Create(url);
                    hreq.Method = "POST";
                    hreq.ContentType = "application/json";
                    hreq.Accept = "text/event-stream";
                    hreq.UserAgent = "offline-ai/2.0";
                    hreq.Timeout = 300000;
                    hreq.ReadWriteTimeout = 300000;
                    hreq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    if (apiKey.Length > 0) hreq.Headers["Authorization"] = "Bearer " + apiKey;
                    hreq.ContentLength = reqBytes.Length;
                    using (Stream rs = hreq.GetRequestStream()) rs.Write(reqBytes, 0, reqBytes.Length);
                    using (HttpWebResponse hresp = (HttpWebResponse)hreq.GetResponse())
                    {
                        SendStreamHeaders(req.Raw, "text/event-stream; charset=utf-8");
                        headersSent = true;
                        using (Stream src = hresp.GetResponseStream())
                        {
                            byte[] buf = new byte[4096];
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                req.Raw.Write(buf, 0, n);
                                req.Raw.Flush();
                            }
                        }
                    }
                    break;
                }
                catch (WebException we)
                {
                    int status = 502;
                    string msg = we.Message;
                    try
                    {
                        HttpWebResponse er = we.Response as HttpWebResponse;
                        if (er != null)
                        {
                            status = (int)er.StatusCode;
                            using (Stream es = er.GetResponseStream())
                            using (StreamReader sr = new StreamReader(es, Encoding.UTF8))
                            {
                                string errText = sr.ReadToEnd();
                                string parsed = ExtractErrorMessage(errText);
                                if (!string.IsNullOrEmpty(parsed)) msg = parsed;
                                er.Close();
                            }
                        }
                    }
                    catch (Exception) { }
                    if (!headersSent && attempt == 0 && withUsage && (status == 400 || status == 422))
                    {
                        withUsage = false;
                        continue;
                    }
                    if (!headersSent) TrySendJson(req.Raw, status, D("error", D("message", CleanError(msg))));
                    break;
                }
                catch (Exception ex)
                {
                    if (!headersSent) TrySendJson(req.Raw, 502, D("error", D("message", CleanError(ex.Message))));
                    break;
                }
            }
        }

        private string ExtractErrorMessage(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            try
            {
                Dictionary<string, object> root = js.DeserializeObject(text) as Dictionary<string, object>;
                if (root != null)
                {
                    object eo;
                    if (root.TryGetValue("error", out eo))
                    {
                        Dictionary<string, object> ed = eo as Dictionary<string, object>;
                        if (ed != null && ed.ContainsKey("message")) return ToStr(ed["message"]);
                        if (eo is string) return (string)eo;
                    }
                    if (root.ContainsKey("message")) return ToStr(root["message"]);
                }
            }
            catch (Exception) { }
            string t = text.Trim().Replace("\r", " ").Replace("\n", " ");
            if (t.Length > 240) t = t.Substring(0, 240);
            return t;
        }

        private string CleanError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "请求失败";
            msg = msg.Replace("\r", " ").Replace("\n", " ");
            if (msg.Length > 300) msg = msg.Substring(0, 300);
            return msg;
        }

        /* ---------------- HTTP 响应 ---------------- */

        private static Dictionary<string, object> D(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[Convert.ToString(kv[i], CultureInfo.InvariantCulture)] = kv[i + 1];
            return d;
        }

        private static Dictionary<string, object> Msg(string message)
        {
            return D("ok", false, "error", message);
        }

        private static string ToStr(object o)
        {
            if (o == null) return "";
            return Convert.ToString(o, CultureInfo.InvariantCulture) ?? "";
        }

        private static long ToLong(object o)
        {
            if (o == null) return 0;
            try
            {
                if (o is int) return (int)o;
                if (o is long) return (long)o;
                if (o is decimal) return (long)(decimal)o;
                double d;
                if (double.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return (long)d;
            }
            catch (Exception) { }
            return 0;
        }

        private static double ToDouble(object o, double def)
        {
            if (o == null) return def;
            try
            {
                if (o is double) return (double)o;
                if (o is decimal) return (double)(decimal)o;
                double d;
                if (double.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            }
            catch (Exception) { }
            return def;
        }

        private static string Reason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 404: return "Not Found";
                case 413: return "Payload Too Large";
                case 431: return "Request Header Fields Too Large";
                default: return "Error";
            }
        }

        private void WriteCommonHeaders(StringBuilder sb)
        {
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
            sb.Append("Access-Control-Allow-Headers: Content-Type, X-File-Name\r\n");
            sb.Append("Cache-Control: no-store\r\n");
        }

        private void SendBytes(NetworkStream ns, int code, string contentType, byte[] body, Dictionary<string, string> extra)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(Reason(code)).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            sb.Append("Connection: close\r\n");
            WriteCommonHeaders(sb);
            if (extra != null)
            {
                foreach (KeyValuePair<string, string> kv in extra) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            }
            sb.Append("\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(head, 0, head.Length);
            if (body.Length > 0) ns.Write(body, 0, body.Length);
            ns.Flush();
        }

        private void SendJson(NetworkStream ns, int code, object obj)
        {
            string json = js.Serialize(obj);
            SendBytes(ns, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), null);
        }

        private void TrySendJson(NetworkStream ns, int code, object obj)
        {
            try { SendJson(ns, code, obj); } catch (Exception) { }
        }

        private void SendStreamHeaders(NetworkStream ns, string contentType)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 200 OK\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Connection: close\r\n");
            WriteCommonHeaders(sb);
            sb.Append("\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(head, 0, head.Length);
            ns.Flush();
        }
    }
}

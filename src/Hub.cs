using System;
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
        private readonly object sysCacheLock = new object();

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
                    SendJson(req.Raw, 200, D("ok", true, "app", "OffLineAI", "version", "2.0", "hubPort", port));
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
                if (magicLen < 4 || magic[0] != 0x47 || magic[1] != 0x47 || magic[2] != 0x55 || magic[3] != 0x46)
                {
                    throw new HubException(400, "不是有效的 GGUF 模型文件");
                }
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

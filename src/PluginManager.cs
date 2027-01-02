using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace PocketAI
{
    /// <summary>
    /// 插件文件管理：识别并导入豆包开源插件包（plugin.json + skills + mcp.json + com.doubao）
    /// 与 DSH（DeepSeek Harness）插件包（package.json + cordis.patch.yml + index.js + client.js），
    /// 同时支持 SKILL.md 与提示词 JSON。安装文件保存在 应用目录\plugins\installed 下。
    /// </summary>
    public class PluginManager
    {
        private const long MaxUploadBytes = 40L * 1024 * 1024;
        private const long MaxExtractBytes = 80L * 1024 * 1024;
        private const long MaxFileBytes = 50L * 1024 * 1024;
        private const int MaxPlugins = 60;
        private const int MaxSkills = 16;

        private readonly string appDir;
        private readonly string pluginsDir;
        private readonly string installedDir;
        private readonly string registryPath;
        private readonly object sync = new object();
        private readonly JavaScriptSerializer js = new JavaScriptSerializer();

        public PluginManager(string appDir)
        {
            this.appDir = appDir;
            this.pluginsDir = Path.Combine(appDir, "plugins");
            this.installedDir = Path.Combine(this.pluginsDir, "installed");
            this.registryPath = Path.Combine(this.pluginsDir, "registry.json");
            js.MaxJsonLength = 16 * 1024 * 1024;
            js.RecursionLimit = 100;
        }

        public List<Dictionary<string, object>> List()
        {
            lock (sync) { return LoadRegistryUnlocked(); }
        }

        public Dictionary<string, object> Toggle(string id, bool enabled)
        {
            id = CleanId(id);
            lock (sync)
            {
                List<Dictionary<string, object>> list = LoadRegistryUnlocked();
                Dictionary<string, object> hit = null;
                foreach (Dictionary<string, object> e in list)
                {
                    if (string.Equals(Str(e, "id"), id, StringComparison.OrdinalIgnoreCase)) { hit = e; break; }
                }
                if (hit == null) throw new HubException(404, "没有找到这个插件");
                hit["enabled"] = enabled;
                SaveRegistryUnlocked(list);
                return hit;
            }
        }

        public void Delete(string id)
        {
            id = CleanId(id);
            lock (sync)
            {
                List<Dictionary<string, object>> list = LoadRegistryUnlocked();
                int removed = list.RemoveAll(delegate(Dictionary<string, object> e) { return string.Equals(Str(e, "id"), id, StringComparison.OrdinalIgnoreCase); });
                if (removed == 0) throw new HubException(404, "没有找到这个插件");
                SaveRegistryUnlocked(list);
                string dir = Path.Combine(installedDir, id);
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        public Dictionary<string, object> ImportUpload(string fileName, Stream input, long contentLength)
        {
            fileName = CleanFileName(fileName);
            if (contentLength <= 0) throw new HubException(400, "插件文件为空");
            if (contentLength > MaxUploadBytes) throw new HubException(413, "插件文件过大（最大 40 MB）");
            string work = ShortTempDir();
            string upload = Path.Combine(work, "upload.bin");
            try
            {
                using (FileStream fs = new FileStream(upload, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
                {
                    long remaining = contentLength;
                    byte[] buf = new byte[131072];
                    while (remaining > 0)
                    {
                        int want = (int)Math.Min(buf.Length, remaining);
                        int n = input.Read(buf, 0, want);
                        if (n <= 0) break;
                        fs.Write(buf, 0, n);
                        remaining -= n;
                    }
                    fs.Flush();
                    if (remaining > 0) throw new HubException(400, "上传未完成，请重试");
                }
                return ImportArchive(upload, fileName, "local", "本地文件：" + fileName, work);
            }
            finally
            {
                TryDelete(work);
            }
        }

        public Dictionary<string, object> ImportGithub(string repo)
        {
            string owner, name;
            ParseGithubRepo(repo, out owner, out name);
            string work = ShortTempDir();
            string zip = Path.Combine(work, "repo.zip");
            try
            {
                DownloadGithubZip(owner, name, zip);
                return ImportArchive(zip, name + ".zip", "github", "GitHub：" + owner + "/" + name, work);
            }
            finally
            {
                TryDelete(work);
            }
        }

        /* ---------------- 下载与导入 ---------------- */

        private void ParseGithubRepo(string repo, out string owner, out string name)
        {
            owner = ""; name = "";
            string s = (repo ?? "").Trim();
            if (s.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) s = s.Substring("https://github.com/".Length);
            else if (s.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase)) s = s.Substring("http://github.com/".Length);
            else if (s.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)) s = s.Substring("github.com/".Length);
            s = s.Trim('/');
            if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            int q = s.IndexOfAny(new char[] { '?', '#' });
            if (q >= 0) s = s.Substring(0, q);
            string[] parts = s.Split('/');
            if (parts.Length < 2) throw new HubException(400, "请输入 GitHub 仓库名，例如 owner/repo");
            owner = parts[0].Trim();
            name = parts[1].Trim();
            if (!IsGithubToken(owner) || !IsGithubToken(name)) throw new HubException(400, "仓库名格式不正确，请输入 owner/repo");
        }

        private static bool IsGithubToken(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "." || s == "..") return false;
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.') continue;
                return false;
            }
            return true;
        }

        private void DownloadGithubZip(string owner, string repo, string dest)
        {
            string eo = Uri.EscapeDataString(owner);
            string er = Uri.EscapeDataString(repo);
            string raw = "https://github.com/" + eo + "/" + er;
            // api.github.com 在部分网络环境下无法直连，优先走 codeload，并准备 main/master 与镜像回退。
            string[] urls = new string[] {
                "https://codeload.github.com/" + eo + "/" + er + "/zip/refs/heads/main",
                "https://codeload.github.com/" + eo + "/" + er + "/zip/refs/heads/master",
                "https://ghproxy.net/" + raw + "/archive/refs/heads/main.zip",
                "https://ghproxy.net/" + raw + "/archive/refs/heads/master.zip",
                "https://ghproxy.net/https://api.github.com/repos/" + eo + "/" + er + "/zipball"
            };
            string lastErr = "无法连接到下载服务器";
            for (int i = 0; i < urls.Length; i++)
            {
                string err = TryDownloadZip(urls[i], dest);
                if (err == null) return;
                lastErr = err;
                try { if (File.Exists(dest)) File.Delete(dest); } catch (Exception) { }
            }
            throw new HubException(502, "下载 GitHub 仓库失败：" + lastErr);
        }

        private string TryDownloadZip(string url, string dest)
        {
            try
            {
                HttpWebRequest hreq = (HttpWebRequest)WebRequest.Create(url);
                hreq.Method = "GET";
                hreq.UserAgent = "OffLineAI-PluginManager/" + AppInfo.Version;
                hreq.Accept = "*/*";
                hreq.Timeout = 15000;
                hreq.ReadWriteTimeout = 30000;
                hreq.AllowAutoRedirect = true;
                hreq.AutomaticDecompression = DecompressionMethods.None;
                using (HttpWebResponse resp = (HttpWebResponse)hreq.GetResponse())
                using (Stream net = resp.GetResponseStream())
                using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
                {
                    byte[] buf = new byte[131072];
                    long total = 0;
                    int n;
                    while ((n = net.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += n;
                        if (total > MaxUploadBytes) return "仓库压缩包过大（最大 40 MB）";
                        fs.Write(buf, 0, n);
                    }
                    fs.Flush();
                }
                return null;
            }
            catch (WebException wex)
            {
                try
                {
                    HttpWebResponse wr = wex.Response as HttpWebResponse;
                    if (wr != null)
                    {
                        int code = (int)wr.StatusCode;
                        if (code == 404) return "仓库不存在，或默认分支不是 main/master";
                        if (code == 403 || code == 429) return "GitHub 访问受限或请求过于频繁，请稍后再试";
                        return "GitHub 返回 HTTP " + code;
                    }
                }
                catch (Exception) { }
                return wex.Message;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private Dictionary<string, object> ImportArchive(string archivePath, string originalName, string sourceKind, string sourceLabel, string workDir)
        {
            string extractDir = Path.Combine(workDir, "extract");
            Directory.CreateDirectory(extractDir);
            ExtractPluginArchive(archivePath, originalName, extractDir);
            string root = FindPluginRoot(extractDir);
            if (root == null) throw new HubException(400, "未在文件中识别到豆包/DSH 插件结构或 SKILL.md");

            string identity;
            Dictionary<string, object> meta = BuildMetadata(root, originalName, out identity);
            string name = Str(meta, "name");
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(originalName);
            if (name.Length == 0) name = "未命名插件";
            meta["name"] = name;
            string id = MakePluginId(identity.Length > 0 ? identity : name);

            lock (sync)
            {
                List<Dictionary<string, object>> list = LoadRegistryUnlocked();
                Dictionary<string, object> existing = null;
                foreach (Dictionary<string, object> e in list)
                {
                    if (string.Equals(Str(e, "id"), id, StringComparison.OrdinalIgnoreCase)) { existing = e; break; }
                }
                if (existing == null && list.Count >= MaxPlugins) throw new HubException(400, "插件数量已达上限（" + MaxPlugins + " 个）");
                bool enabled = existing == null ? true : ToBool(existing.ContainsKey("enabled") ? existing["enabled"] : null, true);

                if (!Directory.Exists(installedDir)) Directory.CreateDirectory(installedDir);
                string target = Path.Combine(installedDir, id);
                if (Directory.Exists(target)) Directory.Delete(target, true);
                long copied = 0;
                int files = 0;
                CopyDir(root, target, ref copied, ref files, 0);

                meta["id"] = id;
                meta["enabled"] = enabled;
                meta["sourceKind"] = sourceKind;
                meta["sourceLabel"] = sourceLabel;
                meta["importedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                list.RemoveAll(delegate(Dictionary<string, object> e) { return string.Equals(Str(e, "id"), id, StringComparison.OrdinalIgnoreCase); });
                list.Insert(0, meta);
                SaveRegistryUnlocked(list);
                return meta;
            }
        }

        private List<Dictionary<string, object>> LoadRegistryUnlocked()
        {
            List<Dictionary<string, object>> outList = new List<Dictionary<string, object>>();
            try
            {
                if (!File.Exists(registryPath)) return outList;
                string text = File.ReadAllText(registryPath, Encoding.UTF8);
                object[] arr = js.DeserializeObject(text) as object[];
                if (arr == null) return outList;
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    string id = CleanId(Str(d, "id"));
                    if (id.Length == 0) continue;
                    if (!Directory.Exists(Path.Combine(installedDir, id))) continue;
                    d["id"] = id;
                    if (!d.ContainsKey("enabled")) d["enabled"] = true;
                    outList.Add(d);
                }
            }
            catch (Exception) { }
            return outList;
        }

        private void SaveRegistryUnlocked(List<Dictionary<string, object>> list)
        {
            try
            {
                if (!Directory.Exists(pluginsDir)) Directory.CreateDirectory(pluginsDir);
                string text = js.Serialize(list);
                string tmp = registryPath + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(registryPath)) File.Delete(registryPath);
                File.Move(tmp, registryPath);
            }
            catch (Exception ex)
            {
                throw new HubException(500, "保存插件列表失败：" + ex.Message);
            }
        }

        /* ---------------- 解压 ---------------- */

        private void ExtractPluginArchive(string archivePath, string originalName, string destDir)
        {
            Directory.CreateDirectory(destDir);
            string lower = (originalName ?? "").ToLowerInvariant();
            byte[] head = new byte[4];
            int hn = 0;
            try { using (FileStream fs = File.OpenRead(archivePath)) hn = fs.Read(head, 0, 4); } catch (Exception) { }
            bool zipMagic = hn >= 4 && head[0] == 0x50 && head[1] == 0x4B;
            bool gzMagic = hn >= 2 && head[0] == 0x1F && head[1] == 0x8B;

            try
            {
                if (zipMagic || lower.EndsWith(".zip"))
                {
                    ExtractZip(archivePath, destDir);
                    return;
                }
                if (gzMagic || lower.EndsWith(".tgz") || lower.EndsWith(".tar.gz"))
                {
                    using (FileStream fs = File.OpenRead(archivePath))
                    using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                    {
                        ExtractTarStream(gz, destDir);
                    }
                    return;
                }
                if (lower.EndsWith(".tar"))
                {
                    using (FileStream fs = File.OpenRead(archivePath)) ExtractTarStream(fs, destDir);
                    return;
                }
            }
            catch (HubException) { throw; }
            catch (InvalidDataException ex) { throw new HubException(400, "无法解压插件文件：" + ex.Message); }
            catch (Exception ex) { throw new HubException(400, "无法解压插件文件：" + ex.Message); }

            if (lower.EndsWith(".md") || lower.EndsWith(".markdown"))
            {
                File.Copy(archivePath, Path.Combine(destDir, "SKILL.md"), true);
                return;
            }
            if (lower.EndsWith(".json"))
            {
                string text = ReadTextLimited(archivePath, 1024 * 1024);
                Dictionary<string, object> d = null;
                try { d = js.DeserializeObject(text) as Dictionary<string, object>; } catch (Exception) { }
                if (d == null) throw new HubException(400, "JSON 插件文件格式不正确");
                bool package = d.ContainsKey("dsh") || d.ContainsKey("main") || d.ContainsKey("exports") || d.ContainsKey("dependencies") || d.ContainsKey("devDependencies");
                string target = package ? "package.json" : "plugin.json";
                File.WriteAllText(Path.Combine(destDir, target), text, new UTF8Encoding(false));
                return;
            }
            if (lower.EndsWith(".yml") || lower.EndsWith(".yaml"))
            {
                string text = ReadTextLimited(archivePath, 512 * 1024);
                string target = (text.IndexOf("insert:", StringComparison.OrdinalIgnoreCase) >= 0 || lower.IndexOf("cordis") >= 0) ? "cordis.patch.yml" : "manifest.yaml";
                File.WriteAllText(Path.Combine(destDir, target), text, new UTF8Encoding(false));
                return;
            }
            throw new HubException(400, "不支持的插件文件格式，请使用 .zip、.tgz、.json 或 .md 文件");
        }

        private void ExtractZip(string zipPath, string destDir)
        {
            long total = 0;
            int count = 0;
            using (FileStream fs = File.OpenRead(zipPath))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (++count > 6000) throw new HubException(413, "插件包文件数量过多");
                    string rawName = entry.FullName ?? "";
                    string rel = SafeRelPath(rawName);
                    if (rel.Length == 0 || IsSkippedPath(rel)) continue;
                    string full = SafeDestPath(destDir, rel);
                    if (full == null) continue;
                    if (rawName.EndsWith("/") || rawName.EndsWith("\\") || entry.Name.Length == 0)
                    {
                        Directory.CreateDirectory(full);
                        continue;
                    }
                    if (entry.Length > MaxFileBytes) throw new HubException(413, "插件包内单个文件过大：" + rel);
                    string parent = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    using (Stream es = entry.Open())
                    using (FileStream os = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                    {
                        byte[] buf = new byte[65536];
                        int n;
                        while ((n = es.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > MaxExtractBytes) throw new HubException(413, "插件解压后过大（最大 80 MB）");
                            os.Write(buf, 0, n);
                        }
                    }
                }
            }
        }

        private void ExtractTarStream(Stream stream, string destDir)
        {
            long total = 0;
            int count = 0;
            string longName = null;
            byte[] header = new byte[512];
            while (true)
            {
                int got = ReadFull(stream, header, 512);
                if (got < 512) break;
                bool allZero = true;
                for (int i = 0; i < 512; i++) { if (header[i] != 0) { allZero = false; break; } }
                if (allZero) break;

                string name = ReadCString(header, 0, 100);
                string prefix = ReadCString(header, 345, 155);
                if (prefix.Length > 0) name = prefix.TrimEnd('/') + "/" + name.TrimStart('/');
                char type = (char)header[156];
                long size = ParseTarOctal(header, 124, 12);
                if (size < 0) size = 0;
                long padded = size + ((512 - (size % 512)) % 512);

                if (type == 'L')
                {
                    if (size > 65536) throw new HubException(413, "插件包内文件名过长");
                    byte[] data = ReadExact(stream, (int)size);
                    longName = Encoding.UTF8.GetString(data).TrimEnd('\0', '\n', '\r');
                    SkipBytes(stream, padded - size);
                    continue;
                }
                if (type == 'x' || type == 'g' || type == 'K')
                {
                    SkipBytes(stream, padded);
                    continue;
                }
                if (type == '0' || type == '\0' || type == '5')
                {
                    if (++count > 6000) throw new HubException(413, "插件包文件数量过多");
                    string actual = longName != null ? longName : name;
                    longName = null;
                    string rel = SafeRelPath(actual);
                    string full = rel.Length > 0 ? SafeDestPath(destDir, rel) : null;
                    bool skip = full == null || IsSkippedPath(rel);
                    if (type == '5')
                    {
                        if (!skip) Directory.CreateDirectory(full);
                        SkipBytes(stream, padded);
                    }
                    else
                    {
                        if (size > MaxFileBytes) throw new HubException(413, "插件包内单个文件过大");
                        if (skip)
                        {
                            SkipBytes(stream, padded);
                        }
                        else
                        {
                            string parent = Path.GetDirectoryName(full);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                            using (FileStream os = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                            {
                                long remaining = size;
                                byte[] buf = new byte[65536];
                                while (remaining > 0)
                                {
                                    int want = (int)Math.Min(buf.Length, remaining);
                                    int n = stream.Read(buf, 0, want);
                                    if (n <= 0) throw new HubException(400, "插件压缩包不完整");
                                    os.Write(buf, 0, n);
                                    remaining -= n;
                                    total += n;
                                    if (total > MaxExtractBytes) throw new HubException(413, "插件解压后过大（最大 80 MB）");
                                }
                            }
                            SkipBytes(stream, padded - size);
                        }
                    }
                }
                else
                {
                    longName = null;
                    SkipBytes(stream, padded);
                }
            }
        }

        private static int ReadFull(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) break;
                off += n;
            }
            return off;
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] data = new byte[count];
            int got = ReadFull(s, data, count);
            if (got < count) throw new HubException(400, "插件压缩包不完整");
            return data;
        }

        private static void SkipBytes(Stream s, long count)
        {
            if (count <= 0) return;
            byte[] buf = new byte[65536];
            long left = count;
            while (left > 0)
            {
                int want = (int)Math.Min(buf.Length, left);
                int n = s.Read(buf, 0, want);
                if (n <= 0) break;
                left -= n;
            }
        }

        private static string ReadCString(byte[] data, int offset, int length)
        {
            int end = offset;
            while (end < offset + length && data[end] != 0) end++;
            return Encoding.UTF8.GetString(data, offset, end - offset).Trim();
        }

        private static long ParseTarOctal(byte[] data, int offset, int length)
        {
            int i = offset;
            while (i < offset + length && (data[i] == ' ' || data[i] == 0)) i++;
            long val = 0;
            int digits = 0;
            while (i < offset + length && data[i] >= '0' && data[i] <= '7')
            {
                val = (val << 3) + (data[i] - '0');
                i++;
                digits++;
            }
            return digits > 0 ? val : 0;
        }

        private static string SafeRelPath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            raw = raw.Replace('\\', '/').TrimStart('/');
            string[] parts = raw.Split('/');
            List<string> keep = new List<string>();
            foreach (string p0 in parts)
            {
                string p = p0.Trim();
                if (p.Length == 0 || p == ".") continue;
                if (p == "..") return "";
                char[] chars = p.ToCharArray();
                foreach (char c in Path.GetInvalidFileNameChars()) chars = ReplaceChar(chars, c, '_');
                p = new string(chars).TrimEnd('.', ' ');
                if (p.Length == 0) continue;
                keep.Add(p);
            }
            return string.Join(Path.DirectorySeparatorChar.ToString(), keep.ToArray());
        }

        private static char[] ReplaceChar(char[] arr, char find, char rep)
        {
            for (int i = 0; i < arr.Length; i++) if (arr[i] == find) arr[i] = rep;
            return arr;
        }

        private static string SafeDestPath(string destDir, string rel)
        {
            if (rel.Length == 0) return null;
            try
            {
                string root = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(root, rel));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
                return full;
            }
            catch (Exception) { return null; }
        }

        private static bool IsSkippedPath(string rel)
        {
            string[] parts = rel.Split(new char[] { Path.DirectorySeparatorChar, '/' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in parts)
            {
                string l = p.ToLowerInvariant();
                if (l == ".git" || l == ".svn" || l == ".hg" || l == "__macosx" || l == ".ds_store" || l == "node_modules" || l == "__pycache__" || l == ".venv" || l == "venv") return true;
            }
            return false;
        }

        private static string CleanFileName(string name)
        {
            name = (name ?? "").Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            if (name.Length == 0) name = "plugin.zip";
            return name;
        }

        private static string CleanId(string id)
        {
            id = (id ?? "").Trim().ToLowerInvariant();
            StringBuilder sb = new StringBuilder();
            foreach (char c in id)
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_') sb.Append(c);
            }
            return sb.ToString();
        }

        private static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
        }

        private static string ShortTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "oai-" + Guid.NewGuid().ToString("N").Substring(0, 10));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /* ---------------- 插件根目录识别 ---------------- */

        private string FindPluginRoot(string extractDir)
        {
            string cur = extractDir;
            for (int depth = 0; depth < 4; depth++)
            {
                if (IsPluginRoot(cur)) return cur;
                string[] dirs = GetSubDirs(cur);
                string[] files = Directory.GetFiles(cur);
                if (dirs.Length == 1 && files.Length == 0) { cur = dirs[0]; continue; }
                break;
            }
            List<string> level = new List<string>();
            level.Add(extractDir);
            for (int depth = 0; depth < 4 && level.Count > 0; depth++)
            {
                string best = null;
                int bestScore = 0;
                List<string> next = new List<string>();
                foreach (string dir in level)
                {
                    int score = PluginRootScore(dir);
                    if (score > bestScore) { bestScore = score; best = dir; }
                    foreach (string sub in GetSubDirs(dir)) next.Add(sub);
                }
                if (best != null) return best;
                level = next;
            }
            return null;
        }

        private static bool IsPluginRoot(string dir)
        {
            return PluginRootScore(dir) > 0;
        }

        private static int PluginRootScore(string dir)
        {
            if (File.Exists(Path.Combine(dir, "plugin.json"))) return 100;
            if (File.Exists(Path.Combine(dir, "manifest.yaml")) && (Directory.Exists(Path.Combine(dir, "skill")) || Directory.Exists(Path.Combine(dir, "skills")))) return 95;
            if (File.Exists(Path.Combine(dir, "package.json")))
            {
                string pj = Path.Combine(dir, "cordis.patch.yml");
                if (File.Exists(pj) || Directory.Exists(Path.Combine(dir, "locale"))) return 90;
                Dictionary<string, object> pkg = null;
                try { pkg = new JavaScriptSerializer().DeserializeObject(ReadTextLimited(Path.Combine(dir, "package.json"), 256 * 1024)) as Dictionary<string, object>; } catch (Exception) { }
                if (pkg != null && (pkg.ContainsKey("dsh") || Str(pkg, "name").ToLowerInvariant().StartsWith("dsh-"))) return 90;
                return 70;
            }
            if (File.Exists(Path.Combine(dir, "cordis.patch.yml"))) return 85;
            if (File.Exists(Path.Combine(dir, "SKILL.md")) || File.Exists(Path.Combine(dir, "skill.md"))) return 80;
            if (File.Exists(Path.Combine(dir, "mcp.json"))) return 75;
            if (File.Exists(Path.Combine(dir, "skills", "SKILL.md")) || File.Exists(Path.Combine(dir, "skill", "SKILL.md"))) return 65;
            string skillsDir = Path.Combine(dir, "skills");
            if (Directory.Exists(skillsDir))
            {
                try { if (Directory.GetFiles(skillsDir, "SKILL.md", SearchOption.AllDirectories).Length > 0) return 60; } catch (Exception) { }
            }
            return 0;
        }

        private static string[] GetSubDirs(string dir)
        {
            try
            {
                List<string> outList = new List<string>();
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(d).ToLowerInvariant();
                    if (name == ".git" || name == "node_modules" || name == ".svn" || name == ".hg" || name == "__macosx" || name == "__pycache__" || name == ".venv" || name == "venv") continue;
                    outList.Add(d);
                }
                return outList.ToArray();
            }
            catch (Exception) { return new string[0]; }
        }

        /* ---------------- 元数据解析 ---------------- */

        private Dictionary<string, object> BuildMetadata(string root, string originalName, out string identity)
        {
            Dictionary<string, object> pluginJson = null;
            Dictionary<string, object> packageJson = null;
            string pluginJsonPath = Path.Combine(root, "plugin.json");
            string packageJsonPath = Path.Combine(root, "package.json");
            if (File.Exists(pluginJsonPath)) pluginJson = TryParseJson(pluginJsonPath);
            if (File.Exists(packageJsonPath)) packageJson = TryParseJson(packageJsonPath);

            string rawName = "";
            string displayName = "";
            string displayDesc = "";
            string version = "";
            string description = "";

            if (pluginJson != null)
            {
                rawName = Str(pluginJson, "name");
                version = Str(pluginJson, "version");
                description = Str(pluginJson, "description");
                displayName = Str(pluginJson, "displayName");
                if (displayName.Length == 0) displayName = Str(pluginJson, "title");
                displayDesc = Str(pluginJson, "displayDescription");
                Dictionary<string, object> exts = GetDict(pluginJson, "extensions");
                if (exts != null)
                {
                    Dictionary<string, object> db = GetDict(exts, "com.doubao");
                    if (db != null)
                    {
                        string v = PickLocalized(db, "displayName");
                        if (v.Length > 0) displayName = v;
                        v = PickLocalized(db, "displayDescription");
                        if (v.Length > 0) displayDesc = v;
                    }
                }
            }
            if (packageJson != null)
            {
                string pkgName = Str(packageJson, "name");
                if (rawName.Length == 0) rawName = pkgName;
                if (version.Length == 0) version = Str(packageJson, "version");
                if (description.Length == 0 && displayDesc.Length == 0) description = Str(packageJson, "description");
                if (displayName.Length == 0) displayName = PickLocaleTitle(root);
            }

            List<Dictionary<string, object>> skills = ScanSkills(root);
            string prompt = "";
            if (pluginJson != null)
            {
                prompt = Str(pluginJson, "prompt");
                if (prompt.Length == 0) prompt = Str(pluginJson, "instructions");
            }
            if (prompt.Length == 0 && packageJson != null)
            {
                prompt = Str(packageJson, "prompt");
                if (prompt.Length == 0) prompt = Str(packageJson, "instructions");
            }
            if (prompt.Length > 20000) prompt = prompt.Substring(0, 20000);

            if (description.Length == 0) description = displayDesc;
            if (description.Length == 0) description = ReadReadmeDescription(root);
            if (displayName.Length == 0) displayName = rawName;
            if (displayName.Length == 0 && skills.Count > 0) displayName = Str(skills[0], "name");
            if (displayName.Length == 0) displayName = Path.GetFileNameWithoutExtension(originalName);

            bool hasPluginJson = pluginJson != null;
            bool hasManifest = File.Exists(Path.Combine(root, "manifest.yaml")) && (Directory.Exists(Path.Combine(root, "skill")) || Directory.Exists(Path.Combine(root, "skills")));
            bool hasCordis = File.Exists(Path.Combine(root, "cordis.patch.yml")) || File.Exists(Path.Combine(root, "cordis.patch.yaml"));
            bool isDsh = packageJson != null && (packageJson.ContainsKey("dsh") || hasCordis || rawName.ToLowerInvariant().StartsWith("dsh-") || rawName.ToLowerInvariant().StartsWith("@deepseek-ai/"));
            bool hasRootSkill = File.Exists(Path.Combine(root, "SKILL.md")) || File.Exists(Path.Combine(root, "skill.md"));
            bool hasDoubaoMarker = hasPluginJson && (pluginJson.ContainsKey("extensions") || pluginJson.ContainsKey("skills") || pluginJson.ContainsKey("displayName")
                || Directory.Exists(Path.Combine(root, "skills")) || Directory.Exists(Path.Combine(root, "skill"))
                || Directory.Exists(Path.Combine(root, "com.doubao")) || File.Exists(Path.Combine(root, "mcp.json")) || File.Exists(Path.Combine(root, "manifest.yaml")));

            string format, formatName;
            if ((hasPluginJson && hasDoubaoMarker) || hasManifest) { format = "doubao"; formatName = "豆包插件"; }
            else if (isDsh) { format = "dsh"; formatName = "DSH 插件"; }
            else if (hasRootSkill) { format = "skill"; formatName = "Agent Skill"; }
            else if (prompt.Length > 0) { format = "prompt"; formatName = "提示词"; }
            else { format = "package"; formatName = "插件包"; }

            bool hasMcp = File.Exists(Path.Combine(root, "mcp.json"));
            bool hasCli = File.Exists(Path.Combine(root, "com.doubao", "cli.json"));
            bool hasHooks = File.Exists(Path.Combine(root, "com.doubao", "hooks", "hooks.json"));
            bool hasApp = Directory.Exists(Path.Combine(root, "com.doubao", "app"));
            bool hasWorkbench = File.Exists(Path.Combine(root, "com.doubao", "workbench", "manifest.json"));
            bool hasHostJs = File.Exists(Path.Combine(root, "index.js")) || File.Exists(Path.Combine(root, "lib", "index.js")) || File.Exists(Path.Combine(root, "dist", "index.js")) || (packageJson != null && MainEntryExists(root, packageJson));
            bool hasClientJs = File.Exists(Path.Combine(root, "client.js")) || File.Exists(Path.Combine(root, "lib", "client.js")) || File.Exists(Path.Combine(root, "dist", "client.js"));

            List<string> components = new List<string>();
            if (skills.Count > 0) components.Add("技能 ×" + skills.Count);
            if (hasMcp) components.Add("MCP 配置");
            if (isDsh || hasCordis) components.Add("Cordis 配置");
            if (hasHostJs) components.Add("宿主 JS");
            if (hasClientJs) components.Add("面板 JS");
            if (hasCli) components.Add("CLI 连接器");
            if (hasHooks) components.Add("Hooks");
            if (hasApp) components.Add("豆包小程序");
            if (hasWorkbench) components.Add("工作台");
            if (packageJson != null) components.Add("Node 包");
            if (prompt.Length > 0) components.Add("提示词");
            if (components.Count == 0) components.Add("说明文档");

            bool hasExtRuntime = hasMcp || hasCli || hasHooks || hasApp || hasWorkbench || hasHostJs || hasClientJs || hasCordis;
            string note = "";
            if (format == "doubao")
            {
                note = "已导入豆包插件包";
                if (skills.Count > 0) note += "；技能已接入 / 面板";
                if (hasExtRuntime) note += "；MCP/CLI/Hooks 等扩展保留配置，需在豆包运行时中使用";
            }
            else if (format == "dsh")
            {
                note = "已导入 DSH 插件包";
                if (skills.Count > 0) note += "；技能已接入 / 面板";
                if (hasHostJs || hasClientJs || hasCordis) note += "；Node/Cordis 扩展需在 DeepSeek Harness 中运行";
            }
            else if (format == "skill") note = "已导入 Agent Skill；技能已接入 / 面板";
            else if (format == "prompt") note = "已导入提示词插件；可直接在 / 面板中使用";
            else note = "已导入插件包；未发现可直接在对话中使用的技能";

            if (description.Length > 240) description = description.Substring(0, 240) + "…";
            if (note.Length > 220) note = note.Substring(0, 220) + "…";
            identity = rawName.Length > 0 ? rawName : displayName;

            Dictionary<string, object> meta = new Dictionary<string, object>();
            meta["name"] = displayName;
            meta["version"] = version;
            meta["description"] = description;
            meta["format"] = format;
            meta["formatName"] = formatName;
            meta["components"] = components;
            meta["skills"] = skills;
            if (prompt.Length > 0) meta["prompt"] = prompt;
            meta["note"] = note;
            return meta;
        }

        private string PickLocaleTitle(string root)
        {
            try
            {
                string[] candidates = new string[] {
                    Path.Combine(root, "locale", "zh.json"),
                    Path.Combine(root, "locale", "zh-CN.json"),
                    Path.Combine(root, "locale", "en.json"),
                    Path.Combine(root, "locale.json")
                };
                foreach (string f in candidates)
                {
                    if (!File.Exists(f)) continue;
                    Dictionary<string, object> d = TryParseJson(f);
                    if (d == null) continue;
                    string v = Str(d, "title");
                    if (v.Length == 0) v = Str(d, "name");
                    if (v.Length > 0) return v;
                }
            }
            catch (Exception) { }
            return "";
        }

        private static bool MainEntryExists(string root, Dictionary<string, object> pkg)
        {
            string main = Str(pkg, "main");
            if (main.Length == 0) return true;
            string rel = SafeRelPath(main);
            if (rel.Length == 0) return false;
            return File.Exists(Path.Combine(root, rel));
        }

        private Dictionary<string, object> TryParseJson(string path)
        {
            try
            {
                string text = ReadTextLimited(path, 1024 * 1024);
                return js.DeserializeObject(text) as Dictionary<string, object>;
            }
            catch (Exception) { return null; }
        }

        private static string PickLocalized(Dictionary<string, object> d, string key)
        {
            object v = d.ContainsKey(key) ? d[key] : null;
            if (v == null) return "";
            string s = v as string;
            if (s != null) return s.Trim();
            Dictionary<string, object> m = v as Dictionary<string, object>;
            if (m != null)
            {
                string zh = Str(m, "zh");
                if (zh.Length > 0) return zh;
                zh = Str(m, "zh-CN");
                if (zh.Length > 0) return zh;
                string en = Str(m, "en");
                if (en.Length > 0) return en;
                foreach (KeyValuePair<string, object> kv in m)
                {
                    string t = ToStr(kv.Value).Trim();
                    if (t.Length > 0) return t;
                }
            }
            return "";
        }

        private static string ReadReadmeDescription(string root)
        {
            string[] names = new string[] { "README.md", "readme.md", "README.zh-CN.md", "README_CN.md", "README.txt" };
            foreach (string n in names)
            {
                string f = Path.Combine(root, n);
                if (!File.Exists(f)) continue;
                try
                {
                    string text = ReadTextLimited(f, 128 * 1024).Replace("\r\n", "\n").Replace('\r', '\n');
                    string[] lines = text.Split('\n');
                    StringBuilder sb = new StringBuilder();
                    bool started = false;
                    foreach (string raw in lines)
                    {
                        string line = raw.Trim();
                        if (line.Length == 0) { if (started) break; continue; }
                        if (!started)
                        {
                            if (line.StartsWith("#") || line.StartsWith("!") || line.StartsWith("<") || line.StartsWith("---") || line.StartsWith("[![")) continue;
                            started = true;
                        }
                        if (line.StartsWith("#") || line.StartsWith("```")) break;
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(line);
                        if (sb.Length > 220) break;
                    }
                    string outText = sb.ToString().Trim();
                    if (outText.Length > 0) return outText.Length > 240 ? outText.Substring(0, 240) + "…" : outText;
                }
                catch (Exception) { }
            }
            return "";
        }

        /* ---------------- 技能解析 ---------------- */

        private List<Dictionary<string, object>> ScanSkills(string root)
        {
            List<string> files = new List<string>();
            int visited = 0;
            CollectSkillFiles(root, 0, files, ref visited);
            files.Sort(StringComparer.OrdinalIgnoreCase);
            List<Dictionary<string, object>> outList = new List<Dictionary<string, object>>();
            int count = Math.Min(files.Count, MaxSkills);
            for (int i = 0; i < count; i++)
            {
                Dictionary<string, object> sk = ParseSkillFile(files[i]);
                if (sk != null) outList.Add(sk);
            }
            return outList;
        }

        private void CollectSkillFiles(string dir, int depth, List<string> files, ref int visited)
        {
            if (depth > 6 || files.Count >= 200 || visited > 600) return;
            try
            {
                visited++;
                string direct = Path.Combine(dir, "SKILL.md");
                if (!File.Exists(direct)) direct = Path.Combine(dir, "skill.md");
                if (File.Exists(direct)) files.Add(direct);
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub).ToLowerInvariant();
                    if (name == ".git" || name == "node_modules" || name == ".svn" || name == ".hg" || name == "__macosx" || name == "__pycache__" || name == ".venv" || name == "venv" || name == "dist" || name == "build" || name == "target") continue;
                    CollectSkillFiles(sub, depth + 1, files, ref visited);
                }
            }
            catch (Exception) { }
        }

        private Dictionary<string, object> ParseSkillFile(string path)
        {
            try
            {
                string text = ReadTextLimited(path, 256 * 1024).TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                if (text.Length == 0) return null;
                string[] lines = text.Split('\n');
                string fmName = "", fmDesc = "", displayName = "", displayDesc = "";
                string body = text;
                if (lines.Length > 1 && lines[0].Trim() == "---")
                {
                    int end = -1;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        string t = lines[i].Trim();
                        if (t == "---" || t == "...") { end = i; break; }
                    }
                    if (end > 0)
                    {
                        for (int i = 1; i < end; i++)
                        {
                            string line = lines[i].Trim();
                            if (line.Length == 0 || line.StartsWith("#")) continue;
                            int c = line.IndexOf(':');
                            if (c <= 0) continue;
                            string key = line.Substring(0, c).Trim().ToLowerInvariant();
                            string val = line.Substring(c + 1).Trim();
                            val = Unquote(val);
                            if (key == "name" && fmName.Length == 0) fmName = val;
                            else if (key == "description" && fmDesc.Length == 0) fmDesc = val;
                            else if (key == "display_name" && displayName.Length == 0) displayName = val;
                            else if (key == "display_description" && displayDesc.Length == 0) displayDesc = val;
                        }
                        StringBuilder sb = new StringBuilder();
                        for (int i = end + 1; i < lines.Length; i++) { if (sb.Length > 0) sb.Append('\n'); sb.Append(lines[i]); }
                        body = sb.ToString().Trim();
                    }
                }
                string dirName = Path.GetFileName(Path.GetDirectoryName(path));
                if (dirName.Length == 0) dirName = "skill";
                string name = displayName.Length > 0 ? displayName : (fmName.Length > 0 ? fmName : dirName);
                if (name.Length > 40) name = name.Substring(0, 40);
                string desc = fmDesc.Length > 0 ? fmDesc : displayDesc;
                if (desc.Length == 0)
                {
                    string[] bl = body.Split('\n');
                    foreach (string l in bl)
                    {
                        string t = l.Trim();
                        if (t.Length == 0 || t.StartsWith("#")) continue;
                        desc = t; break;
                    }
                }
                if (desc.Length > 160) desc = desc.Substring(0, 160) + "…";
                string content = body.Length > 0 ? body : text;
                if (content.Length > 12000) content = content.Substring(0, 12000) + "\n…（已截断）";
                Dictionary<string, object> sk = new Dictionary<string, object>();
                sk["name"] = name;
                sk["desc"] = desc;
                sk["content"] = content;
                return sk;
            }
            catch (Exception) { return null; }
        }

        private static string Unquote(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2)
            {
                char a = s[0], b = s[s.Length - 1];
                if ((a == '"' && b == '"') || (a == '\'' && b == '\'')) return s.Substring(1, s.Length - 2).Trim();
            }
            return s;
        }

        /* ---------------- 文件复制与工具 ---------------- */

        private static void CopyDir(string src, string dst, ref long total, ref int files, int depth)
        {
            if (depth > 12) return;
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                FileInfo fi = new FileInfo(f);
                total += fi.Length;
                if (total > MaxExtractBytes) throw new HubException(413, "插件文件过大（解压后超过 80 MB）");
                if (++files > 8000) throw new HubException(413, "插件文件数量过多");
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            }
            foreach (string sub in Directory.GetDirectories(src))
            {
                string name = Path.GetFileName(sub).ToLowerInvariant();
                if (name == ".git" || name == "node_modules" || name == ".svn" || name == ".hg" || name == "__macosx" || name == "__pycache__" || name == ".venv" || name == "venv") continue;
                CopyDir(sub, Path.Combine(dst, Path.GetFileName(sub)), ref total, ref files, depth + 1);
            }
        }

        private static string MakePluginId(string identity)
        {
            string s = (identity ?? "").Trim().ToLowerInvariant();
            StringBuilder slug = new StringBuilder();
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) slug.Append(c);
                else if (c == '-' || c == '_' || c == '.') slug.Append(c == '.' ? '-' : c);
                if (slug.Length >= 30) break;
            }
            string baseName = slug.ToString().Trim('-', '_');
            if (baseName.Length == 0) baseName = "plugin";
            string hash;
            using (SHA1 sha = SHA1.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s.Length > 0 ? s : baseName));
                StringBuilder hex = new StringBuilder();
                for (int i = 0; i < bytes.Length; i++) hex.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
                hash = hex.ToString();
            }
            return baseName + "-" + hash.Substring(0, 6);
        }

        private static string ReadTextLimited(string path, int maxBytes)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int len = (int)Math.Min(maxBytes, fs.Length);
                byte[] buf = new byte[len];
                int off = 0;
                while (off < len)
                {
                    int n = fs.Read(buf, off, len - off);
                    if (n <= 0) break;
                    off += n;
                }
                string text = Encoding.UTF8.GetString(buf, 0, off);
                return text.TrimStart('\uFEFF');
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key)) return null;
            return d[key] as Dictionary<string, object>;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key)) return "";
            return ToStr(d[key]).Trim();
        }

        private static string ToStr(object o)
        {
            if (o == null) return "";
            return Convert.ToString(o, CultureInfo.InvariantCulture) ?? "";
        }

        private static bool ToBool(object o, bool def)
        {
            if (o == null) return def;
            if (o is bool) return (bool)o;
            bool b;
            if (bool.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), out b)) return b;
            return def;
        }
    }
}

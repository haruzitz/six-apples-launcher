using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HaruLauncher
{
    public static class Paths
    {
        public static string Root { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
        public static string Web { get { return Path.Combine(Root, "web"); } }
        public static string Builds { get { return Path.Combine(Root, "builds"); } }
        public static string Mods { get { return Path.Combine(Root, "mods"); } }
        public static string Saves { get { return Path.Combine(Root, "saves"); } }
        public static string Backups { get { return Path.Combine(Root, "backups"); } }
        public static string Cache { get { return Path.Combine(Root, "cache"); } }
        public static string State { get { return Path.Combine(Root, "state"); } }
        public static string Logs { get { return Path.Combine(Root, "logs"); } }
        public static string ConfigFile { get { return Path.Combine(Root, "haru-launcher.json"); } }
        public static string InstalledModsFile { get { return Path.Combine(State, "installed-mods.json"); } }
        public static string SavesIndexFile { get { return Path.Combine(State, "saves-index.json"); } }

        public static void EnsureAll()
        {
            Ensure(Root); Ensure(Web); Ensure(Builds); Ensure(Mods); Ensure(Saves);
            Ensure(Backups); Ensure(Cache); Ensure(State); Ensure(Logs);
        }

        public static string Ensure(string dir)
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static class Json
    {
        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = 32 * 1024 * 1024;
            return s;
        }

        public static string Serialize(object value)
        {
            return NewSerializer().Serialize(value);
        }

        public static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return NewSerializer().DeserializeObject(text); }
            catch { return null; }
        }

        public static Dictionary<string, object> Obj(object o)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d != null) return d;
            return new Dictionary<string, object>();
        }

        public static object[] Arr(object o)
        {
            object[] a = o as object[];
            if (a != null) return a;
            System.Collections.ArrayList list = o as System.Collections.ArrayList;
            if (list != null) return list.ToArray();
            if (o is string) return new object[0];
            System.Collections.IEnumerable enumerable = o as System.Collections.IEnumerable;
            if (enumerable != null)
            {
                List<object> items = new List<object>();
                foreach (object item in enumerable) items.Add(item);
                return items.ToArray();
            }
            return new object[0];
        }

        public static List<Dictionary<string, object>> List(object o)
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            object[] arr = Arr(o);
            foreach (object item in arr)
            {
                Dictionary<string, object> d = item as Dictionary<string, object>;
                if (d != null) result.Add(d);
            }
            return result;
        }

        public static string Str(object o, string fallback)
        {
            if (o == null) return fallback;
            string s = o as string;
            if (s != null) return s;
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        public static int Int(object o, int fallback)
        {
            if (o == null) return fallback;
            try
            {
                if (o is int) return (int)o;
                if (o is double) return (int)(double)o;
                if (o is long) return (int)(long)o;
                return int.Parse(Convert.ToString(o, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            catch { return fallback; }
        }

        public static long Lng(object o, long fallback)
        {
            if (o == null) return fallback;
            try
            {
                if (o is long) return (long)o;
                if (o is int) return (long)(int)o;
                if (o is double) return (long)(double)o;
                return long.Parse(Convert.ToString(o, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            catch { return fallback; }
        }

        public static double Dbl(object o, double fallback)
        {
            if (o == null) return fallback;
            try
            {
                if (o is double) return (double)o;
                if (o is int) return (int)o;
                return double.Parse(Convert.ToString(o, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            catch { return fallback; }
        }

        public static bool Bool(object o, bool fallback)
        {
            if (o == null) return fallback;
            if (o is bool) return (bool)o;
            string s = Convert.ToString(o, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(s)) return fallback;
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        public static object Opt(Dictionary<string, object> map, string key)
        {
            if (map == null) return null;
            object value;
            if (map.TryGetValue(key, out value)) return value;
            return null;
        }

        public static Dictionary<string, object> PathGet(object root, string key)
        {
            Dictionary<string, object> map = Obj(root);
            object cur = root;
            foreach (string part in key.Split('.'))
            {
                if (cur == null) return new Dictionary<string, object>();
                Dictionary<string, object> d = Obj(cur);
                if (!d.ContainsKey(part)) return new Dictionary<string, object>();
                cur = d[part];
            }
            return Obj(cur);
        }

        public static object PathGetRaw(object root, string key)
        {
            object cur = root;
            foreach (string part in key.Split('.'))
            {
                if (cur == null) return null;
                Dictionary<string, object> d = Obj(cur);
                if (!d.ContainsKey(part)) return null;
                cur = d[part];
            }
            return cur;
        }
    }

    public static class Net
    {
        public const string UserAgent = "HaruLauncher/1.0 (+https://localhost)";

        public static void EnsureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 |
                    SecurityProtocolType.Tls11 |
                    SecurityProtocolType.Tls;
            }
            catch { }
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288;
            }
            catch { }
            try
            {
                if (ServicePointManager.DefaultConnectionLimit < 16)
                    ServicePointManager.DefaultConnectionLimit = 16;
                ServicePointManager.DnsRefreshTimeout = 30000;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
        }

        private static bool IsTransientWebException(WebException wex)
        {
            if (wex == null) return false;
            switch (wex.Status)
            {
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ConnectFailure:
                case WebExceptionStatus.ConnectionClosed:
                case WebExceptionStatus.ReceiveFailure:
                case WebExceptionStatus.SendFailure:
                case WebExceptionStatus.Timeout:
                case WebExceptionStatus.KeepAliveFailure:
                case WebExceptionStatus.SecureChannelFailure:
                case WebExceptionStatus.PipelineFailure:
                    return true;
                case WebExceptionStatus.ProtocolError:
                    HttpWebResponse r = wex.Response as HttpWebResponse;
                    if (r == null) return false;
                    int code = (int)r.StatusCode;
                    return code == 429 || (code >= 500 && code <= 599);
                default:
                    return false;
            }
        }

        private static string DescribeWebError(string url, Exception ex)
        {
            WebException wex = ex as WebException;
            if (wex != null)
            {
                if (wex.Status == WebExceptionStatus.NameResolutionFailure)
                {
                    string host = "";
                    try { host = new Uri(url).Host; } catch { }
                    return "Falha de DNS ao resolver " + (host.Length > 0 ? host : "o servidor") + ". Verifique a conexão e tente novamente.";
                }
                if (wex.Status == WebExceptionStatus.Timeout)
                    return "Tempo limite esgotado ao baixar do servidor.";
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                    return "Erro HTTP " + ((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture) + " (" + resp.StatusDescription + ").";
            }
            return ex != null ? ex.Message : "Erro desconhecido no download.";
        }

        private static void WarmDns(string url)
        {
            try
            {
                Uri u = new Uri(url);
                if (!string.IsNullOrEmpty(u.Host)) Dns.GetHostEntry(u.Host);
            }
            catch { }
        }

        private static bool TryGetRedirectUrl(WebException wex, string currentUrl, out string nextUrl)
        {
            nextUrl = null;
            if (wex == null) return false;
            HttpWebResponse resp = wex.Response as HttpWebResponse;
            if (resp == null) return false;
            int code = (int)resp.StatusCode;
            if (code != 301 && code != 302 && code != 303 && code != 307 && code != 308) return false;
            string location = resp.Headers["Location"];
            if (string.IsNullOrEmpty(location)) return false;
            try
            {
                Uri baseUri = new Uri(currentUrl);
                Uri resolved = new Uri(baseUri, location.Trim());
                if (baseUri.Scheme == Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttps)
                    return false;
                if (resolved.Scheme != Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttp)
                    return false;
                nextUrl = resolved.AbsoluteUri;
                return true;
            }
            catch { return false; }
        }

        public static string Get(string url, int timeoutMs)
        {
            return GetWithHeaders(url, timeoutMs, null);
        }

        public static string GetWithHeaders(string url, int timeoutMs, Dictionary<string, string> headers)
        {
            string currentUrl = url;
            int redirects = 0;
            for (int attempt = 0; attempt < 2;)
            {
                HttpWebRequest req = null;
                try
                {
                    EnsureTls();
                    req = (HttpWebRequest)WebRequest.Create(currentUrl);
                    req.UserAgent = UserAgent;
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    req.Accept = "application/json,text/html,*/*";
                    req.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                    req.Headers[HttpRequestHeader.Pragma] = "no-cache";
                    if (headers != null)
                    {
                        foreach (KeyValuePair<string, string> kv in headers)
                        {
                            if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                                req.Headers[kv.Key] = kv.Value;
                        }
                    }
                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    using (Stream s = res.GetResponseStream())
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                    {
                        return r.ReadToEnd();
                    }
                }
                catch (WebException wex)
                {
                    string nextUrl = null;
                    bool isRedirect = redirects < 5 && TryGetRedirectUrl(wex, currentUrl, out nextUrl);
                    if (wex.Response != null) { try { wex.Response.Close(); } catch { } }
                    if (isRedirect)
                    {
                        currentUrl = nextUrl;
                        redirects++;
                        continue;
                    }
                    if (attempt == 0 && IsTransientWebException(wex))
                    {
                        if (wex.Status == WebExceptionStatus.NameResolutionFailure) WarmDns(currentUrl);
                        Thread.Sleep(500);
                        attempt++;
                        continue;
                    }
                    Log.Write("net.get", currentUrl + " -> " + wex.Message);
                    return null;
                }
                catch (Exception ex)
                {
                    Log.Write("net.get", currentUrl + " -> " + ex.Message);
                    return null;
                }
                finally
                {
                    if (req != null) { try { req.Abort(); } catch { } }
                }
            }
            return null;
        }

        public static string GetWithUri(string url, int timeoutMs, out string finalUri)
        {
            string currentUrl = url;
            int redirects = 0;
            finalUri = url;
            for (int attempt = 0; attempt < 2;)
            {
                HttpWebRequest req = null;
                try
                {
                    EnsureTls();
                    req = (HttpWebRequest)WebRequest.Create(currentUrl);
                    req.UserAgent = UserAgent;
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.AllowAutoRedirect = true;
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    req.Accept = "text/html,application/json,*/*";
                    req.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                    req.Headers[HttpRequestHeader.Pragma] = "no-cache";
                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    {
                        finalUri = res.ResponseUri == null ? currentUrl : res.ResponseUri.ToString();
                        using (Stream s = res.GetResponseStream())
                        using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                        {
                            return r.ReadToEnd();
                        }
                    }
                }
                catch (WebException wex)
                {
                    string nextUrl = null;
                    bool isRedirect = redirects < 5 && TryGetRedirectUrl(wex, currentUrl, out nextUrl);
                    if (wex.Response != null) { try { wex.Response.Close(); } catch { } }
                    if (isRedirect)
                    {
                        currentUrl = nextUrl;
                        finalUri = nextUrl;
                        redirects++;
                        continue;
                    }
                    if (attempt == 0 && IsTransientWebException(wex))
                    {
                        if (wex.Status == WebExceptionStatus.NameResolutionFailure) WarmDns(currentUrl);
                        Thread.Sleep(500);
                        attempt++;
                        continue;
                    }
                    Log.Write("net.geturi", currentUrl + " -> " + wex.Message);
                    return null;
                }
                catch (Exception ex)
                {
                    Log.Write("net.geturi", currentUrl + " -> " + ex.Message);
                    return null;
                }
                finally
                {
                    if (req != null) { try { req.Abort(); } catch { } }
                }
            }
            return null;
        }

        /// <summary>Downloads a URL to disk with progress reporting and optional resume.</summary>
        public static bool Download(string url, string destPath, Action<int, long, long> progress,
                                    Func<bool> cancel, string referer)
        {
            string ignoredError;
            return Download(url, destPath, progress, cancel, referer, out ignoredError);
        }

        /// <summary>Downloads a URL to disk with TLS setup, HTTP 416 reset, and transient retries.</summary>
        public static bool Download(string url, string destPath, Action<int, long, long> progress,
                                    Func<bool> cancel, string referer, out string errorMessage)
        {
            errorMessage = "";
            int[] backoffs = { 600, 1500, 3000 };
            int maxAttempts = 4;
            int attempt = 0;
            bool rangeRecovered = false;
            string currentUrl = url;
            int redirects = 0;

            while (attempt < maxAttempts)
            {
                if (cancel != null && cancel())
                {
                    errorMessage = "Download cancelado.";
                    return false;
                }

                HttpWebRequest req = null;
                FileStream outStream = null;
                long existing = 0;
                try
                {
                    EnsureTls();
                    if (File.Exists(destPath))
                    {
                        try { existing = new FileInfo(destPath).Length; } catch { existing = 0; }
                    }

                    req = (HttpWebRequest)WebRequest.Create(currentUrl);
                    req.UserAgent = UserAgent;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 120000;
                    req.AllowAutoRedirect = true;
                    if (referer != null && referer.Length > 0) req.Referer = referer;
                    if (existing > 0) req.AddRange(existing);

                    using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    {
                        long total = res.ContentLength;
                        if (total < 0) total = 0;
                        if (res.StatusCode == HttpStatusCode.PartialContent)
                        {
                            total += existing;
                        }
                        else
                        {
                            existing = 0;
                        }

                        string dir = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        outStream = new FileStream(destPath, existing > 0 ? FileMode.Append : FileMode.Create,
                                                   FileAccess.Write, FileShare.Read, 1 << 16);

                        long written = existing;
                        using (Stream inStream = res.GetResponseStream())
                        {
                            byte[] buffer = new byte[1 << 16];
                            int read;
                            while ((read = inStream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                if (cancel != null && cancel())
                                {
                                    outStream.Flush();
                                    errorMessage = "Download cancelado.";
                                    return false;
                                }
                                outStream.Write(buffer, 0, read);
                                written += read;
                                if (progress != null) progress(0, written, total);
                            }
                        }
                        outStream.Flush();
                        if (progress != null) progress(1, written, total);
                        errorMessage = "";
                        return true;
                    }
                }
                catch (WebException wex)
                {
                    string nextUrl = null;
                    bool isRedirect = redirects < 5 && TryGetRedirectUrl(wex, currentUrl, out nextUrl);
                    HttpWebResponse errResp = wex.Response as HttpWebResponse;
                    bool is416 = existing > 0 && errResp != null && errResp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable;
                    if (errResp != null) { try { errResp.Close(); } catch { } }

                    if (isRedirect)
                    {
                        currentUrl = nextUrl;
                        redirects++;
                        continue;
                    }

                    if (is416 && !rangeRecovered)
                    {
                        rangeRecovered = true;
                        try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                        Log.Write("net.download", currentUrl + " -> 416 Range Not Satisfiable, reiniciando do byte 0");
                        continue;
                    }

                    errorMessage = DescribeWebError(currentUrl, wex);
                    if (attempt + 1 < maxAttempts && IsTransientWebException(wex))
                    {
                        Log.Write("net.download", currentUrl + " -> tentativa " + (attempt + 1) + "/" + maxAttempts + ": " + wex.Message);
                        if (wex.Status == WebExceptionStatus.NameResolutionFailure) WarmDns(currentUrl);
                        Thread.Sleep(backoffs[attempt]);
                        attempt++;
                        continue;
                    }

                    Log.Write("net.download", currentUrl + " -> " + wex.Message);
                    return false;
                }
                catch (Exception ex)
                {
                    errorMessage = ex.Message;
                    if (attempt + 1 < maxAttempts && ex is IOException)
                    {
                        Log.Write("net.download", url + " -> tentativa " + (attempt + 1) + "/" + maxAttempts + ": " + ex.Message);
                        Thread.Sleep(backoffs[attempt]);
                        attempt++;
                        continue;
                    }
                    Log.Write("net.download", url + " -> " + ex.Message);
                    return false;
                }
                finally
                {
                    if (outStream != null) { try { outStream.Dispose(); } catch { } }
                    if (req != null) { try { req.Abort(); } catch { } }
                }
            }
            if (string.IsNullOrEmpty(errorMessage))
                errorMessage = "Falha no download. Verifique a conexão e tente novamente.";
            return false;
        }

        public static void ExtractZip(string zipPath, string destDir, Action<string, string> onFile)
        {
            Paths.Ensure(destDir);
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(destDir, entry.FullName));
                    if (!target.StartsWith(Path.GetFullPath(destDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (entry.Name.Length == 0) { Paths.Ensure(target); continue; }
                    Paths.Ensure(Path.GetDirectoryName(target));
                    if (onFile != null) onFile(entry.FullName, target);
                    entry.ExtractToFile(target, true);
                }
            }
        }

        public static void ExtractArchive(string archivePath, string destDir)
        {
            if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
                throw new FileNotFoundException("Arquivo compactado nao encontrado.", archivePath ?? "");

            string lower = archivePath.ToLowerInvariant();
            if (lower.EndsWith(".zip", StringComparison.Ordinal))
            {
                ExtractZip(archivePath, destDir, null);
                return;
            }

            Paths.Ensure(destDir);
            string exe = null;
            string args = null;
            if (lower.EndsWith(".rar", StringComparison.Ordinal))
            {
                foreach (string cand in new[]
                {
                    @"C:\Program Files\WinRAR\UnRAR.exe",
                    @"C:\Program Files (x86)\WinRAR\UnRAR.exe",
                    @"C:\Program Files\7-Zip\7z.exe",
                    @"C:\Program Files (x86)\7-Zip\7z.exe"
                })
                {
                    if (!File.Exists(cand)) continue;
                    exe = cand;
                    args = cand.EndsWith("UnRAR.exe", StringComparison.OrdinalIgnoreCase)
                        ? "x -o+ -y \"" + archivePath + "\" \"" + destDir.TrimEnd('\\') + "\\\""
                        : "x -y -o\"" + destDir.TrimEnd('\\') + "\" \"" + archivePath + "\"";
                    break;
                }
            }
            else if (lower.EndsWith(".7z", StringComparison.Ordinal))
            {
                foreach (string cand in new[]
                {
                    @"C:\Program Files\7-Zip\7z.exe",
                    @"C:\Program Files (x86)\7-Zip\7z.exe"
                })
                {
                    if (!File.Exists(cand)) continue;
                    exe = cand;
                    args = "x -y -o\"" + destDir.TrimEnd('\\') + "\" \"" + archivePath + "\"";
                    break;
                }
            }

            if (exe == null)
            {
                exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                args = "-xf \"" + archivePath + "\" -C \"" + destDir + "\"";
            }

            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                throw new IOException("Nenhum extrator disponivel para o formato de arquivo selecionado.");

            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                string stderr = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(180000))
                {
                    try { p.Kill(); } catch { }
                    throw new IOException("A extracao do pacote excedeu o tempo limite.");
                }
                if (p.ExitCode != 0)
                    throw new IOException("Falha ao extrair arquivo (codigo " + p.ExitCode + "): " + stderr.Trim());
            }
        }

        public static long DirSize(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            long total = 0;
            try
            {
                DirectoryInfo root = new DirectoryInfo(dir);
                foreach (FileInfo fi in root.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    try { total += fi.Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        public static void CopyDirectory(string source, string dest)
        {
            if (!Directory.Exists(source)) return;
            Paths.Ensure(dest);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Paths.Ensure(dir.Replace(source, dest));
            }
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = file.Replace(source, dest);
                Paths.Ensure(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
        }
    }

    public static class Log
    {
        private static readonly object Sync = new object();

        public static void Write(string tag, string message)
        {
            try
            {
                lock (Sync)
                {
                    Paths.Ensure(Paths.Logs);
                    string file = Path.Combine(Paths.Logs, "haru-launcher-" + DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                    File.AppendAllText(file, string.Format(CultureInfo.InvariantCulture, "[{0:HH:mm:ss}] {1}: {2}{3}",
                        DateTime.Now, tag, message, Environment.NewLine));
                }
            }
            catch { }
        }
    }

    public static class Fmt
    {
        public static string Safe(string value)
        {
            if (string.IsNullOrEmpty(value)) return "build";
            StringBuilder sb = new StringBuilder();
            foreach (char c in value)
            {
                if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') sb.Append(c);
                else sb.Append('-');
            }
            string result = sb.ToString();
            return result.Length == 0 ? "build" : result;
        }

        public static string Bytes(long value)
        {
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double v = value;
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[i];
        }

        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds) || seconds <= 0) return "--";
            if (seconds < 60) return seconds.ToString("0", CultureInfo.InvariantCulture) + "s";
            int m = (int)(seconds / 60);
            int s = (int)(seconds % 60);
            if (m < 60) return m + "m " + s.ToString("00", CultureInfo.InvariantCulture) + "s";
            return (m / 60).ToString() + "h " + (m % 60).ToString("00", CultureInfo.InvariantCulture) + "m";
        }
    }

    internal static class AsyncWork
    {
        /// <summary>
        /// Runs work items on the ThreadPool with bounded concurrency and a total wait timeout.
        /// Uses reference-counted ownership so SemaphoreSlim and ManualResetEvent are never disposed
        /// while any worker is still queued or running, preventing ObjectDisposedException crashes.
        /// </summary>
        internal static bool RunParallelWithTimeout(Action<int>[] items, int maxConcurrency, int timeoutMs, string logTag)
        {
            if (items == null || items.Length == 0) return true;

            int count = items.Length;
            int cap = maxConcurrency > 0 ? Math.Min(maxConcurrency, count) : count;
            System.Threading.SemaphoreSlim sem = cap < count ? new System.Threading.SemaphoreSlim(cap, cap) : null;
            System.Threading.ManualResetEvent allDone = new System.Threading.ManualResetEvent(false);
            int pendingWorkers = count;
            int owners = count + 1;
            string tag = string.IsNullOrEmpty(logTag) ? "async.worker" : logTag;

            Action releaseOwner = delegate
            {
                if (System.Threading.Interlocked.Decrement(ref owners) == 0)
                {
                    try { allDone.Dispose(); } catch { }
                    if (sem != null) { try { sem.Dispose(); } catch { } }
                }
            };

            try
            {
                for (int i = 0; i < count; i++)
                {
                    int idx = i;
                    Action<int> fn = items[idx];
                    bool queued = false;
                    try
                    {
                        queued = System.Threading.ThreadPool.QueueUserWorkItem(delegate
                        {
                            bool acquired = false;
                            try
                            {
                                if (sem != null)
                                {
                                    sem.Wait();
                                    acquired = true;
                                }
                                if (fn != null) fn(idx);
                            }
                            catch (Exception ex)
                            {
                                try { Log.Write(tag, ex.Message); } catch { }
                            }
                            finally
                            {
                                if (acquired && sem != null)
                                {
                                    try { sem.Release(); } catch { }
                                }
                                if (System.Threading.Interlocked.Decrement(ref pendingWorkers) == 0)
                                {
                                    try { allDone.Set(); } catch { }
                                }
                                releaseOwner();
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        try { Log.Write(tag, ex.Message); } catch { }
                    }
                    if (!queued)
                    {
                        if (System.Threading.Interlocked.Decrement(ref pendingWorkers) == 0)
                        {
                            try { allDone.Set(); } catch { }
                        }
                        releaseOwner();
                    }
                }

                return timeoutMs > 0 ? allDone.WaitOne(timeoutMs) : allDone.WaitOne();
            }
            finally
            {
                releaseOwner();
            }
        }
    }
}

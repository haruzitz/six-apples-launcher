using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HaruLauncher
{
    /// <summary>
    /// KZIOX REAL. The author forbids re-uploads: files come from the GitHub release published with the author's permission,
    /// or from the official page. That repository also ships another launcher, so only "kziox-real-*" tags are considered.
    /// A first install stays disabled until the player turns it on. AMDNR is the official launcher, pinned by SHA-256.
    /// </summary>
    public static class Kziox
    {
        public const string ModId = "lc-kziox-real";
        public const string PageUrl = "https://libertycity.net/files/gta-6/252065-kziox-real-3-4.html";
        private const string Banner = "https://files.libertycity.net/download/gta6_diff/fulls/2026-12/kziox-real-3-4_1798756856_593269.webp";
        private const string AmdnrUrl = "https://github.com/3zwr1/AMD-NR---OptiScaler/releases/download/v0.3.5.8-Final/AMDNR-Launcher-0.5.exe";
        private const string AmdnrSha256 = "de8b7a60e6fb51e64c17b439fda5d2b633f16bd78056d1942ba6f4dffeca2144";
        private const long FullPackageBytes = 100L * 1024 * 1024;
        private const string ReleasesApi = "https://api.github.com/repos/larpxiaohu/xiaohu-launcher/releases?per_page=100";
        private const string PinnedBase = "https://github.com/larpxiaohu/xiaohu-launcher/releases/download/kziox-real-3.4/";
        private static readonly string[] PinnedSha256 =
        {
            "c1554483b4c7dc268eb648cacf6b7a5c63e937ed6f02ce257738b6f76827014a",
            "22fa3f0311a9d45b41d029cf531a888d68c41fd890b260c56f8e6914e1f94169",
            "f895d6226bdc54f32226c98321f6693b438e9c14c450b90dafd735854e9496c6"
        };
        private sealed class Part { public string Url, Name, Sha; }
        private static int _installBusy;
        private static string _installError = "", _installStep = "", _latest = "";
        private static int _amdnrBusy;
        private static string _amdnrError = "";

        private static string ActiveDir { get { return Path.Combine(Workspace.ModsLocal, ModId); } }
        private static string DisabledDir { get { return ActiveDir + ".disabled"; } }
        private static string AmdnrExe { get { return Path.Combine(Paths.Root, "tools", "amdnr", "AMDNR-Launcher.exe"); } }

        internal static bool IsPage(string url) { return string.Equals(url, PageUrl, StringComparison.OrdinalIgnoreCase); }

        internal static bool IsSiteUrl(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" &&
                (u.Host == "libertycity.net" || u.Host.EndsWith(".libertycity.net", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsPackageName(string name)
        {
            return Regex.IsMatch(name ?? "", @"^kziox-real[A-Za-z0-9_. ()-]*\.zip$", RegexOptions.IgnoreCase);
        }

        public static Dictionary<string, object> State()
        {
            bool active = Directory.Exists(ActiveDir), installed = active || Directory.Exists(DisabledDir);
            string manifest = Path.Combine(active ? ActiveDir : DisabledDir, "mod.json");
            Dictionary<string, object> mod = new Dictionary<string, object>();
            try { if (File.Exists(manifest)) mod = Json.Obj(Json.Parse(File.ReadAllText(manifest))); } catch { }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "id", ModId }, { "installed", installed }, { "enabled", active },
                { "version", Json.Str(Json.Opt(mod, "version"), "") }, { "latest", _latest },
                { "updateAvailable", installed && IsNewer(_latest, Json.Str(Json.Opt(mod, "version"), "")) },
                { "installBusy", _installBusy != 0 }, { "installStep", _installStep }, { "installError", _installError },
                { "gpu", Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.name"), "") },
                { "vendor", Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.vendor"), "") },
                { "amdnrInstalled", File.Exists(AmdnrExe) }, { "amdnrBusy", _amdnrBusy != 0 }, { "amdnrError", _amdnrError }
            };
        }

        public static Dictionary<string, object> OpenPage()
        {
            if (!LauncherForm.OpenSixModsInstaller(0, "KZIOX REAL", PageUrl))
                Process.Start(new ProcessStartInfo(PageUrl) { UseShellExecute = true });
            return new Dictionary<string, object> { { "ok", true } };
        }

        public static bool IsNewer(string latest, string current)
        {
            Version a, b;
            return Version.TryParse(Regex.Match(latest ?? "", @"^\d+(\.\d+)+").Value, out a) &&
                (!Version.TryParse(Regex.Match(current ?? "", @"^\d+(\.\d+)+").Value, out b) || a > b);
        }

        // Newest complete kziox-real release; the pinned 3.4 is the fallback when GitHub does not answer.
        private static List<Part> Latest(out string version)
        {
            List<Part> best = new List<Part>();
            version = "";
            try
            {
                foreach (object item in Json.Arr(Json.Parse(Net.Get(ReleasesApi, 20000) ?? "[]")))
                {
                    Dictionary<string, object> release = Json.Obj(item);
                    Match tag = Regex.Match(Json.Str(Json.Opt(release, "tag_name"), ""), @"^kziox-real-(\d+(?:\.\d+)+)$");
                    if (!tag.Success || !IsNewer(tag.Groups[1].Value, version)) continue;
                    List<Part> parts = new List<Part>();
                    foreach (Dictionary<string, object> asset in Json.List(Json.Opt(release, "assets")))
                    {
                        string name = Json.Str(Json.Opt(asset, "name"), ""), digest = Json.Str(Json.Opt(asset, "digest"), "");
                        if (IsPackageName(name) && digest.StartsWith("sha256:"))
                            parts.Add(new Part { Name = name, Url = Json.Str(Json.Opt(asset, "browser_download_url"), ""), Sha = digest.Substring(7) });
                    }
                    if (parts.Count == 0) continue;
                    best = parts;
                    version = tag.Groups[1].Value;
                }
            }
            catch (Exception ex) { Log.Write("kziox.latest", ex.Message); }
            if (best.Count == 0)
            {
                version = "3.4";
                for (int i = 0; i < PinnedSha256.Length; i++)
                {
                    string name = "kziox-real-3.4-part" + (i + 1) + ".zip";
                    best.Add(new Part { Name = name, Url = PinnedBase + name, Sha = PinnedSha256[i] });
                }
            }
            best.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            _latest = version;
            return best;
        }

        public static string LatestVersion() { string v; Latest(out v); return v; }

        public static Dictionary<string, object> InstallFromGitHub()
        {
            Dictionary<string, object> res = new Dictionary<string, object> { { "ok", true }, { "id", ModId }, { "message", "Baixando o KZIOX REAL…" } };
            if (Interlocked.Exchange(ref _installBusy, 1) != 0) return res;
            _installError = "";
            _installStep = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> files = new List<string>();
                try
                {
                    string version;
                    List<Part> parts = Latest(out version);
                    for (int i = 0; i < parts.Count; i++)
                    {
                        string dest = Path.Combine(Paths.Ensure(Paths.Cache), "kz-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                        files.Add(dest);
                        DownloadJob job = Downloads.Start("KZIOX REAL " + version + " (" + (i + 1) + "/" + parts.Count + ")", parts[i].Url, dest, "mod");
                        while (job.Status == "queued" || job.Status == "downloading")
                        {
                            int pct = job.Total > 0 ? (int)(job.Bytes * 100 / job.Total) : 0;
                            _installStep = ((i * 100 + pct) / parts.Count) + "%";
                            Thread.Sleep(350);
                        }
                        if (job.Status != "done") throw new IOException("Download do KZIOX REAL não concluído. " + job.Error);
                        if (Sha256(dest) != parts[i].Sha.ToLowerInvariant()) throw new IOException("O arquivo " + parts[i].Name + " não confere com o original.");
                    }
                    _installStep = "";
                    Dictionary<string, object> done = ImportFiles(files, "kziox-real-" + version, version, true);
                    if (!Json.Bool(Json.Opt(done, "ok"), false)) _installError = Json.Str(Json.Opt(done, "error"), "");
                    else LocalMods.StartUpdateCheck(true);
                }
                catch (Exception ex) { _installError = ex.Message; Log.Write("kziox.github", ex.Message); }
                finally
                {
                    foreach (string f in files) try { if (File.Exists(f)) File.Delete(f); } catch { }
                    Interlocked.Exchange(ref _installBusy, 0);
                }
            });
            return res;
        }

        private static string Sha256(string path)
        {
            using (SHA256 hash = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        // The site inserts its 30 second countdown above the file list, out of view. This only scrolls to it.
        internal const string PageHelper =
            "document.addEventListener('click',function(e){if(!e.target.closest||!e.target.closest('a[data-hash]'))return;" +
            "var n=0,t=setInterval(function(){var w=document.querySelector('.waiting_page');" +
            "if(w&&w.offsetHeight){w.scrollIntoView({block:'center'});clearInterval(t)}else if(++n>40)clearInterval(t)},250)},true);";

        public static Dictionary<string, object> InstallFromFile()
        {
            string path = Cnf.Pick("KZIOX REAL (kziox-real-….zip)", "KZIOX REAL|kziox-real*.zip");
            if (path.Length == 0) return new Dictionary<string, object> { { "ok", true }, { "canceled", true } };
            if (!IsPackageName(Path.GetFileName(path)))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Selecione o arquivo kziox-real-….zip." } };
            return Import(path, Path.GetFileName(path), false);
        }

        internal static Dictionary<string, object> Import(string archive, string originalName, bool deleteArchive = true)
        {
            bool full = new FileInfo(archive).Length >= FullPackageBytes;
            if (Regex.IsMatch(originalName, @"-part\d+\.zip$", RegexOptions.IgnoreCase))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Este arquivo é só uma parte. Use o botão Instalar." } };
            return ImportFiles(new List<string> { archive }, originalName, full ? "3.4" : "3.4 + fix", full, deleteArchive);
        }

        public static Dictionary<string, object> ImportFiles(List<string> archives, string originalName, string version, bool full, bool deleteArchives = true)
        {
            Dictionary<string, object> res = new Dictionary<string, object> { { "ok", false } };
            string stage = Path.Combine(Paths.Ensure(Paths.Cache), "kziox-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                lock (Updates.FilesLock)
                {
                    bool active = Directory.Exists(ActiveDir), installed = active || Directory.Exists(DisabledDir);
                    if (!full && !installed)
                        throw new IOException("Este arquivo é só a correção. Baixe primeiro o pacote completo 3.4 (861 MB), depois a correção.");
                    string payload = Path.Combine(stage, "payload");
                    Paths.Ensure(payload);
                    foreach (string archive in archives) Net.ExtractZip(archive, payload, null);
                    string root = FindRoot(payload, 0);
                    if (root == null) throw new IOException("O pacote não contém as pastas scripts, mods ou plugins.");

                    string target = active ? ActiveDir : DisabledDir;
                    if (full)
                    {
                        if (Directory.Exists(target)) Directory.Delete(target, true);
                        Paths.Ensure(target);
                        Net.CopyDirectory(root, Path.Combine(target, "payload"));
                    }
                    else Net.CopyDirectory(root, Path.Combine(target, "payload"));

                    Dictionary<string, object> manifest = new Dictionary<string, object>
                    {
                        { "id", ModId }, { "name", "KZIOX REAL" }, { "author", "Kziox" }, { "version", version },
                        { "description", "Realistic light, textures and the author's own AI. By Kziox." }, { "source", "LibertyCity" },
                        { "origin", "local" }, { "category", "graphics" }, { "siteUrl", PageUrl }, { "banner", Banner }, { "icon", Banner },
                        { "package", originalName }, { "installedAt", DateTime.Now.ToString("o") }
                    };
                    File.WriteAllText(Path.Combine(target, "mod.json"), Json.Serialize(manifest), new UTF8Encoding(false));
                    if (active) LiveSync.SyncModsToAllBuilds("kziox");
                    LiveSync.Bump("mods", "KZIOX REAL instalado");
                    res["ok"] = true;
                    res["keepOpen"] = full;
                    res["message"] = full
                        ? "KZIOX REAL instalado. Clique em Ativar para usar."
                        : "Correção aplicada.";
                }
            }
            catch (Exception ex) { res["error"] = ex.Message; Log.Write("kziox.install", ex.Message); }
            finally
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                if (deleteArchives) foreach (string archive in archives) try { File.Delete(archive); } catch { }
            }
            return res;
        }

        private static string FindRoot(string dir, int depth)
        {
            foreach (string name in new[] { "scripts", "plugins", "mods" })
                if (Directory.Exists(Path.Combine(dir, name))) return dir;
            if (depth < 3)
                foreach (string child in Directory.GetDirectories(dir))
                {
                    string found = FindRoot(child, depth + 1);
                    if (found != null) return found;
                }
            return null;
        }

        /// <summary>Opens the official AMDNR launcher, downloading and checking it the first time.</summary>
        public static Dictionary<string, object> OpenAmdnr()
        {
            Dictionary<string, object> res = new Dictionary<string, object> { { "ok", true } };
            if (File.Exists(AmdnrExe)) { StartAmdnr(); return res; }
            if (Interlocked.Exchange(ref _amdnrBusy, 1) != 0) { res["downloading"] = true; return res; }
            _amdnrError = "";
            res["downloading"] = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string temp = Path.Combine(Paths.Ensure(Paths.Cache), "amdnr-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".download");
                try
                {
                    DownloadJob job = Downloads.Start("AMDNR Launcher", AmdnrUrl, temp, "tool");
                    while (job.Status == "queued" || job.Status == "downloading") Thread.Sleep(350);
                    if (job.Status != "done") throw new IOException("Download do AMDNR não concluído. " + job.Error);
                    if (Sha256(job.DestPath) != AmdnrSha256) throw new IOException("O arquivo do AMDNR não confere com a versão oficial.");
                    Paths.Ensure(Path.GetDirectoryName(AmdnrExe));
                    File.Move(job.DestPath, AmdnrExe);
                    StartAmdnr();
                }
                catch (Exception ex) { _amdnrError = ex.Message; Log.Write("amdnr", ex.Message); }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    Interlocked.Exchange(ref _amdnrBusy, 0);
                }
            });
            return res;
        }

        private static void StartAmdnr()
        {
            Process.Start(new ProcessStartInfo(AmdnrExe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(AmdnrExe) });
        }

        public static Dictionary<string, object> OpenPortsFolder()
        {
            Process.Start(new ProcessStartInfo(Paths.Ensure(Paths.Builds)) { UseShellExecute = true });
            return new Dictionary<string, object> { { "ok", true } };
        }
    }
}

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
    /// KZIOX REAL. The author forbids re-uploads, so the archive always comes from the official page opened in the launcher.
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
                { "version", Json.Str(Json.Opt(mod, "version"), "") },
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
            Dictionary<string, object> res = new Dictionary<string, object> { { "ok", false } };
            string stage = Path.Combine(Paths.Ensure(Paths.Cache), "kziox-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                lock (Updates.FilesLock)
                {
                    bool full = new FileInfo(archive).Length >= FullPackageBytes;
                    bool active = Directory.Exists(ActiveDir), installed = active || Directory.Exists(DisabledDir);
                    if (!full && !installed)
                        throw new IOException("Este arquivo é só a correção. Baixe primeiro o pacote completo 3.4 (861 MB), depois a correção.");
                    string payload = Path.Combine(stage, "payload");
                    Paths.Ensure(payload);
                    Net.ExtractZip(archive, payload, null);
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
                        { "id", ModId }, { "name", "KZIOX REAL" }, { "author", "Kziox" }, { "version", full ? "3.4" : "3.4 + fix" },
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
                        ? "Pacote completo instalado. Agora baixe a correção mais recente (menos de 1 MB) e instale do mesmo jeito."
                        : "Correção aplicada.";
                }
            }
            catch (Exception ex) { res["error"] = ex.Message; Log.Write("kziox.install", ex.Message); }
            finally
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                if (deleteArchive) try { File.Delete(archive); } catch { }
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
                    string sha;
                    using (SHA256 hash = SHA256.Create())
                    using (FileStream stream = File.OpenRead(job.DestPath))
                        sha = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    if (sha != AmdnrSha256) throw new IOException("O arquivo do AMDNR não confere com a versão oficial.");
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

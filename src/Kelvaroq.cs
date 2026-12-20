using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class Kelvaroq
    {
        public const string BuildId = "kelvaroq";
        public const string SiteUrl = "https://github.com/fablinoo/kelvaroq";
        public const string DownloadUrl = "https://github.com/fablinoo/kelvaroq/releases";
        public const string DocsUrl = "https://github.com/fablinoo/kelvaroq/tree/main/launcher/docs";
        public const string GitUrl = "https://github.com/fablinoo/kelvaroq";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly object ProbeLock = new object();
        private static DateTime _lastProbeUtc = DateTime.MinValue;
        private static bool _publicAvailable;
        private static string _directDownloadUrl = "";

        private static readonly HashSet<string> IncompatibleDllNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vise_core.dll",
            "dxgi.dll",
            "xinput1_4.dll",
            "xinput1_3.dll",
            "version.dll",
            "dinput8.dll",
            "vicehook.dll",
            "scripthookvi.dll",
            "shvi_core.dll",
            "gtm_host.dll",
            "local_achievements.dll"
        };

        private static readonly HashSet<string> SkipSaveScanDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cache", "shaders", "shader-cache", "pipelines", "pipeline-cache",
            "mods", "logs", "temp", "tmp", "dstorage", "crash", "crashes", "dumps"
        };

        internal static bool IsIsolatedTestRoot()
        {
            try
            {
                string testPrefix = Path.Combine(Path.GetTempPath(), "Haru test ");
                return !string.IsNullOrEmpty(Paths.Root) &&
                       Paths.Root.StartsWith(testPrefix, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string InstallDir()
        {
            string envDir = Environment.GetEnvironmentVariable("HARU_KELVAROQ_DIR");
            if (!string.IsNullOrEmpty(envDir))
            {
                string trimmed = envDir.Trim();
                if (trimmed == "0" || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
                    return "";
                if (Directory.Exists(trimmed) && !string.IsNullOrEmpty(BestExecutable(trimmed)))
                    return Path.GetFullPath(trimmed);
                return "";
            }

            string portableDir = Path.Combine(Paths.Builds, BuildId);
            if (Directory.Exists(portableDir) && !string.IsNullOrEmpty(BestExecutable(portableDir)))
                return Path.GetFullPath(portableDir);

            if (IsIsolatedTestRoot())
                return "";

            string cfgDir = Json.Str(Config.Get("kelvaroq.installDir", ""), "").Trim();
            if (cfgDir.Length > 0 && Directory.Exists(cfgDir) && !string.IsNullOrEmpty(BestExecutable(cfgDir)))
                return Path.GetFullPath(cfgDir);

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] standardCandidates =
            {
                string.IsNullOrEmpty(localApp) ? "" : Path.Combine(localApp, "Programs", "Kelvaroq"),
                string.IsNullOrEmpty(progFiles) ? "" : Path.Combine(progFiles, "Kelvaroq")
            };
            foreach (string cand in standardCandidates)
            {
                if (!string.IsNullOrEmpty(cand) && Directory.Exists(cand) && !string.IsNullOrEmpty(BestExecutable(cand)))
                    return Path.GetFullPath(cand);
            }
            return "";
        }

        public static string DataDir()
        {
            string envData = Environment.GetEnvironmentVariable("HARU_KELVAROQ_DATA");
            if (!string.IsNullOrEmpty(envData))
            {
                string trimmed = envData.Trim();
                if (trimmed == "0" || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
                    return "";
                return Path.GetFullPath(trimmed);
            }

            if (IsIsolatedTestRoot())
                return "";

            string portableData = Path.Combine(Paths.Builds, BuildId, "data");
            if (Directory.Exists(Path.Combine(Paths.Builds, BuildId)) && Directory.Exists(portableData))
                return Path.GetFullPath(portableData);

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localApp)) return "";
            return Path.Combine(localApp, "Kelvaroq");
        }

        public static string LogsDir()
        {
            string envLogs = Environment.GetEnvironmentVariable("HARU_KELVAROQ_LOGS");
            if (!string.IsNullOrEmpty(envLogs))
            {
                string trimmed = envLogs.Trim();
                if (trimmed == "0" || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
                    return "";
                return Path.GetFullPath(trimmed);
            }

            if (IsIsolatedTestRoot())
                return "";

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData)) return "";
            return Path.Combine(appData, "Kelvaroq");
        }

        public static string ModsDir()
        {
            string envData = Environment.GetEnvironmentVariable("HARU_KELVAROQ_DATA");
            if (!string.IsNullOrEmpty(envData))
            {
                string trimmed = envData.Trim();
                if (trimmed == "0" || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
                    return "";
                return Path.Combine(Path.GetFullPath(trimmed), "mods");
            }

            if (IsIsolatedTestRoot()) return "";

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localApp)) return "";
            return Path.Combine(localApp, "Kelvaroq", "mods");
        }

        public static string ActiveModsEnvValue()
        {
            string modsDir = ModsDir();
            if (string.IsNullOrEmpty(modsDir) || !Directory.Exists(modsDir)) return "";

            bool achActive = Achievements.Enabled && Achievements.Installed;
            List<string> dlls = new List<string>();
            try
            {
                foreach (string f in Directory.GetFiles(modsDir, "*.dll", SearchOption.TopDirectoryOnly))
                {
                    string leaf = Path.GetFileName(f);
                    if (string.Equals(leaf, "local_achievements.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        if (achActive) dlls.Add(leaf);
                        continue;
                    }
                    if (IncompatibleDllNames.Contains(leaf)) continue;
                    dlls.Add(leaf);
                }
            }
            catch { }

            dlls.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join(";", dlls.ToArray());
        }

        public static bool IsInstalled()
        {
            string dir = InstallDir();
            return !string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(BestExecutable(dir));
        }

        public static string FindEngineExecutable(string installDir)
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return "";
            foreach (string rel in new[]
            {
                Path.Combine("native", "kelvaroq-engine.exe"),
                Path.Combine(Path.Combine("bin", "native"), "kelvaroq-engine.exe"),
                "kelvaroq-engine.exe"
            })
            {
                string cand = Path.Combine(installDir, rel);
                if (File.Exists(cand)) return cand;
            }
            return "";
        }

        public static string FindLauncherExecutable(string installDir)
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return "";
            foreach (string rel in new[] { "Kelvaroq.exe", Path.Combine("bin", "Kelvaroq.exe") })
            {
                string direct = Path.Combine(installDir, rel);
                if (File.Exists(direct)) return direct;
            }
            return "";
        }

        public static string FindCliExecutable(string installDir)
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return "";
            foreach (string rel in new[]
            {
                "kelvaroq-cli.exe",
                Path.Combine("bin", "kelvaroq-cli.exe"),
                Path.Combine("native", "kelvaroq-cli.exe"),
                Path.Combine(Path.Combine("bin", "native"), "kelvaroq-cli.exe")
            })
            {
                string cand = Path.Combine(installDir, rel);
                if (File.Exists(cand)) return cand;
            }
            return "";
        }

        public static string BestExecutable(string installDir)
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return "";
            string engine = FindEngineExecutable(installDir);
            if (engine.Length > 0) return engine;
            string launcher = FindLauncherExecutable(installDir);
            if (launcher.Length > 0) return launcher;
            string cli = FindCliExecutable(installDir);
            if (cli.Length > 0) return cli;

            foreach (string nativeDir in new[] { Path.Combine(installDir, "native"), Path.Combine(Path.Combine(installDir, "bin"), "native") })
            {
                if (!Directory.Exists(nativeDir)) continue;
                try
                {
                    foreach (string exe in Directory.GetFiles(nativeDir, "kelvaroq*.exe", SearchOption.TopDirectoryOnly))
                        return exe;
                    foreach (string exe in Directory.GetFiles(nativeDir, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        string leaf = Path.GetFileName(exe).ToLowerInvariant();
                        if (leaf.Contains("crash") || leaf.Contains("unins") || leaf.Contains("setup")) continue;
                        return exe;
                    }
                }
                catch { }
            }
            return "";
        }

        public static string ReadVersion(string installDir, string exePath)
        {
            if (!string.IsNullOrEmpty(installDir))
            {
                foreach (string fn in new[] { "VERSION", "version.txt" })
                {
                    string p = Path.Combine(installDir, fn);
                    if (File.Exists(p))
                    {
                        try
                        {
                            string v = File.ReadAllText(p, Encoding.UTF8).Trim();
                            if (v.Length > 0) return v;
                        }
                        catch { }
                    }
                }
                string manifest = Path.Combine(installDir, "build.json");
                if (File.Exists(manifest))
                {
                    try
                    {
                        Dictionary<string, object> obj = Json.Obj(Json.Parse(File.ReadAllText(manifest, Encoding.UTF8)));
                        string v = Json.Str(Json.Opt(obj, "version"), "").Trim();
                        if (v.Length > 0) return v;
                    }
                    catch { }
                }
                foreach (string rn in new[] { Path.Combine(installDir, "RELEASE_NOTES.md"), Path.Combine(Path.Combine(installDir, "bin"), "RELEASE_NOTES.md") })
                {
                    if (!File.Exists(rn)) continue;
                    try
                    {
                        foreach (string line in File.ReadAllLines(rn, Encoding.UTF8))
                        {
                            Match m = Regex.Match((line ?? "").Trim(), @"^#\s*Kelvaroq\s+([^\s]+)", RegexOptions.IgnoreCase);
                            if (m.Success) return m.Groups[1].Value.Trim();
                        }
                    }
                    catch { }
                }
            }

            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                try
                {
                    FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                    string pv = (fvi.ProductVersion ?? "").Trim();
                    if (pv.Length > 0) return pv;
                    string fv = (fvi.FileVersion ?? "").Trim();
                    if (fv.Length > 0) return fv;
                }
                catch { }
            }
            return "local";
        }

        public static List<string> DiscoverSaveDataRoots()
        {
            List<string> roots = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<string> candidateBases = new List<string>();
            string data = DataDir();
            if (!string.IsNullOrEmpty(data) && Directory.Exists(data)) candidateBases.Add(data);
            if (!IsIsolatedTestRoot())
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localApp))
                {
                    string localK = Path.Combine(localApp, "Kelvaroq");
                    if (Directory.Exists(localK) && !candidateBases.Contains(localK))
                        candidateBases.Add(localK);
                }
            }

            foreach (string baseDir in candidateBases)
            {
                int beforeCount = roots.Count;
                ScanSaveRootsRecursive(baseDir, 0, 4, roots, seen);
                if (roots.Count == beforeCount)
                {
                    string directSaves = Path.Combine(baseDir, "saves");
                    try
                    {
                        if (Directory.Exists(directSaves) && Directory.GetFiles(directSaves, "*", SearchOption.AllDirectories).Length > 0)
                        {
                            string norm = Path.GetFullPath(baseDir);
                            if (seen.Add(norm)) roots.Add(norm);
                        }
                    }
                    catch { }
                }
            }
            return roots;
        }

        private static void ScanSaveRootsRecursive(string dir, int depth, int maxDepth, List<string> roots, HashSet<string> seen)
        {
            if (depth > maxDepth || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
            }
            catch { return; }

            string name = Path.GetFileName(dir.TrimEnd('\\', '/'));
            if (depth > 0 && SkipSaveScanDirs.Contains(name)) return;

            if (string.Equals(name, "7952987A", StringComparison.OrdinalIgnoreCase))
            {
                string norm = Path.GetFullPath(dir);
                if (seen.Add(norm)) roots.Add(norm);
                return;
            }
            if (string.Equals(name, "00000000", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(dir, "saves")))
            {
                string norm = Path.GetFullPath(dir);
                if (seen.Add(norm)) roots.Add(norm);
                return;
            }

            if (depth == maxDepth) return;
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    ScanSaveRootsRecursive(sub, depth + 1, maxDepth, roots, seen);
                }
            }
            catch { }
        }

        public static Dictionary<string, object> CheckRequirements(Dictionary<string, object> hw)
        {
            if (hw == null) hw = Hardware.Report();
            string gpuName = Json.Str(Json.PathGetRaw(hw, "gpu.name"), "");
            string vendor = Json.Str(Json.PathGetRaw(hw, "gpu.vendor"), "unknown").ToLowerInvariant();
            int vramMb = Json.Int(Json.PathGetRaw(hw, "gpu.vramMb"), 0);
            bool isSsd = Json.Bool(Json.PathGetRaw(hw, "disk.isSsd"), false);
            int osBuild = Json.Int(Json.PathGetRaw(hw, "os.build"), 0);

            bool gpuOk = false;
            string gpuLower = gpuName.ToLowerInvariant();
            if (vendor == "nvidia")
            {
                gpuOk = gpuLower.Contains("rtx");
            }
            else if (vendor == "amd")
            {
                Match rxMatch = Regex.Match(gpuLower, @"\brx\s*(\d{4})\b");
                if (rxMatch.Success)
                {
                    int modelNum;
                    if (int.TryParse(rxMatch.Groups[1].Value, out modelNum))
                        gpuOk = modelNum >= 6000;
                }
                else
                {
                    gpuOk = gpuLower.Contains("rdna") || gpuLower.Contains("radeon");
                }
            }

            bool vramOk = vramMb >= 7500;
            bool ssdOk = isSsd;
            bool osOk = osBuild >= 19044;
            bool allOk = gpuOk && vramOk && ssdOk && osOk;

            List<string> missing = new List<string>();
            if (!gpuOk) missing.Add("GPU RTX 20+ ou AMD RX 6000+");
            if (!vramOk) missing.Add("8 GB+ VRAM");
            if (!ssdOk) missing.Add("SSD");
            if (!osOk) missing.Add("Windows 10 21H2+ (19044+) ou Windows 11");

            string summary = allOk
                ? "PC compatível com os requisitos oficiais do Kelvaroq."
                : "Atenção: " + string.Join(", ", missing.ToArray()) + ".";

            return new Dictionary<string, object>
            {
                { "ok", allOk },
                { "gpuOk", gpuOk },
                { "vramOk", vramOk },
                { "ssdOk", ssdOk },
                { "osOk", osOk },
                { "summary", summary }
            };
        }

        public static void CheckPublicRelease(bool force)
        {
            lock (ProbeLock)
            {
                if (!force && (DateTime.UtcNow - _lastProbeUtc).TotalMinutes < 30)
                    return;
            }

            string html = Net.Get(DownloadUrl, 12000) ?? "";
            if (html.Length == 0)
            {
                lock (ProbeLock)
                {
                    _lastProbeUtc = DateTime.UtcNow;
                }
                return;
            }

            bool stillPrivate = html.IndexOf("Not available yet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                html.IndexOf("Coming soon", StringComparison.OrdinalIgnoreCase) >= 0;
            string foundUrl = "";
            if (!stillPrivate)
            {
                Match m = Regex.Match(html, @"href\s*=\s*[""']((?:https://[^""'\s>]+|/fablinoo/kelvaroq/releases/download/[^""'\s>]+)\.(?:exe|zip)(?:\?[^""'\s>]*)?)[""']", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    foundUrl = m.Groups[1].Value;
                    if (foundUrl.StartsWith("/", StringComparison.Ordinal))
                        foundUrl = "https://github.com" + foundUrl;
                }
            }

            lock (ProbeLock)
            {
                _publicAvailable = !stillPrivate && foundUrl.Length > 0;
                _directDownloadUrl = foundUrl;
                _lastProbeUtc = DateTime.UtcNow;
            }
        }

        public static Dictionary<string, object> DetectStatus(bool probeOnline)
        {
            if (probeOnline) CheckPublicRelease(true);

            string installDir = InstallDir();
            string exe = BestExecutable(installDir);
            string cliExe = FindCliExecutable(installDir);
            string dataDir = DataDir();
            string logsDir = LogsDir();
            string modsDir = ModsDir();
            bool installed = !string.IsNullOrEmpty(installDir) && !string.IsNullOrEmpty(exe) && File.Exists(exe);

            bool pubAvail;
            string directUrl;
            lock (ProbeLock)
            {
                pubAvail = _publicAvailable;
                directUrl = _directDownloadUrl;
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "installed", installed },
                { "installDir", installDir },
                { "dataDir", dataDir },
                { "logsDir", logsDir },
                { "modsDir", modsDir },
                { "exe", exe },
                { "cliExe", cliExe },
                { "version", installed ? ReadVersion(installDir, exe) : "" },
                { "saveRoots", DiscoverSaveDataRoots() },
                { "publicAvailable", pubAvail },
                { "directDownloadUrl", directUrl },
                { "downloadUrl", DownloadUrl },
                { "docsUrl", DocsUrl },
                { "gitUrl", GitUrl },
                { "requirements", CheckRequirements(Hardware.Report()) }
            };
        }

        public static int SyncNativeDllMods(List<Dictionary<string, object>> allMods)
        {
            if (!IsInstalled()) return 0;
            string modsDir = ModsDir();
            if (string.IsNullOrEmpty(modsDir)) return 0;

            Paths.Ensure(modsDir);
            string indexFile = Path.Combine(modsDir, "haru-managed-kelvaroq.txt");
            HashSet<string> previousManaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(indexFile))
            {
                try
                {
                    foreach (string line in File.ReadAllLines(indexFile, Encoding.UTF8))
                    {
                        string t = (line ?? "").Trim();
                        if (t.Length > 0 && !t.Contains("..")) previousManaged.Add(t);
                    }
                }
                catch { }
            }

            Dictionary<string, string> desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> additive = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> translationRoots = new List<string>();

            if (allMods != null)
            {
                foreach (Dictionary<string, object> mod in allMods)
                {
                    if (!Json.Bool(Json.Opt(mod, "enabled"), false)) continue;
                    string targetBuild = Json.Str(Json.Opt(mod, "targetBuild"), "");
                    if (!string.IsNullOrEmpty(targetBuild) &&
                        !string.Equals(targetBuild, BuildId, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(targetBuild, "kelvaroq-private", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string payload = Json.Str(Json.Opt(mod, "payload"), "");
                    if (string.IsNullOrEmpty(payload) || !Directory.Exists(payload)) continue;

                    CollectCompatiblePayload(payload, modsDir, desired, additive, translationRoots);
                }
            }

            foreach (string tRoot in translationRoots)
            {
                string tradDll = Path.Combine(tRoot, "runtime", "zzz_haru_tradutor.dll");
                if (File.Exists(tradDll))
                    desired["zzz_haru_tradutor.dll"] = tradDll;

                string bbcTsv = Path.Combine(tRoot, "packs", "bbc-mods", "translations.tsv");
                if (File.Exists(bbcTsv))
                    desired["haru-tradutor/translations.tsv"] = bbcTsv;

                string pmTsv = Path.Combine(tRoot, "packs", "pandamart", "pandamart-ptbr.tsv");
                if (File.Exists(pmTsv))
                    desired["haru-tradutor/pandamart-ptbr.tsv"] = pmTsv;

                string tradIni = Path.Combine(tRoot, "packs", "bbc-mods", "haru-tradutor.ini");
                if (File.Exists(tradIni))
                    additive[Path.Combine(modsDir, "haru-tradutor", "haru-tradutor.ini")] = tradIni;
            }

            int syncedCount = 0;
            foreach (KeyValuePair<string, string> kv in desired)
            {
                string destPath = Path.Combine(modsDir, kv.Key.Replace('/', '\\'));
                try
                {
                    Paths.Ensure(Path.GetDirectoryName(destPath));
                    if (!File.Exists(destPath) || LiveSync.SharedReadHash(destPath) != LiveSync.SharedReadHash(kv.Value))
                    {
                        LiveSync.CopyFileShared(kv.Value, destPath);
                    }
                    syncedCount++;
                }
                catch (IOException ex)
                {
                    Log.Write("kelvaroq.mods", kv.Key + " em uso: " + ex.Message);
                }
                catch (Exception ex)
                {
                    Log.Write("kelvaroq.mods", kv.Key + " -> " + ex.Message);
                }
            }

            foreach (KeyValuePair<string, string> kv in additive)
            {
                try
                {
                    if (!File.Exists(kv.Key))
                    {
                        Paths.Ensure(Path.GetDirectoryName(kv.Key));
                        LiveSync.CopyFileShared(kv.Value, kv.Key);
                    }
                }
                catch { }
            }

            foreach (string oldRel in previousManaged)
            {
                if (desired.ContainsKey(oldRel)) continue;
                string oldPath = Path.Combine(modsDir, oldRel.Replace('/', '\\'));
                if (File.Exists(oldPath))
                {
                    try { File.Delete(oldPath); }
                    catch (IOException) { }
                    catch { }
                }
            }

            try
            {
                List<string> finalManaged = new List<string>(desired.Keys);
                finalManaged.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(indexFile, finalManaged.ToArray(), Utf8NoBom);
            }
            catch { }

            return syncedCount;
        }

        private static void CollectCompatiblePayload(
            string payloadDir,
            string modsDir,
            Dictionary<string, string> desired,
            Dictionary<string, string> additive,
            List<string> translationRoots)
        {
            string root = LiveSync.UnwrapPayloadRoot(payloadDir);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;

            if (Directory.Exists(Path.Combine(root, "packs")) ||
                File.Exists(Path.Combine(root, "runtime", "zzz_haru_tradutor.dll")))
            {
                translationRoots.Add(root);
                return;
            }

            bool isBbcPackage = File.Exists(Path.Combine(root, "bin", "bbc_mods.dll"));
            if (isBbcPackage)
            {
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string leaf = Path.GetFileName(f);
                    if (IsIncompatibleKelvaroqFile(lowerRel, leaf)) continue;

                    if (lowerRel == "bin/bbc_mods.dll")
                        desired["bbc_mods.dll"] = f;
                    else if (lowerRel.StartsWith("bin/mods/") && leaf.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        desired[rel.Substring("bin/mods/".Length)] = f;
                    else if (lowerRel.StartsWith("mods/body_studio/presets/"))
                        additive[Path.Combine(modsDir, rel.Substring("mods/".Length).Replace('/', '\\'))] = f;
                    else if (lowerRel.StartsWith("mods/"))
                        desired[rel.Substring("mods/".Length)] = f;
                }
                return;
            }

            bool isMenyooPackage = Directory.Exists(Path.Combine(root, "menyooStuff")) &&
                                   (File.Exists(Path.Combine(root, "dxgi.dll")) ||
                                    File.Exists(Path.Combine(root, "MenyooDX12.dll")) ||
                                    Directory.Exists(Path.Combine(root, "bins")));
            if (isMenyooPackage)
            {
                string dllSrc = Path.Combine(root, "bins", "both", "MenyooDX12.dll");
                if (!File.Exists(dllSrc)) dllSrc = Path.Combine(root, "MenyooDX12.dll");
                if (!File.Exists(dllSrc)) return;
                desired["MenyooDX12.dll"] = dllSrc;

                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string leaf = Path.GetFileName(f);
                    if (lowerRel.StartsWith("menyoostuff/"))
                    {
                        if (string.Equals(leaf, "menyooConfig.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(leaf, "menyooConfig.example.ini", StringComparison.OrdinalIgnoreCase))
                        {
                            additive[Path.Combine(modsDir, "menyooStuff", "menyooConfig.ini")] = f;
                            continue;
                        }
                        desired[rel] = f;
                    }
                    else if (string.Equals(lowerRel, "config/names.json", StringComparison.OrdinalIgnoreCase) && !desired.ContainsKey("menyooStuff/names.json"))
                    {
                        desired["menyooStuff/names.json"] = f;
                    }
                    else if (string.Equals(lowerRel, "config/rvas.json", StringComparison.OrdinalIgnoreCase) && !desired.ContainsKey("menyooStuff/rvas.json"))
                    {
                        desired["menyooStuff/rvas.json"] = f;
                    }
                    else if (string.Equals(lowerRel, "config/menyooconfig.example.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        string dstCfg = Path.Combine(modsDir, "menyooStuff", "menyooConfig.ini");
                        if (!additive.ContainsKey(dstCfg)) additive[dstCfg] = f;
                    }
                }
                return;
            }

            // Generic native DLL package: only sync into Kelvaroq if payload includes at least one safe native .dll
            string[] allFiles = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            bool hasCompatibleDll = false;
            foreach (string f in allFiles)
            {
                string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                string lowerRel = rel.ToLowerInvariant();
                string leaf = Path.GetFileName(f);
                if (IsIncompatibleKelvaroqFile(lowerRel, leaf)) continue;
                if (leaf.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    hasCompatibleDll = true;
                    break;
                }
            }
            if (!hasCompatibleDll) return;

            foreach (string f in allFiles)
            {
                string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                string lowerRel = rel.ToLowerInvariant();
                string leaf = Path.GetFileName(f);
                if (IsIncompatibleKelvaroqFile(lowerRel, leaf)) continue;

                string targetRel = rel;
                if (lowerRel.StartsWith("bin/mods/")) targetRel = rel.Substring("bin/mods/".Length);
                else if (lowerRel.StartsWith("mods/")) targetRel = rel.Substring("mods/".Length);
                if (string.IsNullOrEmpty(targetRel)) continue;

                desired[targetRel] = f;
            }
        }

        private static bool IsIncompatibleKelvaroqFile(string lowerRel, string leaf)
        {
            string lowerLeaf = (leaf ?? "").ToLowerInvariant();
            if (lowerLeaf.EndsWith(".asi") || lowerLeaf.EndsWith(".luau") || lowerLeaf.EndsWith(".apk") ||
                lowerLeaf.EndsWith(".pdb") || lowerLeaf == "vise.ini" || lowerLeaf == "mod.json")
                return true;
            if (IncompatibleDllNames.Contains(lowerLeaf))
                return true;
            if (lowerRel.StartsWith("plugins/") || lowerRel.StartsWith("bin/plugins/") ||
                lowerRel.StartsWith("scripts/") || lowerRel.StartsWith("bin/scripts/") ||
                lowerRel.StartsWith("shvi/") || lowerRel.StartsWith("bin/shvi/") ||
                lowerRel.StartsWith("android/") || lowerRel.StartsWith("dependency/"))
                return true;
            return false;
        }
    }
}

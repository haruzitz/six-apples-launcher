using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class Builds
    {
        internal const string VodkaId = "vodka-custom";
        public const string FrankensteinId = "frankenstein";

        public static bool IsFrankensteinBuild(string id, string exe)
        {
            if (string.Equals(id, FrankensteinId, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(exe) && string.Equals(Path.GetFileName(exe), "frankenstein.exe", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsSuspectNativeBuild(string id, string exe)
        {
            if (IsFrankensteinBuild(id, exe)) return true;
            if (!string.IsNullOrEmpty(exe))
            {
                string leaf = Path.GetFileName(exe).ToLowerInvariant();
                if (leaf == "suspect-native.exe" || leaf == "darner.exe") return true;
            }
            string resolved = ResolveExePath(id, exe);
            if (!string.IsNullOrEmpty(resolved))
            {
                string leaf = Path.GetFileName(resolved).ToLowerInvariant();
                if (leaf == "frankenstein.exe" || leaf == "suspect-native.exe" || leaf == "darner.exe") return true;
            }
            return string.Equals(DetectRunnerEnvPrefix(id, exe), "SUSPECT_NATIVE_", StringComparison.OrdinalIgnoreCase);
        }

        private static string MapFrankensteinLang(string uiLang)
        {
            string l = (uiLang ?? "").Trim().ToLowerInvariant();
            if (l.StartsWith("pt")) return "pt-BR";
            if (l.StartsWith("zh-tw") || l.StartsWith("zh-hk")) return "zh-TW";
            if (l.StartsWith("zh")) return "zh-CN";
            if (l.StartsWith("en")) return "en";
            if (l.StartsWith("es")) return "es";
            if (l.StartsWith("fr")) return "fr";
            if (l.StartsWith("de")) return "de";
            if (l.StartsWith("ru")) return "ru";
            if (l.StartsWith("tr")) return "tr";
            if (l.StartsWith("pl")) return "pl";
            if (l.StartsWith("cs")) return "cs";
            return "auto";
        }
        internal static string VodkaExe
        {
            get
            {
                string envPath = Environment.GetEnvironmentVariable("LARP_HARU_VODKA");
                string[] candidates = !string.IsNullOrEmpty(envPath)
                    ? new[] { envPath }
                    : new[]
                    {
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vodka-custom.exe"),
                        Path.Combine(Paths.Builds, VodkaId, "vodka-custom.exe")
                    };
                foreach (string path in candidates)
                {
                    if (!string.IsNullOrEmpty(path) && File.Exists(path) && Path.IsPathRooted(path) &&
                        string.Equals(Path.GetFileName(path), "vodka-custom.exe", StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(path);
                }
                return "";
            }
        }

        private static readonly object ConsoleLock = new object();
        private static readonly Queue<string> ConsoleLines = new Queue<string>();
        private static readonly Regex ConsoleAnsiRegex = new Regex(@"\x1b\[[0-9;]*[A-Za-z]");
        private static string consoleBuild = "";
        private static string consoleLogPath = "";
        private static long consoleLogBytes;
        private static int consoleSession;
        private static int? consoleExitCode;
        private static volatile int gamePid;
        private static readonly List<Process> companionProcesses = new List<Process>();
        internal static int GamePid { get { return gamePid; } }

        internal static void RequireGameClosed()
        {
            if (gamePid != 0)
            {
                try
                {
                    using (var game = Process.GetProcessById(gamePid))
                        if (!game.HasExited) throw new IOException("Feche o jogo antes de continuar (" + game.ProcessName + " · PID " + game.Id + ").");
                }
                catch (ArgumentException) { }
            }
            if (Kelvaroq.IsIsolatedTestRoot() && Environment.GetEnvironmentVariable("HARU_TEST_ALLOW_HOST_GAME") == "1")
                return;
            foreach (string name in new[] { "cnf", "clancy", "clancy-launcher", "larp", "vodka", "vodka-launcher", "frankenstein", "suspect-native", "kovak", "tequila", "MiniXS", "whiskey-hybrid", "whiskey-hybrid-compat", "Kelvaroq", "kelvaroq", "kelvaroq-cli", "kelvaroq-engine", "kelvaroq-watch", "victory-amd", "victory", "victory-bogdy", "darner", "mothercore", "leila", "miranda", "luna", "mandy", "oceandrive", "jaxe", "vesper", "shadder", "bandaid", "dagorhir", "vividia", "kaixabank", VodkaId })
                foreach (var game in Process.GetProcessesByName(name))
                    using (game)
                        if (!game.HasExited) throw new IOException("Feche o jogo antes de continuar (" + game.ProcessName + " · PID " + game.Id + ").");
        }

        internal static void CheckDstorageCacheUnlocked(string cacheDir)
        {
            if (string.IsNullOrEmpty(cacheDir)) return;
            string dsDir = Path.Combine(cacheDir, "dstorage");
            if (!Directory.Exists(dsDir)) return;
            string indexPath = Path.Combine(dsDir, "index.bin");
            if (!File.Exists(indexPath)) return;
            try
            {
                using (FileStream fs = new FileStream(indexPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }
            }
            catch (IOException)
            {
                throw new IOException("O cache DirectStorage está bloqueado por outro processo (" + indexPath + "). Feche qualquer processo vodka/clancy/victory travado no Gerenciador de Tarefas antes de iniciar.");
            }
        }

        public static Dictionary<string, object> GameConsole()
        {
            lock (ConsoleLock)
                return new Dictionary<string, object> { { "build", consoleBuild }, { "lines", ConsoleLines.ToArray() } };
        }

        internal static int? ConsoleExitCode(int session)
        {
            lock (ConsoleLock) return session == consoleSession ? consoleExitCode : null;
        }

        public static Dictionary<string, object> Readiness(string buildId)
        {
            string game = GameFolder();
            string runner = "";
            foreach (var build in Installed())
                if (Json.Str(Json.Opt(build, "id"), "") == buildId)
                    runner = Json.Str(Json.Opt(build, "exe"), "");
            bool clancy = buildId == "clancy";
            bool kelvaroq = IsKelvaroqBuild(buildId, runner);
            return new Dictionary<string, object>
            {
                { "game", (game.Length > 0 && File.Exists(Path.Combine(game, "game_scarlett_master.exe"))) || kelvaroq },
                { "build", File.Exists(runner) },
                { "directX", kelvaroq || !clancy || File.Exists(Path.Combine(Paths.Builds, "clancy", "bin", "D3D12", "D3D12Core.dll")) },
                { "clancy", clancy },
                { "kelvaroq", kelvaroq }
            };
        }

        private static void WriteConsole(int session, string line)
        {
            if (line == null) return;
            lock (ConsoleLock)
            {
                if (session != consoleSession) return;
                ConsoleLines.Enqueue(line.Length > 2000 ? line.Substring(0, 2000) + "…" : line);
                while (ConsoleLines.Count > 400) ConsoleLines.Dequeue();
                if (!string.IsNullOrEmpty(consoleLogPath) && consoleLogBytes < 4L * 1024L * 1024L)
                {
                    try
                    {
                        string clean = ConsoleAnsiRegex.Replace(line, "") + "\r\n";
                        File.AppendAllText(consoleLogPath, clean, new System.Text.UTF8Encoding(false));
                        consoleLogBytes += clean.Length;
                    }
                    catch { }
                }
            }
        }
        public class BuildPackagePlan
        {
            public string DisplayName = "";
            public string Kind = "zip";
            public List<Dictionary<string, object>> Assets = new List<Dictionary<string, object>>();
            public int Priority = int.MaxValue;
            public long TotalSize;
        }

        private class SplitGroupItem
        {
            public int PartNumber;
            public Dictionary<string, object> Asset;
        }

        private static readonly Regex SplitArchiveRegex = new Regex(@"^(.+\.(zip|7z|rar))\.(\d{3})$", RegexOptions.IgnoreCase);

        private static bool IsNonBuildAssetName(string lower)
        {
            if (string.IsNullOrEmpty(lower)) return true;
            if (lower.Contains("source") || lower.Contains("-src.") || lower.Contains("_src.") ||
                lower.Contains("codigo-fonte") || lower.Contains("pecas-para-compilar") || lower.Contains("compilar") ||
                lower.Contains("linux") || lower.Contains("macos") || lower.Contains("darwin") || lower.Contains("osx") ||
                lower.Contains("symbols") || lower.Contains(".pdb") || lower.Contains("sha256") ||
                lower.Contains(".sig") || lower.Contains(".asc") || lower.Contains("license") ||
                lower.Contains("notice") || lower.Contains("readme") || lower.Contains("catalog"))
                return true;
            return lower.EndsWith(".txt", StringComparison.Ordinal) ||
                   lower.EndsWith(".md", StringComparison.Ordinal) ||
                   lower.EndsWith(".json", StringComparison.Ordinal) ||
                   lower.EndsWith(".apk", StringComparison.Ordinal) ||
                   lower.EndsWith(".deb", StringComparison.Ordinal) ||
                   lower.EndsWith(".rpm", StringComparison.Ordinal) ||
                   lower.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHelperBinaryName(string lower)
        {
            return lower.Contains("launcher") || lower.Contains("setup") || lower.Contains("installer") ||
                   lower.Contains("unins") || lower.Contains("crash") || lower.Contains("updater") ||
                   lower.Contains("vc_redist") || lower.Contains("dxsetup");
        }

        private static int ScoreArchiveCandidate(string baseName, int baseTier, int tieOffset, string vendor, bool forUpdate, bool isLarpCity)
        {
            string lower = (baseName ?? "").ToLowerInvariant();
            bool helper = IsHelperBinaryName(lower);
            if (baseTier >= 20 && helper) return int.MaxValue;

            int score = baseTier + tieOffset;
            if (helper) score += 25;

            if (isLarpCity)
            {
                if (lower.IndexOf("windows", StringComparison.Ordinal) < 0) return int.MaxValue;
                bool isFull = lower.EndsWith("-full.zip", StringComparison.Ordinal);
                bool isUpd = lower.EndsWith("-update.zip", StringComparison.Ordinal);
                if (!forUpdate && isUpd) score += 6;
                if (forUpdate && !isUpd) score += (isFull ? 2 : 5);

                bool isAmdPkg = lower.IndexOf("-amd-", StringComparison.Ordinal) >= 0;
                bool isArcPkg = lower.IndexOf("-arc-", StringComparison.Ordinal) >= 0;
                if (vendor == "amd") score += isAmdPkg ? 0 : (isArcPkg ? 8 : 3);
                else if (vendor == "intel") score += isArcPkg ? 0 : (isAmdPkg ? 8 : 3);
                else score += (!isAmdPkg && !isArcPkg) ? 0 : 8;
                return score;
            }

            bool isUpdateOnly = lower.Contains("-update") || lower.Contains("_update");
            if (isUpdateOnly) score += forUpdate ? -1 : 6;

            bool vendorMatch = (vendor == "amd" && (lower.Contains("amd") || lower.Contains("radeon"))) ||
                               (vendor == "nvidia" && (lower.Contains("nvidia") || lower.Contains("-nv") || lower.Contains("_nv"))) ||
                               (vendor == "intel" && lower.Contains("arc"));
            bool vendorConflict = (vendor == "amd" && (lower.Contains("nvidia") || lower.Contains("-nv") || lower.Contains("_nv") || lower.Contains("-arc"))) ||
                                  (vendor == "nvidia" && (lower.Contains("-amd") || lower.Contains("_amd") || lower.Contains("-arc"))) ||
                                  (vendor == "intel" && (lower.Contains("-amd") || lower.Contains("_amd") || lower.Contains("nvidia")));

            if (vendorConflict) score += 8;
            else if (vendorMatch) score += 0;
            else if (lower.Contains("universal") || lower.Contains("win64") || lower.Contains("windows") || lower.Contains("x64") || lower.Contains("full")) score += 2;
            else score += 4;

            if (lower.Contains("zen5") || lower.Contains("avx512")) score += 3;
            return score;
        }

        public static BuildPackagePlan SelectBuildPackage(List<Dictionary<string, object>> assets, string vendor, bool forUpdate, bool isLarpCity)
        {
            if (assets == null || assets.Count == 0) return null;
            string v = (vendor ?? "").ToLowerInvariant();
            Dictionary<string, List<SplitGroupItem>> splits = new Dictionary<string, List<SplitGroupItem>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> splitExts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            BuildPackagePlan best = null;

            foreach (Dictionary<string, object> asset in assets)
            {
                string name = Json.Str(Json.Opt(asset, "name"), "").Trim();
                if (name.Length == 0) continue;
                string lower = name.ToLowerInvariant();
                if (IsNonBuildAssetName(lower)) continue;

                Match splitMatch = SplitArchiveRegex.Match(name);
                if (splitMatch.Success)
                {
                    string baseArchive = splitMatch.Groups[1].Value;
                    string innerExt = splitMatch.Groups[2].Value.ToLowerInvariant();
                    int partNum;
                    if (int.TryParse(splitMatch.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out partNum) && partNum >= 1)
                    {
                        List<SplitGroupItem> grp;
                        if (!splits.TryGetValue(baseArchive, out grp))
                        {
                            grp = new List<SplitGroupItem>();
                            splits[baseArchive] = grp;
                            splitExts[baseArchive] = innerExt;
                        }
                        grp.Add(new SplitGroupItem { PartNumber = partNum, Asset = asset });
                    }
                    continue;
                }

                string ext = Path.GetExtension(name).ToLowerInvariant();
                string kind = null;
                int baseTier = int.MaxValue;
                if (ext == ".zip") { kind = "zip"; baseTier = 0; }
                else if (ext == ".7z") { kind = "7z"; baseTier = 10; }
                else if (ext == ".rar") { kind = "rar"; baseTier = 10; }
                else if (lower.EndsWith(".tar.gz", StringComparison.Ordinal) || ext == ".tgz") { kind = "tar.gz"; baseTier = 12; }
                else if (ext == ".exe") { kind = "exe"; baseTier = 20; }
                if (kind == null) continue;

                int prio = ScoreArchiveCandidate(name, baseTier, 0, v, forUpdate, isLarpCity);
                if (prio == int.MaxValue) continue;
                if (best == null || prio < best.Priority)
                {
                    best = new BuildPackagePlan();
                    best.DisplayName = name;
                    best.Kind = kind;
                    best.Priority = prio;
                    best.Assets = new List<Dictionary<string, object>> { asset };
                    best.TotalSize = Json.Lng(Json.Opt(asset, "size"), 0);
                }
            }

            foreach (KeyValuePair<string, List<SplitGroupItem>> kv in splits)
            {
                List<SplitGroupItem> parts = kv.Value;
                if (parts.Count < 2) continue;
                parts.Sort(delegate (SplitGroupItem a, SplitGroupItem b) { return a.PartNumber.CompareTo(b.PartNumber); });
                bool contiguous = parts[0].PartNumber == 1;
                for (int i = 1; i < parts.Count && contiguous; i++)
                {
                    if (parts[i].PartNumber != parts[i - 1].PartNumber + 1) contiguous = false;
                }
                if (!contiguous) continue;

                string innerExt = splitExts[kv.Key];
                int baseTier = innerExt == "zip" ? 0 : 10;
                int prio = ScoreArchiveCandidate(kv.Key, baseTier, 1, v, forUpdate, isLarpCity);
                if (prio == int.MaxValue) continue;
                if (best == null || prio < best.Priority)
                {
                    best = new BuildPackagePlan();
                    best.DisplayName = kv.Key;
                    best.Kind = "split-" + innerExt;
                    best.Priority = prio;
                    best.Assets = new List<Dictionary<string, object>>();
                    long total = 0;
                    foreach (SplitGroupItem item in parts)
                    {
                        best.Assets.Add(item.Asset);
                        total += Json.Lng(Json.Opt(item.Asset, "size"), 0);
                    }
                    best.TotalSize = total;
                }
            }

            return best;
        }

        internal static void ResolvePackageChecksums(
            List<Dictionary<string, object>> allAssets,
            BuildPackagePlan plan,
            string[] allowedPrefixes,
            out string combinedSha256,
            out List<string> partSha256s)
        {
            combinedSha256 = "";
            partSha256s = new List<string>();
            if (plan == null || plan.Assets.Count == 0) return;

            for (int i = 0; i < plan.Assets.Count; i++) partSha256s.Add("");

            if (plan.Assets.Count == 1)
            {
                Match digest = Regex.Match(Json.Str(Json.Opt(plan.Assets[0], "digest"), ""), @"^sha256:([0-9a-fA-F]{64})$");
                if (digest.Success) combinedSha256 = digest.Groups[1].Value.ToLowerInvariant();
            }

            List<string> sumTexts = new List<string>();
            foreach (Dictionary<string, object> asset in allAssets)
            {
                string aName = Json.Str(Json.Opt(asset, "name"), "");
                string lowName = aName.ToLowerInvariant();
                bool exactSidecar = string.Equals(aName, plan.DisplayName + ".sha256", StringComparison.OrdinalIgnoreCase);
                bool sumsFile = lowName.Contains("sha256sums") || lowName == "checksums.txt" || lowName == "sha256.txt";
                if (!exactSidecar && !sumsFile) continue;

                string checksumUrl = Json.Str(Json.Opt(asset, "browser_download_url"), "");
                bool urlOk = false;
                if (allowedPrefixes != null)
                {
                    foreach (string pfx in allowedPrefixes)
                    {
                        if (!string.IsNullOrEmpty(pfx) && checksumUrl.StartsWith(pfx, StringComparison.OrdinalIgnoreCase))
                        {
                            urlOk = true;
                            break;
                        }
                    }
                }
                if (!urlOk) continue;

                string checksumText = Net.Get(checksumUrl, 20000) ?? "";
                if (checksumText.Length == 0) continue;

                if (exactSidecar)
                {
                    Match m = Regex.Match(checksumText, @"\b([0-9a-fA-F]{64})\b");
                    if (m.Success && combinedSha256.Length == 0)
                        combinedSha256 = m.Groups[1].Value.ToLowerInvariant();
                }
                else
                {
                    sumTexts.Add(checksumText);
                }
            }

            foreach (string text in sumTexts)
            {
                if (combinedSha256.Length == 0)
                {
                    Match m = Regex.Match(text, @"([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(plan.DisplayName) + @"(?=$|\s)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    if (m.Success) combinedSha256 = m.Groups[1].Value.ToLowerInvariant();
                }
                for (int i = 0; i < plan.Assets.Count; i++)
                {
                    if (partSha256s[i].Length > 0) continue;
                    string partName = Json.Str(Json.Opt(plan.Assets[i], "name"), "");
                    if (partName.Length == 0) continue;
                    Match mp = Regex.Match(text, @"([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(partName) + @"(?=$|\s)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                    if (mp.Success) partSha256s[i] = mp.Groups[1].Value.ToLowerInvariant();
                }
            }
        }

        private static bool IsAllowedReleaseUrl(string url, string[] allowedHosts, string[] allowedPrefixes)
        {
            Uri parsedUrl;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsedUrl) || parsedUrl.Scheme != Uri.UriSchemeHttps)
                return false;
            bool hostOk = false;
            foreach (string h in allowedHosts)
            {
                if (!string.IsNullOrEmpty(h) && string.Equals(parsedUrl.Host, h, StringComparison.OrdinalIgnoreCase))
                {
                    hostOk = true;
                    break;
                }
            }
            if (!hostOk) return false;
            foreach (string pfx in allowedPrefixes)
            {
                if (!string.IsNullOrEmpty(pfx) && url.StartsWith(pfx, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static Dictionary<string, object> DownloadRelease(string id, bool install)
        {
            if (string.Equals(id, "corote", StringComparison.OrdinalIgnoreCase))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Build descontinuada." } };
            Dictionary<string, object> build = null;
            foreach (Dictionary<string, object> candidate in Catalog.Builds(false))
                if (Json.Str(Json.Opt(candidate, "id"), "") == id) { build = candidate; break; }
            if (build == null && string.Equals(id, FrankensteinId, StringComparison.OrdinalIgnoreCase))
                build = Catalog.FrankensteinFeaturedBuild();
            if (build == null) return new Dictionary<string, object> { { "ok", false }, { "error", "Build nao encontrada no catalogo." } };

            string repo = Json.Str(Json.Opt(build, "repo"), "");
            string repoUrl = Json.Str(Json.Opt(build, "repoUrl"), "");
            string releasesUrl = Json.Str(Json.Opt(build, "releasesUrl"), "");
            string gh, gHost, gRepo;
            LocalMods.NormalizeRepoSpec(repo, repoUrl, out gh, out gHost, out gRepo);
            if (string.IsNullOrEmpty(gh) && string.IsNullOrEmpty(gHost) && !string.IsNullOrEmpty(releasesUrl))
                LocalMods.NormalizeRepoSpec("", releasesUrl, out gh, out gHost, out gRepo);

            // Support direct downloadable archive/binary links (e.g. direct .zip/.7z/.rar/.exe URL)
            if (string.IsNullOrEmpty(gh) && (string.IsNullOrEmpty(gHost) || string.IsNullOrEmpty(gRepo)))
            {
                string directUrl = Regex.IsMatch(releasesUrl, @"\.(zip|7z|rar|exe)(?:[?#].*)?$", RegexOptions.IgnoreCase)
                    ? releasesUrl
                    : (Regex.IsMatch(repoUrl, @"\.(zip|7z|rar|exe)(?:[?#].*)?$", RegexOptions.IgnoreCase) ? repoUrl : "");
                Uri dUri;
                if (Uri.TryCreate(directUrl, UriKind.Absolute, out dUri) && dUri.Scheme == Uri.UriSchemeHttps)
                {
                    string dName = Path.GetFileName(dUri.AbsolutePath);
                    dName = Regex.Replace(dName ?? "", @"[^A-Za-z0-9._-]", "_");
                    if (dName.Length == 0) dName = Catalog.Slug(id) + ".zip";
                    string dFolder = install ? Paths.Cache : Path.Combine(Paths.Builds, "_downloads", Catalog.Slug(id));
                    Paths.Ensure(dFolder);
                    string dDest = Path.Combine(dFolder, install ? Guid.NewGuid().ToString("N") + "-" + dName : dName);
                    DownloadJob dJob = Downloads.Start(Json.Str(Json.Opt(build, "name"), id), directUrl, dDest, "build-release");
                    return new Dictionary<string, object>
                    {
                        { "ok", true }, { "job", dJob.ToDict() }, { "filename", dName },
                        { "version", Json.Str(Json.Opt(build, "version"), "direct") },
                        { "archive", dDest }, { "repoUrl", repoUrl }, { "sha256", "" }
                    };
                }
                return new Dictionary<string, object> { { "ok", false }, { "error", "Este build nao informa um repositorio GitHub/Gitea ou pacote direto valido." } };
            }

            bool isGitea = string.IsNullOrEmpty(gh) && !string.IsNullOrEmpty(gHost) && !string.IsNullOrEmpty(gRepo);
            if (!isGitea)
            {
                repo = gh;
                if (!Regex.IsMatch(repo, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "Este build nao informa um repositorio GitHub ou Gitea valido para buscar releases." } };
            }

            bool larp = IsLarpCity(repo, repoUrl);
            string vendor = Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.vendor"), "").ToLowerInvariant();
            string canonicalLookupUrl = isGitea ? ("https://" + gHost + "/" + gRepo) : ("https://github.com/" + repo);
            Dictionary<string, object> release = Mods.LatestBuildReleaseAny(isGitea ? "" : repo, canonicalLookupUrl, true);
            if (release == null) return new Dictionary<string, object> { { "ok", false }, { "error", "Nao foi possivel consultar a ultima release deste projeto." } };

            string resolvedHost = Json.Str(Json.Opt(release, "resolvedHost"), isGitea ? gHost : "github.com");
            string[] allowedHosts = isGitea ? new[] { gHost, resolvedHost } : new[] { "github.com", resolvedHost };
            string[] allowedPrefixes = isGitea
                ? new[] { "https://" + gHost + "/" + gRepo + "/releases/download/", "https://" + resolvedHost + "/" + gRepo + "/releases/download/" }
                : new[] { "https://github.com/" + repo + "/releases/download/" };

            List<Dictionary<string, object>> allAssets = Json.List(Json.Opt(release, "assets"));
            BuildPackagePlan plan = SelectBuildPackage(allAssets, vendor, false, larp);
            if (plan == null)
                return new Dictionary<string, object> { { "ok", false }, { "error", "A ultima release deste port nao oferece um pacote executavel compativel com Windows." } };

            string expectedSha256 = "";
            List<string> partSha256s = new List<string>();
            if (install)
            {
                ResolvePackageChecksums(allAssets, plan, allowedPrefixes, out expectedSha256, out partSha256s);
                if (larp && expectedSha256.Length == 0)
                {
                    if (plan.DisplayName == "larp-v1.3.0-amd-windows-amd-FULL.zip") expectedSha256 = "e767d83f171e1fbbe5526382f6fc766b973d24fcb01e4c45d59fa1bdea256f73";
                    if (plan.DisplayName == "larp-v1.3.0-windows-FULL.zip") expectedSha256 = "4b8e5aa91feb90ff199679624efef402dc9864d11773533fc7d075d734873be7";
                }
                if (expectedSha256.Length == 0 && (id == "clancy" || larp))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "A release não publicou um SHA-256 verificável para o pacote." } };
            }

            List<string> partUrls = new List<string>();
            foreach (Dictionary<string, object> partAsset in plan.Assets)
            {
                string u = Json.Str(Json.Opt(partAsset, "browser_download_url"), "");
                if (!IsAllowedReleaseUrl(u, allowedHosts, allowedPrefixes))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "O link do arquivo da release nao e valido." } };
                partUrls.Add(u);
            }

            string filename = Path.GetFileName(plan.DisplayName);
            filename = Regex.Replace(filename ?? "", @"[^A-Za-z0-9._-]", "_");
            if (filename.Length == 0) return new Dictionary<string, object> { { "ok", false }, { "error", "Nome de arquivo invalido na release." } };
            string folder = install
                ? Paths.Cache
                : Path.Combine(Paths.Builds, "_downloads", Catalog.Slug(id));
            Paths.Ensure(folder);
            string destination = Path.Combine(folder, install ? Guid.NewGuid().ToString("N") + "-" + filename : filename);
            string jobLabel = Json.Str(Json.Opt(build, "name"), id) + " " + Json.Str(Json.Opt(release, "tag_name"), "release");
            DownloadJob job = partUrls.Count > 1
                ? Downloads.StartMultiPart(jobLabel, partUrls, destination, "build-release", plan.TotalSize, install ? partSha256s : null)
                : Downloads.Start(jobLabel, partUrls[0], destination, "build-release");

            return new Dictionary<string, object>
            {
                { "ok", true }, { "job", job.ToDict() }, { "filename", filename },
                { "version", Json.Str(Json.Opt(release, "tag_name"), "latest") },
                { "archive", destination },
                { "repoUrl", canonicalLookupUrl },
                { "sha256", expectedSha256 }
            };
        }

        internal static bool IsLarpCity(string repo, string url)
        {
            string u = (url ?? "").Trim().TrimEnd('/');
            string owner = Updates.OwnerRepo(url);
            return string.Equals(repo, "larpcity/larp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(repo, "gamingwithhomie/larp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(owner, "larpcity/larp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(owner, "gamingwithhomie/larp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u, "https://git.larpcity.xyz", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u, "https://git.larpcity.xyz/larpcity/larp", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsVodkaBuild(string buildId)
        {
            if (string.IsNullOrEmpty(buildId)) return false;
            if (string.Equals(buildId, VodkaId, StringComparison.OrdinalIgnoreCase)) return true;
            if (buildId.StartsWith("vodka", StringComparison.OrdinalIgnoreCase) ||
                buildId.StartsWith("pw-vodka", StringComparison.OrdinalIgnoreCase))
            {
                string found = Optimizer.FindGameExecutable(buildId);
                return !string.IsNullOrEmpty(found) && File.Exists(found);
            }
            string exe = Optimizer.FindGameExecutable(buildId);
            string exeLeaf = string.IsNullOrEmpty(exe) ? "" : Path.GetFileName(exe);
            return string.Equals(exeLeaf, "vodka.exe", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveExePath(string buildId, string exeOrDir)
        {
            if (!string.IsNullOrEmpty(exeOrDir))
                return Directory.Exists(exeOrDir) ? Optimizer.FindExecutableInDirectory(exeOrDir) : exeOrDir;
            return Optimizer.FindGameExecutable(buildId);
        }

        internal static bool IsWhiskeyHybridBuild(string buildId, string exePath)
        {
            if (!string.IsNullOrEmpty(buildId) && buildId.StartsWith("whiskey", StringComparison.OrdinalIgnoreCase))
                return true;
            string exe = ResolveExePath(buildId, exePath);
            if (string.IsNullOrEmpty(exe)) return false;
            string leaf = Path.GetFileName(exe);
            if (string.Equals(leaf, "whiskey-hybrid.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "whiskey-hybrid-compat.exe", StringComparison.OrdinalIgnoreCase))
                return true;
            string exeDir = Path.GetDirectoryName(exe);
            return !string.IsNullOrEmpty(exeDir) && Directory.Exists(Path.Combine(exeDir, "whiskey-shader-replace"));
        }

        internal static bool IsMiniXsBuild(string buildId, string exePath)
        {
            if (!string.IsNullOrEmpty(buildId) &&
                buildId.IndexOf("minixs", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            string exe = ResolveExePath(buildId, exePath);
            if (string.IsNullOrEmpty(exe)) return false;
            return string.Equals(Path.GetFileName(exe), "MiniXS.exe", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsKelvaroqBuild(string buildId, string exePath)
        {
            if (!string.IsNullOrEmpty(buildId) &&
                (string.Equals(buildId, Kelvaroq.BuildId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(buildId, "kelvaroq-private", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (!string.IsNullOrEmpty(exePath))
            {
                string leaf = Path.GetFileName(exePath);
                if (string.Equals(leaf, "Kelvaroq.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(leaf, "kelvaroq-cli.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(leaf, "kelvaroq-engine.exe", StringComparison.OrdinalIgnoreCase))
                    return true;
                string kDir = Kelvaroq.InstallDir();
                if (!string.IsNullOrEmpty(kDir))
                {
                    try
                    {
                        string normExe = Path.GetFullPath(exePath);
                        string normDir = Path.GetFullPath(kDir).TrimEnd('\\') + Path.DirectorySeparatorChar;
                        if (normExe.StartsWith(normDir, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { }
                }
            }
            return false;
        }

        internal static bool IsVictoryBogdyBuild(string buildId, string exePath)
        {
            if (!string.IsNullOrEmpty(buildId) &&
                (buildId.IndexOf("victory-bogdy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 buildId.IndexOf("victory", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            string exe = ResolveExePath(buildId, exePath);
            if (string.IsNullOrEmpty(exe)) return false;
            string leaf = Path.GetFileName(exe).ToLowerInvariant();
            return leaf == "victory-amd.exe" || leaf == "victory.exe" || leaf == "victory-bogdy.exe";
        }

        private static readonly object PrefixCacheLock = new object();
        private static readonly Dictionary<string, string> RunnerPrefixCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal static string DetectRunnerEnvPrefix(string buildId, string exePath)
        {
            if (IsKelvaroqBuild(buildId, exePath) || Cnf.IsBuild(buildId, exePath)) return "";
            if (IsFrankensteinBuild(buildId, exePath)) return "SUSPECT_NATIVE_";
            string exe = ResolveExePath(buildId, exePath);
            if (IsVictoryBogdyBuild(buildId, exePath))
            {
                try
                {
                    if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                    {
                        FileInfo vfi = new FileInfo(exe);
                        if (vfi.Length > 0 && vfi.Length <= 100L * 1024L * 1024L)
                        {
                            string vascii = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exe));
                            if (vascii.Contains("VICTORY_GAME_DIR") && !vascii.Contains("BOGDY_GAME_DIR"))
                                return "VICTORY_";
                        }
                    }
                }
                catch { }
                return "BOGDY_";
            }
            if (!string.IsNullOrEmpty(buildId))
            {
                if (string.Equals(buildId, "clancy", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(buildId, "kaique", StringComparison.OrdinalIgnoreCase))
                    return "CLANCY_";
                if (buildId.IndexOf("kovak", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "KOVAK_";
                if (buildId.IndexOf("tequila", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "TEQUILA_";
            }

            if (string.IsNullOrEmpty(exe)) return "";
            string leaf = Path.GetFileName(exe).ToLowerInvariant();
            if (leaf == "frankenstein.exe" || leaf == "suspect-native.exe" || leaf == "darner.exe") return "SUSPECT_NATIVE_";
            if (leaf == "clancy.exe") return "CLANCY_";
            if (leaf == "kovak.exe") return "KOVAK_";
            if (leaf == "tequila.exe") return "TEQUILA_";
            if (leaf == "vodka.exe" || leaf == "vodka-custom.exe" ||
                leaf == "whiskey-hybrid.exe" || leaf == "whiskey-hybrid-compat.exe" ||
                leaf == "minixs.exe" || leaf == "larp.exe" || leaf == "larp-amd.exe" || leaf == "larp-xmem.exe")
                return "LARP_";

            try
            {
                if (!File.Exists(exe)) return "";
                FileInfo fi = new FileInfo(exe);
                if (fi.Length > 100L * 1024L * 1024L) return "";
                string cacheKey = fi.FullName + "|" + fi.LastWriteTimeUtc.Ticks;
                lock (PrefixCacheLock)
                {
                    string cached;
                    if (RunnerPrefixCache.TryGetValue(cacheKey, out cached)) return cached;
                }
                string ascii = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exe));
                string detected = "";
                if (ascii.Contains("SUSPECT_NATIVE_GAME_DIR")) detected = "SUSPECT_NATIVE_";
                else if (ascii.Contains("KOVAK_GAME_DIR")) detected = "KOVAK_";
                else if (ascii.Contains("CLANCY_GAME_DIR")) detected = "CLANCY_";
                else if (ascii.Contains("LARP_GAME_DIR")) detected = "LARP_";
                else
                {
                    Match m = Regex.Match(ascii, @"\b([A-Z][A-Z0-9]{2,15}_)GAME_DIR\b");
                    if (m.Success) detected = m.Groups[1].Value;
                }
                lock (PrefixCacheLock) { RunnerPrefixCache[cacheKey] = detected; }
                return detected;
            }
            catch { return ""; }
        }

        internal static bool IsKovakBuild(string buildId, string exePath)
        {
            if (!string.IsNullOrEmpty(buildId) &&
                buildId.IndexOf("kovak", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string found = ResolveExePath(buildId, exePath);
                return !string.IsNullOrEmpty(found) && File.Exists(found);
            }
            string exe = ResolveExePath(buildId, exePath);
            if (string.IsNullOrEmpty(exe)) return false;
            if (string.Equals(Path.GetFileName(exe), "kovak.exe", StringComparison.OrdinalIgnoreCase)) return true;
            return string.Equals(DetectRunnerEnvPrefix(buildId, exe), "KOVAK_", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsVodkaSchemaBuild(string buildId, string exePath)
        {
            if (IsSuspectNativeBuild(buildId, exePath)) return false;
            if (IsVodkaBuild(buildId) ||
                IsWhiskeyHybridBuild(buildId, exePath) ||
                IsMiniXsBuild(buildId, exePath) ||
                IsKovakBuild(buildId, exePath))
                return true;
            string pfx = DetectRunnerEnvPrefix(buildId, exePath);
            return pfx.Length > 0 && !string.Equals(pfx, "CLANCY_", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool UsesLarpCliProtocol(string buildId, string exePath)
        {
            if (IsKelvaroqBuild(buildId, exePath) || Cnf.IsBuild(buildId, exePath)) return false;
            if (IsSuspectNativeBuild(buildId, exePath)) return false;
            if (IsVictoryBogdyBuild(buildId, exePath)) return true;
            if (string.Equals(buildId, "clancy", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(buildId, "kaique", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(buildId, "larpcity", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(buildId, VodkaId, StringComparison.OrdinalIgnoreCase) ||
                IsVodkaBuild(buildId) ||
                IsWhiskeyHybridBuild(buildId, exePath) ||
                IsMiniXsBuild(buildId, exePath) ||
                IsKovakBuild(buildId, exePath))
                return true;

            if (!string.IsNullOrEmpty(exePath))
            {
                string leaf = Path.GetFileName(exePath).ToLowerInvariant();
                if (leaf == "clancy.exe" || leaf == "vodka.exe" || leaf == "kovak.exe" || leaf == "tequila.exe" ||
                    leaf == "whiskey-hybrid.exe" || leaf == "whiskey-hybrid-compat.exe" ||
                    leaf == "larp.exe" || leaf == "larp-amd.exe" || leaf == "larp-xmem.exe" || leaf == "minixs.exe")
                    return true;

                if (DetectRunnerEnvPrefix(buildId, exePath).Length > 0)
                    return true;

                try
                {
                    if (File.Exists(exePath) && new FileInfo(exePath).Length <= 100 * 1024 * 1024)
                    {
                        string ascii = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exePath));
                        if (ascii.Contains("--execute") &&
                            (ascii.Contains("--console") || ascii.Contains("--card-budget") ||
                             ascii.Contains("--stream-budget") || ascii.Contains("prepare-shaders")))
                            return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static List<Dictionary<string, object>> Installed()
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            string custom = VodkaExe;
            if (custom.Length != 0)
            {
                string profile = Workspace.BuildFolder(VodkaId);
                result.Add(new Dictionary<string, object>
                {
                    { "id", VodkaId }, { "name", "VODKA Custom" }, { "external", true },
                    { "path", profile }, { "root", profile }, { "size", new FileInfo(custom).Length },
                    { "exe", custom }, { "exeExists", true }, { "saveTransfer", false },
                    { "saveCount", CountFiles(Path.Combine(profile, "data", "7952987A", "saves")) }
                });
            }
            bool hasKelvaroq = false;
            if (Directory.Exists(Paths.Builds))
            {
                foreach (string dir in Directory.GetDirectories(Paths.Builds))
                {
                    string id = Path.GetFileName(dir);
                    if (string.Equals(id, VodkaId, StringComparison.OrdinalIgnoreCase) || id.StartsWith("_", StringComparison.Ordinal)) continue;
                    Dictionary<string, object> manifest = new Dictionary<string, object>();
                    string manifestPath = Path.Combine(dir, "build.json");
                    if (File.Exists(manifestPath))
                    {
                        try { manifest = Json.Obj(Json.Parse(File.ReadAllText(manifestPath))); }
                        catch { manifest = new Dictionary<string, object>(); }
                    }

                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    entry["id"] = id;
                    entry["name"] = Json.Str(Json.Opt(manifest, "name"), PrettyName(id));
                    entry["path"] = dir;
                    entry["size"] = DirectorySizeSafe(dir);
                    try
                    {
                        DirectoryInfo info = new DirectoryInfo(dir);
                        entry["modified"] = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    }
                    catch { entry["modified"] = ""; }
                    entry["origin"] = Json.Str(Json.Opt(manifest, "origin"), "");
                    string externalRoot = Json.Str(Json.Opt(manifest, "root"), "");
                    if (externalRoot.Length == 0) externalRoot = dir;
                    entry["root"] = externalRoot;
                    entry["repoUrl"] = Json.Str(Json.Opt(manifest, "repoUrl"), "");
                    entry["saveTransfer"] = id == "clancy" || id == "kaique" || id == "larpcity" ||
                        IsLarpCity("", Json.Str(entry["repoUrl"], ""));
                    entry["version"] = Json.Str(Json.Opt(manifest, "version"), "");
                    entry["previousVersion"] = Updates.PreviousVersion(id);

                    string exe = Json.Str(Json.Opt(manifest, "exe"), "");
                    string expectedExe = "";
                    if (id == "clancy") expectedExe = Path.Combine(dir, "bin", "clancy.exe");
                    else if (id == "kaique") expectedExe = Path.Combine(dir, "bin", "clancy.exe");
                    else if (id == "larpcity") expectedExe = Path.Combine(dir, "bin", "larp.exe");
                    else if (id == "gta6") expectedExe = Path.Combine(dir, "game_scarlett_master.exe");
                    if (File.Exists(expectedExe)) exe = expectedExe;
                    if (exe.Length > 0 && !File.Exists(exe))
                    {
                        string leaf = Path.GetFileName(exe);
                        string[] relocated = Directory.GetFiles(dir, leaf, SearchOption.AllDirectories);
                        if (relocated.Length > 0)
                        {
                            exe = relocated[0];
                            manifest["exe"] = exe;
                            try { File.WriteAllText(manifestPath, Json.Serialize(manifest)); } catch { }
                        }
                    }
                    if (exe.Length == 0 || !File.Exists(exe))
                    {
                        string found = Optimizer.FindGameExecutable(id);
                        if (!string.IsNullOrEmpty(found) && File.Exists(found)) exe = found;
                    }
                    if (IsKelvaroqBuild(id, exe))
                    {
                        string kBest = Kelvaroq.BestExecutable(dir);
                        if (kBest.Length > 0) exe = kBest;
                        hasKelvaroq = true;
                        entry["isKelvaroq"] = true;
                        entry["dataDir"] = Kelvaroq.DataDir();
                        entry["modsDir"] = Kelvaroq.ModsDir();
                    }
                    entry["exe"] = exe;
                    if (IsFrankensteinBuild(id, exe)) entry["isFrankenstein"] = true;
                    bool hasExe = exe.Length > 0 && File.Exists(exe);
                    entry["exeExists"] = hasExe;
                    entry["saveTransfer"] = id == "clancy" || id == "kaique" || id == "larpcity" ||
                        IsLarpCity("", Json.Str(entry["repoUrl"], "")) || (hasExe && id != VodkaId);
                    bool versionKnown = Json.Str(Json.Opt(entry, "version"), "").Length > 0;
                    if (!versionKnown && id == "clancy" && File.Exists(Path.Combine(dir, "VERSION")))
                        entry["version"] = File.ReadAllText(Path.Combine(dir, "VERSION")).Trim();
                    else if (!versionKnown && id == "kaique" && File.Exists(Path.Combine(dir, "bin", "clancy.exe")))
                        entry["version"] = "local";
                    else if (!versionKnown && id == "larpcity" && File.Exists(Path.Combine(dir, "BUILD.txt")))
                        entry["version"] = File.ReadAllText(Path.Combine(dir, "BUILD.txt")).Trim();
                    else if (!versionKnown && IsKelvaroqBuild(id, exe))
                        entry["version"] = Kelvaroq.ReadVersion(dir, exe);
                    entry["root"] = dir;
                    entry["hasMods"] = Directory.Exists(Path.Combine(dir, "mods")) || Directory.Exists(Path.Combine(dir, "HaruLauncherMods"));
                    entry["saveCount"] = CountFiles(Path.Combine(dir, "data", "7952987A", "saves")) + CountFiles(Path.Combine(dir, "saves"));
                    entry["modCount"] = CountFiles(Path.Combine(dir, "mods")) + CountFiles(Path.Combine(dir, "HaruLauncherMods"));
                    result.Add(entry);
                }
            }

            if (!hasKelvaroq && Kelvaroq.IsInstalled())
            {
                string kDir = Kelvaroq.InstallDir();
                string kExe = Kelvaroq.BestExecutable(kDir);
                string kData = Kelvaroq.DataDir();
                string kMods = Kelvaroq.ModsDir();
                List<string> kSaveRoots = Kelvaroq.DiscoverSaveDataRoots();
                int kSaves = 0;
                foreach (string sr in kSaveRoots)
                {
                    kSaves += CountFiles(Path.Combine(sr, "saves"));
                    if (kSaves == 0) kSaves += CountFiles(sr);
                }
                string modified = "";
                try { modified = new DirectoryInfo(kDir).LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }
                catch { }
                result.Add(new Dictionary<string, object>
                {
                    { "id", Kelvaroq.BuildId },
                    { "name", "Kelvaroq" },
                    { "external", true },
                    { "isKelvaroq", true },
                    { "path", kDir },
                    { "root", kDir },
                    { "dataDir", kData },
                    { "logsDir", Kelvaroq.LogsDir() },
                    { "modsDir", kMods },
                    { "repoUrl", Kelvaroq.SiteUrl },
                    { "version", Kelvaroq.ReadVersion(kDir, kExe) },
                    { "modified", modified },
                    { "size", DirectorySizeSafe(kDir) },
                    { "exe", kExe },
                    { "exeExists", true },
                    { "saveTransfer", kSaveRoots.Count > 0 },
                    { "saveCount", kSaves },
                    { "hasMods", !string.IsNullOrEmpty(kMods) && Directory.Exists(kMods) },
                    { "modCount", CountFiles(kMods) }
                });
            }

            result.Sort(delegate (Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return Json.Str(Json.Opt(b, "modified"), "").CompareTo(Json.Str(Json.Opt(a, "modified"), ""));
            });
            return result;
        }

        /// <summary>Tamanho da pasta sem travar o servidor: retorna cache imediato e calcula em segundo plano.</summary>
        private static readonly Dictionary<string, object[]> SizeCache = new Dictionary<string, object[]>();
        private static readonly HashSet<string> SizeInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static long DirectorySizeSafe(string dir)
        {
            long known = 0L;
            bool shouldRefresh = false;
            lock (SizeCache)
            {
                object[] cached;
                if (SizeCache.TryGetValue(dir, out cached))
                {
                    known = (long)cached[1];
                    if (gamePid == 0 && DateTime.Now - (DateTime)cached[0] >= TimeSpan.FromMinutes(30))
                        shouldRefresh = true;
                }
                else if (gamePid == 0)
                {
                    shouldRefresh = true;
                }

                if (shouldRefresh && !SizeInFlight.Contains(dir))
                {
                    SizeInFlight.Add(dir);
                    string target = dir;
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        long size = 0L;
                        try { size = Net.DirSize(target); } catch { }
                        lock (SizeCache)
                        {
                            SizeCache[target] = new object[] { DateTime.Now, size };
                            SizeInFlight.Remove(target);
                        }
                    });
                }
            }
            return known;
        }

        private static int CountFiles(string dir)
        {
            int count = 0;
            try
            {
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) count++;
            }
            catch { }
            return count;
        }

        public static string PrettyName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "Build";
            string[] parts = id.Split('-');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length > 0) parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            }
            return string.Join(" ", parts);
        }

        public static Dictionary<string, object> Install(string buildId, string name, string archivePath, string sourceUrl, string repoUrl, string version, string archiveSha256)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;
            try
            {
                string id = Catalog.Slug(buildId.Length > 0 ? buildId : name);
                bool larp = IsLarpCity("", repoUrl);
                bool mustVerifySha = id == "clancy" || larp || !string.IsNullOrEmpty(archiveSha256);
                if (mustVerifySha)
                {
                    if (!Regex.IsMatch(archiveSha256 ?? "", @"^[0-9a-fA-F]{64}$"))
                        throw new InvalidDataException("O pacote da build nao tem um SHA-256 valido para verificacao.");
                    string actualSha256;
                    using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                    using (FileStream stream = File.OpenRead(archivePath))
                        actualSha256 = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    if (!string.Equals(actualSha256, archiveSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("O SHA-256 do pacote baixado nao corresponde ao publicado pela release.");
                }

                string dir = Workspace.BuildFolder(id);
                if (Directory.Exists(dir) && !string.IsNullOrEmpty(Optimizer.FindExecutableInDirectory(dir)))
                    throw new IOException("A pasta da build já existe e possui executável. Use Atualizações para preservar a instalação.");

                string stage = Path.Combine(Paths.Cache, "install-" + Guid.NewGuid().ToString("N"));
                Paths.Ensure(stage);
                try
                {
                    StageBuildPackage(archivePath, stage);
                    string unpacked = stage;
                    while (true)
                    {
                        string[] subDirs = Directory.GetDirectories(unpacked);
                        string[] subFiles = Directory.GetFiles(unpacked);
                        if (subDirs.Length == 1 && subFiles.Length == 0)
                            unpacked = subDirs[0];
                        else
                            break;
                    }

                    string stagedExe = Optimizer.FindExecutableInDirectory(unpacked);
                    if (string.IsNullOrEmpty(stagedExe) || !File.Exists(stagedExe))
                    {
                        throw new IOException("Este pacote contém apenas código-fonte e não possui executável compilado (.exe) para Windows.");
                    }

                    // Preserve existing data/ & cache/ if repairing an incomplete build directory
                    string savedData = null, savedCache = null;
                    if (Directory.Exists(dir))
                    {
                        string tempHold = Path.Combine(Paths.Cache, "preserve-" + Guid.NewGuid().ToString("N"));
                        if (Directory.Exists(Path.Combine(dir, "data")))
                        {
                            Paths.Ensure(tempHold);
                            savedData = Path.Combine(tempHold, "data");
                            Directory.Move(Path.Combine(dir, "data"), savedData);
                        }
                        if (Directory.Exists(Path.Combine(dir, "cache")))
                        {
                            Paths.Ensure(tempHold);
                            savedCache = Path.Combine(tempHold, "cache");
                            Directory.Move(Path.Combine(dir, "cache"), savedCache);
                        }
                        Directory.Delete(dir, true);
                    }

                    bool hasBinExe = Directory.Exists(Path.Combine(unpacked, "bin")) &&
                                     !string.IsNullOrEmpty(Optimizer.FindExecutableInDirectory(Path.Combine(unpacked, "bin")));
                    if (hasBinExe)
                    {
                        Directory.Move(unpacked, dir);
                    }
                    else
                    {
                        // Standardize root-level releases (like vodka-win64.zip) into builds/<id>/bin/
                        Paths.Ensure(dir);
                        Directory.Move(unpacked, Path.Combine(dir, "bin"));
                    }

                    if (savedData != null && Directory.Exists(savedData) && !Directory.Exists(Path.Combine(dir, "data")))
                        Directory.Move(savedData, Path.Combine(dir, "data"));
                    if (savedCache != null && Directory.Exists(savedCache) && !Directory.Exists(Path.Combine(dir, "cache")))
                        Directory.Move(savedCache, Path.Combine(dir, "cache"));
                    if (savedData != null || savedCache != null)
                    {
                        string holdDir = Path.GetDirectoryName(savedData ?? savedCache);
                        if (!string.IsNullOrEmpty(holdDir) && Directory.Exists(holdDir))
                        {
                            try { Directory.Delete(holdDir, true); } catch { }
                        }
                    }
                }
                finally
                {
                    if (Directory.Exists(stage))
                    {
                        try { Directory.Delete(stage, true); } catch { }
                    }
                }

                string discovered = Optimizer.FindExecutableInDirectory(dir) ?? "";
                string manifest = Path.Combine(dir, "build.json");
                Dictionary<string, object> meta = new Dictionary<string, object>();
                if (File.Exists(manifest))
                {
                    try { meta = Json.Obj(Json.Parse(File.ReadAllText(manifest))); }
                    catch { meta = new Dictionary<string, object>(); }
                }
                meta["id"] = id;
                meta["name"] = name.Length > 0 ? name : id;
                meta["sourceUrl"] = sourceUrl ?? "";
                meta["repoUrl"] = repoUrl ?? "";
                meta["root"] = dir;
                if (discovered.Length > 0) meta["exe"] = discovered;
                meta["version"] = version ?? "";
                meta["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                File.WriteAllText(manifest, Json.Serialize(meta));

                string dependencyWarning = PreparePortDependencies(id, dir, discovered);
                try { Optimizer.SeedPipelineDiscoveryLists(id); } catch { }
                LiveSync.ProvisionBuild(id, "new-install");

                result["ok"] = true;
                result["id"] = id;
                result["message"] = "Port instalado em builds/" + id + " com seus saves, mods e ajustes vinculados!";
                if (dependencyWarning.Length > 0) result["warning"] = dependencyWarning;
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        internal static void StageBuildPackage(string packagePath, string destDir)
        {
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                throw new FileNotFoundException("Pacote da build nao encontrado.", packagePath ?? "");
            string lower = packagePath.ToLowerInvariant();
            if (lower.EndsWith(".exe", StringComparison.Ordinal))
            {
                Paths.Ensure(destDir);
                string leaf = Path.GetFileName(packagePath);
                leaf = Regex.Replace(leaf ?? "", @"^(?:[0-9a-fA-F]{32}-|update-[0-9a-fA-F]{32}-)", "");
                if (string.IsNullOrEmpty(leaf)) leaf = "game.exe";
                File.Copy(packagePath, Path.Combine(destDir, leaf), true);
                return;
            }
            if (lower.EndsWith(".zip", StringComparison.Ordinal) ||
                lower.EndsWith(".7z", StringComparison.Ordinal) ||
                lower.EndsWith(".rar", StringComparison.Ordinal) ||
                lower.EndsWith(".tar.gz", StringComparison.Ordinal) ||
                lower.EndsWith(".tgz", StringComparison.Ordinal))
            {
                Net.ExtractArchive(packagePath, destDir);
                return;
            }
            throw new IOException("Formato de pacote nao suportado para instalacao: " + Path.GetExtension(packagePath));
        }

        internal static string RuntimesVaultDir
        {
            get { return Path.Combine(Paths.Cache, "runtimes"); }
        }

        private sealed class RuntimeFileSpec
        {
            public string DestName;
            public string SourceEntry;
            public string Sha256;
            public RuntimeFileSpec(string destName, string sourceEntry, string sha256)
            {
                DestName = destName;
                SourceEntry = sourceEntry;
                Sha256 = sha256;
            }
        }

        private sealed class RuntimeComponentSpec
        {
            public string Id;
            public string SubDir;
            public string ArchiveUrl;
            public string ArchiveSha256;
            public string BaseUrl;
            public string PrimaryFile;
            public int MinD3dMinor;
            public RuntimeFileSpec[] Files;
        }

        private static readonly RuntimeComponentSpec[] CoreVodkaRuntimes = new RuntimeComponentSpec[]
        {
            new RuntimeComponentSpec
            {
                Id = "D3D12",
                SubDir = "D3D12",
                ArchiveUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/1.620.2/microsoft.direct3d.d3d12.1.620.2.nupkg",
                ArchiveSha256 = "70489669C2BBEAF318B62D72B0AC3E753D521387BFC848C9763791C4E920BFCC",
                PrimaryFile = "D3D12Core.dll",
                MinD3dMinor = 620,
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("D3D12Core.dll", "build/native/bin/x64/D3D12Core.dll", "70A6D47D335B4A15180544C01A35B84474522A369DC582D85FE057313A3AEAA0"),
                    new RuntimeFileSpec("LICENSE.txt", "LICENSE.txt", "C30B054818F141F016901BBB6260069BED3BDB0EE30BBAD52F389258EC1A50AF"),
                    new RuntimeFileSpec("LICENSE-CODE.txt", "LICENSE-CODE.txt", "903DF5512F7D02609FED0C780A9B704F5A3EEB6E4D84EBE42A29845C81899A3C")
                }
            },
            new RuntimeComponentSpec
            {
                Id = "SDL3",
                SubDir = "",
                ArchiveUrl = "https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20-win32-x64.zip",
                ArchiveSha256 = "368BED8B24E44AD9EA372990814F2343FCFB9E468ABB7F8F4A3BC146C7304752",
                PrimaryFile = "SDL3.dll",
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("SDL3.dll", "SDL3.dll", "66844F10251CC1C10619ED5D8E4E3224F564900EE6D69BA87D63DE782ADDAE40"),
                    new RuntimeFileSpec("sdl3-license.txt", "LICENSE.txt", "1C040B8271B37E5076359F8FD54240E371114112924D2DF81EF87C7D6A1DFDFD")
                }
            },
            new RuntimeComponentSpec
            {
                Id = "FSR",
                SubDir = "fsr",
                BaseUrl = "https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/raw/7539ae8b6568ad29ed78a753404351daf3b5cca7/Kits/FidelityFX",
                PrimaryFile = "amd_fidelityfx_loader_dx12.dll",
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("amd_fidelityfx_loader_dx12.dll", "signedbin/amd_fidelityfx_loader_dx12.dll", "E2191D3C0828BE45EB8AFFD4E3EC0378F2293ADC345B772A7170EDCF3B021ECB"),
                    new RuntimeFileSpec("amd_fidelityfx_upscaler_dx12.dll", "signedbin/amd_fidelityfx_upscaler_dx12.dll", "AAD4FCCCCB29084A655F9A4F9F613BD22C8C03FB4A0F8840148CC6543B4CCACE"),
                    new RuntimeFileSpec("amd_fidelityfx_framegeneration_dx12.dll", "signedbin/amd_fidelityfx_framegeneration_dx12.dll", "E6843252F58B0341A0D80F6A20BC0D840643EE95BC48C22CAC08745344577BB6"),
                    new RuntimeFileSpec("LICENSE.md", "docs/license.md", "32357259B965D6A8001E9E508BA60EDA6034027C5923A7D226FFBAFF813C2BFB")
                }
            },
            new RuntimeComponentSpec
            {
                Id = "XeSS",
                SubDir = "xess",
                ArchiveUrl = "https://github.com/intel/xess/releases/download/v3.0.2/XeSS_SDK_3.0.2.zip",
                ArchiveSha256 = "88B8A373F30E33F3558A77A93E634F11B8132FC3047EA1A8EDEEAD32B8471990",
                PrimaryFile = "libxess.dll",
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("libxess.dll", "bin/libxess.dll", "251659DD84A3E84DE67C886A4186E01F3ECA49B00641906FE38BB6B807E5D5B7"),
                    new RuntimeFileSpec("libxess_fg.dll", "bin/libxess_fg.dll", "EC5E0C65E075570C6EDE72618BB666D0BE0C2E10B2EA9762C0FE8CB8E375AB27"),
                    new RuntimeFileSpec("libxell.dll", "bin/libxell.dll", "D2030DCD694FDA8F2EC7E044B13E6DB8F0B56D4BA9113A5EFAD334E3F3DED8C7"),
                    new RuntimeFileSpec("LICENSE.txt", "LICENSE.txt", "784BE42C39A4A4D03CF85D88E15E59D75828FCA773CE45B8DBFFFBD7EAF208DF")
                }
            },
            new RuntimeComponentSpec
            {
                Id = "DLSS",
                SubDir = "dlss",
                BaseUrl = "https://github.com/NVIDIA/DLSS/raw/9981c6350dc58c0ce21f024fd65e31e851c31689",
                PrimaryFile = "nvngx_dlss.dll",
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("nvngx_dlss.dll", "lib/Windows_x86_64/rel/nvngx_dlss.dll", "D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E"),
                    new RuntimeFileSpec("LICENSE.txt", "LICENSE.txt", "D4216E39EBEF5F9B50A6712EBB37BEEB5379862A67733A9999C651F21592AAF0")
                }
            },
            new RuntimeComponentSpec
            {
                Id = "Streamline",
                SubDir = "streamline",
                ArchiveUrl = "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip",
                ArchiveSha256 = "32041E51DB0CAB709A271B72A352281B690C2ABBD669A827809401A5DD23956B",
                PrimaryFile = "sl.interposer.dll",
                Files = new RuntimeFileSpec[]
                {
                    new RuntimeFileSpec("sl.interposer.dll", "bin/x64/sl.interposer.dll", "B1D7395AEBD7B9722841D64DCF7433680020B6A8E421F851C16D5BA0C2182EDF"),
                    new RuntimeFileSpec("sl.common.dll", "bin/x64/sl.common.dll", "38EEA3B4209AFC455636EA372B5933D65FCC13BECEC6C84D101DCFC4D8648F75"),
                    new RuntimeFileSpec("sl.dlss_g.dll", "bin/x64/sl.dlss_g.dll", "3ED9538DF724993BEA8A050195A6A78B9C8C8A566D5B05ADE477AAB3C390E90F"),
                    new RuntimeFileSpec("sl.reflex.dll", "bin/x64/sl.reflex.dll", "443577E869352436FF7EC8F4D9C90418D3E95368436CE219261E0F4F07A38122"),
                    new RuntimeFileSpec("sl.pcl.dll", "bin/x64/sl.pcl.dll", "5698C38E722318681F215C9FE68E45B9BEDD51378ACC699D8EEE26E961E57770"),
                    new RuntimeFileSpec("nvngx_dlssg.dll", "bin/x64/nvngx_dlssg.dll", "8D59D49B36410DD6B62FEF2503A5871D347415BD85D943FA0848563A95DD50C7")
                }
            }
        };

        internal static bool IsD3D12CoreAtLeast(string path, int minMinor)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(path);
                return fvi.FileMinorPart >= minMinor;
            }
            catch { return false; }
        }

        private static string ComputeFileSha256(string path)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
        }

        private static bool VerifyFileSha256(string path, string expectedHex)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || string.IsNullOrEmpty(expectedHex)) return false;
                return string.Equals(ComputeFileSha256(path), expectedHex, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        internal static bool NeedsVodkaCoreRuntimes(string id, string exePath)
        {
            if (string.Equals(id, "clancy", StringComparison.OrdinalIgnoreCase)) return false;
            if (IsKelvaroqBuild(id, exePath) || IsSuspectNativeBuild(id, exePath)) return false;
            return IsVodkaSchemaBuild(id, exePath) || UsesLarpCliProtocol(id, exePath);
        }

        private static bool IsComponentPrimaryPresent(RuntimeComponentSpec spec, string folder)
        {
            string primaryPath = Path.Combine(folder, spec.PrimaryFile);
            if (!File.Exists(primaryPath)) return false;
            if (spec.MinD3dMinor > 0) return IsD3D12CoreAtLeast(primaryPath, spec.MinD3dMinor);
            try { return new FileInfo(primaryPath).Length > 100000; }
            catch { return false; }
        }

        private static void CopyComponentFiles(RuntimeComponentSpec spec, string srcDir, string destDir)
        {
            Paths.Ensure(destDir);
            foreach (RuntimeFileSpec f in spec.Files)
            {
                string src = Path.Combine(srcDir, f.DestName);
                if (!File.Exists(src)) continue;
                string dst = Path.Combine(destDir, f.DestName);
                if (File.Exists(dst) && spec.MinD3dMinor > 0 && string.Equals(f.DestName, spec.PrimaryFile, StringComparison.OrdinalIgnoreCase) && IsD3D12CoreAtLeast(dst, spec.MinD3dMinor))
                    continue;
                if (spec.MinD3dMinor > 0 && string.Equals(f.DestName, spec.PrimaryFile, StringComparison.OrdinalIgnoreCase) && !IsD3D12CoreAtLeast(src, spec.MinD3dMinor))
                    continue;
                File.Copy(src, dst, true);
            }
        }

        private static bool EnsureRuntimeComponent(RuntimeComponentSpec spec, string exeDir)
        {
            string destDir = string.IsNullOrEmpty(spec.SubDir) ? exeDir : Path.Combine(exeDir, spec.SubDir);
            if (IsComponentPrimaryPresent(spec, destDir)) return true;

            // Tier 1: Shared runtime vault in cache/runtimes/
            string vaultDir = string.IsNullOrEmpty(spec.SubDir) ? RuntimesVaultDir : Path.Combine(RuntimesVaultDir, spec.SubDir);
            if (IsComponentPrimaryPresent(spec, vaultDir))
            {
                CopyComponentFiles(spec, vaultDir, destDir);
                if (IsComponentPrimaryPresent(spec, destDir)) return true;
            }

            // Tier 2: Seed from any existing valid installed build on disk
            if (Directory.Exists(Paths.Builds))
            {
                foreach (string buildDir in Directory.GetDirectories(Paths.Builds))
                {
                    string[] bases = new string[] { Path.Combine(buildDir, "bin"), buildDir };
                    foreach (string b in bases)
                    {
                        string candDir = string.IsNullOrEmpty(spec.SubDir) ? b : Path.Combine(b, spec.SubDir);
                        if (string.Equals(Path.GetFullPath(candDir).TrimEnd('\\'), Path.GetFullPath(destDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!IsComponentPrimaryPresent(spec, candDir)) continue;
                        try
                        {
                            CopyComponentFiles(spec, candDir, vaultDir);
                            CopyComponentFiles(spec, candDir, destDir);
                            if (IsComponentPrimaryPresent(spec, destDir)) return true;
                        }
                        catch (Exception ex)
                        {
                            Log.Write("builds.deps.seed", spec.Id + " <- " + candDir + ": " + ex.Message);
                        }
                    }
                }
            }

            if (Kelvaroq.IsIsolatedTestRoot() && Environment.GetEnvironmentVariable("HARU_TEST_OFFLINE_RUNTIMES") == "1")
                return false;

            // Tier 3: Download directly with SHA-256 verification
            string stage = Path.Combine(Paths.Cache, "rt-" + spec.Id.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N"));
            try
            {
                Paths.Ensure(stage);
                if (!string.IsNullOrEmpty(spec.ArchiveUrl))
                {
                    string archivePath = Path.Combine(stage, "archive.zip");
                    string dlErr;
                    if (!Net.Download(spec.ArchiveUrl, archivePath, null, null, null, out dlErr))
                    {
                        Log.Write("builds.deps.dl", spec.Id + " download failed: " + dlErr);
                        return false;
                    }
                    if (!VerifyFileSha256(archivePath, spec.ArchiveSha256))
                    {
                        Log.Write("builds.deps.dl", spec.Id + " archive SHA-256 mismatch");
                        return false;
                    }
                    using (System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(archivePath))
                    {
                        foreach (RuntimeFileSpec f in spec.Files)
                        {
                            string want = f.SourceEntry.Replace('\\', '/');
                            System.IO.Compression.ZipArchiveEntry entry = null;
                            foreach (System.IO.Compression.ZipArchiveEntry e in zip.Entries)
                            {
                                if (string.Equals((e.FullName ?? "").Replace('\\', '/'), want, StringComparison.OrdinalIgnoreCase))
                                {
                                    entry = e;
                                    break;
                                }
                            }
                            if (entry == null)
                            {
                                Log.Write("builds.deps.dl", spec.Id + " missing entry " + want);
                                return false;
                            }
                            string stagedFile = Path.Combine(stage, f.DestName);
                            Paths.Ensure(Path.GetDirectoryName(stagedFile));
                            System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, stagedFile, true);
                            if (!VerifyFileSha256(stagedFile, f.Sha256))
                            {
                                Log.Write("builds.deps.dl", spec.Id + " file SHA-256 mismatch: " + f.DestName);
                                return false;
                            }
                        }
                    }
                }
                else
                {
                    foreach (RuntimeFileSpec f in spec.Files)
                    {
                        string stagedFile = Path.Combine(stage, f.DestName);
                        string dlErr;
                        if (!Net.Download(spec.BaseUrl + "/" + f.SourceEntry, stagedFile, null, null, null, out dlErr))
                        {
                            Log.Write("builds.deps.dl", spec.Id + " file download failed: " + f.DestName + " (" + dlErr + ")");
                            return false;
                        }
                        if (!VerifyFileSha256(stagedFile, f.Sha256))
                        {
                            Log.Write("builds.deps.dl", spec.Id + " file SHA-256 mismatch: " + f.DestName);
                            return false;
                        }
                    }
                }
                CopyComponentFiles(spec, stage, vaultDir);
                CopyComponentFiles(spec, stage, destDir);
                return IsComponentPrimaryPresent(spec, destDir);
            }
            catch (Exception ex)
            {
                Log.Write("builds.deps.dl", spec.Id + " -> " + ex.Message);
                return false;
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    try { Directory.Delete(stage, true); } catch { }
                }
            }
        }

        public static string PreparePortDependencies(string id, string buildDir, string exePath)
        {
            if (id == "clancy") return PrepareClancyDependencies(buildDir);
            if (Cnf.IsBuild(id, exePath)) return ""; // ships its own matched runtimes
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return "";

            string exeDir = Path.GetDirectoryName(exePath);
            List<string> missingRequired = new List<string>();
            List<string> missingOptional = new List<string>();
            try
            {
                string runtimeScript = Path.Combine(exeDir, "scripts", "get-runtimes.ps1");
                if (!File.Exists(runtimeScript)) runtimeScript = Path.Combine(buildDir, "scripts", "get-runtimes.ps1");
                bool hasRuntimeScript = File.Exists(runtimeScript);

                Dictionary<string, object> hw = Hardware.Report();
                string gpuName = Json.Str(Json.PathGetRaw(hw, "gpu.name"), "");
                string vendor = Json.Str(Json.PathGetRaw(hw, "gpu.vendor"), "").ToLowerInvariant();
                if (string.IsNullOrEmpty(vendor) || vendor == "unknown") vendor = Hardware.VendorOf(gpuName);
                bool needNvidia = vendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

                if (NeedsVodkaCoreRuntimes(id, exePath) || !hasRuntimeScript)
                {
                    foreach (RuntimeComponentSpec spec in CoreVodkaRuntimes)
                    {
                        bool isNvidiaOnly = spec.Id == "DLSS" || spec.Id == "Streamline";
                        if (isNvidiaOnly && !needNvidia) continue;
                        bool isRequired = spec.Id == "D3D12" || spec.Id == "SDL3";
                        try
                        {
                            bool ok = EnsureRuntimeComponent(spec, exeDir);
                            if (!ok)
                            {
                                if (isRequired) missingRequired.Add(spec.Id);
                                else missingOptional.Add(spec.Id);
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Write("builds.deps", id + " / " + spec.Id + " -> " + ex.Message);
                            if (isRequired) missingRequired.Add(spec.Id);
                            else missingOptional.Add(spec.Id);
                        }
                    }
                }

                // Fallback to port-shipped scripts/get-runtimes.ps1 only if components are still missing
                string d3dDest = Path.Combine(exeDir, "D3D12", "D3D12Core.dll");
                string fsrDest = Path.Combine(exeDir, "fsr", "amd_fidelityfx_loader_dx12.dll");
                bool needNvidiaDlss = needNvidia && (
                    !File.Exists(Path.Combine(exeDir, "dlss", "nvngx_dlss.dll")) ||
                    !File.Exists(Path.Combine(exeDir, "streamline", "sl.interposer.dll")));
                if (hasRuntimeScript && (!File.Exists(Path.Combine(exeDir, "SDL3.dll")) || !IsD3D12CoreAtLeast(d3dDest, 620) || !File.Exists(fsrDest) || !Directory.Exists(Path.Combine(exeDir, "xess")) || needNvidiaDlss))
                {
                    string comps = needNvidia
                        ? "D3D12,DLSS,Streamline,MFG,FSR,XeSS,SDL3"
                        : "D3D12,FSR,XeSS,SDL3";
                    string psCmd = "function Get-Command { if ($args -contains 'curl.exe' -or $PSBoundParameters['Name'] -eq 'curl.exe') { return $null }; Microsoft.PowerShell.Core\\Get-Command @PSBoundParameters @args }; & '" + runtimeScript.Replace("'", "''") + "' -Destination '" + exeDir.Replace("'", "''") + "' -Components " + comps;
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -Command \"" + psCmd + "\"");
                    psi.WorkingDirectory = exeDir;
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    using (Process proc = Process.Start(psi))
                    {
                        if (proc != null)
                        {
                            proc.BeginOutputReadLine();
                            proc.BeginErrorReadLine();
                            if (!proc.WaitForExit(180000))
                            {
                                try { proc.Kill(); } catch { }
                                return "Port instalado, mas o download dos runtimes excedeu o tempo limite.";
                            }
                            if (proc.ExitCode != 0 && missingRequired.Count == 0)
                                return "Port instalado, mas parte dos runtimes opcionais não pôde ser baixada automaticamente.";
                        }
                    }
                    missingRequired.RemoveAll(delegate (string item)
                    {
                        if (item == "D3D12") return IsD3D12CoreAtLeast(d3dDest, 620);
                        if (item == "SDL3") return File.Exists(Path.Combine(exeDir, "SDL3.dll"));
                        return false;
                    });
                }
            }
            catch (Exception ex)
            {
                Log.Write("builds.deps", id + " -> " + ex.Message);
            }
            if (missingRequired.Count > 0)
                return "Faltam runtimes obrigatórios (" + string.Join(", ", missingRequired.ToArray()) + "). Verifique sua conexão com a internet e tente novamente.";
            if (missingOptional.Count > 0)
                return "Port instalado, mas parte dos runtimes opcionais (" + string.Join(", ", missingOptional.ToArray()) + ") não pôde ser baixada automaticamente.";
            return "";
        }

        private static string PrepareClancyDependencies(string buildDir)
        {
            string bin = Path.Combine(buildDir, "bin");
            string agility = Path.Combine(bin, "D3D12", "D3D12Core.dll");
            string fsr = Path.Combine(bin, "fsr", "amd_fidelityfx_loader_dx12.dll");
            if (File.Exists(agility) && File.Exists(fsr)) return "";

            string launcher = Path.Combine(buildDir, "Clancy Launcher.exe");
            if (!File.Exists(launcher)) return "Clancy instalado; abra Clancy Launcher.exe uma vez para preparar as dependencias.";
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(launcher, "--get-deps");
                info.WorkingDirectory = buildDir;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;
                using (Process process = Process.Start(info))
                {
                    if (process == null) return "Clancy instalado, mas nao foi possivel preparar as dependencias.";
                    if (!process.WaitForExit(180000))
                    {
                        try { process.Kill(); } catch { }
                        return "O preparo das dependencias do Clancy excedeu o tempo limite. Abra Clancy Launcher.exe para tentar novamente.";
                    }
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    if (process.ExitCode == 0 && File.Exists(agility) && File.Exists(fsr)) return "";
                    Log.Write("builds.clancy-deps", output + " " + error);
                    return "Clancy instalado; nao foi possivel completar as dependencias. Abra Clancy Launcher.exe e use os botoes Baixar do painel Status.";
                }
            }
            catch (Exception ex)
            {
                Log.Write("builds.clancy-deps", ex.Message);
                return "Clancy instalado; falhou o preparo das dependencias. Abra Clancy Launcher.exe para concluir.";
            }
        }

        private sealed class UninstallJob
        {
            public string Id;
            public string BuildId;
            public string Name;
            public bool Done;
            public bool Ok;
            public string Phase;
            public int Percent;
            public int TotalFiles;
            public int DeletedFiles;
            public long FreedBytes;
            public List<string> CleanedTraces = new List<string>();
            public string Message;
            public string Error;
        }

        private static readonly object UninstallLock = new object();
        private static readonly Dictionary<string, UninstallJob> UninstallJobs = new Dictionary<string, UninstallJob>(StringComparer.OrdinalIgnoreCase);

        private static bool IsProtectedBaselineCacheName(string leafLower)
        {
            return leafLower.Contains("truekeys") ||
                   leafLower.Contains("controller-icons") ||
                   leafLower.Contains("nativesettings") ||
                   leafLower.Contains("discord-rpc") ||
                   leafLower.Contains("vise-runner") ||
                   leafLower.Contains("vicecrash") ||
                   leafLower.Contains("scripthook");
        }

        private static void DeleteFileSafe(string path)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!File.Exists(path)) return;
                    try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
                    File.Delete(path);
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 2 || (!(ex is IOException) && !(ex is UnauthorizedAccessException))) throw;
                    System.Threading.Thread.Sleep(40);
                }
            }
        }

        private static void DeleteDirectoryRobust(string dir, Action<int, int, long> onProgress)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            string[] files = new string[0];
            try { files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories); }
            catch { }
            int total = files.Length;
            int deleted = 0;
            long freed = 0;
            long lastTick = Environment.TickCount;

            foreach (string f in files)
            {
                try
                {
                    long len = 0;
                    try { len = new FileInfo(f).Length; } catch { }
                    DeleteFileSafe(f);
                    deleted++;
                    freed += len;
                }
                catch { }
                if (onProgress != null && ((deleted & 127) == 0 || unchecked(Environment.TickCount - lastTick) >= 140))
                {
                    lastTick = Environment.TickCount;
                    onProgress(deleted, total, freed);
                }
            }

            try
            {
                string[] dirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories);
                Array.Sort(dirs, delegate (string a, string b) { return b.Length.CompareTo(a.Length); });
                foreach (string d in dirs)
                {
                    try { File.SetAttributes(d, FileAttributes.Normal); } catch { }
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        try { Directory.Delete(d, false); break; }
                        catch { System.Threading.Thread.Sleep(25); }
                    }
                }
            }
            catch { }

            try
            {
                File.SetAttributes(dir, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch { }

            if (Directory.Exists(dir))
            {
                try
                {
                    string full = Path.GetFullPath(dir).TrimEnd('\\');
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c rmdir /s /q \"\\\\?\\" + full + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit(15000);
                    }
                }
                catch { }
            }

            if (onProgress != null) onProgress(Math.Max(deleted, total), total, freed);
        }

        private static void CleanupBuildTraces(string buildId, string buildDir, Dictionary<string, object> data, List<string> cleaned, ref long freed)
        {
            lock (SizeCache) { SizeCache.Remove(buildDir); }
            RemoveSessionRecord(buildId);
            cleaned.Add("port-sessions");
            LiveSync.ForgetBuild(buildId);
            cleaned.Add("provisioned-builds");

            try
            {
                string selected = Json.Str(Config.Get("build.selected", ""), "");
                if (string.Equals(selected, buildId, StringComparison.OrdinalIgnoreCase))
                {
                    Config.Set("build.selected", "");
                    cleaned.Add("build.selected");
                }
            }
            catch { }

            try
            {
                string dlDir = Path.Combine(Paths.Builds, "_downloads", Catalog.Slug(buildId));
                if (Directory.Exists(dlDir))
                {
                    freed += Net.DirSize(dlDir);
                    DeleteDirectoryRobust(dlDir, null);
                    cleaned.Add("_downloads");
                }
            }
            catch { }

            try
            {
                string bkpBuilds = Path.Combine(Paths.Backups, "builds");
                if (Directory.Exists(bkpBuilds))
                {
                    foreach (string d in Directory.GetDirectories(bkpBuilds, buildId + "-*"))
                    {
                        freed += Net.DirSize(d);
                        DeleteDirectoryRobust(d, null);
                        cleaned.Add("backup:" + Path.GetFileName(d));
                    }
                }
                string bkpNative = Path.Combine(Paths.Backups, "native-settings");
                if (Directory.Exists(bkpNative))
                {
                    foreach (string f in Directory.GetFiles(bkpNative, buildId + "-*"))
                    {
                        try { freed += new FileInfo(f).Length; DeleteFileSafe(f); cleaned.Add("native-bak"); } catch { }
                    }
                }
            }
            catch { }

            try
            {
                if (Directory.Exists(Paths.Cache))
                {
                    string cacheRoot = Path.GetFullPath(Paths.Cache).TrimEnd('\\');
                    string archived = Json.Str(Json.Opt(data, "archive"), "");
                    if (!string.IsNullOrEmpty(archived) && File.Exists(archived))
                    {
                        string fullArch = Path.GetFullPath(archived);
                        string archLeaf = Path.GetFileName(fullArch).ToLowerInvariant();
                        if (fullArch.StartsWith(cacheRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                            !IsProtectedBaselineCacheName(archLeaf))
                        {
                            try { freed += new FileInfo(fullArch).Length; DeleteFileSafe(fullArch); cleaned.Add("cache:" + Path.GetFileName(fullArch)); } catch { }
                        }
                    }

                    string exactZip = Path.Combine(Paths.Cache, "build-" + buildId + ".zip");
                    if (File.Exists(exactZip))
                    {
                        try { freed += new FileInfo(exactZip).Length; DeleteFileSafe(exactZip); cleaned.Add("cache:build-" + buildId + ".zip"); } catch { }
                    }

                    string token = (buildId.Split('-')[0] ?? "").ToLowerInvariant();
                    string repoSlug = Updates.OwnerRepo(Json.Str(Json.Opt(data, "repoUrl"), "")).Replace('/', '_').ToLowerInvariant();
                    foreach (string f in Directory.GetFiles(Paths.Cache))
                    {
                        string leaf = Path.GetFileName(f).ToLowerInvariant();
                        if (IsProtectedBaselineCacheName(leaf)) continue;
                        bool matchZip = token.Length >= 4 && token != "gta6" && token != "haru" && leaf.EndsWith(".zip") &&
                            (leaf.Contains("-" + token + "-") || leaf.Contains("-" + token + ".") || leaf.StartsWith(token + "-") || leaf.StartsWith("build-" + buildId.ToLowerInvariant()));
                        bool matchGh = leaf.StartsWith("gh-") && leaf.EndsWith(".json") &&
                            ((!string.IsNullOrEmpty(repoSlug) && leaf == "gh-" + repoSlug + ".json") ||
                             (token.Length >= 4 && token != "gta6" && token != "clancy" && leaf.EndsWith("_" + token + ".json")));
                        if (matchZip || matchGh)
                        {
                            try { freed += new FileInfo(f).Length; DeleteFileSafe(f); cleaned.Add("cache:" + Path.GetFileName(f)); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool PrepareUninstallIsolation(string buildId, bool deleteFiles, out string error, out string trashDir, out string deleteRoot, out string name, out Dictionary<string, object> data, out long preFreed, out List<string> cleaned)
        {
            error = "";
            trashDir = "";
            deleteRoot = "";
            name = PrettyName(buildId);
            data = new Dictionary<string, object>();
            preFreed = 0;
            cleaned = new List<string>();

            if (string.IsNullOrEmpty(buildId) || string.Equals(buildId, VodkaId, StringComparison.OrdinalIgnoreCase))
            {
                error = "External build / Build externa.";
                return false;
            }
            if (string.Equals(buildId, Kelvaroq.BuildId, StringComparison.OrdinalIgnoreCase) &&
                !Directory.Exists(Path.Combine(Paths.Builds, Kelvaroq.BuildId)))
            {
                error = "O Kelvaroq foi instalado pelo instalador oficial fora do Six Apples. Desinstale-o pelo Windows (Aplicativos Instalados).";
                return false;
            }
            string registry = Workspace.BuildFolder(buildId);
            string manifest = Workspace.BuildManifest(buildId);
            if (File.Exists(manifest))
            {
                try { data = Json.Obj(Json.Parse(File.ReadAllText(manifest))); } catch { data = new Dictionary<string, object>(); }
            }
            else if (!Directory.Exists(registry))
            {
                error = "Build nao encontrada.";
                return false;
            }
            if (Json.Str(Json.Opt(data, "name"), "").Length > 0) name = Json.Str(data["name"], name);

            RequireGameClosed();
            string buildRoot = Path.GetFullPath(Paths.Builds).TrimEnd('\\');
            deleteRoot = registry;
            string fullDeleteRoot = Path.GetFullPath(deleteRoot).TrimEnd('\\');
            if (string.Equals(fullDeleteRoot, buildRoot, StringComparison.OrdinalIgnoreCase) ||
                !fullDeleteRoot.StartsWith(buildRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                error = "Por seguranca, so e permitido apagar builds dentro de " + buildRoot + ".";
                return false;
            }
            string currentGameFolder = GameFolder();
            if (deleteFiles && currentGameFolder.Length > 0 &&
                (string.Equals(fullDeleteRoot, Path.GetFullPath(currentGameFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                 Path.GetFullPath(currentGameFolder).StartsWith(fullDeleteRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                error = "Esta pasta contem o titulo do jogo. Ele nao sera apagado.";
                return false;
            }

            if (deleteFiles && Directory.Exists(deleteRoot))
            {
                try
                {
                    foreach (Process p in Process.GetProcesses())
                    {
                        using (p)
                        {
                            try
                            {
                                string exePath = p.MainModule.FileName;
                                if (!string.IsNullOrEmpty(exePath) && exePath.StartsWith(fullDeleteRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }

                string trashBase = Paths.Ensure(Path.Combine(Paths.Builds, "_trash"));
                string dest = Path.Combine(trashBase, Catalog.Slug(buildId) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                bool moved = false;
                for (int attempt = 0; attempt < 3 && !moved; attempt++)
                {
                    try { Directory.Move(deleteRoot, dest); moved = true; }
                    catch { System.Threading.Thread.Sleep(150); }
                }
                trashDir = moved ? dest : deleteRoot;
            }

            CleanupBuildTraces(buildId, deleteRoot, data, cleaned, ref preFreed);
            return true;
        }

        public static void CleanupTrashAsync()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string trashBase = Path.Combine(Paths.Builds, "_trash");
                    if (!Directory.Exists(trashBase)) return;
                    foreach (string dir in Directory.GetDirectories(trashBase))
                    {
                        DeleteDirectoryRobust(dir, null);
                    }
                    try { if (Directory.GetFileSystemEntries(trashBase).Length == 0) Directory.Delete(trashBase, false); } catch { }
                }
                catch { }
            });
        }

        public static Dictionary<string, object> StartUninstall(string buildId, bool deleteFiles)
        {
            string err, trashDir, deleteRoot, name;
            Dictionary<string, object> data;
            long preFreed;
            List<string> cleaned;
            try
            {
                if (!PrepareUninstallIsolation(buildId, deleteFiles, out err, out trashDir, out deleteRoot, out name, out data, out preFreed, out cleaned))
                    return new Dictionary<string, object> { { "ok", false }, { "error", err } };
            }
            catch (Exception ex)
            {
                return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } };
            }

            string jobId = Guid.NewGuid().ToString("N");
            UninstallJob job = new UninstallJob
            {
                Id = jobId,
                BuildId = buildId,
                Name = name,
                Done = !deleteFiles || string.IsNullOrEmpty(trashDir) || !Directory.Exists(trashDir),
                Ok = true,
                Phase = deleteFiles && !string.IsNullOrEmpty(trashDir) ? "Contando arquivos e preparando remoção…" : "Build removida.",
                Percent = deleteFiles && !string.IsNullOrEmpty(trashDir) ? 12 : 100,
                FreedBytes = preFreed,
                CleanedTraces = cleaned
            };
            lock (UninstallLock) { UninstallJobs[jobId] = job; }

            if (job.Done)
            {
                job.Message = "Build removida sem rastros. " + Fmt.Bytes(job.FreedBytes) + " liberados.";
                Log.Write("builds", "build " + buildId + " removida: " + job.Message);
                return UninstallStatus(jobId);
            }

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    DeleteDirectoryRobust(trashDir, delegate (int delCount, int totalCount, long bytesFreed)
                    {
                        lock (UninstallLock)
                        {
                            job.DeletedFiles = delCount;
                            job.TotalFiles = totalCount;
                            job.FreedBytes = preFreed + bytesFreed;
                            job.Phase = totalCount > 0
                                ? string.Format(CultureInfo.InvariantCulture, "Apagando {0:N0} / {1:N0} arquivos…", delCount, totalCount)
                                : "Removendo pastas…";
                            job.Percent = totalCount > 0 ? Math.Min(98, 15 + (int)Math.Round(delCount * 83.0 / totalCount)) : 90;
                        }
                    });
                    string trashBase = Path.Combine(Paths.Builds, "_trash");
                    try { if (Directory.Exists(trashBase) && Directory.GetFileSystemEntries(trashBase).Length == 0) Directory.Delete(trashBase, false); } catch { }
                    bool stillExists = Directory.Exists(trashDir);
                    lock (UninstallLock)
                    {
                        job.Done = true;
                        job.Ok = !stillExists;
                        job.Percent = 100;
                        job.Phase = stillExists ? "Pasta parcialmente bloqueada pelo Windows." : "Limpeza concluída sem rastros.";
                        job.Error = stillExists ? "Alguns arquivos continuam em uso por outro programa." : "";
                        job.Message = stillExists ? job.Error : "Build removida sem rastros. " + Fmt.Bytes(job.FreedBytes) + " liberados.";
                    }
                    Log.Write("builds", "build " + buildId + " removida (async): " + job.Message);
                }
                catch (Exception ex)
                {
                    lock (UninstallLock)
                    {
                        job.Done = true;
                        job.Ok = false;
                        job.Error = ex.Message;
                        job.Message = ex.Message;
                    }
                }
            });

            return UninstallStatus(jobId);
        }

        public static Dictionary<string, object> UninstallStatus(string jobId)
        {
            lock (UninstallLock)
            {
                UninstallJob job;
                if (string.IsNullOrEmpty(jobId) || !UninstallJobs.TryGetValue(jobId, out job))
                    return new Dictionary<string, object> { { "ok", false }, { "done", true }, { "error", "Tarefa de desinstalação não encontrada." } };
                return new Dictionary<string, object>
                {
                    { "ok", job.Ok },
                    { "async", true },
                    { "jobId", job.Id },
                    { "buildId", job.BuildId },
                    { "name", job.Name },
                    { "done", job.Done },
                    { "phase", job.Phase ?? "" },
                    { "percent", job.Percent },
                    { "totalFiles", job.TotalFiles },
                    { "deletedFiles", job.DeletedFiles },
                    { "freedBytes", job.FreedBytes },
                    { "cleanedTraces", job.CleanedTraces },
                    { "message", job.Message ?? "" },
                    { "error", job.Error ?? "" }
                };
            }
        }

        /// <summary>
        /// Remove uma build por completo, isolando a pasta e limpando rastros de cache/estado.
        /// </summary>
        public static Dictionary<string, object> Uninstall(string buildId, bool deleteFiles)
        {
            string err, trashDir, deleteRoot, name;
            Dictionary<string, object> data;
            long freed;
            List<string> cleaned;
            try
            {
                if (!PrepareUninstallIsolation(buildId, deleteFiles, out err, out trashDir, out deleteRoot, out name, out data, out freed, out cleaned))
                    return new Dictionary<string, object> { { "ok", false }, { "error", err } };
            }
            catch (Exception ex)
            {
                return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } };
            }

            List<string> removed = new List<string>();
            int deletedFiles = 0;
            if (deleteFiles && !string.IsNullOrEmpty(trashDir) && Directory.Exists(trashDir))
            {
                DeleteDirectoryRobust(trashDir, delegate (int delCount, int totalCount, long bytesFreed)
                {
                    deletedFiles = delCount;
                    freed = Math.Max(freed, bytesFreed);
                });
                string trashBase = Path.Combine(Paths.Builds, "_trash");
                try { if (Directory.Exists(trashBase) && Directory.GetFileSystemEntries(trashBase).Length == 0) Directory.Delete(trashBase, false); } catch { }
                if (Directory.Exists(trashDir))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "Nao foi possivel apagar " + deleteRoot + " completamente." } };
                removed.Add(deleteRoot);
            }
            else if (!deleteFiles)
            {
                removed.Add("registry:" + buildId);
            }

            string msg = deleteFiles
                ? "Build removida sem rastros. " + Fmt.Bytes(freed) + " liberados."
                : "Registro da build removido.";
            Log.Write("builds", "build " + buildId + " removida: " + msg);
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "removed", removed },
                { "freedBytes", freed },
                { "deletedFiles", deletedFiles },
                { "cleanedTraces", cleaned },
                { "message", msg }
            };
        }

        /// <summary>Pasta do titulo do jogo (protegida contra exclusao).</summary>
        public static string GameFolder()
        {
            try
            {
                string manifest = Path.Combine(Workspace.GameRoot, "game.json");
                if (File.Exists(manifest))
                {
                    Dictionary<string, object> data = Json.Obj(Json.Parse(File.ReadAllText(manifest)));
                    return Json.Str(Json.Opt(data, "path"), "");
                }
            }
            catch { }
            return "";
        }

        public static Dictionary<string, object> ClancyConfig(string kind, Dictionary<string, object> changes)
        {
            string root = Workspace.BuildFolder("clancy");
            if (!File.Exists(Path.Combine(root, "bin", "clancy.exe")))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Instale o Clancy Larp primeiro." } };
            string file;
            if (kind == "controls") file = Path.Combine(root, "controls.ini");
            else if (kind == "graphics") file = Path.Combine(root, "data", "7952987A", "settings.ini");
            else return new Dictionary<string, object> { { "ok", false }, { "error", "Perfil desconhecido." } };
            string[] keys = kind == "controls"
                ? new[] { "move_up", "move_down", "move_left", "move_right", "sprint", "crouch", "reload", "enter_vehicle", "cover", "weapon_wheel", "focus", "left_stick_drag", "right_stick_drag", "view", "menu", "pause", "shoot_key", "aim_key" }
                : Graphics.SharedKeys;
            List<string> lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file)) : new List<string>();
            Dictionary<string, object> values = new Dictionary<string, object>();
            Dictionary<string, object> shared = kind == "graphics" ? Graphics.ReadShared() : null;
            foreach (string key in keys)
            {
                string pattern = @"^\s*" + key + @"\s*=\s*";
                string value = "";
                foreach (string line in lines)
                    if (Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase))
                        value = Regex.Replace(line, pattern, "", RegexOptions.IgnoreCase).Trim();
                if (shared != null && shared.ContainsKey(key)) value = Json.Str(shared[key], "");
                if (changes != null && changes.ContainsKey(key))
                {
                    value = Json.Str(changes[key], "").Trim();
                    if (!Regex.IsMatch(value, @"^[A-Za-z0-9_, .+-]{0,80}$"))
                        return new Dictionary<string, object> { { "ok", false }, { "error", "Valor inválido em " + key } };
                    if (value.Length > 0 || kind == "controls")
                    {
                        lines.RemoveAll(line => Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase));
                        if (value.Length > 0) lines.Add(key + " = " + value);
                    }
                }
                values[key] = value;
            }
            if (changes != null && changes.Count > 0)
            {
                if (kind == "controls")
                {
                    lines.RemoveAll(line => Regex.IsMatch(line, @"^\s*profile\s*=", RegexOptions.IgnoreCase));
                    lines.Add("profile = custom");
                }
                Paths.Ensure(Path.GetDirectoryName(file));
                File.WriteAllLines(file, lines.ToArray());
            }
            return new Dictionary<string, object> { { "ok", true }, { "values", values }, { "message", "Perfil do Clancy atualizado." } };
        }

        private static bool IsGameFolder(string path)
        {
            string game = GameFolder();
            if (game.Length == 0) return false;
            return string.Equals(path.TrimEnd('\\'), game.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static Dictionary<string, object> Launch(string buildId, bool online, string extraArgs)
        {
            return Launch(buildId, online, extraArgs, "");
        }

        public static Dictionary<string, object> Launch(string buildId, bool online, string extraArgs, string metricsFile)
        {
            lock (Updates.FilesLock) return LaunchLocked(buildId, online, extraArgs, metricsFile);
        }

        private static void ApplyConfiguredResolutionEnv(System.Collections.Specialized.StringDictionary env, string pfx, Dictionary<string, string> ini)
        {
            try
            {
                string resVal = (ini != null && ini.ContainsKey("resolution")) ? (ini["resolution"] ?? "").Trim() : "";
                if (!Regex.IsMatch(resVal, @"^\d{3,5}x\d{3,5}$") &&
                    !string.Equals(resVal, "default", StringComparison.OrdinalIgnoreCase) &&
                    LiveSync.GlobalSettingsSync)
                {
                    resVal = Json.Str(Json.Opt(Graphics.ReadShared(), "resolution"), "").Trim();
                }
                if (Regex.IsMatch(resVal, @"^\d{3,5}x\d{3,5}$"))
                    env[pfx + "RESOLUTION"] = resVal;
                else
                    env.Remove(pfx + "RESOLUTION");
            }
            catch { env.Remove(pfx + "RESOLUTION"); }
        }

        internal static void ConfigureVodka(ProcessStartInfo psi, Dictionary<string, object> hardware)
        {
            ConfigureVodkaForProfile(psi, hardware, Workspace.BuildFolder(VodkaId));
        }

        internal static void ConfigureVodkaForProfile(ProcessStartInfo psi, Dictionary<string, object> hardware, string profile)
        {
            string detected = DetectRunnerEnvPrefix("", psi != null ? psi.FileName : "");
            ConfigureVodkaForProfileWithPrefix(psi, hardware, profile, string.IsNullOrEmpty(detected) ? "LARP_" : detected);
        }

        internal static void ConfigureVodkaForProfileWithPrefix(ProcessStartInfo psi, Dictionary<string, object> hardware, string profile, string pfx)
        {
            if (string.IsNullOrEmpty(pfx)) pfx = "LARP_";
            string bin = Path.GetDirectoryName(psi.FileName);
            var env = psi.EnvironmentVariables;
            env[pfx + "GAME_DIR"] = GameFolder();
            env[pfx + "DATA_DIR"] = Path.Combine(profile, "data");
            env[pfx + "CACHE_DIR"] = Path.Combine(profile, "cache");
            env[pfx + "CONTROLS_INI"] = Path.Combine(profile, "controls.ini");
            if (env["LARP_HARU_AUTO"] == "0" || env[pfx + "HARU_AUTO"] == "0") return;

            bool isExternalCustom = string.Equals(
                Path.GetFullPath(profile).TrimEnd('\\'),
                Path.GetFullPath(Workspace.BuildFolder(VodkaId)).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
            bool isBogdyPrefix = string.Equals(pfx, "BOGDY_", StringComparison.OrdinalIgnoreCase);
            string profileLeaf = Path.GetFileName((profile ?? "").TrimEnd('\\')) ?? "";
            bool isRdnaFork = profileLeaf.IndexOf("rdna", StringComparison.OrdinalIgnoreCase) >= 0;
            string exeName = Path.GetFileName(psi.FileName);
            bool isStockVodka = !isExternalCustom && !isBogdyPrefix && !isRdnaFork &&
                string.Equals(pfx, "LARP_", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(exeName, "vodka.exe", StringComparison.OrdinalIgnoreCase);

            string name = Json.Str(Json.PathGetRaw(hardware, "gpu.name"), "");
            int mb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            string vendor = Hardware.VendorOf(name);
            bool isNvidia = vendor == "nvidia";
            bool rtx = isNvidia && name.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

            string shaderReplaceAmd = Path.Combine(bin, "shader-replace-amd");
            string shaderReplace = (vendor == "amd" && Directory.Exists(shaderReplaceAmd))
                ? shaderReplaceAmd
                : Path.Combine(bin, "shader-replace");
            if (Directory.Exists(shaderReplace)) env[pfx + "SHADER_REPLACE"] = shaderReplace;
            else env.Remove(pfx + "SHADER_REPLACE");

            if (!isExternalCustom)
            {
                string rootMods = Path.Combine(profile, "mods");
                if (!isBogdyPrefix && Directory.Exists(rootMods) &&
                    !string.Equals(Path.GetFullPath(rootMods).TrimEnd('\\'), Path.GetFullPath(Path.Combine(bin, "mods")).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    env[pfx + "MODS_DIR"] = rootMods;
                else
                    env.Remove(pfx + "MODS_DIR");
            }

            string iniPath = Path.Combine(profile, "data", "7952987A", "settings.ini");
            bool letEngineReadSettingsIni = isBogdyPrefix && File.Exists(iniPath);
            Dictionary<string, string> ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(iniPath))
                {
                    foreach (string rawLine in File.ReadAllLines(iniPath))
                    {
                        string line = (rawLine ?? "").Trim();
                        if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                        int eq = line.IndexOf('=');
                        if (eq < 1) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Split(';', '#')[0].Trim();
                        if (k.Length > 0 && v.Length > 0) ini[k] = v;
                    }
                }
            }
            catch { }

            foreach (string key in new[] { "DLSS_INT8", "DLSS_INT8_DIR", "DLSS_INT8_FG", "DLSS_PATH", "MFG_UNLOCKER", "STREAMLINE_DIR" })
                env.Remove(pfx + key);
            if (rtx)
            {
                string dlssDir = Path.Combine(bin, "dlss");
                if (Directory.Exists(dlssDir)) env[pfx + "DLSS_PATH"] = dlssDir;
                string int8Setting = ini.ContainsKey("dlss_int8") ? ini["dlss_int8"].Trim().ToLowerInvariant() : "";
                bool allowInt8 = !isStockVodka || (int8Setting == "on" || int8Setting == "1" || int8Setting == "true" || int8Setting == "auto-int8");
                string dir = Path.Combine(bin, "dlss-int8");
                if (allowInt8 && File.Exists(Path.Combine(dir, "dlssg_sm86.dll")))
                {
                    env[pfx + "DLSS_INT8"] = "auto-int8";
                    env[pfx + "DLSS_INT8_DIR"] = dir;
                    env[pfx + "DLSS_INT8_FG"] = "0";
                }
                if (!isExternalCustom)
                {
                    string slDir = Path.Combine(bin, "streamline");
                    if (Directory.Exists(slDir) && File.Exists(Path.Combine(slDir, "sl.interposer.dll")))
                        env[pfx + "STREAMLINE_DIR"] = slDir;
                    string mfgSetting = ini.ContainsKey("mfg_unlocker") ? ini["mfg_unlocker"].Trim().ToLowerInvariant() : "";
                    bool mfgOn = (mfgSetting == "on" || mfgSetting == "1" || mfgSetting == "true");
                    string mfgDll = Path.Combine(bin, "mfg", "MFGUnlocker.dll");
                    if (mfgOn && File.Exists(mfgDll))
                        env[pfx + "MFG_UNLOCKER"] = mfgDll;
                }
            }

            string fsrBinDir = Path.Combine(bin, "fsr");
            if (Directory.Exists(fsrBinDir)) env[pfx + "FSR_PATH"] = fsrBinDir;
            else env.Remove(pfx + "FSR_PATH");
            string xessBinDir = Path.Combine(bin, "xess");
            if (Directory.Exists(xessBinDir)) env[pfx + "XESS_PATH"] = xessBinDir;
            else env.Remove(pfx + "XESS_PATH");

            if (isStockVodka)
            {
                // Stock VODKA (vodka.exe): do not override settings.ini or inject experimental fork flags.
                foreach (string k in new[] {
                    "UPSCALER", "UPSCALER_SCALE", "SHARPENING", "FRAME_GENERATOR", "FRAME_GENERATION",
                    "XESS_FG", "VRS", "WEATHER_FIX", "RESOLUTION", "KEPT_MIPS_MB", "PRELOAD_NO_DEPTH",
                    "HIDE_PIPELINE_BANNER", "PIPELINE_BANNER", "DRIVER_CACHE_TRIM", "ARENA_KEEP", "BG_ECORES",
                    "DSTORAGE_CACHE_GB", "DSTORAGE_WORKERS", "DSTORAGE_STAGING_MB", "SUBRENDER_WORKERS",
                    "IN_WORLD_PIPELINE_WORKERS", "PIPELINE_WORKERS", "THIN_THREADS", "THIN_PRIORITY",
                    "THIN_EARLY_PRIORITY", "TITLE_PRIORITY_MAX", "SUBMIT_SPIN", "EVEN_PACING", "COPY_SLAB",
                    "ALIAS_SHARE", "INFLATE_CACHE_MB", "KEEP_DRAWN_PIPELINES", "LAZY_PIPELINES",
                    "TEX_BLOCK_MB", "RT_POSITIONS_MB", "TILES_AFTER_COPIES", "RESIDENCY_ALIAS_POOL",
                    "COMPACT_TEXTURES", "OPT_VIEW_MIRROR", "UPLOAD_HEAP_RETAIN"
                })
                {
                    env.Remove(pfx + k);
                }
                ApplyConfiguredResolutionEnv(env, pfx, ini);
                ApplyVodkaInputConflictGuardWithPrefix(env, bin, GameFolder(), pfx);
                return;
            }

            if (letEngineReadSettingsIni)
            {
                // Leave settings.ini options unset in env so Bogdy reads builds\victory-bogdy\data\7952987A\settings.ini
                // directly without locking those rows in the F10 menu.
                foreach (string k in new[] {
                    "UPSCALER", "UPSCALER_SCALE", "SHARPENING", "FRAME_GENERATOR", "FRAME_GENERATION",
                    "XESS_FG", "VRS", "WEATHER_FIX", "RESOLUTION"
                })
                {
                    env.Remove(pfx + k);
                }
            }
            else
            {
                string upscalerVal = ini.ContainsKey("upscaler") ? ini["upscaler"].ToLowerInvariant() : "";
                if (!((upscalerVal == "off" || upscalerVal == "dlss" || upscalerVal == "fsr" || upscalerVal == "xess") && (rtx || upscalerVal != "dlss")))
                    upscalerVal = rtx ? "dlss" : "fsr";
                env[pfx + "UPSCALER"] = upscalerVal;

                string scaleVal = ini.ContainsKey("upscaler_mode") ? ini["upscaler_mode"].ToLowerInvariant() : "";
                if (scaleVal != "native" && scaleVal != "ultra quality" && scaleVal != "quality" &&
                    scaleVal != "balanced" && scaleVal != "performance" && scaleVal != "ultra performance")
                    scaleVal = (mb > 0 && mb <= 8700) ? "balanced" : "quality";
                if (pfx == "LARP_") env[pfx + "UPSCALER_SCALE"] = scaleVal;
                else env.Remove(pfx + "UPSCALER_SCALE");

                string sharpVal = ini.ContainsKey("upscaler_sharpening") ? ini["upscaler_sharpening"].ToLowerInvariant() : "";
                if (string.IsNullOrEmpty(sharpVal) || sharpVal == "default") sharpVal = "0.7";
                env[pfx + "SHARPENING"] = sharpVal;

                string fgGen = isExternalCustom ? "xess" : (rtx ? "dlss" : "fsr");
                string fgMode = isExternalCustom ? "2x" : "off";
                if (!isExternalCustom)
                {
                    string iniFgGen = ini.ContainsKey("frame_generator") ? ini["frame_generator"].ToLowerInvariant() : "";
                    if ((iniFgGen == "dlss" || iniFgGen == "fsr" || iniFgGen == "xess") && (rtx || iniFgGen != "dlss"))
                        fgGen = iniFgGen;
                    string iniFgMode = ini.ContainsKey("frame_generation") ? ini["frame_generation"].ToLowerInvariant() : "";
                    if (iniFgMode == "off" || iniFgMode == "2x" || iniFgMode == "3x" || iniFgMode == "4x")
                        fgMode = iniFgMode;
                }
                if (fgGen == "xess" && fgMode != "off")
                    env[pfx + "XESS_FG"] = "2";
                else
                    env.Remove(pfx + "XESS_FG");
                env[pfx + "FRAME_GENERATOR"] = fgGen;
                env[pfx + "FRAME_GENERATION"] = fgMode;
            }

            if (isExternalCustom)
            {
                env[pfx + "KEPT_MIPS_MB"] = mb >= 12000 ? "2560" : mb >= 8000 ? "1024" : "256";
            }
            else if (!letEngineReadSettingsIni)
            {
                env[pfx + "KEPT_MIPS_MB"] = mb >= 16000 ? "2560" : mb >= 11500 ? "1536" : mb >= 9500 ? "1024" : mb >= 7500 ? "512" : "256";
            }
            if (!letEngineReadSettingsIni)
            {
                string vrsIni = ini.ContainsKey("vrs_enabled") ? ini["vrs_enabled"].ToLowerInvariant() : "";
                env[pfx + "VRS"] = (!isExternalCustom && (vendor == "amd" || vrsIni == "off" || vrsIni == "0" || vrsIni == "false")) ? "0" : "1";
            }
            env[pfx + "PRELOAD_NO_DEPTH"] = "auto";
            if (!isExternalCustom && !isBogdyPrefix)
            {
                int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
                if (Optimizer.IsAutoEnabled)
                {
                    int cores = Math.Max(4, Environment.ProcessorCount);
                    int subrender = cores >= 10 ? 5 : 4;
                    int thin = cores <= 8 ? 3 : Math.Min(6, Math.Max(4, cores / 2));
                    int dsWorkers = Math.Min(4, Math.Max(2, cores / 3));
                    if (isNvidia) env[pfx + "DRIVER_CACHE_TRIM"] = "1";
                    else env[pfx + "DRIVER_CACHE_TRIM"] = "0";
                    env[pfx + "ARENA_KEEP"] = (Optimizer.Mode == "aggressive" || ramMb < 20000 || (mb > 0 && mb < 7500)) ? "0" : "128";
                    env[pfx + "BG_ECORES"] = "1";
                    env[pfx + "DSTORAGE_CACHE_GB"] = "12";
                    env[pfx + "DSTORAGE_WORKERS"] = dsWorkers.ToString(CultureInfo.InvariantCulture);
                    env[pfx + "DSTORAGE_STAGING_MB"] = (mb > 0 && mb <= 10500) ? "32" : "128";
                    env[pfx + "SUBRENDER_WORKERS"] = subrender.ToString(CultureInfo.InvariantCulture);
                    env[pfx + "IN_WORLD_PIPELINE_WORKERS"] = cores <= 12 ? "1" : (cores >= 8 ? "2" : "1");
                    env[pfx + "PIPELINE_WORKERS"] = cores <= 12 ? "4" : "6";
                    env[pfx + "THIN_THREADS"] = thin.ToString(CultureInfo.InvariantCulture);
                    env[pfx + "THIN_PRIORITY"] = "above_normal";
                    env[pfx + "THIN_EARLY_PRIORITY"] = "1";
                    env[pfx + "TITLE_PRIORITY_MAX"] = "1";
                    env[pfx + "SUBMIT_SPIN"] = cores <= 12 ? "0" : "1";
                    env[pfx + "EVEN_PACING"] = "1";
                    env[pfx + "COPY_SLAB"] = "1";
                    env[pfx + "ALIAS_SHARE"] = (mb > 0 && mb <= 11500) ? "1" : "0";
                    env[pfx + "INFLATE_CACHE_MB"] = ramMb >= 24000 ? "384" : "192";
                    env[pfx + "KEEP_DRAWN_PIPELINES"] = ramMb >= 20000 ? "1" : "0";
                    env[pfx + "LAZY_PIPELINES"] = "1";
                    if (mb > 0 && mb <= (isNvidia ? 6600 : 8700))
                    {
                        env[pfx + "TEX_BLOCK_MB"] = "16";
                        env[pfx + "RT_POSITIONS_MB"] = "256";
                        env[pfx + "TILES_AFTER_COPIES"] = "1";
                        env[pfx + "RESIDENCY_ALIAS_POOL"] = "1";
                        env[pfx + "COMPACT_TEXTURES"] = "1";
                        env[pfx + "OPT_VIEW_MIRROR"] = "1";
                        env[pfx + "UPLOAD_HEAP_RETAIN"] = "1";
                    }
                    else
                    {
                        env.Remove(pfx + "TEX_BLOCK_MB");
                        env.Remove(pfx + "RT_POSITIONS_MB");
                        env.Remove(pfx + "TILES_AFTER_COPIES");
                        env.Remove(pfx + "RESIDENCY_ALIAS_POOL");
                        env.Remove(pfx + "COMPACT_TEXTURES");
                        env.Remove(pfx + "OPT_VIEW_MIRROR");
                        env.Remove(pfx + "UPLOAD_HEAP_RETAIN");
                    }
                }
                else
                {
                    foreach (string k in new[] {
                        "DRIVER_CACHE_TRIM", "ARENA_KEEP", "BG_ECORES", "DSTORAGE_CACHE_GB", "DSTORAGE_WORKERS",
                        "DSTORAGE_STAGING_MB", "SUBRENDER_WORKERS", "IN_WORLD_PIPELINE_WORKERS", "PIPELINE_WORKERS",
                        "THIN_THREADS", "THIN_PRIORITY", "THIN_EARLY_PRIORITY", "TITLE_PRIORITY_MAX", "SUBMIT_SPIN",
                        "EVEN_PACING", "COPY_SLAB", "ALIAS_SHARE", "INFLATE_CACHE_MB", "KEEP_DRAWN_PIPELINES",
                        "LAZY_PIPELINES", "TEX_BLOCK_MB", "RT_POSITIONS_MB", "TILES_AFTER_COPIES",
                        "RESIDENCY_ALIAS_POOL", "COMPACT_TEXTURES", "OPT_VIEW_MIRROR", "UPLOAD_HEAP_RETAIN"
                    })
                    {
                        env.Remove(pfx + k);
                    }
                }
                string weatherVal = ini.ContainsKey("weather_fix") ? ini["weather_fix"].ToLowerInvariant() : "";
                if (weatherVal == "on" || weatherVal == "1" || weatherVal == "true")
                    env[pfx + "WEATHER_FIX"] = "1";
                else
                    env.Remove(pfx + "WEATHER_FIX");
            }
            if (!isBogdyPrefix)
            {
                ApplyConfiguredResolutionEnv(env, pfx, ini);
            }
            if (isExternalCustom)
            {
                env[pfx + "HIDE_PIPELINE_BANNER"] = "1";
            }
            else
            {
                env.Remove(pfx + "HIDE_PIPELINE_BANNER");
                env[pfx + "PIPELINE_BANNER"] = "startup";
            }
            env[pfx + "PROMPTS"] = "xbox";
            ApplyVodkaInputConflictGuardWithPrefix(env, bin, GameFolder(), pfx);
        }

        internal static void ConfigureMiniXS(ProcessStartInfo psi, Dictionary<string, object> hardware, string profile)
        {
            string bin = Path.GetDirectoryName(psi.FileName);
            var env = psi.EnvironmentVariables;
            string gameDir = GameFolder();
            env["LARP_GAME_DIR"] = gameDir;
            env["LARP_DATA_DIR"] = Path.Combine(profile, "data");
            env["LARP_CACHE_DIR"] = Path.Combine(profile, "cache");
            env["LARP_CONTROLS_INI"] = Path.Combine(profile, "controls.ini");
            if (env["LARP_HARU_AUTO"] == "0") return;

            int cores = Math.Max(4, Environment.ProcessorCount);
            int mb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
            string name = Json.Str(Json.PathGetRaw(hardware, "gpu.name"), "");
            string vendor = Hardware.VendorOf(name);
            bool isNvidia = vendor == "nvidia";
            bool rtx = isNvidia && name.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

            Dictionary<string, string> ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string iniPath = Path.Combine(profile, "data", "7952987A", "settings.ini");
                if (File.Exists(iniPath))
                {
                    foreach (string rawLine in File.ReadAllLines(iniPath))
                    {
                        string line = (rawLine ?? "").Trim();
                        if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                        int eq = line.IndexOf('=');
                        if (eq < 1) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Split(';', '#')[0].Trim();
                        if (k.Length > 0 && v.Length > 0) ini[k] = v;
                    }
                }
            }
            catch { }

            string resVal = ini.ContainsKey("resolution") ? ini["resolution"] : "";
            env["LARP_RESOLUTION"] = Regex.IsMatch(resVal, @"^\d{3,5}x\d{3,5}$") ? resVal : "1920x1080";
            env["LARP_DISPLAY_MODE"] = ini.ContainsKey("display_mode") ? ini["display_mode"].ToLowerInvariant() : "borderless";

            // MiniXS v2.2.1 native VRAM/RAM & 6-core pacing optimizations
            int subrender = cores >= 10 ? 5 : 4;
            env["LARP_SUBRENDER_WORKERS"] = subrender.ToString(CultureInfo.InvariantCulture);
            env["LARP_ASYNC_COMPUTE"] = "1";
            env["LARP_SWEEP_STALE_KEPT"] = "1";
            env["LARP_DYNAMIC_VRAM"] = "1";
            env["LARP_TIGHT_ALIGNMENT"] = "1";
            env["LARP_RESIDENCY_PRIORITY"] = "1";
            env["LARP_RESIDENCY_ALIAS_POOL"] = "1";
            env["LARP_ALIAS_SHARE"] = (mb > 0 && mb <= 11500) ? "1" : "0";
            env["LARP_DSTORAGE_PRIORITY"] = "below";
            env["LARP_DSTORAGE_STAGING_MB"] = "32";
            env["LARP_DSTORAGE_WORKERS"] = cores <= 12 ? "2" : "4";
            if (cores <= 12) env["LARP_TITLE_PRIORITY_MAX"] = "0";
            else env.Remove("LARP_TITLE_PRIORITY_MAX");
            env["LARP_DSTORAGE_CACHE_GB"] = "12";
            env["LARP_INFLATE_CACHE_MB"] = ramMb >= 24000 ? "384" : "192";
            env["LARP_KEPT_MIPS_MB"] = mb >= 16000 ? "1024" : mb >= 11500 ? "512" : mb >= 9500 ? "256" : "192";
            env["LARP_HOST_RAM_FLOOR_MB"] = (mb > 0 && mb <= 10500) ? "1024" : "768";
            env["LARP_OPT_VIEW_MIRROR"] = "1";
            env["LARP_OPT_RELEASE_HELD"] = "1";
            env["LARP_KEEP_DRAWN_PIPELINES"] = ramMb >= 20000 ? "1" : "0";
            env["LARP_PIPELINE_BANNER"] = "startup";
            env.Remove("LARP_HIDE_PIPELINE_BANNER");
            if (mb > 0 && mb <= 8700)
            {
                env["LARP_HW_RT"] = "0";
                env["LARP_RT_POSITIONS_MB"] = "128";
            }
            else
            {
                env.Remove("LARP_HW_RT");
                env.Remove("LARP_RT_POSITIONS_MB");
            }

            string fsrDir = Path.Combine(bin, "fsr");
            if (Directory.Exists(fsrDir)) env["LARP_FSR_PATH"] = fsrDir;
            string dlssDir = Path.Combine(bin, "dlss");
            if (rtx && Directory.Exists(dlssDir)) env["LARP_DLSS_PATH"] = dlssDir;
            string xessDir = Path.Combine(bin, "xess");
            if (Directory.Exists(xessDir)) env["LARP_XESS_PATH"] = xessDir;

            if (vendor == "amd")
            {
                env["LARP_VRS"] = "0";
                bool isRdna4 = name.IndexOf("90", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("RDNA 4", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isRdna4) env["LARP_AMD_GLASS_PREPASS"] = "0";
                else env.Remove("LARP_AMD_GLASS_PREPASS");
                env["LARP_DRIVER_CACHE_TRIM"] = "0";
            }
            else
            {
                env["LARP_VRS"] = "1";
                env["LARP_DRIVER_CACHE_TRIM"] = isNvidia ? "60" : "0";
            }

            string upscalerVal = ini.ContainsKey("upscaler") ? ini["upscaler"].ToLowerInvariant() : "";
            if (!((upscalerVal == "off" || upscalerVal == "dlss" || upscalerVal == "fsr" || upscalerVal == "xess") && (rtx || upscalerVal != "dlss")))
                upscalerVal = rtx ? "dlss" : "fsr";
            env["LARP_UPSCALER"] = upscalerVal;
            env.Remove("LARP_UPSCALER_SCALE");

            string sharpVal = ini.ContainsKey("upscaler_sharpening") ? ini["upscaler_sharpening"].ToLowerInvariant() : "";
            env["LARP_SHARPENING"] = (!string.IsNullOrEmpty(sharpVal) && sharpVal != "default") ? sharpVal : "0.8";

            string fgGen = ini.ContainsKey("frame_generator") ? ini["frame_generator"].ToLowerInvariant() : "";
            if (!((fgGen == "dlss" || fgGen == "fsr" || fgGen == "xess") && (rtx || fgGen != "dlss")))
                fgGen = rtx ? "dlss" : "fsr";
            string fgMode = ini.ContainsKey("frame_generation") ? ini["frame_generation"].ToLowerInvariant() : "";
            if (fgMode != "off" && fgMode != "2x" && fgMode != "3x" && fgMode != "4x")
                fgMode = "2x";
            env["LARP_FRAME_GENERATOR"] = fgGen;
            env["LARP_FRAME_GENERATION"] = fgMode;

            bool hasTrueKeys = !string.IsNullOrEmpty(gameDir) &&
                File.Exists(Path.Combine(gameDir, "truekeys.ini")) &&
                File.Exists(Path.Combine(gameDir, "amd_fidelityfx_loader_xbox_original.dll"));
            if (hasTrueKeys)
            {
                env["LARP_MOUSE_RAW_THREAD"] = "0";
                env["LARP_CONTROLS"] = "pad";
                env["LARP_PROMPTS"] = "xbox";
                env["LARP_MNK"] = "0";
                env.Remove("LARP_MNK_BINDINGS");
            }
            else
            {
                env["LARP_PROMPTS"] = "xbox";
                env.Remove("LARP_MOUSE_RAW_THREAD");
                env.Remove("LARP_CONTROLS");
            }
        }

        private static void ApplyVodkaInputConflictGuard(System.Collections.Specialized.StringDictionary env, string bin, string gameDir)
        {
            ApplyVodkaInputConflictGuardWithPrefix(env, bin, gameDir, "LARP_");
        }

        private static void ApplyVodkaInputConflictGuardWithPrefix(System.Collections.Specialized.StringDictionary env, string bin, string gameDir, string pfx)
        {
            if (string.IsNullOrEmpty(pfx)) pfx = "LARP_";
            bool isBogdy = string.Equals(pfx, "BOGDY_", StringComparison.OrdinalIgnoreCase);
            if (!Essentials.IsModEnabled("keys") && !string.IsNullOrEmpty(gameDir))
            {
                try
                {
                    string activeGameDir = Builds.GameFolder();
                    if (!string.IsNullOrEmpty(activeGameDir) &&
                        string.Equals(gameDir.TrimEnd('\\'), activeGameDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    {
                        TrueKeys.UninstallIfManaged();
                    }
                }
                catch { }
            }

            string bindings = Path.Combine(bin, "bindings.ini");
            string loader = !string.IsNullOrEmpty(gameDir) ? Path.Combine(gameDir, "amd_fidelityfx_loader_xbox.dll") : "";
            bool hasTrueKeys = !string.IsNullOrEmpty(gameDir) &&
                File.Exists(Path.Combine(gameDir, "truekeys.ini")) &&
                File.Exists(Path.Combine(gameDir, "amd_fidelityfx_loader_xbox_original.dll")) &&
                (!File.Exists(loader) || !string.Equals(TrueKeys.Hash(loader), "431BDD2E26C0C8214FD7601140EB9FE6D8A249F5000539453A9A9B6A0B7C0EE8", StringComparison.OrdinalIgnoreCase));

            if (hasTrueKeys)
            {
                env[pfx + "MOUSE_RAW_THREAD"] = "0";
                env[pfx + "MNK"] = "0";
                env.Remove(pfx + "MNK_BINDINGS");
                if (isBogdy && File.Exists(bindings))
                    env["LARP_MNK_BINDINGS"] = bindings;
                SyncBindingsEnabledFlag(bindings, false);
            }
            else
            {
                if (isBogdy)
                    env[pfx + "MOUSE_RAW_THREAD"] = "0";
                else
                    env.Remove(pfx + "MOUSE_RAW_THREAD");
                SyncBindingsEnabledFlag(bindings, true);
                if (File.Exists(bindings))
                {
                    env[pfx + "MNK"] = "1";
                    env[pfx + "MNK_BINDINGS"] = bindings;
                }
            }
        }

        private static void SyncTrueKeysVodkaOption(string gameDir, bool isVodkaRunner)
        {
            try
            {
                if (string.IsNullOrEmpty(gameDir)) return;
                string tkIni = Path.Combine(gameDir, "truekeys.ini");
                if (!File.Exists(tkIni) || !File.Exists(Path.Combine(gameDir, "amd_fidelityfx_loader_xbox_original.dll"))) return;
                string raw = File.ReadAllText(tkIni, new System.Text.UTF8Encoding(false));
                string desired = "vodka = " + (isVodkaRunner ? "on" : "off");
                string updated = Regex.Replace(raw, @"(?m)^([ \t]*vodka[ \t]*=[ \t]*)(?:on|off)\b", "${1}" + (isVodkaRunner ? "on" : "off"));
                if (updated != raw && updated.IndexOf(desired, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    File.WriteAllText(tkIni, updated, new System.Text.UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static void SyncBindingsEnabledFlag(string bindingsPath, bool enableVodkaMnk)
        {
            try
            {
                if (string.IsNullOrEmpty(bindingsPath) || !File.Exists(bindingsPath)) return;
                FileInfo fi = new FileInfo(bindingsPath);
                if (fi.Length == 0) return;
                string[] raw = File.ReadAllLines(bindingsPath, System.Text.Encoding.UTF8);
                List<string> lines = new List<string>(raw);
                string desired = enableVodkaMnk ? "Enabled = 1" : "Enabled = 0";
                int foundIdx = -1;
                int firstSettingIdx = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = (lines[i] ?? "").Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";")) continue;
                    if (firstSettingIdx == lines.Count) firstSettingIdx = i;
                    if (Regex.IsMatch(t, @"^Enabled\s*=", RegexOptions.IgnoreCase))
                    {
                        foundIdx = i;
                        break;
                    }
                }
                if (foundIdx >= 0)
                {
                    if (string.Equals(lines[foundIdx].Trim(), desired, StringComparison.OrdinalIgnoreCase)) return;
                    lines[foundIdx] = desired;
                }
                else
                {
                    if (enableVodkaMnk) return;
                    lines.Insert(firstSettingIdx, desired);
                }
                File.WriteAllLines(bindingsPath, lines.ToArray(), new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        internal static void ConfigureWhiskeyHybrid(ProcessStartInfo psi, Dictionary<string, object> hardware, string profile)
        {
            string bin = Path.GetDirectoryName(psi.FileName);
            var env = psi.EnvironmentVariables;
            string gameDir = GameFolder();
            env["LARP_GAME_DIR"] = gameDir;
            env["LARP_DATA_DIR"] = Path.Combine(profile, "data");
            env["LARP_CACHE_DIR"] = Path.Combine(profile, "cache");
            env["LARP_CONTROLS_INI"] = Path.Combine(profile, "controls.ini");
            if (env["LARP_HARU_AUTO"] == "0") return;

            string shaderReplace = Path.Combine(bin, "whiskey-shader-replace");
            if (Directory.Exists(shaderReplace)) env["LARP_SHADER_REPLACE"] = shaderReplace;

            int cores = Math.Max(4, Environment.ProcessorCount);
            // Keep subrender <= 5 so (1 + subrender * 2) <= 12 title context slots, keeping hardware Async Compute active!
            int subrender = cores >= 10 ? 5 : 4;
            int thin = cores <= 8 ? 3 : Math.Min(6, Math.Max(4, cores / 2));
            int dstorageWorkers = Math.Min(4, Math.Max(2, cores / 3));
            int inWorldWorkers = cores <= 12 ? 1 : (cores >= 8 ? 2 : 1);
            int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
            int mb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            bool lowVram = mb > 0 && mb <= 10500;

            env["LARP_LAZY_PIPELINES"] = "1";
            env["LARP_LAZY_COMPUTE"] = "1";
            env["LARP_PREFETCH_PACK"] = "0";
            env["LARP_PIPELINE_WORKERS"] = cores <= 12 ? "4" : "6";
            env["LARP_IN_WORLD_PIPELINE_WORKERS"] = inWorldWorkers.ToString(CultureInfo.InvariantCulture);
            env["LARP_KEEP_DRAWN_PIPELINES"] = ramMb >= 20000 ? "1" : "0";
            env["LARP_PRELOAD_NO_DEPTH"] = "auto";
            env.Remove("LARP_HIDE_PIPELINE_BANNER");
            env["LARP_PIPELINE_BANNER"] = "startup";
            env["LARP_DSTORAGE_WORKERS"] = dstorageWorkers.ToString(CultureInfo.InvariantCulture);
            env["LARP_DSTORAGE_STAGING_MB"] = lowVram ? "32" : "128";
            env["LARP_DSTORAGE_COALESCE"] = "1";
            env["LARP_DSTORAGE_CACHE_ZLIB"] = "1";
            env["LARP_DSTORAGE_CACHE_GB"] = "12";
            env["LARP_INFLATE_CACHE_MB"] = ramMb >= 24000 ? "384" : "192";
            env["LARP_SEND_AS_PREPARED"] = "0";
            env["LARP_ASYNC_COMPUTE"] = "1";
            env["LARP_SUBRENDER_WORKERS"] = subrender.ToString(CultureInfo.InvariantCulture);
            env["LARP_DEFER_LISTS"] = "1";
            env["LARP_THIN_THREADS"] = thin.ToString(CultureInfo.InvariantCulture);
            env["LARP_THIN_PRIORITY"] = "above_normal";
            env["LARP_THIN_EARLY_PRIORITY"] = "1";
            env["LARP_TITLE_PRIORITY_MAX"] = "1";
            env["LARP_SUBMIT_AHEAD"] = "1";
            env["LARP_HEAP_DIRECT"] = "1";
            env["LARP_OBJECT_DIRECT"] = "1";
            env["LARP_VRS"] = "0";
            env["LARP_SWAPCHAIN_BUFFERS"] = "3";
            env["LARP_MIP_BIAS"] = "auto-soft";
            env["LARP_HOST_RAM_FLOOR_MB"] = lowVram ? "1024" : "3072";
            env["LARP_WC_NT_STORES"] = "1";
            env["LARP_SUBMIT_SPIN"] = cores <= 12 ? "0" : "1";
            env["LARP_HEAP_SCATTER"] = "1";
            env["LARP_ALIAS_SHARE"] = (mb > 0 && mb <= 11500) ? "1" : "0";
            env["LARP_RT_FAST_TRACE"] = "1";
            // Whiskey Hybrid has no MiniXS ambient fallback; never force LARP_RT=off or LARP_DROP_UNBUILT_RT=1.
            env.Remove("LARP_RT");
            env.Remove("LARP_DROP_UNBUILT_RT");
            if (lowVram)
            {
                env["LARP_TEX_BLOCK_MB"] = "16";
                env["LARP_RT_POSITIONS_MB"] = "128";
                env["LARP_TILES_AFTER_COPIES"] = "1";
                env["LARP_RESIDENCY_ALIAS_POOL"] = "1";
                env["LARP_ARENA_KEEP"] = "0";
                env["LARP_UPLOAD_HEAP_RETAIN"] = "1";
                env["LARP_SHADOW_SLABS"] = "1";
                env["LARP_COMPACT_TEXTURES"] = "1";
                env["LARP_OPT_VIEW_MIRROR"] = "1";
            }
            else
            {
                foreach (string k in new[] { "TEX_BLOCK_MB", "RT_POSITIONS_MB", "TILES_AFTER_COPIES", "RESIDENCY_ALIAS_POOL", "ARENA_KEEP", "UPLOAD_HEAP_RETAIN", "SHADOW_SLABS", "COMPACT_TEXTURES", "OPT_VIEW_MIRROR" })
                    env.Remove("LARP_" + k);
            }

            Dictionary<string, string> ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string iniPath = Path.Combine(profile, "data", "7952987A", "settings.ini");
                if (File.Exists(iniPath))
                {
                    foreach (string rawLine in File.ReadAllLines(iniPath))
                    {
                        string line = (rawLine ?? "").Trim();
                        if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                        int eq = line.IndexOf('=');
                        if (eq < 1) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Split(';', '#')[0].Trim();
                        if (k.Length > 0 && v.Length > 0) ini[k] = v;
                    }
                }
            }
            catch { }

            string resVal = ini.ContainsKey("resolution") ? ini["resolution"] : "";
            if (Regex.IsMatch(resVal, @"^\d{3,5}x\d{3,5}$")) env["LARP_RESOLUTION"] = resVal;
            else env["LARP_RESOLUTION"] = "1920x1080";

            foreach (string key in new[] { "DLSS_INT8", "DLSS_INT8_DIR", "DLSS_INT8_FG", "DLSS_PATH", "MFG_UNLOCKER", "STREAMLINE_DIR", "THROTTLE_NV_COMPILER", "NV_COMPILER_PRIO", "XESS_FG", "AMD_GLASS_PREPASS" })
                env.Remove("LARP_" + key);

            string fsrDir = Path.Combine(bin, "fsr");
            if (Directory.Exists(fsrDir)) env["LARP_FSR_PATH"] = fsrDir;
            string xessDir = Path.Combine(bin, "xess");
            if (Directory.Exists(xessDir)) env["LARP_XESS_PATH"] = xessDir;

            string name = Json.Str(Json.PathGetRaw(hardware, "gpu.name"), "");
            string vendor = Hardware.VendorOf(name);
            bool isNvidia = vendor == "nvidia";
            bool rtx = isNvidia && name.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

            string defaultUpscaler;
            string defaultFgGen;
            if (isNvidia)
            {
                env.Remove("LARP_CLASSIFIER_UINT");
                env.Remove("LARP_SHADOW_SPLIT_MATH");
                env.Remove("LARP_SHADER_OPT");
                env["LARP_DRIVER_CACHE_TRIM"] = "1";
                env["LARP_THROTTLE_NV_COMPILER"] = "1";
                env["LARP_NV_COMPILER_PRIO"] = "-1";
                if (rtx)
                {
                    string dlssDir = Path.Combine(bin, "dlss");
                    if (Directory.Exists(dlssDir)) env["LARP_DLSS_PATH"] = dlssDir;
                    string int8Dir = Path.Combine(bin, "dlss-int8");
                    if (File.Exists(Path.Combine(int8Dir, "dlssg_sm86.dll")))
                    {
                        env["LARP_DLSS_INT8"] = "auto-int8";
                        env["LARP_DLSS_INT8_DIR"] = int8Dir;
                        env["LARP_DLSS_INT8_FG"] = "0";
                    }
                    defaultUpscaler = "dlss";
                }
                else
                {
                    defaultUpscaler = "fsr";
                }
                defaultFgGen = "xess";
                env["LARP_KEPT_MIPS_MB"] = mb >= 12000 ? "4096" : mb >= 9500 ? "1536" : (mb > 0 && mb <= 8700) ? "192" : "256";
            }
            else
            {
                if (vendor == "amd")
                {
                    // Fix AMD RX 7000/6000 square/flickering tiled shadows & NaN black chunks (vodka-rdna v1.3.0 / bitcode::opt::ALL)
                    env["LARP_CLASSIFIER_UINT"] = "1";
                    env["LARP_SHADOW_SPLIT_MATH"] = "1";
                    env["LARP_SHADER_OPT"] = "15615";
                }
                else
                {
                    env.Remove("LARP_CLASSIFIER_UINT");
                    env.Remove("LARP_SHADOW_SPLIT_MATH");
                    env.Remove("LARP_SHADER_OPT");
                }
                env["LARP_DRIVER_CACHE_TRIM"] = "0";
                defaultUpscaler = "fsr";
                defaultFgGen = "fsr";
                env["LARP_KEPT_MIPS_MB"] = mb >= 16000 ? "4096" : mb >= 11500 ? "2560" : mb >= 9500 ? "1024" : (mb > 0 && mb <= 8700) ? "192" : "256";
            }

            string upscalerVal = ini.ContainsKey("upscaler") ? ini["upscaler"].ToLowerInvariant() : "";
            if (!((upscalerVal == "off" || upscalerVal == "dlss" || upscalerVal == "fsr" || upscalerVal == "xess") && (rtx || upscalerVal != "dlss")))
                upscalerVal = defaultUpscaler;
            env["LARP_UPSCALER"] = upscalerVal;
            env.Remove("LARP_UPSCALER_SCALE");

            string sharpVal = ini.ContainsKey("upscaler_sharpening") ? ini["upscaler_sharpening"].ToLowerInvariant() : "";
            if (!string.IsNullOrEmpty(sharpVal) && sharpVal != "default")
                env["LARP_SHARPENING"] = sharpVal;
            else
                env.Remove("LARP_SHARPENING");

            string fgGen = ini.ContainsKey("frame_generator") ? ini["frame_generator"].ToLowerInvariant() : "";
            if (!((fgGen == "dlss" || fgGen == "fsr" || fgGen == "xess") && (rtx || fgGen != "dlss")))
                fgGen = defaultFgGen;
            string fgMode = ini.ContainsKey("frame_generation") ? ini["frame_generation"].ToLowerInvariant() : "";
            if (fgMode != "off" && fgMode != "2x" && fgMode != "3x" && fgMode != "4x")
                fgMode = "2x";

            if (fgGen == "xess" && fgMode != "off")
                env["LARP_XESS_FG"] = "2";
            env["LARP_FRAME_GENERATOR"] = fgGen;
            env["LARP_FRAME_GENERATION"] = fgMode;

            env["LARP_PROMPTS"] = "xbox";
            ApplyVodkaInputConflictGuard(env, bin, gameDir);
        }

        private static string EnsureGtmHostExeAlias(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return exe;
            if (!string.Equals(Path.GetFileName(exe), "clancy.exe", StringComparison.OrdinalIgnoreCase)) return exe;
            string binDir = Path.GetDirectoryName(exe);
            string aliasExe = Path.Combine(binDir, "larp.exe");
            bool hasGtmHost = File.Exists(Path.Combine(binDir, "mods", "GTM_Host.dll"));
            if (!hasGtmHost)
            {
                try { if (File.Exists(aliasExe)) File.Delete(aliasExe); } catch { }
                return exe;
            }
            try
            {
                FileInfo srcInfo = new FileInfo(exe);
                bool needCreate = !File.Exists(aliasExe);
                if (!needCreate)
                {
                    FileInfo dstInfo = new FileInfo(aliasExe);
                    if (dstInfo.Length != srcInfo.Length)
                    {
                        File.Delete(aliasExe);
                        needCreate = true;
                    }
                }
                if (needCreate)
                {
                    if (!Native.CreateHardLink(aliasExe, exe, IntPtr.Zero))
                    {
                        File.Copy(exe, aliasExe, true);
                    }
                }
                return aliasExe;
            }
            catch
            {
                return exe;
            }
        }

        private static readonly object BinaryMarkerLock = new object();
        private static readonly Dictionary<string, bool> BinaryMarkerCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        internal static bool IsAmdRdna4Gpu(string gpuName)
        {
            if (string.IsNullOrEmpty(gpuName)) return false;
            return gpuName.IndexOf("9060", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpuName.IndexOf("9070", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpuName.IndexOf("9080", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpuName.IndexOf("RX 90", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpuName.IndexOf("RDNA 4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gpuName.IndexOf("RDNA4", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool BinaryContainsAscii(string exePath, string marker)
        {
            if (string.IsNullOrEmpty(exePath) || string.IsNullOrEmpty(marker) || !File.Exists(exePath)) return false;
            try
            {
                FileInfo fi = new FileInfo(exePath);
                if (fi.Length > 100L * 1024L * 1024L) return false;
                string key = fi.FullName + "|" + fi.LastWriteTimeUtc.Ticks + "|" + marker;
                lock (BinaryMarkerLock)
                {
                    bool cached;
                    if (BinaryMarkerCache.TryGetValue(key, out cached)) return cached;
                }
                string latin1 = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exePath));
                bool found = latin1.IndexOf(marker, StringComparison.Ordinal) >= 0;
                lock (BinaryMarkerLock) { BinaryMarkerCache[key] = found; }
                return found;
            }
            catch { return false; }
        }

        internal static void ConfigureKelvaroqEngineEnv(ProcessStartInfo psi, Dictionary<string, object> hardware, string buildId, string buildRoot, string workingDirectory, string gameFolder)
        {
            psi.EnvironmentVariables["KELVAROQ_GAME_DIR"] = gameFolder;
            bool portableKel = Directory.Exists(Path.Combine(Paths.Builds, buildId));
            psi.EnvironmentVariables["KELVAROQ_DATA_DIR"] = portableKel ? Path.Combine(buildRoot, "data") : Kelvaroq.DataDir();
            psi.EnvironmentVariables["KELVAROQ_CACHE_DIR"] = portableKel ? Path.Combine(buildRoot, "cache") : Path.Combine(Kelvaroq.DataDir(), "cache");
            string kFsr = Path.Combine(workingDirectory, "fsr");
            if (Directory.Exists(kFsr)) psi.EnvironmentVariables["KELVAROQ_FSR_PATH"] = kFsr;
            string kXess = Path.Combine(workingDirectory, "xess");
            if (Directory.Exists(kXess)) psi.EnvironmentVariables["KELVAROQ_XESS_PATH"] = kXess;
            string gpuName = Json.Str(Json.PathGetRaw(hardware, "gpu.name"), "");
            string gpuVendor = Hardware.VendorOf(gpuName);
            bool rtx = gpuVendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;
            string kSl = Path.Combine(workingDirectory, "streamline");
            if (rtx && Directory.Exists(kSl)) psi.EnvironmentVariables["KELVAROQ_DLSS_PATH"] = kSl;
            // Prebuilt Kelvaroq <= 0.3.1-test.46 defaulted indirect guard ON for AMD, hurting Radeon FPS until commit fffe7bd.
            if (gpuVendor == "amd" && string.IsNullOrEmpty(psi.EnvironmentVariables["KELVAROQ_INDIRECT_GUARD"]))
                psi.EnvironmentVariables["KELVAROQ_INDIRECT_GUARD"] = "0";
            string kModsEnv = Kelvaroq.ActiveModsEnvValue();
            if (kModsEnv.Length > 0) psi.EnvironmentVariables["KELVAROQ_MODS"] = kModsEnv;
        }

        internal static void ConfigureVictoryBogdyEnv(ProcessStartInfo psi, Dictionary<string, object> hardware, string buildRoot, string exePath, string bogdyPfx, string budgetArgs)
        {
            string pfx = string.IsNullOrEmpty(bogdyPfx) ? "BOGDY_" : bogdyPfx;
            ConfigureVodkaForProfileWithPrefix(psi, hardware, buildRoot, pfx);
            var env = psi.EnvironmentVariables;
            env["BOGDY_CRASH_MINIDUMP"] = "1";
            env["BOGDY_PROMPTS"] = "auto";
            env.Remove("BOGDY_MIP_BIAS");
            env["BOGDY_FSR_FG_PACING_TUNING"] = "1";
            env["BOGDY_MOUSE_RAW_THREAD"] = "0";

            string gpuName = Json.Str(Json.PathGetRaw(hardware, "gpu.name"), "");
            string gpuVendor = Hardware.VendorOf(gpuName);
            bool isRdna4 = gpuVendor == "amd" && IsAmdRdna4Gpu(gpuName);
            int vramMb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
            bool hasExplicitCardBudget = !string.IsNullOrEmpty(budgetArgs) &&
                budgetArgs.IndexOf("--card-budget", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isRdna4)
            {
                env["BOGDY_HOST_MAX_WAVE"] = "32";
                env["BOGDY_FSR_FG_PROXY"] = "1";
                env["BOGDY_FSR_FG_PROXY_HUDLESS"] = "1";
            }
            else
            {
                // Keep native Wave64 on RDNA 2/3 (RX 6000/7000) and non-AMD GPUs; Wave32 is for RDNA 4 (RX 9000).
                env.Remove("BOGDY_HOST_MAX_WAVE");
                env["BOGDY_FSR_FG_PROXY"] = "0";
                env.Remove("BOGDY_FSR_FG_PROXY_HUDLESS");
            }

            string exeDir = string.IsNullOrEmpty(exePath) ? "" : Path.GetDirectoryName(exePath);
            bool supportsV27Flags = BinaryContainsAscii(exePath, "BOGDY_PIPELINE_PACK") ||
                (!string.IsNullOrEmpty(exeDir) && File.Exists(Path.Combine(exeDir, "scripts", "engine-switches.txt")));
            if (supportsV27Flags)
            {
                // Official V2.7.0 switches (disabled unless explicitly passed, so unset falls back to V2.6.0 behavior).
                env["BOGDY_PIPELINE_PACK"] = "1";
                env["BOGDY_EMPTY_LIST_FAST"] = "1";
                env["BOGDY_HIRES_SLEEP"] = "1";
                env["BOGDY_CONST_BARRIER_MERGE"] = "1";
                env["BOGDY_ASYNC_SAVES"] = "1";
                env["BOGDY_RETIRE_HOLD"] = "1";
                env["BOGDY_IDLE_SCRATCH_FREE"] = "1";
                env["BOGDY_EMPTY_HEAP_RELEASE_S"] = "10";
            }

            if (gpuVendor == "amd")
            {
                env["BOGDY_DSTORAGE_STAGING_MB"] = "256";
                env["BOGDY_DSTORAGE_WORKERS"] = Math.Max(2, Math.Min(4, Environment.ProcessorCount / 3)).ToString(CultureInfo.InvariantCulture);
                env["BOGDY_DSTORAGE_PRIORITY"] = "above";
                env["BOGDY_DSTORAGE_YIELD_MS"] = "4";
                env["BOGDY_THIN_BOOST"] = "highest";
                env["BOGDY_THIN_REWRITE_BOOST"] = "1";
                env["BOGDY_THIN_SLOW_MS"] = "30";
                env["BOGDY_OPT_VIEW_MIRROR"] = "1";
                env["BOGDY_OPT_RELEASE_HELD"] = "1";
                env["BOGDY_FEED_QUEUES"] = "1";
                env["BOGDY_CORE_THREADS"] = "main";
                env["BOGDY_COLD_SKIP"] = "1";
                env.Remove("BOGDY_COPY_SLAB_REUSE");
                if (supportsV27Flags)
                {
                    env["BOGDY_AMD_KEPT_GHOSTS"] = "1";
                    env["BOGDY_CARD_HEAP_AHEAD"] = "1";
                }
                env["BOGDY_SUBRENDER_WORKERS"] = Environment.ProcessorCount >= 10 ? "6" : "4";
                if (hasExplicitCardBudget)
                {
                    // Never combine --card-budget with BOGDY_VRAM_TARGET_PCT (prevents double VRAM cut).
                    env.Remove("BOGDY_VRAM_TARGET_PCT");
                }
                else
                {
                    env["BOGDY_VRAM_TARGET_PCT"] = (vramMb > 0 && vramMb <= 8704) ? "90" : "88";
                }
                if (vramMb > 0 && vramMb <= 8704)
                {
                    env["BOGDY_PIPELINE_FAMILY"] = "1";
                    env["BOGDY_PIPELINE_HOLD"] = "drawn";
                    env["VICTORY_VRAM_SAVING"] = "1";
                    env.Remove("BOGDY_KEPT_MIPS_MB");
                }
                else if (vramMb > 8704)
                {
                    env["BOGDY_KEPT_MIPS_MB"] = vramMb >= 15000 ? "2048" : "1024";
                    if (ramMb >= 16000)
                    {
                        env["BOGDY_KEEP_DRAWN_PIPELINES"] = "1";
                        env["BOGDY_PRELOAD_NO_DEPTH"] = "all";
                    }
                }
            }
        }

        internal static void ConfigureClancyEnv(ProcessStartInfo psi, Dictionary<string, object> hardware, int cores)
        {
            var env = psi.EnvironmentVariables;
            int vramMb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
            int effCores = Math.Max(4, cores);
            // Keep 1 + subrender*2 <= 12 title context slots so hardware Async Compute stays ON (8 disables async compute)
            int subrender = effCores >= 10 ? 5 : 4;
            int dsWorkers = Math.Min(4, Math.Max(2, effCores / 3));

            env["CLANCY_SPARE_TRIM"] = "1";
            // Use default system allocator instead of mimalloc (saves ~0.7-1.0 GB commit on 8-32 GB rigs).
            env.Remove("CLANCY_ALLOCATOR");
            env.Remove("CLANCY_MIMALLOC_PURGE_DELAY");
            env["CLANCY_DSTORAGE_CACHE_GB"] = "12";
            env["CLANCY_DSTORAGE_WORKERS"] = dsWorkers.ToString(CultureInfo.InvariantCulture);
            env["CLANCY_DSTORAGE_STAGING_MB"] = "128";
            env["CLANCY_SUBRENDER_WORKERS"] = subrender.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(env["CLANCY_D3D12_DRED"]))
                env["CLANCY_D3D12_DRED"] = "0";
            env["CLANCY_PIPELINE_WAIT_MS"] = "8";
            env["CLANCY_TILE_HEAPS"] = "1";
            env["CLANCY_STREAM_LOAN"] = "1";
            env["CLANCY_PACK_COPIES"] = "1";
            env["CLANCY_RESIDENCY_PRIORITY"] = "1";
            env["CLANCY_KEPT_MIPS_MB"] = (vramMb >= 16000 ? "2560" : vramMb >= 11500 ? "1536" : vramMb >= 9500 ? "1024" : vramMb >= 7500 ? "512" : "256");

            if (vramMb > 0 && vramMb <= 8700)
            {
                env["CLANCY_HEAP_MB"] = "32";
                // Let CLANCY_TEXHEAP_SIZED=1 select texture heap size classes automatically instead of forcing 16 MB.
                env.Remove("CLANCY_TEXHEAP_MB");
                env["CLANCY_TEXHEAP_SIZED"] = "1";
                env["CLANCY_TEXHEAP_COMPACT"] = "1";
                env["CLANCY_RT_POSITIONS_MB"] = "256";
            }
            else
            {
                env.Remove("CLANCY_TEXHEAP_MB");
            }

            // Pipeline residency lives in host RAM: keep drawn pipelines when RAM >= 20 GB even on 8 GB GPUs.
            if (ramMb >= 20000)
            {
                env["CLANCY_KEEP_DRAWN_PIPELINES"] = "1";
                env.Remove("CLANCY_KEEP_GRAPHICS_PIPELINES");
                env.Remove("CLANCY_DRAWN_CAP");
            }
            else if (ramMb > 0)
            {
                env["CLANCY_KEEP_DRAWN_PIPELINES"] = "0";
                env["CLANCY_KEEP_GRAPHICS_PIPELINES"] = "0";
                env["CLANCY_DRAWN_CAP"] = "4000";
            }
        }

        private static Dictionary<string, object> LaunchLocked(string buildId, bool online, string extraArgs, string metricsFile)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            string exe = null;
            bool larp = false;
            foreach (Dictionary<string, object> entry in Installed())
            {
                if (Json.Str(Json.Opt(entry, "id"), "") != buildId) continue;
                exe = Json.Str(Json.Opt(entry, "exe"), "");
                larp = IsLarpCity("", Json.Str(Json.Opt(entry, "repoUrl"), "")) && string.Equals(Path.GetFileName(exe), "larp.exe", StringComparison.OrdinalIgnoreCase);
                break;
            }
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                result["error"] = "Executavel do port nao encontrado. Use 'Reparar / Baixar release' para instalar os binarios compilados.";
                return result;
            }

            string gameFolder = GameFolder();
            string gameExe = gameFolder.Length > 0 ? Path.Combine(gameFolder, "game_scarlett_master.exe") : "";
            if (gameFolder.Length == 0 || !File.Exists(gameExe))
            {
                result["error"] = "Selecione a pasta do jogo com game_scarlett_master.exe antes de iniciar.";
                return result;
            }

            string arguments = extraArgs ?? "";
            bool isKelvaroq = IsKelvaroqBuild(buildId, exe);
            bool isKelvaroqEngine = isKelvaroq && string.Equals(Path.GetFileName(exe), "kelvaroq-engine.exe", StringComparison.OrdinalIgnoreCase);
            string buildRoot = buildId == VodkaId
                ? Workspace.BuildFolder(VodkaId)
                : (isKelvaroq && Directory.Exists(Kelvaroq.InstallDir()) && !Directory.Exists(Path.Combine(Paths.Builds, buildId))
                    ? Kelvaroq.InstallDir()
                    : Workspace.BuildFolder(buildId));
            string workingDirectory = Path.GetDirectoryName(exe);
            string runnerPrefix = isKelvaroq ? "" : DetectRunnerEnvPrefix(buildId, exe);
            bool externalVodka = buildId == VodkaId;
            bool catalogVodka = !externalVodka && !isKelvaroq && IsVodkaBuild(buildId);
            bool whiskeyHybrid = !externalVodka && !isKelvaroq && !catalogVodka && IsWhiskeyHybridBuild(buildId, exe);
            bool miniXs = !externalVodka && !isKelvaroq && !catalogVodka && !whiskeyHybrid && IsMiniXsBuild(buildId, exe);
            bool victoryBogdy = !externalVodka && !isKelvaroq && !catalogVodka && !whiskeyHybrid && !miniXs && IsVictoryBogdyBuild(buildId, exe);
            bool isSuspectNative = !isKelvaroq && IsSuspectNativeBuild(buildId, exe);
            bool kovakOrFork = !externalVodka && !isKelvaroq && !isSuspectNative && !catalogVodka && !whiskeyHybrid && !miniXs && !victoryBogdy &&
                (IsKovakBuild(buildId, exe) || (runnerPrefix.Length > 0 && !string.Equals(runnerPrefix, "CLANCY_", StringComparison.OrdinalIgnoreCase) && !larp));
            bool larpCli = !isKelvaroq && !isSuspectNative && UsesLarpCliProtocol(buildId, exe);

            if (!externalVodka && !isKelvaroq && !isSuspectNative)
            {
                PreparePortDependencies(buildId, buildRoot, exe);
                if (IsVodkaSchemaBuild(buildId, exe))
                {
                    string binDirCheck = Path.GetDirectoryName(exe);
                    string d3dCoreCheck = Path.Combine(binDirCheck, "D3D12", "D3D12Core.dll");
                    if (!IsD3D12CoreAtLeast(d3dCoreCheck, 620))
                    {
                        result["error"] = "Runtime DirectX 12 Agility SDK 1.620.2 (D3D12\\D3D12Core.dll) não encontrado e não pôde ser baixado. Verifique sua conexão com a internet e tente novamente.";
                        return result;
                    }
                    string sdlCheck = Path.Combine(binDirCheck, "SDL3.dll");
                    if (!File.Exists(sdlCheck))
                    {
                        result["error"] = "Runtime SDL3.dll não encontrado na pasta do port e não pôde ser baixado. Verifique sua conexão com a internet e tente novamente.";
                        return result;
                    }
                }
            }

            Dictionary<string, object> hwReport = Hardware.Report();
            string suspectLang = MapFrankensteinLang(Convert.ToString(Config.Get("ui.language", "pt")));
            string budgetArgs = "";
            if (isKelvaroq)
            {
                if (isKelvaroqEngine)
                {
                    string cfgConsole = Graphics.ConsoleTargetFor(buildId);
                    int vramMb = Json.Int(Json.PathGetRaw(hwReport, "gpu.vramMb"), 0);
                    string consoleArg = (cfgConsole == "series-s" || cfgConsole == "series-x")
                        ? cfgConsole
                        : ((vramMb > 0 && vramMb <= 8700) ? "series-s" : "series-x");
                    arguments = "run \"" + gameExe.Replace("\"", "\\\"") + "\" --console " + consoleArg + " --execute -- -skipToIIS" +
                        (string.IsNullOrWhiteSpace(extraArgs) ? "" : " " + extraArgs.Trim());
                    workingDirectory = Path.GetDirectoryName(exe);
                }
                else
                {
                    string cliExe = Kelvaroq.FindCliExecutable(Kelvaroq.InstallDir());
                    if (!string.IsNullOrWhiteSpace(extraArgs) && cliExe.Length > 0 && File.Exists(cliExe))
                    {
                        exe = cliExe;
                        arguments = extraArgs.Trim();
                    }
                    else
                    {
                        arguments = "";
                    }
                    workingDirectory = Path.GetDirectoryName(exe);
                }
            }
            else if (isSuspectNative)
            {
                // Its author requires it in the game's root.
                try { RequireGameClosed(); }
                catch (Exception ex) { result["error"] = ex.Message; return result; }
                gameExe = GameRoot.Prepare(gameFolder, Path.GetDirectoryName(exe));
                string cfgConsole = Graphics.ConsoleTargetFor(buildId);
                int hwVramMb = Json.Int(Json.PathGetRaw(hwReport, "gpu.vramMb"), 0);
                string defaultConsole = (hwVramMb >= 11500) ? "series-x" : "series-s";
                string consoleArg = (cfgConsole == "series-s" || cfgConsole == "series-x")
                    ? cfgConsole
                    : defaultConsole;
                arguments = "run \"" + gameExe.Replace("\"", "\\\"") + "\" --console " + consoleArg + " --lang " + suspectLang +
                    (string.IsNullOrWhiteSpace(extraArgs) ? "" : " " + extraArgs.Trim());
                workingDirectory = Path.GetDirectoryName(exe);
            }
            else if (larpCli)
            {
                if (buildId == "clancy" || larp)
                {
                    string expectedExe = Path.Combine(Paths.Builds, buildId, "bin", larp ? "larp.exe" : "clancy.exe");
                    if (File.Exists(expectedExe)) exe = expectedExe;
                }
                string cfgConsole = Graphics.ConsoleTargetFor(buildId);
                int hwVramMb = Json.Int(Json.PathGetRaw(hwReport, "gpu.vramMb"), 0);
                string defaultConsole = (externalVodka || catalogVodka || whiskeyHybrid || miniXs || victoryBogdy || kovakOrFork)
                    ? ((hwVramMb >= 11500) ? "series-x" : "series-s")
                    : "series-x";
                string consoleArg = (cfgConsole == "series-s" || cfgConsole == "series-x")
                    ? cfgConsole
                    : defaultConsole;
                arguments = "run \"" + gameExe.Replace("\"", "\\\"") + "\" --execute --console " + consoleArg +
                    (string.IsNullOrWhiteSpace(extraArgs) ? "" : " " + extraArgs);
                if (!externalVodka)
                {
                    bool applyBudgetArgs = !catalogVodka || Optimizer.Mode == "aggressive";
                    budgetArgs = applyBudgetArgs ? Optimizer.BuildLaunchBudgetArgs(exe, arguments, hwReport) : "";
                    if (budgetArgs.Length > 0) arguments += budgetArgs;
                    bool hasRootMods = Directory.Exists(Path.Combine(buildRoot, "mods")) &&
                        !string.Equals(Path.GetFullPath(Path.Combine(buildRoot, "mods")).TrimEnd('\\'),
                                       Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe), "mods")).TrimEnd('\\'),
                                       StringComparison.OrdinalIgnoreCase);
                    workingDirectory = (catalogVodka || whiskeyHybrid || miniXs || victoryBogdy)
                        ? Path.GetDirectoryName(exe)
                        : (kovakOrFork && !hasRootMods ? Path.GetDirectoryName(exe) : buildRoot);
                }
            }
            else if (Cnf.IsBuild(buildId, exe))
            {
                arguments = ("\"" + gameExe + "\" " + arguments).Trim();
            }
            else if (string.IsNullOrWhiteSpace(arguments))
            {
                arguments = "\"" + gameExe.Replace("\"", "\\\"") + "\"";
            }

            try
            {
                Optimizer.StopWarmup();
                RequireGameClosed();
                string launchCacheDir = isKelvaroq
                    ? (Directory.Exists(Path.Combine(Paths.Builds, buildId)) ? Path.Combine(buildRoot, "cache") : Path.Combine(Kelvaroq.DataDir(), "cache"))
                    : Path.Combine(buildRoot, "cache");
                CheckDstorageCacheUnlocked(launchCacheDir);
                if(online && !MultiplayerMods().Exists(m=>{
                    string target=Json.Str(Json.Opt(m,"targetBuild"),"");
                    return target==""||target==buildId;
                }))throw new IOException("Enable a compatible multiplayer mod / Ative um mod multiplayer compatível");
                if (!isKelvaroq) Essentials.BeforeLaunch(buildId, online);
                Saves.SyncProfile(buildId, true);
                if (!externalVodka && !isKelvaroq) Graphics.SyncForLaunch(buildId);
                if (!externalVodka) LiveSync.SyncModsToAllBuilds("pre-launch");
                if (!isKelvaroq) SyncTrueKeysVodkaOption(gameFolder, externalVodka || catalogVodka || whiskeyHybrid || miniXs || victoryBogdy || kovakOrFork);
                Optimizer.PrepareForLaunch(buildId);
                string launchExe = isKelvaroq ? exe : EnsureGtmHostExeAlias(exe);
                ProcessStartInfo psi = new ProcessStartInfo(launchExe);
                psi.WorkingDirectory = workingDirectory;
                psi.UseShellExecute = false;
                if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;

                psi.EnvironmentVariables["VICELAUNCH_BUILD"] = buildId;
                psi.EnvironmentVariables["VICELAUNCH_MODE"] = online ? "online" : "single";
                psi.EnvironmentVariables["VICELAUNCH_OPTIMIZED"] = "1";
                psi.EnvironmentVariables["GTA6_GAME_DIR"] = gameFolder;
                if (Cnf.IsBuild(buildId, exe)) psi.EnvironmentVariables["CNF_LOG_DIR"] = Path.Combine(buildRoot, "logs");
                if (online) psi.EnvironmentVariables["VICELAUNCH_ONLINE"] = "1";
                if (isKelvaroqEngine)
                {
                    ConfigureKelvaroqEngineEnv(psi, hwReport, buildId, buildRoot, workingDirectory, gameFolder);
                }
                else if (isSuspectNative)
                {
                    psi.EnvironmentVariables["SUSPECT_NATIVE_GAME_DIR"] = Path.GetDirectoryName(gameExe);
                    psi.EnvironmentVariables["SUSPECT_NATIVE_DATA_DIR"] = Path.Combine(buildRoot, "data");
                    psi.EnvironmentVariables["SUSPECT_NATIVE_CACHE_DIR"] = Path.Combine(buildRoot, "cache");
                    psi.EnvironmentVariables["SUSPECT_NATIVE_CONTROLS_INI"] = Path.Combine(buildRoot, "controls.ini");
                    psi.EnvironmentVariables["SUSPECT_NATIVE_LANGUAGE"] = suspectLang;
                    psi.EnvironmentVariables["SUSPECT_NATIVE_NO_UPDATE"] = "1";
                    Dictionary<string, string> snIni = LiveSync.ReadIniPairsShared(Path.Combine(buildRoot, "data", "7952987A", "settings.ini"));
                    ApplyConfiguredResolutionEnv(psi.EnvironmentVariables, "SUSPECT_NATIVE_", snIni);
                }
                else if (!isKelvaroq)
                {
                    if (externalVodka) ConfigureVodka(psi, hwReport);
                    else if (catalogVodka) ConfigureVodkaForProfileWithPrefix(psi, hwReport, buildRoot, "LARP_");
                    else if (whiskeyHybrid) ConfigureWhiskeyHybrid(psi, hwReport, buildRoot);
                    else if (miniXs) ConfigureMiniXS(psi, hwReport, buildRoot);
                    else if (victoryBogdy)
                    {
                        LiveSync.SyncControlsToVodkaBindings(buildRoot, Path.GetDirectoryName(exe));
                        ConfigureVictoryBogdyEnv(psi, hwReport, buildRoot, exe, runnerPrefix, budgetArgs);
                    }
                    else if (kovakOrFork) ConfigureVodkaForProfileWithPrefix(psi, hwReport, buildRoot, string.IsNullOrEmpty(runnerPrefix) ? "LARP_" : runnerPrefix);
                    else if (File.Exists(Path.Combine(Path.GetDirectoryName(exe),"shvi","plugins","NativeSettings.asi"))){
                        psi.EnvironmentVariables["LARP_DATA_DIR"]=Path.Combine(buildRoot,"data");
                        psi.EnvironmentVariables["LARP_CONTROLS_INI"]=Path.Combine(buildRoot,"controls.ini");
                    }
                    if (larpCli && !externalVodka && !catalogVodka && !whiskeyHybrid && !miniXs && !victoryBogdy && !kovakOrFork)
                    {
                        psi.EnvironmentVariables["LARP_GAME_DIR"] = gameFolder;
                        psi.EnvironmentVariables["LARP_DATA_DIR"] = Path.Combine(buildRoot, "data");
                        psi.EnvironmentVariables["LARP_CACHE_DIR"] = Path.Combine(buildRoot, "cache");
                        psi.EnvironmentVariables["LARP_CONTROLS_INI"] = Path.Combine(buildRoot, "controls.ini");
                        string fsrDir = Path.Combine(Path.GetDirectoryName(exe), "fsr");
                        if (Directory.Exists(fsrDir)) psi.EnvironmentVariables["LARP_FSR_PATH"] = fsrDir;
                    }
                    if (string.Equals(buildId, "clancy", StringComparison.OrdinalIgnoreCase))
                    {
                        psi.EnvironmentVariables["CLANCY_GAME_DIR"] = gameFolder;
                        psi.EnvironmentVariables["CLANCY_DATA_DIR"] = Path.Combine(Paths.Builds, "clancy", "data");
                        psi.EnvironmentVariables["CLANCY_CACHE_DIR"] = Path.Combine(Paths.Builds, "clancy", "cache");
                        psi.EnvironmentVariables["CLANCY_DISPLAY_SIZE"] = "host";
                        psi.EnvironmentVariables["CLANCY_FSR_PATH"] = Path.Combine(Paths.Builds, "clancy", "bin", "fsr");
                        if (string.IsNullOrEmpty(psi.EnvironmentVariables["CLANCY_PIPELINE_HOLD"]))
                            psi.EnvironmentVariables["CLANCY_PIPELINE_HOLD"] = "drawn";
                        if (metricsFile.Length > 0) psi.EnvironmentVariables["CLANCY_METRICS"] = metricsFile;
                    }
                }
                if (!isKelvaroq && (string.Equals(buildId, "clancy", StringComparison.OrdinalIgnoreCase) || (larpCli && !externalVodka && !catalogVodka && !whiskeyHybrid && !miniXs && !victoryBogdy && !kovakOrFork)) && Optimizer.IsAutoEnabled)
                {
                    ConfigureClancyEnv(psi, hwReport, Environment.ProcessorCount);
                }

                bool redirectConsole = !isKelvaroq || !string.IsNullOrEmpty(arguments);
                psi.CreateNoWindow = redirectConsole;
                psi.RedirectStandardOutput = redirectConsole;
                psi.RedirectStandardError = redirectConsole;
                Process process = new Process { StartInfo = psi };
                int session;
                int pid;
                lock (ConsoleLock)
                {
                    session = ++consoleSession;
                    consoleExitCode = null;
                    consoleBuild = buildId;
                    ConsoleLines.Clear();
                    consoleLogPath = "";
                    consoleLogBytes = 0;
                    if (string.IsNullOrEmpty(metricsFile))
                    {
                        try
                        {
                            consoleLogPath = Path.Combine(Paths.Ensure(Paths.Logs), "play-" + Catalog.Slug(buildId) + "-latest.log");
                            string hdr = "# Six Apples session · " + buildId + " · " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\r\n";
                            File.WriteAllText(consoleLogPath, hdr, new System.Text.UTF8Encoding(false));
                            consoleLogBytes = hdr.Length;
                        }
                        catch { consoleLogPath = ""; }
                    }
                    if (redirectConsole)
                    {
                        process.OutputDataReceived += (sender, e) => WriteConsole(session, e.Data);
                        process.ErrorDataReceived += (sender, e) => WriteConsole(session, e.Data);
                    }
                    try
                    {
                        if (!process.Start()) throw new InvalidOperationException("Não foi possível iniciar o processo.");
                        pid = process.Id;
                        gamePid = pid;
                        Optimizer.NotifyGameStarted(pid, buildId);
                        LauncherForm.SetGameMode(true);
                        if (!isKelvaroq) StartCompanionHelpers(buildId, Path.GetDirectoryName(exe), session, String.IsNullOrEmpty(metricsFile));
                        WriteConsole(session, "Processo iniciado · PID " + pid + (budgetArgs.Length > 0 ? " · VRAM Guard:" + budgetArgs : ""));
                        if (redirectConsole)
                        {
                            process.BeginOutputReadLine();
                            process.BeginErrorReadLine();
                        }
                    }
                    catch (Exception ex)
                    {
                        WriteConsole(session, ex.Message);
                        process.Dispose();
                        throw;
                    }
                }
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (process)
                        {
                            process.WaitForExit();
                            int exitCode = process.ExitCode;
                            if(String.IsNullOrEmpty(metricsFile))RecordExit(buildId,exitCode);
                            lock (ConsoleLock)
                            {
                                if (session == consoleSession) consoleExitCode = exitCode;
                                WriteConsole(session, "Processo encerrado · código " + exitCode);
                                if (exitCode != 0)
                                {
                                    string diag = Optimizer.DiagnoseExitCode(exitCode);
                                    if (diag.Length > 0) WriteConsole(session, diag);
                                }
                            }
                            StopCompanionHelpers();
                            lock (Updates.FilesLock) {
                                if (gamePid == pid) {
                                    gamePid = 0;
                                    Optimizer.NotifyGameExited(pid);
                                    LauncherForm.SetGameMode(false);
                                    try { Saves.SyncProfile(buildId,false); }
                                    catch (Exception ex) { Log.Write("saves.sync",ex.Message); WriteConsole(session,ex.Message); }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Write("builds.exitwatch", ex.Message);
                    }
                });
                result["ok"] = true;
                result["pid"] = pid;
                
                result["mode"] = online ? "online" : "single";
                result["message"] = online ? "Jogando online." : "Jogo iniciado.";
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        static readonly object SessionLock = new object();
        static string SessionPath { get { return Path.Combine(Paths.State,"port-sessions.json"); } }
        internal static Dictionary<string,object> SessionTotals()
        {
            lock(SessionLock) {
                try { if(File.Exists(SessionPath))return Json.Obj(Json.Parse(File.ReadAllText(SessionPath))); }
                catch(Exception ex){ Log.Write("sessions",ex.Message); }
                return new Dictionary<string,object>();
            }
        }
        static void RecordExit(string id,int code)
        {
            lock(SessionLock)try {
                var totals=SessionTotals();
                var row=Json.Obj(Json.Opt(totals,id));
                row["total"]=Json.Int(Json.Opt(row,"total"),0)+1;
                row["clean"]=Json.Int(Json.Opt(row,"clean"),0)+(code==0?1:0);
                totals[id]=row;
                Paths.Ensure(Paths.State);
                string tmp=SessionPath+".tmp";
                File.WriteAllText(tmp,Json.Serialize(totals));
                if(File.Exists(SessionPath))File.Replace(tmp,SessionPath,null);
                else File.Move(tmp,SessionPath);
            }catch(Exception ex){Log.Write("sessions",ex.Message);}
        }
        static void RemoveSessionRecord(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (SessionLock)
            {
                try
                {
                    if (!File.Exists(SessionPath)) return;
                    var totals = SessionTotals();
                    if (!totals.Remove(id)) return;
                    string tmp = SessionPath + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(totals));
                    if (File.Exists(SessionPath)) File.Replace(tmp, SessionPath, null);
                    else File.Move(tmp, SessionPath);
                }
                catch (Exception ex) { Log.Write("sessions.remove", ex.Message); }
            }
        }

        private static void StopCompanionHelpers()
        {
            List<Process> list;
            lock (ConsoleLock)
            {
                list = new List<Process>(companionProcesses);
                companionProcesses.Clear();
            }
            foreach (Process proc in list)
            {
                if (proc == null) continue;
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                try { proc.Dispose(); } catch { }
            }
            try
            {
                string rpcExe = Path.GetFullPath(Essentials.RpcExePath());
                foreach (Process p in Process.GetProcessesByName("gta6_rpc"))
                {
                    using (p)
                    {
                        try
                        {
                            if (!p.HasExited && string.Equals(p.MainModule.FileName, rpcExe, StringComparison.OrdinalIgnoreCase))
                                p.Kill();
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static string FindPythonExecutable()
        {
            List<string> candidates = new List<string>();
            try
            {
                string parent = Path.GetDirectoryName(Paths.Root.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(parent))
                    candidates.Add(Path.Combine(parent, "HaruTools", "mcp-env", "Scripts", "python.exe"));
                string localPy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
                if (Directory.Exists(localPy))
                {
                    foreach (string dir in Directory.GetDirectories(localPy, "Python*"))
                        candidates.Add(Path.Combine(dir, "python.exe"));
                }
            }
            catch { }
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                string clean = dir.Trim();
                if (clean.Length == 0) continue;
                try
                {
                    string pyExe = Path.Combine(clean, "python.exe");
                    if (File.Exists(pyExe)) return pyExe;
                }
                catch { }
            }
            try
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string pyLauncher = Path.Combine(winDir, "py.exe");
                if (File.Exists(pyLauncher)) return pyLauncher;
            }
            catch { }
            return "";
        }

        private static void SeedHelperKeysIfMissing(string helperDir)
        {
            try
            {
                string keysFile = Path.Combine(helperDir, "keys.env");
                if (File.Exists(keysFile)) return;
                string userEnv = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".env");
                List<string> found = new List<string>();
                if (File.Exists(userEnv))
                {
                    foreach (string raw in File.ReadAllLines(userEnv, System.Text.Encoding.UTF8))
                    {
                        string t = raw.Trim();
                        if (t.StartsWith("GEMINI_API_KEY=", StringComparison.OrdinalIgnoreCase) ||
                            t.StartsWith("ELEVENLABS_API_KEY=", StringComparison.OrdinalIgnoreCase))
                            found.Add(t);
                    }
                }
                string envGem = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
                if (found.Count == 0 && !string.IsNullOrEmpty(envGem))
                    found.Add("GEMINI_API_KEY=" + envGem.Trim());
                if (found.Count > 0)
                    File.WriteAllLines(keysFile, found.ToArray(), new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        private static void StartCompanionHelpers(string buildId, string binDir, int session, bool allowRpc)
        {
            StopCompanionHelpers();
            if (allowRpc)
            {
                try
                {
                    string rpcExe = Essentials.PrepareDiscordRpcForLaunch(buildId, binDir);
                    if (rpcExe.Length > 0 && File.Exists(rpcExe))
                    {
                        ProcessStartInfo rpi = new ProcessStartInfo(rpcExe);
                        rpi.WorkingDirectory = Path.GetDirectoryName(rpcExe);
                        rpi.UseShellExecute = false;
                        rpi.CreateNoWindow = true;
                        Process rpcProc = new Process { StartInfo = rpi };
                        if (rpcProc.Start())
                        {
                            lock (ConsoleLock) companionProcesses.Add(rpcProc);
                            WriteConsole(session, "[Discord RPC] Rich Presence conectado em segundo plano.");
                        }
                        else rpcProc.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    WriteConsole(session, "[Discord RPC] Falha ao iniciar: " + ex.Message);
                }
            }
            try
            {
                if (string.IsNullOrEmpty(binDir) || !Directory.Exists(binDir)) return;
                string scriptsDir = Path.Combine(binDir, "scripts");
                if (!File.Exists(Path.Combine(scriptsDir, "ai_npcs.luau"))) return;

                string helperPy = "";
                string modRoot = "";
                foreach (Dictionary<string, object> m in LocalMods.List())
                {
                    if (!Json.Bool(Json.Opt(m, "enabled"), false)) continue;
                    string payload = Json.Str(Json.Opt(m, "payload"), "");
                    string hit = LocalMods.FindAiHelperPy(payload);
                    if (hit.Length > 0)
                    {
                        helperPy = hit;
                        modRoot = LiveSync.UnwrapPayloadRoot(payload);
                        break;
                    }
                }
                if (helperPy.Length == 0) return;

                try
                {
                    if (modRoot.Length > 0 && Directory.Exists(modRoot))
                        File.WriteAllText(Path.Combine(modRoot, "scripts-dir.txt"), scriptsDir + "\r\n", new System.Text.UTF8Encoding(false));
                }
                catch { }

                string helperDir = Path.GetDirectoryName(helperPy);
                SeedHelperKeysIfMissing(helperDir);
                bool hasKey, needsStudio;
                LocalMods.ReadAiKeysStatus(helperPy, out hasKey, out needsStudio);
                if (!hasKey)
                {
                    WriteConsole(session, "[AI NPCs] Configure sua chave gratuita AIza... do Google AI Studio na aba Meus Mods -> 'Configurar IA' para ativar falas por IA.");
                    return;
                }

                string python = FindPythonExecutable();
                if (python.Length == 0)
                {
                    WriteConsole(session, "[AI NPCs] Python 3.10+ não encontrado no PC. Instale em python.org para usar conversas com NPCs.");
                    return;
                }

                ProcessStartInfo csi = new ProcessStartInfo(python, "-u \"" + helperPy + "\" --scripts \"" + scriptsDir + "\"");
                csi.WorkingDirectory = helperDir;
                csi.UseShellExecute = false;
                csi.CreateNoWindow = true;
                csi.RedirectStandardOutput = true;
                csi.RedirectStandardError = true;
                Process helperProc = new Process { StartInfo = csi };
                bool warnedKey = false;
                DataReceivedEventHandler onLine = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    WriteConsole(session, "[AI NPCs] " + e.Data);
                    if (!warnedKey && (e.Data.IndexOf("403 PERMISSION_DENIED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       e.Data.IndexOf("GEMINI_API_KEY is not set", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        warnedKey = true;
                        WriteConsole(session, "[AI NPCs] Gere uma chave gratuita AIza... em https://aistudio.google.com/apikey e clique em 'Configurar IA' na aba Meus Mods.");
                    }
                };
                helperProc.OutputDataReceived += onLine;
                helperProc.ErrorDataReceived += onLine;
                if (helperProc.Start())
                {
                    lock (ConsoleLock) companionProcesses.Add(helperProc);
                    helperProc.BeginOutputReadLine();
                    helperProc.BeginErrorReadLine();
                    WriteConsole(session, "[AI NPCs] Companion iniciado em segundo plano (aperte MOUSE4 perto de um NPC).");
                }
                else
                {
                    helperProc.Dispose();
                }
            }
            catch (Exception ex)
            {
                WriteConsole(session, "[AI NPCs] Falha ao iniciar companion: " + ex.Message);
            }
        }

        public static Dictionary<string, object> DetectKelvaroq(string customPath)
        {
            if (!string.IsNullOrEmpty(customPath))
            {
                string trimmed = customPath.Trim();
                if (!Directory.Exists(trimmed) || string.IsNullOrEmpty(Kelvaroq.BestExecutable(trimmed)))
                {
                    return new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "installed", false },
                        { "error", "Pasta selecionada não contém Kelvaroq.exe ou kelvaroq-cli.exe." }
                    };
                }
                Config.Set("kelvaroq.installDir", Path.GetFullPath(trimmed));
            }

            Dictionary<string, object> status = Kelvaroq.DetectStatus(true);
            if (Json.Bool(Json.Opt(status, "installed"), false))
            {
                try
                {
                    LiveSync.SyncModsToAllBuilds("kelvaroq-detect");
                    LiveSync.Reconcile("kelvaroq-detect");
                    LiveSync.SetupWatchers();
                }
                catch (Exception ex) { Log.Write("kelvaroq.detect", ex.Message); }
                status["message"] = "Kelvaroq detectado e vinculado! Saves, mods nativos e Conquistas 3.0 sincronizados.";
            }
            else
            {
                bool pub = Json.Bool(Json.Opt(status, "publicAvailable"), false);
                status["message"] = pub
                    ? "Kelvaroq público detectado em github.com/fablinoo/kelvaroq/releases, mas ainda não está instalado neste PC."
                    : "Kelvaroq ainda não está instalado neste PC (confira releases em github.com/fablinoo/kelvaroq/releases).";
            }
            return status;
        }

        public static List<Dictionary<string, object>> MultiplayerMods()
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> mod in Mods.Installed())
            {
                if(!Json.Bool(Json.Opt(mod,"enabled"),true)||!Directory.Exists(Json.Str(Json.Opt(mod,"path"),"")))continue;
                string category = Json.Str(Json.Opt(mod, "category"), "").ToLowerInvariant();
                if (category == "multiplayer" || Json.Str(Json.Opt(mod, "name"), "").ToLowerInvariant().Contains("multiplayer"))
                    result.Add(mod);
            }
            return result;
        }
    }
}

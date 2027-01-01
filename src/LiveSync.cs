using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HaruLauncher
{
    public static class LiveSync
    {
        private static readonly object Gate = new object();
        private static readonly List<FileSystemWatcher> Watchers = new List<FileSystemWatcher>();
        private static readonly Dictionary<string, string> KnownFileHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ProvisionedBuilds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Dictionary<string, object>> Events = new List<Dictionary<string, object>>();

        private static Timer _debounceTimer;
        private static Timer _pollTimer;
        private static Timer _communityTimer;
        private static volatile bool _started;
        private static volatile bool _reconciling;
        private static volatile bool _pendingModSync;
        private static long _revision = 1;
        private static DateTime _lastSyncUtc = DateTime.UtcNow;
        private static string _lastSummary = "Vínculo em tempo real ativo";
        private static DateTime _playStartedUtc = DateTime.MinValue;
        private static int _lastTrackedPid;
        private static int _gamePollSkip;
        private static string _lastSlotErrMsg = "";
        private static DateTime _lastSlotErrUtc = DateTime.MinValue;

        private static readonly object StatusCacheLock = new object();
        private static long _cachedStatusRev = -1;
        private static DateTime _cachedStatusAt = DateTime.MinValue;
        private static int _cachedReadyPorts;
        private static int _cachedEnabledMods;
        private static Dictionary<string, object> _cachedActiveSave;

        // Cached community metrics
        private static readonly object CommunityLock = new object();
        private static int _githubStars = -1;
        private static int _activeTesters = 0;
        private static int _totalReports = 0;
        private static List<Dictionary<string, object>> _topActivePorts = new List<Dictionary<string, object>>();
        private static DateTime _communityFetchedUtc = DateTime.MinValue;

        public const string PublicRepoUrl = "https://github.com/haruzitz/six-apples-launcher";
        public const string PublicRepoSlug = "haruzitz/six-apples-launcher";

        public static long Revision { get { return Interlocked.Read(ref _revision); } }

        public static bool GlobalSettingsSync
        {
            get { return Json.Bool(Config.Get("sync.allPorts.v2", false), false); }
            set
            {
                Config.Set("sync.allPorts.v2", value);
                Config.Set("sync.allPorts", value);
                Bump("graphics", value ? "Sincronização global de gráficos ativada" : "Gráficos isolados por port");
            }
        }

        public static void Start()
        {
            if (_started) return;
            _started = true;

            LoadProvisionedSet();
            LoadCachedCommunity();

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HealInstalledModsPaths();
                    Reconcile("startup");
                    SyncModsToAllBuilds("startup");
                    SetupWatchers();
                }
                catch (Exception ex)
                {
                    Log.Write("livesync.start", ex.Message);
                }
            });

            _pollTimer = new Timer(delegate
            {
                try { PeriodicTick(); }
                catch (Exception ex) { Log.Write("livesync.bg", ex.Message); }
            }, null, 5000, 5000);
            _communityTimer = new Timer(delegate
            {
                try { RefreshCommunityLive(false); }
                catch (Exception ex) { Log.Write("livesync.bg", ex.Message); }
            }, null, 600, 10 * 60 * 1000);
        }

        private static void PeriodicTick()
        {
            try
            {
                int pid = Builds.GamePid;
                if (pid != 0 && _lastTrackedPid != pid)
                {
                    _lastTrackedPid = pid;
                    _playStartedUtc = DateTime.UtcNow;
                    Bump("session", "Partida iniciada · monitorando saves e ajustes ao vivo");
                }
                else if (pid == 0 && _lastTrackedPid != 0)
                {
                    _lastTrackedPid = 0;
                    _playStartedUtc = DateTime.MinValue;
                    _gamePollSkip = 0;
                    Reconcile("game-exit");
                    if (_pendingModSync)
                    {
                        SyncModsToAllBuilds("deferred-after-exit");
                    }
                    Bump("session", "Partida encerrada · progresso sincronizado em todos os ports");
                    return;
                }

                if (pid != 0 && _lastTrackedPid == pid)
                {
                    _gamePollSkip++;
                    try { Achievements.ReconcileProgress(); } catch { }
                    if (_gamePollSkip % 6 != 0) return;
                }
                else
                {
                    _gamePollSkip = 0;
                }

                Reconcile("poll");
                if (_pendingModSync && pid == 0)
                {
                    SyncModsToAllBuilds("retry-unlocked");
                }
            }
            catch (Exception ex)
            {
                Log.Write("livesync.tick", ex.Message);
            }
        }

        public static void SetupWatchers()
        {
            lock (Gate)
            {
                foreach (FileSystemWatcher w in Watchers)
                {
                    try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
                }
                Watchers.Clear();

                // Never watch builds recursively — avoids kernel notifications on 85k+ cache/pipelines/blobs files
                string buildsRoot = Paths.Ensure(Paths.Builds);
                WatchDir(buildsRoot, false);
                foreach (string bDir in Directory.GetDirectories(buildsRoot))
                {
                    if (Path.GetFileName(bDir).StartsWith("_")) continue;
                    WatchDir(Paths.Ensure(Path.Combine(bDir, "data")), true);
                    string modsSub = Path.Combine(bDir, "bin", "mods");
                    if (Directory.Exists(modsSub)) WatchDir(modsSub, true);
                }
                WatchDir(Paths.Ensure(Path.Combine(Paths.Saves, "shared")), true);
                WatchDir(Paths.Ensure(Paths.Mods), true);
                if (Cnf.IsInstalled()) WatchDir(Cnf.GameSaveRoot, true);

                string gameDir = Builds.GameFolder();
                if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                {
                    WatchDir(gameDir, false);
                }

                if (Kelvaroq.IsInstalled())
                {
                    string kMods = Kelvaroq.ModsDir();
                    if (!string.IsNullOrEmpty(kMods) && Directory.Exists(kMods))
                        WatchDir(kMods, true);
                    foreach (string kSaveRoot in Kelvaroq.DiscoverSaveDataRoots())
                    {
                        if (Directory.Exists(kSaveRoot))
                            WatchDir(kSaveRoot, true);
                    }
                }
            }
        }

        private static void WatchDir(string path, bool recursive)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                FileSystemWatcher watcher = new FileSystemWatcher(path);
                watcher.IncludeSubdirectories = recursive;
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size;
                FileSystemEventHandler handler = delegate(object s, FileSystemEventArgs e)
                {
                    if (ShouldIgnorePath(e.FullPath)) return;
                    ScheduleDebouncedReconcile();
                };
                RenamedEventHandler renamed = delegate(object s, RenamedEventArgs e)
                {
                    if (ShouldIgnorePath(e.FullPath)) return;
                    ScheduleDebouncedReconcile();
                };
                watcher.Changed += handler;
                watcher.Created += handler;
                watcher.Deleted += handler;
                watcher.Renamed += renamed;
                watcher.EnableRaisingEvents = true;
                Watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                Log.Write("livesync.watch", path + " -> " + ex.Message);
            }
        }

        private static bool ShouldIgnorePath(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return true;
            string lower = fullPath.ToLowerInvariant();
            if (lower.EndsWith(".tmp") || lower.EndsWith(".bak") || lower.EndsWith(".log")) return true;
            if (lower.Contains("\\cache\\pipelines\\") || lower.Contains("\\cache\\shaders\\") || lower.Contains("\\cache\\images\\") || lower.Contains("\\cache\\dstorage\\"))
                return true;
            if (lower.Contains("\\logs\\") || lower.Contains("\\temp\\")) return true;
            // For root game dump directory, only care about truekeys.ini
            string gameDir = Builds.GameFolder();
            if (!string.IsNullOrEmpty(gameDir) && lower.StartsWith(gameDir.ToLowerInvariant().TrimEnd('\\') + "\\"))
            {
                return !lower.EndsWith("\\truekeys.ini");
            }
            return false;
        }

        private static void ScheduleDebouncedReconcile()
        {
            lock (Gate)
            {
                if (_debounceTimer == null)
                {
                    _debounceTimer = new Timer(delegate
                    {
                        try { Reconcile("fs-event"); }
                        catch (Exception ex) { Log.Write("livesync.bg", ex.Message); }
                    }, null, 450, Timeout.Infinite);
                }
                else
                {
                    _debounceTimer.Change(450, Timeout.Infinite);
                }
            }
        }

        public static void Bump(string kind, string message)
        {
            Interlocked.Increment(ref _revision);
            _lastSyncUtc = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(message)) _lastSummary = message;

            lock (Events)
            {
                Dictionary<string, object> ev = new Dictionary<string, object>();
                ev["at"] = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                ev["kind"] = kind ?? "sync";
                ev["message"] = message ?? "";
                ev["revision"] = Interlocked.Read(ref _revision);
                Events.Insert(0, ev);
                while (Events.Count > 18) Events.RemoveAt(Events.Count - 1);
            }
        }

        // ------------------------------------------------------------------ Core Reconciler

        public static Dictionary<string, object> Reconcile(string trigger)
        {
            if (_reconciling)
            {
                return Status();
            }

            _reconciling = true;
            int savesMerged = 0;
            int settingsSynced = 0;
            int portsProvisioned = 0;

            try
            {
                lock (Updates.FilesLock)
                {
                    string shared79 = Paths.Ensure(Path.Combine(Paths.Saves, "shared", "7952987A"));
                    string activeTitleFolder = DetectActiveTitleFolder();

                    List<Dictionary<string, object>> installed = Builds.Installed();

                    // 1. Auto-provision any newly installed build immediately
                    foreach (Dictionary<string, object> b in installed)
                    {
                        string bid = Json.Str(Json.Opt(b, "id"), "");
                        bool exeExists = Json.Bool(Json.Opt(b, "exeExists"), false);
                        if (string.IsNullOrEmpty(bid) || !exeExists) continue;
                        if (!ProvisionedBuilds.Contains(bid))
                        {
                            ProvisionBuildInternal(bid, "auto-new-port");
                            portsProvisioned++;
                        }
                    }

                    // 2. Harvest newer saves from all ports & %LOCALAPPDATA% runners into Canonical Vault
                    List<string> harvestRoots = CollectAllDataRoots(installed, activeTitleFolder, true);
                    foreach (string dataRoot in harvestRoots)
                    {
                        savesMerged += HarvestSavesToVault(dataRoot, shared79);
                    }
                    savesMerged += Cnf.ImportSaves(shared79);
                    Saves.EnsureConnectedStorageBlobs(Path.Combine(shared79, "saves"));
                    savesMerged += Cnf.ExportSaves(shared79);

                    // 3. Distribute Canonical Vault saves out to all non-running installed ports
                    bool gameRunning = Builds.GamePid != 0 || AnyRunnerProcessOpen();
                    foreach (Dictionary<string, object> b in installed)
                    {
                        string bid = Json.Str(Json.Opt(b, "id"), "");
                        if (string.IsNullOrEmpty(bid)) continue;
                        if (Builds.IsKelvaroqBuild(bid, Json.Str(Json.Opt(b, "exe"), "")) &&
                            !Directory.Exists(Path.Combine(Paths.Builds, bid)))
                            continue;
                        if (gameRunning && IsBuildLikelyRunning(bid)) continue;

                        string portDir = Workspace.BuildFolder(bid);
                        if (!Directory.Exists(portDir)) continue;

                        string target79 = Paths.Ensure(Path.Combine(portDir, "data", "7952987A"));
                        savesMerged += DistributeVaultSavesToPort(shared79, target79);

                        if (activeTitleFolder != "7952987A")
                        {
                            string targetAlt = Paths.Ensure(Path.Combine(portDir, "data", activeTitleFolder));
                            savesMerged += DistributeVaultSavesToPort(shared79, targetAlt);
                        }
                    }
                    if (Kelvaroq.IsInstalled() && !(gameRunning && IsBuildLikelyRunning(Kelvaroq.BuildId)))
                    {
                        foreach (string kRoot in Kelvaroq.DiscoverSaveDataRoots())
                        {
                            if (Directory.Exists(kRoot))
                                savesMerged += DistributeVaultSavesToPort(shared79, kRoot);
                        }
                    }

                    // 4. Sync Graphics & Controls INIs / XMLs bidirectionally
                    settingsSynced += ReconcileSettingsFiles(installed, shared79);

                    // 5. Watch TrueKeys live changes in game folder
                    settingsSynced += ReconcileTrueKeys();

                    // 6. Sync Local Achievements 3.0 progress & config across all ports
                    Achievements.ReconcileProgress();
                }

                if (portsProvisioned > 0)
                {
                    Bump("port", "Novo port vinculado com seus saves, mods e configurações");
                }
                else if (savesMerged > 0)
                {
                    Dictionary<string, object> topSave = Saves.LatestSaveSummary();
                    string mission = Json.Str(Json.Opt(topSave, "mission"), "");
                    int pct = Json.Int(Json.Opt(topSave, "percent"), -1);
                    string detail = mission.Length > 0
                        ? ("Save sincronizado · " + mission + (pct >= 0 ? " (" + pct + "%)" : ""))
                        : "Saves sincronizados em tempo real";
                    Bump("saves", detail);
                }
                else if (settingsSynced > 0)
                {
                    Bump("graphics", "Configurações sincronizadas entre jogo e launcher");
                }
            }
            catch (Exception ex)
            {
                Log.Write("livesync.reconcile", trigger + " -> " + ex.Message);
            }
            finally
            {
                _reconciling = false;
            }

            return Status();
        }

        public static string DetectActiveTitleFolder()
        {
            try
            {
                string gameDir = Builds.GameFolder();
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return "7952987A";
                string manifest = Path.Combine(gameDir, "MicrosoftGame.config");
                if (!File.Exists(manifest)) return "00000000";
                string text = Regex.Replace(File.ReadAllText(manifest), "<!--.*?-->", "", RegexOptions.Singleline);
                Match m = Regex.Match(text, @"<TitleId>\s*([0-9A-Fa-f]{1,8})\s*</TitleId>");
                if (!m.Success) return "00000000";
                uint val = Convert.ToUInt32(m.Groups[1].Value, 16);
                return val.ToString("X8", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "7952987A";
            }
        }

        private static List<string> CollectAllDataRoots(List<Dictionary<string, object>> installed, string activeTitleFolder, bool includeLocalAppData)
        {
            List<string> list = new List<string>();
            foreach (Dictionary<string, object> b in installed)
            {
                string bid = Json.Str(Json.Opt(b, "id"), "");
                if (string.IsNullOrEmpty(bid)) continue;
                string dir = Workspace.BuildFolder(bid);
                AddIfExists(list, Path.Combine(dir, "data", "7952987A"));
                if (activeTitleFolder != "7952987A")
                    AddIfExists(list, Path.Combine(dir, "data", activeTitleFolder));
            }
            if (includeLocalAppData)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (string runner in new[] { "clancy", "larp", "vodka", "kovak", "tequila", "victory", "bogdy", "sixmoon", "donnie" })
                {
                    AddIfExists(list, Path.Combine(local, runner, "data", "7952987A"));
                    AddIfExists(list, Path.Combine(local, runner, "data", "00000000"));
                }
            }
            if (Kelvaroq.IsInstalled())
            {
                foreach (string kRoot in Kelvaroq.DiscoverSaveDataRoots())
                {
                    AddIfExists(list, kRoot);
                }
            }
            return list;
        }

        private static void AddIfExists(List<string> list, string dir)
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && !list.Contains(dir))
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        list.Add(dir);
                }
                catch { }
            }
        }

        internal static bool AnyRunnerProcessOpen()
        {
            foreach (string name in new[] { "cnf", "clancy", "larp", "frankenstein", "suspect-native", "vodka", "vodka-custom", "kovak", "tequila", "whiskey-hybrid", "whiskey-hybrid-compat", "minixs", "victory", "victory-amd", "sherex", "donnie", "kelvaroq", "kelvaroq-cli", "kelvaroq-engine" })
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(name);
                    bool active = false;
                    foreach (Process p in procs)
                    {
                        using (p) { if (!p.HasExited) active = true; }
                    }
                    if (active) return true;
                }
                catch { }
            }
            return false;
        }

        private static bool IsBuildLikelyRunning(string buildId)
        {
            Dictionary<string, object> console = Builds.GameConsole();
            string active = Json.Str(Json.Opt(console, "build"), "");
            if (string.Equals(active, buildId, StringComparison.OrdinalIgnoreCase) && Builds.GamePid != 0)
                return true;
            return AnyRunnerProcessOpen();
        }

        // ------------------------------------------------------------------ Save Slot Sync (Live-Safe with FileShare.ReadWrite)

        private static int HarvestSavesToVault(string sourceRoot, string vaultRoot)
        {
            return SyncDataTree(sourceRoot, vaultRoot);
        }

        private static int DistributeVaultSavesToPort(string vaultRoot, string targetRoot)
        {
            return SyncDataTree(vaultRoot, targetRoot);
        }

        private static int SyncDataTree(string sourceRoot, string targetRoot)
        {
            if (!Directory.Exists(sourceRoot)) return 0;
            if (string.Equals(Path.GetFullPath(sourceRoot).TrimEnd('\\'), Path.GetFullPath(targetRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return 0;

            int copiedUnits = 0;
            Paths.Ensure(targetRoot);

            // 1. Save containers (each slot version vN is copied atomically when newer & complete)
            string srcSaves = Path.Combine(sourceRoot, "saves");
            if (Directory.Exists(srcSaves))
            {
                HashSet<string> processedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] allFiles;
                try { allFiles = Directory.GetFiles(srcSaves, "manifest", SearchOption.AllDirectories); }
                catch { allFiles = new string[0]; }

                foreach (string manifestFile in allFiles)
                {
                    try
                    {
                        string versionDir = Path.GetDirectoryName(manifestFile);
                        if (string.IsNullOrEmpty(versionDir)) continue;
                        string vName = Path.GetFileName(versionDir);
                        if (!Regex.IsMatch(vName, @"^v\d+$", RegexOptions.IgnoreCase)) continue;

                        string blob0 = Path.Combine(versionDir, "0");
                        if (!File.Exists(blob0)) continue;

                        FileInfo mInfo = new FileInfo(manifestFile);
                        FileInfo bInfo = new FileInfo(blob0);
                        if (mInfo.Length == 0 || bInfo.Length == 0) continue;

                        // Ensure game finished flushing (at least 250ms quiet)
                        DateTime newestSrc = bInfo.LastWriteTimeUtc > mInfo.LastWriteTimeUtc ? bInfo.LastWriteTimeUtc : mInfo.LastWriteTimeUtc;
                        if ((DateTime.UtcNow - newestSrc).TotalMilliseconds < 250) continue;

                        string slotDir = Path.GetDirectoryName(versionDir);
                        if (string.IsNullOrEmpty(slotDir) || !Path.GetFileName(slotDir).Contains("~")) continue;

                        // Find highest version inside this slotDir
                        string bestVersionDir = HighestValidVersionDir(slotDir);
                        if (string.IsNullOrEmpty(bestVersionDir) || !processedSlots.Add(slotDir)) continue;

                        string relSlot = slotDir.Substring(sourceRoot.Length).TrimStart('\\');
                        string dstSlot = Path.Combine(targetRoot, relSlot);

                        DateTime srcTime = MaxWriteTimeUtc(bestVersionDir);
                        string dstBest = Directory.Exists(dstSlot) ? HighestValidVersionDir(dstSlot) : "";
                        DateTime dstTime = string.IsNullOrEmpty(dstBest) ? DateTime.MinValue : MaxWriteTimeUtc(dstBest);

                        // Skip if target already has equal or newer save (1s tolerance for filesystem precision)
                        if (!string.IsNullOrEmpty(dstBest) && (srcTime - dstTime).TotalSeconds <= 0.5)
                        {
                            // Also check hash of blob 0 if timestamps are close
                            if (SharedReadHash(Path.Combine(bestVersionDir, "0")) == SharedReadHash(Path.Combine(dstBest, "0")))
                                continue;
                            if (srcTime <= dstTime) continue;
                        }

                        CopySlotContainerShared(slotDir, dstSlot);
                        copiedUnits++;
                    }
                    catch (Exception ex)
                    {
                        string msg = ex.Message ?? "";
                        DateTime nowUtc = DateTime.UtcNow;
                        if (msg != _lastSlotErrMsg || (nowUtc - _lastSlotErrUtc).TotalSeconds >= 60)
                        {
                            _lastSlotErrMsg = msg;
                            _lastSlotErrUtc = nowUtc;
                            Log.Write("livesync.slot", msg);
                        }
                    }
                }
            }

            // 2. Storage files (excluding settings.xml which is handled by settings reconciler, or sync if missing)
            string srcStorage = Path.Combine(sourceRoot, "storage");
            if (Directory.Exists(srcStorage))
            {
                string[] storageFiles;
                try { storageFiles = Directory.GetFiles(srcStorage, "*", SearchOption.AllDirectories); }
                catch { storageFiles = new string[0]; }

                foreach (string sf in storageFiles)
                {
                    try
                    {
                        string rel = sf.Substring(sourceRoot.Length).TrimStart('\\');
                        string df = Path.Combine(targetRoot, rel);
                        if (File.Exists(df))
                        {
                            DateTime st = File.GetLastWriteTimeUtc(sf);
                            DateTime dt = File.GetLastWriteTimeUtc(df);
                            if ((st - dt).TotalSeconds <= 1.0) continue;
                            if (SharedReadHash(sf) == SharedReadHash(df)) continue;
                        }
                        CopyFileShared(sf, df);
                        copiedUnits++;
                    }
                    catch { }
                }
            }

            return copiedUnits;
        }

        private static string HighestValidVersionDir(string slotDir)
        {
            string best = "";
            int bestVer = -1;
            DateTime bestTime = DateTime.MinValue;
            try
            {
                foreach (string dir in Directory.GetDirectories(slotDir))
                {
                    Match m = Regex.Match(Path.GetFileName(dir), @"^v(\d+)$", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string mf = Path.Combine(dir, "manifest");
                    string b0 = Path.Combine(dir, "0");
                    if (!File.Exists(mf) || !File.Exists(b0)) continue;
                    if (new FileInfo(mf).Length == 0 || new FileInfo(b0).Length == 0) continue;
                    int ver;
                    if (!int.TryParse(m.Groups[1].Value, out ver)) continue;
                    DateTime t = MaxWriteTimeUtc(dir);
                    if (t > bestTime || (t == bestTime && ver > bestVer))
                    {
                        bestVer = ver;
                        bestTime = t;
                        best = dir;
                    }
                }
            }
            catch { }
            return best;
        }

        private static DateTime MaxWriteTimeUtc(string dir)
        {
            DateTime max = DateTime.MinValue;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (t > max) max = t;
                }
            }
            catch { }
            return max;
        }

        internal static void CopySlotContainerShared(string srcSlot, string dstSlot)
        {
            string stageRoot = Paths.Ensure(Path.Combine(Paths.Cache, "s"));
            string stage = Path.Combine(stageRoot, Guid.NewGuid().ToString("N").Substring(0, 8));
            Paths.Ensure(stage);
            try
            {
                CopyTreeIntoStage(srcSlot, stage);
                if (Directory.Exists(dstSlot))
                {
                    string bak = Path.Combine(Paths.Ensure(Path.Combine(Paths.Backups, "sync-slots")),
                        Path.GetFileName(dstSlot) + "-" + DateTime.UtcNow.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                    if (bak.Length < 248)
                    {
                        try { Directory.Move(dstSlot, bak); }
                        catch { Directory.Delete(dstSlot, true); }
                    }
                    else
                    {
                        try { Directory.Delete(dstSlot, true); } catch { }
                    }
                    PruneOldSlotBackups();
                }
                else
                {
                    Paths.Ensure(Path.GetDirectoryName(dstSlot));
                }
                try
                {
                    Directory.Move(stage, dstSlot);
                }
                catch (IOException)
                {
                    CopyTreeIntoStage(stage, dstSlot);
                }
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    try { Directory.Delete(stage, true); } catch { }
                }
            }
        }

        private static void CopyTreeIntoStage(string srcDir, string dstDir)
        {
            Paths.Ensure(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                string dstFile = Path.Combine(dstDir, Path.GetFileName(file));
                DateTime writeUtc = File.GetLastWriteTimeUtc(file);
                using (FileStream input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (FileStream output = new FileStream(dstFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
                File.SetLastWriteTimeUtc(dstFile, writeUtc);
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                CopyTreeIntoStage(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
            }
        }

        private static void PruneOldSlotBackups()
        {
            try
            {
                string dir = Path.Combine(Paths.Backups, "sync-slots");
                if (!Directory.Exists(dir)) return;
                string[] subdirs = Directory.GetDirectories(dir);
                if (subdirs.Length <= 24) return;
                Array.Sort(subdirs, delegate(string a, string b)
                {
                    return Directory.GetCreationTimeUtc(b).CompareTo(Directory.GetCreationTimeUtc(a));
                });
                for (int i = 24; i < subdirs.Length; i++)
                {
                    try { Directory.Delete(subdirs[i], true); } catch { }
                }
            }
            catch { }
        }

        private static void CopyTreeShared(string srcDir, string dstDir)
        {
            Paths.Ensure(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                CopyFileShared(file, Path.Combine(dstDir, Path.GetFileName(file)));
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                CopyTreeShared(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
            }
        }

        public static void CopyFileShared(string srcFile, string dstFile)
        {
            Paths.Ensure(Path.GetDirectoryName(dstFile));
            string tmp = dstFile + ".t" + Guid.NewGuid().ToString("N").Substring(0, 6);
            DateTime writeUtc = File.GetLastWriteTimeUtc(srcFile);
            if (tmp.Length >= 252)
            {
                using (FileStream input = new FileStream(srcFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (FileStream output = new FileStream(dstFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
                File.SetLastWriteTimeUtc(dstFile, writeUtc);
                return;
            }
            try
            {
                using (FileStream input = new FileStream(srcFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (FileStream output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
                File.SetLastWriteTimeUtc(tmp, writeUtc);
                if (File.Exists(dstFile))
                {
                    File.Copy(tmp, dstFile, true);
                    File.SetLastWriteTimeUtc(dstFile, writeUtc);
                    File.Delete(tmp);
                }
                else
                {
                    File.Move(tmp, dstFile);
                }
            }
            finally
            {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }
        }

        public static string SharedReadHash(string file)
        {
            try
            {
                if (!File.Exists(file)) return "";
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create())
                {
                    return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                }
            }
            catch { return ""; }
        }

        // ------------------------------------------------------------------ Bidirectional Settings Sync

        private static int ReconcileSettingsFiles(List<Dictionary<string, object>> installed, string shared79)
        {
            int changes = 0;
            if (!GlobalSettingsSync) return 0;

            // Track settings.ini, menu_style.ini, and controls.ini across vault and all installed ports
            string[] trackedRelatives = new[]
            {
                "data\\7952987A\\settings.ini",
                "data\\7952987A\\menu_style.ini",
                "controls.ini"
            };

            foreach (string rel in trackedRelatives)
            {
                string vaultFile = rel == "controls.ini"
                    ? Path.Combine(shared79, "controls.ini")
                    : Path.Combine(shared79, Path.GetFileName(rel));

                string winnerFile = "";
                DateTime winnerTime = DateTime.MinValue;
                bool anyChangedSinceLastCheck = false;

                List<string> candidates = new List<string>();
                if (File.Exists(vaultFile)) candidates.Add(vaultFile);

                foreach (Dictionary<string, object> b in installed)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid) || bid == Builds.VodkaId || Builds.IsKelvaroqBuild(bid, "")) continue;
                    string pf = Path.Combine(Workspace.BuildFolder(bid), rel);
                    if (File.Exists(pf)) candidates.Add(pf);
                }

                string vaultHash = File.Exists(vaultFile) ? SharedReadHash(vaultFile) : "";
                DateTime vaultTime = File.Exists(vaultFile) ? File.GetLastWriteTimeUtc(vaultFile) : DateTime.MinValue;

                foreach (string c in candidates)
                {
                    string h = SharedReadHash(c);
                    if (h.Length == 0) continue;
                    string prev;
                    if (!KnownFileHashes.TryGetValue(c, out prev))
                    {
                        KnownFileHashes[c] = h;
                        DateTime wt = File.GetLastWriteTimeUtc(c);
                        if (vaultHash.Length > 0 && h != vaultHash && (wt - vaultTime).TotalSeconds > 0.2)
                        {
                            anyChangedSinceLastCheck = true;
                            if (wt > winnerTime)
                            {
                                winnerTime = wt;
                                winnerFile = c;
                            }
                        }
                    }
                    else if (prev != h)
                    {
                        KnownFileHashes[c] = h;
                        anyChangedSinceLastCheck = true;
                        DateTime wt = File.GetLastWriteTimeUtc(c);
                        if (wt > winnerTime)
                        {
                            winnerTime = wt;
                            winnerFile = c;
                        }
                    }
                }

                // On first boot if vault doesn't exist yet, pick newest existing port file
                if (!File.Exists(vaultFile) && candidates.Count > 0)
                {
                    foreach (string c in candidates)
                    {
                        DateTime wt = File.GetLastWriteTimeUtc(c);
                        if (wt > winnerTime) { winnerTime = wt; winnerFile = c; }
                    }
                }

                if (string.IsNullOrEmpty(winnerFile)) continue;

                // Merge winner's INI key-values into vault and into every other port's file (preserving build-unique keys!)
                Dictionary<string, string> winnerPairs = ReadIniPairsShared(winnerFile);
                if (winnerPairs.Count == 0) continue;

                if (MergeIniPairsIntoFile(vaultFile, winnerPairs, true))
                {
                    KnownFileHashes[vaultFile] = SharedReadHash(vaultFile);
                    if (anyChangedSinceLastCheck) changes++;
                }

                foreach (Dictionary<string, object> b in installed)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid) || bid == Builds.VodkaId || Builds.IsKelvaroqBuild(bid, "")) continue;
                    string dir = Workspace.BuildFolder(bid);
                    if (!Directory.Exists(dir)) continue;
                    string targetFile = Path.Combine(dir, rel);
                    if (string.Equals(Path.GetFullPath(targetFile), Path.GetFullPath(winnerFile), StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Only update keys that exist in target OR core shared keys if target doesn't exist yet
                    bool createIfMissing = File.Exists(Path.Combine(dir, "bin", "clancy.exe")) ||
                                           File.Exists(Path.Combine(dir, "bin", "larp.exe")) ||
                                           Builds.IsVodkaSchemaBuild(bid, null) ||
                                           bid == Builds.VodkaId;
                    if (!File.Exists(targetFile) && !createIfMissing) continue;

                    if (MergeIniPairsIntoFile(targetFile, winnerPairs, !File.Exists(targetFile)))
                    {
                        KnownFileHashes[targetFile] = SharedReadHash(targetFile);
                        if (anyChangedSinceLastCheck) changes++;
                    }
                    if (rel == "controls.ini")
                    {
                        SyncControlsToVodkaBindings(dir, Path.Combine(dir, "bin"));
                    }
                }
            }

            return changes;
        }

        private static int ReconcileTrueKeys()
        {
            try
            {
                string gameDir = Builds.GameFolder();
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return 0;
                string tkIni = Path.Combine(gameDir, "truekeys.ini");
                string masterIni = Path.Combine(Paths.Ensure(Workspace.ConfigRoot), "truekeys-master.ini");

                if (File.Exists(tkIni))
                {
                    string h = SharedReadHash(tkIni);
                    string prev;
                    if (!KnownFileHashes.TryGetValue(tkIni, out prev))
                    {
                        KnownFileHashes[tkIni] = h;
                        if (!File.Exists(masterIni) || SharedReadHash(masterIni) != h)
                            CopyFileShared(tkIni, masterIni);
                        return 0;
                    }
                    if (prev != h && h.Length > 0)
                    {
                        KnownFileHashes[tkIni] = h;
                        CopyFileShared(tkIni, masterIni);
                        return 1;
                    }
                }
                else if (File.Exists(masterIni) && File.Exists(Path.Combine(gameDir, "input_icons_truekeys.gfx")))
                {
                    CopyFileShared(masterIni, tkIni);
                    KnownFileHashes[tkIni] = SharedReadHash(tkIni);
                    return 1;
                }
            }
            catch { }
            return 0;
        }

        public static Dictionary<string, string> ReadIniPairsShared(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(path)) return map;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";") || trimmed.StartsWith("["))
                            continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Split(new[] { ';', '#' }, 2)[0].Trim();
                        if (key.Length > 0) map[key] = val;
                    }
                }
            }
            catch { }
            return map;
        }

        private static bool IsPictureSectionKey(string key)
        {
            string[] pic = new[]
            {
                "language", "resolution", "display_mode", "borderless", "frame_rate", "upscaler",
                "upscaler_mode", "upscaler_sharpening", "upscaler_sharpener", "hud_placement", "hud_scale",
                "exposure", "hdr", "hdr_paper_white", "hdr_peak_nits", "frame_generation", "frame_generator",
                "reflex", "antilag2", "texture_detail", "nvapi_cvv", "first_person", "fov_third_on_foot",
                "fov_third_vehicle", "fov_first_on_foot", "fov_first_vehicle", "weather_fix", "vsync",
                "vignette", "film_grain", "lens_flares", "scaling_mode", "taa", "motion_blur",
                "motion_blur_limit", "motion_blur_scale", "gamma", "sync_interval", "draw_scale",
                "crowd_density", "traffic_density"
            };
            for (int i = 0; i < pic.Length; i++)
            {
                if (string.Equals(pic[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool IsLayerSectionKey(string key)
        {
            return string.Equals(key, "pipeline_cache_dir", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key, "keep_graphics_pipelines", StringComparison.OrdinalIgnoreCase);
        }

        private static int FindSectionLineIndex(List<string> lines, string sectionHeader)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (string.Equals(lines[i].Trim(), sectionHeader, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        public static bool MergeIniPairsIntoFile(string filePath, Dictionary<string, string> incoming, bool allowNewKeys)
        {
            try
            {
                List<string> lines = new List<string>();
                if (File.Exists(filePath))
                {
                    using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        string l;
                        while ((l = sr.ReadLine()) != null) lines.Add(l);
                    }
                }

                bool modified = false;
                bool isClancyTemplate = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].IndexOf("CLANCY_", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isClancyTemplate = true;
                        break;
                    }
                }

                Dictionary<string, string> effectiveIncoming = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string> kv in incoming)
                {
                    if (isClancyTemplate)
                    {
                        if (string.Equals(kv.Key, "display_mode", StringComparison.OrdinalIgnoreCase))
                        {
                            string dm = kv.Value.Trim().ToLowerInvariant();
                            effectiveIncoming["borderless"] = (dm == "windowed" || dm == "off") ? "off" : "on";
                            continue;
                        }
                        if (string.Equals(kv.Key, "draw_scale", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (string.Equals(kv.Key, "traffic_density", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(kv.Key, "crowd_density", StringComparison.OrdinalIgnoreCase))
                        {
                            string dv = kv.Value.Trim().ToLowerInvariant();
                            if (dv != "default" && dv != "25%" && dv != "50%" && dv != "75%" && dv != "100%")
                                continue;
                        }
                    }
                    effectiveIncoming[kv.Key] = kv.Value;
                }

                int pictureIdx = FindSectionLineIndex(lines, "[picture]");
                int untestedIdx = FindSectionLineIndex(lines, "[untested]");
                int layerIdx = FindSectionLineIndex(lines, "[layer]");

                // Remove graphics/gameplay keys mistakenly appended inside [layer] on earlier versions
                if (layerIdx >= 0 && (pictureIdx >= 0 || untestedIdx >= 0))
                {
                    for (int i = lines.Count - 1; i > layerIdx; i--)
                    {
                        string t = lines[i].Trim();
                        if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";")) continue;
                        if (t.StartsWith("[")) break;
                        int eq = lines[i].IndexOf('=');
                        if (eq <= 0) continue;
                        string k = lines[i].Substring(0, eq).Trim();
                        if (!IsLayerSectionKey(k))
                        {
                            lines.RemoveAt(i);
                            modified = true;
                        }
                    }
                }

                Dictionary<string, int> keyLineIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";") || t.StartsWith("[")) continue;
                    int eq = lines[i].IndexOf('=');
                    if (eq > 0)
                    {
                        string k = lines[i].Substring(0, eq).Trim();
                        if (!keyLineIndex.ContainsKey(k)) keyLineIndex[k] = i;
                    }
                }

                List<string> toInsertPicture = new List<string>();
                List<string> toInsertUntested = new List<string>();
                List<string> toAppendEnd = new List<string>();

                foreach (KeyValuePair<string, string> kv in effectiveIncoming)
                {
                    int idx;
                    if (keyLineIndex.TryGetValue(kv.Key, out idx))
                    {
                        string oldLine = lines[idx];
                        int eq = oldLine.IndexOf('=');
                        string oldValPart = oldLine.Substring(eq + 1);
                        int commentIdx = oldValPart.IndexOfAny(new[] { ';', '#' });
                        string oldVal = (commentIdx >= 0 ? oldValPart.Substring(0, commentIdx) : oldValPart).Trim();
                        string commentSuffix = commentIdx >= 0 ? " " + oldValPart.Substring(commentIdx).Trim() : "";
                        if (oldVal != kv.Value)
                        {
                            lines[idx] = kv.Key + " = " + kv.Value + commentSuffix;
                            modified = true;
                        }
                    }
                    else if (allowNewKeys || IsUniversalGraphicsKey(kv.Key))
                    {
                        string formatted = kv.Key + " = " + kv.Value;
                        if (IsPictureSectionKey(kv.Key) && (untestedIdx >= 0 || layerIdx >= 0))
                            toInsertPicture.Add(formatted);
                        else if (!IsLayerSectionKey(kv.Key) && layerIdx >= 0)
                            toInsertUntested.Add(formatted);
                        else
                            toAppendEnd.Add(formatted);
                        modified = true;
                    }
                }

                if (toInsertPicture.Count > 0)
                {
                    int anchor = FindSectionLineIndex(lines, "[untested]");
                    if (anchor < 0) anchor = FindSectionLineIndex(lines, "[layer]");
                    if (anchor >= 0) lines.InsertRange(anchor, toInsertPicture);
                    else lines.AddRange(toInsertPicture);
                }
                if (toInsertUntested.Count > 0)
                {
                    int anchor = FindSectionLineIndex(lines, "[layer]");
                    if (anchor >= 0) lines.InsertRange(anchor, toInsertUntested);
                    else lines.AddRange(toInsertUntested);
                }
                if (toAppendEnd.Count > 0)
                {
                    lines.AddRange(toAppendEnd);
                }

                if (!modified) return false;

                Paths.Ensure(Path.GetDirectoryName(filePath));
                string tmp = filePath + ".t" + Guid.NewGuid().ToString("N").Substring(0, 6);
                File.WriteAllLines(tmp, lines.ToArray(), new UTF8Encoding(false));
                if (File.Exists(filePath))
                {
                    File.Copy(tmp, filePath, true);
                    File.Delete(tmp);
                }
                else
                {
                    File.Move(tmp, filePath);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("livesync.ini", filePath + " -> " + ex.Message);
                return false;
            }
        }

        private static bool IsUniversalGraphicsKey(string key)
        {
            string[] core = new[]
            {
                "resolution", "display_mode", "frame_rate", "desired_fps", "hdr", "sync_interval",
                "upscaler", "upscaler_mode", "upscaler_sharpening", "frame_generation", "frame_generator",
                "reflex", "texture_detail", "texture_quality", "draw_scale", "crowd_density", "traffic_density",
                "motion_blur", "depth_of_field", "gamma", "graphics_quality_preset", "shadow_grass_shadows",
                "directional_shadow_quality", "reflection_quality", "lighting_quality", "volumetrics_quality", "water_quality"
            };
            for (int i = 0; i < core.Length; i++)
            {
                if (string.Equals(core[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static void PropagateSettingsFromLauncher(string primaryBuildId, string fileKind, Dictionary<string, string> changes)
        {
            if (changes == null || changes.Count == 0) return;
            lock (Updates.FilesLock)
            {
                string shared79 = Paths.Ensure(Path.Combine(Paths.Saves, "shared", "7952987A"));
                string rel = fileKind == "controls"
                    ? "controls.ini"
                    : (fileKind == "menu" ? "data\\7952987A\\menu_style.ini" : "data\\7952987A\\settings.ini");

                string vaultFile = fileKind == "controls"
                    ? Path.Combine(shared79, "controls.ini")
                    : Path.Combine(shared79, fileKind == "menu" ? "menu_style.ini" : "settings.ini");

                if (GlobalSettingsSync)
                {
                    MergeIniPairsIntoFile(vaultFile, changes, true);
                    KnownFileHashes[vaultFile] = SharedReadHash(vaultFile);
                }

                foreach (Dictionary<string, object> b in Builds.Installed())
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid)) continue;
                    if (bid == Builds.VodkaId && !string.Equals(bid, primaryBuildId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!GlobalSettingsSync && !string.Equals(bid, primaryBuildId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string dir = Workspace.BuildFolder(bid);
                    if (!Directory.Exists(dir)) continue;
                    string tf = Path.Combine(dir, rel);
                    bool allowNew = string.Equals(bid, primaryBuildId, StringComparison.OrdinalIgnoreCase) || !File.Exists(tf);
                    if (MergeIniPairsIntoFile(tf, changes, allowNew))
                    {
                        KnownFileHashes[tf] = SharedReadHash(tf);
                    }
                    if (fileKind == "controls")
                    {
                        SyncControlsToVodkaBindings(dir, Path.Combine(dir, "bin"));
                    }
                }
            }
            Bump("graphics", "Ajustes aplicados e vinculados" + (GlobalSettingsSync ? " em todos os ports" : ""));
        }

        // ------------------------------------------------------------------ Mod Path Healing & Universal Mod Sync

        public static void HealInstalledModsPaths()
        {
            try
            {
                List<Dictionary<string, object>> list = Mods.Installed();
                bool changed = false;
                foreach (Dictionary<string, object> mod in list)
                {
                    string id = Json.Str(Json.Opt(mod, "id"), "");
                    if (string.IsNullOrEmpty(id)) continue;
                    string activeDir = Path.Combine(Workspace.ModsCatalog, id);
                    string disabledDir = activeDir + ".disabled";
                    string expected = Directory.Exists(disabledDir) && !Directory.Exists(activeDir) ? disabledDir : activeDir;
                    bool actualEnabled = !expected.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

                    if (Json.Str(Json.Opt(mod, "path"), "") != expected)
                    {
                        mod["path"] = expected;
                        changed = true;
                    }
                    if (Json.Bool(Json.Opt(mod, "enabled"), true) != actualEnabled && (Directory.Exists(activeDir) || Directory.Exists(disabledDir)))
                    {
                        mod["enabled"] = actualEnabled;
                        changed = true;
                    }
                }

                // Also discover any catalog mod folders on disk that are missing from installed-mods.json
                if (Directory.Exists(Workspace.ModsCatalog))
                {
                    foreach (string dir in Directory.GetDirectories(Workspace.ModsCatalog))
                    {
                        string folderName = Path.GetFileName(dir);
                        bool disabled = folderName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                        string id = disabled ? folderName.Substring(0, folderName.Length - ".disabled".Length) : folderName;
                        bool found = false;
                        foreach (Dictionary<string, object> m in list)
                        {
                            if (string.Equals(Json.Str(Json.Opt(m, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                            {
                                found = true;
                                break;
                            }
                        }
                        if (!found)
                        {
                            Dictionary<string, object> manifest = new Dictionary<string, object>();
                            string mf = Path.Combine(dir, "mod.json");
                            if (File.Exists(mf)) { try { manifest = Json.Obj(Json.Parse(File.ReadAllText(mf))); } catch { } }
                            Dictionary<string, object> entry = new Dictionary<string, object>();
                            entry["id"] = id;
                            entry["name"] = Json.Str(Json.Opt(manifest, "name"), id);
                            entry["repo"] = Json.Str(Json.Opt(manifest, "repo"), "");
                            entry["version"] = Json.Str(Json.Opt(manifest, "version"), "");
                            entry["category"] = Json.Str(Json.Opt(manifest, "category"), "other");
                            entry["path"] = dir;
                            entry["installedAt"] = Json.Str(Json.Opt(manifest, "installedAt"), DateTime.Now.ToString("o", CultureInfo.InvariantCulture));
                            entry["enabled"] = !disabled;
                            entry["targetBuild"] = "";
                            list.Add(entry);
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    Paths.Ensure(Paths.State);
                    File.WriteAllText(Paths.InstalledModsFile, Json.Serialize(list));
                }
            }
            catch (Exception ex)
            {
                Log.Write("livesync.healmods", ex.Message);
            }
        }

        public static Dictionary<string, object> SyncModsToAllBuilds(string trigger)
        {
            Dictionary<string, object> summary = new Dictionary<string, object>();
            summary["ok"] = true;
            int syncedPorts = 0;
            bool deferred = false;

            lock (Updates.FilesLock)
            {
                HealInstalledModsPaths();
                List<Dictionary<string, object>> installedBuilds = Builds.Installed();
                List<Dictionary<string, object>> allLocalAndCatalog = LocalMods.List();

                foreach (Dictionary<string, object> b in installedBuilds)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid) || bid == Builds.VodkaId) continue;
                    string exePath = Json.Str(Json.Opt(b, "exe"), "");
                    if (Builds.IsKelvaroqBuild(bid, exePath))
                    {
                        try
                        {
                            Kelvaroq.SyncNativeDllMods(allLocalAndCatalog);
                            syncedPorts++;
                        }
                        catch (Exception ex)
                        {
                            Log.Write("livesync.kelvaroq-mods", ex.Message);
                        }
                        continue;
                    }
                    string buildDir = Workspace.BuildFolder(bid);
                    string binDir = Path.Combine(buildDir, "bin");
                    if (!Directory.Exists(binDir) && !string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                        binDir = Path.GetDirectoryName(exePath);
                    if (string.IsNullOrEmpty(binDir) || !Directory.Exists(binDir)) continue;

                    try
                    {
                        DeployModsToSingleBuild(bid, buildDir, binDir, allLocalAndCatalog);
                        syncedPorts++;
                    }
                    catch (IOException ioEx)
                    {
                        deferred = true;
                        _pendingModSync = true;
                        Log.Write("livesync.mods", bid + " deferred (" + ioEx.Message + ")");
                    }
                    catch (Exception ex)
                    {
                        Log.Write("livesync.mods", bid + " -> " + ex.Message);
                    }
                }
            }

            if (!deferred) _pendingModSync = false;
            try { Achievements.SyncAllBuilds(); Achievements.ReconcileProgress(); }
            catch (Exception achEx) { Log.Write("livesync.achievements", achEx.Message); }
            try { Trainer.SyncAllBuilds(); }
            catch (Exception trEx) { Log.Write("livesync.trainer", trEx.Message); }
            summary["syncedPorts"] = syncedPorts;
            summary["deferred"] = deferred;
            if (trigger != "startup" && trigger != "poll")
            {
                Bump("mods", deferred
                    ? "Mod salvo · será aplicado assim que o jogo fechar"
                    : ("Mods sincronizados em " + syncedPorts + " port(s)"));
            }
            return summary;
        }

        private static void DeployModsToSingleBuild(string buildId, string buildDir, string binDir, List<Dictionary<string, object>> allMods)
        {
            string modsDest = Paths.Ensure(Path.Combine(binDir, "mods"));
            string scriptsDest = Paths.Ensure(Path.Combine(binDir, "scripts"));
            string pluginsDest = Paths.Ensure(Path.Combine(binDir, "plugins"));
            string rootModsDest = Paths.Ensure(Path.Combine(buildDir, "mods"));
            bool sameModsRoot = string.Equals(Path.GetFullPath(rootModsDest).TrimEnd('\\'), Path.GetFullPath(modsDest).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            bool mergeRootModsIntoBinMods = sameModsRoot ||
                Builds.IsVictoryBogdyBuild(buildId, "") ||
                File.Exists(Path.Combine(binDir, "victory-amd.exe"));

            string managedIndexFile = Path.Combine(modsDest, "haru-managed.txt");
            string managedScriptsFile = Path.Combine(scriptsDest, "haru-managed-scripts.txt");
            string managedPluginsFile = Path.Combine(pluginsDest, "haru-managed-plugins.txt");
            string managedRootModsFile = Path.Combine(rootModsDest, "haru-managed-root-mods.txt");
            string managedBuildFiles = Path.Combine(rootModsDest, "haru-managed-buildfiles.txt");

            HashSet<string> previousManaged = ReadManagedIndex(managedIndexFile);
            HashSet<string> previousScripts = ReadManagedIndex(managedScriptsFile);
            HashSet<string> previousPlugins = ReadManagedIndex(managedPluginsFile);
            HashSet<string> previousRootMods = ReadManagedIndex(managedRootModsFile);
            HashSet<string> previousBuildFiles = ReadManagedIndex(managedBuildFiles);

            bool isClancyFamily = buildId == "clancy" || buildId == "kaique" || File.Exists(Path.Combine(binDir, "clancy.exe"));
            bool hasEssentialIcons = File.Exists(Path.Combine(binDir, "haru-essentials.json")) && File.Exists(Path.Combine(binDir, "dxgi.dll"));

            bool hasGtmHost = false;
            bool hasLuauScripts = false;
            bool hasViseMod = false;
            foreach (Dictionary<string, object> mod in allMods)
            {
                if (!Json.Bool(Json.Opt(mod, "enabled"), false)) continue;
                string modId = Json.Str(Json.Opt(mod, "id"), "");
                string targetBuild = Json.Str(Json.Opt(mod, "targetBuild"), "");
                if (!string.IsNullOrEmpty(targetBuild) && !string.Equals(targetBuild, buildId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(modId, "vx-vise", StringComparison.OrdinalIgnoreCase))
                    hasViseMod = true;
                string payload = Json.Str(Json.Opt(mod, "payload"), "");
                if (string.IsNullOrEmpty(payload) || !Directory.Exists(payload)) continue;
                string root = UnwrapPayloadRoot(payload);
                if (File.Exists(Path.Combine(root, "GTM_Host.dll")) ||
                    Directory.GetFiles(root, "GTM_Host.dll", SearchOption.AllDirectories).Length > 0)
                    hasGtmHost = true;
                if (HasActiveLuauFiles(root))
                    hasLuauScripts = true;
                if (!hasViseMod && File.Exists(Path.Combine(root, "vise-bundle.json")) && File.Exists(Path.Combine(root, "vise_core.dll")))
                    hasViseMod = true;
            }

            bool useVise = hasLuauScripts || hasViseMod;
            if (hasGtmHost || useVise)
            {
                try { Essentials.RetireLegacyScriptHook(binDir); }
                catch (Exception ex) { Log.Write("livesync.retire", binDir + " -> " + ex.Message); }
                foreach (string conflictFile in new[] { "ViceHook.dll", "ScriptHookVI.dll", "shvi_core.dll" })
                {
                    string conflictPath = Path.Combine(modsDest, conflictFile);
                    if (File.Exists(conflictPath)) { try { File.Delete(conflictPath); } catch { } }
                }
            }
            if (hasGtmHost)
            {
                string rootGtmAsi = Path.Combine(modsDest, "GTM_PC.asi");
                if (File.Exists(rootGtmAsi)) { try { File.Delete(rootGtmAsi); } catch { } }
            }
            bool allowViseMenu = Essentials.IsViseMenuAllowed(binDir);

            Dictionary<string, string> desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> desiredScripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> desiredPlugins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> desiredRootMods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> desiredBuildFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> additiveFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> translationRoots = new List<string>();

            foreach (Dictionary<string, object> mod in allMods)
            {
                if (!Json.Bool(Json.Opt(mod, "enabled"), false)) continue;
                string modId = Json.Str(Json.Opt(mod, "id"), "");
                string targetBuild = Json.Str(Json.Opt(mod, "targetBuild"), "");
                if (!string.IsNullOrEmpty(targetBuild) && !string.Equals(targetBuild, buildId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (isClancyFamily && string.Equals(modId, "ViceHook.dll", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!isClancyFamily && string.Equals(modId, "clancy-ViceHook.dll", StringComparison.OrdinalIgnoreCase))
                    continue;

                string payload = Json.Str(Json.Opt(mod, "payload"), "");
                if (string.IsNullOrEmpty(payload) || !Directory.Exists(payload)) continue;

                // GTM_Host and VISE both forbid ViceHook/ScriptHookVI proxies in bin/mods
                if ((hasGtmHost || useVise) &&
                    (string.Equals(modId, "ViceHook.dll", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(modId, "clancy-ViceHook.dll", StringComparison.OrdinalIgnoreCase)))
                    continue;

                CollectPayloadFilesForBuild(
                    modId,
                    payload,
                    buildDir,
                    rootModsDest,
                    pluginsDest,
                    modsDest,
                    desired,
                    desiredScripts,
                    desiredPlugins,
                    desiredRootMods,
                    desiredBuildFiles,
                    additiveFiles,
                    translationRoots,
                    hasEssentialIcons,
                    hasGtmHost || useVise,
                    allowViseMenu);
            }

            List<string> extendedShopsTextFiles = new List<string>();
            foreach (string tRoot in translationRoots)
            {
                string gtmLang = Path.Combine(tRoot, "packs", "gtm", "pt-BR.lang");
                if (hasGtmHost && File.Exists(gtmLang))
                {
                    desired["GTM/languages/pt-BR.lang"] = gtmLang;
                }

                string lvAsi = Path.Combine(tRoot, "packs", "leonida-voices", "LeonidaVoices.asi");
                if (File.Exists(lvAsi))
                {
                    if (desiredPlugins.ContainsKey("LeonidaVoices.asi")) desiredPlugins["LeonidaVoices.asi"] = lvAsi;
                    if (desired.ContainsKey("LeonidaVoices.asi")) desired["LeonidaVoices.asi"] = lvAsi;
                }

                string lvIni = Path.Combine(tRoot, "config", "LeonidaVoices.ini");
                if (File.Exists(lvIni))
                {
                    if (desiredPlugins.ContainsKey("LeonidaVoices.asi"))
                        additiveFiles[Path.Combine(pluginsDest, "LeonidaVoices.ini")] = lvIni;
                    else if (desired.ContainsKey("LeonidaVoices.asi"))
                        additiveFiles[Path.Combine(modsDest, "LeonidaVoices.ini")] = lvIni;
                }

                string tradDll = Path.Combine(tRoot, "runtime", "zzz_haru_tradutor.dll");
                if (File.Exists(tradDll))
                {
                    desiredRootMods["zzz_haru_tradutor.dll"] = tradDll;
                }

                string bbcTsv = Path.Combine(tRoot, "packs", "bbc-mods", "translations.tsv");
                if (File.Exists(bbcTsv))
                {
                    desiredRootMods["haru-tradutor/translations.tsv"] = bbcTsv;
                }

                string x3Tsv = Path.Combine(tRoot, "packs", "x3gps", "x3gps-ptbr.tsv");
                if (File.Exists(x3Tsv))
                {
                    desiredRootMods["haru-tradutor/x3gps-ptbr.tsv"] = x3Tsv;
                }

                string pmTsv = Path.Combine(tRoot, "packs", "pandamart", "pandamart-ptbr.tsv");
                if (File.Exists(pmTsv))
                {
                    desiredRootMods["haru-tradutor/pandamart-ptbr.tsv"] = pmTsv;
                }

                string vhTsv = Path.Combine(tRoot, "packs", "vicehook-notices", "vicehook-ptbr.tsv");
                if (File.Exists(vhTsv))
                {
                    desiredRootMods["haru-tradutor/vicehook-ptbr.tsv"] = vhTsv;
                }

                string tradIni = Path.Combine(tRoot, "packs", "bbc-mods", "haru-tradutor.ini");
                if (File.Exists(tradIni))
                {
                    string tradIniBase = mergeRootModsIntoBinMods ? modsDest : rootModsDest;
                    additiveFiles[Path.Combine(tradIniBase, "haru-tradutor", "haru-tradutor.ini")] = tradIni;
                }

                string extIni = Path.Combine(tRoot, "packs", "extendedshops", "ExtendedShops.texts.ini");
                if (desiredPlugins.ContainsKey("ExtendedShops.asi") && File.Exists(extIni))
                {
                    extendedShopsTextFiles.Add(extIni);
                }

                if (desiredPlugins.ContainsKey("LeonidaSub.asi"))
                {
                    string lsubToml = Path.Combine(tRoot, "packs", "leonidasub", "LeonidaSub.toml");
                    if (File.Exists(lsubToml))
                    {
                        additiveFiles[Path.Combine(pluginsDest, "LeonidaSub.toml")] = lsubToml;
                    }
                }

                if (desiredPlugins.ContainsKey("radio-subtitles.asi"))
                {
                    string rsubTsv = Path.Combine(tRoot, "packs", "radio-subtitles", "radio-subtitles.tsv");
                    if (File.Exists(rsubTsv) && desiredPlugins.ContainsKey("self-radio/radio-subtitles.tsv"))
                        desiredPlugins["self-radio/radio-subtitles.tsv"] = rsubTsv;
                    string polTsv = Path.Combine(tRoot, "packs", "radio-subtitles", "police-replies.tsv");
                    if (File.Exists(polTsv) && desiredPlugins.ContainsKey("self-radio/police-replies.tsv"))
                        desiredPlugins["self-radio/police-replies.tsv"] = polTsv;
                    string rsubCfg = Path.Combine(tRoot, "packs", "radio-subtitles", "config.ini");
                    if (File.Exists(rsubCfg))
                        additiveFiles[Path.Combine(pluginsDest, "self-radio", "config.ini")] = rsubCfg;
                }

                if (desired.ContainsKey("MenyooDX12.dll"))
                {
                    string mIni = Path.Combine(tRoot, "packs", "menyoo-dx12", "menyooConfig.ptbr.ini");
                    if (File.Exists(mIni))
                    {
                        string targetMenyooIni = Path.Combine(modsDest, "menyooStuff", "menyooConfig.ini");
                        if (!File.Exists(targetMenyooIni) && additiveFiles.ContainsKey(targetMenyooIni))
                        {
                            Paths.Ensure(Path.GetDirectoryName(targetMenyooIni));
                            File.Copy(additiveFiles[targetMenyooIni], targetMenyooIni, false);
                        }
                        ApplyIniSectionNonDestructive(targetMenyooIni, "ui", mIni);
                    }
                }
            }

            // Ensure UiKit.dll is also present inside bin\mods\ when deployed in bin\plugins\ (required by WardrobeStudio.asi)
            if (desiredPlugins.ContainsKey("UiKit.dll") && !desired.ContainsKey("UiKit.dll"))
            {
                desired["UiKit.dll"] = desiredPlugins["UiKit.dll"];
            }

            if (mergeRootModsIntoBinMods)
            {
                foreach (KeyValuePair<string, string> kv in desiredRootMods)
                {
                    desired[kv.Key] = kv.Value;
                }
                desiredRootMods.Clear();

                if (!sameModsRoot)
                {
                    string rootPrefix = rootModsDest.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                    List<string> toRemap = new List<string>();
                    foreach (string k in additiveFiles.Keys)
                    {
                        if (k.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                            toRemap.Add(k);
                    }
                    foreach (string oldKey in toRemap)
                    {
                        string srcPath = additiveFiles[oldKey];
                        additiveFiles.Remove(oldKey);
                        string newKey = Path.Combine(modsDest, oldKey.Substring(rootPrefix.Length));
                        if (!additiveFiles.ContainsKey(newKey)) additiveFiles[newKey] = srcPath;
                    }
                }
            }

            bool trainerActiveForBuild = Trainer.IsActiveForBuild(buildId);
            if (trainerActiveForBuild)
            {
                StripCompetingTrainers(desired);
                StripCompetingTrainers(desiredPlugins);
                StripCompetingTrainers(desiredScripts);
                StripCompetingTrainers(desiredRootMods);
                List<string> dropAdditive = new List<string>();
                foreach (string ak in additiveFiles.Keys)
                {
                    if (IsCompetingTrainerRel(ak)) dropAdditive.Add(ak);
                }
                foreach (string ak in dropAdditive) additiveFiles.Remove(ak);
            }

            SyncManagedTree(modsDest, managedIndexFile, previousManaged, desired);
            SyncManagedTree(scriptsDest, managedScriptsFile, previousScripts, desiredScripts);
            SyncManagedTree(pluginsDest, managedPluginsFile, previousPlugins, desiredPlugins);
            string deployedStreamDir = Path.Combine(modsDest, "stream");
            bool wantViseVfs = false;
            foreach (string dk in desired.Keys)
            {
                if (dk.StartsWith("stream/", StringComparison.OrdinalIgnoreCase))
                {
                    wantViseVfs = true;
                    break;
                }
            }
            if (!wantViseVfs && Directory.Exists(deployedStreamDir) &&
                Directory.GetFiles(deployedStreamDir, "*", SearchOption.AllDirectories).Length > 0)
            {
                wantViseVfs = true;
            }
            // KZIOX REAL needs the VISE texture plugin even when its textures are not under mods/stream.
            foreach (Dictionary<string, object> mod in allMods)
                if (Json.Str(Json.Opt(mod, "id"), "") == Kziox.ModId && Json.Bool(Json.Opt(mod, "enabled"), false)) wantViseVfs = true;
            if (useVise || wantViseVfs || File.Exists(Path.Combine(binDir, "vise_core.dll")))
            {
                try { Essentials.EnsureViseRuntime(binDir, wantViseVfs); }
                catch (Exception ex) { Log.Write("livesync.vise", binDir + " -> " + ex.Message); }
            }
            if (!sameModsRoot)
            {
                SyncManagedTree(rootModsDest, managedRootModsFile, previousRootMods, desiredRootMods);
            }
            SyncManagedTree(buildDir, managedBuildFiles, previousBuildFiles, desiredBuildFiles, false);

            foreach (KeyValuePair<string, string> kv in additiveFiles)
            {
                if (!File.Exists(kv.Key))
                {
                    Paths.Ensure(Path.GetDirectoryName(kv.Key));
                    File.Copy(kv.Value, kv.Key, false);
                }
            }

            if (desired.ContainsKey("MenyooDX12.dll"))
            {
                string targetMenyooIni = Path.Combine(modsDest, "menyooStuff", "menyooConfig.ini");
                if (File.Exists(targetMenyooIni))
                {
                    // Remap default F5/F6/F7 hotkeys (116=F5 On-Foot, 117=F6 Cursor Lock, 118=F7 Achievements)
                    // to F4 (115) and F12 (123) so Victory Bogdy's mouse/cursor never locks on F6.
                    foreach (string defOpen in new[] { "F5", "116", "118" })
                        ApplyIniSectionIfDefaultOrMissing(targetMenyooIni, "settings", "open_key", "115", defOpen);
                    foreach (string defWp in new[] { "F6", "117" })
                        ApplyIniSectionIfDefaultOrMissing(targetMenyooIni, "settings", "waypoint_key", "123", defWp);
                }
            }

            if (desiredScripts.ContainsKey("voice-nav.luau") && translationRoots.Count > 0)
            {
                string deployedVoiceNav = Path.Combine(scriptsDest, "voice-nav.luau");
                if (File.Exists(deployedVoiceNav))
                {
                    try
                    {
                        string vTxt = File.ReadAllText(deployedVoiceNav, Encoding.UTF8);
                        if (Regex.IsMatch(vTxt, @"language\s*=\s*""auto"""))
                        {
                            vTxt = Regex.Replace(vTxt, @"language\s*=\s*""auto""", "language = \"pt-BR\"");
                            File.WriteAllText(deployedVoiceNav, vTxt, new UTF8Encoding(false));
                        }
                    }
                    catch (Exception ex) { Log.Write("livesync.voicenav", deployedVoiceNav + " -> " + ex.Message); }
                }
            }

            foreach (string extTextsPath in extendedShopsTextFiles)
            {
                ApplyIniSectionNonDestructive(
                    Path.Combine(pluginsDest, "ExtendedShops", "ExtendedShops.ini"),
                    "Texts",
                    extTextsPath);
            }

            bool hasVise = hasLuauScripts || File.Exists(Path.Combine(binDir, "vise_core.dll"));
            if (hasVise)
            {
                bool hasPandaMart = false;
                foreach (string k in desired.Keys)
                {
                    string fn = Path.GetFileName(k);
                    if (fn.StartsWith("phonemod", StringComparison.OrdinalIgnoreCase) &&
                        fn.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPandaMart = true;
                        break;
                    }
                }
                if (hasPandaMart)
                {
                    EnsurePandaMartViseMode(Path.Combine(modsDest, "phonemod.ini"));
                }
            }

            if ((desiredPlugins.ContainsKey("RunAnywhere.asi") || desired.ContainsKey("RunAnywhere.asi")) &&
                desired.ContainsKey("MenyooDX12.dll"))
            {
                string runIni = desiredPlugins.ContainsKey("RunAnywhere.asi")
                    ? Path.Combine(pluginsDest, "RunAnywhere.ini")
                    : Path.Combine(modsDest, "RunAnywhere.ini");
                if (File.Exists(runIni))
                {
                    ApplyIniSectionIfDefaultOrMissing(runIni, "RunAnywhere", "key", "F8", "F6");
                }
            }

            if (!sameModsRoot)
            {
                string staleRootGtmDir = Path.Combine(buildDir, "mods", "GTM");
                if (Directory.Exists(staleRootGtmDir))
                {
                    try { Directory.Delete(staleRootGtmDir, true); } catch { }
                }
            }

            if (trainerActiveForBuild)
            {
                Trainer.PurgeCompetingTrainersFromBin(binDir);
                SanitizeCoexistingModsForTrainer(binDir, pluginsDest, scriptsDest);
            }
        }

        public static bool IsCompetingTrainerRel(string pathOrRel)
        {
            if (string.IsNullOrEmpty(pathOrRel)) return false;
            string r = pathOrRel.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
            string leaf = Path.GetFileName(r);
            if (leaf == "kerosene.asi" || leaf == "vise-menu.asi" || leaf == "menyoodx12.dll" ||
                leaf == "gtm_host.dll" || leaf == "gtm_pc.asi" || leaf == "bogdymenu.asi" ||
                leaf == "vicemenu.asi" || leaf == "kirito_trainer.luau" || leaf == "vise_trainer.luau")
                return true;
            if (r.StartsWith("kerosene/") || r.Contains("/kerosene/") ||
                r.StartsWith("menyoostuff/") || r.Contains("/menyoostuff/") ||
                r.StartsWith("gtm/") || r.Contains("/gtm/") ||
                r.StartsWith("bogdymenu/") || r.Contains("/bogdymenu/") ||
                r.StartsWith("kirito_trainer/") || r.Contains("/kirito_trainer/"))
                return true;
            return false;
        }

        private static void StripCompetingTrainers(Dictionary<string, string> map)
        {
            if (map == null || map.Count == 0) return;
            List<string> remove = new List<string>();
            foreach (string k in map.Keys)
            {
                if (IsCompetingTrainerRel(k)) remove.Add(k);
            }
            foreach (string k in remove) map.Remove(k);
        }

        private static void SanitizeCoexistingModsForTrainer(string binDir, string pluginsDest, string scriptsDest)
        {
            UTF8Encoding utf8NoBom = new UTF8Encoding(false);

            // 1. FortVIemote (scripts/vi_emotes.luau):
            //    - Disable 1,047-texture boot prewarm so VISE's 1,024-slot DX12 SRV heap is never starved.
            //    - Disable standalone emote wheel & B / DPAD_LEFT / Y hotkeys so Six Apples Trainer owns UI & keys.
            //    - Export vi_emotes.catalog / play / stop / sync over vise.exports so Six Apples Trainer plays all 1,047 emotes natively.
            try
            {
                string viEmotes = Path.Combine(scriptsDest, "vi_emotes.luau");
                if (File.Exists(viEmotes))
                {
                    string src = File.ReadAllText(viEmotes, Encoding.UTF8);
                    string updated = src;
                    updated = updated.Replace(
                        "if not ui.wheel_open and prewarm_idx <= #prewarm_list then",
                        "if false and not ui.wheel_open and prewarm_idx <= #prewarm_list then");
                    updated = updated.Replace(
                        "if not ui.wheel_open and settings.wheel_key ~= settings.sync_key and key_pressed(settings.sync_key) then",
                        "if false and not ui.wheel_open and settings.wheel_key ~= settings.sync_key and key_pressed(settings.sync_key) then");
                    updated = updated.Replace(
                        "local down = key_down(settings.wheel_key) or pad_down(settings.pad_button)",
                        "local down = false -- unified into Six Apples Trainer");
                    if (updated.IndexOf("-- [SIX_APPLES_EMOTES_BRIDGE]", StringComparison.Ordinal) < 0 &&
                        updated.IndexOf("all_emotes", StringComparison.Ordinal) >= 0 &&
                        updated.IndexOf("enqueue(", StringComparison.Ordinal) >= 0)
                    {
                        string bridge = "\n-- [SIX_APPLES_EMOTES_BRIDGE]\n" +
                            "if type(vise) == \"table\" and type(vise.exports) == \"table\" and type(vise.exports.provide) == \"function\" then\n" +
                            "    pcall(vise.exports.provide, \"vi_emotes.catalog\", function()\n" +
                            "        local out = {}\n" +
                            "        for i, e in ipairs(all_emotes) do\n" +
                            "            out[i] = { idx = i, id = tostring(e.id or i), name = tostring(e.name or e.id or i), cat = tostring(e.category or e.group or \"Fortnite & RDR2\"), walk = e.walk == true }\n" +
                            "        end\n" +
                            "        return out\n" +
                            "    end)\n" +
                            "    pcall(vise.exports.provide, \"vi_emotes.play\", function(idx)\n" +
                            "        local e = all_emotes[tonumber(idx) or 0]\n" +
                            "        if not e then return false end\n" +
                            "        walk_asked = false\n" +
                            "        enqueue({ kind = \"play\", emote = e })\n" +
                            "        return true\n" +
                            "    end)\n" +
                            "    pcall(vise.exports.provide, \"vi_emotes.stop\", function()\n" +
                            "        enqueue({ kind = \"stop\", everyone = true })\n" +
                            "        return true\n" +
                            "    end)\n" +
                            "    pcall(vise.exports.provide, \"vi_emotes.sync\", function()\n" +
                            "        enqueue({ kind = \"sync\" })\n" +
                            "        return true\n" +
                            "    end)\n" +
                            "end\n";
                        updated = updated + bridge;
                    }
                    if (updated != src)
                    {
                        File.WriteAllText(viEmotes, updated, utf8NoBom);
                    }
                }
            }
            catch (Exception ex) { Log.Write("livesync.trainer-emotes", ex.Message); }

            // 2. VI Katana (scripts/vi_katana.luau):
            //    - Move KIT_KEY from F7 (GTA VI Map) to F8.
            //    - Yield all katana hotkeys/attacks while Six Apples Trainer menu is open.
            try
            {
                string viKatana = Path.Combine(scriptsDest, "vi_katana.luau");
                if (File.Exists(viKatana))
                {
                    string src = File.ReadAllText(viKatana, Encoding.UTF8);
                    string updated = src;
                    updated = Regex.Replace(updated, @"local\s+KIT_KEY\s*=\s*""F7""", "local KIT_KEY = \"F8\"");
                    updated = updated.Replace("F7 estilo", "F8 estilo");
                    if (updated.IndexOf("six_apples.is_open", StringComparison.Ordinal) < 0)
                    {
                        string guardExpr = "(type(vise.exports) == \"table\" and vise.exports.has(\"six_apples.is_open\") and vise.exports.call(\"six_apples.is_open\") == true)";
                        updated = updated.Replace(
                            "local function raw_attack_down(): boolean\n    if is_game_paused() then",
                            "local function raw_attack_down(): boolean\n    if is_game_paused() or " + guardExpr + " then");
                        updated = updated.Replace(
                            "local function raw_attack_down(): boolean\r\n    if is_game_paused() then",
                            "local function raw_attack_down(): boolean\r\n    if is_game_paused() or " + guardExpr + " then");
                        updated = updated.Replace(
                            "local function power_is_down(): boolean\n    if vise.input then",
                            "local function power_is_down(): boolean\n    if " + guardExpr + " then return false end\n    if vise.input then");
                        updated = updated.Replace(
                            "local function power_is_down(): boolean\r\n    if vise.input then",
                            "local function power_is_down(): boolean\r\n    if " + guardExpr + " then return false end\r\n    if vise.input then");
                        updated = updated.Replace(
                            "local ok_f4, f4 = pcall(vise.input.just_pressed, SPAWN_KEY)",
                            "local sa_open = " + guardExpr + "\n    local ok_f4, f4 = if sa_open then false, false else pcall(vise.input.just_pressed, SPAWN_KEY)");
                        updated = updated.Replace(
                            "local ok_kit, kit_pressed = pcall(vise.input.just_pressed, KIT_KEY)",
                            "local ok_kit, kit_pressed = if sa_open then false, false else pcall(vise.input.just_pressed, KIT_KEY)");
                    }
                    if (updated != src)
                    {
                        File.WriteAllText(viKatana, updated, utf8NoBom);
                    }
                }
            }
            catch (Exception ex) { Log.Write("livesync.trainer-katana", ex.Message); }

            // 3. LeonidaSub (plugins/LeonidaSub.toml): require Alt modifier so PageUp / PageDown / Numpad 0 never collide with Six Apples navigation.
            try
            {
                string lsub = Path.Combine(pluginsDest, "LeonidaSub.toml");
                if (File.Exists(lsub))
                {
                    string src = File.ReadAllText(lsub, Encoding.UTF8);
                    string updated = Regex.Replace(src, @"(?m)^require_alt\s*=\s*false\b", "require_alt = true");
                    if (updated != src) File.WriteAllText(lsub, updated, utf8NoBom);
                }
            }
            catch (Exception ex) { Log.Write("livesync.trainer-lsub", ex.Message); }

            // 4. LeonidaVoices (plugins/LeonidaVoices.ini): remap Numpad 2 (98) & Numpad 3 (99) to Numpad + (107) & Numpad - (109).
            try
            {
                string lvIni = Path.Combine(pluginsDest, "LeonidaVoices.ini");
                if (File.Exists(lvIni))
                {
                    string src = File.ReadAllText(lvIni, Encoding.UTF8);
                    string updated = Regex.Replace(src, @"(?m)^menu_key\s*=\s*99\b", "menu_key=109");
                    updated = Regex.Replace(updated, @"(?m)^talk_key\s*=\s*98\b", "talk_key=107");
                    string gameDir = Builds.GameFolder();
                    if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                    {
                        updated = Regex.Replace(updated, @"(?m)^game_dir\s*=\s*D:\\GTAVI\\GTA6\.Xbox\.v1\.0\.2\.1-\s*$", "game_dir=" + gameDir);
                    }
                    if (updated != src) File.WriteAllText(lvIni, updated, utf8NoBom);
                }
            }
            catch (Exception ex) { Log.Write("livesync.trainer-lv", ex.Message); }

            // 5. ExtendedShops (plugins/ExtendedShops/ExtendedShops.ini): silence debug_areas=all tick hitches.
            try
            {
                string esIni = Path.Combine(pluginsDest, "ExtendedShops", "ExtendedShops.ini");
                if (File.Exists(esIni))
                {
                    string src = File.ReadAllText(esIni, Encoding.UTF8);
                    string updated = Regex.Replace(src, @"(?m)^debug_areas\s*=\s*all\b", "debug_areas=");
                    updated = Regex.Replace(updated, @"(?m)^level\s*=\s*info\b", "level=warn");
                    if (updated != src) File.WriteAllText(esIni, updated, utf8NoBom);
                }
            }
            catch (Exception ex) { Log.Write("livesync.trainer-extshops", ex.Message); }
        }

        private static void ApplyIniSectionNonDestructive(string targetIniPath, string sectionName, string sourceIniPath)
        {
            try
            {
                if (!File.Exists(sourceIniPath)) return;
                Paths.Ensure(Path.GetDirectoryName(targetIniPath));

                Dictionary<string, string> sectionPairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool inSourceSec = false;
                foreach (string raw in File.ReadAllLines(sourceIniPath, Encoding.UTF8))
                {
                    string t = raw.Trim();
                    if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        inSourceSec = string.Equals(t.Substring(1, t.Length - 2).Trim(), sectionName, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!inSourceSec) continue;
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = t.Substring(0, eq).Trim();
                    string v = t.Substring(eq + 1).Trim();
                    if (k.Length > 0) sectionPairs[k] = v;
                }
                if (sectionPairs.Count == 0) return;

                List<string> lines = File.Exists(targetIniPath)
                    ? new List<string>(File.ReadAllLines(targetIniPath, Encoding.UTF8))
                    : new List<string>
                    {
                        "; ExtendedShops - configuracoes em plugins\\ExtendedShops\\ExtendedShops.ini",
                        "[ExtendedShops]",
                        "enabled=1",
                        "groups=Hair,FacialHair,Brows,Makeup,Nails,Tattoos,Grills,Piercings"
                    };

                int secStart = -1;
                int secEnd = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        if (string.Equals(t.Substring(1, t.Length - 2).Trim(), sectionName, StringComparison.OrdinalIgnoreCase))
                        {
                            secStart = i;
                        }
                        else if (secStart >= 0)
                        {
                            secEnd = i;
                            break;
                        }
                    }
                }

                if (secStart < 0)
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                    lines.Add("[" + sectionName + "]");
                    foreach (KeyValuePair<string, string> kv in sectionPairs)
                    {
                        lines.Add(kv.Key + "=" + kv.Value);
                    }
                }
                else
                {
                    HashSet<string> updated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = secStart + 1; i < secEnd; i++)
                    {
                        string t = lines[i].Trim();
                        if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = t.Substring(0, eq).Trim();
                        string v;
                        if (sectionPairs.TryGetValue(k, out v))
                        {
                            lines[i] = k + "=" + v;
                            updated.Add(k);
                        }
                    }
                    int insertAt = secEnd;
                    foreach (KeyValuePair<string, string> kv in sectionPairs)
                    {
                        if (updated.Contains(kv.Key)) continue;
                        lines.Insert(insertAt, kv.Key + "=" + kv.Value);
                        insertAt++;
                    }
                }

                File.WriteAllLines(targetIniPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Write("livesync.ini", targetIniPath + " -> " + ex.Message);
            }
        }

        private static void ApplyIniSectionIfDefaultOrMissing(string targetIniPath, string sectionName, string keyName, string desiredValue, string defaultPlaceholder)
        {
            try
            {
                if (!File.Exists(targetIniPath)) return;
                List<string> lines = new List<string>(File.ReadAllLines(targetIniPath, Encoding.UTF8));
                int secStart = -1;
                int secEnd = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        if (string.Equals(t.Substring(1, t.Length - 2).Trim(), sectionName, StringComparison.OrdinalIgnoreCase))
                            secStart = i;
                        else if (secStart >= 0) { secEnd = i; break; }
                    }
                }
                if (secStart < 0)
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                    lines.Add("[" + sectionName + "]");
                    lines.Add(keyName + " = " + desiredValue);
                    File.WriteAllLines(targetIniPath, lines.ToArray(), new UTF8Encoding(false));
                    return;
                }
                for (int i = secStart + 1; i < secEnd; i++)
                {
                    string t = lines[i].Trim();
                    if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = t.Substring(0, eq).Trim();
                    if (!string.Equals(k, keyName, StringComparison.OrdinalIgnoreCase)) continue;
                    string v = t.Substring(eq + 1).Split(';', '#')[0].Trim();
                    if (string.Equals(v, defaultPlaceholder, StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = k + " = " + desiredValue;
                        File.WriteAllLines(targetIniPath, lines.ToArray(), new UTF8Encoding(false));
                    }
                    return;
                }
                lines.Insert(secEnd, keyName + " = " + desiredValue);
                File.WriteAllLines(targetIniPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static void EnsurePandaMartViseMode(string phonemodIniPath)
        {
            try
            {
                Paths.Ensure(Path.GetDirectoryName(phonemodIniPath));
                if (!File.Exists(phonemodIniPath))
                {
                    File.WriteAllText(phonemodIniPath, "PHONEMOD_VISE=1\n", new UTF8Encoding(false));
                    return;
                }
                List<string> lines = new List<string>(File.ReadAllLines(phonemodIniPath, Encoding.UTF8));
                foreach (string raw in lines)
                {
                    string t = raw.Trim();
                    if (t.StartsWith("#") || t.StartsWith(";")) continue;
                    if (t.StartsWith("PHONEMOD_VISE=", StringComparison.OrdinalIgnoreCase)) return;
                }
                lines.Add("PHONEMOD_VISE=1");
                File.WriteAllLines(phonemodIniPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static HashSet<string> ReadManagedIndex(string indexFile)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(indexFile))
            {
                foreach (string line in File.ReadAllLines(indexFile))
                {
                    string clean = line.Trim();
                    if (clean.Length > 0 && !clean.Contains("..")) set.Add(clean);
                }
            }
            return set;
        }

        private static void SyncManagedTree(string destRoot, string indexFile, HashSet<string> previousManaged, Dictionary<string, string> desired, bool cleanEmptyDirs = true)
        {
            foreach (KeyValuePair<string, string> kv in desired)
            {
                string destPath = Path.Combine(destRoot, kv.Key.Replace('/', '\\'));
                Paths.Ensure(Path.GetDirectoryName(destPath));
                FileInfo srcInfo = new FileInfo(kv.Value);
                bool needCopy = !File.Exists(destPath);
                if (!needCopy)
                {
                    FileInfo dstInfo = new FileInfo(destPath);
                    if (dstInfo.Length != srcInfo.Length)
                    {
                        needCopy = true;
                    }
                    else if (Math.Abs((dstInfo.LastWriteTimeUtc - srcInfo.LastWriteTimeUtc).TotalSeconds) > 2.0)
                    {
                        needCopy = SharedReadHash(destPath) != SharedReadHash(kv.Value);
                        if (!needCopy)
                        {
                            try { File.SetLastWriteTimeUtc(destPath, srcInfo.LastWriteTimeUtc); } catch { }
                        }
                    }
                }
                if (needCopy)
                {
                    File.Copy(kv.Value, destPath, true);
                    try { File.SetLastWriteTimeUtc(destPath, srcInfo.LastWriteTimeUtc); } catch { }
                }
            }

            foreach (string oldRel in previousManaged)
            {
                if (desired.ContainsKey(oldRel)) continue;
                string oldPath = Path.Combine(destRoot, oldRel.Replace('/', '\\'));
                if (File.Exists(oldPath))
                {
                    File.Delete(oldPath);
                }
            }

            if (cleanEmptyDirs) CleanEmptySubdirs(destRoot);

            List<string> finalManaged = new List<string>(desired.Keys);
            finalManaged.Sort(StringComparer.OrdinalIgnoreCase);
            File.WriteAllLines(indexFile, finalManaged.ToArray(), new UTF8Encoding(false));
        }

        internal static string UnwrapPayloadRoot(string payloadDir)
        {
            string current = payloadDir;
            for (int depth = 0; depth < 3; depth++)
            {
                if (!Directory.Exists(current)) break;
                if (File.Exists(Path.Combine(current, "GTM_Host.dll")) ||
                    Directory.Exists(Path.Combine(current, "menyooStuff")) ||
                    Directory.Exists(Path.Combine(current, "bin")) ||
                    Directory.Exists(Path.Combine(current, "plugins")) ||
                    Directory.Exists(Path.Combine(current, "mods")) ||
                    Directory.Exists(Path.Combine(current, "packs")) ||
                    Directory.Exists(Path.Combine(current, "scripts")))
                    break;

                string[] dirs = Directory.GetDirectories(current);
                if (dirs.Length == 0) break;

                // GitHub zipballs & release archives wrap content in <mod>-<ver>/ or payload/ next to top-level helper docs
                string candidate = "";
                if (dirs.Length == 1 && Directory.GetFiles(current).Length == 0)
                {
                    candidate = dirs[0];
                }
                else
                {
                    foreach (string d in dirs)
                    {
                        string name = Path.GetFileName(d);
                        if (string.Equals(name, "payload", StringComparison.OrdinalIgnoreCase) &&
                            (File.Exists(Path.Combine(d, "GTM_Host.dll")) || Directory.Exists(Path.Combine(d, "GTM"))))
                        {
                            candidate = d;
                            break;
                        }
                        if (Directory.Exists(Path.Combine(d, "menyooStuff")) ||
                            (Directory.Exists(Path.Combine(d, "scripts")) && Directory.GetFiles(Path.Combine(d, "scripts"), "*.luau", SearchOption.AllDirectories).Length > 0) ||
                            Directory.Exists(Path.Combine(d, "bin", "plugins")) ||
                            Directory.Exists(Path.Combine(d, "bin", "scripts")) ||
                            Directory.Exists(Path.Combine(d, "bin", "mods")) ||
                            File.Exists(Path.Combine(d, "mods", "LeonidaVoices.asi")) ||
                            File.Exists(Path.Combine(d, "GTM_Host.dll")))
                        {
                            candidate = d;
                            break;
                        }
                        if ((name.EndsWith("-main", StringComparison.OrdinalIgnoreCase) ||
                             name.EndsWith("-master", StringComparison.OrdinalIgnoreCase)) &&
                            (Directory.Exists(Path.Combine(d, "scripts")) || Directory.Exists(Path.Combine(d, "helper"))))
                        {
                            candidate = d;
                            break;
                        }
                    }
                }
                if (candidate.Length == 0) break;
                current = candidate;
            }
            return current;
        }

        private static bool HasActiveLuauFiles(string root)
        {
            string scriptsSub = Path.Combine(root, "scripts");
            if (Directory.Exists(scriptsSub) && Directory.GetFiles(scriptsSub, "*.luau", SearchOption.AllDirectories).Length > 0)
                return true;
            string binScriptsSub = Path.Combine(root, "bin", "scripts");
            if (Directory.Exists(binScriptsSub) && Directory.GetFiles(binScriptsSub, "*.luau", SearchOption.AllDirectories).Length > 0)
                return true;
            foreach (string f in Directory.GetFiles(root, "*.luau", SearchOption.TopDirectoryOnly))
                if (f.Length > 0) return true;
            return false;
        }

        internal static bool IsViseCoreManagedRel(string lowerRel)
        {
            if (string.IsNullOrEmpty(lowerRel)) return false;
            string r = lowerRel.Replace('\\', '/').TrimStart('/');
            return r == "xinput1_4.dll" ||
                   r == "vise_core.dll" ||
                   r == "vicehook.dll" ||
                   r == "vise-bundle.json" ||
                   r == "vise.ini" ||
                   r.StartsWith("profiles/") ||
                   r.StartsWith("scripts/lib/") ||
                   r == "plugins/vise-luau.asi" ||
                   r == "plugins/vise-textures.asi" ||
                   r == "plugins/vise-vfs.asi" ||
                   r == "plugins/vise-mnk.asi" ||
                   r == "plugins/vise-menu.asi" ||
                   r.StartsWith("plugins/locales/");
        }

        private static bool IsDisallowedViseMenu(string name, bool allowViseMenu)
        {
            return !allowViseMenu && string.Equals(name, "vise-menu.asi", StringComparison.OrdinalIgnoreCase);
        }

        internal static void CollectPayloadFilesForBuild(
            string modId,
            string payloadDir,
            string buildDir,
            string rootModsDest,
            string pluginsDest,
            string modsDest,
            Dictionary<string, string> desired,
            Dictionary<string, string> desiredScripts,
            Dictionary<string, string> desiredPlugins,
            Dictionary<string, string> desiredRootMods,
            Dictionary<string, string> desiredBuildFiles,
            Dictionary<string, string> additiveFiles,
            List<string> translationRoots,
            bool skipButtonIconsDll,
            bool suppressLegacyHooks,
            bool allowViseMenu)
        {
            string root = UnwrapPayloadRoot(payloadDir);
            string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);

            if (Directory.Exists(Path.Combine(root, "packs")) ||
                File.Exists(Path.Combine(root, "runtime", "zzz_haru_tradutor.dll")))
            {
                translationRoots.Add(root);
                return;
            }

            bool isViseRunnerBundle = string.Equals(modId, "vx-vise", StringComparison.OrdinalIgnoreCase) ||
                                      Essentials.IsValidViseRunnerRoot(root) ||
                                      (File.Exists(Path.Combine(root, "vise-bundle.json")) && File.Exists(Path.Combine(root, "vise_core.dll")));

            bool isBbcPackage = File.Exists(Path.Combine(root, "bin", "bbc_mods.dll"));
            bool isMenyooPackage = !isBbcPackage && Directory.Exists(Path.Combine(root, "menyooStuff")) &&
                                   (File.Exists(Path.Combine(root, "dxgi.dll")) || Directory.Exists(Path.Combine(root, "bins")));
            bool isBinLayoutPackage = !isBbcPackage && !isMenyooPackage &&
                                      (Directory.Exists(Path.Combine(root, "bin", "plugins")) ||
                                       Directory.Exists(Path.Combine(root, "bin", "scripts")) ||
                                       Directory.Exists(Path.Combine(root, "bin", "mods")));
            bool hasTopPluginsDir = Directory.Exists(Path.Combine(root, "plugins"));
            bool hasTopScriptsDir = Directory.Exists(Path.Combine(root, "scripts"));
            bool hasTopModsDir = Directory.Exists(Path.Combine(root, "mods"));
            bool isViseRootLayout = !isBbcPackage && !isMenyooPackage && !isBinLayoutPackage &&
                                    !File.Exists(Path.Combine(root, "GTM_Host.dll")) &&
                                    (hasTopPluginsDir || (hasTopModsDir && hasTopScriptsDir));
            bool isModsFolderPackage = !isBbcPackage && !isMenyooPackage && !isBinLayoutPackage && !isViseRootLayout &&
                                       Directory.Exists(Path.Combine(root, "mods")) &&
                                       !File.Exists(Path.Combine(root, "GTM_Host.dll"));

            if (isMenyooPackage)
            {
                string dllSrc = Path.Combine(root, "bins", "both", "MenyooDX12.dll");
                if (!File.Exists(dllSrc)) dllSrc = Path.Combine(root, "dxgi.dll");
                if (File.Exists(dllSrc)) desired["MenyooDX12.dll"] = dllSrc;

                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string name = Path.GetFileName(f);
                    if (lowerRel.StartsWith("menyoostuff/"))
                    {
                        if (string.Equals(name, "menyooConfig.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(name, "menyooConfig.example.ini", StringComparison.OrdinalIgnoreCase))
                        {
                            additiveFiles[Path.Combine(modsDest, "menyooStuff", "menyooConfig.ini")] = f;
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
                        string dstCfg = Path.Combine(modsDest, "menyooStuff", "menyooConfig.ini");
                        if (!additiveFiles.ContainsKey(dstCfg)) additiveFiles[dstCfg] = f;
                    }
                }
                return;
            }

            if (isBbcPackage)
            {
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string name = Path.GetFileName(f);
                    if (lowerRel == "bin/xinput1_4.dll") continue; // Preserve VISE's xinput1_4.dll
                    if (lowerRel == "bin/bbc_mods.dll")
                    {
                        desired["bbc_mods.dll"] = f;
                    }
                    else if (lowerRel.StartsWith("bin/mods/") && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredRootMods[rel.Substring("bin/mods/".Length)] = f;
                    }
                    else if (lowerRel.StartsWith("mods/body_studio/presets/"))
                    {
                        string subRel = rel.Substring("mods/".Length).Replace('/', '\\');
                        additiveFiles[Path.Combine(rootModsDest, subRel)] = f;
                    }
                    else if (lowerRel.StartsWith("mods/"))
                    {
                        desiredRootMods[rel.Substring("mods/".Length)] = f;
                    }
                    else if (lowerRel.StartsWith("custom-radios/"))
                    {
                        if (string.Equals(name, "stations.ini", StringComparison.OrdinalIgnoreCase))
                            additiveFiles[Path.Combine(buildDir, rel.Replace('/', '\\'))] = f;
                        else
                            desiredBuildFiles[rel] = f;
                    }
                    else if (string.Equals(name, "VI-Body-Preset-Installer.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        desiredBuildFiles[name] = f;
                    }
                }
                return;
            }

            if (isBinLayoutPackage)
            {
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string name = Path.GetFileName(f);
                    if (lowerRel.StartsWith("bin/plugins/"))
                    {
                        if (isViseRunnerBundle && IsViseCoreManagedRel(rel.Substring("bin/".Length).ToLowerInvariant())) continue;
                        if (IsDisallowedViseMenu(name, allowViseMenu)) continue;
                        string subRel = rel.Substring("bin/plugins/".Length);
                        if (name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ||
                            name.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))
                            additiveFiles[Path.Combine(pluginsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desiredPlugins[subRel] = f;
                    }
                    else if (lowerRel.StartsWith("bin/scripts/"))
                    {
                        if (isViseRunnerBundle && IsViseCoreManagedRel(rel.Substring("bin/".Length).ToLowerInvariant())) continue;
                        desiredScripts[rel.Substring("bin/scripts/".Length)] = f;
                    }
                    else if (lowerRel.StartsWith("bin/mods/"))
                    {
                        string subRel = rel.Substring("bin/mods/".Length);
                        if (name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "settings.txt", StringComparison.OrdinalIgnoreCase))
                            additiveFiles[Path.Combine(modsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desired[subRel] = f;
                    }
                }
                return;
            }

            if (isViseRootLayout)
            {
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string name = Path.GetFileName(f);
                    string ext = Path.GetExtension(name).ToLowerInvariant();
                    if (string.Equals(name, "mod.json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || name.Contains(".bak-")) continue;
                    if (suppressLegacyHooks &&
                        (string.Equals(name, "ViceHook.dll", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(name, "ScriptHookVI.dll", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(name, "shvi_core.dll", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (isViseRunnerBundle && IsViseCoreManagedRel(lowerRel)) continue;
                    if (lowerRel.StartsWith("plugins/"))
                    {
                        if (IsDisallowedViseMenu(name, allowViseMenu)) continue;
                        string subRel = rel.Substring("plugins/".Length);
                        if (string.Equals(ext, ".ini", StringComparison.Ordinal) ||
                            string.Equals(ext, ".toml", StringComparison.Ordinal))
                            additiveFiles[Path.Combine(pluginsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desiredPlugins[subRel] = f;
                    }
                    else if (lowerRel.StartsWith("scripts/"))
                    {
                        string scriptRel = rel.Substring("scripts/".Length);
                        string lowerScriptRel = scriptRel.ToLowerInvariant();
                        if (lowerScriptRel.StartsWith("examples/") || lowerScriptRel.StartsWith("tests/"))
                            continue;
                        if (lowerScriptRel.Contains("/tests/") || lowerScriptRel.Contains("/examples/"))
                            continue;
                        bool isScriptCode = ext == ".luau" || ext == ".lua";
                        bool isNestedAsset = scriptRel.Contains("/") &&
                                             !name.EndsWith("-README.txt", StringComparison.OrdinalIgnoreCase) &&
                                             !string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase);
                        if (isScriptCode || isNestedAsset)
                            desiredScripts[scriptRel] = f;
                    }
                    else if (lowerRel.StartsWith("mods/"))
                    {
                        string subRel = rel.Substring("mods/".Length);
                        string lowerSub = subRel.ToLowerInvariant();
                        if (lowerSub.Contains("/service/") || lowerSub.StartsWith("service/")) continue;
                        if (string.Equals(name, "SOURCE.txt", StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(ext, ".ini", StringComparison.Ordinal))
                            additiveFiles[Path.Combine(modsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desired[subRel] = f;
                    }
                }
                return;
            }

            if (isModsFolderPackage)
            {
                bool hasTopAsi = Directory.GetFiles(Path.Combine(root, "mods"), "*.asi", SearchOption.TopDirectoryOnly).Length > 0;
                bool routeToPlugins = suppressLegacyHooks &&
                                      (File.Exists(Path.Combine(root, "mods", "LeonidaVoices.asi")) ||
                                       File.Exists(Path.Combine(root, "mods", "VicePhone.asi")) ||
                                       hasTopAsi);
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerRel = rel.ToLowerInvariant();
                    string name = Path.GetFileName(f);
                    if (!lowerRel.StartsWith("mods/")) continue;
                    string subRel = rel.Substring("mods/".Length);
                    string lowerSub = subRel.ToLowerInvariant();
                    if (lowerSub.Contains("/service/") || lowerSub.StartsWith("service/")) continue;
                    if (string.Equals(name, "SOURCE.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (suppressLegacyHooks &&
                        (string.Equals(name, "ViceHook.dll", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(name, "ScriptHookVI.dll", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(name, "shvi_core.dll", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (routeToPlugins)
                    {
                        if (IsDisallowedViseMenu(name, allowViseMenu)) continue;
                        if (name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ||
                            name.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))
                            additiveFiles[Path.Combine(pluginsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desiredPlugins[subRel] = f;
                    }
                    else
                    {
                        if (name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                            additiveFiles[Path.Combine(modsDest, subRel.Replace('/', '\\'))] = f;
                        else
                            desired[subRel] = f;
                    }
                }
                return;
            }

            bool hasPlugin = false;
            bool isGtmPackage = File.Exists(Path.Combine(root, "GTM_Host.dll")) &&
                                File.Exists(Path.Combine(root, "GTM", "plugins", "GTM_PC.asi"));
            bool isLuauPackage = HasActiveLuauFiles(root);
            bool isTopLevelAsiOnly = !isGtmPackage && !isLuauPackage &&
                                     Directory.GetFiles(root, "*.asi", SearchOption.TopDirectoryOnly).Length > 0 &&
                                     Directory.GetFiles(root, "*.dll", SearchOption.TopDirectoryOnly).Length == 0;

            HashSet<string> pluginDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> pluginStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".asi" || ext == ".dll") { hasPlugin = true; }
                if (ext == ".asi")
                {
                    string relCheck = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                    string lowerCheck = relCheck.ToLowerInvariant();
                    bool routedToPlugins = suppressLegacyHooks && isTopLevelAsiOnly && !lowerCheck.Contains("/");
                    if (routedToPlugins)
                    {
                        int slashIdx = relCheck.LastIndexOf('/');
                        string dirRel = slashIdx >= 0 ? relCheck.Substring(0, slashIdx) : "";
                        pluginDirs.Add(dirRel);
                        pluginStems.Add(Path.GetFileNameWithoutExtension(f));
                    }
                }
            }

            foreach (string f in files)
            {
                string name = Path.GetFileName(f);
                string rel = f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                string lowerRel = rel.ToLowerInvariant();
                if (string.Equals(name, "mod.json", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || name.Contains(".bak-")) continue;
                if (skipButtonIconsDll && string.Equals(name, "button-icons-dxgi.dll", StringComparison.OrdinalIgnoreCase)) continue;
                if (isViseRunnerBundle && IsViseCoreManagedRel(lowerRel)) continue;
                if (IsDisallowedViseMenu(name, allowViseMenu)) continue;
                if (suppressLegacyHooks &&
                    (string.Equals(name, "ViceHook.dll", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(name, "ScriptHookVI.dll", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(name, "shvi_core.dll", StringComparison.OrdinalIgnoreCase)))
                    continue;

                // 1. Luau script mods (e.g. ai-npcs -> scripts/ai_npcs.luau -> bin/scripts/ai_npcs.luau)
                string ext = Path.GetExtension(name).ToLowerInvariant();
                if (isLuauPackage)
                {
                    if (lowerRel.StartsWith("tests/") || lowerRel.StartsWith("helper/") ||
                        lowerRel.StartsWith("examples/") || lowerRel.StartsWith("sdk/"))
                        continue;
                    if (lowerRel.StartsWith("scripts/"))
                    {
                        string scriptRel = rel.Substring("scripts/".Length);
                        if (!scriptRel.StartsWith("examples/", StringComparison.OrdinalIgnoreCase) &&
                            !scriptRel.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
                        {
                            bool isScriptCode = ext == ".luau" || ext == ".lua";
                            bool isNestedAsset = scriptRel.Contains("/") &&
                                                 !name.EndsWith("-README.txt", StringComparison.OrdinalIgnoreCase) &&
                                                 !string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase);
                            if (isScriptCode || isNestedAsset)
                                desiredScripts[scriptRel] = f;
                        }
                        continue;
                    }
                    if (!lowerRel.Contains("/") && (ext == ".luau" || ext == ".lua"))
                    {
                        desiredScripts[name] = f;
                        continue;
                    }
                    if (!hasPlugin) continue;
                }

                // 2. Structured GTM package (keep GTM_Host.dll at root & GTM/plugins/GTM_PC.asi nested!)
                if (isGtmPackage)
                {
                    if (string.Equals(name, "GTM_Host.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        desired[name] = f;
                    }
                    else if (lowerRel.StartsWith("gtm/"))
                    {
                        desired[rel] = f;
                    }
                    continue;
                }

                // 3. Standard native plugins and structured subfolders
                if (ext == ".asi" || ext == ".dll")
                {
                    if (lowerRel.Contains("/plugins/"))
                    {
                        desired[rel] = f;
                    }
                    else if (ext == ".asi" && suppressLegacyHooks && isTopLevelAsiOnly && !lowerRel.Contains("/"))
                    {
                        desiredPlugins[name] = f;
                    }
                    else if (!desired.ContainsKey(name))
                    {
                        desired[name] = f;
                    }
                }
                else if ((ext == ".ini" || ext == ".toml") && pluginDirs.Count > 0)
                {
                    int slashIdx = rel.LastIndexOf('/');
                    string dirRel = slashIdx >= 0 ? rel.Substring(0, slashIdx) : "";
                    bool matchSidecar = pluginDirs.Contains(dirRel);
                    if (!matchSidecar)
                    {
                        foreach (string stem in pluginStems)
                        {
                            if (name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
                            {
                                matchSidecar = true;
                                break;
                            }
                        }
                    }
                    if (matchSidecar)
                        additiveFiles[Path.Combine(pluginsDest, rel.Replace('/', '\\'))] = f;
                    else
                        desired[rel] = f;
                }
                else if (isTopLevelAsiOnly && lowerRel.Contains("/") &&
                         !lowerRel.StartsWith("src/") && !lowerRel.StartsWith("tests/") &&
                         !lowerRel.StartsWith("docs/") && !lowerRel.StartsWith("examples/") &&
                         !lowerRel.StartsWith("licenses/") && !lowerRel.StartsWith("third_party/") &&
                         !lowerRel.StartsWith(".git/") && !lowerRel.StartsWith(".github/"))
                {
                    if (ext == ".wav" || ext == ".ogg" || ext == ".mp3" || ext == ".bin" ||
                        ext == ".dat" || ext == ".dgtex" || ext == ".vian" || ext == ".zdr" ||
                        ext == ".ztyp" || ext == ".png" || ext == ".jpg" || ext == ".ttf" ||
                        ext == ".otf" || ext == ".ini" || ext == ".json" || ext == ".toml" ||
                        ext == ".xml" || ext == ".cfg")
                    {
                        if (suppressLegacyHooks)
                            desiredPlugins[rel] = f;
                        else
                            desired[rel] = f;
                    }
                }
                else if (!hasPlugin)
                {
                    string targetRel = modId + "/" + rel;
                    desired[targetRel] = f;
                }
                else
                {
                    if (ext == ".ini" || ext == ".toml" || ext == ".json" || ext == ".xml" || ext == ".cfg" || ext == ".gfx")
                    {
                        desired[rel] = f;
                    }
                }
            }
        }

        private static void CleanEmptySubdirs(string root)
        {
            try
            {
                foreach (string sub in Directory.GetDirectories(root))
                {
                    CleanEmptySubdirs(sub);
                    if (Directory.GetFiles(sub).Length == 0 && Directory.GetDirectories(sub).Length == 0)
                    {
                        try { Directory.Delete(sub); } catch { }
                    }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ New Port Provisioning

        public static Dictionary<string, object> ProvisionBuild(string buildId, string reason)
        {
            lock (Updates.FilesLock)
            {
                return ProvisionBuildInternal(buildId, reason);
            }
        }

        private static Dictionary<string, object> ProvisionBuildInternal(string buildId, string reason)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            if (string.IsNullOrEmpty(buildId))
            {
                res["error"] = "Build inválida.";
                return res;
            }

            try
            {
                string buildDir = Workspace.BuildFolder(buildId);
                if (!Directory.Exists(buildDir))
                {
                    res["error"] = "Pasta do port não encontrada.";
                    return res;
                }

                string shared79 = Paths.Ensure(Path.Combine(Paths.Saves, "shared", "7952987A"));
                string activeTitle = DetectActiveTitleFolder();

                // 1. Sync unified saves & storage into this port
                string target79 = Paths.Ensure(Path.Combine(buildDir, "data", "7952987A"));
                DistributeVaultSavesToPort(shared79, target79);
                if (activeTitle != "7952987A")
                {
                    DistributeVaultSavesToPort(shared79, Paths.Ensure(Path.Combine(buildDir, "data", activeTitle)));
                }

                // 2. Apply unified settings only when GlobalSettingsSync is enabled; controls always sync
                string vaultSettings = Path.Combine(shared79, "settings.ini");
                if (GlobalSettingsSync && File.Exists(vaultSettings))
                {
                    MergeIniPairsIntoFile(Path.Combine(target79, "settings.ini"), ReadIniPairsShared(vaultSettings), true);
                }
                string vaultMenu = Path.Combine(shared79, "menu_style.ini");
                if (File.Exists(vaultMenu))
                {
                    MergeIniPairsIntoFile(Path.Combine(target79, "menu_style.ini"), ReadIniPairsShared(vaultMenu), true);
                }
                string vaultControls = Path.Combine(shared79, "controls.ini");
                if (File.Exists(vaultControls))
                {
                    MergeIniPairsIntoFile(Path.Combine(buildDir, "controls.ini"), ReadIniPairsShared(vaultControls), true);
                }

                // 3. Deploy all active user mods
                string binDir = Path.Combine(buildDir, "bin");
                if (!Directory.Exists(binDir))
                {
                    string foundExe = Optimizer.FindExecutableInDirectory(buildDir);
                    if (!string.IsNullOrEmpty(foundExe)) binDir = Path.GetDirectoryName(foundExe);
                }
                if (!string.IsNullOrEmpty(binDir) && Directory.Exists(binDir))
                {
                    SyncControlsToVodkaBindings(buildDir, binDir);
                }
                if (!string.IsNullOrEmpty(binDir) && Directory.Exists(binDir) && buildId != Builds.VodkaId)
                {
                    HealInstalledModsPaths();
                    DeployModsToSingleBuild(buildId, buildDir, binDir, LocalMods.List());
                    try { Achievements.SyncAllBuilds(); Achievements.ReconcileProgress(); } catch { }

                    // 4. Deploy Essential Mods in background if auto-essentials enabled & game closed
                    if (buildId != Builds.VodkaId && Json.Bool(Config.Get("essentials.auto", true), true) && Builds.GamePid == 0 && !AnyRunnerProcessOpen())
                    {
                        string bidCopy = buildId;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { Essentials.Apply(bidCopy, false, ""); }
                            catch (Exception ex) { Log.Write("livesync.essentials", bidCopy + " -> " + ex.Message); }
                        });
                    }
                }

                ProvisionedBuilds.Add(buildId);
                SaveProvisionedSet();
                SetupWatchers();

                res["ok"] = true;
                res["buildId"] = buildId;
                res["message"] = "Port vinculado com saves, configurações e mods ativos.";
                Log.Write("livesync.provision", buildId + " provisioned (" + reason + ")");
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
                Log.Write("livesync.provision", buildId + " failed: " + ex.Message);
            }
            return res;
        }

        private static string ProvisionedFile
        {
            get { return Path.Combine(Paths.Ensure(Paths.State), "provisioned-builds.json"); }
        }

        private static void LoadProvisionedSet()
        {
            try
            {
                if (!File.Exists(ProvisionedFile)) return;
                foreach (object item in Json.Arr(Json.Parse(File.ReadAllText(ProvisionedFile))))
                {
                    string s = Json.Str(item, "");
                    if (s.Length > 0) ProvisionedBuilds.Add(s);
                }
            }
            catch { }
        }

        private static void SaveProvisionedSet()
        {
            try
            {
                List<string> items = new List<string>(ProvisionedBuilds);
                File.WriteAllText(ProvisionedFile, Json.Serialize(items));
            }
            catch { }
        }

        public static void ForgetBuild(string buildId)
        {
            if (string.IsNullOrEmpty(buildId)) return;
            lock (Gate)
            {
                LoadProvisionedSet();
                ProvisionedBuilds.Remove(buildId);
                SaveProvisionedSet();
            }
            Bump("builds", "Build removida: " + buildId);
        }

        // ------------------------------------------------------------------ Live Status & Community API

        public static Dictionary<string, object> Status()
        {
            long rev = Interlocked.Read(ref _revision);
            int pid = Builds.GamePid;
            int ttlSeconds = pid != 0 ? 30 : 15;
            int readyPorts;
            int enabledMods;
            Dictionary<string, object> activeSave;

            lock (StatusCacheLock)
            {
                if (_cachedStatusRev != rev || _cachedActiveSave == null || (DateTime.UtcNow - _cachedStatusAt).TotalSeconds >= ttlSeconds)
                {
                    int rp = 0;
                    foreach (Dictionary<string, object> b in Builds.Installed())
                    {
                        if (Json.Bool(Json.Opt(b, "exeExists"), false)) rp++;
                    }
                    int em = 0;
                    foreach (Dictionary<string, object> m in LocalMods.List())
                    {
                        if (Json.Bool(Json.Opt(m, "enabled"), false)) em++;
                    }
                    _cachedReadyPorts = rp;
                    _cachedEnabledMods = em;
                    _cachedActiveSave = Saves.LatestSaveSummary();
                    _cachedStatusRev = rev;
                    _cachedStatusAt = DateTime.UtcNow;
                }
                readyPorts = _cachedReadyPorts;
                enabledMods = _cachedEnabledMods;
                activeSave = _cachedActiveSave;
            }

            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = true;
            d["revision"] = rev;
            d["lastSync"] = _lastSyncUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            d["summary"] = _lastSummary;
            d["globalSettingsSync"] = GlobalSettingsSync;
            d["autoSaveBackup"] = Saves.AutoBackupOnPlay;
            d["linkedPorts"] = readyPorts;
            d["enabledMods"] = enabledMods;
            d["pendingModSync"] = _pendingModSync;
            d["isPlaying"] = pid != 0;
            d["playingBuild"] = pid != 0 ? Json.Str(Json.Opt(Builds.GameConsole(), "build"), "") : "";
            d["playingMinutes"] = (_playStartedUtc != DateTime.MinValue && pid != 0)
                ? Math.Max(1, (int)(DateTime.UtcNow - _playStartedUtc).TotalMinutes) : 0;
            d["activeSave"] = activeSave;
            try { d["achievementUnlocks"] = Achievements.ConsumeRecentUnlocks(); }
            catch { d["achievementUnlocks"] = new List<Dictionary<string, object>>(); }

            lock (Events)
            {
                d["events"] = new List<Dictionary<string, object>>(Events);
            }
            return d;
        }

        public static Dictionary<string, object> CommunityStatus(bool force)
        {
            if (force || (DateTime.UtcNow - _communityFetchedUtc).TotalMinutes >= 10)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { RefreshCommunityLive(force); }
                    catch (Exception ex) { Log.Write("livesync.bg", ex.Message); }
                });
            }

            Dictionary<string, object> res = Status();
            lock (CommunityLock)
            {
                res["repoUrl"] = PublicRepoUrl;
                res["stars"] = _githubStars >= 0 ? _githubStars : 0;
                res["starsKnown"] = _githubStars >= 0;
                res["activeTesters"] = _activeTesters;
                res["totalReports"] = _totalReports;
                res["topPorts"] = _topActivePorts;
                res["updatedAt"] = _communityFetchedUtc == DateTime.MinValue ? "" : _communityFetchedUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return res;
        }

        private static string CommunityCacheFile
        {
            get { return Path.Combine(Paths.Ensure(Paths.State), "community-stats.json"); }
        }

        private static void LoadCachedCommunity()
        {
            try
            {
                if (!File.Exists(CommunityCacheFile)) return;
                Dictionary<string, object> data = Json.Obj(Json.Parse(File.ReadAllText(CommunityCacheFile)));
                lock (CommunityLock)
                {
                    _githubStars = Json.Int(Json.Opt(data, "stars"), -1);
                    _activeTesters = Json.Int(Json.Opt(data, "activeTesters"), 0);
                    _totalReports = Json.Int(Json.Opt(data, "totalReports"), 0);
                    _topActivePorts = Json.List(Json.Opt(data, "topPorts"));
                }
            }
            catch { }
        }

        private static void RefreshCommunityLive(bool force)
        {
            try
            {
                if (!force && (DateTime.UtcNow - _communityFetchedUtc).TotalMinutes < 5) return;

                int stars = FetchGitHubStarsHtml(PublicRepoSlug);
                int testers = 0;
                int reports = 0;
                List<Dictionary<string, object>> top = new List<Dictionary<string, object>>();

                string pwRaw = Net.Get("https://raw.githubusercontent.com/4lwayz/portwatch-vi/main/data/community.json", 15000);
                if (!string.IsNullOrEmpty(pwRaw))
                {
                    object parsed = Json.Parse(pwRaw);
                    Dictionary<string, object> totals = Json.PathGet(parsed, "totals");
                    testers = Json.Int(Json.Opt(totals, "testers"), 0);
                    reports = Json.Int(Json.Opt(totals, "reports"), 0);

                    object rawBuilds = Json.PathGetRaw(parsed, "builds");
                    List<Dictionary<string, object>> builds = Json.List(rawBuilds);
                    if (builds.Count == 0 && rawBuilds is Dictionary<string, object>)
                    {
                        foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)rawBuilds)
                        {
                            Dictionary<string, object> entry = Json.Obj(kv.Value);
                            if (entry.Count > 0)
                            {
                                if (!entry.ContainsKey("name")) entry["name"] = kv.Key;
                                builds.Add(entry);
                            }
                        }
                    }
                    builds.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                    {
                        int ra = Json.Int(Json.Opt(a, "reports"), Json.Int(Json.Opt(a, "n"), 0));
                        int rb = Json.Int(Json.Opt(b, "reports"), Json.Int(Json.Opt(b, "n"), 0));
                        if (rb != ra) return rb.CompareTo(ra);
                        return Json.Dbl(Json.Opt(b, "score"), 0).CompareTo(Json.Dbl(Json.Opt(a, "score"), 0));
                    });
                    for (int i = 0; i < Math.Min(5, builds.Count); i++)
                    {
                        Dictionary<string, object> row = builds[i];
                        Dictionary<string, object> item = new Dictionary<string, object>();
                        item["name"] = Json.Str(Json.Opt(row, "name"), Json.Str(Json.Opt(row, "id"), "Port"));
                        item["score"] = Json.Dbl(Json.Opt(row, "score"), 0);
                        item["reports"] = Json.Int(Json.Opt(row, "reports"), Json.Int(Json.Opt(row, "n"), 0));
                        top.Add(item);
                    }
                }

                lock (CommunityLock)
                {
                    if (stars >= 0) _githubStars = stars;
                    if (testers > 0) _activeTesters = testers;
                    if (reports > 0) _totalReports = reports;
                    if (top.Count > 0) _topActivePorts = top;
                    _communityFetchedUtc = DateTime.UtcNow;

                    Dictionary<string, object> cache = new Dictionary<string, object>();
                    cache["stars"] = _githubStars;
                    cache["activeTesters"] = _activeTesters;
                    cache["totalReports"] = _totalReports;
                    cache["topPorts"] = _topActivePorts;
                    File.WriteAllText(CommunityCacheFile, Json.Serialize(cache));
                }
            }
            catch (Exception ex)
            {
                Log.Write("community.refresh", ex.Message);
            }
        }

        private static int FetchGitHubStarsHtml(string repoSlug)
        {
            try
            {
                string html = Net.Get("https://github.com/" + repoSlug, 12000);
                if (!string.IsNullOrEmpty(html))
                {
                    Match m = Regex.Match(html, "\"stargazerCount\"\\s*:\\s*(\\d+)");
                    if (m.Success)
                    {
                        int count;
                        if (int.TryParse(m.Groups[1].Value, out count)) return count;
                    }
                    Match m2 = Regex.Match(html, "id=\"repo-stars-counter-star\"[^>]*>\\s*([0-9,.kK]+)\\s*<");
                    if (m2.Success)
                    {
                        string raw = m2.Groups[1].Value.Trim().Replace(",", "").Replace(".", "");
                        int count2;
                        if (int.TryParse(raw, out count2)) return count2;
                    }
                }
            }
            catch { }
            return -1;
        }

        private static string NormalizeVodkaKeyToken(string token)
        {
            string t = (token ?? "").Trim();
            if (t.Length == 0) return "";
            string up = t.ToUpperInvariant();
            if (up == "MOUSE1") return "Mouse1";
            if (up == "MOUSE2") return "Mouse2";
            if (up == "MOUSE3") return "Mouse3";
            if (up == "MOUSE4") return "Mouse4";
            if (up == "MOUSE5") return "Mouse5";
            if (up == "SPACE") return "Space";
            if (up == "SHIFT" || up == "LSHIFT" || up == "RSHIFT") return "Shift";
            if (up == "CTRL" || up == "LCTRL" || up == "RCTRL") return "Ctrl";
            if (up == "ALT" || up == "LALT" || up == "RALT") return "Alt";
            if (up == "ESC" || up == "ESCAPE") return "Esc";
            if (up == "TAB") return "Tab";
            if (up == "ENTER" || up == "RETURN") return "Enter";
            if (up == "BACKSPACE") return "Backspace";
            if (up == "CAPSLOCK" || up == "CAPS") return "CapsLock";
            if (up == "UP") return "Up";
            if (up == "DOWN") return "Down";
            if (up == "LEFT") return "Left";
            if (up == "RIGHT") return "Right";
            if (up == "NONE") return "none";
            if (t.Length == 1) return up;
            return t;
        }

        private static string MapVodkaBindValue(string val)
        {
            string[] parts = (val ?? "").Split(',');
            List<string> normalized = new List<string>();
            foreach (string part in parts)
            {
                string tok = NormalizeVodkaKeyToken(part);
                if (tok.Length > 0 && !normalized.Contains(tok))
                {
                    normalized.Add(tok);
                }
            }
            return string.Join(", ", normalized.ToArray());
        }

        public static void SyncControlsToVodkaBindings(string buildDir, string binDir)
        {
            try
            {
                if (string.IsNullOrEmpty(binDir)) return;
                string bindingsPath = Path.Combine(binDir, "bindings.ini");
                if (!File.Exists(bindingsPath)) return;

                string srcPath = !string.IsNullOrEmpty(buildDir) ? Path.Combine(buildDir, "controls.ini") : "";
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
                {
                    string vaultControls = Path.Combine(Paths.Saves, "shared", "7952987A", "controls.ini");
                    if (File.Exists(vaultControls)) srcPath = vaultControls;
                }
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
                {
                    string clancyControls = Path.Combine(Paths.Builds, "clancy", "controls.ini");
                    if (File.Exists(clancyControls)) srcPath = clancyControls;
                }
                if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return;

                Dictionary<string, string> src = ReadIniPairsShared(srcPath);
                if (src.Count == 0) return;

                Dictionary<string, string> keyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                keyMap["focus"] = "Focus";
                keyMap["right_stick_mouse"] = "RightStickMouse";
                keyMap["handbrake"] = "Handbrake";
                keyMap["horn"] = "Horn";
                keyMap["headlights"] = "Headlights";
                keyMap["keyboard_driving"] = "KeyboardDriving";
                keyMap["vehicle_auto_center"] = "VehicleAutoCenter";

                Dictionary<string, string> updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string> kv in keyMap)
                {
                    string rawVal;
                    if (!src.TryGetValue(kv.Key, out rawVal) || string.IsNullOrEmpty(rawVal)) continue;
                    if (kv.Key == "keyboard_driving" || kv.Key == "vehicle_auto_center")
                        updates[kv.Value] = rawVal.Trim();
                    else
                    {
                        string mapped = MapVodkaBindValue(rawVal);
                        if (mapped.Length > 0) updates[kv.Value] = mapped;
                    }
                }
                if (updates.Count == 0) return;

                HashSet<string> focusMouseTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string focusVal;
                if (updates.TryGetValue("Focus", out focusVal))
                {
                    foreach (string p in focusVal.Split(','))
                    {
                        string tok = p.Trim();
                        if (tok.StartsWith("Mouse", StringComparison.OrdinalIgnoreCase))
                            focusMouseTokens.Add(tok);
                    }
                }

                Encoding utf8NoBom = new UTF8Encoding(false);
                string existingText = File.ReadAllText(bindingsPath, Encoding.UTF8);
                string[] lines = File.ReadAllLines(bindingsPath, Encoding.UTF8);
                bool modified = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i] ?? "";
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";") || t.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 1) continue;
                    string k = line.Substring(0, eq).Trim();
                    string curVal = line.Substring(eq + 1).Trim();

                    string newVal;
                    if (updates.TryGetValue(k, out newVal))
                    {
                        if (!string.Equals(curVal, newVal, StringComparison.Ordinal))
                        {
                            lines[i] = k + " = " + newVal;
                            modified = true;
                        }
                    }
                    else if (string.Equals(k, "RB", StringComparison.OrdinalIgnoreCase) && focusMouseTokens.Count > 0)
                    {
                        string[] rbParts = curVal.Split(',');
                        List<string> kept = new List<string>();
                        foreach (string rp in rbParts)
                        {
                            string tok = rp.Trim();
                            if (tok.Length > 0 && !focusMouseTokens.Contains(tok))
                                kept.Add(tok);
                        }
                        if (kept.Count > 0 && kept.Count < rbParts.Length)
                        {
                            string stripped = string.Join(", ", kept.ToArray());
                            if (!string.Equals(curVal, stripped, StringComparison.Ordinal))
                            {
                                lines[i] = k + " = " + stripped;
                                modified = true;
                            }
                        }
                    }
                }

                if (modified)
                {
                    string nl = existingText.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                    string rebuilt = string.Join(nl, lines);
                    if (existingText.EndsWith("\n")) rebuilt += nl;
                    File.WriteAllText(bindingsPath, rebuilt, utf8NoBom);
                }
            }
            catch (Exception ex)
            {
                Log.Write("livesync.bindings", ex.Message);
            }
        }
    }
}

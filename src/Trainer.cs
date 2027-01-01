using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    /// <summary>
    /// Integrates Six Apples Trainer with Six Apples Launcher (C# 5 / .NET Framework 4.8).
    /// Handles installation, repair, uninstall (preserving profiles), per-build/profile toggling,
    /// module controls, atomic versioned config bridge, conflict diagnostics, signed RSA+SHA-256
    /// update staging, game-running deferral, and transactional rollback.
    /// </summary>
    public static class Trainer
    {
        public const string Id = "six-apples-trainer";
        public const string TrainerRepo = "haruzitz/six-apples-trainer";
        public const string DefaultVersion = "2.0.2";
        public const string ManagedIndexFileName = "haru-managed-trainer.txt";
        public const string BridgeFileName = "six_apples_trainer_bridge.json";

        private static readonly object Gate = new object();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private static readonly string[] DefaultModules = new string[]
        {
            "player", "vehicles", "combat", "bodyguards", "emotes", "world", "director", "hud"
        };

        private static readonly string[] ApprovedOrigins = new string[]
        {
            "https://github.com/haruzitz/six-apples-launcher",
            "https://github.com/haruzitz/six-apples-trainer"
        };

        public static string StoreDir
        {
            get { return Paths.Ensure(Path.Combine(Paths.Root, "tools", "six-apples-trainer")); }
        }

        public static string PackageDir
        {
            get { return Path.Combine(StoreDir, "package"); }
        }

        public static string BackupDir
        {
            get { return Path.Combine(StoreDir, "backup"); }
        }

        public static string StateDir
        {
            get { return Paths.Ensure(Path.Combine(Paths.State, "six-apples-trainer")); }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(StateDir, "settings.json"); }
        }

        public static string UpdateCachePath
        {
            get { return Path.Combine(StateDir, "update-cache.json"); }
        }

        public static string MetaPath
        {
            get { return Path.Combine(StoreDir, "installed.json"); }
        }

        private static int ComparePackageZipVersion(string pathA, string pathB)
        {
            string va = ExtractVersionFromZipName(Path.GetFileName(pathA));
            string vb = ExtractVersionFromZipName(Path.GetFileName(pathB));
            return Updates.CompareTags(va, vb);
        }

        private static string ExtractVersionFromZipName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return "0.0.0";
            Match m = Regex.Match(fileName, @"six-apples-trainer-v?([0-9]+(?:\.[0-9]+)*)\.zip$", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "0.0.0";
        }

        private static string FindBestLocalPackageZip()
        {
            List<string> candidates = new List<string>();
            string[] dirs = new string[]
            {
                Path.Combine(StoreDir, "downloads"),
                StoreDir,
                @"D:\GTAVI\Mods Haru\SixApplesTrainer\dist"
            };
            foreach (string dir in dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string z in Directory.GetFiles(dir, "six-apples-trainer-*.zip"))
                    {
                        if (!candidates.Contains(z)) candidates.Add(z);
                    }
                }
                catch { }
            }
            if (candidates.Count == 0) return "";
            candidates.Sort(ComparePackageZipVersion);
            return candidates[candidates.Count - 1];
        }

        private static string DefaultDevSourcePath
        {
            get { return FindBestLocalPackageZip(); }
        }

        public static bool Installed
        {
            get
            {
                string entry = Path.Combine(PackageDir, "scripts", "six_apples_trainer.luau");
                return File.Exists(entry);
            }
        }

        public static bool IsGloballyEnabled()
        {
            return Json.Bool(Json.Opt(LoadSettings(), "enabled"), true);
        }

        public static bool IsActiveForBuild(string buildId)
        {
            if (!Installed) return false;
            Dictionary<string, object> s = LoadSettings();
            if (!Json.Bool(Json.Opt(s, "enabled"), true)) return false;
            if (!string.IsNullOrEmpty(buildId))
            {
                foreach (object item in Json.Arr(Json.Opt(s, "disabledBuilds")))
                {
                    if (string.Equals(Json.Str(item, ""), buildId, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ Atomic JSON Persistence

        private static void WriteTextAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Paths.Ensure(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, content, Utf8NoBom);
            try
            {
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch
            {
                try { File.Copy(tmp, path, true); File.Delete(tmp); }
                catch { if (File.Exists(tmp)) try { File.Delete(tmp); } catch { } throw; }
            }
        }

        private static Dictionary<string, object> ReadJsonSafe(string path)
        {
            try
            {
                if (!File.Exists(path)) return new Dictionary<string, object>();
                return Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
            }
            catch { return new Dictionary<string, object>(); }
        }

        public static Dictionary<string, object> LoadSettings()
        {
            lock (Gate)
            {
                Dictionary<string, object> s = ReadJsonSafe(SettingsPath);
                if (!s.ContainsKey("schema")) s["schema"] = "six_apples.launcher_trainer_settings.v1";
                if (!s.ContainsKey("revision")) s["revision"] = 1;
                if (!s.ContainsKey("enabled")) s["enabled"] = true;
                if (!s.ContainsKey("channel")) s["channel"] = "stable";
                if (!s.ContainsKey("language")) s["language"] = "en-US";
                if (!s.ContainsKey("theme")) s["theme"] = "six_apples_twilight";
                if (!s.ContainsKey("hotkey")) s["hotkey"] = "F6";
                if (!s.ContainsKey("emergencyKey")) s["emergencyKey"] = "END";
                if (!s.ContainsKey("ecoMode")) s["ecoMode"] = false;
                if (!s.ContainsKey("autoCheckUpdates")) s["autoCheckUpdates"] = true;
                if (!s.ContainsKey("autoInstallUpdates")) s["autoInstallUpdates"] = false;
                if (!s.ContainsKey("pinnedVersion")) s["pinnedVersion"] = "";
                if (!s.ContainsKey("ignoredVersion")) s["ignoredVersion"] = "";
                if (!s.ContainsKey("profileId")) s["profileId"] = "default";
                if (!s.ContainsKey("adultProfiles")) s["adultProfiles"] = new Dictionary<string, object>();
                if (!s.ContainsKey("disabledBuilds")) s["disabledBuilds"] = new List<object>();

                Dictionary<string, object> mods = Json.Obj(Json.Opt(s, "modules"));
                foreach (string m in DefaultModules)
                {
                    if (!mods.ContainsKey(m)) mods[m] = true;
                }
                s["modules"] = mods;
                return s;
            }
        }

        private static Dictionary<string, object> SaveSettingsInternal(Dictionary<string, object> s)
        {
            int rev = Json.Int(Json.Opt(s, "revision"), 0) + 1;
            s["revision"] = rev;
            s["updatedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            WriteTextAtomic(SettingsPath, Json.Serialize(s));
            return s;
        }

        // ------------------------------------------------------------------ Public API Operations

        public static Dictionary<string, object> Status(string buildId, bool checkRemote)
        {
            Dictionary<string, object> settings = LoadSettings();
            Dictionary<string, object> meta = ReadJsonSafe(MetaPath);
            Dictionary<string, object> updCache = ReadJsonSafe(UpdateCachePath);

            if (checkRemote)
            {
                updCache = CheckUpdates(false);
            }

            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = true;
            result["installed"] = Installed;
            result["version"] = Installed ? Json.Str(Json.Opt(meta, "version"), DefaultVersion) : "";
            result["channel"] = Json.Str(Json.Opt(settings, "channel"), "stable");
            result["enabled"] = Json.Bool(Json.Opt(settings, "enabled"), true);
            result["language"] = Json.Str(Json.Opt(settings, "language"), "en-US");
            result["theme"] = Json.Str(Json.Opt(settings, "theme"), "six_apples_twilight");
            result["repo"] = TrainerRepo;
            result["hotkey"] = Json.Str(Json.Opt(settings, "hotkey"), "F6");
            result["emergencyKey"] = Json.Str(Json.Opt(settings, "emergencyKey"), "END");
            result["ecoMode"] = Json.Bool(Json.Opt(settings, "ecoMode"), false);
            result["profileId"] = Json.Str(Json.Opt(settings, "profileId"), "default");
            result["revision"] = Json.Int(Json.Opt(settings, "revision"), 1);
            result["modules"] = Json.Obj(Json.Opt(settings, "modules"));
            result["adultProfiles"] = Json.Obj(Json.Opt(settings, "adultProfiles"));
            result["disabledBuilds"] = Json.Arr(Json.Opt(settings, "disabledBuilds"));
            result["autoCheckUpdates"] = Json.Bool(Json.Opt(settings, "autoCheckUpdates"), true);
            result["autoInstallUpdates"] = Json.Bool(Json.Opt(settings, "autoInstallUpdates"), false);
            result["pinnedVersion"] = Json.Str(Json.Opt(settings, "pinnedVersion"), "");
            result["ignoredVersion"] = Json.Str(Json.Opt(settings, "ignoredVersion"), "");
            result["hasBackup"] = Directory.Exists(BackupDir);
            result["storeDir"] = StoreDir;
            result["update"] = updCache;
            result["diagnostics"] = Diagnose(buildId ?? "");
            result["defaultSourceAvailable"] = File.Exists(DefaultDevSourcePath);
            return result;
        }

        public static Dictionary<string, object> InstallOrRepair(string sourcePath, bool repair)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            lock (Gate)
            {
                if (IsGameRunning())
                {
                    res["ok"] = false;
                    res["deferred"] = true;
                    res["error"] = "Jogo em execução — feche o GTA VI antes de instalar ou reparar o Six Apples Trainer.";
                    return res;
                }

                string src = string.IsNullOrEmpty(sourcePath) ? DefaultDevSourcePath : sourcePath;
                if (!File.Exists(src) && !Directory.Exists(src))
                {
                    if (string.IsNullOrEmpty(sourcePath))
                    {
                        return UpdateFromRepo();
                    }
                    res["ok"] = false;
                    res["error"] = "Pacote fonte não encontrado: " + src;
                    return res;
                }

                string staging = Path.Combine(StoreDir, "staging-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Paths.Ensure(staging);
                    if (File.Exists(src) && src.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        ExtractZipSafe(src, staging);
                    }
                    else if (Directory.Exists(src))
                    {
                        CopyDirectorySafe(src, staging);
                    }
                    else
                    {
                        res["ok"] = false;
                        res["error"] = "Formato de pacote não suportado.";
                        return res;
                    }

                    string entryCheck = Path.Combine(staging, "scripts", "six_apples_trainer.luau");
                    if (!File.Exists(entryCheck))
                    {
                        res["ok"] = false;
                        res["error"] = "Pacote inválido: scripts/six_apples_trainer.luau ausente.";
                        return res;
                    }

                    // Backup previous package for rollback
                    if (Directory.Exists(PackageDir))
                    {
                        if (Directory.Exists(BackupDir)) Directory.Delete(BackupDir, true);
                        Directory.Move(PackageDir, BackupDir);
                    }
                    Directory.Move(staging, PackageDir);

                    Dictionary<string, object> manifest = ReadJsonSafe(Path.Combine(PackageDir, "manifest.json"));
                    string ver = Json.Str(Json.Opt(manifest, "version"), DefaultVersion);
                    Dictionary<string, object> meta = new Dictionary<string, object>();
                    meta["version"] = ver;
                    meta["channel"] = Json.Str(Json.Opt(manifest, "channel"), "stable");
                    meta["source"] = src;
                    meta["installedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    meta["repaired"] = repair;
                    WriteTextAtomic(MetaPath, Json.Serialize(meta));

                    SyncAllBuilds();
                    res["ok"] = true;
                    res["installed"] = true;
                    res["version"] = ver;
                    res["repaired"] = repair;
                    res["message"] = repair ? "Six Apples Trainer reparado com sucesso." : "Six Apples Trainer instalado com sucesso.";
                }
                catch (Exception ex)
                {
                    // Rollback if move failed
                    if (!Directory.Exists(PackageDir) && Directory.Exists(BackupDir))
                    {
                        try { Directory.Move(BackupDir, PackageDir); } catch { }
                    }
                    res["ok"] = false;
                    res["error"] = "Falha ao instalar Six Apples Trainer: " + ex.Message;
                }
                finally
                {
                    if (Directory.Exists(staging))
                    {
                        try { Directory.Delete(staging, true); } catch { }
                    }
                }
            }
            return res;
        }

        public static Dictionary<string, object> Uninstall(bool preserveProfiles)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            lock (Gate)
            {
                if (IsGameRunning())
                {
                    res["ok"] = false;
                    res["deferred"] = true;
                    res["error"] = "Feche o jogo antes de remover o trainer.";
                    return res;
                }

                // Clean managed trainer files from every installed build
                foreach (Dictionary<string, object> b in Builds.Installed())
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid)) continue;
                    string binDir = ResolveBinDir(bid, Json.Str(Json.Opt(b, "exe"), ""));
                    if (!string.IsNullOrEmpty(binDir) && Directory.Exists(binDir))
                    {
                        RemoveManagedFiles(binDir);
                    }
                }

                if (Directory.Exists(PackageDir)) Directory.Delete(PackageDir, true);
                if (File.Exists(MetaPath)) File.Delete(MetaPath);

                if (!preserveProfiles && Directory.Exists(StateDir))
                {
                    Directory.Delete(StateDir, true);
                }

                res["ok"] = true;
                res["installed"] = false;
                res["profilesPreserved"] = preserveProfiles;
                res["message"] = preserveProfiles
                    ? "Six Apples Trainer removido. Perfis e preferências foram preservados."
                    : "Six Apples Trainer e perfis removidos.";
            }
            return res;
        }

        public static Dictionary<string, object> SetEnabled(bool enabled, string buildId, string profileId)
        {
            lock (Gate)
            {
                Dictionary<string, object> s = LoadSettings();
                if (!string.IsNullOrEmpty(profileId)) s["profileId"] = profileId;

                if (!string.IsNullOrEmpty(buildId))
                {
                    List<string> disabled = new List<string>();
                    foreach (object item in Json.Arr(Json.Opt(s, "disabledBuilds")))
                    {
                        string id = Json.Str(item, "");
                        if (id.Length > 0 && !disabled.Contains(id)) disabled.Add(id);
                    }
                    disabled.RemoveAll(delegate(string x) { return string.Equals(x, buildId, StringComparison.OrdinalIgnoreCase); });
                    if (!enabled) disabled.Add(buildId);
                    s["disabledBuilds"] = disabled.ToArray();
                }
                else
                {
                    s["enabled"] = enabled;
                }
                SaveSettingsInternal(s);
            }
            SyncAllBuilds();
            return new Dictionary<string, object> { { "ok", true }, { "enabled", enabled }, { "buildId", buildId ?? "" } };
        }

        public static Dictionary<string, object> SaveSettings(Dictionary<string, object> body)
        {
            Dictionary<string, object> updated;
            lock (Gate)
            {
                Dictionary<string, object> s = LoadSettings();
                if (body != null)
                {
                    if (body.ContainsKey("language")) s["language"] = Json.Str(Json.Opt(body, "language"), "en-US");
                    if (body.ContainsKey("theme")) s["theme"] = Json.Str(Json.Opt(body, "theme"), "graphite_apple");
                    if (body.ContainsKey("channel"))
                    {
                        string ch = Json.Str(Json.Opt(body, "channel"), "stable");
                        s["channel"] = (ch == "preview") ? "preview" : "stable";
                    }
                    if (body.ContainsKey("hotkey"))
                    {
                        string hk = Json.Str(Json.Opt(body, "hotkey"), "F6").Trim().ToUpperInvariant();
                        if (Regex.IsMatch(hk, @"^[A-Z0-9_+]{1,20}$")) s["hotkey"] = hk;
                    }
                    if (body.ContainsKey("ecoMode")) s["ecoMode"] = Json.Bool(Json.Opt(body, "ecoMode"), false);
                    if (body.ContainsKey("profileId")) s["profileId"] = Json.Str(Json.Opt(body, "profileId"), "default");
                    if (body.ContainsKey("autoCheckUpdates")) s["autoCheckUpdates"] = Json.Bool(Json.Opt(body, "autoCheckUpdates"), true);
                    if (body.ContainsKey("autoInstallUpdates")) s["autoInstallUpdates"] = Json.Bool(Json.Opt(body, "autoInstallUpdates"), false);
                    if (body.ContainsKey("pinnedVersion")) s["pinnedVersion"] = Json.Str(Json.Opt(body, "pinnedVersion"), "");
                    if (body.ContainsKey("ignoredVersion")) s["ignoredVersion"] = Json.Str(Json.Opt(body, "ignoredVersion"), "");

                    if (body.ContainsKey("modules"))
                    {
                        Dictionary<string, object> mods = Json.Obj(Json.Opt(s, "modules"));
                        Dictionary<string, object> inc = Json.Obj(Json.Opt(body, "modules"));
                        foreach (string m in DefaultModules)
                        {
                            if (inc.ContainsKey(m)) mods[m] = Json.Bool(Json.Opt(inc, m), true);
                        }
                        s["modules"] = mods;
                    }

                    // Explicit 18+ opt-in per profile (OFF by default, never enabled implicitly)
                    if (body.ContainsKey("adultOptIn"))
                    {
                        string pid = Json.Str(Json.Opt(s, "profileId"), "default");
                        bool optIn = Json.Bool(Json.Opt(body, "adultOptIn"), false);
                        bool consent = Json.Bool(Json.Opt(body, "adultConsentConfirmed"), false);
                        Dictionary<string, object> ap = Json.Obj(Json.Opt(s, "adultProfiles"));
                        ap[pid] = optIn && consent;
                        s["adultProfiles"] = ap;
                    }
                }
                updated = SaveSettingsInternal(s);
            }
            SyncAllBuilds();
            return new Dictionary<string, object> { { "ok", true }, { "settings", updated } };
        }

        public static Dictionary<string, object> RestoreDefaults()
        {
            lock (Gate)
            {
                if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
                Dictionary<string, object> fresh = LoadSettings();
                SaveSettingsInternal(fresh);
            }
            SyncAllBuilds();
            return new Dictionary<string, object> { { "ok", true }, { "settings", LoadSettings() } };
        }

        // ------------------------------------------------------------------ Diagnostics & Conflicts

        public static Dictionary<string, object> Diagnose(string buildId)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            Dictionary<string, object> s = LoadSettings();
            string hotkey = Json.Str(Json.Opt(s, "hotkey"), "F6").ToUpperInvariant();

            string binDir = "";
            if (!string.IsNullOrEmpty(buildId))
            {
                binDir = ResolveBinDir(buildId, "");
            }

            bool hasVise = !string.IsNullOrEmpty(binDir) && File.Exists(Path.Combine(binDir, "vise_core.dll"));
            bool hasLuau = !string.IsNullOrEmpty(binDir) && File.Exists(Path.Combine(binDir, "plugins", "vise-luau.asi"));
            bool hasKerosene = !string.IsNullOrEmpty(binDir) &&
                (File.Exists(Path.Combine(binDir, "plugins", "Kerosene.asi")) ||
                 File.Exists(Path.Combine(binDir, "mods", "Kerosene.asi")));
            bool hasFortVIemote = (!string.IsNullOrEmpty(binDir) && File.Exists(Path.Combine(binDir, "scripts", "vi_emotes.luau"))) ||
                Directory.Exists(Path.Combine(Workspace.ModsLocal, "fortviemote"));
            int syncedBuildsCount = 0;
            try
            {
                if (Directory.Exists(Paths.Builds))
                {
                    foreach (string dir in Directory.GetDirectories(Paths.Builds))
                    {
                        string bid = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(bid)) continue;
                        string bBin = ResolveBinDir(bid, "");
                        if (!string.IsNullOrEmpty(bBin) && File.Exists(Path.Combine(bBin, "scripts", "six_apples_trainer.luau")))
                            syncedBuildsCount++;
                    }
                }
            }
            catch { }
            bool overlayEnabled = false;
            if (!string.IsNullOrEmpty(binDir))
            {
                string ini = Path.Combine(binDir, "vise.ini");
                if (File.Exists(ini))
                {
                    string txt = File.ReadAllText(ini, Encoding.UTF8);
                    overlayEnabled = Regex.IsMatch(txt, @"enable_overlay\s*=\s*true", RegexOptions.IgnoreCase);
                }
            }

            List<Dictionary<string, object>> conflicts = new List<Dictionary<string, object>>();
            Dictionary<string, string> reserved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "F7", "Mapa (jogo / Six Apples)" },
                { "F10", "Configurações nativas / Mods" },
                { "F4", "Kerosene Menu" },
                { "INSERT", "VISE Menu" },
                { "F8", "VISE Perf HUD" },
                { "B", "Roda de Emotes (VI Emotes)" }
            };
            if (reserved.ContainsKey(hotkey))
            {
                conflicts.Add(new Dictionary<string, object>
                {
                    { "key", hotkey },
                    { "with", reserved[hotkey] },
                    { "suggestion", "F6" }
                });
            }

            d["buildId"] = buildId ?? "";
            d["binDirFound"] = !string.IsNullOrEmpty(binDir);
            d["viseInstalled"] = hasVise;
            d["viseLuauInstalled"] = hasLuau;
            d["overlayEnabled"] = overlayEnabled;
            d["keroseneDetected"] = hasKerosene;
            d["fortviemoteDetected"] = hasFortVIemote;
            d["syncedBuildsCount"] = syncedBuildsCount;
            d["hotkeyConflicts"] = conflicts.ToArray();
            d["gameRunning"] = IsGameRunning();
            d["ready"] = Installed && (!string.IsNullOrEmpty(binDir) ? (hasVise && hasLuau && overlayEnabled) : true);
            return d;
        }

        // ------------------------------------------------------------------ Updates, Signed Verification & Rollback

        public static Dictionary<string, object> CheckUpdates(bool force)
        {
            Dictionary<string, object> cached = ReadJsonSafe(UpdateCachePath);
            if (!force && cached.Count > 0)
            {
                string at = Json.Str(Json.Opt(cached, "checkedAt"), "");
                DateTime dt;
                if (DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
                {
                    if ((DateTime.UtcNow - dt).TotalMinutes < 30)
                        return cached;
                }
            }

            Dictionary<string, object> result = new Dictionary<string, object>();
            string curVer = Installed ? Json.Str(Json.Opt(ReadJsonSafe(MetaPath), "version"), DefaultVersion) : "";
            result["checkedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            result["installedVersion"] = curVer;
            result["offline"] = false;
            result["updateAvailable"] = false;
            result["latestVersion"] = curVer;
            result["repo"] = TrainerRepo;
            result["source"] = "https://github.com/" + TrainerRepo + "/releases";

            try
            {
                Dictionary<string, object> release = FetchTrainerReleaseInfo();
                if (release != null && release.Count > 0)
                {
                    string tag = Json.Str(Json.Opt(release, "tag_name"), "");
                    if (string.IsNullOrEmpty(tag)) tag = Json.Str(Json.Opt(release, "tagName"), "");
                    string cleanVer = tag.TrimStart('v', 'V');
                    if (!string.IsNullOrEmpty(cleanVer))
                    {
                        result["latestVersion"] = cleanVer;
                        result["latestTag"] = tag;
                        result["updateAvailable"] = string.IsNullOrEmpty(curVer) || Updates.CompareTags(tag, curVer) > 0;
                    }
                    result["notes"] = "Repositório privado conectado: " + TrainerRepo;
                }
                else
                {
                    result["offline"] = true;
                    result["note"] = "Sem resposta remota do repositório privado " + TrainerRepo + "; exibindo cache local.";
                }
            }
            catch
            {
                result["offline"] = true;
                result["note"] = "Offline; usando cache local.";
            }

            WriteTextAtomic(UpdateCachePath, Json.Serialize(result));
            return result;
        }

        private static string ResolveGitHubToken()
        {
            string[] envVars = new string[] { "SIX_APPLES_GITHUB_TOKEN", "GITHUB_TOKEN", "GH_TOKEN" };
            foreach (string k in envVars)
            {
                string val = Environment.GetEnvironmentVariable(k);
                if (!string.IsNullOrEmpty(val)) return val.Trim();
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("gh", "auth token");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string tok = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(3500);
                    if (p.ExitCode == 0 && tok.Length > 10) return tok;
                }
            }
            catch { }
            return "";
        }

        private static Dictionary<string, object> FetchTrainerReleaseInfo()
        {
            // 1. Authenticated GitHub REST API (supports private repo haruzitz/six-apples-trainer)
            string token = ResolveGitHubToken();
            if (!string.IsNullOrEmpty(token))
            {
                try
                {
                    Net.EnsureTls();
                    using (System.Net.WebClient wc = new System.Net.WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers["User-Agent"] = "HaruLauncher";
                        wc.Headers["Accept"] = "application/vnd.github+json";
                        wc.Headers["Authorization"] = "Bearer " + token;
                        string raw = wc.DownloadString("https://api.github.com/repos/" + TrainerRepo + "/releases/latest");
                        return Json.Obj(Json.Parse(raw));
                    }
                }
                catch { }
            }
            // 2. Fallback to public release helper if repository is later made public
            return Mods.LatestRelease(TrainerRepo, true);
        }

        public static Dictionary<string, object> UpdateFromRepo()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            if (IsGameRunning())
            {
                res["ok"] = false;
                res["deferred"] = true;
                res["error"] = "Feche o GTA VI antes de atualizar o Six Apples Trainer.";
                return res;
            }

            string dlDir = Paths.Ensure(Path.Combine(StoreDir, "downloads"));
            try
            {
                // Prefer gh release download when available (handles private repo assets seamlessly)
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("gh", "release download --repo " + TrainerRepo + " --pattern \"six-apples-trainer-*.zip\" --dir \"" + dlDir + "\" --clobber");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null)
                        {
                            p.BeginOutputReadLine();
                            p.BeginErrorReadLine();
                            if (!p.WaitForExit(180000))
                            {
                                try { p.Kill(); } catch { }
                            }
                        }
                    }
                }
                catch { }

                string[] zips = Directory.GetFiles(dlDir, "six-apples-trainer-*.zip");
                if (zips.Length == 0)
                {
                    // REST API asset download fallback (handles both private Bearer token + public browser_download_url)
                    string token = ResolveGitHubToken();
                    Dictionary<string, object> rel = FetchTrainerReleaseInfo();
                    foreach (object ao in Json.Arr(Json.Opt(rel, "assets")))
                    {
                        Dictionary<string, object> asset = Json.Obj(ao);
                        string name = Json.Str(Json.Opt(asset, "name"), "");
                        string apiUrl = Json.Str(Json.Opt(asset, "url"), "");
                        string browserUrl = Json.Str(Json.Opt(asset, "browser_download_url"), "");
                        if (name.StartsWith("six-apples-trainer-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            string outZip = Path.Combine(dlDir, name);
                            Net.EnsureTls();
                            if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(apiUrl))
                            {
                                string redirectUrl = apiUrl;
                                System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(apiUrl);
                                req.Method = "GET";
                                req.UserAgent = "HaruLauncher";
                                req.Accept = "application/octet-stream";
                                req.Headers["Authorization"] = "Bearer " + token;
                                req.AllowAutoRedirect = false;
                                req.Timeout = 60000;
                                using (System.Net.HttpWebResponse resp = (System.Net.HttpWebResponse)req.GetResponse())
                                {
                                    string loc = resp.Headers["Location"];
                                    if (!string.IsNullOrEmpty(loc))
                                    {
                                        redirectUrl = loc;
                                        using (System.Net.WebClient wc = new System.Net.WebClient())
                                        {
                                            wc.Headers["User-Agent"] = "HaruLauncher";
                                            wc.DownloadFile(redirectUrl, outZip);
                                        }
                                    }
                                    else
                                    {
                                        using (Stream rs = resp.GetResponseStream())
                                        using (FileStream fs = File.Create(outZip))
                                        {
                                            rs.CopyTo(fs);
                                        }
                                    }
                                }
                                break;
                            }
                            if (!string.IsNullOrEmpty(browserUrl))
                            {
                                using (System.Net.WebClient wc = new System.Net.WebClient())
                                {
                                    wc.Headers["User-Agent"] = "HaruLauncher";
                                    wc.DownloadFile(browserUrl, outZip);
                                }
                                break;
                            }
                        }
                    }
                    zips = Directory.GetFiles(dlDir, "six-apples-trainer-*.zip");
                }

                if (zips.Length == 0)
                {
                    res["ok"] = false;
                    res["error"] = "Nenhum pacote six-apples-trainer-*.zip encontrado em " + TrainerRepo + ".";
                    return res;
                }

                Array.Sort(zips, ComparePackageZipVersion);
                string latestZip = zips[zips.Length - 1];
                Dictionary<string, object> inst = InstallOrRepair(latestZip, false);
                if (Json.Bool(Json.Opt(inst, "ok"), false))
                {
                    PruneOldPackageZips(latestZip);
                }
                CheckUpdates(true);
                return inst;
            }
            catch (Exception ex)
            {
                res["ok"] = false;
                res["error"] = "Falha ao baixar release de " + TrainerRepo + ": " + ex.Message;
                return res;
            }
        }

        private static void PruneOldPackageZips(string keepZipPath)
        {
            string keepFull = "";
            try { keepFull = Path.GetFullPath(keepZipPath); } catch { return; }
            string[] dirs = new string[] { Path.Combine(StoreDir, "downloads"), StoreDir };
            foreach (string dir in dirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string z in Directory.GetFiles(dir, "six-apples-trainer-*.zip"))
                    {
                        try
                        {
                            if (!string.Equals(Path.GetFullPath(z), keepFull, StringComparison.OrdinalIgnoreCase))
                            {
                                File.Delete(z);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        public static bool IsApprovedOrigin(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            foreach (string prefix in ApprovedOrigins)
            {
                if (url.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(url, prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsSafeRelativePath(string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.IndexOf('\0') >= 0) return false;
            if (Path.IsPathRooted(rel)) return false;
            string[] parts = rel.Replace('\\', '/').Split('/');
            foreach (string p in parts)
            {
                if (p == ".." || p == ".") return false;
            }
            return true;
        }

        public static Dictionary<string, object> ApplySignedPackage(
            string originUrl,
            string packageZipPath,
            string manifestJson,
            string signatureBase64,
            string publicKeyXml,
            bool simulateFailMidSwap)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            if (!IsApprovedOrigin(originUrl))
            {
                res["ok"] = false;
                res["reason"] = "unapproved_origin";
                return res;
            }

            // Verify RSA-SHA256 signature against pinned public key
            try
            {
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
                {
                    rsa.FromXmlString(publicKeyXml);
                    byte[] data = Encoding.UTF8.GetBytes(manifestJson ?? "");
                    byte[] sig = Convert.FromBase64String(signatureBase64 ?? "");
                    if (!rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), sig))
                    {
                        res["ok"] = false;
                        res["reason"] = "invalid_signature";
                        return res;
                    }
                }
            }
            catch
            {
                res["ok"] = false;
                res["reason"] = "invalid_signature";
                return res;
            }

            Dictionary<string, object> manifest = Json.Obj(Json.Parse(manifestJson));
            Dictionary<string, object> expectedFiles = Json.Obj(Json.Opt(manifest, "files"));
            if (expectedFiles.Count == 0)
            {
                res["ok"] = false;
                res["reason"] = "empty_manifest";
                return res;
            }

            if (IsGameRunning())
            {
                res["ok"] = true;
                res["deferred"] = true;
                res["reason"] = "game_running_deferred";
                return res;
            }

            lock (Gate)
            {
                string staging = Path.Combine(StoreDir, "upd-staging-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Paths.Ensure(staging);
                    HashSet<string> extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    using (ZipArchive zip = ZipFile.OpenRead(packageZipPath))
                    {
                        foreach (ZipArchiveEntry entry in zip.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string rel = entry.FullName.Replace('\\', '/');
                            if (!IsSafeRelativePath(rel))
                            {
                                res["ok"] = false;
                                res["reason"] = "path_traversal_rejected";
                                return res;
                            }
                            if (!expectedFiles.ContainsKey(rel))
                            {
                                res["ok"] = false;
                                res["reason"] = "unlisted_file";
                                return res;
                            }
                            string dest = Path.GetFullPath(Path.Combine(staging, rel.Replace('/', '\\')));
                            string fullStaging = Path.GetFullPath(staging).TrimEnd('\\') + "\\";
                            if (!dest.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase))
                            {
                                res["ok"] = false;
                                res["reason"] = "path_traversal_rejected";
                                return res;
                            }
                            Paths.Ensure(Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, true);

                            string expectedHash = Json.Str(Json.Opt(expectedFiles, rel), "").ToUpperInvariant();
                            string actualHash = TrueKeys.Hash(dest).ToUpperInvariant();
                            if (actualHash != expectedHash)
                            {
                                res["ok"] = false;
                                res["reason"] = "hash_mismatch";
                                return res;
                            }
                            extracted.Add(rel);
                        }
                    }

                    foreach (string req in expectedFiles.Keys)
                    {
                        if (!extracted.Contains(req))
                        {
                            res["ok"] = false;
                            res["reason"] = "incomplete_download";
                            return res;
                        }
                    }

                    // Backup current package
                    if (Directory.Exists(PackageDir))
                    {
                        if (Directory.Exists(BackupDir)) Directory.Delete(BackupDir, true);
                        Directory.Move(PackageDir, BackupDir);
                    }

                    if (simulateFailMidSwap)
                    {
                        throw new IOException("simulated_mid_swap_failure");
                    }

                    Directory.Move(staging, PackageDir);

                    Dictionary<string, object> meta = new Dictionary<string, object>();
                    meta["version"] = Json.Str(Json.Opt(manifest, "version"), DefaultVersion);
                    meta["channel"] = Json.Str(Json.Opt(manifest, "channel"), "stable");
                    meta["origin"] = originUrl;
                    meta["installedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    WriteTextAtomic(MetaPath, Json.Serialize(meta));

                    res["ok"] = true;
                    res["version"] = meta["version"];
                    res["rolledBack"] = false;
                    return res;
                }
                catch (Exception ex)
                {
                    if (!Directory.Exists(PackageDir) && Directory.Exists(BackupDir))
                    {
                        try { Directory.Move(BackupDir, PackageDir); } catch { }
                    }
                    res["ok"] = false;
                    res["reason"] = ex.Message;
                    res["rolledBack"] = true;
                    return res;
                }
                finally
                {
                    if (Directory.Exists(staging))
                    {
                        try { Directory.Delete(staging, true); } catch { }
                    }
                }
            }
        }

        public static Dictionary<string, object> Rollback()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            lock (Gate)
            {
                if (IsGameRunning())
                {
                    res["ok"] = false;
                    res["error"] = "Feche o jogo antes de reverter o trainer.";
                    return res;
                }
                if (!Directory.Exists(BackupDir))
                {
                    res["ok"] = false;
                    res["error"] = "Nenhum backup anterior disponível para rollback.";
                    return res;
                }
                string tmp = Path.Combine(StoreDir, "rollback-old-" + Guid.NewGuid().ToString("N"));
                try
                {
                    if (Directory.Exists(PackageDir)) Directory.Move(PackageDir, tmp);
                    Directory.Move(BackupDir, PackageDir);
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                    SyncAllBuilds();
                    res["ok"] = true;
                    res["message"] = "Versão anterior restaurada com sucesso.";
                }
                catch (Exception ex)
                {
                    if (!Directory.Exists(PackageDir) && Directory.Exists(tmp))
                    {
                        try { Directory.Move(tmp, PackageDir); } catch { }
                    }
                    res["ok"] = false;
                    res["error"] = ex.Message;
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ Build Synchronization

        public static int SyncAllBuilds()
        {
            int synced = 0;
            try
            {
                foreach (Dictionary<string, object> b in Builds.Installed())
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid) || bid == Builds.VodkaId) continue;
                    string binDir = ResolveBinDir(bid, Json.Str(Json.Opt(b, "exe"), ""));
                    if (string.IsNullOrEmpty(binDir) || !Directory.Exists(binDir)) continue;
                    if (SyncSingleBuild(bid, binDir)) synced++;
                }
            }
            catch (Exception ex)
            {
                Log.Write("trainer.sync", ex.Message);
            }
            return synced;
        }

        public static bool SyncSingleBuild(string buildId, string binDir)
        {
            if (string.IsNullOrEmpty(binDir) || !Directory.Exists(binDir)) return false;
            Dictionary<string, object> s = LoadSettings();
            bool globalOn = Json.Bool(Json.Opt(s, "enabled"), true);
            bool buildDisabled = false;
            foreach (object item in Json.Arr(Json.Opt(s, "disabledBuilds")))
            {
                if (string.Equals(Json.Str(item, ""), buildId, StringComparison.OrdinalIgnoreCase))
                {
                    buildDisabled = true;
                    break;
                }
            }

            if (!Installed || !globalOn || buildDisabled)
            {
                RemoveManagedFiles(binDir);
                return false;
            }

            string srcScripts = Path.Combine(PackageDir, "scripts");
            if (!Directory.Exists(srcScripts)) return false;

            string dstScripts = Paths.Ensure(Path.Combine(binDir, "scripts"));
            string indexPath = Path.Combine(dstScripts, ManagedIndexFileName);
            List<string> previousFiles = new List<string>();
            if (File.Exists(indexPath))
            {
                try
                {
                    foreach (string rawLine in File.ReadAllLines(indexPath, Encoding.UTF8))
                    {
                        string prevRel = (rawLine ?? "").Trim().Replace('\\', '/');
                        if (prevRel.Length > 0 && IsSafeRelativePath(prevRel))
                            previousFiles.Add(prevRel);
                    }
                }
                catch { }
            }

            List<string> deployed = new List<string>();
            HashSet<string> deployedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in Directory.GetFiles(srcScripts, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcScripts.Length).TrimStart('\\', '/');
                string relNorm = rel.Replace('\\', '/');
                string dst = Path.Combine(dstScripts, rel);
                Paths.Ensure(Path.GetDirectoryName(dst));
                bool needsCopy = !File.Exists(dst);
                if (!needsCopy)
                {
                    FileInfo fiSrc = new FileInfo(file);
                    FileInfo fiDst = new FileInfo(dst);
                    if (fiSrc.Length != fiDst.Length)
                    {
                        needsCopy = true;
                    }
                    else if (rel.EndsWith(".luau", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        needsCopy = TrueKeys.Hash(file) != TrueKeys.Hash(dst);
                    }
                }
                if (needsCopy)
                {
                    LiveSync.CopyFileShared(file, dst);
                }
                deployed.Add(relNorm);
                deployedSet.Add(relNorm);
            }

            // Write launcher -> Luau shared config bridge atomically (JSON + sandbox-loadable Luau module)
            string dataDir = Paths.Ensure(Path.Combine(dstScripts, ".data"));
            string bridgePath = Path.Combine(dataDir, BridgeFileName);
            string activePid = Json.Str(Json.Opt(s, "profileId"), "default");
            Dictionary<string, object> ap = Json.Obj(Json.Opt(s, "adultProfiles"));
            string lang = Json.Str(Json.Opt(s, "language"), "en-US");
            string theme = Json.Str(Json.Opt(s, "theme"), "six_apples_twilight");
            string hotkey = Json.Str(Json.Opt(s, "hotkey"), "F6");
            int rev = Json.Int(Json.Opt(s, "revision"), 1);
            bool adultOk = Json.Bool(Json.Opt(ap, activePid), false);

            Dictionary<string, object> bridge = new Dictionary<string, object>();
            bridge["schema"] = "six_apples.bridge.v2";
            bridge["revision"] = rev;
            bridge["language"] = lang;
            bridge["theme"] = theme;
            bridge["hotkey"] = hotkey;
            bridge["emergencyKey"] = Json.Str(Json.Opt(s, "emergencyKey"), "END");
            bridge["ecoMode"] = Json.Bool(Json.Opt(s, "ecoMode"), false);
            bridge["profileId"] = activePid;
            bridge["adultAllowedForProfile"] = adultOk;
            bridge["modules"] = Json.Obj(Json.Opt(s, "modules"));
            WriteTextAtomic(bridgePath, Json.Serialize(bridge));
            string bridgeRel = ".data/" + BridgeFileName;
            deployed.Add(bridgeRel);
            deployedSet.Add(bridgeRel);

            string luauBridgeDir = Paths.Ensure(Path.Combine(dstScripts, "lib"));
            string luauBridgePath = Path.Combine(luauBridgeDir, "six_apples_bridge.luau");
            string safeHk = hotkey.Replace("\\", "").Replace("\"", "");
            string safeTh = theme.Replace("\\", "").Replace("\"", "");
            string safeLg = lang.Replace("\\", "").Replace("\"", "");
            string luauBridge = string.Format(
                CultureInfo.InvariantCulture,
                "-- Auto-generated by Six Apples Launcher\nreturn {{\n  revision = {0},\n  open_key = \"{1}\",\n  theme = \"{2}\",\n  locale = \"{3}\",\n  allow_adult = {4},\n}}\n",
                rev, safeHk, safeTh, safeLg, adultOk ? "true" : "false");
            WriteTextAtomic(luauBridgePath, luauBridge);
            string luauBridgeRel = "lib/six_apples_bridge.luau";
            deployed.Add(luauBridgeRel);
            deployedSet.Add(luauBridgeRel);

            // Clean up any stale files from previous trainer version/shard layout
            foreach (string oldRel in previousFiles)
            {
                if (!deployedSet.Contains(oldRel))
                {
                    string staleFull = Path.Combine(dstScripts, oldRel.Replace('/', '\\'));
                    if (File.Exists(staleFull))
                    {
                        try { File.Delete(staleFull); } catch { }
                    }
                }
            }

            WriteTextAtomic(indexPath, string.Join("\n", deployed.ToArray()));

            // Ensure VISE runtime + vise.ini (enable_overlay=true, enable_luau_watch=true)
            // AFTER six_apples_trainer.luau is on disk, and remove duplicate/competing trainers when disallowed.
            PurgeCompetingTrainersFromBin(binDir);
            Essentials.Package visePkg = Essentials.EffectiveViseRunner();
            if (File.Exists(Path.Combine(binDir, "vise_core.dll")) ||
                File.Exists(Path.Combine(Paths.Cache, visePkg.Name)) ||
                File.Exists(Path.Combine(Paths.Cache, Essentials.viseRunner.Name)))
            {
                try { Essentials.EnsureViseRuntime(binDir); } catch { }
            }
            try { Essentials.SanitizeViseFrameGenOverlay(binDir); } catch { }
            if (!Essentials.IsViseMenuAllowed(binDir))
            {
                string staleViseMenuAfter = Path.Combine(binDir, "plugins", "vise-menu.asi");
                if (File.Exists(staleViseMenuAfter))
                {
                    try { File.Delete(staleViseMenuAfter); } catch { }
                }
            }
            return true;
        }

        public static void PurgeCompetingTrainersFromBin(string binDir)
        {
            if (string.IsNullOrEmpty(binDir) || !Directory.Exists(binDir)) return;
            string[] competingFiles = new string[]
            {
                Path.Combine(binDir, "plugins", "Kerosene.asi"),
                Path.Combine(binDir, "mods", "Kerosene.asi"),
                Path.Combine(binDir, "plugins", "vise-menu.asi"),
                Path.Combine(binDir, "mods", "BogdyMenu.asi"),
                Path.Combine(binDir, "plugins", "BogdyMenu.asi"),
                Path.Combine(binDir, "mods", "ViceMenu.asi"),
                Path.Combine(binDir, "plugins", "ViceMenu.asi"),
                Path.Combine(binDir, "ViceMenu.asi"),
                Path.Combine(binDir, "mods", "MenyooDX12.dll"),
                Path.Combine(binDir, "mods", "GTM_Host.dll"),
                Path.Combine(binDir, "mods", "GTM_PC.asi"),
                Path.Combine(binDir, "scripts", "kirito_trainer.luau"),
                Path.Combine(binDir, "scripts", "vise_trainer.luau")
            };
            foreach (string f in competingFiles)
            {
                if (File.Exists(f))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            string[] competingDirs = new string[]
            {
                Path.Combine(binDir, "plugins", "Kerosene"),
                Path.Combine(binDir, "mods", "Kerosene"),
                Path.Combine(binDir, "mods", "BogdyMenu"),
                Path.Combine(binDir, "mods", "menyooStuff"),
                Path.Combine(binDir, "mods", "GTM"),
                Path.Combine(binDir, "scripts", "kirito_trainer")
            };
            foreach (string d in competingDirs)
            {
                if (Directory.Exists(d))
                {
                    try { Directory.Delete(d, true); } catch { }
                }
            }
        }

        private static void RemoveManagedFiles(string binDir)
        {
            string dstScripts = Path.Combine(binDir, "scripts");
            string indexPath = Path.Combine(dstScripts, ManagedIndexFileName);
            if (!File.Exists(indexPath)) return;
            foreach (string rawLine in File.ReadAllLines(indexPath, Encoding.UTF8))
            {
                string rel = (rawLine ?? "").Trim();
                if (rel.Length == 0 || !IsSafeRelativePath(rel)) continue;
                string full = Path.Combine(dstScripts, rel.Replace('/', '\\'));
                if (File.Exists(full))
                {
                    try { File.Delete(full); } catch { }
                }
            }
            try { File.Delete(indexPath); } catch { }
        }

        // ------------------------------------------------------------------ Helpers

        private static bool IsGameRunning()
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    string n = (p.ProcessName ?? "").ToLowerInvariant();
                    if (n.StartsWith("vodka") || n.StartsWith("larp") || n == "cnf" || n.StartsWith("frankenstein") || n.StartsWith("suspect") || n.StartsWith("game_scarlett"))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static string ResolveBinDir(string buildId, string exePath)
        {
            if (string.IsNullOrEmpty(buildId)) return "";
            string buildDir = Workspace.BuildFolder(buildId);
            string binDir = Path.Combine(buildDir, "bin");
            if (Directory.Exists(binDir)) return binDir;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                return Path.GetDirectoryName(exePath);
            try
            {
                string manifest = Path.Combine(buildDir, "build.json");
                if (File.Exists(manifest))
                {
                    Dictionary<string, object> obj = ReadJsonSafe(manifest);
                    string declared = Json.Str(Json.Opt(obj, "exe"), "");
                    if (!string.IsNullOrEmpty(declared) && File.Exists(declared))
                        return Path.GetDirectoryName(declared);
                }
            }
            catch { }
            return "";
        }

        private static void ExtractZipSafe(string zipPath, string destDir)
        {
            string fullRoot = Path.GetFullPath(destDir).TrimEnd('\\') + "\\";
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string rel = entry.FullName.Replace('\\', '/');
                    if (!IsSafeRelativePath(rel))
                        throw new IOException("Unsafe path in zip: " + rel);
                    string target = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', '\\')));
                    if (!target.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Zip slip detected: " + rel);
                    Paths.Ensure(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
        }

        private static void CopyDirectorySafe(string srcDir, string dstDir)
        {
            foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcDir.Length).TrimStart('\\', '/');
                if (!IsSafeRelativePath(rel)) continue;
                string dst = Path.Combine(dstDir, rel);
                Paths.Ensure(Path.GetDirectoryName(dst));
                File.Copy(file, dst, true);
            }
        }
    }
}

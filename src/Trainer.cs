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
        public const string DefaultVersion = "1.0.0";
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

        private static string DefaultDevSourcePath
        {
            get
            {
                string bundled = Path.Combine(Paths.Root, "tools", "six-apples-trainer", "six-apples-trainer-v1.0.0.zip");
                if (File.Exists(bundled)) return bundled;
                return @"D:\GTAVI\Mods Haru\SixApplesTrainer\dist\six-apples-trainer-v1.0.0.zip";
            }
        }

        public static bool Installed
        {
            get
            {
                string entry = Path.Combine(PackageDir, "scripts", "six_apples_trainer.luau");
                return File.Exists(entry);
            }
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
                if (!s.ContainsKey("theme")) s["theme"] = "graphite_apple";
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
            result["theme"] = Json.Str(Json.Opt(settings, "theme"), "graphite_apple");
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
            result["checkedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            result["installedVersion"] = Installed ? Json.Str(Json.Opt(ReadJsonSafe(MetaPath), "version"), DefaultVersion) : "";
            result["offline"] = false;
            result["updateAvailable"] = false;
            result["latestVersion"] = result["installedVersion"];
            result["source"] = "https://github.com/haruzitz/six-apples-launcher/releases";

            try
            {
                Dictionary<string, object> release = Mods.LatestRelease("haruzitz/six-apples-launcher", true);
                if (release != null && release.Count > 0)
                {
                    string tag = Json.Str(Json.Opt(release, "tag_name"), "");
                    result["latestLauncherTag"] = tag;
                    result["notes"] = "Verificar apenas releases aprovadas do canal do trainer.";
                }
                else
                {
                    result["offline"] = true;
                    result["note"] = "Sem resposta remota; exibindo último estado salvo.";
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
            List<string> deployed = new List<string>();

            foreach (string file in Directory.GetFiles(srcScripts, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcScripts.Length).TrimStart('\\', '/');
                string dst = Path.Combine(dstScripts, rel);
                Paths.Ensure(Path.GetDirectoryName(dst));
                if (!File.Exists(dst) || TrueKeys.Hash(file) != TrueKeys.Hash(dst))
                {
                    LiveSync.CopyFileShared(file, dst);
                }
                deployed.Add(rel.Replace('\\', '/'));
            }

            // Write launcher -> Luau shared config bridge atomically
            string dataDir = Paths.Ensure(Path.Combine(dstScripts, ".data"));
            string bridgePath = Path.Combine(dataDir, BridgeFileName);
            string activePid = Json.Str(Json.Opt(s, "profileId"), "default");
            Dictionary<string, object> ap = Json.Obj(Json.Opt(s, "adultProfiles"));
            Dictionary<string, object> bridge = new Dictionary<string, object>();
            bridge["schema"] = "six_apples.bridge.v1";
            bridge["revision"] = Json.Int(Json.Opt(s, "revision"), 1);
            bridge["language"] = Json.Str(Json.Opt(s, "language"), "en-US");
            bridge["theme"] = Json.Str(Json.Opt(s, "theme"), "graphite_apple");
            bridge["hotkey"] = Json.Str(Json.Opt(s, "hotkey"), "F6");
            bridge["emergencyKey"] = Json.Str(Json.Opt(s, "emergencyKey"), "END");
            bridge["ecoMode"] = Json.Bool(Json.Opt(s, "ecoMode"), false);
            bridge["profileId"] = activePid;
            bridge["adultAllowedForProfile"] = Json.Bool(Json.Opt(ap, activePid), false);
            bridge["modules"] = Json.Obj(Json.Opt(s, "modules"));
            WriteTextAtomic(bridgePath, Json.Serialize(bridge));
            deployed.Add(".data/" + BridgeFileName);

            WriteTextAtomic(indexPath, string.Join("\n", deployed.ToArray()));
            return true;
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
                    if (n.StartsWith("vodka") || n.StartsWith("larp") || n.StartsWith("corote") || n.StartsWith("game_scarlett"))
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

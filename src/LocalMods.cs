using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace HaruLauncher
{
    /// <summary>
    /// Gerencia todos os mods instalados localmente (tanto os importados/pessoais em mods/local
    /// quanto os baixados do catalogo PortWatch VI em mods/catalog).
    /// </summary>
    public static class LocalMods
    {
        private static readonly object UpdateLock = new object();
        private static Dictionary<string, Dictionary<string, object>> _updateCache = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _lastUpdateCheck = DateTime.MinValue;
        private static volatile bool _checkingUpdates = false;

        private static readonly object GitCacheLock = new object();
        private static readonly Dictionary<string, CachedGitEntry> GitApiCache = new Dictionary<string, CachedGitEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object InstallTasksLock = new object();
        private static readonly Dictionary<string, Dictionary<string, object>> InstallTasks = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> InstallTaskOrder = new List<string>();

        private class CachedGitEntry
        {
            public DateTime CachedAtUtc;
            public string Raw;
        }

        private class GitResolvedMod
        {
            public bool Ok;
            public string Kind = "single";
            public string InstallMode = "";
            public string Provider = "Git";
            public string Repo = "";
            public string RepoUrl = "";
            public string Branch = "";
            public string Subpath = "";
            public string CommitSha = "";
            public string Version = "";
            public string SuggestedName = "";
            public string SuggestedId = "";
            public string Description = "";
            public string DownloadUrl = "";
            public string AssetName = "";
            public long AssetSize;
            public string PackagePath = "";
            public string ExtractSubpath = "";
            public List<string> Badges = new List<string>();
            public List<Dictionary<string, object>> Submods = new List<Dictionary<string, object>>();
            public string Error = "";
        }
        public static List<Dictionary<string, object>> List()
        {
            LiveSync.HealInstalledModsPaths();
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            result.AddRange(ListFolder(Workspace.ModsCatalog, "catalogo"));
            result.AddRange(ListFolder(Workspace.ModsLocal, "local"));
            result.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                bool ea = Json.Bool(Json.Opt(a, "enabled"), false);
                bool eb = Json.Bool(Json.Opt(b, "enabled"), false);
                if (ea != eb) return eb.CompareTo(ea);
                return string.Compare(Json.Str(Json.Opt(a, "name"), ""), Json.Str(Json.Opt(b, "name"), ""), StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        private static List<Dictionary<string, object>> ListFolder(string root, string origin)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            if (!Directory.Exists(root)) return list;

            List<Dictionary<string, object>> stateRecords = Mods.Installed();

            foreach (string dir in Directory.GetDirectories(root))
            {
                string folderName = Path.GetFileName(dir);
                bool disabled = folderName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                string cleanId = disabled ? folderName.Substring(0, folderName.Length - ".disabled".Length) : folderName;

                Dictionary<string, object> manifest = ReadManifest(Path.Combine(dir, "mod.json"));
                if (manifest.Count == 0)
                    manifest = ReadManifest(Path.Combine(dir, "payload", "mod.json"));

                Dictionary<string, object> stateRec = null;
                foreach (Dictionary<string, object> sr in stateRecords)
                {
                    if (string.Equals(Json.Str(Json.Opt(sr, "id"), ""), cleanId, StringComparison.OrdinalIgnoreCase))
                    {
                        stateRec = sr;
                        break;
                    }
                }

                string payloadDir = Path.Combine(dir, "payload");
                List<string> plugins = ListPluginNames(payloadDir);
                string aiPy = FindAiHelperPy(payloadDir);
                bool aiConfigured = false;
                bool aiNeedsStudio = false;
                ReadAiKeysStatus(aiPy, out aiConfigured, out aiNeedsStudio);

                string repoVal = Json.Str(Json.Opt(manifest, "repo"), Json.Str(Json.Opt(stateRec, "repo"), ""));
                string repoUrlVal = Json.Str(Json.Opt(manifest, "repoUrl"), "");
                if (string.IsNullOrEmpty(repoUrlVal) && !string.IsNullOrEmpty(repoVal))
                {
                    if (repoVal.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        repoVal.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        repoUrlVal = repoVal;
                    else if (repoVal.IndexOf('/') > 0 && !repoVal.Contains("."))
                        repoUrlVal = "https://github.com/" + repoVal;
                }

                Dictionary<string, object> updInfo = null;
                lock (UpdateLock)
                {
                    _updateCache.TryGetValue(cleanId, out updInfo);
                }

                int smId = Json.Int(Json.Opt(manifest, "sixmodsId"), 0);
                string siteUrlVal = Json.Str(Json.Opt(manifest, "siteUrl"), "");
                if (smId > 0)
                    siteUrlVal = SixMods.NormalizeSiteUrl(siteUrlVal, Json.Str(Json.Opt(manifest, "slug"), cleanId));
                else if (siteUrlVal.IndexOf("/mods/?mod=", StringComparison.OrdinalIgnoreCase) >= 0)
                    siteUrlVal = Regex.Replace(siteUrlVal, @"/mods/\?mod=", "/mods/#", RegexOptions.IgnoreCase);
                else if (origin == "catalogo" && string.IsNullOrEmpty(siteUrlVal))
                    siteUrlVal = HaruLauncher.Catalog.PortWatchBase + "/mods/#" + Uri.EscapeDataString(cleanId);
                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["id"] = cleanId;
                entry["name"] = Json.Str(Json.Opt(manifest, "name"), Json.Str(Json.Opt(stateRec, "name"), CleanName(cleanId)));
                entry["origin"] = origin;
                entry["path"] = dir;
                entry["payload"] = payloadDir;
                entry["enabled"] = !disabled;
                entry["description"] = Json.Str(Json.Opt(manifest, "description"), "");
                entry["category"] = Json.Str(Json.Opt(manifest, "category"), Json.Str(Json.Opt(stateRec, "category"), origin == "local" ? "local" : "other"));
                entry["source"] = Json.Str(Json.Opt(manifest, "source"), origin == "catalogo" ? "PortWatch VI" : "Local");
                entry["repo"] = repoVal;
                entry["repoUrl"] = repoUrlVal;
                entry["repoBranch"] = Json.Str(Json.Opt(manifest, "repoBranch"), "");
                entry["repoSubpath"] = Json.Str(Json.Opt(manifest, "repoSubpath"), "");
                entry["installMode"] = Json.Str(Json.Opt(manifest, "installMode"), "");
                entry["commitSha"] = Json.Str(Json.Opt(manifest, "commitSha"), "");
                entry["sixmodsId"] = smId;
                entry["siteUrl"] = siteUrlVal;
                entry["version"] = Json.Str(Json.Opt(manifest, "version"), Json.Str(Json.Opt(stateRec, "version"), ""));
                entry["banner"] = Json.Str(Json.Opt(manifest, "banner"), "");
                entry["icon"] = Json.Str(Json.Opt(manifest, "icon"), "");
                entry["targetBuild"] = Json.Str(Json.Opt(stateRec, "targetBuild"), "");
                entry["installedAt"] = Json.Str(Json.Opt(manifest, "installedAt"), Json.Str(Json.Opt(stateRec, "installedAt"), ""));
                entry["size"] = Net.DirSize(dir);
                entry["files"] = CountFiles(payloadDir);
                entry["plugins"] = plugins.ToArray();
                entry["hasLocalBanner"] = File.Exists(Path.Combine(payloadDir, "banner.png")) || File.Exists(Path.Combine(payloadDir, "banner.jpg"));
                entry["hasPayload"] = Directory.Exists(payloadDir);
                entry["hasAiHelper"] = aiPy.Length > 0;
                entry["aiKeyConfigured"] = aiConfigured;
                entry["aiKeyNeedsStudio"] = aiNeedsStudio;
                entry["canCheckUpdates"] = !string.IsNullOrEmpty(repoVal) || !string.IsNullOrEmpty(repoUrlVal) || smId > 0 || cleanId == Kziox.ModId;
                entry["latestVersion"] = updInfo != null ? Json.Str(Json.Opt(updInfo, "latestVersion"), "") : "";
                entry["updateAvailable"] = updInfo != null && Json.Bool(Json.Opt(updInfo, "updateAvailable"), false);
                entry["updateMessage"] = updInfo != null ? Json.Str(Json.Opt(updInfo, "updateMessage"), "") : "";
                entry["updateState"] = updInfo != null ? Json.Str(Json.Opt(updInfo, "updateState"), "") : "";
                list.Add(entry);
            }
            return list;
        }

        private static List<string> ListPluginNames(string payloadDir)
        {
            List<string> names = new List<string>();
            if (!Directory.Exists(payloadDir)) return names;
            try
            {
                foreach (string file in Directory.GetFiles(payloadDir, "*", SearchOption.AllDirectories))
                {
                    string n = Path.GetFileName(file);
                    if (string.Equals(n, "mod.json", StringComparison.OrdinalIgnoreCase)) continue;
                    string ext = Path.GetExtension(n).ToLowerInvariant();
                    if (ext == ".asi" || ext == ".dll" || ext == ".lua" || ext == ".luau")
                    {
                        if (!names.Contains(n)) names.Add(n);
                    }
                }
            }
            catch { }
            return names;
        }

        private static int CountFiles(string dir)
        {
            int count = 0;
            if (!Directory.Exists(dir)) return 0;
            try
            {
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (!string.Equals(Path.GetFileName(file), "mod.json", StringComparison.OrdinalIgnoreCase))
                        count++;
                }
            }
            catch { }
            return count;
        }

        private static string CleanName(string id)
        {
            string name = id.Replace("-", " ").Replace("_", " ");
            if (name.Length == 0) return id;
            return char.ToUpperInvariant(name[0]) + name.Substring(1);
        }

        private static Dictionary<string, object> ReadManifest(string path)
        {
            try
            {
                if (!File.Exists(path)) return new Dictionary<string, object>();
                return Json.Obj(Json.Parse(File.ReadAllText(path)));
            }
            catch { return new Dictionary<string, object>(); }
        }

        public static Dictionary<string, object> Toggle(string id, bool enabled)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = false;
                if (string.IsNullOrEmpty(id))
                {
                    result["error"] = "ID do mod inválido.";
                    return result;
                }
                int colon = id.IndexOf(':');
                if (colon >= 0) id = id.Substring(colon + 1);

                // Resolve across both local and catalog folders dynamically (immune to parent folder renames)
                string[] roots = new[] { Workspace.ModsLocal, Workspace.ModsCatalog };
                string foundPlain = null;
                bool isCatalog = false;

                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        string leaf = Path.GetFileName(dir);
                        string clean = leaf.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                            ? leaf.Substring(0, leaf.Length - ".disabled".Length) : leaf;
                        if (string.Equals(clean, id, StringComparison.OrdinalIgnoreCase))
                        {
                            foundPlain = Path.Combine(root, clean);
                            isCatalog = string.Equals(root, Workspace.ModsCatalog, StringComparison.OrdinalIgnoreCase);
                            break;
                        }
                    }
                    if (foundPlain != null) break;
                }

                if (foundPlain == null)
                {
                    result["error"] = "Mod não encontrado.";
                    return result;
                }

                string disabledPath = foundPlain + ".disabled";
                try
                {
                    if (enabled && Directory.Exists(disabledPath))
                    {
                        if (Directory.Exists(foundPlain)) throw new IOException("Duplicate mod folders / Pastas de mod duplicadas");
                        Directory.Move(disabledPath, foundPlain);
                    }
                    else if (!enabled && Directory.Exists(foundPlain))
                    {
                        if (Directory.Exists(disabledPath)) throw new IOException("Duplicate mod folders / Pastas de mod duplicadas");
                        Directory.Move(foundPlain, disabledPath);
                    }

                    if (isCatalog)
                    {
                        List<Dictionary<string, object>> installed = Mods.Installed();
                        foreach (Dictionary<string, object> m in installed)
                        {
                            if (string.Equals(Json.Str(Json.Opt(m, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                            {
                                m["enabled"] = enabled;
                                m["path"] = enabled ? foundPlain : disabledPath;
                            }
                        }
                        Paths.Ensure(Paths.State);
                        File.WriteAllText(Paths.InstalledModsFile, Json.Serialize(installed));
                    }

                    Dictionary<string, object> syncRes = LiveSync.SyncModsToAllBuilds("toggle");
                    bool deferred = Json.Bool(Json.Opt(syncRes, "deferred"), false);

                    result["ok"] = true;
                    result["enabled"] = enabled;
                    result["id"] = id;
                    result["deferred"] = deferred;
                    result["message"] = deferred
                        ? (enabled ? "Mod ativado (será carregado ao reiniciar o jogo)." : "Mod desativado (será removido ao fechar o jogo).")
                        : (enabled ? "Mod ativado e vinculado em todos os ports!" : "Mod desativado em todos os ports!");
                    return result;
                }
                catch (Exception ex)
                {
                    result["error"] = ex.Message;
                    return result;
                }
            }
        }

        private static readonly object RemoveTasksLock = new object();
        private static readonly Dictionary<string, Dictionary<string, object>> RemoveTasks =
            new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> SharedRuntimeStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vise_core", "vise-luau", "vise-menu", "vise-mnk", "vise-textures", "vise-vfs",
            "dinput8", "dxgi", "uikit", "local_achievements", "discord_rpc", "vicecrash",
            "six_apples_trainer", "bogdymenu", "gtm_host", "nvngx_dlss", "nvngx_dlssg",
            "libxess", "amd_fidelityfx_dx12", "amd_fidelityfx_vk"
        };

        private static readonly HashSet<string> GenericContainerDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "mods", "plugins", "scripts", "data", ".data", ".disabled", "stream",
            "textures", "fonts", "locales", "lib", "packs", "catalog", "Local-interactives",
            "six_apples_trainer", "BogdyMenu", "haru-tradutor", "common", "assets", "config",
            "configs", "audio", "sounds", "ui", "hud", "docs", "licenses", "payload", "src", "out"
        };

        private static readonly string[] SidecarSuffixes = new string[]
        {
            ".ini", ".log", ".toml", ".json", ".txt", ".cfg", ".bin", ".db", ".db-shm", ".db-wal",
            ".bak", ".old", ".tmp", "_", "-"
        };

        private class ModTraceSignature
        {
            public HashSet<string> Stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> TopDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> RelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public int SixModsId;
        }

        private static bool IsSafeTraceStem(string stem)
        {
            string s = (stem ?? "").Trim();
            if (s.Length < 4) return false;
            if (SharedRuntimeStems.Contains(s)) return false;
            if (GenericContainerDirs.Contains(s)) return false;
            return true;
        }

        private static string SafeRelativePath(string root, string full)
        {
            string r = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (!full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return "";
            return full.Substring(r.Length).Replace('\\', '/');
        }

        private static ModTraceSignature CollectModTraceSignature(Dictionary<string, object> entry, string modDir)
        {
            ModTraceSignature sig = new ModTraceSignature();
            string id = Json.Str(Json.Opt(entry, "id"), "").Trim();
            string name = Json.Str(Json.Opt(entry, "name"), "").Trim();
            sig.SixModsId = Json.Int(Json.Opt(entry, "sixmodsId"), 0);

            if (id.Length >= 4)
            {
                sig.Tokens.Add(id);
                string stripped = id;
                if (stripped.StartsWith("gm-", StringComparison.OrdinalIgnoreCase) ||
                    stripped.StartsWith("vx-", StringComparison.OrdinalIgnoreCase))
                    stripped = stripped.Substring(3);
                if (stripped.Length >= 4) sig.Tokens.Add(stripped);
            }
            if (name.Length >= 5)
            {
                string slug = HaruLauncher.Catalog.Slug(name);
                if (slug.Length >= 5 && !GenericContainerDirs.Contains(slug))
                    sig.Tokens.Add(slug);
            }

            if (string.IsNullOrEmpty(modDir) || !Directory.Exists(modDir))
                return sig;

            string payload = Path.Combine(modDir, "payload");
            string scanRoot = Directory.Exists(payload) ? LiveSync.UnwrapPayloadRoot(payload) : modDir;
            if (!Directory.Exists(scanRoot)) return sig;

            try
            {
                foreach (string file in Directory.GetFiles(scanRoot, "*", SearchOption.AllDirectories))
                {
                    string rel = SafeRelativePath(scanRoot, file);
                    if (rel.Length == 0) continue;
                    string leaf = Path.GetFileName(file);
                    if (string.Equals(leaf, "mod.json", StringComparison.OrdinalIgnoreCase)) continue;

                    sig.RelPaths.Add(rel);
                    string ext = (Path.GetExtension(file) ?? "").ToLowerInvariant();
                    if (ext == ".asi" || ext == ".dll" || ext == ".luau" || ext == ".exe")
                    {
                        string stem = Path.GetFileNameWithoutExtension(file);
                        if (IsSafeTraceStem(stem))
                            sig.Stems.Add(stem);
                    }

                    // Also track relative paths stripped of leading bin/, mods/, plugins/, scripts/
                    string relLow = rel.ToLowerInvariant();
                    foreach (string pfx in new string[] { "bin/mods/", "bin/plugins/", "bin/scripts/", "mods/", "plugins/", "scripts/" })
                    {
                        if (relLow.StartsWith(pfx))
                        {
                            string inner = rel.Substring(pfx.Length);
                            if (inner.Length > 0) sig.RelPaths.Add(inner);
                            int slash = inner.IndexOf('/');
                            if (slash > 0)
                            {
                                string innerDir = inner.Substring(0, slash);
                                if (innerDir.Length >= 3 && !GenericContainerDirs.Contains(innerDir))
                                    sig.TopDirs.Add(innerDir);
                            }
                            break;
                        }
                    }
                }

                foreach (string dir in Directory.GetDirectories(scanRoot))
                {
                    string dName = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(dName)) continue;
                    if (string.Equals(dName, "mods", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(dName, "plugins", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(dName, "scripts", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(dName, "bin", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (string sub in Directory.GetDirectories(dir))
                        {
                            string sName = Path.GetFileName(sub);
                            if (!string.IsNullOrEmpty(sName) && sName.Length >= 3 && !GenericContainerDirs.Contains(sName))
                                sig.TopDirs.Add(sName);
                        }
                    }
                    else if (dName.Length >= 3 && !GenericContainerDirs.Contains(dName))
                    {
                        sig.TopDirs.Add(dName);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("localmods.trace", id + " -> " + ex.Message);
            }

            return sig;
        }

        private static HashSet<string> CollectActiveModProtection(string excludingId)
        {
            HashSet<string> prot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in SharedRuntimeStems) prot.Add(s);
            foreach (string g in GenericContainerDirs) prot.Add(g);

            foreach (Dictionary<string, object> other in List())
            {
                string oid = Json.Str(Json.Opt(other, "id"), "");
                if (string.Equals(oid, excludingId, StringComparison.OrdinalIgnoreCase)) continue;
                string opath = Json.Str(Json.Opt(other, "path"), "");
                if (string.IsNullOrEmpty(opath) || !Directory.Exists(opath)) continue;
                ModTraceSignature osig = CollectModTraceSignature(other, opath);
                foreach (string st in osig.Stems) prot.Add(st);
                foreach (string td in osig.TopDirs) prot.Add(td);
                foreach (string rp in osig.RelPaths)
                {
                    prot.Add(rp);
                    prot.Add(Path.GetFileName(rp));
                }
            }
            return prot;
        }

        private static bool MatchesSidecarStem(string fileName, HashSet<string> stems, HashSet<string> protectedNames)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (protectedNames.Contains(fileName)) return false;
            string stemOnly = Path.GetFileNameWithoutExtension(fileName);
            if (protectedNames.Contains(stemOnly)) return false;

            foreach (string stem in stems)
            {
                if (protectedNames.Contains(stem)) continue;
                if (string.Equals(stemOnly, stem, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (fileName.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && fileName.Length > stem.Length)
                {
                    string rest = fileName.Substring(stem.Length);
                    foreach (string sfx in SidecarSuffixes)
                    {
                        if (rest.StartsWith(sfx, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            return false;
        }

        private static long DeleteDirectoryTally(string dir, out int filesDeleted, out int dirsDeleted, List<string> lockedItems)
        {
            filesDeleted = 0;
            dirsDeleted = 0;
            long freed = 0;
            if (!Directory.Exists(dir)) return 0;

            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        filesDeleted++;
                        freed += len;
                    }
                    catch (Exception ex)
                    {
                        if (lockedItems != null) lockedItems.Add(Path.GetFileName(f) + " (" + ex.Message + ")");
                    }
                }
            }
            catch { }

            try
            {
                string[] subdirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories);
                Array.Sort(subdirs, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
                foreach (string sd in subdirs)
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(sd).Length == 0)
                        {
                            Directory.Delete(sd, false);
                            dirsDeleted++;
                        }
                    }
                    catch { }
                }
                if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0)
                {
                    Directory.Delete(dir, false);
                    dirsDeleted++;
                }
            }
            catch (Exception ex)
            {
                if (lockedItems != null) lockedItems.Add(Path.GetFileName(dir) + " (" + ex.Message + ")");
            }
            return freed;
        }

        private static void CleanEmptyDirsRecursive(string root, ref int dirsRemoved)
        {
            if (!Directory.Exists(root)) return;
            try
            {
                foreach (string sub in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(sub);
                    CleanEmptyDirsRecursive(sub, ref dirsRemoved);
                    if (string.Equals(name, ".data", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, ".disabled", StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        if (Directory.Exists(sub) && Directory.GetFileSystemEntries(sub).Length == 0)
                        {
                            Directory.Delete(sub, false);
                            dirsRemoved++;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void PurgeModTracesInBuild(
            string buildDir,
            ModTraceSignature sig,
            HashSet<string> protectedNames,
            out int filesRemoved,
            out int dirsRemoved,
            out long freedBytes,
            List<string> lockedItems)
        {
            filesRemoved = 0;
            dirsRemoved = 0;
            freedBytes = 0;

            string[] scanDirs = new string[]
            {
                Path.Combine(buildDir, "bin", "mods"),
                Path.Combine(buildDir, "bin", "plugins"),
                Path.Combine(buildDir, "bin", "scripts"),
                Path.Combine(buildDir, "mods")
            };

            foreach (string root in scanDirs)
            {
                if (!Directory.Exists(root)) continue;

                // 1. Delete exact relative payload paths if still left behind
                foreach (string rel in sig.RelPaths)
                {
                    if (protectedNames.Contains(rel)) continue;
                    string leaf = Path.GetFileName(rel);
                    if (protectedNames.Contains(leaf)) continue;
                    string target = Path.Combine(root, rel.Replace('/', '\\'));
                    if (File.Exists(target))
                    {
                        try
                        {
                            long len = new FileInfo(target).Length;
                            File.SetAttributes(target, FileAttributes.Normal);
                            File.Delete(target);
                            filesRemoved++;
                            freedBytes += len;
                        }
                        catch (Exception ex)
                        {
                            lockedItems.Add(Path.GetFileName(target) + " (" + ex.Message + ")");
                        }
                    }
                }

                // 2. Delete matching top-level mod subdirectories
                try
                {
                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        string dName = Path.GetFileName(sub);
                        if (string.IsNullOrEmpty(dName) || GenericContainerDirs.Contains(dName)) continue;
                        if (protectedNames.Contains(dName)) continue;
                        if (sig.TopDirs.Contains(dName) || sig.Stems.Contains(dName))
                        {
                            int df, dd;
                            freedBytes += DeleteDirectoryTally(sub, out df, out dd, lockedItems);
                            filesRemoved += df;
                            dirsRemoved += dd;
                        }
                    }
                }
                catch { }

                // 3. Delete matching runtime sidecar files (.ini, .log, .json, .txt, etc.)
                try
                {
                    foreach (string f in Directory.GetFiles(root))
                    {
                        string leaf = Path.GetFileName(f);
                        if (leaf.StartsWith("haru-managed", StringComparison.OrdinalIgnoreCase)) continue;
                        if (MatchesSidecarStem(leaf, sig.Stems, protectedNames))
                        {
                            try
                            {
                                long len = new FileInfo(f).Length;
                                File.SetAttributes(f, FileAttributes.Normal);
                                File.Delete(f);
                                filesRemoved++;
                                freedBytes += len;
                            }
                            catch (Exception ex)
                            {
                                lockedItems.Add(leaf + " (" + ex.Message + ")");
                            }
                        }
                    }
                }
                catch { }

                // 4. Clean empty subdirectories left behind
                CleanEmptyDirsRecursive(root, ref dirsRemoved);
            }
        }

        private static long PurgeBackupAndCacheTraces(ModTraceSignature sig, out int filesRemoved, out int dirsRemoved, List<string> lockedItems)
        {
            filesRemoved = 0;
            dirsRemoved = 0;
            long freed = 0;

            string[] backupRoots = new string[]
            {
                Workspace.RemovedRoot,
                Path.Combine(Paths.Backups, "mods-updated")
            };
            foreach (string broot in backupRoots)
            {
                if (!Directory.Exists(broot)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(broot))
                    {
                        string name = Path.GetFileName(dir);
                        bool match = false;
                        foreach (string tok in sig.Tokens)
                        {
                            if (name.StartsWith(tok + "-", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(name, tok, StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                                break;
                            }
                        }
                        if (!match) continue;
                        int df, dd;
                        freed += DeleteDirectoryTally(dir, out df, out dd, lockedItems);
                        filesRemoved += df;
                        dirsRemoved += dd;
                    }
                }
                catch { }
            }

            if (Directory.Exists(Paths.Cache))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(Paths.Cache))
                    {
                        string name = Path.GetFileName(f);
                        bool match = false;
                        if (sig.SixModsId > 0 && name.StartsWith("sixmods-" + sig.SixModsId + "-", StringComparison.OrdinalIgnoreCase))
                            match = true;
                        if (!match)
                        {
                            foreach (string tok in sig.Tokens)
                            {
                                if (name.StartsWith("mod-" + tok + "-", StringComparison.OrdinalIgnoreCase))
                                {
                                    match = true;
                                    break;
                                }
                            }
                        }
                        if (!match) continue;
                        try
                        {
                            long len = new FileInfo(f).Length;
                            File.Delete(f);
                            filesRemoved++;
                            freed += len;
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return freed;
        }

        private static Dictionary<string, object> ExecuteRemoveZeroTrace(string id, Action<string, int, string> onProgress)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = false;
                if (!string.IsNullOrEmpty(id))
                {
                    int colon = id.IndexOf(':');
                    if (colon >= 0) id = id.Substring(colon + 1);
                }

                Dictionary<string, object> targetEntry = null;
                foreach (Dictionary<string, object> entry in List())
                {
                    if (string.Equals(Json.Str(Json.Opt(entry, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                    {
                        targetEntry = entry;
                        break;
                    }
                }

                if (targetEntry == null)
                {
                    result["error"] = "Mod não encontrado.";
                    return result;
                }

                string name = Json.Str(Json.Opt(targetEntry, "name"), id);
                string path = Json.Str(Json.Opt(targetEntry, "path"), "");
                int totalFiles = 0;
                int totalDirs = 0;
                long totalBytes = 0;
                int cleanedPorts = 0;
                List<string> lockedItems = new List<string>();

                try
                {
                    if (onProgress != null) onProgress("scanning", 12, "Mapeando arquivos e rastros de '" + name + "'…");
                    ModTraceSignature sig = CollectModTraceSignature(targetEntry, path);
                    HashSet<string> protectedNames = CollectActiveModProtection(id);

                    if (onProgress != null) onProgress("deleting-source", 28, "Apagando pasta principal do mod (sem deixar backup)…");
                    if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                    {
                        int df, dd;
                        totalBytes += DeleteDirectoryTally(path, out df, out dd, lockedItems);
                        totalFiles += df;
                        totalDirs += dd;
                    }
                    string disabledAlt = (!string.IsNullOrEmpty(path) && path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        ? path.Substring(0, path.Length - 9)
                        : (!string.IsNullOrEmpty(path) ? path + ".disabled" : "");
                    if (!string.IsNullOrEmpty(disabledAlt) && Directory.Exists(disabledAlt))
                    {
                        int df, dd;
                        totalBytes += DeleteDirectoryTally(disabledAlt, out df, out dd, lockedItems);
                        totalFiles += df;
                        totalDirs += dd;
                    }

                    // Remove from state/installed-mods.json regardless of origin
                    List<Dictionary<string, object>> next = new List<Dictionary<string, object>>();
                    foreach (Dictionary<string, object> m in Mods.Installed())
                    {
                        if (!string.Equals(Json.Str(Json.Opt(m, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                            next.Add(m);
                    }
                    Paths.Ensure(Paths.State);
                    File.WriteAllText(Paths.InstalledModsFile, Json.Serialize(next));

                    if (onProgress != null) onProgress("cleaning-cache", 44, "Limpando backups antigos e cache de downloads…");
                    int bf, bd;
                    totalBytes += PurgeBackupAndCacheTraces(sig, out bf, out bd, lockedItems);
                    totalFiles += bf;
                    totalDirs += bd;

                    if (onProgress != null) onProgress("syncing-ports", 56, "Atualizando índice gerenciado dos ports…");
                    LiveSync.SyncModsToAllBuilds("remove");

                    if (Directory.Exists(Paths.Builds))
                    {
                        string[] buildDirs = Directory.GetDirectories(Paths.Builds);
                        int idx = 0;
                        foreach (string bdir in buildDirs)
                        {
                            idx++;
                            string bid = Path.GetFileName(bdir);
                            if (string.IsNullOrEmpty(bid) || bid.StartsWith("_", StringComparison.Ordinal)) continue;
                            int pct = 60 + (int)Math.Round(34.0 * idx / Math.Max(1, buildDirs.Length));
                            int pf, pd;
                            long pb;
                            PurgeModTracesInBuild(bdir, sig, protectedNames, out pf, out pd, out pb, lockedItems);
                            totalFiles += pf;
                            totalDirs += pd;
                            totalBytes += pb;
                            cleanedPorts++;
                            if (onProgress != null)
                                onProgress("cleaning-ports", pct, "Port " + bid + ": " + pf + " arquivo(s), " + pd + " pasta(s) residual(is) removida(s).");
                        }
                    }

                    string summary = "Mod '" + name + "' removido sem rastros (" + totalFiles + " arquivo(s), " + totalDirs + " pasta(s) em " + cleanedPorts + " port(s)).";
                    if (lockedItems.Count > 0)
                        summary += " " + lockedItems.Count + " arquivo(s) em uso pelo jogo serão limpos após fechar.";

                    result["ok"] = true;
                    result["id"] = id;
                    result["name"] = name;
                    result["removedFiles"] = totalFiles;
                    result["removedDirs"] = totalDirs;
                    result["cleanedPorts"] = cleanedPorts;
                    result["freedBytes"] = totalBytes;
                    result["lockedItems"] = lockedItems.ToArray();
                    result["message"] = summary;
                    Log.Write("localmods.remove", id + " zero-trace: files=" + totalFiles + " dirs=" + totalDirs + " ports=" + cleanedPorts + " locked=" + lockedItems.Count);
                    if (onProgress != null) onProgress("done", 100, summary);
                    return result;
                }
                catch (Exception ex)
                {
                    result["error"] = ex.Message;
                    if (onProgress != null) onProgress("error", 100, "Erro: " + ex.Message);
                    return result;
                }
            }
        }

        public static Dictionary<string, object> Remove(string id)
        {
            return ExecuteRemoveZeroTrace(id, null);
        }

        public static Dictionary<string, object> StartRemove(string id)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            string cleanId = (id ?? "").Trim();
            if (cleanId.Length == 0)
            {
                res["error"] = "ID de mod inválido.";
                return res;
            }
            int colon = cleanId.IndexOf(':');
            if (colon >= 0) cleanId = cleanId.Substring(colon + 1);

            string modName = cleanId;
            bool found = false;
            foreach (Dictionary<string, object> entry in List())
            {
                if (string.Equals(Json.Str(Json.Opt(entry, "id"), ""), cleanId, StringComparison.OrdinalIgnoreCase))
                {
                    modName = Json.Str(Json.Opt(entry, "name"), cleanId);
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                res["error"] = "Mod não encontrado.";
                return res;
            }

            string taskId = "rm-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            List<string> logs = new List<string>();
            logs.Add("Iniciando remoção sem rastros de '" + modName + "'…");
            Dictionary<string, object> task = new Dictionary<string, object>();
            task["taskId"] = taskId;
            task["id"] = cleanId;
            task["name"] = modName;
            task["phase"] = "scanning";
            task["percent"] = 8;
            task["message"] = "Preparando remoção…";
            task["logs"] = logs;
            task["done"] = false;
            task["ok"] = false;
            task["error"] = "";

            lock (RemoveTasksLock)
            {
                RemoveTasks[taskId] = task;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> finalRes;
                try
                {
                    finalRes = ExecuteRemoveZeroTrace(cleanId, delegate(string phase, int pct, string msg)
                    {
                        lock (RemoveTasksLock)
                        {
                            Dictionary<string, object> t;
                            if (!RemoveTasks.TryGetValue(taskId, out t)) return;
                            t["phase"] = phase;
                            t["percent"] = pct;
                            t["message"] = msg;
                            List<string> l = (List<string>)t["logs"];
                            if (l.Count == 0 || l[l.Count - 1] != msg) l.Add(msg);
                        }
                    });
                }
                catch (Exception ex)
                {
                    Log.Write("localmods.remove.bg", cleanId + " -> " + ex.Message);
                    finalRes = new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } };
                }

                try
                {
                    lock (RemoveTasksLock)
                    {
                        Dictionary<string, object> t;
                        if (!RemoveTasks.TryGetValue(taskId, out t)) return;
                        bool ok = Json.Bool(Json.Opt(finalRes, "ok"), false);
                        t["ok"] = ok;
                        t["done"] = true;
                        t["phase"] = ok ? "done" : "error";
                        t["percent"] = 100;
                        t["removedFiles"] = Json.Int(Json.Opt(finalRes, "removedFiles"), 0);
                        t["removedDirs"] = Json.Int(Json.Opt(finalRes, "removedDirs"), 0);
                        t["cleanedPorts"] = Json.Int(Json.Opt(finalRes, "cleanedPorts"), 0);
                        t["freedBytes"] = finalRes.ContainsKey("freedBytes") ? finalRes["freedBytes"] : 0L;
                        t["lockedItems"] = finalRes.ContainsKey("lockedItems") ? finalRes["lockedItems"] : new string[0];
                        if (ok)
                        {
                            t["summary"] = Json.Str(Json.Opt(finalRes, "message"), "Mod removido sem rastros.");
                            t["message"] = t["summary"];
                        }
                        else
                        {
                            t["error"] = Json.Str(Json.Opt(finalRes, "error"), "Falha ao remover mod.");
                            t["message"] = t["error"];
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("localmods.remove.bg", cleanId + " -> " + ex.Message);
                }
            });

            res["ok"] = true;
            res["taskId"] = taskId;
            res["name"] = modName;
            return res;
        }

        public static Dictionary<string, object> GetRemoveStatus(string taskId)
        {
            if (string.IsNullOrEmpty(taskId))
                return new Dictionary<string, object> { { "ok", false }, { "done", true }, { "error", "Tarefa inválida." } };

            lock (RemoveTasksLock)
            {
                Dictionary<string, object> task;
                if (!RemoveTasks.TryGetValue(taskId, out task))
                    return new Dictionary<string, object> { { "ok", false }, { "done", true }, { "error", "Tarefa não encontrada." } };

                Dictionary<string, object> copy = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object> kv in task)
                {
                    if (kv.Key == "logs" && kv.Value is List<string>)
                        copy[kv.Key] = ((List<string>)kv.Value).ToArray();
                    else
                        copy[kv.Key] = kv.Value;
                }
                return copy;
            }
        }

        public static Dictionary<string, object> Import(string sourcePath, string name, string description)
        {
            return Import(sourcePath, name, description, "");
        }

        public static Dictionary<string, object> Import(string sourcePath, string name, string description, string repoUrl)
        {
            string trimmedSource = (sourcePath ?? "").Trim();
            if (trimmedSource.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmedSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return InstallFromUrl(trimmedSource, name, description);
            }

            lock (Updates.FilesLock)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = false;

                if (string.IsNullOrEmpty(trimmedSource) || (!File.Exists(trimmedSource) && !Directory.Exists(trimmedSource)))
                {
                    result["error"] = "Informe um arquivo (.zip, .asi, .dll), pasta válida ou URL de mod.";
                    return result;
                }

                string id = Catalog.Slug(string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(trimmedSource) : name);
                if (id.Length == 0) id = "mod-local";
                string target = Path.Combine(Workspace.ModsLocal, id);
                string payload = Path.Combine(target, "payload");

                try
                {
                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    if (Directory.Exists(target + ".disabled")) Directory.Delete(target + ".disabled", true);
                    Paths.Ensure(payload);

                    if (Directory.Exists(trimmedSource))
                    {
                        Net.CopyDirectory(trimmedSource, payload);
                    }
                    else if (IsArchivePath(trimmedSource))
                    {
                        Net.ExtractArchive(trimmedSource, payload);
                    }
                    else if (trimmedSource.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) ||
                             trimmedSource.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                             trimmedSource.EndsWith(".luau", StringComparison.OrdinalIgnoreCase) ||
                             trimmedSource.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(trimmedSource, Path.Combine(payload, Path.GetFileName(trimmedSource)), true);
                    }
                    else
                    {
                        result["error"] = "Formato não suportado. Use pasta, .zip, .7z, .rar, .asi, .dll, .luau ou URL.";
                        return result;
                    }

                    Dictionary<string, object> manifest = new Dictionary<string, object>();
                    manifest["name"] = string.IsNullOrEmpty(name) ? CleanName(id) : name;
                    manifest["description"] = description ?? "";
                    manifest["source"] = trimmedSource;
                    manifest["origin"] = "local";
                    manifest["category"] = "local";
                    if (!string.IsNullOrWhiteSpace(repoUrl))
                    {
                        string cleanUrl = NormalizeInputUrl(repoUrl);
                        string ghR, gH, gOR;
                        NormalizeRepoSpec("", cleanUrl, out ghR, out gH, out gOR);
                        manifest["repoUrl"] = cleanUrl;
                        manifest["repo"] = ghR.Length > 0 ? ghR : (gOR.Length > 0 ? gH + "/" + gOR : "");
                    }
                    manifest["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                    File.WriteAllText(Path.Combine(target, "mod.json"), Json.Serialize(manifest), new UTF8Encoding(false));

                    LiveSync.SyncModsToAllBuilds("import");

                    result["ok"] = true;
                    result["id"] = id;
                    result["path"] = target;
                    result["message"] = "Mod '" + manifest["name"] + "' importado e ativado em todos os ports!";
                    Log.Write("localmods.import", id + " <- " + trimmedSource);
                }
                catch (Exception ex)
                {
                    result["error"] = ex.Message;
                }
                return result;
            }
        }

        // ------------------------------------------------------------------ Universal External Mod Updates & URL Install

        public static void NormalizeRepoSpec(string repo, string repoUrl, out string ghRepo, out string giteaHost, out string giteaOwnerRepo)
        {
            ghRepo = "";
            giteaHost = "";
            giteaOwnerRepo = "";

            string r = (repo ?? "").Trim().TrimEnd('/');
            string u = (repoUrl ?? "").Trim();

            bool repoUrlPointsElsewhere = false;
            if (u.Length > 0)
            {
                try
                {
                    Uri rUri;
                    if (Uri.TryCreate(u, UriKind.Absolute, out rUri))
                    {
                        string rHost = (rUri.Host ?? "").ToLowerInvariant();
                        if (rHost.Length > 0 && rHost != "github.com" && rHost != "www.github.com" &&
                            !rHost.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
                        {
                            repoUrlPointsElsewhere = true;
                        }
                    }
                }
                catch { }
            }

            if (r.Length > 0)
            {
                if (r.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    r.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (u.Length == 0) u = r;
                }
                else
                {
                    string[] segs = r.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (segs.Length == 2 && !segs[0].Contains(".") && !repoUrlPointsElsewhere)
                    {
                        ghRepo = StripDotGit(segs[0]) + "/" + StripDotGit(segs[1]);
                        ApplyCanonicalMigrations(ref ghRepo, ref giteaHost, ref giteaOwnerRepo);
                        return;
                    }
                    if (segs.Length >= 3 && segs[0].Contains("."))
                    {
                        giteaHost = segs[0].ToLowerInvariant();
                        giteaOwnerRepo = StripDotGit(segs[1]) + "/" + StripDotGit(segs[2]);
                        ApplyCanonicalMigrations(ref ghRepo, ref giteaHost, ref giteaOwnerRepo);
                        return;
                    }
                }
            }

            if (u.Length == 0) return;

            try
            {
                Uri uri;
                if (!Uri.TryCreate(u, UriKind.Absolute, out uri)) return;
                string host = uri.Host.ToLowerInvariant();
                string[] parts = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

                if (host == "git.larpcity.xyz")
                {
                    giteaHost = "git.larpcity.xyz";
                    giteaOwnerRepo = parts.Length >= 2 ? (StripDotGit(parts[0]) + "/" + StripDotGit(parts[1])) : "larpcity/larp";
                    return;
                }

                if (host == "github.com" || host == "www.github.com")
                {
                    if (parts.Length >= 2)
                    {
                        ghRepo = StripDotGit(parts[0]) + "/" + StripDotGit(parts[1]);
                        ApplyCanonicalMigrations(ref ghRepo, ref giteaHost, ref giteaOwnerRepo);
                    }
                    return;
                }

                if (host.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
                {
                    string owner = host.Substring(0, host.Length - ".github.io".Length);
                    if (owner.Length > 0 && parts.Length >= 1)
                        ghRepo = owner + "/" + StripDotGit(parts[0]);
                    return;
                }

                if (parts.Length >= 2)
                {
                    giteaHost = host;
                    giteaOwnerRepo = StripDotGit(parts[0]) + "/" + StripDotGit(parts[1]);
                    ApplyCanonicalMigrations(ref ghRepo, ref giteaHost, ref giteaOwnerRepo);
                }
            }
            catch { }
        }

        private static void ApplyCanonicalMigrations(ref string ghRepo, ref string giteaHost, ref string giteaOwnerRepo)
        {
            if (string.Equals(ghRepo, "larpcity/larp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ghRepo, "gamingwithhomie/larp", StringComparison.OrdinalIgnoreCase))
            {
                ghRepo = "";
                giteaHost = "git.larpcity.xyz";
                giteaOwnerRepo = "larpcity/larp";
                return;
            }
            if (string.Equals(ghRepo, "ByBogdy/victory-bogdy", StringComparison.OrdinalIgnoreCase) ||
                (giteaHost == "git.gtahub.st" && string.Equals(giteaOwnerRepo, "ByBogdy/victory-bogdy", StringComparison.OrdinalIgnoreCase)))
            {
                ghRepo = "";
                giteaHost = "git.victorybogdy.com";
                giteaOwnerRepo = "victory-bogdy/victory-bogdy";
            }
        }

        private static string StripDotGit(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;
        }

        private static void SetUpdateCache(string id, Dictionary<string, object> info)
        {
            lock (UpdateLock)
            {
                _updateCache[id] = info;
            }
        }

        public static void StartUpdateCheck(bool force)
        {
            lock (UpdateLock)
            {
                if (!force && (DateTime.Now - _lastUpdateCheck).TotalMinutes < 20) return;
                if (_checkingUpdates) return;
                _checkingUpdates = true;
            }
            Thread t = new Thread(new ThreadStart(delegate
            {
                try { CheckUpdates(force); }
                catch (Exception ex) { Log.Write("localmods.updates", ex.Message); }
                finally { _checkingUpdates = false; }
            }));
            t.IsBackground = true;
            t.Start();
        }

        public static Dictionary<string, object> CheckUpdates(bool force)
        {
            int checkedCount = 0;
            int updatesAvailable = 0;
            HashSet<string> resolvedByRepo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Dictionary<string, object> mod in List())
            {
                string id = Json.Str(Json.Opt(mod, "id"), "");
                string repo = Json.Str(Json.Opt(mod, "repo"), "");
                string repoUrl = Json.Str(Json.Opt(mod, "repoUrl"), "");
                string currentVer = Json.Str(Json.Opt(mod, "version"), "");
                string installMode = Json.Str(Json.Opt(mod, "installMode"), "");
                string repoSubpath = Json.Str(Json.Opt(mod, "repoSubpath"), "");
                string currentSha = Json.Str(Json.Opt(mod, "commitSha"), "");
                if (string.IsNullOrEmpty(id)) continue;
                if (id == Kziox.ModId)
                {
                    checkedCount++;
                    string kzLatest = Kziox.LatestVersion();
                    bool kzNewer = Kziox.IsNewer(kzLatest, currentVer);
                    if (kzNewer) updatesAvailable++;
                    SetUpdateCache(id, new Dictionary<string, object>
                    {
                        { "latestVersion", kzNewer ? kzLatest : currentVer }, { "updateAvailable", kzNewer },
                        { "updateState", kzNewer ? "update" : "ok" },
                        { "updateMessage", kzNewer ? "Nova versão: " + kzLatest : "Atualizado (" + currentVer + ")" }
                    });
                    continue;
                }
                if (string.IsNullOrEmpty(repo) && string.IsNullOrEmpty(repoUrl)) continue;

                checkedCount++;
                Dictionary<string, object> cacheEntry = new Dictionary<string, object>();
                try
                {
                    bool isBranchTracked = !string.IsNullOrEmpty(repoSubpath) ||
                                           string.Equals(installMode, "tree-package", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(installMode, "tree-folder", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(installMode, "blob", StringComparison.OrdinalIgnoreCase);
                    if (isBranchTracked && !string.IsNullOrEmpty(repoUrl))
                    {
                        GitResolvedMod gitLatest = ResolveGitSource(repoUrl, force);
                        if (!gitLatest.Ok || gitLatest.Kind == "monorepo")
                        {
                            cacheEntry["latestVersion"] = currentVer;
                            cacheEntry["updateAvailable"] = false;
                            cacheEntry["updateState"] = "error";
                            cacheEntry["updateMessage"] = !string.IsNullOrEmpty(gitLatest.Error) ? gitLatest.Error : "Não foi possível consultar atualizações.";
                            SetUpdateCache(id, cacheEntry);
                            continue;
                        }

                        resolvedByRepo.Add(id);
                        string latestVer = !string.IsNullOrEmpty(gitLatest.Version) ? gitLatest.Version : (!string.IsNullOrEmpty(gitLatest.CommitSha) ? ShortSha(gitLatest.CommitSha) : "");
                        bool verNewer = latestVer.Length > 0 && currentVer.Length > 0 && Updates.CompareTags(latestVer, currentVer) > 0;
                        bool shaChanged = !string.IsNullOrEmpty(gitLatest.CommitSha) && !string.IsNullOrEmpty(currentSha) &&
                                          !string.Equals(gitLatest.CommitSha, currentSha, StringComparison.OrdinalIgnoreCase);
                        bool branchAvailable = verNewer || shaChanged;
                        if (branchAvailable) updatesAvailable++;

                        cacheEntry["latestVersion"] = latestVer.Length > 0 ? latestVer : currentVer;
                        cacheEntry["updateAvailable"] = branchAvailable;
                        cacheEntry["updateState"] = branchAvailable ? "update" : "ok";
                        cacheEntry["updateAssetUrl"] = gitLatest.DownloadUrl ?? "";
                        cacheEntry["updateAssetName"] = gitLatest.AssetName ?? "";
                        cacheEntry["resolvedRepo"] = gitLatest.Repo ?? repo;
                        cacheEntry["updateMessage"] = branchAvailable
                            ? ("Nova revisão disponível: " + (latestVer.Length > 0 ? latestVer : ShortSha(gitLatest.CommitSha)))
                            : ("Atualizado" + (currentVer.Length > 0 ? " (" + currentVer + ")" : ""));
                        SetUpdateCache(id, cacheEntry);
                        continue;
                    }

                    Dictionary<string, object> release = Mods.LatestReleaseAny(repo, repoUrl, force);
                    if (release == null)
                    {
                        cacheEntry["latestVersion"] = "";
                        cacheEntry["updateAvailable"] = false;
                        cacheEntry["updateState"] = "error";
                        cacheEntry["updateMessage"] = "Não foi possível consultar atualizações.";
                        SetUpdateCache(id, cacheEntry);
                        continue;
                    }

                    resolvedByRepo.Add(id);
                    string tag = Json.Str(Json.Opt(release, "tag_name"), "");
                    Dictionary<string, object> best = Mods.SelectBestModAsset(release);
                    bool available = tag.Length > 0 && best != null &&
                                     (string.IsNullOrEmpty(currentVer) || Updates.CompareTags(tag, currentVer) > 0);
                    if (available) updatesAvailable++;

                    cacheEntry["latestVersion"] = tag;
                    cacheEntry["updateAvailable"] = available;
                    cacheEntry["updateState"] = available ? "update" : "ok";
                    cacheEntry["updateAssetUrl"] = best != null ? Json.Str(Json.Opt(best, "browser_download_url"), "") : "";
                    cacheEntry["updateAssetName"] = best != null ? Json.Str(Json.Opt(best, "name"), "") : "";
                    cacheEntry["resolvedRepo"] = Json.Str(Json.Opt(release, "resolvedRepo"), repo);
                    cacheEntry["updateMessage"] = available
                        ? ("Nova versão: " + tag + (currentVer.Length > 0 ? " (instalada: " + currentVer + ")" : ""))
                        : ("Atualizado (" + tag + ")");
                    SetUpdateCache(id, cacheEntry);
                }
                catch (Exception ex)
                {
                    cacheEntry["latestVersion"] = "";
                    cacheEntry["updateAvailable"] = false;
                    cacheEntry["updateState"] = "error";
                    cacheEntry["updateMessage"] = ex.Message;
                    SetUpdateCache(id, cacheEntry);
                }
            }

            try
            {
                Dictionary<string, object> smRes = SixMods.CheckInstalledUpdates();
                Dictionary<int, Dictionary<string, object>> smUpdateById = new Dictionary<int, Dictionary<string, object>>();
                foreach (Dictionary<string, object> u in Json.List(Json.Opt(smRes, "updates")))
                {
                    int rid = Json.Int(Json.Opt(u, "sixmodsId"), 0);
                    if (rid > 0) smUpdateById[rid] = u;
                }
                foreach (Dictionary<string, object> mod in List())
                {
                    int smId = Json.Int(Json.Opt(mod, "sixmodsId"), 0);
                    if (smId <= 0) continue;
                    string id = Json.Str(Json.Opt(mod, "id"), "");
                    if (string.IsNullOrEmpty(id)) continue;
                    if (resolvedByRepo.Contains(id)) continue;
                    checkedCount++;
                    string curVer = Json.Str(Json.Opt(mod, "version"), "");
                    Dictionary<string, object> upd;
                    if (smUpdateById.TryGetValue(smId, out upd))
                    {
                        updatesAvailable++;
                        string lat = Json.Str(Json.Opt(upd, "latestVersion"), "");
                        SetUpdateCache(id, new Dictionary<string, object>
                        {
                            { "latestVersion", lat.Length > 0 ? lat : "Nova versão" },
                            { "updateAvailable", true },
                            { "updateState", "update" },
                            { "updateAssetUrl", Json.Str(Json.Opt(upd, "url"), "") },
                            { "updateMessage", "Nova versão no GTA6-Mods.fr" }
                        });
                    }
                    else
                    {
                        SetUpdateCache(id, new Dictionary<string, object>
                        {
                            { "latestVersion", curVer.Length > 0 ? curVer : "Atual" },
                            { "updateAvailable", false },
                            { "updateState", "ok" },
                            { "updateMessage", "Atualizado" }
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("localmods.sixmods", ex.Message);
            }

            lock (UpdateLock)
            {
                _lastUpdateCheck = DateTime.Now;
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "checkedCount", checkedCount },
                { "updatesAvailable", updatesAvailable },
                { "mods", List() }
            };
        }

        public static Dictionary<string, object> UpdateMod(string id)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            if (!string.IsNullOrEmpty(id))
            {
                int colon = id.IndexOf(':');
                if (colon >= 0) id = id.Substring(colon + 1);
            }
            if (string.IsNullOrEmpty(id))
            {
                res["error"] = "ID do mod inválido.";
                return res;
            }

            try { Builds.RequireGameClosed(); }
            catch (IOException ex) { res["error"] = ex.Message; return res; }

            Dictionary<string, object> entry = null;
            foreach (Dictionary<string, object> m in List())
            {
                if (string.Equals(Json.Str(Json.Opt(m, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                {
                    entry = m;
                    break;
                }
            }
            if (entry == null)
            {
                res["error"] = "Mod não encontrado.";
                return res;
            }

            if (string.Equals(id, Kziox.ModId, StringComparison.OrdinalIgnoreCase)) return Kziox.InstallFromGitHub();
            int smId = Json.Int(Json.Opt(entry, "sixmodsId"), 0);
            string smTitle = Json.Str(Json.Opt(entry, "name"), id);
            string siteUrl = Json.Str(Json.Opt(entry, "siteUrl"), "");
            string repo = Json.Str(Json.Opt(entry, "repo"), "");
            string repoUrl = Json.Str(Json.Opt(entry, "repoUrl"), "");
            string existingMode = Json.Str(Json.Opt(entry, "installMode"), "");
            string existingSubpath = Json.Str(Json.Opt(entry, "repoSubpath"), "");

            if (string.IsNullOrEmpty(repo) && string.IsNullOrEmpty(repoUrl))
            {
                if (smId > 0)
                    return SixMods.OpenInstallWindow(smId, smTitle, siteUrl);
                res["error"] = "Este mod local não possui repositório vinculado para atualização.";
                return res;
            }

            GitResolvedMod gitTarget = null;
            bool forceGitPath = !string.IsNullOrEmpty(existingSubpath) ||
                                string.Equals(existingMode, "tree-package", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(existingMode, "tree-folder", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(existingMode, "blob", StringComparison.OrdinalIgnoreCase);

            Dictionary<string, object> release = null;
            Dictionary<string, object> best = null;
            if (!forceGitPath)
            {
                release = Mods.LatestReleaseAny(repo, repoUrl, false);
                best = Mods.SelectBestModAsset(release);
                if (release == null || best == null)
                {
                    release = Mods.LatestReleaseAny(repo, repoUrl, true);
                    best = Mods.SelectBestModAsset(release);
                }
            }

            if (release == null || best == null)
            {
                string lookupUrl = !string.IsNullOrEmpty(repoUrl) ? repoUrl : (repo.IndexOf('.') > 0 ? "https://" + repo : "https://github.com/" + repo);
                gitTarget = ResolveGitSource(lookupUrl, true);
                if (gitTarget == null || !gitTarget.Ok || gitTarget.Kind == "monorepo" || string.IsNullOrEmpty(gitTarget.DownloadUrl))
                {
                    if (smId > 0)
                        return SixMods.OpenInstallWindow(smId, smTitle, siteUrl);
                    res["error"] = gitTarget != null && !string.IsNullOrEmpty(gitTarget.Error)
                        ? gitTarget.Error
                        : "Nenhum pacote compatível encontrado no repositório.";
                    return res;
                }
            }

            string tag = gitTarget != null
                ? (!string.IsNullOrEmpty(gitTarget.Version) ? gitTarget.Version : "latest")
                : Json.Str(Json.Opt(release, "tag_name"), "");
            string assetUrl = gitTarget != null ? gitTarget.DownloadUrl : Json.Str(Json.Opt(best, "browser_download_url"), "");
            string assetName = gitTarget != null ? gitTarget.AssetName : Json.Str(Json.Opt(best, "name"), id + ".zip");
            string modDir = Json.Str(Json.Opt(entry, "path"), "");
            string modName = Json.Str(Json.Opt(entry, "name"), id);
            string resolvedRepo = gitTarget != null ? gitTarget.Repo : Json.Str(Json.Opt(release, "resolvedRepo"), repo);
            string origin = Json.Str(Json.Opt(entry, "origin"), "local");

            string safeAsset = Regex.Replace(Path.GetFileName(assetName), @"[^A-Za-z0-9._-]", "_");
            if (safeAsset.Length == 0) safeAsset = id + ".zip";
            string archive = Path.Combine(Paths.Ensure(Paths.Cache), "upd-" + Catalog.Slug(id) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-" + safeAsset);
            DownloadJob job = Downloads.Start("Atualizar " + modName + " (" + tag + ")", assetUrl, archive, "mod");
            if (!string.Equals(job.DestPath, archive, StringComparison.OrdinalIgnoreCase))
            {
                res["ok"] = true;
                res["id"] = id;
                res["version"] = tag;
                res["jobId"] = job.Id;
                res["message"] = "Atualização de '" + modName + "' já está em andamento…";
                return res;
            }

            SetUpdateCache(id, new Dictionary<string, object>
            {
                { "latestVersion", tag },
                { "updateAvailable", true },
                { "updateState", "downloading" },
                { "updateMessage", "Baixando " + tag + "…" }
            });

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    while (job.Status == "queued" || job.Status == "downloading") Thread.Sleep(350);
                    if (job.Status != "done")
                    {
                        SetUpdateCache(id, new Dictionary<string, object>
                        {
                            { "latestVersion", tag },
                            { "updateAvailable", true },
                            { "updateState", "error" },
                            { "updateMessage", "Falha no download: " + job.Error }
                        });
                        return;
                    }

                    lock (Updates.FilesLock)
                    {
                        string payload = Path.Combine(modDir, "payload");
                        if (Directory.Exists(payload))
                        {
                            string backupDir = Path.Combine(
                                Paths.Ensure(Path.Combine(Paths.Backups, "mods-updated")),
                                id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                            Paths.Ensure(backupDir);
                            Net.CopyDirectory(payload, backupDir);
                            Directory.Delete(payload, true);
                        }
                        Paths.Ensure(payload);

                        ExtractDownloadedModPayload(archive, safeAsset, payload, gitTarget);

                        string manifestPath = Path.Combine(modDir, "mod.json");
                        Dictionary<string, object> manifest = ReadManifest(manifestPath);
                        manifest["name"] = modName;
                        manifest["description"] = Json.Str(Json.Opt(manifest, "description"), Json.Str(Json.Opt(entry, "description"), ""));
                        manifest["source"] = Json.Str(Json.Opt(manifest, "source"), Json.Str(Json.Opt(entry, "source"), gitTarget != null ? gitTarget.Provider : "GitHub"));
                        manifest["repo"] = resolvedRepo;
                        if (repoUrl.Length > 0) manifest["repoUrl"] = repoUrl;
                        if (gitTarget != null)
                        {
                            if (!string.IsNullOrEmpty(gitTarget.Branch)) manifest["repoBranch"] = gitTarget.Branch;
                            if (!string.IsNullOrEmpty(gitTarget.Subpath)) manifest["repoSubpath"] = gitTarget.Subpath;
                            if (!string.IsNullOrEmpty(gitTarget.InstallMode)) manifest["installMode"] = gitTarget.InstallMode;
                            if (!string.IsNullOrEmpty(gitTarget.CommitSha)) manifest["commitSha"] = gitTarget.CommitSha;
                            if (!string.IsNullOrEmpty(gitTarget.PackagePath)) manifest["packagePath"] = gitTarget.PackagePath;
                        }
                        manifest["version"] = tag;
                        manifest["category"] = Json.Str(Json.Opt(manifest, "category"), Json.Str(Json.Opt(entry, "category"), "local"));
                        manifest["origin"] = origin;
                        manifest["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                        File.WriteAllText(manifestPath, Json.Serialize(manifest), new UTF8Encoding(false));

                        if (string.Equals(origin, "catalogo", StringComparison.OrdinalIgnoreCase))
                        {
                            List<Dictionary<string, object>> installed = Mods.Installed();
                            foreach (Dictionary<string, object> item in installed)
                            {
                                if (string.Equals(Json.Str(Json.Opt(item, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                                {
                                    item["version"] = tag;
                                    item["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                                    break;
                                }
                            }
                            Paths.Ensure(Paths.State);
                            File.WriteAllText(Paths.InstalledModsFile, Json.Serialize(installed), new UTF8Encoding(false));
                        }

                        SetUpdateCache(id, new Dictionary<string, object>
                        {
                            { "latestVersion", tag },
                            { "updateAvailable", false },
                            { "updateState", "ok" },
                            { "updateMessage", "Atualizado (" + tag + ")" }
                        });

                        LiveSync.SyncModsToAllBuilds("update");
                        LiveSync.Bump("mods", "Mod '" + modName + "' atualizado para " + tag);
                    }
                }
                catch (Exception ex)
                {
                    SetUpdateCache(id, new Dictionary<string, object>
                    {
                        { "latestVersion", tag },
                        { "updateAvailable", true },
                        { "updateState", "error" },
                        { "updateMessage", ex.Message }
                    });
                    Log.Write("localmods.update", id + " -> " + ex.Message);
                }
                finally
                {
                    try { if (File.Exists(archive)) File.Delete(archive); } catch { }
                }
            });

            res["ok"] = true;
            res["id"] = id;
            res["version"] = tag;
            res["jobId"] = job.Id;
            res["message"] = "Atualizando '" + modName + "' para " + tag + "…";
            return res;
        }

        public static Dictionary<string, object> UpdateAll()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try { Builds.RequireGameClosed(); }
            catch (IOException ex) { res["error"] = ex.Message; return res; }

            DateTime lastCheck;
            lock (UpdateLock) { lastCheck = _lastUpdateCheck; }
            if (lastCheck == DateTime.MinValue)
                CheckUpdates(false);

            List<Dictionary<string, object>> currentList = List();
            int started = 0;
            int failed = 0;
            int manualOnly = 0;
            List<string> updatedIds = new List<string>();
            List<string> errors = new List<string>();

            foreach (Dictionary<string, object> mod in currentList)
            {
                if (!Json.Bool(Json.Opt(mod, "updateAvailable"), false)) continue;
                if (string.Equals(Json.Str(Json.Opt(mod, "updateState"), ""), "downloading", StringComparison.OrdinalIgnoreCase))
                    continue;

                string id = Json.Str(Json.Opt(mod, "id"), "");
                string name = Json.Str(Json.Opt(mod, "name"), id);
                string repo = Json.Str(Json.Opt(mod, "repo"), "");
                string repoUrl = Json.Str(Json.Opt(mod, "repoUrl"), "");
                int smId = Json.Int(Json.Opt(mod, "sixmodsId"), 0);

                if (string.IsNullOrEmpty(repo) && string.IsNullOrEmpty(repoUrl) && smId > 0)
                {
                    manualOnly++;
                    continue;
                }

                Dictionary<string, object> r = UpdateMod(id);
                if (Json.Bool(Json.Opt(r, "ok"), false))
                {
                    started++;
                    updatedIds.Add(id);
                }
                else
                {
                    failed++;
                    string err = Json.Str(Json.Opt(r, "error"), "Falha desconhecida");
                    errors.Add(name + ": " + err);
                }
            }

            string msg;
            if (started == 0 && failed == 0 && manualOnly == 0)
                msg = "Todos os mods já estão atualizados!";
            else if (started == 0 && failed == 0 && manualOnly > 0)
                msg = manualOnly + " mod(s) do GTA6-Mods.fr precisam ser atualizados individualmente pela página do mod.";
            else if (started > 0)
            {
                msg = "Atualizando " + started + " mod(s) em segundo plano…";
                if (failed > 0) msg += " (" + failed + " erro(s))";
                if (manualOnly > 0) msg += " (" + manualOnly + " manual(is) do GTA6-Mods.fr)";
            }
            else
                msg = "Falha ao iniciar atualização dos mods (" + string.Join("; ", errors.ToArray()) + ")";

            res["ok"] = started > 0 || failed == 0;
            res["started"] = started;
            res["failed"] = failed;
            res["manualOnly"] = manualOnly;
            res["updatedIds"] = updatedIds.ToArray();
            res["errors"] = errors.ToArray();
            res["message"] = msg;
            if (failed > 0 && started == 0) res["error"] = msg;
            res["mods"] = List();
            return res;
        }

        private static bool IsArchivePath(string pathOrName)
        {
            if (string.IsNullOrEmpty(pathOrName)) return false;
            string low = pathOrName.ToLowerInvariant();
            return low.EndsWith(".zip", StringComparison.Ordinal) ||
                   low.EndsWith(".7z", StringComparison.Ordinal) ||
                   low.EndsWith(".rar", StringComparison.Ordinal) ||
                   low.EndsWith(".tgz", StringComparison.Ordinal) ||
                   low.EndsWith(".tar.gz", StringComparison.Ordinal);
        }

        private static bool IsDirectModAssetName(string pathOrName)
        {
            if (IsArchivePath(pathOrName)) return true;
            if (string.IsNullOrEmpty(pathOrName)) return false;
            string low = pathOrName.ToLowerInvariant();
            return low.EndsWith(".asi", StringComparison.Ordinal) ||
                   low.EndsWith(".dll", StringComparison.Ordinal) ||
                   low.EndsWith(".luau", StringComparison.Ordinal) ||
                   low.EndsWith(".lua", StringComparison.Ordinal);
        }

        private static string NormalizeInputUrl(string raw)
        {
            string u = (raw ?? "").Trim().Trim('"', '\'');
            if (u.Length == 0) return "";
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string low = u.ToLowerInvariant();
                if (low.StartsWith("github.com/") || low.StartsWith("www.github.com/") ||
                    low.StartsWith("gitlab.com/") || low.StartsWith("codeberg.org/") ||
                    low.StartsWith("raw.githubusercontent.com/") || low.StartsWith("git."))
                {
                    u = "https://" + u;
                }
            }
            return u;
        }

        private static string StripUrlQueryFragment(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            int hash = url.IndexOf('#');
            if (hash >= 0) url = url.Substring(0, hash);
            int q = url.IndexOf('?');
            if (q >= 0) url = url.Substring(0, q);
            return url;
        }

        private static string EncodeUrlPath(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return "";
            string[] segs = relPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++)
                segs[i] = Uri.EscapeDataString(Uri.UnescapeDataString(segs[i]));
            return string.Join("/", segs);
        }

        private static string ShortSha(string sha)
        {
            if (string.IsNullOrEmpty(sha)) return "";
            return sha.Length > 7 ? sha.Substring(0, 7) : sha;
        }

        private static string CachedGitGet(string url, int timeoutMs, bool force)
        {
            if (string.IsNullOrEmpty(url)) return null;
            lock (GitCacheLock)
            {
                CachedGitEntry entry;
                if (!force && GitApiCache.TryGetValue(url, out entry))
                {
                    if ((DateTime.UtcNow - entry.CachedAtUtc).TotalMinutes < 10)
                        return entry.Raw;
                }
            }
            string raw = Net.Get(url, timeoutMs);
            if (!string.IsNullOrEmpty(raw))
            {
                lock (GitCacheLock)
                {
                    if (GitApiCache.Count > 60) GitApiCache.Clear();
                    GitApiCache[url] = new CachedGitEntry { CachedAtUtc = DateTime.UtcNow, Raw = raw };
                }
            }
            return raw;
        }

        private static string ExtractVersionFromText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            Match m = Regex.Match(text, @"(?:^|[^0-9])(v?\d+(?:\.\d+){1,3})(?:[^0-9]|$)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            string v = m.Groups[1].Value;
            return v.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? v : ("v" + v);
        }

        private static string ExtractReadmeSummary(string rawUrl)
        {
            try
            {
                string md = CachedGitGet(rawUrl, 5000, false);
                if (string.IsNullOrEmpty(md)) return "";
                string[] lines = md.Replace("\r\n", "\n").Split('\n');
                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (line.Length < 12) continue;
                    if (line.StartsWith("#") || line.StartsWith("!") || line.StartsWith("[!") ||
                        line.StartsWith(">") || line.StartsWith("---") || line.StartsWith("```") ||
                        line.StartsWith("|") || line.StartsWith("<"))
                        continue;
                    line = Regex.Replace(line, @"!\[[^\]]*\]\([^\)]*\)", "");
                    line = Regex.Replace(line, @"\[([^\]]+)\]\([^\)]+\)", "$1");
                    line = line.Replace("**", "").Replace("`", "").Trim();
                    if (line.Length < 12) continue;
                    return line.Length > 180 ? (line.Substring(0, 177) + "…") : line;
                }
            }
            catch { }
            return "";
        }

        private static bool IsDevOrDocSegment(string lowerRel)
        {
            if (string.IsNullOrEmpty(lowerRel)) return false;
            string p = "/" + lowerRel.Trim('/') + "/";
            return p.Contains("/tests/") || p.Contains("/test/") || p.Contains("/examples/") ||
                   p.Contains("/example/") || p.Contains("/third_party/") || p.Contains("/converter/") ||
                   p.Contains("/tools/") || p.Contains("/docs/") || p.Contains("/doc/") ||
                   p.Contains("/build/") || p.Contains("/licenses/") || p.Contains("/.git/") ||
                   p.Contains("/.github/") || p.Contains("/sdk/") || p.Contains("/.vscode/");
        }

        private static List<Dictionary<string, object>> FetchGitHubTreeBlobs(string ghRepo, string branch, bool force)
        {
            string url = "https://api.github.com/repos/" + ghRepo + "/git/trees/" + Uri.EscapeDataString(branch) + "?recursive=1";
            string raw = CachedGitGet(url, 15000, force);
            if (string.IsNullOrEmpty(raw)) return null;
            Dictionary<string, object> obj = Json.Obj(Json.Parse(raw));
            List<Dictionary<string, object>> tree = Json.List(Json.Opt(obj, "tree"));
            return tree.Count > 0 ? tree : null;
        }

        private static string FetchGitHubLatestCommitSha(string ghRepo, string branch, string subpath, bool force)
        {
            try
            {
                string url = "https://api.github.com/repos/" + ghRepo + "/commits?sha=" + Uri.EscapeDataString(branch) + "&per_page=1";
                if (!string.IsNullOrEmpty(subpath))
                    url += "&path=" + Uri.EscapeDataString(subpath);
                string raw = CachedGitGet(url, 8000, force);
                if (string.IsNullOrEmpty(raw)) return "";
                List<Dictionary<string, object>> arr = Json.List(Json.Parse(raw));
                if (arr.Count > 0)
                    return Json.Str(Json.Opt(arr[0], "sha"), "");
            }
            catch { }
            return "";
        }

        private static Dictionary<string, object> PickBestTreeArchive(List<Dictionary<string, object>> scopedBlobs, string subpath)
        {
            string prefix = string.IsNullOrEmpty(subpath) ? "" : (subpath.Trim('/') + "/");
            Dictionary<string, object> bestBlob = null;
            int bestScore = -1;
            string bestVer = "";

            foreach (Dictionary<string, object> b in scopedBlobs)
            {
                string path = Json.Str(Json.Opt(b, "path"), "");
                string rel = prefix.Length > 0 && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? path.Substring(prefix.Length)
                    : path;
                string lowerRel = rel.ToLowerInvariant();
                string file = Path.GetFileName(lowerRel);
                if (file.Length == 0) continue;
                if (!file.EndsWith(".zip") && !file.EndsWith(".7z") && !file.EndsWith(".rar")) continue;
                if (file.Contains("source") || file.Contains("linux") || file.Contains("-sdk") || file.Contains("build-assets")) continue;
                if (IsDevOrDocSegment(lowerRel) && !lowerRel.StartsWith("dist/", StringComparison.Ordinal) && !lowerRel.StartsWith("releases/", StringComparison.Ordinal))
                    continue;

                int score = 0;
                if (file.EndsWith(".zip")) score += 300;
                else if (file.EndsWith(".7z")) score += 200;
                else if (file.EndsWith(".rar")) score += 100;

                if (lowerRel.StartsWith("dist/", StringComparison.Ordinal) || lowerRel.StartsWith("release/", StringComparison.Ordinal) || lowerRel.StartsWith("releases/", StringComparison.Ordinal))
                    score += 50;
                else if (!lowerRel.Contains("/"))
                    score += 40;

                string ver = ExtractVersionFromText(file);
                bool better = bestBlob == null || score > bestScore;
                if (!better && score == bestScore && ver.Length > 0 && bestVer.Length > 0)
                    better = Updates.CompareTags(ver, bestVer) > 0;
                else if (!better && score == bestScore && ver.Length > 0 && bestVer.Length == 0)
                    better = true;

                if (better)
                {
                    bestBlob = b;
                    bestScore = score;
                    bestVer = ver;
                }
            }
            return bestBlob;
        }

        private static bool HasInstallableModBlob(List<Dictionary<string, object>> scopedBlobs, string subpath)
        {
            string prefix = string.IsNullOrEmpty(subpath) ? "" : (subpath.Trim('/') + "/");
            foreach (Dictionary<string, object> b in scopedBlobs)
            {
                string path = Json.Str(Json.Opt(b, "path"), "");
                string rel = prefix.Length > 0 && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? path.Substring(prefix.Length)
                    : path;
                string lowerRel = rel.ToLowerInvariant();
                if (IsDevOrDocSegment(lowerRel)) continue;
                if (lowerRel.StartsWith("plugins/") || lowerRel.StartsWith("scripts/") ||
                    lowerRel.StartsWith("mods/") || lowerRel.StartsWith("bin/"))
                    return true;
                if (IsDirectModAssetName(lowerRel))
                    return true;
            }
            return false;
        }

        private static List<string> DetectContentBadges(List<Dictionary<string, object>> scopedBlobs, string subpath, string installMode)
        {
            List<string> badges = new List<string>();
            string prefix = string.IsNullOrEmpty(subpath) ? "" : (subpath.Trim('/') + "/");
            bool hasPlugins = false, hasScripts = false, hasMods = false, hasAsi = false, hasZip = false;

            foreach (Dictionary<string, object> b in scopedBlobs)
            {
                string path = Json.Str(Json.Opt(b, "path"), "");
                string rel = prefix.Length > 0 && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? path.Substring(prefix.Length)
                    : path;
                string lowerRel = rel.ToLowerInvariant();
                if (IsDevOrDocSegment(lowerRel)) continue;
                if (lowerRel.StartsWith("plugins/") || lowerRel.Contains("/plugins/")) hasPlugins = true;
                if (lowerRel.StartsWith("scripts/") || lowerRel.Contains("/scripts/") || lowerRel.EndsWith(".luau") || lowerRel.EndsWith(".lua")) hasScripts = true;
                if (lowerRel.StartsWith("mods/") || lowerRel.Contains("/mods/")) hasMods = true;
                if (lowerRel.EndsWith(".asi") || lowerRel.EndsWith(".dll")) hasAsi = true;
                if (lowerRel.EndsWith(".zip") || lowerRel.EndsWith(".7z") || lowerRel.EndsWith(".rar")) hasZip = true;
            }

            if (hasPlugins || hasAsi) badges.Add("Plugins (.asi / .dll)");
            if (hasScripts) badges.Add("Scripts (.luau)");
            if (hasMods) badges.Add("Mods / Stream");
            if (hasZip || installMode == "release" || installMode == "tree-package") badges.Add("Pacote .zip");
            return badges;
        }

        private static GitResolvedMod ResolveGitHubSubpath(string ghRepo, string branch, string subpath, string repoDesc, bool force)
        {
            GitResolvedMod res = new GitResolvedMod();
            res.Provider = "GitHub";
            res.Repo = ghRepo;
            res.Branch = branch;
            res.Subpath = subpath;
            res.RepoUrl = string.IsNullOrEmpty(subpath)
                ? ("https://github.com/" + ghRepo)
                : ("https://github.com/" + ghRepo + "/tree/" + Uri.EscapeDataString(branch) + "/" + subpath);

            string leaf = string.IsNullOrEmpty(subpath)
                ? ghRepo.Split('/')[1]
                : Path.GetFileName(subpath.TrimEnd('/'));
            res.SuggestedName = CleanName(leaf);
            res.SuggestedId = Catalog.Slug(leaf);
            if (res.SuggestedId.Length == 0) res.SuggestedId = "external-mod";

            List<Dictionary<string, object>> tree = FetchGitHubTreeBlobs(ghRepo, branch, force);
            string commitSha = FetchGitHubLatestCommitSha(ghRepo, branch, subpath, force);
            res.CommitSha = commitSha;

            if (tree != null)
            {
                string prefix = string.IsNullOrEmpty(subpath) ? "" : (subpath.Trim('/') + "/");
                List<Dictionary<string, object>> scoped = new List<Dictionary<string, object>>();
                foreach (Dictionary<string, object> item in tree)
                {
                    if (!string.Equals(Json.Str(Json.Opt(item, "type"), ""), "blob", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = Json.Str(Json.Opt(item, "path"), "");
                    if (prefix.Length == 0 || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        scoped.Add(item);
                }

                if (scoped.Count == 0 && !string.IsNullOrEmpty(subpath))
                {
                    res.Ok = false;
                    res.Error = "A pasta '" + subpath + "' não foi encontrada na branch '" + branch + "' de " + ghRepo + ".";
                    return res;
                }

                Dictionary<string, object> bestPkg = PickBestTreeArchive(scoped, subpath);
                if (bestPkg != null)
                {
                    string pkgPath = Json.Str(Json.Opt(bestPkg, "path"), "");
                    long pkgSize = 0;
                    long.TryParse(Json.Str(Json.Opt(bestPkg, "size"), "0"), out pkgSize);
                    string pkgFile = Path.GetFileName(pkgPath);
                    string ver = ExtractVersionFromText(pkgFile);

                    res.Ok = true;
                    res.InstallMode = "tree-package";
                    res.PackagePath = pkgPath;
                    res.AssetName = pkgFile;
                    res.AssetSize = pkgSize;
                    res.DownloadUrl = "https://raw.githubusercontent.com/" + ghRepo + "/" + Uri.EscapeDataString(branch) + "/" + EncodeUrlPath(pkgPath);
                    res.Version = ver.Length > 0 ? ver : (commitSha.Length > 0 ? ShortSha(commitSha) : branch);
                    res.Badges = DetectContentBadges(scoped, subpath, res.InstallMode);
                    if (!res.Badges.Contains("Atualização automática")) res.Badges.Add("Atualização automática");
                }
                else if (HasInstallableModBlob(scoped, subpath))
                {
                    res.Ok = true;
                    res.InstallMode = "tree-folder";
                    res.ExtractSubpath = subpath;
                    res.AssetName = res.SuggestedId + ".zip";
                    res.DownloadUrl = "https://github.com/" + ghRepo + "/archive/refs/heads/" + Uri.EscapeDataString(branch) + ".zip";
                    res.Version = commitSha.Length > 0 ? ShortSha(commitSha) : branch;
                    res.Badges = DetectContentBadges(scoped, subpath, res.InstallMode);
                    res.Badges.Add("Atualização automática");
                }
                else
                {
                    res.Ok = false;
                    res.Error = "Nenhum arquivo instalável (.zip, .asi, .dll ou scripts .luau) encontrado nessa pasta.";
                    return res;
                }
            }
            else
            {
                // Rate-limited fallback: download branch zipball and extract subpath
                res.Ok = true;
                res.InstallMode = "tree-folder";
                res.ExtractSubpath = subpath;
                res.AssetName = res.SuggestedId + ".zip";
                res.DownloadUrl = "https://github.com/" + ghRepo + "/archive/refs/heads/" + Uri.EscapeDataString(branch) + ".zip";
                res.Version = commitSha.Length > 0 ? ShortSha(commitSha) : branch;
                res.Badges.Add("Pasta do repositório");
                res.Badges.Add("Atualização automática");
            }

            string readmeUrl = "https://raw.githubusercontent.com/" + ghRepo + "/" + Uri.EscapeDataString(branch) + "/" +
                               (string.IsNullOrEmpty(subpath) ? "README.md" : (EncodeUrlPath(subpath) + "/README.md"));
            string readmeDesc = ExtractReadmeSummary(readmeUrl);
            res.Description = readmeDesc.Length > 0 ? readmeDesc : (repoDesc ?? "");
            return res;
        }

        private static GitResolvedMod ResolveGitHubMonorepoOrRoot(string ghRepo, string inputUrl, bool force)
        {
            Dictionary<string, object> repoMeta = null;
            string metaRaw = CachedGitGet("https://api.github.com/repos/" + ghRepo, 12000, force);
            if (!string.IsNullOrEmpty(metaRaw))
                repoMeta = Json.Obj(Json.Parse(metaRaw));

            string defaultBranch = Json.Str(Json.Opt(repoMeta, "default_branch"), "");
            if (string.IsNullOrEmpty(defaultBranch)) defaultBranch = "main";
            string repoDesc = Json.Str(Json.Opt(repoMeta, "description"), "");

            // 1. Check Releases first (unless the repository clearly has none or rate-limited)
            Dictionary<string, object> rel = Mods.LatestReleaseAny(ghRepo, inputUrl, force);
            Dictionary<string, object> relBest = Mods.SelectBestModAsset(rel);
            if (rel != null && relBest != null)
            {
                string tag = Json.Str(Json.Opt(rel, "tag_name"), "latest");
                string leaf = ghRepo.Split('/')[1];
                GitResolvedMod r = new GitResolvedMod();
                r.Ok = true;
                r.Kind = "single";
                r.InstallMode = "release";
                r.Provider = "GitHub";
                r.Repo = ghRepo;
                r.RepoUrl = "https://github.com/" + ghRepo;
                r.Branch = defaultBranch;
                r.Version = tag;
                r.SuggestedName = CleanName(leaf);
                r.SuggestedId = Catalog.Slug(leaf);
                r.Description = repoDesc;
                r.DownloadUrl = Json.Str(Json.Opt(relBest, "browser_download_url"), "");
                r.AssetName = Json.Str(Json.Opt(relBest, "name"), r.SuggestedId + ".zip");
                long sz = 0;
                long.TryParse(Json.Str(Json.Opt(relBest, "size"), "0"), out sz);
                r.AssetSize = sz;
                r.Badges.Add("Release GitHub");
                r.Badges.Add("Atualização automática");
                return r;
            }

            // 2. Inspect git tree for single-mod root vs multi-mod monorepo
            List<Dictionary<string, object>> tree = FetchGitHubTreeBlobs(ghRepo, defaultBranch, force);
            if (tree == null && !string.Equals(defaultBranch, "master", StringComparison.OrdinalIgnoreCase))
            {
                List<Dictionary<string, object>> masterTree = FetchGitHubTreeBlobs(ghRepo, "master", force);
                if (masterTree != null)
                {
                    defaultBranch = "master";
                    tree = masterTree;
                }
            }

            if (tree != null)
            {
                bool rootHasRuntime = false;
                Dictionary<string, List<Dictionary<string, object>>> dirBuckets = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);

                foreach (Dictionary<string, object> item in tree)
                {
                    if (!string.Equals(Json.Str(Json.Opt(item, "type"), ""), "blob", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = Json.Str(Json.Opt(item, "path"), "");
                    string lower = path.ToLowerInvariant();
                    int slash = path.IndexOf('/');
                    if (slash < 0)
                    {
                        if (IsDirectModAssetName(lower) && !lower.Contains("source")) rootHasRuntime = true;
                        continue;
                    }

                    string topDir = path.Substring(0, slash);
                    string lowerTop = topDir.ToLowerInvariant();
                    if (lowerTop == "plugins" || lowerTop == "scripts" || lowerTop == "mods" || lowerTop == "bin" || lowerTop == "dist")
                    {
                        if (!lower.Contains("source") && !IsDevOrDocSegment(lower)) rootHasRuntime = true;
                    }
                    if (lowerTop.StartsWith(".") || lowerTop == "docs" || lowerTop == "tools" || lowerTop == "tests" ||
                        lowerTop == "src" || lowerTop == "examples" || lowerTop == "third_party" || lowerTop == "assets" ||
                        lowerTop == "plugins" || lowerTop == "scripts" || lowerTop == "mods" || lowerTop == "bin" || lowerTop == "dist")
                        continue;

                    List<Dictionary<string, object>> list;
                    if (!dirBuckets.TryGetValue(topDir, out list))
                    {
                        list = new List<Dictionary<string, object>>();
                        dirBuckets[topDir] = list;
                    }
                    list.Add(item);
                }

                List<Dictionary<string, object>> submods = new List<Dictionary<string, object>>();
                foreach (KeyValuePair<string, List<Dictionary<string, object>>> kv in dirBuckets)
                {
                    Dictionary<string, object> bestPkg = PickBestTreeArchive(kv.Value, kv.Key);
                    bool hasFiles = bestPkg != null || HasInstallableModBlob(kv.Value, kv.Key);
                    if (!hasFiles) continue;

                    string pkgName = bestPkg != null ? Path.GetFileName(Json.Str(Json.Opt(bestPkg, "path"), "")) : (kv.Key + " (arquivos)");
                    long pkgSize = 0;
                    if (bestPkg != null) long.TryParse(Json.Str(Json.Opt(bestPkg, "size"), "0"), out pkgSize);
                    string ver = bestPkg != null ? ExtractVersionFromText(pkgName) : "";

                    Dictionary<string, object> sub = new Dictionary<string, object>();
                    sub["name"] = CleanName(kv.Key);
                    sub["subpath"] = kv.Key;
                    sub["url"] = "https://github.com/" + ghRepo + "/tree/" + Uri.EscapeDataString(defaultBranch) + "/" + kv.Key;
                    sub["packageName"] = pkgName;
                    sub["size"] = pkgSize;
                    sub["version"] = ver;
                    sub["badges"] = DetectContentBadges(kv.Value, kv.Key, bestPkg != null ? "tree-package" : "tree-folder").ToArray();
                    submods.Add(sub);
                }

                if (!rootHasRuntime && submods.Count >= 2)
                {
                    GitResolvedMod mono = new GitResolvedMod();
                    mono.Ok = true;
                    mono.Kind = "monorepo";
                    mono.Provider = "GitHub";
                    mono.Repo = ghRepo;
                    mono.RepoUrl = "https://github.com/" + ghRepo;
                    mono.Branch = defaultBranch;
                    mono.SuggestedName = CleanName(ghRepo.Split('/')[1]);
                    mono.Description = repoDesc;
                    mono.Submods = submods;
                    return mono;
                }

                if (!rootHasRuntime && submods.Count == 1)
                    return ResolveGitHubSubpath(ghRepo, defaultBranch, Json.Str(Json.Opt(submods[0], "subpath"), ""), repoDesc, force);

                if (rootHasRuntime)
                    return ResolveGitHubSubpath(ghRepo, defaultBranch, "", repoDesc, force);

                GitResolvedMod empty = new GitResolvedMod();
                empty.Ok = false;
                empty.Error = "Nenhum pacote (.zip/.asi/.dll) ou script (.luau) de GTA VI foi encontrado nesse repositório.";
                return empty;
            }

            // Fallback when rate-limited on root URL
            string rootLeaf = ghRepo.Split('/')[1];
            GitResolvedMod fb = new GitResolvedMod();
            fb.Ok = true;
            fb.Kind = "single";
            fb.InstallMode = "tree-folder";
            fb.Provider = "GitHub";
            fb.Repo = ghRepo;
            fb.RepoUrl = "https://github.com/" + ghRepo;
            fb.Branch = defaultBranch;
            fb.AssetName = Catalog.Slug(rootLeaf) + ".zip";
            fb.DownloadUrl = "https://github.com/" + ghRepo + "/archive/refs/heads/" + Uri.EscapeDataString(defaultBranch) + ".zip";
            fb.Version = defaultBranch;
            fb.SuggestedName = CleanName(rootLeaf);
            fb.SuggestedId = Catalog.Slug(rootLeaf);
            fb.Description = repoDesc;
            fb.Badges.Add("Branch " + defaultBranch);
            return fb;
        }

        private static GitResolvedMod ResolveGitSource(string rawUrl, bool force)
        {
            GitResolvedMod err = new GitResolvedMod();
            string cleanUrl = NormalizeInputUrl(rawUrl);
            if (!cleanUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !cleanUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                err.Error = "Informe uma URL válida começando com http:// ou https://.";
                return err;
            }

            Uri uri;
            if (!Uri.TryCreate(cleanUrl, UriKind.Absolute, out uri))
            {
                err.Error = "URL inválida.";
                return err;
            }

            string host = (uri.Host ?? "").ToLowerInvariant();
            string noQuery = StripUrlQueryFragment(cleanUrl);
            string[] parts = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

            // 1. Direct download links (raw.githubusercontent, /releases/download/, /raw/branch/, /-/raw/, or file extensions)
            bool isWebBlobOrSrc = (host == "github.com" || host == "www.github.com") && parts.Length >= 4 &&
                                  (string.Equals(parts[2], "blob", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(parts[2], "tree", StringComparison.OrdinalIgnoreCase));
            bool isGiteaWebFile = parts.Length >= 4 && string.Equals(parts[2], "src", StringComparison.OrdinalIgnoreCase);
            bool isGitLabWebFile = host.Contains("gitlab") && parts.Length >= 5 &&
                                   (string.Equals(parts[2], "-", StringComparison.OrdinalIgnoreCase) &&
                                    (string.Equals(parts[3], "blob", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(parts[3], "tree", StringComparison.OrdinalIgnoreCase)));

            bool isExplicitRaw = host == "raw.githubusercontent.com" ||
                                 noQuery.IndexOf("/releases/download/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 noQuery.IndexOf("/raw/branch/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 noQuery.IndexOf("/-/raw/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 noQuery.IndexOf("/archive/", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isWebBlobOrSrc && !isGiteaWebFile && !isGitLabWebFile &&
                (isExplicitRaw || IsDirectModAssetName(uri.AbsolutePath)))
            {
                GitResolvedMod direct = new GitResolvedMod();
                direct.Ok = true;
                direct.Kind = "single";
                direct.InstallMode = "direct";
                direct.DownloadUrl = cleanUrl;
                direct.AssetName = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
                if (string.IsNullOrEmpty(direct.AssetName)) direct.AssetName = "mod-download.zip";

                if (host == "raw.githubusercontent.com" && parts.Length >= 4)
                {
                    direct.Provider = "GitHub";
                    direct.Repo = parts[0] + "/" + parts[1];
                    direct.Branch = Uri.UnescapeDataString(parts[2]);
                    string sub = string.Join("/", parts, 3, parts.Length - 3);
                    string dir = Path.GetDirectoryName(sub.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                    dir = dir.Replace('\\', '/').Trim('/');
                    if (dir.EndsWith("/dist", StringComparison.OrdinalIgnoreCase) || string.Equals(dir, "dist", StringComparison.OrdinalIgnoreCase))
                    {
                        int sl = dir.LastIndexOf('/');
                        dir = sl > 0 ? dir.Substring(0, sl) : "";
                    }
                    direct.Subpath = dir;
                    direct.RepoUrl = dir.Length > 0
                        ? ("https://github.com/" + direct.Repo + "/tree/" + Uri.EscapeDataString(direct.Branch) + "/" + dir)
                        : ("https://github.com/" + direct.Repo);
                    string nameHint = dir.Length > 0 ? Path.GetFileName(dir) : Path.GetFileNameWithoutExtension(direct.AssetName);
                    direct.SuggestedName = CleanName(nameHint);
                    direct.SuggestedId = Catalog.Slug(nameHint);
                }
                else
                {
                    string ghR, gH, gOR;
                    NormalizeRepoSpec("", cleanUrl, out ghR, out gH, out gOR);
                    direct.Provider = ghR.Length > 0 ? "GitHub" : (gH.Length > 0 ? gH : host);
                    direct.Repo = ghR.Length > 0 ? ghR : (gOR.Length > 0 ? (gH + "/" + gOR) : "");
                    direct.RepoUrl = ghR.Length > 0 ? ("https://github.com/" + ghR) : cleanUrl;
                    string baseName = Path.GetFileNameWithoutExtension(direct.AssetName);
                    if (ghR.Length > 0 && baseName.Length < 3) baseName = ghR.Split('/')[1];
                    direct.SuggestedName = CleanName(baseName);
                    direct.SuggestedId = Catalog.Slug(baseName);
                }

                string ver = ExtractVersionFromText(direct.AssetName);
                direct.Version = ver.Length > 0 ? ver : "direct";
                direct.Badges.Add("Download direto");
                return direct;
            }

            // 2. GitHub URLs
            if (host == "github.com" || host == "www.github.com")
            {
                if (parts.Length < 2)
                {
                    err.Error = "Informe um link completo do repositório GitHub (ex: https://github.com/autor/mod).";
                    return err;
                }

                string ghRepo = StripDotGit(parts[0]) + "/" + StripDotGit(parts[1]);

                // /blob/{branch}/{file...}
                if (parts.Length >= 5 && string.Equals(parts[2], "blob", StringComparison.OrdinalIgnoreCase))
                {
                    string branch = Uri.UnescapeDataString(parts[3]);
                    string filePath = Uri.UnescapeDataString(string.Join("/", parts, 4, parts.Length - 4));
                    if (IsDirectModAssetName(filePath))
                    {
                        string fileName = Path.GetFileName(filePath);
                        string parent = Path.GetDirectoryName(filePath.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                        parent = parent.Replace('\\', '/').Trim('/');
                        string nameLeaf = Path.GetFileNameWithoutExtension(fileName);
                        if ((string.Equals(Path.GetFileName(parent), "dist", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(Path.GetFileName(parent), "releases", StringComparison.OrdinalIgnoreCase)) &&
                            parent.Contains("/"))
                        {
                            parent = parent.Substring(0, parent.LastIndexOf('/'));
                            nameLeaf = Path.GetFileName(parent);
                        }
                        else if (parent.Length > 0 && !string.Equals(parent, "dist", StringComparison.OrdinalIgnoreCase))
                        {
                            nameLeaf = Path.GetFileName(parent);
                        }

                        string sha = FetchGitHubLatestCommitSha(ghRepo, branch, filePath, force);
                        string ver = ExtractVersionFromText(fileName);

                        GitResolvedMod blobMod = new GitResolvedMod();
                        blobMod.Ok = true;
                        blobMod.Kind = "single";
                        blobMod.InstallMode = "blob";
                        blobMod.Provider = "GitHub";
                        blobMod.Repo = ghRepo;
                        blobMod.Branch = branch;
                        blobMod.Subpath = filePath;
                        blobMod.RepoUrl = noQuery;
                        blobMod.CommitSha = sha;
                        blobMod.Version = ver.Length > 0 ? ver : (sha.Length > 0 ? ShortSha(sha) : branch);
                        blobMod.SuggestedName = CleanName(nameLeaf);
                        blobMod.SuggestedId = Catalog.Slug(nameLeaf);
                        blobMod.AssetName = fileName;
                        blobMod.PackagePath = filePath;
                        blobMod.DownloadUrl = "https://raw.githubusercontent.com/" + ghRepo + "/" + Uri.EscapeDataString(branch) + "/" + EncodeUrlPath(filePath);
                        blobMod.Badges.Add("Arquivo Git");
                        blobMod.Badges.Add("Atualização automática");
                        return blobMod;
                    }

                    // Link to a README.md or doc inside a mod subfolder -> inspect parent folder
                    string docParent = Path.GetDirectoryName(filePath.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                    docParent = docParent.Replace('\\', '/').Trim('/');
                    if (docParent.Length > 0)
                        return ResolveGitHubSubpath(ghRepo, branch, docParent, "", force);
                    return ResolveGitHubMonorepoOrRoot(ghRepo, noQuery, force);
                }

                // /tree/{branch}/{subpath...}
                if (parts.Length >= 4 && string.Equals(parts[2], "tree", StringComparison.OrdinalIgnoreCase))
                {
                    string branch = Uri.UnescapeDataString(parts[3]);
                    string subpath = parts.Length > 4 ? Uri.UnescapeDataString(string.Join("/", parts, 4, parts.Length - 4)).Trim('/') : "";
                    return ResolveGitHubSubpath(ghRepo, branch, subpath, "", force);
                }

                // /releases/tag/{tag}
                if (parts.Length >= 5 &&
                    string.Equals(parts[2], "releases", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(parts[3], "tag", StringComparison.OrdinalIgnoreCase))
                {
                    string reqTag = Uri.UnescapeDataString(parts[4]);
                    Dictionary<string, object> tagRel = Mods.ReleaseByTag(ghRepo, reqTag);
                    Dictionary<string, object> tagBest = Mods.SelectBestModAsset(tagRel);
                    if (tagRel != null && tagBest != null)
                    {
                        string leaf = ghRepo.Split('/')[1];
                        GitResolvedMod tr = new GitResolvedMod();
                        tr.Ok = true;
                        tr.Kind = "single";
                        tr.InstallMode = "release";
                        tr.Provider = "GitHub";
                        tr.Repo = ghRepo;
                        tr.RepoUrl = "https://github.com/" + ghRepo;
                        tr.Version = Json.Str(Json.Opt(tagRel, "tag_name"), reqTag);
                        tr.SuggestedName = CleanName(leaf);
                        tr.SuggestedId = Catalog.Slug(leaf);
                        tr.DownloadUrl = Json.Str(Json.Opt(tagBest, "browser_download_url"), "");
                        tr.AssetName = Json.Str(Json.Opt(tagBest, "name"), tr.SuggestedId + ".zip");
                        tr.Badges.Add("Release " + tr.Version);
                        tr.Badges.Add("Atualização automática");
                        return tr;
                    }
                }

                return ResolveGitHubMonorepoOrRoot(ghRepo, noQuery, force);
            }

            // 3. GitHub Pages ({owner}.github.io/{repo})
            if (host.EndsWith(".github.io", StringComparison.OrdinalIgnoreCase))
            {
                string owner = host.Substring(0, host.Length - ".github.io".Length);
                if (owner.Length > 0 && parts.Length >= 1)
                    return ResolveGitHubMonorepoOrRoot(owner + "/" + StripDotGit(parts[0]), noQuery, force);
            }

            // 4. GitLab (gitlab.com/{owner}/{repo}...)
            if (host == "gitlab.com" || host == "www.gitlab.com")
            {
                if (parts.Length < 2)
                {
                    err.Error = "Informe o link completo do repositório GitLab.";
                    return err;
                }
                string ownerRepo = StripDotGit(parts[0]) + "/" + StripDotGit(parts[1]);
                if (parts.Length >= 6 && parts[2] == "-" && string.Equals(parts[3], "blob", StringComparison.OrdinalIgnoreCase))
                {
                    string branch = Uri.UnescapeDataString(parts[4]);
                    string fp = Uri.UnescapeDataString(string.Join("/", parts, 5, parts.Length - 5));
                    string leaf = Path.GetFileNameWithoutExtension(fp);
                    GitResolvedMod glb = new GitResolvedMod();
                    glb.Ok = true;
                    glb.InstallMode = "blob";
                    glb.Provider = "GitLab";
                    glb.Repo = ownerRepo;
                    glb.Branch = branch;
                    glb.Subpath = fp;
                    glb.RepoUrl = noQuery;
                    glb.Version = branch;
                    glb.SuggestedName = CleanName(leaf);
                    glb.SuggestedId = Catalog.Slug(leaf);
                    glb.AssetName = Path.GetFileName(fp);
                    glb.DownloadUrl = "https://gitlab.com/" + ownerRepo + "/-/raw/" + Uri.EscapeDataString(branch) + "/" + EncodeUrlPath(fp);
                    glb.Badges.Add("Arquivo GitLab");
                    return glb;
                }

                string glBranch = "main";
                string glSubpath = "";
                if (parts.Length >= 5 && parts[2] == "-" && string.Equals(parts[3], "tree", StringComparison.OrdinalIgnoreCase))
                {
                    glBranch = Uri.UnescapeDataString(parts[4]);
                    if (parts.Length > 5)
                        glSubpath = Uri.UnescapeDataString(string.Join("/", parts, 5, parts.Length - 5)).Trim('/');
                }
                else
                {
                    // Check GitLab releases API first
                    try
                    {
                        string glRelRaw = CachedGitGet("https://gitlab.com/api/v4/projects/" + Uri.EscapeDataString(ownerRepo) + "/releases", 10000, force);
                        List<Dictionary<string, object>> glRels = !string.IsNullOrEmpty(glRelRaw) ? Json.List(Json.Parse(glRelRaw)) : new List<Dictionary<string, object>>();
                        if (glRels.Count > 0)
                        {
                            Dictionary<string, object> firstRel = glRels[0];
                            Dictionary<string, object> assetsObj = Json.Obj(Json.Opt(firstRel, "assets"));
                            foreach (Dictionary<string, object> link in Json.List(Json.Opt(assetsObj, "links")))
                            {
                                string dl = Json.Str(Json.Opt(link, "direct_asset_url"), Json.Str(Json.Opt(link, "url"), ""));
                                string nm = Json.Str(Json.Opt(link, "name"), Path.GetFileName(dl));
                                if (IsDirectModAssetName(dl) || IsDirectModAssetName(nm))
                                {
                                    GitResolvedMod glr = new GitResolvedMod();
                                    glr.Ok = true;
                                    glr.InstallMode = "release";
                                    glr.Provider = "GitLab";
                                    glr.Repo = ownerRepo;
                                    glr.RepoUrl = "https://gitlab.com/" + ownerRepo;
                                    glr.Version = Json.Str(Json.Opt(firstRel, "tag_name"), "latest");
                                    glr.SuggestedName = CleanName(parts[1]);
                                    glr.SuggestedId = Catalog.Slug(parts[1]);
                                    glr.DownloadUrl = dl;
                                    glr.AssetName = nm;
                                    glr.Badges.Add("Release GitLab");
                                    return glr;
                                }
                            }
                        }
                    }
                    catch { }
                }

                string glLeaf = glSubpath.Length > 0 ? Path.GetFileName(glSubpath) : StripDotGit(parts[1]);
                GitResolvedMod glf = new GitResolvedMod();
                glf.Ok = true;
                glf.InstallMode = "tree-folder";
                glf.Provider = "GitLab";
                glf.Repo = ownerRepo;
                glf.RepoUrl = noQuery;
                glf.Branch = glBranch;
                glf.Subpath = glSubpath;
                glf.ExtractSubpath = glSubpath;
                glf.Version = glBranch;
                glf.SuggestedName = CleanName(glLeaf);
                glf.SuggestedId = Catalog.Slug(glLeaf);
                glf.AssetName = glf.SuggestedId + ".zip";
                glf.DownloadUrl = "https://gitlab.com/" + ownerRepo + "/-/archive/" + Uri.EscapeDataString(glBranch) + "/" + StripDotGit(parts[1]) + "-" + Uri.EscapeDataString(glBranch) + ".zip";
                glf.Badges.Add("GitLab");
                return glf;
            }

            // 5. Gitea / Forgejo / Codeberg (git.gtahub.st, codeberg.org, etc.)
            if (parts.Length >= 2)
            {
                string ownerRepo = StripDotGit(parts[0]) + "/" + StripDotGit(parts[1]);
                string giteaBranch = "";
                string giteaSubpath = "";

                if (parts.Length >= 5 && string.Equals(parts[2], "src", StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(parts[3], "branch", StringComparison.OrdinalIgnoreCase) || string.Equals(parts[3], "tag", StringComparison.OrdinalIgnoreCase)))
                {
                    giteaBranch = Uri.UnescapeDataString(parts[4]);
                    if (parts.Length > 5)
                        giteaSubpath = Uri.UnescapeDataString(string.Join("/", parts, 5, parts.Length - 5)).Trim('/');
                }
                else
                {
                    Dictionary<string, object> rel = Mods.LatestReleaseAny("", cleanUrl, force);
                    Dictionary<string, object> best = Mods.SelectBestModAsset(rel);
                    if (rel != null && best != null)
                    {
                        GitResolvedMod gRel = new GitResolvedMod();
                        gRel.Ok = true;
                        gRel.InstallMode = "release";
                        gRel.Provider = host;
                        gRel.Repo = Json.Str(Json.Opt(rel, "resolvedRepo"), host + "/" + ownerRepo);
                        gRel.RepoUrl = "https://" + host + "/" + ownerRepo;
                        gRel.Version = Json.Str(Json.Opt(rel, "tag_name"), "latest");
                        gRel.SuggestedName = CleanName(StripDotGit(parts[1]));
                        gRel.SuggestedId = Catalog.Slug(StripDotGit(parts[1]));
                        gRel.DownloadUrl = Json.Str(Json.Opt(best, "browser_download_url"), "");
                        gRel.AssetName = Json.Str(Json.Opt(best, "name"), gRel.SuggestedId + ".zip");
                        gRel.Badges.Add("Release");
                        gRel.Badges.Add("Atualização automática");
                        return gRel;
                    }
                }

                if (string.IsNullOrEmpty(giteaBranch))
                {
                    try
                    {
                        string repoJson = CachedGitGet("https://" + host + "/api/v1/repos/" + ownerRepo, 10000, force);
                        if (!string.IsNullOrEmpty(repoJson))
                            giteaBranch = Json.Str(Json.Opt(Json.Obj(Json.Parse(repoJson)), "default_branch"), "");
                    }
                    catch { }
                    if (string.IsNullOrEmpty(giteaBranch)) giteaBranch = "main";
                }

                string leaf = giteaSubpath.Length > 0 ? Path.GetFileName(giteaSubpath) : StripDotGit(parts[1]);
                GitResolvedMod gf = new GitResolvedMod();
                gf.Ok = true;
                gf.InstallMode = "tree-folder";
                gf.Provider = string.Equals(host, "codeberg.org", StringComparison.OrdinalIgnoreCase) ? "Codeberg" : host;
                gf.Repo = host + "/" + ownerRepo;
                gf.RepoUrl = noQuery;
                gf.Branch = giteaBranch;
                gf.Subpath = giteaSubpath;
                gf.ExtractSubpath = giteaSubpath;
                gf.Version = giteaBranch;
                gf.SuggestedName = CleanName(leaf);
                gf.SuggestedId = Catalog.Slug(leaf);
                gf.AssetName = gf.SuggestedId + ".zip";
                gf.DownloadUrl = "https://" + host + "/" + ownerRepo + "/archive/" + Uri.EscapeDataString(giteaBranch) + ".zip";
                gf.Badges.Add(gf.Provider);
                return gf;
            }

            err.Error = "URL não reconhecida. Use um link do GitHub (repo ou /tree/...), Codeberg, GitLab, Gitea ou download direto.";
            return err;
        }

        public static Dictionary<string, object> InspectUrl(string url)
        {
            GitResolvedMod r = ResolveGitSource(url, false);
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = r.Ok;
            res["kind"] = r.Kind;
            res["installMode"] = r.InstallMode;
            res["provider"] = r.Provider;
            res["repo"] = r.Repo;
            res["repoUrl"] = r.RepoUrl;
            res["branch"] = r.Branch;
            res["subpath"] = r.Subpath;
            res["name"] = r.SuggestedName;
            res["id"] = r.SuggestedId;
            res["version"] = r.Version;
            res["commitSha"] = ShortSha(r.CommitSha);
            res["description"] = r.Description;
            res["assetName"] = r.AssetName;
            res["assetSize"] = r.AssetSize;
            res["downloadUrl"] = r.DownloadUrl;
            res["badges"] = r.Badges.ToArray();
            res["canAutoUpdate"] = !string.IsNullOrEmpty(r.Repo) && r.InstallMode != "direct";
            res["submods"] = r.Submods;
            if (!r.Ok && !string.IsNullOrEmpty(r.Error)) res["error"] = r.Error;
            return res;
        }

        public static Dictionary<string, object> BrowseLocalPath(string mode)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            string picked = "";
            Exception failure = null;

            Thread sta = new Thread(new ThreadStart(delegate
            {
                Form owner = null;
                try
                {
                    owner = new Form();
                    owner.ShowInTaskbar = false;
                    owner.FormBorderStyle = FormBorderStyle.FixedToolWindow;
                    owner.StartPosition = FormStartPosition.Manual;
                    owner.Location = new Point(-32000, -32000);
                    owner.Size = new Size(1, 1);
                    owner.TopMost = true;
                    owner.Show();

                    if (string.Equals(mode, "folder", StringComparison.OrdinalIgnoreCase))
                    {
                        using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                        {
                            fbd.Description = "Selecione a pasta do mod";
                            fbd.ShowNewFolderButton = false;
                            if (fbd.ShowDialog(owner) == DialogResult.OK)
                                picked = fbd.SelectedPath ?? "";
                        }
                    }
                    else
                    {
                        using (OpenFileDialog ofd = new OpenFileDialog())
                        {
                            ofd.Title = "Six Apples · Selecionar arquivo de mod";
                            ofd.Filter = "Mods GTA VI (*.zip;*.7z;*.rar;*.asi;*.dll;*.luau;*.lua)|*.zip;*.7z;*.rar;*.asi;*.dll;*.luau;*.lua|Todos os arquivos (*.*)|*.*";
                            ofd.RestoreDirectory = true;
                            if (ofd.ShowDialog(owner) == DialogResult.OK)
                                picked = ofd.FileName ?? "";
                        }
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    if (owner != null) { try { owner.Close(); owner.Dispose(); } catch { } }
                }
            }));
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            sta.Join();

            if (failure != null)
            {
                res["error"] = failure.Message;
                return res;
            }
            res["ok"] = true;
            res["path"] = picked;
            res["canceled"] = string.IsNullOrEmpty(picked);
            return res;
        }

        private static void UpdateInstallTask(string taskId, Dictionary<string, object> fields)
        {
            lock (InstallTasksLock)
            {
                Dictionary<string, object> task;
                if (!InstallTasks.TryGetValue(taskId, out task))
                {
                    task = new Dictionary<string, object>();
                    InstallTasks[taskId] = task;
                    InstallTaskOrder.Add(taskId);
                    while (InstallTaskOrder.Count > 30)
                    {
                        string oldest = InstallTaskOrder[0];
                        InstallTaskOrder.RemoveAt(0);
                        InstallTasks.Remove(oldest);
                    }
                }
                foreach (KeyValuePair<string, object> kv in fields)
                    task[kv.Key] = kv.Value;
            }
        }

        public static Dictionary<string, object> GetInstallStatus(string taskId)
        {
            if (string.IsNullOrEmpty(taskId))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Tarefa inválida." } };

            Dictionary<string, object> copy = new Dictionary<string, object>();
            string jobId = "";
            string phase = "";
            lock (InstallTasksLock)
            {
                Dictionary<string, object> task;
                if (!InstallTasks.TryGetValue(taskId, out task))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "Tarefa não encontrada." } };
                foreach (KeyValuePair<string, object> kv in task)
                    copy[kv.Key] = kv.Value;
                jobId = Json.Str(Json.Opt(task, "jobId"), "");
                phase = Json.Str(Json.Opt(task, "phase"), "");
            }

            if (phase == "downloading" && !string.IsNullOrEmpty(jobId))
            {
                DownloadJob job = Downloads.Find(jobId);
                if (job != null)
                {
                    long total = job.Total > 0 ? job.Total : Json.Int(Json.Opt(copy, "assetSize"), 0);
                    double dlPct = total > 0 ? Math.Min(82.0, Math.Round(job.Bytes * 82.0 / total, 1)) : 25.0;
                    copy["bytes"] = job.Bytes;
                    copy["total"] = total;
                    copy["speed"] = Math.Round(job.Speed, 1);
                    copy["percent"] = dlPct;
                }
            }
            return copy;
        }

        private static string PickInnerPackageFromSubfolder(string folder)
        {
            List<string> candidates = new List<string>();
            string distDir = Path.Combine(folder, "dist");
            if (Directory.Exists(distDir))
            {
                foreach (string f in Directory.GetFiles(distDir, "*", SearchOption.TopDirectoryOnly))
                    if (IsArchivePath(f)) candidates.Add(f);
            }
            foreach (string f in Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly))
            {
                string nm = Path.GetFileName(f).ToLowerInvariant();
                if (IsArchivePath(nm) && !nm.Contains("source")) candidates.Add(f);
            }
            if (candidates.Count == 0) return "";
            candidates.Sort(delegate(string a, string b)
            {
                string va = ExtractVersionFromText(Path.GetFileName(a));
                string vb = ExtractVersionFromText(Path.GetFileName(b));
                if (va.Length > 0 && vb.Length > 0) return Updates.CompareTags(vb, va);
                return string.Compare(Path.GetFileName(b), Path.GetFileName(a), StringComparison.OrdinalIgnoreCase);
            });
            return candidates[0];
        }

        private static void CopySubfolderRuntimeFiles(string srcFolder, string destPayload)
        {
            bool hasRuntimeFolders = Directory.Exists(Path.Combine(srcFolder, "plugins")) ||
                                     Directory.Exists(Path.Combine(srcFolder, "scripts")) ||
                                     Directory.Exists(Path.Combine(srcFolder, "mods")) ||
                                     Directory.Exists(Path.Combine(srcFolder, "bin"));
            bool hasTopCode = false;
            foreach (string f in Directory.GetFiles(srcFolder, "*", SearchOption.TopDirectoryOnly))
            {
                if (IsDirectModAssetName(f)) { hasTopCode = true; break; }
            }

            foreach (string f in Directory.GetFiles(srcFolder, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(srcFolder.Length).TrimStart('\\', '/').Replace('\\', '/');
                string lowerRel = rel.ToLowerInvariant();
                if (lowerRel.Contains("/.git/") || lowerRel.StartsWith(".git/") ||
                    lowerRel.Contains("/.github/") || lowerRel.StartsWith(".github/"))
                    continue;
                if ((hasRuntimeFolders || hasTopCode) && IsDevOrDocSegment(lowerRel))
                    continue;
                if (lowerRel.StartsWith("dist/") && IsArchivePath(lowerRel))
                    continue;

                string target = Path.Combine(destPayload, rel.Replace('/', Path.DirectorySeparatorChar));
                Paths.Ensure(Path.GetDirectoryName(target));
                File.Copy(f, target, true);
            }
        }

        private static void ExtractDownloadedModPayload(string archivePath, string safeAssetName, string payloadDir, GitResolvedMod gitTarget)
        {
            if (gitTarget != null && string.Equals(gitTarget.InstallMode, "tree-folder", StringComparison.OrdinalIgnoreCase))
            {
                string staging = Path.Combine(Paths.Ensure(Paths.Cache), "stage-" + Guid.NewGuid().ToString("N").Substring(0, 10));
                try
                {
                    Paths.Ensure(staging);
                    Net.ExtractArchive(archivePath, staging);
                    string unwrapped = staging;
                    string[] topDirs = Directory.GetDirectories(staging);
                    if (topDirs.Length == 1 && Directory.GetFiles(staging).Length == 0)
                        unwrapped = topDirs[0];

                    string subRoot = unwrapped;
                    if (!string.IsNullOrEmpty(gitTarget.ExtractSubpath))
                    {
                        string combined = Path.Combine(unwrapped, gitTarget.ExtractSubpath.Replace('/', Path.DirectorySeparatorChar));
                        if (!Directory.Exists(combined))
                            throw new DirectoryNotFoundException("Subpasta '" + gitTarget.ExtractSubpath + "' não encontrada no arquivo baixado.");
                        subRoot = combined;
                    }

                    string innerPkg = PickInnerPackageFromSubfolder(subRoot);
                    if (!string.IsNullOrEmpty(innerPkg) && File.Exists(innerPkg))
                    {
                        Net.ExtractArchive(innerPkg, payloadDir);
                    }
                    else
                    {
                        CopySubfolderRuntimeFiles(subRoot, payloadDir);
                    }
                }
                finally
                {
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                }
                return;
            }

            if (IsArchivePath(archivePath) || IsArchivePath(safeAssetName))
            {
                Net.ExtractArchive(archivePath, payloadDir);
            }
            else
            {
                File.Copy(archivePath, Path.Combine(payloadDir, safeAssetName), true);
            }
        }

        public static Dictionary<string, object> InstallFromUrl(string url, string customName, string customDescription)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;

            GitResolvedMod resolved = ResolveGitSource(url, false);
            if (!resolved.Ok)
            {
                res["error"] = resolved.Error;
                return res;
            }
            if (resolved.Kind == "monorepo")
            {
                res["kind"] = "monorepo";
                res["submods"] = resolved.Submods;
                res["error"] = "Este repositório contém vários mods. Selecione qual deseja instalar.";
                return res;
            }

            string cleanName = (customName ?? "").Trim();
            string displayName = cleanName.Length > 0 ? cleanName : resolved.SuggestedName;
            string id = Catalog.Slug(cleanName.Length > 0 ? cleanName : resolved.SuggestedId);
            if (string.IsNullOrEmpty(id)) id = "external-mod";

            string tag = !string.IsNullOrEmpty(resolved.Version) ? resolved.Version : "latest";
            string safeAsset = Regex.Replace(Path.GetFileName(resolved.AssetName ?? "mod.zip"), @"[^A-Za-z0-9._-]", "_");
            if (safeAsset.Length == 0) safeAsset = id + ".zip";

            string modDir = Path.Combine(Workspace.ModsLocal, id);
            string archive = Path.Combine(Paths.Ensure(Paths.Cache), "ext-" + id + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-" + safeAsset);
            DownloadJob job = Downloads.Start(displayName + " (" + tag + ")", resolved.DownloadUrl, archive, "mod");
            if (!string.Equals(job.DestPath, archive, StringComparison.OrdinalIgnoreCase) && File.Exists(job.DestPath))
                archive = job.DestPath;

            string taskId = Guid.NewGuid().ToString("N").Substring(0, 12);
            UpdateInstallTask(taskId, new Dictionary<string, object>
            {
                { "ok", true },
                { "taskId", taskId },
                { "jobId", job.Id },
                { "id", id },
                { "name", displayName },
                { "version", tag },
                { "phase", "downloading" },
                { "percent", 5.0 },
                { "bytes", job.Bytes },
                { "total", job.Total > 0 ? job.Total : resolved.AssetSize },
                { "assetSize", resolved.AssetSize },
                { "speed", 0.0 },
                { "deferred", false },
                { "message", "Baixando '" + displayName + "'…" },
                { "error", "" }
            });

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    while (job.Status == "queued" || job.Status == "downloading") Thread.Sleep(300);
                    if (job.Status != "done")
                    {
                        string failMsg = !string.IsNullOrEmpty(job.Error) ? job.Error : "Falha no download do pacote.";
                        UpdateInstallTask(taskId, new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "phase", "error" },
                            { "percent", 0.0 },
                            { "error", failMsg },
                            { "message", failMsg }
                        });
                        Log.Write("localmods.url", id + " download falhou: " + failMsg);
                        return;
                    }

                    UpdateInstallTask(taskId, new Dictionary<string, object>
                    {
                        { "phase", "extracting" },
                        { "percent", 88.0 },
                        { "message", "Extraindo e organizando arquivos de '" + displayName + "'…" }
                    });

                    lock (Updates.FilesLock)
                    {
                        string disabledDir = modDir + ".disabled";
                        bool enabled = !Directory.Exists(disabledDir);
                        string targetDir = enabled ? modDir : disabledDir;
                        string payload = Path.Combine(targetDir, "payload");
                        if (Directory.Exists(payload)) Directory.Delete(payload, true);
                        Paths.Ensure(payload);

                        ExtractDownloadedModPayload(job.DestPath, safeAsset, payload, resolved);

                        string desc = (customDescription ?? "").Trim();
                        if (desc.Length == 0) desc = resolved.Description ?? "";

                        Dictionary<string, object> manifest = new Dictionary<string, object>();
                        manifest["name"] = displayName;
                        manifest["description"] = desc;
                        manifest["source"] = resolved.Provider;
                        manifest["repo"] = resolved.Repo;
                        manifest["repoUrl"] = resolved.RepoUrl;
                        if (!string.IsNullOrEmpty(resolved.Branch)) manifest["repoBranch"] = resolved.Branch;
                        if (!string.IsNullOrEmpty(resolved.Subpath)) manifest["repoSubpath"] = resolved.Subpath;
                        manifest["installMode"] = resolved.InstallMode;
                        if (!string.IsNullOrEmpty(resolved.CommitSha)) manifest["commitSha"] = resolved.CommitSha;
                        if (!string.IsNullOrEmpty(resolved.PackagePath)) manifest["packagePath"] = resolved.PackagePath;
                        manifest["version"] = tag;
                        manifest["category"] = "external";
                        manifest["origin"] = "local";
                        manifest["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                        File.WriteAllText(Path.Combine(targetDir, "mod.json"), Json.Serialize(manifest), new UTF8Encoding(false));

                        SetUpdateCache(id, new Dictionary<string, object>
                        {
                            { "latestVersion", tag },
                            { "updateAvailable", false },
                            { "updateState", "ok" },
                            { "updateMessage", "Atualizado (" + tag + ")" }
                        });

                        UpdateInstallTask(taskId, new Dictionary<string, object>
                        {
                            { "phase", "syncing" },
                            { "percent", 95.0 },
                            { "message", "Vinculando mod em todos os ports instalados…" }
                        });

                        Dictionary<string, object> syncRes = LiveSync.SyncModsToAllBuilds("install-url");
                        bool deferred = Json.Bool(Json.Opt(syncRes, "deferred"), false);
                        LiveSync.Bump("mods", "Mod externo '" + displayName + "' (" + tag + ") instalado em todos os ports");

                        int fileCount = CountFiles(payload);
                        string[] plugins = ListPluginNames(payload).ToArray();
                        string doneMsg = deferred
                            ? ("Mod '" + displayName + "' instalado! Será ativado ao fechar o jogo.")
                            : ("Mod '" + displayName + "' (" + tag + ") instalado e vinculado em todos os ports!");

                        UpdateInstallTask(taskId, new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "phase", "done" },
                            { "percent", 100.0 },
                            { "deferred", deferred },
                            { "files", fileCount },
                            { "plugins", plugins },
                            { "message", doneMsg }
                        });
                        Log.Write("localmods.url", id + " instalado (" + tag + ", mode=" + resolved.InstallMode + ")");
                    }
                }
                catch (Exception ex)
                {
                    UpdateInstallTask(taskId, new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "phase", "error" },
                        { "percent", 0.0 },
                        { "error", ex.Message },
                        { "message", ex.Message }
                    });
                    Log.Write("localmods.url", id + " -> " + ex.Message);
                }
                finally
                {
                    try { if (!string.IsNullOrEmpty(job.DestPath) && File.Exists(job.DestPath)) File.Delete(job.DestPath); } catch { }
                }
            });

            res["ok"] = true;
            res["taskId"] = taskId;
            res["jobId"] = job.Id;
            res["id"] = id;
            res["name"] = displayName;
            res["version"] = tag;
            res["downloadUrl"] = resolved.DownloadUrl;
            res["message"] = "Baixando '" + displayName + "' (" + tag + ")…";
            return res;
        }

        public static void WriteManifest(string folder, string name, string description, string source, string repo, string version, string category = "other", string banner = "", string icon = "")
        {
            try
            {
                Paths.Ensure(folder);
                Dictionary<string, object> manifest = new Dictionary<string, object>();
                manifest["name"] = name;
                manifest["description"] = description ?? "";
                manifest["source"] = source ?? "";
                manifest["repo"] = repo ?? "";
                manifest["version"] = version ?? "";
                manifest["category"] = category ?? "other";
                manifest["banner"] = banner ?? "";
                manifest["icon"] = icon ?? "";
                manifest["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                manifest["origin"] = "catalogo";
                File.WriteAllText(Path.Combine(folder, "mod.json"), Json.Serialize(manifest));
            }
            catch (Exception ex) { Log.Write("localmods.manifest", ex.Message); }
        }

        internal static string FindAiHelperPy(string payloadDir)
        {
            try
            {
                if (string.IsNullOrEmpty(payloadDir) || !Directory.Exists(payloadDir)) return "";
                string[] hits = Directory.GetFiles(payloadDir, "ai_npcs_helper.py", SearchOption.AllDirectories);
                return hits.Length > 0 ? hits[0] : "";
            }
            catch { return ""; }
        }

        internal static void ReadAiKeysStatus(string helperPyPath, out bool configured, out bool needsStudio)
        {
            configured = false;
            needsStudio = false;
            try
            {
                if (string.IsNullOrEmpty(helperPyPath)) return;
                string keysFile = Path.Combine(Path.GetDirectoryName(helperPyPath), "keys.env");
                if (!File.Exists(keysFile)) return;
                foreach (string raw in File.ReadAllLines(keysFile, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim().Trim('"', '\'');
                    if (string.Equals(k, "GEMINI_API_KEY", StringComparison.OrdinalIgnoreCase) && v.Length > 0)
                    {
                        configured = true;
                        needsStudio = v.StartsWith("AQ.", StringComparison.Ordinal);
                        return;
                    }
                }
            }
            catch { }
        }

        public static Dictionary<string, object> SaveAiKeys(string id, string geminiKey, string elevenKey)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = false;
                if (string.IsNullOrEmpty(id))
                {
                    res["error"] = "ID do mod inválido.";
                    return res;
                }
                int colon = id.IndexOf(':');
                if (colon >= 0) id = id.Substring(colon + 1);

                string helperPy = "";
                foreach (Dictionary<string, object> entry in List())
                {
                    if (string.Equals(Json.Str(Json.Opt(entry, "id"), ""), id, StringComparison.OrdinalIgnoreCase))
                    {
                        helperPy = FindAiHelperPy(Json.Str(Json.Opt(entry, "payload"), ""));
                        break;
                    }
                }
                if (helperPy.Length == 0)
                {
                    res["error"] = "Helper AI NPCs não encontrado neste mod.";
                    return res;
                }

                try
                {
                    string keysFile = Path.Combine(Path.GetDirectoryName(helperPy), "keys.env");
                    Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(keysFile))
                    {
                        foreach (string raw in File.ReadAllLines(keysFile, Encoding.UTF8))
                        {
                            string t = raw.Trim();
                            if (t.Length == 0 || t.StartsWith("#")) continue;
                            int eq = t.IndexOf('=');
                            if (eq > 0) map[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
                        }
                    }

                    string cleanGemini = (geminiKey ?? "").Trim().Trim('"', '\'');
                    string cleanEleven = (elevenKey ?? "").Trim().Trim('"', '\'');
                    if (cleanGemini.Length > 0) map["GEMINI_API_KEY"] = cleanGemini;
                    if (cleanEleven.Length > 0) map["ELEVENLABS_API_KEY"] = cleanEleven;

                    List<string> lines = new List<string>();
                    foreach (KeyValuePair<string, string> kv in map)
                    {
                        if (!string.IsNullOrEmpty(kv.Value))
                            lines.Add(kv.Key + "=" + kv.Value);
                    }
                    File.WriteAllLines(keysFile, lines.ToArray(), new System.Text.UTF8Encoding(false));

                    string finalGemini = "";
                    map.TryGetValue("GEMINI_API_KEY", out finalGemini);
                    bool needsStudio = !string.IsNullOrEmpty(finalGemini) && finalGemini.StartsWith("AQ.", StringComparison.Ordinal);

                    res["ok"] = true;
                    res["needsStudio"] = needsStudio;
                    res["message"] = needsStudio
                        ? "Chave salva, mas chaves 'AQ.' do Google Cloud costumam exigir billing; prefira uma chave gratuita 'AIza...' do AI Studio."
                        : "Chaves de IA salvas em helper/keys.env! Pronto para conversar no jogo com MOUSE4.";
                    return res;
                }
                catch (Exception ex)
                {
                    res["error"] = ex.Message;
                    return res;
                }
            }
        }
    }
}

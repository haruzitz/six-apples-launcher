using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace HaruLauncher
{
    public static class Mods
    {
        private static List<Dictionary<string, object>> _catalogCache;
        private static DateTime _catalogTime;
        private static DateTime _ghApiCooldownUntil = DateTime.MinValue;
        private static readonly object Sync = new object();

        // ------------------------------------------------------------------ Seen / New Mods tracking (PortWatch VI + GTA6-Mods.fr)

        private static readonly object SeenLock = new object();

        private static bool IsValidSeenId(string id)
        {
            return !string.IsNullOrEmpty(id) &&
                   id.Length > 3 &&
                   id.Length <= 256 &&
                   (id.StartsWith("pw:", StringComparison.Ordinal) ||
                    id.StartsWith("gm:", StringComparison.Ordinal) ||
                    id.StartsWith("vx:", StringComparison.Ordinal));
        }

        internal static Dictionary<string, object> Seen(Dictionary<string, object> body)
        {
            lock (SeenLock)
            {
                string file = Path.Combine(Paths.Ensure(Paths.State), "mods-seen.json");
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                bool exists = File.Exists(file);
                if (exists)
                {
                    foreach (object rawId in Json.Arr(Json.Parse(File.ReadAllText(file))))
                    {
                        string s = Json.Str(rawId, "");
                        if (IsValidSeenId(s)) seen.Add(s);
                    }
                }
                int count = seen.Count;
                if (!exists)
                {
                    string cache = Path.Combine(Paths.Cache, "mods-snapshot.json");
                    if (File.Exists(cache))
                    {
                        foreach (Dictionary<string, object> item in Json.List(Json.Parse(File.ReadAllText(cache))))
                        {
                            string id = Json.Str(Json.Opt(item, "id"), "");
                            if (id != "" && !IsLauncher(Json.Opt(item, "category"))) seen.Add("pw:" + id);
                        }
                    }
                }
                if (body != null)
                {
                    foreach (object item in Json.Arr(Json.Opt(body, "ids")))
                    {
                        string id = Json.Str(item, "");
                        if (IsValidSeenId(id)) seen.Add(id);
                    }
                }
                if (count != seen.Count || !exists)
                {
                    string tmp = file + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(new List<string>(seen)));
                    if (File.Exists(file)) File.Replace(tmp, file, null);
                    else File.Move(tmp, file);
                }
                return new Dictionary<string, object> { { "ids", new List<string>(seen) } };
            }
        }

        internal static volatile bool Offline;

        private static bool IsLauncher(object category)
        {
            string value = Json.Str(category, "").Trim().ToLowerInvariant();
            return value == "launcher" || value == "launchers";
        }

        // ------------------------------------------------------------------ PortWatch VI Catalog

        public static List<Dictionary<string, object>> Catalog(bool force)
        {
            lock (Sync)
            {
                if (!force && _catalogCache != null && (DateTime.Now - _catalogTime).TotalMinutes < 30)
                    return _catalogCache;

                List<Dictionary<string, object>> mods = new List<Dictionary<string, object>>();

                string lab = Net.Get(HaruLauncher.Catalog.PortWatchLabModsUrl, 25000);
                if (!string.IsNullOrEmpty(lab))
                {
                    object parsedLab = Json.Parse(lab);
                    foreach (Dictionary<string, object> mod in Json.List(Json.PathGetRaw(parsedLab, "mods")))
                    {
                        mods.Add(FromLab(mod));
                    }
                }

                string raw = Net.Get(HaruLauncher.Catalog.PortWatchModsUrl, 25000);
                object parsed = null;
                if (!string.IsNullOrEmpty(raw))
                {
                    try { parsed = Json.Parse(raw); }
                    catch (Exception e) { Log.Write("mods.metadata", e.Message); }
                }

                if (mods.Count == 0 && parsed != null)
                {
                    foreach (Dictionary<string, object> mod in Json.List(Json.PathGetRaw(parsed, "mods")))
                    {
                        Dictionary<string, object> entry = new Dictionary<string, object>();
                        entry["id"] = Json.Str(Json.Opt(mod, "id"), HaruLauncher.Catalog.Slug(Json.Str(Json.Opt(mod, "name"), "mod")));
                        entry["name"] = Json.Str(Json.Opt(mod, "name"), "Mod");
                        entry["repo"] = Json.Str(Json.Opt(mod, "repo"), "");
                        entry["category"] = Json.Str(Json.Opt(mod, "category"), "other");
                        entry["likes"] = Json.Int(Json.Opt(mod, "likes"), 0);
                        entry["trending"] = Json.Int(Json.Opt(mod, "trending"), 0);
                        entry["today"] = Json.Int(Json.Opt(mod, "today"), 0);
                        entry["stale"] = Json.Bool(Json.Opt(mod, "stale"), false);
                        entry["works"] = Json.List(Json.Opt(mod, "works"));
                        entry["also"] = Json.Arr(Json.Opt(mod, "also"));

                        Dictionary<string, object> gh = Json.Obj(Json.Opt(mod, "gh"));
                        entry["description"] = Json.Str(Json.Opt(gh, "description"), "");
                        entry["author"] = Json.Str(Json.Opt(gh, "fullName"), "");
                        entry["stars"] = Json.Int(Json.Opt(gh, "stars"), 0);
                        entry["forks"] = Json.Int(Json.Opt(gh, "forks"), 0);
                        entry["language"] = Json.Str(Json.Opt(gh, "language"), "");
                        entry["license"] = Json.Str(Json.Opt(gh, "licence"), "");
                        entry["pushedAt"] = Json.Str(Json.Opt(gh, "pushedAt"), "");
                        entry["avatar"] = Json.Str(Json.Opt(gh, "avatar"), "");
                        entry["releaseTag"] = gh.ContainsKey("release") && Json.Opt(gh, "release") != null
                            ? Json.Str(Json.Obj(Json.Opt(gh, "release"))["tag"], "") : "";
                        entry["repoUrl"] = Json.Str(Json.Opt(entry, "repo"), "").Length > 0 ? "https://github.com/" + Json.Str(Json.Opt(entry, "repo"), "") : "";
                        entry["body"] = "";
                        entry["banner"] = "";
                        entry["gallery"] = new List<Dictionary<string, object>>();
                        entry["devs"] = new List<Dictionary<string, object>>();
                        entry["siteUrl"] = HaruLauncher.Catalog.PortWatchBase + "/mods/#" + Uri.EscapeDataString(Json.Str(Json.Opt(entry, "id"), ""));
                        mods.Add(entry);
                    }
                }

                Offline = mods.Count == 0;
                if (Offline) mods = LoadOfflineCatalog();

                // Exclude competing launchers and mods without an installable repository
                mods.RemoveAll(delegate(Dictionary<string, object> m)
                {
                    if (IsLauncher(Json.Opt(m, "category"))) return true;
                    foreach (object c in Json.Arr(Json.Opt(m, "also")))
                        if (IsLauncher(c)) return true;
                    string repo = Json.Str(Json.Opt(m, "repo"), "").Trim();
                    return repo.Length == 0;
                });

                Dictionary<string, Dictionary<string, object>> index = new Dictionary<string, Dictionary<string, object>>();
                foreach (string group in new[] { "mods", "waiting" })
                {
                    foreach (Dictionary<string, object> row in Json.List(Json.PathGetRaw(parsed, group)))
                        index[Json.Str(Json.Opt(row, "id"), "")] = row;
                }

                foreach (Dictionary<string, object> m in mods)
                {
                    Dictionary<string, object> meta;
                    if (!index.TryGetValue(Json.Str(Json.Opt(m, "id"), ""), out meta)) continue;
                    Dictionary<string, object> gh = Json.Obj(Json.Opt(meta, "gh"));
                    if (Json.Opt(m, "listedAt") == null) m["listedAt"] = Json.Opt(meta, "listedAt");
                    m["stars"] = Json.Int(Json.Opt(gh, "stars"), 0);
                    m["pushedAt"] = Json.Str(Json.Opt(gh, "pushedAt"), "");
                    m["trending"] = Json.Int(Json.Opt(meta, "trending"), 0);
                    m["stale"] = Json.Bool(Json.Opt(meta, "stale"), false);
                    m["hasRelease"] = Json.Opt(gh, "release") != null;
                    m["hasImage"] = Json.Str(Json.Opt(gh, "image"), "").Length > 0 || Json.Str(Json.Opt(m, "banner"), "").Length > 0;
                }

                mods.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int t = Json.Int(Json.Opt(b, "trending"), 0).CompareTo(Json.Int(Json.Opt(a, "trending"), 0));
                    if (t != 0) return t;
                    int likes = Json.Int(Json.Opt(b, "likes"), 0).CompareTo(Json.Int(Json.Opt(a, "likes"), 0));
                    if (likes != 0) return likes;
                    int endorsements = Json.Int(Json.Opt(b, "endorsePoints"), 0).CompareTo(Json.Int(Json.Opt(a, "endorsePoints"), 0));
                    if (endorsements != 0) return endorsements;
                    return Json.Int(Json.Opt(b, "today"), 0).CompareTo(Json.Int(Json.Opt(a, "today"), 0));
                });

                _catalogCache = mods;
                _catalogTime = DateTime.Now;
                SaveOfflineCatalog(mods);
                return mods;
            }
        }

        private static Dictionary<string, object> FromLab(Dictionary<string, object> mod)
        {
            Dictionary<string, object> entry = new Dictionary<string, object>();
            string id = Json.Str(Json.Opt(mod, "id"), HaruLauncher.Catalog.Slug(Json.Str(Json.Opt(mod, "name"), "mod")));
            entry["id"] = id;
            entry["name"] = Json.Str(Json.Opt(mod, "name"), "Mod");
            entry["repo"] = Json.Str(Json.Opt(mod, "repo"), "");
            entry["author"] = Json.Str(Json.Opt(mod, "author"), Json.Str(Json.Opt(mod, "owner"), ""));
            entry["category"] = Json.Str(Json.Opt(mod, "category"), "other");
            entry["licence"] = Json.Str(Json.Opt(mod, "licence"), "");
            entry["summary"] = Json.Str(Json.Opt(mod, "summary"), "");
            entry["body"] = Json.Str(Json.Opt(mod, "body"), "");
            entry["description"] = Json.Str(Json.Opt(mod, "summary"), "");
            entry["likes"] = Json.Int(Json.Opt(mod, "likes"), 0);
            entry["endorsePoints"] = Json.Int(Json.Opt(mod, "endorsePoints"), 0);
            entry["trending"] = Json.Int(Json.Opt(mod, "trending"), 0);
            entry["today"] = Json.Int(Json.Opt(mod, "today"), 0);
            entry["stale"] = false;
            entry["status"] = Json.Str(Json.Opt(mod, "status"), "listed");
            entry["claimed"] = Json.Bool(Json.Opt(mod, "claimed"), false);
            entry["icon"] = Json.Str(Json.Opt(mod, "iconUrl"), "");
            entry["banner"] = Json.Str(Json.Opt(mod, "bannerUrl"), "");
            entry["avatar"] = Json.Str(Json.Opt(mod, "iconUrl"), "");
            entry["createdAt"] = Json.Opt(mod, "createdAt");
            entry["listedAt"] = Json.Opt(mod, "listedAt");
            entry["updatedAt"] = Json.Opt(mod, "updatedAt");

            List<Dictionary<string, object>> gallery = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> image in Json.List(Json.Opt(mod, "gallery")))
            {
                string src = Json.Str(Json.Opt(image, "src"), Json.Str(Json.Opt(image, "url"), ""));
                if (src.Length == 0) continue;
                gallery.Add(new Dictionary<string, object>
                {
                    { "src", src },
                    { "caption", Json.Str(Json.Opt(image, "caption"), "") }
                });
            }
            entry["gallery"] = gallery;

            List<Dictionary<string, object>> devs = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> dev in Json.List(Json.Opt(mod, "devs")))
            {
                devs.Add(new Dictionary<string, object>
                {
                    { "name", Json.Str(Json.Opt(dev, "name"), "") },
                    { "comment", Json.Str(Json.Opt(dev, "comment"), "") },
                    { "avatar", Json.Str(Json.Opt(dev, "avatar"), "") }
                });
            }
            entry["devs"] = devs;

            List<Dictionary<string, object>> works = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> work in Json.List(Json.Opt(mod, "works")))
            {
                works.Add(new Dictionary<string, object>
                {
                    { "build", Json.Str(Json.Opt(work, "build"), "") },
                    { "name", Json.Str(Json.Opt(work, "name"), "") },
                    { "yes", Json.Int(Json.Opt(work, "yes"), 0) },
                    { "n", Json.Int(Json.Opt(work, "n"), 0) }
                });
            }
            entry["works"] = works;
            entry["also"] = Json.Arr(Json.Opt(mod, "also"));

            List<Dictionary<string, object>> releases = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> release in Json.List(Json.Opt(mod, "releases")))
            {
                releases.Add(new Dictionary<string, object>
                {
                    { "tag", Json.Str(Json.Opt(release, "tag"), "") },
                    { "name", Json.Str(Json.Opt(release, "name"), "") },
                    { "url", Json.Str(Json.Opt(release, "url"), "") },
                    { "at", Json.Str(Json.Opt(release, "at"), "") }
                });
            }
            entry["releases"] = releases;
            entry["releaseTag"] = releases.Count > 0 ? Json.Str(Json.Opt(releases[0], "tag"), "") : "";

            entry["repoUrl"] = Json.Str(Json.Opt(mod, "repoUrl"), "");
            entry["siteUrl"] = HaruLauncher.Catalog.PortWatchBase + "/mods/#" + Uri.EscapeDataString(id);
            return entry;
        }

        // ------------------------------------------------------------------ Installed State

        public static List<Dictionary<string, object>> Installed()
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            try
            {
                if (!File.Exists(Paths.InstalledModsFile)) return list;
                object parsed = Json.Parse(File.ReadAllText(Paths.InstalledModsFile));
                list = Json.List(parsed);
            }
            catch { }
            return list;
        }

        private static void SaveInstalled(List<Dictionary<string, object>> list)
        {
            try
            {
                Paths.Ensure(Paths.State);
                File.WriteAllText(Paths.InstalledModsFile, Json.Serialize(list));
            }
            catch (Exception ex) { Log.Write("mods.save", ex.Message); }
        }

        public static Dictionary<string, object> InstalledState(string id)
        {
            foreach (Dictionary<string, object> mod in Installed())
            {
                if (string.Equals(Json.Str(Json.Opt(mod, "id"), ""), id, StringComparison.OrdinalIgnoreCase)) return mod;
            }
            return null;
        }

        // ------------------------------------------------------------------ 1-Click Automatic Install

        public static Dictionary<string, object> Install(string id, string targetBuild)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            List<Dictionary<string, object>> catalog = Catalog(false);
            Dictionary<string, object> source = null;
            foreach (Dictionary<string, object> mod in catalog)
            {
                if (Json.Str(Json.Opt(mod, "id"), "") == id) { source = mod; break; }
            }
            if (source == null)
            {
                foreach (Dictionary<string, object> mod in ViexMods.Catalog(false))
                {
                    if (Json.Str(Json.Opt(mod, "id"), "") == id) { source = mod; break; }
                }
            }
            if (source == null)
            {
                result["error"] = "Mod não encontrado no catálogo.";
                return result;
            }

            string repo = Json.Str(Json.Opt(source, "repo"), "");
            if (repo.Length == 0)
            {
                string siteUrl = Json.Str(Json.Opt(source, "siteUrl"), "");
                if (siteUrl.Length > 0)
                {
                    result["openUrl"] = siteUrl;
                    result["error"] = "Este mod não possui pacote GitHub direto — abrindo página oficial.";
                }
                else
                {
                    result["error"] = "Este mod não possui pacote público para instalação automática.";
                }
                return result;
            }

            Dictionary<string, object> previousInstall = InstalledState(id);
            Dictionary<string, object> release = LatestRelease(repo);
            string assetUrl = "";
            string assetName = "";
            string version = "";

            if (release != null)
            {
                version = Json.Str(Json.Opt(release, "tag_name"), "");
                Dictionary<string, object> best = SelectBestModAsset(release);
                if (best != null)
                {
                    assetUrl = Json.Str(Json.Opt(best, "browser_download_url"), "");
                    assetName = Json.Str(Json.Opt(best, "name"), "asset.zip");
                }
            }

            if (assetUrl.Length == 0)
            {
                if (previousInstall != null && previousInstall.Count > 0)
                {
                    result["error"] = "Nenhum pacote compatível encontrado para atualização.";
                    return result;
                }
                assetUrl = "https://github.com/" + repo + "/archive/refs/heads/main.zip";
                assetName = repo.Replace('/', '-') + "-source.zip";
                version = version.Length > 0 ? version : "main";
            }

            bool enabled = previousInstall == null || Json.Bool(Json.Opt(previousInstall, "enabled"), true);
            string modDir = Path.Combine(Workspace.ModsCatalog, id) + (enabled ? "" : ".disabled");
            Paths.Ensure(modDir);
            string safeAsset = Regex.Replace(Path.GetFileName(assetName), @"[^A-Za-z0-9._-]", "_");
            if (safeAsset.Length == 0) safeAsset = "asset.zip";
            string archive = Path.Combine(Paths.Ensure(Paths.Cache), "mod-" + HaruLauncher.Catalog.Slug(id) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-" + safeAsset);

            result["downloadUrl"] = assetUrl;
            result["version"] = version;
            result["stage"] = "downloading";

            DownloadJob job = Downloads.Start(Json.Str(Json.Opt(source, "name"), id) + " (" + version + ")", assetUrl, archive, "mod");
            result["jobId"] = job.Id;
            if (!string.Equals(job.DestPath, archive, StringComparison.OrdinalIgnoreCase))
            {
                result["ok"] = true;
                result["message"] = "Download de '" + Json.Str(Json.Opt(source, "name"), id) + "' já está em andamento…";
                return result;
            }

            Dictionary<string, object> sourceSnapshot = source;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    while (job.Status == "queued" || job.Status == "downloading")
                    {
                        Thread.Sleep(350);
                    }
                    if (job.Status != "done")
                    {
                        Log.Write("mods.install", id + " download falhou: " + job.Error);
                        return;
                    }
                    lock (Updates.FilesLock)
                    {
                        string payload = Path.Combine(modDir, "payload");
                        if (Directory.Exists(payload))
                        {
                            try { Directory.Delete(payload, true); } catch { }
                        }
                        Paths.Ensure(payload);
                        if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            Net.ExtractZip(archive, payload, null);
                        else
                            File.Copy(archive, Path.Combine(payload, safeAsset), true);

                        FlattenSingleFolder(payload);

                        List<Dictionary<string, object>> installed = Installed();
                        Dictionary<string, object> record = new Dictionary<string, object>();
                        record["id"] = id;
                        record["name"] = Json.Str(Json.Opt(sourceSnapshot, "name"), id);
                        record["repo"] = repo;
                        record["version"] = version;
                        record["category"] = Json.Str(Json.Opt(sourceSnapshot, "category"), "other");
                        record["path"] = modDir;
                        record["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                        record["enabled"] = enabled;
                        record["targetBuild"] = targetBuild ?? "";

                        bool replaced = false;
                        for (int i = 0; i < installed.Count; i++)
                        {
                            if (string.Equals(Json.Str(installed[i]["id"], ""), id, StringComparison.OrdinalIgnoreCase))
                            {
                                installed[i] = record;
                                replaced = true;
                                break;
                            }
                        }
                        if (!replaced) installed.Insert(0, record);
                        SaveInstalled(installed);

                        LocalMods.WriteManifest(
                            modDir,
                            Json.Str(Json.Opt(sourceSnapshot, "name"), id),
                            Json.Str(Json.Opt(sourceSnapshot, "description"), Json.Str(Json.Opt(sourceSnapshot, "summary"), "")),
                            Json.Str(Json.Opt(sourceSnapshot, "sourceName"), "PortWatch VI"),
                            repo,
                            version,
                            Json.Str(Json.Opt(sourceSnapshot, "category"), "other"),
                            Json.Str(Json.Opt(sourceSnapshot, "banner"), ""),
                            Json.Str(Json.Opt(sourceSnapshot, "icon"), ""));

                        LiveSync.SyncModsToAllBuilds("install");
                        LiveSync.Bump("mods", "Mod '" + Json.Str(Json.Opt(sourceSnapshot, "name"), id) + "' instalado e vinculado em todos os ports");
                    }

                    Log.Write("mods.install", id + " instalado (" + version + ")");
                }
                catch (Exception ex)
                {
                    Log.Write("mods.install", id + " -> " + ex.Message);
                }
                finally
                {
                    try { if (File.Exists(archive)) File.Delete(archive); } catch { }
                }
            });

            result["ok"] = true;
            result["message"] = "Instalando automaticamente '" + Json.Str(Json.Opt(source, "name"), id) + "'…";
            return result;
        }

        internal static void FlattenSingleFolder(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                string[] children = Directory.GetDirectories(dir);
                if (children.Length != 1) return;
                if (Directory.GetFiles(dir).Length != 0) return;

                string inner = children[0];
                string innerName = Path.GetFileName(inner);
                if (IsStructuralModFolder(innerName)) return;

                string[] innerFiles = Directory.GetFiles(inner);
                string[] innerDirs = Directory.GetDirectories(inner);
                if (innerFiles.Length == 0 && innerDirs.Length == 0) return;

                // Move wrapper aside first so a nested subfolder with the same name cannot collide.
                string tempRoot = Path.Combine(dir, "__flatten_" + Guid.NewGuid().ToString("N"));
                Directory.Move(inner, tempRoot);

                foreach (string file in Directory.GetFiles(tempRoot))
                {
                    string destFile = Path.Combine(dir, Path.GetFileName(file));
                    if (File.Exists(destFile)) File.Delete(destFile);
                    File.Move(file, destFile);
                }
                foreach (string sub in Directory.GetDirectories(tempRoot))
                {
                    string destSub = Path.Combine(dir, Path.GetFileName(sub));
                    MoveMergeDirectory(sub, destSub);
                }
                try { Directory.Delete(tempRoot, true); } catch { }
            }
            catch { }
        }

        private static bool IsStructuralModFolder(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            switch (name.ToLowerInvariant())
            {
                case "plugins":
                case "scripts":
                case "mods":
                case "profiles":
                case "bin":
                case "packs":
                case "gtm":
                case "menyoostuff":
                case "data":
                case "custom-radios":
                case "runtime":
                case "config":
                    return true;
                default:
                    return false;
            }
        }

        private static void MoveMergeDirectory(string src, string dst)
        {
            if (!Directory.Exists(dst))
            {
                Directory.Move(src, dst);
                return;
            }
            foreach (string file in Directory.GetFiles(src))
            {
                string destFile = Path.Combine(dst, Path.GetFileName(file));
                if (File.Exists(destFile)) File.Delete(destFile);
                File.Move(file, destFile);
            }
            foreach (string sub in Directory.GetDirectories(src))
            {
                MoveMergeDirectory(sub, Path.Combine(dst, Path.GetFileName(sub)));
            }
            try { Directory.Delete(src, true); } catch { }
        }

        public static void SyncClancyPlugins(string buildDir)
        {
            LiveSync.SyncModsToAllBuilds("launch");
        }

        public static void DeployToBuild(string id, string payloadDir, string buildId)
        {
            LiveSync.SyncModsToAllBuilds("deploy");
        }

        public static Dictionary<string, object> Uninstall(string id, bool removeFiles)
        {
            if (!removeFiles) return LocalMods.Toggle(id, false);
            return LocalMods.Remove(id);
        }

        public static Dictionary<string, object> Toggle(string id, bool enabled)
        {
            return LocalMods.Toggle(id, enabled);
        }

        // ------------------------------------------------------------------ GitHub Release Lookup

        public static Dictionary<string, object> LatestRelease(string repo)
        {
            return LatestRelease(repo, false);
        }

        public static Dictionary<string, object> LatestRelease(string repo, bool forceRefresh)
        {
            try
            {
                string path = Path.Combine(Paths.Ensure(Paths.Cache), "gh-" + repo.Replace('/', '_') + ".json");
                if (File.Exists(path))
                {
                    FileInfo info = new FileInfo(path);
                    TimeSpan age = DateTime.Now - info.LastWriteTime;
                    if ((!forceRefresh && age < TimeSpan.FromHours(3)) ||
                        (forceRefresh && age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(60)))
                    {
                        Dictionary<string, object> cached = Json.Obj(Json.Parse(File.ReadAllText(path)));
                        if (cached.Count > 0 && (!forceRefresh || Json.Str(Json.Opt(cached, "tag_name"), "").Length > 0))
                            return cached;
                    }
                }

                bool triedApi = false;
                if (DateTime.UtcNow >= _ghApiCooldownUntil)
                {
                    triedApi = true;
                    string raw = Net.Get("https://api.github.com/repos/" + repo + "/releases/latest", 20000);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        object parsed = Json.Parse(raw);
                        if (parsed != null && parsed is Dictionary<string, object>)
                        {
                            Dictionary<string, object> map = Json.Obj(parsed);
                            if (map.ContainsKey("tag_name"))
                            {
                                File.WriteAllText(path, raw);
                                return map;
                            }
                        }
                    }
                }

                Dictionary<string, object> htmlRel = ReleaseFromHtml(repo);
                if (htmlRel != null)
                {
                    if (triedApi) _ghApiCooldownUntil = DateTime.UtcNow.AddMinutes(20);
                    try
                    {
                        File.WriteAllText(path, Json.Serialize(htmlRel));
                    }
                    catch { }
                }
                return htmlRel;
            }
            catch { return null; }
        }

        private static Dictionary<string, object> ReleaseFromHtml(string repo)
        {
            try
            {
                string finalUri;
                string html = Net.GetWithUri("https://github.com/" + repo + "/releases/latest", 20000, out finalUri);
                if (string.IsNullOrEmpty(html)) return null;

                Match tagMatch = Regex.Match(finalUri ?? "", "/releases/tag/([^/?#]+)");
                string tag = tagMatch.Success ? tagMatch.Groups[1].Value : "";

                List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
                HashSet<string> seen = new HashSet<string>();

                if (tag.Length > 0)
                {
                    string assetsHtml = Net.Get("https://github.com/" + repo + "/releases/expanded_assets/" + tag, 20000);
                    if (!string.IsNullOrEmpty(assetsHtml))
                    {
                        MatchCollection links = Regex.Matches(assetsHtml, "href=\"(/" + Regex.Escape(repo) + "/releases/download/[^\"]+)\"", RegexOptions.IgnoreCase);
                        foreach (Match link in links)
                        {
                            string path = link.Groups[1].Value;
                            if (!seen.Add(path)) continue;
                            assets.Add(new Dictionary<string, object>
                            {
                                { "name", Path.GetFileName(path) },
                                { "size", 0 },
                                { "browser_download_url", "https://github.com" + path },
                                { "download_count", 0 }
                            });
                        }
                    }
                }

                if (assets.Count == 0)
                {
                    MatchCollection links = Regex.Matches(html, "href=\"(/" + Regex.Escape(repo) + "/releases/download/[^\"]+)\"", RegexOptions.IgnoreCase);
                    foreach (Match link in links)
                    {
                        string path = link.Groups[1].Value;
                        if (!seen.Add(path)) continue;
                        assets.Add(new Dictionary<string, object>
                        {
                            { "name", Path.GetFileName(path) },
                            { "size", 0 },
                            { "browser_download_url", "https://github.com" + path },
                            { "download_count", 0 }
                        });
                    }
                }

                if (assets.Count == 0 && tag.Length == 0) return null;

                Dictionary<string, object> release = new Dictionary<string, object>();
                release["tag_name"] = tag.Length > 0 ? tag : "latest";
                release["assets"] = assets;
                return release;
            }
            catch { return null; }
        }

        public static List<Dictionary<string, object>> ReleaseAssets(string repo)
        {
            List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
            Dictionary<string, object> release = LatestRelease(repo);
            if (release == null) return assets;
            foreach (Dictionary<string, object> asset in Json.List(Json.Opt(release, "assets")))
            {
                assets.Add(new Dictionary<string, object>
                {
                    { "name", Json.Str(Json.Opt(asset, "name"), "") },
                    { "size", Json.Int(Json.Opt(asset, "size"), 0) },
                    { "url", Json.Str(Json.Opt(asset, "browser_download_url"), "") },
                    { "downloads", Json.Int(Json.Opt(asset, "download_count"), 0) }
                });
            }
            return assets;
        }

        private static bool IsSkippedBuildTag(string tag)
        {
            string low = (tag ?? "").Trim().ToLowerInvariant();
            if (low.Length == 0) return true;
            return low.StartsWith("launcher-") ||
                   low.StartsWith("deps-") ||
                   low.StartsWith("engine-catalog") ||
                   low.StartsWith("catalog");
        }

        private static bool HasInstallableBuildAsset(List<Dictionary<string, object>> assets)
        {
            return Builds.SelectBuildPackage(assets, "", false, false) != null;
        }

        internal static Dictionary<string, object> ReleaseFromGitHubHtmlTag(string repo, string tag)
        {
            try
            {
                if (string.IsNullOrEmpty(repo) || string.IsNullOrEmpty(tag)) return null;
                string assetsHtml = Net.Get("https://github.com/" + repo + "/releases/expanded_assets/" + Uri.EscapeDataString(tag), 20000);
                if (string.IsNullOrEmpty(assetsHtml)) return null;
                List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                MatchCollection links = Regex.Matches(assetsHtml, "href=\"(/" + Regex.Escape(repo) + "/releases/download/[^\"]+)\"");
                foreach (Match link in links)
                {
                    string path = link.Groups[1].Value;
                    if (!seen.Add(path)) continue;
                    assets.Add(new Dictionary<string, object>
                    {
                        { "name", Path.GetFileName(path) },
                        { "size", 0 },
                        { "browser_download_url", "https://github.com" + path },
                        { "download_count", 0 }
                    });
                }
                if (assets.Count == 0) return null;
                return new Dictionary<string, object>
                {
                    { "tag_name", tag },
                    { "assets", assets }
                };
            }
            catch { return null; }
        }

        internal static Dictionary<string, object> ReleaseByTag(string ghRepo, string tag)
        {
            if (string.IsNullOrEmpty(ghRepo) || string.IsNullOrEmpty(tag)) return null;
            try
            {
                if (DateTime.UtcNow >= _ghApiCooldownUntil)
                {
                    string raw = Net.Get("https://api.github.com/repos/" + ghRepo + "/releases/tags/" + Uri.EscapeDataString(tag), 20000);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        Dictionary<string, object> map = Json.Obj(Json.Parse(raw));
                        if (map.ContainsKey("tag_name")) return map;
                    }
                }
            }
            catch { }
            return ReleaseFromGitHubHtmlTag(ghRepo, tag);
        }

        internal static Dictionary<string, object> LatestBuildReleaseAny(string repo, string repoUrl, bool forceRefresh)
        {
            string ghRepo;
            string giteaHost;
            string giteaOwnerRepo;
            LocalMods.NormalizeRepoSpec(repo, repoUrl, out ghRepo, out giteaHost, out giteaOwnerRepo);

            if (!string.IsNullOrEmpty(ghRepo))
            {
                // Our own port ships early-access builds as pre-releases: offer the newest one, stable or not.
                bool earlyAccess = string.Equals(ghRepo, "luiksksk/frankenstein", StringComparison.OrdinalIgnoreCase);
                Dictionary<string, object> ghRel = earlyAccess ? null : LatestRelease(ghRepo, forceRefresh);
                if (ghRel != null)
                {
                    string lTag = Json.Str(Json.Opt(ghRel, "tag_name"), "");
                    List<Dictionary<string, object>> lAssets = Json.List(Json.Opt(ghRel, "assets"));
                    if (!IsSkippedBuildTag(lTag) && HasInstallableBuildAsset(lAssets))
                    {
                        ghRel["resolvedRepo"] = ghRepo;
                        ghRel["resolvedHost"] = "github.com";
                        return ghRel;
                    }
                }

                Dictionary<string, object> preFallback = null;
                string listRaw = Net.Get("https://api.github.com/repos/" + ghRepo + "/releases?per_page=10", 20000);
                if (!string.IsNullOrEmpty(listRaw))
                {
                    foreach (Dictionary<string, object> cand in Json.List(Json.Parse(listRaw)))
                    {
                        if (Json.Bool(Json.Opt(cand, "draft"), false)) continue;
                        string tag = Json.Str(Json.Opt(cand, "tag_name"), "");
                        if (IsSkippedBuildTag(tag)) continue;
                        List<Dictionary<string, object>> assets = Json.List(Json.Opt(cand, "assets"));
                        if (!HasInstallableBuildAsset(assets)) continue;
                        if (earlyAccess || !Json.Bool(Json.Opt(cand, "prerelease"), false))
                        {
                            cand["resolvedRepo"] = ghRepo;
                            cand["resolvedHost"] = "github.com";
                            return cand;
                        }
                        if (preFallback == null) preFallback = cand;
                    }
                    if (preFallback != null)
                    {
                        preFallback["resolvedRepo"] = ghRepo;
                        preFallback["resolvedHost"] = "github.com";
                        return preFallback;
                    }
                }

                // HTML fallback across recent releases (e.g. prereleases or API rate-limit 403)
                string html = Net.Get("https://github.com/" + ghRepo + "/releases", 20000);
                if (!string.IsNullOrEmpty(html))
                {
                    MatchCollection tags = Regex.Matches(html, "/" + Regex.Escape(ghRepo) + "/releases/tag/([^\"?#<>\\s]+)", RegexOptions.IgnoreCase);
                    HashSet<string> tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int probed = 0;
                    foreach (Match m in tags)
                    {
                        string tag = Uri.UnescapeDataString(m.Groups[1].Value);
                        if (!tried.Add(tag) || IsSkippedBuildTag(tag)) continue;
                        probed++;
                        Dictionary<string, object> htmlCand = ReleaseFromGitHubHtmlTag(ghRepo, tag);
                        if (htmlCand != null && HasInstallableBuildAsset(Json.List(Json.Opt(htmlCand, "assets"))))
                        {
                            htmlCand["resolvedRepo"] = ghRepo;
                            htmlCand["resolvedHost"] = "github.com";
                            return htmlCand;
                        }
                        if (probed >= 5) break;
                    }
                }

                if (ghRel != null)
                {
                    ghRel["resolvedRepo"] = ghRepo;
                    ghRel["resolvedHost"] = "github.com";
                }
                return ghRel;
            }

            if (string.IsNullOrEmpty(giteaHost) || string.IsNullOrEmpty(giteaOwnerRepo))
                return null;

            try
            {
                string cachePath = Path.Combine(
                    Paths.Ensure(Paths.Cache),
                    "gitea-build-" + giteaHost.Replace('.', '_') + "-" + giteaOwnerRepo.Replace('/', '_') + ".json");

                if (!forceRefresh && File.Exists(cachePath))
                {
                    FileInfo info = new FileInfo(cachePath);
                    if (DateTime.Now - info.LastWriteTime < TimeSpan.FromMinutes(20))
                    {
                        Dictionary<string, object> cached = Json.Obj(Json.Parse(File.ReadAllText(cachePath)));
                        if (cached != null && cached.Count > 0) return cached;
                    }
                }

                string apiUrl = "https://" + giteaHost + "/api/v1/repos/" + giteaOwnerRepo + "/releases?limit=15";
                string finalUri;
                string raw = Net.GetWithUri(apiUrl, 20000, out finalUri);
                string resolvedHost = giteaHost;
                try
                {
                    Uri fu;
                    if (!string.IsNullOrEmpty(finalUri) && Uri.TryCreate(finalUri, UriKind.Absolute, out fu) && !string.IsNullOrEmpty(fu.Host))
                        resolvedHost = fu.Host.ToLowerInvariant();
                }
                catch { }

                if (!string.IsNullOrEmpty(raw))
                {
                    Dictionary<string, object> preFallback = null;
                    Dictionary<string, object> anyFallback = null;
                    foreach (Dictionary<string, object> cand in Json.List(Json.Parse(raw)))
                    {
                        if (Json.Bool(Json.Opt(cand, "draft"), false)) continue;
                        string tag = Json.Str(Json.Opt(cand, "tag_name"), "");
                        if (IsSkippedBuildTag(tag)) continue;

                        List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
                        foreach (Dictionary<string, object> a in Json.List(Json.Opt(cand, "assets")))
                        {
                            string dl = Json.Str(Json.Opt(a, "browser_download_url"), "");
                            if (dl.Length == 0) continue;
                            assets.Add(new Dictionary<string, object>
                            {
                                { "name", Json.Str(Json.Opt(a, "name"), Path.GetFileName(dl)) },
                                { "size", Json.Int(Json.Opt(a, "size"), 0) },
                                { "browser_download_url", dl },
                                { "download_count", Json.Int(Json.Opt(a, "download_count"), 0) }
                            });
                        }

                        Dictionary<string, object> rel = new Dictionary<string, object>();
                        rel["tag_name"] = tag;
                        rel["assets"] = assets;
                        rel["resolvedHost"] = resolvedHost;
                        rel["resolvedRepo"] = resolvedHost + "/" + giteaOwnerRepo;

                        if (HasInstallableBuildAsset(assets))
                        {
                            if (!Json.Bool(Json.Opt(cand, "prerelease"), false))
                            {
                                try { File.WriteAllText(cachePath, Json.Serialize(rel)); } catch { }
                                return rel;
                            }
                            if (preFallback == null) preFallback = rel;
                        }
                        else if (anyFallback == null && assets.Count > 0)
                        {
                            anyFallback = rel;
                        }
                    }

                    Dictionary<string, object> chosen = preFallback ?? anyFallback;
                    if (chosen != null)
                    {
                        try { File.WriteAllText(cachePath, Json.Serialize(chosen)); } catch { }
                        return chosen;
                    }
                }
            }
            catch { }

            return null;
        }

        internal static Dictionary<string, object> LatestReleaseAny(string repo, string repoUrl, bool forceRefresh)
        {
            string ghRepo;
            string giteaHost;
            string giteaOwnerRepo;
            LocalMods.NormalizeRepoSpec(repo, repoUrl, out ghRepo, out giteaHost, out giteaOwnerRepo);

            if (!string.IsNullOrEmpty(ghRepo))
            {
                Dictionary<string, object> ghRel = LatestRelease(ghRepo, forceRefresh);
                if (ghRel != null) ghRel["resolvedRepo"] = ghRepo;
                return ghRel;
            }

            if (string.IsNullOrEmpty(giteaHost) || string.IsNullOrEmpty(giteaOwnerRepo))
                return null;

            try
            {
                string cachePath = Path.Combine(
                    Paths.Ensure(Paths.Cache),
                    "gitea-" + giteaHost.Replace('.', '_') + "-" + giteaOwnerRepo.Replace('/', '_') + ".json");

                if (!forceRefresh && File.Exists(cachePath))
                {
                    FileInfo info = new FileInfo(cachePath);
                    if (DateTime.Now - info.LastWriteTime < TimeSpan.FromHours(3))
                    {
                        Dictionary<string, object> cached = Json.Obj(Json.Parse(File.ReadAllText(cachePath)));
                        if (cached != null && cached.Count > 0) return cached;
                    }
                }

                string apiUrl = "https://" + giteaHost + "/api/v1/repos/" + giteaOwnerRepo + "/releases?limit=1";
                string raw = Net.Get(apiUrl, 20000);
                if (!string.IsNullOrEmpty(raw))
                {
                    List<Dictionary<string, object>> list = Json.List(Json.Parse(raw));
                    if (list.Count > 0)
                    {
                        Dictionary<string, object> first = list[0];
                        string tag = Json.Str(Json.Opt(first, "tag_name"), "");
                        if (tag.Length > 0)
                        {
                            List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
                            foreach (Dictionary<string, object> a in Json.List(Json.Opt(first, "assets")))
                            {
                                string dl = Json.Str(Json.Opt(a, "browser_download_url"), "");
                                if (dl.Length == 0) continue;
                                assets.Add(new Dictionary<string, object>
                                {
                                    { "name", Json.Str(Json.Opt(a, "name"), Path.GetFileName(dl)) },
                                    { "size", Json.Int(Json.Opt(a, "size"), 0) },
                                    { "browser_download_url", dl },
                                    { "download_count", Json.Int(Json.Opt(a, "download_count"), 0) }
                                });
                            }
                            Dictionary<string, object> rel = new Dictionary<string, object>();
                            rel["tag_name"] = tag;
                            rel["assets"] = assets;
                            rel["resolvedRepo"] = giteaHost + "/" + giteaOwnerRepo;
                            try { File.WriteAllText(cachePath, Json.Serialize(rel)); } catch { }
                            return rel;
                        }
                    }
                }

                // Fallback: Gitea/Forgejo README mirroring releases on GitHub (e.g. git.gtahub.st/Ethanfel/Vice-Phone)
                foreach (string branch in new[] { "main", "master" })
                {
                    string readme = Net.Get("https://" + giteaHost + "/" + giteaOwnerRepo + "/raw/branch/" + branch + "/README.md", 20000);
                    if (string.IsNullOrEmpty(readme)) continue;
                    Match m = Regex.Match(readme, @"https://github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)/releases/", RegexOptions.IgnoreCase);
                    if (!m.Success) continue;
                    string mirrorRepo = m.Groups[1].Value;
                    Dictionary<string, object> ghMirror = LatestRelease(mirrorRepo, forceRefresh);
                    if (ghMirror != null)
                    {
                        ghMirror["resolvedRepo"] = mirrorRepo;
                        try { File.WriteAllText(cachePath, Json.Serialize(ghMirror)); } catch { }
                        return ghMirror;
                    }
                }
            }
            catch { }

            return null;
        }

        internal static Dictionary<string, object> SelectBestModAsset(Dictionary<string, object> release)
        {
            if (release == null) return null;
            List<Dictionary<string, object>> assets = Json.List(Json.Opt(release, "assets"));
            Dictionary<string, object> zipBest = null;
            Dictionary<string, object> otherBest = null;
            Dictionary<string, object> kelvaroqFallback = null;
            Dictionary<string, object> scriptFallback = null;
            foreach (Dictionary<string, object> asset in assets)
            {
                string name = Json.Str(Json.Opt(asset, "name"), "").ToLowerInvariant();
                if (name.Length == 0) continue;
                if (name.Contains("source") || name.Contains("linux") || name.Contains("-sdk") ||
                    name.Contains("build-assets") ||
                    name.EndsWith(".sha256") || name.EndsWith(".sig") || name.Contains("sha256sums") ||
                    name.EndsWith(".apk") || name.EndsWith(".txt") || name.EndsWith(".md"))
                    continue;
                if (name.EndsWith(".zip"))
                {
                    if (name.Contains("runner-bundle")) return asset;
                    if (name.Contains("kelvaroq")) { if (kelvaroqFallback == null) kelvaroqFallback = asset; continue; }
                    if (zipBest == null) zipBest = asset;
                    continue;
                }
                if (otherBest == null && (name.EndsWith(".asi") || name.EndsWith(".dll") || name.EndsWith(".7z") || name.EndsWith(".rar")))
                    otherBest = asset;
                else if (scriptFallback == null && (name.EndsWith(".luau") || name.EndsWith(".lua")))
                    scriptFallback = asset;
            }
            return zipBest ?? otherBest ?? kelvaroqFallback ?? scriptFallback;
        }

        private static void SaveOfflineCatalog(List<Dictionary<string, object>> mods)
        {
            try
            {
                Paths.Ensure(Paths.Cache);
                File.WriteAllText(Path.Combine(Paths.Cache, "mods-snapshot.json"), Json.Serialize(mods));
            }
            catch { }
        }

        private static List<Dictionary<string, object>> LoadOfflineCatalog()
        {
            try
            {
                string path = Path.Combine(Paths.Cache, "mods-snapshot.json");
                if (!File.Exists(path)) return new List<Dictionary<string, object>>();
                List<Dictionary<string, object>> list = Json.List(Json.Parse(File.ReadAllText(path)));
                foreach (Dictionary<string, object> entry in list)
                {
                    string id = Json.Str(Json.Opt(entry, "id"), "");
                    string site = Json.Str(Json.Opt(entry, "siteUrl"), "");
                    if (id.Length > 0 &&
                        (site.Length == 0 ||
                         site.IndexOf("/mods/?mod=", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         site.TrimEnd('/').Equals(HaruLauncher.Catalog.PortWatchBase + "/mods", StringComparison.OrdinalIgnoreCase)))
                    {
                        entry["siteUrl"] = HaruLauncher.Catalog.PortWatchBase + "/mods/#" + Uri.EscapeDataString(id);
                    }
                }
                return list;
            }
            catch { return new List<Dictionary<string, object>>(); }
        }
    }
}

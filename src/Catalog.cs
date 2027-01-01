using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class Catalog
    {
        public const string PortWatchUrl = "https://portwatch-vi.xyz/data/tracker.json";
        public const string PortWatchCommunityUrl = "https://portwatch-vi.xyz/data/community.json";
        public const string PortWatchModsUrl = "https://portwatch-vi.xyz/data/mods.json";
        public const string PortWatchLabModsUrl = "https://portwatch-vi.xyz/api/lab/mods";
        public const string PortWatchBase = "https://portwatch-vi.xyz";
        public const string ActivityUrl = "https://activity.wtf/api/builds";
        public const string ActivityBase = "https://activity.wtf";

        private static Dictionary<string, object> _buildsCache;
        private static DateTime _buildsCacheTime;
        private static bool _refreshing;
        private static readonly object Sync = new object();

        public static List<Dictionary<string, object>> Builds(bool forceRefresh)
        {
            lock (Sync)
            {
                if (!forceRefresh && _buildsCache != null)
                {
                    List<Dictionary<string, object>> cached = EnsureFeaturedBuilds(Json.List(Json.PathGetRaw(_buildsCache, "builds")));
                    if ((DateTime.Now - _buildsCacheTime).TotalMinutes >= 5 && !_refreshing)
                        StartBackgroundRefresh();
                    return cached;
                }

                if (!forceRefresh && _buildsCache == null)
                {
                    Dictionary<string, object> offline = LoadOffline();
                    if (offline != null)
                    {
                        List<Dictionary<string, object>> seed = EnsureFeaturedBuilds(Json.List(Json.PathGetRaw(offline, "builds")));
                        _buildsCache = new Dictionary<string, object>();
                        _buildsCache["builds"] = seed;
                        _buildsCache["updated"] = Json.Str(Json.Opt(offline, "updated"), "");
                        _buildsCache["online"] = false;
                        _buildsCacheTime = DateTime.MinValue;
                        StartBackgroundRefresh();
                        return seed;
                    }
                }
            }

            return FetchAndCache();
        }

        private static void StartBackgroundRefresh()
        {
            lock (Sync)
            {
                if (_refreshing) return;
                _refreshing = true;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { FetchAndCache(); }
                catch (Exception ex) { Log.Write("catalog.refresh", ex.Message); }
                finally { lock (Sync) { _refreshing = false; } }
            });
        }

        private static List<Dictionary<string, object>> FetchAndCache()
        {
            string[] raw = new string[3];
            Action<int>[] tasks = new Action<int>[]
            {
                delegate (int idx) { System.Threading.Interlocked.Exchange(ref raw[idx], Net.Get(PortWatchCommunityUrl, 10000)); },
                delegate (int idx) { System.Threading.Interlocked.Exchange(ref raw[idx], Net.Get(PortWatchUrl, 10000)); },
                delegate (int idx) { System.Threading.Interlocked.Exchange(ref raw[idx], Net.Get(ActivityUrl, 10000)); }
            };
            AsyncWork.RunParallelWithTimeout(tasks, 3, 12000, "catalog.fetch");

            string communityRaw = System.Threading.Interlocked.CompareExchange(ref raw[0], null, null) ?? "";
            string trackerRaw = System.Threading.Interlocked.CompareExchange(ref raw[1], null, null) ?? "";
            string activityRaw = System.Threading.Interlocked.CompareExchange(ref raw[2], null, null) ?? "";

            List<Dictionary<string, object>> builds = new List<Dictionary<string, object>>();
            bool online = false;

            List<Dictionary<string, object>> communityBuilds = ParsePortWatchCommunity(communityRaw);
            if (communityBuilds != null)
            {
                builds.AddRange(communityBuilds);
                online = true;
            }

            if (!string.IsNullOrEmpty(trackerRaw))
            {
                object tracker = Json.Parse(trackerRaw);
                List<Dictionary<string, object>> efforts = Json.List(Json.PathGetRaw(tracker, "efforts"));
                if (communityBuilds == null)
                    builds = MergePortWatch(builds, efforts);
                online = true;
            }

            List<Dictionary<string, object>> activityBuilds = ParseActivity(activityRaw);
            if (activityBuilds != null && activityBuilds.Count > 0)
            {
                builds.AddRange(activityBuilds);
                online = true;
            }

            if (builds.Count == 0)
            {
                Dictionary<string, object> offline = LoadOffline();
                if (offline != null)
                    builds = Json.List(Json.PathGetRaw(offline, "builds"));
            }

            builds = EnsureFeaturedBuilds(builds);

            lock (Sync)
            {
                _buildsCache = new Dictionary<string, object>();
                _buildsCache["builds"] = builds;
                _buildsCache["updated"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                _buildsCache["online"] = online;
                _buildsCacheTime = DateTime.Now;
            }

            SaveOffline(builds);
            return builds;
        }

        private static List<Dictionary<string, object>> EnsureFeaturedBuilds(List<Dictionary<string, object>> builds)
        {
            if (builds == null) builds = new List<Dictionary<string, object>>();
            builds.RemoveAll(build => string.Equals(Json.Str(Json.Opt(build, "source"), ""), "buildwatch", StringComparison.OrdinalIgnoreCase));
            // Strip discontinued Corote entries and deduplicate official featured builds
            builds.RemoveAll(build =>
            {
                string bid = Json.Str(Json.Opt(build, "id"), "");
                string brepo = Json.Str(Json.Opt(build, "repo"), "");
                string burl = Json.Str(Json.Opt(build, "repoUrl"), "");
                if (string.Equals(bid, "corote", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(brepo, "haruzitz/Corote", StringComparison.OrdinalIgnoreCase) ||
                    burl.IndexOf("haruzitz/Corote", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (string.Equals(bid, HaruLauncher.Builds.FrankensteinId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(brepo, "luiksksk/frankenstein", StringComparison.OrdinalIgnoreCase) ||
                    burl.IndexOf("luiksksk/frankenstein", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (bid == Cnf.BuildId) return true;
                return bid == "clancy" && Json.Str(Json.Opt(build, "source"), "") == "haru";
            });
            builds.Insert(0, HaruFeaturedBuild());
            builds.Insert(0, CnfFeaturedBuild());
            builds.Insert(0, FrankensteinFeaturedBuild());
            return builds;
        }

        public static bool IsOnline()
        {
            lock (Sync)
            {
                if (_buildsCache == null) return false;
                return Json.Bool(Json.Opt(_buildsCache, "online"), false);
            }
        }

        private static void CanonicalizeBuildRepo(Dictionary<string, object> entry)
        {
            if (entry == null) return;
            string repo = Json.Str(Json.Opt(entry, "repo"), "").Trim();
            string url = Json.Str(Json.Opt(entry, "repoUrl"), "").Trim();
            string gh, gHost, gRepo;
            LocalMods.NormalizeRepoSpec(repo, url, out gh, out gHost, out gRepo);
            if (!string.IsNullOrEmpty(gHost) && !string.IsNullOrEmpty(gRepo))
            {
                entry["repo"] = "";
                entry["repoUrl"] = "https://" + gHost + "/" + gRepo;
            }
            else if (!string.IsNullOrEmpty(gh))
            {
                entry["repo"] = gh;
                if (string.IsNullOrEmpty(url)) entry["repoUrl"] = "https://github.com/" + gh;
            }
        }

        private static List<Dictionary<string, object>> ParsePortWatchCommunity(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                Dictionary<string, object> root = Json.Obj(Json.Parse(raw));
                Dictionary<string, object> ranked = Json.Obj(Json.Opt(root, "builds"));
                List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
                foreach (KeyValuePair<string, object> pair in ranked)
                {
                    Dictionary<string, object> item = Json.Obj(pair.Value);
                    if (item.Count == 0 || Json.Str(Json.Opt(item, "status"), "testing") != "testing") continue;
                    Dictionary<string, object> selectedMode = BestPortWatchMode(item);
                    if (selectedMode == null) continue;
                    Dictionary<string, object> gta = Json.Obj(Json.Opt(selectedMode, "gta"));
                    Dictionary<string, object> lab = Json.Obj(Json.Opt(selectedMode, "lab"));
                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    string name = Json.Str(Json.Opt(item, "name"), pair.Key);
                    string repo = Json.Str(Json.Opt(item, "repo"), "");
                    entry["id"] = "pw-" + Slug(pair.Key);
                    entry["name"] = name;
                    entry["author"] = "";
                    entry["source"] = "portwatch";
                    entry["score"] = Json.Dbl(Json.Opt(lab, "score"), Json.Dbl(Json.Opt(selectedMode, "score"), 0));
                    entry["status"] = Json.Int(Json.Opt(gta, "playable"), 0) == 1 ? "Playable" : "In-Game";
                    entry["verified"] = true;
                    entry["vendor"] = PortWatchVendors(Json.Opt(selectedMode, "byVendor"));
                    entry["os"] = "windows";
                    entry["repo"] = repo;
                    entry["repoUrl"] = repo.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? repo : (repo.Length > 0 ? "https://github.com/" + repo : "");
                    entry["releasesUrl"] = "";
                    entry["fps"] = Json.Opt(gta, "fps");
                    entry["reportedVramGb"] = Json.Opt(gta, "vramGb");
                    entry["reportedRamGb"] = Json.Opt(gta, "ramGb");
                    entry["stability"] = Json.Opt(item, "worksShare");
                    entry["graphics"] = Json.Opt(gta, "render");
                    entry["story"] = Json.Opt(gta, "playable");
                    entry["testers"] = Json.Int(Json.Opt(selectedMode, "testers"), Json.Int(Json.Opt(item, "testers"), 0));
                    entry["summary"] = "Ranking PortWatch Lab · modo RT " + Json.Str(Json.Opt(item, "rt"), "off");
                    entry["pros"] = new List<string>();
                    entry["cons"] = new List<string>();
                    entry["nuked"] = false;
                    entry["sourceOrder"] = result.Count;
                    CanonicalizeBuildRepo(entry);
                    result.Add(entry);
                }

                result.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int score = Json.Dbl(Json.Opt(b, "score"), 0).CompareTo(Json.Dbl(Json.Opt(a, "score"), 0));
                    if (score != 0) return score;
                    int testers = Json.Int(Json.Opt(b, "testers"), 0).CompareTo(Json.Int(Json.Opt(a, "testers"), 0));
                    return testers != 0 ? testers : Json.Int(Json.Opt(a, "sourceOrder"), 0).CompareTo(Json.Int(Json.Opt(b, "sourceOrder"), 0));
                });
                for (int i = 0; i < result.Count; i++)
                {
                    result[i]["sourceRank"] = i + 1;
                    result[i].Remove("sourceOrder");
                }
                return result;
            }
            catch (Exception ex)
            {
                Log.Write("catalog.portwatch-community", ex.Message);
                return null;
            }
        }

        internal static List<Dictionary<string, object>> ParseActivity(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                Dictionary<string, object> root = Json.Obj(Json.Parse(raw));
                List<Dictionary<string, object>> items = Json.List(Json.Opt(root, "builds"));
                List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();

                foreach (Dictionary<string, object> item in items)
                {
                    if (item == null || item.Count == 0) continue;
                    string removedAt = Json.Str(Json.Opt(item, "removedAt"), "");
                    if (!string.IsNullOrEmpty(removedAt)) continue;

                    string origId = Json.Str(Json.Opt(item, "id"), "");
                    string name = Json.Str(Json.Opt(item, "name"), origId);
                    if (string.IsNullOrEmpty(name)) continue;
                    string rawId = Slug(string.IsNullOrEmpty(origId) ? name : origId);

                    Dictionary<string, object> metrics = Json.Obj(Json.Opt(item, "metrics"));
                    Dictionary<string, object> bench = Json.Obj(Json.Opt(item, "benchmark"));
                    Dictionary<string, object> scoreObj = Json.Obj(Json.Opt(item, "score"));

                    int scoreVal = Json.Int(Json.Opt(scoreObj, "value"), 0);
                    if (scoreVal <= 0)
                    {
                        double exact = Json.Dbl(Json.Opt(scoreObj, "exact"), 0);
                        if (exact > 0) scoreVal = (int)Math.Round(exact);
                    }

                    string repoUrl = Json.Str(Json.Opt(item, "repoUrl"), "");
                    string repoHost = Json.Str(Json.Opt(item, "repoHost"), "").ToLowerInvariant();
                    bool isGithub = repoHost == "github" ||
                        repoUrl.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase) >= 0;
                    string rawRepo = Json.Opt(item, "repo") as string ?? "";
                    if (isGithub && string.IsNullOrEmpty(rawRepo))
                    {
                        Match gm = Regex.Match(repoUrl, @"github\.com/([^/?#]+/[^/?#]+)", RegexOptions.IgnoreCase);
                        if (gm.Success) rawRepo = gm.Groups[1].Value.TrimEnd('.');
                    }

                    Dictionary<string, object> entry = new Dictionary<string, object>();
                    entry["id"] = "act-" + rawId;
                    entry["name"] = name;
                    entry["author"] = Json.Str(Json.Opt(item, "author"), "");
                    entry["avatar"] = Json.Str(Json.Opt(item, "avatarUrl"), "");
                    entry["source"] = "activity";
                    entry["score"] = scoreVal;
                    entry["sourceRank"] = Json.Int(Json.Opt(item, "rank"), result.Count + 1);
                    entry["status"] = Json.Str(Json.Opt(item, "status"), "Playable");
                    entry["verified"] = Json.Bool(Json.Opt(item, "verified"), false);
                    entry["vendor"] = VendorList(Json.Opt(item, "vendors"));
                    entry["os"] = Json.Str(Json.Opt(item, "os"), "windows");
                    entry["repo"] = isGithub ? rawRepo : "";
                    entry["repoUrl"] = repoUrl;
                    entry["releasesUrl"] = Json.Str(Json.Opt(item, "releasesUrl"), "");
                    entry["siteUrl"] = ActivityBase + "/build/" + Uri.EscapeDataString(string.IsNullOrEmpty(origId) ? rawId : origId);
                    entry["summary"] = Json.Str(Json.Opt(item, "summary"), "");
                    entry["updated"] = Json.Str(Json.Opt(item, "updatedAt"), "");

                    object fpsVal = ParseMetric(metrics, "fps");
                    if (fpsVal == null) fpsVal = ParseMetric(bench, "avgFps");
                    entry["fps"] = fpsVal;
                    entry["stability"] = ParseMetric(metrics, "stability");
                    entry["graphics"] = ParseMetric(metrics, "graphics");
                    entry["story"] = ParseMetric(metrics, "story");
                    entry["testGpu"] = Json.Str(Json.Opt(bench, "gpu"), "");
                    entry["pros"] = new List<string>();
                    entry["cons"] = new List<string>();
                    entry["orderFallback"] = result.Count;

                    if (rawId == "clancy-larp" || rawId == "clancy")
                        entry["installedId"] = "clancy";
                    else if (rawId == "victory-bogdy")
                        entry["installedId"] = "victory-bogdy";
                    else if (rawId == "kelvaroq" || rawId == "kelvaroq-private")
                    {
                        entry["isKelvaroq"] = true;
                        entry["installedId"] = Kelvaroq.BuildId;
                        entry["downloadUrl"] = Kelvaroq.DownloadUrl;
                        entry["docsUrl"] = Kelvaroq.DocsUrl;
                        entry["gitUrl"] = Kelvaroq.GitUrl;
                        entry["kelvaroqLocal"] = Kelvaroq.DetectStatus(false);
                    }

                    CanonicalizeBuildRepo(entry);
                    result.Add(entry);
                }

                result.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int rankCmp = Json.Int(Json.Opt(a, "sourceRank"), 9999).CompareTo(Json.Int(Json.Opt(b, "sourceRank"), 9999));
                    if (rankCmp != 0) return rankCmp;
                    int scoreCmp = Json.Int(Json.Opt(b, "score"), 0).CompareTo(Json.Int(Json.Opt(a, "score"), 0));
                    if (scoreCmp != 0) return scoreCmp;
                    return Json.Int(Json.Opt(a, "orderFallback"), 0).CompareTo(Json.Int(Json.Opt(b, "orderFallback"), 0));
                });
                for (int i = 0; i < result.Count; i++)
                {
                    result[i]["sourceRank"] = i + 1;
                    result[i].Remove("orderFallback");
                }
                return result;
            }
            catch (Exception ex)
            {
                Log.Write("catalog.activity", ex.Message);
                return null;
            }
        }

        public static Dictionary<string, object> CnfFeaturedBuild()
        {
            return new Dictionary<string, object>
            {
                { "id", Cnf.BuildId }, { "name", "CNF" }, { "author", "cnf" }, { "source", "haru" },
                { "status", "Playable" }, { "verified", false }, { "os", "windows" },
                { "vendor", new List<string> { "nvidia", "amd" } },
                { "repo", "" }, { "repoUrl", "" }, { "releasesUrl", "" }, { "version", Cnf.PackageVersion },
                { "summary", "Port D3D12 com DLSS/FSR, geração de quadros e menu próprio em F11. Baixe o pacote do autor e selecione o arquivo para instalar." }
            };
        }

        public static Dictionary<string, object> FrankensteinFeaturedBuild()
        {
            return new Dictionary<string, object>
            {
                { "id", HaruLauncher.Builds.FrankensteinId },
                { "name", "Frankenstein" },
                { "author", "luiksksk · Six Apples Oficial" },
                { "source", "haru" },
                { "exclusive", true },
                { "official", true },
                { "score", 92 },
                { "fps", 38 },
                { "reportedVramGb", 8 },
                { "reportedRamGb", 16 },
                { "stability", 0.9 },
                { "status", "Playable" },
                { "verified", true },
                { "vendor", new List<string> { "amd", "nvidia", "intel" } },
                { "os", "windows" },
                { "repo", "luiksksk/frankenstein" },
                { "repoUrl", "https://github.com/luiksksk/frankenstein" },
                { "releasesUrl", "https://github.com/luiksksk/frankenstein/releases" },
                { "version", "v0.2.2" },
                { "summary", "Port oficial em destaque do Six Apples Launcher (base Suspect Native 3.0.1 / GPL-3.0). Corrige superfícies pretas em AMD, reduz uso de VRAM, baixa DLSS/FSR/XeSS automaticamente e abre menu in-game em F1." },
                { "pros", new List<string>
                    {
                        "Correção de superfícies e texturas pretas em placas AMD",
                        "Auto-download de DLSS (RTX), FSR e XeSS + geração de quadros",
                        "Preset Média-alta e menor uso de VRAM para placas de 8 GB",
                        "Saves, controles e atualizações integrados ao Six Apples"
                    }
                },
                { "cons", new List<string> { "Primeira abertura prepara os shaders localmente (requer sua cópia legal 1.0.2.1)" } },
                { "sourceRank", 1 },
                { "customInstall", true }
            };
        }

        private static Dictionary<string, object> HaruFeaturedBuild()
        {
            return new Dictionary<string, object>
            {
                { "id", "clancy" },
                { "name", "Clancy Larp" },
                { "author", "ka1qux" },
                { "source", "haru" },
                { "score", 0 },
                { "status", "Compatível com AMD RX 6000+" },
                { "verified", false },
                { "vendor", new List<string> { "amd", "nvidia", "intel" } },
                { "os", "windows" },
                { "repo", "ka1qux/clancy-larp" },
                { "repoUrl", "https://github.com/ka1qux/clancy-larp" },
                { "releasesUrl", "" },
                { "summary", "Build Clancy Larp com suporte a AMD. Requer os arquivos locais do jogo." },
                { "pros", new List<string> { "AMD Radeon RX 6000 ou mais recente", "Joga com a cópia local do jogo" } },
                { "cons", new List<string> { "Primeira execução prepara DirectX Agility e FSR" } },
                { "sourceRank", 2 },
                { "customInstall", true }
            };
        }

        private static Dictionary<string, object> BestPortWatchMode(Dictionary<string, object> item)
        {
            Dictionary<string, object> modes = Json.Obj(Json.Opt(item, "modes"));
            Dictionary<string, object> best = null;
            foreach (string key in new string[] { "off", "on" })
            {
                Dictionary<string, object> mode = Json.Obj(Json.Opt(modes, key));
                if (mode.Count == 0) continue;
                int testers = Json.Int(Json.Opt(mode, "testers"), 0);
                if (testers < 25) continue;
                Dictionary<string, object> gta = Json.Obj(Json.Opt(mode, "gta"));
                Dictionary<string, object> need = Json.Obj(Json.Opt(mode, "need"));
                bool playable = Json.Int(Json.Opt(gta, "playable"), 0) == 1;
                if (playable && ((Json.Opt(gta, "fps") == null && Json.Int(Json.Opt(need, "perf"), 0) > 0) ||
                    (Json.Opt(gta, "render") == null && Json.Int(Json.Opt(need, "render"), 0) > 0) ||
                    (Json.Opt(gta, "vramGb") == null && Json.Opt(gta, "ramGb") == null && Json.Int(Json.Opt(need, "memory"), 0) > 0))) continue;
                double score = Json.Dbl(Json.PathGetRaw(mode, "lab.score"), Json.Dbl(Json.Opt(mode, "score"), 0));
                if (best == null || score > Json.Dbl(Json.PathGetRaw(best, "lab.score"), Json.Dbl(Json.Opt(best, "score"), 0)) ||
                    (score == Json.Dbl(Json.PathGetRaw(best, "lab.score"), Json.Dbl(Json.Opt(best, "score"), 0)) && testers > Json.Int(Json.Opt(best, "testers"), 0))) best = mode;
            }
            return best;
        }

        private static List<string> PortWatchVendors(object value)
        {
            List<string> vendors = new List<string>();
            Dictionary<string, object> map = Json.Obj(value);
            foreach (KeyValuePair<string, object> pair in map)
            {
                if (Json.Int(Json.Opt(Json.Obj(pair.Value), "reports"), 0) > 0)
                    vendors.Add(pair.Key.ToLowerInvariant());
            }
            return vendors;
        }

        private static List<string> VendorList(object value)
        {
            List<string> vendors = new List<string>();
            if (value is string)
            {
                vendors.Add(Json.Str(value, "unknown").ToLowerInvariant());
                return vendors;
            }
            foreach (object item in Json.Arr(value))
            {
                string v = Json.Str(item, "unknown").ToLowerInvariant();
                if (!vendors.Contains(v)) vendors.Add(v);
            }
            return vendors;
        }

        private static List<string> StringList(object value)
        {
            List<string> items = new List<string>();
            foreach (object item in Json.Arr(value))
            {
                string s = Json.Str(item, "");
                if (s.Length > 0) items.Add(s);
            }
            return items;
        }

        private static object ParseMetric(Dictionary<string, object> metrics, string key)
        {
            object raw = metrics.ContainsKey(key) ? metrics[key] : null;
            if (raw == null) return null;
            string s = Json.Str(raw, "");
            if (s == "N/A" || s.Length == 0) return null;
            double num = Json.Dbl(raw, -1);
            if (num >= 0) return num;
            Match m = Regex.Match(s.Replace(" ", ""), @"^([0-9]+(?:[.,][0-9]+)?)");
            if (m.Success)
            {
                double parsed;
                if (double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
            }
            return s;
        }

        private static List<Dictionary<string, object>> MergePortWatch(List<Dictionary<string, object>> builds,
                                                                     List<Dictionary<string, object>> efforts)
        {
            foreach (Dictionary<string, object> effort in efforts)
            {
                string name = Json.Str(Json.Opt(effort, "name"), "");
                if (name.Length == 0) continue;

                Dictionary<string, object> gta = Json.Obj(Json.Opt(effort, "gta"));
                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["id"] = "pw-" + Slug(name);
                entry["name"] = name;
                entry["author"] = Json.Str(Json.Opt(effort, "byline"), "");
                entry["source"] = "portwatch";
                entry["score"] = (int)Math.Round(Json.Dbl(Json.Opt(gta, "story"), 0) * 50 + Json.Dbl(Json.Opt(gta, "render"), 0) * 30
                                                 + Json.Dbl(Json.Opt(gta, "stability"), 0) * 20);
                entry["status"] = Json.Int(Json.Opt(gta, "playable"), 0) == 1 ? "Playable" : "In-Game";
                entry["verified"] = Json.Str(Json.Opt(effort, "verification"), "") == "portwatch";
                List<string> vendors = new List<string>();
                foreach (object v in Json.Arr(Json.Opt(effort, "gpu")))
                {
                    string vv = Json.Str(v, "").ToLowerInvariant();
                    if (vv.Length > 0 && !vendors.Contains(vv)) vendors.Add(vv);
                }
                entry["vendor"] = vendors;
                entry["os"] = "windows";
                string pwRepo = Json.Str(Json.Opt(effort, "repo"), "");
                entry["repoUrl"] = pwRepo.StartsWith("http") ? pwRepo : (pwRepo.Length > 0 ? "https://github.com/" + pwRepo : "");
                entry["branch"] = Json.Str(Json.Opt(effort, "branch"), "");
                entry["approach"] = Json.Str(Json.Opt(effort, "approach"), "");
                entry["summary"] = Json.Str(Json.Opt(effort, "summary"), "");
                entry["milestones"] = Json.Obj(gta);
                entry["fps"] = Json.Int(Json.Opt(gta, "fps"), 0) > 0 ? (object)Json.Int(Json.Opt(gta, "fps"), 0) : null;
                entry["stability"] = Json.Dbl(Json.Opt(gta, "stability"), 0);
                entry["graphics"] = Json.Dbl(Json.Opt(gta, "render"), 0);
                entry["story"] = Json.Dbl(Json.Opt(gta, "story"), 0);
                entry["pros"] = StringList(Json.Opt(effort, "highlights"));
                entry["cons"] = StringList(Json.Opt(effort, "blockers"));
                entry["stars"] = Json.Int(Json.PathGetRaw(effort, "stats.stars"), 0);
                entry["nuked"] = Json.Bool(Json.Opt(effort, "nuked"), false);
                builds.Add(entry);
            }
            return builds;
        }

        /// <summary>Scores a build against the local hardware and returns the recommendation.</summary>
        public static Dictionary<string, object> Recommend(List<Dictionary<string, object>> builds,
                                                           Dictionary<string, object> hardware)
        {
            string vendor = Json.Str(Json.PathGetRaw(hardware, "gpu.vendor"), "unknown");
            int vram = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            string tier = Json.Str(Json.Opt(hardware, "tier"), "medium");
            double targetFps = tier == "high" ? 45 : tier == "medium" ? 32 : 22;

            Dictionary<string, object> best = null;
            double bestScore = double.MinValue;

            foreach (Dictionary<string, object> build in builds)
            {
                double score = Score(build, vendor, vram, tier, targetFps);
                build["matchScore"] = Math.Round(score, 1);
                build["matchReasons"] = Reasons(build, vendor, vram, tier);
                bool hasEvidence = HasRecommendationEvidence(build, vendor, vram, Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 0));
                build["recommendationEligible"] = hasEvidence;
                if (hasEvidence && score > bestScore)
                {
                    bestScore = score;
                    best = build;
                }
            }

            Dictionary<string, object> result = new Dictionary<string, object>();
            result["recommendedId"] = best == null ? "" : Json.Str(Json.Opt(best, "id"), "");
            result["recommendedName"] = best == null ? "" : Json.Str(Json.Opt(best, "name"), "");
            result["recommendedScore"] = bestScore == double.MinValue ? 0 : Math.Round(bestScore, 1);
            result["targetFps"] = targetFps;
            result["tier"] = tier;
            return result;
        }

        private static bool HasRecommendationEvidence(Dictionary<string, object> build, string vendor, int vram, int ram)
        {
            if (Json.Bool(Json.Opt(build, "comingSoon"), false) ||
                vendor == "unknown" || vram <= 0 || ram <= 0 ||
                !VendorList(Json.Opt(build, "vendor")).Contains(vendor) ||
                !string.Equals(Json.Str(Json.Opt(build, "status"), ""), "playable", StringComparison.OrdinalIgnoreCase) ||
                Json.Bool(Json.Opt(build, "nuked"), false) ||
                Json.Dbl(Json.Opt(build, "fps"), 0) <= 0 ||
                Json.Str(Json.Opt(build, "repoUrl"), "").Length == 0) return false;
            double videoMemory = Json.Dbl(Json.Opt(build, "reportedVramGb"), 0) * 1024;
            double systemMemory = Json.Dbl(Json.Opt(build, "reportedRamGb"), 0) * 1024;
            if (videoMemory <= 0) videoMemory = ParseVramMb(Json.Str(Json.Opt(build, "testGpu"), ""));
            if (systemMemory <= 0) systemMemory = ParseVramMb(Json.Str(Json.Opt(build, "testRam"), ""));
            return videoMemory > 0 && systemMemory > 0 && videoMemory <= vram && systemMemory <= ram;
        }

        private static double Score(Dictionary<string, object> build, string vendor, int vram, string tier, double targetFps)
        {
            double score = 0;
            List<string> vendors = new List<string>();
            foreach (object v in Json.Arr(Json.Opt(build, "vendor"))) vendors.Add(Json.Str(v, "").ToLowerInvariant());

            if (vendors.Contains(vendor)) score += 45;
            else if (vendors.Contains("nvidia") || vendors.Contains("amd")) score -= 15;
            else score -= 60;

            if (Json.Bool(Json.Opt(build, "verified"), false)) score += 10;

            object fpsRaw = Json.Opt(build, "fps");
            if (fpsRaw != null)
            {
                double fps = Json.Dbl(fpsRaw, 0);
                if (fps > 0)
                {
                    double ratio = fps / targetFps;
                    if (ratio > 1.0) ratio = 1.0;
                    score += ratio * 30;
                    score += 8;   // project with real FPS measurements ranks above generic entries
                }
            }

            score += Json.Int(Json.Opt(build, "score"), 0) / 100.0 * 25;

            double stability = Json.Dbl(Json.Opt(build, "stability"), -1);
            if (stability >= 0)
            {
                if (stability <= 1.0) stability *= 100;
                score += Math.Min(15, stability / 100.0 * 15);
            }

            string repoUrl = Json.Str(Json.Opt(build, "repoUrl"), "");
            if (repoUrl.Length == 0) score -= 12;         // no repository means nothing to download

            int requiredVram = ParseVramMb(Json.Str(Json.Opt(build, "testGpu"), ""));
            if (requiredVram > 0)
            {
                if (vram >= requiredVram) score += 8;
                else score -= Math.Min(40, (requiredVram - vram) / 1024.0 * 12);
            }

            if (Json.Str(Json.Opt(build, "status"), "").ToLowerInvariant() == "playable") score += 6;
            if (Json.Bool(Json.Opt(build, "nuked"), false)) score -= 100;

            return score;
        }

        private static List<string> Reasons(Dictionary<string, object> build, string vendor, int vram, string tier)
        {
            List<string> reasons = new List<string>();
            List<string> vendors = new List<string>();
            foreach (object v in Json.Arr(Json.Opt(build, "vendor"))) vendors.Add(Json.Str(v, "").ToLowerInvariant());

            if (vendors.Contains(vendor)) reasons.Add(VendorLabel(vendor) + " consta no catálogo");
            else if (vendors.Count > 0) reasons.Add("Testado em " + string.Join(", ", VendorsLabel(vendors)));

            int requiredVram = (int)(Json.Dbl(Json.Opt(build, "reportedVramGb"), 0) * 1024);
            if (requiredVram <= 0) requiredVram = ParseVramMb(Json.Str(Json.Opt(build, "testGpu"), ""));
            if (requiredVram > 0)
            {
                reasons.Add(string.Format("VRAM de referência: {0:0.#} GB · seu PC: {1:0.#} GB", requiredVram / 1024.0, vram / 1024.0));
            }
            else
            {
                reasons.Add("VRAM não informado pelo projeto");
            }

            object fps = Json.Opt(build, "fps");
            if (fps != null) reasons.Add(string.Format(CultureInfo.InvariantCulture, "{0} FPS reportados", Json.Dbl(fps, 0).ToString("0.#", CultureInfo.InvariantCulture)));
            if (Json.Bool(Json.Opt(build, "verified"), false)) reasons.Add("Build verificado pelo tracker");
            reasons.Add("Nível de hardware: " + Hardware.TierLabel(tier));
            return reasons;
        }

        public static string VendorLabel(string vendor)
        {
            if (vendor == "nvidia") return "NVIDIA";
            if (vendor == "amd") return "AMD";
            if (vendor == "intel") return "Intel";
            return vendor;
        }

        private static string VendorsLabel(List<string> vendors)
        {
            List<string> labels = new List<string>();
            foreach (string v in vendors) labels.Add(VendorLabel(v));
            return string.Join(", ", labels.ToArray());
        }

        /// <summary>Extracts "16 GB" style memory hints from benchmark spec strings.</summary>
        public static int ParseVramMb(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return 0;
            Match m = Regex.Match(spec, @"(\d+(?:[.,]\d+)?)\s*(GB|MB|TB)", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            double value;
            if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return 0;
            string unit = m.Groups[2].Value.ToUpperInvariant();
            if (unit == "GB") return (int)(value * 1024);
            if (unit == "TB") return (int)(value * 1024 * 1024);
            return (int)value;
        }

        public static string Slug(string name)
        {
            if (string.IsNullOrEmpty(name)) return "item";
            string slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (slug.Length == 0) slug = "item";
            return slug;
        }

        private static void SaveOffline(List<Dictionary<string, object>> builds)
        {
            try
            {
                Paths.Ensure(Paths.Cache);
                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["updated"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                payload["builds"] = builds;
                File.WriteAllText(Path.Combine(Paths.Cache, "builds-snapshot.json"), Json.Serialize(payload));
            }
            catch { }
        }

        private static Dictionary<string, object> LoadOffline()
        {
            try
            {
                string path = Path.Combine(Paths.Cache, "builds-snapshot.json");
                if (!File.Exists(path)) return null;
                return Json.Obj(Json.Parse(File.ReadAllText(path)));
            }
            catch { return null; }
        }
    }
}

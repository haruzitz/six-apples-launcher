using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class ViexMods
    {
        private const string SiteBase = "https://viex.fun";
        private const string SupabaseBase = "https://c--46f7e1e2-ccec-4c90-81ef-ff6f21217e19-prod.lovable.cloud";
        private const string SupabaseKey = "sb_publishable_6sNZPduCxjKPG83RA5riFg__30r7zSU";

        private static readonly object Sync = new object();
        private static List<Dictionary<string, object>> _catalogCache;
        private static DateTime _catalogTime;

        public static volatile bool Offline;

        private static string OfflineCachePath
        {
            get { return Path.Combine(Paths.Ensure(Paths.Cache), "viex-catalog.json"); }
        }

        public static List<Dictionary<string, object>> Catalog(bool force)
        {
            lock (Sync)
            {
                if (!force && _catalogCache != null && (DateTime.Now - _catalogTime).TotalMinutes < 30)
                    return _catalogCache;

                List<Dictionary<string, object>> mods = new List<Dictionary<string, object>>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                string url = SupabaseBase +
                    "/rest/v1/mods?select=id,slug,name,description,owner_name,owner_avatar_url,repo_url,source_url,homepage_url,thumbnail_url,version,license,stars,downloads,tags,kind,compatibility,compatibility_evidence,source,archived,last_updated,first_seen,synced_at" +
                    "&hidden=eq.false&archived=eq.false&order=downloads.desc.nullslast,stars.desc.nullslast,last_updated.desc.nullslast&limit=1000";

                Dictionary<string, string> headers = new Dictionary<string, string>();
                headers["apikey"] = SupabaseKey;
                headers["Authorization"] = "Bearer " + SupabaseKey;

                string raw = Net.GetWithHeaders(url, 25000, headers);
                if (!string.IsNullOrEmpty(raw))
                {
                    try
                    {
                        List<Dictionary<string, object>> items = Json.List(Json.Parse(raw));
                        foreach (Dictionary<string, object> item in items)
                        {
                            string slug = Json.Str(Json.Opt(item, "slug"), "").Trim();
                            if (slug.Length == 0 || seen.Contains(slug)) continue;

                            List<string> tags = new List<string>();
                            bool isLauncherTag = false;
                            foreach (object tagObj in Json.Arr(Json.Opt(item, "tags")))
                            {
                                string tg = Json.Str(tagObj, "").Trim().ToLowerInvariant();
                                if (tg.Length == 0) continue;
                                if (tg == "launcher" || tg == "launchers")
                                {
                                    isLauncherTag = true;
                                    break;
                                }
                                if (!tags.Contains(tg)) tags.Add(tg);
                            }
                            if (isLauncherTag) continue;

                            seen.Add(slug);

                            string name = Json.Str(Json.Opt(item, "name"), slug).Trim();
                            if (name.Length == 0) name = slug;

                            string desc = Json.Str(Json.Opt(item, "description"), "").Trim();
                            string owner = Json.Str(Json.Opt(item, "owner_name"), "").Trim();
                            if (owner.Length == 0) owner = "VIEX";

                            string repoUrl = Json.Str(Json.Opt(item, "repo_url"), "").Trim();
                            string sourceUrl = Json.Str(Json.Opt(item, "source_url"), "").Trim();
                            if (repoUrl.Length == 0) repoUrl = sourceUrl;

                            string ghRepo = ExtractGithubRepo(repoUrl);
                            if (ghRepo.Length == 0) ghRepo = ExtractGithubRepo(sourceUrl);

                            string thumb = Json.Str(Json.Opt(item, "thumbnail_url"), "").Trim();
                            string avatar = Json.Str(Json.Opt(item, "owner_avatar_url"), "").Trim();
                            string version = Json.Str(Json.Opt(item, "version"), "").Trim();
                            string license = Json.Str(Json.Opt(item, "license"), "").Trim();
                            string kind = Json.Str(Json.Opt(item, "kind"), "").Trim().ToLowerInvariant();
                            string compat = Json.Str(Json.Opt(item, "compatibility"), "").Trim().ToLowerInvariant();
                            string compatEvidence = Json.Str(Json.Opt(item, "compatibility_evidence"), "").Trim();
                            string origin = Json.Str(Json.Opt(item, "source"), "").Trim();
                            string firstSeen = Json.Str(Json.Opt(item, "first_seen"), "").Trim();
                            string lastUpdated = Json.Str(Json.Opt(item, "last_updated"), "").Trim();
                            string syncedAt = Json.Str(Json.Opt(item, "synced_at"), "").Trim();
                            string modified = lastUpdated.Length > 0 ? lastUpdated : syncedAt;

                            int stars = Json.Int(Json.Opt(item, "stars"), 0);
                            int downloads = Json.Int(Json.Opt(item, "downloads"), 0);
                            int trending = (compat == "verified" ? 1000 : 0) + downloads + (stars * 5);

                            string category = MapCategory(tags, kind);

                            Dictionary<string, object> entry = new Dictionary<string, object>();
                            entry["id"] = "vx-" + HaruLauncher.Catalog.Slug(slug);
                            entry["viexSlug"] = slug;
                            entry["name"] = name;
                            entry["author"] = owner;
                            entry["repo"] = ghRepo;
                            entry["repoUrl"] = repoUrl;
                            entry["siteUrl"] = SiteBase + "/mods/" + Uri.EscapeDataString(slug);
                            entry["category"] = category;
                            entry["also"] = tags.ToArray();
                            entry["summary"] = desc;
                            entry["description"] = desc;
                            entry["banner"] = thumb;
                            entry["icon"] = thumb;
                            entry["avatar"] = avatar;
                            entry["stars"] = stars;
                            entry["downloads"] = downloads;
                            entry["likes"] = downloads;
                            entry["trending"] = trending;
                            entry["version"] = version;
                            entry["licence"] = license;
                            entry["compatibility"] = compat;
                            entry["compatibilityEvidence"] = compatEvidence;
                            entry["viexOrigin"] = origin;
                            entry["stale"] = false;
                            entry["works"] = new object[0];
                            entry["hasRelease"] = version.Length > 0 || ghRepo.Length > 0;
                            entry["hasImage"] = thumb.Length > 0;
                            entry["listedAt"] = firstSeen;
                            entry["modifiedAt"] = modified;
                            entry["pushedAt"] = modified;
                            entry["source"] = "viex";
                            entry["sourceName"] = "VIEX";
                            mods.Add(entry);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Write("viex.catalog", ex.Message);
                    }
                }

                Offline = mods.Count == 0;
                if (Offline)
                {
                    mods = LoadOfflineCatalog();
                }
                else
                {
                    mods.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                    {
                        int va = string.Equals(Json.Str(Json.Opt(a, "compatibility"), ""), "verified", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                        int vb = string.Equals(Json.Str(Json.Opt(b, "compatibility"), ""), "verified", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                        if (vb != va) return vb.CompareTo(va);
                        int dl = Json.Int(Json.Opt(b, "downloads"), 0).CompareTo(Json.Int(Json.Opt(a, "downloads"), 0));
                        if (dl != 0) return dl;
                        int st = Json.Int(Json.Opt(b, "stars"), 0).CompareTo(Json.Int(Json.Opt(a, "stars"), 0));
                        if (st != 0) return st;
                        return string.CompareOrdinal(Json.Str(Json.Opt(b, "modifiedAt"), ""), Json.Str(Json.Opt(a, "modifiedAt"), ""));
                    });
                    SaveOfflineCatalog(mods);
                }

                _catalogCache = mods;
                _catalogTime = DateTime.Now;
                return _catalogCache;
            }
        }

        private static string ExtractGithubRepo(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            Match m = Regex.Match(url.Trim(), @"^https?://(?:www\.)?github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            string repo = m.Groups[1].Value.Trim('/');
            if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                repo = repo.Substring(0, repo.Length - 4);
            return repo;
        }

        private static string MapCategory(List<string> tags, string kind)
        {
            foreach (string t in tags)
            {
                if (t == "vehicles" || t == "vehicle" || t == "car" || t == "cars") return "vehicules";
                if (t == "graphics" || t == "visual" || t == "reshade" || t == "shader" || t == "shaders") return "graphics";
                if (t == "ui" || t == "hud" || t == "menu" || t == "menus") return "menus";
                if (t == "multiplayer" || t == "server") return "multiplayer";
                if (t == "weapon" || t == "weapons") return "armes";
                if (t == "map" || t == "maps" || t == "environment") return "maps";
                if (t == "clothing" || t == "player" || t == "outfit") return "joueur";
                if (t == "utility" || t == "tool" || t == "tools") return "outils";
                if (t == "script" || t == "scripts" || t == "vise" || t == "gameplay") return "scripts";
            }
            if (kind == "dev_tool") return "outils";
            if (kind == "story_mode") return "scripts";
            return "other";
        }

        private static void SaveOfflineCatalog(List<Dictionary<string, object>> mods)
        {
            try
            {
                File.WriteAllText(OfflineCachePath, Json.Serialize(mods), new UTF8Encoding(false));
            }
            catch { }
        }

        private static List<Dictionary<string, object>> LoadOfflineCatalog()
        {
            try
            {
                if (File.Exists(OfflineCachePath))
                    return Json.List(Json.Parse(File.ReadAllText(OfflineCachePath, Encoding.UTF8)));
            }
            catch { }
            return new List<Dictionary<string, object>>();
        }
    }
}

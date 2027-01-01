using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HaruLauncher
{
    public static class SixMods
    {
        private const string SiteBase = "https://gta6-mods.fr";
        private static readonly object Sync = new object();
        private static readonly object DetailLock = new object();

        private static List<Dictionary<string, object>> _catalogCache;
        private static DateTime _catalogTime;
        private static Dictionary<string, object> _appInfoCache;
        private static DateTime _appInfoTime;
        private static readonly object AppInfoLock = new object();
        private static readonly Dictionary<int, KeyValuePair<DateTime, Dictionary<string, object>>> _detailCache =
            new Dictionary<int, KeyValuePair<DateTime, Dictionary<string, object>>>();

        public static volatile bool Offline;

        private static string OfflineCachePath
        {
            get { return Path.Combine(Paths.Ensure(Paths.Cache), "sixmods-catalog.json"); }
        }

        private static readonly Dictionary<int, string> CategoryMap = new Dictionary<int, string>
        {
            { 8, "vehicules" },
            { 9, "outils" },
            { 10, "joueur" },
            { 11, "scripts" },
            { 12, "maps" },
            { 13, "armes" },
            { 14, "peintures" },
            { 15, "divers" },
            { 267, "graphiques" }
        };

        // ------------------------------------------------------------------ Public Catalog

        public static List<Dictionary<string, object>> Catalog(bool force)
        {
            lock (Sync)
            {
                if (!force && _catalogCache != null && (DateTime.Now - _catalogTime).TotalMinutes < 30)
                {
                    foreach (Dictionary<string, object> cachedEntry in _catalogCache)
                    {
                        cachedEntry["siteUrl"] = NormalizeSiteUrl(
                            Json.Str(Json.Opt(cachedEntry, "siteUrl"), ""),
                            Json.Str(Json.Opt(cachedEntry, "slug"), ""));
                    }
                    return _catalogCache;
                }

                List<Dictionary<string, object>> mods = new List<Dictionary<string, object>>();
                HashSet<int> seenIds = new HashSet<int>();
                string langPrefix = CurrentLangPrefix();

                for (int page = 1; page <= 5; page++)
                {
                    string url = SiteBase + langPrefix + "/wp-json/wp/v2/mods?per_page=100&page=" + page + "&_embed=wp:featuredmedia,author";
                    string raw = Net.Get(url, 25000);
                    if (string.IsNullOrEmpty(raw))
                    {
                        if (page == 1) break;
                        continue;
                    }

                    List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
                    try
                    {
                        items = Json.List(Json.Parse(raw));
                    }
                    catch (Exception ex)
                    {
                        Log.Write("sixmods.catalog", "page " + page + ": " + ex.Message);
                        break;
                    }

                    if (items.Count == 0) break;

                    foreach (Dictionary<string, object> item in items)
                    {
                        int wpId = Json.Int(Json.Opt(item, "id"), 0);
                        if (wpId <= 0 || seenIds.Contains(wpId)) continue;
                        seenIds.Add(wpId);

                        string slug = Json.Str(Json.Opt(item, "slug"), "");
                        if (string.IsNullOrEmpty(slug)) slug = "mod-" + wpId;

                        string rawTitle = Json.Str(Json.PathGetRaw(item, "title.rendered"), slug);
                        string title = WebUtility.HtmlDecode(rawTitle ?? slug).Trim();
                        if (title.Length == 0) title = slug;

                        string author = "GTA6-Mods.fr";
                        Dictionary<string, object> emb = Json.Obj(Json.Opt(item, "_embedded"));
                        List<Dictionary<string, object>> authors = Json.List(Json.Opt(emb, "author"));
                        if (authors.Count > 0)
                        {
                            string aName = Json.Str(Json.Opt(authors[0], "name"), "").Trim();
                            if (aName.Length > 0) author = WebUtility.HtmlDecode(aName);
                        }

                        string banner = "";
                        string icon = "";
                        List<Dictionary<string, object>> media = Json.List(Json.Opt(emb, "wp:featuredmedia"));
                        if (media.Count > 0)
                        {
                            string m480 = Json.Str(Json.PathGetRaw(media[0], "media_details.sizes.gta-mod-480.source_url"), "");
                            string m960 = Json.Str(Json.PathGetRaw(media[0], "media_details.sizes.gta-mod-960.source_url"), "");
                            string full = Json.Str(Json.Opt(media[0], "source_url"), "");
                            banner = !string.IsNullOrEmpty(m960) ? m960 : (!string.IsNullOrEmpty(m480) ? m480 : full);
                            icon = !string.IsNullOrEmpty(m480) ? m480 : full;
                        }

                        string category = "divers";
                        foreach (object catObj in Json.Arr(Json.Opt(item, "mod_category")))
                        {
                            int cid = Json.Int(catObj, 0);
                            string mapped;
                            if (CategoryMap.TryGetValue(cid, out mapped))
                            {
                                category = mapped;
                                break;
                            }
                        }

                        string subCategory = ExtractSubCategory(item);

                        string dateGmt = Json.Str(Json.Opt(item, "date_gmt"), "");
                        string modGmt = Json.Str(Json.Opt(item, "modified_gmt"), dateGmt);
                        if (dateGmt.Length == 19 && !dateGmt.EndsWith("Z")) dateGmt += "Z";
                        if (modGmt.Length == 19 && !modGmt.EndsWith("Z")) modGmt += "Z";

                        string wpLink = Json.Str(Json.Opt(item, "link"), "").Trim();
                        string siteUrl = NormalizeSiteUrl(wpLink, slug);

                        Dictionary<string, object> entry = new Dictionary<string, object>();
                        entry["id"] = "gm-" + HaruLauncher.Catalog.Slug(slug);
                        entry["sixmodsId"] = wpId;
                        entry["slug"] = slug;
                        entry["name"] = title;
                        entry["author"] = author;
                        entry["repo"] = author;
                        entry["category"] = category;
                        entry["subCategory"] = subCategory;
                        entry["also"] = new object[0];
                        entry["likes"] = 0;
                        entry["stars"] = 0;
                        entry["trending"] = 0;
                        entry["stale"] = false;
                        entry["works"] = new object[0];
                        entry["hasRelease"] = true;
                        entry["hasImage"] = !string.IsNullOrEmpty(banner);
                        entry["banner"] = banner;
                        entry["icon"] = icon;
                        entry["avatar"] = "";
                        entry["description"] = "";
                        entry["summary"] = "";
                        entry["siteUrl"] = siteUrl;
                        entry["repoUrl"] = "";
                        entry["listedAt"] = dateGmt;
                        entry["modifiedAt"] = modGmt;
                        entry["pushedAt"] = modGmt;
                        entry["source"] = "sixmods";
                        entry["sourceName"] = "GTA6-Mods.fr";
                        mods.Add(entry);
                    }

                    if (items.Count < 100) break;
                }

                Offline = mods.Count == 0;
                if (Offline)
                    mods = LoadOfflineCatalog();
                else
                    SaveOfflineCatalog(mods);

                _catalogCache = mods;
                _catalogTime = DateTime.Now;
                return _catalogCache;
            }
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
                {
                    List<Dictionary<string, object>> list = Json.List(Json.Parse(File.ReadAllText(OfflineCachePath, Encoding.UTF8)));
                    foreach (Dictionary<string, object> entry in list)
                    {
                        string slug = Json.Str(Json.Opt(entry, "slug"), "");
                        string cur = Json.Str(Json.Opt(entry, "siteUrl"), "");
                        entry["siteUrl"] = NormalizeSiteUrl(cur, slug);
                    }
                    return list;
                }
            }
            catch { }
            return new List<Dictionary<string, object>>();
        }

        public static string CurrentLangPrefix()
        {
            string l = Convert.ToString(Config.Get("ui.language", "pt-BR") ?? "pt-BR").Trim().ToLowerInvariant();
            if (l.StartsWith("fr")) return "";
            if (l.StartsWith("pt")) return "/pt";
            if (l.StartsWith("es")) return "/es";
            if (l.StartsWith("de")) return "/de";
            if (l.StartsWith("it")) return "/it";
            if (l.StartsWith("ru")) return "/ru";
            if (l.StartsWith("zh")) return "/zh";
            if (l.StartsWith("ja")) return "/ja";
            if (l.StartsWith("ko")) return "/ko";
            if (l.StartsWith("pl")) return "/pl";
            if (l.StartsWith("tr")) return "/tr";
            return "/en";
        }

        public static string NormalizeSiteUrl(string url, string slug)
        {
            string pfx = CurrentLangPrefix();
            string u = (url ?? "").Trim();
            if (u.Length > 0)
            {
                Match m = Regex.Match(u, @"^https?://(?:www\.)?gta6-mods\.fr/(?:(?:pt|en|es|fr|de|it|ru|zh|ja|ko|pl|tr)/)?(.*)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string tail = m.Groups[1].Value.TrimStart('/');
                    return tail.Length > 0 ? (SiteBase + pfx + "/" + tail) : (SiteBase + pfx + "/");
                }
                if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    return u;
            }
            string s = (slug ?? "").Trim().Trim('/');
            return s.Length > 0 ? (SiteBase + pfx + "/" + Uri.EscapeDataString(s) + "/") : (SiteBase + pfx + "/");
        }

        // ------------------------------------------------------------------ On-demand Mod Detail

        public static Dictionary<string, object> Detail(int sixmodsId)
        {
            if (sixmodsId <= 0) return new Dictionary<string, object>();

            lock (DetailLock)
            {
                KeyValuePair<DateTime, Dictionary<string, object>> cached;
                if (_detailCache.TryGetValue(sixmodsId, out cached) &&
                    (DateTime.Now - cached.Key).TotalMinutes < 15)
                {
                    string cachedUrl = Json.Str(Json.Opt(cached.Value, "url"), "");
                    if (cachedUrl.Length > 0)
                        cached.Value["url"] = NormalizeSiteUrl(cachedUrl, Json.Str(Json.Opt(cached.Value, "slug"), ""));
                    return cached.Value;
                }
            }

            string raw = Net.Get(SiteBase + CurrentLangPrefix() + "/wp-json/sixmods/v1/mod/" + sixmodsId, 20000);
            if (string.IsNullOrEmpty(raw)) return new Dictionary<string, object>();

            try
            {
                Dictionary<string, object> data = Json.Obj(Json.Parse(raw));
                if (data.Count > 0)
                {
                    string detUrl = Json.Str(Json.Opt(data, "url"), "");
                    if (detUrl.Length > 0) data["url"] = NormalizeSiteUrl(detUrl, Json.Str(Json.Opt(data, "slug"), ""));
                    lock (DetailLock)
                    {
                        _detailCache[sixmodsId] = new KeyValuePair<DateTime, Dictionary<string, object>>(DateTime.Now, data);
                    }
                }
                return data;
            }
            catch (Exception ex)
            {
                Log.Write("sixmods.detail", sixmodsId + ": " + ex.Message);
                return new Dictionary<string, object>();
            }
        }

        // ------------------------------------------------------------------ Batch Update Check

        public static bool IsRemoteNewer(string remoteVer, string localVer, string remoteMod, string localMod)
        {
            string rVer = (remoteVer ?? "").Trim();
            string lVer = (localVer ?? "").Trim();
            string rMod = (remoteMod ?? "").Trim();
            string lMod = (localMod ?? "").Trim();

            if (rVer.Length > 0 && lVer.Length > 0)
            {
                int cmp = Updates.CompareTags(rVer, lVer);
                if (cmp > 0) return true;
                if (cmp < 0) return false;
            }
            else if (rVer.Length > 0 && lVer.Length == 0)
            {
                return true;
            }

            if (rMod.Length > 0 && lMod.Length > 0 && !string.Equals(rMod, lMod, StringComparison.OrdinalIgnoreCase))
            {
                DateTime rDt, lDt;
                if (DateTime.TryParse(rMod, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out rDt) &&
                    DateTime.TryParse(lMod, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out lDt))
                    return rDt > lDt;
                return true;
            }
            return false;
        }

        public static Dictionary<string, object> CheckInstalledUpdates()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            List<int> ids = new List<int>();
            Dictionary<int, Dictionary<string, object>> byId = new Dictionary<int, Dictionary<string, object>>();

            if (Directory.Exists(Workspace.ModsLocal))
            {
                foreach (string dir in Directory.GetDirectories(Workspace.ModsLocal))
                {
                    string mfPath = Path.Combine(dir, "mod.json");
                    if (!File.Exists(mfPath)) continue;
                    try
                    {
                        Dictionary<string, object> mf = Json.Obj(Json.Parse(File.ReadAllText(mfPath, Encoding.UTF8)));
                        int smId = Json.Int(Json.Opt(mf, "sixmodsId"), 0);
                        if (smId > 0 && !byId.ContainsKey(smId))
                        {
                            ids.Add(smId);
                            byId[smId] = mf;
                        }
                    }
                    catch { }
                }
            }

            List<Dictionary<string, object>> updates = new List<Dictionary<string, object>>();
            if (ids.Count > 0)
            {
                List<string> idStrs = new List<string>();
                foreach (int id in ids) idStrs.Add(id.ToString());
                string url = SiteBase + "/wp-json/sixmods/v1/mods?ids=" + string.Join(",", idStrs.ToArray());
                string raw = Net.Get(url, 20000);
                if (!string.IsNullOrEmpty(raw))
                {
                    try
                    {
                        object parsed = Json.Parse(raw);
                        foreach (Dictionary<string, object> remote in Json.List(Json.PathGetRaw(parsed, "mods")))
                        {
                            int rid = Json.Int(Json.Opt(remote, "id"), 0);
                            Dictionary<string, object> local;
                            if (!byId.TryGetValue(rid, out local)) continue;

                            string rVer = Json.Str(Json.Opt(remote, "version"), "");
                            string lVer = Json.Str(Json.Opt(local, "version"), "");
                            string rMod = Json.Str(Json.Opt(remote, "modified"), "");
                            string lMod = Json.Str(Json.Opt(local, "remoteModified"), "");

                            bool changed = IsRemoteNewer(rVer, lVer, rMod, lMod);
                            if (changed)
                            {
                                Dictionary<string, object> u = new Dictionary<string, object>();
                                u["sixmodsId"] = rid;
                                u["name"] = Json.Str(Json.Opt(local, "name"), "Mod #" + rid);
                                u["installedVersion"] = lVer;
                                u["latestVersion"] = rVer;
                                u["url"] = Json.Str(Json.Opt(remote, "url"), "");
                                updates.Add(u);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Write("sixmods.updates", ex.Message);
                    }
                }
            }

            res["ok"] = true;
            res["checked"] = ids.Count;
            res["updates"] = updates;
            return res;
        }

        // ------------------------------------------------------------------ Archive Import & Extraction

        public static Dictionary<string, object> ImportDownloadedArchive(string archivePath, int sixmodsId, string fallbackTitle, string fallbackUrl)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = false;

                try
                {
                    if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
                    {
                        result["error"] = "Arquivo baixado não encontrado.";
                        return result;
                    }

                    Dictionary<string, object> detail = sixmodsId > 0 ? Detail(sixmodsId) : new Dictionary<string, object>();
                    Dictionary<string, object> catEntry = FindCatalogBySixModsId(sixmodsId);

                    string name = Json.Str(Json.Opt(detail, "title"), "");
                    if (string.IsNullOrEmpty(name)) name = Json.Str(Json.Opt(catEntry, "name"), fallbackTitle ?? "");
                    if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(archivePath);
                    name = WebUtility.HtmlDecode(name).Trim();

                    string slug = Json.Str(Json.Opt(catEntry, "slug"), HaruLauncher.Catalog.Slug(name));
                    string id = "gm-" + HaruLauncher.Catalog.Slug(slug);
                    string target = Path.Combine(Workspace.ModsLocal, id);
                    string payload = Path.Combine(target, "payload");

                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    if (Directory.Exists(target + ".disabled")) Directory.Delete(target + ".disabled", true);
                    Paths.Ensure(payload);

                    string ext = (Path.GetExtension(archivePath) ?? "").ToLowerInvariant();
                    if (ext == ".zip")
                    {
                        Net.ExtractZip(archivePath, payload, null);
                    }
                    else if (ext == ".asi" || ext == ".dll" || ext == ".luau")
                    {
                        File.Copy(archivePath, Path.Combine(payload, Path.GetFileName(archivePath)), true);
                    }
                    else if (ext == ".rar" || ext == ".7z")
                    {
                        string extractErr;
                        if (!ExtractExternalArchive(archivePath, payload, ext, out extractErr))
                        {
                            result["error"] = extractErr;
                            return result;
                        }
                    }
                    else
                    {
                        result["error"] = "Formato não suportado: " + ext;
                        return result;
                    }

                    string version = Json.Str(Json.Opt(detail, "version"), "");
                    string author = Json.Str(Json.Opt(detail, "author"), Json.Str(Json.Opt(catEntry, "author"), ""));
                    string thumb = Json.Str(Json.Opt(detail, "thumb"), Json.Str(Json.Opt(catEntry, "banner"), ""));
                    string loader = Json.Str(Json.Opt(detail, "loader"), "");
                    string installText = Json.Str(Json.Opt(detail, "install_text"), "");
                    string siteUrl = NormalizeSiteUrl(Json.Str(Json.Opt(detail, "url"), Json.Str(Json.Opt(catEntry, "siteUrl"), fallbackUrl ?? "")), Json.Str(Json.Opt(catEntry, "slug"), ""));
                    string category = Json.Str(Json.Opt(catEntry, "category"), "scripts");
                    string remoteModified = Json.Str(Json.Opt(detail, "modified"), Json.Str(Json.Opt(catEntry, "modifiedAt"), ""));

                    Dictionary<string, object> manifest = new Dictionary<string, object>();
                    manifest["id"] = id;
                    manifest["name"] = name;
                    manifest["description"] = !string.IsNullOrEmpty(installText)
                        ? installText
                        : ("Instalado de GTA6-Mods.fr" + (string.IsNullOrEmpty(author) ? "" : " por " + author));
                    manifest["source"] = "GTA6-Mods.fr";
                    manifest["origin"] = "local";
                    manifest["category"] = category;
                    manifest["sixmodsId"] = sixmodsId;
                    manifest["version"] = version;
                    manifest["author"] = author;
                    manifest["loader"] = loader;
                    manifest["siteUrl"] = siteUrl;
                    manifest["banner"] = thumb;
                    manifest["icon"] = thumb;
                    manifest["remoteModified"] = remoteModified;
                    manifest["installedAt"] = DateTime.Now.ToString("o");

                    File.WriteAllText(Path.Combine(target, "mod.json"), Json.Serialize(manifest), new UTF8Encoding(false));

                    LiveSync.SyncModsToAllBuilds("sixmods");
                    LiveSync.Bump("mods", "Mod '" + name + "' instalado do GTA6-Mods.fr");

                    try { File.Delete(archivePath); } catch { }

                    result["ok"] = true;
                    result["id"] = id;
                    result["name"] = name;
                    result["version"] = version;
                    result["message"] = "Mod '" + name + "' instalado e sincronizado em todos os ports!";
                    Log.Write("sixmods.install", id + " (#" + sixmodsId + ") <- " + Path.GetFileName(archivePath));
                }
                catch (Exception ex)
                {
                    result["error"] = ex.Message;
                    Log.Write("sixmods.install.err", ex.ToString());
                }

                return result;
            }
        }

        private static Dictionary<string, object> FindCatalogBySixModsId(int sixmodsId)
        {
            if (sixmodsId <= 0 || _catalogCache == null) return new Dictionary<string, object>();
            foreach (Dictionary<string, object> m in _catalogCache)
            {
                if (Json.Int(Json.Opt(m, "sixmodsId"), 0) == sixmodsId) return m;
            }
            return new Dictionary<string, object>();
        }

        private static bool ExtractExternalArchive(string archivePath, string destDir, string ext, out string error)
        {
            error = "";
            string exe = null;
            string args = null;

            if (ext == ".rar")
            {
                string[] unrarCandidates = new[]
                {
                    @"C:\Program Files\WinRAR\UnRAR.exe",
                    @"C:\Program Files (x86)\WinRAR\UnRAR.exe",
                    @"C:\Program Files\7-Zip\7z.exe",
                    @"C:\Program Files (x86)\7-Zip\7z.exe"
                };
                foreach (string cand in unrarCandidates)
                {
                    if (!File.Exists(cand)) continue;
                    exe = cand;
                    if (cand.EndsWith("UnRAR.exe", StringComparison.OrdinalIgnoreCase))
                        args = "x -o+ -y \"" + archivePath + "\" \"" + destDir.TrimEnd('\\') + "\\\"";
                    else
                        args = "x -y -o\"" + destDir.TrimEnd('\\') + "\" \"" + archivePath + "\"";
                    break;
                }
                if (exe == null)
                {
                    exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                    args = "-xf \"" + archivePath + "\" -C \"" + destDir + "\"";
                }
            }
            else
            {
                string[] s7zCandidates = new[]
                {
                    @"C:\Program Files\7-Zip\7z.exe",
                    @"C:\Program Files (x86)\7-Zip\7z.exe"
                };
                foreach (string cand in s7zCandidates)
                {
                    if (!File.Exists(cand)) continue;
                    exe = cand;
                    args = "x -y -o\"" + destDir.TrimEnd('\\') + "\" \"" + archivePath + "\"";
                    break;
                }
                if (exe == null)
                {
                    exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                    args = "-xf \"" + archivePath + "\" -C \"" + destDir + "\"";
                }
            }

            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                error = "Nenhum extrator encontrado para arquivos " + ext + " (instale WinRAR ou 7-Zip).";
                return false;
            }

            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;

            using (Process p = Process.Start(psi))
            {
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit(120000);
                if (p.ExitCode != 0)
                {
                    error = "Falha ao extrair " + ext + " (código " + p.ExitCode + "): " + stderr.Trim();
                    return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ Interactive Download Window

        public static Dictionary<string, object> OpenInstallWindow(int sixmodsId, string title, string url)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            string pfx = CurrentLangPrefix();
            if (string.IsNullOrEmpty(url))
                url = sixmodsId > 0 ? (SiteBase + pfx + "/?p=" + sixmodsId) : (SiteBase + pfx + "/");
            else
                url = NormalizeSiteUrl(url, "");

            if (LauncherForm.OpenSixModsInstaller(sixmodsId, title ?? "GTA6-Mods.fr", url))
            {
                res["ok"] = true;
                res["mode"] = "webview";
                res["message"] = "Clique em Download na janela aberta: o mod será baixado e instalado automaticamente.";
                return res;
            }

            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            res["ok"] = true;
            res["mode"] = "browser";
            res["url"] = url;
            res["message"] = "Página aberta no navegador (modo sem interface).";
            return res;
        }

        public static bool IsSupportedArchiveName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            return low.EndsWith(".zip") || low.EndsWith(".rar") || low.EndsWith(".7z") ||
                   low.EndsWith(".asi") || low.EndsWith(".dll") || low.EndsWith(".luau");
        }

        private static string ExtractSubCategory(Dictionary<string, object> item)
        {
            try
            {
                foreach (object clsObj in Json.Arr(Json.Opt(item, "class_list")))
                {
                    string cls = Json.Str(clsObj, "").Trim();
                    if (cls.Length == 0) continue;
                    string rest = "";
                    string[] prefixes = new[]
                    {
                        "sous-categories-script-", "sous-categories-scripts-", "sous-categories-vehicules-",
                        "sous-categories-armes-", "sous-categories-maps-", "sous-categories-joueur-",
                        "sous-categories-divers-", "sous-categorie-graphismes-", "sous-categories-peintures-",
                        "sous-categories-", "sous-categorie-", "types-de-vehicules-", "types-armes-"
                    };
                    foreach (string pfx in prefixes)
                    {
                        if (cls.StartsWith(pfx, StringComparison.OrdinalIgnoreCase))
                        {
                            rest = cls.Substring(pfx.Length);
                            break;
                        }
                    }
                    if (rest.Length == 0) continue;
                    string[] words = rest.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
                    List<string> pretty = new List<string>();
                    foreach (string w in words)
                    {
                        if (w.Length == 1) pretty.Add(w.ToUpperInvariant());
                        else pretty.Add(char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant());
                    }
                    if (pretty.Count > 0) return string.Join(" ", pretty.ToArray());
                }
            }
            catch { }
            return "";
        }

        public static string FindInstalledAppExe()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string[] directCandidates = new[]
            {
                Path.Combine(local, "Programs", "6Mods", "6Mods.exe"),
                Path.Combine(local, "6Mods", "6Mods.exe"),
                Path.Combine(pf, "6Mods", "6Mods.exe"),
                Path.Combine(pf86, "6Mods", "6Mods.exe")
            };
            foreach (string cand in directCandidates)
            {
                if (!string.IsNullOrEmpty(cand) && File.Exists(cand)) return cand;
            }

            try
            {
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                    {
                        using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey uninst = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (uninst == null) continue;
                            foreach (string subName in uninst.GetSubKeyNames())
                            {
                                using (RegistryKey sub = uninst.OpenSubKey(subName))
                                {
                                    if (sub == null) continue;
                                    string dn = Convert.ToString(sub.GetValue("DisplayName") ?? "");
                                    if (dn.IndexOf("6Mods", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                    string loc = Convert.ToString(sub.GetValue("InstallLocation") ?? "").Trim('"');
                                    if (loc.Length > 0)
                                    {
                                        string exe = Path.Combine(loc, "6Mods.exe");
                                        if (File.Exists(exe)) return exe;
                                    }
                                    string icon = Convert.ToString(sub.GetValue("DisplayIcon") ?? "").Split(',')[0].Trim('"');
                                    if (icon.EndsWith("6Mods.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon))
                                        return icon;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        public static Dictionary<string, object> AppInfo(bool force)
        {
            Dictionary<string, object> cachedData = null;
            lock (AppInfoLock)
            {
                if (!force && _appInfoCache != null && (DateTime.Now - _appInfoTime).TotalMinutes < 30)
                    cachedData = new Dictionary<string, object>(_appInfoCache);
            }

            if (cachedData == null)
            {
                Dictionary<string, object> fetched = new Dictionary<string, object>();
                try
                {
                    string raw = Net.Get(SiteBase + "/wp-json/sixmods/v1/app", 15000);
                    if (!string.IsNullOrEmpty(raw))
                        fetched = Json.Obj(Json.Parse(raw));
                }
                catch (Exception ex)
                {
                    Log.Write("sixmods.app", ex.Message);
                }

                string url = Json.Str(Json.Opt(fetched, "url"), "");
                string sha = Json.Str(Json.Opt(fetched, "sha256"), "").Trim().ToLowerInvariant();
                string ver = Json.Str(Json.Opt(fetched, "version"), "");
                string home = Json.Str(Json.Opt(fetched, "home"), SiteBase + "/");

                cachedData = new Dictionary<string, object>();
                cachedData["ok"] = !string.IsNullOrEmpty(url) && Regex.IsMatch(sha, "^[a-f0-9]{64}$");
                cachedData["version"] = ver;
                cachedData["url"] = url;
                cachedData["sha256"] = sha;
                cachedData["home"] = home;

                lock (AppInfoLock)
                {
                    if ((bool)cachedData["ok"] || _appInfoCache == null)
                    {
                        _appInfoCache = new Dictionary<string, object>(cachedData);
                        _appInfoTime = DateTime.Now;
                    }
                    else
                    {
                        cachedData = new Dictionary<string, object>(_appInfoCache);
                    }
                }
            }

            string installedExe = FindInstalledAppExe();
            cachedData["installed"] = installedExe.Length > 0;
            cachedData["exePath"] = installedExe;
            return cachedData;
        }

        public static Dictionary<string, object> LaunchOrDownloadApp(string mode)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;

            Dictionary<string, object> info = AppInfo(false);
            string installedExe = Json.Str(Json.Opt(info, "exePath"), "");
            if (!string.IsNullOrEmpty(installedExe) && File.Exists(installedExe) &&
                !string.Equals(mode, "download", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(installedExe) { UseShellExecute = true });
                    res["ok"] = true;
                    res["launched"] = true;
                    res["exePath"] = installedExe;
                    res["message"] = "App oficial 6Mods aberto.";
                }
                catch (Exception ex)
                {
                    res["error"] = "Falha ao abrir 6Mods: " + ex.Message;
                }
                return res;
            }

            string url = Json.Str(Json.Opt(info, "url"), "");
            string expectedSha = Json.Str(Json.Opt(info, "sha256"), "").Trim().ToLowerInvariant();
            string version = Json.Str(Json.Opt(info, "version"), "latest");
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(expectedSha, "^[a-f0-9]{64}$"))
            {
                res["error"] = "Metadados do app oficial 6Mods indisponíveis no momento.";
                return res;
            }

            string safeVer = HaruLauncher.Catalog.Slug(version);
            if (safeVer.Length == 0) safeVer = "latest";
            string destExe = Path.Combine(Paths.Ensure(Paths.Cache), "6Mods-Setup-" + safeVer + ".exe");
            DownloadJob job = Downloads.Start("App oficial 6Mods v" + version, url, destExe, "tool");

            if (string.Equals(job.DestPath, destExe, StringComparison.OrdinalIgnoreCase))
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        while (job.Status == "queued" || job.Status == "downloading") Thread.Sleep(350);
                        if (job.Status != "done" || !File.Exists(destExe)) return;
                        string actualSha = "";
                        using (FileStream fs = File.OpenRead(destExe))
                        using (SHA256 sha = SHA256.Create())
                        {
                            byte[] hash = sha.ComputeHash(fs);
                            StringBuilder sb = new StringBuilder(hash.Length * 2);
                            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                            actualSha = sb.ToString();
                        }
                        if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                        {
                            job.Status = "error";
                            job.Error = "SHA-256 inválido no instalador do 6Mods (arquivo removido).";
                            Log.Write("sixmods.app.sha", "Expected " + expectedSha + " got " + actualSha);
                            try { File.Delete(destExe); } catch { }
                            return;
                        }
                        Process.Start(new ProcessStartInfo(destExe) { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        job.Status = "error";
                        job.Error = ex.Message;
                    }
                });
            }

            res["ok"] = true;
            res["jobId"] = job.Id;
            res["version"] = version;
            res["message"] = "Baixando instalador oficial 6Mods v" + version + " (verificação SHA-256 automática)…";
            return res;
        }
    }

    public class SixModsInstallForm : Form
    {
        private readonly int _sixmodsId;
        private readonly string _modTitle;
        private readonly string _targetUrl;
        private Label _statusLabel;
        private ProgressBar _progress;
        private WebView2 _web;
        private bool _navStarted;
        private bool _installing;

        public SixModsInstallForm(int sixmodsId, string title, string url)
        {
            _sixmodsId = sixmodsId;
            _modTitle = string.IsNullOrEmpty(title) ? ("Mod #" + sixmodsId) : title;
            _targetUrl = url;

            Text = "GTA6-Mods.fr — " + _modTitle;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1020, 760);
            MinimumSize = new Size(760, 560);
            BackColor = Color.FromArgb(18, 18, 24);

            try
            {
                using (Stream s = typeof(LauncherForm).Assembly.GetManifestResourceStream("Haru.AppIcon"))
                using (Icon ic = new Icon(s, SystemInformation.IconSize))
                    Icon = (Icon)ic.Clone();
            }
            catch { }

            Panel bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.FromArgb(26, 26, 36),
                Padding = new Padding(14, 8, 14, 8)
            };

            _statusLabel = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(236, 236, 244),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Clique em Download na página abaixo (e confirme a verificação, se aparecer) para instalar '" + _modTitle + "' automaticamente no Six Apples Launcher."
            };

            _progress = new ProgressBar
            {
                Dock = DockStyle.Right,
                Width = 180,
                Style = ProgressBarStyle.Continuous,
                Visible = false
            };

            bar.Controls.Add(_statusLabel);
            bar.Controls.Add(_progress);

            _web = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(18, 18, 24)
            };

            Controls.Add(_web);
            Controls.Add(bar);

            Shown += delegate { InitWeb(); };
            FormClosed += delegate { try { if (_web != null) _web.Dispose(); } catch { } };
        }

        private async void InitWeb()
        {
            if (_navStarted) return;
            _navStarted = true;
            try
            {
                CoreWebView2Environment env = LauncherForm.SharedWebViewEnv;
                if (env != null)
                {
                    bool needIsolated = false;
                    try
                    {
                        await _web.EnsureCoreWebView2Async(env);
                    }
                    catch
                    {
                        needIsolated = true;
                    }
                    if (needIsolated)
                    {
                        string isoDir = Path.Combine(Paths.State, "webview-sixmods");
                        Paths.Ensure(isoDir);
                        CoreWebView2Environment fallbackEnv = await CoreWebView2Environment.CreateAsync(null, isoDir, new CoreWebView2EnvironmentOptions());
                        await _web.EnsureCoreWebView2Async(fallbackEnv);
                    }
                }
                else
                {
                    string isoDir = Path.Combine(Paths.State, "webview-sixmods");
                    Paths.Ensure(isoDir);
                    env = await CoreWebView2Environment.CreateAsync(null, isoDir, new CoreWebView2EnvironmentOptions());
                    await _web.EnsureCoreWebView2Async(env);
                }
                if (IsDisposed || _web.CoreWebView2 == null) return;

                _web.CoreWebView2.DownloadStarting += OnDownloadStarting;
                _web.CoreWebView2.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs args)
                {
                    if (!string.IsNullOrEmpty(args.Uri))
                    {
                        args.Handled = true;
                        if (Kziox.IsPage(_targetUrl) && !Kziox.IsSiteUrl(args.Uri)) return; // ad pop-ups
                        _web.CoreWebView2.Navigate(args.Uri);
                    }
                };
                if (Kziox.IsPage(_targetUrl))
                {
                    SetStatus("Escolha a versão 3.4 (861 MB) e clique em Download. Espere os 30 segundos do site e clique em Download de novo.");
                    await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(Kziox.PageHelper);
                }
                _web.CoreWebView2.Navigate(_targetUrl);
            }
            catch (Exception ex)
            {
                Log.Write("sixmods.webview", ex.ToString());
                SetStatus("Erro ao abrir navegador embutido: " + ex.Message);
            }
        }

        private void OnDownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs args)
        {
            try
            {
                CoreWebView2DownloadOperation op = args.DownloadOperation;
                string origName = Path.GetFileName(args.ResultFilePath ?? "");
                if (origName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    origName.IndexOf("6Mods", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    args.Cancel = true;
                    SetStatus("Use o botão Download do mod para instalar direto no Six Apples (ou use o botão 'App 6Mods' na aba Meus Mods se quiser instalar o programa oficial).");
                    return;
                }

                if (Kziox.IsPage(_targetUrl) && !Kziox.IsPackageName(origName))
                {
                    args.Cancel = true;
                    SetStatus("Arquivo ignorado: não é o pacote do KZIOX REAL.");
                    return;
                }

                if (!SixMods.IsSupportedArchiveName(origName))
                    return;

                string safe = Fmt.Safe(origName);
                string destPath = Path.Combine(Paths.Ensure(Paths.Cache), "sixmods-" + _sixmodsId + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + "-" + safe);
                args.ResultFilePath = destPath;
                args.Handled = true;

                BeginInvoke(new Action(delegate
                {
                    _progress.Visible = true;
                    _progress.Value = 0;
                    SetStatus("Baixando " + origName + "...");
                }));

                op.BytesReceivedChanged += delegate
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    long got = op.BytesReceived;
                    long total = op.TotalBytesToReceive.HasValue ? (long)op.TotalBytesToReceive.Value : 0L;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (IsDisposed) return;
                            if (total > 0)
                            {
                                int pct = (int)Math.Min(100L, Math.Max(0L, (got * 100L) / total));
                                _progress.Style = ProgressBarStyle.Continuous;
                                _progress.Value = pct;
                                SetStatus("Baixando " + origName + ": " + Fmt.Bytes(got) + " / " + Fmt.Bytes(total) + " (" + pct + "%)");
                            }
                            else
                            {
                                _progress.Style = ProgressBarStyle.Marquee;
                                SetStatus("Baixando " + origName + ": " + Fmt.Bytes(got));
                            }
                        }));
                    }
                    catch { }
                };

                op.StateChanged += delegate
                {
                    if (IsDisposed) return;
                    if (op.State == CoreWebView2DownloadState.Completed)
                    {
                        if (_installing) return;
                        _installing = true;
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke(new Action(delegate
                                {
                                    if (IsDisposed) return;
                                    _progress.Style = ProgressBarStyle.Marquee;
                                    SetStatus("Extraindo e instalando '" + _modTitle + "' em todos os ports...");
                                }));
                            }
                            catch { }
                        }

                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                Dictionary<string, object> imp = Kziox.IsPage(_targetUrl)
                                    ? Kziox.Import(destPath, origName)
                                    : SixMods.ImportDownloadedArchive(destPath, _sixmodsId, _modTitle, _targetUrl);
                                if (IsDisposed || !IsHandleCreated) return;
                                try
                                {
                                    BeginInvoke(new Action(delegate
                                    {
                                        if (IsDisposed) return;
                                        _progress.Style = ProgressBarStyle.Continuous;
                                        if (Json.Bool(Json.Opt(imp, "ok"), false))
                                        {
                                            _progress.Value = 100;
                                            SetStatus(Json.Str(Json.Opt(imp, "message"), "Instalado com sucesso!"));
                                            if (Json.Bool(Json.Opt(imp, "keepOpen"), false)) { _installing = false; return; }
                                            System.Windows.Forms.Timer closeTimer = new System.Windows.Forms.Timer();
                                            closeTimer.Interval = 1100;
                                            closeTimer.Tick += delegate { closeTimer.Stop(); closeTimer.Dispose(); if (!IsDisposed) Close(); };
                                            closeTimer.Start();
                                        }
                                        else
                                        {
                                            _installing = false;
                                            SetStatus("Falha na instalação: " + Json.Str(Json.Opt(imp, "error"), "erro desconhecido"));
                                        }
                                    }));
                                }
                                catch { }
                            }
                            catch (Exception ex)
                            {
                                Log.Write("sixmods.install.bg", ex.Message);
                                _installing = false;
                                SetStatus("Falha na instalação: " + ex.Message);
                            }
                        });
                    }
                    else if (op.State == CoreWebView2DownloadState.Interrupted)
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke(new Action(delegate
                                {
                                    if (IsDisposed) return;
                                    _progress.Visible = false;
                                    SetStatus("Download interrompido (" + op.InterruptReason + "). Tente clicar em Download novamente.");
                                }));
                            }
                            catch { }
                        }
                    }
                };
            }
            catch (Exception ex)
            {
                SetStatus("Erro no download: " + ex.Message);
            }
        }

        private void SetStatus(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { if (!IsDisposed) _statusLabel.Text = text; })); } catch { }
            }
            else
            {
                _statusLabel.Text = text;
            }
        }
    }
}

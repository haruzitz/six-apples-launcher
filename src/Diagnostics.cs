using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class Diagnostics
    {
        private static readonly Regex SecretRegex = new Regex(
            @"(?i)(api[_-]?key|token|secret|password|authorization)\s*([:=])\s*([^\s""'&,;]+)",
            RegexOptions.Compiled);

        private static readonly string[] SkipDirNames = new string[]
        {
            ".git", "node_modules", "__pycache__"
        };

        public static string SanitizeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string res = text;
            try
            {
                string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProf))
                {
                    string userBack = userProf.TrimEnd('\\', '/');
                    string userFwd = userBack.Replace('\\', '/');
                    res = Regex.Replace(res, Regex.Escape(userBack), "<USER>", RegexOptions.IgnoreCase);
                    res = Regex.Replace(res, Regex.Escape(userFwd), "<USER>", RegexOptions.IgnoreCase);
                }
                string userName = Environment.UserName;
                if (!string.IsNullOrEmpty(userName) && userName.Length >= 2)
                {
                    string esc = Regex.Escape(userName);
                    res = Regex.Replace(res, @"([\\/][Uu]sers[\\/])" + esc + @"(?=[\\/""'\s,}\]]|$)", "$1<USER>", RegexOptions.IgnoreCase);
                    if (userName.Length >= 3)
                        res = Regex.Replace(res, @"(?i)(users[_\\/])" + esc + @"(?=[_\\/""'\s,}\]]|$)", "$1<USER>");
                    res = Regex.Replace(res, @"\b" + esc + @"\b", "<USER>", RegexOptions.IgnoreCase);
                }
                res = SecretRegex.Replace(res, "$1$2[REDACTED]");
            }
            catch { }
            return res;
        }

        private static object SanitizeObject(object val)
        {
            if (val == null) return null;
            string s = val as string;
            if (s != null) return SanitizeText(s);
            Dictionary<string, object> d = val as Dictionary<string, object>;
            if (d != null)
            {
                Dictionary<string, object> copy = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object> kv in d)
                    copy[kv.Key] = SanitizeObject(kv.Value);
                return copy;
            }
            System.Collections.IList list = val as System.Collections.IList;
            if (list != null)
            {
                List<object> copy = new List<object>();
                foreach (object item in list)
                    copy.Add(SanitizeObject(item));
                return copy;
            }
            return val;
        }

        private static bool ShouldSkipDirName(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            for (int i = 0; i < SkipDirNames.Length; i++)
            {
                if (string.Equals(name, SkipDirNames[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void CountDirFast(string dir, out int files, out long bytes)
        {
            files = 0;
            bytes = 0;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                Stack<string> stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0)
                {
                    string cur = stack.Pop();
                    try
                    {
                        foreach (string f in Directory.GetFiles(cur))
                        {
                            files++;
                            try { bytes += new FileInfo(f).Length; } catch { }
                        }
                    }
                    catch { }
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(cur))
                        {
                            if (!ShouldSkipDirName(Path.GetFileName(sub)))
                                stack.Push(sub);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static List<Dictionary<string, object>> ShallowInventory(string dir, int maxDepth, int maxEntries)
        {
            List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || maxEntries <= 0) return items;
            string rootNorm;
            try { rootNorm = Path.GetFullPath(dir).TrimEnd('\\', '/'); }
            catch { rootNorm = dir.TrimEnd('\\', '/'); }

            WalkInventory(rootNorm, rootNorm, 0, maxDepth, maxEntries, items);
            return items;
        }

        private static void WalkInventory(
            string rootNorm,
            string curDir,
            int depth,
            int maxDepth,
            int maxEntries,
            List<Dictionary<string, object>> items)
        {
            if (items.Count >= maxEntries || depth > maxDepth) return;
            string relDir = curDir.Length > rootNorm.Length
                ? curDir.Substring(rootNorm.Length).TrimStart('\\', '/')
                : "";
            string relLow = relDir.Replace('\\', '/').ToLowerInvariant();
            bool isDenseCache = relLow == "cache/shaders" || relLow == "cache/pipelines" ||
                                relLow.EndsWith("/cache/shaders") || relLow.EndsWith("/cache/pipelines");

            string[] files = new string[0];
            try { files = Directory.GetFiles(curDir); } catch { }

            if (isDenseCache)
            {
                int cnt;
                long total;
                CountDirFast(curDir, out cnt, out total);
                items.Add(new Dictionary<string, object>
                {
                    { "path", relDir.Length > 0 ? SanitizeText(relDir) : "." },
                    { "type", "dir-summary" },
                    { "files", cnt },
                    { "bytes", total }
                });
                return;
            }

            if (files.Length > 40)
            {
                long topBytes = 0;
                foreach (string f in files)
                {
                    try { topBytes += new FileInfo(f).Length; } catch { }
                }
                items.Add(new Dictionary<string, object>
                {
                    { "path", relDir.Length > 0 ? SanitizeText(relDir) : "." },
                    { "type", "files-summary" },
                    { "files", files.Length },
                    { "bytes", topBytes }
                });
            }
            else
            {
                foreach (string f in files)
                {
                    if (items.Count >= maxEntries) return;
                    long len = 0;
                    string mtime = "";
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        len = fi.Length;
                        mtime = fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                    }
                    catch { }
                    string rel = f.Length > rootNorm.Length ? f.Substring(rootNorm.Length).TrimStart('\\', '/') : Path.GetFileName(f);
                    items.Add(new Dictionary<string, object>
                    {
                        { "path", SanitizeText(rel) },
                        { "type", "file" },
                        { "bytes", len },
                        { "mtimeUtc", mtime }
                    });
                }
            }

            if (depth >= maxDepth) return;

            string[] subDirs = new string[0];
            try { subDirs = Directory.GetDirectories(curDir); } catch { }
            foreach (string sub in subDirs)
            {
                if (items.Count >= maxEntries) return;
                string leaf = Path.GetFileName(sub);
                if (ShouldSkipDirName(leaf)) continue;
                string subRel = sub.Length > rootNorm.Length ? sub.Substring(rootNorm.Length).TrimStart('\\', '/') : leaf;
                if (depth + 1 > maxDepth)
                {
                    int cnt;
                    long total;
                    CountDirFast(sub, out cnt, out total);
                    items.Add(new Dictionary<string, object>
                    {
                        { "path", SanitizeText(subRel) },
                        { "type", "dir" },
                        { "files", cnt },
                        { "bytes", total }
                    });
                }
                else
                {
                    items.Add(new Dictionary<string, object>
                    {
                        { "path", SanitizeText(subRel) },
                        { "type", "dir" }
                    });
                    WalkInventory(rootNorm, sub, depth + 1, maxDepth, maxEntries, items);
                }
            }
        }

        private static Dictionary<string, object> DirStats(string dir)
        {
            int files;
            long bytes;
            CountDirFast(dir, out files, out bytes);
            return new Dictionary<string, object>
            {
                { "exists", Directory.Exists(dir) },
                { "files", files },
                { "bytes", bytes }
            };
        }

        private static string ReadTailLines(string path, int tailCount)
        {
            try
            {
                if (!File.Exists(path)) return "";
                List<string> all = new List<string>();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                        all.Add(line);
                }
                int start = all.Count > tailCount ? all.Count - tailCount : 0;
                StringBuilder sb = new StringBuilder();
                for (int i = start; i < all.Count; i++)
                    sb.AppendLine(all[i]);
                return SanitizeText(sb.ToString());
            }
            catch (Exception ex) { return "[read error: " + SanitizeText(ex.Message) + "]"; }
        }

        private static string ReadHeadTailLines(string path, int headCount, int tailCount)
        {
            try
            {
                if (!File.Exists(path)) return "";
                List<string> all = new List<string>();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                        all.Add(line);
                }
                StringBuilder sb = new StringBuilder();
                if (all.Count <= headCount + tailCount)
                {
                    for (int i = 0; i < all.Count; i++)
                        sb.AppendLine(all[i]);
                }
                else
                {
                    for (int i = 0; i < headCount; i++)
                        sb.AppendLine(all[i]);
                    sb.AppendLine("... [" + (all.Count - headCount - tailCount) + " line(s) omitted] ...");
                    for (int i = all.Count - tailCount; i < all.Count; i++)
                        sb.AppendLine(all[i]);
                }
                return SanitizeText(sb.ToString());
            }
            catch (Exception ex) { return "[read error: " + SanitizeText(ex.Message) + "]"; }
        }

        private static string ReadAllSafe(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    return SanitizeText(sr.ReadToEnd());
                }
            }
            catch (Exception ex) { return "[read error: " + SanitizeText(ex.Message) + "]"; }
        }

        private static void WriteZipText(ZipArchive zip, string entryName, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (Stream s = entry.Open())
            using (StreamWriter sw = new StreamWriter(s, new UTF8Encoding(false)))
            {
                sw.Write(content ?? "");
            }
        }

        private static string FormatJsonPretty(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson)) return "{}";
            StringBuilder sb = new StringBuilder(rawJson.Length * 2);
            int indent = 0;
            bool inStr = false;
            bool escape = false;
            for (int i = 0; i < rawJson.Length; i++)
            {
                char c = rawJson[i];
                if (escape)
                {
                    sb.Append(c);
                    escape = false;
                    continue;
                }
                if (c == '\\' && inStr)
                {
                    sb.Append(c);
                    escape = true;
                    continue;
                }
                if (c == '"')
                {
                    inStr = !inStr;
                    sb.Append(c);
                    continue;
                }
                if (inStr)
                {
                    sb.Append(c);
                    continue;
                }
                if (c == '{' || c == '[')
                {
                    sb.Append(c);
                    if (i + 1 < rawJson.Length && rawJson[i + 1] != '}' && rawJson[i + 1] != ']')
                    {
                        sb.AppendLine();
                        indent++;
                        sb.Append(' ', indent * 2);
                    }
                }
                else if (c == '}' || c == ']')
                {
                    if (i > 0 && rawJson[i - 1] != '{' && rawJson[i - 1] != '[')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                    }
                    sb.Append(c);
                }
                else if (c == ',')
                {
                    sb.Append(c);
                    sb.AppendLine();
                    sb.Append(' ', indent * 2);
                }
                else if (c == ':')
                {
                    sb.Append(": ");
                }
                else if (!char.IsWhiteSpace(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string SafeFileToken(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unknown";
            return Regex.Replace(name, @"[^A-Za-z0-9._-]", "_");
        }

        public static Dictionary<string, object> ExportBundle(bool openFolder)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            try
            {
                Paths.Ensure(Paths.Logs);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string fileName = "six-apples-diagnostico-" + stamp + ".zip";
                string zipPath = Path.Combine(Paths.Logs, fileName);

                Dictionary<string, object> hw = null;
                try { hw = Hardware.Report(); } catch { hw = new Dictionary<string, object>(); }

                string gameFolder = "";
                bool gameValid = false;
                try
                {
                    gameFolder = Builds.GameFolder() ?? "";
                    gameValid = gameFolder.Length > 0 && GameSetup.Valid(gameFolder);
                }
                catch { }

                Dictionary<string, object> optStatus = new Dictionary<string, object>();
                try { optStatus["autoEnabled"] = Optimizer.IsAutoEnabled; } catch { }
                try { optStatus["mode"] = Optimizer.Mode; } catch { }
                try { optStatus["vramGuard"] = Optimizer.RecommendedVramGuard(hw); } catch { }

                List<Dictionary<string, object>> installedBuildInfo = new List<Dictionary<string, object>>();
                List<Dictionary<string, object>> builds = new List<Dictionary<string, object>>();
                try { builds = Builds.Installed(); } catch { }
                List<string> buildIds = new List<string>();
                foreach (Dictionary<string, object> b in builds)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid)) continue;
                    buildIds.Add(bid);
                    string bDir = Workspace.BuildFolder(bid);
                    string binDir = Path.Combine(bDir, "bin");
                    string dataDir = Path.Combine(bDir, "data");
                    string cacheDir = Path.Combine(bDir, "cache");
                    installedBuildInfo.Add(new Dictionary<string, object>
                    {
                        { "id", bid },
                        { "name", Json.Str(Json.Opt(b, "name"), bid) },
                        { "version", Json.Str(Json.Opt(b, "version"), "") },
                        { "exe", SanitizeText(Json.Str(Json.Opt(b, "exe"), "")) },
                        { "exeExists", Json.Bool(Json.Opt(b, "exeExists"), false) },
                        { "binEntries", ShallowInventory(binDir, 2, 120) },
                        { "dataInventory", ShallowInventory(dataDir, 5, 160) },
                        { "cacheSummary", new Dictionary<string, object>
                            {
                                { "shaders", DirStats(Path.Combine(cacheDir, "shaders")) },
                                { "pipelines", DirStats(Path.Combine(cacheDir, "pipelines")) },
                                { "images", DirStats(Path.Combine(cacheDir, "images")) },
                                { "dstorage", DirStats(Path.Combine(cacheDir, "dstorage")) }
                            }
                        }
                    });
                }

                Dictionary<string, object> savesSummary = new Dictionary<string, object>();
                try { savesSummary = Saves.LatestSaveSummary(); } catch { }
                string vaultRoot = "";
                try { vaultRoot = Saves.SharedVaultRoot; } catch { }

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

                List<Dictionary<string, object>> runnerDirs = new List<Dictionary<string, object>>();
                foreach (string name in new[] { "larp", "LarpCity", "vodka", "vodka-launcher", "VODKA-Launcher", "clancy", "bogdy", "victory", "Kelvaroq", "whiskey", "minixs", "kovak", "LauncherDoRafa" })
                {
                    string lp = Path.Combine(localApp, name);
                    if (Directory.Exists(lp))
                    {
                        runnerDirs.Add(new Dictionary<string, object>
                        {
                            { "path", SanitizeText(lp) },
                            { "entries", ShallowInventory(lp, 2, 80) }
                        });
                    }
                    string rp = Path.Combine(appData, name);
                    if (Directory.Exists(rp))
                    {
                        runnerDirs.Add(new Dictionary<string, object>
                        {
                            { "path", SanitizeText(rp) },
                            { "entries", ShallowInventory(rp, 2, 80) }
                        });
                    }
                }

                List<Dictionary<string, string>> vodkaCfgsRaw = new List<Dictionary<string, string>>();
                try { vodkaCfgsRaw = Migration.DiscoverVodkaConfigsForDiagnostics(); } catch { }
                List<Dictionary<string, object>> vodkaCfgs = new List<Dictionary<string, object>>();
                foreach (Dictionary<string, string> vc in vodkaCfgsRaw)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    foreach (KeyValuePair<string, string> kv in vc)
                        d[kv.Key] = SanitizeText(kv.Value);
                    vodkaCfgs.Add(d);
                }

                List<Dictionary<string, object>> docsDirs = new List<Dictionary<string, object>>();
                foreach (string sub in new[] { "GTA 6", "GTA VI", "Rockstar Games" })
                {
                    string dp = Path.Combine(docs, sub);
                    if (Directory.Exists(dp))
                    {
                        docsDirs.Add(new Dictionary<string, object>
                        {
                            { "path", SanitizeText(dp) },
                            { "entries", ShallowInventory(dp, 3, 100) }
                        });
                    }
                }

                Dictionary<string, object> summary = new Dictionary<string, object>
                {
                    { "generatedAtUtc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                    { "launcherVersion", AppUpdate.CurrentVersion },
                    { "managedInstall", AppUpdate.Managed },
                    { "root", SanitizeText(Paths.Root) },
                    { "gameFolder", SanitizeText(gameFolder) },
                    { "gameFolderValid", gameValid },
                    { "hardware", hw },
                    { "optimizer", optStatus },
                    { "installedBuilds", installedBuildInfo },
                    { "savesSummary", savesSummary },
                    { "vaultInventory", ShallowInventory(vaultRoot, 5, 160) },
                    { "externalInventory", new Dictionary<string, object>
                        {
                            { "runnerDirs", runnerDirs },
                            { "vodkaLauncherConfigs", vodkaCfgs },
                            { "documentsDirs", docsDirs }
                        }
                    }
                };

                Dictionary<string, object> discover = new Dictionary<string, object>();
                try { discover = Migration.Discover(true); } catch (Exception ex) { discover["error"] = ex.Message; }

                using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    WriteZipText(zip, "system-summary.json", FormatJsonPretty(Json.Serialize(SanitizeObject(summary))));
                    WriteZipText(zip, "migration-discover.json", FormatJsonPretty(Json.Serialize(SanitizeObject(discover))));

                    // Newest haru-launcher-*.log (last 500 lines)
                    try
                    {
                        string[] launcherLogs = Directory.GetFiles(Paths.Logs, "haru-launcher-*.log", SearchOption.TopDirectoryOnly);
                        if (launcherLogs.Length > 0)
                        {
                            Array.Sort(launcherLogs, StringComparer.OrdinalIgnoreCase);
                            string latest = launcherLogs[launcherLogs.Length - 1];
                            WriteZipText(zip, "logs/haru-launcher-latest.log", ReadTailLines(latest, 500));
                        }
                    }
                    catch { }

                    // play-*-latest.log (first 150 + last 300)
                    try
                    {
                        string[] playLogs = Directory.GetFiles(Paths.Logs, "play-*-latest.log", SearchOption.TopDirectoryOnly);
                        foreach (string pl in playLogs)
                        {
                            string entry = "logs/" + SafeFileToken(Path.GetFileName(pl));
                            WriteZipText(zip, entry, ReadHeadTailLines(pl, 150, 300));
                        }
                    }
                    catch { }

                    // Per-build crashes.log, settings.ini, bindings.ini
                    foreach (string bid in buildIds)
                    {
                        string safeId = SafeFileToken(bid);
                        string bDir = Workspace.BuildFolder(bid);
                        string crashLog = Path.Combine(bDir, "data", "7952987A", "crashes.log");
                        if (File.Exists(crashLog))
                            WriteZipText(zip, "logs/crashes-" + safeId + ".log", ReadTailLines(crashLog, 150));

                        string settingsIni = Path.Combine(bDir, "data", "7952987A", "settings.ini");
                        if (File.Exists(settingsIni))
                            WriteZipText(zip, "configs/" + safeId + "-settings.ini", ReadAllSafe(settingsIni));

                        string bindingsIni = Path.Combine(bDir, "bindings.ini");
                        if (!File.Exists(bindingsIni))
                            bindingsIni = Path.Combine(bDir, "bin", "bindings.ini");
                        if (File.Exists(bindingsIni))
                            WriteZipText(zip, "configs/" + safeId + "-bindings.ini", ReadAllSafe(bindingsIni));
                    }

                    // Up to 5 newest migration audit JSONs
                    try
                    {
                        if (Directory.Exists(Workspace.MigrationsRoot))
                        {
                            string[] migFiles = Directory.GetFiles(Workspace.MigrationsRoot, "*.json", SearchOption.TopDirectoryOnly);
                            Array.Sort(migFiles, StringComparer.OrdinalIgnoreCase);
                            int start = Math.Max(0, migFiles.Length - 5);
                            for (int i = start; i < migFiles.Length; i++)
                            {
                                string entry = "migrations/" + SafeFileToken(Path.GetFileName(migFiles[i]));
                                WriteZipText(zip, entry, ReadAllSafe(migFiles[i]));
                            }
                        }
                    }
                    catch { }

                    // Up to 3 newest ViceCrash reports (sanitized, capped to 64 KB each)
                    try
                    {
                        string vcDir = Path.Combine(localApp, "ViceSuite", "ViceCrash");
                        if (Directory.Exists(vcDir))
                        {
                            List<FileInfo> vcFiles = new List<FileInfo>();
                            foreach (string ext in new[] { "*.json", "*.log" })
                            {
                                foreach (string f in Directory.GetFiles(vcDir, ext, SearchOption.AllDirectories))
                                {
                                    try { vcFiles.Add(new FileInfo(f)); } catch { }
                                }
                            }
                            vcFiles.Sort(delegate(FileInfo a, FileInfo b)
                            {
                                return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                            });
                            int take = Math.Min(3, vcFiles.Count);
                            for (int i = 0; i < take; i++)
                            {
                                string content = ReadAllSafe(vcFiles[i].FullName);
                                if (content.Length > 65536)
                                    content = content.Substring(0, 65536) + "\r\n... [truncated at 64 KB]";
                                string entry = "logs/vicecrash-" + SafeFileToken(vcFiles[i].Name);
                                WriteZipText(zip, entry, content);
                            }
                        }
                    }
                    catch { }
                }

                long sizeBytes = 0;
                try { sizeBytes = new FileInfo(zipPath).Length; } catch { }

                if (openFolder)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + zipPath + "\"")
                        {
                            UseShellExecute = true
                        });
                    }
                    catch { }
                }

                res["ok"] = true;
                res["path"] = zipPath;
                res["fileName"] = fileName;
                res["sizeBytes"] = sizeBytes;
                res["sizeLabel"] = Fmt.Bytes(sizeBytes);
            }
            catch (Exception ex)
            {
                res["ok"] = false;
                res["error"] = ex.Message;
                Log.Write("diagnostics", "Falha ao exportar diagnostico: " + ex.ToString());
            }
            return res;
        }
    }
}

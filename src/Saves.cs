using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    public static class Saves
    {
        private static readonly Dictionary<string, List<Dictionary<string, object>>> ZipProgressCache =
            new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);

        public static bool AutoBackupOnPlay
        {
            get { return Json.Bool(Config.Get("saves.autoBackup", true), true); }
            set
            {
                Config.Set("saves.autoBackup", value);
                LiveSync.Bump("saves", value ? "Backup automático ao jogar ativado" : "Backup automático ao jogar desativado");
            }
        }

        public static string ActivePlayer
        {
            get { return Json.Str(Config.Get("saves.activePlayer", ""), ""); }
            set { Config.Set("saves.activePlayer", value ?? ""); }
        }

        public static string SharedVaultRoot
        {
            get { return Paths.Ensure(Path.Combine(Paths.Saves, "shared", "7952987A")); }
        }

        public static string PresetsDir
        {
            get { return Paths.Ensure(Path.Combine(Paths.Saves, "presets")); }
        }

        public static string PlayersDir
        {
            get { return Paths.Ensure(Path.Combine(Paths.Saves, "players")); }
        }

        // ------------------------------------------------------------------ ASAV Progress Parser

        public static List<Dictionary<string, object>> AllSlotsSummary()
        {
            LiveSync.Reconcile("saves-inspect");
            List<Dictionary<string, object>> slots = ParseFolderProgress(SharedVaultRoot);
            if (slots.Count == 0)
            {
                foreach (Dictionary<string, object> b in Builds.Installed())
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (string.IsNullOrEmpty(bid)) continue;
                    string root = Path.Combine(Workspace.BuildFolder(bid), "data", "7952987A");
                    slots = ParseFolderProgress(root);
                    if (slots.Count > 0) break;
                }
            }
            return slots;
        }

        public static Dictionary<string, object> LatestSaveSummary()
        {
            List<Dictionary<string, object>> slots = ParseFolderProgress(SharedVaultRoot);
            if (slots.Count > 0) return slots[0];
            Dictionary<string, object> empty = new Dictionary<string, object>();
            empty["hasSave"] = false;
            empty["mission"] = "";
            empty["percent"] = -1;
            empty["slot"] = "";
            empty["updatedAt"] = "";
            empty["slotCount"] = 0;
            return empty;
        }

        public static List<Dictionary<string, object>> ParseFolderProgress(string data79Root)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            try
            {
                if (string.IsNullOrEmpty(data79Root)) return list;
                string savesDir = Directory.Exists(Path.Combine(data79Root, "saves"))
                    ? Path.Combine(data79Root, "saves")
                    : data79Root;
                if (!Directory.Exists(savesDir)) return list;

                Dictionary<string, string> relToFull = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string f in Directory.GetFiles(savesDir, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(savesDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                    relToFull[rel] = f;
                }

                list = ParseSaveEntries(
                    relToFull.Keys,
                    delegate(string rel, int maxBytes)
                    {
                        string fp;
                        if (!relToFull.TryGetValue(rel, out fp) || !File.Exists(fp)) return null;
                        using (FileStream fs = new FileStream(fp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            return ReadHead(fs, maxBytes);
                        }
                    },
                    delegate(string rel)
                    {
                        string fp;
                        if (!relToFull.TryGetValue(rel, out fp) || !File.Exists(fp)) return DateTime.MinValue;
                        return File.GetLastWriteTime(fp);
                    });
            }
            catch { }
            return list;
        }

        public static List<Dictionary<string, object>> ParseZipProgress(string zipPath)
        {
            try
            {
                if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) return new List<Dictionary<string, object>>();
                FileInfo info = new FileInfo(zipPath);
                string cacheKey = zipPath + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                lock (ZipProgressCache)
                {
                    List<Dictionary<string, object>> cached;
                    if (ZipProgressCache.TryGetValue(cacheKey, out cached)) return cached;
                }

                List<Dictionary<string, object>> parsed;
                using (ZipArchive zip = ZipFile.OpenRead(zipPath))
                {
                    Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;
                        entries[e.FullName.Replace('\\', '/').TrimStart('/')] = e;
                    }
                    parsed = ParseSaveEntries(
                        entries.Keys,
                        delegate(string rel, int maxBytes)
                        {
                            ZipArchiveEntry e;
                            if (!entries.TryGetValue(rel, out e)) return null;
                            using (Stream s = e.Open()) return ReadHead(s, maxBytes);
                        },
                        delegate(string rel)
                        {
                            ZipArchiveEntry e;
                            if (!entries.TryGetValue(rel, out e)) return DateTime.MinValue;
                            return e.LastWriteTime.LocalDateTime;
                        });
                }

                lock (ZipProgressCache)
                {
                    ZipProgressCache[cacheKey] = parsed;
                }
                return parsed;
            }
            catch
            {
                return new List<Dictionary<string, object>>();
            }
        }

        private delegate byte[] HeadReader(string rel, int maxBytes);
        private delegate DateTime TimeReader(string rel);

        private static List<Dictionary<string, object>> ParseSaveEntries(IEnumerable<string> names, HeadReader head, TimeReader written)
        {
            Dictionary<string, int> bestVer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> bestManifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string n in names)
            {
                string[] parts = n.Split('/');
                if (parts.Length < 3) continue;
                if (!string.Equals(parts[parts.Length - 1], "manifest", StringComparison.OrdinalIgnoreCase)) continue;
                Match vm = Regex.Match(parts[parts.Length - 2], @"^v(\d{1,9})$", RegexOptions.IgnoreCase);
                if (!vm.Success) continue;
                int ver;
                if (!int.TryParse(vm.Groups[1].Value, out ver)) continue;

                string slotKey = string.Join("/", parts, 0, parts.Length - 2);
                int prev;
                if (!bestVer.TryGetValue(slotKey, out prev) || ver > prev)
                {
                    bestVer[slotKey] = ver;
                    bestManifest[slotKey] = n;
                }
            }

            List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
            foreach (KeyValuePair<string, string> kv in bestManifest)
            {
                try
                {
                    string manifestRel = kv.Value;
                    byte[] mBytes = head(manifestRel, 16384);
                    if (mBytes == null || mBytes.Length < 8) continue;
                    List<string> mStrings = ReadManifestStrings(mBytes);
                    string slotName = mStrings.Count > 0 ? mStrings[0] : "";
                    if (!Regex.IsMatch(slotName, @"^SARC\d{1,6}$", RegexOptions.IgnoreCase))
                    {
                        // Fallback: check folder name before ~
                        string folderLeaf = Path.GetFileName(kv.Key.Replace('/', '\\'));
                        int tilde = folderLeaf.IndexOf('~');
                        slotName = tilde > 0 ? folderLeaf.Substring(0, tilde) : folderLeaf;
                        if (!Regex.IsMatch(slotName, @"^SARC\d{1,6}$", RegexOptions.IgnoreCase)) continue;
                    }

                    int lastSlash = manifestRel.LastIndexOf('/');
                    string dirPrefix = lastSlash >= 0 ? manifestRel.Substring(0, lastSlash + 1) : "";

                    string mission = "";
                    int percent = -1;
                    double rawPercent = -1;
                    DateTime when = written(manifestRel);

                    for (int i = 0; i < 4; i++)
                    {
                        byte[] b = head(dirPrefix + i.ToString(CultureInfo.InvariantCulture), 0x160);
                        if (b == null) continue;
                        if (b.Length >= 0x15C && b[0] == (byte)'A' && b[1] == (byte)'S' && b[2] == (byte)'A' && b[3] == (byte)'V')
                        {
                            mission = ExtractUtf16Title(b, 0x28, 0x158);
                            float p = BitConverter.ToSingle(b, 0x158);
                            if (p >= 0f && p <= 100.5f)
                            {
                                rawPercent = Math.Round(p, 1);
                                percent = (int)Math.Round(p);
                            }
                        }
                        else if (b.Length >= 24 && BitConverter.ToUInt32(b, 0) == 6)
                        {
                            long unix = BitConverter.ToInt64(b, 16);
                            if (unix > 1500000000L && unix < 2500000000L)
                            {
                                DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                                when = epoch.AddSeconds(unix).ToLocalTime();
                            }
                        }
                    }

                    bool isAuto = slotName.Equals("SARC0015", StringComparison.OrdinalIgnoreCase) ||
                                  mission.IndexOf("auto", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  mission.IndexOf("salvamento", StringComparison.OrdinalIgnoreCase) >= 0;

                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["hasSave"] = true;
                    item["slot"] = slotName;
                    item["isAuto"] = isAuto;
                    item["version"] = bestVer[kv.Key];
                    item["mission"] = mission.Length > 0 ? mission : slotName;
                    item["percent"] = percent;
                    item["rawPercent"] = rawPercent;
                    item["updatedAt"] = when == DateTime.MinValue ? "" : when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    item["ticks"] = when == DateTime.MinValue ? 0L : when.Ticks;
                    results.Add(item);
                }
                catch { }
            }

            results.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                long ta = 0, tb = 0;
                long.TryParse(Json.Str(Json.Opt(a, "ticks"), "0"), out ta);
                long.TryParse(Json.Str(Json.Opt(b, "ticks"), "0"), out tb);
                int cmp = tb.CompareTo(ta);
                if (cmp != 0) return cmp;
                return Json.Int(Json.Opt(b, "percent"), -1).CompareTo(Json.Int(Json.Opt(a, "percent"), -1));
            });

            for (int i = 0; i < results.Count; i++)
            {
                results[i]["slotCount"] = results.Count;
            }
            return results;
        }

        private static byte[] ReadHead(Stream s, int maxBytes)
        {
            byte[] buf = new byte[maxBytes];
            int total = 0;
            while (total < maxBytes)
            {
                int r = s.Read(buf, total, maxBytes - total);
                if (r <= 0) break;
                total += r;
            }
            if (total == maxBytes) return buf;
            byte[] trimmed = new byte[total];
            Buffer.BlockCopy(buf, 0, trimmed, 0, total);
            return trimmed;
        }

        private static List<string> ReadManifestStrings(byte[] bytes)
        {
            List<string> list = new List<string>();
            int pos = 0;
            while (pos + 4 <= bytes.Length && list.Count < 12)
            {
                int len = BitConverter.ToInt32(bytes, pos);
                pos += 4;
                if (len < 0 || len > 512 || pos + len > bytes.Length) break;
                list.Add(Encoding.UTF8.GetString(bytes, pos, len));
                pos += len;
            }
            return list;
        }

        private static string ExtractUtf16Title(byte[] buf, int start, int maxEnd)
        {
            int end = start;
            while (end + 1 < maxEnd && end + 1 < buf.Length)
            {
                if (buf[end] == 0 && buf[end + 1] == 0) break;
                end += 2;
            }
            if (end <= start) return "";
            return Encoding.Unicode.GetString(buf, start, end - start).Trim();
        }

        // ------------------------------------------------------------------ Save Presets (Available for Everyone)

        public static List<Dictionary<string, object>> Presets()
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();

            list.Add(BuildPresetEntry(
                "prologo",
                "Prólogo Concluído",
                "Prologue Completed",
                "Comece direto nas Keys com o Jason logo após concluir o Prólogo (Tá nervoso? Vai pescar), pulando toda a missão de abertura.",
                "Start right at Jason's house in the Keys immediately after completing the Prologue, skipping the entire opening mission.",
                "prologo.zip",
                "",
                3,
                "Tá nervoso? Vai pescar"));

            list.Add(BuildPresetEntry(
                "prologo-reforma-casa",
                "Prólogo Concluído + Reforma da Casa",
                "Prologue Completed + House Renovation",
                "Prólogo concluído e reforma da casa nas Keys finalizada (Tá nervoso? Vai pescar · 3%), pronto para seguir direto na história.",
                "Prologue and the Keys house renovation completed (3%), ready to continue straight into the story.",
                "prologo-reforma-casa.zip",
                "",
                3,
                "Tá nervoso? Vai pescar"));

            list.Add(BuildPresetEntry(
                "historia-70",
                "70% da História Concluída",
                "70% Story Completed",
                "Campanha bem avançada (Company Cars · 3 slots prontos) para explorar o mapa e testar qualquer port.",
                "Advanced story campaign (Company Cars · 3 ready slots) to explore the map and test any port.",
                "historia-70.zip",
                "https://raw.githubusercontent.com/RParagon/Launcher-do-rafa/main/LauncherDoRafa/SavesProntos/historia-70.zip",
                70,
                "Company Cars"));

            list.Add(BuildPresetEntry(
                "historia-70-dinheiro",
                "70% da História + $999.999.999",
                "70% Story + $999,999,999 Cash",
                "Mesmo ponto avançado da campanha (Carros da companhia) com dinheiro máximo para comprar e testar tudo.",
                "Same 70% campaign checkpoint with maximum cash ($999,999,999) for sandbox testing.",
                "historia-70-dinheiro.zip",
                "https://raw.githubusercontent.com/RParagon/Launcher-do-rafa/main/LauncherDoRafa/SavesProntos/historia-70-dinheiro.zip",
                70,
                "Carros da companhia · $999M"));

            Dictionary<string, object> fresh = new Dictionary<string, object>();
            fresh["id"] = "novo-jogo";
            fresh["titlePt"] = "Começar do Zero (Campanha Limpa)";
            fresh["titleEn"] = "Fresh Start (0% Clean Profile)";
            fresh["descPt"] = "Faz backup automático do seu save atual e limpa os slots para começar uma nova campanha do zero.";
            fresh["descEn"] = "Automatically backs up your current progress and clears slots for a brand-new playthrough.";
            fresh["percent"] = 0;
            fresh["mission"] = "Nova Campanha";
            fresh["availableLocal"] = true;
            fresh["canDownload"] = false;
            fresh["size"] = 0L;
            list.Add(fresh);

            return list;
        }

        private static Dictionary<string, object> BuildPresetEntry(
            string id, string titlePt, string titleEn, string descPt, string descEn,
            string fileName, string downloadUrl, int fallbackPct, string fallbackMission)
        {
            string full = Path.Combine(PresetsDir, fileName);
            bool exists = File.Exists(full);
            long size = exists ? new FileInfo(full).Length : 0L;
            string mission = fallbackMission;
            int pct = fallbackPct;

            if (exists)
            {
                List<Dictionary<string, object>> parsed = ParseZipProgress(full);
                if (parsed.Count > 0)
                {
                    int p = Json.Int(Json.Opt(parsed[0], "percent"), -1);
                    if (p >= 0) pct = p;
                    string m = Json.Str(Json.Opt(parsed[0], "mission"), "");
                    if (m.Length > 0 && id != "historia-70-dinheiro") mission = m;
                }
            }

            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = id;
            d["titlePt"] = titlePt;
            d["titleEn"] = titleEn;
            d["descPt"] = descPt;
            d["descEn"] = descEn;
            d["fileName"] = fileName;
            d["downloadUrl"] = downloadUrl;
            d["percent"] = pct;
            d["mission"] = mission;
            d["availableLocal"] = exists;
            d["canDownload"] = !string.IsNullOrEmpty(downloadUrl);
            d["size"] = size;
            return d;
        }

        public static Dictionary<string, object> ApplyPreset(string presetId)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = false;
                try
                {
                    Builds.RequireGameClosed();
                    LiveSync.Reconcile("before-preset");

                    // Always back up existing save before applying any preset
                    if (HasAnySaveInFolder(SharedVaultRoot))
                    {
                        CreateUnifiedBackupInternal("antes-do-preset-" + RegexSafe(presetId), false);
                    }

                    if (presetId == "novo-jogo")
                    {
                        ClearSaveSlotsAcrossAllPorts();
                        LiveSync.Bump("saves", "Nova campanha limpa iniciada (save anterior salvo nos backups)");
                        res["ok"] = true;
                        res["message"] = "Slots limpos para nova campanha! Seu save anterior foi guardado nos Backups.";
                        return res;
                    }

                    Dictionary<string, object> preset = null;
                    foreach (Dictionary<string, object> p in Presets())
                    {
                        if (Json.Str(Json.Opt(p, "id"), "") == presetId) { preset = p; break; }
                    }
                    if (preset == null)
                    {
                        res["error"] = "Preset de save não encontrado.";
                        return res;
                    }

                    string fileName = Json.Str(Json.Opt(preset, "fileName"), "");
                    string zipPath = Path.Combine(PresetsDir, fileName);
                    if (!File.Exists(zipPath))
                    {
                        string url = Json.Str(Json.Opt(preset, "downloadUrl"), "");
                        if (string.IsNullOrEmpty(url))
                        {
                            res["error"] = "Arquivo do preset não está disponível localmente.";
                            return res;
                        }
                        Net.EnsureTls();
                        using (WebClient wc = new WebClient())
                        {
                            wc.Headers["User-Agent"] = "SixApples/1.1";
                            string tmp = zipPath + ".tmp";
                            wc.DownloadFile(url, tmp);
                            if (File.Exists(zipPath)) File.Delete(zipPath);
                            File.Move(tmp, zipPath);
                        }
                    }

                    ExtractUnifiedZipToAllTargets(zipPath);
                    LiveSync.Bump("saves", "Preset '" + Json.Str(Json.Opt(preset, "titlePt"), presetId) + "' aplicado em todos os ports");
                    res["ok"] = true;
                    res["message"] = "Save '" + Json.Str(Json.Opt(preset, "titlePt"), presetId) + "' aplicado e sincronizado em todos os ports! Seu progresso anterior ficou salvo nos Backups.";
                    return res;
                }
                catch (Exception ex)
                {
                    res["error"] = ex.Message;
                    return res;
                }
            }
        }

        // ------------------------------------------------------------------ Auto-Backup & Unified ZIP Backup / Restore

        public static void CreateAutoBackupIfEnabled(string buildId)
        {
            if (!AutoBackupOnPlay) return;
            try
            {
                LiveSync.Reconcile("pre-play-backup");
                if (!HasAnySaveInFolder(SharedVaultRoot)) return;
                CreateUnifiedBackupInternal("auto-" + (string.IsNullOrEmpty(buildId) ? "play" : RegexSafe(buildId)), true);
                PruneAutoBackups(10);
            }
            catch (Exception ex)
            {
                Log.Write("saves.autobackup", ex.Message);
            }
        }

        private static bool HasAnySaveInFolder(string data79Root)
        {
            string savesDir = Path.Combine(data79Root, "saves");
            if (!Directory.Exists(savesDir)) return false;
            try
            {
                return Directory.GetFiles(savesDir, "*", SearchOption.AllDirectories).Length > 0;
            }
            catch { return false; }
        }

        internal static string CreateSafetyBackup(string label)
        {
            try
            {
                LiveSync.Reconcile("pre-migration-backup");
                if (!HasAnySaveInFolder(SharedVaultRoot)) return "";
                return CreateUnifiedBackupInternal(string.IsNullOrEmpty(label) ? "antes-da-migracao" : label, false);
            }
            catch (Exception ex)
            {
                Log.Write("saves.safetybackup", ex.Message);
                return "";
            }
        }

        private static string CreateUnifiedBackupInternal(string label, bool isAuto)
        {
            string backupsDir = Paths.Ensure(Workspace.SavesBackups);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            string prefix = isAuto ? "auto-" : "";
            string cleanLabel = RegexSafe(label);
            if (isAuto && cleanLabel.StartsWith("auto-", StringComparison.OrdinalIgnoreCase))
                cleanLabel = cleanLabel.Substring(5);
            string zipName = prefix + stamp + "-" + cleanLabel + ".zip";
            string zipPath = Path.Combine(backupsDir, zipName);
            int n = 2;
            while (File.Exists(zipPath))
            {
                zipPath = Path.Combine(backupsDir, prefix + stamp + "-" + cleanLabel + "-" + n + ".zip");
                n++;
            }

            int count = WriteFolderToUnifiedZip(SharedVaultRoot, zipPath);
            if (count == 0)
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                throw new IOException("Nenhum save encontrado para fazer backup.");
            }
            return zipPath;
        }

        private static int WriteFolderToUnifiedZip(string data79Root, string zipPath)
        {
            int added = 0;
            using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string part in new[] { "saves", "storage" })
                {
                    string partDir = Path.Combine(data79Root, part);
                    if (!Directory.Exists(partDir)) continue;
                    foreach (string f in Directory.GetFiles(partDir, "*", SearchOption.AllDirectories))
                    {
                        string rel = part + "/" + f.Substring(partDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                        ZipArchiveEntry entry = archive.CreateEntry(rel, CompressionLevel.Optimal);
                        using (FileStream src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (Stream dst = entry.Open())
                        {
                            src.CopyTo(dst);
                        }
                        added++;
                    }
                }
            }
            return added;
        }

        private static void PruneAutoBackups(int keepCount)
        {
            try
            {
                string dir = Workspace.SavesBackups;
                if (!Directory.Exists(dir)) return;
                List<FileInfo> autos = new List<FileInfo>();
                foreach (string f in Directory.GetFiles(dir, "*.zip"))
                {
                    FileInfo fi = new FileInfo(f);
                    if (fi.Name.StartsWith("auto-", StringComparison.OrdinalIgnoreCase) ||
                        fi.Name.StartsWith("imported-auto", StringComparison.OrdinalIgnoreCase))
                    {
                        autos.Add(fi);
                    }
                }
                if (autos.Count <= keepCount) return;
                autos.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                for (int i = keepCount; i < autos.Count; i++)
                {
                    if (autos[i].Name.StartsWith("auto-", StringComparison.OrdinalIgnoreCase))
                    {
                        try { autos[i].Delete(); } catch { }
                    }
                }
            }
            catch { }
        }

        internal static int EnsureConnectedStorageBlobs(string savesRoot)
        {
            if (string.IsNullOrEmpty(savesRoot) || !Directory.Exists(savesRoot)) return 0;
            int repaired = 0;
            try
            {
                foreach (string manifestPath in Directory.GetFiles(savesRoot, "manifest", SearchOption.AllDirectories))
                {
                    string vDir = Path.GetDirectoryName(manifestPath);
                    if (string.IsNullOrEmpty(vDir)) continue;
                    int blobCount = 0;
                    while (File.Exists(Path.Combine(vDir, blobCount.ToString(CultureInfo.InvariantCulture))))
                        blobCount++;
                    if (blobCount <= 0) continue;

                    string blobsPath = Path.Combine(vDir, "blobs");
                    bool needsWrite = !File.Exists(blobsPath);
                    if (!needsWrite)
                    {
                        try { needsWrite = new FileInfo(blobsPath).Length != 4; }
                        catch { needsWrite = true; }
                    }
                    if (needsWrite)
                    {
                        byte[] rawCount = BitConverter.GetBytes((uint)blobCount);
                        File.WriteAllBytes(blobsPath, rawCount);
                        repaired++;
                    }
                }
            }
            catch (Exception ex) { Log.Write("saves.blobs", ex.Message); }
            return repaired;
        }

        private static void ClearSaveSlotsAcrossAllPorts()
        {
            List<string> roots = AllManagedDataRoots();
            foreach (string r in roots)
            {
                string savesDir = Path.Combine(r, "saves");
                if (Directory.Exists(savesDir))
                {
                    try
                    {
                        string preserved = Path.Combine(Paths.Ensure(Paths.Cache), "p-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        bool hasProf = SnapshotProfileSettings(savesDir, preserved);
                        Directory.Delete(savesDir, true);
                        Paths.Ensure(savesDir);
                        if (hasProf) Net.CopyDirectory(preserved, savesDir);
                        if (Directory.Exists(preserved)) { try { Directory.Delete(preserved, true); } catch { } }
                    }
                    catch { }
                }
                Paths.Ensure(savesDir);
            }
        }

        private static bool SnapshotProfileSettings(string savesDir, string destRoot)
        {
            if (string.IsNullOrEmpty(savesDir) || !Directory.Exists(savesDir)) return false;
            try
            {
                string[] hits = Directory.GetDirectories(savesDir, "SettingsProfileSettings*", SearchOption.AllDirectories);
                if (hits.Length == 0) return false;
                bool copiedAny = false;
                string normRoot = savesDir.TrimEnd('\\', '/');
                foreach (string dir in hits)
                {
                    if (dir.Length <= normRoot.Length) continue;
                    string rel = dir.Substring(normRoot.Length).TrimStart('\\', '/');
                    if (rel.Length == 0) continue;
                    Net.CopyDirectory(dir, Path.Combine(destRoot, rel));
                    copiedAny = true;
                }
                return copiedAny;
            }
            catch { return false; }
        }

        private static bool SeedProfileSettingsFromPresetZip(string destRoot)
        {
            try
            {
                string seedZip = Path.Combine(PresetsDir, "prologo-reforma-casa.zip");
                if (!File.Exists(seedZip)) seedZip = Path.Combine(PresetsDir, "prologo.zip");
                if (!File.Exists(seedZip)) return false;
                bool extractedAny = false;
                using (ZipArchive archive = ZipFile.OpenRead(seedZip))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                        if (rel.Length == 0 || rel.EndsWith("/") || rel.Contains("..")) continue;
                        if (rel.IndexOf("SettingsProfileSettings", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (rel.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                            rel = rel.Substring("saves/".Length);
                        string outFile = Path.Combine(destRoot, rel.Replace('/', '\\'));
                        Paths.Ensure(Path.GetDirectoryName(outFile));
                        entry.ExtractToFile(outFile, true);
                        extractedAny = true;
                    }
                }
                if (extractedAny) EnsureConnectedStorageBlobs(destRoot);
                return extractedAny;
            }
            catch { return false; }
        }

        private static List<string> AllManagedDataRoots()
        {
            List<string> roots = new List<string>();
            roots.Add(SharedVaultRoot);
            string activeTitle = LiveSync.DetectActiveTitleFolder();
            foreach (Dictionary<string, object> b in Builds.Installed())
            {
                string bid = Json.Str(Json.Opt(b, "id"), "");
                if (string.IsNullOrEmpty(bid)) continue;
                string bDir = Workspace.BuildFolder(bid);
                if (!Directory.Exists(bDir)) continue;
                roots.Add(Paths.Ensure(Path.Combine(bDir, "data", "7952987A")));
                if (activeTitle != "7952987A")
                    roots.Add(Paths.Ensure(Path.Combine(bDir, "data", activeTitle)));
            }
            return roots;
        }

        private static int ExtractUnifiedZipToAllTargets(string zipPath)
        {
            string stage = Path.Combine(Paths.Ensure(Paths.Cache), "r-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Paths.Ensure(stage);
            int extracted = 0;
            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                        if (rel.Length == 0 || rel.EndsWith("/")) continue;
                        if (rel.Contains("..")) continue;

                        if (!rel.StartsWith("saves/", StringComparison.OrdinalIgnoreCase) &&
                            !rel.StartsWith("storage/", StringComparison.OrdinalIgnoreCase))
                        {
                            // Check if it's a raw Xbox container like 0009000000000001/...
                            if (rel.StartsWith("0009", StringComparison.OrdinalIgnoreCase) || rel.IndexOf("SARC", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                rel = "saves/" + rel;
                            }
                            else
                            {
                                // Legacy tagged backup: <tag>/...
                                int slash = rel.IndexOf('/');
                                if (slash > 0) rel = "saves/" + rel.Substring(slash + 1);
                            }
                        }

                        string outFile = Path.Combine(stage, rel.Replace('/', '\\'));
                        Paths.Ensure(Path.GetDirectoryName(outFile));
                        entry.ExtractToFile(outFile, true);
                        extracted++;
                    }
                }

                if (extracted == 0) throw new IOException("O arquivo ZIP não contém dados de save compatíveis.");

                string stageSaves = Path.Combine(stage, "saves");
                EnsureConnectedStorageBlobs(stageSaves);

                bool stageHasProfileSettings = Directory.Exists(stageSaves) &&
                    Directory.GetDirectories(stageSaves, "SettingsProfileSettings*", SearchOption.AllDirectories).Length > 0;

                string fallbackProfileDir = Path.Combine(stage, "_fallback_profile");
                bool hasFallbackProfile = false;
                List<string> allTargets = AllManagedDataRoots();
                if (!stageHasProfileSettings)
                {
                    foreach (string root in allTargets)
                    {
                        if (SnapshotProfileSettings(Path.Combine(root, "saves"), fallbackProfileDir))
                        {
                            EnsureConnectedStorageBlobs(fallbackProfileDir);
                            hasFallbackProfile = true;
                            break;
                        }
                    }
                    if (!hasFallbackProfile)
                    {
                        hasFallbackProfile = SeedProfileSettingsFromPresetZip(fallbackProfileDir);
                    }
                }

                foreach (string targetRoot in allTargets)
                {
                    foreach (string part in new[] { "saves", "storage" })
                    {
                        string stagePart = Path.Combine(stage, part);
                        if (!Directory.Exists(stagePart)) continue;
                        string dstPart = Path.Combine(targetRoot, part);
                        if (part == "saves")
                        {
                            string localPreserved = Path.Combine(stage, "lp-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                            bool hasLocalProf = !stageHasProfileSettings && SnapshotProfileSettings(dstPart, localPreserved);

                            if (Directory.Exists(dstPart))
                            {
                                Directory.Delete(dstPart, true);
                            }
                            Paths.Ensure(dstPart);
                            foreach (string f in Directory.GetFiles(stagePart, "*", SearchOption.AllDirectories))
                            {
                                string sub = f.Substring(stagePart.Length).TrimStart('\\');
                                LiveSync.CopyFileShared(f, Path.Combine(dstPart, sub));
                            }
                            if (!stageHasProfileSettings)
                            {
                                if (hasLocalProf) Net.CopyDirectory(localPreserved, dstPart);
                                else if (hasFallbackProfile) Net.CopyDirectory(fallbackProfileDir, dstPart);
                            }
                            EnsureConnectedStorageBlobs(dstPart);
                            if (Directory.Exists(localPreserved)) { try { Directory.Delete(localPreserved, true); } catch { } }
                        }
                        else
                        {
                            Paths.Ensure(dstPart);
                            foreach (string f in Directory.GetFiles(stagePart, "*", SearchOption.AllDirectories))
                            {
                                string sub = f.Substring(stagePart.Length).TrimStart('\\');
                                // Don't clobber graphics settings.xml if preset has empty settings
                                LiveSync.CopyFileShared(f, Path.Combine(dstPart, sub));
                            }
                        }
                    }
                }
                return extracted;
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    try { Directory.Delete(stage, true); } catch { }
                }
            }
        }

        // ------------------------------------------------------------------ Player Profiles ("Quem joga neste PC")

        public static Dictionary<string, object> PlayersState()
        {
            Dictionary<string, object> state = new Dictionary<string, object>();
            string current = ActivePlayer;
            List<Dictionary<string, object>> players = new List<Dictionary<string, object>>();

            if (Directory.Exists(PlayersDir))
            {
                foreach (string zip in Directory.GetFiles(PlayersDir, "*.zip"))
                {
                    FileInfo fi = new FileInfo(zip);
                    string pName = Path.GetFileNameWithoutExtension(fi.Name);
                    List<Dictionary<string, object>> prog = ParseZipProgress(zip);
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["name"] = pName;
                    item["active"] = string.Equals(pName, current, StringComparison.OrdinalIgnoreCase);
                    item["size"] = fi.Length;
                    item["updatedAt"] = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    item["mission"] = prog.Count > 0 ? Json.Str(Json.Opt(prog[0], "mission"), "") : "";
                    item["percent"] = prog.Count > 0 ? Json.Int(Json.Opt(prog[0], "percent"), -1) : -1;
                    players.Add(item);
                }
            }

            if (!string.IsNullOrEmpty(current))
            {
                bool found = false;
                foreach (Dictionary<string, object> p in players)
                {
                    if (Json.Bool(Json.Opt(p, "active"), false))
                    {
                        Dictionary<string, object> live = LatestSaveSummary();
                        if (Json.Bool(Json.Opt(live, "hasSave"), false))
                        {
                            p["mission"] = Json.Str(Json.Opt(live, "mission"), "");
                            p["percent"] = Json.Int(Json.Opt(live, "percent"), -1);
                            p["updatedAt"] = Json.Str(Json.Opt(live, "updatedAt"), "");
                        }
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    Dictionary<string, object> live = LatestSaveSummary();
                    Dictionary<string, object> curItem = new Dictionary<string, object>();
                    curItem["name"] = current;
                    curItem["active"] = true;
                    curItem["size"] = 0L;
                    curItem["mission"] = Json.Str(Json.Opt(live, "mission"), "");
                    curItem["percent"] = Json.Int(Json.Opt(live, "percent"), -1);
                    curItem["updatedAt"] = Json.Str(Json.Opt(live, "updatedAt"), "");
                    players.Insert(0, curItem);
                }
            }

            state["activePlayer"] = current;
            state["players"] = players;
            return state;
        }

        public static Dictionary<string, object> SwitchPlayer(string rawTargetName)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = false;
                try
                {
                    Builds.RequireGameClosed();
                    string targetName = CleanPlayerName(rawTargetName);
                    if (targetName.Length == 0)
                    {
                        res["error"] = "Informe um nome válido para o jogador (letras e números).";
                        return res;
                    }

                    LiveSync.Reconcile("switch-player");
                    string previous = CleanPlayerName(ActivePlayer);

                    if (string.Equals(previous, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        // Just snapshot current player
                        if (HasAnySaveInFolder(SharedVaultRoot))
                        {
                            WriteFolderToUnifiedZip(SharedVaultRoot, Path.Combine(PlayersDir, targetName + ".zip"));
                        }
                        ActivePlayer = targetName;
                        res["ok"] = true;
                        res["message"] = "Progresso de '" + targetName + "' atualizado.";
                        return res;
                    }

                    if (HasAnySaveInFolder(SharedVaultRoot))
                    {
                        string snapshotOwner = previous.Length > 0 ? previous : "Principal";
                        if (!string.Equals(snapshotOwner, targetName, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteFolderToUnifiedZip(SharedVaultRoot, Path.Combine(PlayersDir, snapshotOwner + ".zip"));
                        }
                        if (previous.Length == 0)
                        {
                            CreateUnifiedBackupInternal("antes-de-trocar-para-" + RegexSafe(targetName), false);
                        }
                    }

                    string targetZip = Path.Combine(PlayersDir, targetName + ".zip");
                    if (File.Exists(targetZip) && new FileInfo(targetZip).Length > 120)
                    {
                        ExtractUnifiedZipToAllTargets(targetZip);
                    }
                    else
                    {
                        ClearSaveSlotsAcrossAllPorts();
                        using (FileStream fs = new FileStream(targetZip, FileMode.Create, FileAccess.Write))
                        using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create)) { }
                    }

                    ActivePlayer = targetName;
                    LiveSync.Bump("saves", "Jogador ativo alterado para '" + targetName + "' em todos os ports");
                    res["ok"] = true;
                    res["activePlayer"] = targetName;
                    res["message"] = "Perfil de '" + targetName + "' ativado em todos os ports.";
                    return res;
                }
                catch (Exception ex)
                {
                    res["error"] = ex.Message;
                    return res;
                }
            }
        }

        public static Dictionary<string, object> RemovePlayer(string rawName)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = false;
                try
                {
                    string name = CleanPlayerName(rawName);
                    if (name.Length == 0) { res["error"] = "Jogador inválido."; return res; }
                    string zip = Path.Combine(PlayersDir, name + ".zip");
                    if (File.Exists(zip))
                    {
                        if (new FileInfo(zip).Length > 120)
                        {
                            string archived = Path.Combine(Paths.Ensure(Workspace.SavesBackups),
                                "jogador-" + RegexSafe(name) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip");
                            File.Move(zip, archived);
                        }
                        else
                        {
                            File.Delete(zip);
                        }
                    }
                    if (string.Equals(ActivePlayer, name, StringComparison.OrdinalIgnoreCase))
                        ActivePlayer = "";
                    res["ok"] = true;
                    res["message"] = "Jogador removido (o save dele foi movido para Backups).";
                    return res;
                }
                catch (Exception ex)
                {
                    res["error"] = ex.Message;
                    return res;
                }
            }
        }

        private static string CleanPlayerName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder sb = new StringBuilder();
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in raw.Trim())
            {
                if (char.IsControl(c)) continue;
                if (Array.IndexOf(invalid, c) >= 0) continue;
                if ("<>:\"/\\|?*".IndexOf(c) >= 0) continue;
                sb.Append(c);
                if (sb.Length >= 24) break;
            }
            string s = sb.ToString().Trim().TrimEnd('.');
            return s;
        }

        public static Dictionary<string, object> ImportExternalZip(string sourceZipPath)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = false;
                try
                {
                    Builds.RequireGameClosed();
                    if (string.IsNullOrEmpty(sourceZipPath) || !File.Exists(sourceZipPath))
                    {
                        res["error"] = "Arquivo ZIP não encontrado.";
                        return res;
                    }
                    List<Dictionary<string, object>> check = ParseZipProgress(sourceZipPath);
                    string destName = "importado-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "-" +
                        RegexSafe(Path.GetFileNameWithoutExtension(sourceZipPath)) + ".zip";
                    string destPath = Path.Combine(Paths.Ensure(Workspace.SavesBackups), destName);
                    File.Copy(sourceZipPath, destPath, true);

                    if (HasAnySaveInFolder(SharedVaultRoot))
                    {
                        CreateUnifiedBackupInternal("antes-de-importar", false);
                    }
                    ExtractUnifiedZipToAllTargets(destPath);
                    LiveSync.Bump("saves", "Save externo importado e sincronizado em todos os ports");

                    res["ok"] = true;
                    res["name"] = destName;
                    res["slots"] = check;
                    res["message"] = "Save importado e aplicado em todos os ports instalados!";
                    return res;
                }
                catch (Exception ex)
                {
                    res["error"] = ex.Message;
                    return res;
                }
            }
        }

        // ------------------------------------------------------------------ Existing Compatible APIs (Upgraded)

        public static Dictionary<string, object> Transfer(string from, string to)
        {
            lock (Updates.FilesLock)
            {
                try
                {
                    Builds.RequireGameClosed();
                    string source = TransferRoot(from);
                    string target = TransferRoot(to);
                    if (source == target) throw new IOException("Escolha duas builds diferentes.");
                    string[] parts = { "saves", "storage" };
                    if (!Directory.Exists(Path.Combine(source, "saves")) || !Directory.Exists(Path.Combine(source, "storage")))
                        throw new IOException("A origem precisa ter saves e storage do mesmo perfil.");
                    Paths.Ensure(target);
                    string stamp = Guid.NewGuid().ToString("N").Substring(0, 8);
                    string stage = Paths.Ensure(Path.Combine(Paths.Cache, "t-" + stamp));
                    string backup = Paths.Ensure(Path.Combine(Workspace.SavesBackups, "transfer-" + to + "-" + stamp));
                    List<string> moved = new List<string>();
                    List<string> published = new List<string>();
                    File.WriteAllText(Path.Combine(backup, "transfer.json"), Json.Serialize(new { from = from, to = to }));
                    try
                    {
                        foreach (string part in parts)
                            CopyProfileVerified(Path.Combine(source, part), Path.Combine(stage, part));
                        foreach (string part in parts)
                            if (Directory.Exists(Path.Combine(target, part)))
                            {
                                Directory.Move(Path.Combine(target, part), Path.Combine(backup, part));
                                moved.Add(part);
                            }
                        foreach (string part in parts)
                        {
                            Directory.Move(Path.Combine(stage, part), Path.Combine(target, part));
                            published.Add(part);
                        }
                    }
                    catch
                    {
                        foreach (string part in published) Directory.Move(Path.Combine(target, part), Path.Combine(stage, part));
                        foreach (string part in moved) Directory.Move(Path.Combine(backup, part), Path.Combine(target, part));
                        throw;
                    }
                    Directory.Delete(stage);
                    LiveSync.Reconcile("manual-transfer");
                    return new Dictionary<string, object> { { "ok", true }, { "backup", backup },
                        { "message", "Saves e storage transferidos. Os dados anteriores ficaram no backup." } };
                }
                catch (Exception ex) { return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } }; }
            }
        }

        private static void CopyProfileVerified(string source, string target)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("O perfil aponta para uma pasta vinculada.");
            Paths.Ensure(target);
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                foreach (string file in Directory.GetFiles(source))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("O perfil contém um link que não pode ser transferido.");
                    string destination = Path.Combine(target, Path.GetFileName(file));
                    File.Copy(file, destination);
                    byte[] original, copied;
                    using (FileStream stream = File.OpenRead(file)) original = sha.ComputeHash(stream);
                    using (FileStream stream = File.OpenRead(destination)) copied = sha.ComputeHash(stream);
                    if (!original.SequenceEqual(copied)) throw new IOException("A verificação da cópia do save falhou.");
                }
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("O perfil contém uma pasta vinculada.");
                CopyProfileVerified(dir, Path.Combine(target, Path.GetFileName(dir)));
            }
        }

        internal static void SyncProfile(string id, bool before)
        {
            if (before)
            {
                CreateAutoBackupIfEnabled(id);
            }
            LiveSync.Reconcile(before ? "before-launch-" + id : "after-exit-" + id);
        }

        private static string TransferRoot(string id)
        {
            if (!Builds.Installed().Any(build => Json.Str(Json.Opt(build, "id"), "") == id &&
                Json.Bool(Json.Opt(build, "saveTransfer"), false) && Json.Bool(Json.Opt(build, "exeExists"), false)))
                throw new IOException("Selecione uma build instalada com formato de save compatível.");
            return Path.Combine(Workspace.BuildFolder(id), "data", "7952987A");
        }

        public static List<string> SaveRoots()
        {
            List<string> roots = new List<string>();
            Add(roots, Path.Combine(SharedVaultRoot, "saves"));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            Add(roots, Path.Combine(home, @"Documents\Rockstar Games\GTA VI\Saves"));
            Add(roots, Path.Combine(home, @"Documents\Rockstar Games\GTA VI\Saved Games"));
            Add(roots, Path.Combine(local, @"Rockstar Games\GTA VI\Saves"));
            Add(roots, Path.Combine(local, @"clancy\data\7952987A\saves"));
            Add(roots, Path.Combine(local, @"larp\data\7952987A\saves"));
            Add(roots, Path.Combine(local, @"bogdy\data\7952987A\saves"));
            if (Directory.Exists(Paths.Builds))
            {
                foreach (string build in Directory.GetDirectories(Paths.Builds))
                {
                    if (Path.GetFileName(build).StartsWith("_")) continue;
                    Add(roots, Path.Combine(build, "data", "7952987A", "saves"));
                    Add(roots, Path.Combine(build, "saves"));
                }
            }
            if (Kelvaroq.IsInstalled())
            {
                foreach (string kRoot in Kelvaroq.DiscoverSaveDataRoots())
                {
                    Add(roots, Path.Combine(kRoot, "saves"));
                    Add(roots, kRoot);
                }
            }
            return roots;
        }

        private static void Add(List<string> roots, string path)
        {
            if (!string.IsNullOrEmpty(path) && !roots.Contains(path) && Directory.Exists(path)) roots.Add(path);
        }

        public static List<Dictionary<string, object>> List()
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            foreach (string root in SaveRoots())
            {
                Dictionary<string, object> group = new Dictionary<string, object>();
                group["root"] = root;
                group["exists"] = true;
                List<Dictionary<string, object>> files = new List<Dictionary<string, object>>();
                try
                {
                    foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    {
                        FileInfo info = new FileInfo(file);
                        Dictionary<string, object> entry = new Dictionary<string, object>();
                        entry["id"] = MakeId(root, file);
                        entry["name"] = info.Name;
                        entry["path"] = file;
                        entry["relative"] = file.Substring(root.Length).TrimStart('\\');
                        entry["size"] = info.Length;
                        entry["modified"] = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                        entry["isProfile"] = LooksLikeProfile(info.Name);
                        files.Add(entry);
                    }
                }
                catch (Exception ex) { Log.Write("saves.list", ex.Message); }
                files.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    return Json.Str(Json.Opt(b, "modified"), "").CompareTo(Json.Str(Json.Opt(a, "modified"), ""));
                });
                group["files"] = files;
                group["count"] = files.Count;
                result.Add(group);
            }
            return result;
        }

        private static bool LooksLikeProfile(string name)
        {
            string lower = name.ToLowerInvariant();
            return lower.Contains("profile") || lower.Contains("slot") || lower.Contains("autosave") ||
                   lower.EndsWith(".sav") || lower.EndsWith(".dat") || lower == "manifest" || lower == "0";
        }

        public static string MakeId(string root, string file)
        {
            string value = root + "|" + file;
            return value.GetHashCode().ToString("x8") + "-" + Math.Abs(file.GetHashCode()).ToString("x8");
        }

        public static Dictionary<string, object> Backup(string label, List<string> ids)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            try
            {
                LiveSync.Reconcile("manual-backup");
                if ((ids == null || ids.Count == 0) && HasAnySaveInFolder(SharedVaultRoot))
                {
                    string zipPath = CreateUnifiedBackupInternal(string.IsNullOrEmpty(label) ? "manual" : label, false);
                    FileInfo fi = new FileInfo(zipPath);
                    List<Dictionary<string, object>> prog = ParseZipProgress(zipPath);
                    Dictionary<string, object> meta = new Dictionary<string, object>();
                    meta["name"] = fi.Name;
                    meta["label"] = label;
                    meta["createdAt"] = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    meta["size"] = fi.Length;
                    meta["mission"] = prog.Count > 0 ? Json.Str(Json.Opt(prog[0], "mission"), "") : "";
                    meta["percent"] = prog.Count > 0 ? Json.Int(Json.Opt(prog[0], "percent"), -1) : -1;

                    result["ok"] = true;
                    result["backup"] = meta;
                    result["message"] = "Backup completo criado (" + fi.Name + ").";
                    LiveSync.Bump("saves", "Backup manual criado · " + fi.Name);
                    return result;
                }

                // Fallback selective file backup
                List<Dictionary<string, object>> entries = new List<Dictionary<string, object>>();
                foreach (Dictionary<string, object> group in List())
                {
                    foreach (Dictionary<string, object> file in Json.List(Json.Opt(group, "files")))
                    {
                        if (ids == null || ids.Count == 0 || ids.Contains(Json.Str(Json.Opt(file, "id"), "")))
                            entries.Add(file);
                    }
                }
                if (entries.Count == 0)
                {
                    result["error"] = "Nenhum save encontrado para fazer backup.";
                    return result;
                }

                Paths.Ensure(Workspace.SavesBackups);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                string safeLabel = RegexSafe(label);
                string selectiveZip = Path.Combine(Workspace.SavesBackups, stamp + "-" + safeLabel + ".zip");

                using (FileStream fs = new FileStream(selectiveZip, FileMode.Create, FileAccess.Write))
                using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    foreach (Dictionary<string, object> file in entries)
                    {
                        string path = Json.Str(Json.Opt(file, "path"), "");
                        if (!File.Exists(path)) continue;
                        string rel = "saves/" + Json.Str(Json.Opt(file, "relative"), Path.GetFileName(path)).Replace('\\', '/');
                        ZipArchiveEntry entry = archive.CreateEntry(rel, CompressionLevel.Optimal);
                        using (FileStream source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (Stream target = entry.Open())
                        {
                            source.CopyTo(target);
                        }
                    }
                }

                result["ok"] = true;
                result["message"] = "Backup criado com " + entries.Count + " arquivo(s).";
                LiveSync.Bump("saves", "Backup criado · " + Path.GetFileName(selectiveZip));
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
                Log.Write("saves.backup", ex.Message);
            }
            return result;
        }

        public static Dictionary<string, object> Restore(string backupName)
        {
            lock (Updates.FilesLock)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = false;
                try
                {
                    Builds.RequireGameClosed();
                    string zipPath = FindBackupFile(backupName);
                    if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
                    {
                        result["error"] = "Backup não encontrado.";
                        return result;
                    }

                    if (HasAnySaveInFolder(SharedVaultRoot))
                    {
                        try { CreateUnifiedBackupInternal("antes-de-restaurar", false); } catch { }
                    }

                    int restored = ExtractUnifiedZipToAllTargets(zipPath);
                    LiveSync.Bump("saves", "Backup '" + backupName + "' restaurado em todos os ports");
                    result["ok"] = true;
                    result["restored"] = restored;
                    result["message"] = "Save restaurado e sincronizado em todos os ports (" + restored + " arquivos)!";
                }
                catch (Exception ex)
                {
                    result["error"] = ex.Message;
                }
                return result;
            }
        }

        private static string FindBackupFile(string backupName)
        {
            if (string.IsNullOrEmpty(backupName)) return null;
            string clean = Path.GetFileName(backupName);
            string p1 = Path.Combine(Workspace.SavesBackups, clean);
            if (File.Exists(p1)) return p1;
            string p2 = Path.Combine(Paths.Backups, "saves", clean);
            if (File.Exists(p2)) return p2;
            return null;
        }

        public static List<Dictionary<string, object>> ListBackups()
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in new[] { Workspace.SavesBackups, Path.Combine(Paths.Backups, "saves") })
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (string file in Directory.GetFiles(dir, "*.zip"))
                    {
                        FileInfo info = new FileInfo(file);
                        if (!seenNames.Add(info.Name)) continue;

                        List<Dictionary<string, object>> prog = ParseZipProgress(file);
                        bool isAuto = info.Name.StartsWith("auto-", StringComparison.OrdinalIgnoreCase) ||
                                      info.Name.StartsWith("imported-auto", StringComparison.OrdinalIgnoreCase) ||
                                      info.Name.StartsWith("antes-d", StringComparison.OrdinalIgnoreCase);

                        Dictionary<string, object> entry = new Dictionary<string, object>();
                        entry["name"] = info.Name;
                        entry["path"] = info.FullName;
                        entry["size"] = info.Length;
                        entry["auto"] = isAuto;
                        entry["createdAt"] = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                        entry["mission"] = prog.Count > 0 ? Json.Str(Json.Opt(prog[0], "mission"), "") : "";
                        entry["percent"] = prog.Count > 0 ? Json.Int(Json.Opt(prog[0], "percent"), -1) : -1;
                        entry["slots"] = prog.Count;
                        result.Add(entry);
                    }
                }
                catch { }
            }

            result.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return Json.Str(Json.Opt(b, "createdAt"), "").CompareTo(Json.Str(Json.Opt(a, "createdAt"), ""));
            });
            return result;
        }

        public static bool DeleteBackup(string name)
        {
            try
            {
                string path = FindBackupFile(name);
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                    LiveSync.Bump("saves", "Backup removido · " + Path.GetFileName(path));
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static string RegexSafe(string value)
        {
            if (string.IsNullOrEmpty(value)) return "backup";
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_') chars[i] = '-';
            }
            string result = new string(chars).Trim('-');
            return result.Length == 0 ? "backup" : result;
        }
    }
}

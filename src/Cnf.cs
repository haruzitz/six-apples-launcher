using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace HaruLauncher
{
    /// <summary>
    /// CNF port. It always stores saves in %LOCALAPPDATA%\cnf\GameSave\{xuid}\scid-{scid}\{fnv64}\v{n}, and its manifest
    /// holds the blob count that the shared vault keeps in a separate "blobs" file, so slots are converted, never copied.
    /// </summary>
    public static class Cnf
    {
        public const string BuildId = "cnf";
        public const string DownloadUrl = "https://gofile.io/d/3Qdq4kzG";
        public const string PackageVersion = "ee424ca0e9";
        private const string PackageSha256 = "300dce187989b66f324fe610236a0f3dbd07f81a77527418a548dc0d05726d62";
        private const string CnfUser = "000900002C4E0001";
        private const string VaultUser = "0009000000000001";

        private sealed class Slot { public string Name; public List<byte[]> Strings; public string Dir; public DateTime Time; }

        internal static bool IsBuild(string id, string exe)
        {
            return string.IsNullOrEmpty(exe)
                ? string.Equals(id, BuildId, StringComparison.OrdinalIgnoreCase)
                : string.Equals(Path.GetFileName(exe), "cnf.exe", StringComparison.OrdinalIgnoreCase);
        }

        internal static string GameSaveRoot
        {
            get
            {
                string local = Kelvaroq.IsIsolatedTestRoot() ? Path.Combine(Paths.Root, "appdata")
                    : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(local, "cnf", "GameSave");
            }
        }

        internal static bool IsInstalled()
        {
            return File.Exists(Path.Combine(Workspace.BuildFolder(BuildId), "bin", "cnf.exe"));
        }

        private static bool IsRunning()
        {
            Process[] found = Process.GetProcessesByName("cnf");
            foreach (Process p in found) p.Dispose();
            return found.Length > 0;
        }

        // ------------------------------------------------------------------ Save conversion

        private static Slot ReadVersion(string dir, bool cnf)
        {
            try
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(dir, "manifest"));
                List<byte[]> strings = new List<byte[]>();
                int at = 0;
                uint count = 0;
                while (at < raw.Length)
                {
                    if (raw.Length - at < 4) return null;
                    uint n = BitConverter.ToUInt32(raw, at);
                    at += 4;
                    if (cnf && strings.Count == 2 && count == 0) { count = n; if (n == 0) return null; continue; }
                    if (n > raw.Length - at) return null;
                    strings.Add(raw.Skip(at).Take((int)n).ToArray());
                    at += (int)n;
                }
                int blobs = strings.Count - 2;
                if (blobs < 1 || (cnf && count != blobs)) return null;
                string name = Encoding.UTF8.GetString(strings[0]);
                if (!Regex.IsMatch(name, @"^[A-Za-z0-9_-]{1,64}$")) return null;
                DateTime time = File.GetLastWriteTimeUtc(Path.Combine(dir, "manifest"));
                for (int i = 0; i < blobs; i++)
                {
                    FileInfo blob = new FileInfo(Path.Combine(dir, i.ToString(CultureInfo.InvariantCulture)));
                    if (!blob.Exists) return null;
                    if (blob.LastWriteTimeUtc > time) time = blob.LastWriteTimeUtc;
                }
                return new Slot { Name = name, Strings = strings, Dir = dir, Time = time };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static List<KeyValuePair<long, string>> Versions(string slotDir)
        {
            List<KeyValuePair<long, string>> list = new List<KeyValuePair<long, string>>();
            if (!Directory.Exists(slotDir)) return list;
            foreach (string dir in Directory.GetDirectories(slotDir, "v*"))
            {
                long n;
                if (long.TryParse(Path.GetFileName(dir).Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out n))
                    list.Add(new KeyValuePair<long, string>(n, dir));
            }
            list.Sort((a, b) => b.Key.CompareTo(a.Key));
            return list;
        }

        // cnf loads the highest version number; the other ports' slots are ranked by write time.
        private static Slot Best(string slotDir, bool cnf)
        {
            IEnumerable<Slot> valid = Versions(slotDir).Select(v => ReadVersion(v.Value, cnf)).Where(s => s != null);
            return cnf ? valid.FirstOrDefault() : valid.OrderByDescending(s => s.Time).FirstOrDefault();
        }

        private static bool SameBlobs(Slot a, Slot b)
        {
            if (a.Strings.Count != b.Strings.Count) return false;
            for (int i = 0; i < a.Strings.Count - 2; i++)
            {
                string n = i.ToString(CultureInfo.InvariantCulture);
                if (!File.ReadAllBytes(Path.Combine(a.Dir, n)).SequenceEqual(File.ReadAllBytes(Path.Combine(b.Dir, n)))) return false;
            }
            return true;
        }

        private static void WriteVersion(Slot source, string dest, bool cnf)
        {
            Paths.Ensure(dest);
            int blobs = source.Strings.Count - 2;
            for (int i = 0; i < blobs; i++)
            {
                string n = i.ToString(CultureInfo.InvariantCulture);
                File.Copy(Path.Combine(source.Dir, n), Path.Combine(dest, n), true);
            }
            using (MemoryStream ms = new MemoryStream())
            {
                for (int i = 0; i < source.Strings.Count; i++)
                {
                    if (cnf && i == 2) ms.Write(BitConverter.GetBytes((uint)blobs), 0, 4);
                    ms.Write(BitConverter.GetBytes((uint)source.Strings[i].Length), 0, 4);
                    ms.Write(source.Strings[i], 0, source.Strings[i].Length);
                }
                File.WriteAllBytes(Path.Combine(dest, "manifest"), ms.ToArray());
            }
            if (!cnf) File.WriteAllBytes(Path.Combine(dest, "blobs"), BitConverter.GetBytes((uint)blobs));
            foreach (string file in Directory.GetFiles(dest)) File.SetLastWriteTimeUtc(file, source.Time);
        }

        private static string Fnv(string name)
        {
            ulong h = 0xcbf29ce484222325UL;
            unchecked { foreach (byte c in Encoding.UTF8.GetBytes(name)) h = (h ^ c) * 0x100000001b3UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static bool Newer(Slot source, Slot target)
        {
            return target == null || ((source.Time - target.Time).TotalSeconds > 1 && !SameBlobs(source, target));
        }

        internal static int ImportSaves(string vaultRoot)
        {
            if (!IsInstalled() || !Directory.Exists(GameSaveRoot)) return 0;
            int copied = 0;
            string saves = Path.Combine(vaultRoot, "saves");
            foreach (string user in Directory.GetDirectories(GameSaveRoot, "0009*"))
            foreach (string scidDir in Directory.GetDirectories(user, "scid-*"))
            foreach (string slotDir in Directory.GetDirectories(scidDir))
            {
                string stage = "";
                try
                {
                    Slot source = Best(slotDir, true);
                    if (source == null || (DateTime.UtcNow - source.Time).TotalMilliseconds < 250) continue;
                    string scid = Path.GetFileName(scidDir).Substring(5);
                    string owner = !Directory.Exists(saves) ? null : Directory.GetDirectories(saves, "0009*")
                        .FirstOrDefault(d => Directory.Exists(Path.Combine(d, scid)));
                    string dest = Path.Combine(owner ?? Path.Combine(saves, VaultUser), scid, source.Name + "~" + Fnv(source.Name));
                    if (!Newer(source, Best(dest, false))) continue;
                    long next = Versions(dest).Select(v => v.Key).DefaultIfEmpty(0).Max() + 1;
                    stage = Path.Combine(Paths.Ensure(Path.Combine(Paths.Cache, "s")), "c" + Guid.NewGuid().ToString("N").Substring(0, 7));
                    WriteVersion(source, Path.Combine(stage, "v" + next), false);
                    LiveSync.CopySlotContainerShared(stage, dest);
                    copied++;
                }
                catch (Exception ex) { Log.Write("cnf.import", ex.Message); }
                finally { if (stage.Length > 0 && Directory.Exists(stage)) try { Directory.Delete(stage, true); } catch { } }
            }
            return copied;
        }

        internal static int ExportSaves(string vaultRoot)
        {
            string saves = Path.Combine(vaultRoot, "saves");
            if (!IsInstalled() || IsRunning() || !Directory.Exists(saves)) return 0;
            try { BackupOriginal(); }
            catch (Exception ex) { Log.Write("cnf.backup", ex.Message); return 0; }
            int copied = 0;
            foreach (string user in Directory.GetDirectories(saves, "0009*"))
            foreach (string scidDir in Directory.GetDirectories(user))
            {
                string parent = Path.Combine(GameSaveRoot, CnfUser, "scid-" + Path.GetFileName(scidDir));
                Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.Ordinal);
                if (Directory.Exists(parent))
                    foreach (string dir in Directory.GetDirectories(parent))
                    {
                        Slot s = Best(dir, true);
                        if (s != null) known[s.Name] = dir;
                    }
                foreach (string slotDir in Directory.GetDirectories(scidDir, "*~*"))
                {
                    string tmp = "";
                    try
                    {
                        Slot source = Best(slotDir, false);
                        if (source == null) continue;
                        string dest;
                        if (!known.TryGetValue(source.Name, out dest)) dest = Path.Combine(parent, Fnv(source.Name));
                        if (!Newer(source, Best(dest, true))) continue;
                        long next = Versions(dest).Select(v => v.Key).DefaultIfEmpty(0).Max() + 1;
                        string final = Path.Combine(dest, "v" + next);
                        tmp = final + ".tmp";
                        WriteVersion(source, tmp, true);
                        Directory.Move(tmp, final);
                        foreach (KeyValuePair<long, string> old in Versions(dest).Skip(3)) Directory.Delete(old.Value, true);
                        copied++;
                    }
                    catch (Exception ex) { Log.Write("cnf.export", ex.Message); }
                    finally { if (tmp.Length > 0 && Directory.Exists(tmp)) try { Directory.Delete(tmp, true); } catch { } }
                }
            }
            return copied;
        }

        // Saves made before the launcher managed cnf are kept whole, once.
        private static void BackupOriginal()
        {
            string marker = Path.Combine(Paths.Ensure(Paths.State), "cnf-original-backup.txt");
            if (File.Exists(marker)) return;
            string dest = Path.Combine(Paths.Backups, "cnf-original");
            Net.CopyDirectory(GameSaveRoot, dest);
            File.WriteAllText(marker, dest);
        }

        /// <summary>Before the vault is replaced (player, preset, restore): otherwise newer cnf saves would flow back into it.</summary>
        internal static void ClearSaves()
        {
            if (!IsInstalled() || !Directory.Exists(GameSaveRoot)) return;
            if (IsRunning()) throw new IOException("Feche o jogo (cnf) antes de continuar.");
            Net.CopyDirectory(GameSaveRoot, Path.Combine(Paths.Backups, "cnf-replaced-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)));
            Directory.Delete(GameSaveRoot, true);
        }

        // ------------------------------------------------------------------ Install from the author's package

        public static Dictionary<string, object> Install(string path, bool allowUnknown)
        {
            Dictionary<string, object> res = new Dictionary<string, object> { { "ok", false } };
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    // Picking and installing are separate calls so the UI only shows progress while installing.
                    path = Pick();
                    res[path.Length == 0 ? "canceled" : "picked"] = true;
                    res["path"] = path;
                    return res;
                }
                string leaf = Path.GetFileName(path);
                if (!Regex.IsMatch(leaf, @"^cnf.*\.(7z|zip)$", RegexOptions.IgnoreCase) || !File.Exists(path))
                    throw new IOException("Selecione o pacote do CNF (cnf-….7z).");
                string sha;
                using (SHA256 hash = SHA256.Create())
                using (FileStream stream = File.OpenRead(path))
                    sha = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (sha != PackageSha256 && !allowUnknown)
                {
                    res["needsConfirm"] = true;
                    res["path"] = path;
                    res["sha256"] = sha;
                    return res;
                }
                Match m = Regex.Match(leaf, @"cnf-([0-9a-f]{7,40})", RegexOptions.IgnoreCase);
                string version = sha == PackageSha256 ? PackageVersion : m.Success ? m.Groups[1].Value : sha.Substring(0, 10);
                if (IsInstalled())
                {
                    res["message"] = Updates.Install(BuildId, path, version, leaf);
                    res["ok"] = true;
                    res["id"] = BuildId;
                    return res;
                }
                lock (Updates.FilesLock)
                    res = Builds.Install(BuildId, "CNF", path, DownloadUrl, "", version, sha);
                if (Json.Bool(Json.Opt(res, "ok"), false) && !IsInstalled())
                    return new Dictionary<string, object> { { "ok", false }, { "error", "O pacote não contém bin\\cnf.exe." } };
                if (Json.Bool(Json.Opt(res, "ok"), false)) LiveSync.Reconcile("cnf-install");
            }
            catch (Exception ex) { res["ok"] = false; res["error"] = ex.Message; }
            return res;
        }

        internal static string Pick(string title = "CNF (cnf-….7z)", string filter = "CNF|cnf*.7z;cnf*.zip")
        {
            string picked = "";
            Exception failure = null;
            Thread sta = new Thread(new ThreadStart(delegate
            {
                try
                {
                    using (Form owner = new Form { ShowInTaskbar = false, TopMost = true, Opacity = 0 })
                    using (OpenFileDialog dialog = new OpenFileDialog())
                    {
                        owner.Show();
                        dialog.Title = title;
                        dialog.Filter = filter;
                        dialog.InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                        dialog.RestoreDirectory = true;
                        if (dialog.ShowDialog(owner) == DialogResult.OK) picked = dialog.FileName;
                    }
                }
                catch (Exception ex) { failure = ex; }
            }));
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (failure != null) throw failure;
            return picked;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;

namespace HaruLauncher
{
    /// <summary>
    /// Gives a port that must run from the game's root such a root without touching the real one: the game's files are
    /// placed around the port's program, so its mods stay beside it. Big files are hard links (no space used); small
    /// ones are copies, because updates and repairs may overwrite them. Never use junctions here: removing a build
    /// walks into them and would delete the real game.
    /// </summary>
    public static class GameRoot
    {
        public const string ListName = "game-root.txt";
        private const string Title = "game_scarlett_master.exe";
        private const long LinkFrom = 16L * 1024 * 1024;

        private static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".rpf", ".dll", ".bin", ".xml", ".config", ".xvd", ".pri", ".png", ".alignmentchunk" };
        // Mod loaders and port folders that may sit in the real root and must not leak into this one.
        private static readonly HashSet<string> Excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll", "d3d11.dll", "winmm.dll",
              "version.dll", "dsound.dll", "ViceHook.dll", "vise_core.dll",
              "mods", "plugins", "scripts", "profiles", "native", "D3D12", "logs", "cache", "saves", "builds", "backups" };

        public static HashSet<string> Listed(string bin)
        {
            string list = Path.Combine(bin, ListName);
            return new HashSet<string>(File.Exists(list) ? File.ReadAllLines(list) : new string[0], StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The game's executable inside <paramref name="bin"/>, or the real one when links are not possible.</summary>
        public static string Prepare(string game, string bin)
        {
            string real = Path.Combine(game, Title);
            try
            {
                if (string.Equals(Path.GetFullPath(game).TrimEnd('\\'), Path.GetFullPath(bin).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return real;
                if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(game)), Path.GetPathRoot(Path.GetFullPath(bin)), StringComparison.OrdinalIgnoreCase))
                {
                    Log.Write("gameroot", "game and port are on different drives; using the real folder");
                    return real;
                }
                List<string> wanted = new List<string>();
                foreach (string file in Directory.GetFiles(game))
                {
                    string name = Path.GetFileName(file);
                    if (Extensions.Contains(Path.GetExtension(name)) && !Excluded.Contains(name)) wanted.Add(name);
                }
                foreach (string dir in Directory.GetDirectories(game))
                {
                    string name = Path.GetFileName(dir);
                    if (name.StartsWith(".") || Excluded.Contains(name)) continue;
                    foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        wanted.Add(file.Substring(game.TrimEnd('\\').Length + 1));
                }
                wanted.Add(Title); // last: its presence means the root is complete

                HashSet<string> old = Listed(bin);
                HashSet<string> now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string relative in wanted)
                    if (old.Contains(relative) || !File.Exists(Path.Combine(bin, relative))) now.Add(relative);
                foreach (string relative in old)
                    if (!now.Contains(relative) && File.Exists(Path.Combine(bin, relative))) File.Delete(Path.Combine(bin, relative));
                // Written first, so that an interrupted run still knows which files are its own.
                File.WriteAllLines(Path.Combine(bin, ListName), new List<string>(now).ToArray());

                foreach (string relative in wanted)
                {
                    if (!now.Contains(relative)) continue;
                    FileInfo source = new FileInfo(Path.Combine(game, relative));
                    FileInfo target = new FileInfo(Path.Combine(bin, relative));
                    if (target.Exists)
                    {
                        if (target.Length == source.Length && target.LastWriteTimeUtc == source.LastWriteTimeUtc) continue;
                        target.Delete();
                    }
                    Directory.CreateDirectory(target.DirectoryName);
                    if (source.Length < LinkFrom) source.CopyTo(target.FullName);
                    else if (!Native.CreateHardLink(target.FullName, source.FullName, IntPtr.Zero))
                        throw new IOException("could not link " + relative);
                }
                return Path.Combine(bin, Title);
            }
            catch (Exception ex)
            {
                Log.Write("gameroot", ex.Message + "; using the real folder");
                return real;
            }
        }
    }
}

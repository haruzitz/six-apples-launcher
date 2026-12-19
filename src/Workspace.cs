using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HaruLauncher
{
    /// <summary>
    /// Organizacao de pastas do HARU LAUNCHER.
    ///
    /// builds/<id>/        um build (compat layer) registrado
    ///   build.json        metadados do build (nome, exe, origem)
    ///   profile/          configuracao especifica do build (settings.ini, profile.json)
    ///   saves/            saves deste build
    ///   logs/             logs do build
    /// game/               referência ao titulo do jogo (nao e copiado)
    /// mods/catalog/<id>/  mods instalados pelo catalogo do site
    /// mods/local/<id>/    mods proprios / instalados de outra origem
    /// saves/profiles/     perfis de save por build
    /// saves/backups/      backups em ZIP
    /// config/             teclas, graficos e preferencias do launcher
    /// cache/              cache de rede (snapshots dos trackers)
    /// backups/            migracoes, remocoes e snapshots
    /// logs/               log do launcher
    /// </summary>
    public static class Workspace
    {
        public static string BuildsRoot { get { return Paths.Builds; } }
        public static string GameRoot { get { return Path.Combine(Paths.Root, "game"); } }
        public static string ModsCatalog { get { return Path.Combine(Paths.Root, "mods", "catalog"); } }
        public static string ModsLocal { get { return Path.Combine(Paths.Root, "mods", "local"); } }
        public static string SavesProfiles { get { return Path.Combine(Paths.Root, "saves", "profiles"); } }
        public static string SavesBackups { get { return Path.Combine(Paths.Root, "saves", "backups"); } }
        public static string ConfigRoot { get { return Path.Combine(Paths.Root, "config"); } }
        public static string MigrationsRoot { get { return Path.Combine(Paths.Root, "backups", "migrations"); } }
        public static string RemovedRoot { get { return Path.Combine(Paths.Root, "backups", "mods-removed"); } }

        // Remove only retired package files in managed directories. Never follow junctions.
        internal static void CleanRetiredOverlay()
        {
            try
            {
                RemoveOldPackageFile(Path.Combine(Paths.Cache, "ViceMon-v1.2.0-win64.zip"));
                RemoveOldPackageFile(Path.Combine(Paths.Cache, "gh-PEVsufferer_ViceMon.json"));
                foreach (string build in Directory.GetDirectories(BuildsRoot))
                    foreach (string dir in new[] { "bin/plugins", "bin/native/plugins", "bin/VISE/plugins", "bin/shvi/plugins", "bin/mods", "mods" })
                        RemoveOldPackageFile(Path.Combine(build, dir, "ViceMon.asi"));
            }
            catch (Exception ex) { Log.Write("cleanup.overlay", ex.Message); }
        }

        private static void RemoveOldPackageFile(string file)
        {
            if (!File.Exists(file)) return;
            try
            {
                for (var parent = new DirectoryInfo(Path.GetDirectoryName(file)); parent != null; parent = parent.Parent)
                    if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return;
                File.Delete(file);
            }
            catch (Exception ex) { Log.Write("cleanup.overlay", ex.Message); }
        }

        public static void EnsureLayout()
        {
            Paths.EnsureAll();
            Paths.Ensure(BuildsRoot);
            Paths.Ensure(GameRoot);
            Paths.Ensure(ModsCatalog);
            Paths.Ensure(ModsLocal);
            Paths.Ensure(SavesProfiles);
            Paths.Ensure(SavesBackups);
            Paths.Ensure(ConfigRoot);
            Paths.Ensure(MigrationsRoot);
            Paths.Ensure(RemovedRoot);
            Paths.Ensure(Path.Combine(ConfigRoot, "binds"));
            MigrateLegacyFiles();
        }

        /// <summary>Mantem as preferencias gravadas antes do rename (VICE LAUNCH -> HARU LAUNCHER).</summary>
        private static void MigrateLegacyFiles()
        {
            string legacyConfig = Path.Combine(Paths.Root, "vice-launch.json");
            if (File.Exists(legacyConfig) && !File.Exists(Paths.ConfigFile))
            {
                try { File.Copy(legacyConfig, Paths.ConfigFile, true); }
                catch (Exception ex) { Log.Write("workspace", "nao foi possivel migrar config: " + ex.Message); }
            }
        }

        public static string BuildFolder(string id)
        {
            return Path.Combine(BuildsRoot, id);
        }

        public static string BuildProfile(string id)
        {
            return Path.Combine(BuildFolder(id), "profile");
        }

        public static string BuildSaves(string id)
        {
            return Path.Combine(BuildFolder(id), "saves");
        }

        public static string BuildManifest(string id)
        {
            return Path.Combine(BuildFolder(id), "build.json");
        }

        /// <summary>Mapa didatico das pastas, exibido na aba Migracao.</summary>
        public static List<Dictionary<string, object>> FolderMap()
        {
            List<Dictionary<string, object>> map = new List<Dictionary<string, object>>();

            Add(map, "builds/", "Builds baixadas e gerenciadas pelo launcher, com perfil, saves e manifestos.",
                new string[] { "<id>/build.json", "<id>/profile/", "<id>/saves/", "<id>/logs/", "<id>/bin/" });
            Add(map, "game/", "Pasta de dados auxiliares do launcher; game.json aponta para a instalacao do jogo.",
                new string[] { "game.json" });
            Add(map, "mods/catalog/", "Mods instalados pelo catalogo do site (PortWatch).",
                new string[] { "<id>/payload" });
            Add(map, "mods/local/", "Seus mods pessoais ou instalados de outra fonte.",
                new string[] { "<id>/payload" });
            Add(map, "saves/profiles/", "Saves organized por build.",
                new string[] { "<build-id>/" });
            Add(map, "saves/backups/", "Backups em ZIP dos saves.",
                new string[] { "<timestamp>-<label>.zip" });
            Add(map, "config/", "Teclas, graficos e preferencias do launcher.",
                new string[] { "binds/", "haru-launcher.json" });
            Add(map, "cache/", "Snapshots dos trackers (builds e mods) para funcionar offline.",
                new string[] { "builds-snapshot.json", "mods-snapshot.json" });
            Add(map, "state/", "Estado interno do launcher (mods instalados, indice de saves, cache do WebView2).",
                new string[] { "installed-mods.json", "saves-index.json", "webview/" });
            Add(map, "backups/", "Migracoes, remocoes e snapshots de seguranca.",
                new string[] { "migrations/", "mods-removed/", "haru-antigo/" });
            Add(map, "logs/", "Log do launcher.",
                new string[] { "haru-launcher-<data>.log" });

            return map;
        }

        private static void Add(List<Dictionary<string, object>> map, string folder, string what, string[] inside)
        {
            Dictionary<string, object> entry = new Dictionary<string, object>();
            entry["folder"] = folder;
            entry["path"] = Path.Combine(Paths.Root, folder.Replace('/', Path.DirectorySeparatorChar));
            entry["what"] = what;
            entry["inside"] = inside;
            entry["exists"] = Directory.Exists(Json.Str(Json.Opt(entry, "path"), ""));
            map.Add(entry);
        }
    }
}

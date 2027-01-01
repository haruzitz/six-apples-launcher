using System.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HaruLauncher
{
    public class SourceInfo
    {
        public string Id;
        public string Name;
        public string Kind;          // build | launcher | game
        public string Root;
        public string Exe;
        public string DataDir;       // data/7952987A
        public string Notes;
        public bool Detected;

        public Dictionary<string, object> ToDict()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = Id;
            d["name"] = Name;
            d["kind"] = Kind;
            d["root"] = Root;
            d["exe"] = Exe;
            d["dataDir"] = DataDir;
            d["notes"] = Notes;
            d["detected"] = Detected;
            return d;
        }
    }

    public class PlanItem
    {
        public string Group;     // saves | mods | config | build | backups
        public string Kind;      // texto curto describing the action
        public string Source;
        public string Dest;
        public string Action;    // copiar | referenciar | importar
        public long Bytes;
        public int Files;
        public string Note;
        public bool Exists;

        public Dictionary<string, object> ToDict()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["group"] = Group;
            d["kind"] = Kind;
            d["source"] = Source;
            d["dest"] = Dest;
            d["action"] = Action;
            d["bytes"] = Bytes;
            d["files"] = Files;
            d["note"] = Note;
            d["exists"] = Exists;
            return d;
        }
    }

    public static class Migration
    {
        private static readonly string Parent = Path.GetDirectoryName(Paths.Root) ?? Paths.Root;
        public static readonly string[] KnownRoots =
        {
            Path.Combine(Parent,"GTA6-Launcher"),
            Path.Combine(Parent,"Clancy-Larp"),
            Path.Combine(Parent,"Kaique Larp Launcher"),
            Path.Combine(Parent,"Vertex Launcher"),
            Path.Combine(Parent,"LarpCity-AMD-v1.3.0")
        };

        // ------------------------------------------------------------------ deteccao

        public static List<SourceInfo> Detect()
        {
            List<SourceInfo> sources = new List<SourceInfo>();

            sources.Add(DetectHaru());
            sources.Add(DetectClancy());
            sources.Add(DetectKaique());
            sources.Add(DetectGame());
            return sources;
        }

        private static SourceInfo DetectHaru()
        {
            SourceInfo info = new SourceInfo();
            info.Id = "haru";
            info.Name = "Haru Launcher (legacy)";
            info.Kind = "launcher";
            foreach (string root in KnownRoots)
            {
                if (!File.Exists(Path.Combine(root, "GTA6-Launcher.exe"))) continue;
                info.Root = root;
                info.Detected = true;
                info.DataDir = Path.Combine(root, "data", "7952987A");
                info.Notes = "Launcher agregador: tem o perfil unificado (haru-profile.ini), as teclas (bindings.ini), os mods e os backups de saves.";
                break;
            }
            return info;
        }

        private static SourceInfo DetectClancy()
        {
            SourceInfo info = new SourceInfo();
            info.Id = "clancy";
            info.Name = "Clancy-LARP";
            info.Kind = "build";
            string root = Path.Combine(Parent, "Clancy-Larp");
            if (Directory.Exists(root) && Directory.Exists(Path.Combine(root, "bin")))
            {
                info.Root = root;
                info.Detected = true;
                info.Exe = Path.Combine(root, "bin", "clancy.exe");
                info.DataDir = Path.Combine(root, "data", "7952987A");
                info.Notes = "Build Clancy 1.5.0 com bin/, data/7952987A (saves), mods/ (HaruMenu, ViceHook) e controls.ini/bindings.ini.";
            }
            return info;
        }

        private static SourceInfo DetectKaique()
        {
            SourceInfo info = new SourceInfo();
            info.Id = "kaique";
            info.Name = "Kaique Larp Launcher";
            info.Kind = "build";
            string root = Path.Combine(Parent, "Kaique Larp Launcher");
            if (Directory.Exists(root) && Directory.Exists(Path.Combine(root, "bin")))
            {
                info.Root = root;
                info.Detected = true;
                info.Exe = Path.Combine(root, "bin", "clancy.exe");
                info.DataDir = Path.Combine(root, "data", "7952987A");
                info.Notes = "Build Clancy com cache proprio (pipelines/shaders/dstorage) e launcher.ini de opcoes.";
            }
            return info;
        }

        private static SourceInfo DetectGame()
        {
            SourceInfo info = new SourceInfo();
            info.Id = "game";
            info.Name = "Titulo do jogo (GTA VI Xbox)";
            info.Kind = "game";
            try
            {
                foreach (string dir in Directory.GetDirectories(Parent))
                {
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith("GTA6.Xbox", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!File.Exists(Path.Combine(dir, "game_scarlett_master.exe"))) continue;
                    info.Root = dir;
                    info.Detected = true;
                    info.Notes = "Pasta do titulo. Nao e copiada: o launcher apenas registra o caminho.";
                    break;
                }
            }
            catch { }
            return info;
        }

        // ------------------------------------------------------------------ plano

        public static List<PlanItem> Plan()
        {
            List<PlanItem> plan = new List<PlanItem>();
            List<SourceInfo> sources = Detect();
            HashSet<string> usedModNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (SourceInfo source in sources)
            {
                if (!source.Detected) continue;

                if (source.Kind == "game")
                {
                    plan.Add(new PlanItem
                    {
                        Group = "build",
                        Kind = "Referenciar o titulo do jogo",
                        Source = source.Root,
                        Dest = Path.Combine(Workspace.GameRoot, "game.json"),
                        Action = "referenciar",
                        Note = "Os ~30 GB do jogo nao sao copiados."
                    });
                    continue;
                }

                if (source.Kind == "build")
                {
                    string buildId = source.Id;
                    string profileDir = Workspace.BuildProfile(buildId);
                    string savesDir = Workspace.BuildSaves(buildId);

                    plan.Add(new PlanItem
                    {
                        Group = "build",
                        Kind = "Registrar build " + source.Name,
                        Source = source.Root,
                        Dest = Workspace.BuildManifest(buildId),
                        Action = "referenciar",
                        Note = "Executavel: " + source.Exe
                    });

                    AddFile(plan, "build", "settings.ini do build",
                        Path.Combine(source.DataDir, "settings.ini"),
                        Path.Combine(profileDir, "settings.ini"),
                        "Graficos e qualidade do build.");

                    AddFile(plan, "build", "launcher.ini do build",
                        Path.Combine(source.Root, "launcher.ini"),
                        Path.Combine(profileDir, "launcher.ini"),
                        "Opcoes do launcher antigo (upscaler, frame gen, prompts).");

                    AddFile(plan, "build", "controls.ini do build",
                        Path.Combine(source.Root, "controls.ini"),
                        Path.Combine(profileDir, "controls.ini"),
                        "Mapeamento de teclas do proprio build.");

                    AddFile(plan, "build", "bindings.ini do build",
                        Path.Combine(source.Root, "bindings.ini"),
                        Path.Combine(profileDir, "bindings.ini"),
                        "Atalhos do build.");

                    AddDirectory(plan, "saves", "Saves do build",
                        Path.Combine(source.DataDir, "saves"),
                        savesDir,
                        "Copiado, nunca movido.");

                    AddDirectory(plan, "build", "Storage do build",
                        Path.Combine(source.DataDir, "storage"),
                        Path.Combine(Workspace.BuildFolder(buildId), "storage"),
                        "Dados persistentes do titulo (cloudcache, settings).");

                    // Mods locais do build
                    string modsDir = Path.Combine(source.Root, "mods");
                    if (Directory.Exists(modsDir))
                    {
                        foreach (string entry in Directory.GetFileSystemEntries(modsDir))
                        {
                            string name = Path.GetFileName(entry);
                            if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                            {
                                AddFile(plan, "build", "Log do mod: " + name, entry,
                                    Path.Combine(Workspace.BuildFolder(buildId), "logs", name),
                                    "Log de execucao do mod.");
                                continue;
                            }
                            string dest = Path.Combine(Workspace.ModsLocal, UniqueName(usedModNames, source.Id, name));
                            if (Directory.Exists(entry)) AddDirectory(plan, "mods", "Mod local: " + name, entry, Path.Combine(dest, "payload"), "Mod pessoal do build.");
                            else AddFile(plan, "mods", "Mod local: " + name, entry, Path.Combine(dest, "payload", name), "Mod pessoal do build.");
                        }
                    }
                }

                if (source.Kind == "launcher")
                {
                    AddFile(plan, "config", "bindings.ini (teclas do Haru)",
                        Path.Combine(source.Root, "bindings.ini"),
                        Path.Combine(Workspace.ConfigRoot, "binds", "haru-bindings.ini"),
                        "Sensibilidade e atalhos que voce usa.");

                    AddFile(plan, "config", "haru-profile.ini (perfil unificado)",
                        Path.Combine(source.Root, "haru-profile.ini"),
                        Path.Combine(Workspace.ConfigRoot, "binds", "haru-profile.ini"),
                        "FSR, frame generation, prompts, budgets de memoria.");

                    AddFile(plan, "config", "native-keys.txt",
                        Path.Combine(source.Root, "data", "native-keys.txt"),
                        Path.Combine(Workspace.ConfigRoot, "binds", "native-keys.txt"),
                        "Mapa completo de acoes por tecla (referencia do Vertex).");

                    AddFile(plan, "build", "settings.ini do Haru",
                        Path.Combine(source.DataDir, "settings.ini"),
                        Path.Combine(Workspace.BuildProfile("haru"), "settings.ini"),
                        "Graficos aplicados pelo Haru.");

                    AddDirectory(plan, "saves", "Saves do Haru",
                        Path.Combine(source.DataDir, "saves"),
                        Workspace.BuildSaves("haru"),
                        "Copiado, nunca movido.");

                    string modsDir = Path.Combine(source.Root, "mods");
                    if (Directory.Exists(modsDir))
                    {
                        foreach (string entry in Directory.GetFileSystemEntries(modsDir))
                        {
                            string name = Path.GetFileName(entry);
                            if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                            {
                                AddFile(plan, "build", "Log do mod: " + name, entry,
                                    Path.Combine(Workspace.BuildFolder("haru"), "logs", name),
                                    "Log de execucao do mod.");
                                continue;
                            }
                            string dest = Path.Combine(Workspace.ModsLocal, UniqueName(usedModNames, source.Id, name));
                            if (Directory.Exists(entry)) AddDirectory(plan, "mods", "Mod local: " + name, entry, Path.Combine(dest, "payload"), "Mod pessoal do Haru.");
                            else AddFile(plan, "mods", "Mod local: " + name, entry, Path.Combine(dest, "payload", name), "Mod pessoal do Haru.");
                        }
                    }

                    string backups = Path.Combine(source.Root, "backups_saves");
                    if (Directory.Exists(backups))
                    {
                        foreach (string zip in Directory.GetFiles(backups, "*.zip"))
                        {
                            plan.Add(new PlanItem
                            {
                                Group = "backups",
                                Kind = "Backup de saves: " + Path.GetFileName(zip),
                                Source = zip,
                                Dest = Path.Combine(Workspace.SavesBackups, "imported-" + Path.GetFileName(zip)),
                                Action = "copiar",
                                Bytes = new FileInfo(zip).Length,
                                Files = 1
                            });
                        }
                    }
                }
            }

            return plan;
        }

        /// <summary>Evita colisao de nomes quando dois launchers trazem mods com o mesmo nome.</summary>
        private static string UniqueName(HashSet<string> used, string sourceId, string name)
        {
            string candidate = name;
            if (used.Contains(candidate)) candidate = sourceId + "-" + name;
            int counter = 2;
            while (used.Contains(candidate))
            {
                candidate = sourceId + "-" + name + "-" + counter;
                counter++;
            }
            used.Add(candidate);
            return candidate;
        }

        private static void AddFile(List<PlanItem> plan, string group, string kind, string source, string dest, string note)
        {
            if (!File.Exists(source)) return;
            plan.Add(new PlanItem
            {
                Group = group,
                Kind = kind,
                Source = source,
                Dest = dest,
                Action = "copiar",
                Bytes = new FileInfo(source).Length,
                Files = 1,
                Note = note,
                Exists = File.Exists(dest)
            });
        }

        private static void AddDirectory(List<PlanItem> plan, string group, string kind, string source, string dest, string note)
        {
            if (!Directory.Exists(source)) return;
            long size = 0;
            int count = 0;
            try
            {
                foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    count++;
                    try { size += new FileInfo(file).Length; } catch { }
                }
            }
            catch { }
            plan.Add(new PlanItem
            {
                Group = group,
                Kind = kind,
                Source = source,
                Dest = dest,
                Action = "copiar",
                Bytes = size,
                Files = count,
                Note = note,
                Exists = Directory.Exists(dest)
            });
        }

        // ------------------------------------------------------------------ execucao

        public static Dictionary<string, object> Execute()
        {
            Workspace.EnsureLayout();
            List<PlanItem> plan = Plan();
            List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
            int ok = 0, skipped = 0, failed = 0;

            foreach (PlanItem item in plan)
            {
                Dictionary<string, object> entry = item.ToDict();
                try
                {
                    if (item.Action == "referenciar")
                    {
                        if (item.Group == "build" && item.Kind.StartsWith("Registrar build"))
                        {
                            string buildId = ExtractBuildId(item);
                            RegisterBuild(buildId, item);
                        }
                        else if (item.Group == "build" && item.Kind.Contains("titulo"))
                        {
                            WriteGameReference(item.Source);
                        }
                        entry["status"] = "referenciado";
                        ok++;
                    }
                    else if (item.Action == "copiar")
                    {
                        if (File.Exists(item.Source))
                        {
                            Paths.Ensure(Path.GetDirectoryName(item.Dest));
                            File.Copy(item.Source, item.Dest, true);
                            entry["status"] = "copiado";
                            ok++;
                            WriteModManifest(item);
                        }
                        else if (Directory.Exists(item.Source))
                        {
                            Paths.Ensure(item.Dest);
                            Net.CopyDirectory(item.Source, item.Dest);
                            entry["status"] = "copiado";
                            ok++;
                            WriteModManifest(item);
                        }
                        else
                        {
                            entry["status"] = "faltando";
                            skipped++;
                        }
                    }
                    else
                    {
                        entry["status"] = "ignorado";
                        skipped++;
                    }
                }
                catch (Exception ex)
                {
                    entry["status"] = "erro";
                    entry["error"] = ex.Message;
                    failed++;
                    Log.Write("migration.item", item.Source + " -> " + ex.Message);
                }
                results.Add(entry);
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string reportDir = Path.Combine(Workspace.MigrationsRoot, stamp);
            Paths.Ensure(reportDir);

            Dictionary<string, object> report = new Dictionary<string, object>();
            report["createdAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
            report["items"] = results;
            report["ok"] = ok;
            report["skipped"] = skipped;
            report["failed"] = failed;
            report["sources"] = Detect();
            File.WriteAllText(Path.Combine(reportDir, "relatorio.json"), Json.Serialize(report));
            File.WriteAllText(Path.Combine(reportDir, "relatorio.md"), BuildReport(report));
            File.WriteAllText(Path.Combine(Paths.Root, "ONDE-ESTA-O-QUE.md"), BuildFolderMapDoc());

            Dictionary<string, object> response = new Dictionary<string, object>();
            response["ok"] = failed == 0;
            response["ok_count"] = ok;
            response["skipped"] = skipped;
            response["failed"] = failed;
            response["reportDir"] = reportDir;
            response["reportMd"] = Path.Combine(reportDir, "relatorio.md");
            response["items"] = results;
            Log.Write("migration", "concluida: " + ok + " ok, " + skipped + " ignorados, " + failed + " erros");
            return response;
        }

        private static void WriteModManifest(PlanItem item)
        {
            if (item.Group != "mods") return;
            try
            {
                string folder = Path.GetDirectoryName(item.Dest);
                if (folder == null) return;
                if (!folder.EndsWith("payload", StringComparison.OrdinalIgnoreCase)) folder = Path.GetDirectoryName(folder);
                if (folder == null) return;
                string id = Path.GetFileName(folder);
                string friendly = id;
                if (item.Kind.StartsWith("Mod local: ", StringComparison.OrdinalIgnoreCase))
                    friendly = item.Kind.Substring("Mod local: ".Length);
                LocalMods.WriteManifest(folder, friendly, item.Note, item.Source, "", "");
            }
            catch { }
        }

        private static string ExtractBuildId(PlanItem item)
        {
            string dest = item.Dest;
            string parent = Path.GetDirectoryName(dest);
            return Path.GetFileName(parent);
        }

        private static void RegisterBuild(string buildId, PlanItem item)
        {
            SourceInfo source = null;
            foreach (SourceInfo candidate in Detect())
            {
                if (candidate.Kind == "build" && candidate.Id == buildId) { source = candidate; break; }
            }
            if (source == null) return;

            Paths.Ensure(Workspace.BuildFolder(buildId));
            Paths.Ensure(Workspace.BuildProfile(buildId));

            Dictionary<string, object> manifest = new Dictionary<string, object>();
            manifest["id"] = buildId;
            manifest["name"] = source.Name;
            manifest["exe"] = source.Exe;
            manifest["root"] = source.Root;
            manifest["dataDir"] = source.DataDir;
            manifest["registeredAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
            manifest["origin"] = "migracao do Haru Launcher";
            File.WriteAllText(Workspace.BuildManifest(buildId), Json.Serialize(manifest));
        }

        private static void WriteGameReference(string gameRoot)
        {
            Paths.Ensure(Workspace.GameRoot);
            Dictionary<string, object> game = new Dictionary<string, object>();
            game["path"] = gameRoot;
            game["registeredAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
            game["note"] = "O titulo do jogo nao e copiado; o launcher apenas aponta para esta pasta.";
            File.WriteAllText(Path.Combine(Workspace.GameRoot, "game.json"), Json.Serialize(game));
        }

        // ------------------------------------------------------------------ relatorios

        private static string BuildReport(Dictionary<string, object> report)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Migracao Haru -> HARU LAUNCHER");
            sb.AppendLine();
            sb.AppendLine("Data: " + Json.Str(Json.Opt(report, "createdAt"), ""));
            sb.AppendLine();
            sb.AppendLine("Nada foi movido ou apagado na origem: a migracao **copia** e registra.");
            sb.AppendLine();

            List<Dictionary<string, object>> items = Json.List(Json.Opt(report, "items"));
            string currentGroup = "";
            foreach (Dictionary<string, object> item in items)
            {
                string group = Json.Str(Json.Opt(item, "group"), "outros");
                if (group != currentGroup)
                {
                    currentGroup = group;
                    sb.AppendLine();
                    sb.AppendLine("## " + group.ToUpperInvariant());
                    sb.AppendLine();
                    sb.AppendLine("| Item | Origem | Destino | Estado |");
                    sb.AppendLine("| --- | --- | --- | --- |");
                }
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "| {0} | `{1}` | `{2}` | {3} |",
                    Json.Str(Json.Opt(item, "kind"), ""),
                    Shorten(Json.Str(Json.Opt(item, "source"), "")),
                    Shorten(Json.Str(Json.Opt(item, "dest"), "")),
                    Json.Str(Json.Opt(item, "status"), "")));
            }

            sb.AppendLine();
            sb.AppendLine("## Como reverter");
            sb.AppendLine();
            sb.AppendLine("Como tudo foi copiado, basta apagar as pastas de destino listadas acima. ");
            sb.AppendLine("As pastas originais são preservadas.");
            sb.AppendLine("O launcher antigo (Haru/Antigravity) ja foi removido depois da migracao: tudo o que importava foi copiado para as pastas acima.");
            return sb.ToString();
        }

        public static void WriteFolderMapDoc()
        {
            try
            {
                File.WriteAllText(Path.Combine(Paths.Root, "ONDE-ESTA-O-QUE.md"), BuildFolderMapDoc());
            }
            catch (Exception ex) { Log.Write("migration", "nao foi possivel gerar o mapa de pastas: " + ex.Message); }
        }

        private static string BuildFolderMapDoc()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# ONDE ESTA O QUE");
            sb.AppendLine();
            sb.AppendLine("Mapa das pastas do HARU LAUNCHER. Tudo que o launcher cria fica dentro de `HaruLauncher\\`.");
            sb.AppendLine();
            foreach (Dictionary<string, object> entry in Workspace.FolderMap())
            {
                sb.AppendLine("## " + Json.Str(Json.Opt(entry, "folder"), ""));
                sb.AppendLine();
                sb.AppendLine(Json.Str(Json.Opt(entry, "what"), ""));
                sb.AppendLine();
                sb.AppendLine("Caminho: `" + Json.Str(Json.Opt(entry, "path"), "") + "`");
                sb.AppendLine();
                List<object> inside = new List<object>();
                foreach (object item in Json.Arr(Json.Opt(entry, "inside"))) inside.Add(item);
                if (inside.Count > 0)
                {
                    sb.AppendLine("Dentro:");
                    foreach (object item in inside) sb.AppendLine("- `" + Json.Str(item, "") + "`");
                    sb.AppendLine();
                }
            }
            sb.AppendLine("## Builds registrados");
            sb.AppendLine();
            try
            {
                foreach (string dir in Directory.GetDirectories(Workspace.BuildsRoot))
                {
                    string manifest = Path.Combine(dir, "build.json");
                    if (!File.Exists(manifest)) continue;
                    object parsed = Json.Parse(File.ReadAllText(manifest));
                    sb.AppendLine("### " + Json.Str(Json.Opt(Json.Obj(parsed), "name"), Path.GetFileName(dir)));
                    sb.AppendLine();
                    sb.AppendLine("- id: `" + Path.GetFileName(dir) + "`");
                    sb.AppendLine("- executavel: `" + Json.Str(Json.Opt(Json.Obj(parsed), "exe"), "") + "`");
                    sb.AppendLine("- pasta original: `" + Json.Str(Json.Opt(Json.Obj(parsed), "root"), "") + "`");
                    sb.AppendLine();
                }
            }
            catch { }
            return sb.ToString();
        }

        private static string Shorten(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.Length <= 70) return path;
            return "..." + path.Substring(path.Length - 67);
        }

        // ==================================================================
        // Assistente de Migracao Segura (Rafa / Ports avulsos / VODKA)
        // ==================================================================

        private static readonly object DiscoverLock = new object();
        private static Dictionary<string, object> _discoverCache;
        private static DateTime _discoverCacheUtc = DateTime.MinValue;

        private static readonly object TasksLock = new object();
        private static readonly Dictionary<string, MigrationTaskState> Tasks = new Dictionary<string, MigrationTaskState>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> TaskOrder = new List<string>();

        private static readonly string[] KnownPortExeNames =
        {
            "cnf.exe", "frankenstein.exe", "suspect-native.exe", "vodka.exe", "vodka-custom.exe", "clancy.exe", "victory-amd.exe", "victory.exe",
            "larp.exe", "kelvaroq-engine.exe", "kelvaroq.exe", "kelvaroq-cli.exe",
            "whiskey-hybrid.exe", "whiskey.exe", "minixs.exe", "kovak.exe", "tequila.exe",
            "darner.exe", "donnie.exe", "sixmoon.exe", "mandy.exe", "jaxe.exe",
            "oceandrive.exe", "vesper.exe", "miranda.exe", "luna.exe", "mothercore.exe",
            "leila.exe", "shadder.exe", "bandaid.exe", "dagorhir.exe", "vividia.exe",
            "kaixabank.exe", "revictory.exe", "sherex.exe", "cool_fox.exe", "foxhound.exe"
        };

        private static readonly HashSet<string> RuntimeSkipDlls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vise_core.dll", "xinput1_4.dll", "vicehook.dll", "scripthookvi.dll", "shvi_core.dll",
            "vise-luau.asi", "vise-vfs.asi", "vise-mnk.asi", "vise-menu.asi", "dxgi.dll",
            "sdl3.dll", "d3d12core.dll", "d3d12sdklayers.dll", "libxell.dll", "libxess.dll",
            "libxess_fg.dll", "amd_fidelityfx_dx12.dll", "amd_fidelityfx_loader_dx12.dll",
            "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll",
            "amd_fidelityfx_denoiser_dx12.dll", "nvngx_dlss.dll", "nvngx_dlssg.dll",
            "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_g.dll",
            "zzz_haru_tradutor.dll", "haru_tradutor.dll", "button-icons-dxgi.dll",
            "larp-button-icons.asi", "ViceMon.asi"
        };

        private class MigrationTaskState
        {
            public string TaskId;
            public string Phase = "preparing";
            public double Percent;
            public int FilesDone;
            public int FilesTotal;
            public int FilesSkipped;
            public long BytesDone;
            public long BytesTotal;
            public string CurrentItem = "";
            public string Message = "";
            public string Error = "";
            public string BackupPath = "";
            public string TargetBuildId = "";
            public List<string> SummaryLines = new List<string>();
            public volatile bool CancelRequested;
        }

        private class CopyPair
        {
            public string Src;
            public string Dst;
            public long Size;
            public DateTime SrcTimeUtc;
        }

        private static string NormalizeFullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try { return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/'); }
            catch { return path.Trim().Trim('"').TrimEnd('\\', '/'); }
        }

        private static bool IsInsideSixApples(string path)
        {
            string full = NormalizeFullPath(path);
            string root = NormalizeFullPath(Paths.Root);
            if (full.Length == 0 || root.Length == 0) return false;
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsIgnoredExeName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return true;
            string low = fileName.ToLowerInvariant();
            if (low == "game_scarlett_master.exe") return true;
            return low.Contains("launcher") || low.Contains("setup") || low.Contains("install") ||
                   low.Contains("uninst") || low.Contains("crash") ||
                   low.Contains("watch") || low.Contains("update") || low.Contains("preset");
        }

        private static string FindPortExecutable(string folder)
        {
            return FindPortExecutable(folder, true);
        }

        private static string FindPortExecutable(string folder, bool allowUnknownExe)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return "";
            List<string> searchDirs = new List<string>();
            string binDir = Path.Combine(folder, "bin");
            if (Directory.Exists(binDir)) searchDirs.Add(binDir);
            string binNative = Path.Combine(folder, "bin", "native");
            if (Directory.Exists(binNative)) searchDirs.Add(binNative);
            searchDirs.Add(folder);

            HashSet<string> knownSet = new HashSet<string>(KnownPortExeNames, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in searchDirs)
            {
                try
                {
                    foreach (string exe in Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        string leaf = Path.GetFileName(exe);
                        if (knownSet.Contains(leaf)) return exe;
                    }
                }
                catch { }
            }

            if (!allowUnknownExe) return "";

            foreach (string dir in searchDirs)
            {
                try
                {
                    foreach (string exe in Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        string leaf = Path.GetFileName(exe);
                        if (!IsIgnoredExeName(leaf)) return exe;
                    }
                }
                catch { }
            }
            return "";
        }

        private static bool LooksLikePortFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;
            if (FindPortExecutable(folder, false).Length > 0) return true;
            if (File.Exists(Path.Combine(folder, "vodka-launcher.exe")) ||
                File.Exists(Path.Combine(folder, "launcher-config.json")) ||
                Directory.Exists(Path.Combine(folder, "data", "7952987A")) ||
                Directory.Exists(Path.Combine(folder, "cache", "shaders")) ||
                Directory.Exists(Path.Combine(folder, "shader-replace")) ||
                Directory.Exists(Path.Combine(folder, "bin", "shader-replace")))
                return true;
            return false;
        }

        private static bool IsUnsafeScanRoot(string path)
        {
            string norm = NormalizeFullPath(path);
            if (norm.Length == 0) return true;
            try
            {
                string driveRoot = NormalizeFullPath(Path.GetPathRoot(norm));
                if (string.Equals(norm, driveRoot, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            string[] blocked = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System)
            };
            foreach (string b in blocked)
            {
                string bn = NormalizeFullPath(b);
                if (bn.Length > 0 && string.Equals(norm, bn, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string IdentifyPortFamily(string folderName, string exePath)
        {
            string combined = ((folderName ?? "") + " " + Path.GetFileName(exePath ?? "")).ToLowerInvariant();
            if (combined.Contains("vodka")) return "vodka";
            if (combined.Contains("clancy") || combined.Contains("kaique")) return "clancy";
            if (combined.Contains("victory-bogdy") || combined.Contains("victory-amd") || combined.Contains("bogdy")) return "victory-bogdy";
            if (combined.Contains("victory")) return "victory";
            if (combined.Contains("kelvaroq")) return "kelvaroq";
            if (combined.Contains("whiskey")) return "whiskey";
            if (combined.Contains("minixs")) return "minixs";
            if (combined.Contains("kovak")) return "kovak";
            if (combined.Contains("sixmoon")) return "sixmoon";
            if (combined.Contains("darner")) return "darner";
            if (combined.Contains("donnie")) return "donnie";
            if (combined.Contains("larp")) return "larp";
            return "other";
        }

        private static void CanonicalBuildMeta(string family, string folderName, out string targetId, out string displayName, out string repoUrl)
        {
            List<Dictionary<string, object>> installed = Builds.Installed();
            foreach (Dictionary<string, object> b in installed)
            {
                string bid = Json.Str(Json.Opt(b, "id"), "");
                string bexe = Json.Str(Json.Opt(b, "exe"), "");
                string bf = IdentifyPortFamily(bid, bexe);
                if (family != "other" && string.Equals(bf, family, StringComparison.OrdinalIgnoreCase))
                {
                    targetId = bid;
                    displayName = Json.Str(Json.Opt(b, "name"), PrettyTitle(folderName));
                    repoUrl = Json.Str(Json.Opt(b, "repoUrl"), "");
                    return;
                }
            }
            if (string.Equals(family, "larp", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Dictionary<string, object> b in installed)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    string bexe = Json.Str(Json.Opt(b, "exe"), "");
                    string bf = IdentifyPortFamily(bid, bexe);
                    if (string.Equals(bf, "vodka", StringComparison.OrdinalIgnoreCase))
                    {
                        targetId = bid;
                        displayName = Json.Str(Json.Opt(b, "name"), "VODKA");
                        repoUrl = Json.Str(Json.Opt(b, "repoUrl"), "");
                        return;
                    }
                }
            }

            switch (family)
            {
                case "vodka":
                    targetId = "pw-vodka";
                    displayName = "VODKA";
                    repoUrl = "";
                    break;
                case "clancy":
                    targetId = "clancy";
                    displayName = "Clancy Larp";
                    repoUrl = "https://github.com/ka1qux/clancy-larp";
                    break;
                case "victory-bogdy":
                    targetId = "victory-bogdy";
                    displayName = "Victory Bogdy";
                    repoUrl = "https://git.victorybogdy.com/victory-bogdy/victory-bogdy";
                    break;
                case "larp":
                    targetId = "larpcity";
                    displayName = "LarpCity";
                    repoUrl = "https://git.larpcity.xyz/larpcity/larp";
                    break;
                case "kelvaroq":
                    targetId = "kelvaroq";
                    displayName = "Kelvaroq";
                    repoUrl = Kelvaroq.GitUrl;
                    break;
                default:
                    string slug = Catalog.Slug(string.IsNullOrEmpty(folderName) ? family : folderName);
                    if (slug.Length == 0) slug = "port-migrado";
                    targetId = "migrated-" + slug;
                    displayName = PrettyTitle(string.IsNullOrEmpty(folderName) ? family : folderName);
                    repoUrl = "";
                    break;
            }
        }

        private static string PrettyTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Port externo";
            return raw.Replace('-', ' ').Replace('_', ' ').Trim();
        }

        private static void MeasureDir(string dir, out int files, out long bytes)
        {
            files = 0;
            bytes = 0;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string leaf = Path.GetFileName(f);
                    if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                        leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        continue;
                    files++;
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
        }

        private static string ComputeExeFingerprint(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return "";
            try
            {
                FileInfo fi = new FileInfo(exePath);
                if (fi.Length <= 0) return "";
                using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(12);
                    for (int i = 0; i < 6 && i < hash.Length; i++)
                        sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                    return fi.Length.ToString(CultureInfo.InvariantCulture) + "-" + sb.ToString();
                }
            }
            catch { return ""; }
        }

        private static Dictionary<string, string> ReadVodkaLauncherConfig(string configPath)
        {
            if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return null;
            try
            {
                Dictionary<string, object> raw = Json.Obj(Json.Parse(File.ReadAllText(configPath, Encoding.UTF8)));
                if (raw == null || raw.Count == 0) return null;
                string larpExe = Json.Str(Json.Opt(raw, "larpExe"), "");
                string dataDir = Json.Str(Json.Opt(raw, "dataDir"), "");
                string cacheDir = Json.Str(Json.Opt(raw, "cacheDir"), "");
                if (string.IsNullOrEmpty(larpExe) && string.IsNullOrEmpty(dataDir) && string.IsNullOrEmpty(cacheDir))
                    return null;

                string rawConsole = Json.Str(Json.Opt(raw, "console"), "").Trim().ToLowerInvariant();
                string consoleTarget = (rawConsole == "series-s" || rawConsole == "series-x") ? rawConsole : "";

                Dictionary<string, string> cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                cfg["configPath"] = NormalizeFullPath(configPath);
                cfg["larpExe"] = larpExe.Length > 0 ? NormalizeFullPath(larpExe) : "";
                cfg["dataDir"] = dataDir.Length > 0 ? NormalizeFullPath(dataDir) : "";
                cfg["cacheDir"] = cacheDir.Length > 0 ? NormalizeFullPath(cacheDir) : "";
                cfg["gameDir"] = NormalizeFullPath(Json.Str(Json.Opt(raw, "gameDir"), ""));
                cfg["console"] = consoleTarget;
                cfg["bindings"] = NormalizeFullPath(Json.Str(Json.Opt(raw, "bindings"), ""));
                cfg["modsDir"] = NormalizeFullPath(Json.Str(Json.Opt(raw, "modsDir"), ""));
                return cfg;
            }
            catch { return null; }
        }

        internal static List<Dictionary<string, string>> DiscoverVodkaConfigsForDiagnostics()
        {
            return FindVodkaLauncherConfigs();
        }

        private static List<Dictionary<string, string>> FindVodkaLauncherConfigs()
        {
            List<Dictionary<string, string>> found = new List<Dictionary<string, string>>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> skipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Microsoft", "Google", "Discord", "Temp", "Packages", "Programs",
                "Mozilla", "Adobe", "NVIDIA", "AMD", "Intel", "Steam", "Cache", "CrashDumps"
            };

            List<string> roots = new List<string>();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(appData)) roots.Add(appData);
            if (!string.IsNullOrEmpty(localApp)) roots.Add(localApp);

            List<string> candidates = new List<string>();
            foreach (string r in roots)
            {
                if (!Directory.Exists(r)) continue;
                foreach (string known in new[] { "vodka", "vodka-launcher", "VODKA-Launcher", "com.vodka.launcher", "larp", "LarpCity" })
                    candidates.Add(Path.Combine(r, known, "launcher-config.json"));
                try
                {
                    foreach (string sub in Directory.GetDirectories(r))
                    {
                        string leaf = Path.GetFileName(sub);
                        if (skipDirs.Contains(leaf)) continue;
                        candidates.Add(Path.Combine(sub, "launcher-config.json"));
                        try
                        {
                            foreach (string sub2 in Directory.GetDirectories(sub))
                            {
                                string leaf2 = Path.GetFileName(sub2);
                                if (skipDirs.Contains(leaf2)) continue;
                                candidates.Add(Path.Combine(sub2, "launcher-config.json"));
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            foreach (string c in candidates)
            {
                string norm = NormalizeFullPath(c);
                if (norm.Length == 0 || !seen.Add(norm) || !File.Exists(norm)) continue;
                Dictionary<string, string> cfg = ReadVodkaLauncherConfig(norm);
                if (cfg != null) found.Add(cfg);
            }
            return found;
        }

        private static string FindData79Root(string root, string family)
        {
            return FindData79Root(root, family, "");
        }

        private static bool HasDirectSaveFiles(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            try
            {
                if (File.Exists(Path.Combine(dir, "manifest"))) return true;
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (name.StartsWith("0009", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("SettingsProfileSettings", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Player~", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static long ScoreData79Candidate(string cand)
        {
            if (string.IsNullOrEmpty(cand) || !Directory.Exists(cand)) return -1;
            int saveFiles = 0;
            long saveBytes = 0;
            string savesSub = Path.Combine(cand, "saves");
            if (Directory.Exists(savesSub))
                MeasureDir(savesSub, out saveFiles, out saveBytes);
            else if (HasDirectSaveFiles(cand))
                MeasureDir(cand, out saveFiles, out saveBytes);

            int slotCount = 0;
            int maxPct = -1;
            if (saveFiles > 0)
            {
                try
                {
                    List<Dictionary<string, object>> slots = Saves.ParseFolderProgress(cand);
                    slotCount = slots.Count;
                    foreach (Dictionary<string, object> s in slots)
                    {
                        int p = Json.Int(Json.Opt(s, "percent"), -1);
                        if (p > maxPct) maxPct = p;
                    }
                }
                catch { }
            }

            int storageFiles = 0;
            long storageBytes = 0;
            MeasureDir(Path.Combine(cand, "storage"), out storageFiles, out storageBytes);
            bool hasIni = File.Exists(Path.Combine(cand, "settings.ini"));

            if (slotCount > 0)
                return 1000000L + (long)slotCount * 10000L + (long)Math.Max(0, maxPct) * 50L + saveFiles;
            if (saveFiles > 0)
                return 10000L + saveFiles;
            if (storageFiles > 0)
                return 100L + storageFiles;
            if (hasIni)
                return 10L;
            return 0L;
        }

        private static void AddDataChildren(Action<string> addCand, string dataDir)
        {
            if (string.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir)) return;
            addCand(Path.Combine(dataDir, "7952987A"));
            addCand(Path.Combine(dataDir, "00000000"));
            addCand(Path.Combine(dataDir, "saves"));
            addCand(dataDir);
            try
            {
                foreach (string sub in Directory.GetDirectories(dataDir))
                    addCand(sub);
            }
            catch { }
        }

        private static string FindData79Root(string root, string family, string dataDirHint)
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addCand = delegate(string p)
            {
                string norm = NormalizeFullPath(p);
                if (norm.Length > 0 && !IsInsideSixApples(norm) && seen.Add(norm))
                    candidates.Add(norm);
            };

            // A manually chosen save tree must not lose to a larger AppData profile.
            if (string.Equals(Path.GetFileName(root), "saves", StringComparison.OrdinalIgnoreCase) && HasDirectSaveFiles(root))
                return root;
            if (string.IsNullOrEmpty(dataDirHint) && Directory.Exists(Path.Combine(root, "saves")) && HasDirectSaveFiles(Path.Combine(root, "saves")))
                return root;
            if (!string.IsNullOrEmpty(dataDirHint) && !IsInsideSixApples(dataDirHint) &&
                (HasDirectSaveFiles(dataDirHint) || HasDirectSaveFiles(Path.Combine(dataDirHint, "saves"))))
                return dataDirHint;
            if (!string.IsNullOrEmpty(dataDirHint))
                AddDataChildren(addCand, dataDirHint);

            AddDataChildren(addCand, Path.Combine(root, "data"));
            AddDataChildren(addCand, Path.Combine(root, "bin", "data"));
            addCand(Path.Combine(root, "7952987A"));
            addCand(Path.Combine(root, "saves"));

            string leaf = Path.GetFileName(root);
            if (string.Equals(leaf, "Launcher", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "vodka", StringComparison.OrdinalIgnoreCase))
            {
                string parent = Path.GetDirectoryName(root);
                if (!string.IsNullOrEmpty(parent) && !IsUnsafeScanRoot(parent))
                {
                    AddDataChildren(addCand, Path.Combine(parent, "data"));
                    addCand(Path.Combine(parent, "saves"));
                }
            }

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(family) && family != "other")
                AddDataChildren(addCand, Path.Combine(localApp, family, "data"));
            if (family == "vodka" || family == "larp" || family == "sixmoon" || family == "victory" || family == "victory-bogdy" || family == "darner" || family == "donnie" || family == "whiskey" || family == "minixs")
            {
                AddDataChildren(addCand, Path.Combine(localApp, "larp", "data"));
                AddDataChildren(addCand, Path.Combine(appData, "larp", "data"));
                AddDataChildren(addCand, Path.Combine(localApp, "LarpCity", "data"));
                AddDataChildren(addCand, Path.Combine(appData, "LarpCity", "data"));
                addCand(Path.Combine(localApp, "LarpCity", "saves"));
                AddDataChildren(addCand, Path.Combine(localApp, "vodka", "data"));
                AddDataChildren(addCand, Path.Combine(localApp, "VODKA-Launcher", "data"));
                AddDataChildren(addCand, Path.Combine(appData, "VODKA-Launcher", "data"));
                addCand(Path.Combine(localApp, "larp", "saves"));
            }

            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProf))
            {
                string savedGames = Path.Combine(userProf, "Saved Games");
                addCand(Path.Combine(savedGames, "GTA VI"));
                addCand(Path.Combine(savedGames, "larp"));
                addCand(Path.Combine(savedGames, "vodka"));
            }
            string curGame = Builds.GameFolder();
            if (!string.IsNullOrEmpty(curGame) && !IsInsideSixApples(curGame))
            {
                AddDataChildren(addCand, Path.Combine(curGame, "data"));
                addCand(Path.Combine(curGame, "saves"));
            }

            string bestPath = "";
            long bestScore = 0;
            foreach (string cand in candidates)
            {
                long sc = ScoreData79Candidate(cand);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestPath = cand;
                }
            }
            if (!string.IsNullOrEmpty(bestPath)) return bestPath;

            if (!string.IsNullOrEmpty(dataDirHint))
            {
                string hint79 = Path.Combine(dataDirHint, "7952987A");
                if (Directory.Exists(hint79) && !IsInsideSixApples(hint79)) return NormalizeFullPath(hint79);
            }
            string fallback = Path.Combine(root, "data", "7952987A");
            if (Directory.Exists(fallback) && !IsInsideSixApples(fallback)) return NormalizeFullPath(fallback);
            return "";
        }

        private static void MeasureExtraCache(string cacheDir, out int files, out long bytes)
        {
            files = 0;
            bytes = 0;
            if (string.IsNullOrEmpty(cacheDir) || !Directory.Exists(cacheDir)) return;
            try
            {
                foreach (string f in Directory.GetFiles(cacheDir, "*", SearchOption.TopDirectoryOnly))
                {
                    string leaf = Path.GetFileName(f);
                    if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                        leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        continue;
                    files++;
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
                foreach (string sub in Directory.GetDirectories(cacheDir))
                {
                    string subName = Path.GetFileName(sub).ToLowerInvariant();
                    if (subName == "shaders" || subName == "pipelines" || subName == "dstorage" || subName == "images")
                        continue;
                    int sf; long sb;
                    MeasureDir(sub, out sf, out sb);
                    files += sf;
                    bytes += sb;
                }
            }
            catch { }
        }

        private static long ScoreCacheCandidate(string cacheDir)
        {
            if (string.IsNullOrEmpty(cacheDir) || !Directory.Exists(cacheDir)) return -1;
            int shFiles, piFiles, imFiles, dsFiles, exFiles;
            long shBytes, piBytes, imBytes, dsBytes, exBytes;
            MeasureDir(Path.Combine(cacheDir, "shaders"), out shFiles, out shBytes);
            MeasureDir(Path.Combine(cacheDir, "pipelines"), out piFiles, out piBytes);
            MeasureDir(Path.Combine(cacheDir, "images"), out imFiles, out imBytes);
            MeasureDir(Path.Combine(cacheDir, "dstorage"), out dsFiles, out dsBytes);
            MeasureExtraCache(cacheDir, out exFiles, out exBytes);

            int totalFiles = shFiles + piFiles + imFiles + dsFiles + exFiles;
            if (totalFiles <= 0) return 0;

            return ((long)shFiles + piFiles) * 1000L +
                   ((shBytes + piBytes) > 0 ? 10000L : 0L) +
                   (long)imFiles * 50L +
                   (long)exFiles * 25L +
                   (dsFiles > 0 ? 10L : 0L);
        }

        private static string FindCacheRoot(string root, string family)
        {
            return FindCacheRoot(root, family, "");
        }

        private static string FindCacheRoot(string root, string family, string cacheDirHint)
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addCand = delegate(string p)
            {
                string norm = NormalizeFullPath(p);
                if (norm.Length > 0 && !IsInsideSixApples(norm) && seen.Add(norm))
                    candidates.Add(norm);
            };

            if (string.Equals(Path.GetFileName(root), "cache", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(root, "pipelines"))) return root;
            if (!string.IsNullOrEmpty(cacheDirHint) && !IsInsideSixApples(cacheDirHint) &&
                Directory.Exists(Path.Combine(cacheDirHint, "pipelines"))) return cacheDirHint;
            if (!string.IsNullOrEmpty(cacheDirHint)) addCand(cacheDirHint);
            string c1 = Path.Combine(root, "cache");
            addCand(c1);
            addCand(Path.Combine(root, "bin", "cache"));
            if (Directory.Exists(Path.Combine(root, "shaders")) || Directory.Exists(Path.Combine(root, "pipelines")))
                addCand(root);

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(family) && family != "other")
                addCand(Path.Combine(localApp, family, "cache"));
            if (family == "vodka" || family == "larp" || family == "sixmoon" || family == "victory" || family == "victory-bogdy" || family == "darner" || family == "donnie" || family == "whiskey" || family == "minixs")
                addCand(Path.Combine(localApp, "larp", "cache"));

            string bestPath = "";
            long bestScore = 0;
            foreach (string cand in candidates)
            {
                long sc = ScoreCacheCandidate(cand);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestPath = cand;
                }
            }
            if (!string.IsNullOrEmpty(bestPath)) return bestPath;
            if (!string.IsNullOrEmpty(cacheDirHint) && Directory.Exists(cacheDirHint)) return NormalizeFullPath(cacheDirHint);
            if (Directory.Exists(c1)) return NormalizeFullPath(c1);
            return "";
        }

        private static List<string> FindUserModsInFolder(string root)
        {
            List<string> found = new List<string>();
            string[] searchDirs =
            {
                Path.Combine(root, "mods"),
                Path.Combine(root, "bin", "mods"),
                Path.Combine(root, "plugins"),
                Path.Combine(root, "bin", "plugins"),
                Path.Combine(root, "scripts"),
                Path.Combine(root, "bin", "scripts")
            };
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in searchDirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".asi" && ext != ".dll" && ext != ".luau" && ext != ".lua") continue;
                        string lowRel = f.Substring(dir.Length).Replace('\\', '/').ToLowerInvariant();
                        if (lowRel.Contains("/tests/") || lowRel.Contains("/examples/") || lowRel.Contains("/lib/")) continue;
                        string name = Path.GetFileName(f);
                        if (RuntimeSkipDlls.Contains(name)) continue;
                        if (seenNames.Add(name)) found.Add(f);
                    }
                }
                catch { }
            }
            return found;
        }

        private static Dictionary<string, object> InspectDirectoryCandidate(
            string folderPath,
            string originType,
            string originLabel,
            string saveBackupsOverride,
            string gamePathHint)
        {
            return InspectDirectoryCandidate(folderPath, originType, originLabel, saveBackupsOverride, gamePathHint, "", "", "");
        }

        private static Dictionary<string, object> InspectDirectoryCandidate(
            string folderPath,
            string originType,
            string originLabel,
            string saveBackupsOverride,
            string gamePathHint,
            string cacheDirHint,
            string dataDirHint,
            string consoleHint)
        {
            string full = NormalizeFullPath(folderPath);
            if (full.Length == 0 || !Directory.Exists(full) || IsInsideSixApples(full))
                return null;

            string folderName = Path.GetFileName(full);
            if (string.Equals(folderName, "bin", StringComparison.OrdinalIgnoreCase))
            {
                string parent = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(parent) &&
                    (Directory.Exists(Path.Combine(parent, "data")) || Directory.Exists(Path.Combine(parent, "cache"))))
                {
                    full = parent;
                    folderName = Path.GetFileName(full);
                }
            }

            string localCfgPath = Path.Combine(full, "launcher-config.json");
            if (!File.Exists(localCfgPath))
            {
                string parentForCfg = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(parentForCfg) && !IsUnsafeScanRoot(parentForCfg))
                {
                    string parentCfgPath = Path.Combine(parentForCfg, "launcher-config.json");
                    if (File.Exists(parentCfgPath)) localCfgPath = parentCfgPath;
                }
            }
            Dictionary<string, string> localCfg = File.Exists(localCfgPath) ? ReadVodkaLauncherConfig(localCfgPath) : null;
            if (localCfg != null)
            {
                if (string.IsNullOrEmpty(cacheDirHint) && localCfg.ContainsKey("cacheDir"))
                    cacheDirHint = localCfg["cacheDir"];
                if (string.IsNullOrEmpty(dataDirHint) && localCfg.ContainsKey("dataDir"))
                    dataDirHint = localCfg["dataDir"];
                if (string.IsNullOrEmpty(gamePathHint) && localCfg.ContainsKey("gameDir"))
                    gamePathHint = localCfg["gameDir"];
                if (string.IsNullOrEmpty(consoleHint) && localCfg.ContainsKey("console"))
                    consoleHint = localCfg["console"];
            }
            if (!string.IsNullOrEmpty(cacheDirHint) && IsInsideSixApples(cacheDirHint)) cacheDirHint = "";
            if (!string.IsNullOrEmpty(dataDirHint) && IsInsideSixApples(dataDirHint)) dataDirHint = "";

            string exePath = FindPortExecutable(full);
            if (exePath.Length == 0 && localCfg != null && localCfg.ContainsKey("larpExe") &&
                localCfg["larpExe"].Length > 0 && File.Exists(localCfg["larpExe"]) && !IsInsideSixApples(localCfg["larpExe"]))
            {
                exePath = localCfg["larpExe"];
            }
            string family = IdentifyPortFamily(folderName, exePath);
            string suggestedId, suggestedName, suggestedRepo;
            CanonicalBuildMeta(family, folderName, out suggestedId, out suggestedName, out suggestedRepo);

            string data79 = FindData79Root(full, family, dataDirHint);
            int saveFiles = 0;
            long saveBytes = 0;
            string saveSummary = "";
            List<Dictionary<string, object>> slots = new List<Dictionary<string, object>>();
            if (!string.IsNullOrEmpty(data79))
            {
                string savesSub = Path.Combine(data79, "saves");
                if (Directory.Exists(savesSub))
                    MeasureDir(savesSub, out saveFiles, out saveBytes);
                else if (HasDirectSaveFiles(data79))
                    MeasureDir(data79, out saveFiles, out saveBytes);

                slots = Saves.ParseFolderProgress(data79);
                if (slots.Count > 0)
                {
                    Dictionary<string, object> top = slots[0];
                    int pct = Json.Int(Json.Opt(top, "percent"), -1);
                    string mission = Json.Str(Json.Opt(top, "mission"), "");
                    string slot = Json.Str(Json.Opt(top, "slot"), "");
                    saveSummary = (slot.Length > 0 ? slot : "Save") +
                                  (pct >= 0 ? (" · " + pct + "%") : "") +
                                  (mission.Length > 0 ? (" · " + mission) : "");
                }
            }

            string saveBackupsDir = "";
            int backupZipCount = 0;
            long backupZipBytes = 0;
            foreach (string cand in new[] { saveBackupsOverride, Path.Combine(full, "backups_saves"), Path.Combine(full, "Backups de saves") })
            {
                if (string.IsNullOrEmpty(cand) || !Directory.Exists(cand)) continue;
                try
                {
                    string[] zips = Directory.GetFiles(cand, "*.zip", SearchOption.TopDirectoryOnly);
                    if (zips.Length > 0)
                    {
                        saveBackupsDir = cand;
                        backupZipCount = zips.Length;
                        foreach (string z in zips)
                        {
                            try { backupZipBytes += new FileInfo(z).Length; } catch { }
                        }
                        break;
                    }
                }
                catch { }
            }

            string cacheRoot = FindCacheRoot(full, family, cacheDirHint);
            int shaderFiles = 0, pipelineFiles = 0, dstorageFiles = 0, imageFiles = 0, extraCacheFiles = 0;
            long shaderBytes = 0, pipelineBytes = 0, dstorageBytes = 0, imageBytes = 0, extraCacheBytes = 0;
            if (!string.IsNullOrEmpty(cacheRoot))
            {
                MeasureDir(Path.Combine(cacheRoot, "shaders"), out shaderFiles, out shaderBytes);
                MeasureDir(Path.Combine(cacheRoot, "pipelines"), out pipelineFiles, out pipelineBytes);
                MeasureDir(Path.Combine(cacheRoot, "dstorage"), out dstorageFiles, out dstorageBytes);
                MeasureDir(Path.Combine(cacheRoot, "images"), out imageFiles, out imageBytes);
                MeasureExtraCache(cacheRoot, out extraCacheFiles, out extraCacheBytes);
            }

            string settingsPath = !string.IsNullOrEmpty(data79) && File.Exists(Path.Combine(data79, "settings.ini"))
                ? Path.Combine(data79, "settings.ini") : "";
            string controlsPath = File.Exists(Path.Combine(full, "controls.ini"))
                ? Path.Combine(full, "controls.ini")
                : (File.Exists(Path.Combine(full, "bin", "controls.ini")) ? Path.Combine(full, "bin", "controls.ini") : "");
            string bindingsPath = File.Exists(Path.Combine(full, "bindings.ini"))
                ? Path.Combine(full, "bindings.ini")
                : (File.Exists(Path.Combine(full, "bin", "bindings.ini")) ? Path.Combine(full, "bin", "bindings.ini") : "");
            bool hasConfigs = settingsPath.Length > 0 || controlsPath.Length > 0 || bindingsPath.Length > 0;

            List<string> userMods = FindUserModsInFolder(full);

            string detectedGame = "";
            if (!string.IsNullOrEmpty(gamePathHint) && GameSetup.Valid(gamePathHint))
                detectedGame = NormalizeFullPath(gamePathHint);

            bool hasExe = exePath.Length > 0;
            bool hasSaves = saveFiles > 0;
            bool hasBackups = backupZipCount > 0;
            bool hasShaders = shaderFiles > 0 || pipelineFiles > 0 || extraCacheFiles > 0;
            if (!hasExe && !hasSaves && !hasBackups && !hasShaders && !hasConfigs && userMods.Count == 0)
                return null;

            string key = catalogKey(full);
            string[] compatFamilies;
            if (string.Equals(family, "larp", StringComparison.OrdinalIgnoreCase))
                compatFamilies = new string[] { "larp", "vodka" };
            else if (string.Equals(family, "vodka", StringComparison.OrdinalIgnoreCase))
                compatFamilies = new string[] { "vodka", "larp" };
            else
                compatFamilies = new string[] { family };

            string cleanConsole = (consoleHint ?? "").Trim().ToLowerInvariant();
            if (cleanConsole != "series-s" && cleanConsole != "series-x") cleanConsole = "";

            Dictionary<string, object> d = new Dictionary<string, object>();
            d["key"] = key;
            d["originType"] = originType;
            d["originLabel"] = originLabel;
            d["name"] = string.IsNullOrEmpty(suggestedName) ? PrettyTitle(folderName) : suggestedName;
            d["folderName"] = folderName;
            d["sourcePath"] = full;
            d["portFamily"] = family;
            d["cacheCompatibleFamilies"] = compatFamilies;
            d["suggestedTargetId"] = suggestedId;
            d["suggestedTargetName"] = suggestedName;
            d["repoUrl"] = suggestedRepo;
            d["exePath"] = exePath;
            d["exeName"] = exePath.Length > 0 ? Path.GetFileName(exePath) : "";
            d["exeFingerprint"] = ComputeExeFingerprint(exePath);
            d["canImportPort"] = hasExe;
            d["dataPath"] = data79;
            d["consoleTarget"] = cleanConsole;
            d["hasSaves"] = hasSaves;
            d["saveFiles"] = saveFiles;
            d["saveBytes"] = saveBytes;
            d["saveSummary"] = saveSummary;
            d["saveBackupsDir"] = saveBackupsDir;
            d["backupZipCount"] = backupZipCount;
            d["backupZipBytes"] = backupZipBytes;
            d["cachePath"] = cacheRoot;
            d["hasShaders"] = shaderFiles > 0;
            d["shaderFiles"] = shaderFiles;
            d["shaderBytes"] = shaderBytes;
            d["hasPipelines"] = pipelineFiles > 0;
            d["pipelineFiles"] = pipelineFiles;
            d["pipelineBytes"] = pipelineBytes;
            d["hasDstorage"] = dstorageFiles > 0 && dstorageBytes > 1048576;
            d["dstorageFiles"] = dstorageFiles;
            d["dstorageBytes"] = dstorageBytes;
            d["hasImages"] = imageFiles > 0 && imageBytes > 1048576;
            d["imageFiles"] = imageFiles;
            d["imageBytes"] = imageBytes;
            d["extraCacheFiles"] = extraCacheFiles;
            d["extraCacheBytes"] = extraCacheBytes;
            d["hasConfigs"] = hasConfigs;
            d["settingsPath"] = settingsPath;
            d["controlsPath"] = controlsPath;
            d["bindingsPath"] = bindingsPath;
            d["modCount"] = userMods.Count;
            d["gamePath"] = detectedGame;

            int score = 0;
            if (hasSaves) score += 100;
            if (shaderFiles > 0) score += 60;
            if (pipelineFiles > 0) score += 60;
            if (hasBackups) score += 40;
            if (hasExe) score += 20;
            if (userMods.Count > 0) score += 15;
            d["score"] = score;
            return d;
        }

        private static string catalogKey(string path)
        {
            return Regex.Replace(NormalizeFullPath(path), @"[^A-Za-z0-9]", "_").ToLowerInvariant();
        }

        private static string FindSiblingBackupDirForRafa(string folder)
        {
            string parent = Path.GetDirectoryName(folder);
            if (string.IsNullOrEmpty(parent)) return "";
            string b1 = Path.Combine(parent, "Backups de saves");
            if (Directory.Exists(b1)) return b1;
            return "";
        }

        public static Dictionary<string, object> Discover(bool forceRefresh)
        {
            lock (DiscoverLock)
            {
                if (!forceRefresh && _discoverCache != null && (DateTime.UtcNow - _discoverCacheUtc).TotalSeconds < 30)
                {
                    _discoverCache["currentSave"] = Saves.LatestSaveSummary();
                    _discoverCache["gameFolderConfigured"] = !string.IsNullOrEmpty(Builds.GameFolder());
                    return _discoverCache;
                }
            }

            List<Dictionary<string, object>> sources = new List<Dictionary<string, object>>();
            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenCachePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenDataPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> rafaRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string rafaGamePath = "";
            string rafaBackupDir = "";
            List<string> rafaHintPaths = new List<string>();

            // 1. Launcher do Rafa (settings.json + common folders)
            string rafaCfg = Path.Combine(appData, "LauncherDoRafa", "settings.json");
            if (File.Exists(rafaCfg))
            {
                try
                {
                    Dictionary<string, object> cfg = Json.Obj(Json.Parse(File.ReadAllText(rafaCfg, Encoding.UTF8)));
                    rafaGamePath = Json.Str(Json.Opt(cfg, "GamePath"), "");
                    rafaBackupDir = Json.Str(Json.Opt(cfg, "SaveBackupDir"), "");
                    string rafaSaveDir = Json.Str(Json.Opt(cfg, "SaveSourceDir"), "");
                    if (!string.IsNullOrEmpty(rafaSaveDir)) rafaHintPaths.Add(rafaSaveDir);
                    if (!string.IsNullOrEmpty(rafaBackupDir))
                    {
                        string p = Path.GetDirectoryName(NormalizeFullPath(rafaBackupDir));
                        if (!string.IsNullOrEmpty(p)) rafaRoots.Add(p);
                    }
                    foreach (KeyValuePair<string, object> kv in cfg)
                    {
                        if (!kv.Key.StartsWith("Installed", StringComparison.OrdinalIgnoreCase)) continue;
                        Dictionary<string, object> sub = Json.Obj(kv.Value);
                        foreach (KeyValuePair<string, object> iv in sub)
                        {
                            string s = Json.Str(iv.Value, "");
                            if (s.Length > 3 && s.IndexOf(':') == 1 && Directory.Exists(s))
                                rafaHintPaths.Add(s);
                        }
                    }
                }
                catch { }
            }

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string cand = Path.Combine(drive.Name, "Launcher do Rafa");
                if (Directory.Exists(cand)) rafaRoots.Add(NormalizeFullPath(cand));
            }
            string rafaLocal = Path.Combine(localApp, "LauncherDoRafa");
            if (Directory.Exists(rafaLocal)) rafaRoots.Add(NormalizeFullPath(rafaLocal));

            foreach (string rRoot in rafaRoots)
            {
                if (!Directory.Exists(rRoot)) continue;
                string bkpDir = !string.IsNullOrEmpty(rafaBackupDir) && Directory.Exists(rafaBackupDir)
                    ? rafaBackupDir
                    : Path.Combine(rRoot, "Backups de saves");

                try
                {
                    foreach (string sub in Directory.GetDirectories(rRoot))
                    {
                        string leaf = Path.GetFileName(sub);
                        if (string.Equals(leaf, "Backups de saves", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(leaf, "cache", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(leaf, "temp", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string norm = NormalizeFullPath(sub);
                        if (!seenPaths.Add(norm)) continue;
                        Dictionary<string, object> item = InspectDirectoryCandidate(sub, "rafa", "Launcher do Rafa", bkpDir, rafaGamePath);
                        if (item != null)
                        {
                            string cp = Json.Str(Json.Opt(item, "cachePath"), "");
                            if (cp.Length > 0) seenCachePaths.Add(NormalizeFullPath(cp));
                            sources.Add(item);
                        }
                    }
                }
                catch { }

                if (Directory.Exists(bkpDir) && !seenPaths.Contains(NormalizeFullPath(bkpDir)))
                {
                    bool hasRafaCandidate = false;
                    foreach (Dictionary<string, object> s in sources)
                    {
                        if (string.Equals(Json.Str(Json.Opt(s, "saveBackupsDir"), ""), NormalizeFullPath(bkpDir), StringComparison.OrdinalIgnoreCase))
                        {
                            hasRafaCandidate = true;
                            break;
                        }
                    }
                    if (!hasRafaCandidate)
                    {
                        Dictionary<string, object> bItem = InspectDirectoryCandidate(bkpDir, "rafa-backups", "Launcher do Rafa · Backups", bkpDir, rafaGamePath);
                        if (bItem != null)
                        {
                            seenPaths.Add(NormalizeFullPath(bkpDir));
                            sources.Add(bItem);
                        }
                    }
                }
            }

            foreach (string hp in rafaHintPaths)
            {
                string norm = NormalizeFullPath(hp);
                if (norm.Length == 0 || IsInsideSixApples(norm) || !seenPaths.Add(norm)) continue;
                Dictionary<string, object> item = InspectDirectoryCandidate(norm, "rafa", "Launcher do Rafa", rafaBackupDir, rafaGamePath);
                if (item != null) sources.Add(item);
            }

            // 1b. VODKA Launcher (launcher-config.json)
            foreach (Dictionary<string, string> vcfg in FindVodkaLauncherConfigs())
            {
                string srcRoot = "";
                string vExe = vcfg.ContainsKey("larpExe") ? vcfg["larpExe"] : "";
                string vCache = vcfg.ContainsKey("cacheDir") ? vcfg["cacheDir"] : "";
                string vData = vcfg.ContainsKey("dataDir") ? vcfg["dataDir"] : "";
                string vGame = vcfg.ContainsKey("gameDir") ? vcfg["gameDir"] : "";
                string vConsole = vcfg.ContainsKey("console") ? vcfg["console"] : "";

                if (!string.IsNullOrEmpty(vExe) && File.Exists(vExe))
                {
                    string exeDir = Path.GetDirectoryName(vExe);
                    if (!string.IsNullOrEmpty(exeDir))
                    {
                        if (string.Equals(Path.GetFileName(exeDir), "bin", StringComparison.OrdinalIgnoreCase))
                            srcRoot = Path.GetDirectoryName(exeDir) ?? exeDir;
                        else
                            srcRoot = exeDir;
                    }
                }
                if (string.IsNullOrEmpty(srcRoot) && !string.IsNullOrEmpty(vCache) && Directory.Exists(vCache))
                    srcRoot = Path.GetDirectoryName(vCache) ?? vCache;
                if (string.IsNullOrEmpty(srcRoot) && !string.IsNullOrEmpty(vData) && Directory.Exists(vData))
                    srcRoot = Path.GetDirectoryName(vData) ?? vData;

                srcRoot = NormalizeFullPath(srcRoot);
                if (srcRoot.Length == 0 || !Directory.Exists(srcRoot) || IsInsideSixApples(srcRoot) || !seenPaths.Add(srcRoot))
                    continue;

                Dictionary<string, object> item = InspectDirectoryCandidate(
                    srcRoot, "vodka-launcher", "VODKA Launcher", "", vGame, vCache, vData, vConsole);
                if (item != null)
                {
                    string cp = NormalizeFullPath(Json.Str(Json.Opt(item, "cachePath"), ""));
                    string dp = NormalizeFullPath(Json.Str(Json.Opt(item, "dataPath"), ""));
                    if (cp.Length > 0) seenCachePaths.Add(cp);
                    if (dp.Length > 0 && Json.Bool(Json.Opt(item, "hasSaves"), false)) seenDataPaths.Add(dp);
                    sources.Add(item);
                }
            }

            // 2. Shallow scan of common game/port folders on disk (run BEFORE AppData fallback so standalone cards own shared caches/saves)
            List<string> scanRoots = new List<string>();
            if (!string.IsNullOrEmpty(Parent) && Directory.Exists(Parent) && !IsUnsafeScanRoot(Parent)) scanRoots.Add(Parent);
            string curGame = Builds.GameFolder();
            if (!string.IsNullOrEmpty(curGame))
            {
                string gp = Path.GetDirectoryName(NormalizeFullPath(curGame));
                if (!string.IsNullOrEmpty(gp) && Directory.Exists(gp) && !IsUnsafeScanRoot(gp)) scanRoots.Add(gp);
            }
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                foreach (string gSub in new[] { "Games", "Jogos" })
                {
                    string gp = Path.Combine(drive.Name, gSub);
                    if (Directory.Exists(gp)) scanRoots.Add(gp);
                }
            }
            string dlDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(dlDir)) scanRoots.Add(dlDir);
            string deskDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (Directory.Exists(deskDir)) scanRoots.Add(deskDir);

            List<string> candidateDirs = new List<string>();
            HashSet<string> scannedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string sr in scanRoots)
            {
                string normRoot = NormalizeFullPath(sr);
                if (normRoot.Length == 0 || !scannedRoots.Add(normRoot)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(normRoot))
                        candidateDirs.Add(sub);
                }
                catch { }
            }

            string docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docsDir) && Directory.Exists(docsDir))
            {
                Regex docsRx = new Regex(@"gta|vice|vodka|larp|clancy|victory|kelvaroq|port|launcher|game|jogo", RegexOptions.IgnoreCase);
                try
                {
                    foreach (string d1 in Directory.GetDirectories(docsDir))
                    {
                        string n1 = Path.GetFileName(d1);
                        if (!docsRx.IsMatch(n1)) continue;
                        candidateDirs.Add(d1);
                        try
                        {
                            foreach (string d2 in Directory.GetDirectories(d1))
                                candidateDirs.Add(d2);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            foreach (string sub in candidateDirs)
            {
                string norm = NormalizeFullPath(sub);
                if (norm.Length == 0 || IsInsideSixApples(norm) || rafaRoots.Contains(norm) || seenPaths.Contains(norm)) continue;
                if (!string.IsNullOrEmpty(curGame) && string.Equals(norm, NormalizeFullPath(curGame), StringComparison.OrdinalIgnoreCase)) continue;
                string leaf = Path.GetFileName(norm);
                if (leaf.StartsWith(".") || leaf.StartsWith("GTA6.Xbox", StringComparison.OrdinalIgnoreCase)) continue;

                if (!LooksLikePortFolder(norm)) continue;
                seenPaths.Add(norm);
                Dictionary<string, object> item = InspectDirectoryCandidate(norm, "standalone", "Port avulso no PC", "", "");
                if (item != null)
                {
                    string cp = NormalizeFullPath(Json.Str(Json.Opt(item, "cachePath"), ""));
                    string dp = NormalizeFullPath(Json.Str(Json.Opt(item, "dataPath"), ""));
                    if (cp.Length > 0) seenCachePaths.Add(cp);
                    if (dp.Length > 0 && Json.Bool(Json.Opt(item, "hasSaves"), false)) seenDataPaths.Add(dp);
                    sources.Add(item);
                }
            }

            // 3. AppData runner data/cache fallback (only shown if it contributes unique saves or shaders)
            foreach (string dirName in new[] { "larp", "vodka", "clancy", "bogdy", "victory", "Kelvaroq", "whiskey", "minixs", "kovak" })
            {
                string ad = NormalizeFullPath(Path.Combine(localApp, dirName));
                if (!Directory.Exists(ad) || !seenPaths.Add(ad)) continue;
                Dictionary<string, object> item = InspectDirectoryCandidate(ad, "appdata", "AppData", "", "");
                if (item == null) continue;
                bool hasSaves = Json.Bool(Json.Opt(item, "hasSaves"), false);
                bool hasSh = Json.Int(Json.Opt(item, "shaderFiles"), 0) > 0 ||
                             Json.Int(Json.Opt(item, "pipelineFiles"), 0) > 0 ||
                             Json.Bool(Json.Opt(item, "hasDstorage"), false);
                if (!hasSaves && !hasSh) continue;
                string cp = NormalizeFullPath(Json.Str(Json.Opt(item, "cachePath"), ""));
                string dp = NormalizeFullPath(Json.Str(Json.Opt(item, "dataPath"), ""));
                bool cacheDup = cp.Length > 0 && seenCachePaths.Contains(cp);
                bool dataDup = dp.Length > 0 && seenDataPaths.Contains(dp);
                bool hasUniqueSaves = hasSaves && !dataDup;
                if (cacheDup && !hasUniqueSaves) continue;
                if (!hasSh && dataDup) continue;

                item["originLabel"] = (hasSaves && hasSh)
                    ? "Saves e shaders (AppData)"
                    : (hasSaves ? "Saves padrão (AppData)" : "Cache de shaders (AppData)");

                if (cp.Length > 0) seenCachePaths.Add(cp);
                if (dp.Length > 0 && hasSaves) seenDataPaths.Add(dp);
                sources.Add(item);
            }

            sources.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return Json.Int(Json.Opt(b, "score"), 0).CompareTo(Json.Int(Json.Opt(a, "score"), 0));
            });

            List<Dictionary<string, object>> installedSummary = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> b in Builds.Installed())
            {
                string bid = Json.Str(Json.Opt(b, "id"), "");
                if (string.IsNullOrEmpty(bid)) continue;
                string bexe = Json.Str(Json.Opt(b, "exe"), "");
                installedSummary.Add(new Dictionary<string, object>
                {
                    { "id", bid },
                    { "name", Json.Str(Json.Opt(b, "name"), bid) },
                    { "family", IdentifyPortFamily(bid, bexe) },
                    { "exeExists", Json.Bool(Json.Opt(b, "exeExists"), false) },
                    { "exeFingerprint", ComputeExeFingerprint(bexe) }
                });
            }

            long freeBytes = 0;
            try
            {
                string rootDrive = Path.GetPathRoot(Path.GetFullPath(Paths.Builds));
                if (!string.IsNullOrEmpty(rootDrive))
                    freeBytes = new DriveInfo(rootDrive).AvailableFreeSpace;
            }
            catch { }

            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = true;
            result["sources"] = sources;
            result["installedBuilds"] = installedSummary;
            result["currentSave"] = Saves.LatestSaveSummary();
            result["gameFolderConfigured"] = !string.IsNullOrEmpty(Builds.GameFolder());
            result["freeDiskBytes"] = freeBytes;

            lock (DiscoverLock)
            {
                _discoverCache = result;
                _discoverCacheUtc = DateTime.UtcNow;
            }
            return result;
        }

        public static Dictionary<string, object> BrowseFolder()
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

                    using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                    {
                        fbd.Description = "Selecione a pasta do Launcher do Rafa ou do port (ex.: VODKA, Clancy, Victory)";
                        fbd.ShowNewFolderButton = false;
                        if (fbd.ShowDialog(owner) == DialogResult.OK)
                            picked = fbd.SelectedPath ?? "";
                    }
                }
                catch (Exception ex) { failure = ex; }
                finally { if (owner != null) { try { owner.Close(); owner.Dispose(); } catch { } } }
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

        public static Dictionary<string, object> InspectFolder(string folderPath)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            string full = NormalizeFullPath(folderPath);
            if (full.Length == 0 || !Directory.Exists(full))
            {
                res["error"] = "Pasta não encontrada.";
                return res;
            }
            if (IsInsideSixApples(full))
            {
                res["error"] = "Esta pasta já pertence ao Six Apples Launcher.";
                return res;
            }

            List<Dictionary<string, object>> found = new List<Dictionary<string, object>>();
            if (string.Equals(Path.GetFileName(full), "pipelines", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), "cache", StringComparison.OrdinalIgnoreCase))
                full = Path.GetDirectoryName(full);
            bool looksLikeRafaRoot = File.Exists(Path.Combine(full, "LauncherDoRafa.exe")) ||
                                     Directory.Exists(Path.Combine(full, "Backups de saves"));

            if (looksLikeRafaRoot)
            {
                string bkpDir = Path.Combine(full, "Backups de saves");
                foreach (string sub in Directory.GetDirectories(full))
                {
                    string leaf = Path.GetFileName(sub);
                    if (string.Equals(leaf, "Backups de saves", StringComparison.OrdinalIgnoreCase)) continue;
                    Dictionary<string, object> item = InspectDirectoryCandidate(sub, "rafa", "Launcher do Rafa", bkpDir, "");
                    if (item != null) found.Add(item);
                }
                if (found.Count == 0 && Directory.Exists(bkpDir))
                {
                    Dictionary<string, object> bItem = InspectDirectoryCandidate(bkpDir, "rafa-backups", "Launcher do Rafa · Backups", bkpDir, "");
                    if (bItem != null) found.Add(bItem);
                }
            }

            if (found.Count == 0)
            {
                Dictionary<string, object> single = InspectDirectoryCandidate(full, "manual", "Pasta selecionada", FindSiblingBackupDirForRafa(full), "");
                if (single != null) found.Add(single);
            }

            if (found.Count == 0)
            {
                res["error"] = "Nenhum save, shader compilado, backup ou executável de port encontrado nessa pasta.";
                return res;
            }

            res["ok"] = true;
            res["sources"] = found;
            return res;
        }

        public static Dictionary<string, object> GetMigrationStatus(string taskId)
        {
            if (string.IsNullOrEmpty(taskId))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Tarefa inválida." } };

            lock (TasksLock)
            {
                MigrationTaskState st;
                if (!Tasks.TryGetValue(taskId, out st))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "Tarefa não encontrada." } };

                return new Dictionary<string, object>
                {
                    { "ok", st.Phase != "error" },
                    { "taskId", st.TaskId },
                    { "phase", st.Phase },
                    { "percent", Math.Round(st.Percent, 1) },
                    { "filesDone", st.FilesDone },
                    { "filesTotal", st.FilesTotal },
                    { "filesSkipped", st.FilesSkipped },
                    { "bytesDone", st.BytesDone },
                    { "bytesTotal", st.BytesTotal },
                    { "currentItem", st.CurrentItem },
                    { "message", st.Message },
                    { "error", st.Error },
                    { "backupPath", st.BackupPath },
                    { "targetBuildId", st.TargetBuildId },
                    { "summary", st.SummaryLines.ToArray() }
                };
            }
        }

        public static Dictionary<string, object> CancelMigration(string taskId)
        {
            lock (TasksLock)
            {
                MigrationTaskState st;
                if (Tasks.TryGetValue(taskId ?? "", out st))
                {
                    st.CancelRequested = true;
                    return new Dictionary<string, object> { { "ok", true } };
                }
            }
            return new Dictionary<string, object> { { "ok", false }, { "error", "Tarefa não encontrada." } };
        }

        public static Dictionary<string, object> StartMigration(Dictionary<string, object> body)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;

            try { Builds.RequireGameClosed(); }
            catch (IOException ex) { res["error"] = ex.Message; return res; }

            string sourcePath = NormalizeFullPath(Json.Str(Json.Opt(body, "sourcePath"), ""));
            if (sourcePath.Length == 0 || !Directory.Exists(sourcePath))
            {
                res["error"] = "Pasta de origem não encontrada.";
                return res;
            }
            if (IsInsideSixApples(sourcePath))
            {
                res["error"] = "Não é possível migrar de dentro da própria pasta do Six Apples.";
                return res;
            }

            string cacheHint = NormalizeFullPath(Json.Str(Json.Opt(body, "cachePath"), ""));
            string dataHint = NormalizeFullPath(Json.Str(Json.Opt(body, "dataPath"), ""));
            string consoleHint = Json.Str(Json.Opt(body, "consoleTarget"), "").Trim().ToLowerInvariant();
            if (IsInsideSixApples(cacheHint)) cacheHint = "";
            if (IsInsideSixApples(dataHint)) dataHint = "";
            if (consoleHint != "series-s" && consoleHint != "series-x") consoleHint = "";

            Dictionary<string, object> cand = InspectDirectoryCandidate(
                sourcePath,
                "selected",
                "Origem selecionada",
                Json.Str(Json.Opt(body, "saveBackupsDir"), FindSiblingBackupDirForRafa(sourcePath)),
                Json.Str(Json.Opt(body, "gamePath"), ""),
                cacheHint,
                dataHint,
                consoleHint);
            if (cand == null)
            {
                res["error"] = "Nenhum dado migrável encontrado nessa pasta.";
                return res;
            }
            if (consoleHint.Length == 0)
                consoleHint = Json.Str(Json.Opt(cand, "consoleTarget"), "");

            bool doSaves = Json.Bool(Json.Opt(body, "migrateSaves"), false);
            bool doBackups = Json.Bool(Json.Opt(body, "migrateSaveBackups"), true);
            bool doPort = Json.Bool(Json.Opt(body, "migratePortBinaries"), false);
            bool doShaders = Json.Bool(Json.Opt(body, "migrateShaders"), true);
            bool doPipelines = Json.Bool(Json.Opt(body, "migratePipelines"), true);
            bool doDstorage = Json.Bool(Json.Opt(body, "migrateDstorage"), false);
            bool doImages = Json.Bool(Json.Opt(body, "migrateImages"), false);
            bool doConfigs = Json.Bool(Json.Opt(body, "migrateConfigs"), true);
            bool doMods = Json.Bool(Json.Opt(body, "migrateMods"), false);
            bool doGame = Json.Bool(Json.Opt(body, "migrateGamePath"), true);

            string reqTarget = Json.Str(Json.Opt(body, "targetBuildId"), "");
            string suggestedId = Json.Str(Json.Opt(cand, "suggestedTargetId"), "migrated-port");
            string suggestedName = Json.Str(Json.Opt(cand, "suggestedTargetName"), "Port migrado");
            string exePath = Json.Str(Json.Opt(cand, "exePath"), "");
            string family = Json.Str(Json.Opt(cand, "portFamily"), "other");
            string repoUrl = Json.Str(Json.Opt(cand, "repoUrl"), "");

            if (doPort && exePath.Length == 0) doPort = false;

            string effectiveTarget = (string.IsNullOrEmpty(reqTarget) || reqTarget == "__import__") ? suggestedId : reqTarget;
            if (string.IsNullOrWhiteSpace(effectiveTarget) || effectiveTarget.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                effectiveTarget != effectiveTarget.TrimEnd('.', ' '))
            {
                res["error"] = "Destino de migração inválido.";
                return res;
            }
            if (doPort && reqTarget == "__import__")
            {
                string existingBuildDir = Workspace.BuildFolder(effectiveTarget);
                string existingExe = Directory.Exists(existingBuildDir) ? Optimizer.FindExecutableInDirectory(existingBuildDir) : "";
                if (!string.IsNullOrEmpty(existingExe) &&
                    !string.Equals(Path.GetFileName(existingExe), Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase))
                {
                    effectiveTarget = effectiveTarget + "-migrado";
                }
            }

            // Free disk space check
            long estBytes = 0;
            if (doSaves) estBytes += Json.Int(Json.Opt(cand, "saveBytes"), 0);
            if (doBackups) estBytes += Json.Int(Json.Opt(cand, "backupZipBytes"), 0);
            if (doShaders) estBytes += Convert.ToInt64(Json.Opt(cand, "shaderBytes") ?? 0L);
            if (doPipelines) estBytes += Convert.ToInt64(Json.Opt(cand, "pipelineBytes") ?? 0L);
            if (doDstorage) estBytes += Convert.ToInt64(Json.Opt(cand, "dstorageBytes") ?? 0L);
            if (doImages) estBytes += Convert.ToInt64(Json.Opt(cand, "imageBytes") ?? 0L);
            if ((doShaders || doPipelines || doImages) && string.Equals(Path.GetFileName(Json.Str(Json.Opt(cand, "cachePath"), "")), "cache", StringComparison.OrdinalIgnoreCase)) estBytes += Convert.ToInt64(Json.Opt(cand, "extraCacheBytes") ?? 0L);
            try
            {
                string rootDrive = Path.GetPathRoot(Path.GetFullPath(Paths.Builds));
                long avail = new DriveInfo(rootDrive).AvailableFreeSpace;
                if (avail > 0 && estBytes + (512L * 1024L * 1024L) > avail)
                {
                    res["error"] = "Espaço em disco insuficiente no drive de destino (necessário ~" +
                                   Fmt.Bytes(estBytes + (512L * 1024L * 1024L)) + ", disponível " + Fmt.Bytes(avail) + ").";
                    return res;
                }
            }
            catch { }

            string taskId = Guid.NewGuid().ToString("N").Substring(0, 12);
            MigrationTaskState state = new MigrationTaskState();
            state.TaskId = taskId;
            state.Phase = "backup";
            state.Percent = 3;
            state.TargetBuildId = effectiveTarget;
            state.Message = "Preparando migração segura (somente cópia)…";

            lock (TasksLock)
            {
                Tasks[taskId] = state;
                TaskOrder.Add(taskId);
                while (TaskOrder.Count > 20)
                {
                    string old = TaskOrder[0];
                    TaskOrder.RemoveAt(0);
                    Tasks.Remove(old);
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    lock (Updates.FilesLock)
                    {
                        if (Builds.GamePid != 0 || LiveSync.AnyRunnerProcessOpen())
                            throw new IOException("Feche o jogo antes de migrar.");
                        string selectedCache = Json.Str(Json.Opt(cand, "cachePath"), "");
                        if (doPipelines && cacheHint.Length > 0 &&
                            (!string.Equals(cacheHint, selectedCache, StringComparison.OrdinalIgnoreCase) ||
                             !Directory.Exists(Path.Combine(selectedCache, "pipelines"))))
                            throw new IOException("Origem de pipelines alterada. Selecione novamente.");
                        string selectedData = Json.Str(Json.Opt(cand, "dataPath"), "");
                        if (doSaves && (!Directory.Exists(selectedData) || (dataHint.Length > 0 &&
                            !string.Equals(dataHint, selectedData, StringComparison.OrdinalIgnoreCase))))
                            throw new IOException("Origem de saves alterada. Selecione novamente.");
                        // 1. Pre-migration ZIP backup of any existing Six Apples saves
                        if (doSaves)
                        {
                            SetTaskState(state, "backup", 5, "Criando backup automático dos saves atuais…", "");
                            string bkp = Saves.CreateSafetyBackup("antes-da-migracao");
                            if (!string.IsNullOrEmpty(bkp))
                            {
                                state.BackupPath = bkp;
                                AddSummary(state, "Backup automático criado antes da migração: " + Path.GetFileName(bkp));
                            }
                        }

                        if (state.CancelRequested) { FinishCanceled(state); return; }

                        // 2. Game path reference
                        string gamePath = Json.Str(Json.Opt(cand, "gamePath"), "");
                        if (doGame && !string.IsNullOrEmpty(gamePath) && GameSetup.Valid(gamePath) && string.IsNullOrEmpty(Builds.GameFolder()))
                        {
                            SetTaskState(state, "game", 10, "Registrando pasta do GTA VI…", gamePath);
                            GameSetup.Handle("save", gamePath);
                            AddSummary(state, "Pasta do GTA VI configurada automaticamente: " + gamePath);
                        }

                        // 3. Saves + storage + Save backups
                        string dataPath = Json.Str(Json.Opt(cand, "dataPath"), "");
                        if (doSaves && !string.IsNullOrEmpty(dataPath) && Directory.Exists(dataPath))
                        {
                            SetTaskState(state, "saves", 16, "Copiando saves e dados persistentes…", dataPath);
                            int copiedSaves = CopySavesAuthoritative(dataPath, effectiveTarget);
                            if (copiedSaves > 0)
                                AddSummary(state, copiedSaves + " arquivo(s) de save/perfil copiados para o cofre unificado");
                        }

                    }
                    string backupsDir = Json.Str(Json.Opt(cand, "saveBackupsDir"), "");
                    if (doBackups && !string.IsNullOrEmpty(backupsDir) && Directory.Exists(backupsDir))
                    {
                        int copiedZips = 0;
                        string dstBackups = Paths.Ensure(Workspace.SavesBackups);
                        foreach (string zip in Directory.GetFiles(backupsDir, "*.zip", SearchOption.TopDirectoryOnly))
                        {
                            if (state.CancelRequested) { FinishCanceled(state); return; }
                            string dstZip = Path.Combine(dstBackups, "migrado-" + Path.GetFileName(zip));
                            if (!File.Exists(dstZip))
                            {
                                File.Copy(zip, dstZip, false);
                                copiedZips++;
                            }
                        }
                        if (copiedZips > 0)
                            AddSummary(state, copiedZips + " backup(s) ZIP trazidos para Backups de saves");
                    }

                    if (state.CancelRequested) { FinishCanceled(state); return; }

                    // 4. Import port binaries if requested
                    string targetBuildDir = Workspace.BuildFolder(effectiveTarget);
                    if (doPort && !string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    {
                        SetTaskState(state, "port", 26, "Importando executável e runtime do port…", Path.GetFileName(exePath));
                        Paths.Ensure(targetBuildDir);
                        int portFiles = CopyPortRuntime(sourcePath, exePath, targetBuildDir, state);
                        if (state.CancelRequested) { FinishCanceled(state); return; }

                        string exeRel = exePath.StartsWith(sourcePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                            ? exePath.Substring(sourcePath.Length + 1)
                            : Path.GetFileName(exePath);
                        string targetExe = Directory.Exists(Path.Combine(sourcePath, "bin"))
                            ? Path.Combine(targetBuildDir, exeRel)
                            : Path.Combine(targetBuildDir, "bin", Path.GetFileName(exePath));
                        if (!File.Exists(targetExe)) targetExe = Optimizer.FindExecutableInDirectory(targetBuildDir);

                        Dictionary<string, object> buildMeta = new Dictionary<string, object>();
                        buildMeta["id"] = effectiveTarget;
                        buildMeta["name"] = suggestedName;
                        buildMeta["exe"] = targetExe;
                        buildMeta["root"] = targetBuildDir;
                        if (!string.IsNullOrEmpty(repoUrl)) buildMeta["repoUrl"] = repoUrl;
                        buildMeta["origin"] = "Migrado (" + sourcePath + ")";
                        buildMeta["migratedFrom"] = sourcePath;
                        buildMeta["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                        File.WriteAllText(Workspace.BuildManifest(effectiveTarget), Json.Serialize(buildMeta), new UTF8Encoding(false));
                        AddSummary(state, "Port '" + suggestedName + "' importado para Six Apples (" + portFiles + " arquivo(s))");
                    }

                    if (state.CancelRequested) { FinishCanceled(state); return; }

                    // 5. Shaders, Pipelines, DirectStorage, Images & Extra Cache (Parallel copy)
                    string cacheSrc = Json.Str(Json.Opt(cand, "cachePath"), "");
                    if (!string.IsNullOrEmpty(cacheSrc) && Directory.Exists(cacheSrc))
                    {
                        if (!Directory.Exists(targetBuildDir) && (doPort || !string.IsNullOrEmpty(effectiveTarget)))
                            Paths.Ensure(targetBuildDir);
                    }
                    if (!string.IsNullOrEmpty(cacheSrc) && Directory.Exists(cacheSrc) && Directory.Exists(targetBuildDir))
                    {
                        List<string> subDirs = new List<string>();
                        if (doShaders) subDirs.Add("shaders");
                        if (doPipelines) subDirs.Add("pipelines");
                        if (doDstorage) subDirs.Add("dstorage");
                        if (doImages) subDirs.Add("images");

                        List<CopyPair> queue = new List<CopyPair>();
                        List<string> queueCats = new List<string>();
                        string cacheDst = Paths.Ensure(Path.Combine(targetBuildDir, "cache"));
                        long totalBytes = 0;

                        foreach (string sub in subDirs)
                        {
                            string sDir = Path.Combine(cacheSrc, sub);
                            if (!Directory.Exists(sDir)) continue;
                            string dDir = Path.Combine(cacheDst, sub);
                            foreach (string f in Directory.GetFiles(sDir, "*", SearchOption.AllDirectories))
                            {
                                string leaf = Path.GetFileName(f);
                                if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                                    leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                try
                                {
                                    FileInfo fi = new FileInfo(f);
                                    string rel = f.Substring(sDir.Length).TrimStart('\\', '/');
                                    queue.Add(new CopyPair { Src = f, Dst = Path.Combine(dDir, rel), Size = fi.Length, SrcTimeUtc = fi.LastWriteTimeUtc });
                                    queueCats.Add(sub);
                                    totalBytes += fi.Length;
                                }
                                catch { }
                            }
                        }

                        if ((doShaders || doPipelines || doImages) && string.Equals(Path.GetFileName(cacheSrc), "cache", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                foreach (string f in Directory.GetFiles(cacheSrc, "*", SearchOption.TopDirectoryOnly))
                                {
                                    string leaf = Path.GetFileName(f);
                                    if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                                        continue;
                                    try
                                    {
                                        FileInfo fi = new FileInfo(f);
                                        queue.Add(new CopyPair { Src = f, Dst = Path.Combine(cacheDst, leaf), Size = fi.Length, SrcTimeUtc = fi.LastWriteTimeUtc });
                                        queueCats.Add("extra");
                                        totalBytes += fi.Length;
                                    }
                                    catch { }
                                }
                                foreach (string extraSub in Directory.GetDirectories(cacheSrc))
                                {
                                    string subName = Path.GetFileName(extraSub);
                                    string lowSub = subName.ToLowerInvariant();
                                    if (lowSub == "data" || lowSub == "saves" || lowSub == "storage" || lowSub == "shaders" || lowSub == "pipelines" || lowSub == "dstorage" || lowSub == "images")
                                        continue;
                                    string dExtra = Path.Combine(cacheDst, subName);
                                    foreach (string f in Directory.GetFiles(extraSub, "*", SearchOption.AllDirectories))
                                    {
                                        string leaf = Path.GetFileName(f);
                                        if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
                                            leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                                            continue;
                                        try
                                        {
                                            FileInfo fi = new FileInfo(f);
                                            string rel = f.Substring(extraSub.Length).TrimStart('\\', '/');
                                            queue.Add(new CopyPair { Src = f, Dst = Path.Combine(dExtra, rel), Size = fi.Length, SrcTimeUtc = fi.LastWriteTimeUtc });
                                            queueCats.Add("extra");
                                            totalBytes += fi.Length;
                                        }
                                        catch { }
                                    }
                                }
                            }
                            catch { }
                        }

                        if (queue.Count > 0)
                        {
                            lock (TasksLock)
                            {
                                state.Phase = "cache";
                                state.Percent = 36;
                                state.FilesDone = 0;
                                state.FilesSkipped = 0;
                                state.FilesTotal = queue.Count;
                                state.BytesDone = 0;
                                state.BytesTotal = totalBytes;
                                state.Message = "Copiando shaders, imagens e pipelines compilados…";
                            }

                            HashSet<string> createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            object dirGate = new object();
                            int doneCount = 0;
                            int skipCount = 0;
                            int failCount = 0;
                            int copiedSh = 0, copiedPi = 0, copiedIm = 0, copiedDs = 0, copiedEx = 0;
                            long doneBytes = 0;

                            Parallel.For(0, queue.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(int idx, ParallelLoopState loopState)
                            {
                                if (state.CancelRequested) { loopState.Stop(); return; }
                                CopyPair item = queue[idx];
                                string cat = queueCats[idx];
                                string parentDir = Path.GetDirectoryName(item.Dst);
                                lock (dirGate)
                                {
                                    if (!string.IsNullOrEmpty(parentDir) && createdDirs.Add(parentDir))
                                        Directory.CreateDirectory(parentDir);
                                }

                                bool skippedFile = false;
                                bool copyOk = true;
                                if (File.Exists(item.Dst))
                                {
                                    try
                                    {
                                        FileInfo existing = new FileInfo(item.Dst);
                                        if (existing.Length == item.Size && existing.LastWriteTimeUtc >= item.SrcTimeUtc)
                                            skippedFile = true;
                                    }
                                    catch { }
                                }
                                if (!skippedFile)
                                {
                                    try
                                    {
                                        if (File.Exists(item.Dst))
                                        {
                                            FileAttributes attrs = File.GetAttributes(item.Dst);
                                            if ((attrs & FileAttributes.ReadOnly) != 0)
                                                File.SetAttributes(item.Dst, attrs & ~FileAttributes.ReadOnly);
                                        }
                                        File.Copy(item.Src, item.Dst, true);
                                    }
                                    catch (Exception ex1)
                                    {
                                        try
                                        {
                                            CopyFileSafeRead(item.Src, item.Dst);
                                        }
                                        catch (Exception ex2)
                                        {
                                            copyOk = false;
                                            Interlocked.Increment(ref failCount);
                                            Log.Write("migration.cache", item.Src + " -> " + item.Dst + ": " + ex1.Message + " / " + ex2.Message);
                                        }
                                    }
                                    if (copyOk)
                                    {
                                        if (cat == "shaders") Interlocked.Increment(ref copiedSh);
                                        else if (cat == "pipelines") Interlocked.Increment(ref copiedPi);
                                        else if (cat == "images") Interlocked.Increment(ref copiedIm);
                                        else if (cat == "dstorage") Interlocked.Increment(ref copiedDs);
                                        else Interlocked.Increment(ref copiedEx);
                                    }
                                }
                                else
                                {
                                    Interlocked.Increment(ref skipCount);
                                }

                                int curDone = Interlocked.Increment(ref doneCount);
                                long curBytes = Interlocked.Add(ref doneBytes, item.Size);
                                if (curDone % 50 == 0 || curDone == queue.Count)
                                {
                                    double ratio = totalBytes > 0 ? (double)curBytes / totalBytes : (double)curDone / queue.Count;
                                    lock (TasksLock)
                                    {
                                        state.FilesDone = curDone;
                                        state.FilesSkipped = skipCount;
                                        state.BytesDone = curBytes;
                                        state.Percent = 36.0 + ratio * 52.0;
                                        state.CurrentItem = Path.GetFileName(item.Src);
                                    }
                                }
                            });

                            if (state.CancelRequested) { FinishCanceled(state); return; }
                            List<string> catParts = new List<string>();
                            if (copiedSh > 0) catParts.Add(copiedSh + " shader(s)");
                            if (copiedPi > 0) catParts.Add(copiedPi + " pipeline(s)");
                            if (copiedIm > 0) catParts.Add(copiedIm + " imagem(ns)");
                            if (copiedDs > 0) catParts.Add(copiedDs + " dstorage");
                            if (copiedEx > 0) catParts.Add(copiedEx + " extra(s)");
                            string detail = catParts.Count > 0 ? (" [" + string.Join(", ", catParts.ToArray()) + "]") : "";
                            if (failCount > 0) throw new IOException("Cache incompleto. Falhas de cópia: " + failCount);
                            AddSummary(state, "Cache migrado para " + cacheDst + ": " + doneCount + " arquivo(s) (" + Fmt.Bytes(totalBytes) + ")" + detail);
                        }
                    }

                    // 6. Configs (settings.ini / controls.ini / bindings.ini / consoleTarget)
                    if (doConfigs && Directory.Exists(targetBuildDir))
                    {
                        SetTaskState(state, "configs", 90, "Copiando configurações gráficas e controles…", "");
                        int cfgCount = 0;
                        string srcSet = Json.Str(Json.Opt(cand, "settingsPath"), "");
                        if (!string.IsNullOrEmpty(srcSet) && File.Exists(srcSet))
                        {
                            string dst79 = Paths.Ensure(Path.Combine(targetBuildDir, "data", "7952987A"));
                            string dstSet = Path.Combine(dst79, "settings.ini");
                            if (File.Exists(dstSet))
                            {
                                try { File.Copy(dstSet, dstSet + ".pre-migration.bak", true); } catch { }
                            }
                            File.Copy(srcSet, dstSet, true);
                            cfgCount++;
                        }
                        foreach (string key in new[] { "controlsPath", "bindingsPath" })
                        {
                            string srcIni = Json.Str(Json.Opt(cand, key), "");
                            if (!string.IsNullOrEmpty(srcIni) && File.Exists(srcIni))
                            {
                                File.Copy(srcIni, Path.Combine(targetBuildDir, Path.GetFileName(srcIni)), true);
                                cfgCount++;
                            }
                        }
                        if (!string.IsNullOrEmpty(effectiveTarget) && (consoleHint == "series-s" || consoleHint == "series-x"))
                        {
                            Config.Set("graphics.consoleTarget." + effectiveTarget, consoleHint);
                            AddSummary(state, "Modo de console preservado para " + effectiveTarget + ": " + (consoleHint == "series-s" ? "Xbox Series S" : "Xbox Series X"));
                        }
                        if (cfgCount > 0) AddSummary(state, cfgCount + " arquivo(s) de configuração copiado(s)");
                    }

                    // 7. User Mods
                    if (doMods)
                    {
                        SetTaskState(state, "mods", 93, "Importando mods pessoais do port…", "");
                        List<string> mods = FindUserModsInFolder(sourcePath);
                        if (mods.Count > 0)
                        {
                            string modSlug = "migrado-" + Catalog.Slug(suggestedName);
                            string modDir = Path.Combine(Workspace.ModsLocal, modSlug);
                            string payloadDir = Paths.Ensure(Path.Combine(modDir, "payload"));
                            foreach (string mf in mods)
                            {
                                File.Copy(mf, Path.Combine(payloadDir, Path.GetFileName(mf)), true);
                            }
                            Dictionary<string, object> mManifest = new Dictionary<string, object>();
                            mManifest["name"] = "Mods migrados (" + suggestedName + ")";
                            mManifest["description"] = "Mods importados com segurança de " + sourcePath;
                            mManifest["source"] = "Migração Segura";
                            mManifest["origin"] = "local";
                            mManifest["category"] = "local";
                            mManifest["installedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                            File.WriteAllText(Path.Combine(modDir, "mod.json"), Json.Serialize(mManifest), new UTF8Encoding(false));
                            AddSummary(state, mods.Count + " mod(s) importado(s) para Meus Mods");
                        }
                    }

                    // 8. Reconcile & LiveSync
                    SetTaskState(state, "sync", 97, "Sincronizando tudo com o Six Apples Live Sync…", "");
                    if (doSaves)
                    {
                        LiveSync.Reconcile("migration");
                        try
                        {
                            Dictionary<string, object> topSave = Saves.LatestSaveSummary();
                            if (Json.Bool(Json.Opt(topSave, "hasSave"), false))
                            {
                                string mName = Json.Str(Json.Opt(topSave, "mission"), "");
                                int mPct = Json.Int(Json.Opt(topSave, "percent"), -1);
                                if (mName.Length > 0)
                                    AddSummary(state, "Save ativo pronto para carregar: " + mName + (mPct >= 0 ? (" (" + mPct + "%)") : ""));
                            }
                        }
                        catch { }
                    }
                    if (doPort) LiveSync.ProvisionBuild(effectiveTarget, "migration");
                    if (doMods) LiveSync.SyncModsToAllBuilds("migration");

                    try
                    {
                        string auditPath = Path.Combine(Paths.Ensure(Workspace.MigrationsRoot),
                            "migration-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
                        File.WriteAllText(auditPath, Json.Serialize(new Dictionary<string, object>
                        {
                            { "at", DateTime.Now.ToString("o", CultureInfo.InvariantCulture) },
                            { "source", sourcePath },
                            { "targetBuildId", effectiveTarget },
                            { "backupPath", state.BackupPath },
                            { "summary", state.SummaryLines.ToArray() }
                        }), new UTF8Encoding(false));
                    }
                    catch { }

                    AddSummary(state, "Seus arquivos originais continuam intactos em: " + sourcePath);
                    lock (TasksLock)
                    {
                        state.Phase = "done";
                        state.Percent = 100;
                        state.Message = "Migração segura concluída com sucesso!";
                        state.CurrentItem = "";
                    }
                    lock (DiscoverLock) { _discoverCache = null; }
                    LiveSync.Bump("migration", "Migração segura concluída (" + suggestedName + ")");
                }
                catch (Exception ex)
                {
                    lock (TasksLock)
                    {
                        state.Phase = "error";
                        state.Error = ex.Message;
                        state.Message = "Erro durante a migração: " + ex.Message;
                    }
                    Log.Write("migration.safe", sourcePath + " -> " + ex.ToString());
                }
            });

            res["ok"] = true;
            res["taskId"] = taskId;
            res["targetBuildId"] = effectiveTarget;
            return res;
        }

        private static void SetTaskState(MigrationTaskState st, string phase, double pct, string msg, string cur)
        {
            lock (TasksLock)
            {
                st.Phase = phase;
                st.Percent = pct;
                st.Message = msg;
                st.CurrentItem = cur ?? "";
            }
        }

        private static void AddSummary(MigrationTaskState st, string line)
        {
            lock (TasksLock) { st.SummaryLines.Add(line); }
        }

        private static void FinishCanceled(MigrationTaskState st)
        {
            lock (TasksLock)
            {
                st.Phase = "canceled";
                st.Message = "Migração cancelada pelo usuário. Seus arquivos originais não foram alterados.";
            }
        }

        private static int CopySavesAuthoritative(string srcDataRoot, string targetBuildId)
        {
            int count = 0;
            string vault = Saves.SharedVaultRoot;
            string targetPort79 = !string.IsNullOrEmpty(targetBuildId) && Directory.Exists(Workspace.BuildFolder(targetBuildId))
                ? Paths.Ensure(Path.Combine(Workspace.BuildFolder(targetBuildId), "data", "7952987A"))
                : "";
            string activeTitleFolder = LiveSync.DetectActiveTitleFolder();

            string srcSavesDir = "";
            string subSaves = Path.Combine(srcDataRoot, "saves");
            if (Directory.Exists(subSaves) && Directory.GetFiles(subSaves, "*", SearchOption.AllDirectories).Length > 0)
                srcSavesDir = subSaves;
            else if (HasDirectSaveFiles(srcDataRoot))
                srcSavesDir = srcDataRoot;

            List<string> rootsToPush = new List<string> { vault };
            if (targetPort79.Length > 0 && !rootsToPush.Contains(targetPort79)) rootsToPush.Add(targetPort79);
            foreach (Dictionary<string, object> b in Builds.Installed())
            {
                string bid = Json.Str(Json.Opt(b, "id"), "");
                if (string.IsNullOrEmpty(bid)) continue;
                string bd = Workspace.BuildFolder(bid);
                if (Directory.Exists(bd))
                {
                    string d79 = Paths.Ensure(Path.Combine(bd, "data", "7952987A"));
                    if (!rootsToPush.Contains(d79)) rootsToPush.Add(d79);
                    if (!string.IsNullOrEmpty(activeTitleFolder) && activeTitleFolder != "7952987A")
                    {
                        string dAlt = Paths.Ensure(Path.Combine(bd, "data", activeTitleFolder));
                        if (!rootsToPush.Contains(dAlt)) rootsToPush.Add(dAlt);
                    }
                }
            }

            if (srcSavesDir.Length > 0)
            {
                List<string> srcFiles = new List<string>();
                foreach (string f in Directory.GetFiles(srcSavesDir, "*", SearchOption.AllDirectories))
                {
                    string leaf = Path.GetFileName(f);
                    if (leaf.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || leaf.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        continue;
                    srcFiles.Add(f);
                }

                if (srcFiles.Count > 0)
                {
                    if (!Directory.GetDirectories(srcSavesDir, "SARC*", SearchOption.AllDirectories)
                        .Any(slot => Directory.GetFiles(slot, "0", SearchOption.AllDirectories).Any(f => new FileInfo(f).Length > 0 && File.Exists(Path.Combine(Path.GetDirectoryName(f), "manifest")))))
                        throw new IOException("Nenhum slot SARC com progresso encontrado. Selecione a pasta saves completa.");

                    string batch = Paths.Ensure(Path.Combine(Workspace.SavesBackups, "mig-" + Guid.NewGuid().ToString("N").Substring(0, 12)));
                    var swaps = new List<string[]>();
                    foreach (string root in rootsToPush.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        string live = Path.Combine(root, "saves");
                        string stage = Paths.Ensure(Path.Combine(batch, swaps.Count + "-new"));
                        string previous = Path.Combine(batch, swaps.Count + "-old");
                        swaps.Add(new[] { live, stage, previous });
                        File.WriteAllText(previous + ".txt", live);
                        foreach (string file in srcFiles)
                        {
                            string relative = file.Substring(srcSavesDir.Length).TrimStart(Path.DirectorySeparatorChar);
                            string dest = Path.Combine(stage, relative);
                            if (Path.Combine(live, relative).Length >= 260)
                                throw new PathTooLongException("Caminho de save muito longo.");
                            Paths.Ensure(Path.GetDirectoryName(dest));
                            using (var input = File.OpenRead(file))
                            using (var output = File.Open(dest, FileMode.CreateNew, FileAccess.Write))
                            {
                                input.CopyTo(output);
                                output.Flush(true);
                                if (output.Length != input.Length) throw new IOException("Cópia incompleta.");
                            }
                        }
                        if (Directory.Exists(live) && Directory.GetDirectories(srcSavesDir, "SettingsProfileSettings*", SearchOption.AllDirectories).Length == 0)
                        {
                            foreach (string profile in Directory.GetDirectories(live, "SettingsProfileSettings*", SearchOption.AllDirectories))
                            foreach (string file in Directory.GetFiles(profile, "*", SearchOption.AllDirectories))
                            {
                                string dest = Path.Combine(stage, file.Substring(live.Length + 1));
                                Paths.Ensure(Path.GetDirectoryName(dest));
                                File.Copy(file, dest);
                            }
                        }
                        Saves.EnsureConnectedStorageBlobs(stage);
                    }
                    string storage = Path.Combine(srcDataRoot, "storage");
                    if (Directory.Exists(storage))
                    {
                        foreach (string root in new[] { vault, targetPort79 }.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            if (string.IsNullOrEmpty(root)) continue;
                            string live = Path.Combine(root, "storage");
                            string stage = Paths.Ensure(Path.Combine(batch, swaps.Count + "-new"));
                            string previous = Path.Combine(batch, swaps.Count + "-old");
                            swaps.Add(new[] { live, stage, previous });
                            File.WriteAllText(previous + ".txt", live);
                            foreach (string tree in new[] { live, storage })
                            {
                                if (!Directory.Exists(tree)) continue;
                                foreach (string file in Directory.GetFiles(tree, "*", SearchOption.AllDirectories))
                                {
                                    if (tree == storage && (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                                        file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))) continue;
                                    string dest = Path.Combine(stage, file.Substring(tree.Length + 1));
                                    Paths.Ensure(Path.GetDirectoryName(dest));
                                    File.Copy(file, dest, true);
                                }
                            }
                        }
                    }
                    int installed = 0;
                    try
                    {
                        foreach (var swap in swaps)
                        {
                            if (Directory.Exists(swap[0])) Directory.Move(swap[0], swap[2]);
                            Directory.Move(swap[1], swap[0]);
                            installed++;
                        }
                    }
                    catch
                    {
                        for (int i = Math.Min(installed, swaps.Count - 1); i >= 0; --i)
                        {
                            var swap = swaps[i];
                            try
                            {
                                if (i < installed) Directory.Move(swap[0], swap[1]);
                                if (Directory.Exists(swap[2])) Directory.Move(swap[2], swap[0]);
                            }
                            catch (Exception err) { Log.Write("migration.rollback", batch + " " + err.Message); }
                        }
                        throw;
                    }
                    count += srcFiles.Count;
                }
            }

            if (count == 0) throw new IOException("Nenhum save importável encontrado.");
            return count;
        }

        private static void CopyFileSafeRead(string src, string dst)
        {
            using (FileStream inFs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream outFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                inFs.CopyTo(outFs);
            }
        }

        private static int CopyPortRuntime(string sourceRoot, string exePath, string targetBuildDir, MigrationTaskState state)
        {
            bool hasBinDir = Directory.Exists(Path.Combine(sourceRoot, "bin"));
            string dstBase = hasBinDir ? targetBuildDir : Paths.Ensure(Path.Combine(targetBuildDir, "bin"));
            int copied = 0;
            string sourceBin = hasBinDir ? Path.Combine(sourceRoot, "bin") : sourceRoot;
            HashSet<string> gameFiles = GameRoot.Listed(sourceBin);

            foreach (string f in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                if (state.CancelRequested) return copied;
                if (gameFiles.Count > 0 && f.Length > sourceBin.Length && gameFiles.Contains(f.Substring(sourceBin.Length).TrimStart('\\', '/'))) continue;
                string rel = f.Substring(sourceRoot.Length).TrimStart('\\', '/').Replace('\\', '/');
                string lower = rel.ToLowerInvariant();
                string name = Path.GetFileName(f);
                string ext = Path.GetExtension(name).ToLowerInvariant();

                if (name.Equals("ViceMon.asi", StringComparison.OrdinalIgnoreCase)) continue;
                if (lower.StartsWith("cache/") || lower.StartsWith("data/") || lower.StartsWith("logs/") ||
                    lower.StartsWith("saves/") || lower.StartsWith("backups") || lower.StartsWith(".git/"))
                    continue;
                if (ext == ".log" || ext == ".dmp" || ext == ".tmp" || ext == ".lock")
                    continue;

                string dst = Path.Combine(dstBase, rel.Replace('/', Path.DirectorySeparatorChar));
                Paths.Ensure(Path.GetDirectoryName(dst));
                FileInfo srcInfo = new FileInfo(f);
                if (File.Exists(dst))
                {
                    try
                    {
                        FileInfo dstInfo = new FileInfo(dst);
                        if (dstInfo.Length == srcInfo.Length && dstInfo.LastWriteTimeUtc >= srcInfo.LastWriteTimeUtc)
                            continue;
                    }
                    catch { }
                }
                CopyFileSafeRead(f, dst);
                copied++;
            }
            return copied;
        }
    }
}

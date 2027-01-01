using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace HaruLauncher
{
    public class ApiContext
    {
        public string Method;
        public string Path;
        public Dictionary<string, string> Query;
        public Dictionary<string, object> Body;
    }

    public static class Server
    {
        private static HttpListener _listener;
        private static int _port;
        private static volatile bool _running;

        public static int Port { get { return _port; } }

        public static void Start(int requestedPort)
        {
            _port = requestedPort > 0 ? requestedPort : FindFreePort();
            _listener = new HttpListener();
            _listener.Prefixes.Add(string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/", _port));
            _listener.Start();
            _running = true;
            ThreadPool.QueueUserWorkItem(delegate { ListenLoop(); });
            Log.Write("server", "API em http://127.0.0.1:" + _port);
        }

        private static int FindFreePort()
        {
            System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static void ListenLoop()
        {
            while (_running)
            {
                HttpListenerContext context;
                try { context = _listener.GetContext(); }
                catch { break; }

                ThreadPool.QueueUserWorkItem(delegate { Handle(context); });
            }
        }

        private static void Handle(HttpListenerContext context)
        {
            try
            {
                string path = context.Request.Url.AbsolutePath;
                string method = context.Request.HttpMethod.ToUpperInvariant();

                string origin = context.Request.Headers["Origin"];
                if ((!String.IsNullOrEmpty(origin) && origin != "http://127.0.0.1:" + _port) ||
                    (method == "POST" && !(context.Request.ContentType ?? "").StartsWith("application/json",StringComparison.OrdinalIgnoreCase)))
                { context.Response.StatusCode = 403; context.Response.Close(); return; }
                context.Response.Headers["X-Frame-Options"] = "DENY";
                if (path.Equals("/api/local-mods/banner", StringComparison.OrdinalIgnoreCase))
                {
                    ServeModBanner(context);
                    return;
                }
                if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
                {
                    HandleApi(context, method, path);
                    return;
                }
                ServeStatic(context, path);
            }
            catch (Exception ex)
            {
                Log.Write("server.error", ex.ToString());
                try
                {
                    if (context.Response.OutputStream.CanWrite)
                    {
                        byte[] payload = Encoding.UTF8.GetBytes("{\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}");
                        context.Response.StatusCode = 500;
                        context.Response.ContentType = "application/json";
                        context.Response.ContentLength64 = payload.Length;
                        context.Response.OutputStream.Write(payload, 0, payload.Length);
                    }
                }
                catch { }
                try { context.Response.Abort(); } catch { }
            }
        }

        private static void HandleApi(HttpListenerContext context, string method, string path)
        {
            ApiContext ctx = new ApiContext();
            ctx.Method = method;
            ctx.Path = path;
            ctx.Query = ParseQuery(context.Request.Url.Query);
            ctx.Body = new Dictionary<string, object>();

            if (method == "POST" || method == "PUT")
            {
                using (StreamReader reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                {
                    string body = reader.ReadToEnd();
                    if (!string.IsNullOrEmpty(body))
                    {
                        object parsed = Json.Parse(body);
                        ctx.Body = Json.Obj(parsed);
                    }
                }
            }

            Dictionary<string, object> result = Route(ctx);
            if (result == null)
            {
                WriteJson(context, 404, new Dictionary<string, object> { { "error", "Rota nao encontrada: " + path } });
                return;
            }
            WriteJson(context, 200, result);
        }

        private static Dictionary<string, object> Route(ApiContext ctx)
        {
            string p = ctx.Path.ToLowerInvariant();

            switch (ctx.Method + " " + p)
            {
                case "GET /api/ui/start":
                    return Json.Obj(Config.Get("ui.start",new Dictionary<string,object>()));
                case "POST /api/ui/start":
                    {
                        var pins=new List<string>();
                        foreach(object item in Json.Arr(Json.Opt(ctx.Body,"pins"))){
                            string id=Json.Str(item,"");
                            if(id.Length>0 && id.Length<=120 && pins.Count<100 && !pins.Contains(id))pins.Add(id);
                        }
                        Config.Set("ui.start",new Dictionary<string,object>{{"seen",true},{"introVersion",2},{"pins",pins.ToArray()}});
                        return new Dictionary<string,object>{{"ok",true}};
                    }
                case "GET /api/ui/preferences":
                    {
                        return Json.Obj(Config.Get("ui.preferences", new Dictionary<string, object>()));
                    }
                case "POST /api/ui/preferences":
                    {
                        string theme = Json.Str(Json.Opt(ctx.Body, "theme"), "");
                        var prefs = Json.Obj(Config.Get("ui.preferences", new Dictionary<string, object>()));
                        prefs["theme"] = theme == "ocean" || theme == "night" ? theme : "vice";
                        prefs["apple"] = Json.Bool(Json.Opt(ctx.Body, "apple"), false);
                        prefs["sound"] = Json.Bool(Json.Opt(ctx.Body, "sound"), true);
                        prefs["motion"] = Json.Bool(Json.Opt(ctx.Body, "motion"), true);
                        bool gameMode = Json.Bool(Json.Opt(ctx.Body, "gameMode"), true);
                        prefs["gameMode"] = gameMode;
                        Config.Set("ui.preferences", prefs);
                        if (ctx.Body.ContainsKey("gameMode"))
                        {
                            if (!gameMode) LauncherForm.SetGameMode(false);
                            else if (Builds.GamePid != 0) LauncherForm.SetGameMode(true);
                        }
                        return prefs;
                    }
                case "GET /api/native-settings": return Essentials.Native(ctx.Query.ContainsKey("build")?ctx.Query["build"]:"",null);
                case "POST /api/native-settings": return Essentials.Native(Json.Str(Json.Opt(ctx.Body,"build"),""),ctx.Body);
                case "GET /api/essentials": return Essentials.Status(ctx.Query.ContainsKey("build")?ctx.Query["build"]:"");
                case "POST /api/essentials": return Essentials.ActionRequest(ctx.Body);
                case "GET /api/keys": return TrueKeys.Handle(null,false);
                case "POST /api/keys": return TrueKeys.Handle(ctx.Body,false);
                case "GET /api/video": return TrueKeys.Handle(null,true);
                case "POST /api/video": return TrueKeys.Handle(ctx.Body,true);
                case "GET /api/game/location": return GameSetup.Handle("status","");
                case "POST /api/game/browse": return GameSetup.Handle("browse","");
                case "POST /api/game/detect": return GameSetup.Handle("detect","");
                case "POST /api/game/location": return GameSetup.Handle("save",Json.Str(Json.Opt(ctx.Body,"path"),""));
                case "GET /api/ui/language":
                    return new Dictionary<string, object> { { "language", NormalizeLanguage(Convert.ToString(Config.Get("ui.language", "en"))) } };
                case "POST /api/ui/language":
                    {
                        string language = NormalizeLanguage(Json.Str(Json.Opt(ctx.Body, "language"), ""));
                        Config.Set("ui.language", language);
                        return new Dictionary<string, object> { { "language", language } };
                    }
                case "GET /api/status": return Status();
                case "GET /api/hardware": return Hardware.Report();

                case "GET /api/builds":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        List<Dictionary<string, object>> catalog = Catalog.Builds(false);
                        payload["catalog"] = catalog;
                        payload["installed"] = Builds.Installed();
                        payload["recommendation"] = Catalog.Recommend(catalog, Hardware.Report());
                        payload["online"] = Catalog.IsOnline();
                        return payload;
                    }
                case "GET /api/builds/refresh":
                    {
                        List<Dictionary<string, object>> catalog = Catalog.Builds(true);
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["catalog"] = catalog;
                        payload["installed"] = Builds.Installed();
                        payload["recommendation"] = Catalog.Recommend(catalog, Hardware.Report());
                        payload["online"] = Catalog.IsOnline();
                        return payload;
                    }

                case "GET /api/updates":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["updates"] = Updates.Status();
                        payload["lastCheck"] = Updates.LastCheck.ToString("o", CultureInfo.InvariantCulture);
                        return payload;
                    }
                case "POST /api/updates/check":
                    {
                        Updates.StartCheck(true);
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["ok"] = true;
                        payload["message"] = "Verificando atualizacoes...";
                        return payload;
                    }
                case "POST /api/updates/apply":
                    return Updates.Apply(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Str(Json.Opt(ctx.Body, "asset"), ""));
                case "POST /api/updates/rollback":
                    return Updates.Rollback(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "POST /api/builds/link":
                    return Updates.Link(Json.Str(Json.Opt(ctx.Body, "id"), ""),
                                        Json.Str(Json.Opt(ctx.Body, "repoUrl"), ""));
                case "GET /api/builds/kelvaroq":
                    return Kelvaroq.DetectStatus(ctx.Query.ContainsKey("refresh"));
                case "POST /api/builds/detect-kelvaroq":
                    return Builds.DetectKelvaroq(Json.Str(Json.Opt(ctx.Body, "path"), ""));
                case "POST /api/builds/install":
                    return Builds.Install(Json.Str(Json.Opt(ctx.Body, "id"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "name"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "archive"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "sourceUrl"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "repoUrl"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "version"), ""),
                                          Json.Str(Json.Opt(ctx.Body, "archiveSha256"), ""));
                case "GET /api/kziox":
                    return Kziox.State();
                case "POST /api/kziox/install":
                    return Kziox.InstallFromGitHub();
                case "POST /api/kziox/page":
                    return Kziox.OpenPage();
                case "POST /api/kziox/file":
                    return Kziox.InstallFromFile();
                case "POST /api/kziox/amdnr":
                    return Kziox.OpenAmdnr();
                case "POST /api/kziox/ports-folder":
                    return Kziox.OpenPortsFolder();
                case "POST /api/builds/cnf-install":
                    return Cnf.Install(Json.Str(Json.Opt(ctx.Body, "path"), ""), Json.Bool(Json.Opt(ctx.Body, "allowUnknown"), false));
                case "POST /api/builds/release":
                    return Builds.DownloadRelease(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Bool(Json.Opt(ctx.Body, "install"), false));
                case "GET /api/benchmark": return Benchmark.Status();
                case "GET /api/launch/console": return Builds.GameConsole();
                case "GET /api/launch/readiness":
                    return Builds.Readiness(ctx.Query.ContainsKey("id") ? ctx.Query["id"] : "");
                case "POST /api/benchmark/start": return Benchmark.Start(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "POST /api/benchmark/finish": return Benchmark.Finish(Json.Bool(Json.Opt(ctx.Body, "discard"), false));
                case "POST /api/benchmark/import": return Benchmark.Import(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Str(Json.Opt(ctx.Body, "csv"), ""));
                case "POST /api/builds/clancy-profile":
                    return Builds.ClancyConfig(Json.Str(Json.Opt(ctx.Body, "kind"), ""), Json.Opt(ctx.Body, "values") as Dictionary<string, object>);
                case "POST /api/builds/uninstall":
                    {
                        string uid = Json.Str(Json.Opt(ctx.Body, "id"), "");
                        bool delFiles = Json.Bool(Json.Opt(ctx.Body, "deleteFiles"), true);
                        return Json.Bool(Json.Opt(ctx.Body, "async"), false)
                            ? Builds.StartUninstall(uid, delFiles)
                            : Builds.Uninstall(uid, delFiles);
                    }
                case "GET /api/builds/uninstall/status":
                    return Builds.UninstallStatus(ctx.Query.ContainsKey("job") ? ctx.Query["job"] : "");

                case "GET /api/downloads": return WrapList("downloads", Downloads.List());
                case "POST /api/downloads/start":
                    {
                        string url = Json.Str(Json.Opt(ctx.Body, "url"), "");
                        if (url.Length == 0) return Error("URL invalida.");
                        string dest = Json.Str(Json.Opt(ctx.Body, "dest"), Path.Combine(Paths.Cache, "download.bin"));
                        DownloadJob job = Downloads.Start(Json.Str(Json.Opt(ctx.Body, "label"), "Download"), url, dest, Json.Str(Json.Opt(ctx.Body, "kind"), "file"));
                        return new Dictionary<string, object> { { "ok", true }, { "job", job.ToDict() } };
                    }
                case "POST /api/downloads/cancel":
                    return new Dictionary<string, object> { { "ok", Downloads.Cancel(Json.Str(Json.Opt(ctx.Body, "id"), "")) } };

                case "GET /api/sync/status": return LiveSync.Status();
                case "POST /api/sync/now":
                    {
                        LiveSync.SyncModsToAllBuilds("manual");
                        return LiveSync.Reconcile("manual");
                    }
                case "POST /api/sync/options":
                    {
                        if (ctx.Body.ContainsKey("globalSettingsSync"))
                            LiveSync.GlobalSettingsSync = Json.Bool(Json.Opt(ctx.Body, "globalSettingsSync"), false);
                        if (ctx.Body.ContainsKey("autoSaveBackup"))
                            Saves.AutoBackupOnPlay = Json.Bool(Json.Opt(ctx.Body, "autoSaveBackup"), true);
                        return LiveSync.Status();
                    }
                case "GET /api/achievements":
                    return Achievements.Status(ctx.Query.ContainsKey("check"));
                case "POST /api/achievements/install":
                    return Achievements.StartInstallOrUpdate();
                case "POST /api/achievements/settings":
                    return Achievements.SaveSettings(ctx.Body);
                case "POST /api/achievements/toggle":
                    return Achievements.SetEnabled(Json.Bool(Json.Opt(ctx.Body, "enabled"), true));
                case "GET /api/trainer":
                    return Trainer.Status(ctx.Query.ContainsKey("build") ? ctx.Query["build"] : "", ctx.Query.ContainsKey("check"));
                case "POST /api/trainer/install":
                    return Trainer.InstallOrRepair(Json.Str(Json.Opt(ctx.Body, "source"), ""), false);
                case "POST /api/trainer/repair":
                    return Trainer.InstallOrRepair(Json.Str(Json.Opt(ctx.Body, "source"), ""), true);
                case "POST /api/trainer/uninstall":
                    return Trainer.Uninstall(Json.Bool(Json.Opt(ctx.Body, "preserveProfiles"), true));
                case "POST /api/trainer/toggle":
                    return Trainer.SetEnabled(
                        Json.Bool(Json.Opt(ctx.Body, "enabled"), true),
                        Json.Str(Json.Opt(ctx.Body, "build"), ""),
                        Json.Str(Json.Opt(ctx.Body, "profile"), ""));
                case "POST /api/trainer/settings":
                case "POST /api/trainer/modules":
                case "POST /api/trainer/update-policy":
                    return Trainer.SaveSettings(ctx.Body);
                case "POST /api/trainer/check-updates":
                    return Trainer.CheckUpdates(true);
                case "POST /api/trainer/update":
                    return Trainer.UpdateFromRepo();
                case "POST /api/trainer/rollback":
                    return Trainer.Rollback();
                case "GET /api/trainer/diagnose":
                    return Trainer.Diagnose(ctx.Query.ContainsKey("build") ? ctx.Query["build"] : "");
                case "POST /api/trainer/restore-defaults":
                    return Trainer.RestoreDefaults();
                case "GET /api/community/live": return LiveSync.CommunityStatus(ctx.Query.ContainsKey("refresh"));
                case "POST /api/diagnostics/export":
                    return Diagnostics.ExportBundle(Json.Bool(Json.Opt(ctx.Body, "openFolder"), true));
                case "GET /api/mods/seen": return Mods.Seen(null);
                case "POST /api/mods/seen": return Mods.Seen(ctx.Body);
                case "GET /api/mods":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["catalog"] = Mods.Catalog(ctx.Query.ContainsKey("refresh"));
                        payload["offline"] = Mods.Offline;
                        payload["installed"] = Mods.Installed();
                        payload["localMods"] = LocalMods.List();
                        payload["multiplayer"] = Builds.MultiplayerMods();
                        return payload;
                    }
                case "POST /api/mods/install":
                    return Mods.Install(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Str(Json.Opt(ctx.Body, "targetBuild"), ""));
                case "POST /api/mods/uninstall":
                    return Mods.Uninstall(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Bool(Json.Opt(ctx.Body, "removeFiles"), true));
                case "POST /api/mods/toggle":
                    return Mods.Toggle(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Bool(Json.Opt(ctx.Body, "enabled"), true));
                case "GET /api/mods/assets":
                    {
                        string repo = ctx.Query.ContainsKey("repo") ? ctx.Query["repo"] : "";
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["assets"] = Mods.ReleaseAssets(repo);
                        return payload;
                    }
                case "GET /api/sixmods/catalog":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["ok"] = true;
                        payload["catalog"] = SixMods.Catalog(ctx.Query.ContainsKey("refresh"));
                        payload["offline"] = SixMods.Offline;
                        return payload;
                    }
                case "GET /api/viex/catalog":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["ok"] = true;
                        payload["catalog"] = ViexMods.Catalog(ctx.Query.ContainsKey("refresh"));
                        payload["offline"] = ViexMods.Offline;
                        return payload;
                    }
                case "GET /api/sixmods/mod":
                    {
                        int smId = ctx.Query.ContainsKey("id") ? Json.Int(ctx.Query["id"], 0) : 0;
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["ok"] = smId > 0;
                        payload["mod"] = SixMods.Detail(smId);
                        return payload;
                    }
                case "POST /api/sixmods/install":
                    return SixMods.OpenInstallWindow(
                        Json.Int(Json.Opt(ctx.Body, "id"), 0),
                        Json.Str(Json.Opt(ctx.Body, "name"), ""),
                        Json.Str(Json.Opt(ctx.Body, "url"), ""));
                case "POST /api/sixmods/check-updates":
                    return SixMods.CheckInstalledUpdates();
                case "GET /api/sixmods/app":
                    return SixMods.AppInfo(ctx.Query.ContainsKey("refresh"));
                case "POST /api/sixmods/app/action":
                    return SixMods.LaunchOrDownloadApp(Json.Str(Json.Opt(ctx.Body, "mode"), "auto"));

                case "GET /api/saves":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["roots"] = Saves.List();
                        payload["backups"] = Saves.ListBackups();
                        payload["activeSave"] = Saves.LatestSaveSummary();
                        payload["slots"] = Saves.AllSlotsSummary();
                        payload["presets"] = Saves.Presets();
                        payload["autoBackup"] = Saves.AutoBackupOnPlay;
                        payload["players"] = Saves.PlayersState();
                        payload["savesFolder"] = Saves.SharedVaultRoot;
                        payload["backupsFolder"] = Workspace.SavesBackups;
                        return payload;
                    }
                case "GET /api/saves/presets":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["presets"] = Saves.Presets();
                        payload["activeSave"] = Saves.LatestSaveSummary();
                        payload["slots"] = Saves.AllSlotsSummary();
                        payload["autoBackup"] = Saves.AutoBackupOnPlay;
                        payload["players"] = Saves.PlayersState();
                        return payload;
                    }
                case "POST /api/saves/preset":
                    return Saves.ApplyPreset(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "POST /api/saves/import":
                    return Saves.ImportExternalZip(Json.Str(Json.Opt(ctx.Body, "path"), ""));
                case "POST /api/saves/auto-backup":
                    {
                        Saves.AutoBackupOnPlay = Json.Bool(Json.Opt(ctx.Body, "enabled"), true);
                        return new Dictionary<string, object> { { "ok", true }, { "autoBackup", Saves.AutoBackupOnPlay } };
                    }
                case "POST /api/saves/player/switch":
                    return Saves.SwitchPlayer(Json.Str(Json.Opt(ctx.Body, "name"), ""));
                case "POST /api/saves/player/remove":
                    return Saves.RemovePlayer(Json.Str(Json.Opt(ctx.Body, "name"), ""));
                case "POST /api/saves/backup":
                    {
                        List<string> ids = new List<string>();
                        foreach (object item in Json.Arr(Json.Opt(ctx.Body, "ids"))) ids.Add(Json.Str(item, ""));
                        return Saves.Backup(Json.Str(Json.Opt(ctx.Body, "label"), "backup"), ids);
                    }
                case "POST /api/saves/transfer":
                    return Saves.Transfer(Json.Str(Json.Opt(ctx.Body, "from"), ""), Json.Str(Json.Opt(ctx.Body, "to"), ""));
                case "POST /api/saves/restore":
                    return Saves.Restore(Json.Str(Json.Opt(ctx.Body, "name"), ""));
                case "POST /api/backups/delete":
                    return new Dictionary<string, object> { { "ok", Saves.DeleteBackup(Json.Str(Json.Opt(ctx.Body, "name"), "")) } };

                case "GET /api/graphics/overview":
                    return Graphics.Overview(ctx.Query.ContainsKey("build") ? ctx.Query["build"] : "");
                case "POST /api/graphics/preset":
                    return Graphics.ApplyPresetUniversal(
                        Json.Str(Json.Opt(ctx.Body, "preset"), "equilibrio"),
                        Json.Str(Json.Opt(ctx.Body, "build"), ""),
                        Json.Bool(Json.Opt(ctx.Body, "syncAll"), LiveSync.GlobalSettingsSync));
                case "POST /api/graphics/quick":
                    return Graphics.SaveQuickOption(
                        Json.Str(Json.Opt(ctx.Body, "build"), ""),
                        Json.Str(Json.Opt(ctx.Body, "key"), ""),
                        Json.Str(Json.Opt(ctx.Body, "value"), ""));
                case "POST /api/graphics/reset":
                    return Graphics.ResetToDefaults(Json.Str(Json.Opt(ctx.Body, "build"), ""));
                case "GET /api/graphics/export-profile":
                    return Graphics.ExportProfile(ctx.Query.ContainsKey("build") ? ctx.Query["build"] : "");
                case "POST /api/graphics/import-profile":
                    return Graphics.ImportProfile(
                        Json.Str(Json.Opt(ctx.Body, "build"), ""),
                        Json.Str(Json.Opt(ctx.Body, "consoleTarget"), ""),
                        Json.Obj(Json.Opt(ctx.Body, "settings")),
                        Json.Str(Json.Opt(ctx.Body, "rawIni"), ""));
                case "GET /api/graphics":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        List<Dictionary<string, object>> presets = new List<Dictionary<string, object>>();
                        foreach (GraphicsPreset preset in Graphics.Presets()) presets.Add(preset.ToDict());
                        payload["presets"] = presets;
                        payload["suggested"] = Graphics.Suggest(Hardware.Report()).Id;
                        payload["current"] = Json.Str(Config.Get("graphics.preset", ""), "");
                        payload["settingsFile"] = Graphics.FindSettingsFile(Json.Str(Json.Opt(ctx.Body, "buildId"), "")) ?? "";
                        return payload;
                    }
                case "POST /api/graphics/apply":
                    return Graphics.Apply(Json.Str(Json.Opt(ctx.Body, "preset"), ""), Json.Str(Json.Opt(ctx.Body, "buildId"), ""));

                case "GET /api/binds": return Binds.AsDict();
                case "GET /api/binds/imported":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["schemes"] = Binds.ImportedSchemes();
                        return payload;
                    }
                case "POST /api/binds":
                    return new Dictionary<string, object> { { "ok", true }, { "actions", Binds.Save(Json.List(Json.Opt(ctx.Body, "bindings"))) } };
                case "POST /api/binds/export":
                    return Binds.Export(Json.Str(Json.Opt(ctx.Body, "buildId"), ""));

                case "GET /api/optimizer": return Optimizer.Status();
                case "GET /api/ram": return Optimizer.MemoryPanel("status",false);
                case "POST /api/ram/auto": return Optimizer.MemoryPanel("auto",Json.Bool(Json.Opt(ctx.Body,"enabled"),false));
                case "POST /api/optimizer/trim":
                    return Optimizer.TrimRam(Json.Bool(Json.Opt(ctx.Body, "browsers"), false), Json.Bool(Json.Opt(ctx.Body, "launchers"), false));
                case "POST /api/optimizer/power": return Optimizer.SetHighPerformancePower();
                case "POST /api/optimizer/mode": return Optimizer.SetMode(Json.Str(Json.Opt(ctx.Body, "mode"), "smart"));
                case "POST /api/optimizer/clean-temp": return Optimizer.CleanTempCaches(Json.Bool(Json.Opt(ctx.Body, "includeDstorage"), false));
                case "POST /api/optimizer/open-crash-viewer":
                    {
                        try
                        {
                            string ui = Essentials.ViceCrashUiPath();
                            string crashDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ViceSuite", "ViceCrash");
                            if (File.Exists(ui)) System.Diagnostics.Process.Start(ui);
                            else if (Directory.Exists(crashDir)) System.Diagnostics.Process.Start("explorer.exe", "\"" + crashDir + "\"");
                            else return Error("Nenhum relatório de crash encontrado.");
                            return new Dictionary<string, object> { { "ok", true } };
                        }
                        catch (Exception ex) { return Error(ex.Message); }
                    }
                case "GET /api/optimizer/warmup":
                    {
                        var state = Optimizer.WarmupState();
                        string id = Json.Bool(Json.Opt(state, "running"), false) ? Json.Str(Json.Opt(state, "build"), "") :
                            (ctx.Query.ContainsKey("id") ? ctx.Query["id"] : "");
                        if (!(bool)state["running"]) state["pipelines"] = Optimizer.PipelineStatus(id);
                        return state;
                    }
                case "POST /api/optimizer/warmup":
                    return Optimizer.StartWarmup(Json.Str(Json.Opt(ctx.Body, "buildId"), ""), Json.Str(Json.Opt(ctx.Body, "mode"), "balanced"));
                case "POST /api/optimizer/warmup/stop": return Optimizer.StopWarmup();

                case "POST /api/launch":
                    return Builds.Launch(Json.Str(Json.Opt(ctx.Body, "buildId"), ""), Json.Bool(Json.Opt(ctx.Body, "online"), false), Json.Str(Json.Opt(ctx.Body, "args"), ""));
                case "GET /api/launch/multiplayer": return WrapList("mods", Builds.MultiplayerMods());
                case "POST /api/open-folder":
                    {
                        try
                        {
                            System.Diagnostics.Process.Start("explorer.exe", "\"" + Paths.Root + "\"");
                            return new Dictionary<string, object> { { "ok", true } };
                        }
                        catch (Exception ex)
                        {
                            return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } };
                        }
                    }
                case "POST /api/open-path":
                    {
                        string target = Json.Str(Json.Opt(ctx.Body, "path"), "");
                        try
                        {
                            if (Directory.Exists(target))
                                System.Diagnostics.Process.Start("explorer.exe", "\"" + target + "\"");
                            else if (File.Exists(target))
                                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + target + "\"");
                            else
                                return new Dictionary<string, object> { { "ok", false }, { "error", "Caminho nao encontrado." } };
                            return new Dictionary<string, object> { { "ok", true } };
                        }
                        catch (Exception ex)
                        {
                            return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } };
                        }
                    }

                case "GET /api/workspace/map":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["folders"] = Workspace.FolderMap();
                        payload["root"] = Paths.Root;
                        payload["doc"] = Path.Combine(Paths.Root, "ONDE-ESTA-O-QUE.md");
                        return payload;
                    }

                case "GET /api/migration/sources":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        List<Dictionary<string, object>> sources = new List<Dictionary<string, object>>();
                        foreach (SourceInfo source in Migration.Detect()) sources.Add(source.ToDict());
                        payload["sources"] = sources;
                        return payload;
                    }
                case "GET /api/migration/plan":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        List<Dictionary<string, object>> plan = new List<Dictionary<string, object>>();
                        long total = 0;
                        foreach (PlanItem item in Migration.Plan())
                        {
                            plan.Add(item.ToDict());
                            total += item.Bytes;
                        }
                        payload["items"] = plan;
                        payload["totalBytes"] = total;
                        return payload;
                    }
                case "POST /api/migration/run": return Migration.Execute();
                case "GET /api/migration/discover":
                    return Migration.Discover(ctx.Query.ContainsKey("refresh"));
                case "POST /api/migration/browse":
                    return Migration.BrowseFolder();
                case "POST /api/migration/inspect-folder":
                    return Migration.InspectFolder(Json.Str(Json.Opt(ctx.Body, "path"), ""));
                case "POST /api/migration/start":
                    return Migration.StartMigration(ctx.Body);
                case "GET /api/migration/status":
                    return Migration.GetMigrationStatus(ctx.Query.ContainsKey("task") ? ctx.Query["task"] : "");
                case "POST /api/migration/cancel":
                    return Migration.CancelMigration(Json.Str(Json.Opt(ctx.Body, "taskId"), ""));

                case "GET /api/local-mods":
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["mods"] = LocalMods.List();
                        payload["localFolder"] = Workspace.ModsLocal;
                        payload["catalogFolder"] = Workspace.ModsCatalog;
                        return payload;
                    }
                case "POST /api/local-mods/toggle":
                    return LocalMods.Toggle(Json.Str(Json.Opt(ctx.Body, "id"), ""), Json.Bool(Json.Opt(ctx.Body, "enabled"), true));
                case "POST /api/local-mods/remove":
                    return LocalMods.Remove(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "POST /api/local-mods/remove-start":
                    return LocalMods.StartRemove(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "GET /api/local-mods/remove-status":
                    return LocalMods.GetRemoveStatus(ctx.Query.ContainsKey("task") ? ctx.Query["task"] : "");
                case "POST /api/local-mods/import":
                    return LocalMods.Import(Json.Str(Json.Opt(ctx.Body, "path"), ""),
                                           Json.Str(Json.Opt(ctx.Body, "name"), ""),
                                           Json.Str(Json.Opt(ctx.Body, "description"), ""),
                                           Json.Str(Json.Opt(ctx.Body, "repoUrl"), ""));
                case "POST /api/local-mods/check-updates":
                    return LocalMods.CheckUpdates(true);
                case "POST /api/local-mods/update":
                    return LocalMods.UpdateMod(Json.Str(Json.Opt(ctx.Body, "id"), ""));
                case "POST /api/local-mods/update-all":
                    return LocalMods.UpdateAll();
                case "POST /api/local-mods/inspect-url":
                    return LocalMods.InspectUrl(Json.Str(Json.Opt(ctx.Body, "url"), ""));
                case "GET /api/local-mods/install-status":
                    return LocalMods.GetInstallStatus(ctx.Query.ContainsKey("task") ? ctx.Query["task"] : "");
                case "POST /api/local-mods/browse":
                    return LocalMods.BrowseLocalPath(Json.Str(Json.Opt(ctx.Body, "mode"), "file"));
                case "POST /api/local-mods/install-url":
                    return LocalMods.InstallFromUrl(Json.Str(Json.Opt(ctx.Body, "url"), ""),
                                                   Json.Str(Json.Opt(ctx.Body, "name"), ""),
                                                   Json.Str(Json.Opt(ctx.Body, "description"), ""));
                case "POST /api/local-mods/ai-keys":
                    return LocalMods.SaveAiKeys(Json.Str(Json.Opt(ctx.Body, "id"), ""),
                                               Json.Str(Json.Opt(ctx.Body, "geminiKey"), ""),
                                               Json.Str(Json.Opt(ctx.Body, "elevenKey"), ""));
            }

            return null;
        }

        private static Dictionary<string, object> Status()
        {
            Dictionary<string, object> status = new Dictionary<string, object>();
            status["builds"] = Builds.Installed();
            status["sessions"] = Builds.SessionTotals();
            status["multiplayer"] = Builds.MultiplayerMods();
            status["installedMods"] = Mods.Installed();
            status["ram"] = Optimizer.RamInfo();
            status["pipelines"] = Optimizer.PipelineStatus("");
            status["version"] = "1.0.0";
            status["updates"] = Updates.Status();
            status["lastUpdateCheck"] = Updates.LastCheck.ToString("o", CultureInfo.InvariantCulture);
            status["startedAt"] = ProcessStart_Time();
            status["sync"] = LiveSync.Status();
            return status;
        }

        private static string ProcessStart_Time()
        {
            try
            {
                using (Process process = Process.GetCurrentProcess())
                {
                    return process.StartTime.ToString("o", CultureInfo.InvariantCulture);
                }
            }
            catch { return ""; }
        }

        private static Dictionary<string, object> WrapList(string key, List<Dictionary<string, object>> list)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload[key] = list;
            return payload;
        }

        private static string NormalizeLanguage(string raw)
        {
            string l = (raw ?? "").Trim().ToLowerInvariant();
            if (l.StartsWith("pt")) return "pt-BR";
            if (l.StartsWith("es")) return "es";
            if (l.StartsWith("fr")) return "fr";
            if (l.StartsWith("de")) return "de";
            if (l.StartsWith("it")) return "it";
            if (l.StartsWith("ru")) return "ru";
            if (l.StartsWith("zh")) return "zh-CN";
            if (l.StartsWith("ja")) return "ja";
            if (l.StartsWith("ko")) return "ko";
            if (l.StartsWith("pl")) return "pl";
            if (l.StartsWith("tr")) return "tr";
            return "en";
        }

        private static Dictionary<string, object> Error(string message)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["ok"] = false;
            payload["error"] = message;
            return payload;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(query)) return result;
            foreach (string pair in query.TrimStart('?').Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                if (eq < 0) result[Uri.UnescapeDataString(pair)] = "";
                else result[Uri.UnescapeDataString(pair.Substring(0, eq))] = Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return result;
        }

        private static void WriteJson(HttpListenerContext context, int status, Dictionary<string, object> payload)
        {
            string json = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    json = Json.Serialize(payload);
                    break;
                }
                catch (InvalidOperationException)
                {
                    // Um dicionario compartilhado foi alterado durante a serializacao: tenta de novo.
                    System.Threading.Thread.Sleep(40);
                }
            }
            if (json == null) json = "{\"ok\":false,\"error\":\"falha ao serializar a resposta\"}";
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.OutputStream.Close();
        }

        private static void ServeModBanner(HttpListenerContext context)
        {
            Dictionary<string, string> q = ParseQuery(context.Request.Url.Query);
            string id = q.ContainsKey("id") ? Path.GetFileName(q["id"]) : "";
            if (string.IsNullOrEmpty(id)) { context.Response.StatusCode = 404; context.Response.Close(); return; }
            string[] candidates = new[]
            {
                Path.Combine(Workspace.ModsLocal, id, "payload", "banner.png"),
                Path.Combine(Workspace.ModsLocal, id + ".disabled", "payload", "banner.png"),
                Path.Combine(Workspace.ModsLocal, id, "payload", "banner.jpg"),
                Path.Combine(Workspace.ModsCatalog, id, "payload", "banner.png")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c))
                {
                    byte[] data = File.ReadAllBytes(c);
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = MimeType(c);
                    context.Response.ContentLength64 = data.Length;
                    context.Response.OutputStream.Write(data, 0, data.Length);
                    context.Response.OutputStream.Close();
                    return;
                }
            }
            context.Response.StatusCode = 404;
            context.Response.Close();
        }

        private static void ServeStatic(HttpListenerContext context, string path)
        {
            string relative = Uri.UnescapeDataString(path).TrimStart('/');
            if (relative.Length == 0) relative = "index.html";

            string full = Path.GetFullPath(Path.Combine(Paths.Web, relative));
            if (!full.StartsWith(Path.GetFullPath(Paths.Web) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }
            if (!File.Exists(full))
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                return;
            }

            FileInfo fi = new FileInfo(full);
            long totalLen = fi.Length;
            context.Response.ContentType = MimeType(full);
            context.Response.Headers["Accept-Ranges"] = "bytes";
            context.Response.Headers["Cache-Control"] = full.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase) ? "public, max-age=86400" : "no-cache";

            bool isHead = string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase);
            string rangeHeader = context.Request.Headers["Range"];

            try
            {
                long start = 0;
                long end = totalLen - 1;
                bool isPartial = false;

                if (!string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) && totalLen > 0)
                {
                    string spec = rangeHeader.Substring(6).Split(',')[0].Trim();
                    int dash = spec.IndexOf('-');
                    if (dash >= 0)
                    {
                        string sPart = spec.Substring(0, dash).Trim();
                        string ePart = spec.Substring(dash + 1).Trim();
                        long parsedStart, parsedEnd;
                        if (sPart.Length > 0 && long.TryParse(sPart, out parsedStart)) start = parsedStart;
                        if (ePart.Length > 0 && long.TryParse(ePart, out parsedEnd)) end = parsedEnd;
                        if (start >= 0 && start < totalLen && end >= start)
                        {
                            if (end >= totalLen) end = totalLen - 1;
                            isPartial = true;
                        }
                    }
                }

                long sendLen = totalLen == 0 ? 0 : (end - start + 1);
                if (isPartial)
                {
                    context.Response.StatusCode = 206;
                    context.Response.Headers["Content-Range"] = string.Format(CultureInfo.InvariantCulture, "bytes {0}-{1}/{2}", start, end, totalLen);
                }
                else
                {
                    context.Response.StatusCode = 200;
                }
                context.Response.ContentLength64 = sendLen;

                if (isHead || sendLen == 0)
                {
                    context.Response.Close();
                    return;
                }

                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (start > 0) fs.Seek(start, SeekOrigin.Begin);
                    byte[] buffer = new byte[65536];
                    long remaining = sendLen;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = fs.Read(buffer, 0, toRead);
                        if (read <= 0) break;
                        context.Response.OutputStream.Write(buffer, 0, read);
                        remaining -= read;
                    }
                }
                context.Response.OutputStream.Close();
            }
            catch (Exception ex)
            {
                Log.Write("server.static", context.Request.Url.AbsolutePath + " -> " + ex.Message);
                try { context.Response.Abort(); } catch { }
            }
        }

        private static string MimeType(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            switch (ext)
            {
                case ".html": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": return "application/javascript; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".svg": return "image/svg+xml";
                case ".mp3": return "audio/mpeg";
                case ".wav": return "audio/wav";
                case ".mp4": return "video/mp4";
                case ".webm": return "video/webm";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".ico": return "image/x-icon";
                case ".woff2": return "font/woff2";
                case ".ttf": return "font/ttf";
                default: return "application/octet-stream";
            }
        }
    }
}


using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HaruLauncher;
using Map = System.Collections.Generic.Dictionary<string,object>;

class ProfileTests
{
    const string Id = "vodka-custom";

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, "");
    }

    static void Profile(string exe, string gpu, int mb, string upscaler, string mips, bool int8)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        var env = psi.EnvironmentVariables;
        env["LARP_DLSS_INT8"] = env["LARP_DLSS_INT8_DIR"] = env["LARP_DLSS_INT8_FG"] = "stale";
        typeof(Builds).GetMethod("ConfigureVodka", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { psi, new Map { { "gpu", new Map { { "name", gpu }, { "vramMb", mb } } } } });
        Check(env["LARP_UPSCALER"] == upscaler && env["LARP_KEPT_MIPS_MB"] == mips, gpu + " GPU settings");
        Check(env["LARP_DLSS_INT8"] == (int8 ? "auto-int8" : null) &&
              env["LARP_DLSS_INT8_FG"] == (int8 ? "0" : null) &&
              env["LARP_DLSS_INT8_DIR"] == (int8 ? Path.Combine(Path.GetDirectoryName(exe), "dlss-int8") : null), "INT8");
        Check(env["LARP_XESS_FG"] == "2" && env["LARP_FRAME_GENERATOR"] == "xess" && env["LARP_FRAME_GENERATION"] == "2x", "FG");
        Check(env["LARP_PROMPTS"] == "xbox" && File.Exists(env["LARP_MNK_BINDINGS"]), "input");
        Check(env["LARP_PRELOAD_NO_DEPTH"] == "auto" && env["LARP_HIDE_PIPELINE_BANNER"] == "1" && env["LARP_VRS"] == "1", "preload/VRS");
        Check(env["LARP_DATA_DIR"] == Path.Combine(Paths.Builds, Id, "data") &&
              env["LARP_CACHE_DIR"] == Path.Combine(Paths.Builds, Id, "cache"), "private profile");
        Console.WriteLine("{0}: {1} MiB, {2}, XeSS FG x2, INT8={3}, mips={4}", gpu, mb, upscaler, int8, mips);
    }

    static Map Native(Map change)
    {
        return (Map)typeof(Builds).Assembly.GetType("HaruLauncher.Essentials")
            .GetMethod("Native", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { Id, change });
    }

    static void NativeSettings()
    {
        Environment.SetEnvironmentVariable("LARP_HARU_F10", null);
        string ini = Path.Combine(Paths.Builds, Id, "data", "7952987A", "settings.ini");
        Touch(ini);
        File.WriteAllText(ini, "[picture]\ndraw_scale = 50%\ndraw_scale = 80% ; F10\nupscaler_mode = ultra quality\n[untested]\nvrs_enabled = on\n");
        var data = Native(null);
        var state = (Map)data["state"];
        Check((string)state["edition"] == "f10" && (string)state["reason"] == "", "F10 unavailable without ASI");
        var rows = (System.Collections.Generic.List<Map>)data["rows"];
        var draw = rows.Find(row => (string)row["key"] == "draw_scale");
        Check(rows.Count == 109 && (string)draw["value"] == "80%" && (bool)draw["available"], "native schema");
        Check(((Map)rows.Find(r => (string)r["key"] == "upscaler_mode")["options"]).ContainsKey("ultra quality"), "spaced choice");
        var change = new Map { { "file", "settings" }, { "key", "draw_scale" }, { "hash", draw["hash"] }, { "value", "99%" } };
        Check(Native(change).ContainsKey("error"), "invalid value");
        change["value"] = "70%";
        Check((bool)Native(change)["ok"] && File.ReadAllText(ini).Contains("draw_scale = 70% ; F10"), "save");
        Check(Native(change).ContainsKey("error"), "stale hash");
        change["hash"] = ((System.Collections.Generic.List<Map>)Native(null)["rows"])[0]["hash"];
        change["key"] = "motion_blur";
        change["value"] = "off";
        Check(Native(change).ContainsKey("error"), "missing key");
        Environment.SetEnvironmentVariable("LARP_HARU_F10", "0");
        Check(((System.Collections.Generic.List<Map>)Native(null)["rows"]).Count == 0, "F10 opt-out");
        Console.WriteLine("F10: 109 settings, no ASI, valid edit, rejected invalid/missing/stale writes");
    }

    static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void MigrationTests()
    {
        string fixture = Path.Combine(Path.GetTempPath(), "Haru test source " + Guid.NewGuid().ToString("N"));
        string sourceSaves = Path.Combine(fixture, "saves");
        string blob = Path.Combine(sourceSaves, "SARC0000~abcd", "v1", "0");
        Touch(blob);
        string pipes = Path.Combine(fixture, "cache", "pipelines");
        Touch(Path.Combine(pipes, "example.bin"));
        foreach (string selected in new[] { sourceSaves, pipes })
        {
            var scan = Migration.InspectFolder(selected);
            Check((bool)scan["ok"], "manual migration scan " + selected);
            var candidate = ((System.Collections.Generic.List<Map>)scan["sources"])[0];
            Check((string)candidate[selected == pipes ? "cachePath" : "dataPath"] ==
                (selected == pipes ? Path.GetDirectoryName(pipes) : sourceSaves), "manual folder priority");
        }
        string marker = Path.Combine(Saves.SharedVaultRoot, "saves", "old-marker");
        Touch(marker);
        var migrate = typeof(Migration).GetMethod("CopySavesAuthoritative", BindingFlags.NonPublic | BindingFlags.Static);
        try { migrate.Invoke(null, new object[] { sourceSaves, "" }); throw new Exception("Empty slot accepted"); }
        catch (TargetInvocationException e) { Check(e.InnerException is IOException && File.Exists(marker), "empty slot preserves vault"); }
        File.WriteAllText(blob, "progress");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(blob), "manifest"), "SARC0000");
        string blocked = Path.Combine(Paths.Builds, "blocked", "data", "7952987A", "saves");
        Touch(blocked);
        try { migrate.Invoke(null, new object[] { sourceSaves, "blocked" }); throw new Exception("Blocked destination accepted"); }
        catch (TargetInvocationException e) { Check(e.InnerException is IOException && File.Exists(marker) && File.Exists(blocked), "rollback after second destination failed"); }
        File.Delete(blocked);
        migrate.Invoke(null, new object[] { sourceSaves, "" });
        Check(File.ReadAllText(blob) == "progress" && File.ReadAllText(Path.Combine(Saves.SharedVaultRoot, "saves", "SARC0000~abcd", "v1", "0")) == "progress", "save copied without changing original");
        Check(Directory.GetFiles(Path.Combine(Paths.Root, "saves", "backups"), "old-marker", SearchOption.AllDirectories).Length > 0, "prior vault retained");
        File.WriteAllText(Path.Combine(pipes, "example.bin"), "pipeline");
        var result = Migration.StartMigration(new Map {
            { "sourcePath", Path.GetDirectoryName(pipes) }, { "targetBuildId", "pw-vodka" },
            { "migratePipelines", true }, { "migrateConfigs", false }, { "migrateGamePath", false }
        });
        Check((bool)result["ok"], "pipeline migration accepted");
        for (int attempt = 0; attempt < 300; attempt++)
        {
            System.Threading.Thread.Sleep(50);
            var status = Migration.GetMigrationStatus((string)result["taskId"]);
            Check((bool)status["ok"], status["message"].ToString());
            if ((string)status["phase"] == "done") break;
            Check(attempt < 299, "pipeline migration timeout");
        }
        Check(File.ReadAllText(Path.Combine(Paths.Builds, "pw-vodka", "cache", "pipelines", "example.bin")) == "pipeline", "pipeline destination");
        Check(File.ReadAllText(Path.Combine(Saves.SharedVaultRoot, "saves", "SARC0000~abcd", "v1", "0")) == "progress", "pipeline-only keeps save");
        Console.WriteLine("Migration tests passed");
    }

    static void Run()
    {
        Check(Paths.Root.StartsWith(Path.Combine(Path.GetTempPath(), "Haru test "), StringComparison.OrdinalIgnoreCase), "isolated fixture");
        if (Environment.GetEnvironmentVariable("HARU_MIGRATION_TEST") == "1") { MigrationTests(); return; }
        string bin = Path.Combine(Paths.Root, "External build");
        string exe = Path.Combine(bin, "vodka-custom.exe");
        Touch(exe);
        Touch(Path.Combine(bin, "bindings.ini"));
        Touch(Path.Combine(Paths.Builds, "clancy", "bin", "clancy.exe"));
        Environment.SetEnvironmentVariable("LARP_HARU_AUTO", null);
        Environment.SetEnvironmentVariable("LARP_HARU_VODKA", exe);
        var list = Builds.Installed();
        Check(list.Count == 2 && list.Exists(b => (string)b["id"] == Id && (string)b["exe"] == exe), "external build missing");
        Check(!Json.Bool(Builds.Uninstall(Id, true)["ok"], false) && File.Exists(exe), "protected build");
        Check(!Json.Bool(Builds.Launch(Id, false, "")["ok"], false), "missing title");
        Profile(exe, "NVIDIA GeForce RTX 3060", 12288, "dlss", "2560", false);
        Touch(Path.Combine(bin, "dlss-int8", "dlssg_sm86.dll"));
        Profile(exe, "NVIDIA GeForce RTX 3060", 12288, "dlss", "2560", true);
        Profile(exe, "AMD Radeon RX 7600", 8192, "fsr", "1024", false);
        var hw = Hardware.Report();
        Console.WriteLine("Hardware: {0} / {1} MiB", Json.PathGetRaw(hw, "gpu.name"), Json.PathGetRaw(hw, "gpu.vramMb"));
        NativeSettings();
        Environment.SetEnvironmentVariable("LARP_HARU_VODKA", "0");
        Check(Builds.Installed().Count == 1 && (string)Builds.Installed()[0]["id"] == "clancy", "official catalog");
        var flags=BindingFlags.Static|BindingFlags.NonPublic;
        var action=typeof(Builds).Assembly.GetType("HaruLauncher.Essentials").GetMethod("ActionRequest",flags);
        var record=typeof(Builds).GetMethod("RecordExit",flags);
        foreach(int code in new[]{0,1,0})record.Invoke(null,new object[]{"sample",code});
        var sessions=(Map)typeof(Builds).GetMethod("SessionTotals",flags).Invoke(null,null);
        var stats=(Map)sessions["sample"];
        Check((int)stats["clean"]==2 && (int)stats["total"]==3,"local session totals");
        Console.WriteLine("Session totals: 2 clean exits in 3 runs");
        string plugin=Path.Combine(Paths.Builds,"clancy","bin","shvi","plugins","NativeSettings.asi");
        Touch(plugin);
        foreach(bool enabled in new[]{false,true}){
            var result=(Map)action.Invoke(null,new object[]{new Map{{"action","native"},{"build","clancy"},{"enabled",enabled}}});
            Check((bool)result["ok"] && File.Exists(plugin)==enabled && File.Exists(plugin+".disabled")!=enabled,"native toggle");
        }
        Config.Set("essentials.enabled.retired.native", false);
        string future=Path.Combine(Paths.Builds,"future");
        Touch(Path.Combine(future,"bin","larp.exe"));
        string ini=Path.Combine(future,"data","7952987A","settings.ini");
        Touch(ini);
        File.WriteAllText(ini,"frame_rate = 60\nprivate_key = 1");
        var shared=(Map)typeof(Graphics).GetMethod("ReadShared",flags).Invoke(null,null);
        Check((string)shared["frame_rate"]=="60" && !shared.ContainsKey("private_key"),"shared graphics");
        string mod=Path.Combine(Workspace.ModsLocal,"duplicate");
        Touch(Path.Combine(mod,"first"));
        Touch(Path.Combine(mod+".disabled","second"));
        Check(!(bool)LocalMods.Toggle("duplicate",false)["ok"] && File.Exists(Path.Combine(mod,"first")) && File.Exists(Path.Combine(mod+".disabled","second")),"duplicate preserved");
        Touch(Path.Combine(Workspace.ModsLocal,"HaruMenu.asi","payload","HaruMenu.asi"));
        LiveSync.SyncModsToAllBuilds("test");
        string deployed=Path.Combine(Paths.Builds,"clancy","bin","mods","HaruMenu.asi");
        Check(File.Exists(deployed) && (bool)LocalMods.Toggle("HaruMenu.asi",false)["ok"] && !File.Exists(deployed),"mod live toggle");
        Check((bool)LocalMods.Toggle("HaruMenu.asi",true)["ok"] && File.Exists(deployed),"mod live re-enable");
        Check(!LiveSync.GlobalSettingsSync, "Per-port graphics isolation enabled by default");
        LiveSync.GlobalSettingsSync = true;
        File.WriteAllText(Path.Combine(Paths.Builds,"future","data","7952987A","settings.ini"),"frame_rate = 120\n");
        File.SetLastWriteTimeUtc(Path.Combine(Paths.Builds,"future","data","7952987A","settings.ini"),DateTime.UtcNow.AddSeconds(5));
        LiveSync.Reconcile("test");
        Check(File.ReadAllText(Path.Combine(Paths.Builds,"clancy","data","7952987A","settings.ini")).Contains("frame_rate = 120"),"live settings sync");
        LiveSync.GlobalSettingsSync = false;

        // Regression tests for universal port install, runner selection, and catalog VODKA support
        var isVodka = typeof(Builds).GetMethod("IsVodkaBuild", flags);
        Check(!(bool)isVodka.Invoke(null, new object[] { "clancy" }), "clancy is not vodka");
        string probeDir = Path.Combine(Paths.Cache, "probe-exe");
        Touch(Path.Combine(probeDir, "vodka-launcher.exe"));
        File.WriteAllBytes(Path.Combine(probeDir, "vodka-launcher.exe"), new byte[4096]);
        Touch(Path.Combine(probeDir, "vodka.exe"));
        File.WriteAllBytes(Path.Combine(probeDir, "vodka.exe"), new byte[1024]);
        Check(Path.GetFileName(Optimizer.FindExecutableInDirectory(probeDir)).Equals("vodka.exe", StringComparison.OrdinalIgnoreCase), "runner preferred over launcher helper");

        string srcOnlyDir = Path.Combine(Paths.Cache, "src-only-pkg");
        Touch(Path.Combine(srcOnlyDir, "vodka-main", "Cargo.toml"));
        string srcZip = Path.Combine(Paths.Cache, "src-only.zip");
        if (File.Exists(srcZip)) File.Delete(srcZip);
        System.IO.Compression.ZipFile.CreateFromDirectory(srcOnlyDir, srcZip);
        var badInstall = Builds.Install("broken-src", "Broken Source", srcZip, "", "", "v0.1.0", "");
        Check(!Json.Bool(badInstall["ok"], false), "source-only zip rejected");

        string rootPkgDir = Path.Combine(Paths.Cache, "root-win64-pkg");
        Touch(Path.Combine(rootPkgDir, "vodka-launcher.exe"));
        Touch(Path.Combine(rootPkgDir, "vodka.exe"));
        Touch(Path.Combine(rootPkgDir, "shader-replace", "test.dxil"));
        string winZip = Path.Combine(Paths.Cache, "vodka-win64-test.zip");
        if (File.Exists(winZip)) File.Delete(winZip);
        System.IO.Compression.ZipFile.CreateFromDirectory(rootPkgDir, winZip);
        var goodInstall = Builds.Install("vodka-0-6-3", "vodka 0.6.3", winZip, "https://github.com/skuza-oss/vodka", "https://github.com/skuza-oss/vodka", "v0.7.0", "");
        Check(Json.Bool(goodInstall["ok"], false), "root-level release zip installed");
        Check(File.Exists(Path.Combine(Paths.Builds, "vodka-0-6-3", "bin", "vodka.exe")), "normalized into bin/vodka.exe");
        Check((bool)isVodka.Invoke(null, new object[] { "vodka-0-6-3" }), "installed vodka-0-6-3 recognized by IsVodkaBuild");
        var vodkaInstalled = Builds.Installed().Find(b => (string)b["id"] == "vodka-0-6-3");
        Check(vodkaInstalled != null && (bool)vodkaInstalled["exeExists"] && (bool)vodkaInstalled["saveTransfer"], "catalog vodka playable & saveTransfer enabled");
        Environment.SetEnvironmentVariable("LARP_HARU_F10", null);
        var vodkaF10 = (Map)typeof(Builds).Assembly.GetType("HaruLauncher.Essentials")
            .GetMethod("Native", flags)
            .Invoke(null, new object[] { "vodka-0-6-3", null });
        Check((string)((Map)vodkaF10["state"])["edition"] == "f10", "catalog vodka F10 native schema");

        var cfgVodka = typeof(Builds).GetMethod("ConfigureVodkaForProfile", flags);
        var catPsi = new ProcessStartInfo(Path.Combine(Paths.Builds, "vodka-0-6-3", "bin", "vodka.exe")) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { catPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } } }, Path.Combine(Paths.Builds, "vodka-0-6-3") });
        Check(catPsi.EnvironmentVariables["LARP_DATA_DIR"] == Path.Combine(Paths.Builds, "vodka-0-6-3", "data") &&
              catPsi.EnvironmentVariables["LARP_CACHE_DIR"] == Path.Combine(Paths.Builds, "vodka-0-6-3", "cache") &&
              catPsi.EnvironmentVariables["LARP_SHADER_REPLACE"] == Path.Combine(Paths.Builds, "vodka-0-6-3", "bin", "shader-replace") &&
              catPsi.EnvironmentVariables["LARP_UPSCALER"] == null &&
              catPsi.EnvironmentVariables["LARP_UPSCALER_SCALE"] == null &&
              catPsi.EnvironmentVariables["LARP_KEPT_MIPS_MB"] == null &&
              catPsi.EnvironmentVariables["LARP_DRIVER_CACHE_TRIM"] == null &&
              catPsi.EnvironmentVariables["LARP_ARENA_KEEP"] == null &&
              catPsi.EnvironmentVariables["LARP_THIN_THREADS"] == null, "stock catalog vodka stays clean without overriding settings.ini or injecting fork flags");

        string vBinDir = Path.Combine(Paths.Builds, "vodka-0-6-3", "bin");
        Touch(Path.Combine(vBinDir, "streamline", "sl.interposer.dll"));
        Touch(Path.Combine(vBinDir, "mfg", "MFGUnlocker.dll"));
        var rtxCatPsi = new ProcessStartInfo(Path.Combine(vBinDir, "vodka.exe")) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { rtxCatPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } } }, Path.Combine(Paths.Builds, "vodka-0-6-3") });
        Check(rtxCatPsi.EnvironmentVariables["LARP_STREAMLINE_DIR"] == Path.Combine(vBinDir, "streamline") &&
              rtxCatPsi.EnvironmentVariables["LARP_MFG_UNLOCKER"] == null &&
              rtxCatPsi.EnvironmentVariables["LARP_UPSCALER"] == null, "stock catalog vodka RTX wires Streamline and does not auto-inject MFGUnlocker");

        string vodkaIniPath = Path.Combine(Paths.Builds, "vodka-0-6-3", "data", "7952987A", "settings.ini");
        Touch(vodkaIniPath);
        File.WriteAllText(vodkaIniPath, "mfg_unlocker = on\r\n");
        var mfgOnPsi = new ProcessStartInfo(Path.Combine(vBinDir, "vodka.exe")) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { mfgOnPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } } }, Path.Combine(Paths.Builds, "vodka-0-6-3") });
        Check(mfgOnPsi.EnvironmentVariables["LARP_MFG_UNLOCKER"] == Path.Combine(vBinDir, "mfg", "MFGUnlocker.dll"), "stock catalog vodka injects MFGUnlocker when opted-in via settings.ini");
        File.Delete(vodkaIniPath);

        // Regression tests for PipelineProcess.Protocol & Optimizer.PipelineLine (VODKA + prepare-shaders)
        Type ppType = typeof(Builds).Assembly.GetType("HaruLauncher.PipelineProcess");
        MethodInfo protoMethod = ppType.GetMethod("Protocol", flags, null, new Type[] { typeof(string), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() }, null);
        string fakeVodka = Path.Combine(Paths.Cache, "fake-vodka.exe");
        Touch(fakeVodka);
        File.WriteAllText(fakeVodka, "LARP_PRELOAD ... every queued pipeline was made ... prepare-shaders");
        object[] pArgs = new object[] { fakeVodka, false, false };
        string proto = (string)protoMethod.Invoke(null, pArgs);
        Check(proto == "LARP_" && !(bool)pArgs[1] && (bool)pArgs[2], "PipelineProcess.Protocol detects VODKA");

        string fakePrepOnly = Path.Combine(Paths.Cache, "fake-prepare.exe");
        Touch(fakePrepOnly);
        File.WriteAllText(fakePrepOnly, "binary with prepare-shaders cli");
        object[] pArgs2 = new object[] { fakePrepOnly, false, false };
        string proto2 = (string)protoMethod.Invoke(null, pArgs2);
        Check(proto2 == "PREPARE_" && (bool)pArgs2[1] && (bool)pArgs2[2], "PipelineProcess.Protocol detects PREPARE_");

        MethodInfo pipeLine = typeof(Optimizer).GetMethod("PipelineLine", flags);
        pipeLine.Invoke(null, new object[] { "INFO larp_gpu::cardmem: pipelines=75194" });
        pipeLine.Invoke(null, new object[] { "INFO larp_gpu::host: 40.0 fps, (3989 being made)" });
        Map ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 79183 && (int)ws["pending"] == 3989, "VODKA pipeline progress parsed");
        pipeLine.Invoke(null, new object[] { "every queued pipeline was made" });
        ws = Optimizer.WarmupState();
        Check((int)ws["pending"] == 0, "VODKA completion marker sets pending=0");

        pipeLine.Invoke(null, new object[] { "scanning for shaders (files scanned: 10, unique shaders: 18936, processed: 5000)" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 18936 && (int)ws["pending"] == 13936, "prepare-shaders scan progress parsed");
        pipeLine.Invoke(null, new object[] { "PROGRESS 896/18871" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 18871 && (int)ws["pending"] == 17975 && (string)ws["status"] == "compilando", "prepare-shaders PROGRESS X/Y parsed");
        pipeLine.Invoke(null, new object[] { "prepared     18936/18936 shaders (18000 cached, 936 newly translated, 500 pipelines, 0 skipped)" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 18936 && (int)ws["pending"] == 0 && (string)ws["status"] == "finalizando", "prepare-shaders completion parsed");

        // Regression test for ANSI SGR sequences in real vodka.exe logs + startup queue drained completion
        pipeLine.Invoke(null, new object[] { "\x1b[2m2026-12-13T16:19:08Z\x1b[0m INFO pipelines: those of the title's creations in earlier runs are queued \x1b[3mlisted\x1b[0m\x1b[2m=\x1b[0m83487 \x1b[3mqueued\x1b[0m\x1b[2m=\x1b[0m83487" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 83487 && (int)ws["pending"] == 83487, "ANSI queued=83487 parsed cleanly");
        pipeLine.Invoke(null, new object[] { "INFO larp_gpu::host: 38.4 fps, (31584 being made)" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 83487 && (int)ws["pending"] == 31584, "being made does not overwrite larger queued=83487");
        pipeLine.Invoke(null, new object[] { "INFO larp_gpu::pipeline::make: pipelines: startup queue drained, switching to steady workers \x1b[3mmade\x1b[0m\x1b[2m=\x1b[0m83487" });
        ws = Optimizer.WarmupState();
        Check((int)ws["queued"] == 83487 && (int)ws["pending"] == 0, "startup queue drained marks pending=0");

        // Regression test for updated 3% post-prologue save preset ("Tá nervoso? Vai pescar")
        var presets = Saves.Presets();
        var prologo = presets.Find(p => Json.Str(Json.Opt(p, "id"), "") == "prologo");
        Check(prologo != null && Json.Bool(Json.Opt(prologo, "availableLocal"), false), "prologo preset available locally");
        Check(Json.Int(Json.Opt(prologo, "percent"), -1) == 3, "prologo preset parses 3%");
        Check(Json.Str(Json.Opt(prologo, "mission"), "") == "Tá nervoso? Vai pescar", "prologo preset parses exact mission title");

        var applyRes = Saves.ApplyPreset("prologo");
        Check(Json.Bool(Json.Opt(applyRes, "ok"), false), "prologo preset applies cleanly");

        var summary = Saves.LatestSaveSummary();
        Check(Json.Bool(Json.Opt(summary, "hasSave"), false), "LatestSaveSummary detects applied save");
        Check(Json.Int(Json.Opt(summary, "percent"), -1) == 3, "LatestSaveSummary parses 3%");
        Check(Json.Str(Json.Opt(summary, "mission"), "") == "Tá nervoso? Vai pescar", "LatestSaveSummary parses exact mission title");

        foreach (string bid in new[] { "vodka-0-6-3", "clancy" })
        {
            string bSaves = Path.Combine(Paths.Builds, bid, "data", "7952987A", "saves", "0009000000000001", "00000000-0000-0000-0000-00007952987a");
            Check(File.Exists(Path.Combine(bSaves, "SARC0000~f3a9b4e1a0576c96", "v1", "0")), bid + " has manual post-prologue slot SARC0000");
            Check(File.Exists(Path.Combine(bSaves, "SARC0015~f3ad35e1a05a7da0", "v3", "0")), bid + " has auto post-prologue slot SARC0015");
        }

        var prologoReforma = presets.Find(p => Json.Str(Json.Opt(p, "id"), "") == "prologo-reforma-casa");
        Check(prologoReforma != null && Json.Bool(Json.Opt(prologoReforma, "availableLocal"), false), "prologo-reforma-casa preset available locally");
        Check(Json.Int(Json.Opt(prologoReforma, "percent"), -1) == 3, "prologo-reforma-casa preset parses 3%");
        var applyReformaRes = Saves.ApplyPreset("prologo-reforma-casa");
        Check(Json.Bool(Json.Opt(applyReformaRes, "ok"), false), "prologo-reforma-casa preset applies cleanly");
        var reformaSummary = Saves.LatestSaveSummary();
        Check(Json.Bool(Json.Opt(reformaSummary, "hasSave"), false) && Json.Int(Json.Opt(reformaSummary, "percent"), -1) == 3, "LatestSaveSummary detects prologo-reforma-casa");
        foreach (string bid in new[] { "vodka-0-6-3", "clancy" })
        {
            string bSaves = Path.Combine(Paths.Builds, bid, "data", "7952987A", "saves", "0009000000000001", "00000000-0000-0000-0000-00007952987a");
            Check(File.Exists(Path.Combine(bSaves, "SARC0000~f3a9b4e1a0576c96", "v2", "0")), bid + " has prologo-reforma-casa manual slot SARC0000 v2");
            Check(File.Exists(Path.Combine(bSaves, "SARC0015~f3ad35e1a05a7da0", "v41", "0")), bid + " has prologo-reforma-casa auto slot SARC0015 v41");
        }

        // Regression tests for Smart Session Optimizer, Per-Port Isolation & Native DXGI Budget
        Check(!LiveSync.GlobalSettingsSync, "Per-port graphics isolation enabled by default");
        Check(Optimizer.IsAutoEnabled && Optimizer.Mode == "smart", "Optimizer auto anti-lag enabled with smart default");
        string forkBinDir = Path.Combine(Paths.Builds, "fork-test", "bin");
        string forkExePath = Path.Combine(forkBinDir, "larp.exe");
        Touch(forkExePath);
        var fork16Psi = new ProcessStartInfo(forkExePath) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { fork16Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 16384 } } } }, Path.Combine(Paths.Builds, "fork-test") });
        Check(fork16Psi.EnvironmentVariables["LARP_KEPT_MIPS_MB"] == "512" &&
              fork16Psi.EnvironmentVariables["LARP_DRIVER_CACHE_TRIM"] == "0" &&
              fork16Psi.EnvironmentVariables["LARP_ARENA_KEEP"] == "0" &&
              fork16Psi.EnvironmentVariables["LARP_BG_ECORES"] == "1" &&
              fork16Psi.EnvironmentVariables["LARP_DSTORAGE_CACHE_GB"] == "12", "non-stock fork 8GB RX 7600 16GB RAM anti-lag & VRAM env vars");
        var fork32Psi = new ProcessStartInfo(forkExePath) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { fork32Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, Path.Combine(Paths.Builds, "fork-test") });
        var forkRtxPsi = new ProcessStartInfo(forkExePath) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { forkRtxPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, Path.Combine(Paths.Builds, "fork-test") });
        Check(fork32Psi.EnvironmentVariables["LARP_ARENA_KEEP"] == "128" &&
              fork32Psi.EnvironmentVariables["LARP_DRIVER_CACHE_TRIM"] == "0" &&
              forkRtxPsi.EnvironmentVariables["LARP_DRIVER_CACHE_TRIM"] == "1", "32GB RAM keeps 128MB arena & DXCache trim stays NVIDIA-only");

        string fakeBudgetExe = Path.Combine(Paths.Cache, "fake-budget-runner.exe");
        Touch(fakeBudgetExe);
        File.WriteAllText(fakeBudgetExe, "usage: --card-budget <MB> --stream-budget <MB>");
        string smart8GbAmdArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-s", new Map { { "gpu", new Map { { "vendor", "amd" }, { "vramMb", 8192 } } } });
        string smart8GbNvArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-s", new Map { { "gpu", new Map { { "vendor", "nvidia" }, { "vramMb", 8192 } } } });
        Check(smart8GbAmdArgs == "" && smart8GbNvArgs == "",
              "Smart mode lets 8GB AMD & NVIDIA GPUs use native DXGI local budget without hard --card-budget cut");
        string smart16GbArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-x", new Map { { "gpu", new Map { { "vramMb", 16384 } } } });
        Check(smart16GbArgs == "", "Smart mode leaves 16GB+ GPUs uncapped");
        string budget6GbArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-s", new Map { { "gpu", new Map { { "vramMb", 6144 } } } });
        Check(budget6GbArgs.Contains("--card-budget 5244") && budget6GbArgs.Contains("--stream-budget 1600"), "VRAM Guard emits --card-budget 5244 and --stream-budget 1600 on <= 6 GB GPUs");
        string noDupArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--card-budget 5000 --stream-budget 1200", new Map { { "gpu", new Map { { "vramMb", 6144 } } } });
        Check(noDupArgs == "", "VRAM Guard does not duplicate user budget args");
        Optimizer.SetMode("aggressive");
        try
        {
            string agg8GbAmdArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-s", new Map { { "gpu", new Map { { "vendor", "amd" }, { "vramMb", 8192 } } } });
            string agg8GbNvArgs = Optimizer.BuildLaunchBudgetArgs(fakeBudgetExe, "--console series-s", new Map { { "gpu", new Map { { "vendor", "nvidia" }, { "vramMb", 8192 } } } });
            Check(agg8GbAmdArgs == agg8GbNvArgs && agg8GbAmdArgs.Contains("--card-budget 7242") && agg8GbAmdArgs.Contains("--stream-budget 2800"),
                  "Aggressive mode applies symmetric 8GB VRAM Guard (--card-budget 7242 --stream-budget 2800) on AMD and NVIDIA");
        }
        finally { Optimizer.SetMode("smart"); }

        var trimRes = Optimizer.TrimRam(true, true);
        Check(Json.Bool(Json.Opt(trimRes, "ok"), false) &&
              Json.Bool(Json.Opt(trimRes, "discordSafe"), false) &&
              Json.Int(Json.Opt(trimRes, "reclaimedMb"), -1) >= 0 &&
              Json.Int(Json.Opt(trimRes, "availableBeforeMb"), 0) > 0 &&
              Json.Int(Json.Opt(trimRes, "availableAfterMb"), 0) > 0, "Multi-stage TrimRam runs cleanly with Discord protected");

        string tempFile = Path.Combine(Paths.Builds, "vodka-0-6-3", "data", "7952987A", "temp", "telemetrycache.dat");
        string protectedPipeline = Path.Combine(Paths.Builds, "vodka-0-6-3", "cache", "pipelines", "created-pipelines.bin");
        Touch(tempFile);
        File.WriteAllBytes(tempFile, new byte[4096]);
        Touch(protectedPipeline);
        File.WriteAllBytes(protectedPipeline, new byte[128]);
        var cleanRes = Optimizer.CleanTempCaches(false);
        Check(Json.Bool(Json.Opt(cleanRes, "ok"), false) &&
              Json.Bool(Json.Opt(cleanRes, "preservedPipelines"), false) &&
              !File.Exists(tempFile) && File.Exists(protectedPipeline), "CleanTempCaches removes telemetry/temp while preserving compiled pipelines");

        // Regression test 1: Section-aware MergeIniPairsIntoFile on Clancy [picture]/[untested]/[layer]
        string clancyIniTest = Path.Combine(Paths.Cache, "clancy-section-test.ini");
        File.WriteAllText(clancyIniTest, "; CLANCY_RESOLUTION\n[picture]\nvsync = default\n[untested]\nlighting_quality = medium\n[layer]\nkeep_graphics_pipelines = default\nresolution = 1280x720\n");
        var iniIncoming = new System.Collections.Generic.Dictionary<string, string>();
        iniIncoming["resolution"] = "1920x1080";
        iniIncoming["display_mode"] = "borderless";
        iniIncoming["draw_scale"] = "95%";
        iniIncoming["ambient_test"] = "high";
        LiveSync.MergeIniPairsIntoFile(clancyIniTest, iniIncoming, true);
        string mergedText = File.ReadAllText(clancyIniTest);
        int idxPicRes = mergedText.IndexOf("resolution = 1920x1080");
        int idxUntested = mergedText.IndexOf("[untested]");
        int idxLayer = mergedText.IndexOf("[layer]");
        int idxAmbient = mergedText.IndexOf("ambient_test = high");
        Check(idxPicRes > 0 && idxPicRes < idxUntested, "Picture key inserted before [untested]");
        Check(mergedText.Contains("borderless = on") && !mergedText.Contains("display_mode") && !mergedText.Contains("draw_scale"), "Clancy alias display_mode->borderless & vodka-only keys skipped");
        Check(idxAmbient > idxUntested && idxAmbient < idxLayer, "Untested key inserted before [layer]");
        Check(mergedText.IndexOf("resolution = 1280x720") < 0 && mergedText.LastIndexOf("resolution =") < idxLayer, "No stray graphics keys left under [layer]");

        // Regression test 2: Structured GTM Host payload preserves GTM/plugins/GTM_PC.asi hierarchy
        string gtmModDir = Path.Combine(Workspace.ModsCatalog, "grand-theft-menu-gtm");
        Touch(Path.Combine(gtmModDir, "payload", "payload", "GTM_Host.dll"));
        Touch(Path.Combine(gtmModDir, "payload", "payload", "GTM", "plugins", "GTM_PC.asi"));
        Touch(Path.Combine(Paths.Builds, "clancy", "bin", "mods", "GTM_PC.asi"));
        Touch(Path.Combine(Paths.Builds, "clancy", "bin", "shvi", "ScriptHookVI.dll"));
        Touch(Path.Combine(Paths.Builds, "clancy", "mods", "GTM", "plugins", "GTM_PC.asi"));
        LiveSync.SyncModsToAllBuilds("test-gtm");
        string clBin = Path.Combine(Paths.Builds, "clancy", "bin");
        Check(File.Exists(Path.Combine(clBin, "mods", "GTM_Host.dll")) &&
              File.Exists(Path.Combine(clBin, "mods", "GTM", "plugins", "GTM_PC.asi")) &&
              !File.Exists(Path.Combine(clBin, "mods", "GTM_PC.asi")) &&
              !Directory.Exists(Path.Combine(clBin, "shvi")) &&
              !Directory.Exists(Path.Combine(Paths.Builds, "clancy", "mods", "GTM")), "Structured GTM deployed & legacy/duplicate folders cleaned");

        // Regression test 3: VISE 0.7.1 runtime, deadlocking native shield, unwanted hook cleanup, default toggles & Discord Rich Presence
        Check(Essentials.IsModEnabled("rpc") && Essentials.IsModEnabled("crash") &&
              !Essentials.IsModEnabled("keys") && !Essentials.IsModEnabled("icons") &&
              !Essentials.IsModEnabled("native") && !Essentials.IsModEnabled("hook"),
              "rpc and crash default enabled while conflicting defaults (keys/icons/native/hook) are retired");
        Touch(Path.Combine(clBin, "clancy.exe"));
        Touch(Path.Combine(clBin, "vise_core.dll"));
        Touch(Path.Combine(clBin, "xinput1_4.dll"));
        Touch(Path.Combine(clBin, "ViceHook.dll"));
        File.WriteAllText(Path.Combine(clBin, "vise-bundle.json"), "{\"version\":\"0.7.1\"}");
        Touch(Path.Combine(clBin, "plugins", "vise-luau.asi"));
        Touch(Path.Combine(clBin, "plugins", "vise-menu.asi"));
        Touch(Path.Combine(clBin, "plugins", "vise-vfs.asi"));
        Touch(Path.Combine(clBin, "scripts", "lib", "prompt_helpers.luau"));
        string natMapPath = Path.Combine(clBin, "profiles", "natives.1.0.2.1.json");
        Touch(natMapPath);
        File.WriteAllText(natMapPath,
            "{\"schema\":\"vise.native_map.v1\",\"build\":\"1.0.2.1\",\"natives\":[" +
            "{\"hash\":\"0x0D0FF113D58B1E2A\",\"name\":\"TASK::IS_PED_GETTING_UP\",\"rva\":\"0x044C0660\"}," +
            "{\"hash\":\"0xD91829BF21492ADE\",\"name\":\"TASK::IS_PED_IN_WRITHE\",\"rva\":\"0x044C06E0\"}," +
            "{\"hash\":\"0x1C090F3BAF70AFAC\",\"name\":\"TASK::_IS_PED_LOOKING_AT_COORD\",\"rva\":\"0x044C0760\"}]}");
        string rpcLuauPath = Path.Combine(clBin, "scripts", "discord_rpc.luau");
        if (File.Exists(rpcLuauPath)) File.Delete(rpcLuauPath);
        Essentials.EnsureViseRuntime(clBin);
        string sanitizedMap = File.ReadAllText(natMapPath);
        var sanitizedDoc = Json.Obj(Json.Parse(sanitizedMap));
        Check(!File.Exists(Path.Combine(clBin, "plugins", "vise-menu.asi")) &&
              !File.Exists(Path.Combine(clBin, "plugins", "vise-vfs.asi")) &&
              File.Exists(Path.Combine(clBin, "plugins", "vise-luau.asi")) &&
              File.Exists(Path.Combine(clBin, "ViceHook.dll")) &&
              File.ReadAllText(Path.Combine(clBin, "vise.ini")).Contains("enable_luau_watch = false") &&
              sanitizedDoc.Count > 0 &&
              !sanitizedMap.Contains("0xD91829BF21492ADE") &&
              sanitizedMap.Contains("0x0D0FF113D58B1E2A") &&
              sanitizedMap.Contains("0x1C090F3BAF70AFAC") &&
              !Essentials.SanitizeViseNativeMap(clBin),
              "EnsureViseRuntime strips unwanted hooks, shields deadlocking native 0xD91829BF21492ADE, disables 40Hz luau disk watch when no top-level scripts exist, and keeps VISE 0.7.1 + ViceHook");

        string cachedRpcZip = Path.Combine(Paths.Cache, "gta6-discord-rpc-windows-x64.zip");
        if (File.Exists(cachedRpcZip))
        {
            string rpcPath = Essentials.PrepareDiscordRpcForLaunch("clancy", clBin);
            Check(File.Exists(rpcPath) &&
                  File.Exists(Path.Combine(clBin, "scripts", "discord_rpc.luau")) &&
                  File.ReadAllText(Path.Combine(Paths.Root, "tools", "discord-rpc", "config.json")).Contains("clancy.exe"),
                  "PrepareDiscordRpcForLaunch deploys discord_rpc.luau, gta6_rpc.exe & clancy config.json");
        }

        // Regression test 4: PortWatch Power Pack (ViceCrash, PcReadiness, Conflict Shield & Crash Doctor)
        Check(Essentials.IsModEnabled("crash"),
              "crash defaults ON");
        Check(Optimizer.PcReadiness(hw).Count >= 5, "PcReadiness returns >= 5 hardware/system checks");
        var cleanConflicts = Optimizer.ScanModConflicts("clancy");
        Check(cleanConflicts.ContainsKey("ok") && cleanConflicts["issues"] is System.Collections.Generic.List<Map>, "ScanModConflicts returns structured payload");
        string fakeDxgiMod1 = Path.Combine(Workspace.ModsLocal, "dxgi-conflict-test-1");
        string fakeDxgiMod2 = Path.Combine(Workspace.ModsLocal, "dxgi-conflict-test-2");
        Touch(Path.Combine(fakeDxgiMod1, "payload", "dxgi.dll"));
        Touch(Path.Combine(fakeDxgiMod2, "payload", "dxgi.dll"));
        var dxgiConflict = Optimizer.ScanModConflicts("clancy");
        Directory.Delete(fakeDxgiMod1, true);
        Directory.Delete(fakeDxgiMod2, true);
        Check(!Json.Bool(Json.Opt(dxgiConflict, "ok"), true), "ScanModConflicts detects multiple dxgi.dll mods conflicting");
        Check(Optimizer.DiagnoseExitCode(-1073741819).Contains("0xC0000005"), "DiagnoseExitCode explains Access Violation");
        Check(Optimizer.DiagnoseExitCode(-1073741571).Contains("0xC00000FD"), "DiagnoseExitCode explains Stack Overflow");

        // Regression test 5: Atomic zero-trace build uninstall with async progress + read-only file cleanup
        string ghostId = "uninstall-ghost-test";
        string ghostDir = Path.Combine(Paths.Builds, ghostId);
        string roFile = Path.Combine(ghostDir, "cache", "ro.dat");
        Touch(roFile);
        File.WriteAllBytes(roFile, new byte[2048]);
        File.SetAttributes(roFile, FileAttributes.ReadOnly);
        Touch(Path.Combine(ghostDir, "build.json"));
        File.WriteAllText(Path.Combine(ghostDir, "build.json"), "{\"name\":\"Ghost Build\",\"version\":\"1.0\"}");
        string ghostZip = Path.Combine(Paths.Cache, "build-" + ghostId + ".zip");
        Touch(ghostZip);
        record.Invoke(null, new object[] { ghostId, 0 });
        LiveSync.SyncModsToAllBuilds("pre-uninstall-test");
        var uRes = Builds.StartUninstall(ghostId, true);
        Check(Json.Bool(Json.Opt(uRes, "ok"), false), "StartUninstall begins cleanly");
        string uJobId = Json.Str(Json.Opt(uRes, "jobId"), "");
        for (int wait = 0; wait < 50 && !Json.Bool(Json.Opt(uRes, "done"), false); wait++)
        {
            System.Threading.Thread.Sleep(50);
            uRes = Builds.UninstallStatus(uJobId);
        }
        Check(Json.Bool(Json.Opt(uRes, "done"), false) &&
              Json.Bool(Json.Opt(uRes, "ok"), false) &&
              Json.Int(Json.Opt(uRes, "percent"), 0) == 100 &&
              !Directory.Exists(ghostDir) &&
              !File.Exists(ghostZip) &&
              !Builds.Installed().Exists(b => (string)b["id"] == ghostId),
              "Zero-trace async uninstall removes read-only files, cache zips, and build registry cleanly");

        // Regression test 6: Whiskey Hybrid v4 PGO detection, runner priority & GPU env vars
        string whProbe = Path.Combine(Paths.Cache, "whiskey-probe");
        Touch(Path.Combine(whProbe, "whiskey-hybrid-compat.exe"));
        Touch(Path.Combine(whProbe, "whiskey-hybrid.exe"));
        Touch(Path.Combine(whProbe, "whiskey-shader-replace", "test.dxil"));
        Check(Path.GetFileName(Optimizer.FindExecutableInDirectory(whProbe)).Equals("whiskey-hybrid.exe", StringComparison.OrdinalIgnoreCase),
              "whiskey-hybrid.exe preferred over whiskey-hybrid-compat.exe");
        var isWhiskey = typeof(Builds).GetMethod("IsWhiskeyHybridBuild", flags);
        Check((bool)isWhiskey.Invoke(null, new object[] { "whiskey-hybrid", Path.Combine(whProbe, "whiskey-hybrid.exe") }),
              "IsWhiskeyHybridBuild recognizes whiskey-hybrid");
        var cfgWhiskey = typeof(Builds).GetMethod("ConfigureWhiskeyHybrid", flags);
        var whProfile = Path.Combine(Paths.Builds, "whiskey-hybrid");
        var whAmdPsi = new ProcessStartInfo(Path.Combine(whProbe, "whiskey-hybrid.exe")) { UseShellExecute = false };
        cfgWhiskey.Invoke(null, new object[] { whAmdPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, whProfile });
        Check(whAmdPsi.EnvironmentVariables["LARP_SHADER_REPLACE"] == Path.Combine(whProbe, "whiskey-shader-replace") &&
              whAmdPsi.EnvironmentVariables["LARP_VRS"] == "0" &&
              whAmdPsi.EnvironmentVariables["LARP_WC_NT_STORES"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_UPSCALER"] == "fsr" &&
              whAmdPsi.EnvironmentVariables["LARP_KEPT_MIPS_MB"] == "192" &&
              whAmdPsi.EnvironmentVariables["LARP_TEX_BLOCK_MB"] == "16" &&
              whAmdPsi.EnvironmentVariables["LARP_RT_POSITIONS_MB"] == "128" &&
              whAmdPsi.EnvironmentVariables["LARP_DSTORAGE_CACHE_GB"] == "12" &&
              whAmdPsi.EnvironmentVariables["LARP_DSTORAGE_STAGING_MB"] == "32" &&
              whAmdPsi.EnvironmentVariables["LARP_KEEP_DRAWN_PIPELINES"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_LAZY_COMPUTE"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_PIPELINE_BANNER"] == "startup" &&
              whAmdPsi.EnvironmentVariables["LARP_HIDE_PIPELINE_BANNER"] == null &&
              whAmdPsi.EnvironmentVariables["LARP_DRIVER_CACHE_TRIM"] == "0" &&
              whAmdPsi.EnvironmentVariables["LARP_SUBRENDER_WORKERS"] == "5" &&
              whAmdPsi.EnvironmentVariables["LARP_ALIAS_SHARE"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_RESIDENCY_ALIAS_POOL"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_ARENA_KEEP"] == "0" &&
              whAmdPsi.EnvironmentVariables["LARP_UPLOAD_HEAP_RETAIN"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_SHADOW_SLABS"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_COMPACT_TEXTURES"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_OPT_VIEW_MIRROR"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_SUBMIT_SPIN"] == "0" &&
              whAmdPsi.EnvironmentVariables["LARP_RT"] == null &&
              whAmdPsi.EnvironmentVariables["LARP_DROP_UNBUILT_RT"] == null &&
              whAmdPsi.EnvironmentVariables["LARP_THIN_PRIORITY"] == "above_normal" &&
              whAmdPsi.EnvironmentVariables["LARP_THIN_EARLY_PRIORITY"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_DSTORAGE_WORKERS"] == Math.Min(4, Math.Max(2, Math.Max(4, Environment.ProcessorCount) / 3)).ToString(System.Globalization.CultureInfo.InvariantCulture) &&
              whAmdPsi.EnvironmentVariables["LARP_TITLE_PRIORITY_MAX"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_THIN_THREADS"] == (Math.Max(4, Environment.ProcessorCount) <= 8 ? "3" : Math.Min(6, Math.Max(4, Math.Max(4, Environment.ProcessorCount) / 2)).ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
              whAmdPsi.EnvironmentVariables["LARP_CLASSIFIER_UINT"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_SHADOW_SPLIT_MATH"] == "1" &&
              whAmdPsi.EnvironmentVariables["LARP_SHADER_OPT"] == "15615",
              "ConfigureWhiskeyHybrid AMD 8GB keeps HW RT enabled, fixes AMD tiled shadows, applies VRAM savers & uses non-starving 6-core thread scaling");
        var whRtxPsi = new ProcessStartInfo(Path.Combine(whProbe, "whiskey-hybrid.exe")) { UseShellExecute = false };
        cfgWhiskey.Invoke(null, new object[] { whRtxPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } } }, whProfile });
        Check(whRtxPsi.EnvironmentVariables["LARP_THROTTLE_NV_COMPILER"] == "1" &&
              whRtxPsi.EnvironmentVariables["LARP_UPSCALER"] == "dlss" &&
              whRtxPsi.EnvironmentVariables["LARP_KEPT_MIPS_MB"] == "4096" &&
              whRtxPsi.EnvironmentVariables["LARP_CLASSIFIER_UINT"] == null &&
              whRtxPsi.EnvironmentVariables["LARP_SHADOW_SPLIT_MATH"] == null &&
              whRtxPsi.EnvironmentVariables["LARP_SHADER_OPT"] == null,
              "ConfigureWhiskeyHybrid RTX 12GB applies NV throttle, DLSS & 4096MB kept mips without AMD shadow workarounds");

        // Regression test 7: TrueKeys vs LARP_MNK conflict guard + Texture-First Surgical Equilibrio preset
        string fakeGameDir = Path.Combine(Paths.Cache, "fake-tk-game");
        Touch(Path.Combine(fakeGameDir, "truekeys.ini"));
        File.WriteAllText(Path.Combine(fakeGameDir, "truekeys.ini"), "[options]\r\nvodka = off\r\n");
        Touch(Path.Combine(fakeGameDir, "amd_fidelityfx_loader_xbox_original.dll"));
        var syncTkOpt = typeof(Builds).GetMethod("SyncTrueKeysVodkaOption", flags);
        syncTkOpt.Invoke(null, new object[] { fakeGameDir, true });
        Check(File.ReadAllText(Path.Combine(fakeGameDir, "truekeys.ini")).Contains("vodka = on"), "SyncTrueKeysVodkaOption switches vodka = on for VODKA/Whiskey");
        syncTkOpt.Invoke(null, new object[] { fakeGameDir, false });
        Check(File.ReadAllText(Path.Combine(fakeGameDir, "truekeys.ini")).Contains("vodka = off"), "SyncTrueKeysVodkaOption switches vodka = off for Clancy");
        string whBindings = Path.Combine(whProbe, "bindings.ini");
        File.WriteAllText(whBindings, "# test bindings\r\nSensitivity = 0.135\r\n");
        var guardMethod = typeof(Builds).GetMethod("ApplyVodkaInputConflictGuard", flags);
        var tkPsi = new ProcessStartInfo(Path.Combine(whProbe, "whiskey-hybrid.exe")) { UseShellExecute = false };
        tkPsi.EnvironmentVariables["LARP_MNK"] = "1";
        tkPsi.EnvironmentVariables["LARP_MNK_BINDINGS"] = whBindings;
        guardMethod.Invoke(null, new object[] { tkPsi.EnvironmentVariables, whProbe, fakeGameDir });
        Check(tkPsi.EnvironmentVariables["LARP_MOUSE_RAW_THREAD"] == "0" &&
              tkPsi.EnvironmentVariables["LARP_MNK"] == "0" &&
              tkPsi.EnvironmentVariables["LARP_MNK_BINDINGS"] == null &&
              File.ReadAllText(whBindings).Contains("Enabled = 0"),
              "TrueKeys guard disables LARP_MNK and writes Enabled = 0 into bindings.ini");

        var applyPresetHw = typeof(Graphics).GetMethod("ApplyPresetUniversalForHardware", flags);
        var hw8Amd = new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vendor", "amd" }, { "vramMb", 8192 } } } };
        var eqClancy = (Map)applyPresetHw.Invoke(null, new object[] { "equilibrio", "clancy", false, hw8Amd });
        var eqVodka = (Map)applyPresetHw.Invoke(null, new object[] { "equilibrio", "vodka-0-6-3", false, hw8Amd });
        Check(Json.Bool(Json.Opt(eqClancy, "ok"), false) && Json.Bool(Json.Opt(eqVodka, "ok"), false), "ApplyPresetUniversal equilibrio succeeds per-port on 8GB");
        string clancyEqText = File.ReadAllText(Path.Combine(Paths.Builds, "clancy", "data", "7952987A", "settings.ini"));
        string vodkaEqText = File.ReadAllText(Path.Combine(Paths.Builds, "vodka-0-6-3", "data", "7952987A", "settings.ini"));
        Check(clancyEqText.Contains("people_texture_limit = ultra") &&
              clancyEqText.Contains("people_props_texture_limit = ultra") &&
              clancyEqText.Contains("texture_detail = full") &&
              clancyEqText.Contains("decal_quality = ultra") &&
              clancyEqText.Contains("subsurface_scatter_quality = ultra") &&
              clancyEqText.Contains("hair_gpu_memory_budget = low") &&
              clancyEqText.Contains("hair_simulation_quality = medium") &&
              clancyEqText.Contains("rt_dynamic_shadows = on") &&
              clancyEqText.Contains("rt_directional_shadows = low") &&
              clancyEqText.Contains("reflection_quality = medium") &&
              clancyEqText.Contains("ssro_sample_count = 2") &&
              clancyEqText.Contains("dlss_rr = off") &&
              clancyEqText.Contains("water_reflection_res_x = 512") &&
              clancyEqText.Contains("water_reflection_ssr = on") &&
              clancyEqText.Contains("vrs_enabled = off") &&
              !clancyEqText.Contains("ped_max_texture_quality") &&
              !clancyEqText.Contains("draw_scale"),
              "Clancy equilibrio 8GB keeps ultra peds, full texture_detail & medium reflections/water with zero VODKA-only keys");
        Check(vodkaEqText.Contains("ped_max_texture_quality = ultra") &&
              vodkaEqText.Contains("ped_prop_max_texture_quality = ultra") &&
              vodkaEqText.Contains("texture_detail = full") &&
              vodkaEqText.Contains("decal_quality = ultra") &&
              vodkaEqText.Contains("subsurface_scatter_quality = ultra") &&
              vodkaEqText.Contains("hair_gpu_memory_budget = low") &&
              vodkaEqText.Contains("hair_simulation_quality = medium") &&
              vodkaEqText.Contains("rt_dynamic_shadows = on") &&
              vodkaEqText.Contains("rt_directional_shadows = low") &&
              vodkaEqText.Contains("reflection_quality = medium") &&
              vodkaEqText.Contains("ssro_sample_count = 2") &&
              vodkaEqText.Contains("water_reflection_res_x = 512") &&
              vodkaEqText.Contains("water_reflection_ssr = on") &&
              vodkaEqText.Contains("vrs_enabled = off") &&
              !vodkaEqText.Contains("people_texture_limit") &&
              !vodkaEqText.Contains("antilag2"),
              "VODKA equilibrio 8GB keeps ultra peds, full texture_detail & medium reflections/water with zero Clancy-only keys");
        var hw6Amd = new Map { { "gpu", new Map { { "name", "AMD Radeon RX 5600 XT" }, { "vendor", "amd" }, { "vramMb", 6144 } } } };
        applyPresetHw.Invoke(null, new object[] { "equilibrio", "clancy", false, hw6Amd });
        string clancyEq6Text = File.ReadAllText(Path.Combine(Paths.Builds, "clancy", "data", "7952987A", "settings.ini"));
        Check(clancyEq6Text.Contains("texture_detail = 1 level down") &&
              clancyEq6Text.Contains("rt_dynamic_shadows = off") &&
              clancyEq6Text.Contains("reflection_quality = low") &&
              clancyEq6Text.Contains("water_reflection_res_x = 256") &&
              clancyEq6Text.Contains("water_reflection_ssr = off"),
              "Clancy equilibrio 6GB applies surgical VRAM cuts (<7500 MB)");
        var hw12Rtx = new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vendor", "nvidia" }, { "vramMb", 12288 } } } };
        applyPresetHw.Invoke(null, new object[] { "equilibrio", "vodka-0-6-3", false, hw12Rtx });
        string vodkaEq12Text = File.ReadAllText(Path.Combine(Paths.Builds, "vodka-0-6-3", "data", "7952987A", "settings.ini"));
        Check(vodkaEq12Text.Contains("upscaler = dlss") &&
              vodkaEq12Text.Contains("ped_max_texture_quality = ultra") &&
              vodkaEq12Text.Contains("hair_gpu_memory_budget = high") &&
              vodkaEq12Text.Contains("rt_dynamic_shadows = on"),
              "VODKA equilibrio 12GB RTX preserves DLSS, Ultra peds, high hair & RT dynamic shadows");

        // Regression test 8: MiniXS v2.2.1 detection, memory/6-core env vars & clean settings
        string mxProbe = Path.Combine(Paths.Cache, "minixs-probe");
        Touch(Path.Combine(mxProbe, "MiniXS.exe"));
        var isMiniXs = typeof(Builds).GetMethod("IsMiniXsBuild", flags);
        Check((bool)isMiniXs.Invoke(null, new object[] { "pw-minixs", Path.Combine(mxProbe, "MiniXS.exe") }) &&
              (bool)isMiniXs.Invoke(null, new object[] { "", Path.Combine(mxProbe, "MiniXS.exe") }),
              "IsMiniXsBuild recognizes pw-minixs and MiniXS.exe");
        var cfgMiniXs = typeof(Builds).GetMethod("ConfigureMiniXS", flags);
        var mxProfile = Path.Combine(Paths.Builds, "pw-minixs");
        var mxAmdPsi = new ProcessStartInfo(Path.Combine(mxProbe, "MiniXS.exe")) { UseShellExecute = false };
        cfgMiniXs.Invoke(null, new object[] { mxAmdPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, mxProfile });
        Check(mxAmdPsi.EnvironmentVariables["LARP_SWEEP_STALE_KEPT"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_DYNAMIC_VRAM"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_TIGHT_ALIGNMENT"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_RESIDENCY_PRIORITY"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_RESIDENCY_ALIAS_POOL"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_ALIAS_SHARE"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_DSTORAGE_PRIORITY"] == "below" &&
              mxAmdPsi.EnvironmentVariables["LARP_DSTORAGE_STAGING_MB"] == "32" &&
              mxAmdPsi.EnvironmentVariables["LARP_KEPT_MIPS_MB"] == "192" &&
              mxAmdPsi.EnvironmentVariables["LARP_OPT_VIEW_MIRROR"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_OPT_RELEASE_HELD"] == "1" &&
              mxAmdPsi.EnvironmentVariables["LARP_HW_RT"] == "0" &&
              mxAmdPsi.EnvironmentVariables["LARP_RT_POSITIONS_MB"] == "128" &&
              mxAmdPsi.EnvironmentVariables["LARP_VRS"] == "0" &&
              mxAmdPsi.EnvironmentVariables["LARP_AMD_GLASS_PREPASS"] == null &&
              mxAmdPsi.EnvironmentVariables["LARP_DSTORAGE_WORKERS"] == "2" &&
              mxAmdPsi.EnvironmentVariables["LARP_TITLE_PRIORITY_MAX"] == "0",
              "ConfigureMiniXS AMD 8GB applies native memory, 6-core dstorage, RT-off & RDNA3 glass prepass intact");

        // Regression test 9: pw-vodka-rdna detection, shader-replace & 6-core pacing
        string rdnaProfile = Path.Combine(Paths.Builds, "pw-vodka-rdna");
        string rdnaProbe = Path.Combine(rdnaProfile, "bin");
        Touch(Path.Combine(rdnaProbe, "vodka.exe"));
        Touch(Path.Combine(rdnaProbe, "shader-replace", "test.dxil"));
        var isVodkaMethod = typeof(Builds).GetMethod("IsVodkaBuild", flags);
        Check((bool)isVodkaMethod.Invoke(null, new object[] { "pw-vodka-rdna" }), "IsVodkaBuild recognizes pw-vodka-rdna");
        var rdnaPsi = new ProcessStartInfo(Path.Combine(rdnaProbe, "vodka.exe")) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { rdnaPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, rdnaProfile });
        Check(rdnaPsi.EnvironmentVariables["LARP_SHADER_REPLACE"] == Path.Combine(rdnaProbe, "shader-replace") &&
              rdnaPsi.EnvironmentVariables["LARP_VRS"] == "0" &&
              rdnaPsi.EnvironmentVariables["LARP_THIN_PRIORITY"] == "above_normal" &&
              rdnaPsi.EnvironmentVariables["LARP_THIN_EARLY_PRIORITY"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_DSTORAGE_WORKERS"] == Math.Min(4, Math.Max(2, Math.Max(4, Environment.ProcessorCount) / 3)).ToString(System.Globalization.CultureInfo.InvariantCulture) &&
              rdnaPsi.EnvironmentVariables["LARP_TITLE_PRIORITY_MAX"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_EVEN_PACING"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_LAZY_PIPELINES"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_RESIDENCY_ALIAS_POOL"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_COMPACT_TEXTURES"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_OPT_VIEW_MIRROR"] == "1" &&
              rdnaPsi.EnvironmentVariables["LARP_UPLOAD_HEAP_RETAIN"] == "1",
              "ConfigureVodkaForProfile applies RDNA shader-replace, VRS=0, lazy pipelines, 8GB VRAM savers & non-starving 6-core thread scaling");

        // Regression test 10: Project Kovak (pw-project-kovak / kovak.exe) & universal <PREFIX>_GAME_DIR clap v4 runner support
        string kovakProfile = Path.Combine(Paths.Builds, "pw-project-kovak");
        string kovakBin = Path.Combine(kovakProfile, "bin");
        string kovakExe = Path.Combine(kovakBin, "kovak.exe");
        Touch(kovakExe);
        // Intentional clap v4 binary signature: no "--console", only "--execute", "--card-budget", "--stream-budget", "prepare-shaders", and "KOVAK_GAME_DIR"
        File.WriteAllText(kovakExe, "KOVAK_GAME_DIR KOVAK_PRELOAD every queued pipeline was made --execute --card-budget --stream-budget prepare-shaders");
        Touch(Path.Combine(kovakBin, "kovak-launcher.exe"));
        File.WriteAllBytes(Path.Combine(kovakBin, "kovak-launcher.exe"), new byte[8192]);
        Touch(Path.Combine(kovakBin, "VI-Body-Preset-Installer.exe"));
        File.WriteAllBytes(Path.Combine(kovakBin, "VI-Body-Preset-Installer.exe"), new byte[8192]);
        Touch(Path.Combine(kovakBin, "shader-replace", "test.dxil"));
        Touch(Path.Combine(kovakBin, "bindings.ini"));
        File.WriteAllText(Path.Combine(kovakBin, "bindings.ini"), "# kovak bindings\r\nSensitivity = 0.135\r\n");
        Touch(Path.Combine(kovakProfile, "mods", "zzz_haru_tradutor.dll"));
        Check(string.Equals(Path.GetFileName(Optimizer.FindExecutableInDirectory(kovakBin)), "kovak.exe", StringComparison.OrdinalIgnoreCase),
              "FindExecutableInDirectory picks kovak.exe over launcher/installer helpers");
        var detectPrefix = typeof(Builds).GetMethod("DetectRunnerEnvPrefix", flags);
        var usesLarpCli = typeof(Builds).GetMethod("UsesLarpCliProtocol", flags);
        var isVodkaSchema = typeof(Builds).GetMethod("IsVodkaSchemaBuild", flags);
        string unknownForkExe = Path.Combine(Paths.Cache, "custom-fork-runner.exe");
        Touch(unknownForkExe);
        File.WriteAllText(unknownForkExe, "OMEGA_GAME_DIR --execute --card-budget --stream-budget prepare-shaders");
        Check((string)detectPrefix.Invoke(null, new object[] { "", kovakExe }) == "KOVAK_" &&
              (string)detectPrefix.Invoke(null, new object[] { "", unknownForkExe }) == "OMEGA_" &&
              (bool)usesLarpCli.Invoke(null, new object[] { "pw-project-kovak", kovakExe }) &&
              (bool)usesLarpCli.Invoke(null, new object[] { "pw-custom-fork", unknownForkExe }) &&
              (bool)isVodkaSchema.Invoke(null, new object[] { "pw-project-kovak", kovakExe }) &&
              (bool)isVodkaSchema.Invoke(null, new object[] { "pw-project-kovak", kovakBin }),
              "DetectRunnerEnvPrefix, UsesLarpCliProtocol & IsVodkaSchemaBuild recognize Kovak & clap v4 <PREFIX>_GAME_DIR forks");
        var isF10Method = typeof(Builds).Assembly.GetType("HaruLauncher.Essentials").GetMethod("IsF10Runner", flags);
        Check((bool)isF10Method.Invoke(null, new object[] { "pw-project-kovak", kovakBin }),
              "Essentials.IsF10Runner recognizes pw-project-kovak via bin directory");
        object[] kovakProtoArgs = new object[] { kovakExe, false, false };
        string kovakProto = (string)protoMethod.Invoke(null, kovakProtoArgs);
        Check(kovakProto == "KOVAK_" && !(bool)kovakProtoArgs[1] && (bool)kovakProtoArgs[2],
              "PipelineProcess.Protocol detects KOVAK_ preload + prepare-shaders");
        var kovakPsi = new ProcessStartInfo(kovakExe) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { kovakPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, kovakProfile });
        Check(kovakPsi.EnvironmentVariables["KOVAK_GAME_DIR"] != null &&
              kovakPsi.EnvironmentVariables["KOVAK_DATA_DIR"] == Path.Combine(kovakProfile, "data") &&
              kovakPsi.EnvironmentVariables["KOVAK_CACHE_DIR"] == Path.Combine(kovakProfile, "cache") &&
              kovakPsi.EnvironmentVariables["KOVAK_SHADER_REPLACE"] == Path.Combine(kovakBin, "shader-replace") &&
              kovakPsi.EnvironmentVariables["KOVAK_MODS_DIR"] == Path.Combine(kovakProfile, "mods") &&
              kovakPsi.EnvironmentVariables["KOVAK_UPSCALER"] == "fsr" &&
              kovakPsi.EnvironmentVariables["KOVAK_UPSCALER_SCALE"] == null &&
              kovakPsi.EnvironmentVariables["KOVAK_VRS"] == "0" &&
              kovakPsi.EnvironmentVariables["KOVAK_PIPELINE_BANNER"] == "startup" &&
              kovakPsi.EnvironmentVariables["LARP_GAME_DIR"] == null,
              "ConfigureVodkaForProfile emits KOVAK_* env vars (no LARP_* leak, no invalid KOVAK_UPSCALER_SCALE)");
        var eqKovak = Graphics.ApplyPresetUniversal("equilibrio", "pw-project-kovak", false);
        string kovakEqText = File.ReadAllText(Path.Combine(kovakProfile, "data", "7952987A", "settings.ini"));
        Check(Json.Bool(Json.Opt(eqKovak, "ok"), false) &&
              kovakEqText.Contains("ped_max_texture_quality = ultra") &&
              !kovakEqText.Contains("people_texture_limit") &&
              !kovakEqText.Contains("vsync ="),
              "ApplyPresetUniversal writes clean VODKA-schema settings.ini for pw-project-kovak");

        // Regression test 11: Menyoo DX12, VODKA Voice Navigation, Translations & Local Achievements 3.0
        string menyooMod = Path.Combine(Workspace.ModsCatalog, "menyoo-dx12-test");
        string menyooRoot = Path.Combine(menyooMod, "payload", "Menyoo-DX12-v4.3.1-Windows-x64");
        Touch(Path.Combine(menyooRoot, "dxgi.dll"));
        Touch(Path.Combine(menyooRoot, "bins", "both", "MenyooDX12.dll"));
        Touch(Path.Combine(menyooRoot, "bins", "both", "version.dll"));
        Touch(Path.Combine(menyooRoot, "menyooStuff", "languages", "pt-BR.json"));
        Paths.Ensure(Path.Combine(menyooRoot, "config"));
        File.WriteAllText(Path.Combine(menyooRoot, "config", "menyooConfig.example.ini"), "[settings]\r\nopen_key = 118\r\n");
        string voiceMod = Path.Combine(Workspace.ModsCatalog, "voice-nav-test");
        string voiceRoot = Path.Combine(voiceMod, "payload", "vodka-voice-navigation-v1.1.0");
        Touch(Path.Combine(voiceRoot, "scripts", "voice-nav.luau"));
        File.WriteAllText(Path.Combine(voiceRoot, "scripts", "voice-nav.luau"), "local CFG = { language = \"auto\" }");
        Touch(Path.Combine(voiceRoot, "scripts", "nav_voice", "pt-BR", "start.opus"));
        LiveSync.SyncModsToAllBuilds("test-menyoo-voicenav");
        Check(File.Exists(Path.Combine(clBin, "mods", "MenyooDX12.dll")) &&
              File.Exists(Path.Combine(clBin, "mods", "menyooStuff", "languages", "pt-BR.json")) &&
              File.Exists(Path.Combine(clBin, "mods", "menyooStuff", "menyooConfig.ini")) &&
              !File.Exists(Path.Combine(clBin, "mods", "dxgi.dll")) &&
              !File.Exists(Path.Combine(clBin, "mods", "version.dll")),
              "Menyoo DX12 deploys cleanly as bin/mods/MenyooDX12.dll + menyooStuff without dxgi.dll or version.dll");
        Check(File.Exists(Path.Combine(clBin, "scripts", "voice-nav.luau")) &&
              File.Exists(Path.Combine(clBin, "scripts", "nav_voice", "pt-BR", "start.opus")),
              "VODKA Voice Navigation deploys voice-nav.luau and nav_voice opus packs into bin/scripts");

        // Local Achievements 3.0 store.rs merge, settings save, and catalog
        Touch(Achievements.DllPath);
        File.WriteAllBytes(Achievements.DllPath, new byte[4096]);
        string clAchFile = Path.Combine(clBin, "mods", "Local-interactives", "local_achievements.txt");
        Touch(clAchFile);
        File.WriteAllText(clAchFile, "[[achievements.txt]]\n1\t100\t1796774400\n14\t50\t0\n\n[[achievements.ini]]\nlanguage = auto\npopup = on\n");
        var achSave = Achievements.SaveSettings(new Map { { "sound_style", "ps5" }, { "language", "pt" }, { "popup_position", "top-right" } });
        Check(Json.Bool(Json.Opt(achSave, "ok"), false), "Achievements.SaveSettings saves OK");
        var achStatus = Achievements.Status(false);
        var achSettings = (Map)achStatus["settings"];
        var achItems = (System.Collections.Generic.List<Map>)achStatus["items"];
        Check(Json.Int(Json.Opt(achStatus, "totalCount"), 0) >= 55 &&
              Json.Int(Json.Opt(achStatus, "unlockedCount"), 0) >= 1 &&
              Json.Str(Json.Opt(achSettings, "sound_style"), "") == "ps5" &&
              Json.Str(Json.Opt(achSettings, "language"), "") == "pt" &&
              achItems.Exists(it => Json.Int(Json.Opt(it, "id"), 0) == 1 && Json.Bool(Json.Opt(it, "unlocked"), false)),
              "Achievements merges local_achievements.txt across ports, loads 55+ GTA VI catalog entries & syncs settings");

        // Regression test 12: External mod repo normalization, CompareTags, and Vice Phone / PandaMart / RunAnywhere VISE deployment
        string nGh, nHost, nGitea;
        LocalMods.NormalizeRepoSpec("", "https://github.com/SkyJinXX/RunAnywhere", out nGh, out nHost, out nGitea);
        Check(nGh == "SkyJinXX/RunAnywhere" && nHost == "", "NormalizeRepoSpec parses github.com repo");
        LocalMods.NormalizeRepoSpec("", "https://leering.github.io/PandaMart/", out nGh, out nHost, out nGitea);
        Check(nGh == "leering/PandaMart" && nHost == "", "NormalizeRepoSpec maps github.io project pages to owner/repo");
        LocalMods.NormalizeRepoSpec("", "https://git.gtahub.st/Ethanfel/Vice-Phone", out nGh, out nHost, out nGitea);
        Check(nGh == "" && nHost == "git.gtahub.st" && nGitea == "Ethanfel/Vice-Phone", "NormalizeRepoSpec parses Gitea repo");
        Check(Updates.CompareTags("v4.2", "v4.1") > 0 && Updates.CompareTags("v1.0.0", "v1.0.0") == 0,
              "Updates.CompareTags compares mod versions accurately");

        string vpTest = Path.Combine(Workspace.ModsLocal, "vice-phone-test", "payload");
        Touch(Path.Combine(vpTest, "mods", "VicePhone.asi"));
        Touch(Path.Combine(vpTest, "mods", "VicePhone", "Bridge.exe"));
        File.WriteAllText(Path.Combine(vpTest, "mods", "VicePhone", "VicePhone.ini"), "[Phone]\nAutoStart=1\nPort=17890\n");
        Touch(Path.Combine(vpTest, "dependency", "ViceHook.dll"));
        Touch(Path.Combine(vpTest, "android", "VicePhone.apk"));

        string raTest = Path.Combine(Workspace.ModsLocal, "runanywhere-test", "payload");
        Touch(Path.Combine(raTest, "RunAnywhere.asi"));
        File.WriteAllText(Path.Combine(raTest, "RunAnywhere.ini"), "[RunAnywhere]\nkey = F6\nstart = on\n");

        string pmTest = Path.Combine(Workspace.ModsLocal, "pandamart-test", "payload");
        Touch(Path.Combine(pmTest, "mods", "phonemod-v4.1.dll"));
        File.WriteAllText(Path.Combine(pmTest, "mods", "pandamart.ini"), "[vehicles]\nunsold_vehicle = 5400\n");
        Touch(Path.Combine(pmTest, "mods", "catalog", "vehicles", "test.png"));

        LiveSync.SyncModsToAllBuilds("test-external-mods");
        string raDeployedIni = Path.Combine(clBin, "plugins", "RunAnywhere.ini");
        string pmDeployedIni = Path.Combine(clBin, "mods", "phonemod.ini");
        Check(File.Exists(Path.Combine(clBin, "plugins", "VicePhone.asi")) &&
              File.Exists(Path.Combine(clBin, "plugins", "VicePhone", "Bridge.exe")) &&
              File.Exists(Path.Combine(clBin, "plugins", "VicePhone", "VicePhone.ini")) &&
              !File.Exists(Path.Combine(clBin, "VicePhone.apk")) &&
              !File.Exists(Path.Combine(clBin, "mods", "VicePhone.asi")),
              "VicePhone deploys cleanly to bin/plugins/ without overwriting ViceHook.dll or leaking APKs");
        Check(File.Exists(Path.Combine(clBin, "plugins", "RunAnywhere.asi")) &&
              File.Exists(raDeployedIni) &&
              File.ReadAllText(raDeployedIni).Contains("key = F8"),
              "RunAnywhere deploys to bin/plugins/ and de-conflicts F6 -> F8 when Menyoo is installed");
        Check(File.Exists(Path.Combine(clBin, "mods", "phonemod-v4.1.dll")) &&
              File.Exists(Path.Combine(clBin, "mods", "pandamart.ini")) &&
              File.Exists(Path.Combine(clBin, "mods", "catalog", "vehicles", "test.png")) &&
              File.Exists(pmDeployedIni) &&
              File.ReadAllText(pmDeployedIni).Contains("PHONEMOD_VISE=1"),
              "PandaMart deploys to bin/mods/ with PHONEMOD_VISE=1 coexistence flag");

        File.Delete(Path.Combine(clBin, "mods", "GTM_Host.dll"));
        Essentials.EnsureViseRuntime(clBin);
        Check(File.ReadAllText(Path.Combine(clBin, "vise.ini")).Contains("enable_overlay = false"),
              "EnsureViseRuntime keeps DX12 overlay off when MenyooDX12 is present (0x887A002B shield)");
        File.Delete(Path.Combine(clBin, "mods", "MenyooDX12.dll"));
        Essentials.EnsureViseRuntime(clBin);
        Check(File.ReadAllText(Path.Combine(clBin, "vise.ini")).Contains("enable_overlay = true"),
              "EnsureViseRuntime enables DX12 overlay when VicePhone/LeonidaVoices runs without conflicting DX12 overlays");

        // Regression test 13: Full Kelvaroq support (detection, non-LARP launch protocol, native DLL mod sync, Achievements, Saves, Crash Doctor)
        string kDir = Path.Combine(Paths.Root, "kelvaroq-dir");
        string kData = Path.Combine(Paths.Root, "kelvaroq-data");
        string kLogs = Path.Combine(Paths.Root, "kelvaroq-logs");
        string kExe = Path.Combine(kDir, "Kelvaroq.exe");
        string kCli = Path.Combine(kDir, "kelvaroq-cli.exe");
        Touch(kExe);
        Touch(kCli);
        File.WriteAllText(Path.Combine(kDir, "VERSION"), "0.9.4-playtest");
        string kSaveRoot = Path.Combine(kData, "data", "7952987A");
        Touch(Path.Combine(kSaveRoot, "saves", "slot0", "manifest"));
        Touch(Path.Combine(kLogs, "crash-2026-12-15.txt"));
        File.WriteAllText(Path.Combine(kLogs, "crash-2026-12-15.txt"),
            "Unhandled exception 0xC0000005 in KelvaroqEngine.dll+0x1234\n");

        Environment.SetEnvironmentVariable("HARU_KELVAROQ_DIR", kDir);
        Environment.SetEnvironmentVariable("HARU_KELVAROQ_DATA", kData);
        Environment.SetEnvironmentVariable("HARU_KELVAROQ_LOGS", kLogs);
        try
        {
            Check(Kelvaroq.IsInstalled(), "Kelvaroq.IsInstalled detects isolated Kelvaroq install");
            var installedWithK = Builds.Installed();
            var kEntry = installedWithK.Find(b => Json.Str(Json.Opt(b, "id"), "") == Kelvaroq.BuildId);
            Check(kEntry != null &&
                  string.Equals(Json.Str(Json.Opt(kEntry, "exe"), ""), Path.GetFullPath(kExe), StringComparison.OrdinalIgnoreCase) &&
                  Json.Str(Json.Opt(kEntry, "version"), "") == "0.9.4-playtest",
                  "Builds.Installed exposes Kelvaroq external install cleanly");

            var isKel = (bool)typeof(Builds).GetMethod("IsKelvaroqBuild", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { Kelvaroq.BuildId, kExe });
            var usesLarp = (bool)typeof(Builds).GetMethod("UsesLarpCliProtocol", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { Kelvaroq.BuildId, kExe });
            var kPrefix = (string)typeof(Builds).GetMethod("DetectRunnerEnvPrefix", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { Kelvaroq.BuildId, kExe });
            Check(isKel && !usesLarp && kPrefix == "",
                  "Kelvaroq uses native launch path without LARP CLI or LARP_ env leakage");

            Check(!Json.Bool(Builds.Uninstall(Kelvaroq.BuildId, true)["ok"], false) && File.Exists(kExe),
                  "External Kelvaroq install is protected from destructive Uninstall");

            string proxyConflictMod = Path.Combine(Workspace.ModsLocal, "proxy-conflict-test", "payload");
            Touch(Path.Combine(proxyConflictMod, "mods", "sample_native.dll"));
            Touch(Path.Combine(proxyConflictMod, "mods", "dxgi.dll"));
            Touch(Path.Combine(proxyConflictMod, "mods", "xinput1_4.dll"));
            Touch(Path.Combine(proxyConflictMod, "mods", "vise_core.dll"));

            LiveSync.SyncModsToAllBuilds("test-kelvaroq");
            Achievements.ReconcileProgress();

            string kMods = Path.Combine(kData, "mods");
            Check(File.Exists(Path.Combine(kMods, "phonemod-v4.1.dll")) &&
                  File.Exists(Path.Combine(kMods, "pandamart.ini")) &&
                  File.Exists(Path.Combine(kMods, "sample_native.dll")) &&
                  !File.Exists(Path.Combine(kMods, "VicePhone.asi")) &&
                  !File.Exists(Path.Combine(kMods, "RunAnywhere.asi")) &&
                  !File.Exists(Path.Combine(kMods, "voice-nav.luau")) &&
                  !File.Exists(Path.Combine(kMods, "ViceHook.dll")) &&
                  !File.Exists(Path.Combine(kMods, "dxgi.dll")) &&
                  !File.Exists(Path.Combine(kMods, "xinput1_4.dll")) &&
                  !File.Exists(Path.Combine(kMods, "vise_core.dll")),
                  "Kelvaroq native DLL mod sync copies safe DLLs and filters incompatible ASI/Luau/proxy DLLs");

            Check(File.Exists(Path.Combine(kMods, "local_achievements.dll")) &&
                  File.Exists(Path.Combine(kMods, "Local-interactives", "local_achievements.txt")),
                  "Local Achievements 3.0 deploys DLL and progress into Kelvaroq mods folder");

            var kSaveRoots = Kelvaroq.DiscoverSaveDataRoots();
            var allSaveRoots = Saves.SaveRoots();
            Check(kSaveRoots.Exists(r => string.Equals(r, Path.GetFullPath(kSaveRoot), StringComparison.OrdinalIgnoreCase)) &&
                  allSaveRoots.Exists(r => string.Equals(r, Path.GetFullPath(Path.Combine(kSaveRoot, "saves")), StringComparison.OrdinalIgnoreCase)),
                  "Kelvaroq save roots are discovered automatically");

            var kCrash = Optimizer.LatestCrashReport(14);
            Check(Json.Bool(Json.Opt(kCrash, "found"), false) &&
                  Json.Str(Json.Opt(kCrash, "source"), "") == "Kelvaroq" &&
                  Json.Str(Json.Opt(kCrash, "module"), "") == "KelvaroqEngine.dll" &&
                  Json.Str(Json.Opt(kCrash, "summary"), "").Length > 0,
                  "Crash Doctor parses %APPDATA%\\Kelvaroq\\crash-*.txt reports");

            string kEngine = Path.Combine(kDir, "native", "kelvaroq-engine.exe");
            Touch(kEngine);
            Check(string.Equals(Kelvaroq.FindEngineExecutable(kDir), Path.GetFullPath(kEngine), StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(Kelvaroq.BestExecutable(kDir), Path.GetFullPath(kEngine), StringComparison.OrdinalIgnoreCase),
                  "Kelvaroq.BestExecutable prefers native/kelvaroq-engine.exe over Kelvaroq.exe");

            string kRnDir = Path.Combine(Paths.Root, "kelvaroq-rn");
            Touch(Path.Combine(kRnDir, "bin", "native", "kelvaroq-engine.exe"));
            File.WriteAllText(Path.Combine(kRnDir, "bin", "RELEASE_NOTES.md"), "# Kelvaroq 0.3.1-test.46\n");
            Check(Kelvaroq.ReadVersion(kRnDir, "") == "0.3.1-test.46",
                  "Kelvaroq.ReadVersion parses # Kelvaroq <version> from bin/RELEASE_NOTES.md");

            string activeMods = Kelvaroq.ActiveModsEnvValue();
            Check(activeMods.Contains("phonemod-v4.1.dll") &&
                  activeMods.Contains("sample_native.dll") &&
                  activeMods.Contains("local_achievements.dll") &&
                  !activeMods.Contains("dxgi.dll") &&
                  !activeMods.Contains("xinput1_4.dll") &&
                  !activeMods.Contains("vise_core.dll"),
                  "Kelvaroq.ActiveModsEnvValue lists safe DLLs + local_achievements.dll and excludes proxies");

            string vRoot = Path.Combine(Paths.Builds, "victory-bogdy");
            string vBin = Path.Combine(vRoot, "bin");
            string vExe = Path.Combine(vBin, "victory-amd.exe");
            Touch(vExe);
            Touch(Path.Combine(vBin, "shader-replace", "base.dxil"));
            Touch(Path.Combine(vBin, "shader-replace-amd", "amd.dxil"));
            Touch(Path.Combine(vBin, "fsr", "amd_fidelityfx_loader_dx12.dll"));
            Touch(Path.Combine(vRoot, "mods", "dummy.dll"));
            string vSettings = Path.Combine(vRoot, "data", "7952987A", "settings.ini");
            Touch(vSettings);
            File.WriteAllText(vSettings, "upscaler = fsr\nframe_generation = 2x\n");
            string vBindings = Path.Combine(vBin, "bindings.ini");
            Touch(vBindings);
            File.WriteAllText(vBindings, "Focus = CapsLock, Mouse4\r\nRightStickMouse = Alt\r\nRB = Q, Mouse5\r\nKeyboardDriving = 0\r\n");
            var vFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var isVictory = (bool)typeof(Builds).GetMethod("IsVictoryBogdyBuild", vFlags)
                .Invoke(null, new object[] { "victory-bogdy", vExe });
            var vPrefix = (string)typeof(Builds).GetMethod("DetectRunnerEnvPrefix", vFlags)
                .Invoke(null, new object[] { "victory-bogdy", vExe });
            var vLarp = (bool)typeof(Builds).GetMethod("UsesLarpCliProtocol", vFlags)
                .Invoke(null, new object[] { "victory-bogdy", vExe });
            var vPsi = new ProcessStartInfo(vExe) { UseShellExecute = false };
            typeof(Builds).GetMethod("ConfigureVodkaForProfileWithPrefix", vFlags).Invoke(null, new object[]
            {
                vPsi,
                new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } },
                vRoot,
                vPrefix
            });
            Check(isVictory && vPrefix == "BOGDY_" && vLarp &&
                  vPsi.EnvironmentVariables["BOGDY_DATA_DIR"] == Path.Combine(vRoot, "data") &&
                  vPsi.EnvironmentVariables["BOGDY_CACHE_DIR"] == Path.Combine(vRoot, "cache") &&
                  vPsi.EnvironmentVariables["BOGDY_FSR_PATH"] == Path.Combine(vBin, "fsr") &&
                  vPsi.EnvironmentVariables["BOGDY_SHADER_REPLACE"] == Path.Combine(vBin, "shader-replace-amd") &&
                  vPsi.EnvironmentVariables["BOGDY_MODS_DIR"] == null &&
                  vPsi.EnvironmentVariables["BOGDY_UPSCALER"] == null &&
                  vPsi.EnvironmentVariables["BOGDY_MOUSE_RAW_THREAD"] == "0" &&
                  vPsi.EnvironmentVariables["BOGDY_MNK"] == "1" &&
                  vPsi.EnvironmentVariables["BOGDY_MNK_BINDINGS"] == vBindings,
                  "Victory Bogdy uses BOGDY_ env prefix, BOGDY_MOUSE_RAW_THREAD=0, shader-replace-amd, bin\\mods, and live settings.ini");

            string vControls = Path.Combine(vRoot, "controls.ini");
            File.WriteAllText(vControls, "focus = MOUSE5\r\nright_stick_mouse = ALT\r\nkeyboard_driving = 1\r\n");
            LiveSync.SyncControlsToVodkaBindings(vRoot, vBin);
            string vBindingsAfter = File.ReadAllText(vBindings);
            Check(vBindingsAfter.Contains("Focus = Mouse5") &&
                  vBindingsAfter.Contains("RB = Q") &&
                  !vBindingsAfter.Contains("RB = Q, Mouse5") &&
                  vBindingsAfter.Contains("KeyboardDriving = 1"),
                  "LiveSync.SyncControlsToVodkaBindings syncs Focus = Mouse5 and strips colliding RB bind");

            string tModPayload = Path.Combine(Paths.Cache, "test-bogdy-trad");
            Touch(Path.Combine(tModPayload, "runtime", "zzz_haru_tradutor.dll"));
            File.WriteAllText(Path.Combine(tModPayload, "runtime", "zzz_haru_tradutor.dll"), "trad");
            Touch(Path.Combine(tModPayload, "packs", "bbc-mods", "translations.tsv"));
            string wModPayload = Path.Combine(Paths.Cache, "test-bogdy-wardrobe");
            Touch(Path.Combine(wModPayload, "bin", "plugins", "WardrobeStudio.asi"));
            Touch(Path.Combine(wModPayload, "bin", "plugins", "UiKit.dll"));
            string mModPayload = Path.Combine(Paths.Cache, "test-bogdy-menyoo");
            Touch(Path.Combine(mModPayload, "bins", "both", "MenyooDX12.dll"));
            Touch(Path.Combine(mModPayload, "menyooStuff", "menyooConfig.example.ini"));
            File.WriteAllText(Path.Combine(mModPayload, "menyooStuff", "menyooConfig.example.ini"),
                "[settings]\r\nopen_key = 116\r\nwaypoint_key = 117\r\n");
            var testModList = new System.Collections.Generic.List<Map>
            {
                new Map { { "id", "haru-tradutor" }, { "enabled", true }, { "payload", tModPayload } },
                new Map { { "id", "wardrobe-studio" }, { "enabled", true }, { "payload", wModPayload } },
                new Map { { "id", "menyoo-dx12" }, { "enabled", true }, { "payload", mModPayload } }
            };
            typeof(LiveSync).GetMethod("DeployModsToSingleBuild", vFlags)
                .Invoke(null, new object[] { "victory-bogdy", vRoot, vBin, testModList });
            string deployedMenyooCfg = File.ReadAllText(Path.Combine(vBin, "mods", "menyooStuff", "menyooConfig.ini"));
            Check(File.Exists(Path.Combine(vBin, "mods", "zzz_haru_tradutor.dll")) &&
                  File.Exists(Path.Combine(vBin, "mods", "UiKit.dll")) &&
                  File.Exists(Path.Combine(vBin, "mods", "haru-tradutor", "translations.tsv")) &&
                  deployedMenyooCfg.Contains("open_key = 115") &&
                  deployedMenyooCfg.Contains("waypoint_key = 123"),
                  "DeployModsToSingleBuild installs zzz_haru_tradutor.dll, UiKit.dll, and remaps Menyoo F5/F6 away from F5/F6 cursor lock");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HARU_KELVAROQ_DIR", null);
            Environment.SetEnvironmentVariable("HARU_KELVAROQ_DATA", null);
            Environment.SetEnvironmentVariable("HARU_KELVAROQ_LOGS", null);
        }

        // Regression test 14: Net.Download HTTP 416 reset, 503 transient retry, and Downloads.Start deduplication
        var probeSock = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probeSock.Start();
        int freePort = ((System.Net.IPEndPoint)probeSock.LocalEndpoint).Port;
        probeSock.Stop();

        var listener = new System.Net.HttpListener();
        string baseUrl = "http://127.0.0.1:" + freePort + "/";
        listener.Prefixes.Add(baseUrl);
        listener.Start();
        int flakyHits = 0;
        var srvThread = new System.Threading.Thread(delegate()
        {
            while (listener.IsListening)
            {
                System.Net.HttpListenerContext ctx = null;
                try { ctx = listener.GetContext(); }
                catch { break; }
                try
                {
                    string path = ctx.Request.Url.AbsolutePath;
                    if (path == "/range416.zip")
                    {
                        if (!string.IsNullOrEmpty(ctx.Request.Headers["Range"]))
                        {
                            ctx.Response.StatusCode = 416;
                            ctx.Response.Close();
                            continue;
                        }
                        byte[] payload = System.Text.Encoding.ASCII.GetBytes("SIXAPPLES-OK");
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = payload.Length;
                        ctx.Response.OutputStream.Write(payload, 0, payload.Length);
                        ctx.Response.Close();
                    }
                    else if (path == "/flaky.zip")
                    {
                        int hit = System.Threading.Interlocked.Increment(ref flakyHits);
                        if (hit == 1)
                        {
                            ctx.Response.StatusCode = 503;
                            ctx.Response.Close();
                            continue;
                        }
                        byte[] payload = System.Text.Encoding.ASCII.GetBytes("RETRY-OK");
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = payload.Length;
                        ctx.Response.OutputStream.Write(payload, 0, payload.Length);
                        ctx.Response.Close();
                    }
                    else
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                    }
                }
                catch { try { ctx.Response.Abort(); } catch { } }
            }
        });
        srvThread.IsBackground = true;
        srvThread.Start();

        try
        {
            string staleDest = Path.Combine(Paths.Cache, "range416.zip");
            Touch(staleDest);
            File.WriteAllText(staleDest, "STALE-FULL-BYTES");
            string dlErr1;
            bool ok416 = Net.Download(baseUrl + "range416.zip", staleDest, null, null, null, out dlErr1);
            Check(ok416 && File.ReadAllText(staleDest) == "SIXAPPLES-OK",
                  "Net.Download recovers from stale cache HTTP 416 by restarting at byte 0: " + dlErr1);

            string flakyDest = Path.Combine(Paths.Cache, "flaky.zip");
            string dlErr2;
            bool okRetry = Net.Download(baseUrl + "flaky.zip", flakyDest, null, null, null, out dlErr2);
            Check(okRetry && File.ReadAllText(flakyDest) == "RETRY-OK" && flakyHits >= 2,
                  "Net.Download retries transient 503 error automatically: " + dlErr2);

            string dedupUrl = baseUrl + "dedup.zip";
            DownloadJob j1 = Downloads.Start("Dedup Test", dedupUrl, Path.Combine(Paths.Cache, "d1.zip"), "mod");
            DownloadJob j2 = Downloads.Start("Dedup Test", dedupUrl, Path.Combine(Paths.Cache, "d2.zip"), "mod");
            Check(j1.Id == j2.Id, "Downloads.Start deduplicates concurrent jobs for the same URL");
            Downloads.Cancel(j1.Id);
        }
        finally
        {
            try { listener.Stop(); listener.Close(); } catch { }
        }

        // Regression test 15: Mods.Seen accepts both pw: and gm: IDs and rejects invalid prefixes
        var seenMethod = typeof(Mods).GetMethod("Seen", BindingFlags.Static | BindingFlags.NonPublic);
        string seenFile = Path.Combine(Paths.State, "mods-seen.json");
        if (File.Exists(seenFile)) File.Delete(seenFile);
        var seenRes1 = (Map)seenMethod.Invoke(null, new object[] { new Map { { "ids", new[] { "pw:sample-mod", "gm:9048", "bad:123" } } } });
        var seenRes2 = (Map)seenMethod.Invoke(null, new object[] { null });
        var seenIds2 = Json.Arr(Json.Opt(seenRes2, "ids"));
        bool hasPwSeen = false, hasGmSeen = false, hasBadSeen = false;
        foreach (object item in seenIds2)
        {
            string sv = Convert.ToString(item);
            if (sv == "pw:sample-mod") hasPwSeen = true;
            if (sv == "gm:9048") hasGmSeen = true;
            if (sv == "bad:123") hasBadSeen = true;
        }
        var smUpdEmpty = SixMods.CheckInstalledUpdates();
        Check(hasPwSeen && hasGmSeen && !hasBadSeen &&
              SixMods.IsSupportedArchiveName("mod.zip") && SixMods.IsSupportedArchiveName("mod.rar") && !SixMods.IsSupportedArchiveName("6Mods-Setup-0.5.2.exe") &&
              Json.Bool(Json.Opt(smUpdEmpty, "ok"), false),
              "Mods.Seen persists both pw: and gm: IDs and SixMods archive/update guards work");

        // Regression test 16: actiVIty (activity.wtf/api/builds) catalog parser
        var parseActMethod = typeof(Catalog).GetMethod("ParseActivity", BindingFlags.Static | BindingFlags.NonPublic);
        string actJson = @"{""builds"":[
          {""id"":""clancy-larp"",""name"":""clancy-larp"",""author"":""ka1qux"",""rank"":2,""status"":""Playable"",""verified"":true,""vendors"":[""nvidia"",""amd""],""os"":""windows"",""repo"":""ka1qux/clancy-larp"",""repoHost"":""github"",""repoUrl"":""https://github.com/ka1qux/clancy-larp"",""summary"":""Clancy summary"",""metrics"":{""fps"":20.9,""stability"":82.0,""graphics"":79.0},""score"":{""value"":82,""exact"":81.6},""benchmark"":{""avgFps"":20.9,""gpu"":""RTX 5050 Laptop""}},
          {""id"":""victory-bogdy"",""name"":""VIctory Bogdy"",""author"":""ByBogdy"",""rank"":3,""status"":""Playable"",""verified"":true,""vendors"":[""nvidia"",""amd""],""os"":""windows"",""repo"":""victory-bogdy/victory-bogdy"",""repoHost"":""gitea"",""repoUrl"":""https://git.victorybogdy.com/victory-bogdy/victory-bogdy"",""summary"":""Bogdy summary"",""metrics"":{""fps"":21.6,""stability"":76.0,""graphics"":78.0},""score"":{""value"":81,""exact"":81.4}},
          {""id"":""removed-one"",""name"":""RemovedPort"",""removedAt"":""2026-12-10T00:00:00Z""}
        ]}";
        var actList = (System.Collections.Generic.List<Map>)parseActMethod.Invoke(null, new object[] { actJson });
        Check(actList != null && actList.Count == 2 &&
              Json.Str(Json.Opt(actList[0], "id"), "") == "act-clancy-larp" &&
              Json.Str(Json.Opt(actList[0], "source"), "") == "activity" &&
              Json.Int(Json.Opt(actList[0], "score"), 0) == 82 &&
              Json.Str(Json.Opt(actList[0], "installedId"), "") == "clancy" &&
              Json.Str(Json.Opt(actList[0], "repo"), "") == "ka1qux/clancy-larp" &&
              Json.Str(Json.Opt(actList[1], "id"), "") == "act-victory-bogdy" &&
              Json.Str(Json.Opt(actList[1], "installedId"), "") == "victory-bogdy" &&
              Json.Str(Json.Opt(actList[1], "repo"), "") == "" &&
              Json.Str(Json.Opt(actList[1], "repoUrl"), "") == "https://git.victorybogdy.com/victory-bogdy/victory-bogdy",
              "Catalog.ParseActivity parses activity.wtf builds, skips removed entries, and maps installedId/Gitea safely");

        // Regression test 17: Universal build packages (split-zip, exe, 7z/rar), repo canonicalization, mod deep-links & HTTP 308
        var lmbAssets = new System.Collections.Generic.List<Map>
        {
            new Map { { "name", "larp-more-better-v0.6.3-SHA256SUMS.txt" }, { "size", 400 }, { "browser_download_url", "https://git.gtahub.st/larp-more-better/larp-more-better/releases/download/v0.6.3/larp-more-better-v0.6.3-SHA256SUMS.txt" } },
            new Map { { "name", "larp-more-better-v0.6.3-universal.zip.002" }, { "size", 66800000 }, { "browser_download_url", "https://git.gtahub.st/larp-more-better/larp-more-better/releases/download/v0.6.3/larp-more-better-v0.6.3-universal.zip.002" } },
            new Map { { "name", "larp-more-better-v0.6.3-universal.zip.001" }, { "size", 66800000 }, { "browser_download_url", "https://git.gtahub.st/larp-more-better/larp-more-better/releases/download/v0.6.3/larp-more-better-v0.6.3-universal.zip.001" } },
            new Map { { "name", "larp-more-better-v0.6.3-universal.zip.003" }, { "size", 48400000 }, { "browser_download_url", "https://git.gtahub.st/larp-more-better/larp-more-better/releases/download/v0.6.3/larp-more-better-v0.6.3-universal.zip.003" } }
        };
        var lmbPlan = Builds.SelectBuildPackage(lmbAssets, "nvidia", false, false);
        Check(lmbPlan != null && lmbPlan.Kind == "split-zip" && lmbPlan.DisplayName == "larp-more-better-v0.6.3-universal.zip" &&
              lmbPlan.Assets.Count == 3 &&
              Json.Str(Json.Opt(lmbPlan.Assets[0], "name"), "").EndsWith(".001") &&
              Json.Str(Json.Opt(lmbPlan.Assets[2], "name"), "").EndsWith(".003"),
              "SelectBuildPackage selects ordered split-zip for larp-more-better");

        var vbAssets = new System.Collections.Generic.List<Map>
        {
            new Map { { "name", "victory-amd.exe" }, { "size", 28700000 }, { "browser_download_url", "https://x/victory-amd.exe" } },
            new Map { { "name", "victory-bogdy-v2.5.0-windows-x64-x86-64-v3.zip.001" }, { "size", 48000000 }, { "browser_download_url", "https://x/1" } },
            new Map { { "name", "victory-bogdy-v2.5.0-windows-x64-x86-64-v3.zip.002" }, { "size", 48000000 }, { "browser_download_url", "https://x/2" } },
            new Map { { "name", "victory-bogdy-v2.5.0-windows-x64-x86-64-v3.zip.003" }, { "size", 48000000 }, { "browser_download_url", "https://x/3" } },
            new Map { { "name", "victory-bogdy-v2.5.0-windows-x64-x86-64-v3.zip.004" }, { "size", 7600000 }, { "browser_download_url", "https://x/4" } }
        };
        var vbPlan = Builds.SelectBuildPackage(vbAssets, "amd", false, false);
        Check(vbPlan != null && vbPlan.Kind == "split-zip" && vbPlan.Assets.Count == 4,
              "SelectBuildPackage prefers split-zip bundle over bare executable for VIctory Bogdy");

        var darnerPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "darner.exe" }, { "size", 315000000 }, { "browser_download_url", "https://x/darner.exe" } }
        }, "nvidia", false, false);
        Check(darnerPlan != null && darnerPlan.Kind == "exe" && darnerPlan.DisplayName == "darner.exe",
              "SelectBuildPackage accepts standalone portable exe for Darner");

        var motherPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "fathercore-launcher.exe" }, { "size", 100 }, { "browser_download_url", "https://x/1" } },
            new Map { { "name", "mothercore-launcher.exe" }, { "size", 100 }, { "browser_download_url", "https://x/2" } },
            new Map { { "name", "mothercore.exe" }, { "size", 50000000 }, { "browser_download_url", "https://x/3" } }
        }, "amd", false, false);
        Check(motherPlan != null && motherPlan.Kind == "exe" && motherPlan.DisplayName == "mothercore.exe",
              "SelectBuildPackage skips launcher exes and picks mothercore.exe");

        var vodkaPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "VODKA-Setup.exe" }, { "size", 100 }, { "browser_download_url", "https://x/1" } },
            new Map { { "name", "vodka-linux-x86_64.tar.gz" }, { "size", 100 }, { "browser_download_url", "https://x/2" } },
            new Map { { "name", "vodka-win64.zip" }, { "size", 100000000 }, { "browser_download_url", "https://x/3" } }
        }, "nvidia", false, false);
        Check(vodkaPlan != null && vodkaPlan.Kind == "zip" && vodkaPlan.DisplayName == "vodka-win64.zip",
              "SelectBuildPackage picks vodka-win64.zip over Linux/Setup assets");

        var rtxAssets = new System.Collections.Generic.List<Map> {
            new Map { { "name", "larp-rtx-v0.3.3-windows-UPDATE.zip" }, { "size", 200 }, { "browser_download_url", "https://x/upd" } },
            new Map { { "name", "larp-rtx-v0.3.3-windows-FULL.zip" }, { "size", 500 }, { "browser_download_url", "https://x/full" } }
        };
        Check(Builds.SelectBuildPackage(rtxAssets, "nvidia", false, false).DisplayName == "larp-rtx-v0.3.3-windows-FULL.zip" &&
              Builds.SelectBuildPackage(rtxAssets, "nvidia", true, false).DisplayName == "larp-rtx-v0.3.3-windows-UPDATE.zip",
              "SelectBuildPackage picks FULL on install and UPDATE on update");

        var dagPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "Dagorhir-v0.4.1-Source.zip" }, { "size", 100 }, { "browser_download_url", "https://x/src" } },
            new Map { { "name", "Dagorhir-v0.4.1-Zen5.zip" }, { "size", 200 }, { "browser_download_url", "https://x/z5" } },
            new Map { { "name", "Dagorhir-v0.4.1-Universal.zip" }, { "size", 200 }, { "browser_download_url", "https://x/uni" } }
        }, "amd", false, false);
        Check(dagPlan != null && dagPlan.DisplayName == "Dagorhir-v0.4.1-Universal.zip",
              "SelectBuildPackage picks Universal over Source and Zen5");

        var sevenZPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "custom-port-win64.7z" }, { "size", 200 }, { "browser_download_url", "https://x/a.7z" } }
        }, "amd", false, false);
        var rarPlan = Builds.SelectBuildPackage(new System.Collections.Generic.List<Map> {
            new Map { { "name", "custom-port-win64.rar" }, { "size", 200 }, { "browser_download_url", "https://x/a.rar" } }
        }, "nvidia", false, false);
        Check(sevenZPlan != null && sevenZPlan.Kind == "7z" && rarPlan != null && rarPlan.Kind == "rar",
              "SelectBuildPackage supports .7z and .rar packages");

        string ngGh, ngHost, ngRepo;
        LocalMods.NormalizeRepoSpec("", "https://git.larpcity.xyz/", out ngGh, out ngHost, out ngRepo);
        Check(ngGh == "" && ngHost == "git.larpcity.xyz" && ngRepo == "larpcity/larp",
              "NormalizeRepoSpec maps root git.larpcity.xyz to larpcity/larp Gitea repo");
        LocalMods.NormalizeRepoSpec("ByBogdy/victory-bogdy", "https://github.com/ByBogdy/victory-bogdy", out ngGh, out ngHost, out ngRepo);
        Check(ngGh == "" && ngHost == "git.victorybogdy.com" && ngRepo == "victory-bogdy/victory-bogdy",
              "NormalizeRepoSpec migrates ByBogdy/victory-bogdy to git.victorybogdy.com");
        LocalMods.NormalizeRepoSpec("", "https://git.gtahub.st/larp-more-better/larp-more-better/releases", out ngGh, out ngHost, out ngRepo);
        Check(ngGh == "" && ngHost == "git.gtahub.st" && ngRepo == "larp-more-better/larp-more-better",
              "NormalizeRepoSpec parses larp-more-better Gitea releases URL cleanly");
        LocalMods.NormalizeRepoSpec("seven/homestead", "https://git.gtahub.st/seven/homestead", out ngGh, out ngHost, out ngRepo);
        Check(ngGh == "" && ngHost == "git.gtahub.st" && ngRepo == "seven/homestead",
              "NormalizeRepoSpec prefers non-GitHub repoUrl host when repo is short owner/name");

        Check(!SixMods.IsRemoteNewer("7.3", "v7.3.1", "2026-12-17T05:37:15+00:00", "") &&
              !SixMods.IsRemoteNewer("0.4.0", "v0.4.0", "2026-12-17T12:39:37+00:00", "") &&
              !SixMods.IsRemoteNewer("0.2.0-rc.13", "v0.2.0-rc.13", "2026-12-17T15:22:08+00:00", "") &&
              SixMods.IsRemoteNewer("1.2.0", "v1.1.0", "", ""),
              "SixMods.IsRemoteNewer compares semantic tags and avoids false-positive downgrades or empty modified dates");
        var updAllEmpty = LocalMods.UpdateAll();
        Check(Json.Bool(Json.Opt(updAllEmpty, "ok"), false) && Json.Int(Json.Opt(updAllEmpty, "started"), -1) == 0,
              "LocalMods.UpdateAll returns ok with 0 started when no updates are pending");

        string origLang = Convert.ToString(Config.Get("ui.language", "pt-BR"));
        Config.Set("ui.language", "pt-BR");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/pt/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/pt/dexter-mod/",
              "SixMods.NormalizeSiteUrl keeps /pt/ prefix for pt-BR launcher language");
        Config.Set("ui.language", "es");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/pt/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/es/dexter-mod/",
              "SixMods.NormalizeSiteUrl switches /pt/ prefix to /es/ for Spanish launcher language");
        Config.Set("ui.language", "fr");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/en/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/dexter-mod/",
              "SixMods.NormalizeSiteUrl uses root URL for French launcher language");
        Config.Set("ui.language", "en");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/en/dexter-mod/",
              "SixMods.NormalizeSiteUrl adds /en/ prefix for English launcher language");
        Config.Set("ui.language", "zh-CN");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/pt/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/zh/dexter-mod/",
              "SixMods.NormalizeSiteUrl uses /zh/ prefix for Chinese launcher language");
        Config.Set("ui.language", "ja");
        Check(SixMods.NormalizeSiteUrl("https://gta6-mods.fr/es/dexter-mod/", "dexter-mod") == "https://gta6-mods.fr/ja/dexter-mod/",
              "SixMods.NormalizeSiteUrl uses /ja/ prefix for Japanese launcher language");
        Config.Set("ui.language", origLang);
        var pwLabMethod = typeof(Mods).GetMethod("FromLab", BindingFlags.Static | BindingFlags.NonPublic);
        var pwEntry = (Map)pwLabMethod.Invoke(null, new object[] { new Map { { "id", "my-cool-mod" }, { "name", "My Cool Mod" }, { "repo", "a/b" } } });
        Check(Json.Str(Json.Opt(pwEntry, "siteUrl"), "") == "https://portwatch-vi.xyz/mods/#my-cool-mod",
              "Mods.FromLab sets PortWatch hash deep-link #mod-id for exact mod page opening");

        // End-to-end local HTTP 308 redirect + multipart split-zip download + SHA256 + Builds.Install + standalone .exe install
        string sampleZip = Path.Combine(Paths.Cache, "sample-split-src.zip");
        string sampleStage = Path.Combine(Paths.Cache, "sample-split-stage");
        Touch(Path.Combine(sampleStage, "bin", "testport.exe"));
        File.WriteAllText(Path.Combine(sampleStage, "bin", "testport.exe"), "MZ-TESTPORT-PAYLOAD-0123456789");
        System.IO.Compression.ZipFile.CreateFromDirectory(sampleStage, sampleZip);
        byte[] allZipBytes = File.ReadAllBytes(sampleZip);
        int p1Len = allZipBytes.Length / 3;
        int p2Len = allZipBytes.Length / 3;
        int p3Len = allZipBytes.Length - p1Len - p2Len;
        byte[] part1Bytes = new byte[p1Len]; Array.Copy(allZipBytes, 0, part1Bytes, 0, p1Len);
        byte[] part2Bytes = new byte[p2Len]; Array.Copy(allZipBytes, p1Len, part2Bytes, 0, p2Len);
        byte[] part3Bytes = new byte[p3Len]; Array.Copy(allZipBytes, p1Len + p2Len, part3Bytes, 0, p3Len);
        System.Collections.Generic.List<string> partHashes = new System.Collections.Generic.List<string>();
        string wholeZipHash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            wholeZipHash = BitConverter.ToString(sha.ComputeHash(allZipBytes)).Replace("-", "").ToLowerInvariant();
            partHashes.Add(BitConverter.ToString(sha.ComputeHash(part1Bytes)).Replace("-", "").ToLowerInvariant());
            partHashes.Add(BitConverter.ToString(sha.ComputeHash(part2Bytes)).Replace("-", "").ToLowerInvariant());
            partHashes.Add(BitConverter.ToString(sha.ComputeHash(part3Bytes)).Replace("-", "").ToLowerInvariant());
        }

        var probeSock2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probeSock2.Start();
        int freePort2 = ((System.Net.IPEndPoint)probeSock2.LocalEndpoint).Port;
        probeSock2.Stop();

        var listener2 = new System.Net.HttpListener();
        string baseUrl2 = "http://127.0.0.1:" + freePort2 + "/";
        listener2.Prefixes.Add(baseUrl2);
        listener2.Start();
        var srvThread2 = new System.Threading.Thread(delegate()
        {
            while (listener2.IsListening)
            {
                System.Net.HttpListenerContext ctx = null;
                try { ctx = listener2.GetContext(); }
                catch { break; }
                try
                {
                    string path = ctx.Request.Url.AbsolutePath;
                    if (path == "/old-308")
                    {
                        ctx.Response.StatusCode = 308;
                        ctx.Response.AddHeader("Location", baseUrl2 + "new-target");
                        ctx.Response.Close();
                    }
                    else if (path == "/new-target")
                    {
                        byte[] payload = System.Text.Encoding.UTF8.GetBytes("{\"redirect\":\"ok\"}");
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = payload.Length;
                        ctx.Response.OutputStream.Write(payload, 0, payload.Length);
                        ctx.Response.Close();
                    }
                    else if (path == "/split.zip.001" || path == "/split.zip.002" || path == "/split.zip.003")
                    {
                        byte[] chunk = path.EndsWith(".001") ? part1Bytes : (path.EndsWith(".002") ? part2Bytes : part3Bytes);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = chunk.Length;
                        ctx.Response.OutputStream.Write(chunk, 0, chunk.Length);
                        ctx.Response.Close();
                    }
                    else
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                    }
                }
                catch { try { ctx.Response.Abort(); } catch { } }
            }
        });
        srvThread2.IsBackground = true;
        srvThread2.Start();

        try
        {
            string redirUri;
            string redirBody = Net.GetWithUri(baseUrl2 + "old-308", 5000, out redirUri);
            Check(redirBody == "{\"redirect\":\"ok\"}" && redirUri == baseUrl2 + "new-target",
                  "Net.GetWithUri follows HTTP 308 Permanent Redirect cleanly: " + redirUri);

            string splitDest = Path.Combine(Paths.Cache, Guid.NewGuid().ToString("N") + "-test-split.zip");
            var mpJob = Downloads.StartMultiPart(
                "Split Test",
                new System.Collections.Generic.List<string> { baseUrl2 + "split.zip.001", baseUrl2 + "split.zip.002", baseUrl2 + "split.zip.003" },
                splitDest,
                "build-release",
                allZipBytes.Length,
                partHashes);
            for (int w = 0; w < 60 && (mpJob.Status == "queued" || mpJob.Status == "downloading"); w++)
                System.Threading.Thread.Sleep(100);
            Check(mpJob.Status == "done" && File.Exists(splitDest),
                  "Downloads.StartMultiPart completes and assembles split archive: " + mpJob.Status + " / " + mpJob.Error);

            var instSplit = Builds.Install("test-split", "Test Split", splitDest, baseUrl2, baseUrl2, "v1.0.0", wholeZipHash);
            Check(Json.Bool(Json.Opt(instSplit, "ok"), false) &&
                  File.Exists(Path.Combine(Paths.Builds, "test-split", "bin", "testport.exe")),
                  "Builds.Install verifies combined split-zip SHA256 and extracts executable: " + Json.Str(Json.Opt(instSplit, "error"), ""));

            string bareExeSrc = Path.Combine(Paths.Cache, Guid.NewGuid().ToString("N") + "-darner.exe");
            File.WriteAllText(bareExeSrc, "MZ-DARNER-EXE");
            var instExe = Builds.Install("test-exe", "Test Exe", bareExeSrc, baseUrl2, baseUrl2, "v2.0.0", "");
            Check(Json.Bool(Json.Opt(instExe, "ok"), false) &&
                  File.Exists(Path.Combine(Paths.Builds, "test-exe", "bin", "darner.exe")),
                  "Builds.Install installs standalone .exe cleanly without GUID prefix: " + Json.Str(Json.Opt(instExe, "error"), ""));
        }
        finally
        {
            try { listener2.Stop(); listener2.Close(); } catch { }
        }

        // Regression test 18: SafePreloadThreads, Bogdy/Kelvaroq protocol detection, cross-port discovery seeding & progress parsing
        Check(PipelineProcess.SafePreloadThreads("amd", 12, 32768, false) == 8 &&
              PipelineProcess.SafePreloadThreads("amd", 12, 32768, true) == 11 &&
              PipelineProcess.SafePreloadThreads("nvidia", 16, 32768, false) == 14 &&
              PipelineProcess.SafePreloadThreads("amd", 12, 8192, false) == 4,
              "SafePreloadThreads caps AMD host PSO compile at 8, allows translateOnly 11, caps NVIDIA <= 16, and guards <16GB RAM");

        string fakeBogdy = Path.Combine(Paths.Cache, "fake-bogdy.exe");
        File.WriteAllText(fakeBogdy, "PADDING\0BOGDY_PRELOAD\0prepare-shaders\0every queued pipeline was made\0END");
        object[] bArgs = new object[] { fakeBogdy, false, false };
        string bProto = (string)protoMethod.Invoke(null, bArgs);
        Check(bProto == "BOGDY_" && (bool)bArgs[2], "PipelineProcess.Protocol detects BOGDY_ and prepare-shaders");

        string fakeKelDir = Path.Combine(Paths.Cache, "fake-kel-dir");
        Directory.CreateDirectory(fakeKelDir);
        string fakeKelCli = Path.Combine(fakeKelDir, "kelvaroq-cli.exe");
        File.WriteAllText(fakeKelCli, "MZ");
        object[] kArgs = new object[] { fakeKelCli, false, false };
        string kProto = (string)protoMethod.Invoke(null, kArgs);
        Check(kProto == "KELVAROQ_" && (bool)kArgs[1] && (bool)kArgs[2], "PipelineProcess.Protocol detects KELVAROQ_ CLI warmup support");

        string donorDir = Path.Combine(Paths.Builds, "seed-donor", "cache", "pipelines");
        string badDonorDir = Path.Combine(Paths.Builds, "seed-bad", "cache", "pipelines");
        string recvDir = Path.Combine(Paths.Builds, "seed-target");
        Directory.CreateDirectory(donorDir);
        Directory.CreateDirectory(badDonorDir);
        Directory.CreateDirectory(recvDir);
        byte[] shdPayload = new byte[2048];
        System.Text.Encoding.ASCII.GetBytes("VICPSHD1").CopyTo(shdPayload, 0);
        byte[] psoPayload = new byte[2048];
        System.Text.Encoding.ASCII.GetBytes("VICPSOS1").CopyTo(psoPayload, 0);
        byte[] badPayload = new byte[4096];
        System.Text.Encoding.ASCII.GetBytes("BADMAGIC").CopyTo(badPayload, 0);
        File.WriteAllBytes(Path.Combine(donorDir, "created-shaders.bin"), shdPayload);
        File.WriteAllBytes(Path.Combine(donorDir, "created-pipelines.bin"), psoPayload);
        File.WriteAllText(Path.Combine(donorDir, "drawn-pipelines.txt"),
            "1b1a66a9f74087d3e80be848d64cb94e\r\nc3d97bacccf970b61be9a46d23db5118\r\n" +
            "d8c8ea259932802cdaf6b0cb4685050b\r\n141b3a075f85a0471dd722ec55842e22\r\n");
        File.WriteAllBytes(Path.Combine(badDonorDir, "created-shaders.bin"), badPayload);
        int seededFirst = Optimizer.SeedPipelineDiscoveryLists("seed-target");
        int seededSecond = Optimizer.SeedPipelineDiscoveryLists("seed-target");
        Check(seededFirst == 3 && seededSecond == 0 &&
              File.Exists(Path.Combine(recvDir, "cache", "pipelines", "created-shaders.bin")) &&
              File.Exists(Path.Combine(recvDir, "cache", "pipelines", "created-pipelines.bin")) &&
              File.Exists(Path.Combine(recvDir, "cache", "pipelines", "drawn-pipelines.txt")),
              "SeedPipelineDiscoveryLists copies valid VICPSHD1/VICPSOS1/hex lists cleanly once without overwriting");

        pipeLine.Invoke(null, new object[] { "PROGRESS 500/1000" });
        var wsMid = Optimizer.WarmupState();
        pipeLine.Invoke(null, new object[] { "{\"event\":\"progress\",\"done\":750,\"total\":1000}" });
        var wsJson = Optimizer.WarmupState();
        pipeLine.Invoke(null, new object[] { "{\"event\":\"result\",\"ok\":true}" });
        Check(Json.Int(Json.Opt(wsMid, "queued"), 0) == 1000 &&
              Json.Int(Json.Opt(wsMid, "pending"), -1) == 500 &&
              Json.Int(Json.Opt(wsJson, "pending"), -1) == 250,
              "Optimizer.PipelineLine parses prepare-shaders PROGRESS and kelvaroq JSON progress lines");

        // Regression test 19: Wave 1 launcher optimizations (Bogdy V2.7/Wave64/no-double-cut, Clancy RAM/no-mimalloc, Standby guard, Kelvaroq AMD & GitHub, dstorage lock)
        var cfgBogdyEnv = typeof(Builds).GetMethod("ConfigureVictoryBogdyEnv", flags);
        string vbV27Root = Path.Combine(Paths.Builds, "victory-bogdy-v27-test");
        string vbV27Exe = Path.Combine(vbV27Root, "bin", "victory-amd.exe");
        Touch(vbV27Exe);
        File.WriteAllText(vbV27Exe, "BOGDY_GAME_DIR BOGDY_PIPELINE_PACK BOGDY_EMPTY_LIST_FAST BOGDY_AMD_KEPT_GHOSTS");
        var vbRdna3Psi = new ProcessStartInfo(vbV27Exe) { UseShellExecute = false };
        cfgBogdyEnv.Invoke(null, new object[] { vbRdna3Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, vbV27Root, vbV27Exe, "BOGDY_", "" });
        Check(vbRdna3Psi.EnvironmentVariables["BOGDY_HOST_MAX_WAVE"] == null &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_FSR_FG_PROXY"] == "0" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_VRAM_TARGET_PCT"] == "90" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_PIPELINE_PACK"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_EMPTY_LIST_FAST"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_HIRES_SLEEP"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_CONST_BARRIER_MERGE"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_ASYNC_SAVES"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_RETIRE_HOLD"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_IDLE_SCRATCH_FREE"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_EMPTY_HEAP_RELEASE_S"] == "10" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_AMD_KEPT_GHOSTS"] == "1" &&
              vbRdna3Psi.EnvironmentVariables["BOGDY_CARD_HEAP_AHEAD"] == "1",
              "Victory Bogdy V2.7 on RX 7600 uses Wave64 (no Wave32), target_pct=90 without --card-budget, and enables V2.7 switches");

        var vbNoDoubleCutPsi = new ProcessStartInfo(vbV27Exe) { UseShellExecute = false };
        cfgBogdyEnv.Invoke(null, new object[] { vbNoDoubleCutPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, vbV27Root, vbV27Exe, "BOGDY_", " --card-budget 7242 --stream-budget 2800" });
        Check(vbNoDoubleCutPsi.EnvironmentVariables["BOGDY_VRAM_TARGET_PCT"] == null,
              "Victory Bogdy removes BOGDY_VRAM_TARGET_PCT when --card-budget is present (no double VRAM cut)");

        var vbRdna4Psi = new ProcessStartInfo(vbV27Exe) { UseShellExecute = false };
        cfgBogdyEnv.Invoke(null, new object[] { vbRdna4Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 9070 XT" }, { "vramMb", 16384 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, vbV27Root, vbV27Exe, "BOGDY_", "" });
        Check(vbRdna4Psi.EnvironmentVariables["BOGDY_HOST_MAX_WAVE"] == "32" &&
              vbRdna4Psi.EnvironmentVariables["BOGDY_FSR_FG_PROXY"] == "1" &&
              vbRdna4Psi.EnvironmentVariables["BOGDY_FSR_FG_PROXY_HUDLESS"] == "1" &&
              vbRdna4Psi.EnvironmentVariables["BOGDY_VRAM_TARGET_PCT"] == "88",
              "Victory Bogdy V2.7 on RX 9070 XT (RDNA 4) enables Wave32 and FSR FG proxy");

        var vbRtxPsi = new ProcessStartInfo(vbV27Exe) { UseShellExecute = false };
        cfgBogdyEnv.Invoke(null, new object[] { vbRtxPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, vbV27Root, vbV27Exe, "BOGDY_", "" });
        Check(vbRtxPsi.EnvironmentVariables["BOGDY_HOST_MAX_WAVE"] == null &&
              vbRtxPsi.EnvironmentVariables["BOGDY_PIPELINE_PACK"] == "1" &&
              vbRtxPsi.EnvironmentVariables["BOGDY_AMD_KEPT_GHOSTS"] == null &&
              vbRtxPsi.EnvironmentVariables["BOGDY_VRAM_TARGET_PCT"] == null,
              "Victory Bogdy V2.7 on NVIDIA enables universal V2.7 flags without AMD-only overrides");

        string vbLegacyExe = Path.Combine(Paths.Builds, "victory-bogdy-v25-test", "bin", "victory-amd.exe");
        Touch(vbLegacyExe);
        File.WriteAllText(vbLegacyExe, "BOGDY_GAME_DIR LEGACY_V25");
        var vbLegacyPsi = new ProcessStartInfo(vbLegacyExe) { UseShellExecute = false };
        cfgBogdyEnv.Invoke(null, new object[] { vbLegacyPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, Path.Combine(Paths.Builds, "victory-bogdy-v25-test"), vbLegacyExe, "BOGDY_", "" });
        Check(vbLegacyPsi.EnvironmentVariables["BOGDY_PIPELINE_PACK"] == null,
              "Legacy Victory Bogdy binary without V2.7 markers does not receive V2.7 switches");

        var cfgClancyEnv = typeof(Builds).GetMethod("ConfigureClancyEnv", flags);
        var cl32Psi = new ProcessStartInfo(Path.Combine(Paths.Builds, "clancy", "bin", "clancy.exe")) { UseShellExecute = false };
        cfgClancyEnv.Invoke(null, new object[] { cl32Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 32768 } } } }, 12 });
        Check(cl32Psi.EnvironmentVariables["CLANCY_ALLOCATOR"] == null &&
              cl32Psi.EnvironmentVariables["CLANCY_MIMALLOC_PURGE_DELAY"] == null &&
              cl32Psi.EnvironmentVariables["CLANCY_TEXHEAP_MB"] == null &&
              cl32Psi.EnvironmentVariables["CLANCY_TEXHEAP_SIZED"] == "1" &&
              cl32Psi.EnvironmentVariables["CLANCY_DSTORAGE_WORKERS"] == "4" &&
              cl32Psi.EnvironmentVariables["CLANCY_KEEP_DRAWN_PIPELINES"] == "1" &&
              cl32Psi.EnvironmentVariables["CLANCY_KEEP_GRAPHICS_PIPELINES"] == null &&
              cl32Psi.EnvironmentVariables["CLANCY_DRAWN_CAP"] == null,
              "Clancy 8GB GPU + 32GB RAM removes mimalloc/TEXHEAP_MB=16, uses 4 dstorage workers & keeps drawn pipelines in RAM");
        var cl16Psi = new ProcessStartInfo(Path.Combine(Paths.Builds, "clancy", "bin", "clancy.exe")) { UseShellExecute = false };
        cfgClancyEnv.Invoke(null, new object[] { cl16Psi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } }, { "ram", new Map { { "totalMb", 16384 } } } }, 12 });
        Check(cl16Psi.EnvironmentVariables["CLANCY_KEEP_DRAWN_PIPELINES"] == "0" &&
              cl16Psi.EnvironmentVariables["CLANCY_KEEP_GRAPHICS_PIPELINES"] == "0" &&
              cl16Psi.EnvironmentVariables["CLANCY_DRAWN_CAP"] == "4000",
              "Clancy 16GB RAM caps drawn pipelines to protect commit");

        var shouldFlushStandby = typeof(Optimizer).GetMethod("ShouldFlushStandbyAndFileCache", flags);
        Check(!(bool)shouldFlushStandby.Invoke(null, new object[] { false, true, 32768L, 4096L, 86 }) &&
              !(bool)shouldFlushStandby.Invoke(null, new object[] { true, true, 32768L, 8192L, 75 }) &&
              (bool)shouldFlushStandby.Invoke(null, new object[] { false, true, 16384L, 1024L, 94 }) &&
              (bool)shouldFlushStandby.Invoke(null, new object[] { true, false, 32768L, 12000L, 60 }),
              "ShouldFlushStandbyAndFileCache protects DirectStorage file cache during gameplay on 32GB while allowing pre-launch & emergency 16GB flushes");

        Check(Kelvaroq.SiteUrl == "https://github.com/fablinoo/kelvaroq" &&
              Kelvaroq.DownloadUrl == "https://github.com/fablinoo/kelvaroq/releases" &&
              Kelvaroq.GitUrl == "https://github.com/fablinoo/kelvaroq",
              "Kelvaroq URLs point to official GitHub repository instead of retired domain");
        var cfgKelEnv = typeof(Builds).GetMethod("ConfigureKelvaroqEngineEnv", flags);
        var kelAmdPsi = new ProcessStartInfo(Path.Combine(Paths.Cache, "kelvaroq-engine.exe")) { UseShellExecute = false };
        cfgKelEnv.Invoke(null, new object[] { kelAmdPsi, new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vramMb", 8192 } } } }, "kelvaroq", Path.Combine(Paths.Builds, "kelvaroq"), Paths.Cache, Paths.Cache });
        var kelNvPsi = new ProcessStartInfo(Path.Combine(Paths.Cache, "kelvaroq-engine.exe")) { UseShellExecute = false };
        cfgKelEnv.Invoke(null, new object[] { kelNvPsi, new Map { { "gpu", new Map { { "name", "NVIDIA GeForce RTX 4070" }, { "vramMb", 12288 } } } }, "kelvaroq", Path.Combine(Paths.Builds, "kelvaroq"), Paths.Cache, Paths.Cache });
        Check(kelAmdPsi.EnvironmentVariables["KELVAROQ_INDIRECT_GUARD"] == "0" &&
              kelNvPsi.EnvironmentVariables["KELVAROQ_INDIRECT_GUARD"] == null,
              "ConfigureKelvaroqEngineEnv disables KELVAROQ_INDIRECT_GUARD on AMD without touching NVIDIA");

        var checkDsLock = typeof(Builds).GetMethod("CheckDstorageCacheUnlocked", flags);
        string dsTestCache = Path.Combine(Paths.Cache, "ds-lock-test");
        string dsIndex = Path.Combine(dsTestCache, "dstorage", "index.bin");
        Touch(dsIndex);
        File.WriteAllBytes(dsIndex, new byte[64]);
        checkDsLock.Invoke(null, new object[] { dsTestCache });
        bool dsLockCaught = false;
        using (FileStream holdLock = new FileStream(dsIndex, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { checkDsLock.Invoke(null, new object[] { dsTestCache }); }
            catch (TargetInvocationException ex) { dsLockCaught = ex.InnerException is IOException; }
        }
        Check(dsLockCaught, "CheckDstorageCacheUnlocked detects locked dstorage/index.bin before launch");

        // Six Apples Trainer integration tests
        TrainerIntegrationTests();

        // Zero-trace mod removal test
        string zModDir = Path.Combine(Workspace.ModsLocal, "dummy-zerotrace-mod");
        string zPayload = Path.Combine(zModDir, "payload", "plugins");
        Touch(Path.Combine(zPayload, "DummyTraceMod.asi"));
        File.WriteAllText(Path.Combine(zModDir, "mod.json"), "{\"id\":\"dummy-zerotrace-mod\",\"name\":\"DummyTraceMod\",\"origin\":\"local\",\"enabled\":true}");
        string zBuildPlugins = Path.Combine(Paths.Builds, "clancy", "bin", "plugins");
        Touch(Path.Combine(zBuildPlugins, "DummyTraceMod.ini"));
        Touch(Path.Combine(zBuildPlugins, "DummyTraceMod.log"));
        Touch(Path.Combine(zBuildPlugins, "DummyTraceMod", "state.json"));
        var zRes = LocalMods.Remove("dummy-zerotrace-mod");
        Check(Json.Bool(Json.Opt(zRes, "ok"), false), "LocalMods.Remove returns ok for zero-trace removal");
        Check(!Directory.Exists(zModDir), "LocalMods.Remove deletes source mod folder permanently");
        Check(!File.Exists(Path.Combine(zBuildPlugins, "DummyTraceMod.ini")) &&
              !File.Exists(Path.Combine(zBuildPlugins, "DummyTraceMod.log")) &&
              !Directory.Exists(Path.Combine(zBuildPlugins, "DummyTraceMod")),
              "LocalMods.Remove purges residual .ini/.log/subfolder traces across builds");
        bool hasRemovedBackup = Directory.Exists(Workspace.RemovedRoot) &&
            Directory.GetDirectories(Workspace.RemovedRoot, "dummy-zerotrace-mod*").Length > 0;
        Check(!hasRemovedBackup, "LocalMods.Remove leaves zero backup traces in mods-removed");

        Console.WriteLine("All HaruLauncher regression tests including external mod updates, VISE deployments, Six Apples Trainer, zero-trace removal & Wave 1 optimizations passed");
    }

    static void TrainerIntegrationTests()
    {
        // Build a minimal trainer fixture directory
        string trFix = Path.Combine(Paths.Cache, "trainer-fixture");
        string trEntry = Path.Combine(trFix, "scripts", "six_apples_trainer.luau");
        Touch(trEntry);
        File.WriteAllText(trEntry, "-- Six Apples Trainer fixture v1.0.0\n");
        File.WriteAllText(Path.Combine(trFix, "manifest.json"), "{\"version\":\"1.0.0\",\"channel\":\"stable\"}");

        var installRes = Trainer.InstallOrRepair(trFix, false);
        Check((bool)installRes["ok"] && Trainer.Installed, "Trainer installs cleanly from package directory");

        // Sync to a simulated VISE build (idempotent across repeated sync)
        string simBin = Path.Combine(Paths.Builds, "sim-vise-trainer", "bin");
        Touch(Path.Combine(simBin, "vise_core.dll"));
        Touch(Path.Combine(simBin, "plugins", "vise-luau.asi"));
        File.WriteAllText(Path.Combine(simBin, "vise.ini"), "[vise]\nenable_overlay = true\n");
        string staleShard = Path.Combine(simBin, "scripts", "lib", "six_apples_data_peds_old.luau");
        Touch(staleShard);
        File.WriteAllText(Path.Combine(simBin, "scripts", Trainer.ManagedIndexFileName), "lib/six_apples_data_peds_old.luau\n");
        Check(Trainer.SyncSingleBuild("sim-vise-trainer", simBin), "Trainer syncs to simulated VISE build");
        Check(!File.Exists(staleShard), "Trainer removes obsolete managed shard files on sync/upgrade");
        Check(Trainer.SyncSingleBuild("sim-vise-trainer", simBin), "Trainer repeat sync is idempotent");
        Check(File.Exists(Path.Combine(simBin, "scripts", "six_apples_trainer.luau")), "Trainer entry deployed");
        Check(File.Exists(Path.Combine(simBin, "scripts", ".data", Trainer.BridgeFileName)), "Trainer bridge config written");

        // Competing trainer purge & coexisting mod de-conflict checks when Six Apples Trainer is active
        Touch(Path.Combine(simBin, "plugins", "Kerosene.asi"));
        Touch(Path.Combine(simBin, "plugins", "Kerosene", "settings.ini"));
        Touch(Path.Combine(simBin, "plugins", "vise-menu.asi"));
        Check(LiveSync.IsCompetingTrainerRel("Kerosene.asi") &&
              LiveSync.IsCompetingTrainerRel("Kerosene/vehicles.txt") &&
              LiveSync.IsCompetingTrainerRel("MenyooDX12.dll") &&
              !LiveSync.IsCompetingTrainerRel("ExtendedShops.asi"),
              "IsCompetingTrainerRel identifies competing trainers without flagging immersion mods");
        Trainer.SyncSingleBuild("sim-vise-trainer", simBin);
        Check(!File.Exists(Path.Combine(simBin, "plugins", "Kerosene.asi")) &&
              !Directory.Exists(Path.Combine(simBin, "plugins", "Kerosene")) &&
              !File.Exists(Path.Combine(simBin, "plugins", "vise-menu.asi")),
              "Trainer purges Kerosene and vise-menu from active build");

        // Toggle per build disables deployed files while preserving package & settings
        Trainer.SetEnabled(false, "sim-vise-trainer", "default");
        Check(!Trainer.SyncSingleBuild("sim-vise-trainer", simBin), "Trainer disabled for specific build");
        Check(!File.Exists(Path.Combine(simBin, "scripts", "six_apples_trainer.luau")), "Trainer files removed cleanly when disabled");
        Trainer.SetEnabled(true, "sim-vise-trainer", "default");

        // Conflict diagnostics detect reserved keys (F7/F10/F4/Insert)
        Trainer.SaveSettings(new Map { { "hotkey", "F10" }, { "language", "pt-BR" }, { "adultOptIn", false }, { "adultConsentConfirmed", false } });
        var diag = Trainer.Diagnose("sim-vise-trainer");
        var conflicts = diag["hotkeyConflicts"] as Map[];
        Check(conflicts != null && conflicts.Length == 1, "Trainer diagnoses F10 hotkey conflict");
        Trainer.SaveSettings(new Map { { "hotkey", "F6" } });

        // Signed RSA + SHA-256 package verification & rejection tests
        string testZip = Path.Combine(Paths.Cache, "trainer-signed.zip");
        if (File.Exists(testZip)) File.Delete(testZip);
        string zipRoot = Path.Combine(Paths.Cache, "trainer-signed-src");
        if (Directory.Exists(zipRoot)) Directory.Delete(zipRoot, true);
        Touch(Path.Combine(zipRoot, "scripts", "six_apples_trainer.luau"));
        File.WriteAllText(Path.Combine(zipRoot, "scripts", "six_apples_trainer.luau"), "-- v1.0.1 signed\n");
        System.IO.Compression.ZipFile.CreateFromDirectory(zipRoot, testZip);
        string expectedHash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            expectedHash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(zipRoot, "scripts", "six_apples_trainer.luau")))).Replace("-", "").ToUpperInvariant();
        }
        string manifestJson = "{\"version\":\"1.0.1\",\"channel\":\"stable\",\"files\":{\"scripts/six_apples_trainer.luau\":\"" + expectedHash + "\"}}";

        using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider(2048))
        {
            string pubXml = rsa.ToXmlString(false);
            byte[] sigBytes = rsa.SignData(System.Text.Encoding.UTF8.GetBytes(manifestJson), System.Security.Cryptography.CryptoConfig.MapNameToOID("SHA256"));
            string sigB64 = Convert.ToBase64String(sigBytes);
            string goodOrigin = "https://github.com/haruzitz/six-apples-launcher/releases/download/v1.0.1/pkg.zip";

            Check((string)Trainer.ApplySignedPackage("https://evil.example/x.zip", testZip, manifestJson, sigB64, pubXml, false)["reason"] == "unapproved_origin", "Rejects unapproved origin");
            Check((string)Trainer.ApplySignedPackage(goodOrigin, testZip, manifestJson, Convert.ToBase64String(new byte[32]), pubXml, false)["reason"] == "invalid_signature", "Rejects invalid RSA signature");
            Check((bool)Trainer.ApplySignedPackage(goodOrigin, testZip, manifestJson, sigB64, pubXml, true)["rolledBack"], "Mid-swap failure rolls back safely");
            Check((bool)Trainer.ApplySignedPackage(goodOrigin, testZip, manifestJson, sigB64, pubXml, false)["ok"], "Valid signed update applies");
            Check((bool)Trainer.Rollback()["ok"], "Rollback restores previous trainer version");
        }

        // Uninstall preserving profiles keeps settings.json intact
        var unRes = Trainer.Uninstall(true);
        Check((bool)unRes["ok"] && !Trainer.Installed && File.Exists(Trainer.SettingsPath), "Uninstall preserves trainer user settings/profiles");

        // Non-redistribution & DMCA vodka redirect & hardware cache checks
        bool leakedCorote = false;
        foreach (var cb in Catalog.Builds(false))
        {
            string cid = Json.Str(Json.Opt(cb, "id"), "");
            string crepo = Json.Str(Json.Opt(cb, "repo"), "");
            if (string.Equals(cid, "corote", StringComparison.OrdinalIgnoreCase) ||
                crepo.IndexOf("Corote", StringComparison.OrdinalIgnoreCase) >= 0)
                leakedCorote = true;
        }
        Check(!leakedCorote && !Json.Bool(Json.Opt(Builds.DownloadRelease("corote", false), "ok"), true), "Private personal build is never advertised or redistributed in public catalog");
        Check(Updates.NormalizeRepoUrl("https://github.com/skuza-oss/vodka") == "https://git.gtahub.st/skuza/vodka", "Vodka DMCA repo redirects to git.gtahub.st");
        var hw1 = Hardware.Report();
        Check(hw1 != null && File.Exists(Path.Combine(Paths.State, "hardware-cache.json")), "Hardware report writes persistent hardware-cache.json");

        // VISE & Mod System regression tests
        ViseAndModSystemTests();
        // Resolution (LARP_RESOLUTION) & VODKA runtime provisioning regression tests
        ResolutionAndVodkaRuntimeTests();
        // Frankenstein official port integration tests
        FrankensteinIntegrationTests();
        CnfTests();
        KzioxTests();
        // Concurrency timeout & late-worker ObjectDisposedException regression tests
        ConcurrencyCrashSafetyTests();
        Console.WriteLine("Six Apples Trainer integration + Frankenstein flagship + hardware cache + vodka redirect + VISE/mod + resolution/runtime + concurrency safety passed");
    }

    static void ViseAndModSystemTests()
    {
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var selectBest = typeof(Mods).GetMethod("SelectBestModAsset", flags);
        var flatten = typeof(Mods).GetMethod("FlattenSingleFolder", flags);
        var collect = typeof(LiveSync).GetMethod("CollectPayloadFilesForBuild", flags);
        Check(selectBest != null && flatten != null && collect != null, "Reflection located VISE/mod helper methods");

        // 1. SelectBestModAsset prioritizes runner-bundle .zip, ignores .asi shadowing .zip, falls back to kelvaroq last
        var viseRel = new Map
        {
            {
                "assets",
                new System.Collections.Generic.List<Map>
                {
                    new Map { { "name", "helper.asi" }, { "browser_download_url", "https://example/helper.asi" } },
                    new Map { { "name", "VISE-Kelvaroq-0.9.8-windows-x64.zip" }, { "browser_download_url", "https://example/kelvaroq.zip" } },
                    new Map { { "name", "VISE-Runner-Bundle-0.9.8-windows-x64.zip" }, { "browser_download_url", "https://example/runner.zip" } }
                }
            }
        };
        var picked = (Map)selectBest.Invoke(null, new object[] { viseRel });
        Check(picked != null && (string)picked["name"] == "VISE-Runner-Bundle-0.9.8-windows-x64.zip", "SelectBestModAsset picks runner-bundle zip over kelvaroq and asi");

        var kelOnlyRel = new Map
        {
            {
                "assets",
                new System.Collections.Generic.List<Map>
                {
                    new Map { { "name", "VISE-Kelvaroq-0.9.8-windows-x64.zip" }, { "browser_download_url", "https://example/kelvaroq.zip" } }
                }
            }
        };
        var pickedKel = (Map)selectBest.Invoke(null, new object[] { kelOnlyRel });
        Check(pickedKel != null && (string)pickedKel["name"] == "VISE-Kelvaroq-0.9.8-windows-x64.zip", "SelectBestModAsset falls back to kelvaroq when it is the only zip");

        // 2. FlattenSingleFolder moves both files and nested subdirs and removes wrapper folder
        string flatTest = Path.Combine(Paths.Cache, "flatten-test");
        if (Directory.Exists(flatTest)) Directory.Delete(flatTest, true);
        string wrapper = Path.Combine(flatTest, "VISE-Runner-Bundle-0.9.8-windows-x64");
        Touch(Path.Combine(wrapper, "vise_core.dll"));
        Touch(Path.Combine(wrapper, "plugins", "vise-luau.asi"));
        Touch(Path.Combine(wrapper, "scripts", "lib", "prompt_helpers.luau"));
        flatten.Invoke(null, new object[] { flatTest });
        Check(File.Exists(Path.Combine(flatTest, "vise_core.dll")), "FlattenSingleFolder moves root files up");
        Check(File.Exists(Path.Combine(flatTest, "plugins", "vise-luau.asi")), "FlattenSingleFolder moves nested plugins dir up");
        Check(File.Exists(Path.Combine(flatTest, "scripts", "lib", "prompt_helpers.luau")), "FlattenSingleFolder moves nested scripts dir up");
        Check(!Directory.Exists(wrapper), "FlattenSingleFolder removes empty wrapper directory");

        // Structural single folder (scripts/) must NOT be flattened
        string structTest = Path.Combine(Paths.Cache, "flatten-struct-test");
        if (Directory.Exists(structTest)) Directory.Delete(structTest, true);
        Touch(Path.Combine(structTest, "scripts", "demo.luau"));
        flatten.Invoke(null, new object[] { structTest });
        Check(File.Exists(Path.Combine(structTest, "scripts", "demo.luau")), "FlattenSingleFolder preserves structural scripts/ folder");

        // 3. EnsureViseRuntime never downgrades a newer installed vise-bundle.json and honors forceNeedViseVfs
        string vBin = Path.Combine(Paths.Cache, "vise-nodowngrade-bin");
        if (Directory.Exists(vBin)) Directory.Delete(vBin, true);
        Touch(Path.Combine(vBin, "vise_core.dll"));
        Touch(Path.Combine(vBin, "xinput1_4.dll"));
        Touch(Path.Combine(vBin, "ViceHook.dll"));
        Touch(Path.Combine(vBin, "plugins", "vise-luau.asi"));
        Touch(Path.Combine(vBin, "plugins", "vise-vfs.asi"));
        Touch(Path.Combine(vBin, "scripts", "lib", "prompt_helpers.luau"));
        File.WriteAllText(Path.Combine(vBin, "vise-bundle.json"), "{\"version\":\"0.9.9\"}");
        Essentials.EnsureViseRuntime(vBin, true);
        Check(File.ReadAllText(Path.Combine(vBin, "vise-bundle.json")).Contains("0.9.9"), "EnsureViseRuntime never downgrades newer vise-bundle.json");
        Check(File.Exists(Path.Combine(vBin, "plugins", "vise-vfs.asi")), "EnsureViseRuntime keeps vise-vfs.asi when forceNeedViseVfs=true");

        // 4. Generic LiveSync collector routes sidecar .toml/.ini alongside top-level .asi to bin/plugins/ (additive)
        //    and blocks vise-menu.asi when allowViseMenu=false
        string genMod = Path.Combine(Paths.Cache, "gen-asi-sidecar");
        if (Directory.Exists(genMod)) Directory.Delete(genMod, true);
        Touch(Path.Combine(genMod, "LeonidaSub.asi"));
        Touch(Path.Combine(genMod, "LeonidaSub.toml"));
        Touch(Path.Combine(genMod, "LeonidaSub.extra.ini"));
        Touch(Path.Combine(genMod, "vise-menu.asi"));
        var dMods = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dScripts = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dPlugins = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dRoot = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dBuild = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addFiles = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tRoots = new System.Collections.Generic.List<string>();
        string simPlugins = Path.Combine(vBin, "plugins");
        string simMods = Path.Combine(vBin, "mods");
        collect.Invoke(null, new object[] { "leonida-sub", genMod, vBin, simMods, simPlugins, simMods,
            dMods, dScripts, dPlugins, dRoot, dBuild, addFiles, tRoots, false, true, false });
        Check(dPlugins.ContainsKey("LeonidaSub.asi"), "Top-level .asi routed to bin/plugins/");
        Check(!dPlugins.ContainsKey("vise-menu.asi") && !dMods.ContainsKey("vise-menu.asi"), "vise-menu.asi suppressed when allowViseMenu=false");
        Check(addFiles.ContainsKey(Path.Combine(simPlugins, "LeonidaSub.toml")), "Sidecar .toml routed as additive to bin/plugins/");
        Check(addFiles.ContainsKey(Path.Combine(simPlugins, "LeonidaSub.extra.ini")), "Sidecar .ini routed as additive to bin/plugins/");
        Check(!dMods.ContainsKey("LeonidaSub.toml"), "Sidecar .toml does not leak into bin/mods/");

        // 5. VISE Runner Bundle payload never leaks core files or vise-menu.asi through LiveSync
        string viseModDir = Path.Combine(Paths.Cache, "vx-vise-fixture");
        if (Directory.Exists(viseModDir)) Directory.Delete(viseModDir, true);
        File.WriteAllText(Path.Combine(Paths.Ensure(viseModDir), "vise-bundle.json"), "{\"version\":\"0.9.9\"}");
        Touch(Path.Combine(viseModDir, "xinput1_4.dll"));
        Touch(Path.Combine(viseModDir, "vise_core.dll"));
        Touch(Path.Combine(viseModDir, "ViceHook.dll"));
        Touch(Path.Combine(viseModDir, "plugins", "vise-luau.asi"));
        Touch(Path.Combine(viseModDir, "plugins", "vise-menu.asi"));
        Touch(Path.Combine(viseModDir, "plugins", "vise-mnk.asi"));
        var vMods = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var vScripts = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var vPlugins = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var vRoot = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var vBuild = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var vAdd = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        collect.Invoke(null, new object[] { "vx-vise", viseModDir, vBin, simMods, simPlugins, simMods,
            vMods, vScripts, vPlugins, vRoot, vBuild, vAdd, new System.Collections.Generic.List<string>(), false, true, false });
        Check(vPlugins.Count == 0 && vMods.Count == 0 && vScripts.Count == 0, "LiveSync skips VISE core files owned by EnsureViseRuntime");
        Console.WriteLine("VISE & mod system regression tests passed");
    }

    static void ResolutionAndVodkaRuntimeTests()
    {
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var cfgVodka = typeof(Builds).GetMethod("ConfigureVodkaForProfileWithPrefix", flags);
        var isD3dAtLeast = typeof(Builds).GetMethod("IsD3D12CoreAtLeast", flags);
        var pipeLine = typeof(Optimizer).GetMethod("PipelineLine", flags);
        Check(cfgVodka != null && isD3dAtLeast != null && pipeLine != null, "Reflection located resolution/runtime helper methods");

        var hw = new Map { { "gpu", new Map { { "name", "AMD Radeon RX 7600" }, { "vendor", "amd" }, { "vramMb", 8192 } } } };

        // 1. Stock vodka.exe receives LARP_RESOLUTION when configured, and omits it on default
        {
            string stockRoot = Path.Combine(Paths.Builds, "test-stock-vodka");
            string stockExe = Path.Combine(stockRoot, "bin", "vodka.exe");
            Touch(stockExe);
            string stockIni = Path.Combine(stockRoot, "data", "7952987A", "settings.ini");
            Touch(stockIni);

            File.WriteAllText(stockIni, "[picture]\nresolution = 2560x1440\n");
            var psiSet = new ProcessStartInfo(stockExe) { UseShellExecute = false };
            psiSet.EnvironmentVariables["LARP_RESOLUTION"] = "stale";
            cfgVodka.Invoke(null, new object[] { psiSet, hw, stockRoot, "LARP_" });
            Check(psiSet.EnvironmentVariables["LARP_RESOLUTION"] == "2560x1440", "vodka.exe passes LARP_RESOLUTION=2560x1440");

            File.WriteAllText(stockIni, "[picture]\nresolution = default\n");
            var psiDef = new ProcessStartInfo(stockExe) { UseShellExecute = false };
            psiDef.EnvironmentVariables["LARP_RESOLUTION"] = "stale";
            cfgVodka.Invoke(null, new object[] { psiDef, hw, stockRoot, "LARP_" });
            Check(string.IsNullOrEmpty(psiDef.EnvironmentVariables["LARP_RESOLUTION"]), "vodka.exe removes LARP_RESOLUTION when set to default");

            File.WriteAllText(stockIni, "[picture]\nframe_rate = 60\n");
            var psiOmit = new ProcessStartInfo(stockExe) { UseShellExecute = false };
            psiOmit.EnvironmentVariables["LARP_RESOLUTION"] = "stale";
            cfgVodka.Invoke(null, new object[] { psiOmit, hw, stockRoot, "LARP_" });
            Check(string.IsNullOrEmpty(psiOmit.EnvironmentVariables["LARP_RESOLUTION"]), "vodka.exe removes LARP_RESOLUTION when omitted");
        }

        // 2. External custom (vodka-custom) also receives LARP_RESOLUTION
        string customRoot = Path.Combine(Paths.Builds, Id);
        string customExe = Path.Combine(customRoot, "vodka-custom.exe");
        Touch(customExe);
        string customIni = Path.Combine(customRoot, "data", "7952987A", "settings.ini");
        Touch(customIni);
        File.WriteAllText(customIni, "[picture]\nresolution = 2560x1440\n");
        var psiCustom = new ProcessStartInfo(customExe) { UseShellExecute = false };
        cfgVodka.Invoke(null, new object[] { psiCustom, hw, customRoot, "LARP_" });
        Check(psiCustom.EnvironmentVariables["LARP_RESOLUTION"] == "2560x1440", "vodka-custom passes LARP_RESOLUTION=2560x1440");

        // 3. Graphics.SaveQuickOption updates settings.ini & settings.xml resolution without altering motionBlur,
        //    and normalizes upscaler=taa -> off on VODKA-schema builds
        string vodkaTestRoot = Path.Combine(Paths.Builds, "vodka-test");
        string vodkaTestExe = Path.Combine(vodkaTestRoot, "bin", "vodka.exe");
        Touch(vodkaTestExe);
        string vodkaTestXml = Path.Combine(vodkaTestRoot, "data", "7952987A", "storage", "settings", "settings.xml");
        Touch(vodkaTestXml);
        File.WriteAllText(vodkaTestXml, "<settings><video><resolutionFullscreen>3840x2160</resolutionFullscreen><resolutionWindowed>1920x1080</resolutionWindowed></video><graphics><motionBlur value=\"true\"/></graphics></settings>");
        string vodkaTestIni = Path.Combine(vodkaTestRoot, "data", "7952987A", "settings.ini");
        Touch(vodkaTestIni);
        File.WriteAllText(vodkaTestIni, "[picture]\nframe_rate = 60\n");

        var qRes = Graphics.SaveQuickOption("vodka-test", "resolution", "2560x1440");
        Check((bool)qRes["ok"] && (string)qRes["value"] == "2560x1440", "SaveQuickOption resolution succeeded");
        string updatedXml = File.ReadAllText(vodkaTestXml);
        Check(updatedXml.Contains("<resolutionFullscreen>2560x1440</resolutionFullscreen>") &&
              updatedXml.Contains("<resolutionWindowed>2560x1440</resolutionWindowed>") &&
              updatedXml.Contains("<motionBlur value=\"true\"/>"),
              "SaveQuickOption resolution updates settings.xml cleanly while preserving motionBlur");
        Check(File.ReadAllText(vodkaTestIni).Contains("resolution = 2560x1440"), "SaveQuickOption resolution updates settings.ini");

        var qUp = Graphics.SaveQuickOption("vodka-test", "upscaler", "taa");
        Check((bool)qUp["ok"] && (string)qUp["value"] == "off", "SaveQuickOption normalizes upscaler=taa to off for VODKA schema");
        Check(File.ReadAllText(vodkaTestIni).Contains("upscaler = off"), "SaveQuickOption writes upscaler = off into settings.ini");

        // 4. IsD3D12CoreAtLeast checks real 1.620.2 DLL when available, rejects missing/dummy files
        string dummyD3d = Path.Combine(Paths.Cache, "dummy-d3d12core.dll");
        Touch(dummyD3d);
        File.WriteAllText(dummyD3d, "not a pe");
        Check(!(bool)isD3dAtLeast.Invoke(null, new object[] { dummyD3d, 620 }), "IsD3D12CoreAtLeast rejects non-PE dummy file");
        Check(!(bool)isD3dAtLeast.Invoke(null, new object[] { Path.Combine(Paths.Cache, "missing-d3d12core.dll"), 620 }), "IsD3D12CoreAtLeast rejects missing file");

        string realD3d = @"d:\GTAVI\HaruLauncher\cache\runtimes\D3D12\D3D12Core.dll";
        string realSdl = @"d:\GTAVI\HaruLauncher\cache\runtimes\SDL3.dll";
        if (File.Exists(realD3d))
        {
            Check((bool)isD3dAtLeast.Invoke(null, new object[] { realD3d, 620 }), "IsD3D12CoreAtLeast accepts real D3D12Core.dll 1.620.2");

            // 5. PreparePortDependencies offline local-seeding for VODKA (no scripts/get-runtimes.ps1)
            string donorBin = Path.Combine(Paths.Builds, "donor-seed", "bin");
            Directory.CreateDirectory(Path.Combine(donorBin, "D3D12"));
            File.Copy(realD3d, Path.Combine(donorBin, "D3D12", "D3D12Core.dll"), true);
            byte[] bigDummy = new byte[120000];
            if (File.Exists(realSdl)) File.Copy(realSdl, Path.Combine(donorBin, "SDL3.dll"), true);
            else File.WriteAllBytes(Path.Combine(donorBin, "SDL3.dll"), bigDummy);
            Directory.CreateDirectory(Path.Combine(donorBin, "fsr"));
            File.WriteAllBytes(Path.Combine(donorBin, "fsr", "amd_fidelityfx_loader_dx12.dll"), bigDummy);
            Directory.CreateDirectory(Path.Combine(donorBin, "xess"));
            File.WriteAllBytes(Path.Combine(donorBin, "xess", "libxess.dll"), bigDummy);

            string targetVodka = Path.Combine(Paths.Builds, "vodka-seed-test");
            string targetExe = Path.Combine(targetVodka, "bin", "vodka.exe");
            Touch(targetExe);
            string depWarn = Builds.PreparePortDependencies("vodka-seed-test", targetVodka, targetExe);
            Check(string.IsNullOrEmpty(depWarn), "PreparePortDependencies offline seed returned no warning: " + depWarn);
            Check((bool)isD3dAtLeast.Invoke(null, new object[] { Path.Combine(targetVodka, "bin", "D3D12", "D3D12Core.dll"), 620 }), "PreparePortDependencies seeded D3D12Core.dll >= 620");
            Check(File.Exists(Path.Combine(targetVodka, "bin", "SDL3.dll")), "PreparePortDependencies seeded SDL3.dll");
            Check(File.Exists(Path.Combine(targetVodka, "bin", "fsr", "amd_fidelityfx_loader_dx12.dll")), "PreparePortDependencies seeded FSR loader");
            Check(File.Exists(Path.Combine(targetVodka, "bin", "xess", "libxess.dll")), "PreparePortDependencies seeded XeSS");
        }

        // 6. Optimizer.PipelineLine captures 0x887E0003 D3D12 error into WarmupState()["error"]
        pipeLine.Invoke(null, new object[] { "Error: The D3D12 SDK version configuration of the host exe is invalid. (0x887E0003)" });
        string capturedErr = (string)Optimizer.WarmupState()["error"];
        Check(!string.IsNullOrEmpty(capturedErr) && capturedErr.Contains("0x887E0003") && capturedErr.Contains("D3D12"),
              "PipelineLine captures D3D12 0x887E0003 error message: " + capturedErr);

        Console.WriteLine("Resolution (LARP_RESOLUTION) & VODKA runtime regression tests passed");
    }

    static byte[] Manifest(bool cnf, params string[] parts)
    {
        var ms = new MemoryStream();
        for (int i = 0; i < parts.Length; i++)
        {
            if (cnf && i == 2) ms.Write(BitConverter.GetBytes(parts.Length - 2), 0, 4);
            var b = System.Text.Encoding.UTF8.GetBytes(parts[i]);
            ms.Write(BitConverter.GetBytes(b.Length), 0, 4); ms.Write(b, 0, b.Length);
        }
        return ms.ToArray();
    }

    static void KzioxTests()
    {
        string src = Path.Combine(Paths.Root, "kz-src"), big = Path.Combine(Paths.Root, "kziox-real-3-4_1.zip"), fix = Path.Combine(Paths.Root, "kziox-real-3-4_2.zip");
        Touch(Path.Combine(src, "KZIOX REAL", "scripts", "kziox.luau"));
        Touch(Path.Combine(src, "KZIOX REAL", "plugins", "kziox.txt"));
        System.IO.Compression.ZipFile.CreateFromDirectory(src, fix);
        var noise = new byte[101 * 1024 * 1024]; new Random(1).NextBytes(noise);
        Directory.CreateDirectory(Path.Combine(src, "KZIOX REAL", "mods"));
        File.WriteAllBytes(Path.Combine(src, "KZIOX REAL", "mods", "tex.bin"), noise);
        System.IO.Compression.ZipFile.CreateFromDirectory(src, big, System.IO.Compression.CompressionLevel.NoCompression, false);
        var import = typeof(Kziox).GetMethod("Import", BindingFlags.Static | BindingFlags.NonPublic);
        Func<string, bool> run = f => Json.Bool(Json.Opt((System.Collections.Generic.Dictionary<string, object>)import.Invoke(null, new object[] { f, Path.GetFileName(f), false }), "ok"), false);
        string off = Path.Combine(Workspace.ModsLocal, "lc-kziox-real.disabled");
        Check(!run(fix) && !Directory.Exists(off), "KZIOX fix alone is refused");
        Check(run(big) && File.Exists(Path.Combine(off, "payload", "mods", "tex.bin")), "KZIOX installs turned off");
        Check(run(fix) && File.Exists(Path.Combine(off, "payload", "mods", "tex.bin")) && File.Exists(fix), "KZIOX fix keeps the full pack and the user's file");
        Check(Json.Bool(Json.Opt(LocalMods.Toggle("lc-kziox-real", true), "ok"), false) && File.Exists(Path.Combine(Paths.Builds, "cnf", "bin", "scripts", "kziox.luau")), "KZIOX reaches the ports when turned on");
        LocalMods.Toggle("lc-kziox-real", false);
        Check(!File.Exists(Path.Combine(Paths.Builds, "cnf", "bin", "scripts", "kziox.luau")), "KZIOX leaves the ports when turned off");
        Check(Kziox.IsNewer("3.5", "3.4 + fix") && !Kziox.IsNewer("3.4", "3.4 + fix") && !Kziox.IsNewer("", "3.4"), "KZIOX version order");
        string real = Environment.GetEnvironmentVariable("KZIOX_TEST_DIR");
        if (!string.IsNullOrEmpty(real))
        {
            Check(Kziox.LatestVersion() == "3.4", "KZIOX release lookup: " + Kziox.LatestVersion());
            var r = Kziox.ImportFiles(Directory.GetFiles(real, "*.zip").ToList(), "real", "3.4", true, false);
            Check(Json.Bool(Json.Opt(r, "ok"), false), "real KZIOX installs: " + Json.Str(Json.Opt(r, "error"), ""));
            LocalMods.Toggle("lc-kziox-real", true);
            string bin = Path.Combine(Paths.Builds, "cnf", "bin");
            Console.WriteLine("real KZIOX: textures in bin/mods=" + Directory.GetFiles(bin, "*.dgtex", SearchOption.AllDirectories).Length +
                " of " + Directory.GetFiles(Path.Combine(Workspace.ModsLocal, "lc-kziox-real"), "*.dgtex", SearchOption.AllDirectories).Length +
                ", build/mods=" + Directory.GetFiles(Path.Combine(Paths.Builds, "cnf"), "*.dgtex", SearchOption.AllDirectories).Length);
            Check(File.Exists(Path.Combine(bin, "plugins", "kz-neural.asi")) && File.Exists(Path.Combine(bin, "plugins", "kz-neural.kzn")) &&
                File.Exists(Path.Combine(bin, "scripts", "lib", "kz_app.luau")) && File.Exists(Path.Combine(bin, "scripts", "kz_real", "app.png")), "real KZIOX files reach the port");
            Console.WriteLine("vfs=" + File.Exists(Path.Combine(bin, "plugins", "vise-vfs.asi")) + " bundle=" + File.Exists(Path.Combine(bin, "vise-bundle.json")));
            Check(File.Exists(Path.Combine(bin, "plugins", "vise-mnk.asi")) && File.Exists(Path.Combine(bin, "plugins", "vise-mnk.ini")), "CNF keeps the virtual pad that carries its input");
            LocalMods.Toggle("lc-kziox-real", false);
        }
        if (Environment.GetEnvironmentVariable("KZIOX_TEST_DOWNLOAD") == "1")
        {
            Directory.Delete(off, true);
            Kziox.InstallFromGitHub();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (Json.Bool(Json.Opt(Kziox.State(), "installBusy"), false) && clock.Elapsed.TotalMinutes < 8) System.Threading.Thread.Sleep(500);
            var st = Kziox.State();
            Check(Json.Bool(Json.Opt(st, "installed"), false) && !Json.Bool(Json.Opt(st, "enabled"), true) && Json.Str(Json.Opt(st, "version"), "") == "3.4",
                "KZIOX one-click download: " + Json.Str(Json.Opt(st, "installError"), ""));
            Console.WriteLine("KZIOX one-click download passed in " + (int)clock.Elapsed.TotalSeconds + "s");
        }
        Directory.Delete(off, true);
        Console.WriteLine("KZIOX install tests passed");
    }

    static void CnfTests()
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        Func<string, object[], object> call = (n, a) => typeof(Cnf).GetMethod(n, flags).Invoke(null, a);
        string pkg = Environment.GetEnvironmentVariable("CNF_TEST_PACKAGE");
        string exe = Path.Combine(Paths.Builds, "cnf", "bin", "cnf.exe");
        if (!string.IsNullOrEmpty(pkg))
        {
            var r = Cnf.Install(pkg, false);
            Check(Json.Bool(Json.Opt(r, "ok"), false), "real CNF package installs: " + Json.Str(Json.Opt(r, "error"), ""));
        }
        else Touch(exe);
        Check(File.Exists(exe) && Builds.PreparePortDependencies("cnf", Path.Combine(Paths.Builds, "cnf"), exe) == "", "CNF keeps its runtimes");
        string root = (string)typeof(Cnf).GetProperty("GameSaveRoot", flags).GetValue(null, null);
        Check(root.StartsWith(Paths.Root), "CNF tests are isolated");
        if (Directory.Exists(root)) Directory.Delete(root, true); // the install already exported the shared vault
        string vault = Path.Combine(Paths.Root, "cnf-vault"), scid = "00000000-0000-0000-0000-00007952987a";
        string vs = Path.Combine(vault, "saves", "0009000000000001", scid, "SARC0000~f3a9b4e1a0576c96");
        string cs = Path.Combine(root, "000900002C4E0001", "scid-" + scid, "f3a9b4e1a0576c96");
        string[] parts = { "SARC0000", "SARC0000", "Save Game Data", "Save Game Header" };
        var old = DateTime.UtcNow.AddHours(-2);
        Action<string, bool, string, DateTime> put = (dir, cnf, data, time) =>
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "manifest"), Manifest(cnf, parts));
            File.WriteAllText(Path.Combine(dir, "0"), data); File.WriteAllText(Path.Combine(dir, "1"), "header");
            foreach (var f in Directory.GetFiles(dir)) File.SetLastWriteTimeUtc(f, time);
        };
        put(Path.Combine(vs, "v12"), false, "vault", old);
        Check((int)call("ExportSaves", new object[] { vault }) == 1, "CNF export");
        Check(Convert.ToBase64String(File.ReadAllBytes(Path.Combine(cs, "v1", "manifest"))) == Convert.ToBase64String(Manifest(true, parts)) &&
              File.ReadAllText(Path.Combine(cs, "v1", "0")) == "vault", "CNF slot name and manifest");
        Check((int)call("ExportSaves", new object[] { vault }) == 0 && (int)call("ImportSaves", new object[] { vault }) == 0, "CNF sync is stable");
        put(Path.Combine(cs, "v2"), true, "played", old.AddHours(1));
        Check((int)call("ImportSaves", new object[] { vault }) == 1, "CNF import");
        Check(File.ReadAllText(Path.Combine(vs, "v13", "0")) == "played" &&
              Convert.ToBase64String(File.ReadAllBytes(Path.Combine(vs, "v13", "manifest"))) == Convert.ToBase64String(Manifest(false, parts)) &&
              BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(vs, "v13", "blobs")), 0) == 2, "CNF import converts manifest");
        Check((int)call("ExportSaves", new object[] { vault }) == 0, "CNF round trip is stable");
        File.WriteAllText(Path.Combine(cs, "v2", "manifest"), "broken");
        Check((int)call("ImportSaves", new object[] { vault }) == 0 && File.ReadAllText(Path.Combine(vs, "v13", "0")) == "played", "damaged CNF save never reaches the vault");
        call("ClearSaves", new object[0]);
        Check(!Directory.Exists(root) && Directory.GetDirectories(Paths.Backups, "cnf-replaced-*").Length == 1, "CNF clear keeps a backup");
        Check((int)call("ExportSaves", new object[] { vault }) == 1, "CNF refilled after clear");
        Console.WriteLine("CNF save conversion tests passed");
    }

    static void FrankensteinIntegrationTests()
    {
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var detectPrefix = typeof(Builds).GetMethod("DetectRunnerEnvPrefix", flags);
        var usesLarp = typeof(Builds).GetMethod("UsesLarpCliProtocol", flags);
        var isVodkaSchema = typeof(Builds).GetMethod("IsVodkaSchemaBuild", flags);
        Check(detectPrefix != null && usesLarp != null && isVodkaSchema != null, "Reflection located Frankenstein helper methods");

        // 1. FrankensteinFeaturedBuild sits at index 0 of Catalog.Builds with exclusive=true
        var cat = Catalog.Builds(false);
        Check(cat.Count > 0 && (string)cat[0]["id"] == "frankenstein" &&
              (string)cat[0]["repo"] == "luiksksk/frankenstein" &&
              (bool)cat[0]["exclusive"],
              "Frankenstein official port is featured at index 0");

        // 2. SelectBuildPackage selects frankenstein.exe over codigo-fonte.zip / pecas-para-compilar.zip
        var assets = new System.Collections.Generic.List<Map>
        {
            new Map { { "name", "codigo-fonte.zip" }, { "size", 23600347L }, { "browser_download_url", "https://example/codigo-fonte.zip" } },
            new Map { { "name", "pecas-para-compilar.zip" }, { "size", 3226838L }, { "browser_download_url", "https://example/pecas.zip" } },
            new Map { { "name", "frankenstein.exe" }, { "size", 50195456L }, { "browser_download_url", "https://example/frankenstein.exe" } },
            new Map { { "name", "SHA256SUMS.txt" }, { "size", 256L }, { "browser_download_url", "https://example/SHA256SUMS.txt" } },
            new Map { { "name", "update.txt" }, { "size", 204L }, { "browser_download_url", "https://example/update.txt" } }
        };
        var plan = Builds.SelectBuildPackage(assets, "amd", false, false);
        Check(plan != null && plan.DisplayName == "frankenstein.exe" && plan.Kind == "exe",
              "SelectBuildPackage selects frankenstein.exe and skips source/parts zips");

        // 3. Suspect Native protocol & env prefix detection
        string fExe = Path.Combine(Paths.Builds, "frankenstein", "bin", "frankenstein.exe");
        Touch(fExe);
        Check(Builds.IsFrankensteinBuild("frankenstein", fExe), "IsFrankensteinBuild matches id & exe");
        Check(Builds.IsSuspectNativeBuild("frankenstein", fExe), "IsSuspectNativeBuild matches Frankenstein");
        Check((string)detectPrefix.Invoke(null, new object[] { "frankenstein", fExe }) == "SUSPECT_NATIVE_", "DetectRunnerEnvPrefix returns SUSPECT_NATIVE_");
        Check(!(bool)usesLarp.Invoke(null, new object[] { "frankenstein", fExe }), "Frankenstein does NOT use LARP --execute protocol");
        Check(!(bool)isVodkaSchema.Invoke(null, new object[] { "frankenstein", fExe }), "Frankenstein is NOT classified as VODKA schema");

        Console.WriteLine("Frankenstein official port integration tests passed");
    }

    static void ConcurrencyCrashSafetyTests()
    {
        var asyncType = typeof(Builds).Assembly.GetType("HaruLauncher.AsyncWork");
        Check(asyncType != null, "Located AsyncWork helper type");
        var runParallel = asyncType.GetMethod("RunParallelWithTimeout", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Check(runParallel != null, "Located RunParallelWithTimeout method");

        // 1. Timeout + throwing worker + slow late-completing workers must NEVER throw ObjectDisposedException
        int completedCount = 0;
        Action<int>[] slowTasks = new Action<int>[6];
        for (int i = 0; i < slowTasks.Length; i++)
        {
            slowTasks[i] = delegate (int idx)
            {
                if (idx == 0)
                {
                    System.Threading.Thread.Sleep(5);
                    System.Threading.Interlocked.Increment(ref completedCount);
                }
                else if (idx == 1)
                {
                    throw new InvalidOperationException("simulated worker boom");
                }
                else
                {
                    System.Threading.Thread.Sleep(180);
                    System.Threading.Interlocked.Increment(ref completedCount);
                }
            };
        }
        bool timedResult = (bool)runParallel.Invoke(null, new object[] { slowTasks, 2, 40, "test.timeout" });
        Check(!timedResult, "RunParallelWithTimeout returns false on timeout without blocking indefinitely");

        // Wait for all 5 non-throwing workers to finish AFTER timeout (verifying sem.Release & allDone.Set succeed)
        var sw = Stopwatch.StartNew();
        while (System.Threading.Thread.VolatileRead(ref completedCount) < 5 && sw.ElapsedMilliseconds < 2500)
        {
            System.Threading.Thread.Sleep(25);
        }
        Check(System.Threading.Thread.VolatileRead(ref completedCount) == 5,
              "All non-throwing workers finished cleanly after timeout without ObjectDisposedException (got " + completedCount + "/5)");

        // 2. Normal completion within timeout returns true and executes every item
        int fastCount = 0;
        Action<int>[] fastTasks = new Action<int>[5];
        for (int i = 0; i < fastTasks.Length; i++)
        {
            fastTasks[i] = delegate (int idx)
            {
                System.Threading.Thread.Sleep(5);
                System.Threading.Interlocked.Increment(ref fastCount);
            };
        }
        bool fastResult = (bool)runParallel.Invoke(null, new object[] { fastTasks, 3, 2000, "test.fast" });
        Check(fastResult && System.Threading.Thread.VolatileRead(ref fastCount) == 5,
              "RunParallelWithTimeout returns true when all workers finish within timeout");

        Console.WriteLine("Concurrency timeout & late-worker safety regression tests passed");
        GameRootTests();
    }

    static void GameRootTests()
    {
        string work = Path.Combine(Path.GetTempPath(), "Haru root " + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(work, "game"), bin = Path.Combine(work, "bin");
        string title = Path.Combine(game, "game_scarlett_master.exe"), big = Path.Combine(game, "pack", "a", "big.rpf");
        Touch(title); Touch(big);
        using (FileStream f = File.OpenWrite(title)) f.SetLength(17 * 1024 * 1024);
        using (FileStream f = File.OpenWrite(big)) f.SetLength(17 * 1024 * 1024);
        File.WriteAllText(Path.Combine(game, "msvcp140.dll"), "game");
        Touch(Path.Combine(game, "xinput1_4.dll"));
        Touch(Path.Combine(game, "mods", "other.dll"));
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "xinput1_4.dll"), "vise");
        File.WriteAllText(Path.Combine(bin, "port.dll"), "port");

        string first = GameRoot.Prepare(game, bin);
        Check(first == Path.Combine(bin, "game_scarlett_master.exe") && File.Exists(first), "Port gets a game root of its own");
        Check(new FileInfo(Path.Combine(bin, "pack", "a", "big.rpf")).Length == 17 * 1024 * 1024, "Nested game files are placed");
        Check(File.ReadAllText(Path.Combine(bin, "xinput1_4.dll")) == "vise" && !Directory.Exists(Path.Combine(bin, "mods")), "Mods in the real root do not leak");
        File.WriteAllText(Path.Combine(bin, "msvcp140.dll"), "changed");
        Check(File.ReadAllText(Path.Combine(game, "msvcp140.dll")) == "game", "Writing a small file leaves the game alone");

        File.Delete(big);
        Check(GameRoot.Prepare(game, bin) == first && !File.Exists(Path.Combine(bin, "pack", "a", "big.rpf")), "Files gone from the game are removed");
        Check(File.ReadAllText(Path.Combine(bin, "msvcp140.dll")) == "game", "Changed copies are refreshed");
        Check(File.ReadAllText(Path.Combine(bin, "port.dll")) == "port", "The port's own files are kept");

        typeof(Builds).GetMethod("DeleteDirectoryRobust", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { bin, null });
        Check(!Directory.Exists(bin) && new FileInfo(title).Length == 17 * 1024 * 1024 && File.Exists(Path.Combine(game, "msvcp140.dll")), "Removing the port keeps the game");
        Directory.Delete(work, true);
        Console.WriteLine("Game root tests passed");
    }
}

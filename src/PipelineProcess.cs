using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HaruLauncher
{
    // A renderer can explicitly show its window despite SW_HIDE. Never switch to this desktop.
    public sealed class PipelineProcess : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Startup {
            public int size;
            public string reserved, desktop, title;
            public int x,y,w,h,cols,rows,fill,flags;
            public short show,reservedLength;
            public IntPtr reservedData,input,output,error;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Handles { public IntPtr process,thread; public int pid,tid; }
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateProcess(string exe,StringBuilder command,IntPtr ps,IntPtr ts,bool inherit,
            int flags,IntPtr env,string cwd,ref Startup info,out Handles handles);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,int ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out int code);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr h,int code);
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr hDesktop, EnumWindowsProc lpfn, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        IntPtr desktop, process;
        public int Pid;
        public bool SelfExits = true;
        private DateTime closeRequestedUtc = DateTime.MinValue;
        public static int SafePreloadThreads(string vendor, int logicalCores, int ramMb, bool translateOnly)
        {
            string v = (vendor ?? "").Trim().ToLowerInvariant();
            int cores = logicalCores > 0 ? logicalCores : Environment.ProcessorCount;
            if (cores < 2) cores = 2;
            if (translateOnly)
            {
                int tCap = (ramMb > 0 && ramMb < 16000) ? Math.Min(6, cores - 1) : Math.Min(16, cores - 1);
                return Math.Max(2, tCap);
            }
            // AMD amdxc64 crashes when too many concurrent D3D12 PSO compiles run at once (clancy #208)
            int cap = v == "amd" ? 8 : 16;
            if (ramMb > 0 && ramMb < 16000)
                cap = Math.Min(cap, v == "amd" ? 4 : 6);
            int target = Math.Max(2, cores - 2);
            return Math.Max(2, Math.Min(cap, target));
        }

        // Forks keep the upstream environment prefix even when the repository changes.
        internal static string Protocol(string exe)
        {
            bool selfExits, hasPrepare;
            return Protocol(exe, out selfExits, out hasPrepare);
        }
        internal static string Protocol(string exe, out bool selfExits, out bool hasPrepareShaders)
        {
            selfExits = false;
            hasPrepareShaders = false;
            if (!File.Exists(exe)) return "";

            string leaf = Path.GetFileName(exe) ?? "";
            string exeDir = Path.GetDirectoryName(exe) ?? "";
            if (string.Equals(leaf, "kelvaroq-cli.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "kelvaroq-engine.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "kelvaroq.exe", StringComparison.OrdinalIgnoreCase))
            {
                string cli = Path.Combine(exeDir, "kelvaroq-cli.exe");
                if (string.Equals(leaf, "kelvaroq-cli.exe", StringComparison.OrdinalIgnoreCase) || File.Exists(cli))
                {
                    selfExits = true;
                    hasPrepareShaders = true;
                    return "KELVAROQ_";
                }
            }

            bool preloadExit = false, vodkaDone = false, prepare = false;
            var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var stream=File.OpenRead(exe)) {
                byte[] bytes=new byte[131072];
                int n;
                string tail="";
                while ((n=stream.Read(bytes,0,bytes.Length))>0) {
                    string data=tail+Encoding.ASCII.GetString(bytes,0,n);
                    if (data.Contains("CLANCY_PRELOAD")) prefixes.Add("CLANCY_");
                    if (data.Contains("LARP_PRELOAD")) prefixes.Add("LARP_");
                    if (data.Contains("BOGDY_PRELOAD")) prefixes.Add("BOGDY_");
                    if (data.Contains("KOVAK_PRELOAD")) prefixes.Add("KOVAK_");
                    if (data.Contains("TEQUILA_PRELOAD")) prefixes.Add("TEQUILA_");
                    else if (data.Contains("_PRELOAD"))
                    {
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(data, @"([A-Z][A-Z0-9]{2,15}_)PRELOAD\b"))
                        {
                            string candidate = m.Groups[1].Value;
                            if (candidate != "ENABLE_" && candidate != "NO_" && candidate != "USE_" && candidate != "SKIP_")
                                prefixes.Add(candidate);
                        }
                    }
                    preloadExit |= data.Contains("preload done, leaving");
                    vodkaDone |= data.Contains("every queued pipeline was made") || data.Contains("host pipelines: all made");
                    prepare |= data.Contains("prepare-shaders");
                    tail=data.Substring(Math.Max(0,data.Length-96));
                }
            }
            hasPrepareShaders = prepare;
            if (prefixes.Count == 1 && (preloadExit || vodkaDone)) {
                selfExits = preloadExit;
                foreach (string pfx in prefixes) return pfx;
            }
            if (prepare) {
                selfExits = true;
                return "PREPARE_";
            }
            return "";
        }
        public string LogFile;
        public bool Done { get { return WaitForSingleObject(process,0)==0; } }
        public int ExitCode { get { int code; return GetExitCodeProcess(process,out code)?code:-1; } }
        public void RequestGracefulStop()
        {
            if (Done) return;
            if (closeRequestedUtc == DateTime.MinValue)
            {
                closeRequestedUtc = DateTime.UtcNow;
                if (desktop != IntPtr.Zero)
                {
                    EnumDesktopWindows(desktop, delegate(IntPtr hwnd, IntPtr lp)
                    {
                        PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
                        return true;
                    }, IntPtr.Zero);
                }
            }
            else if ((DateTime.UtcNow - closeRequestedUtc).TotalSeconds >= 3.0)
            {
                TerminateProcess(process, 0);
            }
        }
        public void Cancel() {
            if (!Done && !TerminateProcess(process,1223)) throw new Win32Exception();
        }
        public void Dispose() {
            if(process!=IntPtr.Zero) CloseHandle(process);
            if(desktop!=IntPtr.Zero) CloseDesktop(desktop);
            desktop=process=IntPtr.Zero;
        }
        public static PipelineProcess Start(string exe, string buildId, string root, string game, string prefix, bool selfExits, bool usePrepareCli)
        {
            return Start(exe, buildId, root, game, prefix, selfExits, usePrepareCli, "balanced");
        }

        private static bool BinarySupportsPrepareConsole(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            try
            {
                using (var stream = File.OpenRead(exe))
                {
                    byte[] bytes = new byte[131072];
                    int n;
                    string tail = "";
                    while ((n = stream.Read(bytes, 0, bytes.Length)) > 0)
                    {
                        string data = tail + Encoding.ASCII.GetString(bytes, 0, n);
                        if (data.Contains("Match the console selected for gameplay")) return true;
                        tail = data.Substring(Math.Max(0, data.Length - 64));
                    }
                }
            }
            catch { }
            return false;
        }

        public static PipelineProcess Start(string exe, string buildId, string root, string game, string prefix, bool selfExits, bool usePrepareCli, string mode)
        {
            string normMode = (mode ?? "balanced").Trim().ToLowerInvariant();
            if (normMode != "fast" && normMode != "balanced" && normMode != "full") normMode = "balanced";

            bool isKelvaroq = prefix == "KELVAROQ_";
            var p = new PipelineProcess();
            p.SelfExits = (isKelvaroq || usePrepareCli) ? true : selfExits;
            string detected = isKelvaroq ? "KELVAROQ_" : Builds.DetectRunnerEnvPrefix(buildId, exe);
            string envPrefix = (!string.IsNullOrEmpty(prefix) && prefix != "PREPARE_")
                ? prefix
                : (detected.Length > 0 ? detected : "LARP_");
            string exeDir = Path.GetDirectoryName(exe);
            string name="HaruPipelines_"+Guid.NewGuid().ToString("N");
            var env = new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(System.Collections.DictionaryEntry item in Environment.GetEnvironmentVariables())
                env[(string)item.Key]=(string)item.Value;

            Dictionary<string, object> hw = Hardware.Report();
            string gpuName = Json.Str(Json.PathGetRaw(hw, "gpu.name"), "");
            int vramMb = Json.Int(Json.PathGetRaw(hw, "gpu.vramMb"), 0);
            int ramMb = Json.Int(Json.PathGetRaw(hw, "ram.totalMb"), 0);
            string vendor = Hardware.VendorOf(gpuName);
            int workers = SafePreloadThreads(vendor, Environment.ProcessorCount, ramMb, !isKelvaroq && usePrepareCli && normMode == "fast");

            env["NO_COLOR"] = "1";
            if (!isKelvaroq)
            {
                env[envPrefix+"NO_MODS"]="1";
                env[envPrefix+"LOG"]="info";
                env[envPrefix+"GAME_DIR"]=game;
                env[envPrefix+"DATA_DIR"]=Path.Combine(root,"data");
                env[envPrefix+"CACHE_DIR"]=Path.Combine(root,"cache");
                if (Directory.Exists(Path.Combine(exeDir, "fsr")))
                    env[envPrefix+"FSR_PATH"]=Path.Combine(exeDir,"fsr");
                if (Directory.Exists(Path.Combine(exeDir, "xess")))
                    env[envPrefix+"XESS_PATH"]=Path.Combine(exeDir,"xess");
                string shaderReplaceAmd = Path.Combine(exeDir, "shader-replace-amd");
                if (vendor == "amd" && Directory.Exists(shaderReplaceAmd))
                    env[envPrefix+"SHADER_REPLACE"]=shaderReplaceAmd;
                else if (Directory.Exists(Path.Combine(exeDir, "shader-replace")))
                    env[envPrefix+"SHADER_REPLACE"]=Path.Combine(exeDir,"shader-replace");
                if (Directory.Exists(Path.Combine(exeDir, "whiskey-shader-replace")))
                    env[envPrefix+"SHADER_REPLACE"]=Path.Combine(exeDir,"whiskey-shader-replace");
            }

            if (!isKelvaroq && !usePrepareCli)
            {
                bool hasDrawnList = false;
                string drawnFile = Path.Combine(root, "cache", "pipelines", "drawn-pipelines.txt");
                if (File.Exists(drawnFile))
                {
                    try
                    {
                        int nonEmpty = 0;
                        foreach (string dl in File.ReadLines(drawnFile))
                        {
                            if (!string.IsNullOrWhiteSpace(dl) && ++nonEmpty >= 50)
                            {
                                hasDrawnList = true;
                                break;
                            }
                        }
                    }
                    catch { }
                }

                env[envPrefix+"PRELOAD"]="1";
                env[envPrefix+"PRELOAD_THREADS"] = workers.ToString(System.Globalization.CultureInfo.InvariantCulture);
                env[envPrefix+"PIPELINE_HOLD"] = (normMode == "full" || !hasDrawnList) ? "all" : "drawn";
                if (Builds.IsVodkaSchemaBuild(buildId, exe))
                {
                    bool rtx = vendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;
                    string exeName = Path.GetFileName(exe);
                    bool isStockVodka = (string.Equals(exeName, "vodka.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(exeName, "corote.exe", StringComparison.OrdinalIgnoreCase)) &&
                        string.Equals(envPrefix, "LARP_", StringComparison.OrdinalIgnoreCase);
                    if (rtx && Directory.Exists(Path.Combine(exeDir, "dlss")))
                        env[envPrefix + "DLSS_PATH"] = Path.Combine(exeDir, "dlss");
                    if (!isStockVodka)
                    {
                        env[envPrefix + "UPSCALER"] = rtx ? "dlss" : "fsr";
                        env[envPrefix + "FRAME_GENERATOR"] = rtx ? "dlss" : "fsr";
                        env[envPrefix + "FRAME_GENERATION"] = rtx ? "off" : "2x";
                        env[envPrefix + "KEPT_MIPS_MB"] = vramMb >= 16000 ? "2560" : vramMb >= 11500 ? "1536" : vramMb >= 9500 ? "1024" : vramMb >= 7500 ? "192" : "128";
                        env[envPrefix + "VRS"] = (vendor == "amd" || Builds.IsWhiskeyHybridBuild(buildId, exe) || Builds.IsMiniXsBuild(buildId, exe)) ? "0" : "1";
                        env[envPrefix + "PRELOAD_NO_DEPTH"] = "auto";
                    }
                }
            }
            var block=new StringBuilder();
            foreach(var item in env) block.Append(item.Key).Append('=').Append(item.Value).Append((char)0);
            Directory.CreateDirectory(Paths.Logs);
            p.LogFile=Path.Combine(Paths.Logs,"pipelines-"+Path.GetFileName(root)+".log");
            string cfgConsole = Graphics.ConsoleTargetFor(buildId);
            string consoleArg = (cfgConsole == "series-s" || cfgConsole == "series-x")
                ? cfgConsole
                : (Builds.IsVodkaSchemaBuild(buildId, exe) ? "series-s" : "series-x");
            string cwd = (Directory.Exists(Path.Combine(exeDir, "shader-replace")) || Directory.Exists(Path.Combine(exeDir, "whiskey-shader-replace"))) ? exeDir : root;
            string createdShaders = Path.Combine(root, "cache", "pipelines", "created-shaders.bin");
            string prepareTarget = File.Exists(createdShaders) && new FileInfo(createdShaders).Length > 1024 ? createdShaders : game;
            string launchExe = exe;
            StringBuilder command;
            if (isKelvaroq)
            {
                string cli = File.Exists(Path.Combine(exeDir, "kelvaroq-cli.exe"))
                    ? Path.Combine(exeDir, "kelvaroq-cli.exe")
                    : exe;
                launchExe = cli;
                cwd = exeDir;
                string kGame = Path.Combine(game, "game_scarlett_master.exe");
                command = normMode == "full"
                    ? new StringBuilder("\"" + cli + "\" warmup \"" + kGame + "\" --console " + consoleArg + " --json")
                    : new StringBuilder("\"" + cli + "\" prepare \"" + kGame + "\" --level essential --console " + consoleArg + " --json");
            }
            else if (usePrepareCli)
            {
                bool passConsole = Builds.IsCoroteBuild(buildId, exe) || BinarySupportsPrepareConsole(exe);
                command = new StringBuilder("\"" + exe + "\" prepare-shaders" + (passConsole ? " --console " + consoleArg : "") + " --prepare-mode " + normMode + " --jobs " + workers.ToString(System.Globalization.CultureInfo.InvariantCulture) + " \"" + prepareTarget + "\"");
            }
            else
            {
                command = new StringBuilder("\"" + exe + "\" run \"" + Path.Combine(game, "game_scarlett_master.exe") + "\" --execute --console " + consoleArg);
            }
            IntPtr ptr=Marshal.StringToHGlobalUni(block.ToString());
            try {
                p.desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
                if(p.desktop==IntPtr.Zero) throw new Win32Exception();
                using(var log=new FileStream(p.LogFile,FileMode.Create,FileAccess.Write,FileShare.ReadWrite|FileShare.Inheritable))
                using(var input=new FileStream(p.LogFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Inheritable)) {
                    var si=new Startup();
                    si.size=Marshal.SizeOf(si);
                    si.desktop=name;
                    si.flags=0x101;
                    si.output=si.error=log.SafeFileHandle.DangerousGetHandle();
                    si.input=input.SafeFileHandle.DangerousGetHandle();
                    Handles pi;
                    if(!CreateProcess(launchExe,command,IntPtr.Zero,IntPtr.Zero,true,0x08000400,ptr,cwd,ref si,out pi))
                        throw new Win32Exception();
                    p.process=pi.process;
                    p.Pid=pi.pid;
                    CloseHandle(pi.thread);
                }
                return p;
            } catch { p.Dispose(); throw; }
            finally { Marshal.FreeHGlobal(ptr); }
        }
    }
}

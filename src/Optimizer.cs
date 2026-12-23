using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text.RegularExpressions;

namespace HaruLauncher
{
    [StructLayout(LayoutKind.Sequential)]
    public struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_PRIVILEGES_SINGLE
    {
        public uint PrivilegeCount;
        public uint LuidLow;
        public int LuidHigh;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    public static class Native
    {
        [DllImport("psapi.dll", EntryPoint = "EmptyWorkingSet", SetLastError = true)]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", EntryPoint = "SetSystemFileCacheSize", SetLastError = true)]
        public static extern bool SetSystemFileCacheSize(IntPtr MinimumFileCacheSize, IntPtr MaximumFileCacheSize, int Flags);

        [DllImport("kernel32.dll", EntryPoint = "SetProcessInformation", SetLastError = true)]
        public static extern bool SetProcessInformation(IntPtr hProcess, int ProcessInformationClass, ref PROCESS_POWER_THROTTLING_STATE ProcessInformation, int ProcessInformationSize);

        [DllImport("ntdll.dll", EntryPoint = "NtSetSystemInformation")]
        public static extern int NtSetSystemInformation(int SystemInformationClass, ref int SystemInformation, int SystemInformationLength);

        [DllImport("advapi32.dll", EntryPoint = "OpenProcessToken", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

        [DllImport("advapi32.dll", EntryPoint = "AdjustTokenPrivileges", SetLastError = true)]
        public static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES_SINGLE NewState, int BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

        [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        public static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        public static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
    }
}

namespace HaruLauncher
{
    public static class Optimizer
    {
        // ------------------------------------------------------------------ status

        public static Dictionary<string, object> Status()
        {
            Dictionary<string, object> status = new Dictionary<string, object>();
            Dictionary<string, object> hw = Hardware.Report();
            Dictionary<string, object> ramPanel = MemoryPanel("status", false);
            status["ram"] = ramPanel;
            status["processes"] = TopProcesses(10);
            status["power"] = PowerPlan();
            status["gameMode"] = GameModeEnabled();
            status["pipelines"] = PipelineStatus(null);
            status["tips"] = Tips();
            status["virtualMemory"] = VirtualMemory();
            status["mode"] = Mode;
            status["automatic"] = IsAutoEnabled;
            status["vramGuard"] = RecommendedVramGuard(hw);
            status["session"] = SessionSnapshot();
            status["tempCache"] = TempCacheSummary();
            status["pcReadiness"] = PcReadiness(hw);
            status["conflicts"] = ScanModConflicts("");
            status["lastCrash"] = LatestCrashReport(14);
            return status;
        }

        public static List<Dictionary<string, object>> PcReadiness(Dictionary<string, object> hw)
        {
            var list = new List<Dictionary<string, object>>();
            if (hw == null) hw = Hardware.Report();

            bool hags = false;
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 0);
                hags = v != null && Convert.ToInt32(v, CultureInfo.InvariantCulture) == 2;
            }
            catch { }
            list.Add(new Dictionary<string, object> {
                { "id", "hags" }, { "label", "HAGS (GPU)" }, { "ok", hags },
                { "value", hags ? "Ativo" : "Desligado" }
            });

            bool gm = GameModeEnabled();
            list.Add(new Dictionary<string, object> {
                { "id", "gamemode" }, { "label", "Modo de Jogo" }, { "ok", gm },
                { "value", gm ? "Ativo" : "Desligado" }
            });

            bool vcpp = File.Exists(Path.Combine(Environment.SystemDirectory, "vcruntime140_1.dll"));
            list.Add(new Dictionary<string, object> {
                { "id", "vcpp" }, { "label", "VC++ x64" }, { "ok", vcpp },
                { "value", vcpp ? "Instalado" : "Ausente" }
            });

            bool avx2 = Json.Bool(Json.PathGetRaw(hw, "features.avx2"), false);
            list.Add(new Dictionary<string, object> {
                { "id", "avx2" }, { "label", "CPU AVX2" }, { "ok", avx2 },
                { "value", avx2 ? "Suportado" : "Ausente" }
            });

            bool ssd = Json.Bool(Json.PathGetRaw(hw, "disk.isSsd"), false);
            list.Add(new Dictionary<string, object> {
                { "id", "ssd" }, { "label", "Armazenamento" }, { "ok", ssd },
                { "value", ssd ? "SSD" : "HD" }
            });

            int ramMb = Json.Int(Json.PathGetRaw(hw, "ram.totalMb"), 0);
            list.Add(new Dictionary<string, object> {
                { "id", "ram" }, { "label", "Memória RAM" }, { "ok", ramMb >= 15000 },
                { "value", Math.Max(1, (int)Math.Round(ramMb / 1024.0)) + " GB" }
            });
            return list;
        }

        public static Dictionary<string, object> ScanModConflicts(string buildId)
        {
            string target = string.IsNullOrEmpty(buildId) ? Json.Str(Config.Get("build.selected", ""), "") : buildId;
            if (string.IsNullOrEmpty(target) || !Directory.Exists(Path.Combine(Paths.Builds, target)))
            {
                foreach (var b in Builds.Installed())
                {
                    string id = Json.Str(Json.Opt(b, "id"), "");
                    if (!string.IsNullOrEmpty(id) && id != Builds.VodkaId) { target = id; break; }
                }
            }

            var dxgiHolders = new List<string>();
            var xinputHolders = new List<string>();
            var trainerMenus = new List<string>();
            try
            {
                foreach (var m in LocalMods.List())
                {
                    if (!Json.Bool(Json.Opt(m, "enabled"), false)) continue;
                    string name = Json.Str(Json.Opt(m, "name"), Json.Str(Json.Opt(m, "id"), "Mod"));
                    string payload = Json.Str(Json.Opt(m, "payload"), "");
                    if (string.IsNullOrEmpty(payload) || !Directory.Exists(payload)) continue;
                    string[] files = Directory.GetFiles(payload, "*", SearchOption.AllDirectories);
                    bool hasDxgi = false, hasXinput = false, isTrainer = false;
                    foreach (string f in files)
                    {
                        string leaf = Path.GetFileName(f).ToLowerInvariant();
                        if (leaf == "dxgi.dll") hasDxgi = true;
                        else if (leaf == "xinput1_4.dll") hasXinput = true;
                        else if (leaf == "gtm_host.dll" || leaf == "kerosene.asi" || leaf == "menyoo.asi" || leaf == "vimenu.asi" || leaf == "palmline.dll")
                            isTrainer = true;
                    }
                    if (!isTrainer)
                    {
                        string lowName = name.ToLowerInvariant();
                        if (lowName.Contains("kerosene") || lowName.Contains("menyoo") || lowName.Contains("trainer") || lowName.Contains("mod menu") || lowName.Contains("gtm") || lowName.Contains("palmline"))
                            isTrainer = true;
                    }
                    if (hasDxgi) dxgiHolders.Add(name);
                    if (hasXinput) xinputHolders.Add(name);
                    if (isTrainer) trainerMenus.Add(name);
                }
            }
            catch { }

            string binDir = "";
            if (!string.IsNullOrEmpty(target))
            {
                string cand = Path.Combine(Paths.Builds, target, "bin");
                binDir = Directory.Exists(cand) ? cand : Path.Combine(Paths.Builds, target);
            }

            var issues = new List<Dictionary<string, object>>();
            if (Essentials.IsModEnabled("icons") && dxgiHolders.Count > 0)
            {
                issues.Add(new Dictionary<string, object> {
                    { "severity", "warn" },
                    { "code", "dxgi" },
                    { "title", "Conflito de proxy dxgi.dll" },
                    { "detail", "Controller Icons e " + string.Join(", ", dxgiHolders.ToArray()) + " usam dxgi.dll. Desative um deles se o outro não abrir." }
                });
            }
            else if (dxgiHolders.Count > 1)
            {
                issues.Add(new Dictionary<string, object> {
                    { "severity", "warn" },
                    { "code", "dxgi-multi" },
                    { "title", "Múltiplos mods usam dxgi.dll" },
                    { "detail", string.Join(", ", dxgiHolders.ToArray()) + " disputam o mesmo proxy dxgi.dll." }
                });
            }
            if (xinputHolders.Count > 0 && (!string.IsNullOrEmpty(binDir) && File.Exists(Path.Combine(binDir, "vise_core.dll")) || Essentials.IsModEnabled("native") || Essentials.IsModEnabled("rpc")))
            {
                issues.Add(new Dictionary<string, object> {
                    { "severity", "warn" },
                    { "code", "xinput" },
                    { "title", "Conflito com VISE (xinput1_4.dll)" },
                    { "detail", string.Join(", ", xinputHolders.ToArray()) + " substitui xinput1_4.dll e pode impedir scripts VISE." }
                });
            }
            if (!string.IsNullOrEmpty(binDir) && File.Exists(Path.Combine(binDir, "vise_core.dll")) && File.Exists(Path.Combine(binDir, "shvi", "ScriptHookVI.dll")))
            {
                issues.Add(new Dictionary<string, object> {
                    { "severity", "warn" },
                    { "code", "shvi-vise" },
                    { "title", "VISE e ScriptHook VI misturados" },
                    { "detail", "Use 'Sincronizar tudo' ou inicie o jogo para limpar o ScriptHook antigo." }
                });
            }
            if (trainerMenus.Count > 1)
            {
                issues.Add(new Dictionary<string, object> {
                    { "severity", "info" },
                    { "code", "trainers" },
                    { "title", "Vários mod menus ativos" },
                    { "detail", string.Join(", ", trainerMenus.ToArray()) + " podem compartilhar atalhos ou hooks parecidos." }
                });
            }

            return new Dictionary<string, object> {
                { "ok", issues.Count == 0 },
                { "build", target },
                { "issues", issues }
            };
        }

        private static bool IsIgnoredCrashModule(string cand)
        {
            if (string.IsNullOrEmpty(cand)) return true;
            string low = cand.ToLowerInvariant();
            return low == "dxgi.dll" || low == "d3d12.dll" || low == "d3d12core.dll" ||
                   low == "kernel32.dll" || low == "ntdll.dll" || low == "user32.dll" ||
                   low.StartsWith("clancy-image-") || low.StartsWith("bogdy-image-") ||
                   low.StartsWith("vodka-image-") || low.StartsWith("larp-image-") ||
                   low.StartsWith("whiskey-image-") || low.StartsWith("kovak-image-");
        }

        private static bool HasViseTrampolineFaultNearProcess(string processPath)
        {
            try
            {
                if (string.IsNullOrEmpty(processPath)) return false;
                string binDir = Path.GetDirectoryName(processPath);
                if (string.IsNullOrEmpty(binDir)) return false;
                string viseLog = Path.Combine(binDir, "vise.log");
                if (!File.Exists(viseLog)) return false;
                using (var fs = new FileStream(viseLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int window = (int)Math.Min(fs.Length, 65536);
                    fs.Seek(fs.Length - window, SeekOrigin.Begin);
                    byte[] bytes = new byte[window];
                    int read = fs.Read(bytes, 0, window);
                    string tail = System.Text.Encoding.UTF8.GetString(bytes, 0, read);
                    return tail.IndexOf("live native trampoline faulted", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        public static Dictionary<string, object> LatestCrashReport(int maxAgeDays)
        {
            var res = new Dictionary<string, object> {
                { "found", false },
                { "viewerAvailable", File.Exists(Essentials.ViceCrashUiPath()) }
            };
            try
            {
                FileInfo newest = null;
                bool isKelvaroqCrash = false;

                string crashDir = Kelvaroq.IsIsolatedTestRoot()
                    ? ""
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ViceSuite", "ViceCrash");
                if (!string.IsNullOrEmpty(crashDir) && Directory.Exists(crashDir))
                {
                    foreach (string ext in new[] { "*.json", "*.log" })
                    {
                        foreach (string f in Directory.GetFiles(crashDir, ext, SearchOption.AllDirectories))
                        {
                            FileInfo fi = new FileInfo(f);
                            if (newest == null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                            {
                                newest = fi;
                                isKelvaroqCrash = false;
                            }
                        }
                    }
                }

                string kLogsDir = Kelvaroq.LogsDir();
                if (!string.IsNullOrEmpty(kLogsDir) && Directory.Exists(kLogsDir))
                {
                    foreach (string f in Directory.GetFiles(kLogsDir, "crash-*.txt", SearchOption.TopDirectoryOnly))
                    {
                        FileInfo fi = new FileInfo(f);
                        if (newest == null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                        {
                            newest = fi;
                            isKelvaroqCrash = true;
                        }
                    }
                }

                if (newest == null) return res;
                double ageDays = (DateTime.UtcNow - newest.LastWriteTimeUtc).TotalDays;
                if (maxAgeDays > 0 && ageDays > maxAgeDays) return res;

                string text = "";
                using (var fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    char[] buf = new char[65536];
                    int read = sr.Read(buf, 0, buf.Length);
                    text = new string(buf, 0, read);
                }

                string summary = "";
                string module = "";
                bool vramOver = text.IndexOf("VRAM OVER-BUDGET", StringComparison.OrdinalIgnoreCase) >= 0;

                if (newest.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var doc = Json.Obj(Json.Parse(text));
                        var rep = Json.Obj(Json.Opt(doc, "Report"));
                        var exc = Json.Obj(Json.Opt(doc, "Exception"));
                        var dred = Json.Obj(Json.Opt(doc, "Dred"));
                        var rawStack = Json.Obj(Json.Opt(doc, "RawStack"));

                        string excRva = Json.Str(Json.Opt(exc, "rva"), "");
                        string excAccess = Json.Str(Json.Opt(exc, "access"), "");
                        string excTarget = Json.Str(Json.Opt(exc, "target"), "");
                        bool watchdogHang = string.Equals(excRva, "0x29E0880", StringComparison.OrdinalIgnoreCase) &&
                                            string.Equals(excAccess, "write", StringComparison.OrdinalIgnoreCase) &&
                                            string.Equals(excTarget, "0x0", StringComparison.OrdinalIgnoreCase);
                        if (watchdogHang) res["watchdogDeadlock"] = true;

                        summary = Json.Str(Json.Opt(doc, "diagnosis"), Json.Str(Json.Opt(doc, "summary"), ""));
                        if (summary.Length == 0)
                        {
                            if (watchdogHang)
                            {
                                bool viseFaulted = HasViseTrampolineFaultNearProcess(Json.Str(Json.Opt(rep, "process"), ""));
                                summary = viseFaulted
                                    ? "Deadlock de native no VISE (watchdog encerrou o jogo após 30s travado)."
                                    : "Travamento do jogo (watchdog encerrou após 30s sem responder).";
                            }
                            else
                            {
                                string kind = Json.Str(Json.Opt(rep, "kind"), Json.Str(Json.Opt(exc, "name"), ""));
                                string reason = Json.Str(Json.Opt(dred, "reason"), "");
                                if (kind.Length > 0) summary = kind + (reason.Length > 0 ? " (" + reason + ")" : "");
                            }
                        }
                        module = Json.Str(Json.Opt(doc, "faultingModule"), Json.Str(Json.Opt(doc, "module"), ""));
                        if (module.Length == 0)
                        {
                            foreach (object frObj in Json.Arr(Json.Opt(rawStack, "frame")))
                            {
                                string fr = Json.Str(frObj, "");
                                Match fm = Regex.Match(fr, @"^([\w.-]+\.(?:asi|dll))\+0x", RegexOptions.IgnoreCase);
                                if (!fm.Success) continue;
                                string cand = fm.Groups[1].Value;
                                if (IsIgnoredCrashModule(cand)) continue;
                                module = cand;
                                break;
                            }
                            if (module.Length == 0) module = Json.Str(Json.Opt(exc, "module"), "");
                        }
                    }
                    catch { }
                }
                if (summary.Length == 0)
                {
                    bool logWatchdog = text.IndexOf("rva=0x29E0880", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                       text.IndexOf("access=write", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                       text.IndexOf("target=0x0", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (logWatchdog)
                    {
                        res["watchdogDeadlock"] = true;
                        Match pm = Regex.Match(text, @"(?m)^process=(.+)$");
                        bool viseFaulted = pm.Success && HasViseTrampolineFaultNearProcess(pm.Groups[1].Value.Trim());
                        summary = viseFaulted
                            ? "Deadlock de native no VISE (watchdog encerrou o jogo após 30s travado)."
                            : "Travamento do jogo (watchdog encerrou após 30s sem responder).";
                    }
                }
                if (summary.Length == 0)
                {
                    foreach (string line in text.Split('\n'))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("kind=", StringComparison.OrdinalIgnoreCase) ||
                            t.StartsWith("name=", StringComparison.OrdinalIgnoreCase) ||
                            t.StartsWith("reason=", StringComparison.OrdinalIgnoreCase) ||
                            t.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            t.IndexOf("Probable", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            t.IndexOf("DRED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            (isKelvaroqCrash && (t.IndexOf("Fatal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                t.IndexOf("Crash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                t.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                t.IndexOf("DXGI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                t.IndexOf("0xC000", StringComparison.OrdinalIgnoreCase) >= 0)))
                        {
                            summary = t.Length > 140 ? t.Substring(0, 140) : t;
                            break;
                        }
                    }
                }
                if (module.Length == 0)
                {
                    foreach (Match m in Regex.Matches(text, @"([\w.-]+\.(?:asi|dll))\+0x[0-9a-fA-F]+"))
                    {
                        string cand = m.Groups[1].Value;
                        if (IsIgnoredCrashModule(cand)) continue;
                        module = cand;
                        break;
                    }
                }
                if (summary.Length == 0)
                    summary = isKelvaroqCrash ? "Relatório de crash registrado pelo Kelvaroq." : "Relatório de crash registrado pelo ViceCrash.";

                res["found"] = true;
                res["source"] = isKelvaroqCrash ? "Kelvaroq" : "ViceCrash";
                res["at"] = newest.LastWriteTime.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
                res["ageSeconds"] = Math.Max(0, (long)(DateTime.UtcNow - newest.LastWriteTimeUtc).TotalSeconds);
                res["summary"] = summary;
                res["module"] = module;
                res["vramOverBudget"] = vramOver;
                res["path"] = newest.FullName;
            }
            catch { }
            return res;
        }

        public static string DiagnoseExitCode(int exitCode)
        {
            if (exitCode == 0) return "";
            var report = LatestCrashReport(1);
            if (Json.Bool(Json.Opt(report, "found"), false) && Json.Int(Json.Opt(report, "ageSeconds"), 9999) <= 120)
            {
                string mod = Json.Str(Json.Opt(report, "module"), "");
                bool vram = Json.Bool(Json.Opt(report, "vramOverBudget"), false);
                return "[Crash Doctor] " + Json.Str(Json.Opt(report, "summary"), "Crash capturado") +
                    (mod.Length > 0 ? " · Módulo: " + mod : "") +
                    (vram ? " · VRAM acima do limite" : "");
            }
            if (exitCode == -1073741571)
                return "[Crash Doctor] Estouro de pilha (0xC00000FD) — geralmente causado por loop em handler de crash/overlay de mod (ex.: MenyooDX12).";
            if (exitCode == -1073741819)
                return "[Crash Doctor] Acesso inválido à memória (0xC0000005) — confira conflitos de mods na aba Otimizar ou reduza o preset.";
            if (exitCode == -2005270523 || exitCode == -2005270522)
                return "[Crash Doctor] GPU reiniciada pelo DirectX 12 (DXGI Device Removed) — tente reduzir as texturas/sombras.";
            if (exitCode == -1073741515)
                return "[Crash Doctor] DLL ausente (0xC0000135) — verifique o pacote Visual C++ x64.";
            if (exitCode == -1073741795)
                return "[Crash Doctor] Instrução não suportada (0xC000001D) — verifique suporte AVX2 da CPU.";
            return "";
        }

        public static Dictionary<string, object> RamInfo()
        {
            Dictionary<string, object> ram = new Dictionary<string, object>();
            MemoryStatus.MEMORYSTATUSEX status = new MemoryStatus.MEMORYSTATUSEX();
            status.dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatus.MEMORYSTATUSEX));
            MemoryStatus.GlobalMemoryStatusEx(status);
            ram["totalMb"] = (long)(status.ullTotalPhys / (1024 * 1024));
            ram["availableMb"] = (long)(status.ullAvailPhys / (1024 * 1024));
            ram["usedMb"] = (long)((status.ullTotalPhys - status.ullAvailPhys) / (1024 * 1024));
            ram["loadPercent"] = (int)status.dwMemoryLoad;
            ram["pageFileTotalMb"] = (long)(status.ullTotalPageFile / (1024 * 1024));
            ram["pageFileFreeMb"] = (long)(status.ullAvailPageFile / (1024 * 1024));
            return ram;
        }

        private static string ClassifyProcess(string lowerName, int pid, out string note)
        {
            if ((pid > 0 && pid == Builds.GamePid) || Array.IndexOf(GameRunnerNames, lowerName) >= 0)
            {
                note = "Jogo ativo";
                return "game";
            }
            if (lowerName == "discord")
            {
                note = "Voz e comunicação";
                return "protected";
            }
            if (Array.IndexOf(CoreProtectedNames, lowerName) >= 0)
            {
                note = "Sistema / Áudio / Driver";
                return "protected";
            }
            if (lowerName == "msedgewebview2" || lowerName == "haru launcher")
            {
                note = "Six Apples";
                return "optimizable";
            }
            note = "Segundo plano";
            return "optimizable";
        }

        public static List<Dictionary<string, object>> TopProcesses(int count)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            try
            {
                Process[] processes = Process.GetProcesses();
                List<Dictionary<string, object>> collected = new List<Dictionary<string, object>>();
                foreach (Process process in processes)
                {
                    try
                    {
                        long wsMb = process.WorkingSet64 / (1024 * 1024);
                        long privMb = process.PrivateMemorySize64 / (1024 * 1024);
                        if (wsMb < 12 && privMb < 12) continue;
                        string lower = process.ProcessName.ToLowerInvariant();
                        string note;
                        string role = ClassifyProcess(lower, process.Id, out note);
                        Dictionary<string, object> entry = new Dictionary<string, object>();
                        entry["name"] = process.ProcessName;
                        entry["pid"] = process.Id;
                        entry["workingSetMb"] = wsMb;
                        entry["privateMb"] = privMb;
                        entry["status"] = role;
                        entry["note"] = note;
                        collected.Add(entry);
                    }
                    catch { }
                    finally { process.Dispose(); }
                }
                collected.Sort(delegate (Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int cmp = Json.Int(Json.Opt(b, "workingSetMb"), 0).CompareTo(Json.Int(Json.Opt(a, "workingSetMb"), 0));
                    if (cmp != 0) return cmp;
                    return Json.Int(Json.Opt(b, "privateMb"), 0).CompareTo(Json.Int(Json.Opt(a, "privateMb"), 0));
                });
                for (int i = 0; i < collected.Count && list.Count < count; i++) list.Add(collected[i]);
            }
            catch { }
            return list;
        }

        public static Dictionary<string, object> PowerPlan()
        {
            Dictionary<string, object> plan = new Dictionary<string, object>();
            plan["active"] = "";
            plan["highPerformance"] = false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("powercfg", "/getactivescheme");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                using (Process process = Process.Start(psi))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(5000);
                    string lower = output.ToLowerInvariant();
                    plan["active"] = output.Trim();
                    plan["highPerformance"] = lower.Contains("alto desempenho") ||
                                             lower.Contains("high performance") ||
                                             lower.Contains("desempenho máximo") ||
                                             lower.Contains("desempenho maximo") ||
                                             lower.Contains("ultimate performance");
                }
            }
            catch { }
            return plan;
        }

        public static bool GameModeEnabled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\GameBar"))
                {
                    if (key == null) return false;
                    object value = key.GetValue("AllowAutoGameMode");
                    if (value == null) return true; // default is enabled on Windows 11
                    return Json.Int(value, 1) != 0;
                }
            }
            catch { return false; }
        }

        public static Dictionary<string, object> VirtualMemory()
        {
            Dictionary<string, object> vm = new Dictionary<string, object>();
            vm["automatic"] = true;
            vm["sizeMb"] = 0;
            try
            {
                using (Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                {
                    if (key == null) return vm;
                    object paging = key.GetValue("PagingFiles");
                    if (paging != null)
                    {
                        string value = paging.ToString();
                        vm["automatic"] = value.Trim().Length == 0 || value.ToLowerInvariant().Contains("?");
                        vm["raw"] = value;
                    }
                }
            }
            catch { }
            return vm;
        }

        // ------------------------------------------------------------------ Smart RAM Cleaner & Long-Session Optimizer

        private const uint PROCESS_SET_QUOTA = 0x0100;
        private const uint PROCESS_SET_INFORMATION = 0x0200;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
        private const int ProcessPowerThrottling = 4;
        private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        private const int SystemMemoryListInformation = 80;
        private const int MemoryFlushModifiedList = 3;
        private const int MemoryPurgeStandbyList = 4;
        private const int MemoryPurgeLowPriorityStandbyList = 5;

        private static readonly string[] CoreProtectedNames = {
            "system", "idle", "registry", "memory compression", "smss", "csrss", "wininit",
            "services", "lsass", "winlogon", "fontdrvhost", "dwm", "audiodg", "sihost",
            "amdrsserv", "amdow", "atieclxx", "nvdisplay.container", "nvcontainer",
            "rtkauduservice64", "igfxem", "ctfmon", "securityhealthservice", "msmpeng"
        };

        private static readonly string[] GameRunnerNames = {
            "vodka", "vodka-custom", "kovak", "tequila", "whiskey-hybrid", "whiskey-hybrid-compat", "clancy", "larp", "larp-amd", "larp-xmem", "minixs",
            "kelvaroq", "kelvaroq-cli", "kelvaroq-engine", "victory-amd", "victory", "revictory", "victory-xmem", "victory-bogdy", "jaxe", "miranda",
            "vesper", "justcity", "darner", "mandy", "oceandrive", "cnf", "sherex",
            "donnie", "gta6", "gta6-win64", "game_scarlett_master"
        };

        private static readonly object RamLock = new object();
        private static readonly Dictionary<string, bool> BudgetBinaryCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, object[]> PipelineCache = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase);
        private static Timer monitor;
        private static bool automatic = true;
        private static bool privilegesAttempted;
        private static bool timer1msActive;
        private static bool launcherEcoActive;
        private static int pressureSamples, trackedPid, sessionSweeps;
        private static long startMb, peakMb, lastSweepGameMb, sessionReclaimedMb;
        private static DateTime lastTrim = DateTime.MinValue;
        private static DateTime sessionStartUtc = DateTime.MinValue;
        private static DateTime lastPeriodicSweepUtc = DateTime.MinValue;
        private static string lastSweepReason = "";
        private static Dictionary<string, object> lastResult;

        public static bool IsAutoEnabled
        {
            get { return Json.Bool(Config.Get("ram.auto.v2", true), true); }
        }

        public static string Mode
        {
            get
            {
                string m = Json.Str(Config.Get("optimizer.mode", "smart"), "smart").ToLowerInvariant();
                if (m == "aggressive" || m == "conservative" || m == "smart") return m;
                return "smart";
            }
        }

        public static Dictionary<string, object> SetMode(string mode)
        {
            lock (RamLock)
            {
                string clean = (mode ?? "").Trim().ToLowerInvariant();
                if (clean != "aggressive" && clean != "conservative" && clean != "smart") clean = "smart";
                Config.Set("optimizer.mode", clean);
                LiveSync.Bump("optimizer", "Modo do otimizador alterado para " + clean);
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "mode", clean },
                    { "vramGuard", RecommendedVramGuard(Hardware.Report()) },
                    { "message", "Perfil '" + clean + "' salvo e aplicado nas otimizações de sessão." }
                };
            }
        }

        internal static void StartMonitor()
        {
            lock (RamLock)
            {
                automatic = IsAutoEnabled;
                TryEnableMemoryPrivileges();
                if (monitor == null)
                {
                    monitor = new Timer(delegate
                    {
                        try { MemoryPanel("sample", false); }
                        catch (Exception e) { Log.Write("ram", e.Message); }
                    }, null, 20000, 20000);
                }
            }
        }

        internal static bool Pressure(long total, long available)
        {
            return total > 0 && available >= 0 && available <= Math.Min(3072L, Math.Max(2048L, total / 8));
        }

        private static void TryEnableMemoryPrivileges()
        {
            if (privilegesAttempted) return;
            privilegesAttempted = true;
            IntPtr token = IntPtr.Zero;
            try
            {
                using (Process self = Process.GetCurrentProcess())
                {
                    if (!Native.OpenProcessToken(self.Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token) || token == IntPtr.Zero)
                        return;
                    string[] privs = { "SeIncreaseQuotaPrivilege", "SeProfileSingleProcessPrivilege" };
                    foreach (string name in privs)
                    {
                        LUID luid;
                        if (Native.LookupPrivilegeValue(null, name, out luid))
                        {
                            TOKEN_PRIVILEGES_SINGLE tp = new TOKEN_PRIVILEGES_SINGLE();
                            tp.PrivilegeCount = 1;
                            tp.LuidLow = luid.LowPart;
                            tp.LuidHigh = luid.HighPart;
                            tp.Attributes = SE_PRIVILEGE_ENABLED;
                            Native.AdjustTokenPrivileges(token, false, ref tp, Marshal.SizeOf(typeof(TOKEN_PRIVILEGES_SINGLE)), IntPtr.Zero, IntPtr.Zero);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (token != IntPtr.Zero)
                {
                    try { Native.CloseHandle(token); } catch { }
                }
            }
        }

        private static void SetHighResTimer(bool enable)
        {
            try
            {
                if (enable && !timer1msActive)
                {
                    if (Native.timeBeginPeriod(1) == 0) timer1msActive = true;
                }
                else if (!enable && timer1msActive)
                {
                    Native.timeEndPeriod(1);
                    timer1msActive = false;
                }
            }
            catch { }
        }

        private static void BoostGameProcess(int pid)
        {
            if (pid <= 0) return;
            try
            {
                using (Process game = Process.GetProcessById(pid))
                {
                    if (game.HasExited) return;
                    try { game.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
                    try { game.PriorityBoostEnabled = true; } catch { }
                }
                IntPtr h = Native.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_INFORMATION, false, pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE();
                        state.Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION;
                        state.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                        state.StateMask = 0; // HighQoS: disable power throttling for the game
                        Native.SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                    }
                    finally { Native.CloseHandle(h); }
                }
            }
            catch { }
        }

        private static void SetLauncherEcoMode(bool enable)
        {
            try
            {
                int selfId;
                int selfSession;
                using (Process self = Process.GetCurrentProcess())
                {
                    selfId = self.Id;
                    selfSession = self.SessionId;
                    try
                    {
                        self.PriorityClass = enable ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
                    }
                    catch { }
                }
                string launcherMarker = Path.Combine(Paths.State, "webview");
                foreach (Process p in Process.GetProcessesByName("msedgewebview2"))
                {
                    using (p)
                    {
                        try
                        {
                            if (p.SessionId != selfSession || p.Id == selfId) continue;
                            string modPath = "";
                            try { modPath = p.MainModule != null ? (p.MainModule.FileName ?? "") : ""; } catch { }
                            if (modPath.Length > 0 && modPath.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            try { p.PriorityClass = enable ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal; } catch { }
                            IntPtr h = Native.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_INFORMATION | PROCESS_SET_QUOTA, false, p.Id);
                            if (h != IntPtr.Zero)
                            {
                                try
                                {
                                    PROCESS_POWER_THROTTLING_STATE state = new PROCESS_POWER_THROTTLING_STATE();
                                    state.Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION;
                                    state.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                                    state.StateMask = enable ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0u;
                                    Native.SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                                    if (enable && Directory.Exists(launcherMarker)) Native.EmptyWorkingSet(h);
                                }
                                finally { Native.CloseHandle(h); }
                            }
                        }
                        catch { }
                    }
                }
                launcherEcoActive = enable;
            }
            catch { launcherEcoActive = false; }
        }

        public static void PrepareForLaunch(string buildId)
        {
            if (!IsAutoEnabled) return;
            try
            {
                lock (RamLock)
                {
                    if ((DateTime.UtcNow - lastTrim).TotalSeconds > 10)
                    {
                        TrimRamCore(false, "pre-launch", true);
                    }
                }
            }
            catch (Exception ex) { Log.Write("optimizer.prelaunch", ex.Message); }
        }

        public static void NotifyGameStarted(int pid, string buildId)
        {
            lock (RamLock)
            {
                trackedPid = pid;
                sessionSweeps = 0;
                sessionReclaimedMb = 0;
                lastSweepGameMb = 0;
                lastSweepReason = "início da sessão";
                sessionStartUtc = DateTime.UtcNow;
                lastPeriodicSweepUtc = DateTime.UtcNow;
                pressureSamples = 0;

                if (IsAutoEnabled)
                {
                    BoostGameProcess(pid);
                    SetHighResTimer(true);
                    SetLauncherEcoMode(true);
                }
            }
        }

        public static void NotifyGameExited(int pid)
        {
            lock (RamLock)
            {
                if (pid <= 0 || trackedPid == pid)
                {
                    trackedPid = 0;
                    sessionStartUtc = DateTime.MinValue;
                    lastSweepGameMb = 0;
                    pressureSamples = 0;
                    SetHighResTimer(false);
                    SetLauncherEcoMode(false);
                    LauncherForm.SetGameMode(false);
                }
            }
        }

        private static Dictionary<string, object> SessionSnapshot()
        {
            Dictionary<string, object> s = new Dictionary<string, object>();
            bool active = trackedPid > 0 && Builds.GamePid > 0;
            double mins = active && sessionStartUtc != DateTime.MinValue
                ? Math.Round((DateTime.UtcNow - sessionStartUtc).TotalMinutes, 1)
                : 0;
            s["active"] = active;
            s["sweeps"] = sessionSweeps;
            s["reclaimedMb"] = sessionReclaimedMb;
            s["timer1ms"] = timer1msActive;
            s["ecoMode"] = launcherEcoActive;
            s["lastReason"] = lastSweepReason;
            s["minutes"] = mins;
            return s;
        }

        internal static Dictionary<string, object> MemoryPanel(string action, bool enabled)
        {
            lock (RamLock)
            {
                if (action == "auto")
                {
                    Config.Set("ram.auto.v2", enabled);
                    Config.Set("ram.auto", enabled);
                    automatic = enabled;
                    pressureSamples = 0;
                    if (trackedPid > 0 && Builds.GamePid > 0)
                    {
                        if (enabled)
                        {
                            BoostGameProcess(trackedPid);
                            SetHighResTimer(true);
                            SetLauncherEcoMode(true);
                        }
                        else
                        {
                            SetHighResTimer(false);
                            SetLauncherEcoMode(false);
                        }
                    }
                    LiveSync.Bump("optimizer", enabled ? "Otimizador automático anti-lag ativado" : "Otimizador automático desativado");
                }
                else
                {
                    automatic = IsAutoEnabled;
                }

                int pid = Builds.GamePid;
                long gameMb = 0;
                long gamePrivateMb = 0;
                if (pid > 0)
                {
                    try
                    {
                        using (Process game = Process.GetProcessById(pid))
                        {
                            if (!game.HasExited)
                            {
                                gameMb = game.WorkingSet64 / 1048576L;
                                gamePrivateMb = game.PrivateMemorySize64 / 1048576L;
                            }
                            else
                            {
                                pid = 0;
                            }
                        }
                    }
                    catch { pid = 0; }
                }

                if (pid != trackedPid)
                {
                    if (pid > 0)
                    {
                        trackedPid = pid;
                        startMb = peakMb = gameMb;
                        sessionStartUtc = DateTime.UtcNow;
                        lastPeriodicSweepUtc = DateTime.UtcNow;
                        lastSweepGameMb = Math.Max(gameMb, gamePrivateMb);
                        sessionSweeps = 0;
                        sessionReclaimedMb = 0;
                        pressureSamples = 0;
                        if (automatic)
                        {
                            BoostGameProcess(pid);
                            SetHighResTimer(true);
                            SetLauncherEcoMode(true);
                            LauncherForm.SetGameMode(true);
                        }
                    }
                    else if (trackedPid != 0)
                    {
                        NotifyGameExited(trackedPid);
                        startMb = peakMb = 0;
                    }
                }

                peakMb = Math.Max(peakMb, gameMb);
                Dictionary<string, object> ram = RamInfo();
                long total = (long)ram["totalMb"], free = (long)ram["availableMb"];
                int load = (int)ram["loadPercent"];
                bool low = Pressure(total, free);

                if (action == "sample" && automatic && pid > 0)
                {
                    long gameFootprintMb = Math.Max(gameMb, gamePrivateMb);
                    if (lastSweepGameMb <= 0 && gameFootprintMb > 0) lastSweepGameMb = gameFootprintMb;

                    string m = Mode;
                    int loadTriggerPct = m == "aggressive" ? 76 : m == "conservative" ? 88 : 82;

                    if ((DateTime.UtcNow - lastTrim).TotalSeconds >= 90)
                    {
                        if (low || load >= loadTriggerPct || free < 4608)
                        {
                            pressureSamples++;
                            if (pressureSamples >= 2)
                            {
                                TrimRamCore(false, "pressão de RAM", false);
                                lastSweepGameMb = gameFootprintMb;
                                lastPeriodicSweepUtc = DateTime.UtcNow;
                                pressureSamples = 0;
                            }
                        }
                        else
                        {
                            pressureSamples = 0;
                        }
                    }
                }

                ram["automatic"] = automatic;
                ram["mode"] = Mode;
                ram["pressure"] = low;
                ram["startMb"] = startMb;
                ram["gameMb"] = gameMb;
                ram["peakMb"] = peakMb;
                ram["session"] = SessionSnapshot();
                ram["vramGuard"] = RecommendedVramGuard(Hardware.Report());
                ram["last"] = lastResult;
                return ram;
            }
        }

        public static Dictionary<string, object> TrimRam(bool includeBrowsers, bool includeLaunchers)
        {
            return TrimRamCore(true, "manual", false);
        }

        private static Dictionary<string, object> TrimRamCore(bool manual, string reason, bool bypassCooldown)
        {
            lock (RamLock)
            {
                double cooldown = manual ? 3.0 : 75.0;
                if (!bypassCooldown && lastResult != null && (DateTime.UtcNow - lastTrim).TotalSeconds < cooldown)
                {
                    return lastResult;
                }

                TryEnableMemoryPrivileges();
                Dictionary<string, object> beforeRam = RamInfo();
                long beforeAvail = (long)beforeRam["availableMb"];
                int loadBefore = (int)beforeRam["loadPercent"];

                int selfId;
                int selfSession;
                using (Process self = Process.GetCurrentProcess())
                {
                    selfId = self.Id;
                    selfSession = self.SessionId;
                }

                int fgPid = 0;
                try
                {
                    IntPtr fgHwnd = Native.GetForegroundWindow();
                    if (fgHwnd != IntPtr.Zero)
                    {
                        uint pidOut;
                        Native.GetWindowThreadProcessId(fgHwnd, out pidOut);
                        fgPid = (int)pidOut;
                    }
                }
                catch { }

                int trimmed = 0;
                long workingSetReclaimedMb = 0;
                bool discordRunning = false;

                foreach (Process p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try
                        {
                            string lower = p.ProcessName.ToLowerInvariant();
                            if (lower == "discord") discordRunning = true;

                            if (p.Id == selfId || p.Id == Builds.GamePid || p.SessionId != selfSession) continue;
                            if (Array.IndexOf(CoreProtectedNames, lower) >= 0) continue;
                            if (Array.IndexOf(GameRunnerNames, lower) >= 0) continue;
                            if (fgPid > 0 && p.Id == fgPid && fgPid != selfId) continue;

                            long wsBefore = p.WorkingSet64;
                            if (wsBefore < 16L * 1048576L) continue;

                            IntPtr h = Native.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA, false, p.Id);
                            if (h == IntPtr.Zero) continue;
                            bool ok = false;
                            try
                            {
                                ok = Native.EmptyWorkingSet(h);
                            }
                            finally
                            {
                                Native.CloseHandle(h);
                            }

                            if (ok)
                            {
                                trimmed++;
                                try
                                {
                                    p.Refresh();
                                    long wsAfter = p.WorkingSet64;
                                    if (wsBefore > wsAfter)
                                    {
                                        workingSetReclaimedMb += (wsBefore - wsAfter) / 1048576L;
                                    }
                                }
                                catch { }
                            }
                        }
                        catch (System.ComponentModel.Win32Exception) { }
                        catch (InvalidOperationException) { }
                    }
                }

                try
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    using (Process self = Process.GetCurrentProcess())
                    {
                        long selfBefore = self.WorkingSet64;
                        if (Native.EmptyWorkingSet(self.Handle))
                        {
                            trimmed++;
                            self.Refresh();
                            if (selfBefore > self.WorkingSet64)
                                workingSetReclaimedMb += (selfBefore - self.WorkingSet64) / 1048576L;
                        }
                    }
                }
                catch { }

                long totalRamMb = (long)beforeRam["totalMb"];
                bool gameRunning = Builds.GamePid > 0;
                bool fileCacheFlushed = false;
                bool standbyPurged = false;
                if (ShouldFlushStandbyAndFileCache(manual, gameRunning, totalRamMb, beforeAvail, loadBefore))
                {
                    try
                    {
                        fileCacheFlushed = Native.SetSystemFileCacheSize(new IntPtr(-1), new IntPtr(-1), 0);
                    }
                    catch { }
                    try
                    {
                        int flushMod = MemoryFlushModifiedList;
                        Native.NtSetSystemInformation(SystemMemoryListInformation, ref flushMod, 4);
                        int purgeLow = MemoryPurgeLowPriorityStandbyList;
                        int stLow = Native.NtSetSystemInformation(SystemMemoryListInformation, ref purgeLow, 4);
                        if (stLow == 0) standbyPurged = true;
                        int purgeStandby = MemoryPurgeStandbyList;
                        int stFull = Native.NtSetSystemInformation(SystemMemoryListInformation, ref purgeStandby, 4);
                        if (stFull == 0) standbyPurged = true;
                    }
                    catch { }
                }

                lastTrim = DateTime.UtcNow;
                pressureSamples = 0;
                long afterAvail = (long)RamInfo()["availableMb"];
                long freedAvail = Math.Max(0L, afterAvail - beforeAvail);
                long effectiveReclaimed = Math.Max(workingSetReclaimedMb, freedAvail);

                lastSweepReason = reason ?? "manual";
                if (Builds.GamePid > 0)
                {
                    sessionSweeps++;
                    sessionReclaimedMb += effectiveReclaimed;
                }

                string msg = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} MB de RAM liberados.",
                    effectiveReclaimed);

                lastResult = new Dictionary<string, object>
                {
                    { "ok", true },
                    { "trimmed", trimmed },
                    { "reclaimedMb", effectiveReclaimed },
                    { "workingSetReclaimedMb", workingSetReclaimedMb },
                    { "freedAvailMb", freedAvail },
                    { "availableBeforeMb", beforeAvail },
                    { "availableAfterMb", afterAvail },
                    { "fileCacheFlushed", fileCacheFlushed },
                    { "standbyPurged", standbyPurged },
                    { "discordSafe", true },
                    { "discordRunning", discordRunning },
                    { "reason", lastSweepReason },
                    { "at", lastTrim.ToString("o", CultureInfo.InvariantCulture) },
                    { "message", msg }
                };
                return lastResult;
            }
        }

        internal static bool ShouldFlushStandbyAndFileCache(bool manual, bool gameRunning, long totalRamMb, long availableRamMb, int loadPercent)
        {
            if (manual)
            {
                return !gameRunning || (availableRamMb > 0 && availableRamMb < 1536);
            }
            if (gameRunning)
            {
                // Avoid evicting DirectStorage / NTFS file cache while playing unless <= 16 GB RAM is critically exhausted.
                return totalRamMb > 0 && totalRamMb <= 16500 && availableRamMb > 0 && availableRamMb < 1536;
            }
            return loadPercent >= 84 && (availableRamMb <= 0 || availableRamMb < 3072);
        }

        public static Dictionary<string, object> RecommendedVramGuard(Dictionary<string, object> hardware)
        {
            int vramMb = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            string mode = Mode;
            bool enabled = IsAutoEnabled && mode != "conservative";
            int cardBudgetMb = 0;
            int streamBudgetMb = 0;
            int keptMipsMb = vramMb >= 16000 ? 2560 : vramMb >= 11500 ? 1536 : vramMb >= 9500 ? 1024 : vramMb >= 7500 ? 512 : 256;
            int ramMb = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 16384);
            int arenaKeepMb = (enabled && (mode == "aggressive" || ramMb < 20000 || (vramMb > 0 && vramMb < 7500))) ? 0 : 128;

            if (enabled && vramMb > 0)
            {
                if (vramMb <= 6600)
                {
                    cardBudgetMb = Math.Max(3400, vramMb - 900);
                    streamBudgetMb = 1600;
                }
                else if (vramMb <= 8700)
                {
                    // In Smart mode, let modern engines (VODKA / Clancy / Bogdy) use their native DXGI local budget (~7.3 GB on 8 GB GPUs)
                    // symmetrically on AMD and NVIDIA. Only inject an explicit hard cap in Aggressive mode.
                    if (mode == "aggressive")
                    {
                        cardBudgetMb = Math.Max(6200, vramMb - 950);
                        streamBudgetMb = 2800;
                    }
                }
                else if (vramMb <= 12800)
                {
                    if (mode == "aggressive")
                    {
                        cardBudgetMb = Math.Max(9200, vramMb - 1500);
                        streamBudgetMb = 4000;
                    }
                }
            }

            return new Dictionary<string, object>
            {
                { "enabled", enabled },
                { "mode", mode },
                { "vramMb", vramMb },
                { "cardBudgetMb", cardBudgetMb },
                { "streamBudgetMb", streamBudgetMb },
                { "keptMipsMb", keptMipsMb },
                { "arenaKeepMb", arenaKeepMb },
                { "driverCacheTrim", enabled },
                { "spareTrim", enabled }
            };
        }

        internal static bool SupportsMemoryBudgetArgs(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return false;
            try
            {
                FileInfo fi = new FileInfo(exePath);
                if (fi.Length > 100L * 1024L * 1024L) return false;
                string key = fi.FullName + "|" + fi.LastWriteTimeUtc.Ticks;
                lock (RamLock)
                {
                    bool cached;
                    if (BudgetBinaryCache.TryGetValue(key, out cached)) return cached;
                }
                string ascii = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(exePath));
                bool supported = ascii.Contains("--card-budget") && ascii.Contains("--stream-budget");
                lock (RamLock) { BudgetBinaryCache[key] = supported; }
                return supported;
            }
            catch { return false; }
        }

        public static string BuildLaunchBudgetArgs(string exePath, string currentArgs, Dictionary<string, object> hardware)
        {
            if (!IsAutoEnabled || Mode == "conservative") return "";
            if (!SupportsMemoryBudgetArgs(exePath)) return "";
            Dictionary<string, object> guard = RecommendedVramGuard(hardware);
            int cardBudget = Json.Int(Json.Opt(guard, "cardBudgetMb"), 0);
            int streamBudget = Json.Int(Json.Opt(guard, "streamBudgetMb"), 0);
            string existing = currentArgs ?? "";
            string extra = "";
            if (cardBudget > 0 && existing.IndexOf("--card-budget", StringComparison.OrdinalIgnoreCase) < 0)
            {
                extra += " --card-budget " + cardBudget.ToString(CultureInfo.InvariantCulture);
            }
            if (streamBudget > 0 && existing.IndexOf("--stream-budget", StringComparison.OrdinalIgnoreCase) < 0)
            {
                extra += " --stream-budget " + streamBudget.ToString(CultureInfo.InvariantCulture);
            }
            return extra;
        }

        public static Dictionary<string, object> SetHighPerformancePower()
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            try
            {
                string chosenGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
                string chosenName = "Alto Desempenho";
                try
                {
                    ProcessStartInfo listPsi = new ProcessStartInfo("powercfg", "/list");
                    listPsi.UseShellExecute = false;
                    listPsi.RedirectStandardOutput = true;
                    listPsi.CreateNoWindow = true;
                    using (Process lp = Process.Start(listPsi))
                    {
                        string listOut = lp.StandardOutput.ReadToEnd();
                        lp.WaitForExit(4000);
                        if (listOut.IndexOf("e9a42b02-d5df-448d-aa00-03f14749eb61", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            chosenGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
                            chosenName = "Desempenho Máximo";
                        }
                    }
                }
                catch { }

                ProcessStartInfo psi = new ProcessStartInfo("powercfg", "/setactive " + chosenGuid);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process process = Process.Start(psi))
                {
                    process.WaitForExit(5000);
                }
                result["ok"] = true;
                result["message"] = "Plano de energia '" + chosenName + "' ativado.";
            }
            catch (Exception ex)
            {
                result["ok"] = false;
                result["error"] = ex.Message;
            }
            return result;
        }

        // ------------------------------------------------------------------ Safe Temp Cache Cleaner & Fast Pipeline Status

        public static Dictionary<string, object> TempCacheSummary()
        {
            long tempBytes = 0;
            long dstorageBytes = 0;
            try
            {
                if (Directory.Exists(Paths.Cache))
                {
                    foreach (string dir in Directory.GetDirectories(Paths.Cache))
                    {
                        string leaf = Path.GetFileName(dir);
                        if (leaf.StartsWith("install-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("restore-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("preserve-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("save-transfer-", StringComparison.OrdinalIgnoreCase))
                        {
                            tempBytes += DirBytesFast(dir);
                        }
                    }
                }
                if (Directory.Exists(Paths.Builds))
                {
                    foreach (string bDir in Directory.GetDirectories(Paths.Builds))
                    {
                        if (Path.GetFileName(bDir).StartsWith("_")) continue;
                        string dataRoot = Path.Combine(bDir, "data");
                        if (Directory.Exists(dataRoot))
                        {
                            foreach (string titleDir in Directory.GetDirectories(dataRoot))
                            {
                                string tDir = Path.Combine(titleDir, "temp");
                                if (Directory.Exists(tDir)) tempBytes += DirBytesFast(tDir);
                            }
                        }
                        string dsDir = Path.Combine(bDir, "cache", "dstorage");
                        if (Directory.Exists(dsDir)) dstorageBytes += DirBytesFast(dsDir);
                    }
                }
            }
            catch { }

            return new Dictionary<string, object>
            {
                { "tempBytes", tempBytes },
                { "dstorageBytes", dstorageBytes },
                { "totalCleanableBytes", tempBytes + dstorageBytes }
            };
        }

        private static long DirBytesFast(string dir)
        {
            long sum = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { sum += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return sum;
        }

        public static Dictionary<string, object> CleanTempCaches(bool includeDstorage)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try
            {
                if (includeDstorage) Builds.RequireGameClosed();

                long freedBytes = 0;
                int filesRemoved = 0;
                DateTime staleCutoff = DateTime.UtcNow.AddMinutes(-10);

                if (Directory.Exists(Paths.Cache))
                {
                    foreach (string dir in Directory.GetDirectories(Paths.Cache))
                    {
                        string leaf = Path.GetFileName(dir);
                        if (leaf.StartsWith("install-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("restore-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("preserve-", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("save-transfer-", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                if (Directory.GetLastWriteTimeUtc(dir) < staleCutoff || Builds.GamePid == 0)
                                {
                                    freedBytes += DirBytesFast(dir);
                                    Directory.Delete(dir, true);
                                    filesRemoved++;
                                }
                            }
                            catch { }
                        }
                    }
                }

                if (Directory.Exists(Paths.Builds))
                {
                    foreach (string bDir in Directory.GetDirectories(Paths.Builds))
                    {
                        if (Path.GetFileName(bDir).StartsWith("_")) continue;

                        string dataRoot = Path.Combine(bDir, "data");
                        if (Directory.Exists(dataRoot))
                        {
                            foreach (string titleDir in Directory.GetDirectories(dataRoot))
                            {
                                string tempDir = Path.Combine(titleDir, "temp");
                                if (Directory.Exists(tempDir))
                                {
                                    DeleteFilesInside(tempDir, ref freedBytes, ref filesRemoved);
                                }
                            }
                        }

                        string cacheDir = Path.Combine(bDir, "cache");
                        if (Directory.Exists(cacheDir))
                        {
                            try
                            {
                                foreach (string tmp in Directory.GetFiles(cacheDir, "*.tmp", SearchOption.TopDirectoryOnly))
                                {
                                    try
                                    {
                                        FileInfo fi = new FileInfo(tmp);
                                        if (fi.LastWriteTimeUtc < staleCutoff)
                                        {
                                            long len = fi.Length;
                                            fi.Delete();
                                            freedBytes += len;
                                            filesRemoved++;
                                        }
                                    }
                                    catch { }
                                }
                            }
                            catch { }

                            if (includeDstorage)
                            {
                                string dsDir = Path.Combine(cacheDir, "dstorage");
                                if (Directory.Exists(dsDir))
                                {
                                    DeleteFilesInside(dsDir, ref freedBytes, ref filesRemoved);
                                }
                            }
                        }
                    }
                }

                double freedMb = Math.Round(freedBytes / 1048576.0, 1);
                res["ok"] = true;
                res["freedBytes"] = freedBytes;
                res["freedMb"] = freedMb;
                res["filesRemoved"] = filesRemoved;
                res["preservedPipelines"] = true;
                res["message"] = filesRemoved > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0} MB de arquivos temporários removidos ({1} itens). Seus pipelines compilados foram 100% preservados.", freedMb, filesRemoved)
                    : "Nenhum cache temporário desnecessário encontrado. Seus pipelines compilados continuam intactos.";
                LiveSync.Bump("optimizer", "Higiene de cache temporário concluída");
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }
            return res;
        }

        private static void DeleteFilesInside(string dir, ref long freedBytes, ref int filesRemoved)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        long len = fi.Length;
                        fi.Delete();
                        freedBytes += len;
                        filesRemoved++;
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ shader / pipeline cache

        public static List<string> PipelineFolders(string buildId)
        {
            List<string> folders = new List<string>();
            if (!string.IsNullOrEmpty(buildId) && buildId != Catalog.Slug(buildId)) return folders;
            if (!string.IsNullOrEmpty(buildId))
            {
                string buildDir = Path.Combine(Paths.Builds, buildId);
                if (Directory.Exists(buildDir))
                {
                    string[] candidates =
                    {
                        "pipelines", "pipeline-cache", @"cache\pipelines", @"cache\shaders"
                    };
                    foreach (string candidate in candidates)
                    {
                        string path = Path.Combine(buildDir, candidate);
                        if (Directory.Exists(path)) folders.Add(path);
                    }
                }
                return folders;
            }

            if (Directory.Exists(Paths.Builds))
            {
                foreach (string bDir in Directory.GetDirectories(Paths.Builds))
                {
                    if (Path.GetFileName(bDir).StartsWith("_")) continue;
                    foreach (string c in new[] { "pipelines", "pipeline-cache", @"cache\pipelines", @"cache\shaders" })
                    {
                        string p = Path.Combine(bDir, c);
                        if (Directory.Exists(p) && !folders.Contains(p)) folders.Add(p);
                    }
                }
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if ((string.IsNullOrEmpty(buildId) || buildId == Kelvaroq.BuildId) && Kelvaroq.IsInstalled())
            {
                string kData = Kelvaroq.DataDir();
                if (!string.IsNullOrEmpty(kData) && Directory.Exists(kData))
                {
                    foreach (string c in new[] { "cache", "shaders", "pipelines", @"cache\pipelines", @"cache\shaders" })
                    {
                        string kp = Path.Combine(kData, c);
                        if (Directory.Exists(kp) && !folders.Contains(kp)) folders.Add(kp);
                    }
                }
            }
            string[] localCandidates =
            {
                @"Rockstar Games\GTA VI",
                @"Rockstar Games",
                @"Vertex",
                @"HaruLauncher"
            };
            foreach (string candidate in localCandidates)
            {
                string path = Path.Combine(local, candidate);
                if (Directory.Exists(path) && !folders.Contains(path)) folders.Add(path);
            }
            return folders;
        }

        private static readonly HashSet<string> PipelineInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static Dictionary<string, object> PipelineStatus(string buildId)
        {
            string cacheKey = buildId ?? "";
            bool gameRunning = Builds.GamePid != 0;
            Dictionary<string, object> known = null;
            bool shouldRefresh = false;

            lock (RamLock)
            {
                object[] cached;
                if (PipelineCache.TryGetValue(cacheKey, out cached))
                {
                    DateTime at = (DateTime)cached[0];
                    known = (Dictionary<string, object>)cached[1];
                    if (!gameRunning && (DateTime.UtcNow - at).TotalMinutes >= 5)
                        shouldRefresh = true;
                }
                else if (!gameRunning)
                {
                    shouldRefresh = true;
                }

                if (shouldRefresh && !PipelineInFlight.Contains(cacheKey))
                {
                    PipelineInFlight.Add(cacheKey);
                    string targetId = buildId;
                    string keyCopy = cacheKey;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Dictionary<string, object> computed = ComputePipelineStatus(targetId);
                        lock (RamLock)
                        {
                            PipelineCache[keyCopy] = new object[] { DateTime.UtcNow, computed };
                            PipelineInFlight.Remove(keyCopy);
                        }
                    });
                }
            }

            if (known != null) return known;
            return new Dictionary<string, object>
            {
                { "folders", new List<Dictionary<string, object>>() },
                { "totalSize", 0L },
                { "totalFiles", 0L },
                { "lastActivity", "" },
                { "compiling", false },
                { "fastSkipped", true }
            };
        }

        private static Dictionary<string, object> ComputePipelineStatus(string buildId)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            List<Dictionary<string, object>> folders = new List<Dictionary<string, object>>();
            long totalSize = 0;
            long totalFiles = 0;
            DateTime newest = DateTime.MinValue;

            foreach (string folder in PipelineFolders(buildId))
            {
                long size = 0;
                int count = 0;
                DateTime lastWrite = DateTime.MinValue;
                try
                {
                    DirectoryInfo di = new DirectoryInfo(folder);
                    if (di.Exists)
                    {
                        foreach (FileInfo info in di.EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            try
                            {
                                count++;
                                size += info.Length;
                                DateTime write = info.LastWriteTime;
                                if (write > lastWrite) lastWrite = write;
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                totalSize += size;
                totalFiles += count;
                if (lastWrite > newest) newest = lastWrite;
                folders.Add(new Dictionary<string, object>
                {
                    { "path", folder },
                    { "size", size },
                    { "files", count },
                    { "lastWrite", lastWrite == DateTime.MinValue ? "" : lastWrite.ToString("o", CultureInfo.InvariantCulture) }
                });
            }

            result["folders"] = folders;
            result["totalSize"] = totalSize;
            result["totalFiles"] = totalFiles;
            result["lastActivity"] = newest == DateTime.MinValue ? "" : newest.ToString("o", CultureInfo.InvariantCulture);
            result["compiling"] = newest != DateTime.MinValue && (DateTime.Now - newest).TotalMinutes < 5;
            result["fastSkipped"] = false;
            return result;
        }

        private static readonly object WarmSync = new object();
        private static PipelineProcess compiler;
        private static Timer warmWatchTimer;
        private static string warmupBuild = "", warmStatus = "aguardando", warmMode = "balanced", warmUnit = "pipelines", lastPipelineError = "";
        private static int planned, pending, madeCount, warmSeededCount;
        private static long offset;
        private static bool canceled, flushed, stopAfterFlush, queuedHasTotal;
        private static readonly Stopwatch timer = new Stopwatch();
        private static readonly Regex AnsiCodes = new Regex(@"\x1b\[[0-9;]*[A-Za-z]");
        private static readonly Regex DrainMade = new Regex(@"\bmade=(\d+)");
        private static readonly Regex QueueCount = new Regex(@"\blisted=\d+\s+queued=(\d+)");
        private static readonly Regex Remaining = new Regex(@"\((\d+) being made\)");
        private static readonly Regex MadePipelines = new Regex(@"\bpipelines=(\d+)");
        private static readonly Regex ShaderScan = new Regex(@"unique shaders:\s*(\d+),\s*processed:\s*(\d+)");
        private static readonly Regex ShaderProgress = new Regex(@"\bPROGRESS\s+(\d+)/(\d+)");
        private static readonly Regex ShaderPrepared = new Regex(@"prepared\s+(\d+)/(\d+)\s+shaders");
        private static readonly Regex ShaderWarmed = new Regex(@"\bwarmed\s+(\d+)\s+pipelines", RegexOptions.IgnoreCase);
        private static readonly Regex HexListLine = new Regex(@"^[0-9a-fA-F]{16,64}$");

        private static bool HasExactMagic(string filePath, string asciiMagic, int minBytes)
        {
            try
            {
                if (!File.Exists(filePath)) return false;
                FileInfo fi = new FileInfo(filePath);
                if (fi.Length < minBytes) return false;
                byte[] expected = System.Text.Encoding.ASCII.GetBytes(asciiMagic);
                byte[] buf = new byte[expected.Length];
                using (FileStream fs = File.OpenRead(filePath))
                {
                    if (fs.Read(buf, 0, buf.Length) < buf.Length) return false;
                }
                for (int i = 0; i < expected.Length; i++)
                    if (buf[i] != expected[i]) return false;
                return true;
            }
            catch { return false; }
        }

        private static bool IsValidHexPipelineList(string filePath, int minBytes)
        {
            try
            {
                if (!File.Exists(filePath)) return false;
                FileInfo fi = new FileInfo(filePath);
                if (fi.Length < minBytes) return false;
                int linesChecked = 0;
                foreach (string raw in File.ReadLines(filePath))
                {
                    string s = (raw ?? "").Trim();
                    if (s.Length == 0) continue;
                    if (!HexListLine.IsMatch(s)) return false;
                    linesChecked++;
                    if (linesChecked >= 5) return true;
                }
                return linesChecked > 0;
            }
            catch { return false; }
        }

        private static bool IsValidSeedCandidate(string fileName, string fullPath)
        {
            if (string.Equals(fileName, "created-shaders.bin", StringComparison.OrdinalIgnoreCase))
                return HasExactMagic(fullPath, "VICPSHD1", 1024);
            if (string.Equals(fileName, "created-pipelines.bin", StringComparison.OrdinalIgnoreCase))
                return HasExactMagic(fullPath, "VICPSOS1", 1024);
            return IsValidHexPipelineList(fullPath, 64);
        }

        public static int SeedPipelineDiscoveryLists(string targetBuildId)
        {
            if (string.IsNullOrEmpty(targetBuildId) || targetBuildId != Catalog.Slug(targetBuildId))
                return 0;
            if (Builds.IsKelvaroqBuild(targetBuildId, ""))
                return 0;

            string targetBuildDir = Path.Combine(Paths.Builds, targetBuildId);
            if (!Directory.Exists(targetBuildDir) || !Directory.Exists(Paths.Builds))
                return 0;

            string targetPipeDir = Path.Combine(targetBuildDir, "cache", "pipelines");
            string[] fileNames =
            {
                "created-shaders.bin",
                "created-pipelines.bin",
                "drawn-pipelines.txt",
                "dispatched-pipelines.txt",
                "quad-pipelines.txt"
            };

            int seeded = 0;
            foreach (string fname in fileNames)
            {
                string destPath = Path.Combine(targetPipeDir, fname);
                if (IsValidSeedCandidate(fname, destPath))
                    continue;

                string bestDonor = null;
                long bestSize = 0;
                try
                {
                    foreach (string otherDir in Directory.GetDirectories(Paths.Builds))
                    {
                        string otherId = Path.GetFileName(otherDir);
                        if (string.Equals(otherId, targetBuildId, StringComparison.OrdinalIgnoreCase) ||
                            otherId.StartsWith("_", StringComparison.Ordinal))
                            continue;
                        string candPath = Path.Combine(otherDir, "cache", "pipelines", fname);
                        if (!IsValidSeedCandidate(fname, candPath)) continue;
                        long len = new FileInfo(candPath).Length;
                        if (len > bestSize)
                        {
                            bestSize = len;
                            bestDonor = candPath;
                        }
                    }
                }
                catch { }

                if (bestDonor == null) continue;
                try
                {
                    Paths.Ensure(targetPipeDir);
                    string tmp = destPath + ".seed.tmp";
                    File.Copy(bestDonor, tmp, true);
                    if (File.Exists(destPath)) File.Delete(destPath);
                    File.Move(tmp, destPath);
                    seeded++;
                }
                catch (Exception ex)
                {
                    Log.Write("pipelines.seed", targetBuildId + " <- " + fname + ": " + ex.Message);
                }
            }

            if (seeded > 0)
                Log.Write("pipelines.seed", targetBuildId + ": " + seeded + " catalog(s) seeded across ports");
            return seeded;
        }

        internal static void PipelineLine(string rawLine)
        {
            if (string.IsNullOrEmpty(rawLine)) return;
            string line = AnsiCodes.Replace(rawLine, "").Trim();
            if (line.StartsWith("{", StringComparison.Ordinal) && line.EndsWith("}", StringComparison.Ordinal))
            {
                try
                {
                    Dictionary<string, object> obj = Json.Obj(Json.Parse(line));
                    if (obj.Count > 0)
                    {
                        string ev = Json.Str(Json.Opt(obj, "event"), "").ToLowerInvariant();
                        int jDone = Json.Int(Json.Opt(obj, "done"), Json.Int(Json.Opt(obj, "completed"), Json.Int(Json.Opt(obj, "current"), -1)));
                        if (jDone < 0) jDone = Json.Int(Json.Opt(obj, "processed"), Json.Int(Json.Opt(obj, "made"), -1));
                        int jTotal = Json.Int(Json.Opt(obj, "total"), Json.Int(Json.Opt(obj, "count"), 0));
                        if (jDone >= 0 && jTotal > 0)
                        {
                            planned = jTotal;
                            madeCount = jDone;
                            pending = Math.Max(0, jTotal - jDone);
                            warmStatus = pending > 0 ? "compilando" : "finalizando";
                            if (pending == 0) flushed = true;
                        }
                        if (ev == "result")
                        {
                            string err = Json.Str(Json.Opt(obj, "error"), "");
                            int code = Json.Int(Json.Opt(obj, "code"), Json.Bool(Json.Opt(obj, "ok"), err.Length == 0) ? 0 : 1);
                            if (code == 0 && err.Length == 0)
                            {
                                flushed = true;
                                pending = 0;
                                if (planned == 0 && madeCount > 0) planned = madeCount;
                                warmStatus = "finalizando";
                            }
                        }
                        return;
                    }
                }
                catch { }
            }

            if (line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                string errMsg = line.Substring(6).Trim();
                if (errMsg.IndexOf("0x887E0003", StringComparison.OrdinalIgnoreCase) >= 0)
                    lastPipelineError = "D3D12 Agility SDK 1.620.2 ausente ou inválido (0x887E0003)";
                else if (errMsg.Length > 0)
                    lastPipelineError = errMsg.Length > 140 ? errMsg.Substring(0, 140) : errMsg;
            }
            else if (line.IndexOf(" ERROR ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     line.IndexOf("0x887E0003", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (line.IndexOf("0x887E0003", StringComparison.OrdinalIgnoreCase) >= 0)
                    lastPipelineError = "D3D12 Agility SDK 1.620.2 ausente ou inválido (0x887E0003)";
                else if (string.IsNullOrEmpty(lastPipelineError))
                {
                    int idx = line.IndexOf(" ERROR ", StringComparison.OrdinalIgnoreCase);
                    string errMsg = idx >= 0 ? line.Substring(idx + 7).Trim() : line;
                    if (errMsg.Length > 0)
                        lastPipelineError = errMsg.Length > 140 ? errMsg.Substring(0, 140) : errMsg;
                }
            }

            Match queue = QueueCount.Match(line);
            if (queue.Success && int.TryParse(queue.Groups[1].Value, out planned))
            {
                queuedHasTotal = planned > 0;
                madeCount = 0;
                pending = planned;
                warmStatus = planned > 0 ? "compilando" : "fila vazia";
            }
            Match made = MadePipelines.Match(line);
            int mCount;
            if (made.Success && int.TryParse(made.Groups[1].Value, out mCount))
            {
                madeCount = mCount;
                if (!queuedHasTotal && pending > 0 && madeCount + pending > planned) planned = madeCount + pending;
            }
            Match left = Remaining.Match(line);
            int count;
            if (left.Success && int.TryParse(left.Groups[1].Value, out count))
            {
                pending = count;
                if (!queuedHasTotal && madeCount + count > planned) planned = madeCount + count;
                warmStatus = count > 0 ? "compilando" : "finalizando";
                if (count == 0 && planned > 0 && compiler != null && !compiler.SelfExits && timer.Elapsed.TotalSeconds > 5.0)
                {
                    flushed = true;
                    stopAfterFlush = true;
                    try { compiler.RequestGracefulStop(); } catch { }
                }
            }
            Match scan = ShaderScan.Match(line);
            int uniq, proc;
            if (scan.Success && int.TryParse(scan.Groups[1].Value, out uniq) && int.TryParse(scan.Groups[2].Value, out proc) && uniq > 0)
            {
                planned = uniq;
                madeCount = proc;
                pending = Math.Max(0, uniq - proc);
                warmStatus = "compilando";
            }
            Match prog = ShaderProgress.Match(line);
            int progDone, progTotal;
            if (prog.Success && int.TryParse(prog.Groups[1].Value, out progDone) && int.TryParse(prog.Groups[2].Value, out progTotal) && progTotal > 0)
            {
                planned = progTotal;
                madeCount = progDone;
                pending = Math.Max(0, progTotal - progDone);
                warmStatus = pending > 0 ? "compilando" : "finalizando";
                if (pending == 0) flushed = true;
            }
            Match prep = ShaderPrepared.Match(line);
            int prepDone, prepTotal;
            if (prep.Success && int.TryParse(prep.Groups[1].Value, out prepDone) && int.TryParse(prep.Groups[2].Value, out prepTotal))
            {
                planned = prepTotal;
                madeCount = prepDone;
                pending = Math.Max(0, prepTotal - prepDone);
                flushed = true;
                warmStatus = "finalizando";
            }
            Match warmed = ShaderWarmed.Match(line);
            int warmedCount;
            if (warmed.Success && int.TryParse(warmed.Groups[1].Value, out warmedCount))
            {
                if (warmedCount > planned) planned = warmedCount;
                madeCount = warmedCount;
                pending = 0;
                flushed = true;
                warmStatus = "finalizando";
            }
            if (line.Contains("pipelines: preload done, leaving") ||
                line.Contains("pipelines: startup queue drained") ||
                line.Contains("every queued pipeline was made") ||
                line.Contains("host pipelines: all made"))
            {
                Match dm = DrainMade.Match(line);
                int drainedTotal;
                if (dm.Success && int.TryParse(dm.Groups[1].Value, out drainedTotal) && drainedTotal > planned)
                    planned = drainedTotal;
                flushed = true;
                pending = 0;
                if (compiler != null && !compiler.SelfExits)
                {
                    stopAfterFlush = true;
                    warmStatus = "finalizando";
                    try { compiler.RequestGracefulStop(); } catch { }
                }
            }
            if (line.Contains("pipeline warm manifest: saved") && stopAfterFlush && compiler != null && !compiler.Done)
            {
                try { compiler.RequestGracefulStop(); } catch { }
            }
        }

        private static void PollCompiler()
        {
            if (compiler == null) return;
            bool ended = compiler.Done;
            try
            {
                using (var stream = new FileStream(compiler.LogFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                {
                    stream.Position = offset;
                    using (var reader = new StreamReader(stream))
                    {
                        string text = reader.ReadToEnd();
                        int length = ended ? text.Length : text.LastIndexOf('\n') + 1;
                        if (length > 0)
                        {
                            text = text.Substring(0,length);
                            offset += System.Text.Encoding.UTF8.GetByteCount(text);
                            foreach (string line in text.Split('\n')) PipelineLine(line);
                        }
                    }
                }
            }
            catch (IOException) { warmStatus = "aguardando log"; }
            if (!ended && flushed && stopAfterFlush && compiler != null)
            {
                try { compiler.RequestGracefulStop(); } catch { }
                ended = compiler.Done;
            }
            if (!ended) return;
            timer.Stop();
            if (warmWatchTimer != null)
            {
                try { warmWatchTimer.Dispose(); } catch { }
                warmWatchTimer = null;
            }
            int exit = compiler.ExitCode;
            compiler.Dispose();
            compiler = null;
            if (canceled) warmStatus = "cancelado";
            else if (exit != 0 && !(flushed && stopAfterFlush))
                warmStatus = string.IsNullOrEmpty(lastPipelineError)
                    ? ("falhou · código " + exit)
                    : ("falhou · código " + exit + " — " + lastPipelineError);
            else if (!flushed) warmStatus = "encerrado sem confirmação";
            else
            {
                pending = 0;
                if (planned == 0 && madeCount > 0) planned = madeCount;
                warmStatus = planned > 0 ? "concluído" : "sem fila registrada";
            }
        }

        public static Dictionary<string, object> WarmupState()
        {
            lock (WarmSync)
            {
                PollCompiler();
                double elapsed = timer.Elapsed.TotalSeconds;
                int done = planned > 0 && pending <= planned ? (planned - pending) : 0;
                double eta = 0;
                if (compiler != null && planned > 0 && done > 0 && pending > 0 && elapsed >= 4.0)
                    eta = Math.Round(elapsed * ((double)pending / done), 0);
                return new Dictionary<string, object> {
                    { "running", compiler != null }, { "build", warmupBuild }, { "status", warmStatus },
                    { "mode", warmMode }, { "unit", warmUnit }, { "seededCount", warmSeededCount },
                    { "elapsedSeconds", elapsed }, { "etaSeconds", eta },
                    { "queued", planned }, { "pending", pending },
                    { "error", lastPipelineError },
                    { "confirmed", flushed && compiler == null && warmStatus == "concluído" }
                };
            }
        }

        public static Dictionary<string, object> StartWarmup(string buildId)
        {
            return StartWarmup(buildId, "balanced");
        }

        public static Dictionary<string, object> StartWarmup(string buildId, string mode)
        {
            lock (Updates.FilesLock)
            lock (WarmSync)
            {
                try
                {
                    PollCompiler();
                    if (compiler != null) throw new IOException("Já existe uma pré-compilação em andamento.");
                    if (string.IsNullOrEmpty(buildId) || buildId != Catalog.Slug(buildId) || buildId == "." || buildId == "..")
                        throw new IOException("Selecione uma build instalada.");
                    Builds.RequireGameClosed();

                    string normMode = (mode ?? "balanced").Trim().ToLowerInvariant();
                    if (normMode != "fast" && normMode != "balanced" && normMode != "full") normMode = "balanced";

                    bool isKelvaroq = Builds.IsKelvaroqBuild(buildId, "");
                    string root = isKelvaroq ? (Kelvaroq.InstallDir() ?? "") : Path.Combine(Paths.Builds, buildId);
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) root = Path.Combine(Paths.Builds, buildId);
                    string exe = isKelvaroq ? FindExecutableInDirectory(root) : FindGameExecutable(buildId);
                    if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) exe = Path.Combine(root,"bin","clancy.exe");
                    if (!File.Exists(exe)) exe = Path.Combine(root,"bin","larp.exe");
                    if (!File.Exists(exe))
                        throw new IOException("Verifique a instalação desta build.");
                    bool selfExits;
                    bool hasPrepare;
                    string prefix = PipelineProcess.Protocol(exe, out selfExits, out hasPrepare);
                    if (prefix.Length == 0)
                        throw new IOException("Sem modo de pré-compilação confirmado para esta build. Nenhum jogo foi aberto.");
                    string game = Builds.GameFolder();
                    if (string.IsNullOrEmpty(game) || !File.Exists(Path.Combine(game,"game_scarlett_master.exe")))
                        throw new IOException("Verifique a instalação e a pasta do jogo.");

                    int seededCount = isKelvaroq ? 0 : SeedPipelineDiscoveryLists(buildId);
                    string list = Path.Combine(root,"cache","pipelines","created-pipelines.bin");
                    bool hasList = File.Exists(list) && new FileInfo(list).Length > 0;
                    bool usePrepareCli = prefix == "KELVAROQ_" || hasPrepare || prefix == "PREPARE_";
                    if (!usePrepareCli && !hasList)
                        throw new IOException("A build ainda não registrou pipelines. Inicie o jogo uma vez para gerar a lista.");

                    if (!isKelvaroq)
                    {
                        Builds.PreparePortDependencies(buildId, root, exe);
                        if (Builds.IsCoroteBuild(buildId, exe) || Builds.IsVodkaSchemaBuild(buildId, exe))
                        {
                            string d3dCoreCheck = Path.Combine(Path.GetDirectoryName(exe), "D3D12", "D3D12Core.dll");
                            if (!Builds.IsD3D12CoreAtLeast(d3dCoreCheck, 620))
                                throw new IOException("Runtime DirectX 12 Agility SDK 1.620.2 (D3D12\\D3D12Core.dll) não encontrado e não pôde ser baixado. Verifique sua conexão com a internet e tente novamente.");
                        }
                        Graphics.SyncForLaunch(buildId);
                    }
                    offset = planned = pending = madeCount = 0;
                    lastPipelineError = "";
                    canceled = flushed = stopAfterFlush = queuedHasTotal = false;
                    warmMode = normMode;
                    warmUnit = (usePrepareCli || prefix == "KELVAROQ_") ? "shaders" : "pipelines";
                    warmSeededCount = seededCount;
                    compiler = PipelineProcess.Start(exe, buildId, root, game, prefix, selfExits, usePrepareCli, normMode);
                    warmupBuild = buildId;
                    timer.Restart();
                    warmStatus = "iniciando";
                    if (warmWatchTimer != null)
                    {
                        try { warmWatchTimer.Dispose(); } catch { }
                        warmWatchTimer = null;
                    }
                    warmWatchTimer = new Timer(delegate
                    {
                        lock (WarmSync)
                        {
                            try { PollCompiler(); } catch { }
                        }
                    }, null, 1000, 1000);
                    string seedNote = seededCount > 0 ? " (lista reaproveitada de outro port)" : "";
                    return new Dictionary<string, object> {
                        { "ok", true },
                        { "seededCount", seededCount },
                        { "mode", normMode },
                        { "unit", warmUnit },
                        { "message", (usePrepareCli
                            ? "Pré-compilação offline de shaders iniciada em segundo plano (sem abrir o jogo)"
                            : "Pré-compilação de pipelines iniciada em segundo plano (sem abrir janela)") + seedNote + "." }
                    };
                }
                catch (Exception ex) { return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } }; }
            }
        }

        public static Dictionary<string, object> StopWarmup()
        {
            lock (WarmSync)
            {
                PollCompiler();
                if (compiler != null) { compiler.Cancel(); canceled = true; warmStatus = "cancelando"; }
                return new Dictionary<string, object> { { "ok", true }, { "message", warmStatus } };
            }
        }

        public static string FindGameExecutable(string buildId)
        {
            if (string.IsNullOrEmpty(buildId)) return null;
            string buildDir = Path.Combine(Paths.Builds, buildId);
            return FindExecutableInDirectory(buildDir);
        }

        public static string FindExecutableInDirectory(string buildDir)
        {
            if (string.IsNullOrEmpty(buildDir) || !Directory.Exists(buildDir)) return null;

            string manifest = Path.Combine(buildDir, "build.json");
            if (File.Exists(manifest))
            {
                try
                {
                    Dictionary<string, object> data = Json.Obj(Json.Parse(File.ReadAllText(manifest)));
                    string exe = Json.Str(Json.Opt(data, "exe"), "");
                    if (exe.Length > 0 && File.Exists(exe) && !IsHelperExecutable(Path.GetFileName(exe))) return exe;
                }
                catch { }
            }

            string[] preferred = {
                "clancy.exe", "corote.exe", "vodka.exe", "kelvaroq-engine.exe", "kelvaroq.exe", "kelvaroq-cli.exe", "victory-amd.exe", "kovak.exe", "tequila.exe", "whiskey-hybrid.exe", "whiskey-hybrid-compat.exe",
                "larp.exe", "larp-amd.exe", "larp-xmem.exe",
                "minixs.exe", "victory.exe", "revictory.exe", "victory-xmem.exe", "victory-bogdy.exe",
                "jaxe.exe", "miranda.exe", "vesper.exe", "justcity.exe", "darner.exe",
                "mothercore.exe", "leila.exe", "luna.exe", "shadder.exe", "bandaid.exe", "dagorhir.exe", "vividia.exe", "kaixabank.exe",
                "mandy.exe", "oceandrive.exe", "cnf.exe", "gta6.exe", "gta6-win64.exe", "game.exe"
            };

            string binDir = Path.Combine(buildDir, "bin");
            string[] roots = Directory.Exists(binDir) ? new[] { binDir, buildDir } : new[] { buildDir };
            foreach (string root in roots)
            {
                foreach (string name in preferred)
                {
                    string direct = Path.Combine(root, name);
                    if (File.Exists(direct)) return direct;
                }
            }

            try
            {
                string[] allExes = Directory.GetFiles(buildDir, "*.exe", SearchOption.AllDirectories);
                foreach (string pref in preferred)
                {
                    foreach (string candidate in allExes)
                    {
                        if (string.Equals(Path.GetFileName(candidate), pref, StringComparison.OrdinalIgnoreCase))
                            return candidate;
                    }
                }

                string best = null;
                long bestSize = -1;
                foreach (string candidate in allExes)
                {
                    string leaf = Path.GetFileName(candidate);
                    if (IsHelperExecutable(leaf)) continue;
                    long len = 0;
                    try { len = new FileInfo(candidate).Length; } catch { }
                    if (len > bestSize)
                    {
                        bestSize = len;
                        best = candidate;
                    }
                }
                if (best != null) return best;
            }
            catch { }
            return null;
        }

        private static bool IsHelperExecutable(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return true;
            string lower = fileName.ToLowerInvariant();
            if (lower == "game_scarlett_master.exe") return true;
            if (lower.Contains("launcher") || lower.Contains("setup") || lower.Contains("install") ||
                lower.Contains("unins") || lower.Contains("crash") || lower.Contains("updater") ||
                lower.Contains("vc_redist") || lower.Contains("dxsetup"))
                return true;
            return false;
        }

        // ------------------------------------------------------------------ tips

        public static List<Dictionary<string, object>> Tips()
        {
            List<Dictionary<string, object>> tips = new List<Dictionary<string, object>>();
            Dictionary<string, object> hardware = Hardware.Report();
            string vendor = Json.Str(Json.PathGetRaw(hardware, "gpu.vendor"), "unknown");
            long vram = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            int ram = Json.Int(Json.PathGetRaw(hardware, "ram.totalMb"), 0);
            bool ssd = Json.Bool(Json.PathGetRaw(hardware, "disk.isSsd"), false);
            bool avx2 = Json.Bool(Json.PathGetRaw(hardware, "features.avx2"), false);

            AddTip(tips, "critical", "Fixe o preset de graficos antes de jogar",
                "Trocar resolucao, sombras ou upscaler invalida os pipelines ja compilados e o jogo recompila tudo de novo. Escolha um preset, jogue com ele e so mude quando sair uma atualizacao do build.");
            AddTip(tips, "critical", "Nao limpe a pasta de shaders/pipelines",
                "O cache de pipelines e o que evita o travamento. Apagar essa pasta faz o jogo recompilar tudo na sua frente. O launcher nunca a remove.");
            AddTip(tips, "high", "Pré-compilação em segundo plano", "Use a lista registrada pela build.");

            if (!ssd)
                AddTip(tips, "high", "Use SSD para o build e o cache",
                    "Compilar pipelines em HD Mecanico gera travamentos de varios segundos. Mova o build e a pasta de cache para o SSD.");
            else
                AddTip(tips, "medium", "Mantenha o cache no SSD",
                    "Seu disco ja e SSD: garanta que o build e o cache de pipelines fiquem nele e nao em pastas de rede ou HD externo.");

            if (ram < 32000)
                AddTip(tips, "high", "Feche o que nao for necessario antes de jogar",
                    "Com " + (ram / 1024) + " GB de RAM, o sistema sobra pouca memoria para o streaming de texturas. Use 'Limpar RAM' antes de entrar.");
            else
                AddTip(tips, "medium", "Mantenha 32 GB ou mais",
                    "Sua RAM e suficiente, mas o streaming de texturas ainda compete com o sistema: deixar o launcher fechado durante o jogo ajuda.");

            if (vendor == "nvidia" && vram >= 8000)
                AddTip(tips, "medium", "DLSS em modo Quality",
                    "Com " + (vram / 1024) + " GB de VRAM, o preset Balanced 1440p + DLSS costuma ser o melhor equilibrio entre nitidez e FPS.");
            else if (vendor == "amd")
                AddTip(tips, "medium", "FSR 3.1 Quality + Orçamento DXGI Nativo",
                    "Em GPUs AMD de 8 GB, o modo Smart preserva o orçamento DXGI real (~7.3 GB) e aplica cortes cirúrgicos em RT/reflexos/cabelo para manter texturas nítidas sem pressionar level=4. Use o modo Agressivo apenas se precisar impor um teto manual de card-budget.");

            if (!avx2)
                AddTip(tips, "critical", "CPU sem AVX2",
                    "Os builds de Xbox Series X exigem AVX2 no processador. Sem ele, o build pode nao inicializar ou rodar muito lento.");

            AddTip(tips, "medium", "Desative overlays antes de jogar",
                    "Game Bar, Discord e GeForce Overlay competing por GPU causam quedas de quadro. Use a aba Otimizar para desligar o Game Bar.");
            AddTip(tips, "low", "Plano de energia Alto Desempenho",
                    "O plano 'Equilibrado' reduz o clock da CPU durante o jogo. A aba Otimizar ativa o plano 'Alto Desempenho' com um clique.");

            return tips;
        }

        private static void AddTip(List<Dictionary<string, object>> tips, string severity, string title, string body)
        {
            tips.Add(new Dictionary<string, object>
            {
                { "severity", severity },
                { "title", title },
                { "body", body }
            });
        }
    }
}

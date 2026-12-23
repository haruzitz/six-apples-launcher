using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace HaruLauncher
{
    public class MemoryStatus
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);
    }

    public static class Hardware
    {
        private static Dictionary<string, object> _cache;
        private static bool _refreshStarted;
        private static readonly object Sync = new object();

        private static string CacheFilePath
        {
            get { return Path.Combine(Paths.State, "hardware-cache.json"); }
        }

        public static Dictionary<string, object> Report()
        {
            lock (Sync)
            {
                if (_cache != null)
                {
                    _cache["ram"] = DetectRam();
                    _cache["tier"] = Tier(_cache);
                    return _cache;
                }

                Dictionary<string, object> disk = LoadDiskCache();
                if (disk != null)
                {
                    disk["ram"] = DetectRam();
                    disk["tier"] = Tier(disk);
                    _cache = disk;
                    if (!_refreshStarted)
                    {
                        _refreshStarted = true;
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate { RefreshStaticBackground(); });
                    }
                    return _cache;
                }

                _cache = Detect();
                SaveDiskCache(_cache);
                return _cache;
            }
        }

        private static void RefreshStaticBackground()
        {
            try
            {
                Dictionary<string, object> fresh = Detect();
                SaveDiskCache(fresh);
                lock (Sync)
                {
                    fresh["ram"] = DetectRam();
                    fresh["tier"] = Tier(fresh);
                    _cache = fresh;
                }
            }
            catch (Exception ex) { Log.Write("hw.refresh", ex.Message); }
        }

        private static Dictionary<string, object> LoadDiskCache()
        {
            try
            {
                string path = CacheFilePath;
                if (!File.Exists(path)) return null;
                Dictionary<string, object> data = Json.Obj(Json.Parse(File.ReadAllText(path)));
                string cpuName = Json.Str(Json.PathGetRaw(data, "cpu.name"), "");
                string gpuName = Json.Str(Json.PathGetRaw(data, "gpu.name"), "");
                if (cpuName.Length == 0 || gpuName.Length == 0 || cpuName == "Desconhecido") return null;
                return data;
            }
            catch { return null; }
        }

        private static void SaveDiskCache(Dictionary<string, object> report)
        {
            try
            {
                Paths.Ensure(Paths.State);
                Dictionary<string, object> copy = new Dictionary<string, object>();
                foreach (string k in new[] { "cpu", "gpu", "os", "disk", "features", "capturedAt" })
                {
                    if (report.ContainsKey(k)) copy[k] = report[k];
                }
                File.WriteAllText(CacheFilePath, Json.Serialize(copy));
            }
            catch { }
        }

        public static void Invalidate()
        {
            lock (Sync) { _cache = null; _refreshStarted = false; }
        }

        private static Dictionary<string, object> Detect()
        {
            Dictionary<string, object> report = new Dictionary<string, object>();
            report["cpu"] = DetectCpu();
            report["gpu"] = DetectGpu();
            report["ram"] = DetectRam();
            report["os"] = DetectOs();
            report["disk"] = DetectDisk();
            report["features"] = DetectFeatures(Json.Str(Json.PathGetRaw(report, "cpu.name"), ""));
            report["tier"] = Tier(report);
            report["capturedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
            return report;
        }

        private static Dictionary<string, object> DetectCpu()
        {
            Dictionary<string, object> cpu = new Dictionary<string, object>();
            cpu["name"] = "Desconhecido";
            cpu["cores"] = Environment.ProcessorCount;
            cpu["threads"] = Environment.ProcessorCount;
            cpu["maxClockGHz"] = 0.0;

            try
            {
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        cpu["name"] = Json.Str(obj["Name"], "Desconhecido").Trim();
                        int cores = Json.Int(obj["NumberOfCores"], 0);
                        if (cores > 0) cpu["cores"] = cores;
                        int threads = Json.Int(obj["NumberOfLogicalProcessors"], 0);
                        if (threads > 0) cpu["threads"] = threads;
                        double clock = Json.Dbl(obj["MaxClockSpeed"], 0) / 1000.0;
                        if (clock > 0) cpu["maxClockGHz"] = Math.Round(clock, 2);
                        break;
                    }
                }
            }
            catch (Exception ex) { Log.Write("hw.cpu", ex.Message); }

            cpu["avx2"] = SupportsAvx2(Json.Str(cpu["name"], ""));
            return cpu;
        }

        /// <summary>Heuristic AVX2 detection from the CPU brand string.</summary>
        public static bool SupportsAvx2(string cpuName)
        {
            string n = (cpuName ?? "").ToUpperInvariant();
            if (n.Length == 0) return false;
            // AMD: Zen (Ryzen 1000+) and Excavator+
            if (n.Contains("AMD") || n.Contains("RYZEN") || n.Contains("EPYC"))
            {
                if (n.Contains("RYZEN 3") || n.Contains("RYZEN 5") || n.Contains("RYZEN 7") || n.Contains("RYZEN 9"))
                    return !n.Contains("RYZEN 3 1000") && !n.Contains("THREADRIPPER 1900");
                if (n.Contains("EPYC")) return true;
                if (n.Contains("FX-") || n.Contains("ATHLON") || n.Contains("SEMPRON")) return false;
                return true;
            }
            // Intel: Haswell (4th gen) and newer
            if (n.Contains("XEON") || n.Contains("CORE"))
            {
                for (int i = 4; i <= 15; i++)
                {
                    if (n.Contains("-" + i.ToString(CultureInfo.InvariantCulture)) ||
                        n.Contains("I" + i.ToString(CultureInfo.InvariantCulture) + "-") ||
                        n.Contains("I" + i.ToString(CultureInfo.InvariantCulture) + " "))
                        return i >= 4;
                }
                return true;
            }
            return false;
        }

        private static Dictionary<string, object> DetectGpu()
        {
            Dictionary<string, object> gpu = new Dictionary<string, object>();
            gpu["name"] = "Desconhecido";
            gpu["vendor"] = "unknown";
            gpu["vramMb"] = 0;
            gpu["driverVersion"] = "";
            gpu["devices"] = new List<Dictionary<string, object>>();

            List<Dictionary<string, object>> devices = new List<Dictionary<string, object>>();
            try
            {
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher("SELECT Name, DriverVersion, AdapterRAM, PNPDeviceID, VideoProcessor FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = Json.Str(obj["Name"], "").Trim();
                        if (name.Length == 0) continue;
                        Dictionary<string, object> dev = new Dictionary<string, object>();
                        dev["name"] = name;
                        dev["driverVersion"] = Json.Str(obj["DriverVersion"], "");
                        dev["vendor"] = VendorOf(name);
                        dev["vramMb"] = VramFromRegistry(name);
                        if (Json.Int(dev["vramMb"], 0) == 0)
                        {
                            long ram = (long)Json.Dbl(obj["AdapterRAM"], 0);
                            if (ram > 0 && ram < 4293918720L)
                                dev["vramMb"] = (long)(ram / (1024 * 1024));
                        }
                        devices.Add(dev);
                    }
                }
            }
            catch (Exception ex) { Log.Write("hw.gpu", ex.Message); }

            if (devices.Count > 0)
            {
                // Prefer the discrete card: higher VRAM wins.
                Dictionary<string, object> best = devices[0];
                foreach (Dictionary<string, object> dev in devices)
                {
                    if (Json.Int(dev["vramMb"], 0) > Json.Int(best["vramMb"], 0)) best = dev;
                }
                gpu["name"] = best["name"];
                gpu["vendor"] = best["vendor"];
                gpu["vramMb"] = best["vramMb"];
                gpu["driverVersion"] = best["driverVersion"];
            }
            gpu["devices"] = devices;
            gpu["isNvidia"] = Json.Str(gpu["vendor"], "") == "nvidia";
            gpu["isAmd"] = Json.Str(gpu["vendor"], "") == "amd";
            return gpu;
        }

        public static string VendorOf(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("nvidia") || n.Contains("geforce") || n.Contains("rtx") || n.Contains("gtx") || n.Contains("quadro"))
                return "nvidia";
            if (n.Contains("amd") || n.Contains("radeon") || n.Contains("rx ")) return "amd";
            if (n.Contains("intel") || n.Contains("arc ")) return "intel";
            return "unknown";
        }

        private static long ReadRegistryBytesValue(object val)
        {
            if (val == null) return 0;
            try
            {
                byte[] bytes = val as byte[];
                if (bytes != null)
                {
                    if (bytes.Length >= 8) return (long)BitConverter.ToUInt64(bytes, 0);
                    if (bytes.Length >= 4) return (long)BitConverter.ToUInt32(bytes, 0);
                    return 0;
                }
                return Convert.ToInt64(val, CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }

        private static long ReadAdapterVramMb(Microsoft.Win32.RegistryKey key)
        {
            long qw = ReadRegistryBytesValue(key.GetValue("HardwareInformation.qwMemorySize"));
            if (qw > 0) return qw / (1024L * 1024L);
            long ms = ReadRegistryBytesValue(key.GetValue("HardwareInformation.MemorySize"));
            if (ms > 0) return ms / (1024L * 1024L);
            long mb = ReadRegistryBytesValue(key.GetValue("HardwareInformation.MbMemorySize"));
            if (mb > 0) return mb;
            return 0;
        }

        /// <summary>Reads the real VRAM size from the display class registry key.</summary>
        private static long VramFromRegistry(string gpuName)
        {
            if (string.IsNullOrEmpty(gpuName)) return 0;
            try
            {
                using (Microsoft.Win32.RegistryKey baseKey =
                    Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (baseKey == null) return 0;
                    long partialMatchMb = 0;
                    foreach (string sub in baseKey.GetSubKeyNames())
                    {
                        using (Microsoft.Win32.RegistryKey key = baseKey.OpenSubKey(sub))
                        {
                            if (key == null) continue;
                            object driverDesc = key.GetValue("DriverDesc");
                            string desc = driverDesc == null ? "" : driverDesc.ToString().Trim();
                            if (desc.Length == 0) continue;

                            if (desc.Equals(gpuName, StringComparison.OrdinalIgnoreCase))
                            {
                                long exactMb = ReadAdapterVramMb(key);
                                if (exactMb > 0) return exactMb;
                            }
                            else if (partialMatchMb == 0 &&
                                     (desc.IndexOf(gpuName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      gpuName.IndexOf(desc, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                long mb = ReadAdapterVramMb(key);
                                if (mb > 0) partialMatchMb = mb;
                            }
                        }
                    }
                    if (partialMatchMb > 0) return partialMatchMb;
                }
            }
            catch { }
            return 0;
        }

        private static Dictionary<string, object> DetectRam()
        {
            Dictionary<string, object> ram = new Dictionary<string, object>();
            MemoryStatus.MEMORYSTATUSEX status = new MemoryStatus.MEMORYSTATUSEX();
            status.dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatus.MEMORYSTATUSEX));
            try
            {
                MemoryStatus.GlobalMemoryStatusEx(status);
                ram["totalMb"] = (long)(status.ullTotalPhys / (1024 * 1024));
                ram["availableMb"] = (long)(status.ullAvailPhys / (1024 * 1024));
                ram["loadPercent"] = (int)status.dwMemoryLoad;
                ram["pageFileTotalMb"] = (long)(status.ullTotalPageFile / (1024 * 1024));
            }
            catch
            {
                ram["totalMb"] = 0;
                ram["availableMb"] = 0;
                ram["loadPercent"] = 0;
            }
            return ram;
        }

        private static Dictionary<string, object> DetectOs()
        {
            Dictionary<string, object> os = new Dictionary<string, object>();
            os["name"] = "Windows";
            os["version"] = Environment.OSVersion.Version.ToString();
            os["is64Bit"] = Environment.Is64BitOperatingSystem;
            os["build"] = Environment.OSVersion.Version.Build;
            try
            {
                using (Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        os["displayName"] = Json.Str(key.GetValue("DisplayVersion"), "");
                        os["edition"] = Json.Str(key.GetValue("EditionID"), "");
                        os["installName"] = Json.Str(key.GetValue("ProductName"), "Windows");
                        os["build"] = Json.Int(key.GetValue("CurrentBuildNumber"), Json.Int(os["build"], 0));
                        os["ubr"] = Json.Int(key.GetValue("UBR"), 0);
                    }
                }
            }
            catch { }
            return os;
        }

        private static Dictionary<string, object> DetectDisk()
        {
            Dictionary<string, object> disk = new Dictionary<string, object>();
            try
            {
                DriveInfo root = new DriveInfo(Path.GetPathRoot(Paths.Root));
                disk["drive"] = root.Name;
                disk["freeGb"] = Math.Round(root.AvailableFreeSpace / 1073741824.0, 1);
                disk["totalGb"] = Math.Round(root.TotalSize / 1073741824.0, 1);
                disk["isSsd"] = IsSsd(root.Name);
            }
            catch { }
            return disk;
        }

        private static bool IsSsd(string drive)
        {
            try
            {
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher("SELECT MediaType FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string media = Json.Str(obj["MediaType"], "");
                        if (media.IndexOf("SSD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            media.IndexOf("Solid State", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static Dictionary<string, object> DetectFeatures(string cpuName)
        {
            Dictionary<string, object> features = new Dictionary<string, object>();
            features["avx2"] = SupportsAvx2(cpuName);
            features["webView2"] = true;
            features["dx12"] = true;
            features["notes"] = new List<string>();
            return features;
        }

        /// <summary>Coarse performance band used to rank builds.</summary>
        public static string Tier(Dictionary<string, object> report)
        {
            long vram = Json.Int(Json.PathGetRaw(report, "gpu.vramMb"), 0);
            int threads = Json.Int(Json.PathGetRaw(report, "cpu.threads"), 0);
            long ram = Json.Int(Json.PathGetRaw(report, "ram.totalMb"), 0);

            if (vram >= 12000 && threads >= 8) return "high";
            if (vram >= 6000 && threads >= 6) return "medium";
            if (vram >= 4000 && ram >= 16000) return "low";
            return "low";
        }

        public static string TierLabel(string tier)
        {
            if (tier == "high") return "Alto desempenho";
            if (tier == "medium") return "Intermediário";
            return "Entrada";
        }
    }
}

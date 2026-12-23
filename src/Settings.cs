using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace HaruLauncher
{
    public static class Config
    {
        private static Dictionary<string, object> _data;

        public static Dictionary<string, object> Data
        {
            get
            {
                if (_data == null) Load();
                return _data;
            }
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(Paths.ConfigFile))
                    _data = Json.Obj(Json.Parse(File.ReadAllText(Paths.ConfigFile)));
                if (_data == null) _data = new Dictionary<string, object>();
            }
            catch { _data = new Dictionary<string, object>(); }
        }

        public static void Save()
        {
            try
            {
                Paths.Ensure(Paths.State);
                File.WriteAllText(Paths.ConfigFile, Json.Serialize(_data));
            }
            catch (Exception ex) { Log.Write("config.save", ex.Message); }
        }

        public static void Set(string key, object value)
        {
            Load();
            Data[key] = value;
            Save();
        }

        public static object Get(string key, object fallback)
        {
            Load();
            if (Data.ContainsKey(key)) return Data[key];
            return fallback;
        }
    }

    public class GraphicsPreset
    {
        public string Id;
        public string Label;
        public int Width;
        public int Height;
        public int RenderScale;
        public string ShadowQuality;
        public string ReflectionQuality;
        public string LightingQuality;
        public bool RayTracing;
        public string Upscaler;   // off / dlss / fsr
        public string FrameGen;   // off / dlss / fsr
        public int TargetFps;
        public string Notes;

        public Dictionary<string, object> ToDict()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = Id;
            d["label"] = Label;
            d["width"] = Width;
            d["height"] = Height;
            d["renderScale"] = RenderScale;
            d["shadowQuality"] = ShadowQuality;
            d["reflectionQuality"] = ReflectionQuality;
            d["lightingQuality"] = LightingQuality;
            d["rayTracing"] = RayTracing;
            d["upscaler"] = Upscaler;
            d["frameGen"] = FrameGen;
            d["targetFps"] = TargetFps;
            d["notes"] = Notes;
            return d;
        }
    }

    public static class Graphics
    {
        internal static readonly string[] SharedKeys =
            { "resolution", "frame_rate", "upscaler", "upscaler_mode", "upscaler_sharpening", "frame_generation", "frame_generator" };

        // VODKA 0.6.0 F10 choices (larp-game/settings.rs), excluding launch-only and INI-only options.
        internal static void VodkaSchema(XmlDocument xml)
        {
            xml.LoadXml("<settings><tab label='F10'><section label='picture'/><section label='untested'/></tab></settings>");
            XmlNode picture = xml.DocumentElement.FirstChild.FirstChild;
            XmlNode untested = picture.NextSibling;
            Choices(picture, "display_mode", "borderless|windowed");
            Choices(picture, "hdr ray_reconstruction depth_of_field first_person vignette aim_vignette dark_edges", "off|on");
            Choices(picture, "heat_haze motion_blur", "off|on");
            Choices(picture, "frame_rate", "20|30|40|60");
            Choices(picture, "upscaler", "off|dlss|fsr|xess");
            Choices(picture, "upscaler_mode", "native|ultra quality|quality|balanced|performance|ultra performance");
            Choices(picture, "upscaler_sharpening", "off|0.1|0.2|0.3|0.4|0.5|0.6|0.7|0.8|0.9|1");
            Choices(picture, "upscaler_sharpener", "rcas|cas");
            Choices(picture, "frame_generation", "off|2x|3x|4x");
            Choices(picture, "frame_generator", "dlss|fsr|xess");
            Choices(picture, "reflex", "off|on|boost");
            Choices(picture, "texture_detail", "full|1 level down|2 levels down");
            Choices(picture, "draw_scale", "20%|30%|40%|50%|60%|70%|80%|90%|100%|125%|150%");
            Choices(picture, "crowd_density traffic_density", "0%|10%|25%|40%|50%|65%|75%|85%|100%|125%|150%");
            Choices(picture, "scaling_mode", "1/1|1/2|2/3|3/4|4/5|5/6|7/8|9/10|11/12|14/15|29/30");
            Choices(picture, "taa", "0|1|2");
            Choices(picture, "motion_blur_limit", "4|8|12|16|24|32");
            Choices(picture, "motion_blur_scale", "0.25|0.5|0.75|1|1.5|2");
            Choices(picture, "gamma", "0|1|2|3|4|5|6|7|8|9|10|11|12|13|14|15|16|17|18|19|20|21|22|23|24|25|26|27|28|29|30");
            Choices(picture, "sync_interval", "1|2|3|4");
            Choices(untested, "desired_fps", "30|40|60");
            Choices(untested, "directional_shadow_quality global_illumination_quality lighting_quality", "low|medium|high|ultra");
            Choices(untested, "local_shadow_quality mirror_quality particle_quality reflection_quality", "low|medium|high|ultra");
            Choices(untested, "subsurface_scatter_quality tessellation texture_quality volumetrics_quality", "low|medium|high|ultra");
            Choices(untested, "water_quality alpha_transmission bvh_quality decal_quality deepsurface_quality", "low|medium|high|ultra");
            Choices(untested, "fur_display_quality hair_gpu_memory_budget hair_simulation_quality", "low|medium|high|ultra");
            Choices(untested, "texture_streaming_quality ped_max_texture_quality ped_prop_max_texture_quality", "low|medium|high|ultra");
            Choices(untested, "pom_quality rt_directional_shadows rt_local_shadows shadow_alpha_shadow_quality", "low|medium|high|ultra");
            Choices(untested, "shadow_grass_shadows shadow_soft_shadows tree_quality imposter_quality", "low|medium|high|ultra");
            Choices(untested, "vehicle_max_texture_quality volumetrics_lighting_quality water_lighting_quality", "low|medium|high|ultra");
            Choices(untested, "water_simulation_quality water_surface_wave_sim_quality water_tessellation_quality", "low|medium|high|ultra");
            Choices(untested, "weapon_max_texture_quality timecycle_quality", "low|medium|high|ultra");
            Choices(untested, "graphics_quality_preset decoration_resolution_shift", "0|1|2|3");
            Choices(untested, "directional_screen_space_shadow_quality world_height_shadow_quality", "0|1|2|3");
            Choices(untested, "async_compute_enabled damage_models_enabled rt_lod_light_shadows rt_dynamic_shadows", "off|on");
            Choices(untested, "shadow_alpha_tinted_shadows shadow_long_shadows shadow_particle_shadows", "off|on");
            Choices(untested, "transfer_queues_enabled tree_tessellation_enabled", "off|on");
            Choices(untested, "volumetrics_raymarch_resolution_unclamped water_reflection_ssr map_msaa vrs_enabled", "off|on");
            Choices(untested, "grass_lod lod_scale tex_lod_scale_global tex_lod_scale_mat_low", "0.25|0.5|0.75|1|1.5|2|4");
            Choices(untested, "tex_lod_scale_buildings tex_lod_scale_objects tex_lod_scale_hd", "0.25|0.5|0.75|1|1.5|2|4");
            Choices(untested, "tex_lod_scale_orphan_hd", "0.25|0.5|0.75|1|1.5|2|4");
            Choices(untested, "tex_lod_scale_mat_high", "0.0625|0.125|0.1875|0.25|0.375|0.5|1");
            Choices(untested, "tex_lod_scale_mat_med", "0.125|0.25|0.375|0.5|0.75|1|2");
            Choices(untested, "tex_lod_scale_lod", "0.5|1|1.5|2|3|4|8");
            Choices(untested, "tex_lod_scale_slod1", "1|2|3|4|6|8|16");
            Choices(untested, "tex_lod_scale_slod2", "2|4|6|8|12|16|32");
            Choices(untested, "tex_lod_scale_slod3", "4|8|12|16|24|32|64");
            Choices(untested, "tex_lod_scale_slod4", "8|16|24|32|48|64|128");
            Choices(untested, "small_cull_threshold", "0|0.5|1|2|4");
            Choices(untested, "max_tex_upgrades_per_frame", "1|2|5|10|20|40");
            Choices(untested, "lens_flares_screen_res_div_exponent", "0|1|2|3|4");
            Choices(untested, "sharpen_intensity", "0|0.25|0.5|0.75|1|1.25|1.5|2");
            Choices(untested, "ssro_sample_count", "1|2|4|8");
            Choices(untested, "vehicle_lod_bias", "-1|-0.5|0|0.5|1");
            Choices(untested, "vehicle_hd_count", "0|1|2|3|4|6|8");
            Choices(untested, "water_reflection_res_x", "256|512|1024|2048");
            Choices(untested, "water_reflection_res_y", "128|256|512|1024");
            Choices(untested, "manual_mip_bias", "-2|-1|-0.5|0|0.5|1");
        }

        private static void Choices(XmlNode section, string keys, string values)
        {
            var xml = section.OwnerDocument;
            foreach (string key in keys.Split(' '))
            {
                var row = xml.CreateElement("row");
                row.SetAttribute("file", "settings");
                row.SetAttribute("key", key);
                row.SetAttribute("label", key.Replace('_', ' '));
                row.SetAttribute("default", "default");
                row.SetAttribute("mode", "restart");
                foreach (string value in ("default|" + values).Split('|'))
                {
                    var choice = xml.CreateElement("choice");
                    choice.SetAttribute("value", value);
                    row.AppendChild(choice);
                }
                section.AppendChild(row);
            }
        }

        internal static string NativeProfile(string id)
        {
            return Path.Combine(Workspace.BuildFolder(id), "data", "7952987A", "settings.ini");
        }

        internal static Dictionary<string, object> ReadShared()
        {
            string latest = Path.Combine(Paths.Saves,"shared","7952987A","settings.ini");
            if (!File.Exists(latest)) latest = "";
            DateTime modified = latest.Length == 0 ? DateTime.MinValue : File.GetLastWriteTimeUtc(latest);
            foreach (string dir in Directory.Exists(Paths.Builds) ? Directory.GetDirectories(Paths.Builds) : new string[0])
            {
                string id=Path.GetFileName(dir);
                if(id.StartsWith("_") || id==Builds.VodkaId || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                if(id!="clancy" && id!="kaique" && id!="larpcity" && !Builds.IsVodkaSchemaBuild(id, null) && !File.Exists(Path.Combine(dir,"bin","larp.exe")))continue;
                string file = NativeProfile(id);
                if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) <= modified) continue;
                latest = file;
                modified = File.GetLastWriteTimeUtc(file);
            }
            Dictionary<string, object> values = new Dictionary<string, object>();
            if (latest.Length == 0) return values;
            foreach (string line in File.ReadAllLines(latest))
            {
                int separator = line.IndexOf('=');
                if (separator < 1) continue;
                string key = line.Substring(0, separator).Trim();
                if (Array.IndexOf(SharedKeys, key) >= 0)
                    values[key] = line.Substring(separator + 1).Trim();
            }
            return values;
        }

        internal static void SyncForLaunch(string id)
        {
            if (!LiveSync.GlobalSettingsSync) return;
            if (id != "clancy" && id != "kaique" && id != "larpcity" && !Builds.IsVodkaSchemaBuild(id, null) && !File.Exists(Path.Combine(Workspace.BuildFolder(id),"bin","larp.exe"))) return;
            Dictionary<string, object> values = ReadShared();
            if (values.Count == 0) return;
            string file = NativeProfile(id);
            List<string> lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file)) : new List<string>();
            string original = string.Join("\n", lines.ToArray());
            foreach (KeyValuePair<string, object> item in values)
            {
                int index = lines.FindIndex(line => line.Split('=')[0].Trim() == item.Key && line.Contains("="));
                string value = item.Key + " = " + Json.Str(item.Value, "");
                if (index < 0) lines.Add(value);
                else if (lines[index].Substring(lines[index].IndexOf('=') + 1).Trim() != Json.Str(item.Value, "")) lines[index] = value;
            }
            if (original == string.Join("\n", lines.ToArray())) return;
            Paths.Ensure(Path.GetDirectoryName(file));
            File.WriteAllLines(file, lines.ToArray());
        }
        public static List<GraphicsPreset> Presets()
        {
            List<GraphicsPreset> presets = new List<GraphicsPreset>();

            GraphicsPreset potato = new GraphicsPreset();
            potato.Id = "potato";
            potato.Label = "Performance (1080p)";
            potato.Width = 1920; potato.Height = 1080; potato.RenderScale = 67;
            potato.ShadowQuality = "Low"; potato.ReflectionQuality = "Off"; potato.LightingQuality = "Low";
            potato.RayTracing = false; potato.Upscaler = "fsr"; potato.FrameGen = "off"; potato.TargetFps = 30;
            potato.Notes = "Para GPUs de 4-6 GB de VRAM. Mantém o jogo estável acima de 30 FPS.";
            presets.Add(potato);

            GraphicsPreset performance = new GraphicsPreset();
            performance.Id = "performance";
            performance.Label = "Performance (1080p nativo)";
            performance.Width = 1920; performance.Height = 1080; performance.RenderScale = 100;
            performance.ShadowQuality = "Low"; performance.ReflectionQuality = "Off"; performance.LightingQuality = "Normal";
            performance.RayTracing = false; performance.Upscaler = "fsr"; performance.FrameGen = "off"; performance.TargetFps = 60;
            performance.Notes = "1080p com FSR em modo Balanced. Ponto de partida seguro para RTX 3060 / RX 6700.";
            presets.Add(performance);

            GraphicsPreset balanced = new GraphicsPreset();
            balanced.Id = "balanced";
            balanced.Label = "Balanced (1440p)";
            balanced.Width = 2560; balanced.Height = 1440; balanced.RenderScale = 80;
            balanced.ShadowQuality = "Normal"; balanced.ReflectionQuality = "Off"; balanced.LightingQuality = "Normal";
            balanced.RayTracing = false; balanced.Upscaler = "fsr"; balanced.FrameGen = "off"; balanced.TargetFps = 60;
            balanced.Notes = "1440p com escala interna reduzida. Recomendado para 8-12 GB de VRAM.";
            presets.Add(balanced);

            GraphicsPreset high = new GraphicsPreset();
            high.Id = "high";
            high.Label = "Alta Qualidade (1440p nativo)";
            high.Width = 2560; high.Height = 1440; high.RenderScale = 100;
            high.ShadowQuality = "High"; high.ReflectionQuality = "Normal"; high.LightingQuality = "High";
            high.RayTracing = false; high.Upscaler = "off"; high.FrameGen = "off"; high.TargetFps = 60;
            high.Notes = "Sombras e reflexos altos, 1440p nativo. Para 12 GB+ de VRAM.";
            presets.Add(high);

            GraphicsPreset ultra = new GraphicsPreset();
            ultra.Id = "ultra";
            ultra.Label = "4K Nativo";
            ultra.Width = 3840; ultra.Height = 2160; ultra.RenderScale = 100;
            ultra.ShadowQuality = "Very High"; ultra.ReflectionQuality = "High"; ultra.LightingQuality = "Very High";
            ultra.RayTracing = true; ultra.Upscaler = "off"; ultra.FrameGen = "off"; ultra.TargetFps = 60;
            ultra.Notes = "Qualidade máxima com ray tracing. Exige 16 GB de VRAM e CPU de 8 núcleos.";
            presets.Add(ultra);

            GraphicsPreset rt = new GraphicsPreset();
            rt.Id = "rt";
            rt.Label = "Ray Tracing (1440p + DLSS)";
            rt.Width = 2560; rt.Height = 1440; rt.RenderScale = 75;
            rt.ShadowQuality = "High"; rt.ReflectionQuality = "High"; rt.LightingQuality = "High";
            rt.RayTracing = true; rt.Upscaler = "dlss"; rt.FrameGen = "dlss"; rt.TargetFps = 60;
            rt.Notes = "RT ligado com DLSS e frame generation. Requer GPU NVIDIA RTX.";
            presets.Add(rt);

            return presets;
        }

        public static GraphicsPreset ById(string id)
        {
            foreach (GraphicsPreset preset in Presets())
            {
                if (preset.Id == id) return preset;
            }
            return null;
        }

        public static GraphicsPreset Suggest(Dictionary<string, object> hardware)
        {
            long vram = Json.Int(Json.PathGetRaw(hardware, "gpu.vramMb"), 0);
            string vendor = Json.Str(Json.PathGetRaw(hardware, "gpu.vendor"), "unknown");
            string tier = Json.Str(Json.Opt(hardware, "tier"), "medium");

            if (tier == "high")
                return vendor == "nvidia" ? ById("rt") : ById("high");
            if (tier == "medium")
                return vram >= 9000 ? ById("balanced") : ById("performance");
            return ById("potato");
        }

        /// <summary>Locates a game settings file for the given build.</summary>
        public static string FindSettingsFile(string buildId)
        {
            List<string> candidates = new List<string>();

            if (!string.IsNullOrEmpty(buildId))
            {
                string buildDir = Path.Combine(Paths.Builds, buildId);
                if (Directory.Exists(buildDir))
                {
                    candidates.Add(Path.Combine(buildDir, "settings.xml"));
                    candidates.Add(Path.Combine(buildDir, "settings.ini"));
                    candidates.Add(Path.Combine(buildDir, "config.xml"));
                    candidates.Add(Path.Combine(buildDir, "ViceCity.xml"));
                }
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(Path.Combine(home, @"Documents\Rockstar Games\GTA VI\settings.xml"));
            candidates.Add(Path.Combine(home, @"Documents\Rockstar Games\GTA VI\Settings.xml"));
            candidates.Add(Path.Combine(home, @"Documents\Rockstar Games\GTA VI\settings.ini"));

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        public static Dictionary<string, object> Apply(string presetId, string buildId)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            GraphicsPreset preset = ById(presetId);
            if (preset == null)
            {
                result["error"] = "Preset desconhecido.";
                return result;
            }

            if (buildId == "clancy" || buildId == "kaique" || buildId == "larpcity" ||
                (string.IsNullOrEmpty(buildId) && File.Exists(Path.Combine(Workspace.BuildFolder("clancy"), "bin", "clancy.exe"))))
            {
                string mode = preset.RenderScale >= 100 ? "native" : preset.RenderScale >= 65 ? "quality" : preset.RenderScale >= 55 ? "balanced" : "performance";
                return Builds.ClancyConfig("graphics", new Dictionary<string, object>
                {
                    { "resolution", preset.Width + "x" + preset.Height },
                    { "frame_rate", preset.TargetFps.ToString(CultureInfo.InvariantCulture) },
                    { "upscaler", preset.Upscaler == "off" ? "taa" : preset.Upscaler },
                    { "upscaler_mode", mode },
                    { "frame_generation", preset.FrameGen == "off" ? "off" : "on" }
                });
            }
            string target = FindSettingsFile(buildId);
            if (target == null)
            {
                result["error"] = "Arquivo de configurações do jogo não encontrado. Selecione um build instalado ou configure o caminho manualmente.";
                result["preset"] = preset.ToDict();
                return result;
            }

            try
            {
                if (target.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    XmlDocument doc = new XmlDocument();
                    doc.Load(target);
                    SetXmlValue(doc, new string[] { "VideoCard", "videoCard" }, preset.RayTracing ? "on" : "off");
                    SetXmlValue(doc, new string[] { "ResolutionWidth", "width" }, preset.Width);
                    SetXmlValue(doc, new string[] { "ResolutionHeight", "height" }, preset.Height);
                    SetXmlValue(doc, new string[] { "sg.ShadowQuality", "ShadowQuality", "shadowQuality" }, preset.ShadowQuality);
                    SetXmlValue(doc, new string[] { "sg.ReflectionQuality", "ReflectionQuality", "reflectionQuality" }, preset.ReflectionQuality);
                    SetXmlValue(doc, new string[] { "sg.LightingQuality", "LightingQuality", "lightingQuality" }, preset.LightingQuality);
                    SetXmlValue(doc, new string[] { "sg.QualityPreset", "QualityPreset", "qualityPreset" }, preset.Label);
                    SetXmlValue(doc, new string[] { "sg.RenderScale", "RenderScale", "renderScale" }, preset.RenderScale);
                    SetXmlValue(doc, new string[] { "sg.HardwareScalingLevel", "HardwareScalingLevel" },
                        Math.Max(0, 100 - preset.RenderScale));
                    doc.Save(target);
                }
                else
                {
                    File.WriteAllText(target, PresetIni(preset));
                }

                Config.Set("graphics.preset", preset.Id);
                Config.Set("graphics.lastApplied", DateTime.Now.ToString("o", CultureInfo.InvariantCulture));

                result["ok"] = true;
                result["file"] = target;
                result["preset"] = preset.ToDict();
                result["message"] = "Preset aplicado em " + Path.GetFileName(target) + ".";
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        private static void SetXmlValue(XmlDocument doc, string[] names, object value)
        {
            foreach (string name in names)
            {
                XmlNode node = doc.SelectSingleNode("//*[local-name()='" + name + "']");
                if (node == null) node = doc.SelectSingleNode("//" + name);
                if (node != null)
                {
                    node.InnerText = Convert.ToString(value, CultureInfo.InvariantCulture);
                    return;
                }
            }
        }

        private static string PresetIni(GraphicsPreset preset)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Vice Launch - preset de graficos");
            sb.AppendLine("ResolutionWidth=" + preset.Width);
            sb.AppendLine("ResolutionHeight=" + preset.Height);
            sb.AppendLine("RenderScale=" + preset.RenderScale);
            sb.AppendLine("ShadowQuality=" + preset.ShadowQuality);
            sb.AppendLine("ReflectionQuality=" + preset.ReflectionQuality);
            sb.AppendLine("LightingQuality=" + preset.LightingQuality);
            sb.AppendLine("RayTracing=" + (preset.RayTracing ? "on" : "off"));
            sb.AppendLine("Upscaler=" + preset.Upscaler);
            sb.AppendLine("FrameGeneration=" + preset.FrameGen);
            sb.AppendLine("TargetFPS=" + preset.TargetFps);
            sb.AppendLine("QualityPreset=" + preset.Label);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ Six Apples Visual Presets, PC Recommendation & Quick Options

        public static Dictionary<string, object> Overview(string buildId)
        {
            Dictionary<string, object> hw = Hardware.Report();
            Dictionary<string, object> gpu = Json.Obj(Json.Opt(hw, "gpu"));
            Dictionary<string, object> cpu = Json.Obj(Json.Opt(hw, "cpu"));
            Dictionary<string, object> ram = Json.Obj(Json.Opt(hw, "ram"));

            string gpuName = Json.Str(Json.Opt(gpu, "name"), "GPU");
            string vendor = Json.Str(Json.Opt(gpu, "vendor"), "amd").ToLowerInvariant();
            int vramMb = Json.Int(Json.Opt(gpu, "vramMb"), 8192);
            int ramMb = Json.Int(Json.Opt(ram, "totalMb"), 16384);
            int cores = Json.Int(Json.Opt(cpu, "cores"), 6);

            bool isNvidiaRtx = vendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;
            string bestUpscaler = isNvidiaRtx ? "dlss" : "fsr";

            string recPresetId;
            string recSummaryPt;
            string recSummaryEn;
            string recReasonPt;
            string recReasonEn;

            if (vramMb >= 11500 && ramMb >= 15000 && cores >= 6)
            {
                recPresetId = "qualidade";
                recSummaryPt = "console=Series X · fps=60 · texturas=completas · upscaler=" + bestUpscaler.ToUpperInvariant() + " Qualidade · frame gen=2x";
                recSummaryEn = "console=Series X · fps=60 · textures=full · upscaler=" + bestUpscaler.ToUpperInvariant() + " Quality · frame gen=2x";
                recReasonPt = "Sua " + gpuName + " (" + Math.Round(vramMb / 1024.0) + " GB VRAM) comporta o perfil Series X com texturas completas sem estourar memória.";
                recReasonEn = "Your " + gpuName + " (" + Math.Round(vramMb / 1024.0) + " GB VRAM) safely handles the Series X profile with full textures.";
            }
            else if (vramMb >= 7500)
            {
                recPresetId = "equilibrio";
                recSummaryPt = "console=Series S · fps=60 · texturas=completas (personagens/carros Ultra/Alto) · upscaler=" + bestUpscaler.ToUpperInvariant() + " Qualidade + FG 2x · teto VRAM=6.3 GB";
                recSummaryEn = "console=Series S · fps=60 · textures=full (characters/vehicles Ultra/High) · upscaler=" + bestUpscaler.ToUpperInvariant() + " Quality + FG 2x · VRAM cap=6.3 GB";
                recReasonPt = "Perfil cirúrgico para " + gpuName + " (" + Math.Max(1, (int)Math.Round(vramMb / 1024.0)) + " GB): mantém personagens, carros e decalques no máximo e corta reflexos de água, BVH e volumetria pesada para nunca estourar a VRAM.";
                recReasonEn = "Surgical profile for " + gpuName + " (" + Math.Max(1, (int)Math.Round(vramMb / 1024.0)) + " GB): keeps characters, vehicles, and decals crisp while cutting non-visual water/BVH/volumetric VRAM drains.";
            }
            else
            {
                recPresetId = "desempenho";
                recSummaryPt = "console=Series S · fps=30 · texturas=leves · upscaler=" + bestUpscaler.ToUpperInvariant() + " Desempenho · escala=70%";
                recSummaryEn = "console=Series S · fps=30 · textures=light · upscaler=" + bestUpscaler.ToUpperInvariant() + " Performance · scale=70%";
                recReasonPt = "Foco total em estabilidade para " + gpuName + " (" + Math.Max(1, (int)Math.Round(vramMb / 1024.0)) + " GB VRAM), reduzindo travamentos por falta de VRAM.";
                recReasonEn = "Maximum stability profile for " + gpuName + ", keeping VRAM footprint well within hardware limits.";
            }

            List<Dictionary<string, object>> cards = new List<Dictionary<string, object>>();
            cards.Add(MakeVisualPreset("qualidade", "QUALIDADE", "QUALITY",
                "Series X · 60 FPS · Texturas máximas", "Series X · 60 FPS · Full textures",
                "photo-4.jpg", 12));
            cards.Add(MakeVisualPreset("equilibrio", "EQUILÍBRIO", "BALANCED",
                "Automático pela placa · 40/60 FPS · 8 GB seguro", "Auto for your GPU · 40/60 FPS · 8 GB safe",
                "photo-11.jpg", 8));
            cards.Add(MakeVisualPreset("desempenho", "DESEMPENHO", "PERFORMANCE",
                "Series S · 40 FPS · Máxima fluidez e leveza", "Series S · 40 FPS · Lowest VRAM usage",
                "photo-17.jpg", 6));

            Dictionary<string, string> current = CurrentMergedOptions(buildId, bestUpscaler);
            string activePreset = Json.Str(Config.Get("graphics.visualPreset", ""), "");
            if (activePreset.Length == 0) activePreset = DetectMatchingVisualPreset(current);

            Dictionary<string, object> recommendation = new Dictionary<string, object>();
            recommendation["presetId"] = recPresetId;
            recommendation["gpuName"] = gpuName;
            recommendation["vramGb"] = Math.Max(1, (int)Math.Round(vramMb / 1024.0));
            recommendation["ramGb"] = Math.Max(1, (int)Math.Round(ramMb / 1024.0));
            recommendation["vendor"] = vendor;
            recommendation["summaryPt"] = recSummaryPt;
            recommendation["summaryEn"] = recSummaryEn;
            recommendation["reasonPt"] = recReasonPt;
            recommendation["reasonEn"] = recReasonEn;

            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = true;
            res["buildId"] = buildId ?? "";
            res["globalSync"] = LiveSync.GlobalSettingsSync;
            res["activePreset"] = activePreset;
            res["recommendation"] = recommendation;
            res["visualPresets"] = cards;
            res["values"] = current;
            return res;
        }

        private static Dictionary<string, object> MakeVisualPreset(string id, string titlePt, string titleEn, string subPt, string subEn, string photo, int minVramGb)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = id;
            d["titlePt"] = titlePt;
            d["titleEn"] = titleEn;
            d["subPt"] = subPt;
            d["subEn"] = subEn;
            d["photo"] = "assets/" + photo;
            d["minVramGb"] = minVramGb;
            return d;
        }

        internal static string ConsoleTargetFor(string buildId)
        {
            if (!string.IsNullOrEmpty(buildId))
            {
                string specific = Json.Str(Config.Get("graphics.consoleTarget." + buildId, ""), "");
                if (specific == "series-s" || specific == "series-x" || specific == "auto") return specific;
            }
            return Json.Str(Config.Get("graphics.consoleTarget", "auto"), "auto");
        }

        public static Dictionary<string, string> CurrentMergedOptions(string buildId, string defaultUpscaler)
        {
            Dictionary<string, string> merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            merged["console_target"] = ConsoleTargetFor(buildId);
            merged["resolution"] = "default";
            merged["display_mode"] = "borderless";
            merged["frame_rate"] = "60";
            merged["sync_interval"] = "default";
            merged["hdr"] = "off";
            merged["upscaler"] = string.IsNullOrEmpty(defaultUpscaler) ? "fsr" : defaultUpscaler;
            merged["upscaler_mode"] = "balanced";
            merged["frame_generation"] = "off";
            merged["texture_detail"] = "1 level down";
            merged["draw_scale"] = "90%";
            merged["traffic_density"] = "85%";
            merged["crowd_density"] = "85%";
            merged["motion_blur"] = "off";
            merged["reflection_quality"] = "default";
            merged["directional_shadow_quality"] = "default";

            if (LiveSync.GlobalSettingsSync || string.IsNullOrEmpty(buildId))
            {
                string sharedIni = Path.Combine(Paths.Saves, "shared", "7952987A", "settings.ini");
                foreach (KeyValuePair<string, string> kv in LiveSync.ReadIniPairsShared(sharedIni))
                {
                    merged[kv.Key] = kv.Value;
                }
            }
            if (!string.IsNullOrEmpty(buildId))
            {
                string buildIni = NativeProfile(buildId);
                foreach (KeyValuePair<string, string> kv in LiveSync.ReadIniPairsShared(buildIni))
                {
                    merged[kv.Key] = kv.Value;
                }
            }
            return merged;
        }

        private static string DetectMatchingVisualPreset(Dictionary<string, string> cur)
        {
            string tex;
            cur.TryGetValue("texture_detail", out tex);
            string mode;
            cur.TryGetValue("upscaler_mode", out mode);
            string consoleTarget;
            cur.TryGetValue("console_target", out consoleTarget);
            if (string.Equals(tex, "full", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(mode, "quality", StringComparison.OrdinalIgnoreCase) || string.Equals(mode, "native", StringComparison.OrdinalIgnoreCase)) &&
                !string.Equals(consoleTarget, "series-s", StringComparison.OrdinalIgnoreCase))
                return "qualidade";
            if (string.Equals(tex, "2 levels down", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "performance", StringComparison.OrdinalIgnoreCase))
                return "desempenho";
            return "equilibrio";
        }

        private static void ResetUntestedToDefault(Dictionary<string, string> changes, bool isVodka)
        {
            string[] keys = new[]
            {
                "directional_shadow_quality", "global_illumination_quality", "lighting_quality",
                "local_shadow_quality", "mirror_quality", "particle_quality", "reflection_quality",
                "subsurface_scatter_quality", "tessellation", "texture_quality", "texture_streaming_quality",
                "volumetrics_quality", "volumetrics_lighting_quality", "water_quality",
                "water_lighting_quality", "water_simulation_quality", "water_surface_wave_sim_quality",
                "water_tessellation_quality", "decal_quality", "pom_quality", "timecycle_quality",
                "hair_simulation_quality", "hair_gpu_memory_budget", "bvh_quality",
                "rt_directional_shadows", "rt_local_shadows", "rt_lod_light_shadows", "rt_dynamic_shadows",
                "shadow_soft_shadows", "shadow_grass_shadows", "shadow_long_shadows", "shadow_particle_shadows",
                "volumetrics_raymarch_resolution_unclamped", "water_reflection_res_x",
                "water_reflection_res_y", "water_reflection_ssr", "ssro_sample_count",
                "grass_lod", "map_msaa", "graphics_quality_preset"
            };
            foreach (string k in keys) changes[k] = "default";
            if (isVodka)
            {
                changes["ped_max_texture_quality"] = "default";
                changes["ped_prop_max_texture_quality"] = "default";
                changes["vehicle_max_texture_quality"] = "default";
                changes["weapon_max_texture_quality"] = "default";
                changes["decoration_resolution_shift"] = "default";
                changes["max_tex_upgrades_per_frame"] = "default";
                changes["manual_mip_bias"] = "default";
            }
            else
            {
                changes["people_texture_limit"] = "default";
                changes["people_props_texture_limit"] = "default";
                changes["vehicle_texture_limit"] = "default";
                changes["weapon_texture_limit"] = "default";
                changes["decoration_texture_shift"] = "default";
                changes["texture_upgrades_a_frame"] = "default";
                changes["texture_level_bias"] = "default";
                changes["object_detail_distance"] = "default";
            }
        }

        private static void ApplySurgicalVramCuts(Dictionary<string, string> changes)
        {
            changes["texture_streaming_quality"] = "low";
            changes["water_quality"] = "low";
            changes["water_lighting_quality"] = "low";
            changes["water_reflection_res_x"] = "256";
            changes["water_reflection_res_y"] = "128";
            changes["water_reflection_ssr"] = "off";
            changes["water_simulation_quality"] = "low";
            changes["water_surface_wave_sim_quality"] = "low";
            changes["water_tessellation_quality"] = "low";
            changes["mirror_quality"] = "low";
            changes["reflection_quality"] = "low";
            changes["ssro_sample_count"] = "1";
            changes["bvh_quality"] = "low";
            changes["rt_directional_shadows"] = "low";
            changes["rt_local_shadows"] = "low";
            changes["rt_lod_light_shadows"] = "off";
            changes["rt_dynamic_shadows"] = "off";
            changes["directional_shadow_quality"] = "medium";
            changes["local_shadow_quality"] = "low";
            changes["shadow_soft_shadows"] = "low";
            changes["shadow_grass_shadows"] = "low";
            changes["shadow_long_shadows"] = "off";
            changes["shadow_particle_shadows"] = "off";
            changes["volumetrics_quality"] = "low";
            changes["volumetrics_lighting_quality"] = "low";
            changes["volumetrics_raymarch_resolution_unclamped"] = "off";
            changes["hair_gpu_memory_budget"] = "low";
            changes["hair_simulation_quality"] = "low";
            changes["particle_quality"] = "low";
            changes["tessellation"] = "low";
            changes["tree_tessellation_enabled"] = "off";
            changes["map_msaa"] = "off";
        }

        internal static void CleanPortSettingsIni(string buildId)
        {
            if (string.IsNullOrEmpty(buildId)) return;
            string iniPath = NativeProfile(buildId);
            if (!File.Exists(iniPath)) return;
            bool isVodka = Builds.IsVodkaSchemaBuild(buildId, null);
            HashSet<string> removeExact = isVodka
                ? new HashSet<string>(new[]
                {
                    "antilag2", "borderless", "texture_level_bias", "people_texture_limit",
                    "people_props_texture_limit", "vehicle_texture_limit", "weapon_texture_limit",
                    "dlss_rr", "pipeline_cache_dir", "keep_graphics_pipelines", "object_detail_distance",
                    "hud_placement", "hud_scale", "exposure", "hdr_paper_white", "hdr_peak_nits",
                    "nvapi_cvv", "fov_third_on_foot", "fov_third_vehicle", "fov_first_on_foot",
                    "fov_first_vehicle", "film_grain", "decoration_texture_shift",
                    "texture_upgrades_a_frame", "weather_fix", "vsync"
                }, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(new[]
                {
                    "display_mode", "upscaler_sharpener", "manual_mip_bias", "draw_scale",
                    "decoration_resolution_shift", "ped_max_texture_quality", "ped_prop_max_texture_quality",
                    "vehicle_max_texture_quality", "weapon_max_texture_quality", "max_tex_upgrades_per_frame",
                    "aim_vignette", "depth_of_field", "heat_haze", "dark_edges", "ray_reconstruction",
                    "lod_scale"
                }, StringComparer.OrdinalIgnoreCase);

            try
            {
                string[] lines = File.ReadAllLines(iniPath, Encoding.UTF8);
                List<string> kept = new List<string>(lines.Length);
                bool changed = false;
                foreach (string line in lines)
                {
                    string trim = (line ?? "").Trim();
                    if (trim.Length > 0 && !trim.StartsWith(";") && !trim.StartsWith("#") && !trim.StartsWith("["))
                    {
                        int eq = trim.IndexOf('=');
                        if (eq > 0)
                        {
                            string key = trim.Substring(0, eq).Trim();
                            if (removeExact.Contains(key) ||
                                (isVodka && key.StartsWith("texture_distance_", StringComparison.OrdinalIgnoreCase)) ||
                                (!isVodka && key.StartsWith("tex_lod_scale_", StringComparison.OrdinalIgnoreCase)))
                            {
                                changed = true;
                                continue;
                            }
                        }
                    }
                    kept.Add(line);
                }
                if (changed) File.WriteAllLines(iniPath, kept.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("settings.clean", buildId + " -> " + ex.Message); }
        }

        public static Dictionary<string, object> ApplyPresetUniversal(string presetId, string buildId, bool syncAllPorts)
        {
            return ApplyPresetUniversalForHardware(presetId, buildId, syncAllPorts, Hardware.Report());
        }

        internal static Dictionary<string, object> ApplyPresetUniversalForHardware(string presetId, string buildId, bool syncAllPorts, Dictionary<string, object> hw)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try
            {
                LiveSync.GlobalSettingsSync = syncAllPorts;
                if (hw == null) hw = Hardware.Report();
                string gpuName = Json.Str(Json.PathGetRaw(hw, "gpu.name"), "");
                string vendor = Json.Str(Json.PathGetRaw(hw, "gpu.vendor"), "").ToLowerInvariant();
                if (string.IsNullOrEmpty(vendor) || vendor == "unknown")
                    vendor = Hardware.VendorOf(gpuName);
                int vramMb = Json.Int(Json.PathGetRaw(hw, "gpu.vramMb"), 8192);
                bool isRtx = vendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isVodka = Builds.IsVodkaSchemaBuild(buildId, null);
                string up = isRtx ? "dlss" : "fsr";

                Dictionary<string, string> changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                ResetUntestedToDefault(changes, isVodka);
                string consoleTarget;

                if (presetId == "qualidade")
                {
                    consoleTarget = "series-x";
                    changes["resolution"] = (vramMb > 0 && vramMb <= 8700) ? "1920x1080" : "2560x1440";
                    if (!isVodka) changes["vsync"] = "off";
                    changes["hdr"] = "off";
                    changes["frame_rate"] = "60";
                    changes["upscaler"] = up;
                    changes["upscaler_mode"] = "quality";
                    changes["upscaler_sharpening"] = "0.7";
                    changes["frame_generation"] = "2x";
                    changes["frame_generator"] = up;
                    changes["texture_detail"] = "full";
                    changes["crowd_density"] = "100%";
                    changes["traffic_density"] = "100%";
                    changes["motion_blur"] = "off";
                    changes["vignette"] = "off";
                    changes["vrs_enabled"] = (vendor == "amd") ? "off" : "on";
                    changes["async_compute_enabled"] = "on";
                    changes["lighting_quality"] = "ultra";
                    changes["subsurface_scatter_quality"] = "ultra";
                    changes["decal_quality"] = "ultra";
                    changes["texture_quality"] = "ultra";
                    changes["timecycle_quality"] = "high";
                    changes["directional_shadow_quality"] = "high";
                    changes["reflection_quality"] = "medium";
                    changes["water_quality"] = "medium";
                    if (isVodka)
                    {
                        changes["display_mode"] = "borderless";
                        changes["upscaler_sharpener"] = "rcas";
                        changes["draw_scale"] = "100%";
                        changes["ped_max_texture_quality"] = "ultra";
                        changes["ped_prop_max_texture_quality"] = "ultra";
                        changes["vehicle_max_texture_quality"] = "ultra";
                        changes["weapon_max_texture_quality"] = "ultra";
                    }
                    else
                    {
                        changes["borderless"] = "on";
                        changes["film_grain"] = "off";
                        changes["weather_fix"] = "on";
                        changes["people_texture_limit"] = "ultra";
                        changes["people_props_texture_limit"] = "ultra";
                        changes["vehicle_texture_limit"] = "ultra";
                        changes["weapon_texture_limit"] = "ultra";
                        if (vendor == "amd") { changes["antilag2"] = "on"; changes["reflex"] = "off"; }
                        else if (vendor == "nvidia") { changes["reflex"] = "on"; changes["antilag2"] = "off"; }
                    }
                }
                else if (presetId == "desempenho")
                {
                    consoleTarget = "series-s";
                    ApplySurgicalVramCuts(changes);
                    changes["resolution"] = "1920x1080";
                    if (!isVodka) changes["vsync"] = "off";
                    changes["hdr"] = "off";
                    changes["frame_rate"] = "40";
                    changes["upscaler"] = up;
                    changes["upscaler_mode"] = "performance";
                    changes["upscaler_sharpening"] = "0.7";
                    changes["frame_generation"] = "off";
                    changes["frame_generator"] = up;
                    changes["texture_detail"] = "2 levels down";
                    changes["crowd_density"] = "50%";
                    changes["traffic_density"] = "50%";
                    changes["motion_blur"] = "off";
                    changes["vignette"] = "off";
                    changes["vrs_enabled"] = "off";
                    changes["async_compute_enabled"] = "on";
                    changes["directional_shadow_quality"] = "low";
                    changes["grass_lod"] = "0.25";
                    if (isVodka)
                    {
                        changes["display_mode"] = "borderless";
                        changes["upscaler_sharpener"] = "rcas";
                        changes["draw_scale"] = "70%";
                        changes["depth_of_field"] = "off";
                        changes["aim_vignette"] = "off";
                        changes["heat_haze"] = "off";
                    }
                    else
                    {
                        changes["borderless"] = "on";
                        changes["film_grain"] = "off";
                        changes["object_detail_distance"] = "0.5";
                        if (vendor == "amd") { changes["antilag2"] = "on"; changes["reflex"] = "off"; }
                        else if (vendor == "nvidia") { changes["reflex"] = "on"; changes["antilag2"] = "off"; }
                    }
                }
                else
                {
                    presetId = "equilibrio";
                    consoleTarget = vramMb >= 11500 ? "series-x" : "series-s";
                    if (vramMb > 0 && vramMb <= 9500)
                        ApplySurgicalVramCuts(changes);
                    bool tier8Plus = vramMb == 0 || vramMb >= 7500;
                    bool tier10Plus = vramMb == 0 || vramMb > 9500;
                    changes["resolution"] = "1920x1080";
                    if (!isVodka) changes["vsync"] = "off";
                    changes["hdr"] = "off";
                    changes["frame_rate"] = "60";
                    changes["upscaler"] = up;
                    changes["upscaler_mode"] = (vramMb > 0 && vramMb < 7500) ? "balanced" : "quality";
                    changes["upscaler_sharpening"] = "0.6";
                    changes["frame_generation"] = (vramMb > 0 && vramMb < 7500) ? "off" : "2x";
                    changes["frame_generator"] = up;
                    changes["texture_detail"] = (vramMb > 0 && vramMb < 7500) ? "1 level down" : "full";
                    changes["crowd_density"] = "75%";
                    changes["traffic_density"] = "75%";
                    changes["motion_blur"] = "off";
                    changes["vignette"] = "off";
                    changes["vrs_enabled"] = "off";
                    changes["async_compute_enabled"] = "on";
                    changes["lighting_quality"] = "high";
                    changes["subsurface_scatter_quality"] = "ultra";
                    changes["decal_quality"] = "ultra";
                    changes["texture_quality"] = tier10Plus ? "ultra" : "high";
                    changes["timecycle_quality"] = "high";
                    changes["alpha_transmission"] = "high";
                    changes["shadow_soft_shadows"] = tier10Plus ? "high" : "low";
                    changes["global_illumination_quality"] = "medium";
                    changes["reflection_quality"] = tier10Plus ? "medium" : "low";
                    changes["ssro_sample_count"] = tier10Plus ? "2" : "1";
                    changes["rt_directional_shadows"] = tier10Plus ? "medium" : "low";
                    changes["rt_dynamic_shadows"] = tier10Plus ? "on" : "off";
                    changes["pom_quality"] = tier10Plus ? "medium" : "low";
                    changes["hair_gpu_memory_budget"] = tier10Plus ? "high" : "low";
                    changes["hair_simulation_quality"] = tier10Plus ? "high" : (tier8Plus ? "medium" : "low");
                    changes["fur_display_quality"] = tier10Plus ? "high" : "medium";
                    changes["grass_lod"] = "0.5";
                    if (isVodka)
                    {
                        changes["display_mode"] = "borderless";
                        changes["upscaler_sharpener"] = isRtx ? "default" : "rcas";
                        changes["draw_scale"] = "90%";
                        changes["depth_of_field"] = "off";
                        changes["aim_vignette"] = "off";
                        changes["heat_haze"] = "off";
                        changes["ped_max_texture_quality"] = tier10Plus ? "ultra" : "high";
                        changes["ped_prop_max_texture_quality"] = tier10Plus ? "ultra" : "high";
                        changes["vehicle_max_texture_quality"] = "high";
                        changes["weapon_max_texture_quality"] = "high";
                        changes["decoration_resolution_shift"] = "0";
                        changes["max_tex_upgrades_per_frame"] = "20";
                        changes["manual_mip_bias"] = "default";
                    }
                    else
                    {
                        changes["borderless"] = "on";
                        changes["film_grain"] = "off";
                        changes["weather_fix"] = "on";
                        changes["dlss_rr"] = "off";
                        changes["people_texture_limit"] = tier10Plus ? "ultra" : "high";
                        changes["people_props_texture_limit"] = tier10Plus ? "ultra" : "high";
                        changes["vehicle_texture_limit"] = "high";
                        changes["weapon_texture_limit"] = "high";
                        changes["mirror_quality"] = tier10Plus ? "medium" : "low";
                        changes["decoration_texture_shift"] = "0";
                        changes["texture_upgrades_a_frame"] = "20";
                        changes["texture_level_bias"] = "-0.5";
                        changes["object_detail_distance"] = "0.75";
                        if (vendor == "amd") { changes["antilag2"] = "on"; changes["reflex"] = "off"; }
                        else if (vendor == "nvidia") { changes["reflex"] = "on"; changes["antilag2"] = "off"; }
                    }
                }

                if (!string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget." + buildId, consoleTarget);
                if (syncAllPorts || string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget", consoleTarget);
                Config.Set("graphics.visualPreset", presetId);

                LiveSync.PropagateSettingsFromLauncher(buildId, "settings", changes);
                if (!syncAllPorts && !string.IsNullOrEmpty(buildId))
                {
                    CleanPortSettingsIni(buildId);
                }
                else if (syncAllPorts && Directory.Exists(Paths.Builds))
                {
                    foreach (string dir in Directory.GetDirectories(Paths.Builds))
                    {
                        string bid = Path.GetFileName(dir);
                        if (!bid.StartsWith("_")) CleanPortSettingsIni(bid);
                    }
                }
                string resStr = "1920x1080";
                changes.TryGetValue("resolution", out resStr);
                string[] dims = resStr.Split('x');
                int rw = 1920, rh = 1080;
                if (dims.Length == 2)
                {
                    int.TryParse(dims[0], out rw);
                    int.TryParse(dims[1], out rh);
                }
                bool enableVrsXml = presetId == "qualidade" && vendor != "amd";
                bool lowHeavyXml = presetId != "qualidade";
                SanitizeStorageSettingsXml(rw > 0 ? rw : 1920, rh > 0 ? rh : 1080, false, enableVrsXml, lowHeavyXml);
                res["ok"] = true;
                res["preset"] = presetId;
                res["consoleTarget"] = consoleTarget;
                res["values"] = CurrentMergedOptions(buildId, up);
                res["message"] = "Preset '" + presetId.ToUpperInvariant() + "' aplicado" + (syncAllPorts ? " e sincronizado em todos os ports!" : " neste port!");
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }
            return res;
        }

        internal static void UpdateStorageSettingsXmlResolution(int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            try
            {
                List<string> xmlFiles = new List<string>();
                string vaultXml = Path.Combine(Paths.Saves, "shared", "7952987A", "storage", "settings", "settings.xml");
                if (File.Exists(vaultXml)) xmlFiles.Add(vaultXml);
                if (Directory.Exists(Paths.Builds))
                {
                    foreach (string buildDir in Directory.GetDirectories(Paths.Builds))
                    {
                        string bXml = Path.Combine(buildDir, "data", "7952987A", "storage", "settings", "settings.xml");
                        if (File.Exists(bXml)) xmlFiles.Add(bXml);
                    }
                }
                string resText = width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
                foreach (string file in xmlFiles)
                {
                    try
                    {
                        string content = File.ReadAllText(file, Encoding.UTF8);
                        string updated = content;
                        updated = Regex.Replace(updated, "(<resolutionFullscreen>)[^<]*(</resolutionFullscreen>)", "${1}" + resText + "${2}", RegexOptions.IgnoreCase);
                        updated = Regex.Replace(updated, "(<resolutionWindowed>)[^<]*(</resolutionWindowed>)", "${1}" + resText + "${2}", RegexOptions.IgnoreCase);
                        if (updated != content)
                        {
                            File.WriteAllText(file, updated, new UTF8Encoding(false));
                        }
                    }
                    catch (Exception ex) { Log.Write("settings.xml", file + " -> " + ex.Message); }
                }
            }
            catch { }
        }

        internal static void SanitizeStorageSettingsXml(int width, int height, bool motionBlur, bool vrs)
        {
            SanitizeStorageSettingsXml(width, height, motionBlur, vrs, false);
        }

        internal static void SanitizeStorageSettingsXml(int width, int height, bool motionBlur, bool vrs, bool cutHeavyVramEffects)
        {
            try
            {
                List<string> xmlFiles = new List<string>();
                string vaultXml = Path.Combine(Paths.Saves, "shared", "7952987A", "storage", "settings", "settings.xml");
                if (File.Exists(vaultXml)) xmlFiles.Add(vaultXml);
                if (Directory.Exists(Paths.Builds))
                {
                    foreach (string buildDir in Directory.GetDirectories(Paths.Builds))
                    {
                        string bXml = Path.Combine(buildDir, "data", "7952987A", "storage", "settings", "settings.xml");
                        if (File.Exists(bXml)) xmlFiles.Add(bXml);
                    }
                }
                string resText = width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
                foreach (string file in xmlFiles)
                {
                    try
                    {
                        string content = File.ReadAllText(file, Encoding.UTF8);
                        string updated = content;
                        updated = Regex.Replace(updated, "(<resolutionFullscreen>)[^<]*(</resolutionFullscreen>)", "${1}" + resText + "${2}", RegexOptions.IgnoreCase);
                        updated = Regex.Replace(updated, "(<resolutionWindowed>)[^<]*(</resolutionWindowed>)", "${1}" + resText + "${2}", RegexOptions.IgnoreCase);
                        updated = Regex.Replace(updated, "(<anisotropicFiltering\\s+value=\")[^\"]*(\")", "${1}16${2}", RegexOptions.IgnoreCase);
                        updated = Regex.Replace(updated, "(<motionBlur\\s+value=\")[^\"]*(\")", "${1}" + (motionBlur ? "true" : "false") + "${2}", RegexOptions.IgnoreCase);
                        updated = Regex.Replace(updated, "(<vrsEnabled\\s+value=\")[^\"]*(\")", "${1}" + (vrs ? "true" : "false") + "${2}", RegexOptions.IgnoreCase);
                        if (cutHeavyVramEffects)
                        {
                            updated = Regex.Replace(updated, "(<shadowParticleShadows\\s+value=\")[^\"]*(\")", "${1}false${2}", RegexOptions.IgnoreCase);
                            updated = Regex.Replace(updated, "(<waterReflectionResX\\s+value=\")[^\"]*(\")", "${1}256${2}", RegexOptions.IgnoreCase);
                            updated = Regex.Replace(updated, "(<waterReflectionResY\\s+value=\")[^\"]*(\")", "${1}128${2}", RegexOptions.IgnoreCase);
                            updated = Regex.Replace(updated, "(<waterReflectionSSR\\s+value=\")[^\"]*(\")", "${1}false${2}", RegexOptions.IgnoreCase);
                        }
                        if (updated != content)
                        {
                            File.WriteAllText(file, updated, new UTF8Encoding(false));
                        }
                    }
                    catch (Exception ex) { Log.Write("settings.xml", file + " -> " + ex.Message); }
                }
            }
            catch { }
        }

        public static Dictionary<string, object> SaveQuickOption(string buildId, string key, string value)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try
            {
                if (string.IsNullOrEmpty(key) || !Regex.IsMatch(key, @"^[a-zA-Z0-9_]{2,48}$"))
                {
                    res["error"] = "Chave inválida.";
                    return res;
                }
                string cleanVal = (value ?? "").Trim();
                if (!Regex.IsMatch(cleanVal, @"^[a-zA-Z0-9_%., /+-]{1,64}$"))
                {
                    res["error"] = "Valor inválido.";
                    return res;
                }

                if (string.Equals(key, "console_target", StringComparison.OrdinalIgnoreCase))
                {
                    string ct = (cleanVal == "series-s" || cleanVal == "series-x") ? cleanVal : "auto";
                    if (!string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget." + buildId, ct);
                    if (LiveSync.GlobalSettingsSync || string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget", ct);
                    LiveSync.Bump("graphics", "Console alvo alterado para " + ct.ToUpperInvariant());
                    res["ok"] = true;
                    res["key"] = key;
                    res["value"] = ct;
                    return res;
                }

                if (string.Equals(key, "upscaler", StringComparison.OrdinalIgnoreCase))
                {
                    bool isVodkaSchema = Builds.IsVodkaSchemaBuild(buildId, null);
                    if (isVodkaSchema && string.Equals(cleanVal, "taa", StringComparison.OrdinalIgnoreCase))
                        cleanVal = "off";
                    else if (!isVodkaSchema && string.Equals(cleanVal, "off", StringComparison.OrdinalIgnoreCase))
                        cleanVal = "taa";
                }

                Dictionary<string, string> changes = new Dictionary<string, string>();
                changes[key] = cleanVal;

                LiveSync.PropagateSettingsFromLauncher(buildId, "settings", changes);
                if (string.Equals(key, "resolution", StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(cleanVal, @"^\d{3,5}x\d{3,5}$"))
                {
                    string[] dims = cleanVal.Split('x');
                    int rw = 0, rh = 0;
                    if (dims.Length == 2 && int.TryParse(dims[0], out rw) && int.TryParse(dims[1], out rh) && rw > 0 && rh > 0)
                        UpdateStorageSettingsXmlResolution(rw, rh);
                }
                res["ok"] = true;
                res["key"] = key;
                res["value"] = cleanVal;
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }
            return res;
        }

        public static Dictionary<string, object> ResetToDefaults(string buildId)
        {
            if (!string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget." + buildId, "auto");
            if (LiveSync.GlobalSettingsSync || string.IsNullOrEmpty(buildId)) Config.Set("graphics.consoleTarget", "auto");
            Config.Set("graphics.visualPreset", "equilibrio");
            return ApplyPresetUniversal("equilibrio", buildId, LiveSync.GlobalSettingsSync);
        }

        private static string ResolveGraphicsBuildId(string buildId)
        {
            string id = (buildId ?? "").Trim();
            if (id.Length > 0) return id;
            try
            {
                List<Dictionary<string, object>> installed = Builds.Installed();
                string first = "";
                foreach (Dictionary<string, object> b in installed)
                {
                    string bid = Json.Str(Json.Opt(b, "id"), "");
                    if (bid.Length == 0) continue;
                    if (first.Length == 0) first = bid;
                    if (Json.Bool(Json.Opt(b, "exeExists"), false)) return bid;
                }
                if (first.Length > 0) return first;
            }
            catch { }
            return "";
        }

        private static string MapGraphicsAlias(string key, bool isVodka)
        {
            string k = key.ToLowerInvariant();
            if (isVodka)
            {
                if (k == "people_texture_limit") return "ped_max_texture_quality";
                if (k == "people_props_texture_limit") return "ped_prop_max_texture_quality";
                if (k == "vehicle_texture_limit") return "vehicle_max_texture_quality";
                if (k == "weapon_texture_limit") return "weapon_max_texture_quality";
                if (k == "texture_level_bias") return "manual_mip_bias";
                if (k == "object_detail_distance") return "lod_scale";
                if (k == "decoration_texture_shift") return "decoration_resolution_shift";
                if (k == "texture_upgrades_a_frame") return "max_tex_upgrades_per_frame";
                if (k == "dlss_rr") return "ray_reconstruction";
                if (k == "borderless") return "display_mode";
            }
            else
            {
                if (k == "ped_max_texture_quality") return "people_texture_limit";
                if (k == "ped_prop_max_texture_quality") return "people_props_texture_limit";
                if (k == "vehicle_max_texture_quality") return "vehicle_texture_limit";
                if (k == "weapon_max_texture_quality") return "weapon_texture_limit";
                if (k == "manual_mip_bias") return "texture_level_bias";
                if (k == "lod_scale") return "object_detail_distance";
                if (k == "decoration_resolution_shift") return "decoration_texture_shift";
                if (k == "max_tex_upgrades_per_frame") return "texture_upgrades_a_frame";
                if (k == "ray_reconstruction") return "dlss_rr";
                if (k == "display_mode") return "borderless";
            }
            return key;
        }

        public static Dictionary<string, object> ExportProfile(string buildId)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try
            {
                string id = ResolveGraphicsBuildId(buildId);
                if (id.Length == 0)
                {
                    res["error"] = "Nenhum port instalado encontrado.";
                    return res;
                }

                Dictionary<string, string> settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string iniPath = NativeProfile(id);
                if (File.Exists(iniPath))
                {
                    foreach (string line in File.ReadAllLines(iniPath, Encoding.UTF8))
                    {
                        string trim = (line ?? "").Trim();
                        if (trim.Length == 0 || trim.StartsWith(";") || trim.StartsWith("#") || trim.StartsWith("[")) continue;
                        int eq = trim.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = trim.Substring(0, eq).Trim();
                        string val = trim.Substring(eq + 1).Trim();
                        if (key.Length == 0 || val.Length == 0) continue;
                        if (string.Equals(val, "default", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Regex.IsMatch(key, @"^[a-zA-Z0-9_]{2,48}$")) continue;
                        settings[key] = val;
                    }
                }

                string ct = Json.Str(Config.Get("graphics.consoleTarget." + id, ""), "");
                if (ct.Length == 0) ct = Json.Str(Config.Get("graphics.consoleTarget", ""), "");

                Dictionary<string, object> settingsOut = new Dictionary<string, object>();
                foreach (KeyValuePair<string, string> kv in settings)
                    settingsOut[kv.Key] = kv.Value;

                res["ok"] = true;
                res["format"] = "sixapples-graphics";
                res["version"] = 1;
                res["build"] = id;
                res["consoleTarget"] = ct;
                res["count"] = settingsOut.Count;
                res["settings"] = settingsOut;
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }
            return res;
        }

        public static Dictionary<string, object> ImportProfile(string buildId, string consoleTarget, Dictionary<string, object> settingsObj, string rawIniText)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = false;
            try
            {
                string id = ResolveGraphicsBuildId(buildId);
                if (id.Length == 0)
                {
                    res["error"] = "Nenhum port instalado encontrado.";
                    return res;
                }

                Dictionary<string, string> parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (settingsObj != null && settingsObj.Count > 0)
                {
                    foreach (KeyValuePair<string, object> kv in settingsObj)
                    {
                        string k = (kv.Key ?? "").Trim();
                        string v = kv.Value == null ? "" : Convert.ToString(kv.Value, CultureInfo.InvariantCulture).Trim();
                        if (k.Length == 0 || v.Length == 0) continue;
                        parsed[k] = v;
                    }
                }
                else if (!string.IsNullOrEmpty(rawIniText))
                {
                    string[] lines = rawIniText.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        string trim = (line ?? "").Trim();
                        if (trim.Length == 0 || trim.StartsWith(";") || trim.StartsWith("#") || trim.StartsWith("[")) continue;
                        int eq = trim.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = trim.Substring(0, eq).Trim();
                        string v = trim.Substring(eq + 1).Trim();
                        if (k.Length == 0 || v.Length == 0) continue;
                        parsed[k] = v;
                    }
                }

                if (parsed.Count == 0)
                {
                    res["error"] = "Nenhuma configuração válida encontrada no arquivo.";
                    return res;
                }

                bool isVodka = Builds.IsVodkaSchemaBuild(id, null);
                Dictionary<string, object> hw = Hardware.Report();
                string gpuName = Json.Str(Json.PathGetRaw(hw, "gpu.name"), "");
                string vendor = Json.Str(Json.PathGetRaw(hw, "gpu.vendor"), "").ToLowerInvariant();
                if (string.IsNullOrEmpty(vendor) || vendor == "unknown")
                    vendor = Hardware.VendorOf(gpuName);
                bool isRtx = vendor == "nvidia" && gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

                Dictionary<string, string> changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string> kv in parsed)
                {
                    string rawKey = kv.Key;
                    string rawVal = kv.Value;
                    if (!Regex.IsMatch(rawKey, @"^[a-zA-Z0-9_]{2,48}$")) continue;
                    if (!Regex.IsMatch(rawVal, @"^[a-zA-Z0-9_%., /+-]{1,64}$")) continue;

                    string mappedKey = MapGraphicsAlias(rawKey, isVodka);
                    string mappedVal = rawVal;

                    if (isVodka && string.Equals(rawKey, "borderless", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(rawVal, "on", StringComparison.OrdinalIgnoreCase)) mappedVal = "borderless";
                        else if (string.Equals(rawVal, "off", StringComparison.OrdinalIgnoreCase)) mappedVal = "windowed";
                    }
                    else if (!isVodka && string.Equals(rawKey, "display_mode", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(rawVal, "borderless", StringComparison.OrdinalIgnoreCase)) mappedVal = "on";
                        else if (string.Equals(rawVal, "windowed", StringComparison.OrdinalIgnoreCase)) mappedVal = "off";
                    }

                    string lowerKey = mappedKey.ToLowerInvariant();
                    if (!isRtx)
                    {
                        if ((lowerKey == "upscaler" || lowerKey == "frame_generator") &&
                            string.Equals(mappedVal, "dlss", StringComparison.OrdinalIgnoreCase))
                        {
                            mappedVal = "fsr";
                        }
                        if (lowerKey == "reflex" || lowerKey == "ray_reconstruction" || lowerKey == "dlss_rr")
                            continue;
                    }
                    if (vendor == "nvidia" && lowerKey == "antilag2")
                        mappedVal = "off";

                    if (!Regex.IsMatch(mappedKey, @"^[a-zA-Z0-9_]{2,48}$")) continue;
                    if (!Regex.IsMatch(mappedVal, @"^[a-zA-Z0-9_%., /+-]{1,64}$")) continue;

                    if (!string.Equals(mappedKey, rawKey, StringComparison.OrdinalIgnoreCase) && changes.ContainsKey(mappedKey))
                        continue;

                    changes[mappedKey] = mappedVal;
                }

                if (changes.Count == 0)
                {
                    res["error"] = "Nenhuma configuração válida encontrada no arquivo.";
                    return res;
                }

                string ct = (consoleTarget ?? "").Trim().ToLowerInvariant();
                if (ct == "series-s" || ct == "series-x" || ct == "auto")
                {
                    Config.Set("graphics.consoleTarget." + id, ct);
                    if (LiveSync.GlobalSettingsSync) Config.Set("graphics.consoleTarget", ct);
                }
                else
                {
                    ct = Json.Str(Config.Get("graphics.consoleTarget." + id, ""), "");
                }

                LiveSync.PropagateSettingsFromLauncher(id, "settings", changes);
                if (!LiveSync.GlobalSettingsSync)
                {
                    CleanPortSettingsIni(id);
                }
                else if (Directory.Exists(Paths.Builds))
                {
                    foreach (string dir in Directory.GetDirectories(Paths.Builds))
                    {
                        string bid = Path.GetFileName(dir);
                        if (!bid.StartsWith("_")) CleanPortSettingsIni(bid);
                    }
                }

                if (changes.ContainsKey("resolution") || changes.ContainsKey("motion_blur") || changes.ContainsKey("vrs_enabled"))
                {
                    int rw = 1920, rh = 1080;
                    string resStr = "";
                    if (changes.TryGetValue("resolution", out resStr))
                    {
                        string[] dims = resStr.Split('x');
                        if (dims.Length == 2)
                        {
                            int pw = 0, ph = 0;
                            if (int.TryParse(dims[0], out pw) && pw > 0) rw = pw;
                            if (int.TryParse(dims[1], out ph) && ph > 0) rh = ph;
                        }
                    }
                    string mbVal = "";
                    bool mb = changes.TryGetValue("motion_blur", out mbVal) &&
                        (string.Equals(mbVal, "on", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(mbVal, "true", StringComparison.OrdinalIgnoreCase) ||
                         mbVal == "1");
                    string vrsVal = "";
                    bool vrs = changes.TryGetValue("vrs_enabled", out vrsVal) &&
                        (string.Equals(vrsVal, "on", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(vrsVal, "true", StringComparison.OrdinalIgnoreCase) ||
                         vrsVal == "1");
                    SanitizeStorageSettingsXml(rw, rh, mb, vrs, false);
                }

                res["ok"] = true;
                res["build"] = id;
                res["appliedCount"] = changes.Count;
                res["consoleTarget"] = ct;
                res["message"] = "Perfil gráfico importado (" + changes.Count + " opções aplicadas)!";
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }
            return res;
        }
    }

    public static class Binds
    {
        public class Action
        {
            public string Id;
            public string Label;
            public string Context;
            public string Keyboard;
            public string Mouse;
            public string Gamepad;
        }

        public static List<Action> Defaults()
        {
            List<Action> actions = new List<Action>();
            actions.Add(new Action { Id = "move", Label = "Mover", Context = "onfoot", Keyboard = "W A S D", Mouse = "", Gamepad = "Left Stick" });
            actions.Add(new Action { Id = "look", Label = "Olhar", Context = "onfoot", Keyboard = "", Mouse = "Mouse", Gamepad = "Right Stick" });
            actions.Add(new Action { Id = "aim", Label = "Mirar / Interagir", Context = "onfoot", Keyboard = "", Mouse = "Right Button", Gamepad = "L2" });
            actions.Add(new Action { Id = "shoot", Label = "Atirar", Context = "onfoot", Keyboard = "", Mouse = "Left Button", Gamepad = "R2" });
            actions.Add(new Action { Id = "jump", Label = "Pular / Escalar", Context = "onfoot", Keyboard = "Space", Mouse = "", Gamepad = "A" });
            actions.Add(new Action { Id = "melee", Label = "Corpo a corpo", Context = "onfoot", Keyboard = "F", Mouse = "", Gamepad = "B" });
            actions.Add(new Action { Id = "run", Label = "Correr", Context = "onfoot", Keyboard = "Shift", Mouse = "", Gamepad = "Left Stick (clique)" });
            actions.Add(new Action { Id = "crouch", Label = "Agachar", Context = "onfoot", Keyboard = "C", Mouse = "", Gamepad = "Right Stick (clique)" });
            actions.Add(new Action { Id = "cover", Label = "Cobertura", Context = "onfoot", Keyboard = "Q", Mouse = "", Gamepad = "R1" });
            actions.Add(new Action { Id = "lookbehind", Label = "Olhar para tras", Context = "onfoot", Keyboard = "R", Mouse = "", Gamepad = "R3" });
            actions.Add(new Action { Id = "map", Label = "Mapa", Context = "onfoot", Keyboard = "M", Mouse = "", Gamepad = "Back" });
            actions.Add(new Action { Id = "cellphone", Label = "Celular", Context = "onfoot", Keyboard = "T", Mouse = "", Gamepad = "D-pad Up" });
            actions.Add(new Action { Id = "radio", Label = "Radio", Context = "onfoot", Keyboard = "B", Mouse = "", Gamepad = "D-pad Down" });
            actions.Add(new Action { Id = "objective", Label = "Objetivo / Minimapa", Context = "onfoot", Keyboard = "N", Mouse = "", Gamepad = "D-pad Right" });
            actions.Add(new Action { Id = "detonate", Label = "Detonar explosivos", Context = "onfoot", Keyboard = "H", Mouse = "", Gamepad = "D-pad Left" });
            actions.Add(new Action { Id = "pause", Label = "Pausar", Context = "global", Keyboard = "Esc", Mouse = "", Gamepad = "Start" });
            actions.Add(new Action { Id = "enter_vehicle", Label = "Entrar no veiculo", Context = "onfoot", Keyboard = "E", Mouse = "", Gamepad = "A" });
            actions.Add(new Action { Id = "vehicle_accel", Label = "Acelerar", Context = "vehicle", Keyboard = "W", Mouse = "", Gamepad = "R2" });
            actions.Add(new Action { Id = "vehicle_brake", Label = "Frear / Re", Context = "vehicle", Keyboard = "S", Mouse = "", Gamepad = "L2" });
            actions.Add(new Action { Id = "vehicle_steer", Label = "Dirigir", Context = "vehicle", Keyboard = "A D", Mouse = "", Gamepad = "Left Stick" });
            actions.Add(new Action { Id = "vehicle_horn", Label = "Buzina", Context = "vehicle", Keyboard = "H", Mouse = "", Gamepad = "D-pad Up" });
            actions.Add(new Action { Id = "camera", Label = "Camera", Context = "global", Keyboard = "V", Mouse = "", Gamepad = "R3" });
            return actions;
        }

        public static List<Action> Load()
        {
            List<Action> actions = Defaults();
            try
            {
                string path = Path.Combine(Paths.State, "binds.json");
                if (!File.Exists(path)) return actions;
                foreach (Dictionary<string, object> saved in Json.List(Json.Parse(File.ReadAllText(path))))
                {
                    string id = Json.Str(Json.Opt(saved, "id"), "");
                    foreach (Action action in actions)
                    {
                        if (action.Id != id) continue;
                        if (saved.ContainsKey("keyboard")) action.Keyboard = Json.Str(Json.Opt(saved, "keyboard"), action.Keyboard);
                        if (saved.ContainsKey("mouse")) action.Mouse = Json.Str(Json.Opt(saved, "mouse"), action.Mouse);
                        if (saved.ContainsKey("gamepad")) action.Gamepad = Json.Str(Json.Opt(saved, "gamepad"), action.Gamepad);
                    }
                }
            }
            catch (Exception ex) { Log.Write("binds.load", ex.Message); }
            return actions;
        }

        public static List<Dictionary<string, object>> Save(List<Dictionary<string, object>> bindings)
        {
            try
            {
                Paths.Ensure(Paths.State);
                File.WriteAllText(Path.Combine(Paths.State, "binds.json"), Json.Serialize(bindings));
            }
            catch (Exception ex) { Log.Write("binds.save", ex.Message); }
            return Load().ConvertAll(delegate (Action a)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["id"] = a.Id;
                d["label"] = a.Label;
                d["context"] = a.Context;
                d["keyboard"] = a.Keyboard;
                d["mouse"] = a.Mouse;
                d["gamepad"] = a.Gamepad;
                return d;
            });
        }

        /// <summary>Exports the scheme to a bindings file inside the selected build.</summary>
        public static Dictionary<string, object> Export(string buildId)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;
            try
            {
                string dir = string.IsNullOrEmpty(buildId) ? Paths.State : Path.Combine(Paths.Builds, buildId);
                if (!Directory.Exists(dir)) dir = Paths.State;
                string path = Path.Combine(dir, "haru-launcher-binds.ini");

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; Vice Launch - esquema de controles");
                foreach (Action action in Load())
                {
                    sb.AppendLine();
                    sb.AppendLine("[" + action.Id + "]");
                    sb.AppendLine("label=" + action.Label);
                    sb.AppendLine("context=" + action.Context);
                    sb.AppendLine("keyboard=" + action.Keyboard);
                    sb.AppendLine("mouse=" + action.Mouse);
                    sb.AppendLine("gamepad=" + action.Gamepad);
                }
                File.WriteAllText(path, sb.ToString());
                result["ok"] = true;
                result["file"] = path;
                result["message"] = "Esquema exportado.";
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        /// <summary>Esquemas de teclas importados de outros launchers (INI preservados).</summary>
        public static List<Dictionary<string, object>> ImportedSchemes()
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            List<string> files = new List<string>();

            string bindsDir = Path.Combine(Workspace.ConfigRoot, "binds");
            if (Directory.Exists(bindsDir))
            {
                foreach (string file in Directory.GetFiles(bindsDir, "*.ini")) files.Add(file);
                foreach (string file in Directory.GetFiles(bindsDir, "*.txt")) files.Add(file);
            }
            try
            {
                foreach (string dir in Directory.GetDirectories(Paths.Builds))
                {
                    string profile = Path.Combine(dir, "profile");
                    if (!Directory.Exists(profile)) continue;
                    foreach (string file in Directory.GetFiles(profile, "*.ini")) files.Add(file);
                }
            }
            catch { }

            foreach (string file in files)
            {
                string content = "";
                try
                {
                    content = File.ReadAllText(file);
                    if (content.Length > 40000) content = content.Substring(0, 40000) + "\n... (cortado)";
                }
                catch (Exception ex) { content = "erro ao ler: " + ex.Message; }

                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["name"] = Path.GetFileName(file);
                entry["path"] = file;
                entry["origin"] = file.Contains(Path.Combine(Workspace.ConfigRoot, "binds")) ? "Six Apples" : Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file)));
                entry["content"] = content;
                list.Add(entry);
            }
            return list;
        }

        public static Dictionary<string, object> AsDict()
        {
            List<Action> actions = Load();
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["actions"] = actions.ConvertAll(delegate (Action a)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["id"] = a.Id;
                d["label"] = a.Label;
                d["context"] = a.Context;
                d["keyboard"] = a.Keyboard;
                d["mouse"] = a.Mouse;
                d["gamepad"] = a.Gamepad;
                return d;
            });
            result["contexts"] = new string[] { "onfoot", "vehicle", "global" };
            return result;
        }
    }
}

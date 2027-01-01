using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace HaruLauncher {
public static class Essentials {
    internal class Package {
        public string Id, Repo, Version, Name, Url, Digest;
        public bool Ghub{get{return Repo.StartsWith("rdtg/native-settings",StringComparison.OrdinalIgnoreCase);}}
        public Package(string id,string repo,string version,string name,string digest) {
            Id=id; Repo=repo; Version=version; Name=name; Digest=digest;
            Url=(Ghub?"https://git.gtahub.st/":"https://github.com/")+repo+"/releases/download/"+(Ghub?"release3":"v"+version)+"/"+name;
        }
        public string Download() {
            string file=Path.Combine(Paths.Ensure(Paths.Cache),Name);
            if(Digest!="" && TrueKeys.Hash(file)==Digest) return file;
            string temp=file+"."+Guid.NewGuid().ToString("N");
            try {
                Net.EnsureTls();
                using(var client=new WebClient()){
                    client.Headers["User-Agent"]="HaruLauncher";
                    client.DownloadFile(Url,temp);
                }
                if(Digest!="" && TrueKeys.Hash(temp)!=Digest) throw new IOException("SHA-256: "+Name);
                if(File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
                return file;
            } finally { if(File.Exists(temp))File.Delete(temp); }
        }
    }
    internal static readonly Package trueKeysPkg=new Package("keys","FiveNine/truekeys","0.4.4","truekeys-0.4.4-windows.zip","07ACA668F166BD896512E932180BB188855A1E194ADD10555A74284DA28CE8D5");
    internal static readonly Package nativeHook=new Package("native","rdtg/native-settings","0.2.1","NativeSettings-scripthookvi-v0.2.1.zip","AB5B996A1862FAB4D19498D18BFB8ECAC3A1DF312639488FC6C46150717353E1");
    internal static readonly Package nativeVise=new Package("native","rdtg/native-settings","0.2.1","NativeSettings-vise-v0.2.1.zip","A6630A414CAC2F0E3DC10C835FBEC04F441FB6A98F66C35F52A81AEE5C788952");
    internal static readonly Package viseRunner=new Package("vise","letilav0/VISE","0.9.9","VISE-Runner-Bundle-0.9.9-windows-x64.zip","7889C68A31F7B776918AAEAFE818EC5568B9F1DC57898EC33D30CCD3DFAA92F1");
    internal static readonly Package discordRpc=new Package("rpc","michaelpopi1/GTA-VI-Rich-Presence","1.0.3","gta6-discord-rpc-windows-x64.zip","424FAE862FD7728A711862CBC1F115865AECCDED70ADE9C4EEDAB1DBDD9872A1");
    internal static readonly Package viceCrash=new Package("crash","PEVsufferer/ViceCrash","1.2.0","ViceCrash-v1.2.0-win64.zip","65CDF5E0C396DB177FBA241D058F922E73400C643BB80134884D17F1C7243826");
    internal static readonly Package[] baseline={
        discordRpc,
        viceCrash
    };
    public static bool IsModEnabled(string id){
        if(id=="keys"||id=="icons"||id=="hook"||id=="native")
            return Json.Bool(Config.Get("essentials.enabled.retired."+id,false),false);
        bool defVal=id=="rpc"||id=="crash";
        return Json.Bool(Config.Get("essentials.enabled."+id,defVal),defVal);
    }
    internal static string RpcDir(){ return Path.Combine(Paths.Root,"tools","discord-rpc"); }
    internal static string RpcExePath(){ return Path.Combine(RpcDir(),"gta6_rpc.exe"); }
    internal static string ViceCrashUiPath(){ return Path.Combine(Paths.Root,"tools","vice-crash","ViceCrashUI.exe"); }
    static readonly string[] styles={"Keyboard","Xbox","PlayStation"};
    static string Field(Map m,string key){return m==null?"":Json.Str(Json.Opt(m,key),"");}
    static readonly object gate=new object();
    static Dictionary<string,Package> latest=new Dictionary<string,Package>();
    static List<Map> catalog=new List<Map>();
    static bool checking;
    static DateTime checkedAt=DateTime.MinValue;
    static int failed;
    static Package Find(Package p){
        var info=p.Id=="native"?Json.Obj(Json.Parse(Net.Get("https://git.gtahub.st/api/v1/repos/rdtg/native-settings/releases/latest",15000))):Mods.LatestRelease(p.Repo,true);
        if(info==null||info.Count==0)return null;
        string pattern="^"+Regex.Escape(p.Name).Replace(Regex.Escape(p.Version),@"(\d+\.\d+\.\d+)")+"$";
        string tagVer="";
        var tagMatch=Regex.Match(Field(info,"tag_name"),@"(\d+\.\d+\.\d+)");
        if(tagMatch.Success)tagVer=tagMatch.Groups[1].Value;
        foreach(Map asset in Json.List(Json.Opt(info,"assets"))){
            string name=Field(asset,"name");
            var match=Regex.Match(name,pattern);
            if(!match.Success)continue;
            string v=(match.Groups.Count>1&&match.Groups[1].Success)?match.Groups[1].Value:tagVer;
            if(string.IsNullOrEmpty(v))return p;
            if(new Version(v)<=new Version(p.Version))return p;
            string digest=Field(asset,"digest").Replace("sha256:","").ToUpperInvariant();
            if(!Regex.IsMatch(digest,"^[A-F0-9]{64}$") && p.Id!="native")continue;
            var result=new Package(p.Id,p.Repo,v,name,digest);
            string url=Field(asset,"browser_download_url");
            if(p.Id=="native"&&Regex.IsMatch(url,@"^https://git\.gtahub\.st/rdtg/native-settings/releases/download/[\w.-]+/"+Regex.Escape(name)+"$"))result.Url=url;
            else if(url!=result.Url&&Regex.IsMatch(url,@"^https://github\.com/"+Regex.Escape(p.Repo)+@"/releases/download/[^/]+/"+Regex.Escape(name)+"$"))result.Url=url;
            if(url==result.Url)return result;
        }
        return null;
    }
    internal static void Check(bool force){
        lock(gate){
            if(checking||(!force&&(DateTime.UtcNow-checkedAt).TotalMinutes<30))return;
            checking=true;
        }
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            var list=new List<Map>();int errors=0;
            try{
                foreach(var p in baseline)try{
                    var found=Find(p);
                    if(found!=null){lock(gate)latest[p.Id]=found;}else errors++;
                } catch{errors++;}
                try{
                    var viseFound=Find(viseRunner);
                    if(viseFound!=null){lock(gate)latest["vise"]=viseFound;}
                } catch{}
                foreach(var m in Mods.Installed())try{
                    string repo=Field(m,"repo"), current=Field(m,"version");
                    if(!Regex.IsMatch(repo,@"^[\w.-]+/[\w.-]+$")||current=="")continue;
                    string v=Field(Mods.LatestRelease(repo,true),"tag_name");
                    if(v=="")continue;
                    Version oldVer,newVer;
                    if(v!=current&&(!Version.TryParse(v.TrimStart('v'),out newVer)||!Version.TryParse(current.TrimStart('v'),out oldVer)||newVer>oldVer))
                        list.Add(new Map{{"name",Field(m,"name")},{"id",Field(m,"id")},{"targetBuild",Field(m,"targetBuild")},{"version",v}});
                } catch{}
            }finally{lock(gate){catalog=list;failed=errors;checking=false;checkedAt=DateTime.UtcNow;}}
        });
    }
    static string Bin(string id){
        if(!Regex.IsMatch(id,@"^[a-zA-Z0-9_-][\w.-]*$")) return "";
        string dir=Path.Combine(Paths.Builds,id);
        if(!Directory.Exists(dir)) return "";
        string declared=DeclaredExe(dir);
        if(declared!=""&&File.Exists(declared)){
            string folder=Path.GetFullPath(Path.GetDirectoryName(declared));
            string fullDir=Path.GetFullPath(dir).TrimEnd('\\');
            if(string.Equals(folder,fullDir,StringComparison.OrdinalIgnoreCase)||
               folder.StartsWith(fullDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                return folder;
        }
        string bin=Path.Combine(dir,"bin");
        if(Directory.Exists(bin)){
            string foundInBin=Optimizer.FindExecutableInDirectory(bin);
            if(!string.IsNullOrEmpty(foundInBin))return Path.GetDirectoryName(foundInBin);
        }
        string foundAny=Optimizer.FindExecutableInDirectory(dir);
        if(!string.IsNullOrEmpty(foundAny))return Path.GetDirectoryName(foundAny);
        return "";
    }
    static string DeclaredExe(string dir){
        try{
            string manifest=Path.Combine(dir,"build.json");
            if(!File.Exists(manifest))return "";
            return Field(Json.Obj(Json.Parse(File.ReadAllText(manifest))),"exe");
        }catch{return "";}
    }
    internal static bool Vise(string bin){
        if(bin=="")return false;
        if(File.Exists(Path.Combine(bin,"vise_core.dll"))||File.Exists(Path.Combine(bin,"VISE.dll")))return true;
        string game=Builds.GameFolder();
        return game!=""&&(File.Exists(Path.Combine(game,"vise_core.dll"))||File.Exists(Path.Combine(game,"VISE.dll")));
    }
    internal static bool IsF10Runner(string build,string bin){
        if(build==Builds.VodkaId||Builds.IsVodkaSchemaBuild(build,bin))return true;
        if(string.Equals(build,"clancy",StringComparison.OrdinalIgnoreCase))return true;
        return bin!=""&&File.Exists(Path.Combine(bin,"clancy.exe"));
    }
    static bool HasActiveHostOrLuauMods(){
        try{
            foreach(var m in LocalMods.List()){
                if(!Json.Bool(Json.Opt(m,"enabled"),false))continue;
                string payload=Json.Str(Json.Opt(m,"payload"),"");
                if(payload==""||!Directory.Exists(payload))continue;
                if(Directory.GetFiles(payload,"GTM_Host.dll",SearchOption.AllDirectories).Length>0)return true;
                if(Directory.GetFiles(payload,"*.luau",SearchOption.AllDirectories).Length>0)return true;
            }
        }catch{}
        return false;
    }
    internal static void RetireLegacyScriptHook(string bin){
        if(string.IsNullOrEmpty(bin)||!Directory.Exists(bin))return;
        string shviDir=Path.Combine(bin,"shvi");
        string proxy=Path.Combine(bin,"xinput1_4.dll");
        bool hasVise=File.Exists(Path.Combine(bin,"vise_core.dll"));
        bool hasShvi=Directory.Exists(shviDir);
        bool retireProxy=File.Exists(proxy)&&!hasVise&&(hasShvi||string.Equals(TrueKeys.Hash(proxy),"D0DC566F7B29346BC190E65A1F2931B33A8E17753E24918E65D61D1B85BCAFCF",StringComparison.OrdinalIgnoreCase));
        if(!hasShvi&&!retireProxy)return;
        string backup=Path.Combine(Paths.Backups,"essentials","retired-shvi-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
        Paths.Ensure(backup);
        if(hasShvi){
            string dst=Path.Combine(backup,"shvi");
            Directory.Move(shviDir,dst);
        }
        if(retireProxy){
            string dst=Path.Combine(backup,"xinput1_4.dll");
            File.Move(proxy,dst);
        }
        string marker=Marker(bin);
        if(File.Exists(marker)){
            try{
                var m=Read(bin);
                m.Remove("hook");
                m.Remove("native");
                if(retireProxy)m.Remove("xinput1_4.dll");
                var toDrop=new List<string>();
                foreach(string k in m.Keys)if(k.StartsWith("shvi/",StringComparison.OrdinalIgnoreCase))toDrop.Add(k);
                foreach(string k in toDrop)m.Remove(k);
                File.WriteAllText(marker,Json.Serialize(m));
            }catch{}
        }
    }
    static string ReadViseBundleVersion(string bundleJsonPath){
        try{
            if(string.IsNullOrEmpty(bundleJsonPath)||!File.Exists(bundleJsonPath))return "";
            var obj=Json.Obj(Json.Parse(File.ReadAllText(bundleJsonPath,Encoding.UTF8)));
            return Field(obj,"version").Trim();
        }catch{return "";}
    }
    internal static Package EffectiveViseRunner(){
        Package next=null;
        lock(gate)latest.TryGetValue("vise",out next);
        if(next!=null&&Updates.CompareTags(next.Version,viseRunner.Version)>0)return next;
        return viseRunner;
    }
    public static bool IsViseMenuAllowed(string bin){
        try{
            if(Trainer.Installed&&Trainer.IsGloballyEnabled())return false;
        }catch{}
        if(!string.IsNullOrEmpty(bin)&&File.Exists(Path.Combine(bin,"scripts","six_apples_trainer.luau")))
            return false;
        return Json.Bool(Config.Get("essentials.enabled.vise-menu",false),false);
    }
    internal static bool IsValidViseRunnerRoot(string dir){
        return !string.IsNullOrEmpty(dir)&&
            File.Exists(Path.Combine(dir,"vise-bundle.json"))&&
            File.Exists(Path.Combine(dir,"xinput1_4.dll"))&&
            File.Exists(Path.Combine(dir,"vise_core.dll"))&&
            File.Exists(Path.Combine(dir,"ViceHook.dll"))&&
            File.Exists(Path.Combine(dir,"plugins","vise-luau.asi"));
    }
    static string FindInstalledViseRunnerPayload(out string modVersion){
        modVersion="";
        string bestRoot="";
        try{
            foreach(var m in LocalMods.List()){
                if(!Json.Bool(Json.Opt(m,"enabled"),false))continue;
                string payload=Json.Str(Json.Opt(m,"payload"),"");
                if(payload==""||!Directory.Exists(payload))continue;
                var candidates=new List<string>{payload,LiveSync.UnwrapPayloadRoot(payload)};
                try{
                    foreach(string sub in Directory.GetDirectories(payload))candidates.Add(sub);
                }catch{}
                foreach(string cand in candidates){
                    if(!IsValidViseRunnerRoot(cand))continue;
                    string ver=ReadViseBundleVersion(Path.Combine(cand,"vise-bundle.json"));
                    if(ver=="")continue;
                    if(bestRoot==""||Updates.CompareTags(ver,modVersion)>0){
                        bestRoot=cand;
                        modVersion=ver;
                    }
                }
            }
        }catch{}
        return bestRoot;
    }
    static void CopyIfChanged(string src,string dest){
        Paths.Ensure(Path.GetDirectoryName(dest));
        if(!File.Exists(dest)||TrueKeys.Hash(dest)!=TrueKeys.Hash(src))
            File.Copy(src,dest,true);
    }
    static void SyncViseCoreFromDirectory(string srcRoot,string bin,bool needViseVfs,bool hasNativeMouse,bool allowViseMenu){
        foreach(string rel in new[]{"xinput1_4.dll","vise_core.dll","ViceHook.dll","vise-bundle.json"}){
            string s=Path.Combine(srcRoot,rel);
            if(File.Exists(s))CopyIfChanged(s,Path.Combine(bin,rel));
        }
        string iniSrc=Path.Combine(srcRoot,"vise.ini");
        string iniDst=Path.Combine(bin,"vise.ini");
        if(File.Exists(iniSrc)&&!File.Exists(iniDst))File.Copy(iniSrc,iniDst,false);
        foreach(string folder in new[]{"profiles",Path.Combine("scripts","lib")}){
            string sDir=Path.Combine(srcRoot,folder);
            if(!Directory.Exists(sDir))continue;
            foreach(string s in Directory.GetFiles(sDir,"*",SearchOption.AllDirectories)){
                string rel=s.Substring(sDir.Length).TrimStart('\\','/');
                CopyIfChanged(s,Path.Combine(bin,folder,rel));
            }
        }
        string luauSrc=Path.Combine(srcRoot,"plugins","vise-luau.asi");
        if(File.Exists(luauSrc))CopyIfChanged(luauSrc,Path.Combine(bin,"plugins","vise-luau.asi"));
        string texSrc=Path.Combine(srcRoot,"plugins","vise-textures.asi");
        if(File.Exists(texSrc))CopyIfChanged(texSrc,Path.Combine(bin,"plugins","vise-textures.asi"));
        string locDir=Path.Combine(srcRoot,"plugins","locales");
        if(Directory.Exists(locDir)){
            foreach(string s in Directory.GetFiles(locDir,"*",SearchOption.AllDirectories)){
                string rel=s.Substring(locDir.Length).TrimStart('\\','/');
                string d=Path.Combine(bin,"plugins","locales",rel);
                if(!File.Exists(d)){Paths.Ensure(Path.GetDirectoryName(d));File.Copy(s,d,false);}
            }
        }
        if(needViseVfs){
            string vfsSrc=Path.Combine(srcRoot,"plugins","vise-vfs.asi");
            if(File.Exists(vfsSrc))CopyIfChanged(vfsSrc,Path.Combine(bin,"plugins","vise-vfs.asi"));
        }
        if(!hasNativeMouse){
            string mnkSrc=Path.Combine(srcRoot,"plugins","vise-mnk.asi");
            if(File.Exists(mnkSrc))CopyIfChanged(mnkSrc,Path.Combine(bin,"plugins","vise-mnk.asi"));
        }
        if(allowViseMenu){
            string menuSrc=Path.Combine(srcRoot,"plugins","vise-menu.asi");
            if(File.Exists(menuSrc))CopyIfChanged(menuSrc,Path.Combine(bin,"plugins","vise-menu.asi"));
        }
    }
    public static void EnsureViseRuntime(string bin){
        EnsureViseRuntime(bin,false);
    }
    public static void EnsureViseRuntime(string bin,bool forceNeedViseVfs){
        if(string.IsNullOrEmpty(bin)||!Directory.Exists(bin))return;
        // Only the LARP-family ports read mouse and keyboard natively; the others (CNF included) get vise-mnk: VISE blocks the runner's polled keyboard, so the virtual pad is the keyboard.
        bool hasNativeMouse=Builds.UsesLarpCliProtocol("",Optimizer.FindExecutableInDirectory(bin));
        string pluginsDir=Path.Combine(bin,"plugins");
        string streamDir=Path.Combine(bin,"mods","stream");
        bool needViseVfs=forceNeedViseVfs||(Directory.Exists(streamDir)&&Directory.GetFiles(streamDir,"*",SearchOption.AllDirectories).Length>0);
        bool allowViseMenu=IsViseMenuAllowed(bin);
        try{
            string[] stale={
                allowViseMenu?"":Path.Combine(pluginsDir,"vise-menu.asi"),
                needViseVfs?"":Path.Combine(pluginsDir,"vise-vfs.asi"),
                Path.Combine(pluginsDir,".disabled","vise-mnk.asi"),
                hasNativeMouse?Path.Combine(pluginsDir,"vise-mnk.asi"):""
            };
            foreach(string p in stale){
                if(!string.IsNullOrEmpty(p)&&File.Exists(p))File.Delete(p);
            }
        }catch{}
        Package targetPkg=EffectiveViseRunner();
        EnsureViseMnkPlugin(bin,targetPkg,hasNativeMouse);
        EnsureViseMnkMouseLook(bin);
        string bundleJson=Path.Combine(bin,"vise-bundle.json");
        string installedVer=ReadViseBundleVersion(bundleJson);
        string modVer;
        string modRoot=FindInstalledViseRunnerPayload(out modVer);
        if(modRoot!=""&&Updates.CompareTags(modVer,targetPkg.Version)>=0&&
           (string.IsNullOrEmpty(installedVer)||Updates.CompareTags(modVer,installedVer)>=0)){
            RetireLegacyScriptHook(bin);
            SyncViseCoreFromDirectory(modRoot,bin,needViseVfs,hasNativeMouse,allowViseMenu);
            SanitizeViseNativeMap(bin);
            SanitizeViseFrameGenOverlay(bin);
            EnsureViseOverlaySafety(bin);
            return;
        }
        string core=Path.Combine(bin,"vise_core.dll");
        string xinput=Path.Combine(bin,"xinput1_4.dll");
        string viceHook=Path.Combine(bin,"ViceHook.dll");
        string luau=Path.Combine(pluginsDir,"vise-luau.asi");
        string promptHelpers=Path.Combine(bin,"scripts","lib","prompt_helpers.luau");
        bool isCurrent=!string.IsNullOrEmpty(installedVer)&&Updates.CompareTags(installedVer,targetPkg.Version)>=0;
        if(File.Exists(core)&&File.Exists(xinput)&&File.Exists(viceHook)&&File.Exists(luau)&&File.Exists(promptHelpers)&&
           (!needViseVfs||File.Exists(Path.Combine(pluginsDir,"vise-vfs.asi")))&&
           (!allowViseMenu||File.Exists(Path.Combine(pluginsDir,"vise-menu.asi")))&&
           isCurrent){
            SanitizeViseNativeMap(bin);
            SanitizeViseFrameGenOverlay(bin);
            EnsureViseOverlaySafety(bin);
            return;
        }
        // Never downgrade a newer already-installed runtime unless core files are missing.
        if(File.Exists(core)&&File.Exists(xinput)&&File.Exists(viceHook)&&File.Exists(luau)&&isCurrent){
            if(!needViseVfs&&!allowViseMenu){
                SanitizeViseNativeMap(bin);
                SanitizeViseFrameGenOverlay(bin);
                EnsureViseOverlaySafety(bin);
                return;
            }
        }
        RetireLegacyScriptHook(bin);
        string zipPath=targetPkg.Download();
        string prefix="VISE-Runner-Bundle-"+targetPkg.Version+"-windows-x64/";
        using(var zip=ZipFile.OpenRead(zipPath)){
            foreach(var entry in zip.Entries){
                if(string.IsNullOrEmpty(entry.Name))continue;
                string rel=entry.FullName.Replace('\\','/');
                if(!rel.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
                string sub=rel.Substring(prefix.Length);
                bool copy=
                    (!isCurrent&&(
                        sub=="xinput1_4.dll"||
                        sub=="vise_core.dll"||
                        sub=="ViceHook.dll"||
                        sub=="vise-bundle.json"||
                        sub.StartsWith("profiles/",StringComparison.OrdinalIgnoreCase)||
                        sub.StartsWith("scripts/lib/",StringComparison.OrdinalIgnoreCase)||
                        sub=="plugins/vise-luau.asi"||
                        sub=="plugins/vise-textures.asi"||
                        (sub=="plugins/vise-mnk.asi"&&!hasNativeMouse)))||
                    (sub=="vise.ini"&&!File.Exists(Path.Combine(bin,"vise.ini")))||
                    (sub.StartsWith("plugins/locales/",StringComparison.OrdinalIgnoreCase)&&!File.Exists(Path.Combine(bin,sub.Replace('/','\\'))))||
                    (needViseVfs&&sub=="plugins/vise-vfs.asi")||
                    (allowViseMenu&&sub=="plugins/vise-menu.asi");
                if(!copy)continue;
                string dest=Path.Combine(bin,sub.Replace('/','\\'));
                Paths.Ensure(Path.GetDirectoryName(dest));
                using(var s=entry.Open())using(var ms=new MemoryStream()){
                    s.CopyTo(ms);
                    byte[] bytes=ms.ToArray();
                    if(!File.Exists(dest)||TrueKeys.Hash(dest)!=Sha256Bytes(bytes)){
                        File.WriteAllBytes(dest,bytes);
                    }
                }
            }
        }
        SanitizeViseNativeMap(bin);
        SanitizeViseFrameGenOverlay(bin);
        EnsureViseOverlaySafety(bin);
    }
    // Fixes alternating-frame DX12 ImGui HUD flickering under FSR3 / XeSS / DLSS Frame Generation:
    // VISE 0.9.x checks `completed >= command_list_fence_` (1-frame lag) right before its 8-slot
    // `imgui_frame_fences_[imgui_slot]` ring check, causing every pacer Present to skip overlay draw.
    // D3D12 allows CommandList::Reset immediately after ExecuteCommandLists while the 8-slot allocator
    // ring protects GPU execution; bypassing the 1-frame check lets all FG frames render smoothly.
    public static bool SanitizeViseFrameGenOverlay(string bin){
        try{
            if(string.IsNullOrEmpty(bin))return false;
            string dllPath=Path.Combine(bin,"vise_core.dll");
            if(!File.Exists(dllPath))return false;
            byte[] b=File.ReadAllBytes(dllPath);
            if(b.Length<65536)return false;
            // Prefix: mov r14,rax; cmp rax,-1; jne +10; mov eax,0x887A0005; jmp <disp32>; cmp r14,[rsi+208h]; jae/jmp +0x4B
            byte[] pre1={0x4C,0x8B,0xF0,0x48,0x83,0xF8,0xFF,0x75,0x0A,0xB8,0x05,0x00,0x7A,0x88,0xE9};
            byte[] pre2={0x4C,0x3B,0xB6,0x08,0x02,0x00,0x00};
            // Target at +0x4B: cmp r14,[rsi+rbx*8+478h]
            byte[] ringCheck={0x4C,0x3B,0xB4,0xDE,0x78,0x04,0x00,0x00};
            int patchIdx=-1;
            for(int i=0;i<=b.Length-128;i++){
                bool ok=true;
                for(int j=0;j<pre1.Length;j++){if(b[i+j]!=pre1[j]){ok=false;break;}}
                if(!ok)continue;
                int p2=i+pre1.Length+4;
                for(int j=0;j<pre2.Length;j++){if(b[p2+j]!=pre2[j]){ok=false;break;}}
                if(!ok)continue;
                int jcc=p2+pre2.Length;
                byte disp=b[jcc+1];
                if(disp!=0x4B||(b[jcc]!=0x73&&b[jcc]!=0xEB))continue;
                int target=jcc+2+disp;
                if(target+ringCheck.Length>b.Length)continue;
                for(int j=0;j<ringCheck.Length;j++){if(b[target+j]!=ringCheck[j]){ok=false;break;}}
                if(!ok)continue;
                if(patchIdx>=0)return false; // Ambiguous match safety abort
                patchIdx=jcc;
            }
            if(patchIdx<0||b[patchIdx]==0xEB)return false;
            b[patchIdx]=0xEB;
            string tmp=dllPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllBytes(tmp,b);
            try{
                File.Replace(tmp,dllPath,null);
            }catch{
                File.Copy(tmp,dllPath,true);
                try{File.Delete(tmp);}catch{}
            }
            Log.Write("essentials.vise","Patched 1-frame FG overlay skip in "+dllPath);
            return true;
        }catch(Exception ex){
            Log.Write("essentials.vise","SanitizeViseFrameGenOverlay failed: "+ex.Message);
            return false;
        }
    }
    public static bool SanitizeViseNativeMap(string bin){
        try{
            if(string.IsNullOrEmpty(bin))return false;
            string mapPath=Path.Combine(bin,"profiles","natives.1.0.2.1.json");
            if(!File.Exists(mapPath))return false;
            string raw=File.ReadAllText(mapPath,Encoding.UTF8);
            if(raw.IndexOf("0xD91829BF21492ADE",StringComparison.OrdinalIgnoreCase)<0)return false;
            var doc=Json.Obj(Json.Parse(raw));
            if(doc.Count==0)return false;
            var filtered=new List<Dictionary<string,object>>();
            bool removed=false;
            foreach(var item in Json.List(Json.Opt(doc,"natives"))){
                string h=Json.Str(Json.Opt(item,"hash"),"");
                if(string.Equals(h,"0xD91829BF21492ADE",StringComparison.OrdinalIgnoreCase)){
                    removed=true;
                    continue;
                }
                filtered.Add(item);
            }
            if(!removed)return false;
            doc["natives"]=filtered.ToArray();
            string tmp=mapPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(tmp,Json.Serialize(doc),new UTF8Encoding(false));
            if(File.Exists(mapPath))File.Replace(tmp,mapPath,null);
            else File.Move(tmp,mapPath);
            Log.Write("essentials.vise","Sanitized deadlocking native 0xD91829BF21492ADE in "+mapPath);
            return true;
        }catch(Exception ex){
            Log.Write("essentials.vise","SanitizeViseNativeMap failed: "+ex.Message);
            return false;
        }
    }
    static void EnsureViseMnkPlugin(string bin,Package pkg,bool hasNativeMouse){
        try{
            if(string.IsNullOrEmpty(bin)||!Directory.Exists(bin)||hasNativeMouse)return;
            string pDir=VisePluginDir(bin);
            string asi=Path.Combine(pDir,"vise-mnk.asi");
            if(File.Exists(asi))return;
            string ver=ReadViseBundleVersion(Path.Combine(bin,"vise-bundle.json"));
            if(ver==""&&pkg!=null)ver=pkg.Version;
            if(ver=="")return;
            string zipPath=Path.Combine(Paths.Cache,"VISE-Runner-Bundle-"+ver+"-windows-x64.zip");
            if(!File.Exists(zipPath)){
                if(pkg==null)return;
                zipPath=pkg.Download();
                ver=pkg.Version;
            }
            if(!File.Exists(zipPath))return;
            string prefix="VISE-Runner-Bundle-"+ver+"-windows-x64/";
            using(var zip=ZipFile.OpenRead(zipPath)){
                var entry=zip.GetEntry(prefix+"plugins/vise-mnk.asi");
                if(entry==null)return;
                Paths.Ensure(pDir);
                using(var s=entry.Open())using(var fs=File.Create(asi))s.CopyTo(fs);
            }
        }catch{}
    }
    static void EnsureViseMnkMouseLook(string bin){
        try{
            if(string.IsNullOrEmpty(bin)||!Directory.Exists(bin))return;
            if(!File.Exists(Path.Combine(bin,"cnf.exe")))return;
            string pDir=VisePluginDir(bin);
            if(!File.Exists(Path.Combine(pDir,"vise-mnk.asi")))return;
            string iniPath=Path.Combine(pDir,"vise-mnk.ini");
            if(File.Exists(iniPath))return;
            File.WriteAllText(iniPath,"[vise-mnk]\r\nenabled = 1\r\nmouse_look_on_start = 1\r\n",new UTF8Encoding(false));
        }catch{}
    }
    static void EnsureViseOverlaySafety(string bin){
        try{
            if(string.IsNullOrEmpty(bin)||!Directory.Exists(bin))return;
            string iniPath=Path.Combine(bin,"vise.ini");
            string pDir=VisePluginDir(bin);
            bool hasGtm=File.Exists(Path.Combine(bin,"mods","GTM_Host.dll"));
            bool hasMenyoo=File.Exists(Path.Combine(bin,"mods","MenyooDX12.dll"));
            bool needLuauOverlay=File.Exists(Path.Combine(bin,"scripts","vi_emotes.luau"))||
                File.Exists(Path.Combine(bin,"scripts","six_apples_trainer.luau"));
            bool needViceHookOverlay=needLuauOverlay||(!hasGtm&&!hasMenyoo&&
                (File.Exists(Path.Combine(pDir,"LeonidaVoices.asi"))||
                 File.Exists(Path.Combine(pDir,"VicePhone.asi"))));
            bool disableOverlay=!needViceHookOverlay&&
                (hasGtm||hasMenyoo||!File.Exists(Path.Combine(pDir,"vise-menu.asi")));
            bool needLuauScripts=File.Exists(Path.Combine(pDir,"vise-luau.asi"))&&
                Directory.Exists(Path.Combine(bin,"scripts"))&&
                Directory.GetFiles(Path.Combine(bin,"scripts"),"*.luau").Length>0;
            string desiredWatch=needLuauScripts?"enable_luau_watch = true":"enable_luau_watch = false";
            var lines=File.Exists(iniPath)
                ?new List<string>(File.ReadAllLines(iniPath,Encoding.UTF8))
                :new List<string>{"[vise]","tick_hz = 60","log_level = info",desiredWatch};
            bool changed=!File.Exists(iniPath);
            int secIdx=-1,nextSec=lines.Count,ovIdx=-1,watchIdx=-1;
            for(int i=0;i<lines.Count;i++){
                string t=lines[i].Trim();
                if(t.StartsWith("[",StringComparison.Ordinal)){
                    if(string.Equals(t,"[vise]",StringComparison.OrdinalIgnoreCase)){secIdx=i;continue;}
                    if(secIdx>=0&&nextSec==lines.Count){nextSec=i;break;}
                }
                if(secIdx>=0&&nextSec==lines.Count){
                    if(Regex.IsMatch(t,@"^enable_overlay\s*=",RegexOptions.IgnoreCase))ovIdx=i;
                    else if(Regex.IsMatch(t,@"^enable_luau_watch\s*=",RegexOptions.IgnoreCase))watchIdx=i;
                }
            }
            if(secIdx<0){lines.Insert(0,"[vise]");secIdx=0;nextSec=lines.Count;changed=true;}
            if(watchIdx>=0){
                if(!string.Equals(lines[watchIdx].Trim(),desiredWatch,StringComparison.OrdinalIgnoreCase)){
                    lines[watchIdx]=desiredWatch;
                    changed=true;
                }
            }else{
                lines.Insert(nextSec,desiredWatch);
                nextSec++;
                changed=true;
            }
            if(needViceHookOverlay){
                if(ovIdx>=0){
                    if(!Regex.IsMatch(lines[ovIdx].Trim(),@"^enable_overlay\s*=\s*true$",RegexOptions.IgnoreCase)){
                        lines[ovIdx]="enable_overlay = true";
                        changed=true;
                    }
                }else{
                    lines.Insert(nextSec,"enable_overlay = true");
                    changed=true;
                }
            }else if(disableOverlay){
                if(ovIdx>=0){
                    if(!Regex.IsMatch(lines[ovIdx].Trim(),@"^enable_overlay\s*=\s*false$",RegexOptions.IgnoreCase)){
                        lines[ovIdx]="enable_overlay = false";
                        changed=true;
                    }
                }else{
                    lines.Insert(nextSec,"enable_overlay = false");
                    changed=true;
                }
            }
            if(changed)File.WriteAllLines(iniPath,lines.ToArray(),new UTF8Encoding(false));
        }catch{}
    }
    static string Sha256Bytes(byte[] bytes){
        using(var sha=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static string VisePluginDir(string bin){
        foreach(string name in new[]{"plugins",Path.Combine("VISE","plugins")})
            if(Directory.Exists(Path.Combine(bin,name)))return Path.Combine(bin,name);
        return Path.Combine(bin,"plugins");
    }
    static string NativeDir(string bin){
        return Vise(bin)?VisePluginDir(bin):Path.Combine(bin,"shvi","plugins");
    }
    static string[] Files(string id,string bin){
        if(id=="hook")return new[]{"shvi/ScriptHookVI.dll","shvi/shvi_crash.exe","shvi/natives/1794606036.json","xinput1_4.dll"};
        if(id=="native")return new[]{Rel(bin,Path.Combine(NativeDir(bin),"NativeSettings.asi")),Rel(bin,Path.Combine(NativeDir(bin),"NativeSettings.xml"))};
        return new[]{"dxgi.dll","larp-button-icons.ini"};
    }
    static string Rel(string bin,string path){
        return path.Substring(Path.GetFullPath(bin).TrimEnd('\\').Length).TrimStart('\\','/').Replace('\\','/');
    }
    static string Marker(string bin){return Path.Combine(bin,"haru-essentials.json");}
    static Map Read(string bin){
        return bin!=""&&File.Exists(Marker(bin))?Json.Obj(Json.Parse(File.ReadAllText(Marker(bin)))):new Map();
    }
    static string Installed(string bin,Map m,string id){
        if(id=="keys")return TrueKeys.InstalledVersion();
        if(bin=="")return "";
        if(id=="rpc"){
            string scriptPath=Path.Combine(bin,"scripts","discord_rpc.luau");
            return File.Exists(scriptPath)&&File.Exists(RpcExePath())&&m.ContainsKey("rpc")?Field(m,"rpc"):"";
        }
        if(id=="crash"){
            string asiPath=Path.Combine(VisePluginDir(bin),"ViceCrash.asi");
            return File.Exists(asiPath)&&m.ContainsKey("crash")?Field(m,"crash"):"";
        }
        foreach(string name in Files(id,bin)){
            string path=Path.Combine(bin,name);
            if(!File.Exists(path)||!m.ContainsKey(name))return "";
            if(!name.EndsWith(".xml")&&TrueKeys.Hash(path)!=Field(m,name))return "";
        }
        return Field(m,id);
    }
    internal static Map Status(string build){
        Check(false);
        string bin=Bin(build);
        bool vise=Vise(bin);
        var m=Read(bin);
        var items=new List<Map>();
        bool isF10=IsF10Runner(build,bin);
        if(build!=Builds.VodkaId)foreach(var p in baseline){
            if((p.Id=="hook" && (isF10 || vise)) || (p.Id=="native" && isF10)) continue;
            string v=Installed(bin,m,p.Id);
            Package next;
            lock(gate)latest.TryGetValue(p.Id,out next);
            bool supported=p.Id=="keys"||bin!="";
            items.Add(new Map{{"id",p.Id},{"version",v},{"supported",supported},{"enabled",IsModEnabled(p.Id)},
                {"latest",(next??p).Version},{"update",v!=""&&new Version((next??p).Version)>new Version(v)}});
        }
        lock(gate)return new Map{{"items",items},{"mods",catalog.FindAll(delegate(Map item){var current=Mods.InstalledState(Field(item,"id"));return current!=null&&Field(current,"version")!=Field(item,"version");})},{"checking",checking},{"failed",failed+(AppUpdate.Failed?1:0)},
            {"style",Field(m,"style")},{"auto",Config.Get("essentials.auto",true)},{"app",AppUpdate.Available},{"managed",AppUpdate.Managed},
            {"appCurrent",AppUpdate.CurrentVersion},{"appChecking",AppUpdate.Checking},{"appError",AppUpdate.LastError},
            {"edition",bin==""?"":vise?"vise":"scripthook"},{"native",NativeState(build,bin)},{"offline",OfflineOnly(build==Builds.VodkaId?Path.GetDirectoryName(Builds.VodkaExe):bin)}};
    }
    static void Put(string path,byte[] bytes,string backup,List<Action> undo){
        Paths.Ensure(Path.GetDirectoryName(path));
        string old=Path.Combine(backup,undo.Count.ToString()+"-"+Path.GetFileName(path));
        bool exists=File.Exists(path);
        if(exists)File.Copy(path,old);
        undo.Add(delegate{if(exists)File.Copy(old,path,true);else if(File.Exists(path))File.Delete(path);});
        File.WriteAllBytes(path,bytes);
    }
    static void RemoveOtherProvider(string bin,Map m,bool vise,string backup,List<Action> undo){
        string dir=vise?Path.Combine(bin,"shvi","plugins"):VisePluginDir(bin);
        foreach(string file in new[]{"NativeSettings.asi","NativeSettings.xml"}){
            string path=Path.Combine(dir,file);
            if(!File.Exists(path))continue;
            string rel=Rel(bin,path);
            if(!m.ContainsKey(rel))continue;
            if(!file.EndsWith(".xml")&&TrueKeys.Hash(path)!=Field(m,rel))continue;
            Paths.Ensure(backup);
            string copy=Path.Combine(backup,undo.Count.ToString()+"-"+file);
            File.Copy(path,copy,true);
            string target=path;
            undo.Add(delegate{if(File.Exists(copy))File.Copy(copy,target,true);});
            File.Delete(path);
            m.Remove(rel);
        }
    }
    static void Deploy(string bin,Map m,Package p,string style,string backup,List<Action> undo){
        string[] files=Files(p.Id,bin);
        foreach(string name in files){
            string path=Path.Combine(bin,name);
            if(p.Id=="icons"&&File.Exists(path)&&(!m.ContainsKey(name)||TrueKeys.Hash(path)!=Field(m,name)))
                throw new IOException("Manual file / arquivo externo: "+path);
        }
        using(var zip=ZipFile.OpenRead(p.Download())){
            foreach(string name in files){
                string path=Path.Combine(bin,name);
                byte[] bytes=null;
                if(name.EndsWith(".ini"))bytes=Encoding.ASCII.GetBytes("style="+style+"\r\npack=\r\n");
                else {
                    string source=p.Id=="hook"?"runner/"+name:p.Id=="icons"?Path.GetFileNameWithoutExtension(p.Name)+"/payload/button-icons-dxgi.dll":Path.GetFileName(name);
                    var entry=zip.GetEntry(source);
                    if(entry==null||entry.Length>67108864||entry.Length==0)throw new IOException("Invalid package: "+source);
                    if(name.EndsWith(".xml")&&File.Exists(path)&&TrueKeys.Hash(path)!=Field(m,name))continue;
                    using(var stream=entry.Open())using(var buffer=new MemoryStream()){stream.CopyTo(buffer);bytes=buffer.ToArray();}
                }
                Put(path,bytes,backup,undo);
                m[name]=TrueKeys.Hash(path);
            }
        }
        m[p.Id]=p.Version;
        if(p.Id=="icons")m["style"]=style;
    }
    static void EnsureRpcConfig(string buildId,string bin){
        string rpcDir=Paths.Ensure(RpcDir());
        string cfgPath=Path.Combine(rpcDir,"config.json");
        Map cfg=File.Exists(cfgPath)?Json.Obj(Json.Parse(File.ReadAllText(cfgPath,Encoding.UTF8))):new Map();
        if(Field(cfg,"application_id")=="")cfg["application_id"]="1581823566062686361";
        if(!cfg.ContainsKey("poll_interval_sec"))cfg["poll_interval_sec"]=2.5;
        cfg["process_names"]=new[]{"clancy.exe","larp.exe","frankenstein.exe","suspect-native.exe","vodka.exe","kovak.exe","tequila.exe","whiskey-hybrid.exe","whiskey-hybrid-compat.exe","MiniXS.exe","victory.exe","victory-amd.exe","game_scarlett_master.exe","cnf.exe","cnf-larp.exe","xmem","vesper"};
        Map pathsObj=Json.Obj(Json.Opt(cfg,"paths"));
        pathsObj["vise_json"]=Path.Combine(bin,"scripts",".data","discord_rpc.json");
        pathsObj["larp_data_dir"]=string.IsNullOrEmpty(buildId)?"auto":Path.Combine(Paths.Builds,buildId,"data");
        if(!pathsObj.ContainsKey("play_log"))pathsObj["play_log"]="auto";
        if(!pathsObj.ContainsKey("ipc_socket"))pathsObj["ipc_socket"]="auto";
        cfg["paths"]=pathsObj;
        File.WriteAllText(cfgPath,Json.Serialize(cfg),new UTF8Encoding(false));
    }
    static void DeployRpc(string buildId,string bin,Map m,Package p,string backup,List<Action> undo){
        string rpcDir=Paths.Ensure(RpcDir());
        using(var zip=ZipFile.OpenRead(p.Download())){
            var luauEntry=zip.GetEntry("scripts/discord_rpc.luau");
            if(luauEntry==null||luauEntry.Length==0)throw new IOException("Invalid package: scripts/discord_rpc.luau");
            string scriptPath=Path.Combine(bin,"scripts","discord_rpc.luau");
            byte[] luauBytes;
            using(var s=luauEntry.Open())using(var ms=new MemoryStream()){s.CopyTo(ms);luauBytes=ms.ToArray();}
            if(undo!=null)Put(scriptPath,luauBytes,backup,undo);
            else{Paths.Ensure(Path.GetDirectoryName(scriptPath));File.WriteAllBytes(scriptPath,luauBytes);}
            if(m!=null){m["scripts/discord_rpc.luau"]=TrueKeys.Hash(scriptPath);m["rpc"]=p.Version;}
            foreach(string tool in new[]{"gta6_rpc.exe","places.json","config.json"}){
                string dst=Path.Combine(rpcDir,tool);
                if(tool=="config.json"&&File.Exists(dst))continue;
                var te=zip.GetEntry(tool);
                if(te==null||te.Length==0)continue;
                byte[] tb;
                using(var s=te.Open())using(var ms=new MemoryStream()){s.CopyTo(ms);tb=ms.ToArray();}
                if(!File.Exists(dst)||TrueKeys.Hash(dst)!=Sha256Bytes(tb))File.WriteAllBytes(dst,tb);
            }
        }
        EnsureRpcConfig(buildId,bin);
    }
    static void DeployVicePlugin(string bin,Map m,Package p,string backup,List<Action> undo){
        string pDir=VisePluginDir(bin);
        using(var zip=ZipFile.OpenRead(p.Download())){
            if(p.Id=="crash"){
                var asi=zip.GetEntry("ViceCrash.asi");
                if(asi==null||asi.Length==0)throw new IOException("Invalid package: ViceCrash.asi");
                using(var s=asi.Open())using(var ms=new MemoryStream()){s.CopyTo(ms);Put(Path.Combine(pDir,"ViceCrash.asi"),ms.ToArray(),backup,undo);}
                var ini=zip.GetEntry("ViceCrash.ini");
                string iniDst=Path.Combine(pDir,"ViceCrash.ini");
                if(ini!=null&&!File.Exists(iniDst)){
                    using(var s=ini.Open())using(var ms=new MemoryStream()){s.CopyTo(ms);Put(iniDst,ms.ToArray(),backup,undo);}
                }
                var ui=zip.GetEntry("ViceCrashUI.exe");
                if(ui!=null&&ui.Length>0){
                    string uiDst=ViceCrashUiPath();
                    Paths.Ensure(Path.GetDirectoryName(uiDst));
                    byte[] uiBytes;
                    using(var s=ui.Open())using(var ms=new MemoryStream()){s.CopyTo(ms);uiBytes=ms.ToArray();}
                    if(!File.Exists(uiDst)||TrueKeys.Hash(uiDst)!=Sha256Bytes(uiBytes))File.WriteAllBytes(uiDst,uiBytes);
                }
                m["crash"]=p.Version;
            }
        }
    }
    public static string PrepareDiscordRpcForLaunch(string buildId,string binDir){
        if(!IsModEnabled("rpc")||string.IsNullOrEmpty(binDir)||!Directory.Exists(binDir))return "";
        try{
            string scriptPath=Path.Combine(binDir,"scripts","discord_rpc.luau");
            if(!File.Exists(RpcExePath())||!File.Exists(scriptPath)){
                DeployRpc(buildId,binDir,null,discordRpc,null,null);
            }else{
                EnsureRpcConfig(buildId,binDir);
            }
            return File.Exists(RpcExePath())?RpcExePath():"";
        }catch(Exception ex){
            Log.Write("essentials.rpc",ex.Message);
            return File.Exists(RpcExePath())?RpcExePath():"";
        }
    }
    static bool OfflineOnly(string bin){
        return !String.IsNullOrEmpty(bin)&&(File.Exists(Path.Combine(bin,"shvi","ScriptHookVI.dll"))||File.Exists(Path.Combine(NativeDir(bin),"NativeSettings.asi")));
    }
    static void ToggleNative(string id,bool enable){
        lock(Updates.FilesLock){
            Builds.RequireGameClosed();
            string bin=Bin(id);
            if(bin==""||id==Builds.VodkaId)throw new IOException("Unsupported build / Build incompatível");
            string path=Path.Combine(NativeDir(bin),"NativeSettings.asi");
            string off=path+".disabled";
            File.Move(enable?off:path,enable?path:off);
            Config.Set("essentials.enabled.retired.native",enable);
        }
    }
    internal static void BeforeLaunch(string id,bool online){
        string bin=id==Builds.VodkaId?Path.GetDirectoryName(Builds.VodkaExe):Bin(id);
        if(online){
            bool host=OfflineOnly(bin);
            if(host)throw new IOException("Native Settings / ScriptHook VI: offline only · somente modo história.");
            return;
        }
        bool useF10=IsF10Runner(id,bin);
        if(useF10||HasActiveHostOrLuauMods())RetireLegacyScriptHook(bin);
        if(id!=Builds.VodkaId && Json.Bool(Config.Get("essentials.auto",true),true))Apply(id,false,"");
    }
    static void RetireConflictingDefaults(string bin,Map m,ref bool manifestDirty){
        try{if(!IsModEnabled("keys"))TrueKeys.UninstallIfManaged();}catch{}
        if(bin=="")return;
        if(!IsModEnabled("icons")){
            foreach(string fn in Files("icons",bin)){
                string fp=Path.Combine(bin,fn);
                if(File.Exists(fp)&&m.ContainsKey(fn)&&TrueKeys.Hash(fp)==Field(m,fn)){
                    try{File.Delete(fp);}catch{}
                }
                if(m.Remove(fn))manifestDirty=true;
            }
            if(m.Remove("icons"))manifestDirty=true;
            if(m.Remove("style"))manifestDirty=true;
        }
        if(!IsModEnabled("native")||IsF10Runner("",bin)){
            string vpDir=VisePluginDir(bin);
            foreach(string fn in new[]{"NativeSettings.asi","NativeSettings.asi.disabled","NativeSettings.xml"}){
                string fp=Path.Combine(vpDir,fn);
                if(File.Exists(fp)&&m.ContainsKey(Rel(bin,fp))){
                    try{File.Delete(fp);}catch{}
                }
                if(m.Remove(Rel(bin,fp)))manifestDirty=true;
            }
            if(m.Remove("native"))manifestDirty=true;
        }
    }
    internal static void Apply(string id,bool update,string style){
        lock(Updates.FilesLock){
            Builds.RequireGameClosed();
            if(id==Builds.VodkaId)throw new IOException("External build / Build externa.");
            string bin=Bin(id);
            var m=Read(bin);
            if(style=="")style=Field(m,"style");
            if(style=="")style="Keyboard";
            if(Array.IndexOf(styles,style)<0)throw new IOException("Invalid style");
            var undo=new List<Action>();
            string backup=Path.Combine(Paths.Backups,"essentials",Guid.NewGuid().ToString("N"));
            bool manifestDirty=false;
            try{
                if(bin!=""&&(IsModEnabled("native")||IsModEnabled("rpc")||IsModEnabled("crash")||IsF10Runner(id,bin)||HasActiveHostOrLuauMods()))
                    EnsureViseRuntime(bin);
                bool vise=Vise(bin);
                bool skipLegacyHook=IsF10Runner(id,bin)||HasActiveHostOrLuauMods();
                if(skipLegacyHook)RetireLegacyScriptHook(bin);
                if(bin!=""){
                    RetireConflictingDefaults(bin,m,ref manifestDirty);
                    string openAccess=Path.Combine(bin,"scripts","open_access.luau");
                    if(File.Exists(openAccess))File.Delete(openAccess);
                    string libDir=Path.Combine(bin,"scripts","lib");
                    if(Directory.Exists(libDir)){
                        foreach(string f in Directory.GetFiles(libDir,"open_access_*.luau"))File.Delete(f);
                    }
                    if(m.Remove("interiors"))manifestDirty=true;
                }
                foreach(var p in baseline){
                    bool modOn=IsModEnabled(p.Id);
                    if(p.Id=="keys"){
                        Package keysNext=null;
                        if(update)lock(gate)latest.TryGetValue(p.Id,out keysNext);
                        Package keysTarget=(update&&keysNext!=null)?keysNext:p;
                        string curKeys=TrueKeys.InstalledVersion();
                        bool needKeys=curKeys==""||
                            new Version(curKeys)<new Version(p.Version)||
                            (update&&new Version(curKeys)<new Version(keysTarget.Version));
                        if(modOn && needKeys)TrueKeys.ApplyPackage(keysTarget);
                        continue;
                    }
                    if(bin=="")continue;
                    if(p.Id=="hook" && (skipLegacyHook || vise))continue;
                    if(p.Id=="native" && IsF10Runner(id,bin)){
                        string vpDir=VisePluginDir(bin);
                        foreach(string fn in new[]{"NativeSettings.asi","NativeSettings.asi.disabled","NativeSettings.xml"}){
                            string fp=Path.Combine(vpDir,fn);
                            if(File.Exists(fp)){File.Delete(fp);manifestDirty=true;}
                            string relKey=Rel(bin,fp);
                            if(m.Remove(relKey))manifestDirty=true;
                        }
                        if(m.Remove("native"))manifestDirty=true;
                        continue;
                    }
                    if(!modOn){
                        if(p.Id=="native"){
                            string asi=Path.Combine(NativeDir(bin),"NativeSettings.asi");
                            string off=asi+".disabled";
                            if(File.Exists(asi)){if(File.Exists(off))File.Delete(off);File.Move(asi,off);}
                        }else if(p.Id=="rpc"){
                            string sp=Path.Combine(bin,"scripts","discord_rpc.luau");
                            if(File.Exists(sp))File.Delete(sp);
                            if(m.Remove("rpc")||m.Remove("scripts/discord_rpc.luau"))manifestDirty=true;
                        }else if(p.Id=="crash"){
                            string pDir=VisePluginDir(bin);
                            foreach(string fn in new[]{"ViceCrash.asi","ViceCrash.ini"}){
                                string fp=Path.Combine(pDir,fn);
                                if(File.Exists(fp))File.Delete(fp);
                            }
                            if(m.Remove("crash"))manifestDirty=true;
                        }else if(p.Id=="icons"){
                            foreach(string fn in Files("icons",bin)){
                                string fp=Path.Combine(bin,fn);
                                if(File.Exists(fp)&&m.ContainsKey(fn)&&TrueKeys.Hash(fp)==Field(m,fn))File.Delete(fp);
                                if(m.Remove(fn))manifestDirty=true;
                            }
                            if(m.Remove("icons"))manifestDirty=true;
                        }
                        continue;
                    }
                    if(p.Id=="native"){
                        string asi=Path.Combine(NativeDir(bin),"NativeSettings.asi");
                        string off=asi+".disabled";
                        if(!File.Exists(asi)&&File.Exists(off))File.Move(off,asi);
                    }
                    Package source=p;
                    if(p.Id=="native"&&vise)source=update?(Find(nativeVise)??nativeVise):nativeVise;
                    string v=Installed(bin,m,p.Id);
                    Package next=null;
                    if(update)lock(gate)latest.TryGetValue(p.Id,out next);
                    var target=p.Id=="native"?source:(update&&next!=null?next:p);
                    if(p.Id=="native"&&update&&next!=null&&new Version(next.Version)>new Version(source.Version))
                        target=new Package("native",nativeVise.Repo,next.Version,(vise?nativeVise:nativeHook).Name,vise?"":next.Digest);
                    if(v!=""&&(!update||new Version(v)>=new Version(target.Version))){
                        if(p.Id=="rpc"){EnsureRpcConfig(id,bin);continue;}
                        if(p.Id!="icons"||style==Field(m,"style"))continue;
                        Paths.Ensure(backup);
                        string ini="larp-button-icons.ini";
                        Put(Path.Combine(bin,ini),Encoding.ASCII.GetBytes("style="+style+"\r\npack=\r\n"),backup,undo);
                        m[ini]=TrueKeys.Hash(Path.Combine(bin,ini));m["style"]=style;
                        continue;
                    }
                    if(p.Id=="native")RemoveOtherProvider(bin,m,vise,backup,undo);
                    Paths.Ensure(backup);
                    if(p.Id=="rpc"){DeployRpc(id,bin,m,target,backup,undo);continue;}
                    if(p.Id=="crash"){DeployVicePlugin(bin,m,target,backup,undo);continue;}
                    Deploy(bin,m,target,style,backup,undo);
                }
                if(bin!="")EnsureViseOverlaySafety(bin);
                if(undo.Count>0||manifestDirty){
                    Paths.Ensure(backup);
                    Put(Marker(bin),Encoding.UTF8.GetBytes(Json.Serialize(m)),backup,undo);
                    string legacy=Path.Combine(bin,"mods","button-icons-dxgi.dll");
                    string index=Path.Combine(bin,"mods","haru-managed.txt");
                    if(File.Exists(index)&&Array.IndexOf(File.ReadAllLines(index),"button-icons-dxgi.dll")>=0&&
                       File.Exists(legacy)&&TrueKeys.Hash(legacy)=="C62EDA8ABCCF14C5E123173C762867234B566C0241EEC0AB751A331F5A552F9D")
                        File.Move(legacy,Path.Combine(backup,"button-icons-dxgi.dll"));
                }
            }catch{
                undo.Reverse();
                foreach(var restore in undo)try{restore();}catch(Exception e){Log.Write("essentials.rollback",e.Message);}
                throw;
            }
        }
    }
    internal static Map Native(string build,Map change){
        lock(Updates.FilesLock)try{
            string bin=Bin(build);
            var state=NativeState(build,bin);
            var empty=new Map{{"rows",new List<Map>()},{"state",state}};
            bool f10=Field(state,"edition")=="f10";
            var xml=new System.Xml.XmlDocument{XmlResolver=null};
            if(f10)Graphics.VodkaSchema(xml);
            else{
                if(bin=="")return empty;
                string schema=Path.Combine(NativeDir(bin),"NativeSettings.xml");
                if(!File.Exists(schema))return empty;
                using(var reader=System.Xml.XmlReader.Create(schema,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,MaxCharactersInDocument=2097152}))xml.Load(reader);
                if(xml.DocumentElement.HasAttribute("data-dir"))throw new IOException("Native Settings: custom data-dir");
            }
            string root=Path.Combine(Paths.Builds,build,"data","7952987A");
            var paths=new Dictionary<string,string>();
            var lines=new Dictionary<string,string[]>();
            var hashes=new Dictionary<string,string>();
            var index=new Dictionary<string,Dictionary<string,int>>();
            foreach(string file in f10?new[]{"settings"}:new[]{"settings","menu","controls"}){
                string path=file=="controls"?Path.Combine(Paths.Builds,build,"controls.ini"):Path.Combine(root,file=="settings"?"settings.ini":"menu_style.ini");
                if(!File.Exists(path))continue;
                paths[file]=path;
                hashes[file]=TrueKeys.Hash(path);
                string[] body=File.ReadAllLines(path);
                lines[file]=body;
                var keys=new Dictionary<string,int>();
                for(int i=0;i<body.Length;i++){
                    int pos=body[i].IndexOf('=');
                    if(pos>0)keys[body[i].Substring(0,pos).Trim()]=i;
                }
                index[file]=keys;
            }
            var rows=new List<Map>();
            foreach(System.Xml.XmlElement row in xml.SelectNodes("//row")){
                string file=row.GetAttribute("file");
                if(!lines.ContainsKey(file))continue;
                if(row.GetAttribute("mode")=="read-only")continue;
                string key=row.GetAttribute("key");
                if(!Regex.IsMatch(key,@"^\w+$"))continue;
                bool present=index[file].ContainsKey(key);
                string value=present?lines[file][index[file][key]].Substring(lines[file][index[file][key]].IndexOf('=')+1).Trim():row.GetAttribute("default");
                if(f10)value=value.Split(';','#')[0].Trim();
                var options=new Map();
                foreach(System.Xml.XmlElement choice in row.SelectNodes("choice")){
                    string val=choice.GetAttribute("value");
                    if(f10||Regex.IsMatch(val,@"\A[a-zA-Z0-9_.+-]{1,64}\z"))options[val]=choice.GetAttribute("label");
                }
                if(options.Count==0)continue;
                if(change!=null&&Field(change,"file")==file&&Field(change,"key")==key){
                    if(!present)throw new IOException("Setting not in this build / Configuração não existe nesta build.");
                    Builds.RequireGameClosed();
                    string next=Field(change,"value");
                    if(!options.ContainsKey(next)||hashes[file]!=Field(change,"hash"))throw new IOException("Setting changed. Reload / Configuração alterada. Recarregue.");
                    string path=paths[file];
                    string[] body=lines[file];
                    int line=index[file][key];
                    int comment=f10?body[line].IndexOfAny(new[]{';','#'}):-1;
                    body[line]=key+" = "+next+(comment<0?"":" "+body[line].Substring(comment));
                    string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{
                        File.WriteAllLines(tmp,body);
                        if(TrueKeys.Hash(path)!=hashes[file])throw new IOException("File changed / Arquivo alterado");
                        File.Replace(tmp,path,Path.Combine(Paths.Ensure(Path.Combine(Paths.Backups,"native-settings")),build+"-"+file+".bak"));
                    }finally{if(File.Exists(tmp))File.Delete(tmp);}
                    if(!f10 || build != Builds.VodkaId){
                        var syncMap=new Dictionary<string,string>();
                        syncMap[key]=next;
                        LiveSync.PropagateSettingsFromLauncher(build,file,syncMap);
                    }
                    return new Map{{"ok",true}};
                }
                string section=row.ParentNode!=null&&row.ParentNode is System.Xml.XmlElement?((System.Xml.XmlElement)row.ParentNode).GetAttribute("label"):"";
                string tab=row.ParentNode!=null&&row.ParentNode.ParentNode is System.Xml.XmlElement?((System.Xml.XmlElement)row.ParentNode.ParentNode).GetAttribute("label"):"";
                rows.Add(new Map{{"label",row.GetAttribute("label")},{"tab",tab},{"section",section},{"key",key},{"file",file},
                    {"kind",row.GetAttribute("kind")},{"help",row.GetAttribute("help")},{"mode",row.GetAttribute("mode")},
                    {"available",present},{"hash",hashes[file]},{"value",value},{"options",options}});
            }
            if(change!=null)throw new IOException("Native Settings: unknown setting");
            return new Map{{"rows",rows},{"state",state}};
        }catch(Exception e){return new Map{{"error",e.Message}};}
    }
    internal static Map NativeState(string build,string bin){
        bool hasNative=bin!=""&&File.Exists(Path.Combine(NativeDir(bin),"NativeSettings.asi"))&&File.Exists(Path.Combine(NativeDir(bin),"NativeSettings.xml"));
        bool hasDisabled=!hasNative&&bin!=""&&File.Exists(Path.Combine(NativeDir(bin),"NativeSettings.asi.disabled"));
        if(((build==Builds.VodkaId && Builds.VodkaExe!="") || IsF10Runner(build,bin)) && Environment.GetEnvironmentVariable("LARP_HARU_F10")!="0"){
            string logPath=hasNative&&Vise(bin)?ViseLog(bin):"";
            string f10Line=logPath!=""?LastLine(logPath,"[Native Settings]"):"";
            return new Map{{"edition","f10"},{"installed",hasNative},{"disabled",hasDisabled},{"active",hasNative&&f10Line.IndexOf("refused",StringComparison.OrdinalIgnoreCase)<0},{"reason",""},{"log",logPath},
                {"ready",File.Exists(Graphics.NativeProfile(build))},{"auto",Environment.GetEnvironmentVariable("LARP_HARU_AUTO")!="0"}};
        }
        var state=new Map{{"edition",bin==""?"":Vise(bin)?"vise":"scripthook"},{"installed",false},{"active",false},{"reason",""},{"log",""}};
        if(bin=="")return state;
        string dir=NativeDir(bin);
        bool installed=File.Exists(Path.Combine(dir,"NativeSettings.asi"))&&File.Exists(Path.Combine(dir,"NativeSettings.xml"));
        state["installed"]=installed;
        state["disabled"]=!installed&&File.Exists(Path.Combine(dir,"NativeSettings.asi.disabled"));
        if(!installed)return state;
        string log=Vise(bin)?ViseLog(bin):Path.Combine(bin,"shvi","shvi.log");
        state["log"]=log;
        string line=LastLine(log,"[Native Settings]");
        if(line=="")return state;
        int at=line.IndexOf("refused",StringComparison.OrdinalIgnoreCase);
        if(at>=0){
            state["reason"]=line.Substring(at+7).TrimStart(':',' ','-');
            return state;
        }
        state["active"]=true;
        return state;
    }
    static string ViseLog(string bin){
        try{
            var logs=new List<string>();
            foreach(string dir in new[]{bin,Builds.GameFolder()}){
                if(dir==""||!Directory.Exists(dir))continue;
                logs.AddRange(Directory.GetFiles(dir,"*.log",SearchOption.TopDirectoryOnly));
            }
            foreach(string path in logs)if(Path.GetFileName(path).IndexOf("vise",StringComparison.OrdinalIgnoreCase)>=0)return path;
            return logs.Count>0?logs[0]:"";
        }catch{return "";}
    }
    static string LastLine(string path,string marker){
        try{
            if(path==""||!File.Exists(path))return "";
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                long size=stream.Length;
                int window=(int)Math.Min(size,65536);
                stream.Seek(size-window,SeekOrigin.Begin);
                var bytes=new byte[window];
                int read=stream.Read(bytes,0,window);
                string text=Encoding.UTF8.GetString(bytes,0,read);
                string found="";
                foreach(string line in text.Split('\n'))if(line.IndexOf(marker,StringComparison.OrdinalIgnoreCase)>=0)found=line.Trim();
                return found;
            }
        }catch{return "";}
    }
    static void ToggleMod(string modId,string buildId,bool enabled,string style){
        if(modId!="keys"&&modId!="icons"&&modId!="native"&&modId!="rpc"&&modId!="crash")throw new IOException("Unknown mod: "+modId);
        if(modId=="keys"||modId=="icons"||modId=="native")Config.Set("essentials.enabled.retired."+modId,enabled);
        else Config.Set("essentials.enabled."+modId,enabled);
        var targets=new List<string>();
        foreach(var b in Builds.Installed()){
            string bid=Field(b,"id");
            if(bid!=""&&bid!=Builds.VodkaId&&!targets.Contains(bid))targets.Add(bid);
        }
        if(!string.IsNullOrEmpty(buildId)&&buildId!=Builds.VodkaId&&!targets.Contains(buildId)&&Directory.Exists(Path.Combine(Paths.Builds,buildId)))
            targets.Add(buildId);
        if(targets.Count==0){
            if(modId=="keys"&&enabled)TrueKeys.ApplyPackage(trueKeysPkg);
            return;
        }
        foreach(string bid in targets)Apply(bid,false,style);
    }
    internal static Map ActionRequest(Map body){
        try{
            string action=Field(body,"action");
            if(action=="check"){Check(true);Updates.StartCheck(true);AppUpdate.Request(false);}
            else if(action=="app-check")AppUpdate.Request(false);
            else if(action=="app")AppUpdate.Request(true);
            else if(action=="auto")Config.Set("essentials.auto",Json.Bool(Json.Opt(body,"enabled"),true));
            else if(action=="native")ToggleNative(Field(body,"build"),Json.Bool(Json.Opt(body,"enabled"),false));
            else if(action=="toggle")ToggleMod(Field(body,"id"),Field(body,"build"),Json.Bool(Json.Opt(body,"enabled"),true),Field(body,"style"));
            else if(action=="apply")Apply(Field(body,"build"),true,Field(body,"style"));
            else throw new IOException("Unknown action");
            return new Map{{"ok",true}};
        }catch(Exception ex){return new Map{{"ok",false},{"error",ex.Message}};}
    }
}
}

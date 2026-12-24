using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace HaruLauncher
{
    internal static class AppUpdate
    {
        const string Base = "https://github.com/haruzitz/six-apples-launcher/releases/";
        static System.Threading.Timer watcher;
        internal static volatile bool Failed;
        static Form owner;
        static readonly object gate=new object();
        internal static volatile string Available="";
        internal static volatile bool Checking=false;
        internal static volatile string LastError="";
        internal static bool Managed {get{return File.Exists(Path.Combine(Paths.Root,"haru.version"));}}
        internal static string CurrentVersion
        {
            get
            {
                try
                {
                    string vFile = Path.Combine(Paths.Root, "haru.version");
                    if (File.Exists(vFile)) return File.ReadAllText(vFile).Trim();
                    string uFile = Path.Combine(Paths.Root, "update.json");
                    if (File.Exists(uFile))
                    {
                        string v = Json.Str(Json.Opt(Json.Obj(Json.Parse(File.ReadAllText(uFile))), "version"), "");
                        if (v.Length > 0) return v;
                    }
                }
                catch { }
                return "dev";
            }
        }
        internal static void Request(bool install){
            if(!Managed)return;
            if(install && (owner==null || owner.IsDisposed))return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { lock (gate) Check(owner, install); }
                catch (Exception ex) { Log.Write("appupdate.bg", ex.Message); }
            });
        }
        internal static void Watch(Form form)
        {
            // Only managed installations update themselves. Never overwrite a development checkout.
            if (!Managed) return;
            owner=form;
            watcher = new System.Threading.Timer(delegate { try { Request(false); } catch { } },null,2500,6*60*60*1000);
            form.FormClosed += delegate { try { if (watcher != null) watcher.Dispose(); } catch { } };
        }
        internal static bool Verify(string version,string hash,string signature)
        {
            using(var key = new StreamReader(typeof(AppUpdate).Assembly.GetManifestResourceStream("Haru.PublicKey")))
            using(var rsa = new RSACryptoServiceProvider()) {
                rsa.PersistKeyInCsp=false;
                rsa.FromXmlString(key.ReadToEnd());
                return rsa.VerifyData(Encoding.UTF8.GetBytes("HaruLauncher|"+version+"|"+hash),
                    CryptoConfig.MapNameToOID("SHA256"),Convert.FromBase64String(signature));
            }
        }
        static void Check(Form form,bool install)
        {
            if (form!=null && form.IsDisposed) return;
            Checking=true;
            try {
                var current = new Version(File.ReadAllText(Path.Combine(Paths.Root,"haru.version")).Trim());
                string raw=Net.Get(Base+"latest/download/update.json",15000);
                if (String.IsNullOrEmpty(raw)) throw new IOException("update.json");
                var manifest=Json.Obj(Json.Parse(raw));
                string version=(string)manifest["version"], hash=(string)manifest["sha256"];
                if (!Verify(version,hash,(string)manifest["signature"])) throw new InvalidDataException("update.json signature");
                Failed=false;
                LastError="";
                if(new Version(version)<=current){Available="";return;}
                Available=version;
                if(!install || form==null || form.IsDisposed)return;
                bool en=!Convert.ToString(Config.Get("ui.language","en")).StartsWith("pt",StringComparison.OrdinalIgnoreCase);
                bool ok=(bool)form.Invoke(new Func<bool>(delegate {
                    return MessageBox.Show(form,(en?"Download and install Six Apples ":"Baixar e instalar o Six Apples ")+version+
                        (en?"? Finish any downloads first. Six Apples will close.":"? Termine os downloads antes. O Six Apples será fechado."),
                        "Six Apples",MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes;
                }));
                if (!ok) return;
                Builds.RequireGameClosed();
                string dest=Path.Combine(Path.GetTempPath(),"SixApples-"+Guid.NewGuid().ToString("N")+".exe");
                using(var client=new WebClient()) {
                    client.Headers["User-Agent"]="SixApplesLauncher";
                    client.DownloadFile(Base+"download/v"+version+"/SixApplesLauncherSetup.exe",dest);
                }
                using(var file=File.OpenRead(dest))
                using(var sha=SHA256.Create()) {
                    if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=hash)
                        throw new InvalidDataException("Invalid installer checksum");
                }
                Builds.RequireGameClosed();
                Process.Start(new ProcessStartInfo(dest,"/DIR=\""+Paths.Root+"\" /NORESTART") {UseShellExecute=true});
                form.BeginInvoke(new Action(form.Close));
            } catch(Exception ex) {
                Log.Write("app.update",ex.Message);
                Failed=true;
                LastError=ex.Message;
                if(install && form!=null && !form.IsDisposed) {
                    MessageBox.Show((!Convert.ToString(Config.Get("ui.language","en")).StartsWith("pt",StringComparison.OrdinalIgnoreCase) ? "Update unavailable. Close the game and try again later.\n" : "Atualização indisponível. Feche o jogo e tente novamente.\n")+ex.Message,"Six Apples");
                }
            } finally {
                Checking=false;
            }
        }
    }
}

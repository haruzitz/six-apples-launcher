using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HaruLauncher
{
    // Lista publica de servidores do AmericasM (americasm.tech). O launcher nao baixa nem inclui o
    // AmericasM: ele le a lista quando a aba Online abre e entrega o servidor escolhido ao programa
    // que o jogador ja instalou.
    public static class AmericasM
    {
        private const string ListUrl = "https://americasm.tech/v1/directory";
        private const int MaxBytes = 4 * 1024 * 1024;

        public static Dictionary<string, object> Servers()
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["installed"] = Installed();
            try
            {
                payload["servers"] = ParseServers(Fetch());
                payload["ok"] = true;
            }
            catch (Exception ex)
            {
                Log.Write("americasm", "Lista de servidores: " + ex.Message);
                payload["ok"] = false;
            }
            return payload;
        }

        public static Dictionary<string, object> Join(string id)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["ok"] = false;
            if (!ValidId(id)) payload["reason"] = "invalid";
            else if (!Installed()) payload["reason"] = "missing";
            else if (Builds.GamePid != 0 || LiveSync.AnyRunnerProcessOpen()) payload["reason"] = "running";
            else
            {
                try
                {
                    using (Process.Start(new ProcessStartInfo(JoinLink(id)) { UseShellExecute = true })) { }
                    payload["ok"] = true;
                }
                catch (Exception ex)
                {
                    Log.Write("americasm", "Abrir servidor: " + ex.Message);
                    payload["reason"] = "failed";
                }
            }
            return payload;
        }

        // Os textos vem de quem cria cada servidor: so entram campos conhecidos, limpos e cortados.
        // Sem nome ou sem um id valido nao ha como entrar, entao o servidor fica fora da lista.
        public static List<Dictionary<string, object>> ParseServers(string json)
        {
            object[] entries = new JavaScriptSerializer { MaxJsonLength = MaxBytes }.DeserializeObject(json) as object[];
            if (entries == null) throw new InvalidDataException("a resposta nao e uma lista de servidores");
            List<Dictionary<string, object>> servers = new List<Dictionary<string, object>>();
            foreach (object item in entries)
            {
                Dictionary<string, object> entry = item as Dictionary<string, object>;
                string id = Json.Opt(entry, "server_id") as string;
                string name = Clean(Json.Opt(entry, "name"), 80);
                if (!ValidId(id) || name.Length == 0) continue;
                List<string> tags = new List<string>();
                object[] rawTags = Json.Opt(entry, "tags") as object[];
                if (rawTags != null)
                    foreach (object raw in rawTags)
                    {
                        string tag = Clean(raw, 24);
                        if (tag.Length > 0 && tags.Count < 5) tags.Add(tag);
                    }
                Dictionary<string, object> server = new Dictionary<string, object>();
                server["id"] = id;
                server["name"] = name;
                server["description"] = Clean(Json.Opt(entry, "description"), 220);
                server["players"] = Count(Json.Opt(entry, "players"));
                server["maxPlayers"] = Count(Json.Opt(entry, "max_players"));
                server["whitelisted"] = Json.Opt(entry, "whitelisted") is bool && (bool)Json.Opt(entry, "whitelisted");
                server["tags"] = tags;
                servers.Add(server);
            }
            servers.Sort(delegate (Dictionary<string, object> a, Dictionary<string, object> b)
            {
                int order = ((int)b["players"]).CompareTo((int)a["players"]);
                return order != 0 ? order : string.Compare((string)a["name"], (string)b["name"], StringComparison.OrdinalIgnoreCase);
            });
            return servers;
        }

        public static bool ValidId(string id)
        {
            return id != null && Regex.IsMatch(id, @"\Acta:[0-9a-f]{32}\z");
        }

        public static string JoinLink(string id)
        {
            if (!ValidId(id)) throw new ArgumentException("id");
            return "americasm://connect/" + id;
        }

        // O instalador registra americasm:// como "C:\...\AmericasM.exe" --connect-uri "%1".
        private static bool Installed()
        {
            try
            {
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(@"americasm\shell\open\command"))
                {
                    Match exe = Regex.Match(key == null ? "" : Json.Str(key.GetValue(null), ""), "^\"([^\"]+)\"");
                    return exe.Success && File.Exists(exe.Groups[1].Value);
                }
            }
            catch { return false; }
        }

        private static string Fetch()
        {
            Net.EnsureTls();
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(ListUrl);
            request.UserAgent = Net.UserAgent;
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream body = new MemoryStream())
            {
                byte[] buffer = new byte[16384];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    body.Write(buffer, 0, read);
                    if (body.Length > MaxBytes) throw new InvalidDataException("lista grande demais");
                }
                return Encoding.UTF8.GetString(body.ToArray());
            }
        }

        private static int Count(object value)
        {
            return value is int ? Math.Max(0, (int)value) : 0;
        }

        // Uma linha de texto simples, sem caracteres de controle nem de direcao de escrita.
        private static string Clean(object value, int max)
        {
            StringBuilder text = new StringBuilder();
            foreach (char c in (value as string) ?? "")
                if (char.IsControl(c) || char.IsWhiteSpace(c)) text.Append(' ');
                else if (char.GetUnicodeCategory(c) != UnicodeCategory.Format || c == '\u200D') text.Append(c);
            string line = Regex.Replace(text.ToString(), " +", " ").Trim();
            if (line.Length <= max) return line;
            return line.Substring(0, char.IsHighSurrogate(line[max - 1]) ? max - 1 : max).TrimEnd() + "\u2026";
        }
    }
}

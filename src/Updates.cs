using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace HaruLauncher
{
    /// <summary>
    /// Verificacao automatica de atualizacoes das builds instaladas.
    ///
    /// Cada build instalada guarda em build.json o repositorio de origem e a versao
    /// instalada. O launcher consulta a release mais recente do repositorio e compara
    /// com a versao local. Quando ha versao nova, o usuario pode atualizar direto
    /// pela interface: o arquivo antigo e guardado em backups/builds/ antes de ser trocado.
    /// </summary>
    public static class Updates
    {
        private static readonly object Sync = new object();
        private static Dictionary<string, Dictionary<string, object>> State = new Dictionary<string, Dictionary<string, object>>();
        private static DateTime _lastCheck = DateTime.MinValue;
        private static Thread _worker;

        public static DateTime LastCheck
        {
            get { lock (Sync) { return _lastCheck; } }
        }

        /// <summary>Ultimo resultado da verificacao, sem tocar na rede.</summary>
        public static List<Dictionary<string, object>> Status()
        {
            lock (Sync)
            {
                List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                foreach (KeyValuePair<string, Dictionary<string, object>> pair in State)
                    list.Add(pair.Value);
                return list;
            }
        }

        /// <summary>Dispara a verificacao em segundo plano (nao bloqueia a interface).</summary>
        public static void StartCheck(bool force)
        {
            if (!force && Builds.GamePid != 0) return;
            lock (Sync)
            {
                if (!force && DateTime.Now - _lastCheck < TimeSpan.FromMinutes(20)) return;
                if (_worker != null && _worker.IsAlive) return;
            }

            _worker = new Thread(new ThreadStart(delegate { Check(force); }));
            _worker.IsBackground = true;
            _worker.Start();
        }

        /// <summary>Verifica todas as builds instaladas contra os repositorios de origem.</summary>
        public static List<Dictionary<string, object>> Check(bool force)
        {
            try { Achievements.CheckUpdate(force); } catch { }
            try { LocalMods.StartUpdateCheck(force); } catch { }
            List<Dictionary<string, object>> installed = Builds.Installed();
            Dictionary<string, object>[] slots = new Dictionary<string, object>[installed.Count];
            string vendor = Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.vendor"), "").ToLowerInvariant();
            using (SemaphoreSlim sem = new SemaphoreSlim(4, 4))
            {
                List<ManualResetEvent> events = new List<ManualResetEvent>();
                for (int i = 0; i < installed.Count; i++)
                {
                    int idx = i;
                    Dictionary<string, object> build = installed[idx];
                    ManualResetEvent done = new ManualResetEvent(false);
                    events.Add(done);
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        sem.Wait();
                        try { slots[idx] = CheckSingleBuild(build, vendor, force); }
                        catch { }
                        finally { sem.Release(); done.Set(); }
                    });
                }
                if (events.Count > 0)
                {
                    foreach (ManualResetEvent ev in events)
                    {
                        ev.WaitOne(25000);
                        ev.Dispose();
                    }
                }
            }
            List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null) results.Add(slots[i]);
            }

            Dictionary<string, Dictionary<string, object>> next = new Dictionary<string, Dictionary<string, object>>();
            foreach (Dictionary<string, object> status in results)
                next[Json.Str(Json.Opt(status, "id"), "")] = status;

            lock (Sync)
            {
                // Mantem o andamento de atualizacoes que ja estavam em andamento.
                foreach (KeyValuePair<string, Dictionary<string, object>> pair in State)
                {
                    if (!next.ContainsKey(pair.Key)) continue;
                    string running = Json.Str(Json.Opt(pair.Value, "updateState"), "");
                    if (running.Length > 0) next[pair.Key]["updateState"] = running;
                }
                State = next;
                _lastCheck = DateTime.Now;
            }

            Log.Write("updates", "verificacao concluida: " + results.Count + " builds");
            return results;
        }

        private static Dictionary<string, object> CheckSingleBuild(Dictionary<string, object> build, string vendor, bool force)
        {
            string id = Json.Str(Json.Opt(build, "id"), "");
            if (id.Length == 0) return null;

            Dictionary<string, object> status = new Dictionary<string, object>();
            status["id"] = id;
            status["name"] = Json.Str(Json.Opt(build, "name"), id);
            status["version"] = Json.Str(Json.Opt(build, "version"), "");
            status["updateState"] = "";

            string repoUrl = NormalizeRepoUrl(Json.Str(Json.Opt(build, "repoUrl"), ""));
            status["repoUrl"] = repoUrl;
            string repo = OwnerRepo(repoUrl);
            string gh, gHost, gRepo;
            LocalMods.NormalizeRepoSpec("", repoUrl, out gh, out gHost, out gRepo);
            bool isGitea = repo.Length == 0 && !string.IsNullOrEmpty(gHost) && !string.IsNullOrEmpty(gRepo);

            if (repo.Length == 0 && !isGitea)
            {
                status["state"] = "no-repo";
                status["message"] = "Sem repositorio vinculado para comparar.";
                status["updateAvailable"] = false;
                return status;
            }

            status["repo"] = isGitea ? (gHost + "/" + gRepo) : repo;
            status["isGitea"] = isGitea;
            status["giteaHost"] = gHost;
            status["giteaRepo"] = gRepo;
            Dictionary<string, object> release = Mods.LatestBuildReleaseAny(isGitea ? "" : repo, repoUrl, force);
            if (release == null)
            {
                status["state"] = "error";
                status["message"] = "Nao foi possivel consultar o repositorio.";
                status["updateAvailable"] = false;
                return status;
            }

            string tag = Json.Str(Json.Opt(release, "tag_name"), "");
            string resolvedHost = Json.Str(Json.Opt(release, "resolvedHost"), isGitea ? gHost : "github.com");
            status["latest"] = tag;
            status["resolvedHost"] = resolvedHost;

            List<Dictionary<string, object>> rawAssets = Json.List(Json.Opt(release, "assets"));
            status["rawAssets"] = rawAssets;
            List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> asset in rawAssets)
            {
                string url = Json.Str(Json.Opt(asset, "browser_download_url"), "");
                if (url.Length == 0) continue;
                assets.Add(new Dictionary<string, object>
                {
                    { "name", Json.Str(Json.Opt(asset, "name"), Path.GetFileName(url)) },
                    { "url", url },
                    { "size", Json.Lng(Json.Opt(asset, "size"), 0) },
                    { "digest", Json.Str(Json.Opt(asset, "digest"), "") }
                });
            }
            status["assets"] = assets;

            Builds.BuildPackagePlan mainPlan = Builds.SelectBuildPackage(rawAssets, vendor, true, Builds.IsLarpCity(repo, repoUrl));
            if (mainPlan != null) status["mainAsset"] = mainPlan.DisplayName;

            string current = Json.Str(Json.Opt(status, "version"), "");
            bool available = tag.Length > 0 && (current.Length == 0 || CompareTags(tag, current) > 0);
            status["updateAvailable"] = available;

            if (available)
            {
                status["state"] = "update";
                status["message"] = current.Length == 0
                    ? "Versao " + tag + " disponivel (versao local desconhecida)."
                    : "Nova versao: " + tag + " (voce tem " + current + ").";
            }
            else
            {
                status["state"] = "ok";
                status["message"] = tag.Length > 0 ? "Atualizado (" + tag + ")." : "Sem release publicada.";
            }
            return status;
        }

        /// <summary>Vincula (ou troca) o repositorio de uma build instalada.</summary>
        public static Dictionary<string, object> Link(string buildId, string repoUrl)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            string manifest = Workspace.BuildManifest(buildId);
            if (!File.Exists(manifest))
            {
                result["error"] = "Build nao encontrada.";
                return result;
            }

            Dictionary<string, object> data;
            try { data = Json.Obj(Json.Parse(File.ReadAllText(manifest))); }
            catch { data = new Dictionary<string, object>(); }

            data["repoUrl"] = NormalizeRepoUrl(repoUrl ?? "");
            try
            {
                File.WriteAllText(manifest, Json.Serialize(data));
                result["ok"] = true;
                result["repoUrl"] = data["repoUrl"];
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        public static string NormalizeRepoUrl(string url)
        {
            string u = (url ?? "").Trim();
            string low = u.TrimEnd('/').ToLowerInvariant();
            if (low == "https://github.com/skuza-oss/vodka")
                return "https://git.gtahub.st/skuza/vodka";
            if (low == "https://git.gtahub.st/bybogdy/victory-bogdy" ||
                low == "https://github.com/bybogdy/victory-bogdy")
                return "https://git.victorybogdy.com/victory-bogdy/victory-bogdy";
            if (low == "https://git.larpcity.xyz" ||
                low == "https://github.com/larpcity/larp" ||
                low == "https://github.com/gamingwithhomie/larp")
                return "https://git.larpcity.xyz/larpcity/larp";
            return u;
        }

        /// <summary>Baixa e instala a release mais recente da build.</summary>
        public static Dictionary<string, object> Apply(string buildId, string assetName)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;

            List<Dictionary<string, object>> statuses = Status();
            Dictionary<string, object> status = null;
            foreach (Dictionary<string, object> item in statuses)
            {
                if (Json.Str(Json.Opt(item, "id"), "") == buildId) { status = item; break; }
            }
            if (status == null)
            {
                result["error"] = "Rode a verificacao de atualizacoes primeiro.";
                return result;
            }
            try { Builds.RequireGameClosed(); }
            catch (IOException ex) { result["error"] = ex.Message; return result; }

            List<Dictionary<string, object>> rawAssets = Json.List(Json.Opt(status, "rawAssets"));
            if (rawAssets.Count == 0)
            {
                foreach (Dictionary<string, object> a in Json.List(Json.Opt(status, "assets")))
                {
                    rawAssets.Add(new Dictionary<string, object>
                    {
                        { "name", Json.Str(Json.Opt(a, "name"), "") },
                        { "browser_download_url", Json.Str(Json.Opt(a, "url"), "") },
                        { "size", Json.Lng(Json.Opt(a, "size"), 0) },
                        { "digest", Json.Str(Json.Opt(a, "digest"), "") }
                    });
                }
            }

            string repo = Json.Str(Json.Opt(status, "repo"), "");
            string repoUrl = Json.Str(Json.Opt(status, "repoUrl"), "");
            bool isGitea = Json.Bool(Json.Opt(status, "isGitea"), false);
            string gHost = Json.Str(Json.Opt(status, "giteaHost"), "");
            string gRepo = Json.Str(Json.Opt(status, "giteaRepo"), "");
            string resolvedHost = Json.Str(Json.Opt(status, "resolvedHost"), isGitea ? gHost : "github.com");
            string vendor = Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.vendor"), "").ToLowerInvariant();
            bool isLarp = Builds.IsLarpCity(repo, repoUrl);

            Builds.BuildPackagePlan plan = Builds.SelectBuildPackage(rawAssets, vendor, true, isLarp);
            if (!isLarp && !string.IsNullOrEmpty(assetName) && (plan == null || !string.Equals(plan.DisplayName, assetName, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (Dictionary<string, object> a in rawAssets)
                {
                    if (string.Equals(Json.Str(Json.Opt(a, "name"), ""), assetName, StringComparison.OrdinalIgnoreCase))
                    {
                        Builds.BuildPackagePlan overridePlan = Builds.SelectBuildPackage(new List<Dictionary<string, object>> { a }, vendor, true, false);
                        if (overridePlan != null) plan = overridePlan;
                        break;
                    }
                }
            }

            if (plan == null || plan.Assets.Count == 0)
            {
                result["error"] = "A release nao tem arquivo para baixar.";
                return result;
            }

            string[] allowedPrefixes = isGitea
                ? new[] { "https://" + gHost + "/" + gRepo + "/releases/download/", "https://" + resolvedHost + "/" + gRepo + "/releases/download/" }
                : new[] { "https://github.com/" + repo + "/releases/download/" };

            List<string> partUrls = new List<string>();
            foreach (Dictionary<string, object> part in plan.Assets)
            {
                string u = Json.Str(Json.Opt(part, "browser_download_url"), "");
                bool urlValid = u.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                if (urlValid)
                {
                    bool pfxMatch = false;
                    foreach (string pfx in allowedPrefixes)
                    {
                        if (!string.IsNullOrEmpty(pfx) && u.StartsWith(pfx, StringComparison.OrdinalIgnoreCase))
                        {
                            pfxMatch = true;
                            break;
                        }
                    }
                    urlValid = pfxMatch;
                }
                if (!urlValid)
                {
                    result["error"] = "A atualização precisa vir de uma release oficial do repositório vinculado.";
                    return result;
                }
                partUrls.Add(u);
            }

            lock (Sync)
            {
                Dictionary<string, object> curState;
                if (State.TryGetValue(buildId, out curState))
                {
                    string rs = Json.Str(Json.Opt(curState, "updateState"), "");
                    if (rs == "downloading" || rs == "installing")
                    {
                        return new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "message", "Atualizacao de " + Json.Str(Json.Opt(status, "name"), buildId) + " ja esta em andamento." }
                        };
                    }
                }
            }

            string tag = Json.Str(Json.Opt(status, "latest"), "latest");
            string name = plan.DisplayName;
            string safeName = Regex.Replace(Path.GetFileName(name) ?? "build.zip", @"[^A-Za-z0-9._-]", "_");
            if (safeName.Length == 0) safeName = "build.zip";

            string combinedSha256;
            List<string> partSha256s;
            Builds.ResolvePackageChecksums(rawAssets, plan, allowedPrefixes, out combinedSha256, out partSha256s);
            string digest = combinedSha256.Length == 64 ? ("sha256:" + combinedSha256) : "";

            string dest = Path.Combine(Paths.Ensure(Paths.Cache), "update-" + Guid.NewGuid().ToString("N") + "-" + safeName);

            string dlLabel = "Atualizar " + Json.Str(Json.Opt(status, "name"), buildId);
            DownloadJob job = partUrls.Count > 1
                ? Downloads.StartMultiPart(dlLabel, partUrls, dest, "update", plan.TotalSize, partSha256s)
                : Downloads.Start(dlLabel, partUrls[0], dest, "update");
            if (!string.Equals(job.DestPath, dest, StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "jobId", job.Id },
                    { "message", "Atualizacao de " + Json.Str(Json.Opt(status, "name"), buildId) + " ja esta em andamento." }
                };
            }

            lock (Sync)
            {
                if (State.ContainsKey(buildId)) State[buildId]["updateState"] = "downloading";
            }

            Thread worker = new Thread(new ThreadStart(delegate { WaitAndInstall(buildId, job, dest, tag, name, digest); }));
            worker.IsBackground = true;
            worker.Start();

            result["ok"] = true;
            result["jobId"] = job.Id;
            result["message"] = "Atualizacao de " + Json.Str(Json.Opt(status, "name"), buildId) + " iniciada.";
            return result;
        }

        private static void WaitAndInstall(string buildId, DownloadJob job, string zipPath, string tag, string assetName, string digest)
        {
            try
            {
                while (true)
                {
                    string status = job.Status;
                    if (status == "done") break;
                    if (status == "error" || status == "canceled")
                    {
                        SetUpdateState(buildId, status, !string.IsNullOrEmpty(job.Error) ? job.Error : "Falha ao baixar a release.");
                        return;
                    }
                    Thread.Sleep(700);
                }

                SetUpdateState(buildId, "installing", "Extraindo e trocando os arquivos...");
                if (Regex.IsMatch(digest, @"^sha256:[0-9a-fA-F]{64}$"))
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    using (var stream = File.OpenRead(zipPath))
                        if (!string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("O hash do ZIP não corresponde ao publicado.");
                string message = Install(buildId, zipPath, tag, assetName);
                SetUpdateState(buildId, "done", message);
                Check(false);
                Log.Write("updates", buildId + " atualizado para " + tag);
            }
            catch (Exception ex)
            {
                SetUpdateState(buildId, "error", ex.Message);
                Log.Write("updates.error", buildId + ": " + ex.Message);
            }
            finally
            {
                try { if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            }
        }

        /// <summary>Extrai a release por cima da build, guardando os arquivos trocados.</summary>
        internal static readonly object FilesLock = new object();

        private static string Install(string buildId, string zipPath, string tag, string assetName)
        {
            lock (FilesLock) return InstallWithBackup(buildId, zipPath, tag, assetName);
        }

        internal static string PreviousVersion(string buildId)
        {
            string file = RollbackFile(buildId);
            if (!File.Exists(file)) return "";
            return Json.Str(Json.Opt(Json.Obj(Json.Parse(File.ReadAllText(file))), "from"), "");
        }

        private static string RollbackFile(string id)
        {
            return Path.Combine(Workspace.BuildFolder(Catalog.Slug(id)), ".haru-rollback.json");
        }

        public static Dictionary<string, object> Rollback(string id)
        {
            lock (FilesLock)
            {
                try
                {
                    if (id != Catalog.Slug(id) || !File.Exists(RollbackFile(id))) throw new IOException("Nenhuma versão anterior disponível.");
                    Builds.RequireGameClosed();
                    var journal = Json.Obj(Json.Parse(File.ReadAllText(RollbackFile(id))));
                    string current = Json.Str(Json.Opt(Json.Obj(Json.Parse(File.ReadAllText(Workspace.BuildManifest(id)))), "version"), "");
                    if (current != Json.Str(Json.Opt(journal, "to"), "")) throw new IOException("A cópia não corresponde à versão instalada.");
                    RestoreFiles(id, journal);
                    File.Delete(RollbackFile(id));
                    StartCheck(true);
                    return new Dictionary<string, object> { { "ok", true }, { "message", "Versão anterior restaurada." } };
                }
                catch (Exception ex) { return new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } }; }
            }
        }

        private static string Under(string root, string relative)
        {
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Caminho inválido no pacote.");
            return path;
        }

        private static void RestoreFiles(string id, Dictionary<string, object> journal)
        {
            string backup = Under(Path.Combine(Paths.Backups, "builds"), Json.Str(Json.Opt(journal, "backup"), ""));
            string target = Workspace.BuildFolder(id);
            string[] oldFiles = Array.ConvertAll(Json.Arr(Json.Opt(journal, "old")), v => Json.Str(v, ""));
            foreach (string relative in oldFiles)
                if (!File.Exists(Under(backup, relative))) throw new IOException("A cópia de recuperação está incompleta.");
            foreach (string relative in oldFiles)
            {
                string path = Under(target, relative);
                Paths.Ensure(Path.GetDirectoryName(path));
                File.Copy(Under(backup, relative), path, true);
            }
            foreach (object item in Json.Arr(Json.Opt(journal, "added")))
                File.Delete(Under(target, Json.Str(item, "")));
        }

        private static string InstallWithBackup(string buildId, string zipPath, string tag, string assetName)
        {
            Builds.RequireGameClosed();
            string manifest = Workspace.BuildManifest(buildId);
            Dictionary<string, object> data = new Dictionary<string, object>();
            if (File.Exists(manifest))
            {
                try { data = Json.Obj(Json.Parse(File.ReadAllText(manifest))); }
                catch { data = new Dictionary<string, object>(); }
            }

            string target = Workspace.BuildFolder(buildId);
            if (!Directory.Exists(target)) throw new Exception("Pasta da build nao encontrada: " + target);
            string exe = Json.Str(Json.Opt(data, "exe"), "");

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string backup = Path.Combine(Paths.Backups, "builds", buildId + "-" + stamp);
            Paths.Ensure(backup);

            string temp = Path.Combine(Paths.Cache, "update-" + buildId + "-" + stamp);
            Paths.Ensure(temp);
            try
            {
                Builds.StageBuildPackage(zipPath, temp);
            }
            catch (Exception ex)
            {
                throw new Exception("Nao foi possivel extrair a release: " + ex.Message);
            }

            //ZIPs de build costumam ter uma pasta na raiz: entra nela.
            string rootOfExtract = temp;
            string[] entries = Directory.GetDirectories(temp);
            if (entries.Length == 1 && Directory.GetFiles(temp).Length == 0) rootOfExtract = entries[0];

            bool mapRootToBin = !Directory.Exists(Path.Combine(rootOfExtract, "bin")) &&
                                (Directory.Exists(Path.Combine(target, "bin")) || !File.Exists(exe)) &&
                                Directory.GetFiles(rootOfExtract, "*.exe", SearchOption.TopDirectoryOnly).Length > 0;

            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var oldFiles = new List<string>();
            var added = new List<string>();
            foreach (string file in Directory.GetFiles(rootOfExtract, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(rootOfExtract.Length).TrimStart('\\', '/');
                string top = relative.Split('\\', '/')[0].ToLowerInvariant();
                if (top == "data" || top == "saves" || top == "storage" || top == "cache" || top == "logs" ||
                    top == "mods" || top == "profile" || top == "harulaunchermods" ||
                    relative.StartsWith(@"bin\mods\", StringComparison.OrdinalIgnoreCase) ||
                    relative.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) || top == "build.json" || top == ".haru-rollback.json") continue;
                if (mapRootToBin) relative = Path.Combine("bin", relative);
                files.Add(relative, file);
            }
            if (files.Count == 0) throw new IOException("O pacote não contém arquivos de atualização.");
            foreach (string relative in files.Keys.Concat(new[] { "build.json" }))
            {
                string destination = Under(target, relative);
                if (File.Exists(destination))
                {
                    string backupFile = Under(backup, relative);
                    Paths.Ensure(Path.GetDirectoryName(backupFile));
                    File.Copy(destination, backupFile, true);
                    oldFiles.Add(relative);
                }
                else added.Add(relative);
            }
            string previous = Json.Str(Json.Opt(data, "version"), "");
            var journal = new Dictionary<string, object> { { "from", previous.Length > 0 ? previous : "versão anterior" },
                { "to", tag }, { "backup", Path.GetFileName(backup) }, { "old", oldFiles }, { "added", added } };
            try
            {
                foreach (var item in files)
                {
                    string destination = Under(target, item.Key);
                    Paths.Ensure(Path.GetDirectoryName(destination));
                    File.Copy(item.Value, destination, true);
                }
                string resolvedExe = Optimizer.FindExecutableInDirectory(target);
                if (resolvedExe.Length > 0 && (exe.Length == 0 || !File.Exists(exe)))
                    data["exe"] = resolvedExe;
                data["version"] = tag;
                data["updatedAt"] = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
                data["lastAsset"] = assetName;
                File.WriteAllText(manifest, Json.Serialize(data));
                File.WriteAllText(RollbackFile(buildId), Json.Serialize(journal));
                Builds.PreparePortDependencies(buildId, target, Json.Str(Json.Opt(data, "exe"), resolvedExe));
            }
            catch { RestoreFiles(buildId, journal); throw; }

            try { Directory.Delete(temp, true); }
            catch { }

            return files.Count + " arquivos atualizados para " + tag + ".";
        }

        private static void SetUpdateState(string buildId, string state, string message)
        {
            lock (Sync)
            {
                if (!State.ContainsKey(buildId)) State[buildId] = new Dictionary<string, object>();
                State[buildId]["updateState"] = state;
                State[buildId]["updateMessage"] = message;
            }
        }

        private static Dictionary<string, object> SelectUpdateAsset(string repo, List<Dictionary<string, object>> assets)
        {
            if (!Builds.IsLarpCity(repo, "")) return MainAsset(assets);
            string vendor = Json.Str(Json.PathGetRaw(Hardware.Report(), "gpu.vendor"), "");
            if (vendor != "amd" && vendor != "nvidia") return null;
            return assets.Find(asset =>
            {
                string name = Json.Str(Json.Opt(asset, "name"), "").ToLowerInvariant();
                return name.Contains("windows") && name.EndsWith("-update.zip") &&
                    name.Contains("-amd-") == (vendor == "amd");
            });
        }

        private static Dictionary<string, object> MainAsset(List<Dictionary<string, object>> assets)
        {
            Dictionary<string, object> firstZip = null;
            foreach (Dictionary<string, object> asset in assets)
            {
                string name = Json.Str(Json.Opt(asset, "name"), "");
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                string lower = name.ToLowerInvariant();
                if (lower.Contains("linux") || lower.Contains("macos") || lower.Contains("osx") || lower.Contains("source") ||
                    lower.Contains("symbols") || lower.Contains("debug") || lower.Contains(".pdb"))
                    continue;

                if (firstZip == null) firstZip = asset;
                if (lower.Contains("windows") || lower.Contains("win64") || lower.Contains("win-") || lower.Contains("win_") ||
                    lower.Contains("win.") || lower.Contains("x64") || lower.Contains("amd64"))
                    return asset;
            }
            return firstZip;
        }

        /// <summary>Extrai "owner/repo" de uma URL do GitHub.</summary>
        public static string OwnerRepo(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            Match match = Regex.Match(url, @"github\.com/([^/]+)/([^/?#]+)", RegexOptions.IgnoreCase);
            if (!match.Success) return "";
            string owner = match.Groups[1].Value;
            string repo = match.Groups[2].Value;
            if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repo = repo.Substring(0, repo.Length - 4);
            if (owner.Length == 0 || repo.Length == 0) return "";
            return owner + "/" + repo;
        }

        /// <summary>Compara duas versoes (aceita "v1.5.4" ou "1.5.4").</summary>
        public static int CompareTags(string left, string right)
        {
            string[] a = Parts(left);
            string[] b = Parts(right);
            int count = Math.Max(a.Length, b.Length);
            for (int i = 0; i < count; i++)
            {
                int x = i < a.Length ? int.Parse(a[i], CultureInfo.InvariantCulture) : 0;
                int y = i < b.Length ? int.Parse(b[i], CultureInfo.InvariantCulture) : 0;
                if (x != y) return x > y ? 1 : -1;
            }
            return 0;
        }

        private static string[] Parts(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return new string[] { "0" };
            string clean = tag.Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(1);
            string[] raw = clean.Split('.', '-', '_');
            List<string> parts = new List<string>();
            foreach (string item in raw)
            {
                int number;
                if (int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                    parts.Add(number.ToString(CultureInfo.InvariantCulture));
                else
                    parts.Add("0");
            }
            return parts.ToArray();
        }
    }
}

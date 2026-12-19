# Six Apples Launcher — continuidade para assistentes e mantenedores

## Objetivo e limites

O usuário fala português. O produto é o **Six Apples Launcher**, um launcher Windows x64 open-source (`src/*.cs`, `web/*`, `tests/*`) com inglês inicial e português do Brasil opcional, usando a identidade visual Six Apples (Jason + maçã). Não redistribua arquivos do jogo, builds, mods, saves, perfis, tokens, dumps, logs ou caminhos pessoais. Não apague ou mova dados do jogador para testar; os testes em `tests/run.ps1` rodam em diretório temporário isolado.

## Arquitetura

- `src/Program.cs` inicia WinForms com WebView2. `src/Server.cs` serve `web/` e a API local em `127.0.0.1` com porta aleatória (`--headless --port=PORT` inicia apenas o servidor).
- `src/GameSetup.cs` e `web/setup.js` configuram o caminho de `game_scarlett_master.exe` em `game/game.json` (`Builds.GameFolder`). Nunca copie o jogo para dentro do repositório.
- `src/Builds.cs`, `Catalog.cs`, `Downloads.cs`, `Updates.cs` e `Kelvaroq.cs` gerenciam fontes (BuildWatch, PortWatch VI, actiVIty, Six Apples Picks), download/extração universal, rollback e execução.
- `src/LocalMods.cs`, `Mods.cs`, `SixMods.cs`, `Saves.cs`, `Settings.cs`, `LiveSync.cs`, `Achievements.cs`, `Essentials.cs` e `TrueKeys.cs` mantêm o **Live Sync** em tempo real entre todos os ports compatíveis, gerenciam a loja dupla de mods, conquistas locais e o runtime VISE (`0.7.1`, com `SanitizeViseNativeMap`).
- `src/Optimizer.cs`, `PipelineProcess.cs` e `Benchmark.cs` gerenciam pré-compilação nativa multi-thread de pipelines/shaders, VRAM Guard, limpeza segura de RAM e diagnósticos do Crash Doctor (ViceCrash).
- `src/AppUpdate.cs` consulta `https://github.com/haruzitz/six-apples-launcher/releases/latest/download/update.json` e valida a assinatura RSA contra `release/public.xml` e SHA-256 do instalador.
- `build.ps1` enumera explicitamente os arquivos C#. Adicione fontes novas à lista antes de compilar.

## Verificação

1. Rode `node --check` nos arquivos modificados em `web/*.js`, compile com `.\build.ps1` (com o jogo fechado) e execute `powershell -ExecutionPolicy Bypass -File .\tests\run.ps1`.
2. Para testar empacotamento local sem publicar, use `.\release\package.ps1 -Version 1.0.0` (requer Windows x64, PowerShell, Node/npm e Inno Setup 6). A pasta `.pack/` é local e ignorada pelo Git.

## Repositório único & publicação

- Repositório público único: `https://github.com/haruzitz/six-apples-launcher.git` (`branch main`). Nunca faça `force-push` nem apague `.portwatch` (`portwatch-verify-fmhvslitgj1c`).
- Nunca adicione arquivos de runtime/pessoais no Git (`builds/`, `mods/`, `tools/`, `cache/`, `logs/`, `state/`, `backups/`, `game/`, `saves/shared/`, `haru-launcher.json`, `Haru Launcher.exe`).
- A chave privada RSA local de atualização automática fica no container CSP do Windows `HaruLauncher-Updates-v1` (apenas a chave pública `release/public.xml` vai para o Git).
- Para publicar uma nova versão do instalador (sempre partindo de uma árvore limpa na `main`): execute `powershell -ExecutionPolicy Bypass -File .\release\publish.ps1`. O script lê a versão em `update.json`, incrementa o patch, compila/ofusca/empacota `SixApplesLauncherSetup.exe` (< 95 MB), assina `update.json` + `SHA256SUMS`, faz commit e envia para `origin main`, acionando `.github/workflows/windows.yml` para criar o GitHub Release.

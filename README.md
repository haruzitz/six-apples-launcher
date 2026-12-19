<p align="center"><img src="screenshots/icon-256.png" width="112" alt="Six Apples Launcher"></p>

# Six Apples Launcher 🍎

**From Brazil to the World 🇧🇷🌎 · Real-Time Live Sync for Every GTA VI PC Port**  
**Do Brasil para o Mundo 🇧🇷🌎 · Vínculo em tempo real para qualquer port de GTA VI no PC**

[**Download for Windows x64 (v1.0.45)**](https://github.com/haruzitz/six-apples-launcher/releases/latest/download/SixApplesLauncherSetup.exe) · [Releases & SHA-256](https://github.com/haruzitz/six-apples-launcher/releases/latest) · [Discord Community](https://discord.gg/YRrU96Wbh9) · [Português](#português) · [Build from Source](#build-from-source) · [Report a problem](https://github.com/haruzitz/six-apples-launcher/issues)

![Six Apples Launcher Banner](screenshots/banner.png)

> **Open-source Windows x64 launcher (`src/*.cs`, `web/*`, `tests/*`).** No game files, dumps, keys, or third-party builds are included or redistributed. Point Six Apples to your own authorized local copy of GTA VI (Xbox Series) — Six Apples manages runtimes, ports, saves, mods, graphics, achievements, and optimization automatically.

---

## English

Switching between GTA VI PC compatibility ports shouldn't mean reconfiguring controls, graphics presets, saves, and mods every single time. Point **Six Apples Launcher** to your game folder once — our **Real-Time Live Sync** engine automatically links every setting, save, achievement, and mod across all your installed ports.

### Highlights & Features

- **⚡ Real-Time Live Sync Engine** — Change a key binding, save file, active mod, or setting in one port or inside the launcher and it syncs across your entire setup automatically. Install a new port and your saves, controls, graphics, and mods are ready immediately.
- **📦 Universal 1-Click Port Installer & Auto-Updater** — Browse and install directly from **BuildWatch**, **PortWatch VI**, **actiVIty**, **Kelvaroq**, and **Six Apples Picks** with automatic SHA-256 verification and GPU-matched builds (`NVIDIA` / `AMD`). Supports portable `.zip`, split `.zip.001..00N` packages, `.7z`/`.rar`, standalone `.exe` runners, Gitea/Forgejo & HTTP 308 mirrors, plus rollback backups (`backups/builds/`).
- **🧩 Dual Mod Store, Batch Updates & 1-Click Sync** — Browse **GTA6-Mods.fr** and **PortWatch VI** side by side with HD previews, smart search/filters, "Unseen mods" alerts, exact official mod page links, smart GitHub/Gitea update detection with rate-limit fallback, an **"Update all"** batch updater, conflict detection (`dxgi.dll`, `xinput1_4.dll`, hotkeys), and 1-click toggle across all ports.
- **🏆 Integrated Local Achievements (Steam / PS5 / Xbox Mode)** — Full achievement tracking, 100% completion checklist, and an interactive Leonida map (5,000+ points of interest on `F7`), with customizable Steam/PS5/Xbox/Minimal popups, unlock chimes, anti-spoiler mode, and 13 languages.
- **💾 Smart Saves, Player Profiles & Auto-Backup** — Automatic ZIP backup every time you click **Play**, instant cross-port save transfers, multi-player profiles on one PC, and ready-to-play save presets (*Prologue Completed*, *Prologue + House Renovation*, *70% Story*, *70% + $999M*, *Fresh Start*).
- **🎨 Hardware-Aware Graphics & Controls** — Detects your exact GPU & VRAM, applies tuned presets (`Quality`, `Balanced`, `Performance`) or per-port overrides, syncs live with `Native Settings` (`F10`), and maps custom keyboard/mouse/controller binds cleanly.
- **🚀 Anti-Lag Optimizer, Fast Shader Pre-Compilation & Crash Doctor** — Live free RAM / VRAM budget monitor, Discord-safe background RAM relief, hardware-capped multi-threaded DX12 shader/pipeline pre-compilation (`Essential`, `Full`, `Shaders-Only`) with cross-port discovery seeding & live ETA, bundled **VISE v0.7.1** with automatic `TASK::IS_PED_IN_WRITHE` deadlock protection, **ViceCrash** watchdog diagnostics, and **Discord Rich Presence**.
- **🛡️ Signed & Safe Self-Updates** — Every release is RSA-signed (`update.json`) and SHA-256 verified before applying.

### Screenshots

| Home — Real-Time Live Sync & Quick Play | Builds — BuildWatch, PortWatch & actiVIty |
|---|---|
| ![Home](screenshots/01-home.png) | ![Builds](screenshots/02-builds.png) |

| Dual Mod Store (GTA6-Mods.fr + PortWatch VI) | Local Achievements (Steam Mode + Map) |
|---|---|
| ![Mods](screenshots/03-mods.png) | ![Achievements](screenshots/04-achievements.png) |

| GPU-Tuned Graphics & Native Settings | Saves, Profiles & Auto-Backups |
|---|---|
| ![Graphics](screenshots/05-graphics.png) | ![Saves](screenshots/06-saves.png) |

| Performance Optimizer & Crash Doctor |
|---|
| ![Optimizer](screenshots/07-optimizer.png) |

### Quick Start

1. Requirements: **Windows 10 / 11 (64-bit)**, **.NET Framework 4.8**, and [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
2. Download and run [**SixApplesLauncherSetup.exe**](https://github.com/haruzitz/six-apples-launcher/releases/latest/download/SixApplesLauncherSetup.exe).
3. Select your local game folder (`game_scarlett_master.exe`) when prompted.
4. Open **Builds**, pick any port, click **Install**, and hit **Play**!
5. Click the globe icon (**PT / EN**) in the top bar at any time to switch between **English** and **Português**.

### Build from Source

```powershell
# Compile the launcher (.NET Framework 4.x csc.exe + WebView2 SDK)
.\build.ps1

# Run full isolated regression test suite
powershell -ExecutionPolicy Bypass -File .\tests\run.ps1
```

### Updates & Privacy

Installed copies check for launcher updates on startup and every six hours using the RSA-signed `update.json` manifest and installer SHA-256 verification. Your game path stays locally in `game/game.json`. Third-party builds and mods run code on your machine — review their repositories before installing.

---

## Português

Feito no Brasil para o mundo inteiro 🇧🇷🌎 — o **Six Apples Launcher** unifica todos os ports de GTA VI para PC em uma interface rápida, moderna e com **vínculo em tempo real (Live Sync)** para seus saves, mods, conquistas, controles e configurações gráficas.

- **⚡ Vínculo em Tempo Real (Live Sync):** altere um mod, atalho, save ou configuração em um port ou direto no launcher e tudo sincroniza automaticamente em todos os ports instalados.
- **📦 Instalação Universal em 1 Clique:** baixa e instala builds do **BuildWatch**, **PortWatch VI**, **actiVIty**, **Kelvaroq** e **Destaques Six Apples** (`.zip`, pacotes divididos `.zip.001..N`, `.7z`, `.rar`, executáveis portáteis e mirrors Gitea), com verificação SHA-256 e rollback automático.
- **🧩 Loja Dupla de Mods + Atualizar Tudo:** catálogo completo do **GTA6-Mods.fr** e **PortWatch VI** lado a lado, links diretos para a página oficial de cada mod, verificação inteligente de updates com proteção contra rate-limit do GitHub, botão **Atualizar tudo** e sincronização em 1 clique.
- **🏆 Conquistas Locais estilo Steam/PS5/Xbox:** popups personalizáveis, sons de desbloqueio, checklist 100%, modo anti-spoiler e mapa interativo de Leonida (`F7`).
- **💾 Saves Seguros & Perfis:** backup em ZIP automático toda vez que você clica em **Jogar**, transferência entre ports e presets prontos de save (*Prólogo concluído*, *Prólogo + Reforma da Casa*, *70%*, *70% + Dinheiro*, *Novo Jogo*).
- **🚀 Otimizador Anti-Lag, Pré-Compilação Rápida & Crash Doctor:** limpeza real de RAM sem afetar o Discord, VRAM Guard em placas de 6–8 GB, pré-compilação multi-thread segura de shaders/pipelines (`Essencial`, `Completo`, `Só shaders`), **VISE v0.7.1** integrado com escudo contra deadlock de natives e diagnósticos avançados do **Crash Doctor**.

---

**Independent, unofficial project by haruzitz (Six Apples · Brazil 🇧🇷).** No affiliation with Rockstar Games or Take-Two. No game files, builds, keys or copyrighted assets are included or redistributed. All third-party trademarks, ports, and mods remain property of their respective authors.

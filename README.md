<p align="center"><img src="screenshots/icon-256.png" width="112" alt="Six Apples Launcher"></p>

# Six Apples Launcher 🍎

**From Brazil to the World 🇧🇷🌎 · Official GTA VI PC Launcher & Six Apples Trainer v2.0.2**  
**Do Brasil para o Mundo 🇧🇷🌎 · Launcher Oficial GTA VI PC & Six Apples Trainer v2.0.2**

[**Download for Windows x64**](https://github.com/haruzitz/six-apples-launcher/releases/latest/download/SixApplesLauncherSetup.exe) · [Releases & SHA-256](https://github.com/haruzitz/six-apples-launcher/releases/latest) · [Discord Community](https://discord.gg/YRrU96Wbh9) · [Português](#português)

![Six Apples Launcher Banner](screenshots/banner.png)

> **Open-source Windows x64 launcher (`src/*.cs`, `web/*`, `tests/*`).** No game files, dumps, keys, proprietary GPU SDKs, or neural model weights are included or redistributed. Point Six Apples to your own legitimately obtained copy of GTA VI (`game_scarlett_master.exe`) — Six Apples manages runtimes, ports, saves, mods, graphics, achievements, trainer, and optimization automatically.

---

## English

**Six Apples Launcher** is a complete, ultra-fast GTA VI PC compatibility ecosystem featuring real-time Live Sync, universal port management, a triple mod store, and our built-in mod menu **Six Apples Trainer v2.0.2**.

### Official Ecosystem Highlights

- **🎮 Six Apples Trainer v2.0.2 — Built-In Mod Menu (`F6`):**
  - **5,900+ items** with **2,957 real preview photos** (361 vehicles, 113 weapons + 22 fun guns, 1,722 peds/wildlife, 3,355 wardrobe items, 319 Leonida locations, 141 native animations + unified FortVIemote integration).
  - Animated dark-glass HUD with 12 particle themes, 12 languages, total phone/gameplay input isolation, Native Snow & 8 Dynamic Seasons, Zombie Mode, Orbital Strike, Gravity Gun, Flying Cars, First-Person View, Drone Freecam, Bodyguard Squad AI, and Spooner.
  - Frame-Generation-safe DX12 overlay verified inside **VISE 0.9.9**'s real Luau VM (~4.5 MiB heap vs 16 MiB budget).
- **⚡ Instant Startup & Low-Power Gameplay Mode:**
  - Persistent hardware cache (`hardware-cache.json`), stale-while-revalidate parallel catalog fetches, parallel build update checks, automatic WebView2 suspend (**Game Mode**), paused CSS animations in-game, and resized cover artwork (**41.7 MB → 5.3 MB**).
- **🔗 Real-Time Live Sync Engine:** Saves, mods, TrueKeys bindings, graphics presets, and achievements stay synced across every installed port automatically.
- **📦 Universal Port Installer & Auto-Updater:** Install directly from **Frankenstein** *(official featured port · [luiksksk/frankenstein](https://github.com/luiksksk/frankenstein))*, **Clancy**, **PortWatch VI**, **actiVIty**, and **Kelvaroq** with SHA-256 verification and rollback backups (`backups/builds/`).
- **🧩 Triple Mod Store & Zero-Trace Removal:** **GTA6-Mods.fr** (localized to your launcher language), **VIEX**, and **PortWatch VI** with 1-click install, **"Update all"** batch updater, and live-progress zero-trace mod removal.
- **🌐 AmericasM Servers (Online tab):** see the open servers from [americasm.tech](https://americasm.tech), search them and join. Joining needs AmericasM installed separately and uses its own port and game settings.
- **🏆 Local Achievements (`F7`) + Safe Migration Wizard + 12 Languages:** Steam/PS5/Xbox-style unlock popups, 100% checklist, interactive Leonida map, copy-only migration from other launchers, and **VISE v0.9.9** + **ViceCrash** diagnostics + RSA-signed self-updates.

### Screenshots

| Home — Real-Time Live Sync & Quick Play | Builds — PortWatch, actiVIty & Clancy |
|---|---|
| ![Home](screenshots/01-home.png) | ![Builds](screenshots/02-builds.png) |

| Triple Mod Store (GTA6-Mods.fr + VIEX + PortWatch VI) | Local Achievements (Steam Mode + Map) |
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
4. Pick and install a compatible port in **Builds** and hit **Play**!
5. Press **`F6`** (or `RB + D-Pad Down`) in-game to open **Six Apples Trainer v2.0.2**, **`F7`** for Achievements/Map, and **`F10`** for Graphics/Settings.

### Build from Source

```powershell
.\build.ps1
powershell -ExecutionPolicy Bypass -File .\tests\run.ps1
```

---

## Português

Feito no Brasil para o mundo inteiro 🇧🇷🌎 — o **Six Apples Launcher** reúne gerenciamento universal de ports, o mod menu integrado **Six Apples Trainer v2.0.2** (`F6`), **vínculo em tempo real (Live Sync)**, abertura ultrarrápida e baixo consumo durante o jogo.

- **🔥 Port Oficial em Destaque — Frankenstein ([luiksksk/frankenstein](https://github.com/luiksksk/frankenstein)):** tela de destaque no Início e em Builds, instalação em 1 clique (`frankenstein.exe` com verificação SHA-256), correção de superfícies pretas na AMD, menor uso de VRAM, download automático de DLSS/FSR/XeSS, menu in-game em **`F1`** e saves/controles vinculados.
- **🎮 Six Apples Trainer v2.0.2 (`F6`):** **5.900+ itens** com **2.957 fotos reais de preview**, 12 temas com partículas, 12 idiomas, neve real & 8 estações dinâmicas, Modo Zumbi, Orbital Strike, Gravity Gun, Carros Voadores, 1ª Pessoa, Drone Freecam e Guarda-Costas — validado na VM real do **VISE 0.9.9**.
- **⚡ Abertura Instantânea & Baixo Consumo:** cache persistente de hardware, carregamento paralelo de catálogos/updates, capas otimizadas (**41,7 MB → 5,3 MB**), animações pausadas durante o jogo e suspensão automática do WebView2 (**Modo Jogo**).
- **🔗 Live Sync + Loja Tripla de Mods:** **GTA6-Mods.fr** (no seu idioma), **VIEX** e **PortWatch VI**, atualização em lote e remoção sem deixar rastros com barra de progresso.
- **🌐 Servidores AmericasM (aba Online):** veja os servidores abertos do [americasm.tech](https://americasm.tech), busque e entre. Para entrar é preciso ter o AmericasM instalado à parte; ele usa o próprio port e os próprios ajustes do jogo.
- **🏆 Conquistas Locais (`F7`) + Migração Segura + 12 Idiomas:** popups estilo Steam/PS5/Xbox, checklist 100%, assistente de migração somente-cópia (sem apagar nada da origem) e auto-update assinado com RSA + SHA-256.

---

**Independent, unofficial project by haruzitz (Six Apples · Brazil 🇧🇷).** No affiliation with Rockstar Games or Take-Two. No game files, dumps, keys, proprietary GPU SDKs, or copyrighted assets are included or redistributed. All third-party trademarks, ports, and mods remain property of their respective authors.

## Six Apples Launcher v1.0.61 — Official Ecosystem Launch

**English**

The unified official launch of the **Six Apples Ecosystem** — combining **Six Apples Launcher**, our exclusive flagship port **[Corote v1.0.0](https://github.com/haruzitz/Corote)**, and **[Six Apples Trainer v2.0.1](https://github.com/haruzitz/six-apples-trainer)**:

- **COROTE v1.0.0 Exclusive Flagship Spotlight & Bundled Offline Installer:** Prominent Home & Builds spotlight, `POST /api/builds/install-corote`, auto-provisioning on empty installs when `corote-win64.zip` is bundled, and top billing under **Six Apples Exclusive**.
- **Six Apples Trainer v2.0.1 (`F6`) Integration:** Full update tracking, stale-shard cleanup, VISE `0.9.5` runtime enforcement, and updated Home showcase card.
- **Ultra-Fast Startup & Low-Power Gameplay Mode:**
  - Persistent `hardware-cache.json` with instant live RAM refresh and background WMI refresh.
  - Stale-while-revalidate `Catalog.Builds` with parallel fetching of PortWatch Community, PortWatch Tracker, and actiVIty (10s timeouts).
  - Parallel `Updates.Check`, automatic DMCA redirect (`github.com/skuza-oss/vodka` → `git.gtahub.st/skuza/vodka`), and skipped background update checks while GTA VI is running.
  - Resized `photo-*.jpg` covers (**41.74 MB → 5.32 MB**, ~6× lighter software decode).
  - Removed continuous `.hero-bg` CSS animation, paused decorative animations on `body.is-playing`, deferred mod news polling, and skipped inactive tab polling (`graphics`/`keys`/`online`) and hidden-window RAM/LiveSync polling.

**Português**

Lançamento oficial unificado do **Ecossistema Six Apples** — reunindo o **Six Apples Launcher**, o port exclusivo **[Corote v1.0.0](https://github.com/haruzitz/Corote)** e o mod menu **[Six Apples Trainer v2.0.1](https://github.com/haruzitz/six-apples-trainer)**:

- **Destaque Oficial Exclusivo do COROTE v1.0.0 (Incluído no Launcher):** banner em destaque no Início e em Builds, instalação offline em 1 clique via `POST /api/builds/install-corote`, provisionamento automático em instalações novas e topo do catálogo em **Exclusivo Six Apples**.
- **Six Apples Trainer v2.0.1 (`F6`):** sincronização e atualização direta, limpeza automática de shards antigos, runtime **VISE 0.9.5** garantido e card atualizado no Início.
- **Abertura Instantânea & Baixo Consumo Durante o Jogo:**
  - Cache persistente `hardware-cache.json` (RAM ao vivo + atualização WMI em segundo plano).
  - `Catalog.Builds` stale-while-revalidate com busca paralela em PortWatch e actiVIty (timeout 10s).
  - `Updates.Check` paralelo, redirecionamento automático do repo removido do Vodka (`github.com/skuza-oss/vodka` → `git.gtahub.st/skuza/vodka`) e pausa de checagens enquanto o jogo roda.
  - Capas `photo-*.jpg` otimizadas (**41,74 MB → 5,32 MB**, decodificação WebView2 muito mais leve).
  - Animação contínua `.hero-bg` removida, animações pausadas em `body.is-playing` e polling desativado em abas inativas ou janela minimizada.

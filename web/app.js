/* ============================================================
   SIX APPLES - app.js (Live Sync, Home Showcase, Mods, Saves, Graphics)
   ============================================================ */

const state = {
  hardware: null,
  builds: [],
  installedBuilds: [],
  updates: [],
  pendingBuild: null,
  pendingJobId: "",
  recommendation: {},
  buildSourceFilter: 'all',
  mods: [],
  installedMods: [],
  localMods: [],
  Workspace: {},
  multiplayer: [],
  saves: [],
  backups: [],
  activeSave: null,
  savePresets: [],
  savePlayers: { activePlayer: "", players: [] },
  savesFolder: "",
  backupsFolder: "",
  autoBackup: true,
  graphicsOverview: null,
  liveSync: null,
  communityLive: null,
  lastSyncRevision: 0,
  gameFolderValid: null,
  binds: [],
  presets: [],
  suggestedPreset: "",
  downloads: [],
  optimizer: null,
  selectedBuild: "",
  targetBuild: "",
  capturing: null,
  pollTimer: null,
  buildsLoadedAt: 0
};

/* ------------------------------ utils ------------------------------ */

async function api(path, options) {
  const opts = Object.assign({ headers: { 'Content-Type': 'application/json' } }, options || {});
  if (opts.body && typeof opts.body !== 'string') opts.body = JSON.stringify(opts.body);
  if ((opts.method || 'GET').toUpperCase() === 'POST' && !opts.body) opts.body = '{}';
  const res = await fetch(path, opts);
  if (!res.ok) throw new Error('HTTP ' + res.status);
  return res.json();
}

function isPt() {
  return document.documentElement.lang.startsWith('pt');
}

function tr(en, pt) {
  return window.haruTr ? window.haruTr(en, pt) : (isPt() ? pt : en);
}

function bytes(v) {
  if (!v && v !== 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let n = Number(v), i = 0;
  while (n >= 1024 && i < units.length - 1) { n /= 1024; i++; }
  return (i === 0 ? n.toFixed(0) : n.toFixed(1)) + ' ' + units[i];
}

function esc(s) {
  return String(s === undefined || s === null ? '' : s)
    .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

function toast(message, kind) {
  const box = document.getElementById('toasts');
  if (!box) return;
  const el = document.createElement('div');
  el.className = 'toast ' + (kind || '');
  el.textContent = message;
  box.appendChild(el);
  setTimeout(() => {
    el.style.transition = 'opacity .3s, transform .3s';
    el.style.opacity = '0';
    el.style.transform = 'translateX(24px)';
    setTimeout(() => el.remove(), 320);
  }, 4200);
}

function confirmDialog(title, text, onConfirm) {
  const backdrop = document.getElementById('modalBackdrop');
  document.getElementById('modalTitle').textContent = title;
  document.getElementById('modalText').textContent = text;
  backdrop.classList.remove('hidden');
  const cancel = document.getElementById('modalCancel');
  const confirm = document.getElementById('modalConfirm');
  const close = () => {
    backdrop.classList.add('hidden');
    cancel.replaceWith(cancel.cloneNode(true));
    confirm.replaceWith(confirm.cloneNode(true));
  };
  cancel.onclick = close;
  confirm.onclick = () => { close(); onConfirm(); };
}

function vendorLabel(v) {
  if (v === 'nvidia') return 'NVIDIA';
  if (v === 'amd') return 'AMD';
  if (v === 'intel') return 'Intel';
  return v || '—';
}

function portPhotoIndex(id) {
  const ids = ['kelvaroq-private','vodka-0-6-3','larpcity','gimzzy-4-5-update','jaxe','larp-dilih','cnf','oceandrive','victory-xmem','darner','revictory','mandy','vesper','miranda','victory-bogdy','pw-vodka','pw-minixs','pw-cnf','pw-larp-amd','pw-larp-xmem','pw-victory-bogdy','pw-gimmzy','pw-victory-xmem','pw-justcity','clancy'];
  if (!id) return -1;
  const idx = ids.indexOf(id);
  if (idx >= 0) return idx;
  if (id === 'kelvaroq') return 0;
  if (id === 'vodka-custom') return 1;
  return Array.from(String(id)).reduce((v, c) => (v * 31 + c.charCodeAt(0)) % 25, 0);
}

/* ------------------------------ profiles ------------------------------ */

function exportProfile(kind, data) {
  const blob = new Blob([JSON.stringify({ format: 'haru-profile', version: 1, kind, data }, null, 2)], { type: 'application/json' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = 'haru-' + kind + '.json';
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}

function importProfile(kind, apply) {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.json,application/json';
  input.onchange = async () => {
    const file = input.files[0];
    if (!file) return;
    try {
      if (file.size > 65536) throw new Error();
      const profile = JSON.parse(await file.text());
      if (!profile || profile.format !== 'haru-profile' || profile.version !== 1 ||
          profile.kind !== kind || !profile.data || typeof profile.data !== 'object') throw new Error();
      confirmDialog('Importar perfil', 'Aplicar o perfil de ' + file.name + '?', async () => {
        try { await apply(profile.data); }
        catch { toast('Não foi possível aplicar este perfil.', 'err'); }
      });
    } catch { toast('Arquivo inválido ou incompatível com esta tela.', 'err'); }
  };
  input.click();
}

document.querySelectorAll('[data-clancy-profile]').forEach(panel => {
  const editor = panel.querySelector('[data-fields]');
  const save = panel.querySelector('button');
  const labels = {
    move_up: 'Frente', move_down: 'Trás', move_left: 'Esquerda', move_right: 'Direita',
    sprint: 'Correr', crouch: 'Agachar', reload: 'Recarregar', enter_vehicle: 'Entrar no veículo',
    cover: 'Cobertura', weapon_wheel: 'Roda de armas', view: 'Visão', menu: 'Menu',
    pause: 'Pausa', shoot_key: 'Atirar', aim_key: 'Mirar',
    resolution: 'Resolução', frame_rate: 'Limite de FPS', upscaler: 'Método de ampliação',
    upscaler_mode: 'Modo de ampliação', frame_generation: 'Geração de quadros'
  };
  const choices = {
    resolution: ['default', '1280x720', '1920x1080', '2560x1440', '3840x2160'],
    frame_rate: ['30', '40', '60'], upscaler: ['taa', 'fsr', 'dlss'],
    upscaler_mode: ['native', 'quality', 'balanced', 'performance'], frame_generation: ['off', 'on']
  };
  const dirty = new Set();
  let busy = false, previous = '';
  editor.addEventListener('input', e => dirty.add(e.target.name));
  setInterval(() => { if (panel.open && panel.offsetWidth && !document.hidden) accessProfile(false); }, 2000);
  async function accessProfile(write) {
    if (busy || (!write && (dirty.size || editor.contains(document.activeElement)))) return;
    busy = true;
    const body = { kind: panel.dataset.clancyProfile };
    if (write) body.values = Object.fromEntries([...editor.querySelectorAll('[name]')].filter(input => dirty.has(input.name)).map(input => [input.name, input.value]));
    if (write) editor.inert = true;
    try {
      const data = await api('/api/builds/clancy-profile', { method: 'POST', body });
      if (!data.ok) { toast(data.error, 'warn'); return; }
      if (!write && (dirty.size || editor.contains(document.activeElement) || previous === document.documentElement.lang + JSON.stringify(data.values))) return;
      dirty.clear();
      previous = document.documentElement.lang + JSON.stringify(data.values);
      editor.innerHTML = Object.entries(data.values).map(([key, value]) => {
        const options = choices[key];
        const field = options
          ? `<select class="select" name="${key}">${[...new Set(['', ...options, value])].map(v => `<option value="${esc(v)}" ${v === value ? 'selected' : ''}>${esc((window.settingText ? settingText(v, true) : v) || 'Padrão do jogo')}</option>`).join('')}</select>`
          : `<input class="text-input" name="${key}" value="${esc(value)}" placeholder="Padrão do jogo">`;
        return `<label class="spec-row">${esc(labels[key] || key)} ${field}</label>`;
      }).join('');
      save.disabled = false;
      if (write) toast('Perfil do Clancy salvo.', 'ok');
    } catch {
      toast('Não foi possível acessar o perfil do Clancy.', 'err');
      save.disabled = !editor.children.length;
    } finally { busy = false; editor.inert = false; }
  }
  panel.addEventListener('toggle', () => { if (panel.open) accessProfile(false); });
  window.addEventListener('focus', () => { if (panel.open && !panel.contains(document.activeElement)) accessProfile(false); });
  save.onclick = () => accessProfile(true);
  panel.querySelector('[data-transfer="export"]').onclick = async () => {
    try {
      const kind = panel.dataset.clancyProfile;
      const data = await api('/api/builds/clancy-profile', { method: 'POST', body: { kind } });
      if (!data.ok) throw new Error();
      exportProfile('clancy-' + kind, data.values);
    } catch { toast('Não foi possível exportar o perfil do Clancy.', 'err'); }
  };
  panel.querySelector('[data-transfer="import"]').onclick = () => {
    const kind = panel.dataset.clancyProfile;
    importProfile('clancy-' + kind, async values => {
      const result = await api('/api/builds/clancy-profile', { method: 'POST', body: { kind, values } });
      if (!result.ok) { toast(result.error, 'err'); return; }
      dirty.clear(); previous = ""; await accessProfile(false);
      toast('Perfil importado.', 'ok');
    });
  };
});

/* ------------------------------ topbar pills & real-time live sync ------------------------------ */

function sixModsLangPrefix() {
  const l = String((window.haruLang ? window.haruLang() : document.documentElement.lang) || 'pt-BR').toLowerCase();
  if (l.startsWith('fr')) return '';
  if (l.startsWith('pt')) return '/pt';
  if (l.startsWith('es')) return '/es';
  if (l.startsWith('de')) return '/de';
  if (l.startsWith('it')) return '/it';
  if (l.startsWith('ru')) return '/ru';
  if (l.startsWith('zh')) return '/zh';
  if (l.startsWith('ja')) return '/ja';
  if (l.startsWith('ko')) return '/ko';
  if (l.startsWith('pl')) return '/pl';
  if (l.startsWith('tr')) return '/tr';
  return '/en';
}

function localizeSixModsUrl(url) {
  const u = String(url || '').trim();
  const m = u.match(/^https?:\/\/(?:www\.)?gta6-mods\.fr\/(?:(?:pt|en|es|fr|de|it|ru|zh|ja|ko|pl|tr)\/)?(.*)$/i);
  if (!m) return u;
  const tail = m[1].replace(/^\/+/, '');
  return 'https://gta6-mods.fr' + sixModsLangPrefix() + '/' + tail;
}

function syncLanguagePill() {
  const picker = document.getElementById('launcherLanguage');
  const code = document.getElementById('langPillCode');
  if (!picker || !code) return;
  const map = {
    'pt-BR': 'PT', en: 'EN', es: 'ES', fr: 'FR', de: 'DE', it: 'IT',
    ru: 'RU', 'zh-CN': 'ZH', ja: 'JA', ko: 'KO', pl: 'PL', tr: 'TR'
  };
  code.textContent = map[picker.value] || String(picker.value || 'EN').slice(0, 2).toUpperCase();
  document.querySelectorAll('#langMenu .lang-menu-item').forEach(btn => {
    btn.classList.toggle('active', btn.getAttribute('data-lang') === picker.value);
  });
}

(function wireLanguageMenu() {
  const toggle = document.getElementById('btnLangToggle');
  const menu = document.getElementById('langMenu');
  const picker = document.getElementById('launcherLanguage');
  if (!toggle || !menu || !picker) return;
  const positionMenu = () => {
    const rect = toggle.getBoundingClientRect();
    menu.style.top = Math.round(rect.bottom + 8) + 'px';
    menu.style.right = Math.max(12, Math.round(window.innerWidth - rect.right)) + 'px';
  };
  const closeMenu = () => {
    menu.hidden = true;
    toggle.setAttribute('aria-expanded', 'false');
  };
  toggle.onclick = (e) => {
    e.stopPropagation();
    const opening = menu.hidden;
    if (opening) {
      positionMenu();
      syncLanguagePill();
    }
    menu.hidden = !opening;
    toggle.setAttribute('aria-expanded', opening ? 'true' : 'false');
  };
  menu.querySelectorAll('.lang-menu-item').forEach(btn => {
    btn.onclick = (e) => {
      e.stopPropagation();
      const next = btn.getAttribute('data-lang') || 'pt-BR';
      picker.value = next;
      closeMenu();
      syncLanguagePill();
      picker.dispatchEvent(new Event('change'));
    };
  });
  document.addEventListener('click', (e) => {
    if (!menu.hidden && !e.target.closest('#langMenu') && !e.target.closest('#btnLangToggle')) closeMenu();
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !menu.hidden) closeMenu();
  });
  window.addEventListener('resize', () => { if (!menu.hidden) positionMenu(); });
})();
window.addEventListener('language-ready', () => {
  syncLanguagePill();
  renderTopLivePill();
  renderHeroShowcase();
  renderFrankensteinSpotlight();
  renderCnfSpotlight();
  if (Array.isArray(state.mods)) {
    state.mods.forEach(m => {
      if (m && m.source === 'sixmods' && m.siteUrl) m.siteUrl = localizeSixModsUrl(m.siteUrl);
    });
  }
  if (document.getElementById('view-mods')?.classList.contains('active')) renderMods();
  if (document.getElementById('view-graphics').classList.contains('active')) renderGraphicsOverview();
  if (document.getElementById('view-optimizer')?.classList.contains('active')) renderOptimizerPage();
  if (document.getElementById('view-saves').classList.contains('active')) renderSavesPage();
  if (document.getElementById('view-installed-mods')?.classList.contains('active')) renderLocalMods();
});

function renderTopLivePill() {
  const btn = document.getElementById('btnLiveStatus');
  const label = document.getElementById('liveStatusText');
  if (!btn || !label) return;
  const sync = state.liveSync || {};
  const comm = state.communityLive || {};
  btn.classList.toggle('in-game', !!sync.isPlaying);

  if (sync.isPlaying) {
    const portName = sync.playingBuild || state.selectedBuild || 'GTA VI';
    label.textContent = tr('Playing now · ', 'Jogando agora · ') + portName;
    return;
  }

  const testers = Number(comm.activeTesters || 0);
  if (testers > 0) {
    label.textContent = testers.toLocaleString(isPt() ? 'pt-BR' : 'en-US') + tr(' active · Live Sync', ' ativos · Sync ON');
  } else {
    const ports = Number(sync.linkedPorts || state.installedBuilds.filter(b => b.exeExists).length || 0);
    label.textContent = ports > 0
      ? (ports + tr(ports === 1 ? ' port linked' : ' ports linked', ports === 1 ? ' port vinculado' : ' ports vinculados'))
      : tr('Live Sync ready', 'Vínculo ativo');
  }
}

async function loadCommunityLive(force) {
  try {
    const data = await api('/api/community/live' + (force ? '?refresh=1' : ''));
    state.communityLive = data;
    const starEl = document.getElementById('githubStarCount');
    if (starEl) {
      if (data.starsKnown && data.stars >= 0) {
        starEl.textContent = Number(data.stars).toLocaleString(isPt() ? 'pt-BR' : 'en-US');
      } else {
        starEl.textContent = 'Star';
      }
    }
    const repoBtn = document.getElementById('btnGithubStars');
    if (repoBtn && data.repoUrl) repoBtn.href = data.repoUrl;
    renderTopLivePill();
    if (document.getElementById('liveSyncDialog').open) renderLiveSyncModal();
  } catch (_) {}
}

let syncPollingBusy = false;
async function pollLiveSync() {
  if (document.hidden || syncPollingBusy) return;
  syncPollingBusy = true;
  try {
    const data = await api('/api/sync/status');
    const prevRev = state.lastSyncRevision;
    const wasPlaying = state.liveSync?.isPlaying;
    state.liveSync = data;
    document.body.classList.toggle('is-playing', !!data.isPlaying);
    state.autoBackup = data.autoSaveBackup !== false;
    if (data.activeSave) state.activeSave = data.activeSave;

    renderTopLivePill();

    if (data.revision !== prevRev || data.isPlaying !== wasPlaying) {
      state.lastSyncRevision = data.revision;
      renderHeroShowcase();
      if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
      if (document.getElementById('liveSyncDialog').open) renderLiveSyncModal();

      if (prevRev > 0) {
        if (document.getElementById('view-saves').classList.contains('active')) loadSaves();
        if (document.getElementById('view-installed-mods')?.classList.contains('active')) loadLocalMods();
        if (document.getElementById('view-achievements')?.classList.contains('active')) loadAchievements(false);
        if (document.getElementById('view-graphics').classList.contains('active')) {
          const activeEl = document.activeElement;
          if (!activeEl || !activeEl.closest('#view-graphics select, #view-graphics input')) {
            loadGraphicsOverview();
            window.dispatchEvent(new Event('haru-ready'));
          }
        }
      }
    }
    if (Array.isArray(data.achievementUnlocks) && data.achievementUnlocks.length) {
      data.achievementUnlocks.forEach(showAchievementUnlockToast);
      if (document.getElementById('view-achievements')?.classList.contains('active')) loadAchievements(false);
    }
  } catch (_) {}
  finally { syncPollingBusy = false; }
}

function renderLiveSyncModal() {
  const sync = state.liveSync || {};
  const comm = state.communityLive || {};
  const kpiBox = document.getElementById('liveSyncSummary');
  const toggle = document.getElementById('liveGlobalSyncToggle');
  if (toggle) toggle.checked = sync.globalSettingsSync === true;

  const save = sync.activeSave || state.activeSave || {};
  const saveLabel = save.hasSave
    ? ((save.mission || tr('Saved game', 'Save ativo')) + (save.percent >= 0 ? ' (' + save.percent + '%)' : ''))
    : tr('No save yet', 'Sem save ainda');

  if (kpiBox) {
    kpiBox.innerHTML = [
      [tr('Status', 'Estado do vínculo'), sync.isPlaying ? tr('In-game · Live monitoring', 'Em jogo · Monitorando ao vivo') : tr('Active · Real-time', 'Ativo em tempo real')],
      [tr('Linked ports', 'Ports vinculados'), String(sync.linkedPorts ?? state.installedBuilds.filter(b => b.exeExists).length)],
      [tr('Active mods', 'Mods ativos'), String(sync.enabledMods ?? (state.localMods || []).filter(m => m.enabled !== false).length)],
      [tr('Synced save', 'Save sincronizado'), saveLabel]
    ].map(([k, v]) => `<div class="sync-kpi"><span>${esc(k)}</span><strong>${esc(v)}</strong></div>`).join('');
  }

  const eventsBox = document.getElementById('liveSyncEvents');
  if (eventsBox) {
    const events = sync.events || [];
    eventsBox.innerHTML = events.length
      ? events.slice(0, 10).map(ev => `<div class="spec-row"><span class="k">${esc(ev.message || '')}</span><span class="v accent">${esc(ev.at || '')}</span></div>`).join('')
      : `<div class="empty-state">${esc(sync.summary || tr('Real-time sync active across saves, mods and graphics.', 'Vínculo em tempo real monitorando saves, mods e gráficos.'))}</div>`;
  }

  const commBox = document.getElementById('liveCommunityPorts');
  if (commBox) {
    const top = comm.topPorts || [];
    const headerRow = comm.activeTesters
      ? `<div class="spec-row"><span class="k">${esc(tr('Active testers on PortWatch VI', 'Testadores ativos no PortWatch VI'))}</span><span class="v good">${Number(comm.activeTesters).toLocaleString(isPt() ? 'pt-BR' : 'en-US')} · ${Number(comm.totalReports || 0).toLocaleString(isPt() ? 'pt-BR' : 'en-US')} ${esc(tr('reports', 'relatos'))}</span></div>`
      : '';
    commBox.innerHTML = headerRow + (top.length
      ? top.map(p => `<div class="spec-row"><span class="k">${esc(p.name)}</span><span class="v">${p.reports ? p.reports + ' ' + esc(tr('reports', 'testes')) : '★'}</span></div>`).join('')
      : `<div class="empty-state">${esc(tr('Fetching community activity…', 'Consultando atividade da cena…'))}</div>`);
  }
}

document.getElementById('btnLiveStatus').onclick = () => {
  const dlg = document.getElementById('liveSyncDialog');
  renderLiveSyncModal();
  if (!dlg.open) dlg.showModal();
  loadCommunityLive(true);
};
document.getElementById('closeLiveSync').onclick = () => document.getElementById('liveSyncDialog').close();
document.getElementById('liveGlobalSyncToggle').onchange = async e => {
  const enabled = e.target.checked;
  await api('/api/sync/options', { method: 'POST', body: { globalSettingsSync: enabled } });
  const gfxBox = document.getElementById('gfxSyncAllPorts');
  if (gfxBox) gfxBox.checked = enabled;
  toast(enabled ? tr('Global sync enabled across all ports.', 'Sincronização global ativada em todos os ports.') : tr('Per-port graphics mode.', 'Gráficos isolados por port.'), 'ok');
  pollLiveSync();
};
document.getElementById('btnForceSyncNow').onclick = async () => {
  const btn = document.getElementById('btnForceSyncNow');
  btn.disabled = true;
  try {
    await api('/api/sync/now', { method: 'POST' });
    await pollLiveSync();
    renderLiveSyncModal();
    toast(tr('Saves, settings and mods synced across all ports!', 'Saves, gráficos e mods sincronizados em todos os ports!'), 'ok');
  } catch (e) { toast(e.message, 'err'); }
  finally { btn.disabled = false; }
};

/* ------------------------------ navigation ------------------------------ */

const tabStrip = document.getElementById('tabStrip');
tabStrip.addEventListener('click', (e) => {
  const tab = e.target.closest('.tab');
  if (!tab) return;
  [...tabStrip.querySelectorAll('.tab')].forEach(t => t.classList.remove('active'));
  tab.classList.add('active');
  const view = tab.dataset.view;
  [...document.querySelectorAll('.view')].forEach(v => v.classList.remove('active'));
  const target = document.getElementById('view-' + view);
  if (target) target.classList.add('active');
  document.getElementById('content').scrollTop = 0;
  loadView(view);
});

function loadView(view) {
  if (view === 'home') { refreshReadiness(); renderHeroShowcase(); }
  if (view === 'builds') loadBenchmark();
  if (view === 'builds' && (!state.builds.length || Date.now() - state.buildsLoadedAt > 5 * 60 * 1000)) loadBuilds();
  if (view === 'mods') { if (state.mods.length) renderMods(); else checkModNews(); loadLocalMods(); }
  if (view === 'installed-mods') { loadLocalMods(); loadSixModsAppInfo(); if (typeof window.refreshTrainerSummary === 'function') window.refreshTrainerSummary(); }
  if (view === 'kziox') loadKziox();
  if (view === 'saves') loadSaves();
  if (view === 'achievements') loadAchievements(true);
  if (view === 'trainer' && typeof window.loadTrainer === 'function') window.loadTrainer();
  if (view === 'graphics') { loadGraphicsOverview(); refreshProfiles(); }
  if (view === 'optimizer') loadOptimizerPage();
  if (view === 'game') refreshProfiles();
  if (view === 'downloads') loadDownloads();
}

/* ------------------------------ home ------------------------------ */

async function loadHome() {
  try {
    const [hwData, status, savesData, localData, gfxData] = await Promise.all([
      api('/api/hardware').catch(() => null),
      api('/api/status'),
      api('/api/saves').catch(() => null),
      api('/api/local-mods').catch(() => null),
      api('/api/graphics/overview?build=' + encodeURIComponent(state.selectedBuild || '')).catch(() => null)
    ]);
    if (hwData) {
      state.hardware = hwData;
      renderHardwareSummary();
    }
    state.sessions = status.sessions || {};
    state.installedBuilds = status.builds || [];
    state.multiplayer = status.multiplayer || [];
    state.updates = status.updates || state.updates || [];
    if (savesData) {
      state.activeSave = savesData.activeSave || state.activeSave;
      state.autoBackup = savesData.autoBackup !== false;
      state.savePresets = savesData.presets || [];
    }
    if (localData) {
      state.localMods = localData.mods || [];
      state.Workspace = localData;
      state.installedMods = state.localMods.filter(m => m.origin === 'catalogo');
    }
    if (gfxData && gfxData.ok) state.graphicsOverview = gfxData;

    renderHeroCards(status);
    if (!document.querySelector('#homeBuilds details[open]')) renderHomeBuilds(state.installedBuilds);
    renderHeroNote();
    renderHeroShowcase();
    renderFrankensteinSpotlight();
    renderCnfSpotlight();
    if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
    renderUpdates();
    loadUpdates();
  } catch (e) {}
}

function findInstalledFrankenstein() {
  return (state.installedBuilds || []).find(b => b && (b.id === 'frankenstein' || b.isFrankenstein));
}

function renderFrankensteinSpotlight() {
  const containers = [document.getElementById('frankensteinSpotlight'), document.getElementById('frankensteinBuildsBanner')].filter(Boolean);
  if (!containers.length) return;
  const catalogEntry = (state.builds || []).find(b => b.id === 'frankenstein') || {
    id: 'frankenstein',
    name: 'Frankenstein',
    repo: 'luiksksk/frankenstein',
    repoUrl: 'https://github.com/luiksksk/frankenstein',
    releasesUrl: 'https://github.com/luiksksk/frankenstein/releases',
    version: 'v0.2.2'
  };
  const installed = findInstalledFrankenstein();
  const isExeReady = !!(installed && installed.exeExists);
  const isActive = !!(isExeReady && state.selectedBuild === installed.id);
  const ver = (installed && installed.version) || catalogEntry.version || 'v0.2.2';

  const html = `
    <div class="official-spotlight-row">
      <div class="official-spotlight-copy">
        <div class="official-spotlight-badges">
          <span class="official-badge-flagship">★ ${esc(tr('SIX APPLES OFFICIAL PORT', 'PORT OFICIAL SIX APPLES'))}</span>
          <span class="official-badge-ready">AMD + NVIDIA + INTEL</span>
          <span class="badge ok">${esc(ver)}</span>
          ${isActive ? `<span class="badge pink">${esc(tr('ACTIVE NOW', 'ATIVO AGORA'))}</span>` : ''}
        </div>
        <h3 class="official-spotlight-title">FRANKENSTEIN ${esc(ver)} · ${esc(tr('New Official Six Apples Port', 'Novo Port Oficial Six Apples'))}</h3>
        <p class="official-spotlight-desc">${esc(tr(
          'Based on Suspect Native 3.0.1 (GPL-3.0) with AMD black-surface fixes, lower VRAM usage, new Medium-high preset, automatic DLSS/FSR/XeSS downloads & in-game F1 menu — fully synced with your Six Apples saves and controls.',
          'Baseado no Suspect Native 3.0.1 (GPL-3.0) com correção de superfícies pretas na AMD, menor uso de VRAM, preset Média-alta, download automático de DLSS/FSR/XeSS e menu in-game em F1 — totalmente sincronizado com seus saves e controles no Six Apples.'
        ))}</p>
        <div class="official-feature-pills">
          <span>Suspect Native 3.0.1</span>
          <span>${esc(tr('AMD Black Fix', 'Correção AMD'))}</span>
          <span>Auto DLSS / FSR / XeSS</span>
          <span>${esc(tr('In-Game Menu: F1', 'Menu In-Game: F1'))}</span>
          <span>${esc(tr('Saves & Controls Synced', 'Saves & Controles Vinculados'))}</span>
        </div>
      </div>
      <div class="official-spotlight-actions">
        ${!isExeReady
          ? `<button type="button" class="primary-btn js-frank-install">⚡ ${esc(tr('Install Frankenstein', 'Instalar Frankenstein'))}</button>`
          : isActive
            ? `<button type="button" class="primary-btn js-frank-play">▶ ${esc(tr('Play Frankenstein', 'Jogar Frankenstein'))}</button>`
            : `<button type="button" class="primary-btn js-frank-play">▶ ${esc(tr('Activate & Play', 'Ativar e Jogar'))}</button>`}
        <button type="button" class="outline-btn small js-frank-open-gfx">${esc(tr('Graphics', 'Gráficos'))}</button>
        <a class="ghost-btn small" href="https://github.com/luiksksk/frankenstein" target="_blank" style="text-decoration:none">GitHub</a>
      </div>
    </div>`;

  for (const box of containers) {
    box.hidden = false;
    box.innerHTML = html;
    box.querySelector('.js-frank-install')?.addEventListener('click', () => {
      installFeaturedBuild(catalogEntry, false);
    });
    box.querySelector('.js-frank-play')?.addEventListener('click', () => {
      if (installed) {
        state.selectedBuild = installed.id;
        renderHeroShowcase();
        renderHeroNote();
        renderFrankensteinSpotlight();
        renderCnfSpotlight();
        launchBuild(installed.id, false);
      }
    });
    box.querySelector('.js-frank-open-gfx')?.addEventListener('click', () => {
      document.querySelector('.tab[data-view="graphics"]')?.click();
    });
  }
}

const KZIOX_PAGE = 'https://libertycity.net/files/gta-6/252065-kziox-real-3-4.html';
const kzioxImg = (id, alt) => `<img src="https://files.libertycity.net/download/gta6_diff/fulls/2026-12/kziox-real-3-4_1798756856_${id}.webp" alt="${esc(alt)}" loading="lazy" referrerpolicy="no-referrer">`;
const hideBrokenImages = (box) => box.querySelectorAll('img').forEach(i => { i.onerror = () => { (i.closest('figure') || i).hidden = true; }; });

function renderKzioxSpotlight() {
  const box = document.getElementById('kzioxSpotlight');
  if (!box) return;
  box.hidden = false;
  box.innerHTML = `${kzioxImg(593269, 'KZIOX Real 3.4')}
    <div><h3 class="official-spotlight-title">KZIOX Real</h3>
      <p class="official-spotlight-desc">${esc(tr('Realistic light, skin and textures, with its own AI. For AMD and NVIDIA. Optional and off by default.', 'Luz, pele e texturas realistas, com IA própria. Para AMD e NVIDIA. Opcional e desativado por padrão.'))}</p>
      <button type="button" class="primary-btn">${esc(tr('See how it works', 'Ver como funciona'))}</button></div>`;
  box.querySelector('button').onclick = () => document.querySelector('.tab[data-view="kziox"]').click();
  hideBrokenImages(box);
}

let kzioxTimer = 0;
async function loadKziox() {
  const box = document.getElementById('kzioxDesk');
  clearTimeout(kzioxTimer);
  let s;
  try { s = await api('/api/kziox'); } catch (e) { s = {}; }
  const key = JSON.stringify(s) + isPt();
  if (box.dataset.key !== key) {
    box.dataset.key = key;
    renderKziox(box, s);
  }
  // Downloads finish in another window or in the background.
  if (document.getElementById('view-kziox').classList.contains('active')) kzioxTimer = setTimeout(loadKziox, s.installBusy ? 1000 : 4000);
}

function renderKziox(box, s) {
  const fig = (id, text) => `<figure>${kzioxImg(id, text)}<figcaption>${esc(text)}</figcaption></figure>`;
  const amd = s.vendor === 'amd', nvidia = s.vendor === 'nvidia';
  const yours = `<span class="badge ok">${esc(tr('Your card', 'Sua placa'))}</span>`;
  const status = !s.installed ? tr('Not installed', 'Não instalado') : s.enabled ? tr('On in every compatible port', 'Ativado nos ports compatíveis') : tr('Installed, off', 'Instalado, desativado');
  box.innerHTML = `
    <div class="kziox-hero">${kzioxImg(593269, 'KZIOX Real 3.4')}
      <div class="kziox-hero-copy"><h2 class="official-spotlight-title">KZIOX Real</h2>
        <p>${esc(tr('A graphics mod by Kziox that makes GTA VI look closer to real life, with new light, textures and an AI that improves each frame.', 'Mod gráfico do Kziox que deixa o GTA VI mais próximo da vida real, com nova luz, texturas e uma IA que melhora cada quadro.'))}</p>
        <p><strong>${esc(status)}</strong>${s.version ? ' · ' + esc(s.version) : ''}</p>
        <div class="card-actions">
          ${s.installed ? `<button type="button" class="primary-btn js-kz-toggle">${esc(s.enabled ? tr('Turn off', 'Desativar') : tr('Turn on', 'Ativar'))}</button>` : ''}
          ${!s.installed || s.updateAvailable || s.installBusy ? `<button type="button" class="${s.installed ? 'outline-btn' : 'primary-btn'} js-kz-install" ${s.installBusy ? 'disabled' : ''}>${esc(s.installBusy ? (s.installStep ? tr('Downloading… ', 'Baixando… ') + s.installStep : tr('Installing…', 'Instalando…')) : s.updateAvailable ? tr('Update to ', 'Atualizar para ') + s.latest : tr('Install (870 MB)', 'Instalar (870 MB)'))}</button>` : ''}
          <button type="button" class="outline-btn js-kz-file">${esc(tr('Install from file', 'Instalar por arquivo'))}</button>
          <a class="ghost-btn" href="${KZIOX_PAGE}" target="_blank" style="text-decoration:none">${esc(tr('Official page', 'Página oficial'))}</a>
        </div>
        ${s.installError ? `<p role="alert">${esc(s.installError)}</p>` : ''}</div></div>
    <div class="panel"><h3>${esc(tr('How to install', 'Como instalar'))}</h3>
      <ol class="kziox-steps">
        <li>${esc(tr('Click Install. The launcher downloads everything by itself.', 'Clique em Instalar. O launcher baixa tudo sozinho.'))}</li>
        <li>${esc(tr('Click Turn on. It uses about 1.1 GB in each port.', 'Clique em Ativar. Ele ocupa cerca de 1,1 GB em cada port.'))}</li>
        <li>${esc(tr('New fixes may reach the official page first. Download them there and use Install from file.', 'As correções podem sair antes na página oficial. Baixe por lá e use Instalar por arquivo.'))}</li>
      </ol></div>
    <div class="kziox-gallery">
      ${fig(898625, tr('Skin and light: original on the left, mod on the right', 'Pele e luz: original à esquerda, mod à direita'))}
      ${fig(310792, tr('Clear sea with visible sand', 'Mar limpo, com a areia visível'))}
      ${fig(292764, tr('KZIOX Neural: more contrast and depth', 'KZIOX Neural: mais contraste e profundidade'))}
      ${fig(160046, tr('Shift+P switches the AI while you play', 'Shift+P troca a IA durante o jogo'))}
    </div>
    <div class="kziox-cards">
      <div class="panel"><h3>${esc(tr('Any DirectX 12 card', 'Qualquer placa DirectX 12'))}</h3>
        <p>${esc(tr('KZIOX Neural is the AI inside the mod. It works on AMD and NVIDIA without DLSS 5. It needs Windows 11 and HDR off.', 'O KZIOX Neural é a IA que já vem no mod. Funciona em AMD e NVIDIA, sem DLSS 5. Precisa do Windows 11 e do HDR desligado.'))}</p></div>
      <div class="panel"><h3>NVIDIA RTX ${nvidia ? yours : ''}</h3>
        <p>${esc(tr('For DLSS 5, use a port that offers Neural Rendering. Update the driver to 610.88 or newer, install the DLSS 5 runtime in the port, then press F10 and turn on Neural Rendering. Start at 50%.', 'Para o DLSS 5, use um port que ofereça Neural Rendering. Atualize o driver para 610.88 ou mais novo, instale o runtime do DLSS 5 no port, aperte F10 e ligue o Neural Rendering. Comece em 50%.'))}</p></div>
      <div class="panel"><h3>AMD Radeon ${amd ? yours : ''}</h3>
        <p>${esc(tr('AMDNR is a free community project that runs DLSS 5-style neural rendering on RX 6000, 7000 and 9000. Open it, add the .exe of your port and click Install. In game: Insert opens the menu, Home turns it on or off.', 'O AMDNR é um projeto gratuito da comunidade que roda renderização neural no estilo do DLSS 5 em RX 6000, 7000 e 9000. Abra, adicione o .exe do seu port e clique em Install. No jogo: Insert abre o menu, Home liga ou desliga.'))}</p>
        <p class="muted">${esc(tr('Experimental: not tested yet with GTA VI ports. AMDNR does not include NVIDIA files. Offline play only.', 'Experimental: ainda não testado com os ports do GTA VI. O AMDNR não inclui arquivos da NVIDIA. Use só offline.'))}</p>
        ${s.amdnrError ? `<p role="alert">${esc(s.amdnrError)}</p>` : ''}
        <div class="card-actions">
          <button type="button" class="${amd ? 'primary-btn' : 'outline-btn'} js-kz-amdnr" ${s.amdnrBusy ? 'disabled' : ''}>${esc(s.amdnrBusy ? tr('Downloading AMDNR…', 'Baixando o AMDNR…') : s.amdnrInstalled ? tr('Open AMDNR', 'Abrir AMDNR') : tr('Download and open AMDNR (194 MB)', 'Baixar e abrir o AMDNR (194 MB)'))}</button>
          <button type="button" class="ghost-btn js-kz-folder">${esc(tr('Ports folder', 'Pasta dos ports'))}</button>
        </div></div>
    </div>
    <div class="panel"><h3>${esc(tr('Running slowly?', 'Está pesado?'))}</h3>
      <ol class="kziox-steps">
        <li>${esc(tr('In game, press Shift+K to open the mod settings.', 'No jogo, aperte Shift+K para abrir os ajustes do mod.'))}</li>
        <li>${esc(tr('More, World detail: choose Game. By the author\'s tests, this saves the most FPS.', 'Em More, World detail, escolha Game. Nos testes do autor, é o que mais devolve FPS.'))}</li>
        <li>${esc(tr('AI: lower the strength, or turn it off with Shift+P. The author measured about 1 FPS for the AI.', 'Em AI, diminua a intensidade ou desligue com Shift+P. O autor mediu cerca de 1 FPS de custo da IA.'))}</li>
      </ol></div>
    <div class="panel"><h3>${esc(tr('In-game shortcuts', 'Atalhos no jogo'))}</h3>
      <p><kbd>Shift+K</kbd> ${esc(tr('settings', 'ajustes'))} · <kbd>Shift+O</kbd> ${esc(tr('compare with the original', 'comparar com o original'))} · <kbd>Shift+P</kbd> ${esc(tr('switch the AI', 'trocar a IA'))}</p>
      <p class="muted">${esc(tr('Mod and images by Kziox. Files from the GitHub release published by Xiaohu with the author\'s permission. AMDNR by 3zwr1 and contributors.', 'Mod e imagens de Kziox. Arquivos do GitHub publicados pelo Xiaohu com permissão do autor. AMDNR por 3zwr1 e colaboradores.'))}</p></div>`;
  hideBrokenImages(box);
  const act = (sel, fn) => {
    const b = box.querySelector(sel);
    if (b) b.onclick = async () => {
      b.disabled = true;
      try {
        const r = await fn();
        if (!r.ok) toast(r.error || tr('Something went wrong.', 'Algo deu errado.'), 'err');
        else if (r.message) toast(r.message, 'ok');
      } catch (e) { toast(tr('Something went wrong.', 'Algo deu errado.'), 'err'); }
      b.disabled = false;
      loadKziox();
    };
  };
  const post = (path, body) => api(path, { method: 'POST', body: body || {} });
  act('.js-kz-toggle', () => post('/api/local-mods/toggle', { id: s.id, enabled: !s.enabled }));
  act('.js-kz-install', () => post('/api/kziox/install'));
  act('.js-kz-file', () => post('/api/kziox/file'));
  act('.js-kz-amdnr', () => post('/api/kziox/amdnr'));
  act('.js-kz-folder', () => post('/api/kziox/ports-folder'));
}

function renderCnfSpotlight() {
  renderKzioxSpotlight();
  const box = document.getElementById('cnfSpotlight');
  if (!box) return;
  const installed = (state.installedBuilds || []).find(b => b.id === 'cnf' && b.exeExists);
  box.hidden = false;
  box.innerHTML = `
    <div class="official-spotlight-row">
      <div class="official-spotlight-copy">
        <div class="official-spotlight-badges">
          <span class="official-badge-ready">${esc(tr('NEW PORT', 'NOVO PORT'))}</span>
          <span class="badge ok">${esc((installed && installed.version) || 'ee424ca0e9')}</span>
        </div>
        <h3 class="official-spotlight-title">CNF</h3>
        <p class="official-spotlight-desc">${esc(tr(
          'Download the author\'s package, then select the .7z file. Six Apples installs it outside the game folder and links your saves and mods. Picture settings stay in the port\'s own menu (F11).',
          'Baixe o pacote do autor e selecione o arquivo .7z. O Six Apples instala fora da pasta do jogo e vincula seus saves e mods. Os ajustes de imagem ficam no menu do próprio port (F11).'))}</p>
      </div>
      <div class="official-spotlight-actions">
        ${installed ? `<button type="button" class="primary-btn js-cnf-play">▶ ${esc(tr('Play CNF', 'Jogar CNF'))}</button>` : ''}
        <a class="${installed ? 'ghost-btn small' : 'primary-btn'}" href="https://gofile.io/d/3Qdq4kzG" target="_blank" style="text-decoration:none">${esc(tr('1. Download (226 MB)', '1. Baixar (226 MB)'))}</a>
        <button type="button" class="outline-btn ${installed ? 'small' : ''} js-cnf-install">${esc(installed ? tr('Update from file', 'Atualizar por arquivo') : tr('2. Select file and install', '2. Selecionar arquivo e instalar'))}</button>
      </div>
    </div>
    ${state.cnfInstalling === 'install' ? `<div class="cnf-installing" role="status">
      <span>${esc(installed ? tr('Updating CNF… this takes about a minute.', 'Atualizando o CNF… leva cerca de um minuto.') : tr('Installing CNF… this takes about a minute.', 'Instalando o CNF… leva cerca de um minuto.'))}</span>
      <div class="progress"><i></i></div>
    </div>` : ''}`;
  if (state.cnfInstalling) box.querySelectorAll('button').forEach(b => { b.disabled = true; });
  box.querySelector('.js-cnf-install').onclick = () => installCnf();
  const play = box.querySelector('.js-cnf-play');
  if (play) play.onclick = () => { state.selectedBuild = 'cnf'; renderHeroShowcase(); launchBuild('cnf', false); };
}

async function installCnf(path = '', allowUnknown = false) {
  if (state.cnfInstalling) return;
  state.cnfInstalling = path ? 'install' : 'pick';
  renderCnfSpotlight();
  try {
    if (!path) {
      const pick = await api('/api/builds/cnf-install', { method: 'POST', body: {} });
      if (!pick.picked) {
        if (!pick.canceled) toast(pick.error || tr('Could not install CNF.', 'Não foi possível instalar o CNF.'), 'err');
        return;
      }
      path = pick.path;
      state.cnfInstalling = 'install';
      renderCnfSpotlight();
    }
    const res = await api('/api/builds/cnf-install', { method: 'POST', body: { path, allowUnknown } });
    if (res.needsConfirm) {
      confirmDialog(tr('Unrecognized package', 'Pacote não reconhecido'),
        tr('This file differs from the version Six Apples checked. Install only if it came from the author. SHA-256: ', 'Este arquivo é diferente da versão conferida pelo Six Apples. Instale só se veio do autor. SHA-256: ') + res.sha256,
        () => installCnf(res.path, true));
    } else if (res.ok) {
      state.selectedBuild = 'cnf';
      toast(tr('CNF installed and linked.', 'CNF instalado e vinculado.'), 'ok');
      await loadHome();
      await loadBuilds();
    } else toast(res.error || tr('Could not install CNF.', 'Não foi possível instalar o CNF.'), 'err');
  } catch (e) {
    toast(tr('Could not install CNF.', 'Não foi possível instalar o CNF.'), 'err');
  } finally { state.cnfInstalling = false; renderCnfSpotlight(); }
}

function splitPortDisplayTitle(rawName) {
  const clean = String(rawName || 'SIX APPLES').trim();
  const parts = clean.split(/\s+/);
  if (parts.length <= 1) return [clean.toUpperCase(), 'PORT'];
  const last = parts[parts.length - 1];
  const main = parts.slice(0, -1).join(' ');
  return [main.toUpperCase(), last.toUpperCase()];
}

function renderHeroShowcase() {
  const installed = state.installedBuilds || [];
  const active = installed.find(b => b.id === state.selectedBuild) || installed.find(b => b.exeExists) || installed[0] || null;
  const catalogMatch = active ? (state.builds.find(b => b.id === active.id) || {}) : {};
  const heroBg = document.getElementById('heroBg');
  const titleEl = document.getElementById('heroPortTitle');
  const accentEl = document.getElementById('heroPortAccent');
  const tagsEl = document.getElementById('heroTags');
  const metaEl = document.getElementById('heroMetaStrip');
  const instVerEl = document.getElementById('dockInstalledVer');
  const latestVerEl = document.getElementById('dockLatestVer');
  const gpuStatEl = document.getElementById('dockGpuStat');
  const saveStatEl = document.getElementById('dockSaveStat');
  const syncStatEl = document.getElementById('dockSyncStat');

  if (!titleEl) return;

  if (!active) {
    if (heroBg) heroBg.style.setProperty('--hero-photo', 'url("assets/vice.png")');
    titleEl.textContent = 'SIX APPLES';
    accentEl.textContent = 'VICE CITY';
    tagsEl.textContent = 'GTA VI · TRUEKEYS · NATIVE SETTINGS · LIVE SYNC';
    metaEl.innerHTML = `<span class="hero-pill pink">${esc(tr('No port installed yet — choose one in Builds', 'Nenhum port instalado ainda — escolha um na aba Builds'))}</span>`;
    if (instVerEl) instVerEl.textContent = '—';
    if (latestVerEl) latestVerEl.textContent = '—';
  } else {
    const pIdx = portPhotoIndex(active.id);
    if (heroBg) heroBg.style.setProperty('--hero-photo', pIdx >= 0 ? `url("assets/photo-${pIdx}.jpg")` : 'url("assets/vice.png")');

    const [mainTitle, subAccent] = splitPortDisplayTitle(active.name || active.id);
    titleEl.textContent = mainTitle;
    accentEl.textContent = subAccent;

    const gpuVendor = (state.hardware?.gpu?.vendor || '').toUpperCase();
    const upscalerTag = gpuVendor === 'NVIDIA' ? 'DLSS / FSR' : 'FSR / XESS';
    const tagParts = [
      (catalogMatch.vendor || []).map(v => v.toUpperCase()).join('/') || gpuVendor || 'PC',
      upscalerTag,
      'TRUEKEYS',
      'F10 / NATIVE',
      'LIVE SYNC'
    ].filter(Boolean);
    tagsEl.textContent = tagParts.join(' · ');

    // Stability + Author + Active Save + Active Mods pills
    const pills = [];
    const sess = state.sessions?.[active.id];
    const st = Number(catalogMatch.stability);
    if (sess?.total) {
      pills.push(`<span class="hero-pill good">● ${Math.round(100 * sess.clean / sess.total)}% ${esc(tr('clean runs', 'sem erro'))}</span>`);
    } else if (Number.isFinite(st) && st > 0) {
      const pct = Math.round(st <= 1 ? st * 100 : st);
      pills.push(`<span class="hero-pill good">● ${pct}% ${esc(tr('stability', 'sem cair'))}</span>`);
    } else {
      pills.push(`<span class="hero-pill good">● ${esc(tr('Ready to play', 'Port pronto'))}</span>`);
    }

    if (catalogMatch.author) {
      pills.push(`<span class="hero-pill">${esc(tr('by ', 'por ') + catalogMatch.author)}</span>`);
    }

    const save = state.activeSave;
    if (save?.hasSave) {
      const pctTxt = save.percent >= 0 ? ` · ${save.percent}%` : '';
      pills.push(`<span class="hero-pill pink">💾 ${esc((save.mission || 'Save') + pctTxt)}</span>`);
    } else {
      pills.push(`<span class="hero-pill">💾 ${esc(tr('Auto-backup ON', 'Auto-backup ativo'))}</span>`);
    }

    const modCount = (state.localMods || []).filter(m => m.enabled !== false).length;
    if (modCount > 0) {
      pills.push(`<span class="hero-pill">🧩 ${modCount} ${esc(tr(modCount === 1 ? 'active mod' : 'active mods', modCount === 1 ? 'mod ativo' : 'mods ativos'))}</span>`);
    }
    metaEl.innerHTML = pills.join('');

    const up = updateStatusFor(active.id);
    const cleanVer = String(active.version || '').replace(/^v/i, '');
    if (instVerEl) instVerEl.textContent = cleanVer ? 'v' + cleanVer : (active.name || active.id);
    if (latestVerEl) {
      latestVerEl.textContent = up.latest ? up.latest : tr('Up to date', 'Atualizado');
    }
  }

  // Dock stats
  if (gpuStatEl) {
    const g = state.hardware?.gpu;
    if (g?.name) {
      const shortGpu = g.name.replace(/NVIDIA GeForce |AMD Radeon |\(TM\)|\(R\)/gi, '').trim();
      const vram = g.vramMb ? Math.round(g.vramMb / 1024) + 'GB' : '';
      gpuStatEl.textContent = shortGpu + (vram ? ' · ' + vram : '');
    } else {
      gpuStatEl.textContent = '—';
    }
  }
  if (saveStatEl) {
    const s = state.activeSave;
    saveStatEl.textContent = s?.hasSave
      ? ((s.percent >= 0 ? s.percent + '% · ' : '') + (s.mission || 'Save'))
      : tr('No save yet', 'Sem save');
  }
  if (syncStatEl) {
    syncStatEl.textContent = state.liveSync?.isPlaying
      ? tr('In game ●', 'Em jogo ●')
      : tr('Real-time ✓', 'Tempo real ✓');
  }
}

document.getElementById('btnHeroSwitchPort').onclick = () => {
  const playable = (state.installedBuilds || []).filter(b => b.exeExists);
  if (playable.length > 1) {
    const idx = playable.findIndex(b => b.id === state.selectedBuild);
    const next = playable[(idx + 1) % playable.length];
    state.selectedBuild = next.id;
    renderHomeBuilds(state.installedBuilds);
    renderHeroNote();
    renderHeroShowcase();
    window.dispatchEvent(new Event('haru-ready'));
    toast(tr('Active port switched to ', 'Port ativo alterado para ') + (next.name || next.id), 'ok');
  } else if (state.installedBuilds.length > 1) {
    document.getElementById('homeBuildsPanel')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  } else {
    document.querySelector('.tab[data-view="builds"]')?.click();
  }
};
document.getElementById('btnChooseGameHero').onclick = () => {
  document.getElementById('chooseGame')?.click();
};

function renderHardwareSummary() {
  const box = document.getElementById('hardwareSummary');
  if (!box) return;
  if (!state.hardware) { box.innerHTML = '<div class="empty-state">Detectando hardware...</div>'; return; }
  const gpu = state.hardware.gpu || {}, cpu = state.hardware.cpu || {}, ram = state.hardware.ram || {},
        disk = state.hardware.disk || {}, os = state.hardware.os || {}, feats = state.hardware.features || {};
  const rows = [
    ['Placa de video', gpu.name || '—', 'accent'],
    ['Fabricante', vendorLabel(gpu.vendor), ''],
    ['VRAM', Math.round((gpu.vramMb || 0) / 1024) + ' GB', (gpu.vramMb || 0) >= 8000 ? 'good' : 'warn'],
    ['Driver', gpu.driverVersion || '—', ''],
    ['Processador', cpu.name || '—', ''],
    ['Nucleos / threads', (cpu.cores || 0) + ' / ' + (cpu.threads || 0), ''],
    ['AVX2', feats.avx2 ? 'Suportado' : 'Nao suportado', feats.avx2 ? 'good' : 'bad'],
    ['Memoria', Math.round((ram.totalMb || 0) / 1024) + ' GB (livre ' + Math.round((ram.availableMb || 0) / 1024) + ' GB)', ''],
    ['Disco', (disk.drive || '') + ' - ' + (disk.freeGb || 0) + ' GB livres', disk.isSsd ? 'good' : 'warn'],
    ['Sistema', (os.installName || os.name || 'Windows') + ' build ' + (os.build || ''), '']
  ];
  box.innerHTML = rows.map(r => `
    <div class="spec-row"><span class="k">${esc(r[0])}</span><span class="v ${r[2]}">${esc(r[1])}</span></div>`).join('');
}

function updateStatusFor(id) {
  return (state.updates || []).find(u => u.id === id) || {};
}

function renderHomeBuilds(builds) {
  const box = document.getElementById('homeBuilds');
  if (!builds || !builds.length) {
    box.innerHTML = `<div class="empty-state">
      Nenhuma build instalada ainda.<br />
      Vá em <b>Builds</b> para instalar a build recomendada para a sua máquina.
    </div>`;
    return;
  }
  const ordered = builds.slice().sort((a, b) => Number(state.pins?.includes(b.id) || false) - Number(state.pins?.includes(a.id) || false) || (b.exeExists ? 1 : 0) - (a.exeExists ? 1 : 0));
  if (!state.selectedBuild || !ordered.some(b => b.id === state.selectedBuild)) {
    state.selectedBuild = (ordered.find(x => x.exeExists) || ordered[0]).id;
  }

  box.innerHTML = ordered.map(b => {
    const selected = b.id === state.selectedBuild;
    const isKelvaroq = Boolean(b.isKelvaroq || b.id === 'kelvaroq');
    const up = updateStatusFor(b.id);
    let updateBadge = '';
    if (isKelvaroq && b.external) updateBadge = '<span class="badge ok">Kelvaroq externo</span>';
    else if (up.updateState === 'downloading') updateBadge = '<span class="badge warn">baixando atualizacao...</span>';
    else if (up.updateState === 'installing') updateBadge = '<span class="badge warn">instalando...</span>';
    else if (up.updateState === 'done') updateBadge = '<span class="badge ok">atualizada</span>';
    else if (up.updateState === 'error') updateBadge = '<span class="badge bad">falhou</span>';
    else if (up.state === 'update') updateBadge = `<span class="badge warn">nova versao: ${esc(up.latest || '')}</span>`;
    else if (up.state === 'ok') updateBadge = `<span class="badge ok">atualizado${up.latest ? ' (' + esc(up.latest) + ')' : ''}</span>`;
    else if (up.state === 'no-repo') updateBadge = '<span class="badge dim">sem repositorio</span>';

    const repoRow = up.state === 'no-repo' ? `
      <div class="repo-row">
        <input class="text-input js-repo-input" data-id="${esc(b.id)}" placeholder="https://github.com/dono/repo" />
        <button class="ghost-btn small js-link-repo" data-id="${esc(b.id)}">Vincular</button>
      </div>` : '';

    return `
    <div class="card build-card ${selected ? 'chosen' : ''}" data-id="${esc(b.id)}" style="cursor:pointer">
      ${portCover(b)}
      <div class="card-head">
        <div><div class="card-title">${esc(b.name)}</div></div>
        ${selected ? '<span class="badge pink">em uso</span>' : '<span class="badge ok">vinculada</span>'}
      </div>
      <div class="chip-row">
        <span class="badge ${b.exeExists ? 'ok' : 'bad'}">${b.exeExists ? 'pronta' : 'executavel ausente'}</span>
        ${b.version ? `<span class="badge">v${esc(String(b.version).replace(/^v/i, ''))}</span>` : ''}
        <span class="badge">${bytes(b.size)}</span>
        ${updateBadge}
      </div>
      ${isKelvaroq && b.external ? `<div class="card-actions" style="margin-top:8px"><button type="button" class="ghost-btn small js-open-build-folder" data-path="${esc(b.path)}">Abrir pasta</button></div>` : ''}
      ${!b.exeExists && !b.external ? `<div class="card-actions" style="margin-top:8px"><button type="button" class="primary-btn small js-repair-home" data-id="${esc(b.id)}">Reparar instalação</button></div>` : ''}
      <details class="manage-build" ${b.external ? 'hidden' : ''}><summary>Gerenciar build</summary>
      ${repoRow}
      <div class="card-actions">
        ${buildUpdateButton(up)}
        <button class="ghost-btn small js-open-build-folder" data-path="${esc(b.path)}">Abrir pasta</button>
        <button class="ghost-btn small danger js-uninstall-build" data-id="${esc(b.id)}" data-name="${esc(b.name)}" data-path="${esc(b.root || b.path)}" data-size="${b.size || 0}">Desinstalar</button>
      </div></details>
    </div>`;
  }).join('');

  box.querySelectorAll('.build-card').forEach(card => {
    card.onclick = (e) => {
      if (e.target.closest('button,input,details,a')) return;
      state.selectedBuild = card.getAttribute('data-id');
      renderHomeBuilds(state.installedBuilds);
      renderHeroNote();
      renderHeroShowcase();
      window.dispatchEvent(new Event('haru-ready'));
    };
  });
  box.querySelectorAll('.js-repair-home').forEach(btn => {
    btn.onclick = (e) => {
      e.stopPropagation();
      const id = btn.getAttribute('data-id');
      const target = state.builds.find(b => b.id === id) || state.installedBuilds.find(b => b.id === id);
      if (target) installFeaturedBuild(target, false);
    };
  });
  box.querySelectorAll('.js-open-build-folder').forEach(btn => {
    btn.onclick = async (e) => {
      e.stopPropagation();
      await api('/api/open-path', { method: 'POST', body: { path: btn.getAttribute('data-path') } });
    };
  });
  box.querySelectorAll('.js-link-repo').forEach(btn => {
    btn.onclick = async (e) => {
      e.stopPropagation();
      const id = btn.getAttribute('data-id');
      const input = box.querySelector('.js-repo-input[data-id="' + id + '"]');
      const url = input ? input.value.trim() : '';
      if (!url) { toast('Cole o link do repositorio.', 'warn'); return; }
      const res = await api('/api/builds/link', { method: 'POST', body: { id: id, repoUrl: url } });
      if (!res.ok) toast(res.error || 'Nao foi possivel vincular.', 'err');
      else { toast('Repositorio vinculado. Verificando...', 'ok'); checkUpdates(); }
    };
  });
  box.querySelectorAll('.js-uninstall-build').forEach(btn => {
    btn.onclick = (e) => {
      e.stopPropagation();
      const id = btn.getAttribute('data-id');
      const name = btn.getAttribute('data-name');
      const path = btn.getAttribute('data-path');
      const size = bytes(Number(btn.getAttribute('data-size')) || 0);
      confirmDialog(
        'Desinstalar ' + name,
        'Todos os arquivos desta build serao apagados de verdade para liberar espaco (' + size + ').\n\nPasta: ' + path +
        '\n\nSeus saves continuam protegidos no cofre compartilhado do Six Apples. Continuar?',
        async () => {
          btn.disabled = true;
          const res = await api('/api/builds/uninstall', { method: 'POST', body: { id: id, deleteFiles: true, async: true } });
          if (!res.ok && !res.jobId) {
            btn.disabled = false;
            toast(res.error || 'Nao foi possivel desinstalar.', 'err');
            return;
          }
          state.installedBuilds = [];
          if (state.selectedBuild === id) state.selectedBuild = '';
          const uModal = document.getElementById('uninstallModal');
          const uTitle = document.getElementById('uninstallTitle');
          const uPhase = document.getElementById('uninstallPhase');
          const uFill = document.getElementById('uninstallBarFill');
          const uCount = document.getElementById('uninstallCount');
          const uPct = document.getElementById('uninstallPct');
          const paint = (st) => {
            const pct = Math.max(5, Math.min(100, Number(st.percent) || 10));
            if (uTitle) uTitle.textContent = (isPt() ? 'Desinstalando ' : 'Uninstalling ') + name;
            if (uPhase) uPhase.textContent = st.phase || (isPt() ? 'Removendo arquivos…' : 'Removing files…');
            if (uFill) uFill.style.width = pct + '%';
            if (uPct) uPct.textContent = pct + '%';
            if (uCount) {
              const freedTxt = bytes(Number(st.freedBytes) || 0);
              uCount.textContent = st.totalFiles > 0 ? `${st.deletedFiles || 0} / ${st.totalFiles} · ${freedTxt}` : freedTxt;
            }
          };
          let cur = res;
          if (uModal) { paint(cur); uModal.classList.remove('hidden'); }
          loadHome().catch(() => {});
          while (!cur.done && cur.jobId) {
            await new Promise(r => setTimeout(r, 200));
            try { cur = await api('/api/builds/uninstall/status?job=' + encodeURIComponent(cur.jobId)); paint(cur); }
            catch { break; }
          }
          if (uModal) uModal.classList.add('hidden');
          if (!cur.ok) toast(cur.error || 'Nao foi possivel desinstalar.', 'err');
          else toast(cur.message || 'Build desinstalada.', 'ok');
          state.installedBuilds = [];
          await loadHome();
          if (typeof loadBuilds === 'function') await loadBuilds();
          window.dispatchEvent(new Event('haru-ready'));
        });
    };
  });
}

/* --------------------------- atualizacoes --------------------------- */

const applyingBuilds = new Set();
function buildUpdateButton(u) {
  const pt = isPt();
  const busy = applyingBuilds.has(u.id) || ['downloading', 'installing'].includes(u.updateState);
  if (!busy && !u.updateAvailable) return '';
  if (!busy && !u.mainAsset && !u.assets?.some(a => /\.zip$/i.test(a.name))) return '';
  const label = busy ? (pt ? 'Atualizando…' : 'Updating…') : (pt ? 'Atualizar' : 'Update');
  return `<button type="button" class="primary-btn small js-update-build" data-id="${esc(u.id)}" ${busy ? 'disabled' : ''}>${label} ${esc(u.latest || '')}</button>`;
}
document.addEventListener('click', async e => {
  const btn = e.target.closest('.js-update-build');
  if (!btn) return;
  const id = btn.dataset.id;
  if (applyingBuilds.has(id)) return;
  applyingBuilds.add(id);
  document.querySelectorAll('.js-update-build').forEach(b => { if (b.dataset.id === id) b.disabled = true; });
  try {
    const asset = updateStatusFor(id).mainAsset || '';
    const res = await api('/api/updates/apply', { method: 'POST', body: { id, asset } });
    if (!res.ok) throw Error(res.error || 'Update failed');
    toast(res.message || 'OK', 'ok');
    pollUpdates();
  } catch (err) { toast(err.message, 'err'); }
  finally {
    applyingBuilds.delete(id);
    await loadUpdates();
    renderHomeBuilds(state.installedBuilds);
    renderHeroShowcase();
    window.dispatchEvent(new Event('haru-ready'));
  }
});

async function loadUpdates() {
  try {
    const data = await api('/api/updates');
    state.updates = data.updates || [];
    renderUpdates();
    renderHeroShowcase();
  } catch (e) {}
}

async function checkUpdates() {
  try {
    await api('/api/updates/check', { method: 'POST', body: {} });
    pollUpdates();
  } catch (e) { toast('Nao foi possivel verificar agora.', 'err'); }
}

function pollUpdates() {
  let tries = 0;
  const timer = setInterval(async () => {
    tries++;
    await loadUpdates();
    renderHomeBuilds(state.installedBuilds);
    const busy = (state.updates || []).some(u => u.updateState === 'downloading' || u.updateState === 'installing');
    if ((!busy && tries > 1) || tries > 60) clearInterval(timer);
  }, 1200);
}

function renderUpdates() {
  document.querySelectorAll('#buildGrid [data-update-slot]').forEach(slot => {
    const html = buildUpdateButton(updateStatusFor(slot.dataset.updateSlot));
    if (slot.dataset.html !== html) { slot.dataset.html = html; slot.innerHTML = html || '<button class="ghost-btn small" disabled>Instalado</button>'; }
  });
  const box = document.getElementById('updateList');
  if (!box) return;
  const list = state.updates || [];
  if (!list.length) {
    box.innerHTML = '<div class="empty-state">Nenhuma build instalada para conferir ainda.</div>';
    return;
  }
  box.innerHTML = list.map(u => {
    let badge = '<span class="badge dim">sem info</span>';
    if (u.updateState === 'downloading') badge = '<span class="badge warn">baixando</span>';
    else if (u.updateState === 'installing') badge = '<span class="badge warn">instalando</span>';
    else if (u.updateState === 'done') badge = '<span class="badge ok">atualizada</span>';
    else if (u.updateState === 'error') badge = '<span class="badge bad">erro</span>';
    else if (u.state === 'update') badge = '<span class="badge warn">atualizacao disponivel</span>';
    else if (u.state === 'ok') badge = '<span class="badge ok">atualizado</span>';
    else if (u.state === 'no-repo') badge = '<span class="badge dim">sem repositorio</span>';
    else if (u.state === 'error') badge = '<span class="badge bad">erro ao consultar</span>';
    return `
    <div class="spec-row update-row">
      <span class="k">${esc(u.name || u.id)} ${badge}</span>
      <span class="v">${esc(u.message || '')}</span>
      ${buildUpdateButton(u)}
    </div>`;
  }).join('');
}

function renderHeroNote() {
  updatePlayButtons();
  const selected = currentPlayableBuild();
  warmButtons.forEach(button => button.disabled = warmBusy || warmRunning || !selected);
  if (!warmRunning && selected !== cacheBuild) {
    resetCache();
    document.querySelectorAll('.cacheGraph').forEach(g => g.hidden = true);
  }
  const note = document.getElementById('heroNote');
  const build = (state.installedBuilds || []).find(b => b.id === state.selectedBuild);
  if (!build) {
    note.textContent = 'Nenhuma build instalada. Vá em Builds para instalar a recomendada.';
    return;
  }
  if (!build.exeExists) {
    note.textContent = 'Executável ausente neste port — clique em Reparar instalação abaixo.';
    return;
  }
  if (state.gameFolderValid === false) {
    note.textContent = 'Aponte a pasta onde está o seu dump do GTA VI (game_scarlett_master.exe).';
    return;
  }
  note.textContent = 'Port pronto · saves, teclas e mods vinculados automaticamente';
}

function renderHeroCards(status) {
  const installed = status.builds || [];
  refreshProfiles();
  if (installed.length > 0) {
    const playable = installed.find(b => b.exeExists);
    if (!state.selectedBuild || !installed.some(b => b.id === state.selectedBuild && b.exeExists)) {
      state.selectedBuild = playable ? playable.id : installed[0].id;
    }
  }
  updatePlayButtons();
}

function refreshProfiles() {
  const present = state.installedBuilds.some(b => b.id === 'clancy' && b.exeExists);
  const hint = document.getElementById('profileHint');
  if (hint) hint.hidden = present;
  document.querySelectorAll('[data-clancy-profile]').forEach(panel => panel.hidden = !present);
}

function onlineMods(id) { return (state.multiplayer || []).filter(m => !m.targetBuild || m.targetBuild === id); }

function updatePlayButtons() {
  const compatible = onlineMods(state.selectedBuild);
  const online = document.getElementById('btnPlayOnline');
  const playBtn = document.getElementById('btnPlay');
  const chooseHeroBtn = document.getElementById('btnChooseGameHero');
  const ready = state.installedBuilds.some(b => b.id === state.selectedBuild && b.exeExists);
  const missingDump = ready && state.gameFolderValid === false;

  online.hidden = !ready || !compatible.length || state.offlineBuild === state.selectedBuild;
  playBtn.hidden = !ready || missingDump;
  if (chooseHeroBtn) chooseHeroBtn.classList.toggle('hidden', !missingDump);

  const warmupVisible = ready && state.installedBuilds.some(b => b.id === state.selectedBuild && (b.saveTransfer || b.isKelvaroq));
  document.getElementById('btnWarmupHome').hidden = !warmupVisible;
  const warmModeSel = document.getElementById('warmupModeHome');
  if (warmModeSel) warmModeSel.hidden = !warmupVisible;
  document.getElementById('btnOpenBuilds').hidden = ready;
  if (compatible.length) {
    online.disabled = warmRunning;
    online.textContent = 'Jogar online (' + compatible.length + ' mod)';
  } else {
    online.disabled = true;
    online.textContent = 'Jogar online';
    online.title = 'Instale um mod de multiplayer para habilitar o modo online';
  }
}

/* ------------------------------ builds ------------------------------ */

async function loadBuilds(force) {
  const grid = document.getElementById('buildGrid');
  grid.classList.add('loading');
  try {
    const data = await api('/api/builds' + (force ? '/refresh' : ''));
    state.builds = data.catalog || [];
    state.installedBuilds = data.installed || [];
    state.recommendation = data.recommendation || {};
    state.buildsLoadedAt = Date.now();
    renderBuilds();
    renderFrankensteinSpotlight();
    renderCnfSpotlight();
    if (!document.querySelector("#homeBuilds details[open]")) renderHomeBuilds(state.installedBuilds);
    renderHeroShowcase();
    loadBenchmark();
  } catch (e) {
    grid.innerHTML = '<div class="empty-state">Nao foi possivel carregar os repositorios. Sem conexao com os trackers?</div>';
  } finally {
    grid.classList.remove('loading');
  }
}

function renderBuilds() {
  const grid = document.getElementById('buildGrid');
  const vendorFilter = document.getElementById('buildFilterVendor').value;
  const sourceFilter = state.buildSourceFilter || 'all';
  const bestId = state.recommendation.recommendedId;

  document.querySelectorAll('[data-build-source]').forEach(btn => {
    const active = btn.getAttribute('data-build-source') === sourceFilter;
    btn.classList.toggle('active', active);
    btn.setAttribute('aria-selected', active ? 'true' : 'false');
  });

  const recBox = document.getElementById('buildRecommendation');
  if (bestId) {
    const best = state.builds.find(b => b.id === bestId);
    if (best) {
      recBox.classList.remove('hidden');
      recBox.innerHTML = `
        <div class="rec-icon">★</div>
        <div style="flex:1;min-width:240px">
          <h3>${esc(best.name)} · recomendação com base nos testes publicados</h3>
          <p>${esc((best.matchReasons || []).join(' · '))}</p>
        </div>
        <button class="primary-btn small" id="recInstall">Instalar</button>`;
      const btn = document.getElementById('recInstall');
      if (btn) {
        const installed = state.installedBuilds.some(build => build.id === best.id && build.exeExists);
        btn.textContent = installed ? 'Jogar' : 'Instalar';
        btn.onclick = () => installed ? launchBuild(best.id, false) : canInstallAndPlay(best)
          ? installFeaturedBuild(best, false) : installBuild(best);
      }
    }
  } else {
    recBox.classList.remove('hidden');
    recBox.textContent = 'Dados insuficientes para recomendar uma build para este PC.';
  }

  const sourceInfo = [
    { id: 'haru', label: tr('★ Six Apples Exclusive & Picks', '★ Exclusivo & Destaques Six Apples') },
    { id: 'portwatch', label: 'PortWatch' },
    { id: 'activity', label: 'actiVIty' }
  ];
  const sourceGroups = sourceInfo
    .filter(source => sourceFilter === 'all' || source.id === sourceFilter)
    .map(source => ({
      id: source.id,
      label: source.label,
      builds: state.builds.filter(build => build.source === source.id &&
        (!vendorFilter || (build.vendor || []).includes(vendorFilter)))
    }));

  if (!sourceGroups.some(group => group.builds.length)) {
    grid.innerHTML = '<div class="empty-state">Nenhum build encontrado para esse filtro.</div>';
    return;
  }

  const installedIds = state.installedBuilds.map(b => b.id);
  const downloadPick = state.builds.filter(b => b.recommendationEligible && !installedIds.includes(b.id))
    .sort((a, b) => b.matchScore - a.matchScore)[0];
  const renderBuildCard = build => {
    const sourceLabel = build.source === 'portwatch' ? 'PortWatch' : (build.source === 'activity' ? 'actiVIty' : (build.source === 'haru' ? 'Destaque Six Apples' : build.source || ''));
    const vendors = (build.vendor || []).map(v => `<span class="badge vendor-${esc(v)}">${esc(vendorLabel(v))}</span>`).join('');
    const fps = build.fps ? Number(build.fps) : null;
    const metrics = [
      build.sourceRank ? `<span class="badge">#${build.sourceRank}</span>` : '',
      fps ? `<span class="badge pink">${fps} FPS</span>` : '',
      build.score ? `<span class="badge">nota ${build.score}</span>` : ''
    ].join('');
    const isKelvaroq = Boolean(build.isKelvaroq || build.id === 'kelvaroq-private' || build.id === 'kelvaroq');
    const installed = state.installedBuilds.find(item => item.id === build.id || (build.installedId && item.id === build.installedId));
    const isInstalled = Boolean(installed && installed.exeExists);
    const launchId = installed ? installed.id : build.id;
    const needsRepair = Boolean(installed && !installed.exeExists);
    const pros = (build.pros || []).slice(0, 2).map(p => `<li>${esc(p)}</li>`).join('');
    const cons = (build.cons || []).slice(0, 1).map(c => `<li>${esc(c)}</li>`).join('');

    return `
    <div class="card ${(build.exclusive || build.id === 'frankenstein') ? 'exclusive-flagship' : ''} ${build.id === bestId ? 'best' : ''}" data-id="${esc(build.id)}" data-launch-id="${esc(launchId)}">
      ${portCover(build)}
      <div class="card-head">
        <div>
          <div class="card-title">${esc(build.name)}</div>
          <div class="card-author">${esc(build.author || '')} · ${esc(sourceLabel)}</div>
        </div>
        ${(build.exclusive || build.id === 'frankenstein') ? '<span class="official-badge-flagship">★ OFICIAL</span>' : (build.verified ? '<span class="badge ok">verificado</span>' : '<span class="badge dim">estimado</span>')}
      </div>
      <div class="chip-row">${vendors}${metrics}</div>
      ${(build.exclusive || build.id === 'frankenstein') ? `<div class="chip-row"><span class="official-badge-ready">${esc(tr('Official Six Apples Port · Auto DLSS/FSR/XeSS', 'Port Oficial Six Apples · Auto DLSS/FSR/XeSS'))}</span></div>` : ''}
      ${isKelvaroq && isInstalled ? '<div class="chip-row"><span class="badge ok">Integrado · Saves, Mods e Conquistas</span></div>' : ''}
      ${isKelvaroq && !isInstalled && build.comingSoon ? '<div class="chip-row"><span class="badge warn">Playtest fechado · Em breve</span></div>' : ''}
      ${downloadPick === build ? '<div class="chip-row"><span class="badge ok">Candidata a baixar · dados publicados</span></div>' : ''}
      <details class="sourceNotes"><summary>Notas originais do autor</summary>
      <p class="card-desc">${esc((build.summary || build.details || '').slice(0, 220))}</p>
      ${build.testGpu ? `<div class="spec-row"><span class="k">Testado em</span><span class="v">${esc(build.testGpu)}</span></div>` : ''}
      ${pros ? `<ul class="card-desc" style="padding-left:16px">${pros}</ul>` : ''}
      ${cons ? `<ul class="card-desc" style="padding-left:16px;color:#e6a1a1">${cons}</ul>` : ''}
      </details>
      <div>
        <div style="display:flex;justify-content:space-between;margin-top:5px">
          <span class="muted" style="font-size:11px">pontuação estimada ${build.matchScore || 0}</span>
          <span class="muted" style="font-size:11px">${esc((build.matchReasons || [])[0] || '')}</span>
        </div>
      </div>
      <div class="card-actions">
        ${isInstalled
          ? (isKelvaroq
              ? `<button class="ghost-btn small" disabled>Integrado${installed.version ? ' (' + esc(installed.version) + ')' : ''}</button>`
              : `<span data-update-slot="${esc(build.id)}">${buildUpdateButton(updateStatusFor(build.id)) || '<button class="ghost-btn small" disabled>Instalado</button>'}</span>`)
          : isKelvaroq
            ? `<button type="button" class="primary-btn small js-detect-kelvaroq">Detectar instalação</button><a class="ghost-btn small" href="${esc(build.downloadUrl || 'https://kelvaroq.eu/download/')}" target="_blank" style="text-decoration:none">Página oficial</a>`
            : needsRepair
              ? '<button class="primary-btn small js-install">Reparar instalação</button>'
              : (canInstallAndPlay(build)
                ? '<button class="primary-btn small js-install">Instalar</button>'
                : '<button class="ghost-btn small js-install">Página oficial</button>')}
        ${build.repoUrl ? `<a class="ghost-btn small" href="${esc(build.repoUrl)}" target="_blank" style="text-decoration:none">Repositorio</a>` : ''}
        ${build.siteUrl ? `<a class="ghost-btn small" href="${esc(build.siteUrl)}" target="_blank" style="text-decoration:none">actiVIty</a>` : ''}
        ${build.videoUrl ? `<a class="ghost-btn small" href="${esc(build.videoUrl)}" target="_blank" style="text-decoration:none">Video</a>` : ''}
        ${isInstalled ? `<button class="primary-btn small js-play">Jogar</button>` : ''}
        ${installed && installed.previousVersion ? `<button class="ghost-btn small js-rollback">Voltar para ${esc(installed.previousVersion)}</button>` : ''}
      </div>
    </div>`;
  };
  grid.innerHTML = sourceGroups.filter(group => group.builds.length).map(group => `
    <section class="build-source-section" aria-label="Builds ${esc(group.label)}">
      <h3 class="build-source-title">${esc(group.label)} <span>${group.builds.length}</span></h3>
      <div class="card-grid">${group.builds.map(renderBuildCard).join('')}</div>
    </section>`).join('');

  grid.querySelectorAll('.js-detect-kelvaroq').forEach(btn => {
    btn.onclick = async () => {
      btn.disabled = true;
      try {
        const res = await api('/api/builds/detect-kelvaroq', { method: 'POST', body: {} });
        toast(res.message || res.error || 'Verificação concluída.', res.installed ? 'ok' : (res.ok ? 'warn' : 'err'));
        await loadBuilds();
        await loadHome();
      } catch (e) {
        toast('Falha ao verificar instalação do Kelvaroq.', 'err');
      } finally {
        btn.disabled = false;
      }
    };
  });
  grid.querySelectorAll('.js-install').forEach(btn => {
    btn.onclick = () => {
      const id = btn.closest('.card').dataset.id;
      const build = state.builds.find(b => b.id === id);
      if (build && canInstallAndPlay(build)) installFeaturedBuild(build, false);
      else if (build) installBuild(build);
    };
  });
  grid.querySelectorAll('.js-release').forEach(btn => {
    btn.onclick = () => {
      const id = btn.closest('.card').dataset.id;
      const build = state.builds.find(b => b.id === id);
      if (build) installFeaturedBuild(build, false);
    };
  });
  grid.querySelectorAll('.js-play').forEach(btn => {
    btn.onclick = () => {
      const card = btn.closest('.card');
      const id = card.dataset.launchId || card.dataset.id;
      state.selectedBuild = id;
      renderHomeBuilds(state.installedBuilds);
      renderHeroNote();
      renderHeroShowcase();
      window.dispatchEvent(new Event('haru-ready'));
      launchBuild(id, false);
    };
  });
  grid.querySelectorAll('.js-rollback').forEach(btn => {
    const id = btn.closest('.card').dataset.id;
    btn.onclick = () => confirmDialog('Restaurar versão anterior', 'Trocar os arquivos da build pela versão guardada?', async () => {
      const res = await api('/api/updates/rollback', { method: 'POST', body: { id } });
      toast(res.ok ? res.message : res.error, res.ok ? 'ok' : 'err');
      if (res.ok) { await loadBuilds(); await loadHome(); }
    });
  });
}

function canInstallAndPlay(build) {
  if (!build) return false;
  if (build.id === 'frankenstein' || build.id === 'clancy' || build.id === 'cnf') return true;
  const repo = String(build.repo || '').trim();
  const url = String(build.repoUrl || '').trim().replace(/\/$/, '');
  const rel = String(build.releasesUrl || '').trim().replace(/\/$/, '');
  if (/^[a-z0-9_.-]+\/[a-z0-9_.-]+$/i.test(repo)) return true;
  const hostPattern = /^https:\/\/(?:github\.com|git\.larpcity\.xyz|git\.victorybogdy\.com|git\.gtahub\.st|git\.leonida\.now|clearfieldswimming\.com|oceanport\.site|gitgud\.io|codeberg\.org)(?:\/[^/?#]+\/[^/?#]+|\/?$)/i;
  if (hostPattern.test(url) || hostPattern.test(rel)) return true;
  if (/^https:\/\/.+\.(?:zip|7z|rar|exe)(?:[?#].*)?$/i.test(url) || /^https:\/\/.+\.(?:zip|7z|rar|exe)(?:[?#].*)?$/i.test(rel)) return true;
  return false;
}

async function downloadBuildRelease(build) {
  return installFeaturedBuild(build, false);
}

async function installFeaturedBuild(build, autoPlay = false) {
  if (build.id === 'cnf') return installCnf();
  if (state.pendingBuild) { toast('Aguarde a instalação em andamento.', 'warn'); return; }
  state.pendingBuild = { id: build.id };
  try {
    const res = await api('/api/builds/release', { method: 'POST', body: { id: build.id, install: true } });
    if (!res.ok) { state.pendingBuild = null; toast(res.error || 'Não foi possível preparar a build.', 'warn'); return; }
    state.pendingBuild = Object.assign({}, build, { autoPlay: Boolean(autoPlay), version: res.version || '', repoUrl: res.repoUrl || build.repoUrl, archiveSha256: res.sha256 || '' });
    state.pendingJobId = (res.job && res.job.id) || '';
    state.pendingArchive = res.archive || '';
    toast('Baixando ' + (build.name || build.id) + ' ' + (res.version || '') + ' para instalar e vincular automaticamente.', 'ok');
    startPolling();
  } catch (e) {
    state.pendingBuild = null;
    toast('Falha ao buscar a release da build.', 'err');
  }
}

async function loadBenchmark() {
  const box = document.getElementById('benchmarkPanel');
  if (!box) return;
  try {
    const data = await api('/api/benchmark');
    const clancy = state.installedBuilds.find(build => build.id === 'clancy' && build.exeExists);
    box.innerHTML = `
      <p>${data.best ? 'Melhor desempenho medido: ' + esc(data.best.name) : 'São necessárias medições de duas builds para comparar.'}</p>
      ${data.active ? '<button class="primary-btn small" data-action="save">Salvar medição</button> <button class="ghost-btn small" data-action="discard">Descartar</button>'
        : clancy ? '<button class="primary-btn small" data-action="start">Testar Clancy Larp</button>'
        : '<p class="muted">Instale uma build com coleta de métricas integrada. A coleta está disponível para o Clancy Larp.</p>'}
      ${state.installedBuilds.some(build => build.exeExists) ? `<label>Build medida <select class="select" id="benchmarkImportBuild">${state.installedBuilds.filter(build => build.exeExists).map(build => `<option value="${esc(build.id)}">${esc(build.name)}</option>`).join('')}</select></label> <button class="ghost-btn small" data-action="import">Importar CSV de benchmark</button>` : ''}
      ${(data.runs || []).map(run => `<div class="spec-row"><span>${esc(run.name)} · ${esc(run.origin || 'Clancy')} · ${esc(new Date(run.at).toLocaleString('pt-BR'))}</span>
        <span>${esc(run.fps)} FPS médios · ${esc(run.fps99)} FPS no P99 · pico RAM ${esc(run.ramMb)} MB · pico VRAM ${esc(run.vramMb)} MB</span></div>`).join('')}`;
    box.querySelectorAll('[data-action]').forEach(button => {
      button.onclick = async () => {
        const action = button.dataset.action;
        if (action === 'import') {
          const id = document.getElementById('benchmarkImportBuild').value;
          const input = document.createElement('input');
          input.type = 'file';
          input.accept = '.csv,text/csv';
          input.onchange = async () => {
            const file = input.files[0];
            if (!file) return;
            if (file.size > 4000000) { toast('O limite do CSV é de 4 MB.', 'warn'); return; }
            try {
              const result = await api('/api/benchmark/import', { method: 'POST', body: { id, csv: await file.text() } });
              if (!result.ok) toast(result.error, 'warn');
              else await loadBenchmark();
            } catch { toast('Não foi possível importar a medição.', 'err'); }
          };
          input.click();
          return;
        }
        box.querySelectorAll('button').forEach(b => b.disabled = true);
        try {
          const result = await api(action === 'start' ? '/api/benchmark/start' : '/api/benchmark/finish', {
            method: 'POST', body: action === 'start' ? { id: 'clancy' } : { discard: action === 'discard' }
          });
          if (!result.ok) toast(result.error, 'warn');
        } catch {
          toast('Não foi possível concluir a operação do benchmark.', 'err');
        } finally {
          await loadBenchmark();
        }
      };
    });
  } catch {
    box.textContent = 'Benchmark indisponível.';
  }
}

async function installBuild(build) {
  if (state.pendingBuild) { toast('Aguarde a instalação em andamento.', 'warn'); return; }
  const directPkg = [build.releasesUrl, build.repoUrl].find(u => typeof u === 'string' && /\.(?:zip|7z|rar|exe)(?:[?#].*)?$/i.test(u));
  if (!directPkg) {
    const extUrl = build.releasesUrl || build.repoUrl || '';
    if (!extUrl) { toast('Esse build não tem link disponível.', 'warn'); return; }
    toast('Este port não publica release direta. Abrindo página oficial...', 'ok');
    window.open(extUrl, '_blank');
    return;
  }

  const extMatch = directPkg.match(/\.(zip|7z|rar|exe)(?:[?#].*)?$/i);
  const ext = extMatch ? extMatch[1].toLowerCase() : 'zip';
  const dest = 'cache/build-' + build.id + '.' + ext;
  const res = await api('/api/downloads/start', {
    method: 'POST',
    body: { label: build.name + ' (' + (build.version || 'build') + ')', url: directPkg, dest: dest, kind: 'build' }
  });

  if (!res.ok) { toast(res.error || 'Falha ao iniciar o download.', 'err'); return; }
  toast('Download do build ' + build.name + ' iniciado.', 'ok');
  state.pendingBuild = build;
  state.pendingJobId = (res.job && res.job.id) || '';
  state.pendingArchive = dest;
  startPolling();
}

async function launchBuild(buildId, online) {
  if (warmRunning || warmBusy) return;
  if (!buildId) { toast('Selecione um build instalado primeiro.', 'warn'); return; }
  if (launchBuild.pending) return;
  launchBuild.pending = true;
  const play = document.getElementById('btnPlay'), previous = play.innerHTML;
  play.disabled = true;
  play.textContent = isPt() ? 'Preparando…' : 'Preparing…';
  let res;
  try { res = await api('/api/launch', { method: 'POST', body: { buildId, online: !!online } }); }
  catch (e) { toast(e.message, 'err'); return; }
  finally { launchBuild.pending = false; play.innerHTML = previous; play.disabled = warmRunning; window.dispatchEvent(new Event('haru-ready')); }
  if (!res.ok) toast(res.error || 'Nao foi possivel iniciar o jogo.', 'err');
  else {
    toast('Jogo iniciado · saves e configurações vinculados em tempo real.', 'ok');
    refreshGameConsole();
    setTimeout(pollLiveSync, 700);
  }
}

let readinessRequest = 0;
async function refreshReadiness() {
  const id = currentPlayableBuild();
  const line = document.getElementById('gameReadiness');
  const request = ++readinessRequest;
  if (!id) {
    state.gameFolderValid = null;
    if (line) line.textContent = '';
    updatePlayButtons();
    renderHeroNote();
    return;
  }
  try {
    const data = await api('/api/launch/readiness?id=' + encodeURIComponent(id));
    if (request !== readinessRequest) return;
    state.gameFolderValid = !!data.game;
    const checks = [
      data.game ? 'Arquivos do jogo encontrados' : 'Arquivos do jogo ausentes',
      data.build ? 'Executável encontrado' : 'Executável ausente'
    ];
    if (data.clancy) checks.push(data.directX ? 'DirectX Agility instalado' : 'DirectX Agility ausente');
    if (line) line.textContent = [!data.game && checks[0], !data.build && checks[1], data.clancy && !data.directX && checks[2]].filter(Boolean).join(' · ');
    updatePlayButtons();
    renderHeroNote();
  } catch {
    if (request === readinessRequest && line) line.textContent = 'Diagnóstico indisponível.';
  }
}
document.getElementById('homeBuilds').addEventListener('click', () => setTimeout(refreshReadiness, 0));

async function refreshGameConsole() {
  const panel = document.getElementById('gameConsole');
  if (document.hidden || !panel || !panel.open) return;
  try {
    const data = await api('/api/launch/console');
    const output = document.getElementById('gameConsoleOutput');
    document.getElementById('gameConsoleTitle').textContent = data.build ? 'Console do jogo · ' + data.build : 'Console do jogo';
    const text = (data.lines || []).join('\n') || 'Aguardando o jogo.';
    if (output.textContent === text) return;
    const follow = output.scrollHeight - output.scrollTop - output.clientHeight < 24;
    output.textContent = text;
    if (follow) output.scrollTop = output.scrollHeight;
  } catch {}
}

document.getElementById('gameConsole').addEventListener('toggle', refreshGameConsole);
setInterval(refreshGameConsole, 1000);

/* ------------------------------ markdown ------------------------------ */

function mdToHtml(md) {
  if (!md) return '';
  const escMd = (s) => String(s)
    .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

  const blocks = [];
  md = String(md).replace(/```([\s\S]*?)```/g, (m, code) => {
    blocks.push('<pre><code>' + escMd(code.trim()) + '</code></pre>');
    return '\x00BLOCK' + (blocks.length - 1) + '\x00';
  });

  let html = escMd(md);
  html = html.replace(/!\[([^\]]*)\]\(([^)\s]+)[^)]*\)/g, (m, alt, src) =>
    '<img src="' + src + '" alt="' + alt + '" loading="lazy" />');
  html = html.replace(/\[([^\]]+)\]\(([^)\s]+)[^)]*\)/g, (m, text, href) =>
    '<a href="' + href + '" target="_blank" rel="noreferrer">' + text + '</a>');
  html = html.replace(/`([^`]+)`/g, '<code>$1</code>');
  html = html.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
  html = html.replace(/(^|[^*])\*([^*\n]+)\*/g, '$1<em>$2</em>');
  html = html.replace(/^### (.*)$/gm, '<h3>$1</h3>');
  html = html.replace(/^## (.*)$/gm, '<h2>$1</h2>');
  html = html.replace(/^# (.*)$/gm, '<h1>$1</h1>');
  html = html.replace(/^&gt; (.*)$/gm, '<blockquote>$1</blockquote>');
  html = html.replace(/(^|\n)([-*]) (.*)/g, (m, p, mark, text) => p + '<li>' + text + '</li>');
  html = html.replace(/(<li>[\s\S]*?<\/li>)(?!\s*<li>)/g, '$1</ul>');
  html = html.replace(/(<ul>)/g, '<ul>');

  html = html.split(/\n{2,}/).map(part => {
    const t = part.trim();
    if (!t) return '';
    if (/^<(h\d|ul|ol|li|pre|blockquote|img)/.test(t)) return t;
    return '<p>' + t.replace(/\n/g, '<br />') + '</p>';
  }).join('\n');

  html = html.replace(/\x00BLOCK(\d+)\x00/g, (m, i) => blocks[Number(i)]);
  return html;
}

/* ------------------------------ mods (PortWatch VI 1-click + Rich Installed Manager) ------------------------------ */

let modRequest = 0, modSeen = null, lastModCheck = 0, modLoading = false, modRetry = false;
function modIds(m) {
  if (!m) return ['pw:'];
  if (m.source === 'sixmods') return ['gm:' + m.sixmodsId];
  if (m.source === 'viex') return ['vx:' + (m.viexSlug || m.id)];
  return ['pw:' + m.id];
}
function unseen(m) { return !!modSeen && !modIds(m).some(id => modSeen.has(id)); }

async function remember(ids) {
  if (!ids.length) return;
  const result = await api('/api/mods/seen', { method: 'POST', body: { ids } });
  if (!Array.isArray(result.ids)) throw Error('mods-seen.json');
  result.ids.forEach(id => modSeen.add(id));
}

function newsBadge() {
  const n = state.mods.filter(unseen).length;
  const badge = document.getElementById('newModCount');
  badge.hidden = !n; badge.textContent = n || '';
  document.getElementById('modNews').hidden = !n;
  document.getElementById('showNewMods').textContent = tr('View new mods', 'Ver novidades') + ' · ' + n;
}

async function markSeen(mods) {
  try {
    const ids = mods.flatMap(modIds);
    if (!ids.length) {
      newsBadge();
      renderMods();
      return;
    }
    await remember(ids);
    newsBadge();
    if (!state.mods.some(unseen) && document.getElementById('modFilterState').value === 'unseen') {
      document.getElementById('modFilterState').value = '';
    }
    renderMods();
  } catch (e) { toast(e.message, 'err'); }
}

function setModSourceFilter(val) {
  const sel = document.getElementById('modFilterSource');
  if (sel) sel.value = val;
  document.querySelectorAll('#modSourcePills .source-pill').forEach(btn => {
    btn.classList.toggle('active', btn.getAttribute('data-source') === val);
  });
}

document.querySelectorAll('#modSourcePills .source-pill').forEach(btn => {
  btn.onclick = () => {
    setModSourceFilter(btn.getAttribute('data-source') || '');
    renderMods();
  };
});

document.getElementById('modFilterSource')?.addEventListener('change', (e) => {
  setModSourceFilter(e.target.value || '');
});

document.getElementById('btnGoInstalledMods')?.addEventListener('click', () => {
  document.querySelector('.tab[data-view="installed-mods"]')?.click();
});

document.getElementById('showNewMods').onclick = () => {
  for (const id of ['modFilterSearch', 'modFilterCategory', 'modFilterCompatibility', 'modFeature']) {
    const node = document.getElementById(id);
    if (node) node.value = '';
  }
  setModSourceFilter('');
  document.getElementById('modFilterState').value = 'unseen';
  document.getElementById('modFilterSort').value = 'new';
  renderMods();
};
document.getElementById('seenMods').onclick = () => markSeen(state.mods.filter(unseen));

function checkModNews() {
  if (document.hidden || state.liveSync?.isPlaying) return;
  if (!modLoading && Date.now() - lastModCheck >= (modRetry ? 5 : 30) * 60000) loadMods(true);
}
setTimeout(checkModNews, 8000);
setInterval(checkModNews, 180000);
window.addEventListener('focus', checkModNews);
document.getElementById('launcherLanguage').addEventListener('change', () => setTimeout(newsBadge, 0));

async function loadMods(force = false) {
  const request = ++modRequest;
  modLoading = true;
  if (!modSeen) {
    try {
      const saved = await api('/api/mods/seen');
      if (request !== modRequest) return;
      modSeen = new Set(saved.ids || []);
    } catch (e) { modRetry = true; modLoading = false; lastModCheck = Date.now(); toast(e.message, 'err'); return; }
  }
  const info = document.getElementById('modSources');
  info.textContent = tr('Loading GTA6-Mods.fr, VIEX & PortWatch VI catalogs…', 'Consultando catálogos GTA6-Mods.fr, VIEX e PortWatch VI…');
  const grid = document.getElementById('modGrid');
  if (!state.mods.length) grid.classList.add('loading');
  try {
    const refreshQ = force === true ? '?refresh=1' : '';
    const [data, smData, vxData] = await Promise.all([
      api('/api/mods' + refreshQ).catch(() => ({ catalog: [] })),
      api('/api/sixmods/catalog' + refreshQ).catch(() => ({ catalog: [] })),
      api('/api/viex/catalog' + refreshQ).catch(() => ({ catalog: [] }))
    ]);
    if (request !== modRequest) return;
    const pw = (data.catalog || []).map(m => Object.assign({}, m, { source: 'pw' }));
    const gm = (smData.catalog || []).map(m => Object.assign({}, m, { source: 'sixmods', siteUrl: localizeSixModsUrl(m.siteUrl) }));
    const vx = (vxData.catalog || []).map(m => Object.assign({}, m, { source: 'viex' }));
    state.multiplayer = data.multiplayer || [];
    const local = await api('/api/local-mods').catch(() => ({ mods: [] }));
    if (request !== modRequest) return;
    state.localMods = local.mods || [];
    state.Workspace = local;
    state.installedMods = state.localMods.filter(m => m.origin === 'catalogo');
    updatePlayButtons();

    const initial = [];
    if (pw.length && ![...modSeen].some(id => id.startsWith('pw:'))) {
      initial.push(...pw.map(m => 'pw:' + m.id));
    }
    if (gm.length && ![...modSeen].some(id => id.startsWith('gm:'))) {
      initial.push(...gm.map(m => 'gm:' + m.sixmodsId));
    }
    if (vx.length && ![...modSeen].some(id => id.startsWith('vx:'))) {
      initial.push(...vx.map(m => 'vx:' + (m.viexSlug || m.id)));
    }
    await remember([...new Set(initial)]);
    if (request !== modRequest) return;

    state.mods = gm.concat(vx, pw);
    const pSm = document.getElementById('pillCountSixmods');
    const pVx = document.getElementById('pillCountViex');
    const pPw = document.getElementById('pillCountPw');
    const pAll = document.getElementById('pillCountAll');
    if (pSm) pSm.textContent = gm.length ? `(${gm.length})` : '';
    if (pVx) pVx.textContent = vx.length ? `(${vx.length})` : '';
    if (pPw) pPw.textContent = pw.length ? `(${pw.length})` : '';
    if (pAll) pAll.textContent = state.mods.length ? `(${state.mods.length})` : '';
    modRetry = (data.offline && smData.offline && vxData.offline) || !state.mods.length;
    info.textContent = 'GTA6-Mods.fr (' + gm.length + ') · VIEX (' + vx.length + ') · PortWatch VI (' + pw.length + ')' +
      (modRetry ? ' (offline)' : '') + ' · ' + new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    newsBadge();
    populateModCategories();
    renderLocalMods();
    if (document.getElementById('view-mods').classList.contains('active')) renderMods();
  } catch (e) {
    modRetry = true;
    info.textContent = tr('Mod check failed. Retrying in 5 min.', 'Falha ao consultar os mods. Nova tentativa em 5 min.');
  } finally {
    if (request === modRequest) { modLoading = false; lastModCheck = Date.now(); grid.classList.remove('loading'); }
  }
}

function modCategoryLabel(value) {
  const labels = {
    menus: 'Menus', multiplayer: 'Multijogador', graphics: 'Gráficos', graphiques: 'Gráficos',
    launchers: 'Launchers', hooks: 'Hooks', fun: 'Diversão', local: 'Local', other: 'Outros',
    scripts: 'Scripts', vehicules: 'Veículos', armes: 'Armas', joueur: 'Jogador',
    maps: 'Mapas', outils: 'Ferramentas', peintures: 'Pinturas', divers: 'Diversos'
  };
  const key = String(value || '').trim().toLowerCase();
  return labels[key] || key.replace(/[-_]+/g, ' ').replace(/\b\w/g, letter => letter.toUpperCase()) || 'Outros';
}

function populateModCategories() {
  const select = document.getElementById('modFilterCategory');
  const selected = select.value;
  const categories = Array.from(new Set((state.mods || [])
    .flatMap(mod => [mod.category, ...(mod.also || [])].filter(c => typeof c === "string").map(c => c.trim().toLowerCase()))
    .filter(Boolean))).sort((a, b) => modCategoryLabel(a).localeCompare(modCategoryLabel(b), 'pt-BR'));
  select.innerHTML = '<option value="">Todas as categorias</option>' + categories
    .map(category => `<option value="${esc(category)}">${esc(modCategoryLabel(category))}</option>`).join('');
  if (categories.includes(selected)) select.value = selected;
}

function normalizeModSearch(value) {
  return String(value || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
}

function modImageSources(mod, iconOnly) {
  const repo = String(mod.repo || '').replace(/^https?:\/\/(www\.)?github\.com\//i, '').replace(/\.git$/i, '');
  const owner = repo.split('/')[0];
  const ownerAvatar = owner ? `https://github.com/${encodeURIComponent(owner)}.png?size=480` : '';
  const sources = iconOnly
    ? [mod.icon, mod.avatar, ownerAvatar]
    : [mod.banner, mod.icon, mod.avatar, ownerAvatar];
  return sources.map(source => String(source || '').trim()).filter((source, index, all) =>
    source && all.indexOf(source) === index);
}

function modCategoryHue(category) {
  const value = String(category || 'other').toLowerCase();
  let hash = 0;
  for (let i = 0; i < value.length; i++) hash = ((hash << 5) - hash + value.charCodeAt(i)) | 0;
  return Math.abs(hash) % 360;
}

function modImageMarkup(mod, variant) {
  const sources = modImageSources(mod, variant === 'icon');
  const category = String(mod.category || 'other').toLowerCase().replace(/[^a-z0-9-]/g, '') || 'other';
  const label = modCategoryLabel(mod.category);
  const hue = modCategoryHue(mod.category);
  const artClass = variant === 'icon' ? 'mod-art-icon' : (variant === 'detail' ? 'mod-art-detail' : 'mod-art-card');
  if (!sources.length) return `<div class="mod-art-placeholder ${artClass} cat-${esc(category)}" style="--art-hue:${hue}"><b>${esc(label)}</b><span>Imagem indisponível</span></div>`;
  return `<img class="mod-art-image ${artClass}" referrerpolicy="no-referrer" src="${esc(sources[0])}" data-mod-fallbacks="${esc(JSON.stringify(sources.slice(1)))}" data-mod-category="${esc(category)}" data-mod-label="${esc(label)}" data-mod-hue="${hue}" alt="Arte de ${esc(mod.name || 'mod')}" loading="lazy" />`;
}

function wireModImages(root) {
  root.querySelectorAll('[data-mod-fallbacks]').forEach(img => {
    img.onerror = () => {
      let fallbacks = [];
      try { fallbacks = JSON.parse(img.getAttribute('data-mod-fallbacks') || '[]'); } catch (_) {}
      const next = fallbacks.shift();
      if (next) {
        img.setAttribute('data-mod-fallbacks', JSON.stringify(fallbacks));
        img.src = next;
        return;
      }
      const placeholder = document.createElement('div');
      placeholder.className = `mod-art-placeholder ${img.classList.contains('mod-art-icon') ? 'mod-art-icon' : (img.classList.contains('mod-art-detail') ? 'mod-art-detail' : 'mod-art-card')} cat-${img.getAttribute('data-mod-category') || 'other'}`;
      placeholder.style.setProperty('--art-hue', img.getAttribute('data-mod-hue') || '285');
      placeholder.innerHTML = `<b>${esc(img.getAttribute('data-mod-label') || 'Mods')}</b><span>Imagem indisponível</span>`;
      img.replaceWith(placeholder);
    };
  });
}

async function toggleAnyMod(id, nextEnabled) {
  const res = await api('/api/local-mods/toggle', { method: 'POST', body: { id, enabled: nextEnabled } });
  toast(res.ok ? (res.message || (nextEnabled ? 'Mod ativado.' : 'Mod desativado.')) : (res.error || 'Falha ao alternar mod.'), res.ok ? 'ok' : 'err');
  await loadLocalMods();
  renderHeroShowcase();
  if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
}

function renderMods() {
  const grid = document.getElementById('modGrid');
  const srcFilter = document.getElementById('modFilterSource') ? document.getElementById('modFilterSource').value : '';
  const cat = document.getElementById('modFilterCategory').value;
  const stateFilter = document.getElementById('modFilterState').value;
  const search = normalizeModSearch(document.getElementById('modFilterSearch').value);
  const compatibilityFilter = document.getElementById('modFilterCompatibility').value;
  const sort = document.getElementById('modFilterSort').value;
  const allInstalledMap = new Map((state.localMods || []).map(m => [String(m.id).toLowerCase(), m]));
  const selectedBuild = (state.installedBuilds || []).find(build => build.id === state.selectedBuild);

  let list = state.mods.slice();
  if (srcFilter) list = list.filter(m => m.source === srcFilter);
  if (cat) list = list.filter(m => [m.category, ...(m.also || [])].some(c => String(c).trim().toLowerCase() === cat));
  const feature = document.getElementById('modFeature').value;
  if (feature === 'release') list = list.filter(m => m.hasRelease);
  if (feature === 'active') list = list.filter(m => m.pushedAt && !m.stale);
  if (feature === 'image') list = list.filter(m => m.hasImage);
  if (feature === 'dev') list = list.filter(m => m.devs?.length);

  const time = m => {
    const raw = sort === 'new' ? m.listedAt : m.modifiedAt || m.pushedAt;
    return typeof raw === 'number' ? raw : Date.parse(raw) || 0;
  };
  if (stateFilter === 'unseen') list = list.filter(unseen);
  if (stateFilter === 'installed') list = list.filter(m => allInstalledMap.has(String(m.id).toLowerCase()));
  if (stateFilter === 'available') list = list.filter(m => !allInstalledMap.has(String(m.id).toLowerCase()));
  if (search) list = list.filter(mod => normalizeModSearch([
    mod.name, mod.repo, mod.author, mod.summary, mod.description,
    ...(Array.isArray(mod.devs) ? mod.devs : []).map(dev => dev.name)
  ].filter(Boolean).join(' ')).includes(search));

  if (compatibilityFilter === 'selected') {
    if (!selectedBuild) list = [];
    else {
      const aliases = [selectedBuild.id, selectedBuild.name].map(normalizeModSearch).filter(Boolean);
      list = list.filter(mod => (Array.isArray(mod.works) ? mod.works : []).some(work => Number(work.yes) > 0 &&
        [work.build, work.name].map(normalizeModSearch).some(value => value && aliases.includes(value))));
    }
  }
  if (sort === 'name') {
    list.sort((a, b) => String(a.name || '').localeCompare(String(b.name || ''), 'pt-BR'));
  } else {
    const trending = (a, b) => {
      const aTime = Date.parse(a.modifiedAt || a.listedAt || a.pushedAt || '') || 0;
      const bTime = Date.parse(b.modifiedAt || b.listedAt || b.pushedAt || '') || 0;
      if (srcFilter === 'sixmods' || (a.source === 'sixmods' && b.source === 'sixmods')) return bTime - aTime;
      const srcDiff = (b.source === 'sixmods' ? 1 : 0) - (a.source === 'sixmods' ? 1 : 0);
      if (!srcFilter && srcDiff !== 0) return srcDiff;
      return Number(!!a.stale) - Number(!!b.stale) || (b.trending || 0) - (a.trending || 0) || (b.likes || 0) - (a.likes || 0) || (b.stars || 0) - (a.stars || 0);
    };
    if (sort === 'new' || sort === 'updated') list.sort((a, b) => time(b) - time(a));
    else if (sort === 'likes' || sort === 'stars') list.sort((a, b) => (b[sort] || 0) - (a[sort] || 0) || trending(a, b));
    else list.sort(trending);
  }

  const spotlight = document.getElementById('modSpotlight');
  const showSpotlight = spotlight && srcFilter !== 'pw' && srcFilter !== 'viex' && !search && !cat && !stateFilter && !compatibilityFilter && !feature && sort === 'popular';
  const spotlightMods = showSpotlight
    ? state.mods.filter(m => m.source === 'sixmods' && m.hasImage).slice(0, 3)
    : [];
  const spotlightIds = new Set(spotlightMods.map(m => m.id));
  if (spotlight) {
    if (spotlightMods.length >= 2) {
      spotlight.hidden = false;
      spotlight.innerHTML = `
        <div class="spotlight-head">
          <div>
            <span class="eyebrow">GTA6-MODS.FR · PRINCIPAL</span>
            <h3>Destaques recentes para instalar</h3>
          </div>
          <span class="badge ok">${spotlightMods.length} em destaque</span>
        </div>
        <div class="spotlight-grid">
          ${spotlightMods.map(mod => {
            const inst = allInstalledMap.get(String(mod.id).toLowerCase());
            const isInst = !!inst;
            return `
            <article class="spotlight-card js-modcard" data-id="${esc(mod.id)}">
              <div class="spotlight-media">
                ${modImageMarkup(mod, 'card')}
                <span class="card-source-overlay is-sixmods">GTA6-Mods.fr · Destaque</span>
              </div>
              <div class="spotlight-body">
                <div class="spotlight-title">${esc(mod.name)}</div>
                <div class="card-author">${esc(mod.author || 'GTA6-Mods.fr')} · ${esc(modCategoryLabel(mod.category))}${mod.subCategory ? ' · ' + esc(mod.subCategory) : ''}</div>
                <div class="card-actions">
                  ${isInst
                    ? `<button class="ghost-btn small js-toggle" data-id="${esc(mod.id)}" data-current="${inst.enabled !== false ? '1' : '0'}">${inst.enabled !== false ? 'Desativar' : 'Ativar'}</button>`
                    : `<button class="primary-btn small js-modinstall" data-id="${esc(mod.id)}">Baixar e instalar</button>`}
                  <button class="ghost-btn small js-details" data-id="${esc(mod.id)}">Detalhes</button>
                </div>
              </div>
            </article>`;
          }).join('')}
        </div>`;
      wireModImages(spotlight);
      spotlight.querySelectorAll('.js-details').forEach(btn => {
        btn.onclick = (e) => { e.stopPropagation(); openModDetail(btn.getAttribute('data-id')); };
      });
      spotlight.querySelectorAll('.js-modcard').forEach(card => {
        card.onclick = e => { if (!e.target.closest('a,button,details')) openModDetail(card.getAttribute('data-id')); };
      });
      spotlight.querySelectorAll('.js-modinstall').forEach(btn => {
        btn.onclick = async (e) => {
          e.stopPropagation();
          const id = btn.getAttribute('data-id');
          const modObj = state.mods.find(m => m.id === id);
          if (!modObj) return;
          btn.disabled = true;
          const res = await api('/api/sixmods/install', {
            method: 'POST',
            body: { id: modObj.sixmodsId, name: modObj.name, url: modObj.siteUrl }
          });
          toast(res.ok ? (res.message || 'Abrindo página do GTA6-Mods.fr...') : (res.error || 'Falha ao abrir instalador.'), res.ok ? 'ok' : 'err');
          btn.disabled = false;
          if (res.ok) startPolling();
        };
      });
      spotlight.querySelectorAll('.js-toggle').forEach(btn => {
        btn.onclick = async (e) => {
          e.stopPropagation();
          btn.disabled = true;
          await toggleAnyMod(btn.getAttribute('data-id'), btn.getAttribute('data-current') !== '1');
        };
      });
    } else {
      spotlight.hidden = true;
      spotlight.innerHTML = '';
    }
  }
  const gridList = spotlightIds.size ? list.filter(m => !spotlightIds.has(m.id)) : list;

  if (!list.length) {
    grid.innerHTML = compatibilityFilter === 'selected' && !selectedBuild
      ? '<div class="empty-state">Selecione uma build instalada na aba Início para filtrar compatibilidade.</div>'
      : '<div class="empty-state">Nenhum mod encontrado com esses filtros.</div>';
    return;
  }

  grid.innerHTML = gridList.map(mod => {
    const instRecord = allInstalledMap.get(String(mod.id).toLowerCase());
    const isInstalled = !!instRecord;
    const isEnabled = instRecord ? instRecord.enabled !== false : false;
    const pt = isPt();
    const isSix = mod.source === 'sixmods';
    const isViex = mod.source === 'viex';
    const dateLabel = sort === 'new' ? (pt ? 'Adicionado' : 'Listed') : mod.modifiedAt ? (pt ? 'Página atualizada' : 'Page updated') : (pt ? 'Último envio' : 'Last push');
    const badges = [
      unseen(mod) ? `<span class="badge ok">${pt ? 'Novo' : 'New'}</span>` : '',
      ['new', 'updated'].includes(sort) ? `<span class="badge">${time(mod) ? dateLabel + ' · ' + new Date(time(mod)).toLocaleString(pt ? 'pt-BR' : 'en-US', { dateStyle: 'short', timeStyle: 'short' }) : (pt ? 'Sem data' : 'Date unavailable')}</span>` : '',
      `<span class="badge pink">${esc(modCategoryLabel(mod.category))}</span>`,
      mod.subCategory ? `<span class="badge">${esc(mod.subCategory)}</span>` : '',
      isViex && mod.compatibility === 'verified' ? `<span class="badge ok">✓ ${pt ? 'Verificado' : 'Verified'}</span>` : '',
      isViex && mod.downloads > 0 ? `<span class="badge">⬇ ${mod.downloads}</span>` : '',
      mod.stars ? `<span class="badge">★ ${mod.stars}</span>` : '',
      !isViex && mod.likes ? `<span class="badge">${mod.likes} ${pt ? 'curtidas' : 'likes'}</span>` : '',
      (mod.works || []).length ? `<span class="badge ok">${mod.works.length} port(s) testado(s)</span>` : ''
    ].join('');
    const rawDesc = String(mod.summary || mod.description || '').trim();
    const sourceBadge = isSix ? 'GTA6-Mods.fr' : (isViex ? 'VIEX' : 'PortWatch VI');
    const subAuthor = isSix ? (mod.author || 'GTA6-Mods.fr') : (isViex ? (mod.author || 'VIEX') : (mod.repo || ''));
    return `
    <div class="card js-modcard" data-id="${esc(mod.id)}" style="cursor:pointer">
      <div class="mod-card-media">
        ${modImageMarkup(mod, 'card')}
        <span class="card-source-overlay ${isSix ? 'is-sixmods' : (isViex ? 'is-viex' : '')}">${esc(sourceBadge)}</span>
      </div>
      <div class="card-head">
        <div>
          <div class="card-title">${esc(mod.name)}</div>
          <div class="card-author">${esc(subAuthor)}</div>
        </div>
        ${isInstalled ? `<span class="badge ${isEnabled ? 'ok' : 'dim'}">${isEnabled ? 'ativo' : 'desativado'}</span>` : ''}
      </div>
      <div class="chip-row">${badges}</div>
      ${rawDesc ? `<details class="sourceNotes"><summary>Descrição original do mod</summary><p class="card-desc">${esc(rawDesc.slice(0, 240))}</p></details>` : ''}
      <div class="card-actions">
        ${isInstalled
          ? `<button class="ghost-btn small js-toggle" data-id="${esc(mod.id)}" data-current="${isEnabled ? '1' : '0'}">${isEnabled ? 'Desativar' : 'Ativar'}</button>
             <button class="ghost-btn small danger js-remove" data-id="${esc(mod.id)}">Remover</button>`
          : `<button class="primary-btn small js-modinstall" data-id="${esc(mod.id)}">${isSix ? 'Baixar e instalar' : 'Baixar e ativar'}</button>`}
        <button class="ghost-btn small js-details" data-id="${esc(mod.id)}">Detalhes</button>
      </div>
    </div>`;
  }).join('');

  wireModImages(grid);

  grid.querySelectorAll('.js-details').forEach(btn => {
    btn.onclick = (e) => { e.stopPropagation(); openModDetail(btn.getAttribute('data-id')); };
  });
  grid.querySelectorAll('.js-modcard').forEach(card => {
    card.onclick = e => { if (!e.target.closest('a,button,details')) openModDetail(card.getAttribute('data-id')); };
  });
  grid.querySelectorAll('.js-modinstall').forEach(btn => {
    btn.onclick = async (e) => {
      e.stopPropagation();
      const id = btn.getAttribute('data-id');
      const modObj = state.mods.find(m => m.id === id);
      if (modObj && modObj.source === 'sixmods') {
        btn.disabled = true;
        const res = await api('/api/sixmods/install', {
          method: 'POST',
          body: { id: modObj.sixmodsId, name: modObj.name, url: modObj.siteUrl }
        });
        toast(res.ok ? (res.message || 'Abrindo página do GTA6-Mods.fr...') : (res.error || 'Falha ao abrir instalador.'), res.ok ? 'ok' : 'err');
        btn.disabled = false;
        if (res.ok) startPolling();
        return;
      }
      btn.disabled = true;
      const res = await api('/api/mods/install', { method: 'POST', body: { id: id, targetBuild: state.targetBuild } });
      if (!res.ok && res.openUrl) {
        window.open(res.openUrl, '_blank');
        toast(res.error || tr('Opening official mod page…', 'Abrindo página oficial do mod…'), 'warn');
        btn.disabled = false;
        return;
      }
      toast(res.ok ? (res.message || 'Baixando e instalando mod automaticamente...') : (res.error || 'Falha ao instalar.'), res.ok ? 'ok' : 'err');
      if (res.ok) startPolling();
      setTimeout(() => { loadMods(); loadLocalMods(); }, 1500);
    };
  });
  grid.querySelectorAll('.js-toggle').forEach(btn => {
    btn.onclick = async (e) => {
      e.stopPropagation();
      btn.disabled = true;
      const id = btn.getAttribute('data-id');
      const nextEnabled = btn.getAttribute('data-current') !== '1';
      await toggleAnyMod(id, nextEnabled);
    };
  });
  grid.querySelectorAll('.js-remove').forEach(btn => {
    btn.onclick = (e) => {
      e.stopPropagation();
      const id = btn.getAttribute('data-id');
      const mObj = (state.mods || []).find(m => String(m.id).toLowerCase() === String(id).toLowerCase()) ||
        (state.localMods || []).find(m => String(m.id).toLowerCase() === String(id).toLowerCase());
      removeModWithProgress(id, mObj ? mObj.name : id);
    };
  });
}

/* ------------------------------ detalhe do mod ------------------------------ */

let currentMod = null;

function openModDetail(id) {
  const mod = state.mods.find(m => m.id === id);
  if (!mod) return;
  currentMod = mod;
  if (unseen(mod)) markSeen([mod]);

  const isInstalled = (state.localMods || []).some(m => String(m.id).toLowerCase() === String(mod.id).toLowerCase());
  const gallery = mod.gallery || [];
  const devs = (mod.devs || []).filter(d => d.comment || d.name);
  const works = mod.works || [];

  const detail = document.getElementById('modDetail');
  const isSixMods = mod.source === 'sixmods';
  const isViexMod = mod.source === 'viex';
  const srcName = isSixMods ? 'GTA6-Mods.fr' : (isViexMod ? 'VIEX' : 'PortWatch VI');
  detail.innerHTML = `
    ${modImageMarkup(mod, 'detail')}
    <div class="mod-head">
      ${modImageMarkup(mod, 'icon')}
      <div>
        <h3>${esc(mod.name)}</h3>
        <div class="mod-repo">${esc((isSixMods || isViexMod) ? (mod.author || srcName) : (mod.repo || ''))} · ${esc(modCategoryLabel(mod.category))} ${mod.licence ? '· ' + esc(mod.licence) : ''} · ${srcName}</div>
      </div>
    </div>
    ${isSixMods ? '<div id="sixmodsExtraMeta" class="chip-row" style="margin-bottom:10px"><span class="badge">Carregando metadados do GTA6-Mods.fr…</span></div>' : ''}
    <details class="sourceNotes" open><summary>${isSixMods ? 'Instruções e notas do mod' : 'Descrição original do mod'}</summary><p class="mod-summary" id="modDetailSummary">${esc(mod.summary || mod.description || (isSixMods ? 'Carregando detalhes do GTA6-Mods.fr…' : ''))}</p></details>
    ${works.length ? `<div class="chip-row" style="margin-bottom:10px">${works.map(w =>
      `<span class="badge ${w.yes > 0 ? 'ok' : 'warn'}">${esc(w.name || w.build)}: ${w.yes}✓ / ${w.n || 0}✗</span>`).join('')}</div>` : ''}
    ${gallery.length ? `<div class="mod-gallery">${gallery.map(g =>
      `<img src="${esc(g.src)}" alt="${esc(g.caption || '')}" title="${esc(g.caption || '')}" loading="lazy" />`).join('')}</div>` : ''}
    <div class="mod-body">${mdToHtml(mod.body || mod.description || '')}</div>
    ${devs.length ? `<div class="mod-devs">${devs.map(d =>
      `<div class="mod-dev">${d.avatar ? `<img src="${esc(d.avatar)}" alt="" />` : ''}<div><b>${esc(d.name || 'Mod Dev')}</b><br />${esc(d.comment || '')}</div></div>`).join('')}</div>` : ''}
  `;
  wireModImages(detail);

  if (isSixMods && mod.sixmodsId) {
    api('/api/sixmods/mod?id=' + encodeURIComponent(mod.sixmodsId)).then(res => {
      if (!currentMod || currentMod.id !== mod.id) return;
      const d = (res && res.mod) || {};
      const extra = document.getElementById('sixmodsExtraMeta');
      if (extra) {
        const sizeMb = d.file_size ? (Number(d.file_size) / (1024 * 1024)).toFixed(2) + ' MB' : '';
        const badges = [
          d.version ? `<span class="badge ok">v${esc(d.version)}</span>` : '',
          d.loader ? `<span class="badge pink">Loader: ${esc(String(d.loader).toUpperCase())}</span>` : '',
          d.file_name ? `<span class="badge">${esc(d.file_name)}${sizeMb ? ' (' + esc(sizeMb) + ')' : ''}</span>` : '',
          d.source ? `<span class="badge">${esc(d.source === 'site' ? 'Hospedado no site' : d.source)}</span>` : ''
        ].filter(Boolean).join('');
        extra.innerHTML = badges || '<span class="badge">Detalhes carregados</span>';
      }
      const sumEl = document.getElementById('modDetailSummary');
      if (sumEl && d.install_text) sumEl.textContent = d.install_text;
      if (d.url && /^https?:\/\//i.test(d.url)) {
        currentMod.siteUrl = d.url;
        mod.siteUrl = d.url;
        document.getElementById('modSite').hidden = false;
      }
    }).catch(() => {});
  }

  document.getElementById('modRepo').hidden = !mod.repoUrl;
  document.getElementById('modSite').hidden = !mod.siteUrl;
  document.getElementById('modInstall').textContent = isInstalled ? 'Instalado' : (isSixMods ? 'Baixar e instalar (GTA6-Mods.fr)' : 'Baixar e ativar');
  document.getElementById('modInstall').disabled = isInstalled;
  document.getElementById('modBackdrop').classList.remove('hidden');
}

document.getElementById('modClose').onclick = () => document.getElementById('modBackdrop').classList.add('hidden');
document.getElementById('modBackdrop').onclick = (e) => {
  if (e.target.id === 'modBackdrop') document.getElementById('modBackdrop').classList.add('hidden');
};
document.getElementById('modSite').onclick = () => {
  if (currentMod && currentMod.siteUrl) window.open(currentMod.siteUrl, '_blank');
};
document.getElementById('modRepo').onclick = () => {
  if (currentMod && currentMod.repoUrl) window.open(currentMod.repoUrl, '_blank');
};
document.getElementById('modInstall').onclick = async () => {
  if (!currentMod) return;
  if (currentMod.source === 'sixmods') {
    const res = await api('/api/sixmods/install', {
      method: 'POST',
      body: { id: currentMod.sixmodsId, name: currentMod.name, url: currentMod.siteUrl }
    });
    toast(res.ok ? (res.message || 'Abrindo página do GTA6-Mods.fr...') : (res.error || 'Falha ao abrir instalador.'), res.ok ? 'ok' : 'err');
    if (res.ok) { startPolling(); document.getElementById('modBackdrop').classList.add('hidden'); }
    return;
  }
  const id = currentMod.id;
  const res = await api('/api/mods/install', { method: 'POST', body: { id: id, targetBuild: state.targetBuild } });
  if (!res.ok && res.openUrl) {
    window.open(res.openUrl, '_blank');
    toast(res.error || tr('Opening official mod page…', 'Abrindo página oficial do mod…'), 'warn');
    return;
  }
  toast(res.ok ? (res.message || 'Baixando e instalando automaticamente...') : (res.error || 'Falha ao instalar.'), res.ok ? 'ok' : 'err');
  if (res.ok) { startPolling(); document.getElementById('modBackdrop').classList.add('hidden'); }
};

/* ------------------------------ installed & linked mods manager ------------------------------ */

async function loadLocalMods() {
  const grid = document.getElementById('localModsGrid');
  if (!grid) return;
  grid.classList.add('loading');
  try {
    const data = await api('/api/local-mods');
    state.multiplayer = (await api('/api/launch/multiplayer')).mods || [];
    updatePlayButtons();
    state.localMods = data.mods || [];
    state.installedMods = state.localMods.filter(m => m.origin === 'catalogo');
    state.Workspace = data;
    renderLocalMods();
    if (document.getElementById('view-mods').classList.contains('active')) renderMods();
  } catch (e) {
    grid.innerHTML = '<div class="empty-state">Nao foi possivel ler os mods instalados.</div>';
  } finally {
    grid.classList.remove('loading');
  }
}

function renderLocalMods() {
  const grid = document.getElementById('localModsGrid');
  const allMods = state.localMods || [];
  const activeCount = allMods.filter(m => m.enabled !== false).length;
  const tabCountEl = document.getElementById('installedModCount');
  if (tabCountEl) {
    tabCountEl.hidden = !allMods.length;
    tabCountEl.textContent = allMods.length || '';
  }
  const goBtnCount = document.getElementById('btnGoInstalledModsCount');
  if (goBtnCount) goBtnCount.textContent = allMods.length;

  if (!grid) return;
  const sub = document.getElementById('installedModsSubtitle');
  if (sub) {
    sub.textContent = allMods.length
      ? `${activeCount} de ${allMods.length} ${tr('mods active · automatically linked to every installed port', 'mods ativos · vinculados automaticamente em todos os seus ports')}`
      : tr('No mods installed yet — pick any mod on the Mods tab for 1-click install.', 'Nenhum mod instalado ainda — escolha qualquer mod na aba Mods para instalar automaticamente.');
  }

  const btnUpdateAllMods = document.getElementById('btnUpdateAllMods');
  if (btnUpdateAllMods) {
    const updatable = allMods.filter(m => !!m.updateAvailable);
    const allDownloading = updatable.length > 0 && updatable.every(m => m.updateState === 'downloading');
    btnUpdateAllMods.hidden = updatable.length === 0;
    btnUpdateAllMods.disabled = allDownloading;
    btnUpdateAllMods.textContent = allDownloading
      ? tr('Updating all…', 'Atualizando tudo…')
      : ('⬆ ' + tr('Update all', 'Atualizar tudo') + ' (' + updatable.length + ')');
  }

  const q = normalizeModSearch(document.getElementById('installedModSearch')?.value || '');
  const flt = document.getElementById('installedModFilter')?.value || '';
  let mods = allMods.slice();
  if (q) {
    mods = mods.filter(m => normalizeModSearch([m.name, m.id, m.source, m.description, ...(m.plugins || [])].filter(Boolean).join(' ')).includes(q));
  }
  if (flt === 'on') mods = mods.filter(m => m.enabled !== false);
  else if (flt === 'off') mods = mods.filter(m => m.enabled === false);
  else if (flt === 'updates') mods = mods.filter(m => !!m.updateAvailable);

  if (!mods.length) {
    grid.innerHTML = `<div class="empty-state">
      ${esc(allMods.length
        ? tr('No installed mods match that filter.', 'Nenhum mod instalado corresponde a esse filtro.')
        : tr('No installed mods yet. Open the Mods tab to install or use "+ Add mod".', 'Nenhum mod instalado ainda. Abra a aba Mods para baixar ou use "+ Adicionar mod".'))}
    </div>`;
    return;
  }

  grid.innerHTML = mods.map(mod => {
    const enabled = mod.enabled !== false;
    const catMatch = state.mods.find(c => String(c.id).toLowerCase() === String(mod.id).toLowerCase());
    const imgUrl = mod.hasLocalBanner
      ? ('/api/local-mods/banner?id=' + encodeURIComponent(mod.id))
      : (mod.banner || mod.icon || catMatch?.banner || catMatch?.icon || '');
    const initials = String(mod.name || mod.id || 'M').replace(/[^A-Za-z0-9]/g, '').slice(0, 2).toUpperCase() || 'MD';
    const thumbHtml = imgUrl
      ? `<img class="inst-mod-thumb" src="${esc(imgUrl)}" alt="" loading="lazy" onerror="this.replaceWith(Object.assign(document.createElement('div'),{className:'inst-mod-thumb',textContent:'${esc(initials)}'}))">`
      : `<div class="inst-mod-thumb">${esc(initials)}</div>`;

    const originText = mod.sixmodsId > 0 || mod.source === 'GTA6-Mods.fr'
      ? 'GTA6-Mods.fr'
      : (mod.source === 'VIEX' || String(mod.id || '').startsWith('vx-')
          ? 'VIEX'
          : (mod.origin === 'catalogo'
              ? 'PortWatch VI'
              : ((mod.category === 'external' || (mod.source && !mod.source.includes('\\') && !mod.source.includes('/') && mod.source !== 'Local'))
                  ? (mod.source || 'Git')
                  : tr('Local / Built-in', 'Local / Padrão'))));
    const plugins = Array.isArray(mod.plugins) ? mod.plugins : [];
    const desc = mod.description || catMatch?.summary || (plugins.length
      ? tr('Injected automatically into all compatible ports.', 'Injetado automaticamente em todos os ports compatíveis.')
      : tr('Companion data & config folder synced to ports.', 'Pasta de dados/configuração sincronizada nos ports.'));

    const aiBadge = mod.hasAiHelper
      ? (mod.aiKeyNeedsStudio
        ? `<span class="badge warn" title="${esc(tr('Google Cloud key without free tier; create a free AIza... key at aistudio.google.com/apikey', 'Chave Google Cloud sem free tier; crie uma chave gratuita AIza... em aistudio.google.com/apikey'))}">${esc(tr('Use AIza… key (AI Studio)', 'Usar chave AIza… (AI Studio)'))}</span>`
        : (mod.aiKeyConfigured
          ? `<span class="badge ok">${esc(tr('Gemini ready (MOUSE4)', 'Gemini pronto (MOUSE4)'))}</span>`
          : `<span class="badge warn">${esc(tr('Set Gemini key', 'Falta chave Gemini'))}</span>`))
      : '';

    const updBadge = mod.updateAvailable && mod.latestVersion
      ? `<span class="badge warn">⬆ ${esc(tr('Update', 'Atualização'))}: ${esc(mod.latestVersion)}</span>`
      : (mod.canCheckUpdates && mod.latestVersion
        ? `<span class="badge ok">✓ ${esc(tr('Up to date', 'Atualizado'))}</span>`
        : '');

    return `
    <div class="inst-mod-card ${enabled ? 'is-on' : 'is-off'}">
      <div class="inst-mod-top">
        ${thumbHtml}
        <div class="inst-mod-meta">
          <strong title="${esc(mod.name)}">${esc(mod.name)}</strong>
          <small>${esc(originText)}${mod.version ? ' · ' + esc(mod.version) : ''} · ${bytes(mod.size)}</small>
        </div>
        <button type="button" class="mod-power-btn ${enabled ? 'on' : 'off'} js-local-toggle" data-id="${esc(mod.id)}" data-current="${enabled ? '1' : '0'}">
          <i></i><span>${enabled ? tr('ON', 'ATIVO') : tr('OFF', 'DESATIVADO')}</span>
        </button>
      </div>
      <p class="card-desc">${esc(String(desc).slice(0, 140))}</p>
      <div class="chip-row">
        ${plugins.slice(0, 3).map(p => `<span class="badge pink">${esc(p)}</span>`).join('')}
        ${aiBadge}
        ${updBadge}
        <span class="badge">${mod.files} ${esc(tr(mod.files === 1 ? 'file' : 'files', mod.files === 1 ? 'arquivo' : 'arquivos'))}</span>
      </div>
      <div class="inst-mod-foot">
        ${mod.updateAvailable ? `<button type="button" class="primary-btn small js-local-update" data-id="${esc(mod.id)}">⬆ ${esc(tr('Update', 'Atualizar'))}</button>` : ''}
        ${mod.hasAiHelper ? `<button type="button" class="outline-btn small js-local-aikeys" data-id="${esc(mod.id)}">🔑 ${esc(tr('Configure AI', 'Configurar IA'))}</button>` : ''}
        ${(mod.siteUrl || catMatch?.siteUrl || mod.repoUrl) ? `<a class="ghost-btn small" href="${esc(mod.siteUrl || catMatch?.siteUrl || mod.repoUrl)}" target="_blank" style="text-decoration:none">${esc(tr('Official page', 'Página oficial'))}</a>` : ''}
        <button type="button" class="ghost-btn small js-local-open" data-path="${esc(mod.path)}">${esc(tr('Folder', 'Abrir pasta'))}</button>
        <button type="button" class="ghost-btn small danger js-local-remove" data-id="${esc(mod.id)}">${esc(tr('Remove', 'Remover'))}</button>
      </div>
    </div>`;
  }).join('');

  grid.querySelectorAll('.js-local-update').forEach(btn => {
    btn.onclick = async () => {
      btn.disabled = true;
      const id = btn.getAttribute('data-id');
      const res = await api('/api/local-mods/update', { method: 'POST', body: { id: id } });
      toast(res.ok ? (res.message || 'Atualizando mod...') : (res.error || 'Falha ao atualizar.'), res.ok ? 'ok' : 'err');
      if (res.ok) startPolling();
      else btn.disabled = false;
      setTimeout(loadLocalMods, 1200);
    };
  });
  grid.querySelectorAll('.js-local-toggle').forEach(btn => {
    btn.onclick = async () => {
      btn.disabled = true;
      const id = btn.getAttribute('data-id');
      const nextEnabled = btn.getAttribute('data-current') !== '1';
      await toggleAnyMod(id, nextEnabled);
    };
  });
  grid.querySelectorAll('.js-local-aikeys').forEach(btn => {
    btn.onclick = async () => {
      const id = btn.getAttribute('data-id');
      const gemini = window.prompt(tr(
        'Paste your free Google AI Studio key (AIza... from https://aistudio.google.com/apikey):',
        'Cole sua chave gratuita do Google AI Studio (começa com AIza... em https://aistudio.google.com/apikey):'
      ));
      if (gemini === null) return;
      const eleven = window.prompt(tr(
        'Optional — ElevenLabs API key for spoken NPC voices (leave blank for on-screen text):',
        'Opcional — chave ElevenLabs para voz falada dos NPCs (deixe em branco para texto na tela):'
      ));
      const res = await api('/api/local-mods/ai-keys', {
        method: 'POST',
        body: { id, geminiKey: gemini.trim(), elevenKey: (eleven || '').trim() }
      });
      toast(res.ok ? res.message : (res.error || 'Falha ao salvar chave.'), res.ok ? (res.needsStudio ? 'warn' : 'ok') : 'err');
      loadLocalMods();
    };
  });
  grid.querySelectorAll('.js-local-remove').forEach(btn => {
    btn.onclick = () => {
      const id = btn.getAttribute('data-id');
      const mObj = (state.localMods || []).find(m => String(m.id).toLowerCase() === String(id).toLowerCase());
      removeModWithProgress(id, mObj ? mObj.name : id);
    };
  });
  grid.querySelectorAll('.js-local-open').forEach(btn => {
    btn.onclick = async () => {
      const res = await api('/api/open-path', { method: 'POST', body: { path: btn.getAttribute('data-path') } });
      if (!res.ok) toast(res.error || 'Nao foi possivel abrir.', 'err');
    };
  });
}

let _removePollTimer = null;
function removeModWithProgress(id, displayName) {
  const label = displayName || id;
  confirmDialog(
    tr('Remove mod permanently', 'Remover mod sem rastros'),
    tr('Permanently delete "', 'Remover "') + label +
      tr('" from all ports and clean all residual files/folders? No trace will be left behind.', '" permanentemente de todos os ports e limpar todos os arquivos/pastas residuais? Nenhum rastro será deixado para trás.'),
    async () => {
      const modal = document.getElementById('modRemoveModal');
      const titleEl = document.getElementById('modRemoveTitle');
      const phaseEl = document.getElementById('modRemovePhase');
      const barEl = document.getElementById('modRemoveBar');
      const pctEl = document.getElementById('modRemovePct');
      const metaEl = document.getElementById('modRemoveMeta');
      const logEl = document.getElementById('modRemoveLog');
      const sumEl = document.getElementById('modRemoveSummary');
      const closeBtn = document.getElementById('modRemoveClose');

      if (!modal) {
        const res = await api('/api/local-mods/remove', { method: 'POST', body: { id } });
        toast(res.ok ? res.message : (res.error || 'Falha ao remover.'), res.ok ? 'ok' : 'err');
        loadMods();
        loadLocalMods();
        return;
      }

      if (_removePollTimer) { clearTimeout(_removePollTimer); _removePollTimer = null; }
      titleEl.textContent = tr('Removing ', 'Removendo ') + label + '…';
      phaseEl.textContent = tr('Preparing cleanup…', 'Preparando limpeza…');
      barEl.style.width = '8%';
      pctEl.textContent = '8%';
      metaEl.textContent = '';
      logEl.innerHTML = '';
      sumEl.hidden = true;
      sumEl.innerHTML = '';
      closeBtn.disabled = true;
      closeBtn.onclick = () => modal.classList.add('hidden');
      modal.classList.remove('hidden');

      let start;
      try {
        start = await api('/api/local-mods/remove-start', { method: 'POST', body: { id } });
      } catch (e) {
        phaseEl.textContent = e.message || 'Erro ao iniciar remoção.';
        closeBtn.disabled = false;
        return;
      }
      if (!start || !start.ok || !start.taskId) {
        phaseEl.textContent = (start && start.error) || tr('Could not start removal.', 'Não foi possível iniciar a remoção.');
        closeBtn.disabled = false;
        return;
      }

      const taskId = start.taskId;
      const poll = async () => {
        try {
          const st = await api('/api/local-mods/remove-status?task=' + encodeURIComponent(taskId));
          const pct = Math.max(0, Math.min(100, Math.round(st.percent || 0)));
          barEl.style.width = Math.max(6, pct) + '%';
          pctEl.textContent = pct + '%';
          phaseEl.textContent = st.message || st.phase || '';
          if (Array.isArray(st.logs)) {
            logEl.innerHTML = st.logs.map(line => '<div>• ' + esc(line) + '</div>').join('');
            logEl.scrollTop = logEl.scrollHeight;
          }
          if (st.done) {
            closeBtn.disabled = false;
            const freed = Number(st.freedBytes || 0);
            metaEl.textContent = freed > 0 ? bytes(freed) : '';
            if (st.ok) {
              const locked = Array.isArray(st.lockedItems) ? st.lockedItems : [];
              titleEl.textContent = tr('Mod removed cleanly!', 'Mod removido sem rastros!');
              sumEl.hidden = false;
              sumEl.innerHTML = '<strong>✓ ' + esc(st.summary || st.message) + '</strong>' +
                (locked.length ? '<br><small class="muted">' + esc(locked.slice(0, 5).join(', ')) + '</small>' : '');
              toast(st.summary || tr('Mod removed cleanly!', 'Mod removido sem rastros!'), locked.length ? 'warn' : 'ok');
            } else {
              titleEl.textContent = tr('Removal failed', 'Falha na remoção');
              sumEl.hidden = false;
              sumEl.innerHTML = '<strong>' + esc(st.error || 'Erro desconhecido') + '</strong>';
              toast(st.error || tr('Removal failed.', 'Falha ao remover.'), 'err');
            }
            loadMods();
            loadLocalMods();
            renderHeroShowcase();
            return;
          }
          _removePollTimer = setTimeout(poll, 200);
        } catch (e) {
          closeBtn.disabled = false;
          phaseEl.textContent = e.message || 'Erro ao consultar progresso.';
        }
      };
      poll();
    }
  );
}

const btnCheckModUpdates = document.getElementById('btnCheckModUpdates');
if (btnCheckModUpdates) {
  btnCheckModUpdates.onclick = async () => {
    btnCheckModUpdates.disabled = true;
    try {
      const res = await api('/api/local-mods/check-updates', { method: 'POST', body: {} });
      if (res && Array.isArray(res.mods)) {
        state.localMods = res.mods;
        renderLocalMods();
      } else {
        await loadLocalMods();
      }
      const n = Number(res?.updatesAvailable || 0);
      toast(n > 0
        ? (n === 1 ? tr('1 mod update found!', '1 atualização de mod encontrada!') : `${n} ${tr('mod updates found!', 'atualizações de mods encontradas!')}`)
        : tr('All linked mods are up to date!', 'Todos os mods estão atualizados!'), n > 0 ? 'warn' : 'ok');
    } catch (e) {
      toast(tr('Failed to check mod updates.', 'Falha ao verificar atualizações dos mods.'), 'err');
    } finally {
      btnCheckModUpdates.disabled = false;
    }
  };
}

const btnUpdateAllMods = document.getElementById('btnUpdateAllMods');
if (btnUpdateAllMods) {
  btnUpdateAllMods.onclick = async () => {
    btnUpdateAllMods.disabled = true;
    try {
      const res = await api('/api/local-mods/update-all', { method: 'POST', body: {} });
      if (res && Array.isArray(res.mods)) {
        state.localMods = res.mods;
        renderLocalMods();
      }
      toast(res && (res.message || res.error) ? (res.message || res.error) : tr('Updating mods…', 'Atualizando mods…'), res && res.ok ? 'ok' : 'err');
      if (res && Number(res.started || 0) > 0) startPolling();
      setTimeout(loadLocalMods, 1200);
    } catch (e) {
      toast(tr('Failed to update mods.', 'Falha ao atualizar os mods.'), 'err');
      btnUpdateAllMods.disabled = false;
    }
  };
}

(() => {
  const backdrop = document.getElementById('addModBackdrop');
  if (!backdrop) return;

  const btnClose = document.getElementById('addModClose');
  const btnCancel = document.getElementById('addModCancel');
  const btnSubmit = document.getElementById('addModSubmit');
  const tabGit = document.getElementById('addModTabGit');
  const tabLocal = document.getElementById('addModTabLocal');
  const paneGit = document.getElementById('addModPaneGit');
  const paneLocal = document.getElementById('addModPaneLocal');
  const urlInput = document.getElementById('addModUrl');
  const inspectBtn = document.getElementById('addModInspectBtn');
  const previewBox = document.getElementById('addModPreview');
  const nameInput = document.getElementById('addModName');
  const descInput = document.getElementById('addModDesc');
  const localPathInput = document.getElementById('addModLocalPath');
  const browseFileBtn = document.getElementById('addModBrowseFile');
  const browseFolderBtn = document.getElementById('addModBrowseFolder');
  const localNameInput = document.getElementById('addModLocalName');
  const localRepoInput = document.getElementById('addModLocalRepo');
  const progBox = document.getElementById('addModProgress');
  const progPhase = document.getElementById('addModProgPhase');
  const progPct = document.getElementById('addModProgPct');
  const progBar = document.getElementById('addModProgBar');
  const progMeta = document.getElementById('addModProgMeta');

  let activeTab = 'git';
  let busy = false;
  let inspectedUrl = '';
  let inspectedData = null;
  let inspectSeq = 0;
  let pasteTimer = null;
  let pollTimer = null;
  let autoCloseTimer = null;

  function clearTimers() {
    clearTimeout(pasteTimer);
    clearTimeout(pollTimer);
    clearTimeout(autoCloseTimer);
  }

  function setTab(mode) {
    activeTab = mode === 'local' ? 'local' : 'git';
    tabGit.classList.toggle('active', activeTab === 'git');
    tabLocal.classList.toggle('active', activeTab === 'local');
    tabGit.setAttribute('aria-selected', activeTab === 'git' ? 'true' : 'false');
    tabLocal.setAttribute('aria-selected', activeTab === 'local' ? 'true' : 'false');
    paneGit.hidden = activeTab !== 'git';
    paneLocal.hidden = activeTab !== 'local';
    if (activeTab === 'git') urlInput.focus();
    else localPathInput.focus();
  }

  function resetProgress() {
    progBox.hidden = true;
    progBox.classList.remove('is-done', 'is-err');
    progPhase.textContent = tr('Preparing…', 'Preparando…');
    progPct.textContent = '0%';
    progBar.style.width = '6%';
    progMeta.textContent = '';
  }

  function showProgress(phase, pct, meta, kind) {
    progBox.hidden = false;
    progBox.classList.toggle('is-done', kind === 'done');
    progBox.classList.toggle('is-err', kind === 'err');
    progPhase.textContent = phase;
    const clamped = Math.max(0, Math.min(100, Math.round(pct || 0)));
    progPct.textContent = clamped + '%';
    progBar.style.width = Math.max(4, clamped) + '%';
    progMeta.textContent = meta || '';
  }

  function renderPreviewLoading() {
    previewBox.hidden = false;
    previewBox.classList.remove('is-error');
    previewBox.innerHTML = `<div class="muted small-text">${esc(tr('Inspecting repository and packages…', 'Analisando repositório e pacotes disponíveis…'))}</div>`;
  }

  function renderPreviewError(msg) {
    previewBox.hidden = false;
    previewBox.classList.add('is-error');
    previewBox.innerHTML = `<div class="small-text"><strong>${esc(tr('Unable to resolve URL:', 'Não foi possível resolver esta URL:'))}</strong> ${esc(msg)}</div>`;
  }

  function renderPreviewData(data) {
    if (!data || !data.ok) {
      renderPreviewError(data?.error || tr('Unknown error.', 'Erro desconhecido.'));
      return;
    }
    previewBox.hidden = false;
    previewBox.classList.remove('is-error');

    if (data.kind === 'monorepo' && Array.isArray(data.submods) && data.submods.length) {
      previewBox.innerHTML = `
        <div class="add-mod-submods-head">
          ${esc(tr('Multiple mods found in', 'Vários mods encontrados em'))} <code>${esc(data.repo || data.name)}</code> — ${esc(tr('click one to select:', 'clique em um para selecionar:'))}
        </div>
        <div class="add-mod-submods">
          ${data.submods.map(sub => `
            <button type="button" class="add-mod-submod-btn" data-suburl="${esc(sub.url)}">
              <strong>${esc(sub.name)}${sub.version ? ' · ' + esc(sub.version) : ''}</strong>
              <small>${esc(sub.packageName || sub.subpath)}${sub.size ? ' · ' + bytes(sub.size) : ''}</small>
            </button>
          `).join('')}
        </div>`;
      previewBox.querySelectorAll('.add-mod-submod-btn').forEach(btn => {
        btn.onclick = () => {
          const subUrl = btn.getAttribute('data-suburl');
          if (!subUrl) return;
          urlInput.value = subUrl;
          nameInput.value = '';
          descInput.value = '';
          inspectGitUrl(subUrl);
        };
      });
      return;
    }

    const modeMap = {
      'release': tr('Official Release', 'Release Oficial'),
      'tree-package': tr('Repository Package', 'Pacote no Repositório'),
      'tree-folder': tr('Repository Folder', 'Pasta do Repositório'),
      'blob': tr('Git File', 'Arquivo Git'),
      'direct': tr('Direct Download', 'Download Direto')
    };
    const modeLabel = modeMap[data.installMode] || data.installMode || 'Git';
    const badges = Array.isArray(data.badges) ? data.badges : [];
    const targetPath = [data.repo, data.subpath ? ('/' + data.subpath) : ''].filter(Boolean).join('');
    const sizeText = Number(data.assetSize) > 0 ? (' · ' + bytes(data.assetSize)) : '';

    previewBox.innerHTML = `
      <div class="add-mod-preview-top">
        <div>
          <strong>${esc(data.name || data.id)}</strong>
          <div class="add-mod-preview-meta">
            ${esc(data.provider || 'Git')} · ${esc(modeLabel)}${targetPath ? ' · ' + esc(targetPath) : ''}${data.branch ? ' (' + esc(data.branch) + ')' : ''}
          </div>
        </div>
        ${data.version ? `<span class="badge pink">${esc(data.version)}</span>` : ''}
      </div>
      ${data.description ? `<p class="small-text" style="margin:0 0 8px;color:var(--ink-dim)">${esc(data.description)}</p>` : ''}
      <div class="chip-row">
        ${data.assetName ? `<span class="badge">${esc(data.assetName + sizeText)}</span>` : ''}
        ${badges.map(b => `<span class="badge ${b.includes('Atualização') ? 'ok' : 'pink'}">${esc(b)}</span>`).join('')}
      </div>`;

    if (!nameInput.value.trim() && data.name) nameInput.value = data.name;
    if (!descInput.value.trim() && data.description) descInput.value = data.description;
  }

  async function inspectGitUrl(rawUrl) {
    const clean = (rawUrl || urlInput.value || '').trim().replace(/^["']|["']$/g, '');
    if (!clean) {
      previewBox.hidden = true;
      inspectedUrl = '';
      inspectedData = null;
      return null;
    }
    const seq = ++inspectSeq;
    inspectBtn.disabled = true;
    renderPreviewLoading();
    try {
      const data = await api('/api/local-mods/inspect-url', { method: 'POST', body: { url: clean } });
      if (seq !== inspectSeq) return null;
      inspectedUrl = clean;
      inspectedData = data;
      renderPreviewData(data);
      return data;
    } catch (e) {
      if (seq !== inspectSeq) return null;
      inspectedData = null;
      renderPreviewError(e.message || tr('Inspection failed.', 'Falha ao analisar URL.'));
      return null;
    } finally {
      if (seq === inspectSeq) inspectBtn.disabled = false;
    }
  }

  function openAddModModal() {
    clearTimers();
    busy = false;
    inspectedUrl = '';
    inspectedData = null;
    urlInput.value = '';
    nameInput.value = '';
    descInput.value = '';
    localPathInput.value = '';
    localNameInput.value = '';
    localRepoInput.value = '';
    previewBox.hidden = true;
    previewBox.innerHTML = '';
    resetProgress();
    btnSubmit.disabled = false;
    btnSubmit.textContent = tr('Install mod', 'Instalar mod');
    setTab('git');
    backdrop.classList.remove('hidden');
    setTimeout(() => urlInput.focus(), 40);
  }

  function closeAddModModal(force) {
    if (busy && !force) return;
    clearTimers();
    backdrop.classList.add('hidden');
  }

  async function pollInstallTask(taskId) {
    try {
      const st = await api('/api/local-mods/install-status?task=' + encodeURIComponent(taskId));
      const phase = st.phase || 'downloading';
      if (phase === 'downloading') {
        const meta = st.total > 0
          ? `${bytes(st.bytes)} / ${bytes(st.total)}${st.speed > 0 ? ' · ' + bytes(st.speed) + '/s' : ''}`
          : (st.bytes > 0 ? `${bytes(st.bytes)}${st.speed > 0 ? ' · ' + bytes(st.speed) + '/s' : ''}` : tr('Connecting…', 'Conectando ao servidor…'));
        showProgress(st.message || tr('Downloading package…', 'Baixando pacote do mod…'), st.percent || 15, meta, '');
        pollTimer = setTimeout(() => pollInstallTask(taskId), 350);
        return;
      }
      if (phase === 'extracting' || phase === 'syncing') {
        showProgress(st.message || tr('Installing across ports…', 'Instalando e vinculando nos ports…'), st.percent || 90, '', '');
        pollTimer = setTimeout(() => pollInstallTask(taskId), 350);
        return;
      }
      if (phase === 'done') {
        busy = false;
        btnSubmit.disabled = false;
        const filesCount = Number(st.files || 0);
        const doneMeta = filesCount > 0
          ? `${filesCount} ${tr(filesCount === 1 ? 'file synced across all ports' : 'files synced across all ports', filesCount === 1 ? 'arquivo vinculado nos ports' : 'arquivos vinculados nos ports')}`
          : '';
        showProgress(st.message || tr('Mod installed!', 'Mod instalado com sucesso!'), 100, doneMeta, 'done');
        toast(st.message || tr('Mod installed!', 'Mod instalado e vinculado em todos os ports!'), st.deferred ? 'warn' : 'ok');
        await loadLocalMods();
        await loadHome();
        autoCloseTimer = setTimeout(() => closeAddModModal(true), 1150);
        return;
      }

      busy = false;
      btnSubmit.disabled = false;
      btnSubmit.textContent = tr('Install mod', 'Instalar mod');
      const errMsg = st.error || st.message || tr('Installation failed.', 'Falha ao instalar mod.');
      showProgress(tr('Installation failed', 'Falha na instalação'), 100, errMsg, 'err');
      toast(errMsg, 'err');
    } catch (e) {
      busy = false;
      btnSubmit.disabled = false;
      btnSubmit.textContent = tr('Install mod', 'Instalar mod');
      showProgress(tr('Status check failed', 'Falha ao acompanhar progresso'), 0, e.message, 'err');
    }
  }

  async function submitAddMod() {
    if (busy) return;

    if (activeTab === 'local') {
      const cleanPath = (localPathInput.value || '').trim().replace(/^["']|["']$/g, '');
      if (!cleanPath) {
        toast(tr('Select a file or folder first.', 'Selecione um arquivo ou pasta do mod.'), 'warn');
        localPathInput.focus();
        return;
      }
      busy = true;
      btnSubmit.disabled = true;
      btnSubmit.textContent = tr('Importing…', 'Importando…');
      showProgress(tr('Copying & linking mod files…', 'Importando e vinculando mod nos ports…'), 65, cleanPath, '');
      try {
        const res = await api('/api/local-mods/import', {
          method: 'POST',
          body: {
            path: cleanPath,
            name: (localNameInput.value || '').trim(),
            description: '',
            repoUrl: (localRepoInput.value || '').trim()
          }
        });
        busy = false;
        btnSubmit.disabled = false;
        btnSubmit.textContent = tr('Install mod', 'Instalar mod');
        if (res.ok) {
          showProgress(res.message || tr('Mod imported!', 'Mod importado!'), 100, '', 'done');
          toast(res.message || tr('Mod imported!', 'Mod importado!'), 'ok');
          await loadLocalMods();
          await loadHome();
          autoCloseTimer = setTimeout(() => closeAddModModal(true), 900);
        } else {
          showProgress(tr('Import failed', 'Falha ao importar'), 100, res.error || '', 'err');
          toast(res.error || tr('Import failed.', 'Falha ao importar.'), 'err');
        }
      } catch (e) {
        busy = false;
        btnSubmit.disabled = false;
        btnSubmit.textContent = tr('Install mod', 'Instalar mod');
        showProgress(tr('Import failed', 'Falha ao importar'), 100, e.message, 'err');
      }
      return;
    }

    const cleanUrl = (urlInput.value || '').trim().replace(/^["']|["']$/g, '');
    if (!cleanUrl) {
      toast(tr('Paste a Git link or direct download URL.', 'Cole o link do Git ou URL do mod.'), 'warn');
      urlInput.focus();
      return;
    }

    if (inspectedUrl !== cleanUrl || !inspectedData) {
      const checked = await inspectGitUrl(cleanUrl);
      if (!checked || !checked.ok) return;
      if (checked.kind === 'monorepo') {
        toast(tr('Select one of the mods found in this repository.', 'Selecione qual mod desse repositório você deseja instalar.'), 'warn');
        return;
      }
    } else if (inspectedData.kind === 'monorepo') {
      toast(tr('Select one of the mods found in this repository.', 'Selecione qual mod desse repositório você deseja instalar.'), 'warn');
      return;
    }

    busy = true;
    btnSubmit.disabled = true;
    btnSubmit.textContent = tr('Installing…', 'Instalando…');
    showProgress(tr('Starting download…', 'Iniciando download…'), 8, cleanUrl, '');

    try {
      const res = await api('/api/local-mods/install-url', {
        method: 'POST',
        body: {
          url: cleanUrl,
          name: (nameInput.value || '').trim(),
          description: (descInput.value || '').trim()
        }
      });
      if (!res.ok) {
        busy = false;
        btnSubmit.disabled = false;
        btnSubmit.textContent = tr('Install mod', 'Instalar mod');
        if (res.kind === 'monorepo' && Array.isArray(res.submods)) renderPreviewData({ ok: true, kind: 'monorepo', repo: inspectedData?.repo, submods: res.submods });
        showProgress(tr('Unable to install', 'Não foi possível instalar'), 100, res.error || '', 'err');
        toast(res.error || tr('Failed to install.', 'Falha ao instalar.'), 'err');
        return;
      }
      if (res.taskId) {
        pollInstallTask(res.taskId);
      } else {
        busy = false;
        btnSubmit.disabled = false;
        toast(res.message || 'Baixando mod...', 'ok');
        closeAddModModal(true);
        loadLocalMods();
      }
    } catch (e) {
      busy = false;
      btnSubmit.disabled = false;
      btnSubmit.textContent = tr('Install mod', 'Instalar mod');
      showProgress(tr('Installation failed', 'Falha ao instalar'), 100, e.message, 'err');
    }
  }

  tabGit.onclick = () => setTab('git');
  tabLocal.onclick = () => setTab('local');
  inspectBtn.onclick = () => inspectGitUrl();
  urlInput.addEventListener('keydown', e => {
    if (e.key === 'Enter') {
      e.preventDefault();
      inspectGitUrl();
    }
  });
  urlInput.addEventListener('paste', () => {
    clearTimeout(pasteTimer);
    pasteTimer = setTimeout(() => {
      const v = (urlInput.value || '').trim();
      if (/^(https?:\/\/|github\.com\/|gitlab\.com\/|codeberg\.org\/)/i.test(v)) inspectGitUrl(v);
    }, 180);
  });

  async function browseLocal(mode) {
    browseFileBtn.disabled = true;
    browseFolderBtn.disabled = true;
    try {
      const res = await api('/api/local-mods/browse', { method: 'POST', body: { mode } });
      if (res.ok && res.path) {
        localPathInput.value = res.path;
        if (!localNameInput.value.trim()) {
          const base = res.path.replace(/[\\/]+$/, '').split(/[\\/]/).pop() || '';
          localNameInput.value = base.replace(/\.(zip|7z|rar|asi|dll|luau|lua)$/i, '').replace(/[-_]+/g, ' ');
        }
      } else if (res.error) {
        toast(res.error, 'err');
      }
    } catch (e) {
      toast(e.message || tr('Could not open file dialog.', 'Não foi possível abrir o seletor.'), 'err');
    } finally {
      browseFileBtn.disabled = false;
      browseFolderBtn.disabled = false;
    }
  }

  browseFileBtn.onclick = () => browseLocal('file');
  browseFolderBtn.onclick = () => browseLocal('folder');
  btnSubmit.onclick = submitAddMod;
  btnClose.onclick = () => closeAddModModal(false);
  btnCancel.onclick = () => closeAddModModal(false);
  backdrop.addEventListener('click', e => { if (e.target === backdrop) closeAddModModal(false); });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && !backdrop.classList.contains('hidden')) closeAddModModal(false);
  });

  const btnImportMod = document.getElementById('btnImportMod');
  const btnImportModCatalog = document.getElementById('btnImportModCatalog');
  if (btnImportMod) btnImportMod.onclick = openAddModModal;
  if (btnImportModCatalog) btnImportModCatalog.onclick = openAddModModal;
})();

document.getElementById('btnOpenModsFolder').onclick = async () => {
  const folder = state.Workspace?.localFolder || 'mods';
  await api('/api/open-path', { method: 'POST', body: { path: folder } });
};

document.getElementById('installedModSearch')?.addEventListener('input', renderLocalMods);
document.getElementById('installedModFilter')?.addEventListener('change', renderLocalMods);

async function loadSixModsAppInfo() {
  const card = document.getElementById('sixmodsAppCard');
  if (!card) return;
  try {
    const app = await api('/api/sixmods/app');
    const ver = app.version ? ('v' + app.version) : '';
    const installed = !!app.installed;
    card.innerHTML = `
      <div class="sixmods-companion-row">
        <div>
          <span class="eyebrow">GTA6-MODS.FR · COMPANHEIRO OPCIONAL</span>
          <h3>App oficial 6Mods ${ver ? `<span class="badge pink">${esc(ver)}</span>` : ''} ${installed ? `<span class="badge ok">${esc(tr('Installed', 'Instalado'))}</span>` : ''}</h3>
          <p class="muted" style="margin:6px 0 0;max-width:740px">
            ${esc(tr(
              'Six Apples already installs and links GTA6-Mods.fr mods across all your ports automatically. If you also want the official standalone 6Mods manager, launch or download it safely here (SHA-256 verified).',
              'O Six Apples já baixa, instala e vincula mods do GTA6-Mods.fr em todos os seus ports automaticamente. Se quiser também usar o gerenciador oficial 6Mods à parte, você pode abrir ou baixar o instalador verificado aqui.'
            ))}
          </p>
        </div>
        <div class="view-tools">
          ${installed
            ? `<button type="button" class="primary-btn small" id="btnSixModsAppAction" data-mode="launch">Abrir app 6Mods</button>
               <button type="button" class="ghost-btn small" id="btnSixModsAppRedownload" data-mode="download">Baixar instalador (${esc(ver || 'EXE')})</button>`
            : `<button type="button" class="outline-btn small" id="btnSixModsAppAction" data-mode="download">Baixar app oficial 6Mods (${esc(ver || 'oficial')})</button>`}
        </div>
      </div>`;
    const runAction = async (btn) => {
      btn.disabled = true;
      try {
        const res = await api('/api/sixmods/app/action', { method: 'POST', body: { mode: btn.getAttribute('data-mode') || 'auto' } });
        toast(res.ok ? (res.message || 'Pronto!') : (res.error || 'Falha na operação.'), res.ok ? 'ok' : 'err');
        if (res.ok && !res.launched) startPolling();
      } catch (e) {
        toast(e.message, 'err');
      } finally {
        btn.disabled = false;
      }
    };
    const b1 = document.getElementById('btnSixModsAppAction');
    const b2 = document.getElementById('btnSixModsAppRedownload');
    if (b1) b1.onclick = () => runAction(b1);
    if (b2) b2.onclick = () => runAction(b2);
  } catch (_) {}
}

/* ------------------------------ saves (Auto-Backup, Ready Presets, Players & ASAV Progress) ------------------------------ */

async function loadSaves() {
  renderSaveTransfer();
  try {
    const data = await api('/api/saves');
    state.saves = data.roots || [];
    state.backups = data.backups || [];
    state.activeSave = data.activeSave || { hasSave: false };
    state.savePresets = data.presets || [];
    state.autoBackup = data.autoBackup !== false;
    state.savePlayers = data.players || { activePlayer: '', players: [] };
    state.savesFolder = data.savesFolder || '';
    state.backupsFolder = data.backupsFolder || '';
    renderSavesPage();
    renderHeroShowcase();
    if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
  } catch (e) { console.error(e); }
}

function renderSavesPage() {
  const autoBox = document.getElementById('autoBackupToggle');
  if (autoBox) autoBox.checked = state.autoBackup !== false;

  const activePlayerName = state.savePlayers?.activePlayer || tr('Main player', 'Principal');
  const pill = document.getElementById('activePlayerPill');
  if (pill) pill.textContent = '👤 ' + activePlayerName;

  renderActiveSaveCard();
  renderSavePresetsGrid();
  renderSavePlayersList();
  renderBackups();
  renderSaves();
}

function renderActiveSaveCard() {
  const box = document.getElementById('activeSaveCard');
  if (!box) return;
  const s = state.activeSave || {};
  if (!s.hasSave) {
    box.innerHTML = `<div class="save-hero-box">
      <div class="save-mission-title">${esc(tr('No active save yet', 'Ainda não tem save ativo'))}</div>
      <p class="muted" style="margin-top:8px">${esc(tr('Play and save once in-game, or choose one of the ready save presets on the right (Prologue or 70% Story) to jump straight in!', 'Jogue e salve uma vez dentro do jogo, ou escolha ao lado um dos presets prontos (Prólogo ou 70% da História) para entrar jogando na hora!'))}</p>
    </div>`;
    return;
  }
  const pct = Number(s.percent >= 0 ? s.percent : 0);
  box.innerHTML = `<div class="save-hero-box">
    <div class="save-mission-title">${esc(s.mission || tr('Campaign save', 'Campanha salva'))}</div>
    <div class="save-pct-row">
      <span class="muted">${esc(tr('Story completion', 'Progresso da história'))}</span>
      <strong style="color:var(--pink-soft)">${pct}%</strong>
    </div>
    <div class="save-pct-bar"><i style="width:${Math.min(100, Math.max(2, pct))}%"></i></div>
    <div class="chip-row" style="margin-top:14px">
      ${s.slot ? `<span class="badge">${esc(s.slot)}</span>` : ''}
      ${s.slotCount ? `<span class="badge ok">${s.slotCount} ${esc(tr(s.slotCount === 1 ? 'slot' : 'slots', s.slotCount === 1 ? 'slot salvo' : 'slots salvos'))}</span>` : ''}
      ${s.updatedAt ? `<span class="badge">${esc(s.updatedAt)}</span>` : ''}
      <span class="badge pink">${esc(tr('Synced across all ports', 'Sincronizado em todos os ports'))}</span>
    </div>
  </div>`;
}

function renderSavePresetsGrid() {
  const box = document.getElementById('savePresetsGrid');
  if (!box) return;
  const presets = state.savePresets || [];
  if (!presets.length) {
    box.innerHTML = '<div class="empty-state">Carregando presets de saves…</div>';
    return;
  }
  box.innerHTML = presets.map(p => {
    const title = isPt() ? p.titlePt : p.titleEn;
    const desc = isPt() ? p.descPt : p.descEn;
    const pctBadge = p.percent >= 0 ? `<span class="badge pink">${p.percent}%</span>` : `<span class="badge">${esc(tr('Clean', 'Limpo'))}</span>`;
    return `<div class="save-preset-card">
      <div>
        <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:4px">
          <strong>${esc(title)}</strong>
          ${pctBadge}
        </div>
        <p>${esc(desc)}</p>
      </div>
      <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-top:6px">
        <span class="muted small-text">${esc(p.mission || '')}</span>
        <button type="button" class="primary-btn small js-apply-save-preset" data-id="${esc(p.id)}" data-title="${esc(title)}">${esc(tr('Use this save', 'Usar este save'))}</button>
      </div>
    </div>`;
  }).join('');

  box.querySelectorAll('.js-apply-save-preset').forEach(btn => {
    btn.onclick = () => {
      const id = btn.getAttribute('data-id');
      const title = btn.getAttribute('data-title');
      confirmDialog(
        tr('Apply save preset', 'Aplicar preset de save'),
        tr(`Apply "${title}" across all your ports? Your current progress will be backed up automatically first.`, `Aplicar "${title}" em todos os seus ports? Seu progresso atual será guardado automaticamente nos Backups antes da troca.`),
        async () => {
          btn.disabled = true;
          try {
            const res = await api('/api/saves/preset', { method: 'POST', body: { id } });
            toast(res.ok ? res.message : (res.error || 'Falha ao aplicar preset.'), res.ok ? 'ok' : 'err');
            await loadSaves();
          } catch (e) { toast(e.message, 'err'); }
          finally { btn.disabled = false; }
        }
      );
    };
  });
}

function renderSavePlayersList() {
  const box = document.getElementById('savePlayersList');
  if (!box) return;
  const players = state.savePlayers?.players || [];
  if (!players.length) {
    const s = state.activeSave || {};
    box.innerHTML = `<div class="spec-row">
      <span class="k"><strong>Principal</strong><br><small class="muted">${esc(s.hasSave ? (s.mission + (s.percent >= 0 ? ' · ' + s.percent + '%' : '')) : tr('Active profile on this PC', 'Perfil ativo neste PC'))}</small></span>
      <span class="badge ok">${esc(tr('Active', 'Ativo'))}</span>
    </div>`;
    return;
  }

  box.innerHTML = players.map(p => {
    const sub = p.mission ? `${p.mission}${p.percent >= 0 ? ' · ' + p.percent + '%' : ''}` : tr('Empty save slot', 'Sem progresso salvo ainda');
    return `<div class="spec-row">
      <span class="k"><strong>${esc(p.name)}</strong><br><small class="muted">${esc(sub)}</small></span>
      <span style="display:flex;gap:8px;align-items:center">
        ${p.active
          ? `<span class="badge ok">${esc(tr('Playing', 'Ativo'))}</span>`
          : `<button type="button" class="outline-btn small js-switch-player" data-name="${esc(p.name)}">${esc(tr('Switch', 'Trocar'))}</button>
             <button type="button" class="ghost-btn small danger js-remove-player" data-name="${esc(p.name)}" title="Remover">✕</button>`}
      </span>
    </div>`;
  }).join('');

  box.querySelectorAll('.js-switch-player').forEach(btn => {
    btn.onclick = async () => {
      const name = btn.getAttribute('data-name');
      btn.disabled = true;
      const res = await api('/api/saves/player/switch', { method: 'POST', body: { name } });
      toast(res.ok ? res.message : (res.error || 'Falha ao trocar jogador.'), res.ok ? 'ok' : 'err');
      await loadSaves();
    };
  });
  box.querySelectorAll('.js-remove-player').forEach(btn => {
    btn.onclick = () => {
      const name = btn.getAttribute('data-name');
      confirmDialog('Remover perfil', `Remover "${name}" da lista? O save dele será arquivado com segurança na pasta de Backups.`, async () => {
        const res = await api('/api/saves/player/remove', { method: 'POST', body: { name } });
        toast(res.ok ? res.message : (res.error || 'Falha.'), res.ok ? 'ok' : 'err');
        await loadSaves();
      });
    };
  });
}

document.getElementById('autoBackupToggle').onchange = async e => {
  const enabled = e.target.checked;
  state.autoBackup = enabled;
  const res = await api('/api/saves/auto-backup', { method: 'POST', body: { enabled } });
  if (res.ok) toast(enabled ? 'Backup automático ao clicar em JOGAR ativado.' : 'Backup automático desativado.', 'ok');
  if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
};

document.getElementById('btnAddPlayer').onclick = async () => {
  const name = window.prompt(tr('Enter the player name (e.g. Brother, Guest):', 'Digite o nome de quem vai jogar (ex.: Irmão, Visita):'));
  if (!name || !name.trim()) return;
  const res = await api('/api/saves/player/switch', { method: 'POST', body: { name: name.trim() } });
  toast(res.ok ? res.message : (res.error || 'Falha ao criar jogador.'), res.ok ? 'ok' : 'err');
  await loadSaves();
};

document.getElementById('btnImportSaveZip').onclick = async () => {
  const zipPath = window.prompt(tr('Paste the full path to the save .zip file:', 'Cole o caminho completo do arquivo .zip de save para importar:'));
  if (!zipPath || !zipPath.trim()) return;
  const res = await api('/api/saves/import', { method: 'POST', body: { path: zipPath.trim().replace(/^"|"$/g, '') } });
  toast(res.ok ? res.message : (res.error || 'Falha ao importar save.'), res.ok ? 'ok' : 'err');
  await loadSaves();
};

document.getElementById('btnOpenSavesVault').onclick = () => {
  api('/api/open-path', { method: 'POST', body: { path: state.savesFolder || 'saves' } });
};
document.getElementById('btnOpenBackupsDir').onclick = () => {
  api('/api/open-path', { method: 'POST', body: { path: state.backupsFolder || 'saves/backups' } });
};

function renderSaveTransfer() {
  const box = document.getElementById('saveTransfer');
  if (!box) return;
  const builds = state.installedBuilds.filter(build => build.exeExists && build.saveTransfer);
  box.hidden = builds.length < 2; if (box.hidden) return;
  const options = builds.map(build => `<option value="${esc(build.id)}">${esc(build.name)}</option>`).join('');
  box.innerHTML = `<label>Origem <select class="select" data-from>${options}</select></label>
    <label>Destino <select class="select" data-to>${options}</select></label>
    <button class="ghost-btn small">Transferir manual</button>`;
  box.querySelector('[data-to]').selectedIndex = 1;
  box.querySelector('button').onclick = () => {
    const from = box.querySelector('[data-from]').value;
    const to = box.querySelector('[data-to]').value;
    if (from === to) { toast('Escolha duas builds diferentes.', 'warn'); return; }
    const label = builds.find(build => build.id === to).name;
    confirmDialog('Transferir saves', 'Substituir o perfil de ' + label + '? O perfil anterior será guardado em backup.', async () => {
      try {
        const result = await api('/api/saves/transfer', { method: 'POST', body: { from, to } });
        toast(result.ok ? result.message : result.error, result.ok ? 'ok' : 'err');
        if (result.ok) await loadSaves();
      } catch { toast('Não foi possível transferir os saves.', 'err'); }
    });
  };
}

function renderSaves() {
  const box = document.getElementById('saveList');
  if (!box) return;
  if (!state.saves.length) {
    box.innerHTML = '<div class="empty-state">Nenhum arquivo bruto listado ainda.</div>';
    return;
  }
  box.innerHTML = state.saves.map(group => `
    <div class="spec-row" style="flex-direction:column;align-items:stretch;gap:8px">
      <div style="display:flex;justify-content:space-between;align-items:center">
        <span class="k" title="${esc(group.root)}">${esc(group.label || group.root.split(/[\\/]/).slice(-3).join(' / '))}</span>
        <span class="v accent">${group.count || 0} arquivos</span>
      </div>
      ${(group.files || []).slice(0, 6).map(f => `
        <label style="display:flex;gap:9px;align-items:center;font-size:12px;color:var(--ink-dim)">
          <input type="checkbox" class="save-check" value="${esc(f.id)}" />
          <span style="flex:1">${esc(f.relative)}</span>
          <span style="color:var(--ink-faint)">${bytes(f.size)} · ${esc(f.modified)}</span>
        </label>`).join('')}
    </div>`).join('');
}

function renderBackups() {
  const box = document.getElementById('backupList');
  if (!box) return;
  if (!state.backups.length) {
    box.innerHTML = '<div class="empty-state">Nenhum backup ainda.</div>';
    return;
  }
  box.innerHTML = state.backups.map(b => {
    const metaParts = [b.createdAt, bytes(b.size)];
    if (b.mission) metaParts.unshift(`${b.mission}${b.percent >= 0 ? ' (' + b.percent + '%)' : ''}`);
    return `
    <div class="spec-row">
      <span class="k">
        <strong>${esc(b.name)}</strong>
        ${b.isAuto ? '<span class="badge ok" style="margin-left:6px">auto</span>' : ''}
        <br /><span style="color:var(--ink-faint);font-size:12px">${esc(metaParts.filter(Boolean).join(' · '))}</span>
      </span>
      <span style="display:flex;gap:8px;align-items:center">
        <button class="ghost-btn small js-restore" data-name="${esc(b.name)}">Restaurar</button>
        <button class="ghost-btn small danger js-delbackup" data-name="${esc(b.name)}">✕</button>
      </span>
    </div>`;
  }).join('');

  box.querySelectorAll('.js-restore').forEach(btn => {
    btn.onclick = () => {
      const name = btn.getAttribute('data-name');
      confirmDialog('Restaurar backup', 'Restaurar "' + name + '" em todos os ports? O save atual será salvo antes.', async () => {
        const res = await api('/api/saves/restore', { method: 'POST', body: { name: name } });
        toast(res.ok ? res.message : (res.error || 'Falha ao restaurar.'), res.ok ? 'ok' : 'err');
        loadSaves();
      });
    };
  });
  box.querySelectorAll('.js-delbackup').forEach(btn => {
    btn.onclick = async () => {
      await api('/api/backups/delete', { method: 'POST', body: { name: btn.getAttribute('data-name') } });
      loadSaves();
    };
  });
}

/* ------------------------------ graphics (Hardware Recommendation, Visual Presets & Quick Options) ------------------------------ */

async function loadGraphicsOverview(notifyPcCheck) {
  try {
    const build = currentPlayableBuild() || '';
    const data = await api('/api/graphics/overview?build=' + encodeURIComponent(build));
    if (!data.ok) return;
    state.graphicsOverview = data;
    renderGraphicsOverview();
    if (window.refreshHomeQuickCards) window.refreshHomeQuickCards();
    if (notifyPcCheck && data.recommendation) {
      const r = data.recommendation;
      toast(tr(`PC checked: ${r.gpuName} (${r.vramGb} GB VRAM) → Recommended: ${r.presetId.toUpperCase()}`, `PC verificado: ${r.gpuName} (${r.vramGb} GB VRAM · ${r.ramGb} GB RAM) → Recomendado: ${r.presetId.toUpperCase()}`), 'ok');
    }
  } catch (e) { console.error(e); }
}

function renderGraphicsOverview() {
  const data = state.graphicsOverview;
  if (!data) return;
  const rec = data.recommendation || {};
  const vals = data.values || {};

  const headline = document.getElementById('gfxRecHeadline');
  const details = document.getElementById('gfxRecDetails');
  if (headline) headline.textContent = isPt() ? (rec.summaryPt || '') : (rec.summaryEn || '');
  if (details) details.textContent = `${rec.gpuName || 'GPU'} (${rec.vramGb || '?'} GB VRAM · ${rec.ramGb || '?'} GB RAM) — ${isPt() ? (rec.reasonPt || '') : (rec.reasonEn || '')}`;

  const syncBox = document.getElementById('gfxSyncAllPorts');
  if (syncBox) syncBox.checked = data.globalSync === true;

  document.querySelectorAll('#gfxPresetCards .gfx-preset-card').forEach(card => {
    card.classList.toggle('active', card.dataset.preset === data.activePreset);
  });

  const quickDefs = [
    {
      key: 'console_target',
      titlePt: 'Console que o jogo enxerga',
      titleEn: 'Simulated console profile',
      descPt: 'O Series S exige menos VRAM (base 1080p, ideal para placas até 8 GB); o Series X entrega texturas e geometria mais pesadas (ideal para 12 GB+ de VRAM).',
      descEn: 'Series S uses less VRAM (1080p target, best up to 8 GB GPUs); Series X unlocks heavier geometry & textures (12 GB+ VRAM).',
      options: [
        ['auto', tr('Automatic by GPU (recommended)', 'Automático pela placa (recomendado)')],
        ['series-s', tr('Xbox Series S (lighter / more FPS)', 'Xbox Series S (mais leve / mais FPS)')],
        ['series-x', tr('Xbox Series X (sharper / heavier)', 'Xbox Series X (mais nítido / mais pesado)')]
      ]
    },
    {
      key: 'resolution',
      titlePt: 'Resolução da tela',
      titleEn: 'Output resolution',
      descPt: 'No Series X, deixar em padrão renderiza em 4K (3840×2160) e reduz para o monitor. Escolha a resolução real do monitor (ex.: 2560×1440 ou 1920×1080) para enviar LARP_RESOLUTION e renderizar direto sem downscale 4K.',
      descEn: 'On Series X, leaving default renders at 4K (3840×2160) and downscales to your monitor. Pick your native monitor resolution (e.g. 2560×1440 or 1920×1080) to pass LARP_RESOLUTION directly without 4K downscaling.',
      options: [
        ['default', tr('Console default (4K on Series X)', 'Padrão do console (4K no Series X)')],
        ['1280x720', '1280×720 (HD)'],
        ['1600x900', '1600×900 (HD+)'],
        ['1920x1080', '1920×1080 (Full HD)'],
        ['1920x1200', '1920×1200 (16:10)'],
        ['2560x1080', '2560×1080 (Ultrawide)'],
        ['2560x1440', '2560×1440 (2K QHD)'],
        ['2560x1600', '2560×1600 (16:10 QHD+)'],
        ['3440x1440', '3440×1440 (UWQHD)'],
        ['3840x1600', '3840×1600 (UW4K)'],
        ['3840x2160', '3840×2160 (4K UHD)']
      ]
    },
    {
      key: 'display_mode',
      titlePt: 'Modo da janela',
      titleEn: 'Window mode',
      descPt: 'Tela cheia sem borda cobre o monitor inteiro e permite alternar com Alt+Tab sem travar.',
      descEn: 'Borderless fullscreen covers the entire display while keeping fast Alt+Tab switching.',
      options: [
        ['borderless', tr('Borderless fullscreen', 'Tela cheia sem borda (padrão)')],
        ['windowed', tr('Windowed', 'Em janela')],
        ['fullscreen', tr('Exclusive fullscreen', 'Tela cheia exclusiva')]
      ]
    },
    {
      key: 'frame_rate',
      titlePt: 'Limite de quadros (FPS)',
      titleEn: 'Frame rate limit',
      descPt: '40 ou 60 FPS mantém o ritmo de quadros estável e evita picos de compilação na CPU.',
      descEn: 'Capping at 40 or 60 FPS keeps frame pacing smooth and reduces CPU streaming spikes.',
      options: [
        ['30', '30 FPS'],
        ['40', '40 FPS'],
        ['60', '60 FPS'],
        ['120', '120 FPS'],
        ['uncapped', tr('Uncapped', 'Sem limite')]
      ]
    },
    {
      key: 'upscaler',
      titlePt: 'Tecnologia de Upscaling',
      titleEn: 'Upscaler technology',
      descPt: 'DLSS para placas NVIDIA RTX; FSR para AMD Radeon e GTX; XeSS ou TAA/Desligado como alternativa nativa.',
      descEn: 'Use DLSS on NVIDIA RTX GPUs, FSR on AMD Radeon/GTX, or XeSS/Off (native TAA).',
      options: [
        ['fsr', 'AMD FSR 3'],
        ['dlss', 'NVIDIA DLSS'],
        ['xess', 'Intel XeSS'],
        ['off', tr('Off / Native TAA', 'Desligado / TAA Nativo')]
      ]
    },
    {
      key: 'upscaler_mode',
      titlePt: 'Qualidade do Upscaler (resolução interna)',
      titleEn: 'Upscaler quality (internal render scale)',
      descPt: 'Define a resolução interna de renderização em relação à resolução da tela acima. Equilíbrio entrega ótimo FPS com boa nitidez; Desempenho alivia placas de 6–8 GB.',
      descEn: 'Controls internal render resolution relative to the output resolution above. Balanced gives strong FPS gains; Performance relieves 6–8 GB GPUs.',
      options: [
        ['native', tr('Native AA', 'Nativo (máxima nitidez)')],
        ['ultra quality', tr('Ultra Quality', 'Ultra Qualidade')],
        ['quality', tr('Quality', 'Qualidade')],
        ['balanced', tr('Balanced', 'Equilíbrio')],
        ['performance', tr('Performance', 'Desempenho')],
        ['ultra performance', tr('Ultra Performance', 'Ultra Desempenho')]
      ]
    },
    {
      key: 'frame_generation',
      titlePt: 'Geração de quadros (Frame Gen)',
      titleEn: 'Frame Generation',
      descPt: 'Dobra a fluidez visual gerando quadros intermediários (2x). Desligue se notar atraso no mouse.',
      descEn: 'Doubles perceived smoothness with interpolated frames (2x). Turn off if you feel input lag.',
      options: [
        ['2x', tr('Enabled (2x)', 'Ligado (2x)')],
        ['on', tr('Enabled', 'Ligado')],
        ['off', tr('Disabled', 'Desligado')]
      ]
    },
    {
      key: 'hdr',
      titlePt: 'HDR10',
      titleEn: 'HDR10 output',
      descPt: 'Ativa saída em alto alcance dinâmico quando o HDR do Windows estiver ligado no monitor.',
      descEn: 'Enables HDR10 output when Windows HDR is active on your display.',
      options: [
        ['off', tr('Off (default)', 'Desligado (padrão)')],
        ['on', tr('On', 'Ligado')]
      ]
    }
  ];

  const rowsBox = document.getElementById('gfxQuickRows');
  if (!rowsBox) return;
  rowsBox.innerHTML = quickDefs.map(def => {
    let cur = String(vals[def.key] ?? def.options[0][0]);
    if (def.key === 'upscaler' && cur.toLowerCase() === 'taa') cur = 'off';
    const hasCur = def.options.some(([v]) => v === cur);
    const opts = hasCur ? def.options : [[cur, cur + ' (F10)'], ...def.options];
    return `<div class="gfx-qrow">
      <div class="gfx-qrow-info">
        <strong>${esc(isPt() ? def.titlePt : def.titleEn)}</strong>
        <small>${esc(isPt() ? def.descPt : def.descEn)}</small>
      </div>
      <select class="select js-gfx-quick" data-key="${esc(def.key)}">
        ${opts.map(([v, label]) => `<option value="${esc(v)}" ${v === cur ? 'selected' : ''}>${esc(label)}</option>`).join('')}
      </select>
    </div>`;
  }).join('');

  rowsBox.querySelectorAll('.js-gfx-quick').forEach(sel => {
    sel.onchange = async () => {
      const key = sel.getAttribute('data-key');
      const value = sel.value;
      sel.disabled = true;
      try {
        const res = await api('/api/graphics/quick', {
          method: 'POST',
          body: { build: currentPlayableBuild() || '', key, value }
        });
        if (!res.ok) throw Error(res.error || 'Erro ao salvar opção.');
        toast(tr('Graphics setting saved & synced!', 'Ajuste salvo e sincronizado!'), 'ok');
        await loadGraphicsOverview();
        window.dispatchEvent(new Event('haru-ready'));
      } catch (e) { toast(e.message, 'warn'); }
      finally { sel.disabled = false; }
    };
  });
}

async function applyVisualGraphicsPreset(presetId) {
  const syncAll = Boolean(document.getElementById('gfxSyncAllPorts')?.checked);
  const build = currentPlayableBuild() || '';
  const res = await api('/api/graphics/preset', {
    method: 'POST',
    body: { preset: presetId, build, syncAll }
  });
  toast(res.ok ? res.message : (res.error || 'Falha ao aplicar preset.'), res.ok ? 'ok' : 'err');
  if (res.ok) {
    await loadGraphicsOverview();
    window.dispatchEvent(new Event('haru-ready'));
  }
}

document.querySelectorAll('#gfxPresetCards .gfx-preset-card').forEach(card => {
  card.onclick = () => applyVisualGraphicsPreset(card.dataset.preset);
});

document.getElementById('btnApplyRecommendedGfx').onclick = () => {
  const recPreset = state.graphicsOverview?.recommendation?.presetId || 'equilibrio';
  applyVisualGraphicsPreset(recPreset);
};

document.getElementById('btnVerifyPcGfx').onclick = () => loadGraphicsOverview(true);

document.getElementById('gfxSyncAllPorts').onchange = async e => {
  const enabled = e.target.checked;
  await api('/api/sync/options', { method: 'POST', body: { globalSettingsSync: enabled } });
  const liveBox = document.getElementById('liveGlobalSyncToggle');
  if (liveBox) liveBox.checked = enabled;
  toast(enabled ? 'Configurações gráficas vinculadas em todos os ports.' : 'Configurações aplicadas apenas no port atual.', 'ok');
};

document.getElementById('btnResetGfxDefaults').onclick = () => {
  confirmDialog(
    tr('Reset graphics to default', 'Voltar gráficos ao padrão'),
    tr('Restore default graphics settings across linked ports?', 'Restaurar as opções gráficas para o padrão limpo do jogo?'),
    async () => {
      const res = await api('/api/graphics/reset', { method: 'POST', body: { build: currentPlayableBuild() || '' } });
      toast(res.ok ? (res.message || 'Padrão restaurado.') : (res.error || 'Falha.'), res.ok ? 'ok' : 'err');
      await loadGraphicsOverview();
      window.dispatchEvent(new Event('haru-ready'));
    }
  );
};

document.getElementById('btnExportGfxProfile').onclick = async () => {
  const build = currentPlayableBuild() || '';
  try {
    const res = await api('/api/graphics/export-profile?build=' + encodeURIComponent(build));
    if (!res || !res.ok) {
      toast((res && res.error) || tr('Could not export profile.', 'Não foi possível exportar o perfil.'), 'err');
      return;
    }
    const targetBuild = res.build || build || 'port';
    const payload = {
      format: 'sixapples-graphics',
      version: 1,
      build: targetBuild,
      consoleTarget: res.consoleTarget || '',
      settings: res.settings || {}
    };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'sixapples-graficos-' + targetBuild.replace(/[^a-zA-Z0-9_-]/g, '') + '.json';
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
    toast(tr('Profile exported (', 'Perfil exportado (') + (res.count || 0) + tr(' options).', ' opções).'), 'ok');
  } catch {
    toast(tr('Could not export profile.', 'Não foi possível exportar o perfil.'), 'err');
  }
};

document.getElementById('btnImportGfxProfile').onclick = () => {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.json,.ini,application/json,text/plain';
  input.onchange = async () => {
    const file = input.files[0];
    if (!file) return;
    try {
      if (file.size > 131072) {
        toast(tr('File too large (max 128 KB).', 'Arquivo muito grande (máx. 128 KB).'), 'err');
        return;
      }
      const text = await file.text();
      let consoleTarget = '';
      let settings = null;
      let rawIni = '';
      let label = file.name;
      const isIni = /\.ini$/i.test(file.name);
      if (!isIni && /^\s*\{/.test(text)) {
        const parsed = JSON.parse(text);
        if (parsed && parsed.format === 'sixapples-graphics' && parsed.settings && typeof parsed.settings === 'object') {
          settings = parsed.settings;
          consoleTarget = typeof parsed.consoleTarget === 'string' ? parsed.consoleTarget : '';
          if (typeof parsed.name === 'string' && parsed.name.trim()) label = parsed.name.trim();
        } else if (parsed && parsed.format === 'haru-profile' && parsed.data && typeof parsed.data === 'object') {
          settings = parsed.data;
        } else if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
          settings = parsed;
        } else {
          throw new Error('invalid-json');
        }
      } else {
        rawIni = text;
      }
      const build = currentPlayableBuild() || '';
      confirmDialog(
        tr('Import graphics profile', 'Importar perfil gráfico'),
        tr('Apply graphics profile from ', 'Aplicar o perfil gráfico de ') + label + (build ? ' (' + build + ')' : '') + '?',
        async () => {
          const res = await api('/api/graphics/import-profile', {
            method: 'POST',
            body: { build, consoleTarget, settings, rawIni }
          });
          toast(res && res.ok ? (res.message || tr('Profile imported!', 'Perfil importado!')) : ((res && res.error) || tr('Failed to import profile.', 'Falha ao importar perfil.')), res && res.ok ? 'ok' : 'err');
          await loadGraphicsOverview();
          window.dispatchEvent(new Event('haru-ready'));
        }
      );
    } catch {
      toast(tr('Invalid or incompatible profile file.', 'Arquivo inválido ou incompatível.'), 'err');
    }
  };
  input.click();
};

/* ------------------------------ downloads ------------------------------ */

async function loadDownloads() {
  try {
    const data = await api('/api/downloads');
    state.downloads = data.downloads || [];
    renderDownloads();
  } catch (e) { console.error(e); }
}

function renderDownloads() {
  const box = document.getElementById('downloadList');
  if (!state.downloads.length) {
    box.innerHTML = '<div class="empty-state">Nenhum download por aqui ainda.</div>';
    return;
  }
  const statusMap = { queued: 'Na fila', downloading: 'Baixando', done: 'Concluído', error: 'Erro', canceled: 'Cancelado' };
  box.innerHTML = state.downloads.map(d => `
    <div class="download">
      <div>
        <div class="dl-name">${esc(d.label)}</div>
        <div class="dl-meta">${bytes(d.bytes)}${d.total ? ' de ' + bytes(d.total) : ''}${d.speed ? ' · ' + bytes(d.speed) + '/s' : ''}${d.etaSeconds ? ' · faltam ' + Math.round(d.etaSeconds) + 's' : ''}</div>
        ${d.status === 'error' && d.error ? `<div class="dl-meta" style="color:#ff8ea3">${esc(d.error)}</div>` : ''}
      </div>
      <div class="progress"><i style="width:${d.percent || 0}%"></i></div>
      <div class="dl-status ${esc(d.status)}">${esc(statusMap[d.status] || d.status)}${d.status === 'downloading' || d.status === 'queued' ? ` <button class="ghost-btn small js-cancel" data-id="${esc(d.id)}">✕</button>` : ''}</div>
    </div>`).join('');

  box.querySelectorAll('.js-cancel').forEach(btn => {
    btn.onclick = async () => {
      await api('/api/downloads/cancel', { method: 'POST', body: { id: btn.getAttribute('data-id') } });
      loadDownloads();
    };
  });
}

function startPolling() {
  if (state.pollTimer) return;
  state.pollTimer = setInterval(async () => {
    try {
      const data = await api('/api/downloads');
      state.downloads = data.downloads || [];
      renderDownloads();
      const active = state.downloads.find(d => d.status === 'downloading' || d.status === 'queued');
      if (!active) {
        clearInterval(state.pollTimer);
        state.pollTimer = null;
        try { await registerPendingBuild(); }
        catch { toast('A instalação não pôde ser concluída.', 'err'); }
        loadMods();
        loadLocalMods();
        loadBuilds();
      }
    } catch (e) {}
  }, 900);
}

async function registerPendingBuild() {
  const build = state.pendingBuild;
  if (!build || !state.pendingJobId) return;
  const job = state.downloads.find(d => d.id === state.pendingJobId);
  if (!job || job.status !== 'done') {
    if (job && ['error', 'canceled'].includes(job.status)) {
      state.pendingBuild = null;
      state.pendingJobId = '';
      toast('Download interrompido. Você pode tentar novamente.', 'warn');
    }
    return;
  }

  state.pendingBuild = null;
  state.pendingJobId = '';

  const res = await api('/api/builds/install', {
    method: 'POST',
    body: {
      id: build.id,
      name: build.name,
      archive: state.pendingArchive,
      sourceUrl: build.repoUrl || '',
      repoUrl: build.repoUrl || '',
      version: build.version || '',
      archiveSha256: build.archiveSha256 || ''
    }
  });
  if (res.ok && res.warning) toast(res.warning, 'warn');
  else if (res.ok) toast('Port instalado e vinculado! Já pode clicar em JOGAR.', 'ok');
  else toast(res.error || 'Nao foi possivel registrar a build.', 'err');
  if (res.ok && (res.id || build.id)) {
    state.selectedBuild = res.id || build.id;
  }
  await loadHome();
  await loadBuilds();
  if (res.ok && !res.warning && build.autoPlay) await launchBuild(res.id || build.id, false);
}

/* ------------------------------ actions ------------------------------ */

function currentPlayableBuild() {
  const list = state.installedBuilds || [];
  const sel = list.find(b => b.id === state.selectedBuild);
  if (sel && sel.exeExists) return sel.id;
  const playable = list.find(b => b.exeExists);
  return playable ? playable.id : (state.selectedBuild || (list[0] && list[0].id));
}

document.getElementById('btnPlay').onclick = () => {
  launchBuild(currentPlayableBuild(), false);
};

document.getElementById('btnPlayOnline').onclick = () => {
  launchBuild(currentPlayableBuild(), true);
};

document.getElementById('btnOpenBuilds').onclick = () => {
  const tab = document.querySelector('.tab[data-view="builds"]');
  if (tab) tab.click();
};

document.getElementById('btnRefreshBuilds').onclick = () => loadBuilds(true);
document.getElementById('btnCheckUpdates').onclick = () => checkUpdates();

document.getElementById('btnOpenFolder').onclick = async () => {
  const res = await api('/api/open-folder', { method: 'POST' });
  toast(res.ok ? 'Pasta aberta.' : (res.error || 'Nao foi possivel abrir a pasta.'), res.ok ? 'ok' : 'err');
};

document.getElementById('buildFilterVendor').onchange = renderBuilds;
document.getElementById('modFilterSource').onchange = renderMods;
document.getElementById('modFilterCategory').onchange = renderMods;
document.getElementById('modFilterState').onchange = renderMods;
document.getElementById('modFilterCompatibility').onchange = renderMods;
document.getElementById('modFilterSort').onchange = renderMods;
document.getElementById('modFeature').onchange = renderMods;
document.getElementById('refreshMods').onclick = () => loadMods(true);
document.getElementById('modFilterSearch').oninput = renderMods;

document.querySelectorAll('[data-build-source]').forEach(btn => {
  btn.onclick = () => {
    state.buildSourceFilter = btn.getAttribute('data-build-source') || 'all';
    renderBuilds();
  };
});

document.getElementById('btnBackupSaves').onclick = async () => {
  const ids = [...document.querySelectorAll('.save-check:checked')].map(el => el.value);
  const label = document.getElementById('saveBackupLabel').value || 'manual';
  const res = await api('/api/saves/backup', { method: 'POST', body: { label: label, ids: ids } });
  toast(res.ok ? res.message : (res.error || 'Falha ao criar o backup.'), res.ok ? 'ok' : 'err');
  if (res.ok) {
    document.getElementById('saveBackupLabel').value = '';
    loadSaves();
  }
};

const warmButtons = ['btnWarmupHome'].map(id => document.getElementById(id));
let warmRunning = false;
let warmBusy = false;
let warmStatusRequest = false, warmTimer;
async function refreshWarmup() {
  if (warmStatusRequest || warmBusy) return;
  warmStatusRequest = true;
  try {
    const id = currentPlayableBuild() || '';
    const result = await api('/api/optimizer/warmup?id=' + encodeURIComponent(id));
    if (warmBusy || (!result.running && id !== (currentPlayableBuild() || ""))) return;
    showCache(result, id, warmRunning);
    warmRunning = result.running;
    document.getElementById('btnPlay').disabled = warmRunning;
    updatePlayButtons();
    warmButtons.forEach(button => {
      button.disabled = warmBusy || warmRunning || !id;
      button.textContent = warmRunning ? 'Compilando…' : 'Pré-compilar pipelines';
    });
    const warmModeSel = document.getElementById('warmupModeHome');
    if (warmModeSel) warmModeSel.disabled = warmBusy || warmRunning || !id;
  } catch (e) { console.error(e); }
  finally { warmStatusRequest = false; clearTimeout(warmTimer); if (warmRunning) warmTimer = setTimeout(refreshWarmup, 1500); }
}
async function startWarmup() {
  const id = currentPlayableBuild();
  if (!id || warmBusy || warmRunning) return;
  const mode = document.getElementById('warmupModeHome')?.value || 'balanced';
  warmBusy = true;
  warmButtons.forEach(button => { button.disabled = true; });
  try {
    const result = await api('/api/optimizer/warmup', { method: 'POST', body: { buildId: id, mode } });
    toast(result.ok ? result.message : result.error, result.ok ? 'ok' : 'err');
    if (result.ok) {
      warmRunning = true;
      resetCache();
    }
  } catch { toast('Falha ao iniciar a pré-compilação.', 'err'); }
  finally { warmBusy = false; await refreshWarmup(); }
}
warmButtons.forEach(button => { button.onclick = startWarmup; });

async function stopPrecompile() {
  try {
    const res = await api('/api/optimizer/warmup/stop', { method: 'POST' });
    toast(res.ok ? res.message : res.error, res.ok ? 'ok' : 'err');
    await refreshWarmup();
  } catch { toast('Falha ao cancelar a pré-compilação.', 'err'); }
}

/* ------------------------------ optimizer (Smart RAM, Long-Session Anti-Lag & Cache Hygiene) ------------------------------ */

async function loadOptimizerPage() {
  try {
    state.optimizer = await api('/api/optimizer');
    renderOptimizerPage();
  } catch (e) { console.error(e); }
}

function renderOptimizerPage() {
  const box = document.getElementById('optimizerDashboard');
  if (!box) return;
  const d = state.optimizer;
  if (!d) {
    box.innerHTML = `<div class="empty-state">${esc(tr('Loading telemetry…', 'Carregando telemetria…'))}</div>`;
    return;
  }

  const ram = d.ram || {};
  const vg = d.vramGuard || {};
  const sess = d.session || {};
  const power = d.power || {};
  const vm = d.virtualMemory || {};
  const pipes = d.pipelines || {};
  const tc = d.tempCache || {};
  const mode = d.mode || 'smart';
  const procs = d.processes || [];
  const fmtGb = mb => (Number(mb || 0) / 1024).toFixed(1) + ' GB';
  const fmtMbVal = mb => Number(mb || 0) >= 1024 ? fmtGb(mb) : Math.max(0, Math.round(Number(mb || 0))) + ' MB';

  const modes = [
    {
      id: 'smart',
      title: tr('Smart (Recommended)', 'Inteligente (Recomendado)'),
      desc: tr('Balances RAM and VRAM limits automatically under memory pressure.',
               'Equilibra uso de RAM e VRAM automaticamente quando há pressão de memória.')
    },
    {
      id: 'aggressive',
      title: tr('Aggressive (6–8 GB GPU)', 'Agressivo (GPU 6–8 GB)'),
      desc: tr('Tighter VRAM streaming budget and earlier memory relief.',
               'Limite de VRAM mais enxuto e alívio antecipado de memória.')
    },
    {
      id: 'conservative',
      title: tr('Conservative', 'Conservador'),
      desc: tr('Minimal background adjustments, only acting under high RAM load.',
               'Intervém apenas quando o uso de memória estiver bem elevado.')
    }
  ];

  box.innerHTML = `
    <div class="view-head">
      <div>
        <h2>${esc(tr('Performance Optimizer', 'Otimizador de Desempenho'))}</h2>
        <p class="muted">${esc(tr('Keeps FPS stable during long sessions by managing RAM and VRAM budgets.',
          'Mantém o FPS estável em sessões longas gerenciando RAM e orçamento de VRAM.'))}</p>
      </div>
      <div class="view-tools">
        <button type="button" class="primary-btn small" id="optBtnTrimNow">${esc(tr('⚡ Clean RAM Now', '⚡ Limpar RAM Agora'))}</button>
        <button type="button" class="outline-btn small" id="optBtnCleanTemp">${esc(tr('Limpar Caches Temp.', 'Limpar Caches Temp.'))}</button>
        <button type="button" class="ghost-btn small" id="optBtnHighPower">${esc(power.highPerformance ? tr('✓ High Performance Power', '✓ Energia: Alto Desempenho') : tr('🚀 Enable High Performance Power', '🚀 Ativar Alto Desempenho'))}</button>
      </div>
    </div>

    <div class="opt-kpi-grid">
      <div class="panel opt-kpi">
        <span class="eyebrow">${esc(tr('SYSTEM RAM', 'MEMÓRIA RAM'))}</span>
        <strong>${esc(fmtGb(ram.availableMb || 0))} ${esc(tr('free', 'livres'))}</strong>
        <p class="muted">${esc(tr('Used:', 'Em uso:'))} ${esc(fmtGb(ram.usedMb || 0))} / ${esc(fmtGb(ram.totalMb || 0))} (${esc(ram.loadPercent || 0)}%)</p>
      </div>
      <div class="panel opt-kpi">
        <span class="eyebrow">${esc(tr('VRAM BUDGET', 'ORÇAMENTO DE VRAM'))}</span>
        <strong>${esc(vg.enabled && vg.cardBudgetMb ? (fmtGb(vg.cardBudgetMb) + ' max') : (vg.vramMb ? fmtGb(vg.vramMb) + ' GPU' : 'Auto'))}</strong>
        <p class="muted">${esc(vg.streamBudgetMb ? ('Streaming: ' + vg.streamBudgetMb + ' MB') : tr('Automatic GPU profile', 'Perfil automático da GPU'))}</p>
      </div>
      <div class="panel opt-kpi">
        <span class="eyebrow">${esc(tr('SESSION STATUS', 'STATUS DA SESSÃO'))}</span>
        <strong>${esc(sess.active ? (sess.sweeps + ' ' + tr('optimizations', 'otimizações') + ' (+' + fmtMbVal(sess.reclaimedMb || 0) + ')') : (d.automatic ? tr('Auto Enabled', 'Automático Ativo') : tr('Manual', 'Manual')))}</strong>
        <p class="muted">${esc(sess.active ? tr('Game boost active', 'Prioridade de jogo ativa') : tr('Ready for next session', 'Pronto para a próxima sessão'))}</p>
      </div>
      <div class="panel opt-kpi">
        <span class="eyebrow">${esc(tr('WINDOWS TUNING', 'SISTEMA & ENERGIA'))}</span>
        <strong>${esc(power.highPerformance ? tr('High Performance', 'Alto Desempenho') : tr('Balanced Power', 'Equilibrado'))}</strong>
        <p class="muted">${esc('Game Mode: ' + (d.gameMode ? 'ON' : 'OFF') + ' · Pagefile: ' + (vm.automatic ? 'Auto' : 'Manual'))}</p>
      </div>
    </div>

    <section class="panel" style="margin-top:16px">
      <div class="panel-head-inline">
        <h3 class="panel-title">${esc(tr('Anti-Lag Profile', 'Perfil Anti-Lag'))}</h3>
        <label class="neon-switch">
          <input type="checkbox" id="optAutoToggle" ${d.automatic ? 'checked' : ''} />
          <span class="neon-slider"></span>
          <strong>${esc(tr('Auto-optimize before & during gameplay', 'Otimizar automaticamente antes e durante o jogo'))}</strong>
        </label>
      </div>
      <div class="opt-mode-cards">
        ${modes.map(m => `
          <button type="button" class="opt-mode-card ${mode === m.id ? 'active' : ''}" data-opt-mode="${m.id}">
            <strong>${esc(m.title)}</strong>
            <p class="muted small-text">${esc(m.desc)}</p>
          </button>
        `).join('')}
      </div>
    </section>

    <div class="grid-2" style="margin-top:16px">
      <section class="panel">
        <div class="panel-head-inline">
          <h3 class="panel-title">${esc(tr('PC Readiness', 'Prontidão do PC'))}</h3>
          <span class="badge ok">${esc((d.pcReadiness || []).filter(x => x.ok).length + '/' + (d.pcReadiness || []).length)}</span>
        </div>
        <div class="spec-list">
          ${(d.pcReadiness || []).map(x => `
            <div class="spec-row">
              <strong>${esc(x.label)}</strong>
              <span class="badge ${x.ok ? 'ok' : ''}">${esc(x.value)}</span>
            </div>
          `).join('')}
        </div>
      </section>

      <section class="panel">
        <div class="panel-head-inline">
          <h3 class="panel-title">${esc(tr('Conflict Shield & Crash Doctor', 'Escudo de Conflitos & Crash Doctor'))}</h3>
          ${(d.lastCrash && d.lastCrash.viewerAvailable) ? `<button type="button" class="ghost-btn small" id="optBtnCrashViewer">${esc(tr('Open ViceCrash', 'Abrir ViceCrash'))}</button>` : ''}
        </div>
        <div class="spec-list">
          <div class="spec-row">
            <div>
              <strong>${esc(d.conflicts?.ok ? tr('No mod conflicts detected', 'Nenhum conflito de mods detectado') : tr('Attention recommended', 'Atenção recomendada'))}</strong>
              <small class="muted">${esc(d.conflicts?.build ? (tr('Active build: ', 'Build ativa: ') + d.conflicts.build) : tr('Checking active mods', 'Verificando mods ativos'))}</small>
            </div>
            <span class="badge ${d.conflicts?.ok ? 'ok' : ''}">${esc(d.conflicts?.ok ? tr('Clean', 'Limpo') : ((d.conflicts?.issues || []).length + ' alerta(s)'))}</span>
          </div>
          ${(d.conflicts?.issues || []).map(iss => `
            <div class="spec-row">
              <div>
                <strong>${esc(iss.title)}</strong>
                <small class="muted">${esc(iss.detail)}</small>
              </div>
            </div>
          `).join('')}
          ${(d.lastCrash && d.lastCrash.found) ? `
            <div class="spec-row">
              <div>
                <strong>${esc(tr('Last crash report', 'Último crash registrado') + ' · ' + (d.lastCrash.at || ''))}</strong>
                <small class="muted">${esc((d.lastCrash.summary || '') + (d.lastCrash.module ? (' · ' + d.lastCrash.module) : ''))}</small>
              </div>
              ${d.lastCrash.vramOverBudget ? '<span class="badge">VRAM!</span>' : ''}
            </div>
          ` : `
            <div class="spec-row">
              <strong>${esc(tr('Crash history', 'Histórico de crashes'))}</strong>
              <span class="badge ok">${esc(tr('No recent crashes', 'Nenhum crash recente'))}</span>
            </div>
          `}
        </div>
      </section>
    </div>

    <div class="grid-2" style="margin-top:16px">
      <section class="panel">
        <div class="panel-head-inline">
          <h3 class="panel-title">${esc(tr('Cache Hygiene (Safe)', 'Higiene de Caches (Segura)'))}</h3>
          <span class="badge ok">${esc(tr('Compiled Pipelines Protected', 'Pipelines Protegidos'))}</span>
        </div>
        <div class="spec-list">
          <div class="spec-row">
            <div>
              <strong>${esc(tr('Compiled Shaders & Pipelines', 'Pipelines & Shaders Compilados'))}</strong>
              <small class="muted">${esc(tr('Never deleted — keeps frame pacing smooth without recompiling', 'Nunca apagados — evita travamentos por recompilação'))}</small>
            </div>
            <span class="badge">${esc(bytes(pipes.totalSize || 0))} · ${esc((pipes.totalFiles || 0).toLocaleString())}</span>
          </div>
          <div class="spec-row">
            <div>
              <strong>${esc(tr('Telemetry & Stale Staging Temp', 'Telemetria & Temporários'))}</strong>
              <small class="muted">telemetrycache.dat, *.tmp</small>
            </div>
            <button type="button" class="outline-btn small" id="optCleanTempRow">${esc(tr('Clean', 'Limpar'))} (${esc(bytes(tc.tempBytes || 0))})</button>
          </div>
          <div class="spec-row">
            <div>
              <strong>${esc(tr('DirectStorage Disk Cache', 'Cache DirectStorage (Texturas)'))}</strong>
              <small class="muted">${esc(tr('Optional recycle with game closed (capped at 12 GB)', 'Reciclagem opcional com jogo fechado (teto de 12 GB)'))}</small>
            </div>
            <button type="button" class="ghost-btn small" id="optCleanDstorageRow">${esc(tr('Recycle', 'Reciclar'))} (${esc(bytes(tc.dstorageBytes || 0))})</button>
          </div>
        </div>
      </section>

      <section class="panel">
        <div class="panel-head-inline">
          <h3 class="panel-title">${esc(tr('Processes in Memory', 'Processos em Memória'))}</h3>
        </div>
        <div class="spec-list">
          ${procs.map(p => {
            const cls = p.status === 'game' ? 'pink' : (p.status === 'protected' ? 'ok' : '');
            return `<div class="spec-row opt-proc-row">
              <div>
                <strong>${esc(p.name)}</strong>
                <small class="muted">${esc(p.note || '')} · PID ${esc(p.pid)}</small>
              </div>
              <span class="badge ${cls}">${esc(p.workingSetMb)} MB</span>
            </div>`;
          }).join('')}
        </div>
      </section>
    </div>
  `;

  document.getElementById('optBtnTrimNow').onclick = async () => {
    const res = await api('/api/optimizer/trim', { method: 'POST', body: { browsers: true, launchers: true } });
    toast(res.message || tr('RAM cleaned!', 'RAM limpa!'), 'ok');
    loadOptimizerPage();
  };
  document.getElementById('optBtnCleanTemp').onclick = async () => {
    const res = await api('/api/optimizer/clean-temp', { method: 'POST', body: { includeDstorage: false } });
    toast(res.ok ? res.message : res.error, res.ok ? 'ok' : 'err');
    loadOptimizerPage();
  };
  document.getElementById('optCleanTempRow').onclick = () => document.getElementById('optBtnCleanTemp').click();
  document.getElementById('optCleanDstorageRow').onclick = () => {
    confirmDialog(
      tr('Recycle DirectStorage cache', 'Reciclar cache DirectStorage'),
      tr('Remove cached streamed texture chunks so old areas do not bloat disk/RAM? Compiled shaders & pipelines remain untouched. The game must be closed.',
         'Reciclar o cache de streaming de texturas (DirectStorage)? Seus shaders e pipelines compilados continuam 100% preservados. O jogo precisa estar fechado.'),
      async () => {
        const res = await api('/api/optimizer/clean-temp', { method: 'POST', body: { includeDstorage: true } });
        toast(res.ok ? res.message : res.error, res.ok ? 'ok' : 'err');
        loadOptimizerPage();
      }
    );
  };
  const crashBtn = document.getElementById('optBtnCrashViewer');
  if (crashBtn) {
    crashBtn.onclick = async () => {
      const res = await api('/api/optimizer/open-crash-viewer', { method: 'POST', body: {} });
      if (!res.ok) toast(res.error || 'Erro', 'err');
    };
  }
  document.getElementById('optBtnHighPower').onclick = async () => {
    const res = await api('/api/optimizer/power', { method: 'POST' });
    toast(res.ok ? res.message : res.error, res.ok ? 'ok' : 'err');
    loadOptimizerPage();
  };
  document.getElementById('optAutoToggle').onchange = async e => {
    await api('/api/ram/auto', { method: 'POST', body: { enabled: e.target.checked } });
    toast(e.target.checked ? tr('Auto Anti-Lag enabled!', 'Auto Anti-Lag ativado!') : tr('Auto Anti-Lag paused.', 'Auto Anti-Lag pausado.'), 'ok');
    loadOptimizerPage();
  };
  box.querySelectorAll('[data-opt-mode]').forEach(btn => {
    btn.onclick = async () => {
      const m = btn.getAttribute('data-opt-mode');
      const res = await api('/api/optimizer/mode', { method: 'POST', body: { mode: m } });
      toast(res.ok ? res.message : (res.error || 'Erro'), res.ok ? 'ok' : 'err');
      loadOptimizerPage();
    };
  });
}

/* ------------------------------ boot ------------------------------ */

(async function boot() {
  syncLanguagePill();
  loadCommunityLive(false);
  pollLiveSync();
  setInterval(pollLiveSync, 6000);
  setInterval(() => { if (!document.hidden && !state.liveSync?.isPlaying) loadCommunityLive(false); }, 5 * 60 * 1000);

  await loadHome();
  refreshReadiness();
  refreshWarmup();
  await loadBuilds();
  setInterval(() => {
    if (document.hidden || state.liveSync?.isPlaying) return;
    loadHome();
  }, 45000);
})();

/* ------------------------------ achievements ------------------------------ */

let achState = null;
let achFilter = 'all';
let achPollTimer = null;

function showAchievementUnlockToast(item) {
  const pt = isPt();
  const title = (pt ? item.namePt : item.nameEn) || item.namePt || item.nameEn || ('#' + item.id);
  const desc = (pt ? item.descPt : item.descEn) || item.descPt || item.descEn || '';
  const el = document.createElement('div');
  el.className = 'ach-steam-toast';
  el.innerHTML = `<div class="ach-toast-icon">🏆</div><div><small>${esc(tr('Achievement unlocked', 'Conquista desbloqueada'))}${item.points ? ' · ' + item.points + ' G' : ''}</small><strong>${esc(title)}</strong><span>${esc(desc)}</span></div>`;
  document.body.appendChild(el);
  setTimeout(() => { el.style.opacity = '0'; el.style.transition = 'opacity .35s'; setTimeout(() => el.remove(), 380); }, 5500);
}

async function loadAchievements(checkRemote = false) {
  try {
    const data = await api('/api/achievements' + (checkRemote ? '?check=1' : ''));
    achState = data;
    renderAchievements(data);
    if (Array.isArray(data.recentUnlocks) && data.recentUnlocks.length) {
      data.recentUnlocks.forEach(showAchievementUnlockToast);
    }
    if (data.downloading && !achPollTimer) {
      achPollTimer = setInterval(async () => {
        const cur = await api('/api/achievements');
        achState = cur;
        renderAchievements(cur);
        if (!cur.downloading) {
          clearInterval(achPollTimer);
          achPollTimer = null;
          if (cur.downloadError) toast(cur.downloadError, 'err');
          else if (cur.installed) toast(tr('Local Achievements ready!', 'Local Achievements instalado e sincronizado!'), 'ok');
        }
      }, 900);
    }
  } catch (e) {
    const g = document.getElementById('achGrid');
    if (g) g.innerHTML = `<div class="empty-state">${esc(e.message)}</div>`;
  }
}

function renderAchievements(d) {
  const pt = isPt();
  const btn = document.getElementById('achInstallBtn');
  const toggle = document.getElementById('achEnabledToggle');
  const dl = document.getElementById('achDlStatus');
  if (toggle) toggle.checked = d.enabled !== false;
  if (btn) {
    btn.disabled = !!d.downloading;
    if (d.downloading) btn.textContent = (d.downloadPercent || 0) + '% · ' + tr('Downloading…', 'Baixando…');
    else if (!d.installed) btn.textContent = tr('Install Local Achievements', 'Instalar Local Achievements') + (d.latestVersion ? ' (' + d.latestVersion + ')' : '');
    else if (d.updateAvailable) btn.textContent = tr('Update to ', 'Atualizar para ') + d.latestVersion;
    else btn.textContent = tr('Installed · Reverify', 'Instalado · Verificar') + (d.version ? ' (' + d.version + ')' : '');
  }
  if (dl) {
    dl.hidden = !d.downloading && !d.downloadError;
    dl.textContent = d.downloadError ? d.downloadError : (d.downloadMsg || '');
  }

  document.getElementById('achHeroTitle').textContent = `${d.unlockedCount || 0} / ${d.totalCount || 0} ${tr('Achievements', 'Conquistas')}`;
  const statusTxt = d.installed
    ? (d.enabled ? tr('Active across all ports · F7 or Xbox/PS button in-game', 'Ativo em todos os ports · F7 ou botão Xbox/PS no jogo') : tr('Installed (disabled)', 'Instalado (desativado)'))
    : tr('Install the mod to unlock overlays, 100% checklist and interactive map', 'Instale o mod para liberar o overlay, checklist 100% e mapa interativo');
  document.getElementById('achHeroSub').textContent = `${Number(d.earnedPoints || 0).toLocaleString()} / ${Number(d.totalPoints || 0).toLocaleString()} G · ${statusTxt}`;
  document.getElementById('achPctBadge').textContent = (d.completionPercent || 0) + '%';
  document.getElementById('achBarFill').style.width = (d.completionPercent || 0) + '%';
  document.getElementById('achTrophyIcon').textContent = (d.completionPercent >= 100) ? '👑' : '🏆';

  const s = d.settings || {};
  const setVal = (id, v) => { const el = document.getElementById(id); if (el && v != null) el.value = String(v); };
  const setChk = (id, on) => { const el = document.getElementById(id); if (el) el.checked = on; };
  setVal('achCfgTheme', s.popup_theme || 'own');
  setVal('achCfgSound', s.sound_style || 'steam');
  setVal('achCfgPos', s.popup_position || 'bottom-right');
  setVal('achCfgLang', s.language || 'auto');
  setVal('achCfgKey', s.key || 'F7');
  setVal('achCfgVolume', s.volume || '100');
  const volLbl = document.getElementById('achVolVal');
  if (volLbl) volLbl.textContent = s.volume || '100';
  setChk('achCfgPopup', s.popup !== 'off');
  setChk('achCfgSoundOn', s.sound !== 'off');
  setChk('achCfgSpoilers', s.hide_missions !== 'off');
  setChk('achCfgPause', s.pause_game !== 'off');

  renderAchievementsGrid();
}

function renderAchievementsGrid() {
  const grid = document.getElementById('achGrid');
  if (!grid || !achState) return;
  const pt = isPt();
  const q = (document.getElementById('achSearch')?.value || '').trim().toLowerCase();
  const revealSecrets = !!document.getElementById('achShowSecrets')?.checked;

  const list = (achState.items || []).filter(item => {
    if (achFilter === 'unlocked' && !item.unlocked) return false;
    if (achFilter === 'locked' && item.unlocked) return false;
    if (achFilter === 'progress' && (item.unlocked || (item.percent || 0) <= 0)) return false;
    if (q) {
      const hay = ((item.namePt || '') + ' ' + (item.nameEn || '') + ' ' + (item.descPt || '') + ' ' + (item.descEn || '')).toLowerCase();
      if (!hay.includes(q)) return false;
    }
    return true;
  });

  if (!list.length) {
    grid.innerHTML = `<div class="empty-state">${esc(tr('No achievements match this filter.', 'Nenhuma conquista corresponde a esse filtro.'))}</div>`;
    return;
  }

  grid.innerHTML = list.map(item => {
    const hide = item.secret && !item.unlocked && !revealSecrets;
    const title = hide ? tr('Secret achievement', 'Conquista secreta') : ((pt ? item.namePt : item.nameEn) || item.namePt || item.nameEn);
    const desc = hide ? tr('Keep playing to reveal details.', 'Continue jogando para revelar os detalhes.') : ((pt ? item.descPt : item.descEn) || item.descPt || item.descEn);
    const when = item.unlocked && item.unlockedAt ? new Date(item.unlockedAt * 1000).toLocaleDateString(pt ? 'pt-BR' : 'en-US') : '';
    return `<article class="ach-card ${item.unlocked ? 'unlocked' : ''}">
      <div class="ach-card-icon">${item.unlocked ? '🏆' : (hide ? '🔒' : '🎯')}</div>
      <div class="ach-card-body">
        <div class="ach-card-top"><strong>${esc(title)}</strong><span class="ach-pts">${item.points ? item.points + ' G' : ''}</span></div>
        <p class="ach-card-desc">${esc(desc)}</p>
        <div class="ach-card-foot">
          <progress max="100" value="${item.percent || 0}"></progress>
          <span class="ach-date">${when ? esc(when) : ((item.percent || 0) + '%')}</span>
        </div>
      </div>
    </article>`;
  }).join('');
}

document.getElementById('achFilters')?.addEventListener('click', e => {
  const btn = e.target.closest('[data-ach-filter]');
  if (!btn) return;
  achFilter = btn.getAttribute('data-ach-filter');
  document.querySelectorAll('#achFilters .filter-pill').forEach(b => b.classList.toggle('active', b === btn));
  renderAchievementsGrid();
});
document.getElementById('achSearch')?.addEventListener('input', renderAchievementsGrid);
document.getElementById('achShowSecrets')?.addEventListener('change', renderAchievementsGrid);
document.getElementById('achCfgVolume')?.addEventListener('input', e => {
  const lbl = document.getElementById('achVolVal');
  if (lbl) lbl.textContent = e.target.value;
});
document.getElementById('achInstallBtn')?.addEventListener('click', async () => {
  const res = await api('/api/achievements/install', { method: 'POST', body: {} });
  if (!res.ok) { toast(res.error || 'Erro', 'err'); return; }
  toast(tr('Downloading Local Achievements from GitHub…', 'Baixando Local Achievements do GitHub…'), 'ok');
  loadAchievements(false);
});
document.getElementById('achEnabledToggle')?.addEventListener('change', async e => {
  const res = await api('/api/achievements/toggle', { method: 'POST', body: { enabled: e.target.checked } });
  toast(res.ok ? (e.target.checked ? tr('Enabled across ports.', 'Conquistas ativadas nos ports.') : tr('Disabled (progress kept).', 'Desativado (progresso mantido).')) : (res.error || 'Erro'), res.ok ? 'ok' : 'err');
  loadAchievements(false);
});
document.getElementById('achSaveCfgBtn')?.addEventListener('click', async () => {
  const body = {
    popup_theme: document.getElementById('achCfgTheme').value,
    sound_style: document.getElementById('achCfgSound').value,
    popup_position: document.getElementById('achCfgPos').value,
    language: document.getElementById('achCfgLang').value,
    key: document.getElementById('achCfgKey').value,
    volume: document.getElementById('achCfgVolume').value,
    popup: document.getElementById('achCfgPopup').checked ? 'on' : 'off',
    sound: document.getElementById('achCfgSoundOn').checked ? 'on' : 'off',
    hide_missions: document.getElementById('achCfgSpoilers').checked ? 'on' : 'off',
    pause_game: document.getElementById('achCfgPause').checked ? 'on' : 'off'
  };
  const res = await api('/api/achievements/settings', { method: 'POST', body });
  toast(res.ok ? res.message : (res.error || 'Erro'), res.ok ? 'ok' : 'err');
});

/* ------------------------------ MIGRAÇÃO SEGURA HUD ------------------------------ */

(() => {
  const backdrop = document.getElementById('migrateBackdrop');
  if (!backdrop) return;

  const btnClose = document.getElementById('migClose');
  const btnCancel = document.getElementById('migCancel');
  const btnStart = document.getElementById('migStart');
  const btnBrowse = document.getElementById('migBrowseBtn');
  const btnRescan = document.getElementById('migRescanBtn');
  const btnCancelRun = document.getElementById('migCancelRun');
  const sourcesList = document.getElementById('migSourcesList');
  const optionsPane = document.getElementById('migOptionsPane');
  const targetSelect = document.getElementById('migTargetSelect');
  const compatBadge = document.getElementById('migCompatBadge');
  const checkList = document.getElementById('migCheckList');
  const diskInfo = document.getElementById('migDiskInfo');
  const progBox = document.getElementById('migProgress');
  const progPhase = document.getElementById('migProgPhase');
  const progPct = document.getElementById('migProgPct');
  const progBar = document.getElementById('migProgBar');
  const progMeta = document.getElementById('migProgMeta');
  const summaryBox = document.getElementById('migSummary');

  let sources = [];
  let installedBuilds = [];
  let freeDiskBytes = 0;
  let gameFolderConfigured = true;
  let selectedSource = null;
  let activeTaskId = '';
  let pollTimer = null;
  let running = false;

  function renderHomeBanner(data) {
    const banner = document.getElementById('homeMigrationBanner');
    if (!banner) return;
    if (localStorage.getItem('sixapples.migBannerDismissed') === '1') { banner.hidden = true; return; }
    const list = Array.isArray(data?.sources) ? data.sources : [];
    const interesting = list.filter(s => s.hasSaves || s.hasShaders || s.hasPipelines || s.backupZipCount > 0);
    if (!interesting.length) { banner.hidden = true; return; }

    const topNames = [...new Set(interesting.slice(0, 3).map(s => `${s.originLabel}: ${s.name}`))].join(' · ');
    banner.hidden = false;
    banner.innerHTML = `
      <div class="mig-banner-copy">
        <strong>⇄ ${esc(tr('Found saves or compiled shaders from another launcher', 'Encontramos saves ou shaders compilados de outro launcher no seu PC'))}</strong>
        <span>${esc(topNames)} — ${esc(tr('import safely (copy only) without recompiling from scratch.', 'traga tudo com segurança (somente cópia) para não perder saves nem recompilar tudo do zero.'))}</span>
      </div>
      <div class="view-tools">
        <button type="button" class="primary-btn small" id="migBannerOpenBtn">${esc(tr('Migrate safely', 'Migrar com segurança'))}</button>
        <button type="button" class="ghost-btn small" id="migBannerHideBtn">${esc(tr('Hide', 'Ocultar'))}</button>
      </div>`;
    document.getElementById('migBannerOpenBtn').onclick = () => openMigrationModal();
    document.getElementById('migBannerHideBtn').onclick = () => {
      localStorage.setItem('sixapples.migBannerDismissed', '1');
      banner.hidden = true;
    };
  }

  window.checkHomeMigrationBanner = async () => {
    try {
      const data = await api('/api/migration/discover');
      renderHomeBanner(data);
    } catch { }
  };

  function renderSources() {
    if (!sources.length) {
      sourcesList.innerHTML = `<div class="empty-state" style="grid-column:1/-1">
        ${esc(tr('No external launcher or standalone port detected automatically. Click "Browse my port / launcher folder…" above (e.g. Launcher do Rafa or VODKA folder).', 'Nenhum launcher externo ou port avulso detectado automaticamente. Clique em "Escolher pasta do meu port / launcher…" acima (ex.: pasta do Launcher do Rafa ou pasta do VODKA).'))}
      </div>`;
      optionsPane.hidden = true;
      btnStart.disabled = true;
      return;
    }

    sourcesList.innerHTML = sources.map(s => {
      const sel = selectedSource && selectedSource.key === s.key ? 'selected' : '';
      const chips = [];
      if (s.hasSaves) chips.push(s.saveSummary || `${s.saveFiles} save(s)`);
      if (s.backupZipCount > 0) chips.push(`${s.backupZipCount} backup(s)`);
      if (s.hasShaders || s.hasPipelines) chips.push(`Shaders/Pipelines (${bytes((s.shaderBytes || 0) + (s.pipelineBytes || 0))})`);
      if (s.canImportPort) chips.push(s.exeName);
      if (s.modCount > 0) chips.push(`${s.modCount} mod(s)`);
      return `<button type="button" class="mig-source-card ${sel}" data-mig-key="${esc(s.key)}">
        <div class="mig-source-card-top">
          <strong>${esc(s.name)}</strong>
          <span class="badge ${s.originType === 'rafa' ? 'pink' : 'ok'}">${esc(s.originLabel)}</span>
        </div>
        <div class="mig-source-path" title="${esc(s.sourcePath)}">${esc(s.sourcePath)}</div>
        <div class="chip-row">${chips.slice(0, 4).map(c => `<span class="badge">${esc(c)}</span>`).join('')}</div>
      </button>`;
    }).join('');

    sourcesList.querySelectorAll('.mig-source-card').forEach(btn => {
      btn.onclick = () => {
        if (running) return;
        const k = btn.getAttribute('data-mig-key');
        const hit = sources.find(x => x.key === k);
        if (hit) { selectSource(hit); renderSources(); }
      };
    });
  }

  function isFamilyCompatible(src, tgtBuild) {
    if (!src || !tgtBuild) return false;
    if (tgtBuild.family === src.portFamily) return true;
    return Array.isArray(src.cacheCompatibleFamilies) && src.cacheCompatibleFamilies.includes(tgtBuild.family);
  }

  function updateTargetAndDisk() {
    if (!selectedSource) return;
    const val = targetSelect.value;
    const isImportNew = val === '__import__';
    const tgtBuild = installedBuilds.find(b => b.id === val);
    const sameFamily = isImportNew || isFamilyCompatible(selectedSource, tgtBuild);
    const fpDiff = !isImportNew && sameFamily && selectedSource.exeFingerprint && tgtBuild && tgtBuild.exeFingerprint &&
                   selectedSource.exeFingerprint !== tgtBuild.exeFingerprint;

    if (isImportNew) {
      compatBadge.className = 'mig-compat-badge ok';
      compatBadge.textContent = tr('✓ Importing the port + its exact compiled cache', '✓ Importando o port + cache exato dele');
    } else if (fpDiff) {
      compatBadge.className = 'mig-compat-badge warn';
      compatBadge.textContent = tr(
        '⚠ Different version of the same port — saves & pipelines migrate, but the new EXE may recompile shaders. Choose "Import as ready port" to play without recompiling.',
        '⚠ Versão diferente do mesmo port — saves e pipelines migram, mas o executável novo pode recompilar shaders. Para jogar sem recompilar agora, escolha "Importar como port pronto".');
    } else if (sameFamily) {
      compatBadge.className = 'mig-compat-badge ok';
      compatBadge.textContent = tr('✓ Same exact port — shaders & images 100% reused without recompiling', '✓ Mesma versão exata do port — shaders e imagens 100% reaproveitados sem recompilar');
    } else {
      compatBadge.className = 'mig-compat-badge warn';
      compatBadge.textContent = tr('⚠ Different port — saves always work; shaders may vary', '⚠ Port diferente — saves funcionam 100%; shaders podem variar');
    }

    const chk = name => checkList.querySelector(`input[data-mig-opt="${name}"]`)?.checked;
    let est = 0;
    if (chk('migrateSaves')) est += Number(selectedSource.saveBytes || 0);
    if (chk('migrateSaveBackups')) est += Number(selectedSource.backupZipBytes || 0);
    if (chk('migrateShaders')) est += Number(selectedSource.shaderBytes || 0);
    if (chk('migratePipelines')) est += Number(selectedSource.pipelineBytes || 0);
    if (chk('migrateDstorage')) est += Number(selectedSource.dstorageBytes || 0);
    if (chk('migrateImages')) est += Number(selectedSource.imageBytes || 0);
    if (chk('migrateShaders') || chk('migratePipelines') || chk('migrateImages')) {
      est += Number(selectedSource.extraCacheBytes || 0);
    }

    const availTxt = freeDiskBytes > 0 ? (` · ${tr('Free on disk:', 'Livre no disco:')} ${bytes(freeDiskBytes)}`) : '';
    diskInfo.textContent = `${tr('Estimated copy size:', 'Tamanho estimado da cópia:')} ${bytes(est)}${availTxt}`;
    btnStart.disabled = running;
  }

  function selectSource(s) {
    selectedSource = s;
    optionsPane.hidden = false;
    summaryBox.hidden = true;
    progBox.hidden = true;

    const opts = [];
    const matched = installedBuilds.find(b => isFamilyCompatible(s, b) && b.id !== 'gta6') ||
                    installedBuilds.find(b => b.id === s.suggestedTargetId);
    if (matched) {
      opts.push({ val: matched.id, label: `${matched.name} (${tr('installed in Six Apples', 'instalado no Six Apples')})` });
    }
    if (s.canImportPort) {
      opts.push({ val: '__import__', label: `${tr('Import as ready port:', 'Importar como port pronto:')} ${s.suggestedTargetName || s.name}` });
    }
    for (const b of installedBuilds) {
      if (b.id === 'gta6' || (matched && b.id === matched.id)) continue;
      opts.push({ val: b.id, label: b.name || b.id });
    }
    if (!opts.length) {
      opts.push({ val: '__import__', label: `${s.suggestedTargetName || s.name}` });
    }
    targetSelect.innerHTML = opts.map(o => `<option value="${esc(o.val)}">${esc(o.label)}</option>`).join('');
    if (!matched && s.canImportPort) targetSelect.value = '__import__';

    const initialSameFamily = !matched || isFamilyCompatible(s, matched);
    const shortCache = s.cachePath ? s.cachePath.split(/[/\\]/).slice(-3).join('\\') : '';
    const shortData = s.dataPath ? s.dataPath.split(/[/\\]/).slice(-3).join('\\') : '';

    const items = [];
    if (s.hasSaves) {
      items.push({ key: 'migrateSaves', checked: false, title: tr('Replace saves & profile on all ports (backup retained)', 'Substituir saves e perfil em todos os ports (backup preservado)'), sub: (s.saveSummary ? `${s.saveSummary} (${s.saveFiles} arq.)` : `${s.saveFiles} ${tr('file(s)', 'arquivo(s)')}`) + (shortData ? ` · ${shortData}` : '') });
    }
    if (s.backupZipCount > 0) {
      items.push({ key: 'migrateSaveBackups', checked: true, title: tr('ZIP Save Backups', 'Backups ZIP de saves'), sub: `${s.backupZipCount} arquivo(s) · ${bytes(s.backupZipBytes)}` });
    }
    if (s.canImportPort) {
      items.push({ key: 'migratePortBinaries', checked: !matched, title: `${tr('Import port:', 'Importar port:')} ${s.exeName}`, sub: tr('Brings the executable & files to play via Six Apples', 'Traz o executável e arquivos para rodar pelo Six Apples') });
    }
    if (s.hasShaders) {
      items.push({ key: 'migrateShaders', checked: true, title: tr('Compiled shaders', 'Shaders compilados'), sub: `${s.shaderFiles} arquivo(s) · ${bytes(s.shaderBytes)}${shortCache ? ` · ${shortCache}` : ''}` });
    }
    if (s.hasPipelines) {
      items.push({ key: 'migratePipelines', checked: true, title: tr('Compiled pipelines', 'Pipelines compilados'), sub: `${s.pipelineFiles} arquivo(s) · ${bytes(s.pipelineBytes)}` });
    }
    if (s.hasDstorage) {
      items.push({ key: 'migrateDstorage', checked: initialSameFamily && Number(s.dstorageBytes || 0) <= 3221225472, title: tr('DirectStorage cache', 'Cache DirectStorage'), sub: `${bytes(s.dstorageBytes)} — ${tr('speeds up world loading', 'acelera carregamento do mapa')}` });
    }
    if (s.hasImages) {
      items.push({ key: 'migrateImages', checked: initialSameFamily, title: tr('Image cache', 'Cache de imagens'), sub: `${s.imageFiles} arquivo(s) · ${bytes(s.imageBytes)}` });
    }
    if (s.hasConfigs) {
      items.push({ key: 'migrateConfigs', checked: true, title: tr('Graphics & control configs', 'Gráficos e controles (INI)'), sub: 'settings.ini / controls.ini / bindings.ini' });
    }
    if (s.modCount > 0) {
      items.push({ key: 'migrateMods', checked: false, title: tr('Personal port mods', 'Mods pessoais do port'), sub: `${s.modCount} arquivo(s) encontrados` });
    }
    if (s.gamePath && !gameFolderConfigured) {
      items.push({ key: 'migrateGamePath', checked: true, title: tr('GTA VI game folder', 'Localização do GTA VI'), sub: s.gamePath });
    }

    checkList.innerHTML = items.map(it => `
      <label class="mig-check-item">
        <input type="checkbox" data-mig-opt="${esc(it.key)}" ${it.checked ? 'checked' : ''}>
        <div><strong>${esc(it.title)}</strong><small>${esc(it.sub)}</small></div>
      </label>`).join('') + (!s.hasSaves
      ? `<div class="muted small-text" style="margin-top:8px;line-height:1.45">${esc(tr('No saves were found inside this folder. If your saves are elsewhere, click "Browse my port / launcher folder…" and select the data or saves folder directly.', 'Nenhum save encontrado nesta pasta. Se seus saves estiverem em outro lugar, clique em "Escolher pasta do meu port / launcher…" e selecione diretamente a pasta data ou saves.'))}</div>`
      : '');

    checkList.querySelectorAll('input[type="checkbox"]').forEach(el => {
      el.onchange = updateTargetAndDisk;
    });
    targetSelect.onchange = updateTargetAndDisk;
    updateTargetAndDisk();
  }

  async function refreshDiscover(force) {
    sourcesList.innerHTML = `<div class="empty-state" style="grid-column:1/-1">${esc(tr('Scanning PC for launchers, saves and shaders…', 'Buscando launchers, saves e shaders compilados no PC…'))}</div>`;
    try {
      const data = await api('/api/migration/discover' + (force ? '?refresh=1' : ''));
      sources = Array.isArray(data.sources) ? data.sources : [];
      installedBuilds = Array.isArray(data.installedBuilds) ? data.installedBuilds : [];
      freeDiskBytes = Number(data.freeDiskBytes || 0);
      gameFolderConfigured = !!data.gameFolderConfigured;
      selectedSource = sources.length ? sources[0] : null;
      renderSources();
      if (selectedSource) selectSource(selectedSource);
      renderHomeBanner(data);
    } catch (e) {
      sourcesList.innerHTML = `<div class="empty-state" style="grid-column:1/-1">${esc(e.message || 'Erro ao buscar origens.')}</div>`;
    }
  }

  async function openMigrationModal() {
    clearTimeout(pollTimer);
    running = false;
    activeTaskId = '';
    summaryBox.hidden = true;
    progBox.hidden = true;
    progBox.classList.remove('is-done', 'is-err');
    btnStart.disabled = true;
    btnStart.textContent = tr('Start safe migration', 'Iniciar migração segura');
    backdrop.classList.remove('hidden');
    await refreshDiscover(false);
  }
  window.openMigrationModal = openMigrationModal;

  async function pollMigration(taskId) {
    try {
      const st = await api('/api/migration/status?task=' + encodeURIComponent(taskId));
      progBox.hidden = false;
      progPhase.textContent = st.message || st.phase;
      const pct = Math.max(0, Math.min(100, Math.round(st.percent || 0)));
      progPct.textContent = pct + '%';
      progBar.style.width = Math.max(4, pct) + '%';

      if (st.phase === 'cache' && st.filesTotal > 0) {
        progMeta.textContent = `${st.filesDone} / ${st.filesTotal} ${tr('files', 'arquivos')} · ${bytes(st.bytesDone)} / ${bytes(st.bytesTotal)}`;
      } else {
        progMeta.textContent = st.currentItem || '';
      }

      if (st.phase === 'done') {
        running = false;
        btnStart.disabled = false;
        btnStart.textContent = tr('Start safe migration', 'Iniciar migração segura');
        btnCancelRun.hidden = true;
        progBox.classList.add('is-done');
        const lines = Array.isArray(st.summary) ? st.summary : [];
        summaryBox.hidden = false;
        summaryBox.innerHTML = `<strong>✓ ${esc(tr('Safe migration complete!', 'Migração segura concluída!'))}</strong>
          <ul>${lines.map(l => `<li>${esc(l)}</li>`).join('')}</ul>`;
        toast(st.message || tr('Safe migration complete!', 'Migração segura concluída!'), 'ok');
        localStorage.setItem('sixapples.migBannerDismissed', '1');
        document.getElementById('homeMigrationBanner')?.setAttribute('hidden', '');
        loadHome();
        loadBuilds();
        loadSaves();
        loadLocalMods();
        return;
      }

      if (st.phase === 'error' || st.phase === 'canceled') {
        running = false;
        btnStart.disabled = false;
        btnStart.textContent = tr('Start safe migration', 'Iniciar migração segura');
        btnCancelRun.hidden = true;
        progBox.classList.add('is-err');
        toast(st.error || st.message, st.phase === 'canceled' ? 'warn' : 'err');
        return;
      }

      pollTimer = setTimeout(() => pollMigration(taskId), 350);
    } catch (e) {
      running = false;
      btnStart.disabled = false;
      btnCancelRun.hidden = true;
      progBox.classList.add('is-err');
      progPhase.textContent = e.message;
    }
  }

  btnBrowse.onclick = async () => {
    if (running) return;
    btnBrowse.disabled = true;
    try {
      const b = await api('/api/migration/browse', { method: 'POST', body: {} });
      if (!b.ok || b.canceled || !b.path) return;
      const insp = await api('/api/migration/inspect-folder', { method: 'POST', body: { path: b.path } });
      if (!insp.ok || !Array.isArray(insp.sources) || !insp.sources.length) {
        toast(insp.error || tr('No saves, shaders or port found in that folder.', 'Nenhum save, shader ou port encontrado nessa pasta.'), 'warn');
        return;
      }
      for (const s of insp.sources) {
        if (!sources.some(x => x.key === s.key)) sources.unshift(s);
      }
      selectedSource = insp.sources[0];
      renderSources();
      selectSource(selectedSource);
    } catch (e) {
      toast(e.message || 'Erro ao inspecionar pasta.', 'err');
    } finally {
      btnBrowse.disabled = false;
    }
  };

  btnRescan.onclick = () => { if (!running) refreshDiscover(true); };

  btnStart.onclick = async () => {
    if (running || !selectedSource) return;
    const isChecked = (name, defVal = false) => {
      const el = checkList.querySelector(`input[data-mig-opt="${name}"]`);
      return el ? !!el.checked : defVal;
    };
    const tgtVal = targetSelect.value;
    const payload = {
      sourcePath: selectedSource.sourcePath,
      cachePath: selectedSource.cachePath || '',
      dataPath: selectedSource.dataPath || '',
      consoleTarget: selectedSource.consoleTarget || '',
      saveBackupsDir: selectedSource.saveBackupsDir || '',
      gamePath: selectedSource.gamePath || '',
      targetBuildId: tgtVal,
      migrateSaves: isChecked('migrateSaves'),
      migrateSaveBackups: isChecked('migrateSaveBackups'),
      migratePortBinaries: tgtVal === '__import__' ? true : isChecked('migratePortBinaries'),
      migrateShaders: isChecked('migrateShaders'),
      migratePipelines: isChecked('migratePipelines'),
      migrateDstorage: isChecked('migrateDstorage'),
      migrateImages: isChecked('migrateImages'),
      migrateConfigs: isChecked('migrateConfigs'),
      migrateMods: isChecked('migrateMods'),
      migrateGamePath: isChecked('migrateGamePath')
    };

    running = true;
    btnStart.disabled = true;
    btnStart.textContent = tr('Migrating…', 'Migrando…');
    summaryBox.hidden = true;
    progBox.hidden = false;
    progBox.classList.remove('is-done', 'is-err');
    btnCancelRun.hidden = false;
    progPhase.textContent = tr('Preparing safe copy…', 'Preparando cópia segura…');
    progPct.textContent = '3%';
    progBar.style.width = '4%';
    progMeta.textContent = '';

    try {
      const res = await api('/api/migration/start', { method: 'POST', body: payload });
      if (!res.ok || !res.taskId) {
        running = false;
        btnStart.disabled = false;
        btnStart.textContent = tr('Start safe migration', 'Iniciar migração segura');
        btnCancelRun.hidden = true;
        progBox.classList.add('is-err');
        progPhase.textContent = res.error || tr('Failed to start migration.', 'Falha ao iniciar migração.');
        toast(res.error || tr('Failed to start migration.', 'Falha ao iniciar migração.'), 'err');
        return;
      }
      activeTaskId = res.taskId;
      pollMigration(activeTaskId);
    } catch (e) {
      running = false;
      btnStart.disabled = false;
      btnStart.textContent = tr('Start safe migration', 'Iniciar migração segura');
      btnCancelRun.hidden = true;
      toast(e.message, 'err');
    }
  };

  btnCancelRun.onclick = async () => {
    if (!activeTaskId) return;
    btnCancelRun.disabled = true;
    await api('/api/migration/cancel', { method: 'POST', body: { taskId: activeTaskId } }).catch(() => {});
  };

  const closeMig = () => { if (!running) { clearTimeout(pollTimer); backdrop.classList.add('hidden'); } };
  btnClose.onclick = closeMig;
  btnCancel.onclick = closeMig;
  backdrop.addEventListener('click', e => { if (e.target === backdrop) closeMig(); });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && !backdrop.classList.contains('hidden')) closeMig();
  });

  ['btnOpenMigrateTop', 'btnOpenMigrateBuilds', 'btnOpenMigrateSaves'].forEach(id => {
    document.getElementById(id)?.addEventListener('click', openMigrationModal);
  });

  async function runExportDiagnostics(btn, statusEl) {
    if (!btn) return;
    const prevText = btn.textContent;
    btn.disabled = true;
    btn.textContent = tr('Generating ZIP…', 'Gerando ZIP…');
    if (statusEl) statusEl.textContent = tr('Collecting logs and configs…', 'Coletando logs e configurações…');
    try {
      const r = await api('/api/diagnostics/export', { method: 'POST', body: { openFolder: true } });
      if (!r || !r.ok) throw new Error((r && r.error) || tr('Failed to export diagnostics.', 'Falha ao gerar diagnóstico.'));
      const msg = `${r.fileName} (${r.sizeLabel})`;
      if (statusEl) statusEl.textContent = tr('Saved: ', 'Gerado: ') + msg;
      toast(tr('Diagnostic ZIP created: ', 'ZIP de diagnóstico criado: ') + msg, 'ok');
    } catch (e) {
      if (statusEl) statusEl.textContent = e.message || tr('Export failed.', 'Falha ao gerar diagnóstico.');
      toast(e.message || tr('Export failed.', 'Falha ao gerar diagnóstico.'), 'err');
    } finally {
      btn.disabled = false;
      btn.textContent = prevText;
    }
  }

  const prefsDiagBtn = document.getElementById('prefsExportDiag');
  const prefsDiagStatus = document.getElementById('prefsDiagStatus');
  if (prefsDiagBtn) prefsDiagBtn.addEventListener('click', () => runExportDiagnostics(prefsDiagBtn, prefsDiagStatus));
  const migDiagBtn = document.getElementById('migExportDiag');
  if (migDiagBtn) migDiagBtn.addEventListener('click', () => runExportDiagnostics(migDiagBtn, null));

  setTimeout(() => window.checkHomeMigrationBanner?.(), 1300);
})();

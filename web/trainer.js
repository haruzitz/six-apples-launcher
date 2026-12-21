(() => {
  let trainerState = null;

  async function apiPost(url, body) {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body || {})
    });
    return await res.json();
  }

  async function apiGet(url) {
    const res = await fetch(url);
    return await res.json();
  }

  function currentBuildId() {
    if (typeof state !== 'undefined' && state && state.selectedBuild) return state.selectedBuild;
    return '';
  }

  function updateSummaryUi(data) {
    const installed = !!data.installed;
    const enabled = !!data.enabled;
    const diag = data.diagnostics || {};
    const ver = data.version || '1.0.0';
    const synced = typeof diag.syncedBuildsCount === 'number' ? diag.syncedBuildsCount : 0;
    const hotkey = data.hotkey || 'F6';

    const badge = document.getElementById('trainerTabBadge');
    if (badge) {
      if (installed && enabled) {
        badge.hidden = false;
        badge.textContent = 'ON';
        badge.title = `Six Apples Trainer v${ver} ativo (${hotkey})`;
      } else if (installed && !enabled) {
        badge.hidden = false;
        badge.textContent = 'OFF';
        badge.title = `Six Apples Trainer v${ver} desligado`;
      } else {
        badge.hidden = true;
      }
    }

    const card = document.getElementById('trainerInstalledCard');
    if (!card) return;
    card.innerHTML = `
      <div class="trainer-card-row">
        <div class="trainer-card-info">
          <div class="trainer-card-title">
            <strong>Six Apples Trainer</strong>
            <span class="trainer-ver ${installed && enabled ? '' : 'off'}">${installed ? (enabled ? `v${ver} · Ativo` : `v${ver} · Desligado`) : 'Não instalado'}</span>
          </div>
          <p class="muted" style="margin:4px 0 0">${installed
            ? `Instalado · Ativo em ${synced} port(s) · Tecla ${hotkey} · Modo história offline (VISE Luau)`
            : 'Mod menu oficial integrado ao Six Apples Launcher (VISE Luau). Clique em Instalar para ativar.'}</p>
        </div>
        <div class="trainer-card-actions">
          <button type="button" class="primary-btn small" id="trCardOpen">Configurar</button>
          ${installed
            ? `<button type="button" class="outline-btn small" id="trCardToggle">${enabled ? 'Desligar' : 'Ligar'}</button>
               <button type="button" class="ghost-btn small" id="trCardRepair">Reparar</button>`
            : `<button type="button" class="outline-btn small" id="trCardInstall">Instalar</button>`}
        </div>
      </div>
    `;

    document.getElementById('trCardOpen')?.addEventListener('click', () => {
      document.querySelector('.tab[data-view="trainer"]')?.click();
    });
    document.getElementById('trCardToggle')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/toggle', { enabled: !enabled });
      window.refreshTrainerSummary();
      if (document.getElementById('view-trainer')?.classList.contains('active')) loadTrainer();
    });
    document.getElementById('trCardRepair')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/repair', {});
      window.refreshTrainerSummary();
    });
    document.getElementById('trCardInstall')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/install', {});
      window.refreshTrainerSummary();
    });
  }

  function renderTrainer(data) {
    trainerState = data;
    updateSummaryUi(data);
    const root = document.getElementById('trainerDesk');
    if (!root) return;

    const installed = !!data.installed;
    const enabled = !!data.enabled;
    const diag = data.diagnostics || {};
    const mods = data.modules || {};
    const upd = data.update || {};
    const conflicts = diag.hotkeyConflicts || [];
    const profileId = data.profileId || 'default';
    const adultOn = !!(data.adultProfiles && data.adultProfiles[profileId]);

    const modLabels = [
      ['player', 'Jogador & Economia'],
      ['vehicles', 'Veículos & Carros Voadores (D02)'],
      ['combat', 'Combate, Rolamento (D06) & Deitar (D07)'],
      ['bodyguards', 'Guarda-Costas Persistentes (D03)'],
      ['emotes', 'Emotes & FortVIemote (D05)'],
      ['world', 'Mundo, Hotéis (D04) & Sandbox'],
      ['director', 'Diretor, FPV (D01) & Editor 6-Eixos'],
      ['hud', 'HUD, Velocímetro & Temas']
    ];

    const conflictsHtml = conflicts.length
      ? conflicts.map(c => `<div class="trainer-warn">⚠ Conflito: <b>${c.key}</b> colide com ${c.with}. Sugestão livre: <code>${c.suggestion}</code></div>`).join('')
      : `<div class="trainer-ok">✓ Nenhum conflito detectado com F7, F10, F4, Insert ou F8.</div>`;

    root.innerHTML = `
      <div class="trainer-header">
        <div>
          <span class="eyebrow">SIX APPLES · MOD MENU OFFLINE SOLO</span>
          <h2>Six Apples Trainer ${installed ? `<small class="trainer-ver">v${data.version || '1.0.0'} · ${data.channel || 'stable'}</small>` : '<small class="trainer-ver off">Não instalado</small>'}</h2>
          <p class="muted">Integração nativa via VISE Luau. Modo história offline apenas. Sem alteração direta de saves.</p>
        </div>
        <div class="trainer-actions">
          ${!installed
            ? `<button type="button" class="primary-btn small" id="trBtnInstall">Instalar Trainer</button>`
            : `<button type="button" class="outline-btn small" id="trBtnToggle">${enabled ? 'Desligar' : 'Ligar'}</button>
               <button type="button" class="outline-btn small" id="trBtnRepair">Reparar</button>
               <button type="button" class="ghost-btn small" id="trBtnCheckUpd">Verificar atualizações</button>
               ${data.hasBackup ? `<button type="button" class="ghost-btn small" id="trBtnRollback">Reverter versão</button>` : ''}
               <button type="button" class="ghost-btn small" id="trBtnUninstall">Remover (manter perfis)</button>`}
        </div>
      </div>

      <div class="grid-2 trainer-grid">
        <div class="panel">
          <h3 class="panel-title">Configuração &amp; Perfil</h3>
          <div class="trainer-form">
            <label>Idioma inicial
              <select id="trSelLang" class="select">
                ${['en-US','pt-BR','es-ES','fr-FR','de-DE','it-IT','ru-RU','tr-TR','zh-Hans','ja-JP','ko-KR'].map(l =>
                  `<option value="${l}" ${data.language === l ? 'selected' : ''}>${l}</option>`
                ).join('')}
              </select>
            </label>
            <label>Tema
              <select id="trSelTheme" class="select">
                ${['graphite_apple','coastal_dusk','ocean_drive_cream','orchard_daylight','midnight_mint','vice_neon_night','amber_sunset','slate_minimal','high_contrast_dark','high_contrast_light','keys_azure','coral_noir'].map(t =>
                  `<option value="${t}" ${data.theme === t ? 'selected' : ''}>${t}</option>`
                ).join('')}
              </select>
            </label>
            <label>Canal de atualização
              <select id="trSelChannel" class="select">
                <option value="stable" ${data.channel === 'stable' ? 'selected' : ''}>Estável (stable)</option>
                <option value="preview" ${data.channel === 'preview' ? 'selected' : ''}>Prévia (preview)</option>
              </select>
            </label>
            <label>Tecla de abertura (menu)
              <input id="trInputHotkey" class="text-input" value="${data.hotkey || 'F6'}" maxlength="16" />
            </label>
            <label class="switch-row">
              <input type="checkbox" id="trChkEco" ${data.ecoMode ? 'checked' : ''} />
              <span>Modo econômico (reduz blur e transições)</span>
            </label>
            <label class="switch-row">
              <input type="checkbox" id="trChkAutoCheck" ${data.autoCheckUpdates ? 'checked' : ''} />
              <span>Consultar atualizações automaticamente (sem instalar sozinho)</span>
            </label>
            <div class="trainer-btn-row">
              <button type="button" class="primary-btn small" id="trBtnSave">Salvar preferências</button>
              <button type="button" class="ghost-btn small" id="trBtnRestore">Restaurar padrões</button>
            </div>
          </div>
        </div>

        <div class="panel">
          <h3 class="panel-title">Diagnóstico &amp; Compatibilidade</h3>
          <div class="spec-list">
            <div class="spec-row"><span>VISE Core</span><b>${diag.viseInstalled ? '✓ Presente' : '— Ausente na build selecionada'}</b></div>
            <div class="spec-row"><span>VISE Luau</span><b>${diag.viseLuauInstalled ? '✓ Presente' : '— Ausente'}</b></div>
            <div class="spec-row"><span>Overlay DX12 (enable_overlay)</span><b>${diag.overlayEnabled ? '✓ Ativo' : '— Inativo'}</b></div>
            <div class="spec-row"><span>FortVIemote detectado</span><b>${diag.fortviemoteDetected ? '✓ Priorizado na aba Emotes' : '— Não detectado'}</b></div>
            <div class="spec-row"><span>Kerosene detectado</span><b>${diag.keroseneDetected ? '✓ Convivência protegida (F4)' : '— Não detectado'}</b></div>
            <div class="spec-row"><span>Última consulta de update</span><b>${upd.checkedAt ? new Date(upd.checkedAt).toLocaleString() : 'Nunca'}${upd.offline ? ' (offline)' : ''}</b></div>
            <div class="spec-row"><span>Revisão da config</span><b>#${data.revision || 1}</b></div>
          </div>
          <div class="trainer-conflicts">${conflictsHtml}</div>
        </div>
      </div>

      <div class="grid-2 trainer-grid">
        <div class="panel">
          <h3 class="panel-title">Módulos ativos</h3>
          <div class="trainer-modules">
            ${modLabels.map(([k, label]) => `
              <label class="switch-row">
                <input type="checkbox" data-tr-mod="${k}" ${mods[k] !== false ? 'checked' : ''} />
                <span>${label}</span>
              </label>`).join('')}
          </div>
        </div>

        <div class="panel">
          <h3 class="panel-title">Seção 18+ local (opcional)</h3>
          <p class="muted">Desligada por padrão por perfil. Apenas modelos ficcionais adultos elegíveis. Sem miniaturas explícitas e sem persistência em saves.</p>
          <label class="switch-row">
            <input type="checkbox" id="trChkAdult" ${adultOn ? 'checked' : ''} />
            <span>Habilitar seção 18+ no perfil <code>${profileId}</code> (confirmo uso adulto local)</span>
          </label>
          <p class="muted" id="trFeedback" role="status"></p>
        </div>
      </div>
    `;

    const setMsg = (txt) => { const el = document.getElementById('trFeedback'); if (el) el.textContent = txt; };

    document.getElementById('trBtnInstall')?.addEventListener('click', async () => {
      const r = await apiPost('/api/trainer/install', {});
      setMsg(r.message || r.error || '');
      loadTrainer();
    });
    document.getElementById('trBtnRepair')?.addEventListener('click', async () => {
      const r = await apiPost('/api/trainer/repair', {});
      setMsg(r.message || r.error || '');
      loadTrainer();
    });
    document.getElementById('trBtnToggle')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/toggle', { enabled: !enabled });
      loadTrainer();
    });
    document.getElementById('trBtnCheckUpd')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/check-updates', {});
      setMsg('Consulta de atualizações concluída.');
      loadTrainer();
    });
    document.getElementById('trBtnRollback')?.addEventListener('click', async () => {
      const r = await apiPost('/api/trainer/rollback', {});
      setMsg(r.message || r.error || '');
      loadTrainer();
    });
    document.getElementById('trBtnUninstall')?.addEventListener('click', async () => {
      const r = await apiPost('/api/trainer/uninstall', { preserveProfiles: true });
      setMsg(r.message || r.error || '');
      loadTrainer();
    });
    document.getElementById('trBtnRestore')?.addEventListener('click', async () => {
      await apiPost('/api/trainer/restore-defaults', {});
      setMsg('Configurações restauradas para o padrão.');
      loadTrainer();
    });
    document.getElementById('trBtnSave')?.addEventListener('click', async () => {
      const modules = {};
      root.querySelectorAll('[data-tr-mod]').forEach(ch => { modules[ch.dataset.trMod] = ch.checked; });
      const adultChecked = !!document.getElementById('trChkAdult')?.checked;
      await apiPost('/api/trainer/settings', {
        language: document.getElementById('trSelLang')?.value || 'en-US',
        theme: document.getElementById('trSelTheme')?.value || 'graphite_apple',
        channel: document.getElementById('trSelChannel')?.value || 'stable',
        hotkey: document.getElementById('trInputHotkey')?.value || 'F6',
        ecoMode: !!document.getElementById('trChkEco')?.checked,
        autoCheckUpdates: !!document.getElementById('trChkAutoCheck')?.checked,
        modules,
        adultOptIn: adultChecked,
        adultConsentConfirmed: adultChecked
      });
      setMsg('Preferências salvas e sincronizadas.');
      loadTrainer();
    });
  }

  window.refreshTrainerSummary = async function refreshTrainerSummary() {
    try {
      const b = encodeURIComponent(currentBuildId());
      const data = await apiGet('/api/trainer?build=' + b);
      trainerState = data;
      updateSummaryUi(data);
    } catch (e) { /* silent on initial poll */ }
  };

  window.loadTrainer = async function loadTrainer() {
    try {
      const b = encodeURIComponent(currentBuildId());
      const data = await apiGet('/api/trainer?build=' + b);
      renderTrainer(data);
    } catch (e) {
      const root = document.getElementById('trainerDesk');
      if (root) root.innerHTML = `<div class="panel"><p class="muted">Erro ao carregar Six Apples Trainer: ${e.message}</p></div>`;
    }
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => { setTimeout(() => window.refreshTrainerSummary(), 400); });
  } else {
    setTimeout(() => window.refreshTrainerSummary(), 400);
  }
})();

/* Servidores AmericasM na aba Online. A lista só é lida quando a aba abre (no máximo uma vez por minuto) ou em Atualizar. */
(() => {
  const box = document.getElementById('americasmDesk');
  const tab = document.querySelector('[data-view="online"]');
  if (!box || !tab) return;
  const t = (en, pt) => window.haruTr(en, pt);
  let servers = null, installed = true, failed = false, loading = false, readAt = 0;

  box.innerHTML = `
    <header>
      <h2></h2>
      <div class="view-tools">
        <input id="americasmSearch" class="text-input" type="search" />
        <button type="button" id="americasmRefresh" class="outline-btn small"></button>
      </div>
    </header>
    <p class="amIntro"></p>
    <div class="amGet" hidden><span></span><a class="primary-btn small" href="https://americasm.tech/download" target="_blank" rel="noreferrer"></a></div>
    <p class="amStatus" role="status"></p>
    <div class="amList"></div>`;
  const find = selector => box.querySelector(selector);
  const search = find('#americasmSearch'), refresh = find('#americasmRefresh');
  const status = find('.amStatus'), list = find('.amList'), get = find('.amGet');

  // Nomes e descrições são escritos por quem cria o servidor: sempre como texto, nunca como HTML.
  function add(parent, tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    parent.append(node);
    return node;
  }

  function row(server, index) {
    const full = server.maxPlayers > 0 && server.players >= server.maxPlayers;
    const line = add(list, 'div', 'amRow');
    const count = add(line, 'div', 'amCount' + (server.players ? ' live' : ''));
    add(count, 'strong', '', server.players);
    if (server.maxPlayers) add(count, 'small', '', '/ ' + server.maxPlayers);
    const info = add(line, 'div', 'amInfo');
    const head = add(info, 'div', 'amName');
    add(head, 'strong', '', server.name).id = 'amName' + index;
    if (server.whitelisted) add(head, 'span', 'badge warn', 'Whitelist').title =
      t('This server picks its players: you need to be accepted.', 'Este servidor escolhe os jogadores: é preciso ser aceito.');
    if (full) add(head, 'span', 'badge', t('Server full', 'Cheio'));
    if (server.tags.length) add(info, 'div', 'amTags', server.tags.join(' · '));
    if (server.description) add(info, 'div', 'amText', server.description);
    const button = add(line, 'button', 'primary-btn small', t('Join server', 'Entrar'));
    button.type = 'button';
    button.id = 'amJoin' + index;
    button.setAttribute('aria-labelledby', button.id + ' amName' + index);
    button.disabled = !installed || full;
    button.onclick = () => join(server.id, button);
  }

  function render() {
    find('h2').textContent = t('AmericasM servers', 'Servidores AmericasM');
    find('.amIntro').textContent = t(
      'Open servers from americasm.tech. Join opens AmericasM, which starts the game with its own port and settings, not the port selected above.',
      'Servidores abertos do americasm.tech. Entrar abre o AmericasM, que inicia o jogo com o port e os ajustes dele, não com o port escolhido acima.');
    search.placeholder = t('Search servers…', 'Buscar servidores…');
    search.setAttribute('aria-label', search.placeholder);
    refresh.textContent = t('Refresh servers', 'Atualizar');
    refresh.disabled = loading;
    get.hidden = installed;
    get.querySelector('span').textContent = t(
      'AmericasM was not found on this PC. Install it, then refresh this list to join a server.',
      'O AmericasM não foi encontrado neste PC. Instale e atualize esta lista para entrar em um servidor.');
    get.querySelector('a').textContent = t('Get AmericasM', 'Baixar AmericasM');

    const words = search.value.toLowerCase().split(/\s+/).filter(Boolean);
    const shown = (servers || []).filter(s => {
      const text = [s.name, ...s.tags, s.description].join(' ').toLowerCase();
      return words.every(word => text.includes(word));
    });
    const notes = [];
    if (loading) notes.push(t('Reading the server list…', 'Lendo a lista de servidores…'));
    else if (failed) {
      notes.push(t('The list from americasm.tech could not be read. Check your connection and refresh.',
        'Não foi possível ler a lista do americasm.tech. Confira sua conexão e atualize.'));
      if (servers) notes.push(t('This is the last list that was read.', 'Esta é a última lista lida.'));
    } else if (servers && !servers.length) notes.push(t('No server is open right now.', 'Nenhum servidor aberto agora.'));
    else if (servers && !shown.length) notes.push(t('No server matches this search.', 'Nenhum servidor corresponde à busca.'));
    else if (servers) notes.push(
      t('Open servers:', 'Servidores abertos:') + ' ' + servers.length,
      t('Players online:', 'Jogadores online:') + ' ' + servers.reduce((sum, s) => sum + s.players, 0));
    status.textContent = notes.join(failed ? ' ' : ' · ');
    status.classList.toggle('failed', failed && !loading);
    list.replaceChildren();
    shown.forEach(row);
  }

  async function load() {
    if (loading) return;
    loading = true;
    render();
    try {
      const data = await api('/api/americasm/servers');
      installed = data.installed;
      failed = !data.ok;
      if (data.ok) servers = data.servers;
    } catch { failed = true; }
    readAt = failed ? 0 : Date.now();
    loading = false;
    render();
  }

  async function join(id, button) {
    button.disabled = true;
    const reasons = {
      running: () => t('Close the game before joining a server.', 'Feche o jogo antes de entrar em um servidor.'),
      missing: () => t('AmericasM was not found on this PC. Install it, then refresh this list to join a server.',
        'O AmericasM não foi encontrado neste PC. Instale e atualize esta lista para entrar em um servidor.')
    };
    try {
      const result = await api('/api/americasm/join', { method: 'POST', body: { id } });
      if (result.ok) toast(t('Opening AmericasM…', 'Abrindo o AmericasM…'), 'ok');
      else toast((reasons[result.reason] || (() => t('AmericasM could not be opened.', 'Não foi possível abrir o AmericasM.')))(), 'err');
    } catch { toast(t('AmericasM could not be opened.', 'Não foi possível abrir o AmericasM.'), 'err'); }
    button.disabled = false;
  }

  search.oninput = render;
  refresh.onclick = load;
  tab.addEventListener('click', () => { if (Date.now() - readAt > 60000) load(); });
  window.addEventListener('language-ready', render);
  render();
})();

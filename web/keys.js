(()=>{
const root=document.querySelector('#tk'), video=document.querySelector('#gameVideo'), box=video.querySelector('div');
const t=(en,pt)=>document.documentElement.lang.startsWith('pt')?pt:en;
const names={foot:'A pé',native:'Ações nativas',common:'Geral',aim:'Mira',vehicle:'Veículos',car:'Carro',motorbike:'Moto',bicycle:'Bicicleta',boat:'Barco',heli:'Helicóptero',plane:'Avião',passenger:'Passageiro',menu:'Menus',map:'Mapa',mouse:'Mouse',options:'Opções',groups:'Grupos',pool_ball:'Sinuca · bola',pool_cue:'Sinuca · taco',radio:'Rádio',wheel:'Roda',talk:'Conversa',radio_tabs:'Rádio · abas',radio_episodes:'Rádio · episódios'};
const human=s=>settingText(s.replace(/_/g,' ').replace(/([a-z])([A-Z])/g,'$1 $2').replace(/^./,c=>c.toUpperCase()));
const title=s=>t(({foot:'On foot',native:'Native actions',heli:'Helicopter'})[s]||human(s),names[s]||human(s));
const labels={'@LS_UP':['Forward','Frente'],'@LS_DOWN':['Back','Trás'],'@LS_LEFT':['Left','Esquerda'],'@LS_RIGHT':['Right','Direita'],JUMP:['Jump','Pular'],SPRINT:['Sprint','Correr'],DUCK:['Crouch','Agachar'],ENTER:['Enter vehicle','Entrar no veículo'],CONTEXT:['Interact','Interagir'],COVER:['Cover','Cobertura'],RELOAD:['Reload','Recarregar'],'tap:key:Tab':['Holster','Guardar'],'key:C':['Look behind','Olhar para trás']};
let group='foot',data,sections,query='',busy=false,version='',vBusy=false,vVersion='';
const dialog=document.createElement('dialog');
dialog.id='tkEdit'; document.body.append(dialog);
const post=body=>({method:'POST',body});
const conflict=()=>t('File changed elsewhere. Review and retry.','Arquivo alterado externamente. Confira e tente novamente.');
function parse(raw){
 const result=Object.create(null);let list,section;
 raw.split('\n').forEach((line,i)=>{
   const header=line.match(/^\s*\[([\w.]+)/);
   if(header){
     section=header[1];list=result[section]??=[];
     list.parent=line.match(/:\s*([\w-]+)/)?.[1]||'common';return
   }
   const m=line.match(/^\s*(@?[\w.]+)\s*=\s*([^#\r]*)/);
   if(list&&m)list.push({section,line:String(i),key:m[1],value:m[2].trim()});
 });return result;
}
function draw(){
 if(data.status!=='ready'){
   const msg={missing:t('Select the game folder first.','Selecione a pasta do jogo.'),unknown:t('Unrecognized loader or incomplete installation. Check the official installer.','DLL desconhecida ou instalação incompleta. Confira o instalador oficial.'),install:t('Close the game. The official installer backs up the FidelityFX loader and installs TrueKeys in the shared game folder. Requires a compatible build with raw mouse input.','Feche o jogo. O instalador oficial guarda a DLL original do FidelityFX e instala o TrueKeys na pasta compartilhada do jogo. Requer uma build compatível com entrada bruta do mouse.')};
   root.innerHTML=`<h2>TrueKeys · 0.4.1</h2><p>${esc(msg[data.status]||data.error||'')}</p><button class="primary-btn">${data.status==='install'?t('Install for all builds','Instalar para todas as builds'):t('Check again','Verificar novamente')}</button>`;
   root.querySelector('button').onclick=()=>refresh(data.status==='install'?{action:'install'}:null,true);return;
 }
 sections=parse(data.raw);
 const order=[...new Set(['foot','native','aim','common','mouse',...Object.keys(sections)])].filter(k=>sections[k]);
 if(!sections[group])group=order[0];
 const scroll=root.querySelector('aside')?.scrollTop||0, y=root.querySelector('.tkRows')?.scrollTop||0;
 root.innerHTML=`<header><h2>${t('Keyboard & mouse','Teclado e mouse')}</h2><span>● TrueKeys ${esc(data.release)} · ${t('Shared profile','Perfil compartilhado')}</span></header>
 <div class="tkGrid"><aside>${order.map(s=>`<button data-group="${esc(s)}" aria-pressed="${group===s}">${esc(title(s))}</button>`).join('')}</aside>
 <article><header><h2>${esc(title(group))}</h2><input type="search" class="text-input" placeholder="${t('Filter this section','Filtrar esta seção')}"></header>
 <div class="tkBoard"></div><div class="tkRows"></div></article></div>
 <footer>${t('Select a row to edit · Changes saved to truekeys.ini · Native actions also apply on foot','Selecione uma linha para editar · Alterações salvas em truekeys.ini · Ações nativas também valem a pé')}</footer>`;
 root.querySelector('aside').scrollTop=scroll;
 root.querySelectorAll('[data-group]').forEach(b=>b.onclick=()=>{group=b.dataset.group;query='';draw();root.querySelector('.tkRows').scrollTop=0});
 const input=root.querySelector('input');input.value=query;input.oninput=()=>{query=input.value;rows()};
 rows();root.querySelector('.tkRows').scrollTop=y;
}
function rows(){
 const rows=root.querySelector('.tkRows'), board=root.querySelector('.tkBoard');
 const setting=['mouse','groups','options'].includes(group);
 const list=[...sections[group]];
 if(!setting&&group!=='native'){
   const visited=new Set([group]);
   let parent=sections[group].parent;
   while(sections[parent]&&!visited.has(parent)){
     visited.add(parent);
     const used=new Set(list.map(x=>x.key.toLowerCase()));
     list.push(...sections[parent].filter(x=>!used.has(x.key.toLowerCase())));
     parent=sections[parent].parent;
   }
 }
 const diagram=['1234567890','QWERTYUIOP','ASDFGHJKL','ZXCVBNM'].map(s=>[...s]).concat([['LShift','LCtrl','Space','Mouse1','Mouse2','Mouse3']]);
 board.hidden=setting;
 board.innerHTML=diagram.map(row=>'<div>'+row.map(k=>`<kbd class="${list.some(r=>r.key===k)?'used':''}">${k}</kbd>`).join('')+'</div>').join('');
 rows.replaceChildren();
 for(const r of list){
   const first=r.value.split(/\s/)[0],label=setting?human(r.key):labels[first]?t(...labels[first]):human(first||t('Unbound','Livre'));
   if(![r.key,r.value,label].join(' ').toLowerCase().includes(query.toLowerCase()))continue;
   const b=document.createElement('button');
   b.innerHTML=`<span>${esc(label)}${r.section!==group?' · '+esc(title(r.section)):''}<small>${esc(setting?r.key:r.value)}</small></span><kbd>${esc(setting?r.value:r.key)}</kbd>`;
   b.onclick=()=>edit(r,setting);
   b.onmouseenter=b.onfocus=()=>board.querySelectorAll('kbd').forEach(k=>k.classList.toggle('lit',k.textContent===r.key));
   rows.append(b);
 }
 if(!rows.children.length)rows.textContent=t('No bindings here. Check the parent context.','Nenhum vínculo aqui. Confira o contexto geral.');
}
function edit(r,setting){
 dialog.innerHTML=`<h2>${esc(title(r.section))} · ${esc(r.key)}</h2>
 <label>${setting?esc(human(r.key)):t('Press a key or mouse button','Pressione uma tecla ou botão do mouse')}<input class="text-input" ${setting?'':'readonly'}></label>
 <details><summary>${t('Action sequence','Sequência de ações')}</summary><textarea rows="5"></textarea></details>
 <p></p><button class="ghost-btn">${t('Cancel','Cancelar')}</button> <button class="primary-btn">${t('Save','Salvar')}</button>`;
 const input=dialog.querySelector('input'),area=dialog.querySelector('textarea'),hint=dialog.querySelector('p');
 input.value=setting?r.value:r.key;area.value=r.value;area.parentElement.hidden=setting;
 if(r.section!==group)hint.before(document.createTextNode(t('Inherited binding. Editing it also affects other contexts using this section.','Tecla herdada. Editá-la afeta os outros contextos que usam esta seção.')));
 if(r.section==='native')hint.before(document.createTextNode(t('Close the game before changing native actions.','Feche o jogo antes de alterar ações nativas.')));
 const choose=k=>{if(!k)return; input.value=k;hint.textContent=sections[r.section].some(x=>x!==r&&x.key===k)?t('Already used here. Both actions may run.','Já usada aqui. As duas ações podem ocorrer.'):''};
 if(!setting){
   input.onkeydown=e=>{
     if(e.code==='Escape')return;
     e.preventDefault();
     const k=({ShiftLeft:'LShift',ShiftRight:'RShift',ControlLeft:'LCtrl',ControlRight:'RCtrl',AltLeft:'LAlt',AltRight:'RAlt'})[e.code]||e.code.replace(/^(Key|Digit|Arrow)/,'').replace(/^Numpad/,'Num');
     if(/^(?:[A-Z0-9]|F(?:[1-9]|1\d|2[0-4])|Num\d|[LR](?:Alt|Shift|Ctrl)|Space|Tab|Enter|Up|Down|Left|Right|Delete|Backspace|PageUp|PageDown|Comma|Period|CapsLock)$/.test(k))choose(k);
     else hint.textContent=t('Unsupported key','Tecla não suportada');
   };
   input.onmousedown=e=>{e.preventDefault();choose(['Mouse1','Mouse3','Mouse2','Mouse4','Mouse5'][e.button])};
   input.oncontextmenu=e=>e.preventDefault();
   input.onwheel=e=>{e.preventDefault();choose(e.deltaY<0?'WheelUp':'WheelDown')};
 }
 dialog.querySelector('.ghost-btn').onclick=()=>dialog.close();
 dialog.querySelector('.primary-btn').onclick=()=>{dialog.close();refresh({action:'edit',line:r.line,version:data.version,key:setting?r.key:input.value,value:setting?input.value:area.value})};
 dialog.showModal(); input.focus();
}
async function refresh(body,force){
 if(busy&&body){setTimeout(()=>refresh(body,force),100);return}
 if(busy||(!body&&(dialog.open||!root.offsetWidth||(!force&&root.contains(document.activeElement)&&document.activeElement.tagName==='INPUT'))))return;
 busy=true;
 if(body){root.inert=true;if(body.action==='install')root.querySelector('button').textContent=t('Installing…','Instalando…')}
 try{
   let next=await api('/api/keys',body?post(body):undefined);
   if(next.status==='conflict'||next.error){toast(next.error||conflict(),'warn');if(body)next=await api('/api/keys')}
   const id=next.status+next.release+next.version+document.documentElement.lang;
   if(!body&&dialog.open)return;
   if(force||body||version!==id){data=next;draw();version=id}
 }catch(e){toast(e.message,'err');version=''}finally{busy=false;root.inert=false}
}
async function graphics(body){
 if(vBusy||!video.open||!video.offsetWidth)return;
 vBusy=true;
 try{
 const d=await api('/api/video',body?post(body):undefined);
 if(d.error||d.status==='conflict'){toast(d.error||conflict(),'warn');vVersion='';return}
 if(d.status==='missing'){box.textContent=t('Save settings in game first.','Salve as configurações no jogo primeiro.');vVersion='';return}
 const id=d.version+document.documentElement.lang;
 if(!body&&id===vVersion)return;
 vVersion=id;
 box.innerHTML='<p>'+t('Latest game profile · Close the game before editing.','Último perfil do jogo · Feche o jogo antes de editar.')+'</p>';
 for(const [key,val] of Object.entries(d.values)){
  const row=document.createElement('div');row.className='spec-row';
  row.innerHTML=`<span>${esc(human(key))}</span><strong>${esc(settingText(val,true))}</strong>`;
  const options={hdr:['true','false'],hdrFilmicMode:['true','false'],desiredFPS:['30','60']}[key];
  if(options||['gamma','hdrIntensity','hdrBlackLevels'].includes(key)){
    const button=document.createElement('button');button.className='ghost-btn small';button.textContent=t('Edit','Editar');
    button.onclick=()=>{const value=prompt(human(key)+' · '+(options?.join(' / ')||(key==='gamma'?'0–30':'0–100')),val);if(value!==null&&value!==val)graphics({version:d.version,key,value})};row.append(button);
  }box.append(row);
 }
 }catch(e){box.textContent=e.message;vVersion=''}finally{vBusy=false}
}
video.ontoggle=()=>graphics();
function poll(){if(!document.hidden&&document.getElementById('view-keys')?.classList.contains('active')){refresh();graphics()}}
document.querySelector('#tabStrip').addEventListener('click',poll);
window.addEventListener('focus',poll);window.addEventListener('language-ready',poll);
setInterval(poll,4000);
})();

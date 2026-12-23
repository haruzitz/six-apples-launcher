(() => {
 const el=id=>document.getElementById(id);
 const t=(en,pt)=>document.documentElement.lang.startsWith('pt')?pt:en;
 const go=id=>document.querySelector('[data-view="'+id+'"]').click();
 const intro=el('intro'), modal=el('welcome');

 const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
 const prefs=api('/api/ui/preferences').catch(()=>({sound:false}));
 const start=api('/api/ui/start').catch(()=>({}));

 async function splash(){
   if(!intro)return;
   const video=el('introVideo'), skip=el('skipIntro');
   if(skip)skip.textContent=t('Skip ▸','Pular ▸');
   const settings=await Promise.race([prefs,delay(300)]);
   const still=settings?.motion===false||matchMedia('(prefers-reduced-motion: reduce)').matches;
   const wantSound=!settings||settings.sound!==false;

   let done=false;
   let finishResolve;
   const finished=new Promise(r=>{finishResolve=r});
   const finish=()=>{
     if(done)return;
     done=true;
     window.removeEventListener('keydown',onKey);
     intro.classList.add('fade-out');
     setTimeout(finishResolve,340);
   };
   const onKey=e=>{
     if(e.key==='Escape'||e.key===' '||e.key==='Enter')finish();
   };
   window.addEventListener('keydown',onKey);
   if(skip)skip.onclick=finish;

   if(!video){
     await delay(400);
     finish();
     await finished;
     return;
   }

   video.addEventListener('ended',finish,{once:true});
   video.addEventListener('error',finish,{once:true});

   if(still){
     video.muted=true;
     try{video.currentTime=2.45}catch(_){}
     await delay(750);
     finish();
     await finished;
     return;
   }

   video.muted=!wantSound;
   let fallbackTimer=null;
   try{
     await video.play();
   }catch(_){
     // Fallback if WebView autoplay policy requires muted video first
     video.muted=true;
     video.play().catch(finish);
     if(wantSound){
       fallbackTimer=setTimeout(()=>{
         if(done)return;
         const bite=new Audio('assets/apple-1.mp3');
         bite.volume=0.45;
         bite.play().catch(()=>{});
       },1140);
     }
   }

   await Promise.race([finished,delay(4550)]);
   if(fallbackTimer)clearTimeout(fallbackTimer);
   finish();
   await finished;
 }

 const action=(name,fn,primary=false)=>{
   const btn=document.createElement('button');
   btn.className=primary?'primary-btn':'outline-btn';
   btn.textContent=name;btn.onclick=fn;
   return btn;
 };

 function quick(){
   const box=el('quick');
   if(!box)return;
   box.replaceChildren();

   const activePreset=state.graphicsOverview?.activePreset;
   const presetLabel=(activePreset==='qualidade'||activePreset==='quality')?t('Quality preset · F10 linked','Preset Qualidade · F10 vinculado')
     :(activePreset==='desempenho'||activePreset==='performance')?t('Performance preset · F10 linked','Preset Desempenho · F10 vinculado')
     :(activePreset==='equilibrio'||activePreset==='balanced')?t('Balanced preset · F10 linked','Preset Equilíbrio · F10 vinculado')
     :t('F10 / Native Settings linked','Opções do F10 / Native vinculadas');

   const saveInfo=state.activeSave;
   const saveSub=saveInfo?.hasSave
     ?((saveInfo.mission||t('Saved game','Jogo salvo'))+(saveInfo.percent>=0?' · '+saveInfo.percent+'%':''))
     :(state.autoBackup!==false?t('Auto-backup on Play + 4 ready presets','Backup ao jogar + 4 saves prontos'):t('4 ready save presets available','4 saves prontos disponíveis'));

   const activeModsCount=(state.localMods||[]).filter(m=>m.enabled!==false).length;
   const modsSub=activeModsCount
     ?(activeModsCount+' '+t(activeModsCount===1?'active mod across ports':'active mods across ports',activeModsCount===1?'mod ativo em todos os ports':'mods ativos em todos os ports'))
     :t('1-click PortWatch automatic install','Instalação automática via PortWatch');

   const cards=[
     {
       id:'graphics',
       photo:'assets/photo-14.jpg',
       tag:t('PRESET & F10','PRESET & F10'),
       title:t('In-Game Graphics','Gráficos & Presets'),
       sub:presetLabel
     },
     {
       id:'keys',
       photo:'assets/photo-7.jpg',
       tag:t('CONTROLS','TECLAS PADRÃO'),
       title:t('TrueKeys · Mouse & Keys','Teclas & Mouse'),
       sub:t('24 categories synced across ports','TrueKeys compartilhado em todos os ports')
     },
     {
       id:'saves',
       photo:'assets/photo-11.jpg',
       tag:t('AUTO-BACKUP','SAVES & PRESETS'),
       title:t('Saves & Ready Presets','Saves & Backups'),
       sub:saveSub
     },
     {
       id:'mods',
       photo:'assets/photo-18.jpg',
       tag:t('PORTWATCH VI','MODS PADRÃO'),
       title:t('Installed Mods','Mods Vinculados'),
       sub:modsSub
     },
     {
       id:'trainer',
       photo:'assets/photo-14.jpg',
       tag:t('MOD MENU · F6','MOD MENU · F6'),
       title:'Six Apples Trainer',
       sub:t('v2.0.1 · 5,900+ items · Snow & Seasons','v2.0.1 · 5.900+ itens · 2.957 previews · Neve & Estações')
     }
   ];

   for(const c of cards){
     const btn=document.createElement('button');
     btn.type='button';
     btn.className='qcard';
     btn.onclick=()=>go(c.id);
     btn.innerHTML=`<img src="${c.photo}" alt="" loading="lazy" decoding="async">`+
       `<span class="qcard-tag">${esc(c.tag)}</span>`+
       `<strong>${esc(c.title)}</strong>`+
       `<small>${esc(c.sub)}</small>`;
     box.append(btn);
   }
 }
 window.refreshHomeQuickCards=quick;
 window.openPortFavoritesPicker=()=>choose(false);

 function online(){
   const box=el('onlineDesk'),id=currentPlayableBuild();
   if(!box)return;
   const ready=state.installedBuilds.some(b=>b.id===id&&b.exeExists);
   const mods=onlineMods(id), offline=!!id&&state.offlineBuild===id;
   const checked=!!id&&state.checkedBuild===id;
   const waiting=warmRunning||warmBusy;
   const key=JSON.stringify([id,ready,checked,offline,mods,waiting,document.documentElement.lang,state.installedBuilds.map(b=>[b.id,b.exeExists])]);
   if(box.dataset.key===key)return;
   box.dataset.key=key;
   const title=t('Play online','Jogar online');
   box.innerHTML='<header><h2>'+title+'</h2><span>'+esc(id||t('No port selected','Nenhum port selecionado'))+'</span></header><div class="netGrid"><aside></aside><article></article></div>';
   const side=box.querySelector('aside'),body=box.querySelector('article');
   const builds=state.installedBuilds.filter(b=>b.exeExists);
   for(const b of builds){
     const pick=action(b.name||b.id,()=>{
       state.selectedBuild=b.id;renderHomeBuilds(state.installedBuilds);renderHeroNote();updatePlayButtons();
       window.dispatchEvent(new Event('haru-ready'));online();
     });
     pick.setAttribute('aria-pressed',b.id===id);side.append(pick);
   }
   side.append(action(t('Browse ports','Ver todos os ports'),()=>go('builds')));
   const heading=document.createElement('h3');heading.textContent=t('Before connecting','Antes de conectar');body.append(heading);
   function check(ok,label,value){
     const row=document.createElement('div');row.className='netCheck';
     row.innerHTML='<span>'+esc(label)+'</span><strong class="'+(ok?'pass':'')+'">'+esc(value)+'</strong>';body.append(row);
   }
   check(ready,t('Installed port','Port instalado'),ready?id:t('Select a port','Escolha um port'));
   check(checked&&!offline,t('Story mode plugins','Plugins do modo história'),!ready?'—':!checked?t('Checking…','Verificando…'):offline?t('Offline only','Somente offline'):t('No known blockers','Sem bloqueios conhecidos'));
   check(mods.length,t('Active multiplayer mods','Mods multijogador ativos'),mods.map(m=>m.name||m.id).join(', ')||t('None','Nenhum'));
   const note=document.createElement('p');
   note.textContent=offline?t('Native Settings or ScriptHook VI is installed. Select a separate port without these plugins.','O port tem Native Settings ou ScriptHook VI. Escolha outro port sem esses plugins.'):waiting?t('Wait for precompilation.','Aguarde a pré-compilação.'):t('The multiplayer mod handles connections and rooms.','O mod multijogador gerencia as conexões e as salas.');
   const scope=document.createElement('p');
   scope.textContent=t('Mods use the shared catalog. They may also load in story mode. Check the target port before installing.','Os mods usam o catálogo geral e podem carregar também no modo história. Confira o port de destino antes de instalar.');
   const play=action(title,()=>launchBuild(id,true),true);
   play.disabled=!ready||!checked||offline||!mods.length||waiting;
   const browse=action(t('Find multiplayer mods','Buscar mods multijogador'),()=>{
     for(const field of ['modFilterSearch','modFilterCategory','modFilterCompatibility','modFeature','modFilterState']){
       const node=el(field);if(node)node.value='';
     }
     const cat=el('modFilterCategory');
     if(cat&&[...cat.options].some(o=>o.value==='multiplayer'))cat.value='multiplayer';
     else if(el('modFilterSearch'))el('modFilterSearch').value='multiplayer';
     go('mods');renderMods();
   });
   body.append(note,scope,play,browse);
 }

 async function save(pins){
   const r=await api('/api/ui/start',{method:'POST',body:{pins}});
   if(!r.ok)throw Error(r.error||'Six Apples');
   state.pins=pins;renderHomeBuilds(state.installedBuilds);
 }

 async function choose(first){
   modal.classList.add('library');
   if(!modal.open)modal.showModal();
   modal.innerHTML='<b>SIX APPLES / 02</b><h2>'+t('Which ports will you try?','Quais ports você quer testar?')+'</h2><p>'+t('Pinned first on Home once installed. Nothing downloads here.','Depois de instalados, aparecem primeiro no Início. Nada será baixado aqui.')+'</p>';
   const pins=new Set(state.pins),grid=document.createElement('div'),foot=document.createElement('footer');
   grid.className='pinGrid';
   const count=document.createElement('span');
   const update=()=>count.textContent=pins.size+t(' selected',pins.size===1?' selecionado':' selecionados');update();
   const matches=b=>!!state.hardware?.gpu?.vendor && (b.vendor||[]).includes(state.hardware.gpu.vendor.toLowerCase());
   let filter=state.builds.some(matches);
   const toggle=action('',()=>{filter=!filter;draw()});
   function draw(){
     const catalog=new Map([...state.installedBuilds,...state.builds].map(b=>[b.id,b]));
     const eligible=[...catalog.values()].filter(matches).length;
     if(!eligible)filter=false;
     toggle.textContent=filter?t('Show all','Ver todos')+' · '+catalog.size:t('For my GPU','Para minha GPU')+' · '+eligible;
     toggle.hidden=!eligible;
     gpu.textContent=(state.hardware?.gpu?.name||t('Ports','Ports'))+'  ·  '+(filter?t('For my GPU','Para minha GPU')+' ('+eligible+')':t('All','Todos')+' ('+catalog.size+')');
     grid.replaceChildren();
     for(const b of catalog.values()){
       if(filter&&!matches(b))continue;
       const button=action(b.name||b.id,()=>{
         if(pins.has(b.id))pins.delete(b.id);else pins.add(b.id);
         button.setAttribute('aria-pressed',pins.has(b.id));update();
       });
       button.innerHTML=portCover(b,true);
       button.setAttribute('aria-pressed',pins.has(b.id));grid.append(button);
     }
     if(!grid.children.length)grid.textContent=t('No builds yet. Try again from Favorites.','Sem builds. Tente de novo em Favoritos.');
   }
   foot.append(count,action(first?t('Skip','Pular'):t('Cancel','Cancelar'),()=>modal.close()),action(t('Save','Salvar'),async()=>{
     modal.inert=true;
     try{await save([...pins]);modal.close()}catch(e){foot.append(e.message)}finally{modal.inert=false}
   },true));
   const tools=document.createElement('div');tools.className='pickerTools';
   const gpu=document.createElement('span');tools.append(gpu,toggle);
   modal.append(tools,grid,foot);draw();
   if(!state.builds.length){await loadBuilds();if(grid.isConnected){filter=state.builds.some(matches);draw()}}
 }

 async function boot(){
   await splash();
   const data=await start;
   state.pins=data.pins||[];
   quick();
   if(state.pins.length)renderHomeBuilds(state.installedBuilds);
   if(data.introVersion!==2){
     modal.innerHTML='<b>'+t('BEFORE YOU PLAY','ANTES DE JOGAR')+'</b><h2>'+t('These ports are experimental.','Estes ports são experimentais.')+'</h2><p>'+t('Expect low FPS, visual bugs and crashes. Performance varies by build and GPU.','Você pode encontrar FPS baixo, falhas gráficas e travamentos. O desempenho varia conforme o port e a placa de vídeo.')+'</p><p>'+t('Back up your saves before switching ports. Use your own legal copy of the game. Game files are not included.','Seus saves contam com vínculo em tempo real e backup automático ao jogar. Use sua própria cópia legal do jogo — o Six Apples não inclui arquivos do jogo.')+'</p>';
     modal.append(action(t('Got it','Entendi'),async()=>{
       modal.inert=true;try{await save(state.pins)}catch(e){console.warn(e)}finally{modal.inert=false}
       choose(true);
     },true));
     modal.showModal();
     await new Promise(resolve=>modal.addEventListener('close',resolve,{once:true}));
   }
 }

 el('tabStrip').addEventListener('click',online);
 el('launcherLanguage').addEventListener('change',()=>{quick();online()});
 setInterval(()=>{if(!document.hidden&&el('view-online').classList.contains('active'))online()},2500);
 modal.addEventListener('close',()=>modal.classList.remove('library'));
 modal.addEventListener('cancel',e=>{if(document.body.classList.contains('starting')&&!modal.classList.contains('library'))e.preventDefault()});
 boot().finally(()=>{
   if(intro&&intro.isConnected)intro.remove();
   document.body.classList.remove('starting');
   window.dispatchEvent(new Event('six-start'));
 });
})();

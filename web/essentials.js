(()=>{
 const panel=document.getElementById('essentials');
 const t=(en,pt)=>window.haruTr?window.haruTr(en,pt):(document.documentElement.lang.startsWith('pt')?pt:en);
 const names={keys:'TrueKeys',hook:'ScriptHook VI',native:'Native Settings',icons:'Controller Icons',rpc:'Discord Rich Presence',crash:'ViceCrash (Diagnóstico)'};
 const post=(path,body)=>api(path,{method:'POST',body});
 let last='',busy=false,loading=false,notifiedApp='',lastAppData=null;
 const badge=document.createElement('button');
 badge.id='appUpdateBadge';
 badge.className='primary-btn small';badge.hidden=true;
 document.querySelector('.topbar-actions').prepend(badge);
 badge.onclick=()=>{
   if(badge.dataset.appUpdate){act('app');return;}
   document.querySelector('[data-view=home]').click();panel.scrollIntoView({block:'center'});
 };
 const prefsBtn=document.getElementById('prefsCheckAppUpdate');
 const prefsVer=document.getElementById('prefsAppVersion');
 const prefsStatus=document.getElementById('prefsAppStatus');
 const topUpdBtn=document.getElementById('btnTopLauncherUpdate');
 const topUpdText=document.getElementById('topLauncherUpdateText');
 function syncPrefsApp(d){
   if(!d)return;
   lastAppData=d;
   if(topUpdBtn&&topUpdText){
     topUpdBtn.classList.toggle('has-update',!!d.app);
     topUpdBtn.classList.toggle('is-checking',!!d.appChecking);
     topUpdBtn.disabled=!!d.appChecking;
     if(d.app){
       topUpdText.textContent=t('Update v','Atualizar v')+d.app;
       topUpdBtn.title=t('New Six Apples update available — click to install','Nova atualização do Six Apples disponível — clique para instalar');
     }else if(d.appChecking){
       topUpdText.textContent=t('Checking…','Verificando…');
       topUpdBtn.title=t('Checking GitHub…','Verificando no GitHub…');
     }else if(!d.managed){
       topUpdText.textContent=d.appCurrent&&d.appCurrent!=='dev'?'v'+d.appCurrent:'Dev';
       topUpdBtn.title=t('Local development copy','Versão local (desenvolvimento)');
     }else if(d.appError){
       topUpdText.textContent=d.appCurrent&&d.appCurrent!=='dev'?'v'+d.appCurrent:t('Check update','Atualização');
       topUpdBtn.title=t('Check failed · click to try again','Falha ao verificar · clique para tentar novamente');
     }else{
       topUpdText.textContent=d.appCurrent&&d.appCurrent!=='dev'?'v'+d.appCurrent+' ✓':t('Up to date','Atualizado');
       topUpdBtn.title=t('Six Apples is up to date — click to check again','Six Apples atualizado — clique para verificar novamente');
     }
   }
   if(!prefsBtn||!prefsVer||!prefsStatus)return;
   prefsVer.textContent='Six Apples'+(d.appCurrent&&d.appCurrent!=='dev'?' v'+d.appCurrent:d.appCurrent?' ('+d.appCurrent+')':'');
   if(d.app){
     prefsStatus.textContent=t('New update available: v','Nova versão disponível: v')+d.app;
     prefsBtn.className='primary-btn small';
     prefsBtn.disabled=false;
     prefsBtn.textContent=t('Update to v','Atualizar para v')+d.app;
   }else if(d.appChecking){
     prefsStatus.textContent=t('Checking GitHub…','Verificando no GitHub…');
     prefsBtn.className='outline-btn small';
     prefsBtn.disabled=true;
     prefsBtn.textContent=t('Checking…','Verificando…');
   }else if(!d.managed){
     prefsStatus.textContent=t('Local development copy','Versão local (desenvolvimento)');
     prefsBtn.className='outline-btn small';
     prefsBtn.disabled=false;
     prefsBtn.textContent=t('Check for update','Verificar atualização');
   }else if(d.appError){
     prefsStatus.textContent=t('Check failed · try again','Falha ao verificar · tente novamente');
     prefsBtn.className='outline-btn small';
     prefsBtn.disabled=false;
     prefsBtn.textContent=t('Try again','Tentar novamente');
   }else{
     prefsStatus.textContent=t('Up to date ✓','Atualizado ✓');
     prefsBtn.className='outline-btn small';
     prefsBtn.disabled=false;
     prefsBtn.textContent=t('Check for update','Verificar atualização');
   }
 }
 async function handleLauncherUpdateClick(){
   const cur=lastAppData||{};
   if(cur.app){act('app');return;}
   if(!cur.managed){
     toast(t('Local dev checkout updates via build/publish; installed users receive updates automatically.','Cópia local de dev; usuários com o instalador recebem atualizações automáticas.'),'warn');
     return;
   }
   if(prefsBtn)prefsBtn.disabled=true;
   if(topUpdBtn){topUpdBtn.disabled=true;topUpdBtn.classList.add('is-checking');}
   if(prefsStatus)prefsStatus.textContent=t('Checking GitHub…','Verificando no GitHub…');
   if(topUpdText)topUpdText.textContent=t('Checking…','Verificando…');
   try{
     await post('/api/essentials',{action:'app-check'});
     await new Promise(r=>setTimeout(r,1800));
     last='';
     await load();
     if(lastAppData?.app)toast(t('New update found: v','Nova atualização encontrada: v')+lastAppData.app,'ok');
     else if(lastAppData?.appError)toast(t('Could not check GitHub updates: ','Não foi possível consultar o GitHub: ')+lastAppData.appError,'err');
     else toast(t('Six Apples is already up to date!','Seu Six Apples já está na última versão!'),'ok');
   }catch(e){
     toast(e.message,'err');
     if(prefsBtn)prefsBtn.disabled=false;
     if(topUpdBtn){topUpdBtn.disabled=false;topUpdBtn.classList.remove('is-checking');}
   }
 }
 if(prefsBtn)prefsBtn.onclick=handleLauncherUpdateClick;
 if(topUpdBtn)topUpdBtn.onclick=handleLauncherUpdateClick;
 async function act(action,body={},path='/api/essentials'){
   if(busy)return;
   busy=true;panel.inert=true;
   panel.querySelector('output').textContent=t('Working…','Processando…');
   try{
     const result=await post(path,{action,...body});
     if(!result.ok)throw Error(result.error||'Error');
     if(action==='build')pollUpdates();
     if(action==='mod')toast(t('See Downloads for progress.','Acompanhe em Downloads.'),'ok');
     if(action==='apply')toast(t('Installation verified.','Instalação verificada.'),'ok');
   }catch(e){toast(e.message,'err')}
   finally{busy=false;panel.inert=false;last='';load()}
 }
 async function load(){
   if(loading||busy||document.hidden)return;
   loading=true;
   try{
     const build=currentPlayableBuild()||'';
     const [d,u]=await Promise.all([api('/api/essentials?build='+encodeURIComponent(build)),api('/api/updates')]);
     if(busy||build!==(currentPlayableBuild()||''))return;
     if(JSON.stringify(state.updates)!==JSON.stringify(u.updates||[])){
       state.updates=u.updates||[];renderUpdates();
     }
     if((u.updates||[]).some(x=>x.state==='error'))d.failed++;
     const builds=(u.updates||[]).filter(x=>x.updateAvailable&&!['downloading','installing'].includes(x.updateState));
     const sig=JSON.stringify([build,d,builds,document.documentElement.lang]);
     if(sig===last)return;
     state.checkedBuild=build;state.offlineBuild=d.offline?build:null;
     syncPrefsApp(d);
     updatePlayButtons();
     if(state.offlineBuild)document.getElementById('btnPlayOnline').hidden=true;
     const count=builds.length+d.mods.length+d.items.filter(x=>x.update).length;
     badge.hidden=!count;
     badge.dataset.appUpdate='';
     badge.textContent=t('Updates','Atualizações')+' · '+count;
     if(d.app&&notifiedApp!==d.app){
       notifiedApp=d.app;
       toast(t('New Six Apples update available: v','Nova atualização do Six Apples disponível: v')+d.app+t(' — click Update at the top!',' — clique em Atualizar no topo!'),'ok');
     }
     const needs=d.items.some(x=>x.supported&&!x.version);
     const newer=d.items.some(x=>x.update);
     const update=t('Update','Atualizar');
     const picked=panel.querySelector('select')?.value;
     const style=panel.dataset.build===build&&picked?picked:d.style||'Keyboard';
     panel.dataset.build=build;
     const actions=[];
     const line=(name,v,fn)=>{actions.push(fn);return `<div class="essLine"><strong>${esc(name)} · ${esc(v)}</strong><button class="primary-btn small" data-do="${actions.length-1}">${update}</button></div>`};
     let alerts=d.app?line('Six Apples',d.app,()=>act('app')):'';
     for(const x of builds){
       const assets=x.assets||[],zip=assets.find(a=>/\.zip$/i.test(a.name))||assets[0];
       if(zip)alerts+=`<div class="essLine"><strong>${esc(x.name||x.id)}</strong>${buildUpdateButton(x)}</div>`;
       else alerts+=`<p>${esc(x.name||x.id)} · ${esc(x.latest)} · ${t('No installer available','Sem instalador disponível')}</p>`;
     }
     for(const x of d.mods)alerts+=line(x.name,x.version,()=>act('mod',{id:x.id,targetBuild:x.targetBuild},'/api/mods/install'));
     panel.innerHTML=`<div class="essLine"><h2 class="panel-title">${t('Default mods','Mods padrão')} · ${esc(build||'GTA VI')}</h2><button class="ghost-btn small" id="essCheck" ${d.checking?'disabled':''}>${d.checking?t('Checking…','Verificando…'):t('Check for updates','Buscar atualizações')}</button></div>
     <div class="essItems">${d.items.map(x=>`<div><label class="essToggle"><input type="checkbox" data-mod-toggle="${x.id}" ${x.enabled!==false?'checked':''}><strong>${names[x.id]||esc(x.id)}</strong></label><small class="${x.update?'essNew':''}">${!x.supported?t('Install a build','Instale uma build'):x.enabled===false?t('Disabled','Desativado'):x.update?esc(x.version)+' → '+esc(x.latest):x.version?'✓ '+esc(x.version):t('Ready · ','Pronto · ')+esc(x.latest)}</small></div>`).join('')}</div>
     <div class="essLine" ${build==='vodka-custom'?'hidden':''}><label><input type="checkbox" ${d.auto?'checked':''}> ${t('Install missing mods on Play · Story mode only','Instalar mods ausentes ao jogar · Só modo história')}</label>
     <button class="${needs||newer?'primary':'outline'}-btn small" id="essApply">${newer?update:needs?t('Install now','Instalar agora'):t('Verify','Verificar')}</button></div>
     <output role="status" class="muted">${build==='vodka-custom'?t('External build. Default mods are disabled.', 'Build externa. Mods padrão desativados.'):d.failed?t('Some update checks failed.','Algumas consultas falharam.'):t('Keeps only conflict-free essentials (VISE, Discord RPC and ViceCrash). Controls and icons stay native per port.','Mantém apenas utilitários essenciais sem conflito (VISE, Discord RPC e ViceCrash). Controles e ícones ficam nativos de cada port.')}</output>${alerts}`;
     panel.querySelector('#essApply').onclick=()=>act('apply',{build,style:''});
     panel.querySelector('#essCheck').onclick=()=>act('check');
     panel.querySelectorAll('[data-mod-toggle]').forEach(cb=>cb.onchange=e=>act('toggle',{id:cb.dataset.modToggle,build,enabled:e.target.checked,style:''}));
     panel.querySelector('.essLine input[type=checkbox]').onchange=e=>act('auto',{enabled:e.target.checked});
     panel.querySelectorAll('[data-do]').forEach(b=>b.onclick=actions[b.dataset.do]);
     const card=document.getElementById('nativeMod'), ns=d.native;
     card.hidden=!build||!ns?.edition||build==='vodka-custom';
     if(!card.hidden){
       const mode=(ns.edition==='vise'||d.edition==='vise')?'VISE':'ScriptHook VI';
       const toggle=ns.disabled||ns.installed;
       card.innerHTML='<div class="essLine"><strong>Native Settings · '+mode+' · '+esc(build)+'</strong><button class="outline-btn small"></button></div><p class="muted"></p>';
       card.querySelector('p').textContent=ns.reason?t(ns.reason,'O jogo recusou o plugin. Confira o registro de inicialização do port.'): (ns.disabled?t('Disabled','Desativado'):ns.active?t('Loaded in game','Carregado no jogo'):ns.installed?t('Enabled · waiting for game log','Ativado · aguardando log do jogo'):t('Install the default mod pack for story mode.','Instale o pacote de mods padrão para o modo história.'));
       const button=card.querySelector('button');
       button.textContent=toggle?(ns.disabled?t('Enable','Ativar'):t('Disable','Desativar')):t('Install default mods','Instalar mods padrão');
       button.onclick=()=>{if(build===currentPlayableBuild())act(toggle?'native':'apply',{build,enabled:!!ns.disabled,style:''})};
     }
     last=sig;
   }catch(e){if(!last)panel.textContent=t('Could not check updates.','Não foi possível verificar as atualizações.')}
   finally{loading=false}
 }
 window.addEventListener('haru-ready',load);
 window.addEventListener('language-ready',load);
 window.addEventListener('focus',load);
 document.querySelectorAll('[data-view=mods],[data-view=online]').forEach(b=>b.addEventListener('click',load));
 document.querySelector('#view-home').addEventListener('click',()=>setTimeout(load,200));
 setInterval(()=>{if(!document.hidden&&!state.liveSync?.isPlaying)load()},15000);setTimeout(load,600);
})();
(()=>{
 const panel=document.querySelector('#nativeSettings'),list=panel.querySelector('#nativeList'),
       tabs=panel.querySelector('#nativeTabs'),section=panel.querySelector('#nativeSection'),
       search=panel.querySelector('#nativeSearch'),allBox=panel.querySelector('#nativeAll'),
       badge=panel.querySelector('#nativeBadge'),hint=panel.querySelector('#nativeHint');
 const t=(en,pt)=>window.haruTr?window.haruTr(en,pt):(document.documentElement.lang.startsWith('pt')?pt:en);
 let rows=[],info=null,build='',tab='Graphics',sectionName='',busy=false,signature='';
 const visible=()=>!document.hidden&&document.querySelector('#view-graphics').classList.contains('active');
 function status(){
   badge.hidden=false;
   if(!build){badge.textContent=t('No build','Sem build');panel.dataset.state='missing';return}
   if(info?.edition==='f10'){badge.textContent=(build?build.toUpperCase()+' · ':'')+'F10';panel.dataset.state=info.ready?'active':'missing';return}
   if(!info?.disabled&&!info?.installed){badge.textContent=t('Not installed','Não instalado');panel.dataset.state='missing';return}
   if(info.disabled||(!info.active&&!info.reason)){badge.textContent=info.disabled?t('Disabled','Desativado'):t('Installed','Instalado');panel.dataset.state='waiting';return}
   if(info.active){badge.textContent=t('Running in game','Ativo no jogo');panel.dataset.state='active';return}
   badge.textContent=t('Refused in game','Recusado no jogo');panel.dataset.state='refused';
 }
 function notice(){
   const notes=[];
   if(!build)notes.push(t('Install a build to edit its graphics settings.','Instale uma build para editar as configurações gráficas.'));
   else if(info?.edition==='f10'){
     notes.push(info.ready?t('F10 and Six Apples use the same settings.ini. Close the game before editing here.','F10 e Six Apples usam o mesmo settings.ini (ou aperte F10 ao vivo no jogo). Feche o jogo antes de editar por aqui.'):t('Launch the build once to create settings.ini.','Inicie o jogo uma vez para criar o settings.ini.'));
     if(info.auto)notes.push(t('The GPU profile overrides upscaling and frame generation. Set LARP_HARU_AUTO=0 to use the saved values.','O perfil da GPU tem prioridade sobre o upscaler e a geração de quadros. Use LARP_HARU_AUTO=0 para aplicar os valores salvos.'));
   }
   else if(info?.disabled)notes.push(t('Enable Native Settings in Mods.','Ative o Native Settings em Mods.'));
   else if(!info?.installed)notes.push(t('Install Native Settings in Mods.','Instale o Native Settings em Mods.'));
   else if(info.reason)notes.push(build==='clancy'?t('Clancy refused the plugin. Use F10 in game. Close the game to edit the saved profile here.','O Clancy recusou o plugin. Use F10 no jogo ou feche o jogo para editar o perfil salvo aqui.'):t('Plugin failed to load. See Mods for details.','O plugin não iniciou. Veja os detalhes em Mods.'));
   else notes.push(build+' · '+t('Changes saved to the game profile. Close the game to edit.','Alterações salvas no perfil do jogo. Feche o jogo para editar.'));
   hint.textContent=notes.join(' ');
 }
 async function sync(){
   if(!visible()||busy)return;
   busy=true;
   try{
     const selected=currentPlayableBuild()||'';
     const data=await api('/api/native-settings?build='+encodeURIComponent(selected));
     if(selected!==(currentPlayableBuild()||''))return;
     if(data.error)throw Error(data.error);
     build=selected;info=data.state||null;rows=data.rows||[];
     const id=[build,document.documentElement.lang,allBox.checked,search.value,JSON.stringify(rows),JSON.stringify(info)].join('|');
     allBox.nextElementSibling.textContent=t("Include unavailable","Incluir indisponíveis");search.placeholder=t("Search settings","Buscar ajustes");
     if(id===signature)return;
     signature=id;status();notice();draw();
   }catch(e){rows=[];info=null;build='';draw();status();hint.textContent=e.message;signature=''}
   finally{busy=false}
 }
 function draw(){
   panel.querySelector('h2').textContent=t('Graphics','Gráficos')+' · '+(info?.edition==='f10'?'F10':'Native Settings');
   tabs.replaceChildren();
   const names=[...new Set(rows.map(r=>r.tab).filter(Boolean))];
   if(!names.includes(tab))tab=names[0]||'';
   for(const name of names){
     const b=document.createElement('button');
     b.className='native-tab'+(name===tab?' active':'');b.type='button';b.textContent=settingText(name);
     b.onclick=()=>{tab=name;sectionName='';signature='';draw()};
     tabs.append(b);
   }
   const inTab=rows.filter(r=>r.tab===tab);
   section.replaceChildren();
   section.add(new Option(t('All sections','Todas as seções'),''));
   for(const name of new Set(inTab.map(r=>r.section).filter(Boolean)))section.add(new Option(settingText(name),name));
   if([...section.options].some(o=>o.value===sectionName))section.value=sectionName;else sectionName='';
   const query=search.value.trim().toLowerCase();
   const shown=inTab.filter(r=>(!sectionName||r.section===sectionName)&&(allBox.checked||r.available)&&(!query||settingText(r.label).toLowerCase().includes(query)||r.label.toLowerCase().includes(query)||r.key.toLowerCase().includes(query)));
   const nav=document.getElementById('gfxSections'),help=document.getElementById('gfxHelp');
   nav.replaceChildren();help.replaceChildren();
   for(const o of section.options){
     const b=document.createElement('button');b.textContent=o.text;b.className=o.selected?'picked':'';
     b.onclick=()=>{section.value=o.value;section.onchange();list.scrollTop=0};nav.append(b);
   }
   list.replaceChildren();
   let group='';
   for(const row of shown){
     if(row.section!==group){group=row.section;const h=document.createElement('h3');h.className='native-section';h.textContent=settingText(group)||t('Settings','Configurações');list.append(h)}
     const line=document.createElement('label');line.className='native-row'+(row.available?'':' unavailable');
     const name=document.createElement('span');name.className='native-label';name.textContent=settingText(row.label);
     name.title=nativeHelp(row);
     if(row.mode==='restart'){const flag=document.createElement('em');flag.className='native-flag';flag.textContent=t('restart','reiniciar');flag.title=t('Applies after a restart','Aplica ao reiniciar');name.append(' ',flag)}
     const field=document.createElement('select');field.className='select';
     for(const [value,text] of Object.entries(row.options))field.add(new Option(settingText(text||value,true),value));
     if(!Object.hasOwn(row.options,row.value))field.add(new Option(settingText(row.value,true),row.value));
     field.value=row.value;field.disabled=!row.available;
     if(!row.available)line.title=t('This build has no saved value for this option.','Esta build não tem valor salvo para esta opção.');
     field.onchange=async()=>{
       if(build!==currentPlayableBuild()||busy){field.value=row.value;return}
       busy=true;panel.inert=true;
       try{
         const r=await api('/api/native-settings',{method:'POST',body:{build,file:row.file,key:row.key,hash:row.hash,value:field.value}});
         if(!r.ok)throw Error(r.error||'Native Settings');
         toast(row.mode==='restart'?t('Saved. Restart the game to apply.','Salvo. Reinicie o jogo para aplicar.'):t('Saved.','Salvo.'),'ok');
       }catch(e){toast(e.message,'warn')}
       finally{busy=false;signature='';panel.inert=false;sync();if(typeof loadGraphicsOverview==='function')loadGraphicsOverview()}
     };
     const describe=()=>{
       const title=document.createElement('h3');title.textContent=settingText(row.label);
       const desc=document.createElement('p');desc.textContent=nativeHelp(row);
       const current=document.createElement('strong');current.textContent=field.selectedOptions[0]?.text||'—';
       help.replaceChildren(title,current,desc);
     };
     line.onmouseenter=field.onfocus=describe;
     if(!help.children.length)describe();
     line.append(name,field);list.append(line);
   }
   if(!shown.length){
     const empty=document.createElement('p');empty.className='muted';
     if(query)empty.textContent=t('Nothing matches that filter.','Nada corresponde ao filtro.');
     else if(inTab.length&&!allBox.checked)empty.textContent=t('Every option in this tab has no saved value in this build. Tick the box above to see them.','Todas as opções desta aba não têm valor salvo nesta build. Marque a caixa acima para vê-las.');
     else empty.textContent=t('No settings available.','Nenhuma configuração disponível.');
     list.append(empty);
   }
 }
 search.oninput=()=>{signature='';draw()};
 section.onchange=()=>{sectionName=section.value;signature='';draw()};
 allBox.onchange=()=>{signature='';draw()};
 panel.querySelector('#nativeAllText').textContent=t('Show options without a saved value','Mostrar opções sem valor salvo');
 panel.querySelector('#nativeSearch').placeholder=t('Filter settings','Filtrar configurações');
 document.querySelector('[data-view=graphics]').addEventListener('click',()=>setTimeout(sync,0));
 window.addEventListener('haru-ready',sync);
 window.addEventListener('language-ready',sync);
 window.addEventListener('focus',sync);
 document.querySelector('#view-graphics').addEventListener('click',()=>setTimeout(sync,120));
 setInterval(()=>{if(!document.hidden&&document.getElementById('view-graphics')?.classList.contains('active'))sync()},5000);setTimeout(sync,900);
})();

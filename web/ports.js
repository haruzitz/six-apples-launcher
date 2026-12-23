function portCover(item,picker=false){
 const b=state.builds.find(x=>x.id===item.id)||item;
 const pt=document.documentElement.lang.startsWith('pt');
 const t=(en,br)=>pt?br:en;
 const ids=['corote','kelvaroq-private','vodka-0-6-3','larpcity','gimzzy-4-5-update','jaxe','larp-dilih','cnf','oceandrive','victory-xmem','darner','revictory','mandy','vesper','miranda','victory-bogdy','pw-vodka','pw-minixs','pw-cnf','pw-larp-amd','pw-larp-xmem','pw-victory-bogdy','pw-gimmzy','pw-victory-xmem','pw-justcity','clancy'];
 const i=ids.indexOf(b.id);
 const n=b.isCorote||b.id==='corote'?0:(i>=0?(i===0?0:i-1):b.id==='kelvaroq'?0:b.id==='vodka-custom'?1:Array.from(b.id).reduce((v,c)=>(v*31+c.charCodeAt(0))%25,0));
 const local=state.sessions?.[b.id], st=Number(b.stability);
 let stat=t('No data yet','Sem dados'),tip=t('Illustrative game artwork','Imagem ilustrativa do jogo');
 if(local?.total){
   stat=Math.round(100*local.clean/local.total)+t('% clean exits','% sem erro');
   tip=local.clean+'/'+local.total+t(' sessions on this PC exited with code 0.',' partidas neste PC encerraram com código 0.');
 }else if(b.stability!=null&&b.stability!==''&&Number.isFinite(st)&&st>=0&&st<=100){
   const votes=b.source==='portwatch';
   stat=Math.round(st*(st<=1?100:1))+'% '+(votes?t('positive','positivas'):t('stability','estabilidade'));
   tip=b.source==='portwatch'?'PortWatch · worksShare':(b.source==='activity'?'actiVIty':'Six Apples')+' · '+t('reported stability','estabilidade publicada');
 }
 return '<span class="portCover" title="'+esc(tip)+'"><img loading="lazy" decoding="async" alt="" src="assets/photo-'+n+'.jpg">'+
   (picker?'<strong>'+esc(b.name||b.id)+'</strong>':'')+
   '<span class="portStat">'+esc(stat)+'</span></span>';
}

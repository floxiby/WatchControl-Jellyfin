(function(){
'use strict';
if(window.__watchControlVersion==='0.1.3')return;
window.__watchControlVersion='0.1.3';
const api=()=>window.ApiClient;
const ID=/^[0-9a-f]{32}$/i;
const norm=v=>String(v||'').replaceAll('-','').toLowerCase();
const valid=v=>ID.test(norm(v));
const el=(tag,txt,cls)=>{const n=document.createElement(tag);if(txt!=null)n.textContent=txt;if(cls)n.className=cls;return n};
function eyeButton(label,hidden,callback){
 const b=el('button',null,'emby-button paper-icon-button-light detailButton wc-eye');b.type='button';b.title=label;b.setAttribute('aria-label',label);b.setAttribute('aria-pressed',String(hidden));
 const i=el('span',hidden?'visibility_off':'visibility','material-icons');i.setAttribute('aria-hidden','true');b.append(i);b.onclick=callback;return b
}
async function request(path,body){
 const a=api(),token=a?.accessToken?.();if(!token)throw Error('Connectez-vous à Jellyfin.');
 const r=await fetch(a.getUrl('WatchControl/'+path),{method:body===undefined?'GET':'POST',headers:{Authorization:'MediaBrowser Token="'+token+'"',Accept:'application/json',...(body===undefined?{}:{'Content-Type':'application/json'})},body:body===undefined?undefined:JSON.stringify(body),cache:'no-store'});
 if(api()?.accessToken?.()!==token)throw Error('Session modifiée.');
 const d=await r.json().catch(()=>({}));if(!r.ok)throw Error(d.error||'HTTP '+r.status);return d
}
function itemFromUrl(value){
 try{let u=new URL(value,location.href);let hash=u.hash.split('?')[1]||'';let id=u.searchParams.get('id')||new URLSearchParams(hash).get('id');return valid(id)?norm(id):null}catch{return null}
}
function detailId(){let value=location.hash||location.pathname;if(!/(?:^|\/)details(?:\?|\/|$)/i.test(value))return null;return itemFromUrl(location.href)}
function visible(n){return n&&!n.closest('[hidden],.hide,[aria-hidden=true]')&&getComputedStyle(n).display!=='none'}
const css=el('style');css.textContent='.wc-eye{display:inline-flex!important;align-items:center;justify-content:center;cursor:pointer;color:inherit}.wc-eye .material-icons{font-size:1.5em}.wc-progress{font:inherit;color:inherit;opacity:.8;background:transparent;border:0;padding:0 .25em;cursor:pointer;white-space:nowrap}.wc-progress:hover,.wc-progress:focus-visible{opacity:1;text-decoration:underline}.wc-menu-item{display:flex;align-items:center;gap:.9em;width:100%;text-align:left;color:inherit;background:transparent;border:0;padding:.75em 1em;font:inherit;cursor:pointer;box-sizing:border-box}.wc-menu-item:hover,.wc-menu-item:focus-visible{background:rgba(127,127,127,.2)}.wc-menu-item .material-icons{font-size:1.35em}.wc-hidden-card,.wc-home-hidden{display:none!important}.wc-toast{position:fixed;z-index:100000;left:50%;bottom:2rem;transform:translateX(-50%);background:var(--theme-body-background,#262626);color:var(--theme-body-text-color,#fff);padding:.8rem 1.15rem;border:1px solid #8886;border-radius:6px;max-width:90vw;box-shadow:0 4px 20px #0008}';document.head.append(css);
let cfg=null,session=null,sessionEpoch=0,statusLoading=false,lastStatus=0,detail=null,detailPending=false,detailRetry=0,context=null,sequence=0,scheduled=false,toastTimer;
let homeSets={resume:new Set(),nextUp:new Set()},homeRequest=0,homePending=false,lastHome=0;
function toast(message){document.querySelector('.wc-toast')?.remove();const n=el('div',message,'wc-toast');n.setAttribute('role','status');document.body.append(n);clearTimeout(toastTimer);toastTimer=setTimeout(()=>n.remove(),3500)}
function resetSession(t){session=t;sessionEpoch++;cfg=null;lastStatus=0;statusLoading=false;detail=null;detailPending=false;detailRetry=0;context=null;document.querySelectorAll('[data-wc-owned]').forEach(n=>n.remove());homeSets={resume:new Set(),nextUp:new Set()};homeRequest++;homePending=false;lastHome=0;document.querySelectorAll('.wc-hidden-card,.wc-home-hidden').forEach(n=>n.classList.remove('wc-hidden-card','wc-home-hidden'))}
async function config(){
 const t=api()?.accessToken?.()||null;
 if(t!==session){resetSession(t);schedule()}
 if(!t||statusLoading||Date.now()-lastStatus<30000)return;
 statusLoading=true;lastStatus=Date.now();const epoch=sessionEpoch;
 try{const c=await request('status');if(epoch===sessionEpoch&&JSON.stringify(cfg)!==JSON.stringify(c)){cfg=c;schedule()}}catch(e){if(epoch===sessionEpoch)console.debug('Watch Control:',e.message)}finally{if(epoch===sessionEpoch)statusLoading=false}
}
const scopes={global:'Masquer le contenu',resume:'Retirer de « Continuer à regarder »',nextUp:'Retirer de À suivre'};
function confirmChange(scope,hide){
 if(!hide)return true;
 const label=scopes[scope];
 return window.confirm(label+' ?'+(scope==='global'?' Tu pourras restaurer ce contenu depuis Contenus masqués.':''))
}
async function change(id,scope,hide,card){
 if(!valid(id)||!confirmChange(scope,hide))return false;
 try{
  const result=await request('change',{itemId:norm(id),scope,hide});
  if(scope==='global'){
   if(hide&&card&&card.isConnected)card.classList.add('wc-hidden-card');
  }else if(homeSets[scope]){
   for(const v of [id,result.id])if(valid(v)){if(hide)homeSets[scope].add(norm(v));else homeSets[scope].delete(norm(v))}
   if(card&&card.isConnected)card.classList.toggle('wc-home-hidden',hide)
  }
  refreshHome(true);
  detail=null;detailRetry=0;toast(hide?(scope==='global'?'Contenu masqué.':'Contenu retiré. Progression conservée.'):'Contenu restauré.');schedule();return true
 }catch(e){toast(e.message);return false}
}
function routeDetail(){
 const id=detailId();if(!id||!cfg){detail=null;return}
 if(detail?.id===id||detailPending||Date.now()<detailRetry)return;
 detailPending=true;const epoch=sessionEpoch;
 request('item/'+id).then(d=>{if(epoch===sessionEpoch&&detailId()===id){detail={id,data:d};schedule()}}).catch(e=>{if(epoch===sessionEpoch){detailRetry=Date.now()+5000;console.debug('Watch Control:',e.message)}}).finally(()=>{if(epoch===sessionEpoch){detailPending=false;schedule()}})
}
function detailRoot(){
 const selectors=['#itemDetailPage','.itemDetailPage','.itemDetailPageContent','.detailPagePrimaryContainer','.detailPageContent','[data-page="itemDetailPage"]'];
 for(const s of selectors){const n=[...document.querySelectorAll(s)].find(visible);if(n)return n}
 return null
}
function modeKey(series){
 let id='default';try{id=api()?.getCurrentUserId?.()||'default'}catch{}
 return 'watchControl.mode.'+id+'.'+(series?'series':'media')
}
function mode(series){try{return Math.max(0,Number(localStorage.getItem(modeKey(series)))||0)%(series?3:4)}catch{return 0}}
function setMode(series,v){try{localStorage.setItem(modeKey(series),String(v))}catch{}}
function duration(ticks){let minutes=Math.max(0,Math.floor(Number(ticks||0)/600000000));let h=Math.floor(minutes/60),m=minutes%60;return h?h+' h '+String(m).padStart(2,'0')+' min':m+' min'}
function progressValues(d){
 const m=d.media||{},series=m.type==='Series';
 if(series){if(d.totalEpisodes==null)return [];let total=d.totalEpisodes,seen=d.watchedEpisodes||0;return [total?Math.round(seen*100/total)+' % visionné':'0 % visionné',seen+' / '+total+' épisodes',Math.max(0,total-seen)+' épisodes restants']}
 let total=Number(m.runTimeTicks)||0;if(!total)return [];
 let stored=Number(m.positionTicks)||0;let pos=stored>0?Math.min(total,stored):m.played?total:0;
 return [Math.round(pos*100/total)+' % visionné',duration(pos)+' / '+duration(total),m.lastPlayed?'Dernière lecture : '+new Date(m.lastPlayed).toLocaleDateString():'Jamais lu',(m.playCount||0)+' lecture'+((m.playCount||0)>1?'s':'')]
}
function actionKind(n){
 const attrs=[n.className,n.getAttribute('data-action'),n.getAttribute('data-testid'),n.title,n.getAttribute('aria-label'),...Array.from(n.querySelectorAll('[data-testid],.material-icons,[data-icon]')).map(x=>[x.getAttribute('data-testid'),x.getAttribute('data-icon'),x.textContent].join(' '))].join(' ');
 const t=normalizeSection(attrs);
 const label=normalizeSection(n.title||n.getAttribute('aria-label'));
 if(/^(?:non )?(?:vu|lu)$/.test(label))return 'watched';
 if(/trailer|bande[ -]?annonce|theaters|movie_filter/.test(t))return 'trailer';
 if(/btnplayed|btnwatched|btnplaystate|markplayed|markunplayed|markwatched|markunwatched|toggleplayed|togglewatched|markasplayed|markasunplayed|markaswatched|markasunwatched|playedbutton|watchedbutton|mark (?:as )?(?:un)?(?:played|watched)|marqu.*(?:vu|lu)|\b(?:played|watched|check|check_circle|done)\b|checkicon|checkcircleicon|doneicon/.test(t))return 'watched';
 return null
}
function actionAnchor(control,root){
 let n=control;
 while(n.parentElement&&n.parentElement!==root&&n.parentElement.childElementCount===1)n=n.parentElement;
 return n
}
function placeEye(b,root){
 const controls=Array.from(root.querySelectorAll('button,[role=button]')).filter(n=>n!==b&&!n.closest('[data-wc-owned]')&&visible(n));
 const watched=controls.find(n=>actionKind(n)==='watched');
 const trailer=controls.find(n=>actionKind(n)==='trailer');
 if(watched){
  const anchor=actionAnchor(watched,root);
  if(b.parentElement!==anchor.parentElement||b.nextElementSibling!==anchor)anchor.before(b);
 }else if(trailer){
  const anchor=actionAnchor(trailer,root);
  if(b.parentElement!==anchor.parentElement||anchor.nextElementSibling!==b)anchor.after(b);
 }else if(!root.contains(b))root.append(b);
}
function renderDetails(){
 const id=detailId();if(!id||!cfg){document.querySelectorAll('[data-wc-detail]').forEach(n=>n.remove());return}
 if(detail?.id!==id)return;
 const root=detailRoot();if(!root)return;
 const d=detail.data,series=d.media?.type==='Series';
 const actionRoot=[...root.querySelectorAll('.mainDetailButtons,.detailButtons,.detailPagePrimaryContainer .detailButtons,.detailButtonContainer,[class*="detailButtons"],[class*="DetailButtons"]')].find(visible)||
 (root.matches('.detailPagePrimaryContainer')?root:root.querySelector('.detailPagePrimaryContainer'));
 let oldAction=root.querySelector('[data-wc-detail="hide"]');
 const actionKey=id+':'+d.global+':'+d.inheritedGlobal+':'+(d.inheritedGlobalId||'');
 if(oldAction&&(!cfg.hideEnabled||oldAction.dataset.key!==actionKey)){oldAction.remove();oldAction=null}
 if(cfg.hideEnabled&&actionRoot){
  if(!oldAction){
   const hidden=!!(d.global||d.inheritedGlobal);
   const label=d.global?'Afficher le contenu':d.inheritedGlobal?'Afficher le contenu parent':'Masquer le contenu';
   const b=eyeButton(label,hidden,async()=>{b.disabled=true;await change(d.inheritedGlobal&&!d.global?(d.inheritedGlobalId||d.media.seriesId):id,'global',!hidden,null);b.disabled=false});
   b.dataset.wcOwned='1';b.dataset.wcDetail='hide';b.dataset.key=actionKey;oldAction=b;
  }
  placeEye(oldAction,actionRoot)
 }
 const show=series?cfg.seriesProgressEnabled:cfg.progressEnabled;
 const values=show?progressValues(d):[];
 let p=root.querySelector('[data-wc-detail="progress"]');
 if(!values.length){p?.remove();return}
 // Prefer the existing native metadata/time line; do not duplicate duration or end time.
 const line=[...root.querySelectorAll('.itemMiscInfo-primary,.itemMiscInfo,.mediaInfoItems,[class*="itemMiscInfo"],[class*="mediaInfoItems"],[class*="ItemMiscInfo"]')].filter(visible).find(n=>/\b(?:min|h|hr|heure|hours)\b|\d{1,2}:\d{2}/i.test(n.textContent))||[...root.querySelectorAll('.itemMiscInfo-primary,.itemMiscInfo,.mediaInfoItems,[class*="ItemMiscInfo"]')].find(visible);
 if(!line)return;
 const key=id+':'+values.join('|');
 if(p&&p.dataset.key===key&&p.parentElement===line)return;
 p?.remove();
 p=el('button',values[mode(series)],'wc-progress');p.type='button';p.title='Changer le mode d’affichage de la progression';p.setAttribute('aria-label',p.title);p.dataset.wcOwned='1';p.dataset.wcDetail='progress';p.dataset.key=key;
 p.onclick=()=>{const n=(mode(series)+1)%values.length;setMode(series,n);p.textContent=values[n]};line.append(p)
}
function cardId(card){if(!card)return null;for(const n of [card,...card.querySelectorAll('[data-id],[data-itemid],[data-item-id],a[href*="id="]')]){
 const id=n.getAttribute('data-id')||n.getAttribute('data-itemid')||n.getAttribute('data-item-id');if(valid(id))return norm(id);
 if(n.matches('a[href]')){const parsed=itemFromUrl(n.href);if(parsed)return parsed}
 }return null
}
function normalizeSection(value){return String(value||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').trim().toLowerCase()}
function sectionIdentity(value){
 const compact=normalizeSection(value).replace(/[\s_-]+/g,'');
 if(/^(?:home)?(?:resume(?:items)?|continuewatching)(?:section|row|items|list)?$/.test(compact))return 'resume';
 if(/^(?:home)?nextup(?:section|row|items|list)?$/.test(compact))return 'nextUp';
 return null
}
function sectionTitle(value){
 const title=normalizeSection(value).replace(/\s+/g,' ');
 if(/^(?:continue watching|continuer (?:a |de )?regarder|continuer (?:la |le )?lecture|reprendre (?:la )?lecture|reprise de lecture|resume)\b/.test(title))return 'resume';
 if(/^(?:next up|a suivre|prochains? episodes?)\b/.test(title))return 'nextUp';
 return null
}
function homeScope(card){
 let parent=card?.parentElement;
 for(let i=0;parent&&i<12;i++,parent=parent.parentElement){
   // Section identifiers are independent of the language of Jellyfin Web.
   for(const name of ['id','data-section','data-sectiontype','data-section-type','data-section-id','data-homesection','data-home-section','data-testid','data-type']){
     const scope=sectionIdentity(parent.getAttribute(name));if(scope)return scope
   }
   const aria=sectionTitle(parent.getAttribute('aria-label'));if(aria)return aria;
   const referenced=(parent.getAttribute('aria-labelledby')||'').split(/\s+/).filter(Boolean).map(id=>document.getElementById(id)).filter(Boolean);
   const headings=[...referenced,...parent.querySelectorAll(':scope > h2,:scope > h3,:scope > [role=heading],:scope > header h2,:scope > header h3,:scope > .sectionTitleContainer h2,:scope > .sectionTitleContainer h3,:scope > [class*="sectionTitle"],:scope > [class*="SectionTitle"]')];
   // Some React layouts place the heading inside an unnamed container.
   if(!headings.length&&parent.matches('section,[role=region],.homeSection,.verticalSection,[class*="HomeSection"],[data-section],[data-section-type]')){
     headings.push(...parent.querySelectorAll(':scope > div > h2,:scope > div > h3,:scope > div > [role=heading]'))
   }
   for(const heading of headings){
     const scope=sectionTitle(heading.textContent);if(scope)return scope
   }
   // Do not mistake the heading of another home section for that of this card.
   if(headings.length&&parent.matches('section,[role=region],.homeSection,.verticalSection,[class*="HomeSection"],[data-section],[data-section-type]'))return null;
   if(parent.matches('main,[role=main],#homePage,.page,body'))break
 }
 return null
}
// A second, account-scoped display filter also covers custom home sections that do
// not consume the native Resume/NextUp endpoints. No changes to playback data.
function homeRelevant(){
 const route=(location.hash||location.pathname).replace(/^#!?/,'');
 if(detailId()||/(?:^|\/)(?:home(?:\.html)?|index(?:\.html)?)(?:[/?#]|$)/i.test(route)||/^\/?$|\/web\/?$/i.test(route))return true;
 return [...document.querySelectorAll('h2,h3,[role=heading],.sectionTitle,[class*="SectionTitle"],[data-section-type],[data-section]')].some(n=>sectionTitle(n.textContent)||sectionIdentity(n.getAttribute('data-section-type'))||sectionIdentity(n.getAttribute('data-section')));
}
async function refreshHome(force=false){
 const token=api()?.accessToken?.();if(!token||token!==session)return;
 if(!force&&(homePending||Date.now()-lastHome<15000||!homeRelevant()))return;
 const seq=++homeRequest,epoch=sessionEpoch;homePending=true;lastHome=Date.now();
 try{
  const result=await request('home-filter');
  if(seq!==homeRequest||epoch!==sessionEpoch)return;
  if(!Array.isArray(result.resumeIds)||!Array.isArray(result.nextUpIds))throw Error('Réponse home-filter invalide');
  const next={resume:new Set(result.resumeIds.filter(valid).map(norm)),nextUp:new Set(result.nextUpIds.filter(valid).map(norm))};
  const changed=Object.keys(next).some(scope=>next[scope].size!==homeSets[scope].size||[...next[scope]].some(id=>!homeSets[scope].has(id)));
  homeSets=next;if(changed)schedule()
 }catch(e){if(seq===homeRequest&&epoch===sessionEpoch)console.debug('Watch Control: exclusions accueil',e.message)}
 finally{if(seq===homeRequest&&epoch===sessionEpoch)homePending=false}
}
function cardIds(card){
 const ids=new Set();
 const nodes=[card,...card.querySelectorAll('[data-id],[data-itemid],[data-item-id],[data-series-id],[data-seriesid],a[href*="id="]')];
 for(const n of nodes){
  for(const name of ['data-id','data-itemid','data-item-id','data-series-id','data-seriesid']){const v=n.getAttribute(name);if(valid(v))ids.add(norm(v))}
  if(n.matches('a[href]')){const v=itemFromUrl(n.href);if(v)ids.add(v)}
 }
 return ids
}
function applyHomeFilter(){
 const old=document.querySelectorAll('.wc-home-hidden');
 if(!cfg||(!homeSets.resume.size&&!homeSets.nextUp.size)||!homeRelevant()){
  old.forEach(n=>n.classList.remove('wc-home-hidden'));return
 }
 const cards=new Set();
 for(const n of document.querySelectorAll('.card,.listItem,[data-item-id],[data-itemid],[data-id],.wc-home-hidden')){
  const card=n.closest('.card,.listItem')||n;
  // Fallback for card structures without this class, restricted to nodes bearing item IDs.
  if(card.matches('.card,.listItem')||valid(cardId(card))||card.classList.contains('wc-home-hidden'))cards.add(card);
 }
 for(const card of cards){
  const scope=homeScope(card);
  const enabled=scope==='resume'?cfg.resumeEnabled:scope==='nextUp'?cfg.nextUpEnabled:false;
  const hide=enabled&&Array.from(cardIds(card)).some(id=>homeSets[scope].has(id));
  if(card.classList.contains('wc-home-hidden')!==!!hide)card.classList.toggle('wc-home-hidden',!!hide);
 }
 // If a former card was replaced or moved, release stale classes.
 for(const n of old)if(!cards.has(n))n.classList.remove('wc-home-hidden');
}
function capture(e){
 if(!cfg||!e.target?.closest)return;
 if(e.target.closest('[data-wc-owned],.wc-menu-item'))return;
 const trigger=e.target.closest('button,[role=button],.cardOverlayButton,.btnMore');
 if(e.type==='click'&&trigger){
   const info=[trigger.title,trigger.getAttribute('aria-label'),trigger.getAttribute('data-action'),trigger.textContent].join(' ');
   if(!/more|ellipsis|menu|options|plus|\.\.\.|more_vert|more_horiz/i.test(info))return
 }else if(e.type==='click')return;
 const card=e.target.closest('.card,.listItem')||e.target.closest('[data-item-id],[data-itemid],[data-id]');
 const id=cardId(card)||detailId();
 if(!id)return;
 context={id,scope:homeScope(card),card,created:Date.now(),serial:++sequence};schedule()
}
document.addEventListener('click',capture,true);document.addEventListener('contextmenu',capture,true);
function addMenu(){
 if(!cfg||!context||Date.now()-context.created>4000)return;
 const menus=[...document.querySelectorAll('[role=menu],.actionSheetMenu,.actionSheetScroller,.MuiMenu-list')].filter(visible);
 const menu=menus.find(n=>n.querySelector('[role=menuitem],.listItem,button'));
 if(!menu)return;
 // Only media action menus opened from the recorded card/More action.
 if(menu.closest('nav,.mainDrawer,.navMenu'))return;
 if(menu.dataset.wcContext===String(context.serial)&&menu.querySelector('[data-wc-menu]'))return;
 menu.querySelectorAll('[data-wc-menu]').forEach(n=>n.remove());menu.dataset.wcContext=String(context.serial);
 const ctx=context;
 const entries=[];
 if(cfg.hideEnabled)entries.push(['global',scopes.global,'visibility_off']);
 if(ctx.scope==='resume'&&cfg.resumeEnabled)entries.push(['resume',scopes.resume,'remove_circle_outline']);
 if(ctx.scope==='nextUp'&&cfg.nextUpEnabled)entries.push(['nextUp',scopes.nextUp,'remove_circle_outline']);
 const sample=menu.querySelector('[role=menuitem]');
 for(const [scope,label,icon] of entries){
  const node=el(sample?.tagName==='LI'?'li':'button',null,(typeof sample?.className==='string'?sample.className+' ':'')+'wc-menu-item');
  if(node.tagName==='BUTTON')node.type='button';node.setAttribute('role','menuitem');node.tabIndex=0;
  node.dataset.wcMenu=scope;node.dataset.wcOwned='1';node.append(el('span',icon,'material-icons'),el('span',label));
  const run=async e=>{e.preventDefault();e.stopPropagation();node.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',code:'Escape',bubbles:true}));context=null;await change(ctx.id,scope,true,ctx.card)};
  node.addEventListener('click',run);node.addEventListener('keydown',e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();run(e)}});
  menu.append(node)
 }
}
function tick(){scheduled=false;if(!cfg)return;routeDetail();renderDetails();applyHomeFilter();addMenu()}
// Poll only lightweight session and data checks; redraw on mutations or changed data.
function poll(){config();refreshHome();if(cfg&&detailId()&&detail?.id!==detailId()&&!detailPending&&Date.now()>=detailRetry)schedule()}
function schedule(){if(!scheduled){scheduled=true;requestAnimationFrame(tick)}}
new MutationObserver(schedule).observe(document.body,{childList:true,subtree:true,attributes:true,attributeFilter:['class','hidden','aria-hidden','data-id','data-itemid','data-item-id','data-series-id','data-seriesid','href']});
function navigation(){detail=null;detailRetry=0;context=null;lastHome=0;refreshHome(true);schedule()}
window.addEventListener('hashchange',navigation);window.addEventListener('popstate',navigation);
document.addEventListener('visibilitychange',()=>{if(!document.hidden){lastHome=0;refreshHome(true);schedule()}});
setInterval(poll,1000);poll();schedule();
})();

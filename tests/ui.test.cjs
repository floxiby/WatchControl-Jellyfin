const assert=require('node:assert/strict');
const fs=require('node:fs');
const {JSDOM}=require('jsdom');
const path=require('node:path');
const www=path.join(__dirname,'../www');
const id='11111111111111111111111111111111';
const seriesId='22222222222222222222222222222222';
const movie={id,name:'Film test',type:'Movie',year:2026,runTimeTicks:60000000000,positionTicks:30000000000,played:false,playCount:0,lastPlayed:'2026-12-10T00:00:00Z'};
const series={...movie,type:'Series',seriesId:id};
const config={hideEnabled:true,resumeEnabled:true,nextUpEnabled:true,progressEnabled:true,seriesProgressEnabled:true,resumeExpiryEnabled:true,resumeExpiryDays:365};
const wait=(ms=120)=>new Promise(r=>setTimeout(r,ms));
function make(html,url,handler){
 const dom=new JSDOM(html,{url,runScripts:'outside-only',pretendToBeVisual:true});
 const w=dom.window;w.confirm=()=>true;
 // A window-scoped timer avoids a jsdom RAF teardown race after window.close().
 w.requestAnimationFrame=callback=>w.setTimeout(()=>callback(w.performance.now()),0);
 const calls=[];w.ApiClient={accessToken:()=> 'TOKEN',getUrl:p=>'https://test.local/'+p,getCurrentUserId:()=> 'user1'};
 w.fetch=async (url,opts)=>{const p=new URL(url).pathname.replace('/WatchControl/','');const body=opts.body?JSON.parse(opts.body):null;calls.push({p,body});let data=await handler(p,body);if(p==='home-filter'&&!Array.isArray(data?.resumeIds))data={resumeIds:[],nextUpIds:[]};return{ok:true,json:async()=>data}};
 return {w,calls,dom};
}
(async()=>{
  {
    let hidden=false;
    const {w,calls,dom}=make('<div id="itemDetailPage"><div class="mainDetailButtons"><button data-action="trailer" title="Bande-annonce">theaters</button><button data-action="played" title="Marquer comme vu">check</button></div><div class="itemMiscInfo-primary">100 min · Fin à 22:00</div></div>','https://test.local/web/#/details?id='+id,(p,b)=>p==='status'?config:p.startsWith('item/')?{media:movie,global:hidden,inheritedGlobal:false}:p==='change'?(hidden=b.hide,{changed:true}):{});
    w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));
    await wait(240);
    const progress=w.document.querySelector('[data-wc-detail="progress"]');
    assert(progress);assert.equal(progress.textContent,'50 % visionné');
    progress.click();assert.match(progress.textContent,/50 min \/ 1 h 40 min/);
    progress.click();assert.match(progress.textContent,/Dernière lecture/);
    progress.click();assert.equal(progress.textContent,'0 lecture');
    assert.equal(w.document.querySelectorAll('[data-wc-detail="progress"]').length,1);
    assert.match(w.document.querySelector('.itemMiscInfo-primary').textContent,/Fin à 22:00/);
    const eye=w.document.querySelector('[data-wc-detail="hide"]');
    assert.equal(eye.textContent,'visibility');assert.equal(eye.previousElementSibling.getAttribute('data-action'),'trailer');assert.equal(eye.nextElementSibling.getAttribute('data-action'),'played');
    assert.equal(eye.querySelectorAll('span').length,1);assert.equal(eye.getAttribute('aria-pressed'),'false');
    eye.click();await wait(250);
    assert(calls.some(c=>c.p==='change'&&c.body.scope==='global'&&c.body.hide));
    const hiddenEye=w.document.querySelector('[data-wc-detail="hide"]');
    assert.equal(hiddenEye.textContent,'visibility_off');assert.match(hiddenEye.title,/Afficher/);assert.equal(hiddenEye.getAttribute('aria-pressed'),'true');
    assert.equal(hiddenEye.nextElementSibling.getAttribute('data-action'),'played');
    hiddenEye.click();await wait(150);assert.equal(w.document.querySelector('[data-wc-detail="hide"]').textContent,'visibility');
    dom.window.close();
    console.log('OK progression média au clic, métadonnées natives conservées, bouton masquer/restaurer.');
  }
  // The actual French Jellyfin title, older title, identifiers and nested section headings.
  const cases=[
    ['Continuer à regarder','<section class="homeSection"><h2>Continuer à regarder</h2>','resume'],
    ['Reprendre la lecture','<section class="homeSection"><h2>Reprendre la lecture</h2>','resume'],
    ['Continue Watching','<section class="homeSection"><h2>Continue Watching</h2>','resume'],
    ['identifiant natif','<section data-section-type="continue-watching"><h2>Autre langue</h2>','resume'],
    ['titre imbriqué','<section class="homeSection"><div><h2>Continuer à regarder</h2></div>','resume'],
    ['titre ARIA','<section aria-label="Continuer à regarder">','resume'],
    ['À suivre','<section class="homeSection"><h2>À suivre</h2>','nextUp'],
    ['Ajouts récents','<section class="homeSection"><h2>Ajouts récents</h2>','none'],
    ['section voisine','<section class="homeSection"><h2>Ajouts récents</h2><section><h2>Films</h2>','none']
  ];
  for(const [name,markup,expected] of cases){
    let removed=false;
    const {w,calls,dom}=make(markup+'<div class="itemsContainer"><div class="card" data-id="'+id+'"><button title="Plus">more_vert</button></div></div></section>','https://test.local/web/#/home',(p,b)=>p==='status'?config:p==='home-filter'?{resumeIds:removed?[id]:[],nextUpIds:[]}:p==='change'?(removed=true,{changed:true,id}):{});
    w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));await wait(180);
    const trigger=w.document.querySelector('.card button');
    trigger.onclick=()=>{const m=w.document.createElement('ul');m.setAttribute('role','menu');m.innerHTML='<li role="menuitem">Favori</li>';w.document.body.append(m)};
    trigger.click();await wait(200);
    assert(w.document.querySelector('[data-wc-menu="global"]'),name);
    assert.equal(!!w.document.querySelector('[data-wc-menu="resume"]'),expected==='resume',name);
    assert.equal(!!w.document.querySelector('[data-wc-menu="nextUp"]'),expected==='nextUp',name);
    if(expected==='resume'){
      const remove=w.document.querySelector('[data-wc-menu="resume"]');
      assert.match(remove.textContent,/Continuer à regarder/);
      let prompt;w.confirm=t=>(prompt=t,false);remove.click();await wait(60);assert.equal(prompt,'Retirer de « Continuer à regarder » ?');
      assert(!calls.some(c=>c.p==='change'),name+' : annulation');
      // Reopen the menu after cancellation.
      w.document.querySelector('[role=menu]').remove();w.confirm=()=>true;
      trigger.click();await wait(200);
      w.document.querySelector('[data-wc-menu="resume"]').click();await wait(100);
      assert(calls.some(c=>c.p==='change'&&c.body.scope==='resume'));assert(w.document.querySelector('.card').classList.contains('wc-home-hidden'));
      assert(!calls.some(c=>c.p==='change'&&c.body.scope==='global'));
    }
    dom.window.close();
    console.log('OK menu contextuel : '+name+' → '+expected+'.');
  }
  {
    const {w,calls,dom}=make('<section class="homeSection"><h2>Continuer à regarder</h2><div class="card" data-id="'+id+'"><button title="Plus">more_vert</button></div></section>','https://test.local/web/#/home',(p,b)=>p==='status'?{...config,resumeEnabled:false}:{changed:true});
    w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));await wait(180);
    const trigger=w.document.querySelector('.card button');
    trigger.onclick=()=>{const m=w.document.createElement('ul');m.setAttribute('role','menu');m.innerHTML='<li role="menuitem">Favori</li>';w.document.body.append(m)};
    trigger.click();await wait(200);
    assert(w.document.querySelector('[data-wc-menu="global"]'));
    assert(!w.document.querySelector('[data-wc-menu="resume"]'));
    dom.window.close();console.log('OK retrait désactivé : seul le masquage est présent.');
  }
  {
    let saved=false;
    const episodeId='33333333333333333333333333333333';
    const html='<section class="homeSection"><h2>Continuer à regarder</h2><div class="card" data-id="'+episodeId+'"><button title="Plus">more_vert</button></div></section>'+
      '<section class="homeSection"><h2>Ajouts récents</h2><div class="card" data-id="'+episodeId+'"></div></section>'+
      '<section class="homeSection"><h2>À suivre</h2><div class="card" data-id="'+episodeId+'"></div></section>';
    const handler=(p,b)=>p==='status'?config:p==='home-filter'?{resumeIds:saved?[seriesId,episodeId]:[],nextUpIds:[]}:p==='change'?(saved=b.hide,{changed:true,id:seriesId}):{};
    const first=make(html,'https://test.local/web/#/home',handler);
    first.w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));await wait(120);
    const trigger=first.w.document.querySelector('.card button');
    trigger.onclick=()=>{const m=first.w.document.createElement('ul');m.setAttribute('role','menu');m.innerHTML='<li role="menuitem">Favori</li>';first.w.document.body.append(m)};
    trigger.click();await wait(150);first.w.document.querySelector('[data-wc-menu="resume"]').click();await wait(150);
    assert(saved);assert(first.w.document.querySelector('.card').classList.contains('wc-home-hidden'));first.dom.window.close();
    // Fresh document exactly as if Jellyfin returned the old cards again.
    const second=make(html,'https://test.local/web/#/home',handler);
    second.w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));await wait(200);
    const rows=second.w.document.querySelectorAll('.homeSection');
    assert(rows[0].querySelector('.card').classList.contains('wc-home-hidden'));
    assert(!rows[1].querySelector('.card').classList.contains('wc-home-hidden'));
    assert(!rows[2].querySelector('.card').classList.contains('wc-home-hidden'));
    const replacement=second.w.document.createElement('div');replacement.className='card';replacement.setAttribute('data-id',episodeId);rows[0].querySelector('.card').replaceWith(replacement);await wait(100);
    assert(replacement.classList.contains('wc-home-hidden'));
    saved=false;second.w.dispatchEvent(new second.w.PopStateEvent('popstate'));await wait(150);
    assert(!replacement.classList.contains('wc-home-hidden'));
    second.dom.window.close();console.log('OK persistance après actualisation, autre section intacte, rendu différé et réapparition.');
  }
  {
    const html=fs.readFileSync(path.join(www,'page.html'),'utf8');
    const {w,calls,dom}=make(html,'https://test.local/web/#/plugin/watch-control',(p,b)=>p==='items'?{items:[{itemId:id,scope:'global',created:'2026-12-12T00:00:00Z',media:movie},{itemId:id,scope:'resume',created:'2026-12-12T00:00:00Z',media:movie},{itemId:id,scope:'nextUp',created:'2026-12-12T00:00:00Z',media:movie}]}:{changed:true});
    w.eval(w.document.querySelector('script').textContent);await wait();
    assert.equal(w.document.querySelectorAll('.wc-card').length,1);assert.equal(w.document.querySelector('[data-scope]'),null);
    w.document.querySelector('.wc-card button').click();await wait();
    assert(calls.some(c=>c.p==='change'&&c.body.hide===false&&c.body.scope==='global'));
    assert.equal(w.document.querySelectorAll('.wc-card').length,0);
    dom.window.close();console.log('OK page dédiée : masquages globaux uniquement, restauration individuelle.');
  }
  {
    const {w,dom}=make('<div id="itemDetailPage"><div class="mainDetailButtons"></div><div class="itemMiscInfo">6 saisons</div></div>','https://test.local/web/#/details?id='+id,(p,b)=>p==='status'?config:{media:series,totalEpisodes:100,watchedEpisodes:65,global:false});
    w.eval(fs.readFileSync(path.join(www,'watch-control.js'),'utf8'));await wait(240);
    const p=w.document.querySelector('[data-wc-detail="progress"]');assert(p);assert.equal(p.textContent,'65 % visionné');p.click();assert.equal(p.textContent,'65 / 100 épisodes');p.click();assert.equal(p.textContent,'35 épisodes restants');dom.window.close();console.log('OK progression série, trois modes.');
  }
  {
    const html=fs.readFileSync(path.join(www,'config.html'),'utf8');
    const {w,calls,dom}=make(html,'https://test.local/web/#/configurationpage?name=WatchControl',(p,b)=>{
      if(p==='admin')return{config,stats:{users:1,global:1,resume:0,nextUp:0,actions:{'add:global':1}},users:[{id,name:'Compte test'}]};
      if(p==='admin/user/'+id)return{items:[{itemId:id,scope:'global',media:movie}]};
      return{ok:true,removed:1}
    });
    w.eval(w.document.querySelector('script').textContent);await wait();
    assert.equal(w.document.querySelector('[name="resumeExpiryDays"]').value,'365');
    assert.equal(w.document.querySelectorAll('[data-tab]').length,4);
    w.document.querySelector('[data-tab="users"]').click();await wait();
    assert.match(w.document.querySelector('[data-user-items]').textContent,/Film test/);
    w.document.querySelector('[data-user-items] button').click();await wait();
    assert(calls.some(c=>c.p.endsWith('/change')&&c.body.hide===false));
    w.document.querySelector('[data-tab="maintenance"]').click();w.document.querySelector('[data-reset-category]').value='resume';w.document.querySelector('[data-reset]').click();await wait();
    assert(calls.some(c=>c.p==='admin/reset/resume'));
    console.log('OK administration par onglets, restauration utilisateur et réinitialisation par catégorie.');
    w.document.querySelector('[data-clean]').click();await wait();
    assert(calls.some(c=>c.p==='admin/cleanup'));
    w.document.querySelector('[data-tab="config"]').click();
    w.document.querySelector('[name="resumeExpiryDays"]').value='180';
    w.document.querySelector('[data-panel="config"] form').dispatchEvent(new w.Event('submit',{bubbles:true,cancelable:true}));await wait();
    assert(calls.some(c=>c.p==='admin/config'&&c.body.resumeExpiryDays===180));
    dom.window.close();console.log('OK nettoyage manuel et enregistrement de configuration.');
  }
})().catch(e=>{console.error(e);process.exit(1)});

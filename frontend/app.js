document.querySelectorAll('main input:not([type=checkbox]),main select').forEach(el=>{
  const labels={interval:'Shpejtësia e kapjes',from:'Nga data',to:'Deri më',level:'Periudha',entityKind:'Lloji'};
  el.setAttribute('aria-label',labels[el.id]||el.placeholder);
});
const token=sessionStorage.getItem('tideSession');
async function dashboardFetch(path,options){
  const response=await fetch(path,options);
  if(response.status===401){
    sessionStorage.removeItem('tideSession');
    location.replace('/');
    throw Error('Seanca përfundoi.');
  }
  return response;
}
const api=async(path)=>{const r=await dashboardFetch(path,{headers:{Authorization:`Bearer ${token}`}});if(!r.ok)throw Error(`Kërkesa dështoi (${r.status})`);return r.json()};
const esc=s=>s.replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const byId = id => document.getElementById(id);
const tabs = document.querySelectorAll('header [data-view]');
function openView(view) {
  tabs.forEach(tab => {
    const current = tab.dataset.view === view;
    tab.classList.toggle('active', current);
    if(current)tab.setAttribute('aria-current','page');
    else tab.removeAttribute('aria-current');
  });
  document.querySelectorAll('main section').forEach(section => section.classList.toggle('hidden',section.id !== view));
  if(view==='home')loadHome();
  if(view==='entities')loadEntities();
  if(view==='privacy')loadPrivacy();
  window.scrollTo(0,0);
}
tabs.forEach(tab => tab.onclick = () => openView(tab.dataset.view));
byId('sideKey').textContent = byId('shortcut').textContent = /Mac/.test(navigator.platform) ? '⌘ K' : 'Ctrl K';
document.addEventListener('keydown',event=>{
  if((event.metaKey||event.ctrlKey) && event.key.toLowerCase()==='k'){
    event.preventDefault();
    openView('search');
    byId('query').select();
  }
});
document.querySelectorAll('[data-go]').forEach(button=>{
  const view=button.dataset.go;
  button.prepend(document.querySelector('nav [data-view="'+view+'"] svg').cloneNode(true));
  button.onclick=()=>{
    openView(view);
    if(view==='activity'){
      byId('from').value=iso(today);
      byId('to').value=iso(tomorrow);
      byId('timeBtn').click();
    }
    if(view==='chronicle'){
      byId('level').value='day';
      byId('period').value=iso(today);
      byId('summaryBtn').click();
    }
  };
});
let searchRevision = 0;
const query = byId('query');
const reader = byId('reader');
const results = byId('results');
const preview = byId('preview');
const statusLine = byId('searchStatus');

function clearResults(){
  searchRevision++;
  reader.hidden = true;
  results.replaceChildren();
  preview.replaceChildren();
  statusLine.textContent = '';
}

async function showSnapshot(button) {
  for(const item of results.children)item.removeAttribute('aria-current');
  button.setAttribute('aria-current','true');
  preview.textContent = 'Po hap kapjen…';
  preview.scrollTop = 0;
  try {
    const data = await api('/snapshots?ids=' + button.dataset.id);
    if(!button.isConnected || !button.hasAttribute('aria-current'))return;
    const snapshot = data.snapshots[0];
    const split = snapshot.indexOf('\n\n');
    const title = document.createElement('h3');
    title.textContent = button.querySelector('strong').textContent;
    const meta = document.createElement('small');
    meta.textContent = button.querySelector('small').textContent;
    preview.replaceChildren(meta,title);
    const address = snapshot.slice(0,Math.max(split,0)).split('\n').pop();
    if(/^https?:\/\//.test(address)){
      const link = document.createElement('a');
      link.href = link.textContent = address;
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
      preview.append(link);
    }
    preview.append(split < 0 ? snapshot : snapshot.slice(split+2));
  } catch(error) {
    if(button.isConnected && button.hasAttribute('aria-current'))preview.textContent = error.message;
  }
}

byId('searchBtn').onclick = async () => {
  clearResults();
  const term = query.value.trim();
  if(!term){ query.focus(); return; }
  const revision = searchRevision;
  statusLine.textContent = 'Po kërkoj…';
  try {
    const data = await api('/search?q=' + encodeURIComponent(term));
    if(revision !== searchRevision)return;
    for(const row of data.results.split(/\n\n(?=ID \d+ \| )/)){
      const match = row.match(/^ID (\d+) \| ([^\n]*)\n\s*(.*)$/s);
      if(!match)continue;
      const [date,,app,...titles] = match[2].split(' | ');
      const button = document.createElement('button');
      button.dataset.id = match[1];
      const meta = document.createElement('small');
      meta.textContent = [app,date].filter(Boolean).join(' · ');
      const title = document.createElement('strong');
      title.textContent = titles.join(' | ') || app || date;
      const excerpt = document.createElement('span');
      excerpt.textContent = match[3];
      button.append(meta,title,excerpt);
      button.onclick = () => showSnapshot(button);
      results.append(button);
    }
    const count = results.childElementCount;
    if(!count){statusLine.textContent='Nuk u gjetën rezultate.';return;}
    statusLine.textContent = (count === 1 ? '1 rezultat' : count+' rezultate')+'  ·  ↑ ↓ për të lëvizur  ·  Esc për të pastruar';
    reader.hidden = false;
    results.scrollTop = 0;
    showSnapshot(results.firstElementChild);
  } catch(error) {
    if(revision===searchRevision)statusLine.textContent=error.message;
  }
};
query.oninput = clearResults;
byId('search').onkeydown = event => {
  if(event.key==='Escape'){
    query.value='';
    clearResults();
    query.focus();
  } else if(event.key==='Enter' && event.target===query){
    byId('searchBtn').click();
  } else if(!reader.hidden && event.target!==preview && ['ArrowUp','ArrowDown'].includes(event.key)){
    event.preventDefault();
    const current = results.querySelector('[aria-current]');
    const next = event.key==='ArrowDown' ? current.nextElementSibling : current.previousElementSibling;
    if(next){next.focus();next.click();}
  }
};
const loadAppChoices=async()=>{const d=await api('/setup/apps');
  const speed=document.getElementById('interval');
  speed.value=d.interval;
  if(!d.events)speed.options[0].textContent='Çdo 1 sekondë';
  document.getElementById('appChoices').innerHTML=d.apps.map(a=>`<label class="card" style="margin:0">
    <span class="initial" aria-hidden="true">${esc(a.label.charAt(0).toUpperCase())}</span>
    <span class="app" title="${esc(a.name)}"><strong>${esc(a.label)}</strong><small>${a.running?'Aktiv tani':esc(a.name)}</small></span>
    <input type="checkbox" data-app="${esc(a.name)}" ${a.selected?'checked':''}></label>`).join('');document.getElementById('setupStatus').textContent=d.configured?`${d.apps.filter(a=>a.selected).length} aplikacione të lejuara.`:'Zgjidh të paktën një aplikacion për të nisur arkivimin.';};
document.getElementById('saveApps').onclick=async()=>{const selected=[...document.querySelectorAll('[data-app]:checked')].map(x=>x.dataset.app);const custom=document.getElementById('customApp').value.trim().replace(/\.exe$/i,'');if(custom)selected.push(custom);const r=await dashboardFetch('/setup/apps',{method:'POST',headers:{Authorization:`Bearer ${token}`,'Content-Type':'application/json'},body:JSON.stringify({interval:Number(document.getElementById('interval').value),apps:[...new Set(selected)]})});const d=await r.json();document.getElementById('setupStatus').textContent=d.message;document.getElementById('customApp').value='';await loadAppChoices();await refreshRecorder()};
const loadEntities=async()=>{const st=document.getElementById('entityStatus');st.textContent='Po ngarkoj…';try{const d=await api(`/wiki/entities?q=${encodeURIComponent(document.getElementById('entityQuery').value)}`);st.textContent=d.entities.length?`${d.entities.length} entitete`:'Nuk ka entitete.';document.getElementById('entityResults').innerHTML=d.entities.map(x=>`<article class="card"><div class="meta">${esc(x.kind)} · ${x.snapshotCount} kapje · ${esc(x.firstSeen)} – ${esc(x.lastSeen)}</div><strong>${esc(x.name)}</strong>${x.summary?`<p>${esc(x.summary)}</p>`:''}<button data-entity="${esc(x.name)}">Kapjet e lidhura</button><div class="full"></div></article>`).join('');document.querySelectorAll('[data-entity]').forEach(b=>b.onclick=async()=>{const d=await api(`/wiki/page?name=${encodeURIComponent(b.dataset.entity)}`);b.nextElementSibling.textContent=d.page})}catch(e){st.textContent=e.message}};
document.getElementById('entityBtn').onclick=loadEntities;
document.getElementById('saveEntity').onclick=async()=>{const st=document.getElementById('entityStatus');try{const r=await dashboardFetch('/wiki/entity',{method:'POST',headers:{Authorization:`Bearer ${token}`,'Content-Type':'application/json'},body:JSON.stringify({name:document.getElementById('entityName').value,kind:document.getElementById('entityKind').value,summary:document.getElementById('entitySummary').value})});const d=await r.json();st.textContent=d.message||d.error;await loadEntities()}catch(e){st.textContent=e.message}};
document.getElementById('summaryBtn').onclick=async()=>{const st=document.getElementById('summaryStatus');st.textContent='Po përgatis përmbledhjen…';try{const d=await api(`/chronicle?level=${document.getElementById('level').value}&period=${encodeURIComponent(document.getElementById('period').value)}`);document.getElementById('summary').textContent=d.summary;st.textContent=''}catch(e){st.textContent=e.message}};
document.getElementById('timeBtn').onclick=async()=>{const st=document.getElementById('timeStatus');st.textContent='Po llogaris…';try{const d=await api(`/time/report?from=${document.getElementById('from').value}&to=${document.getElementById('to').value}`);renderReport(d.report);st.textContent=''}catch(e){st.textContent=e.message}};
const today=new Date(), iso=d=>new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,10);document.getElementById('period').value=iso(today);document.getElementById('from').value=iso(today);const tomorrow=new Date(today);tomorrow.setDate(today.getDate()+1);document.getElementById('to').value=iso(tomorrow);
const recordButton=document.getElementById('recordButton');
const recordStatus=document.getElementById('recordStatus');
let recorder, revision=0;
async function refreshRecorder(action='state'){
  const request=++revision;
  if(action!=='state')recordButton.disabled=true;
  try{
    const send=async name=>{
      const response=await dashboardFetch('/control/'+name,{
        method:name==='state'?'GET':'POST',cache:'no-store',
        headers:{Authorization:`Bearer ${token}`}
      });
      if(!response.ok)throw Error();
      return response.json();
    };
    if(action==='pause')await send('pause');
    const state=await send(action==='pause'?'state':action);
    if(request!==revision)return;
    recorder=state;
    const active=state.configured && !state.paused && state.permitted;
    recordButton.dataset.active=String(active);
    recordButton.textContent=active?'Pauzo':'Nis';
    recordStatus.textContent=!state.configured?'Pa zgjedhje':!state.permitted?'Pa leje':active?'Regjistron':'Në pauzë';
    recordStatus.title=!state.configured?'Zgjidh dhe ruaj aplikacionet te Kapja.':
      !state.permitted?'Mungon leja Accessibility te System Settings → Privacy & Security.':
      active?'Regjistrimi aktiv · Vetëm teksti nga aplikacionet e zgjedhura.':
      'Regjistrimi është ndalur.';
  }catch{
    if(request!==revision)return;
    recorder=null;
    recordButton.textContent='Riprovo';
    recordStatus.textContent='Pa lidhje';
  }finally{if(request===revision)recordButton.disabled=false}
}
recordButton.onclick=()=>{
  if(!recorder)return refreshRecorder();
  if(!recorder.configured){
    document.querySelector('[data-view="setup"]').click();
    document.querySelector('#appChoices input')?.focus();
    return;
  }
  refreshRecorder(recordButton.dataset.active==='true'?'pause':'resume');
};
refreshRecorder();
setInterval(()=>{if(!document.hidden&&!recordButton.disabled)refreshRecorder()},5000);

loadAppChoices().catch(e=>document.getElementById('setupStatus').textContent=e.message);

async function send(path,data){
  const response=await dashboardFetch(path,{method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:JSON.stringify(data)});
  const result=await response.json();
  if(!response.ok)throw Error(result.error||'Kërkesa dështoi.');
  return result;
}
function describeRetention(){
  const days=Number(byId('retention').value);
  byId('retentionHelp').textContent=days?`Kapjet që nuk janë parë prej ${days} ditësh fshihen automatikisht.`:'Tide nuk fshin asgjë vetë.';
}
function showPrivacy(data){
  byId('excludedSites').value=data.sites.join('\n');
  byId('retention').value=data.retentionDays;
  describeRetention();
}
async function loadPrivacy(){
  byId('privacyStatus').textContent='';
  resetDeletion();
  try{showPrivacy(await api('/privacy'))}catch(error){byId('privacyStatus').textContent=error.message}
}
byId('retention').onchange=describeRetention;
byId('savePrivacy').onclick=async()=>{
  const status=byId('privacyStatus');
  try{
    showPrivacy(await send('/privacy',{sites:byId('excludedSites').value.split('\n'),retentionDays:Number(byId('retention').value)}));
    status.textContent='Ndryshimet u ruajtën.';
  }catch(error){status.textContent=error.message}
};
// Deleting takes two clicks: the first counts, the second deletes exactly that period.
let deletion=null;
function resetDeletion(){
  deletion=null;
  byId('deletePeriod').textContent='Fshi…';
  byId('deleteStatus').textContent='';
}
byId('deleteFrom').onchange=byId('deleteTo').onchange=resetDeletion;
byId('deletePeriod').onclick=async()=>{
  const status=byId('deleteStatus'), confirmed=deletion;
  try{
    if(confirmed){
      resetDeletion();
      const {captures}=await send('/archive/delete',confirmed);
      status.textContent=captures===1?'U fshi 1 kapje.':`U fshinë ${captures} kapje.`;
      return;
    }
    const period={from:byId('deleteFrom').value,to:byId('deleteTo').value};
    const {captures}=await send('/archive/count',period);
    if(period.from!==byId('deleteFrom').value||period.to!==byId('deleteTo').value)return;
    deletion=period;
    byId('deletePeriod').textContent='Po, fshi përgjithmonë';
    status.textContent=`Do të fshihen ${captures} kapje dhe koha e gjurmuar në këtë periudhë.`;
  }catch(error){resetDeletion();status.textContent=error.message}
};

function renderReport(report) {
  const rows = report.split('\n').map(line=>line.match(/^(.+): (\d+):(\d{2})$/)).filter(Boolean);
  const panel = document.createElement('article');
  panel.className='card';
  if(!rows.length)panel.textContent=report;
  const minutes = rows.map(row=>Number(row[2])*60+Number(row[3]));
  const total = minutes.reduce((sum,n)=>sum+n,0);
  if(rows.length){
    const format = n=>n ? [n>=60 ? Math.floor(n/60)+' orë':'', n%60 ? n%60+' min':''].filter(Boolean).join(' ') : '<1 min';
    const heading = document.createElement('h2');
    heading.textContent=format(total);
    panel.append(heading);
    rows.forEach((row,i)=>{
      const label=document.createElement('div');
      label.className='duration';
      const name=document.createElement('b');
      name.textContent=row[1];
      label.append(name,format(minutes[i]));
      const track=document.createElement('div');
      track.className='track';
      const bar=document.createElement('div');
      bar.style.width=(100*minutes[i]/Math.max(1,total))+'%';
      track.append(bar);
      panel.append(label,track);
    });
  }
  byId('time').replaceChildren(panel);
}

const homeDate = byId('homeDate');
homeDate.max = homeDate.value = iso(new Date());
const palette = ['#6797da','#eb9155','#85c795','#b19aea','#e6848b'];
let homeVersion = 0;
function duration(seconds){
  if(!seconds)return '0 min';
  if(seconds<60)return seconds+' s';
  const hours=Math.floor(seconds/3600), minutes=Math.floor(seconds/60)%60;
  return [hours && hours+' h',minutes && minutes+' min'].filter(Boolean).join(' ');
}
function appName(app){
  return ({'com.google.Chrome':'Google Chrome','com.microsoft.VSCode':'VS Code','com.apple.Safari':'Safari'})[app] || app.split('.').pop();
}
function displayDay(activity){
  const totals=new Map();
  let sum=0;
  const periods=activity.map(({app,start,seconds})=>{
    const [hour,minute]=start.split(':').map(Number);
    sum+=seconds;
    totals.set(app,(totals.get(app)||0)+seconds);
    return {app,start,seconds,minute:hour*60+minute};
  });
  const groups=[...totals].sort((a,b)=>b[1]-a[1]);
  const colors=new Map(groups.map(([name],i)=>[name,palette[i%palette.length]]));
  byId('activeTime').textContent=duration(sum);
  const timeline=byId('timeline');
  timeline.replaceChildren();
  const first=periods.reduce((n,p)=>Math.min(n,p.minute),540);
  const last=periods.reduce((n,p)=>Math.max(n,p.minute+p.seconds/60),1260);
  const left=Math.floor(first/120)*120, right=Math.min(1440,Math.ceil(last/120)*120);
  for(const period of periods){
    const mark=document.createElement('span');
    mark.style.left=(period.minute-left)/(right-left)*100+'%';
    mark.style.width=period.seconds/60/(right-left)*100+'%';
    mark.style.background=colors.get(period.app);
    mark.title=period.start+' · '+appName(period.app)+' · '+duration(period.seconds);
    timeline.append(mark);
  }
  byId('ticks').replaceChildren();
  for(let hour=left/60;hour<right/60;hour+=2){
    const tick=document.createElement('span');
    tick.textContent=String(hour+1).padStart(2,'0');
    byId('ticks').append(tick);
  }
  byId('legend').replaceChildren();
  for(const [app,seconds] of groups.slice(0,5)){
    const item=document.createElement('span');
    item.style.setProperty('--dot',colors.get(app));
    item.textContent=appName(app)+' · '+duration(seconds);
    byId('legend').append(item);
  }
  byId('dayDescription').textContent=groups.length
    ? 'Më shumë kohë kalove në '+appName(groups[0][0])+' ('+duration(groups[0][1])+'). Gjithsej përdore '+groups.length+' aplikacion'+(groups.length===1?'':'e')+'.'
    : 'Nuk ka aktivitet të regjistruar për këtë ditë.';
  byId('readDay').textContent=groups.length?'Lexo përmbledhjen':'Konfiguro kapjen';
  byId('readDay').onclick=()=>{
    if(!groups.length){openView('setup');return;}
    openView('chronicle');
    byId('level').value='day';
    byId('period').value=homeDate.value;
    byId('summaryBtn').click();
  };
}
function renderTasks(tasks){
  const list=byId('taskList');
  list.replaceChildren();
  byId('taskCount').textContent=tasks.length?tasks.filter(t=>t.done).length+' / '+tasks.length:'';
  if(!tasks.length)list.textContent='Shëno këtu çfarë do të bësh më pas.';
  for(const task of tasks){
    const line=document.createElement('div');
    const toggle=document.createElement('button');
    toggle.className='task';
    toggle.setAttribute('aria-pressed',String(task.done));
    toggle.textContent=task.title;
    toggle.onclick=()=>changeTask({action:'toggle',id:task.id});
    const remove=document.createElement('button');
    remove.textContent='×';
    remove.setAttribute('aria-label','Fshi detyrën '+task.title);
    remove.onclick=()=>changeTask({action:'delete',id:task.id});
    line.append(toggle,remove);
    list.append(line);
  }
}
async function changeTask(data){
  try {
    const response=await dashboardFetch('/tasks',{method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:JSON.stringify(data)});
    if(!response.ok)throw Error();
    if(data.action==='add')byId('taskTitle').value='';
    await loadHome();
  }catch{byId('homeError').textContent='Ndryshimi nuk u ruajt. Provo përsëri.';}
}
byId('taskForm').onsubmit=event=>{
  event.preventDefault();
  const title=byId('taskTitle').value.trim();
  if(title)changeTask({action:'add',title});
};
function renderRecent(items){
  const block=byId('recent');
  block.replaceChildren();
  if(!items.length)block.textContent='Këtu do të shfaqen kujtimet e para pasi të nisësh regjistrimin.';
  for(const item of items){
    const button=document.createElement('button');
    const label=document.createElement('span');
    label.textContent=item.title||appName(item.app);
    const time=document.createElement('small');
    time.textContent=item.at.slice(11,16);
    button.append(label,time);
    button.onclick=()=>{
      openView('search');
      clearResults();
      query.value='';
      statusLine.textContent='Nga kujtimet e fundit';
      reader.hidden=false;
      const row=document.createElement('button');
      row.dataset.id=item.id;
      const meta=document.createElement('small'), title=document.createElement('strong');
      meta.textContent=item.app+' · '+item.at;
      title.textContent=label.textContent;
      row.append(meta,title);
      row.onclick=()=>showSnapshot(row);
      results.append(row);
      row.click();
    };
    block.append(button);
  }
}
async function loadHome(){
  const version=++homeVersion;
  homeDate.max=iso(new Date());
  if(!homeDate.value||homeDate.value>homeDate.max)homeDate.value=homeDate.max;
  byId('nextDay').disabled=homeDate.value===homeDate.max;
  byId('dayLabel').textContent=homeDate.value===homeDate.max?'Sot':homeDate.value.split('-').reverse().join('.');
  try {
    const data=await api('/home?day='+homeDate.value);
    if(version!==homeVersion)return;
    byId('homeError').textContent='';
    byId('streak').textContent=data.streak+' ditë';
    byId('total').textContent=data.total.toLocaleString('sq-AL');
    displayDay(data.activity);
    renderTasks(data.tasks);
    renderRecent(data.recent);
  }catch(error){if(version===homeVersion)byId('homeError').textContent=error.message;}
}
homeDate.onchange=loadHome;
homeDate.onclick=()=>homeDate.showPicker?.();
byId('previousDay').onclick=()=>{homeDate.stepDown();loadHome();};
byId('nextDay').onclick=()=>{homeDate.stepUp();loadHome();};
byId('viewMemories').onclick=byId('findMemory').onclick=()=>{openView('search');query.focus();};
setInterval(()=>{if(!document.hidden && !byId('home').classList.contains('hidden') && !byId('home').contains(document.activeElement))loadHome();},60000);
openView(byId('connectError').textContent ? 'account' : 'home');

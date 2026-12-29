// The sky: what Tide may read, what it never keeps, and the account. Every change is saved at once.
import { $, all, esc, today, shift, count } from './util.js';
import { request } from './api.js';
import { learnNames } from './apps.js';
import { middle, splash, burst, plop, nod, refuse, saved, toast, attempt, soundOn, setSound, setMotion } from './touch.js';
import { ripple, view } from './sea.js';
import { segments } from './sheet.js';

export const changed = { apps() {}, archive() {} };

const toggle = (button, on) => button.setAttribute('aria-checked', on);
const isOn = button => button.getAttribute('aria-checked') === 'true';

// ---------- Programs ----------
let apps = [], interval = 1000, showAll = false, speed = null;
export async function loadApps() {
  const data = await request('/setup/apps');
  ({ apps, interval } = data);
  learnNames(apps);
  const names = [[500, 'Shumë shpesh'], [1000, data.events ? 'Automatike' : 'Normale'], [5000, 'Kursim']];
  speed ? speed(interval, false) : speed = segments($('speed'), names, interval, (value, set, button) => attempt(async () => {
    await saveApps(apps, +value);
    set(value);
    saved(button, { 500: 'Lexon çdo gjysmë sekonde', 1000: 'Lexon çdo sekondë', 5000: 'Lexon çdo 5 sekonda' }[value]);
  }, button));
  showApps();
}
async function saveApps(next, every = interval) {
  await request('/setup/apps', { interval: every, apps: next.filter(x => x.selected).map(x => x.name) });
  apps = next;
  interval = every;
  changed.apps();
}
function showApps() {
  const near = apps.filter(x => x.selected || x.running), shown = showAll || !near.length ? apps : near;
  $('apps').innerHTML = shown.map(x => `<div class="line"><span>${esc(x.label)}${x.running ? '<small>Hapur tani</small>' : ''}</span><button class="switch" role="switch" data-app="${esc(x.name)}" aria-checked="${x.selected}" aria-label="${esc(x.label)}"><i></i></button></div>`).join('');
  $('moreApps').hidden = shown.length === apps.length;
  $('moreApps').textContent = `Shfaq edhe ${count(apps.length - shown.length, 'program', 'programe')}`;
}
$('moreApps').onclick = () => { showAll = true; showApps(); };
$('apps').onclick = event => {
  const button = event.target.closest('.switch');
  if (!button) return;
  const app = apps.find(x => x.name === button.dataset.app), on = !isOn(button);
  toggle(button, on);
  attempt(async () => {
    try { await saveApps(apps.map(x => x === app ? { ...x, selected: on } : x)); }
    catch (error) { toggle(button, !on); throw error; }
    saved(button, app.label + (on ? ': Tide e lexon' : ': Tide nuk e lexon'));
  }, button);
};
$('customApp').onsubmit = event => {
  event.preventDefault();
  const field = event.target.querySelector('input'), name = field.value.trim().replace(/\.exe$/i, '');
  if (!/^[\w.-]{1,80}$/.test(name)) { refuse(event.target); return toast('Shkruaj emrin e procesit, pa hapësira.'); }
  attempt(async () => {
    const known = apps.find(x => x.name.toLowerCase() === name.toLowerCase());
    await saveApps(known ? apps.map(x => x === known ? { ...x, selected: true } : x) : [...apps, { name, label: name, selected: true, running: false }]);
    field.value = '';
    showApps();
    saved(field, name + ': Tide e lexon');
  }, event.target);
};

// ---------- Privacy ----------
let sites = [], retention = 0, keep = null;
const PERIODS = [[30, '30 ditë'], [90, '90 ditë'], [180, '6 muaj'], [365, '1 vit'], [0, 'Gjithmonë']];
export async function loadPrivacy() {
  const data = await request('/privacy');
  retention = data.retentionDays;
  keep ? keep(retention, false) : keep = segments($('retention'), PERIODS, retention, askRetention);
  showSites(data.sites);
}
async function savePrivacy(next) {
  const data = await request('/privacy', { sites, retentionDays: retention, ...next });
  retention = data.retentionDays;
  return data.sites;
}
function showSites(next) {
  const old = new Set(sites);
  sites = next;
  $('sites').innerHTML = sites.map(x => `<span class="chip">${esc(x)}<button data-site="${esc(x)}" aria-label="Hiq ${esc(x)}">×</button></span>`).join('');
  if (old.size && !view.calm) all('.chip', $('sites')).forEach((el, i) => old.has(sites[i]) || el.animate([{ scale: '0' }, { scale: '1.15', offset: .6 }, { scale: '1' }], { duration: 520, easing: 'ease-out' }));
}
$('sites').onclick = event => {
  const button = event.target.closest('button');
  if (!button) return;
  const site = button.dataset.site, before = sites;
  attempt(async () => {
    const next = await savePrivacy({ sites: sites.filter(x => x !== site) });
    burst(button.parentElement, () => showSites(next));
    toast(`Faqja u hoq: ${site}. Tani mund të ruhet.`, () => attempt(async () => showSites(await savePrivacy({ sites: before }))));
  }, button);
};
$('addSite').onsubmit = event => {
  event.preventDefault();
  const field = event.target.querySelector('input'), site = field.value.trim();
  if (!site) return refuse(event.target);
  attempt(async () => {
    const next = await savePrivacy({ sites: [...sites, site] });
    if (next.length === sites.length) toast('Kjo faqe është tashmë në listë.');
    else saved(field, next.at(-1) + ' nuk do të ruhet');
    showSites(next);
    field.value = '';
  }, event.target);
};

// A shorter period erases old captures for good, so it says how many before anything is saved.
async function askRetention(value, set, button) {
  const days = +value, confirm = $('retentionConfirm'), [yes, no] = all('button', confirm);
  confirm.hidden = true;
  await attempt(async () => {
    const { captures } = days ? await request('/archive/older?days=' + days) : { captures: 0 };
    const save = async () => {
      confirm.firstElementChild.textContent = 'Po i fshij…';
      confirm.inert = true;
      try { await savePrivacy({ retentionDays: days }); }
      finally { confirm.hidden = true; confirm.inert = false; }
      set(days);
      if (captures) { changed.archive(); countPeriod(); }
      saved(button, days ? `Kujtimet ruhen ${PERIODS.find(x => x[0] === days)[1]}` : 'Kujtimet ruhen gjithmonë');
    };
    if (!captures) return save();
    confirm.firstElementChild.textContent = captures === 1 ? '1 kapje më e vjetër do të fshihet përgjithmonë.' : `${count(captures, '', 'kapje')} më të vjetra do të fshihen përgjithmonë.`;
    confirm.hidden = false;
    yes.onclick = () => attempt(save, button);
    no.onclick = () => { confirm.hidden = true; };
  }, button);
}

// Deleting a period needs a long press, and the button says beforehand how much will be lost.
const wipe = $('deletePeriod'), from = $('deleteFrom'), to = $('deleteTo');
let period = null, holding = 0, counting = 0;
const say = text => wipe.firstElementChild.textContent = text;
export async function countPeriod() {
  const turn = ++counting;
  period = null;
  say('Po numëroj…');
  if (!from.value || !to.value || from.value > to.value) return say('Zgjidh një periudhë të vlefshme');
  const wanted = { from: from.value, to: to.value }, { captures } = await request('/archive/count', wanted);
  if (turn !== counting) return;
  period = wanted;
  say(captures ? `Mbaj shtypur për të fshirë ${count(captures, 'kapje', 'kapje')}` : 'Nuk ka kapje. Mbaj shtypur për të fshirë kohën');
}
from.value = to.value = shift(today(), -7);
from.max = to.max = today();
from.onchange = to.onchange = () => attempt(countPeriod);
function release() {
  clearTimeout(holding);
  wipe.classList.remove('down');
}
function hold() {
  if (wipe.classList.contains('down')) return;
  if (!period) return refuse(wipe);
  wipe.classList.add('down');
  holding = setTimeout(() => {
    release();
    say('Po fshij…');
    attempt(async () => {
      const { captures } = await request('/archive/delete', period), [x, y] = middle(wipe);
      splash(x, y, 26, '#ff8a5c', 2);
      ripple(x, y, 2.2);
      plop(180, .1);
      toast(captures === 1 ? 'U fshi 1 kapje' : `U fshinë ${count(captures, '', 'kapje')}`);
      changed.archive();
      await countPeriod();
    }, wipe);
  }, 1500);
}
wipe.onpointerdown = event => { if (!event.button) hold(); };
for (const name of ['pointerup', 'pointerleave', 'pointercancel', 'blur', 'keyup']) wipe.addEventListener(name, release);
wipe.onkeydown = event => { if (event.key === ' ' || event.key === 'Enter') { event.preventDefault(); hold(); } };

// ---------- Search by meaning ----------
const getModel = $('getModel'), dropModel = $('dropModel'), megabytes = bytes => Math.round(bytes / 1e6);
let looking = 0, wasLoading = false;
function showModel({ installed, downloading, received, size, unread, problem }) {
  const share = Math.floor(received / size * 100);
  getModel.hidden = installed;
  getModel.disabled = downloading;
  getModel.style.setProperty('--full', downloading ? share : 0);
  getModel.firstElementChild.textContent = downloading ? `Po shkarkohet, ${share}% nga ${megabytes(size)} MB` : `Shkarko modelin, ${megabytes(size)} MB`;
  $('modelState').textContent = problem || (!installed ? '' : unread ? `Modeli po lexon arkivin. ${unread === 1 ? 'Mbetet 1 kapje' : `Mbeten ${count(unread, '', 'kapje')}`}, që tani gjenden vetëm me fjalë.` : 'Modeli i ka lexuar të gjitha kapjet.');
  dropModel.hidden = !installed && !downloading;
  dropModel.textContent = downloading ? 'Ndalo shkarkimin' : 'Hiqe modelin';
  if (wasLoading && installed) {
    const [x, y] = middle(dropModel);
    nod();
    splash(x, y, 18, '#5fe0d0', 1.6);
    ripple(x, y, 2);
    toast('Kërkimi sipas kuptimit është gati');
  }
  wasLoading = downloading;
  clearTimeout(looking);
  if (downloading || (installed && unread && !problem)) looking = setTimeout(() => loadModel().catch(() => {}), downloading ? 700 : 5000);
}
export const loadModel = async () => showModel(await request('/meaning'));
getModel.onclick = () => attempt(async () => showModel(await request('/meaning/install', {})), getModel);
dropModel.onclick = () => attempt(async () => {
  const stopping = wasLoading;
  wasLoading = false;
  showModel(await request('/meaning/remove', {}));
  toast(stopping ? 'Shkarkimi u ndal' : 'Modeli u hoq. Kërkimi me fjalë vazhdon.');
}, dropModel);

// ---------- The program itself ----------
const update = $('update');
let watching = 0;
function showProgram({ version, installed, autostart, updates, looking, looked, progress, ready, problem }) {
  $('version').textContent = `Tide ${version}` + (installed ? '' : '. Kjo kopje nuk vjen nga instaluesi, prandaj nuk përditësohet vetë.');
  $('program').hidden = !installed;
  if (!installed) return;
  toggle($('autostart'), autostart);
  toggle($('updates'), updates);
  update.disabled = looking;
  update.dataset.ready = ready || '';
  update.style.setProperty('--full', looking ? progress : 0);
  update.firstElementChild.textContent = looking ? progress ? `Po shkarkohet, ${progress}%` : 'Po kontrolloj…' : ready ? `Rinis dhe kalo në ${ready}` : 'Kontrollo për version të ri';
  $('updateState').textContent = looking ? '' : problem || (ready ? 'Hyn edhe vetë herën tjetër që niset Tide. Nëse Claude është i hapur, rinise edhe atë.' : looked ? 'Ke versionin më të ri.' : '');
  clearTimeout(watching);
  if (looking) watching = setTimeout(() => loadProgram().catch(() => {}), 700);
}
export const loadProgram = async () => showProgram(await request('/app'));
for (const [id, on, off] of [['autostart', 'Tide niset bashkë me Windows-in', 'Tide niset vetëm kur e hap ti'], ['updates', 'Tide përditësohet vetë', 'Tide nuk kërkon më versione të reja']])
  $(id).onclick = ({ currentTarget: button }) => attempt(async () => {
    const next = !isOn(button);
    showProgram(await request('/app', { [id]: next }));
    saved(button, next ? on : off);
  }, button);
update.onclick = () => attempt(async () => {
  if (!update.dataset.ready) return showProgram(await request('/app/look', {}));
  await request('/app/restart', {});
  update.disabled = true;
  update.firstElementChild.textContent = 'Po rinis Tide…';
  toast('Tide po riniset me versionin e ri. Faqja kthehet vetë.');
}, update);

// The numbers of a trial. The person copies them and decides whether to send them.
$('copyCounts').onclick = ({ currentTarget: button }) => attempt(async () => {
  const { version, days } = await request('/counts'), active = days.filter(x => x.minutes || x.searches), sum = name => active.reduce((total, x) => total + x[name], 0);
  const lines = active.map(x => `${x.day}: ${count(x.minutes, 'minutë', 'minuta')}, ${count(x.searches, 'kërkim', 'kërkime')}`);
  try { await navigator.clipboard.writeText([`Tide ${version}, 14 ditët e fundit`, `Ditë me përdorim: ${active.length}`, `Gjithsej: ${count(sum('minutes'), 'minutë', 'minuta')}, ${count(sum('searches'), 'kërkim', 'kërkime')}`, ...lines].join('\n')); }
  catch { return toast('Numrat nuk u kopjuan. Provo sërish.'); }
  saved(button, 'Numrat u kopjuan');
}, button);

// ---------- Feel ----------
toggle($('sound'), soundOn());
$('sound').onclick = ({ currentTarget: button }) => {
  setSound(!isOn(button));
  toggle(button, soundOn());
  plop(420, .1);
  saved(button, soundOn() ? 'Tingujt u ndezën' : 'Tingujt u fikën');
};
toggle($('motion'), !view.calm);
$('motion').onclick = ({ currentTarget: button }) => {
  setMotion(view.calm);
  toggle(button, !view.calm);
  saved(button, view.calm ? 'Animacionet u fikën' : 'Animacionet u ndezën');
};

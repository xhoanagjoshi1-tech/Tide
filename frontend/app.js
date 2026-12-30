// Starts the dashboard, moves through its one vertical world and shows whether Tide is reading.
import { $, all, clamp, today, dayName, wait } from './util.js';
import { request } from './api.js';
import { view, hooks, startSea, setHour, travel, gateScroll, ripple, redraw } from './sea.js';
import { middle, attempt, rain, toast, refuse } from './touch.js';
import { closeSheet, isOpen } from './sheet.js';
import { enter, showAccount } from './auth.js';
import * as day from './day.js';
import * as memories from './memories.js';
import * as settings from './settings.js';
import { loadPermission } from './permission.js';
import './chat.js';

const page = document.body.classList;

// ---------- The clock ----------
function tick() {
  const now = new Date(), hour = now.getHours();
  setHour(hour + now.getMinutes() / 60);
  $('greeting').textContent = hour >= 4 && hour < 11 ? 'Mirëmëngjes' : hour >= 11 && hour < 17 ? 'Mirëdita' : 'Mirëmbrëma';
}
tick();
startSea();

// ---------- Moving between sky, surface and days ----------
const header = document.querySelector('header'), gauge = $('gauge').firstElementChild, MARKS = 7;
const toSky = () => 0, toSurface = () => view.surface, toDay = key => () => ($('day-' + key)?.offsetTop ?? $('days').offsetTop) - header.offsetHeight + 24, toMemories = () => $('topics').offsetTop - header.offsetHeight - 8;
const glide = (to, ms) => travel(() => clamp(to(), 0, document.documentElement.scrollHeight - view.height), ms);

let place = 1, marked = '';
function showPlace(where = place) {
  place = where;
  const days = memories.loadedDays(), middle = scrollY + view.height * .5;
  let current = 0;
  if (place === 2) days.forEach((key, i) => { if (($('day-' + key)?.offsetTop ?? Infinity) < middle) current = i; });
  // A long archive does not fit, so the list slides along with the depth.
  const first = clamp(current - 3, 0, Math.max(0, days.length - MARKS)), shown = days.slice(first, first + MARKS), names = [['sky', 'Cilësimet'], ['surface', 'Sipërfaqja'], ...shown.map(key => [key, dayName(key)])];
  const marks = JSON.stringify(names);
  if (marks !== marked) {
    marked = marks;
    gauge.innerHTML = names.map(([key, name]) => `<button data-go="${key}">${name}</button>`).join('');
  }
  const now = place === 0 ? 'sky' : place === 1 ? 'surface' : days[current];
  all('button', gauge).forEach(button => button.setAttribute('aria-current', button.dataset.go === now));
}
hooks.moved = showPlace;
memories.changed.list = () => showPlace();
gauge.onclick = event => {
  const key = event.target.closest('button')?.dataset.go;
  if (key) glide(key === 'sky' ? toSky : key === 'surface' ? toSurface : toDay(key));
};
$('pickDay').max = today();
$('pickDay').onchange = () => {
  const wanted = $('pickDay').value;
  if (!wanted || wanted > today()) return refuse($('gauge'));
  attempt(async () => {
    await memories.loadDays(wanted);
    const [nearest] = memories.loadedDays();
    if (!nearest) toast('Nuk ka kujtime deri në këtë ditë.');
    else if (nearest !== wanted) toast(`Dita më e afërt me kujtime: ${dayName(nearest).toLowerCase()}.`);
    await glide(nearest ? toDay(nearest) : toMemories);
  }, $('gauge'));
};
async function surface(ms) {
  closeSheet();
  memories.closeSearch();
  await glide(toSurface, ms);
  if ($('pickDay').value) { $('pickDay').value = ''; attempt(() => memories.loadDays(today())); }
}
$('gear').onclick = () => glide(page.contains('above') ? toSurface : toSky);
$('dive').onclick = () => glide(toMemories);
$('toSurface').onclick = () => surface(2200);
$('brand').onclick = () => surface();
day.state.chooseApps = () => glide(toSky);

$('shortcut').textContent = /Mac/.test(navigator.platform) ? '⌘ K' : 'Ctrl K';
addEventListener('keydown', event => {
  if (event.key === 'Escape') isOpen() ? closeSheet() : memories.closeSearch();
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k' && !view.locked) {
    event.preventDefault();
    closeSheet();
    $('query').focus();
    $('query').select();
  }
});
for (const id of ['query', 'taskTitle']) rain($(id));

// ---------- Recording ----------
const record = $('record');
let recorder = null, asked = 0;
async function refreshRecorder(action = 'state') {
  const turn = ++asked;
  try {
    if (action === 'pause') await request('/control/pause', {});
    const state = action === 'resume' ? await request('/control/resume', {}) : await request('/control/state');
    if (turn !== asked) return;
    recorder = state;
  } catch { if (turn === asked) recorder = null; }
  if (turn !== asked) return;
  const reading = recorder?.configured && recorder.permitted && !recorder.paused;
  view.paused = !reading;
  page.toggle('paused', !reading);
  record.disabled = false;
  record.textContent = !recorder ? 'Pa lidhje' : !recorder.configured ? 'Zgjidh programet' : !recorder.permitted ? 'Mungon leja' : reading ? 'Po regjistron' : 'Nis regjistrimin';
  record.title = !recorder ? 'Tide nuk po përgjigjet.' : !recorder.configured ? 'Tide lexon vetëm programet që zgjedh ti.'
    : !recorder.permitted ? 'Lejo Accessibility te System Settings, Privacy & Security.' : reading ? 'Kliko për ta ndaluar.' : 'Kliko për ta nisur.';
  day.state.configured = !recorder || recorder.configured;
  day.state.paused = !reading;
  day.sayToday();
  redraw();
}
record.onclick = () => {
  if (recorder && !recorder.configured) return glide(toSky);
  ripple(...middle(record), 2);
  refreshRecorder(!recorder ? 'state' : recorder.paused || !recorder.permitted ? 'resume' : 'pause');
};
settings.changed.apps = () => refreshRecorder();
settings.changed.archive = () => { attempt(day.loadToday); attempt(() => memories.loadDays()); };
day.state.arrived = () => attempt(memories.refreshToday);

// ---------- Leaving ----------
for (const [id, forget] of [['signOut', false], ['changeAccount', true]]) $(id).onclick = () => attempt(async () => {
  await memories.finishDeleting();
  await request('/auth/logout', { forget });
  await travel(gateScroll, 1700);
  location.replace('/'); // A new page keeps nothing from the archive in memory.
});

// ---------- Start ----------
async function start() {
  const { info, wasAtGate } = await enter();
  if (info.mac) $('customApp').querySelector('input').placeholder = 'Bundle ID, p.sh. com.apple.TextEdit';
  await settings.loadApps(); // Names of programs are needed by everything below.
  await Promise.all([refreshRecorder(), day.loadToday(), memories.loadTopics(), memories.loadDays(), settings.loadPrivacy(), settings.countPeriod(), settings.loadModel(), settings.loadProgram(), loadPermission()]);
  showAccount(info);
  $('gate').classList.add('bye');
  await wait(wasAtGate && !view.calm ? 300 : 0);
  $('gate').hidden = true;
  view.locked = false;
  page.remove('locked');
  await travel(toSurface, wasAtGate ? 2400 : 1100);
  page.add('ready');
  showPlace(1);
  memories.watchOlder();

  let date = today();
  const quietly = action => { if (!document.hidden) action().catch(() => {}); };
  setInterval(() => quietly(refreshRecorder), 5000);
  setInterval(() => quietly(day.loadToday), 15000);
  setInterval(() => quietly(settings.loadProgram), 60000);
  setInterval(() => {
    tick();
    if (date === today()) return;
    date = $('pickDay').max = today();
    attempt(() => memories.loadDays(date));
  }, 60000);
}
start().catch(error => { $('gateError').textContent = error.message + ' Ringarko faqen.'; });

// The surface: today's hours as a wave, and the tasks as paper boats.
import { $, all, esc, today, shift, dayName, duration, count } from './util.js';
import { request } from './api.js';
import { appName, appColor } from './apps.js';
import { view, sun, boats, berths, setHours, placeBoats, redraw, ripple, waterAt } from './sea.js';
import { middle, splash, float, fall, plop, nod, toast, attempt } from './touch.js';
import { openSheet, segments } from './sheet.js';

let tasks = [], newest = null, home = null;
export const state = { configured: true, paused: false, chooseApps() {}, arrived() {} };

// ---------- Today ----------
function perHour(activity) {
  const hours = new Array(24).fill(0);
  for (const { start, seconds } of activity) {
    let at = +start.slice(0, 2) * 60 + +start.slice(3), left = seconds / 60;
    while (left > 0 && at < 1440) {
      const hour = Math.floor(at / 60), part = Math.min(left, (hour + 1) * 60 - at);
      hours[hour] += part;
      at += part;
      left -= part;
    }
  }
  return hours.map(minutes => Math.min(60, minutes));
}

export async function loadToday() {
  home = await request('/home?day=' + today());
  setHours(perHour(home.activity));
  tasks = home.tasks;
  showBoats();
  sayToday();
  $('total').textContent = home.total ? count(home.total, 'kapje në arkiv', 'kapje në arkiv') : '';
  const latest = home.recent[0]?.id ?? 0, arrived = newest !== null && latest > newest;
  newest = latest;
  if (arrived) land();
}
// A new memory falls from the sun into the sea.
function land() {
  if (view.calm || sun.free || !$('found').hidden) return state.arrived();
  nod();
  const x = sun.x + 70;
  fall([sun.x, sun.y - 60], [x, waterAt(x) - scrollY], () => { splash(x, waterAt(x) - scrollY, 10, '#ffd9b0'); state.arrived(); });
}

let praise = 0;
export function sayToday() {
  if (!home || performance.now() < praise) return;
  const line = $('summary'), seconds = home.activity.reduce((sum, x) => sum + x.seconds, 0), streak = home.streak > 1 ? ` Ditë radhazi: ${home.streak}.` : '';
  if (seconds) line.innerHTML = `Sot ke punuar <button>${duration(seconds)}</button>.${streak}`;
  else if (!state.configured) line.innerHTML = 'Tide ende nuk lexon asgjë. <button>Zgjidh programet</button>';
  else line.textContent = 'Sot ende nuk ka punë të regjistruar.' + (state.paused ? ' Shtyp “Nis regjistrimin” kur të jesh gati.' : '');
}
$('summary').onclick = event => {
  const button = event.target.closest('button');
  if (!button) return;
  if (state.configured || home.activity.length) openTime(today(), button);
  else state.chooseApps();
};
addEventListener('click', event => {
  if (document.body.classList.contains('onWave') && !event.target.closest('button,input,#sheet,#gauge')) openTime(today(), null, [event.clientX, event.clientY]);
});

// ---------- Time in programs ----------
const RANGES = [[0, 'Dita'], [6, '7 ditë'], [29, '30 ditë']];
const WAVE = '<svg viewBox="0 0 400 200" preserveAspectRatio="none"><path d="M0 10q25-10 50 0t50 0 50 0 50 0 50 0 50 0 50 0 50 0V200H0z"/></svg>';
// The period ends with the day and starts some days before it.
export async function openTime(day, from, at = middle(from), before = 0) {
  openSheet('<p class="meta" id="timeRange"></p><h2 id="timeTotal">…</h2><div class="segments" id="timeChoice" role="radiogroup" aria-label="Periudha"></div><p id="timeStory"></p><div class="tubes" id="tubes"></div>', { at, color: '#5cc8ff', from });
  let wanted = 0;
  const load = back => attempt(async () => {
    wanted = back;
    const first = shift(day, -back), { apps, days } = await request(`/time?from=${first}&to=${day}`);
    if (wanted !== back || !$('tubes')) return;
    const total = apps.reduce((sum, x) => sum + x.seconds, 0), shown = apps.slice(0, 5), rest = apps.slice(5).reduce((sum, x) => sum + x.seconds, 0);
    $('timeRange').textContent = back ? `${dayName(first)} – ${dayName(day).toLowerCase()}` : dayName(day);
    $('timeTotal').textContent = total ? duration(total) + ' punë' : 'Asgjë e regjistruar';
    const busiest = [...days].sort((a, b) => b.seconds - a.seconds)[0];
    $('timeStory').textContent = !total ? '' : `Më gjatë ishe në ${appName(apps[0].app)}, ${duration(apps[0].seconds)}.` + (back && days.length > 1 ? ` Dita më e ngarkuar ishte ${dayName(busiest.day).toLowerCase()}, me ${duration(busiest.seconds)}.` : '');
    const most = Math.max(rest, shown[0]?.seconds ?? 1);
    $('tubes').innerHTML = [...shown.map(x => [appName(x.app), x.seconds, appColor(x.app)]), ...rest ? [['Të tjera', rest, '#9fb6bd']] : []].map(([name, seconds, color], i) =>
      `<div><span class="tube"><i style="--c:${color};--level:${(100 - seconds / most * 88).toFixed(0)}%;--n:${i}">${WAVE}</i></span>${esc(name)}<small>${duration(seconds)}</small></div>`).join('');
  });
  const ranges = RANGES.some(([length]) => length === before) ? RANGES : [...RANGES, [before, `${before + 1} ditë`]];
  segments($('timeChoice'), ranges, before, (value, set) => { set(value); load(+value); });
  load(before);
}

// ---------- Tasks ----------
const open = () => tasks.filter(task => !task.done);

function showBoats() {
  const wanted = open().slice(0, berths().length), sailing = boats.filter(boat => boat.sailing);
  for (const boat of [...boats])
    if (!boat.sailing && !wanted.some(task => task.id === boat.id)) { boat.el.remove(); boats.splice(boats.indexOf(boat), 1); }
  for (const task of wanted) {
    if (boats.some(boat => boat.id === task.id) || boats.length - sailing.length >= wanted.length) continue;
    const el = document.createElement('button');
    el.className = 'boat';
    el.title = task.title;
    el.setAttribute('aria-label', 'Kryeje: ' + task.title);
    el.innerHTML = '<i></i><b></b><svg viewBox="0 0 68 46" aria-hidden="true"><path fill="#fff" d="M34 4 52 27H16z"/><path fill="#dfe9ee" d="M34 4v23h18z"/><path fill="#fff" d="M4 21 18 40h32l14-19-13 6H17z"/><path fill="#cfdde4" d="M17 27h34l13-6-14 19H34z"/></svg>';
    el.querySelector('b').textContent = task.title;
    const boat = { id: task.id, title: task.title, el };
    el.onclick = () => finish(boat);
    boats.push(boat);
    $('boats').append(el);
  }
  placeBoats();
  redraw();
  const button = $('allTasks');
  button.hidden = !tasks.length;
  button.textContent = open().length > wanted.length ? `Edhe ${open().length - wanted.length} të tjera` : 'Lista';
}
const change = async data => {
  await request('/tasks', data);
  ({ tasks } = await request('/home?day=' + today()));
};

function finish(boat) {
  const task = tasks.find(x => x.id === boat.id);
  if (boat.sailing || !task) return;
  boat.sailing = performance.now();
  boat.el.classList.add('gone');
  boat.el.tabIndex = -1;
  nod();
  plop(520);
  redraw();
  const back = () => {
    clearTimeout(boat.end);
    boat.sailing = 0;
    boat.el.classList.remove('gone');
    boat.el.tabIndex = 0;
    if (!boats.includes(boat)) { boats.push(boat); $('boats').append(boat.el); }
    praise = 0;
    sayToday();
    redraw();
  };
  boat.end = setTimeout(() => { boat.el.remove(); boats.splice(boats.indexOf(boat), 1); showBoats(); }, 5300);
  const saving = change({ action: 'toggle', id: boat.id }).then(() => {
    toast('U krye: ' + boat.title, () => attempt(async () => { back(); await saving; await change({ action: 'toggle', id: boat.id }); showBoats(); }));
    if (!open().length) celebrate();
  }).catch(error => { back(); toast(error.message); });
}
function celebrate() {
  setTimeout(() => {
    if (open().length) return;
    praise = performance.now() + 8000;
    $('summary').textContent = 'Të gjitha detyrat u kryen. Deti është i yti.';
    setTimeout(sayToday, 8100);
    if (view.calm || sun.free) return;
    $('sun').animate([
      { translate: '0 0', rotate: '0deg' },
      { translate: '0 -190px', rotate: '200deg', offset: .45, easing: 'cubic-bezier(.5,0,.8,.5)' },
      { translate: '0 0', rotate: '360deg' }
    ], { duration: 1500, easing: 'cubic-bezier(.2,.8,.5,1)' }).onfinish = () => {
      splash(sun.x, sun.y + 40, 26, '#ffcf9e', 2.4);
      ripple(sun.x, sun.y + 40, 2.2);
      plop(240, .1);
    };
  }, view.calm ? 0 : 1500);
}

const form = $('taskForm'), field = $('taskTitle'), add = form.querySelector('button');
function unfold(on) {
  form.classList.toggle('on', on);
  field.tabIndex = on ? 0 : -1;
  add.textContent = on ? 'Hidhe në det' : 'Detyrë e re';
  if (on) field.focus();
}
form.onsubmit = event => {
  event.preventDefault();
  const title = field.value.trim();
  if (!form.classList.contains('on')) return unfold(true);
  if (!title) return unfold(false);
  attempt(async () => {
    const paper = field.getBoundingClientRect(), before = new Set(tasks.map(task => task.id));
    await change({ action: 'add', title });
    field.value = '';
    showBoats();
    sayToday();
    const boat = boats.find(x => !before.has(x.id));
    if (boat) fold(title, paper, boat);
    else toast('Deti është plot. Detyra u shtua te lista.');
  }, form);
};
field.onkeydown = event => { if (event.key === 'Escape') { field.value = ''; unfold(false); add.focus(); } };

// The written line folds into a boat and lands on the water.
function fold(title, from, boat) {
  const x = boat.goal * view.width + 20, y = () => waterAt(x) - scrollY;
  const land = () => { boat.hidden = false; boat.x = boat.goal; splash(x, y(), 16, '#fff', 1.4); ripple(x, y(), 1.7); plop(300, .08); redraw(); };
  if (view.calm) return land();
  boat.hidden = true;
  const paper = float('paper', `width:${from.width}px;height:${from.height}px`), left = x - from.width / 2, top = y() - 20 - from.height / 2;
  paper.textContent = title;
  const sheet = 'polygon(0 0,50% 0,100% 0,100% 50%,100% 100%,0 100%,0 50%)';
  paper.animate([
    { transform: `translate(${from.x}px,${from.y}px)`, clipPath: sheet },
    { transform: `translate(${from.x}px,${from.y - 34}px) rotate(-4deg)`, clipPath: sheet, offset: .22 },
    { transform: `translate(${(from.x + left) / 2}px,${from.y - 70}px) rotate(9deg) scale(.7,1.1)`, clipPath: 'polygon(12% 30%,50% 0,88% 30%,100% 45%,85% 100%,15% 100%,0 45%)', color: 'transparent', offset: .55 },
    { transform: `translate(${left}px,${top}px) scale(${68 / from.width},1)`, clipPath: 'polygon(25% 55%,50% 0,75% 55%,100% 45%,75% 100%,25% 100%,0 45%)', color: 'transparent' }
  ], { duration: 1150, easing: 'cubic-bezier(.45,0,.4,1)' }).onfinish = () => { paper.remove(); land(); };
}

// Every task, also the finished ones and those that did not fit in the sea.
const taskList = () => '<p class="meta">Detyrat</p><h2>' + (open().length ? count(open().length, 'detyrë për t’u kryer', 'detyra për t’u kryer') : 'Asgjë për t’u kryer') + '</h2><div class="list">' +
  tasks.map(task => `<div><button class="liq check" data-id="${task.id}" aria-pressed="${task.done}">${esc(task.title)}</button><button class="liq remove" data-remove="${task.id}" aria-label="Fshi detyrën ${esc(task.title)}">×</button></div>`).join('') + '</div>';
$('allTasks').onclick = event => openSheet(taskList(), {
  at: middle(event.currentTarget), color: '#ffc861', from: event.currentTarget,
  click: button => attempt(async () => {
    await change(button.dataset.remove ? { action: 'delete', id: +button.dataset.remove } : { action: 'toggle', id: +button.dataset.id });
    const place = all('button', $('sheetText')).indexOf(button);
    $('sheetText').innerHTML = taskList();
    (all('button', $('sheetText'))[place] ?? $('closeSheet')).focus();
    showBoats();
    sayToday();
  }, button)
});

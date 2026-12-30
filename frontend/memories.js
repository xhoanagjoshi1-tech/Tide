// The deep: one bubble for each page, document or conversation of a day. Older days lie deeper.
import { $, all, clamp, esc, mark, markPassage, today, shift, dayName, longDate, clock, hourOf, duration, count, wait } from './util.js';
import { request } from './api.js';
import { appName, appColor } from './apps.js';
import { view, hooks, sendLight, redraw } from './sea.js';
import { middle, burst, nod, plop, refuse, toast, saved, attempt, rise, squash, OUT, UNDO_TIME } from './touch.js';
import { openSheet, closeSheet } from './sheet.js';
import { openTime } from './day.js';

const STEP = 4, SHOWN = 12;
let days = [], older = false, storyteller = false, start = today(), topic = null, topics = [];
let reading = 0;                   // number of the newest list request, so that late answers are ignored
const whole = new Set();           // days that show every bubble
const leaving = new Set();         // memories that disappear while their deletion can still be undone
export const changed = { list() {}, search() {} };
export const loadedDays = () => days.map(x => x.day);

const nameOf = (day, memory) => `${day}|${memory.app}|${memory.title.toLowerCase()}`;
const sectionOf = day => $('day-' + day);
const list = (before, length) => request(`/memories?before=${before}&days=${length}${topic ? '&topic=' + encodeURIComponent(topic) : ''}`);

// ---------- Days ----------
export async function loadDays(first = start) {
  const turn = ++reading;
  start = first;
  const data = await list(start, STEP);
  if (turn !== reading) return;
  // What does not belong to the new list sinks before the rest gathers.
  const staying = new Set(data.days.flatMap(x => x.memories.map(memory => nameOf(x.day, memory)))), sinking = all('.memory').filter(el => !staying.has(el.dataset.name));
  sinking.forEach(el => el.classList.add('sunk'));
  if (sinking.length && !view.calm) await wait(420);
  if (turn !== reading) return;
  ({ days, older, storyteller } = data);
  whole.clear();
  const wanted = new Set(days.map(x => x.day));
  all('.day').forEach(el => wanted.has(el.dataset.day) || el.remove());
  render();
}
async function loadOlder() {
  if (!older || $('older').disabled) return;
  const turn = reading;
  $('older').disabled = true;
  try {
    const data = await list(shift(days.at(-1).day, -1), STEP);
    if (turn !== reading) return;
    days = [...days, ...data.days];
    older = data.older;
    render();
  } finally { $('older').disabled = false; watchOlder(); }
}
// Called when a new capture arrives while the page is open.
export async function refreshToday() {
  if (start !== today()) return;
  const turn = reading, data = await list(today(), 1);
  if (turn !== reading || data.days[0]?.day !== today()) return;
  days = [data.days[0], ...days.filter(x => x.day !== today())];
  render(true);
}

function render(arriving) {
  days.forEach((data, i) => {
    const section = sectionOf(data.day) ?? newSection(data.day);
    if ($('days').children[i] !== section) $('days').insertBefore(section, $('days').children[i] ?? null);
    fill(section, data, arriving);
  });
  let empty = $('noDays');
  if (days.length) empty?.remove();
  else if (!empty) {
    empty = document.createElement('p');
    empty.id = 'noDays';
    $('days').append(empty);
  }
  if (!days.length) empty.textContent = topic ? `Asnjë kapje nuk e përmend “${topic}”.` : 'Këtu do të shfaqen kujtimet e para, pasi të nisësh regjistrimin.';
  $('older').hidden = !older;
  place();
  redraw();
  changed.list();
}

const inView = new IntersectionObserver(entries => entries.forEach(x => x.target.classList.toggle('seen', x.isIntersecting)));
function newSection(day) {
  const section = document.createElement('section');
  section.className = 'day';
  section.id = 'day-' + day;
  section.dataset.day = day;
  section.innerHTML = `<h2></h2><p class="about"></p><div class="asks"><button class="pill liq" data-ask="story" aria-expanded="false">Më trego këtë ditë</button><button class="pill liq" data-ask="time">Koha</button></div><div class="reef"></div><button class="pill liq" data-ask="all" hidden></button>`;
  inView.observe(section);
  return section;
}
function fill(section, data, arriving) {
  const memories = data.memories.filter(x => !leaving.has(nameOf(data.day, x)));
  section.querySelector('h2').textContent = dayName(data.day);
  section.querySelector('.about').textContent = [
    dayName(data.day) !== longDate(data.day) && longDate(data.day), count(memories.length, 'kujtim', 'kujtime'), !topic && data.seconds && duration(data.seconds) + ' punë'
  ].filter(Boolean).join(', ');
  section.querySelector('[data-ask=story]').hidden = !!topic || !memories.length;
  const few = whole.has(data.day) ? memories : [...memories].sort((a, b) => b.captures - a.captures).slice(0, SHOWN);
  const shown = memories.filter(x => few.includes(x)), more = section.querySelector('[data-ask=all]');
  more.hidden = shown.length === memories.length;
  more.textContent = `Shfaq edhe ${memories.length - shown.length}`;

  const reef = section.querySelector('.reef'), old = new Map(all('.memory', reef).map(el => [el.dataset.name, el]));
  const bubbles = shown.map(memory => {
    const name = nameOf(data.day, memory), el = old.get(name) ?? newBubble(name, memory, arriving || old.size > 0);
    el.dataset.id = memory.id;
    el.dataset.hour = hourOf(memory.from);
    el.classList.remove('sunk');
    el.style.setProperty('--size', Math.round(38 + Math.min(1, Math.log2(memory.captures + 1) / 6) * 36) + 'px');
    el.querySelector('b').textContent = memory.title;
    el.querySelector('small').textContent = `${appName(memory.app)}, ${clock(memory.from)}`;
    return el;
  });
  // Moving an element would take away its focus, so the list is touched only when it changed.
  if (bubbles.length !== reef.children.length || bubbles.some((el, i) => el !== reef.children[i])) reef.replaceChildren(...bubbles);
}
function newBubble(name, memory, arriving) {
  const el = document.createElement('button');
  el.className = 'memory' + (arriving ? ' new' : '');
  el.dataset.name = name;
  el.style.cssText = `--c:${appColor(memory.app)};--pace:${(3 + Math.random() * 2.2).toFixed(1)}s`;
  el.innerHTML = '<span class="orb"></span><span><b></b><small></small></span>';
  return el;
}
// Bubbles stand at their hour from left to right, in as few rows as fit.
function place() {
  for (const reef of all('.reef')) {
    const width = reef.clientWidth, narrow = width < 640, bubbles = [...reef.children], hours = bubbles.map(el => +el.dataset.hour), ends = [];
    const first = Math.min(8, ...hours), last = Math.max(19, ...hours);
    let rows = 0;
    bubbles.forEach((el, i) => {
      const left = narrow ? i % 2 * 26 : (hours[i] - first) / (last - first) * (width - 270);
      let row = narrow ? i : ends.findIndex(end => end + 26 <= left);
      if (row < 0) row = ends.length;
      ends[row] = left + 264;
      rows = Math.max(rows, row + 1);
      el.style.left = left + 'px';
      el.style.top = row * 102 + (narrow ? 0 : i * 37 % 22) + 'px';
    });
    reef.style.height = rows ? rows * 102 + 24 + 'px' : 0;
  }
}
hooks.layout = place;

$('days').onclick = event => {
  const button = event.target.closest('button'), day = event.target.closest('.day')?.dataset.day;
  if (!button) return;
  if (button.dataset.ask === 'time') openTime(day, button);
  else if (button.dataset.ask === 'story') attempt(() => tell(button, days.find(x => x.day === day)), button);
  else if (button.dataset.ask === 'all') { whole.add(day); fill(sectionOf(day), days.find(x => x.day === day), true); place(); redraw(); }
  else attempt(() => openMemory(+button.dataset.id, button), button);
};
$('older').onclick = () => attempt(loadOlder);
const nearEnd = new IntersectionObserver(entries => { if (entries[0].isIntersecting && !view.locked) attempt(loadOlder); }, { rootMargin: '500px' });
// Watching again reports the position once more, for when the new days are too short to push the end away.
export function watchOlder() { nearEnd.unobserve($('older')); nearEnd.observe($('older')); }

// ---------- The story of a day ----------
async function tell(button, data) {
  const told = button.closest('.day').querySelector('.told');
  if (told) { told.remove(); button.textContent = 'Më trego këtë ditë'; button.setAttribute('aria-expanded', false); return; }
  if (button.disabled) return;
  button.disabled = true;
  button.textContent = 'Po e kujtoj…';
  let text;
  try { text = await written(data.day) ?? await fromFacts(data); }
  finally { button.disabled = false; button.textContent = 'Më trego këtë ditë'; }
  if (!button.isConnected) return;
  const line = document.createElement('p');
  line.className = 'told';
  line.innerHTML = text.split(/(\s+)/).map((word, i) => /\S/.test(word) ? `<i style="--n:${Math.min(i / 2, 80)}">${esc(word)}</i>` : esc(word)).join('');
  button.closest('.asks').after(line);
  button.textContent = 'Mbylle';
  button.setAttribute('aria-expanded', true);
}
// Written by the local model when one is set up. Without it the archive answers with a plain list, which starts like this.
async function written(day) {
  if (!storyteller) return null;
  const { summary } = await request('/chronicle?level=day&period=' + day);
  return summary.startsWith('Përmbledhje day') ? null : summary;
}
async function fromFacts({ day, memories }) {
  const { apps } = await request(`/time?from=${day}&to=${day}`), first = memories[0], last = memories.at(-1), most = [...memories].sort((a, b) => b.captures - a.captures)[0];
  const named = x => `“${x.title}” në ${appName(x.app)}`;
  return [
    `Dita nisi në ${clock(first.from)} me ${named(first)}.`,
    apps[0] && `Më gjatë ishe në ${appName(apps[0].app)}, ${duration(apps[0].seconds)}.`,
    most !== first && most.captures > 2 && `Më shumë u ndale te ${named(most)}.`,
    last !== first && last !== most && `E fundit ishte ${named(last)}, në ${clock(last.from)}.`
  ].filter(Boolean).join(' ');
}

// ---------- One memory ----------
const neighbour = (memory, when) => memory ? `<button class="liq" data-id="${memory.id}" style="--c:${appColor(memory.app)};--size:44px"><span class="orb"></span><span><small>${when}, ${clock(memory.at)}</small><b>${esc(memory.title)}</b></span></button>` : '';

export async function openMemory(id, from, words = [], passage = '') {
  const at = middle(from.querySelector?.('.orb') || from), memory = await request('/memory?id=' + id), { moments } = memory, day = memory.at.slice(0, 10);
  let place = moments.findIndex(x => x.id === id);
  openSheet(`<p class="meta">${esc(appName(memory.app))}, ${dayName(day).toLowerCase()} në <span id="moment">${clock(memory.at)}</span></p>
    <h2>${esc(memory.title)}</h2><p id="address"></p>
    ${moments.length > 1 ? `<label class="moments"><span id="momentPlace"></span><input type="range" id="moments" min="0" max="${moments.length - 1}" value="${place}"></label>` : ''}
    <div class="acts"><button class="liq" data-act="copy">Kopjo tekstin</button><button class="liq soft" data-act="delete">Fshije</button></div>
    <p class="captured" id="captured"></p>
    <div class="around" id="around"></div>`, {
    at, color: appColor(memory.app), from,
    click: button => {
      if (button.dataset.id) attempt(() => openMemory(+button.dataset.id, button), button);
      if (button.dataset.act === 'copy') copy(button, `${memory.title}\n${memory.body}`);
      if (button.dataset.act === 'delete') { closeSheet(); remove(id, `${day}|${memory.app}|${memory.title.toLowerCase()}`, memory.title); }
    }
  });
  const show = ({ at, url, body, previous, next }) => {
    memory.body = body;
    $('moment').textContent = clock(at);
    $('captured').innerHTML = passage ? markPassage(body, passage) : mark(body, words);
    const link = /^https?:\/\//.test(url) ? Object.assign(document.createElement('a'), { href: url, textContent: url, target: '_blank', rel: 'noopener noreferrer' }) : '';
    $('address').replaceChildren(link);
    $('around').innerHTML = neighbour(previous, 'Më parë') + neighbour(next, 'Më pas');
  };
  show(memory);
  // The passage an answer or a search came from can be far down.
  if (passage) setTimeout(() => $('captured')?.querySelector('mark')?.scrollIntoView({ block: 'center', behavior: view.calm ? 'auto' : 'smooth' }), view.calm ? 0 : 700);
  const slider = $('moments');
  if (!slider) return;
  // The same window through the day: each step is the text as it looked at that time.
  const label = () => $('momentPlace').textContent = `Kapja ${place + 1} nga ${moments.length}, ${clock(moments[place].at)}`;
  label();
  let pending = 0;
  slider.oninput = () => {
    place = +slider.value;
    label();
    clearTimeout(pending);
    pending = setTimeout(() => attempt(async () => {
      const wanted = moments[place], data = await request('/memory?id=' + wanted.id);
      if (slider.isConnected && moments[place] === wanted) { id = wanted.id; show(data); rise($('captured')); }
    }), 90);
  };
}
async function copy(button, text) {
  let done = true;
  try { await navigator.clipboard.writeText(text); } catch { done = false; }
  button.textContent = done ? 'U kopjua' : 'Nuk u kopjua';
  squash(button);
  if (done) nod();
  setTimeout(() => { if (button.isConnected) button.textContent = 'Kopjo tekstin'; }, 1600);
}

// ---------- Deleting ----------
// The bubble pops at once, but the text is erased from the disk only when it can no longer be brought back.
let pendingDeletion = null;
function erase(options) {
  if (!pendingDeletion) return;
  const { id, name, timer } = pendingDeletion;
  pendingDeletion = null;
  clearTimeout(timer);
  return request('/memory/delete', { id }, options).then(() => {
    days.forEach(data => data.memories = data.memories.filter(x => nameOf(data.day, x) !== name));
    leaving.delete(name);
  }, error => { leaving.delete(name); render(); toast('Nuk u fshi. ' + error.message); });
}
addEventListener('pagehide', () => erase({ keepalive: true }));
export const finishDeleting = () => erase();

function remove(id, name, title) {
  erase();
  leaving.add(name);
  $('found').hidden = true;
  const timer = setTimeout(erase, UNDO_TIME + 200);
  pendingDeletion = { id, name, timer };
  setTimeout(() => {
    const bubble = all('.memory').find(el => el.dataset.name === name), gone = () => { if (leaving.has(name)) render(); };
    bubble ? burst(bubble, gone) : gone();
    toast('U fshi: ' + title, () => {
      if (pendingDeletion?.timer !== timer) return;
      clearTimeout(timer);
      pendingDeletion = null;
      leaving.delete(name);
      render(true);
    });
  }, view.calm ? 0 : 400);
}

// ---------- Topics: names the person wants to follow through the whole archive ----------
const KINDS = [['topic', 'Temë'], ['person', 'Person'], ['project', 'Projekt'], ['org', 'Organizatë'], ['tool', 'Mjet'], ['document', 'Dokument']];
export async function loadTopics() {
  ({ topics } = await request('/wiki/topics'));
  const chip = (name, label) => `<button class="pill liq" data-topic="${esc(name)}" aria-pressed="${name === (topic ?? '')}">${esc(label)}</button>`;
  $('topics').innerHTML = (topics.length ? chip('', 'Të gjitha') + topics.map(x => chip(x.name, x.name)).join('') : '') + '<button class="pill liq" data-new aria-expanded="false">+ Temë e re</button>';
  about();
}
function about() {
  const chosen = topics.find(x => x.name === topic);
  $('aboutTopic').innerHTML = chosen ? `<p>${esc(chosen.summary)} <span>${count(chosen.snapshotCount, 'kapje', 'kapje')}.</span> <button data-remove>Hiqe temën</button></p>` : '';
}
async function choose(name) {
  topic = name || null;
  all('[data-topic]', $('topics')).forEach(x => x.setAttribute('aria-pressed', x.dataset.topic === name));
  about();
  await loadDays();
}
$('topics').onclick = event => {
  const button = event.target.closest('button');
  if (!button) return;
  if (button.dataset.topic !== undefined) return attempt(() => choose(button.dataset.topic), button);
  const open = !$('newTopic');
  button.setAttribute('aria-expanded', open);
  if (!open) return about();
  $('aboutTopic').innerHTML = `<form id="newTopic" class="field"><input name="name" maxlength="120" placeholder="Emri, p.sh. Himarë" aria-label="Emri i temës" autocomplete="off"><select name="kind" aria-label="Lloji">${KINDS.map(([value, label]) => `<option value="${value}">${label}</option>`).join('')}</select><input name="summary" placeholder="Çfarë është për ty?" aria-label="Përshkrimi" autocomplete="off"><button class="pill liq">Ruaje</button></form>`;
  const form = $('newTopic');
  rise(form);
  form.elements.name.focus();
  form.onsubmit = event => {
    event.preventDefault();
    const name = form.elements.name.value.trim().replace(/\s+/g, ' '), summary = form.elements.summary.value.trim();
    if (name.length < 2 || !summary) { refuse(form); return toast(summary ? 'Emri duhet të ketë të paktën 2 shkronja.' : 'Shkruaj me pak fjalë çfarë është, që tema të ruhet.'); }
    attempt(async () => {
      await request('/wiki/entity', { name, kind: form.elements.kind.value, summary });
      saved(form, 'Tema u ruajt: ' + name);
      topic = name;
      await loadTopics();
      await loadDays();
    }, form);
  };
};
$('aboutTopic').onclick = event => {
  if (!event.target.closest('[data-remove]')) return;
  const { name, kind, summary } = topics.find(x => x.name === topic);
  attempt(async () => {
    await request('/wiki/topic/delete', { name });
    topic = null;
    await loadTopics();
    await loadDays();
    toast('Tema u hoq. Kujtimet mbetën.', () => attempt(async () => { await request('/wiki/entity', { name, kind, summary }); await loadTopics(); }));
  });
};

// ---------- Search ----------
const query = $('query'), found = $('found'), findings = $('findings');
let asked = 0, hits = [], marks = [];
export const closeSearch = () => { found.hidden = true; asked++; changed.search(); };
$('searchForm').onsubmit = event => {
  event.preventDefault();
  const words = query.value.trim();
  if (!words) return refuse();
  attempt(async () => {
    const turn = ++asked;
    sendLight(1150);
    nod();
    plop(200, .1);
    const [data] = await Promise.all([request('/find?q=' + encodeURIComponent(words)), wait(view.calm ? 0 : 480)]);
    if (turn !== asked) return;
    ({ findings: hits, words: marks } = data);
    const title = hits.length ? count(hits.length, 'kujtim doli', 'kujtime dolën') + ' në sipërfaqe' : `Nuk gjeta asgjë për “${words}”`;
    changed.search();
    found.hidden = false;
    found.scrollTop = 0;
    findings.innerHTML = `<h2>${esc(title)}</h2>` + (hits.length ? hits.map(x => `<button class="hit liq" data-id="${x.id}" style="--c:${appColor(x.app)};--size:52px"><span class="orb"></span><span>
      <small>${esc(appName(x.app))}, ${dayName(x.at.slice(0, 10)).toLowerCase()} në ${clock(x.at)}${x.captures > 1 ? `, ${x.captures} kapje` : ''}${x.byMeaning ? ', kuptim i afërt' : ''}</small><b>${mark(x.title, marks)}</b><span class="text">${esc(x.text).replaceAll('\x01', '<mark>').replaceAll('\x02', '</mark>')}</span></span></button>`).join('') : `<p>Provo një fjalë tjetër ose më të shkurtër.${data.meaning ? '' : ' Te Cilësimet mund të ndezësh edhe kërkimin sipas kuptimit.'}</p>`);
    if (!hits.length) refuse();
    if (view.calm) return;
    all('.hit', findings).forEach((el, i) => el.animate([
      { transform: `translateY(${view.height * .8}px) scale(.7)`, opacity: 0 }, { opacity: 1, offset: .35 }, { transform: 'none', opacity: 1 }
    ], { duration: 800 + Math.min(i, 8) * 90, delay: Math.min(i, 8) * 50, easing: OUT, fill: 'backwards' }));
  }, $('searchForm'));
};
query.addEventListener('input', () => { if (!query.value) closeSearch(); });
found.onclick = event => {
  const hit = event.target.closest('.hit'), chosen = hits.find(x => x.id === +hit?.dataset.id);
  if (chosen) attempt(() => openMemory(chosen.id, hit, marks, chosen.byMeaning ? chosen.text : ''), hit);
  else if (event.target === found || event.target === findings) closeSearch();
};
addEventListener('keydown', event => {
  if (found.hidden || findings.hidden || !['ArrowDown', 'ArrowUp'].includes(event.key) || $('sheet').className === 'on') return;
  const shown = all('.hit', findings), i = shown.indexOf(document.activeElement);
  event.preventDefault();
  (shown[clamp(i + (event.key === 'ArrowDown' ? 1 : -1), 0, shown.length - 1)] ?? query).focus();
});

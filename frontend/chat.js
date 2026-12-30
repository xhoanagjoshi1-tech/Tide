// Questions to the archive. Claude writes the answer, and every claim opens the memory it came from.
import { $, all, esc, dayName, longDate, clock, count } from './util.js';
import { request, pieces } from './api.js';
import { appName, appColor } from './apps.js';
import { view, sendLight } from './sea.js';
import { attempt, burst, middle, nod, plop, refuse, rise, toast, UNDO_TIME } from './touch.js';
import { openMemory, closeSearch, changed as memories } from './memories.js';
import { openTime } from './day.js';
import { permission, ready, allow, loadPermission, changed as kept } from './permission.js';

const found = $('found'), chat = $('chat'), findings = $('findings'), query = $('query');
let id = 0;                 // the saved conversation, or 0 before the first answer
let writing = null;         // stops the answer that is being written
let exchanges = [];         // what is shown, oldest first
let deleting = null;        // a conversation that can still be brought back

// ---------- Opening and closing ----------
function open(html) {
  found.hidden = false;
  $('ask').hidden = findings.hidden = true;
  chat.hidden = false;
  chat.innerHTML = html;
  found.scrollTop = 0;
}
function close() {
  writing?.abort();
  writing = null;
  [id, exchanges] = [0, []];
  chat.hidden = true;
  chat.replaceChildren();
  $('ask').hidden = findings.hidden = false;
}
memories.search = close;
kept.chats = close;
const back = () => findings.childElementCount ? '<button class="pill liq" data-act="back">Kthehu te gjetjet</button>' : '';
const top = title => `<div class="bar">${back()}<button class="pill liq" data-act="chats">Bisedat</button><button class="pill liq" data-act="close">Mbylle</button></div><h2>${esc(title)}</h2>`;

// The first Escape only stops an answer, so that nothing already written is lost by accident.
addEventListener('keydown', event => {
  if (event.key !== 'Escape' || !writing || $('sheet').className === 'on') return;
  event.stopImmediatePropagation();
  writing.abort();
}, true);

$('askTide').onclick = ({ currentTarget: button }) => {
  const question = query.value.trim();
  if (!question) return refuse(button);
  begin(question);
};
function begin(question) {
  if (!ready()) return consent(question);
  page('Pyet Tide');
  ask(question);
}
function page(title) {
  [id, exchanges] = [0, []];
  open(`${top(title)}<div id="exchanges"></div>
    <form id="followUp" class="field"><input maxlength="2000" autocomplete="off" placeholder="Pyet më tej" aria-label="Pyet më tej"><button class="warm liq">Pyet</button></form>`);
}

// ---------- Permission, before the first question ----------
function consent(question) {
  open(`${top('Para pyetjes së parë')}<div class="consent">
    <p>Përgjigjen e shkruan Claude, një shërbim i Anthropic në internet. Për këtë, një pjesë e arkivit del nga ky kompjuter.</p>
    <ul class="facts">${$('chatFacts').innerHTML}</ul>
    <form id="consent">${permission.key ? '' : `<label>Çelësi nga Claude Console<input name="key" type="password" autocomplete="off" placeholder="sk-ant-…"></label>
      <small>Krijohet te <a href="https://platform.claude.com/settings/keys" target="_blank" rel="noopener noreferrer">platform.claude.com</a> dhe ruhet vetëm në këtë kompjuter.</small>`}
      <div class="ways"><button class="warm liq">E lejoj, pyet</button><button type="button" class="pill liq" data-act="${findings.childElementCount ? 'back' : 'close'}">Jo tani</button></div></form></div>`);
  $('consent').onsubmit = event => {
    event.preventDefault();
    const key = event.target.elements.key?.value.trim();
    if (key === '') return refuse(event.target);
    attempt(async () => { await allow(key); begin(question); }, event.target);
  };
}

// ---------- One question ----------
const list = () => $('exchanges');
function add(question) {
  const el = document.createElement('article');
  el.innerHTML = `<p class="question">${esc(question)}</p><div class="steps" role="status"></div><div class="answer"></div><div class="after"></div>`;
  list().append(el);
  return el;
}
const period = (from, to) => !from && !to ? '' : from === to ? dayName(from).toLowerCase() : [from && 'nga ' + longDate(from), to && 'deri më ' + longDate(to)].filter(Boolean).join(' ');
const did = ({ tool, query, from, to, title }) => ({
  search_memories: `Kërkoi “${query}” ${period(from, to)}`, read_memory: title ? `Lexoi “${title}”` : 'Kërkoi një kujtim', list_day: `Pa ditën: ${period(from, to)}`, time_spent: `Pa kohën: ${period(from, to)}`
}[tool] ?? '').trim();

async function ask(question) {
  const el = add(question), steps = el.querySelector('.steps'), answer = el.querySelector('.answer'), field = $('followUp'), stop = writing = new AbortController();
  field.inert = true;
  steps.innerHTML = '<p class="thinking"><i></i><i></i><i></i><span>Po kërkoj në arkiv</span><button class="pill liq" data-act="stop">Ndalo</button></p>';
  rise(el);
  found.scrollTop = found.scrollHeight;
  sendLight(1150);
  plop(200, .1);
  const says = text => steps.querySelector('.thinking span').textContent = text;
  // The page follows the answer only while the person is reading its end.
  const follow = change => {
    const atEnd = found.scrollTop + found.clientHeight > found.scrollHeight - 90;
    change();
    if (atEnd) found.scrollTop = found.scrollHeight;
  };
  let sources = [], done = null, problem = '';
  try {
    for await (const piece of pieces('/chat/ask', { question, chat: id }, stop.signal)) follow(() => {
      if (piece.type === 'step') {
        const line = document.createElement('p');
        line.textContent = did(piece) + (piece.tool === 'search_memories' ? `: ${count(piece.found, 'kujtim', 'kujtime')}` : '');
        steps.lastElementChild.before(line);
        rise(line);
        plop(300 + steps.childElementCount * 40, .04);
        says('Po lexoj');
      }
      if (piece.type === 'text') { says('Po shkruaj'); answer.insertAdjacentHTML('beforeend', `<span class="fresh">${esc(piece.text)}</span>`); }
      if (piece.type === 'cite') { sources = [...sources, ...piece.sources]; answer.insertAdjacentHTML('beforeend', cites(piece.numbers, sources)); }
      if (piece.type === 'clear') { sources = []; answer.replaceChildren(); }
      if (piece.type === 'done') done = piece;
      if (piece.type === 'error') problem = piece.message;
    });
    if (!done && !problem) problem = 'Përgjigjja u ndërpre. Provo sërish.';
  } catch (error) {
    problem = stop.signal.aborted ? 'U ndal.' : error.message;
    if (error.status === 404) id = 0; // The conversation was deleted meanwhile, so the next question starts a new one.
  }
  if (!el.isConnected) return;
  writing = null;
  field.inert = false;
  steps.replaceChildren();
  loadPermission().catch(() => {});
  if (!done) {
    // What was already written stays readable, but it was not kept.
    follow(() => { el.querySelector('.after').innerHTML = `<p class="note" role="alert">${esc(problem)} <button data-act="again">Pyet sërish</button></p>`; });
    el.dataset.question = question;
    if (!stop.signal.aborted) refuse();
    return;
  }
  id = done.chat;
  follow(() => finish(el, done));
  nod();
  if (!done.chat) toast('Një kujtim u fshi ndërkohë, prandaj kjo bisedë nuk u ruajt.');
  field.querySelector('input').focus({ preventScroll: true });
}

// ---------- The answer ----------
const colour = source => source.id ? appColor(source.app) : '#5cc8ff';
const cites = (numbers, sources) => numbers.map(n => sources.find(x => x.number === n)).filter(Boolean)
  .map(x => `<button class="cite" data-source="${x.number}" style="--c:${colour(x)}" aria-label="Burimi ${x.number}: ${esc(x.title)}" title="${esc(x.title)}">${x.number}</button>`).join('');
const where = source => source.id ? `${appName(source.app)}, ${dayName(source.at.slice(0, 10)).toLowerCase()} në ${clock(source.at)}` : period(source.from, source.to);
const short = text => text.length > 180 ? text.slice(0, 180).replace(/\s+\S*$/, '') + '…' : text;

function finish(el, { question, answer }) {
  exchanges.push({ question, answer });
  el.dataset.index = exchanges.length - 1;
  el.querySelector('.answer').innerHTML = answer.segments.map(x => esc(x.text) + cites(x.sources, answer.sources)).join('');
  const sent = answer.sent.flatMap(x => x.pieces), after = el.querySelector('.after');
  after.innerHTML = [
    answer.unfinished && '<p class="note">Përgjigjja u ndërpre sepse doli shumë e gjatë.</p>',
    answer.sources.length ? `<div class="sources">${answer.sources.map(x => `<button class="liq" data-source="${x.number}" style="--c:${colour(x)};--size:34px"><span class="orb">${x.number}</span><span><b>${esc(x.title)}</b><small>${esc(where(x))}</small><span class="text">${esc(short(x.passage))}</span></span></button>`).join('')}</div>`
      : '<p class="note">Kjo përgjigje nuk ka burime nga arkivi.</p>',
    `<details><summary>Çfarë iu dërgua Claude${sent.length ? `: ${count(sent.length, 'pjesë', 'pjesë')} nga arkivi` : ''}</summary></details>`
  ].filter(Boolean).join('');
  // Read by few people and often long, so it is written only when it is opened.
  const details = after.querySelector('details');
  details.ontoggle = () => {
    details.ontoggle = null;
    details.insertAdjacentHTML('beforeend', `<p>U dërguan pyetja${+el.dataset.index ? ', përgjigjet para saj' : ''} dhe ${sent.length ? 'këto pjesë, fjalë për fjalë:' : 'asgjë nga arkivi.'}</p>` + answer.sent.map(x =>
      `<h3>${esc(did({ ...x, title: x.pieces[0]?.title }))}</h3>` + x.pieces.map(p => `<div class="sent"><b>${esc([p.app && appName(p.app), p.title].filter(Boolean).join(', '))}</b> <small>${esc(p.at.slice(0, 16))}</small><pre>${esc(p.texts.join('\n'))}</pre></div>`).join('')).join(''));
  };
  if (!view.calm) all('.sources button', after).forEach((button, i) => button.animate([{ opacity: 0, transform: 'translateY(30px) scale(.9)' }, { opacity: 1, transform: 'none' }], { duration: 600, delay: i * 70, easing: 'cubic-bezier(.16,1,.3,1)', fill: 'backwards' }));
}

// ---------- Saved conversations ----------
async function openChats() {
  await forget();
  const { chats } = await request('/chats');
  writing?.abort();
  [id, exchanges, writing] = [0, [], null];
  open(`<div class="bar">${back()}<button class="pill liq" data-act="close">Mbylle</button></div><h2>${chats.length ? 'Bisedat' : 'Ende asnjë bisedë'}</h2><p>Ruhen vetëm në këtë kompjuter. Kur fshin një kujtim, fshihen edhe bisedat që e përdorën.</p><div class="talks">${chats.map(x =>
    `<div class="talk" data-chat="${x.id}" style="--c:#5cc8ff"><button class="hit liq" data-act="open"><span><small>${dayName(x.at.slice(0, 10))} në ${clock(x.at)}, ${count(x.questions, 'pyetje', 'pyetje')}</small><b>${esc(x.title)}</b></span></button><button class="pill liq" data-act="delete" aria-label="Fshi bisedën ${esc(x.title)}">Fshije</button></div>`).join('')}</div>`);
  if (!view.calm) all('.talk', chat).slice(0, 10).forEach((el, i) => el.animate([{ opacity: 0, transform: 'translateY(60px)' }, { opacity: 1, transform: 'none' }], { duration: 600, delay: i * 45, easing: 'cubic-bezier(.16,1,.3,1)', fill: 'backwards' }));
}
async function openChat(wanted) {
  const saved = await request('/chats/open?id=' + wanted);
  page(saved.exchanges[0].question);
  id = wanted;
  for (const exchange of saved.exchanges) finish(add(exchange.question), exchange);
  found.scrollTop = 0;
}
// It is deleted for good only when it can no longer be brought back.
function forget(options) {
  if (!deleting) return;
  const { chat: gone, timer } = deleting;
  deleting = null;
  clearTimeout(timer);
  return request('/chats/delete', { id: gone }, options).then(loadPermission, error => toast('Biseda nuk u fshi. ' + error.message));
}
addEventListener('pagehide', () => forget({ keepalive: true }));
async function remove(talk) {
  await forget();
  const gone = +talk.dataset.chat, timer = setTimeout(forget, UNDO_TIME + 200);
  deleting = { chat: gone, timer };
  burst(talk, () => { talk.hidden = true; });
  toast('Biseda u fshi', () => {
    if (deleting?.timer !== timer) return;
    clearTimeout(timer);
    deleting = null;
    talk.getAnimations().forEach(x => x.cancel());
    talk.hidden = false;
  });
}
$('openChats').onclick = $('showChats').onclick = ({ currentTarget: button }) => attempt(openChats, button);

chat.addEventListener('submit', event => {
  if (event.target.id !== 'followUp') return;
  event.preventDefault();
  const field = event.target.querySelector('input'), question = field.value.trim();
  if (!question || writing) return refuse(event.target);
  if (!ready()) return consent(question);
  field.value = '';
  ask(question);
});
chat.addEventListener('click', event => {
  const button = event.target.closest('button');
  if (!button) return;
  const { act, source } = button.dataset, article = button.closest('article');
  if (source) {
    // While the answer is still being written its sources cannot be opened yet.
    const place = exchanges[article.dataset.index]?.answer.sources.find(x => x.number === +source);
    if (place) attempt(() => place.id ? openMemory(place.id, button, [], place.passage) : openTime(place.to, button, middle(button), Math.round((Date.parse(place.to) - Date.parse(place.from)) / 864e5)), button);
  }
  if (act === 'back') close();
  if (act === 'close') closeSearch();
  if (act === 'stop') writing?.abort();
  if (act === 'chats') attempt(openChats, button);
  if (act === 'open') attempt(() => openChat(+button.closest('.talk').dataset.chat), button);
  if (act === 'delete') attempt(() => remove(button.closest('.talk')), button);
  if (act === 'again') { const { question } = article.dataset; article.remove(); ask(question); }
});

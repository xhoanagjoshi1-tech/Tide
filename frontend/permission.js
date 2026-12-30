// What the person lets Claude receive. Nothing is sent before they allow it, here or before their first question.
import { $, all, esc, count } from './util.js';
import { request } from './api.js';
import { appName } from './apps.js';
import { attempt, refuse, saved, toast } from './touch.js';
import { segments } from './sheet.js';

export let permission = { allowed: false, key: null, chats: 0 };
export const changed = { chats() {} };
export const ready = () => permission.allowed && !!permission.key;

const SHOWN = 6;
let limit = null, showAll = false;

export async function loadPermission() { show(await request('/chat')); }
export async function allow(key) {
  if (key) show(await request('/chat/key', { key }));
  show(await request('/chat/settings', { allowed: true }));
}

function show(next) {
  permission = next;
  $('chatAllowed').setAttribute('aria-checked', next.allowed);
  $('askedToday').textContent = next.asked ? `${count(next.asked, 'pyetje', 'pyetje')} sot` : '';
  $('chatKey').hidden = !!next.key;
  $('keptKey').hidden = !next.key;
  $('keptKey').firstElementChild.textContent = `Ruhet çelësi që mbaron me ${next.key}`;
  $('keptChats').hidden = $('openChats').hidden = !next.chats;
  $('dropChatsConfirm').hidden = true;
  const apps = showAll ? next.apps : next.apps.slice(0, SHOWN);
  $('chatApps').innerHTML = !next.apps.length ? '<p>Programet shfaqen këtu pasi Tide t’i ketë lexuar.</p>'
    : apps.map(x => `<div class="line"><span>${esc(appName(x.name))}</span><button class="switch" role="switch" data-app="${esc(x.name)}" aria-checked="${x.send}" aria-label="${esc(appName(x.name))}"><i></i></button></div>`).join('')
      + (apps.length < next.apps.length ? `<button class="pill liq" data-more>Shfaq edhe ${count(next.apps.length - apps.length, 'program', 'programe')}</button>` : '');
  limit ? limit(next.limit, false) : limit = segments($('chatLimit'), next.limits.map(x => [x, x]), next.limit, (value, set, button) => attempt(async () => {
    show(await request('/chat/settings', { limit: +value }));
    set(value);
    saved(button, `Deri në ${value} pyetje në ditë`);
  }, button));
}

$('chatAllowed').onclick = ({ currentTarget: button }) => attempt(async () => {
  if (permission.allowed) {
    show(await request('/chat/settings', { allowed: false }));
    return saved(button, 'Asgjë nuk i dërgohet më Claude');
  }
  await allow();
  saved(button, permission.key ? 'Tani mund të pyesësh arkivin' : 'Mungon vetëm çelësi nga Claude Console');
  if (!permission.key) $('chatKey').querySelector('input').focus({ preventScroll: true });
}, button);
$('chatKey').onsubmit = event => {
  event.preventDefault();
  const field = event.target.querySelector('input'), key = field.value.trim();
  if (!key) return refuse(event.target);
  attempt(async () => {
    show(await request('/chat/key', { key }));
    field.value = '';
    saved($('keptKey'), permission.allowed ? 'Tani mund të pyesësh arkivin' : 'Çelësi u ruajt. Lejo pyetjet për të nisur.');
  }, event.target);
};
$('keptKey').lastElementChild.onclick = ({ currentTarget: button }) => attempt(async () => {
  show(await request('/chat/key', { key: '' }));
  toast('Çelësi u hoq nga ky kompjuter');
}, button);
$('chatApps').onclick = event => {
  const button = event.target.closest('button');
  if (!button) return;
  if (button.dataset.more !== undefined) { showAll = true; return show(permission); }
  const { app } = button.dataset, send = button.getAttribute('aria-checked') !== 'true';
  attempt(async () => {
    show(await request('/chat/settings', { app, send }));
    saved(all('.switch', $('chatApps')).find(x => x.dataset.app === app), appName(app) + (send ? ': mund të dërgohet' : ': nuk dërgohet'));
  }, button);
};
$('dropChats').onclick = () => { $('dropChatsConfirm').hidden = false; };
const [yes, no] = all('button', $('dropChatsConfirm'));
no.onclick = () => { $('dropChatsConfirm').hidden = true; };
yes.onclick = () => attempt(async () => {
  await request('/chats/delete', { all: true });
  await loadPermission();
  changed.chats();
  toast('Bisedat u fshinë');
}, yes);

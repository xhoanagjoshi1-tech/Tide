// The gate under the sea and the account. Tide opens this page with a one-time ticket in the address.
import { $ } from './util.js';
import { request, session } from './api.js';
import { sendLight } from './sea.js';
import { refuse, attempt, saved } from './touch.js';

const TICKET = /^#hyrja=([\w-]+)$/;
const fail = (el, message) => { $('gateError').textContent = message; if (el) refuse(el); };

async function openWithTicket() {
  const ticket = TICKET.exec(location.hash)?.[1];
  if (!ticket) return;
  history.replaceState(null, '', location.pathname + location.search);
  try { session.start((await request('/auth/open', { ticket })).session); }
  catch { } // A used or late ticket: the gate says what to do.
}

// Finishes a sign-in that comes back from the portal. Returns what went wrong, or an empty text.
async function returnFromPortal() {
  if (location.pathname !== '/auth/return/tide') return null;
  const answer = new URLSearchParams(location.search);
  history.replaceState(null, '', '/');
  try { await request('/auth/finish', { code: answer.get('code') || '', state: answer.get('state') || '' }); return ''; }
  catch (error) { return /^\w+$/.test(error.message) ? 'Hyrja nuk u krye. Provo sërish.' : error.message; }
}

const leave = (button, isNew) => {
  button.disabled = true;
  request('/auth/start', { isNew }).then(({ url }) => location.assign(url)).catch(error => { button.disabled = false; fail(button, error.message); });
};

// Resolves when the person is inside, and says whether the gate was shown on the way.
export async function enter() {
  await openWithTicket();
  const problem = await returnFromPortal(), info = await request('/auth/status');
  if (info.signedIn) {
    if (problem === '') sendLight(900);
    return { info, wasAtGate: problem === '' };
  }
  if (!info.known) {
    session.end();
    $('gateText').textContent = info.mac ? 'Hape Tide me komandën «tide panel».' : 'Hape Tide nga ikona pranë orës.';
    return new Promise(() => {}); // Only Tide itself can open the page, with a new ticket.
  }
  $('gateText').textContent = info.email ? `Hyr si ${info.email}.` : 'Hyr për të nisur. Arkivi yt mbetet në këtë kompjuter.';
  $('ways').hidden = false;
  $('join').hidden = !!info.email;
  $('signIn').className = info.email ? 'warm liq' : 'pill liq';
  $('join').onclick = event => leave(event.currentTarget, true);
  $('signIn').onclick = event => leave(event.currentTarget, false);
  if (problem) fail($('ways'), problem);
  return new Promise(() => {}); // The portal brings the person back with a new page.
}

export function showAccount(info) {
  $('sessionInfo').textContent = info.accounts ? info.email : 'Arkivi ruhet vetëm në këtë kompjuter.';
  $('account').hidden = !info.accounts;
  if (!info.accounts) return;
  $('accountPage').href = info.page;
  const counts = $('counts');
  counts.setAttribute('aria-checked', info.counts);
  counts.onclick = () => attempt(async () => {
    info = await request('/auth/counts', { on: !info.counts });
    counts.setAttribute('aria-checked', info.counts);
    saved(counts, info.counts ? 'Tide dërgon numrat e përdorimit' : 'Tide nuk dërgon më asnjë numër');
  }, counts);
}

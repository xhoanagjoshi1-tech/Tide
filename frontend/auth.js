// The gate under the sea and the account. The code proves that the person can read files on this computer.
import { $, wait } from './util.js';
import { request, session } from './api.js';
import { sun, view, sendLight } from './sea.js';
import { float, nod, plop, refuse, rain } from './touch.js';

const PROOF = 'tideProof';
const fail = (el, message) => { $('gateError').textContent = message; refuse(el); };

async function startProvider(config) {
  const result = await request('/auth/start', config);
  sessionStorage.setItem(PROOF, result.proof);
  location.assign(result.url);
}

// Finishes a sign-in with Google or Microsoft. Returns what went wrong, or an empty text.
async function returnFromProvider() {
  if (!location.pathname.startsWith('/auth/return/')) return '';
  const answer = new URLSearchParams(location.search), provider = location.pathname.split('/').pop(), proof = sessionStorage.getItem(PROOF);
  history.replaceState(null, '', '/');
  sessionStorage.removeItem(PROOF);
  if (!proof || !answer.get('code')) return 'Hyrja u anulua ose nuk u autorizua.';
  try {
    session.start((await request('/auth/finish', { provider, proof, code: answer.get('code'), state: answer.get('state') })).session);
    return '';
  } catch { return 'Hyrja dështoi. Kontrollo konfigurimin dhe llogarinë e zgjedhur.'; }
}

// The code flies into the sun, one drop for each character.
async function feed(length) {
  if (view.calm) return;
  const box = $('code').getBoundingClientRect(), drops = Math.min(length, 16);
  for (let i = 0; i < drops; i++) {
    const drop = float('flying'), x = box.x + 18 + i * (box.width - 36) / 16, y = box.y + box.height / 2;
    drop.animate([
      { transform: `translate(${x}px,${y}px)`, opacity: 1 },
      { transform: `translate(${(x + sun.x) / 2 + (i % 2 ? 70 : -70)}px,${(y + sun.y) / 2}px) scale(1.5)`, offset: .5 },
      { transform: `translate(${sun.x}px,${sun.y}px) scale(.2)`, opacity: .4 }
    ], { duration: 720, delay: i * 45, easing: 'ease-in-out', fill: 'both' }).onfinish = () => { drop.remove(); nod(); plop(420 + i * 40); };
  }
  await wait(760 + drops * 45);
}

function askCode(info) {
  $('unlock').hidden = false;
  $('codePath').textContent = info.mac ? '~/Library/Application Support/Tide/setup-code.txt' : '%LOCALAPPDATA%\\Tide\\setup-code.txt';
  const form = $('unlock'), field = $('code'), file = $('setupFile');
  field.focus();
  $('copyPath').onclick = async () => {
    try {
      await navigator.clipboard.writeText($('codePath').textContent);
      $('gateError').textContent = info.mac ? 'U kopjua. Në Finder shtyp ⇧⌘G dhe ngjite.' : 'U kopjua. Ngjite te adresa e File Explorer.';
    } catch { $('gateError').textContent = 'Përzgjidh dhe kopjo vendin me dorë.'; }
  };
  $('chooseFile').onclick = () => file.click();
  file.onchange = async () => {
    const chosen = file.files[0];
    file.value = '';
    if (!chosen) return;
    if (chosen.name !== 'setup-code.txt' || chosen.size > 128) return fail(form, 'Zgjidh setup-code.txt nga dosja e Tide.');
    field.value = (await chosen.text()).trim();
    form.requestSubmit();
  };
  return new Promise(done => form.onsubmit = async event => {
    event.preventDefault();
    if (form.inert) return;
    const code = field.value.replace(/\s/g, '').toUpperCase();
    if (!/^[A-F0-9]{24}$/.test(code)) return fail(form, 'Kodi ka 24 shenja. Kopjoje nga skedari setup-code.txt ose zgjidh skedarin.');
    $('gateError').textContent = '';
    form.inert = true;
    try {
      const result = await request('/auth/setup', { code });
      session.start(result.session);
      field.blur();
      field.value = '';
      await feed(code.length);
      done();
    } catch (error) {
      form.inert = false;
      field.focus();
      fail(form, error.status === 401 ? 'Ky kod nuk është i saktë. Shiko sërish te setup-code.txt.' : error.message);
    }
  });
}

// Resolves when the person is inside. The result says whether the gate was shown and what failed on the way back from a provider.
export async function enter() {
  const problem = await returnFromProvider();
  const info = await request('/auth/status');
  if (info.signedIn) return { info, problem, wasAtGate: false };
  session.end();
  if (info.provider) {
    const button = $('signIn'), name = info.provider === 'google' ? 'Google' : 'Microsoft';
    button.hidden = false;
    button.textContent = 'Hyr me ' + name;
    button.onclick = () => startProvider({}).catch(error => fail(button, error.message));
    if (problem) fail(button, problem);
    return new Promise(() => {}); // The provider brings the person back with a new page.
  }
  if (problem) $('gateError').textContent = problem;
  await askCode(info);
  sendLight(900);
  return { info, problem: '', wasAtGate: true };
}

export function showAccount(info, problem) {
  $('sessionInfo').textContent = 'Arkivi ruhet vetëm në këtë kompjuter. ' + (info.provider
    ? `Hyrja bëhet me ${info.provider === 'google' ? 'Google' : 'Microsoft'}.` : 'Ke hyrë me kodin lokal.');
  $('connect').hidden = !!info.provider;
  if (problem) { $('connect').open = true; $('connectError').textContent = problem; }
  if (info.provider) return;
  $('redirect').textContent = info.microsoftRedirect;
  const link = config => startProvider(config).catch(() => { $('connectError').textContent = 'Lidhja dështoi. Kontrollo të dhënat e klientit.'; refuse($('connect')); });
  $('google').onsubmit = async event => {
    event.preventDefault();
    try {
      const client = JSON.parse(await $('clientFile').files[0].text()).installed;
      link({ provider: 'google', clientId: client.client_id, secret: client.client_secret });
    } catch { $('connectError').textContent = 'Zgjidh skedarin JSON të një klienti Google Desktop.'; }
  };
  $('microsoft').onsubmit = event => {
    event.preventDefault();
    link({ provider: 'microsoft', clientId: $('clientId').value.trim() });
  };
}
rain($('code'));

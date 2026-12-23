(async () => {
  const el = id => document.getElementById(id);
  const session = 'tideSession';
  const proof = 'tideProof';
  async function auth(route, data) {
    const response = await fetch('/auth/' + route, {
      method: data ? 'POST' : 'GET',
      headers: {
        Authorization: 'Bearer ' + (sessionStorage.getItem(session) || ''),
        'Content-Type': 'application/json'
      },
      body: data ? JSON.stringify(data) : undefined
    });
    if (response.status === 401 && route === 'setup') throw Error('Kodi nuk është i vlefshëm. Kontrollo kodin te setup-code.txt.');
    if (!response.ok) throw Error('Hyrja dështoi. Kontrollo konfigurimin dhe llogarinë e zgjedhur.');
    return response.json();
  }

  async function start(config) {
    try {
      const result = await auth('start', config);
      sessionStorage.setItem(proof, result.proof);
      location.assign(result.url);
    } catch (error) {
      el(el('login').hidden ? 'connectError' : 'loginError').textContent = error.message;
    }
  }

  if (location.pathname.startsWith('/auth/return/')) {
    const params = new URLSearchParams(location.search);
    const provider = location.pathname.split('/').pop();
    history.replaceState(null, '', '/');
    const binding = sessionStorage.getItem(proof);
    sessionStorage.removeItem(proof);
    try {
      if (!binding || !params.get('code')) throw Error('Hyrja u anulua ose nuk u autorizua.');
      const result = await auth('finish', { provider, proof: binding, code: params.get('code'), state: params.get('state') });
      sessionStorage.setItem(session, result.session);
    } catch (error) {
      el('loginError').textContent = el('connectError').textContent = error.message;
    }
  }
  const info = await auth('status');
  if (!info.signedIn) {
    sessionStorage.removeItem(session);
    el('login').hidden = false;
    if (info.provider) {
      el('signIn').hidden = false;
      el('signIn').textContent = 'Hyr me ' + (info.provider === 'google' ? 'Google' : 'Microsoft');
      el('signIn').onclick = () => start({});
    } else {
      el('unlock').hidden = false;
      el('codePath').textContent = info.mac ? '~/Library/Application Support/Tide/setup-code.txt' : '%LOCALAPPDATA%\\Tide\\setup-code.txt';
      el('fileHelp').textContent = info.mac
        ? 'Në Finder shtyp ⇧⌘G, ngjit shtegun më poshtë dhe hap skedarin. Kopjo kodin që gjen brenda.'
        : 'Në File Explorer ngjit shtegun më poshtë dhe hap skedarin. Kopjo kodin që gjen brenda.';
      el('copyPath').onclick = async () => {
        try {
          await navigator.clipboard.writeText(el('codePath').textContent);
          el('copied').textContent = 'Shtegu u kopjua.';
        } catch { el('copied').textContent = 'Përzgjidh dhe kopjo shtegun me dorë.'; }
      };
      const form = el('unlock');
      const fileInput = el('setupFile');
      el('chooseFile').onclick = () => fileInput.click();
      fileInput.onchange = async () => {
        const file = fileInput.files[0];
        fileInput.value = '';
        if (!file) return;
        if (file.name !== 'setup-code.txt' || file.size > 128) {
          el('loginError').textContent = 'Zgjidh setup-code.txt nga dosja e Tide.';
          return;
        }
        try {
          el('code').value = await file.text();
          form.requestSubmit();
        } catch {
          el('loginError').textContent = 'Skedari nuk u lexua. Hape përsëri nga dosja e Tide.';
        }
      };
      form.onsubmit = async event => {
        event.preventDefault();
        const code = el('code').value.replace(/\s/g, '').toUpperCase();
        if (!/^[A-F0-9]{24}$/.test(code)) {
          el('loginError').textContent = 'Kodi ka 24 shenja. Zgjidh skedarin setup-code.txt ose kopjo përmbajtjen e tij.';
          return;
        }
        const buttons = form.querySelectorAll('button');
        buttons.forEach(button => button.disabled = true);
        el('loginError').textContent = '';
        try {
          const result = await auth('setup', {code});
          sessionStorage.setItem(session, result.session);
          location.replace('/');
        } catch (error) {
          buttons.forEach(button => button.disabled = false);
          el('loginError').textContent = error instanceof TypeError
            ? 'Nuk u lidhëm me Tide. Kontrollo nëse aplikacioni po punon.'
            : error.message;
        }
      };
    }
    return;
  }

  el('sessionInfo').textContent = info.provider
    ? 'Arkivi është lidhur me ' + (info.provider === 'google' ? 'Google.' : 'Microsoft.')
    : 'Ke hyrë me kodin lokal. Lidh llogarinë për hyrjet e ardhshme.';
  if (!info.provider) {
    el('connect').hidden = false;
    el('connect').open = true;
    el('redirect').textContent = info.microsoftRedirect;
    el('google').onsubmit = async event => {
      event.preventDefault();
      try {
        const client = JSON.parse(await el('clientFile').files[0].text()).installed;
        await start({provider: 'google', clientId: client.client_id, secret: client.client_secret});
      } catch {
        el('connectError').textContent = 'Zgjidh skedarin JSON të një klienti Google Desktop.';
      }
    };
    el('microsoft').onsubmit = event => {
      event.preventDefault();
      start({provider: 'microsoft', clientId: el('clientId').value.trim()});
    };
  }
  if (info.mac) {
    el('platformHelp').textContent = 'Për kapjen lejo Accessibility te System Settings → Privacy & Security.';
    el('customApp').placeholder = 'Bundle ID, p.sh. com.apple.TextEdit';
  }
  el('logout').onclick = async () => {
    try { await auth('logout', {}); }
    finally { sessionStorage.removeItem(session); location.replace('/'); }
  };
  document.querySelector('main').hidden = false;
  const script = document.createElement('script');
  script.src = '/app.js';
  document.body.appendChild(script);
})().catch(() => {
  document.getElementById('login').hidden = false;
  document.getElementById('loginError').textContent = 'Paneli nuk u lidh me Tide. Ringarko faqen.';
});

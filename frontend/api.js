const SESSION = 'tideSession';

export const session = {
  get key() { return sessionStorage.getItem(SESSION) || ''; },
  start(key) { sessionStorage.setItem(SESSION, key); },
  end() { sessionStorage.removeItem(SESSION); }
};

export async function request(path, data, options) {
  let response;
  try {
    response = await fetch(path, {
      method: data ? 'POST' : 'GET',
      headers: { Authorization: 'Bearer ' + session.key, 'Content-Type': 'application/json' },
      body: data && JSON.stringify(data),
      cache: 'no-store',
      ...options
    });
  } catch {
    throw Error('Nuk u lidhëm me Tide. Kontrollo nëse programi po punon.');
  }
  if (response.status === 401 && !path.startsWith('/auth/')) {
    location.replace('/'); // The gate says whether to sign in or to open Tide again.
    return new Promise(() => {}); // The page is leaving, so nobody should act on this answer.
  }
  const result = await response.json();
  if (!response.ok) throw Object.assign(Error(result.error || 'Kërkesa dështoi.'), { status: response.status });
  return result;
}

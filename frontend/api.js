const SESSION = 'tideSession';

export const session = {
  get key() { return sessionStorage.getItem(SESSION) || ''; },
  start(key) { sessionStorage.setItem(SESSION, key); },
  end() { sessionStorage.removeItem(SESSION); }
};

async function send(path, data, options) {
  let response;
  try {
    response = await fetch(path, {
      method: data ? 'POST' : 'GET',
      headers: { Authorization: 'Bearer ' + session.key, 'Content-Type': 'application/json' },
      body: data && JSON.stringify(data),
      cache: 'no-store',
      ...options
    });
  } catch (error) {
    if (options?.signal?.aborted) throw error;
    throw Error('Nuk u lidhëm me Tide. Kontrollo nëse programi po punon.');
  }
  if (response.status === 401 && !path.startsWith('/auth/')) {
    location.replace('/'); // The gate says whether to sign in or to open Tide again.
    return new Promise(() => {}); // The page is leaving, so nobody should act on this answer.
  }
  if (!response.ok) throw Object.assign(Error((await response.json()).error || 'Kërkesa dështoi.'), { status: response.status });
  return response;
}
export const request = async (path, data, options) => (await send(path, data, options)).json();

// An answer that arrives piece by piece, one line for each piece. Stopping the signal also stops the work behind it.
export async function* pieces(path, data, signal) {
  const reader = (await send(path, data, { signal })).body.pipeThrough(new TextDecoderStream()).getReader();
  for (let rest = '', done = false; !done;) {
    const part = await reader.read();
    done = part.done;
    const lines = (rest + (part.value ?? '')).split('\n');
    rest = done ? '' : lines.pop();
    for (const line of lines) if (line) yield JSON.parse(line);
  }
}

export const $ = id => document.getElementById(id);
export const all = (selector, root = document) => [...root.querySelectorAll(selector)];
export const clamp = (x, low, high) => Math.max(low, Math.min(high, x));
export const wait = ms => new Promise(done => setTimeout(done, ms));

const ENTITIES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };
export const esc = text => String(text).replace(/[&<>"']/g, c => ENTITIES[c]);

// Lowercase without accents. Every character stays in its place, so positions match the original text.
const fold = text => text.split('').map(c => c < '\x80' ? c.toLowerCase() : c.normalize('NFD')[0].toLowerCase()[0]).join('');

// Escaped HTML with the searched words marked, the same way the archive finds them: short words whole, others by their start.
export function mark(text, words = []) {
  if (!words.length) return esc(text);
  const wanted = words.map(w => w.split(' ').join('[^\\p{L}\\p{N}]+') + (w.length < 3 ? '(?![\\p{L}\\p{N}])' : '[\\p{L}\\p{N}]*'));
  let html = '', from = 0;
  for (const match of fold(text).matchAll(new RegExp(`(?<![\\p{L}\\p{N}])(?:${wanted.join('|')})`, 'gu'))) {
    html += esc(text.slice(from, match.index)) + `<mark>${esc(text.slice(match.index, match.index + match[0].length))}</mark>`;
    from = match.index + match[0].length;
  }
  return html + esc(text.slice(from));
}

// The same for one passage, whose lines may be broken differently in the text.
export function markPassage(text, passage) {
  const found = text.match(new RegExp(passage.split(' ').map(w => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('\\s+')));
  if (!passage || !found) return esc(text);
  const end = found.index + found[0].length;
  return esc(text.slice(0, found.index)) + `<mark>${esc(found[0])}</mark>` + esc(text.slice(end));
}

// Days are yyyy-MM-dd and moments yyyy-MM-dd HH:mm:ss, both in the time of this computer, as in the archive.
const MONTHS = ['janar', 'shkurt', 'mars', 'prill', 'maj', 'qershor', 'korrik', 'gusht', 'shtator', 'tetor', 'nëntor', 'dhjetor'];
const WEEKDAYS = ['E diel', 'E hënë', 'E martë', 'E mërkurë', 'E enjte', 'E premte', 'E shtunë'];
const parse = day => new Date(day + 'T12:00');
const key = date => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
export const today = () => key(new Date());
export function shift(day, count) {
  const date = parse(day);
  date.setDate(date.getDate() + count);
  return key(date);
}
export function longDate(day) {
  const date = parse(day), year = date.getFullYear();
  return `${date.getDate()} ${MONTHS[date.getMonth()]}${year === new Date().getFullYear() ? '' : ' ' + year}`;
}
export function dayName(day) {
  const age = Math.round((parse(today()) - parse(day)) / 864e5);
  return age === 0 ? 'Sot' : age === 1 ? 'Dje' : age > 1 && age < 7 ? WEEKDAYS[parse(day).getDay()] : longDate(day);
}
export const clock = moment => moment.slice(11, 16);
export const hourOf = moment => +moment.slice(11, 13) + moment.slice(14, 16) / 60;

export function duration(seconds) {
  const minutes = Math.round(seconds / 60);
  if (!minutes) return seconds ? 'më pak se 1 min' : '0 min';
  return [minutes >= 60 && `${Math.floor(minutes / 60)} orë`, minutes % 60 && `${minutes % 60} min`].filter(Boolean).join(' ');
}
export const count = (n, one, many) => n === 1 ? `1 ${one}` : `${n.toLocaleString('sq-AL')} ${many}`;

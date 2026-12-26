// The page that opens out of a bubble, covering the sea with its colour.
import { $ } from './util.js';
import { view } from './sea.js';
import { rise } from './touch.js';

const sheet = $('sheet'), text = $('sheetText'), behind = ['header', 'main', '#gauge', '#found'].map(x => document.querySelector(x));
let opener = null, onClick = null;

export const isOpen = () => sheet.className === 'on';
export function openSheet(html, { at, color, from, click }) {
  const already = isOpen();
  if (!already) opener = from;
  onClick = click;
  sheet.style.setProperty('--x', at[0] + 'px');
  sheet.style.setProperty('--y', at[1] + 'px');
  sheet.style.setProperty('--c', color);
  void sheet.offsetWidth;
  text.innerHTML = html;
  sheet.scrollTop = 0;
  if (already) rise(text);
  sheet.className = 'on';
  behind.forEach(el => el.inert = true);
  $('closeSheet').focus({ preventScroll: true });
}
export function closeSheet() {
  if (!isOpen()) return;
  sheet.className = 'off';
  behind.forEach(el => el.inert = false);
  setTimeout(() => {
    if (isOpen()) return;
    sheet.className = '';
    text.replaceChildren();
  }, view.calm ? 0 : 450);
  if (opener?.isConnected) opener.focus({ preventScroll: true });
}
$('closeSheet').onclick = closeSheet;
text.addEventListener('click', event => {
  const button = event.target.closest('button');
  if (button) onClick?.(button);
});

// One choice out of a few. The marker stretches like water between them.
export function segments(box, choices, chosen, choose) {
  box.innerHTML = '<i></i>' + choices.map(([value, label]) => `<button type="button" role="radio" data-value="${value}">${label}</button>`).join('');
  const buttons = [...box.querySelectorAll('button')], marker = box.firstChild;
  const show = (value, moving) => {
    const button = buttons.find(b => b.dataset.value === String(value)) ?? buttons[0], [left, width] = [marker.offsetLeft, marker.offsetWidth], [x, w] = [button.offsetLeft, button.offsetWidth];
    buttons.forEach(b => b.setAttribute('aria-checked', b === button));
    marker.style.left = x + 'px';
    marker.style.width = w + 'px';
    if (moving && !view.calm) marker.animate([
      { left: left + 'px', width: width + 'px' },
      { left: Math.min(left, x) + 'px', width: Math.max(left + width, x + w) - Math.min(left, x) + 'px', top: '9px', bottom: '9px', offset: .45 },
      { left: x + 'px', width: w + 'px' }
    ], { duration: 520, easing: 'ease-in-out' });
  };
  let current = chosen;
  const set = (value, moving = true) => show(current = value, moving);
  buttons.forEach(button => button.onclick = () => { if (button.dataset.value !== String(current)) choose(button.dataset.value, set, button); });
  set(chosen, false);
  new ResizeObserver(() => show(current)).observe(box);
  return set;
}

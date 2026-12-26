// Every touch behaves like water: buttons squash, drops fly, ripples bend the picture, and the sea can make a sound.
import { $ } from './util.js';
import { view, ripple, redraw } from './sea.js';

export const OUT = 'cubic-bezier(.16,1,.3,1)';
export const middle = el => { const box = el.getBoundingClientRect(); return [box.x + box.width / 2, box.y + box.height / 2]; };

// ---------- Choices remembered on this computer ----------
let audio = null, sound = localStorage.getItem('tide.sound') === 'on';
export const soundOn = () => sound;
export function setSound(on) {
  sound = on;
  localStorage.setItem('tide.sound', on ? 'on' : 'off');
}
export function setMotion(on, remember = true) {
  view.calm = !on;
  document.body.classList.toggle('calm', view.calm);
  if (remember) localStorage.setItem('tide.motion', on ? 'on' : 'off');
  redraw();
}
const chosen = localStorage.getItem('tide.motion');
setMotion(chosen ? chosen === 'on' : !matchMedia('(prefers-reduced-motion:reduce)').matches, false);

export function plop(pitch = 420, volume = .06) {
  if (!sound) return;
  audio ??= new AudioContext();
  const now = audio.currentTime, tone = audio.createOscillator(), level = audio.createGain();
  tone.frequency.setValueAtTime(pitch, now);
  tone.frequency.exponentialRampToValueAtTime(pitch * 1.9, now + .09);
  level.gain.setValueAtTime(volume, now);
  level.gain.exponentialRampToValueAtTime(.0001, now + .24);
  tone.connect(level).connect(audio.destination);
  tone.start(now);
  tone.stop(now + .26);
}

// ---------- Drops ----------
export function float(className, style = '') {
  const el = document.createElement('i');
  el.className = className;
  el.style.cssText = style;
  $('effects').append(el);
  return el;
}
const at = (x, y, rest = '') => `translate(${x}px,${y}px) ${rest}`;

export function splash(x, y, drops = 9, color = '#dffaf6', force = 1) {
  if (view.calm) return;
  for (let i = 0; i < drops; i++) {
    const drop = float('spray', `background:${color}`), angle = -Math.PI * (.12 + .76 * (i + Math.random() * .6) / drops), speed = (38 + Math.random() * 52) * force, size = .5 + Math.random() * .9;
    const dx = Math.cos(angle) * speed, dy = Math.sin(angle) * speed;
    drop.animate([
      { transform: at(x, y, `scale(${size})`) },
      { transform: at(x + dx, y + dy, `scale(${size})`), offset: .42, easing: 'cubic-bezier(.5,0,.9,.5)' },
      { transform: at(x + dx * 1.35, y + 70 * force, 'scale(.1)'), opacity: .7 }
    ], { duration: 560 + Math.random() * 300, easing: 'cubic-bezier(.1,.8,.4,1)' }).onfinish = () => drop.remove();
  }
}
// A drop that falls from one point into another and makes a ripple there.
export function fall(from, to, done, ms = 900) {
  if (view.calm) return done?.();
  const drop = float('drop');
  drop.animate([
    { transform: at(...from, 'rotate(-45deg) scale(.2)') },
    { transform: at(from[0], from[1] + 12, 'rotate(-45deg)'), offset: .3 },
    { transform: at(...to, 'rotate(-45deg)') }
  ], { duration: ms, easing: 'cubic-bezier(.5,0,.9,.6)' }).onfinish = () => {
    drop.remove();
    ripple(...to, 1.2);
    plop(300);
    done?.();
  };
}
export function burst(el, done) {
  const [x, y] = middle(el.querySelector('.orb') || el), color = getComputedStyle(el).getPropertyValue('--c') || '#dffaf6';
  splash(x, y, 16, color, 1.5);
  ripple(x, y, 1.5);
  plop(620, .08);
  if (view.calm) return done();
  el.animate([{ scale: '1', opacity: 1 }, { scale: '1.25', opacity: .7, offset: .35 }, { scale: '.2', opacity: 0 }], { duration: 320, easing: 'ease-out', fill: 'forwards' }).onfinish = done;
}

// ---------- The sun swallows good news and shakes its head at bad news ----------
export function nod() {
  $('sun').classList.remove('gulp');
  void $('sun').offsetWidth;
  $('sun').classList.add('gulp');
}
export function refuse(el) {
  plop(140, .08);
  if (view.calm) return;
  const shake = [0, -9, 9, -7, 5, 0].map(x => ({ translate: x + '%' }));
  document.querySelector('.bob').animate(shake, { duration: 560 });
  el?.animate([0, -14, 12, -8, 4, 0].map(x => ({ translate: x + 'px' })), { duration: 520 });
}
export const squash = el => view.calm || el.animate(
  [{ scale: '1' }, { scale: '1.05 .84', offset: .22 }, { scale: '.95 1.09', offset: .5 }, { scale: '1.02 .97', offset: .75 }, { scale: '1' }], { duration: 620, easing: 'ease-out' });
export const rise = el => view.calm || el.animate([{ opacity: 0, transform: 'translateY(24px)' }, { opacity: 1, transform: 'none' }], { duration: 500, easing: OUT });

// ---------- Notices ----------
let undo = null, hide = 0;
export function toast(message, onUndo) {
  const box = $('toast');
  box.firstChild.textContent = message;
  box.lastChild.hidden = !onUndo;
  undo = onUndo;
  box.classList.add('on');
  clearTimeout(hide);
  hide = setTimeout(() => box.classList.remove('on'), onUndo ? UNDO_TIME : 3200);
}
export const UNDO_TIME = 5000;
$('toast').lastChild.onclick = () => { $('toast').classList.remove('on'); undo?.(); undo = null; };
// A saved change drops into the sea.
export function saved(el, message) {
  toast(message);
  const from = middle(el);
  fall(from, [from[0], view.height - 10]);
}
// Runs an action and tells the person when it fails.
export async function attempt(action, el) {
  try { return await action(); }
  catch (error) { refuse(el); toast(error.message); }
}

// ---------- Answers to pointer and keyboard ----------
function press(button, x, y) {
  const box = button.getBoundingClientRect();
  if (button.classList.contains('liq')) {
    button.style.setProperty('--px', x - box.x + 'px');
    button.style.setProperty('--py', y - box.y + 'px');
    button.classList.remove('wet');
    void button.offsetWidth;
    button.classList.add('wet');
  }
  squash(button);
  splash(x, y);
  ripple(x, y);
  plop(360 + Math.random() * 160);
}
addEventListener('pointerdown', event => {
  if (event.button) return;
  const button = event.target.closest('button');
  if (button) press(button, event.clientX, event.clientY);
  else if (!event.target.closest('input,#sheet,.cloud')) { ripple(event.clientX, event.clientY, .8); plop(260, .04); }
}, true);
addEventListener('click', event => {
  const button = event.target.closest('button');
  if (button && event.detail === 0 && event.isTrusted && button.matches(':focus-visible')) press(button, ...middle(button));
}, true);

// Buttons lean towards the pointer.
let leaning = null;
addEventListener('pointermove', event => {
  const button = event.target.closest?.('.liq') || null;
  if (leaning && leaning !== button) leaning.style.translate = '';
  leaning = button;
  if (!button || view.calm) return;
  const [x, y] = middle(button), limit = (value, most) => Math.max(-most, Math.min(most, value));
  button.style.translate = `${limit((event.clientX - x) * .12, 7)}px ${limit((event.clientY - y) * .2, 5)}px`;
}, { passive: true });

// Every letter is a drop of rain.
export const rain = input => input.addEventListener('input', () => {
  const box = input.getBoundingClientRect();
  ripple(Math.min(box.x + 20 + input.value.length * 9.5, box.right), box.y + box.height / 2, .55);
  plop(500 + Math.min(input.value.length, 30) * 18, .03);
});

// Draws the world behind the page: sky, sea and sun. Scrolling is a trip from the sky down to the deep.
import { $, all, clamp } from './util.js';

const root = document.documentElement, page = document.body.classList;

export const view = {
  width: 0, height: 0,
  surface: 0,                      // scroll position of today
  water: 0,                        // the sea level, measured in the page
  locked: true, paused: false, calm: false,
  hours: new Array(24).fill(0)     // active minutes in each hour of today: the shape of the big wave
};
export const sun = { x: 0, y: 0, size: 1.15, free: true };
export const boats = [];           // { el, x, goal, sailing, hidden } with x and goal as a share of the width
export const hooks = { layout() {}, moved() {} };

// ---------- The sky follows the clock: [hour, top, horizon, light, night] ----------
const SKY = [
  [0, '0a1230', '24346a', 'c9d4ff', 1], [4.8, '1a2050', '5a4a7c', 'e8c0d8', .8], [6.6, '5f7fc0', 'ffb48c', 'ff9a5c', .15],
  [9, '5aa9e6', 'd5efff', 'ffe2b0', 0], [13, '3f97e0', 'c4eaff', 'fff0cc', 0], [16.3, '5f93d2', 'ffd9a4', 'ffb870', 0],
  [18, '5a4488', 'ff8548', 'ff7a30', .12], [19.4, '2b2560', 'b5557a', 'ff8a6a', .6], [21, '101840', '343f7c', 'c9d4ff', .95], [24, '0a1230', '24346a', 'c9d4ff', 1]
];
const rgb = hex => [0, 2, 4].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
const mix = (a, b, share) => a.map((x, i) => x + (b[i] - x) * share);
let hour = 12, sky;

export function setHour(now) {
  hour = now;
  const i = SKY.findLastIndex((x, n) => x[0] <= now && n < SKY.length - 1), [from, to] = [SKY[i], SKY[i + 1]], share = clamp((now - from[0]) / (to[0] - from[0]), 0, 1);
  sky = { top: mix(rgb(from[1]), rgb(to[1]), share), horizon: mix(rgb(from[2]), rgb(to[2]), share), glow: mix(rgb(from[3]), rgb(to[3]), share), night: from[4] + (to[4] - from[4]) * share };
  page.toggle('night', sky.night > .5);
  // Dark text on a bright sky, white text on a dark one.
  const [r, g, b] = mix(sky.top, sky.horizon, .3);
  root.style.setProperty('--ink', .2126 * r ** 2.2 + .7152 * g ** 2.2 + .0722 * b ** 2.2 > .24 ? '#0c2733' : '#fff');
  placeBoats();
  redraw();
}

// ---------- The shape of the day ----------
const SHAPE = new Uint8Array(256);
export function setHours(hours) {
  view.hours = hours;
  for (let i = 0; i < 256; i++) {
    let sum = 0, weight = 0;
    hours.forEach((minutes, h) => { const near = Math.exp(-((i / 255 * 24 - h - .5) ** 2) / 1.1); sum += near * minutes; weight += near; });
    SHAPE[i] = Math.round(sum / weight / 60 * 255);
  }
  if (gl) gl.texImage2D(gl.TEXTURE_2D, 0, gl.LUMINANCE, 256, 1, 0, gl.LUMINANCE, gl.UNSIGNED_BYTE, SHAPE);
  redraw();
}

let time = 0, still = 0;           // still goes to 1 while recording is paused
// Must match sf() in the shader, so that boats and sun sit on the drawn water.
export function waterAt(x) {
  const at = clamp(x / view.width, 0, 1) * 255, i = Math.floor(at), share = at - i;
  const day = (SHAPE[i] * (1 - share) + SHAPE[Math.min(255, i + 1)] * share) / 255;
  return view.water - day * 90 * (1 - still * .5) - (1 - still * .94) * (Math.sin(x / 92 + time * .7) * 8 + Math.sin(x / 37 - time * 1.1) * 3);
}

// ---------- Drawing ----------
const SHADER = `precision highp float;uniform vec2 R,LAMP,SUN;uniform float K,T,S,H,CALM,DEEP,NIGHT,PS;uniform vec3 TOP,HOR,GLOW,PING;uniform sampler2D DAY; uniform float BASE; uniform vec4 RIP[6];
// h1 random, ns noise, fb layered noise, sf height of a wave at x, dots stars and plankton
float h1(vec2 p){p=fract(p*vec2(.1031,.1030));p+=dot(p,p.yx+33.33);return fract((p.x+p.y)*p.y);}
float ns(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.-2.*f);return mix(mix(h1(i),h1(i+vec2(1,0)),f.x),mix(h1(i+vec2(0,1)),h1(i+vec2(1,1)),f.x),f.y);}
float fb(vec2 p){return ns(p)*.55+ns(p*2.1+7.)*.3+ns(p*4.3+3.)*.15;}
float sf(float x,float k){return H-texture2D(DAY,vec2(x/R.x,.5)).r*90.*(1.-CALM*.5)-(1.-CALM*.94)*(sin(x/92.+T*.7+k)*8.+sin(x/37.-T*1.1+k*2.)*3.);}
float dots(vec2 q,float cut){vec2 i=floor(q);float r=h1(i);if(r<cut)return 0.;vec2 o=vec2(h1(i+3.1),h1(i+8.7))*.7+.15;return smoothstep(.075,0.,length(fract(q)-o))*(.55+.45*sin(T*1.4+r*60.));}
void main(){
 vec2 p=vec2(gl_FragCoord.x,R.y*K-gl_FragCoord.y)/K; float hl=0.;
 // Ripples bend the whole picture.
 for(int i=0;i<6;i++){vec2 q=p-RIP[i].xy;float l=length(q)+.001,z=l-RIP[i].z,a=RIP[i].w*exp(-z*z/1300.)*sin(z*.17);p+=q/l*a*11.;hl+=a;}
 float wy=p.y+S;vec2 w=vec2(p.x,wy);float s=sf(p.x,0.),e=smoothstep(-1.6,1.6,wy-s);vec3 c=vec3(0.),g=c;
 // Sky, stars, sunlight and the far waves.
 if(e<1.){float hi=clamp((BASE-wy)/max(BASE,1.),0.,1.),v=clamp((wy-BASE)/(H-BASE),0.,1.);c=mix(TOP,HOR,pow(v,1.5));c=mix(c,TOP*.3+vec3(.02,.03,.1),smoothstep(0.,.8,hi));
  float cl=smoothstep(.5,.82,fb(vec2(p.x/380.+T*.012,wy/74.)));c=mix(c,mix(HOR,vec3(1.),.45),cl*.42*(1.-NIGHT*.85)*max(smoothstep(0.,.5,v),smoothstep(0.,.2,hi)*(1.-hi)));
  c+=max(smoothstep(.25,.85,NIGHT)*(1.-v*v),smoothstep(.2,.9,hi))*dots(w/30.,.8)*vec3(.95,.97,1.);
  float d=length(w-SUN);c+=GLOW*(exp(-d/150.)*.5+exp(-d/480.)*.32);
  for(int i=2;i>0;i--){float k=float(i),b=sf(p.x*(1.+k*.13)+k*140.,k*2.)-k*15.;c=mix(c,mix(vec3(.06,.47,.52),HOR,.25+k*.17)*(1.-NIGHT*.45),.9*smoothstep(-1.6,1.6,wy-b));}
  g=c;}
 // Water: colour by depth, rays, sun track, light net, foam, plankton and the lamp.
 if(e>0.){float d=max(0.,wy-s),u=clamp(d/DEEP,0.,1.);
  c=mix(vec3(.05,.44,.48),vec3(.03,.30,.39),smoothstep(0.,.18,u));c=mix(c,vec3(.03,.18,.32),smoothstep(.15,.45,u));c=mix(c,vec3(.035,.09,.22),smoothstep(.42,.75,u));c=mix(c,vec3(.03,.035,.12),smoothstep(.72,1.,u));
  c*=1.-NIGHT*.38*exp(-d/900.);
  float a=(p.x-SUN.x)/(d+430.),ray=ns(vec2(a*13.+T*.05,T*.13))*ns(vec2(a*29.+7.,T*.09-3.));c+=mix(GLOW,vec3(.55,.95,.9),.55)*ray*exp(-d/560.)*.42*(1.-NIGHT*.55);
  c+=GLOW*exp(-abs(p.x-SUN.x+sin(wy/9.+T*2.)*5.)/(26.+d*.3))*exp(-d/110.)*.55;
  float ca=abs(ns(vec2(p.x/46.+T*.22,wy/30.-T*.1))-ns(vec2(p.x/39.-T*.17,wy/34.+4.)));c+=vec3(.5,.9,.85)*smoothstep(.07,0.,ca)*exp(-d/120.)*.075;
  c=mix(c,mix(HOR,vec3(1.),.4),exp(-d/3.5)*.55);
  float l=length(p-LAMP),near=exp(-l/150.);
  c+=vec3(.5,1.,.92)*(dots(vec2(p.x+sin(wy/80.+T*.3)*7.,wy+T*7.)/44.,.62)+dots(vec2(p.x-T*3.,wy+T*3.)/27.,.86)*.7)*(.1+u*.42+near*1.5);
  c+=vec3(1.,.46,.17)*(exp(-l/190.)*.34+exp(-l/60.)*.2)*smoothstep(.03,.25,u);}
 c=mix(g,c,e);
 // The wave of light sent by a search.
 float r=length(p-PING.xy)-PING.z;c+=vec3(1.,.72,.46)*PS*(exp(-abs(r)/7.)*.8+step(r,0.)*exp(r/130.)*.22);
 c+=hl*vec3(.13,.15,.15);
 c=mix(c,vec3(dot(c,vec3(.3,.59,.11)))*vec3(.92,1.,1.06),CALM*.5);
 gl_FragColor=vec4(c+(h1(gl_FragCoord.xy+fract(T))-.5)/160.,1.);}`;
const RESOLUTION = .6;
const canvas = $('sea'), gl = canvas.getContext('webgl', { alpha: false, antialias: false, powerPreference: 'low-power' });
const uniform = {}, ripples = new Float32Array(24);

if (gl) {
  const program = gl.createProgram();
  for (const [type, source] of [[gl.VERTEX_SHADER, 'attribute vec2 a;void main(){gl_Position=vec4(a,0.,1.);}'], [gl.FRAGMENT_SHADER, SHADER]]) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) console.error(gl.getShaderInfoLog(shader));
    gl.attachShader(program, shader);
  }
  gl.bindAttribLocation(program, 0, 'a');
  gl.linkProgram(program);
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
  for (const [name, value] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]])
    gl.texParameteri(gl.TEXTURE_2D, name, value);
  for (const name of ['R', 'LAMP', 'SUN', 'K', 'T', 'S', 'H', 'BASE', 'CALM', 'DEEP', 'NIGHT', 'PS', 'TOP', 'HOR', 'GLOW', 'PING', 'RIP']) uniform[name] = gl.getUniformLocation(program, name);
} else page.add('noWebGL');

let waves = [];                    // ripples from touches: { x, y, radius, strength }
const light = { x: 0, y: 0, radius: 0, strength: 0, speed: 0 };
export function ripple(x, y, strength = 1) {
  if (view.calm) return;
  waves = [...waves.slice(-5), { x, y, radius: 6, strength }];
  for (const boat of all('.boat')) {
    const at = boat.getBoundingClientRect();
    if (Math.hypot(at.x - x, at.y - y) > 300 * strength) continue;
    boat.classList.remove('rock');
    void boat.offsetWidth;
    boat.classList.add('rock');
  }
  wake();
}
export function sendLight(speed) {
  Object.assign(light, { x: sun.x, y: sun.y, radius: 10, strength: 1.3, speed });
  wake();
}

// ---------- Boats keep their place, unless the sun comes over them ----------
const sunAt = () => clamp(hour / 24 * view.width, view.width * .06, view.width > 860 ? view.width - 250 : view.width * .88);
const BERTHS = [.05, .22, .39, .56, .73];
export const berths = () => view.width < 700 ? [.05, .21, .37] : BERTHS.filter(place => Math.abs(place + .06 - sunAt() / view.width) > .1);
export function placeBoats() {
  if (!view.width) return;
  const places = berths(), taken = new Set();
  for (const boat of boats) {
    if (places.includes(boat.goal) && !taken.has(boat.goal)) taken.add(boat.goal);
    else boat.goal = null;
  }
  const waiting = boats.filter(boat => boat.goal === null), free = places.filter(place => !taken.has(place));
  waiting.forEach((boat, i) => boat.goal = free[i] ?? 2);
  for (const boat of boats) {
    boat.x ??= boat.goal;
    // Neighbouring flags stand at different heights, so long names do not cover each other.
    boat.el.style.setProperty('--pole', (view.width < 1250 && BERTHS.indexOf(boat.goal) % 2 ? 62 : 12) + 'px');
  }
}

// ---------- The loop runs only as often as something moves ----------
let raf = 0, timer = 0, busy = 0, before = 0, touched = 0, scroll = -1, deep = 0, pointer = null, place = -1;
const FAST = 14;
const wake = () => { clearTimeout(timer); cancelAnimationFrame(raf); raf = requestAnimationFrame(frame); };
export const redraw = () => { busy = Math.max(busy, FAST); wake(); };
function frame(now) {
  if (document.hidden) return;
  paint(now);
  const moving = busy > 0 || light.strength > .01 || waves.length || boats.some(boat => boat.sailing && now - boat.sailing < 3200 || Math.abs(boat.goal - boat.x) > .002);
  if (moving) return wake();
  const idle = now - touched;
  // Behind other windows the sea slows down and after a minute stops, until someone looks at it again.
  if (!document.hasFocus() && idle > 60000) return;
  timer = setTimeout(wake, view.calm ? 1000 : !document.hasFocus() ? 250 : idle > 8000 ? 60 : 30);
}

const sunEl = $('sun'), bob = document.querySelector('.bob'), halo = document.querySelector('.halo'), eyes = document.querySelector('.look'), tip = $('tip');
function paint(now) {
  const { width, height, water, surface, calm, locked } = view, top = scrollY;
  if (top !== scroll) busy = FAST;
  busy--;
  scroll = top;
  const step = Math.min(.05, (now - before) / 1000);
  before = now;
  time += calm ? 0 : step * (1 - still * .8);
  still += ((view.paused ? 1 : 0) - still) * Math.min(1, step * 2.2);
  const depth = Math.max(root.scrollHeight - water, 3200);
  deep = deep ? deep + (depth - deep) * Math.min(1, step * 1.5) : depth;

  // Above the water it is the sun of this hour, below it is the lamp that follows the pointer.
  const sunX = sunAt(), sunY = waterAt(sunX) - 34;
  const under = !locked && top > water - 120, above = !locked && top < surface - height * .3, free = under || above || locked;
  page.toggle('under', under || locked);
  page.toggle('above', above);
  page.toggle('moved', top > 30);
  page.toggle('free', free);
  const look = pointer ?? { x: width * .5, y: height * .5 };
  const goal = locked ? { x: width / 2, y: height * .27 }
    : under ? { x: clamp(look.x + 46, 60, width - 60), y: clamp(look.y + 52, 120, height - 70) }
    : above ? { x: width * .62, y: Math.max(150, height * .21) - top * .9 } : { x: sunX, y: sunY - top };
  const follow = calm ? 1 : 1 - Math.exp(-step * (free ? 3.4 : sun.free ? 5 : 60));
  sun.x += (goal.x - sun.x) * follow;
  sun.y += (goal.y - sun.y) * follow;
  if (free) sun.free = true;
  else if (Math.hypot(goal.x - sun.x, goal.y - sun.y) < 3) sun.free = false;
  sun.size += ((under ? .62 : locked ? 1.15 : 1) - sun.size) * (calm ? 1 : Math.min(1, step * 5));
  sunEl.style.transform = `translate(${sun.x}px,${sun.y}px) scale(${sun.size})`;
  bob.style.transform = `translateY(${(-1.5 - 1.5 * Math.cos(time * 1.12 + 1)).toFixed(2)}%) rotate(${(Math.sin(time * 1.12) * 3).toFixed(2)}deg)`;
  halo.style.transform = `scale(${(1.05 - .05 * Math.cos(time * 1.12)).toFixed(3)})`;

  boats.forEach((boat, i) => {
    boat.x += (boat.goal - boat.x) * (calm ? 1 : Math.min(1, step * 3));
    let x = boat.x * width + 20, size = 1, opacity = 1;
    if (boat.sailing) {
      const share = clamp((now - boat.sailing) / 3000, 0, 1);
      x += share * share * width * .5;
      size = 1 - share * .75;
      opacity = 1 - Math.max(0, share - .55) / .45;
    }
    const sea = waterAt(x), y = sea - top - (1 - size) * 46, tilt = (waterAt(x + 22) - waterAt(x - 22)) / 44 * (width < 700 ? 7 : 12);
    boat.el.style.transform = `translate(${x}px,${y}px) scale(${size}) rotate(${tilt}deg)`;
    boat.el.style.opacity = opacity;
    if (width < 700) boat.el.style.setProperty('--pole', Math.max(4, sea + 200 - water - i * 42) + 'px');
    boat.el.style.visibility = boat.hidden || y < -160 || y > height + 200 || opacity <= 0 ? 'hidden' : '';
  });

  if (light.strength > .01) { light.radius += step * light.speed; light.strength *= Math.exp(-step * 1.5); }
  for (const wave of waves) { wave.radius += step * 300; wave.strength *= Math.exp(-step * 1.9); }
  waves = waves.filter(wave => wave.strength > .03);
  ripples.fill(0);
  waves.forEach((wave, i) => ripples.set([wave.x, wave.y, wave.radius, wave.strength], i * 4));

  if (gl) {
    gl.uniform2f(uniform.R, width, height);
    gl.uniform1f(uniform.K, RESOLUTION);
    gl.uniform1f(uniform.T, time);
    gl.uniform1f(uniform.S, top);
    gl.uniform1f(uniform.H, water);
    gl.uniform1f(uniform.BASE, surface);
    gl.uniform1f(uniform.CALM, still);
    gl.uniform1f(uniform.DEEP, deep);
    gl.uniform1f(uniform.NIGHT, sky.night);
    gl.uniform1f(uniform.PS, light.strength);
    gl.uniform2f(uniform.LAMP, sun.x, sun.y);
    gl.uniform2f(uniform.SUN, above ? sun.x : sunX, above ? sun.y + top : sunY);
    gl.uniform3fv(uniform.TOP, sky.top);
    gl.uniform3fv(uniform.HOR, sky.horizon);
    gl.uniform3fv(uniform.GLOW, sky.glow);
    gl.uniform3f(uniform.PING, light.x, light.y, light.radius);
    gl.uniform4fv(uniform.RIP, ripples);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  const wave = pointer && !free && !pointer.busy && $('found').hidden && Math.abs(pointer.y + top - waterAt(pointer.x)) < 60;
  tip.classList.toggle('on', !!wave);
  page.toggle('onWave', !!wave);
  if (wave) {
    const h = Math.floor(clamp(pointer.x / width, 0, .999) * 24), minutes = Math.round(view.hours[h]);
    tip.textContent = `Ora ${h}:00, ${minutes ? minutes + ' min punë' : 'pa punë'}`;
    tip.style.transform = `translate(${clamp(pointer.x, 90, width - 90)}px,${waterAt(pointer.x) - top + 26}px) translateX(-50%)`;
  }
  const where = above ? 0 : under ? 2 : 1;
  if (where !== place || under && busy === FAST - 1) hooks.moved(place = where);
}

// ---------- Sizes ----------
export const gateScroll = () => view.water + view.height * .16;
function measure() {
  const width = root.clientWidth, height = innerHeight, atHome = scroll >= 0 && Math.abs(scrollY - view.surface) < 4;
  if (width !== view.width || height !== view.height) {
    view.width = width;
    view.height = height;
    canvas.width = width * RESOLUTION;
    canvas.height = height * RESOLUTION;
    gl?.viewport(0, 0, canvas.width, canvas.height);
  }
  hooks.layout();
  view.surface = $('surface').offsetTop;
  view.water = Math.round(view.surface + height * .74);
  if (view.locked) scrollTo(0, gateScroll());
  else if (atHome) scrollTo(0, view.surface);
  placeBoats();
  redraw();
}

// Glides to a place that may still move while its content loads. Any scroll or key takes over.
export const travel = (to, ms = 1500) => new Promise(done => {
  if (view.calm) { scrollTo(0, to()); return done(); }
  const from = scrollY, events = ['wheel', 'touchstart', 'keydown'];
  let start = 0, over = false;
  const stop = () => { over = true; events.forEach(name => removeEventListener(name, stop)); done(); };
  events.forEach(name => addEventListener(name, stop, { passive: true }));
  const step = now => {
    if (over) return;
    start ||= now;
    const share = Math.min(1, (now - start) / ms), eased = share < .5 ? 4 * share ** 3 : 1 - (-2 * share + 2) ** 3 / 2;
    scrollTo(0, from + (to() - from) * eased);
    share < 1 ? requestAnimationFrame(step) : stop();
  };
  requestAnimationFrame(step);
});

export function startSea() {
  history.scrollRestoration = 'manual';
  measure();
  sun.x = view.width / 2;
  sun.y = view.height * .27;
  addEventListener('resize', measure);
  document.fonts.ready.then(measure);
  new ResizeObserver(() => { if ($('surface').offsetTop !== view.surface) measure(); else redraw(); }).observe(document.querySelector('main'));
  addEventListener('scroll', () => { if (busy <= 0) redraw(); }, { passive: true });
  document.addEventListener('visibilitychange', wake);
  addEventListener('focus', () => { touched = performance.now(); wake(); });
  addEventListener('pointermove', event => {
    const asleep = performance.now() - touched > 8000;
    touched = performance.now();
    pointer = { x: event.clientX, y: event.clientY, busy: !!event.target.closest?.('button,header,#tasks,#gauge,#sheet') };
    const dx = pointer.x - sun.x, dy = pointer.y - sun.y, far = Math.hypot(dx, dy) || 1, reach = Math.min(far / 80, 8);
    eyes.style.transform = `translate(${dx / far * reach}px,${dy / far * reach}px)`;
    if (asleep) wake();
  }, { passive: true });
  setInterval(() => {
    if (view.calm || document.hidden) return;
    sunEl.classList.add('blink');
    setTimeout(() => sunEl.classList.remove('blink'), 150);
  }, 4300);
}

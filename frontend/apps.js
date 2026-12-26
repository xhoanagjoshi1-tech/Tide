// Names and colours of programs, the same everywhere in the dashboard.
const COLORS = {
  chrome: '#ffc861', msedge: '#62ddd0', firefox: '#ffa36b', brave: '#ff9478', code: '#5cc8ff', devenv: '#b9a4ff', idea64: '#f59ad0',
  outlook: '#8fa8ff', slack: '#ff94b8', 'ms-teams': '#a7a0ff', teams: '#a7a0ff', winword: '#86ecc4', excel: '#a5e87a', notepad: '#d8e4a0', discord: '#9db0ff', zoom: '#7fc4ff'
};
const OTHERS = ['#ffc861', '#5cc8ff', '#86ecc4', '#ff94b8', '#b9a4ff', '#a5e87a', '#ffa36b', '#62ddd0'];
const labels = new Map();

export const learnNames = apps => apps.forEach(app => labels.set(app.name.toLowerCase(), app.label));
export function appName(app) {
  const label = labels.get(app.toLowerCase());
  return label && label !== app ? label : app.split('.').pop().replace(/^./, c => c.toUpperCase());
}
export const appColor = app => COLORS[app.toLowerCase()] ?? OTHERS[[...app].reduce((sum, c) => sum + c.charCodeAt(0), 0) % OTHERS.length];

// Renders the stop-alarm animations to PNG frames by stepping the real CSS in headless Edge/Chrome
// (DevTools protocol, no npm packages), then hands them to gifs.py.
//
//   node source/render.mjs                 all GIFs into gif/
//   node source/render.mjs --sheet         one contact sheet per animation (for review) into the temp folder
//   node source/render.mjs hush unfold     only these jobs
//
// Browser: OC_BROWSER, else Edge, else Chrome. Python: OC_PYTHON, else "python".
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const PACK = path.resolve(HERE, '..');
const PREVIEW = pathToFileURL(path.join(PACK, 'preview.html')).href;
const W = 390, H = 844, FPS = 20, PRE = 700, HOLD = 700;

// name, preview query, stop length (ms, until ocs-done)
const JOBS = [
  ['greeting-morning', 'anim=greeting&tod=morning&theme=light', 3450],
  ['greeting-afternoon', 'anim=greeting&tod=afternoon&theme=light', 3450],
  ['greeting-evening', 'anim=greeting&tod=evening&theme=dark', 3450],
  ['hush', 'anim=hush&tod=morning&theme=light', 2700],
  ['tear', 'anim=tear&tod=morning&theme=light', 2700],
];

const args = process.argv.slice(2);
const sheet = args.includes('--sheet');
const only = args.filter(a => !a.startsWith('--'));
const jobs = JOBS.filter(([n]) => !only.length || only.some(o => n.startsWith(o)));

const browser = process.env.OC_BROWSER || [
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  '/usr/bin/google-chrome', '/usr/bin/chromium', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
].find(p => fs.existsSync(p));
if (!browser) throw new Error('No Edge/Chrome found: set OC_BROWSER');

const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'oncue-stop-'));
const port = 9300 + Math.floor(Math.random() * 500);
const proc = spawn(browser, ['--headless=new', `--remote-debugging-port=${port}`, `--user-data-dir=${path.join(tmp, 'profile')}`,
  '--hide-scrollbars', '--force-device-scale-factor=1', '--allow-file-access-from-files', `--window-size=${W},${H}`, 'about:blank'], { stdio: 'ignore' });

const sleep = ms => new Promise(r => setTimeout(r, ms));
async function devtools() {
  for (let i = 0; i < 100; i++) {
    try { const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json(); const p = list.find(t => t.type === 'page'); if (p) return p; } catch { }
    await sleep(100);
  }
  throw new Error('browser did not start');
}

const page = await devtools();
const ws = new WebSocket(page.webSocketDebuggerUrl);
await new Promise(r => ws.addEventListener('open', r, { once: true }));
let seq = 0; const waiting = new Map();
ws.addEventListener('message', e => { const m = JSON.parse(e.data); if (m.id && waiting.has(m.id)) { waiting.get(m.id)(m); waiting.delete(m.id); } });
const send = (method, params = {}) => new Promise((res, rej) => {
  const id = ++seq; waiting.set(id, m => m.error ? rej(new Error(`${method}: ${m.error.message}`)) : res(m.result)); ws.send(JSON.stringify({ id, method, params }));
});
const run = async expr => (await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })).result.value;

await send('Emulation.setDeviceMetricsOverride', { width: W, height: H, deviceScaleFactor: 1, mobile: false });

const outRoot = path.join(tmp, 'frames');
for (const [name, query, length] of jobs) {
  await send('Page.navigate', { url: `${PREVIEW}?render&${query}` });
  for (let i = 0; i < 100 && (await run('document.readyState').catch(() => '')) !== 'complete'; i++) await sleep(50);
  await run('document.fonts.ready.then(() => true)');
  await sleep(150);
  const dir = path.join(outRoot, name); fs.mkdirSync(dir, { recursive: true });
  const total = PRE + length + HOLD;
  const times = sheet
    ? [0, 150, 300, 450, 600, 800, 1000, 1200, 1400, 1600, 1800, 2000, 2200, 2400, 2600, 2750, 2900, 3050, 3200, 3350].filter(t => t <= length).map(t => t + PRE)
    : Array.from({ length: Math.round(total / 1000 * FPS) }, (_, i) => i * 1000 / FPS);
  for (const [i, t] of times.entries()) {
    await run(`seek(${t}, ${PRE})`);
    const shot = await send('Page.captureScreenshot', { format: 'png' });
    fs.writeFileSync(path.join(dir, `${String(i).padStart(4, '0')}_${Math.round(t - PRE)}.png`), Buffer.from(shot.data, 'base64'));
  }
  console.log(`${name}: ${times.length} frames`);
}
ws.close();
// Close the whole browser (killing the launcher alone leaves Edge's child processes running).
try {
  const { webSocketDebuggerUrl } = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json();
  const bws = new WebSocket(webSocketDebuggerUrl);
  await new Promise(r => bws.addEventListener('open', r, { once: true }));
  bws.send(JSON.stringify({ id: 1, method: 'Browser.close' }));
} catch { proc.kill(); }
for (let i = 0; i < 50; i++) { // until the DevTools port is gone
  try { await fetch(`http://127.0.0.1:${port}/json/version`); await sleep(100); } catch { break; }
}

const py = process.env.OC_PYTHON || 'python';
const r = spawnSync(py, [path.join(HERE, 'gifs.py'), outRoot, sheet ? path.join(tmp, 'sheets') : path.join(PACK, 'gif'), sheet ? '--sheet' : `--fps=${FPS}`], { stdio: 'inherit' });
if (r.status !== 0) process.exit(r.status ?? 1);
if (sheet) {
  console.log('sheets in', path.join(tmp, 'sheets'));
} else {
  await sleep(500); // let the browser let go of its profile
  try { fs.rmSync(tmp, { recursive: true, force: true }); } catch { console.log('left temp files in', tmp); }
}

// End-to-end test for v0.7: opening a file given when Mnemosyne starts
// (double-click / "Open with"), and placing a dropped picture as a layer.
// Run with:  npm test   (on Linux servers without a screen: xvfb-run npm test)
const { _electron: electron } = require('playwright');
const path = require('path');
const fs = require('fs');
const os = require('os');
const root = path.resolve(__dirname, '..');
// Each run gets its own settings folder, so `npm test` never touches the real
// Mnemosyne settings (saved API key, AI settings, recent files).
const userData = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-profile-')), 'profile');
const assert = (c, m) => {
  console.log((c ? 'PASS ' : 'FAIL ') + m);
  if (!c) process.exitCode = 1;
};

// A 3x2 PNG made by hand (red pixels), so the test needs no image files.
const RED_PNG = 'iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAYAAACddGYaAAAAEUlEQVR4nGP4z8DwH4YZkDkAm34L9XKwuTwAAAAASUVORK5CYII=';

(async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-'));
  const file = path.join(dir, 'start.png');
  fs.writeFileSync(file, Buffer.from(RED_PNG, 'base64'));

  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root, file], executablePath: require('electron') });
  const win = await app.firstWindow();
  const errors = [];
  win.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  await win.waitForTimeout(1500);
  const M = (fn, arg) => win.evaluate(fn, arg);

  const d = await M(() => window.__mnemosyne.app.doc && { name: window.__mnemosyne.app.doc.name, w: window.__mnemosyne.app.doc.width, path: window.__mnemosyne.app.doc.path });
  assert(d && d.name === 'start.png' && d.w === 3 && d.path === file, `a file given at start opens (${JSON.stringify(d)})`);

  // A GIF opens, but Save must not write PNG data over it: Save asks where to save instead
  const gif = path.join(dir, 'photo.gif');
  const GIF = 'R0lGODlhAQABAIAAAP8AAP///yH5BAAAAAAALAAAAAABAAEAAAICRAEAOw==';
  fs.writeFileSync(gif, Buffer.from(GIF, 'base64'));
  await M(([url, p]) => window.__mnemosyne.loadImage(url, 'photo.gif', p), ['data:image/gif;base64,' + GIF, gif]);
  const g = await M(() => ({ name: window.__mnemosyne.app.doc.name, path: window.__mnemosyne.app.doc.path }));
  assert(g.name === 'photo.gif' && g.path === null, `an opened GIF is not saved over in place (${JSON.stringify(g)})`);

  await M(() => window.__mnemosyne.newDocument({ width: 30, height: 20 }));
  await M((url) => window.__mnemosyne.placeAsLayer(url, 'logo.png'), 'data:image/png;base64,' + RED_PNG);
  const ls = await M(() => window.__mnemosyne.app.doc.layers.map((l) => l.name));
  const p = await M(() => Array.from(window.__mnemosyne.app.doc.activeLayer.ctx.getImageData(14, 9, 1, 1).data));
  assert(ls.length === 2 && ls[1] === 'logo' && p[0] > 200 && p[3] === 255, `a dropped picture becomes a centered layer (${ls}; ${p})`);
  const label = await M(async () => (await import('./renderer/history.js')).labels().undo);
  assert(label === 'Place', 'placing is one Undo step');

  assert(errors.length === 0, 'no errors: ' + (errors.join('; ') || 'none'));
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await app.close();
  fs.rmSync(path.dirname(userData), { recursive: true, force: true });
  fs.rmSync(dir, { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

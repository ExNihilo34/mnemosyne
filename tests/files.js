// End-to-end test for v0.7: opening a file given when Mnemosyne starts
// (double-click / "Open with"), placing a dropped picture as a layer, and the
// size limits for opening and saving big project files and opening pictures.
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

  // ---------- big project files ----------
  // A layered project can be bigger than the 200 MB limit for pictures, and
  // must still open. This one is 210 MB (its layer is tiny; the rest is padding).
  const big = path.join(dir, 'big.mnem');
  const head = `{"format":"mnemosyne-project","version":1,"width":3,"height":2,"active":0,"layers":[{"name":"Photo","png":"data:image/png;base64,${RED_PNG}"}],"padding":"`;
  const fd = fs.openSync(big, 'w');
  fs.writeSync(fd, head);
  const chunk = Buffer.alloc(16 * 1024 * 1024, 'A');
  for (let left = 210 * 1024 * 1024 - head.length - 2; left > 0; left -= chunk.length) fs.writeSync(fd, chunk, 0, Math.min(left, chunk.length));
  fs.writeSync(fd, '"}');
  fs.closeSync(fd);
  const app2 = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root, big], executablePath: require('electron') });
  const win2 = await app2.firstWindow();
  const status2 = async (pattern) => {
    let s = '';
    for (let i = 0; i < 120 && !pattern.test(s); i++) {
      await win2.waitForTimeout(250);
      s = await win2.textContent('#status-left');
    }
    return s;
  };
  const openedBig = await status2(/big\.mnem/);
  assert(/^Opened big\.mnem/.test(openedBig), `a 210 MB project opens (${openedBig})`);
  // Over 500 MB is refused politely, and pictures keep their 200 MB limit.
  const openPath = (p) => app2.evaluate(({ app }, file) => app.emit('second-instance', {}, ['Mnemosyne', file]), p);
  const huge = path.join(dir, 'huge.mnem');
  fs.closeSync(fs.openSync(huge, 'w'));
  fs.truncateSync(huge, 501 * 1024 * 1024);
  await openPath(huge);
  const tooBigProject = await status2(/over 500 MB/);
  assert(/too large to open \(over 500 MB\)/.test(tooBigProject), `a project over 500 MB is refused politely (${tooBigProject})`);
  const hugePicture = path.join(dir, 'huge.png');
  fs.closeSync(fs.openSync(hugePicture, 'w'));
  fs.truncateSync(hugePicture, 201 * 1024 * 1024);
  await openPath(hugePicture);
  const tooBigPicture = await status2(/over 200 MB/);
  assert(/too large to open \(over 200 MB\)/.test(tooBigPicture), `a picture over 200 MB is refused politely (${tooBigPicture})`);
  await win2.evaluate(() => window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false));
  await app2.close();

  // Saving a project over 500 MB is refused before anything is written, so
  // every saved project opens again. (src/main/files.js runs in plain Node here.)
  const tooBigSave = path.join(dir, 'too-big.mnem');
  const refused = require('../src/main/files.js').writeImage(tooBigSave, '{"format":"mnemosyne-project"' + 'a'.repeat(500 * 1024 * 1024));
  assert(refused && /over 500 MB/.test(refused.error || '') && !fs.existsSync(tooBigSave), `saving a project over 500 MB is refused and writes nothing (${refused && refused.error})`);
  fs.rmSync(path.dirname(userData), { recursive: true, force: true });
  fs.rmSync(dir, { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

// End-to-end test for v0.8: Undo History, memory-friendly undo, help windows,
// WebP saving, recent files and crash recovery.
// Run with:  npm test   (on Linux servers without a screen: xvfb-run npm test)
const { _electron: electron } = require('playwright');
const path = require('path');
const fs = require('fs');
const os = require('os');
const root = path.resolve(__dirname, '..');
const assert = (c, m) => {
  console.log((c ? 'PASS ' : 'FAIL ') + m);
  if (!c) process.exitCode = 1;
};

// Each run gets its own settings folder, so recent files and recovery copies
// from real use (or other tests) don't get in the way.
const home = fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-polish-'));
const userData = path.join(home, 'profile');

// Stops Mnemosyne dead, as a crash would. On Windows the app's helper
// programs must go too (and need a moment to let go of the settings folder),
// or the next start finds the folder still in use and gives up.
async function crash(app) {
  const pid = app.process().pid;
  if (process.platform === 'win32') {
    try {
      require('child_process').execFileSync('taskkill', ['/pid', String(pid), '/T', '/F'], { stdio: 'ignore' });
    } catch {}
    await new Promise((r) => setTimeout(r, 2500));
  } else {
    app.process().kill('SIGKILL');
    await new Promise((r) => setTimeout(r, 500));
  }
}

async function start() {
  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron') });
  const win = await app.firstWindow();
  const errors = [];
  win.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  await win.waitForTimeout(1200);
  const M = (fn, arg) => win.evaluate(fn, arg);
  const H = (fn, arg) => win.evaluate(async ({ src, a }) => (0, eval)(src)(await import('./renderer/history.js'), a), { src: `(${fn})`, a: arg });
  return { app, win, errors, M, H };
}

const pixel = (M, x, y) => M(([x, y]) => Array.from(window.__mnemosyne.app.doc.activeLayer.ctx.getImageData(x, y, 1, 1).data), [x, y]);

(async () => {
  // ---------- first run ----------
  let { app, win, errors, M, H } = await start();
  const ud = await app.evaluate(({ app }) => app.getPath('userData'));
  assert(ud === userData, 'the test uses its own settings folder');
  const welcomeRecent = await win.isHidden('#recent');
  assert(welcomeRecent, 'no recent files on a first start');

  // --- Undo History ---
  await M(() => window.__mnemosyne.newDocument({ width: 200, height: 100, background: '#ffffff' }));
  await M(() => {
    const x = window.__mnemosyne.execute;
    x('draw_rectangle', { x: 10, y: 10, width: 20, height: 20, fill: '#ff0000' });
    x('draw_rectangle', { x: 50, y: 10, width: 20, height: 20, fill: '#00ff00' });
    x('draw_rectangle', { x: 90, y: 10, width: 20, height: 20, fill: '#0000ff' });
  });
  let steps = await H((h) => h.steps());
  assert(steps.done.length === 3 && steps.undone.length === 0, `three steps in the history (${JSON.stringify(steps)})`);
  await H((h) => h.goTo(1));
  steps = await H((h) => h.steps());
  const red = await pixel(M, 15, 15);
  const noGreen = await pixel(M, 55, 15);
  assert(steps.done.length === 1 && steps.undone.length === 2, 'going back to step 1 leaves two steps to redo');
  assert(red[0] === 255 && red[1] === 0 && noGreen.join() === '255,255,255,255', `the image matches step 1 (${red}; ${noGreen})`);
  await H((h) => h.goTo(3));
  const blue = await pixel(M, 95, 15);
  assert(blue[2] === 255 && blue[0] === 0, 'going forward again brings everything back');

  // The History window lists the steps and jumps when one is clicked.
  await M(() => window.__mnemosyne.menu('edit.history'));
  await win.waitForTimeout(100);
  const rows = await win.$$eval('#info-body .history-list li', (lis) => lis.map((l) => [l.textContent, l.className]));
  assert(rows.length === 4 && rows[0][0].startsWith('Start') && rows[3][1] === 'current', `the Undo History window lists every step (${JSON.stringify(rows)})`);
  await win.click('#info-body .history-list li:nth-child(1) button');
  await win.waitForTimeout(100);
  const afterClick = await H((h) => h.steps());
  const cleared = await pixel(M, 15, 15);
  const current = await win.$eval('#info-body .history-list li.current', (l) => l.textContent);
  assert(afterClick.done.length === 0 && cleared.join() === '255,255,255,255' && current.startsWith('Start'), 'clicking "Start" undoes everything and the list follows');
  await win.click('#info-body .history-list li:nth-child(4) button');
  await M(() => document.getElementById('info-dialog').close());
  assert((await H((h) => h.steps())).done.length === 3, 'clicking the last step redoes everything');

  // --- memory-friendly undo: a small change remembers only a small area ---
  await M(() => window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false));
  await M(() => window.__mnemosyne.newDocument({ width: 2000, height: 1500, background: '#336699' }));
  await H((h) => h.clear());
  await M(() => window.__mnemosyne.execute('draw_rectangle', { x: 100, y: 100, width: 10, height: 10, fill: '#ff0000' }));
  const used = await H((h) => h.memoryUsed());
  assert(used > 0 && used < 20000, `a 10x10 rectangle on a 2000x1500 image keeps ${used} bytes for Undo, not the whole 12 MB layer`);
  await M(() => window.__mnemosyne.execute('draw_rectangle', { x: 1990, y: 1490, width: 30, height: 30, fill: '#00ff00' }));
  await H((h) => h.undo());
  await H((h) => h.undo());
  const back = [await pixel(M, 105, 105), await pixel(M, 1995, 1495), await pixel(M, 0, 0)];
  assert(back.every((p) => p.join() === '51,102,153,255'), `undo restores the exact pixels, also at the image edge (${JSON.stringify(back)})`);
  await H((h) => h.redo());
  assert((await pixel(M, 105, 105)).join() === '255,0,0,255', 'redo brings the small change back');

  // A full-layer change is counted at full size.
  await M(() => window.__mnemosyne.execute('invert_colors', {}));
  const used2 = await H((h) => h.memoryUsed());
  assert(used2 > 2000 * 1500 * 4, `a whole-image change is counted at full size (${used2} bytes)`);

  // --- help windows ---
  await M(() => window.__mnemosyne.menu('help.start'));
  await win.waitForTimeout(100);
  const t1 = await win.$eval('#info-title', (e) => e.textContent);
  const open1 = await M(() => document.getElementById('info-dialog').open);
  await M(() => document.getElementById('info-dialog').close());
  await M(() => window.__mnemosyne.menu('help.shortcuts'));
  await win.waitForTimeout(100);
  const t2 = await win.$eval('#info-title', (e) => e.textContent);
  const shortcutRows = await win.$$eval('#info-body tr', (r) => r.length);
  await M(() => document.getElementById('info-dialog').close());
  assert(open1 && t1 === 'Getting Started', 'Help > Getting Started opens');
  assert(t2 === 'Keyboard Shortcuts' && shortcutRows > 40, `Help > Keyboard Shortcuts lists ${shortcutRows} shortcuts`);

  // --- bug fix: Auto Tone used to turn a plain one-color layer black ---
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await M(() => window.__mnemosyne.newDocument({ width: 20, height: 20, background: '#ffffff' }));
  await M(() => window.__mnemosyne.execute('auto_tone', {}));
  assert((await pixel(M, 5, 5)).join() === '255,255,255,255', 'Auto Tone leaves a plain white layer white');

  // --- Save As WebP (the save dialog is answered by the test) ---
  const webp = path.join(home, 'small.webp');
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await M(() => window.__mnemosyne.newDocument({ width: 40, height: 30, background: '#ff8800' }));
  await app.evaluate(({ dialog }, file) => {
    dialog.showSaveDialog = async () => ({ canceled: false, filePath: file });
  }, webp);
  await M(() => window.__mnemosyne.menu('file.saveAs'));
  // Saving happens in the background: wait for the file (slow machines need longer).
  for (let i = 0; i < 100 && !(fs.existsSync(webp) && fs.statSync(webp).size > 0); i++) await win.waitForTimeout(100);
  await win.waitForTimeout(300);
  const head = fs.existsSync(webp) ? fs.readFileSync(webp).subarray(0, 12).toString('latin1') : '';
  const title = await M(() => document.title);
  assert(head.startsWith('RIFF') && head.endsWith('WEBP'), 'Save As .webp writes a real WebP file');
  assert(!title.startsWith('*') && title.includes('small.webp'), `the window title shows the saved name (${title})`);
  const recent = await M(() => window.mnemosyne.files.recent());
  assert(recent[0] === webp, 'the saved file is first in Open Recent');

  // --- crash recovery: unsaved work is copied, then the app "crashes" ---
  await M(() => window.__mnemosyne.execute('draw_rectangle', { x: 0, y: 0, width: 10, height: 10, fill: '#0000ff' }));
  await M(() => window.__mnemosyne.execute('add_text_layer', { text: 'Hello', x: 5, y: 5, size: 12, color: '#000000' }));
  const saved = await M(async () => (await import('./renderer/polish.js')).autosave());
  const info = JSON.parse(fs.readFileSync(path.join(userData, 'recovery.json'), 'utf8'));
  assert(saved && fs.existsSync(path.join(userData, 'recovery.mnem')) && info.name === 'small.webp', 'unsaved work is copied for recovery');
  const again = await M(async () => (await import('./renderer/polish.js')).autosave());
  assert(again === false, 'no new copy when nothing changed since the last one');
  assert(errors.length === 0, 'no errors in the first run: ' + (errors.join('; ') || 'none'));
  await crash(app);

  // ---------- second run, after the "crash" ----------
  ({ app, win, errors, M, H } = await start());
  const shown = await win.isVisible('#recovery');
  const text = await win.$eval('#recovery-text', (e) => e.textContent);
  assert(shown && text.includes('small.webp'), `the welcome screen offers the lost work (${text})`);
  assert(await win.isVisible('#recent'), 'the welcome screen lists recent files');
  const recentText = await win.$eval('#recent-list', (e) => e.textContent);
  assert(recentText.includes('small.webp'), 'the recent list names the saved file');
  await win.click('#recovery-restore');
  await win.waitForTimeout(500);
  const restored = await M(() => {
    const d = window.__mnemosyne.app.doc;
    return d && { name: d.name, layers: d.layers.map((l) => l.name), text: d.layers.find((l) => l.text)?.text.text, dirty: d.dirty, w: d.width };
  });
  assert(restored && restored.name === 'small (recovered)' && restored.w === 40 && restored.layers.length === 2 && restored.text === 'Hello', `the recovered image comes back with its layers and text (${JSON.stringify(restored)})`);
  assert(restored && restored.dirty === true && (await M(() => document.title)).startsWith('*'), 'the recovered image is marked as not saved yet');
  const bluePixel = await M(() => Array.from(window.__mnemosyne.app.doc.layers[0].ctx.getImageData(2, 2, 1, 1).data));
  assert(bluePixel.join() === '0,0,255,255', 'the recovered pixels are right');
  assert(await win.isHidden('#recovery'), 'the offer goes away after restoring');

  // Throwing the image away (normal close) leaves nothing to recover.
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  assert(errors.length === 0, 'no errors in the second run: ' + (errors.join('; ') || 'none'));
  await app.close();
  assert(!fs.existsSync(path.join(userData, 'recovery.mnem')), 'closing normally removes the recovery copy');

  // ---------- third run: nothing to offer ----------
  ({ app, win, errors, M } = await start());
  assert(await win.isHidden('#recovery'), 'no recovery offer after a normal close');
  // Recent files that no longer exist are left out.
  fs.rmSync(webp);
  const stillThere = await M(() => window.mnemosyne.files.recent());
  assert(!stillThere.includes(webp), 'deleted files drop out of the recent list');
  // Opening a recent file that has gone (e.g. from the File menu) shows a message instead of an error.
  const openedGone = await M((p) => window.mnemosyne.files.openRecent(p).then(() => 'ok', (e) => e.message), webp);
  await win.waitForTimeout(200);
  const goneStatus = await win.textContent('#status-left');
  assert(openedGone === 'ok' && goneStatus.includes("Couldn't open small.webp"), `opening a deleted recent file says so (${openedGone}; ${goneStatus})`);
  const bounds = JSON.parse(fs.readFileSync(path.join(userData, 'settings.json'), 'utf8')).windowBounds;
  assert(bounds && bounds.width > 0, 'the window size is remembered between starts');
  assert(errors.length === 0, 'no errors in the third run: ' + (errors.join('; ') || 'none'));
  await app.close();
  fs.rmSync(home, { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

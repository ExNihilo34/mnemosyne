// End-to-end test for v0.9: size limits, very large pictures, Preferences,
// faster screen drawing, smoother marching ants, and recovering after the
// window crashes.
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

const home = fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-stability-'));
const userData = path.join(home, 'profile');

(async () => {
  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron') });
  let win = await app.firstWindow();
  const errors = [];
  win.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  await win.waitForTimeout(1200);
  const M = (fn, arg) => win.evaluate(fn, arg);
  const statusText = () => win.$eval('#status-left', (e) => e.textContent);
  const tryCommand = (name, args) =>
    M(([n, a]) => {
      try {
        window.__mnemosyne.execute(n, a);
        return 'ok';
      } catch (e) {
        return e.message;
      }
    }, [name, args]);

  // ---------- size limits ----------
  await M(() => window.__mnemosyne.newDocument({ width: 400, height: 300 }));
  const e1 = await tryCommand('new_document', { width: 16000, height: 16000 });
  assert(/megapixels/.test(e1), `a 256-megapixel new image is refused (${e1})`);
  const e2 = await tryCommand('resize_image', { width: 12000, height: 9000 });
  assert(/megapixels/.test(e2), `resizing to 108 megapixels is refused (${e2})`);
  const e3 = await tryCommand('resize_canvas', { width: 16001, height: 10 });
  assert(/longest side|at most 16000/.test(e3), `a side over 16,000 pixels is refused (${e3})`);
  const w = await M(() => window.__mnemosyne.app.doc.width);
  assert(w === 400, 'the image is unchanged after refused sizes');
  await M(() => window.__mnemosyne.newDocument({ width: 15000, height: 15000 }));
  const s1 = await statusText();
  assert((await M(() => window.__mnemosyne.app.doc.width)) === 400 && /Can't make that image/.test(s1), `File > New refuses a too-large size (${s1})`);

  // A picture that's too big opens smaller, as a new unsaved image.
  const wide = await M(async () => {
    const c = document.createElement('canvas');
    c.width = 16100;
    c.height = 4;
    const g = c.getContext('2d');
    g.fillStyle = '#ff0000';
    g.fillRect(0, 0, c.width, c.height);
    await window.__mnemosyne.loadImage(c.toDataURL('image/png'), 'wide.png', '/somewhere/wide.png');
    const d = window.__mnemosyne.app.doc;
    return { w: d.width, h: d.height, name: d.name, path: d.path, px: Array.from(d.layers[0].ctx.getImageData(100, 1, 1, 1).data) };
  });
  const s2 = await statusText();
  assert(wide.w === 16000 && wide.h === 3 && wide.px[0] === 255, `an over-sized picture opens at a size Mnemosyne can edit (${wide.w} x ${wide.h})`);
  assert(wide.name === 'wide (smaller).png' && wide.path === null, `it opens as a new image so the original can't be overwritten (${wide.name})`);
  assert(/original file is unchanged/.test(s2), 'the status bar explains what happened');

  // A project file claiming an impossible size is refused politely.
  const ok = await M(() =>
    window.__mnemosyne.loadProject(JSON.stringify({ format: 'mnemosyne-project', version: 1, width: 50000, height: 50000, layers: [{ name: 'x' }] }), 'huge.mnem')
  );
  const s3 = await statusText();
  assert(ok === false && /not valid/.test(s3), `a project with an impossible size is refused (${s3})`);

  // ---------- Preferences ----------
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await M(() => window.__mnemosyne.newDocument({ width: 100, height: 100 }));
  await M(() => window.__mnemosyne.menu('edit.preferences'));
  await win.waitForTimeout(300);
  const heading = await win.$eval('#form-dialog-title', (e) => e.textContent);
  assert(heading === 'Preferences', 'Edit > Preferences opens');
  const inputs = await win.$$('#form-dialog-body input, #form-dialog-body select');
  await inputs[0].fill('12');
  await inputs[2].selectOption('5');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(300);
  const saved = await M(() => window.mnemosyne.settings.get());
  assert(saved.undoSteps === 12 && saved.autosaveMinutes === 5 && saved.undoMemoryMB === 1024, `preferences are saved (${saved.undoSteps}, ${saved.autosaveMinutes}, ${saved.undoMemoryMB})`);
  await M(() => {
    for (let i = 0; i < 20; i++) window.__mnemosyne.execute('draw_rectangle', { x: i, y: i, width: 5, height: 5, fill: '#123456' });
  });
  const kept = await M(async () => (await import('./renderer/history.js')).steps().done.length);
  assert(kept === 12, `Undo keeps the number of steps chosen in Preferences (${kept})`);
  const clamped = await M(() => window.mnemosyne.settings.set({ undoSteps: 99999, autosaveMinutes: -3 }));
  assert(clamped.undoSteps === 1000 && clamped.autosaveMinutes === 0, 'out-of-range preferences are kept within limits');
  await M(() => window.mnemosyne.settings.set({ undoSteps: 100, autosaveMinutes: 1 }));
  await M(async () => (await import('./renderer/polish.js')).loadPreferences());

  // ---------- the screen keeps up with changes ----------
  const screenPixel = () =>
    M(() => {
      const v = document.getElementById('view-canvas');
      const { view } = window.__mnemosyne;
      const d = window.__mnemosyne.app.doc;
      const dpr = window.devicePixelRatio || 1;
      const x = Math.round((view.panX + (d.width * view.zoom) / 2) * dpr);
      const y = Math.round((view.panY + (d.height * view.zoom) / 2) * dpr);
      return Array.from(v.getContext('2d').getImageData(x, y, 1, 1).data);
    });
  const frame = () => M(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  await M(() => window.__mnemosyne.execute('fill_layer', { color: '#ff0000' }));
  await frame();
  const p1 = await screenPixel();
  await M(() => window.__mnemosyne.execute('select_rectangle', { x: 10, y: 10, width: 80, height: 80 }));
  await M(() => window.__mnemosyne.execute('fill_layer', { color: '#0000ff' }));
  await frame();
  const p2 = await screenPixel();
  await win.waitForTimeout(300); // the marching ants redraw a few times
  const p3 = await screenPixel();
  await M(async () => (await import('./renderer/history.js')).undo());
  await frame();
  const p4 = await screenPixel();
  assert(p1.join() === '255,0,0,255', `the screen shows a change right away (${p1})`);
  assert(p2.join() === '0,0,255,255' && p3.join() === '0,0,255,255', `the screen updates with a selection active, and stays right while the ants march (${p2}; ${p3})`);
  assert(p4.join() === '255,0,0,255', `the screen updates after Undo (${p4})`);
  await M(() => window.__mnemosyne.execute('set_layer_visibility', { visible: false, layer_id: window.__mnemosyne.app.doc.activeLayerId }));
  await frame();
  const p5 = await screenPixel();
  assert(p5[0] > 200 && p5[1] > 200 && p5[2] > 200, `hiding a layer shows the checkerboard at once (${p5})`);
  await M(() => window.__mnemosyne.execute('set_layer_visibility', { visible: true, layer_id: window.__mnemosyne.app.doc.activeLayerId }));

  // ---------- marching ants follow the selection's edge ----------
  const ants = await M(async () => {
    const m = window.__mnemosyne;
    m.app.doc.dirty = false;
    await m.newDocument({ width: 200, height: 200 });
    m.execute('select_ellipse', { x: 20, y: 40, width: 160, height: 120 });
    const { drawSelectionOutline } = await import('./renderer/selection.js');
    const c = document.createElement('canvas');
    c.width = c.height = 200;
    const g = c.getContext('2d');
    const t0 = performance.now();
    drawSelectionOutline(g, { zoom: 1, panX: 0, panY: 0 }, 1);
    const ms = performance.now() - t0;
    const a = (x, y) => g.getImageData(x, y, 1, 1).data[3];
    // Count how much of the ellipse's edge has ant pixels next to it.
    let near = 0;
    for (let i = 0; i < 72; i++) {
      const t = (i / 72) * Math.PI * 2;
      const x = Math.round(100 + 80 * Math.cos(t));
      const y = Math.round(100 + 60 * Math.sin(t));
      let hit = 0;
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) hit = Math.max(hit, a(x + dx, y + dy));
      if (hit > 0) near++;
    }
    return { near, center: a(100, 100), corner: a(2, 2), ms };
  });
  assert(ants.near >= 70 && ants.center === 0 && ants.corner === 0, `the selection outline runs all the way round the ellipse and nowhere else (${ants.near}/72)`);
  const big = await M(async () => {
    const m = window.__mnemosyne;
    m.app.doc.dirty = false;
    await m.newDocument({ width: 4000, height: 3000 });
    const t0 = performance.now();
    m.execute('select_ellipse', { x: 100, y: 100, width: 3800, height: 2800 });
    return performance.now() - t0;
  });
  assert(big < 3000, `selecting a big ellipse on a 12-megapixel image is quick (${Math.round(big)} ms)`);

  // ---------- after a crash, the window comes back with the work ----------
  await M(() => window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false));
  await M(() => window.__mnemosyne.newDocument({ width: 64, height: 48, background: '#00ff00' }));
  await M(() => window.__mnemosyne.execute('draw_rectangle', { x: 0, y: 0, width: 8, height: 8, fill: '#ff00ff' }));
  const copied = await M(async () => (await import('./renderer/polish.js')).autosave());
  assert(copied, 'unsaved work is copied before the crash');
  assert(errors.length === 0, 'no errors before the crash: ' + (errors.join('; ') || 'none'));
  await app.evaluate(({ dialog, BrowserWindow }) => {
    global.__crashDialogs = 0;
    dialog.showMessageBox = async () => {
      global.__crashDialogs++;
      return { response: 0 }; // "Reload"
    };
    BrowserWindow.getAllWindows()[0].webContents.forcefullyCrashRenderer();
  });
  // Playwright loses track of a crashed page, so the reloaded window is
  // checked through the main process.
  const js = (code) => app.evaluate(({ BrowserWindow }, c) => BrowserWindow.getAllWindows()[0].webContents.executeJavaScript(c), code);
  let offered = false;
  for (let i = 0; i < 40 && !offered; i++) {
    await new Promise((r) => setTimeout(r, 500));
    offered = await js("!!document.getElementById('recovery') && !document.getElementById('recovery').hidden").catch(() => false);
  }
  const asked = await app.evaluate(() => global.__crashDialogs);
  assert(asked === 1, 'a crash shows one "stopped working" message');
  assert(offered, 'after reloading, the welcome screen offers the unsaved work back');
  await js("document.getElementById('recovery-restore').click()");
  await new Promise((r) => setTimeout(r, 800));
  const back = JSON.parse(
    await js(`JSON.stringify((() => {
      const d = window.__mnemosyne.app.doc;
      return d && { w: d.width, px: Array.from(d.layers[0].ctx.getImageData(2, 2, 1, 1).data) };
    })())`)
  );
  assert(back && back.w === 64 && back.px.join() === '255,0,255,255', 'the work from before the crash is back');

  // ---------- choosing "Close Mnemosyne" after a crash keeps the copy ----------
  await js("window.__mnemosyne.execute('draw_rectangle', { x: 20, y: 20, width: 8, height: 8, fill: '#0000ff' })");
  const copiedAgain = await js("import('./renderer/polish.js').then((p) => p.autosave())");
  assert(copiedAgain, 'the recovered work is copied again before the next crash');
  const exited = new Promise((r) => app.process().once('exit', r));
  await app.evaluate(({ dialog, BrowserWindow }) => {
    dialog.showMessageBox = async () => ({ response: 1 }); // "Close Mnemosyne"
    BrowserWindow.getAllWindows()[0].webContents.forcefullyCrashRenderer();
  });
  await Promise.race([exited, new Promise((r) => setTimeout(r, 20000))]);
  assert(fs.existsSync(path.join(userData, 'recovery.mnem')), 'closing Mnemosyne from the crash message keeps the recovery copy');
  const next = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron') });
  const nextWin = await next.firstWindow();
  let offeredAfterClose = false;
  for (let i = 0; i < 40 && !offeredAfterClose; i++) {
    await nextWin.waitForTimeout(250);
    offeredAfterClose = await nextWin.isVisible('#recovery');
  }
  assert(offeredAfterClose, 'the next start offers the unsaved work back');

  // ---------- once the restored work is saved, the copy goes ----------
  // Restore, save, then crash and choose "Close Mnemosyne": the next start
  // must not offer back work that was already saved.
  await nextWin.click('#recovery-restore');
  let restored = false;
  for (let i = 0; i < 40 && !restored; i++) {
    await nextWin.waitForTimeout(100);
    restored = await nextWin.evaluate(() => !!(window.__mnemosyne.app.doc && window.__mnemosyne.app.doc.dirty));
  }
  assert(restored, 'the copy is restored as unsaved work');
  const savedTo = path.join(home, 'restored.mnem');
  await next.evaluate(({ dialog }, file) => {
    dialog.showSaveDialog = async () => ({ canceled: false, filePath: file });
  }, savedTo);
  await nextWin.evaluate(() => window.__mnemosyne.menu('file.saveAs'));
  const copyGone = () => !fs.existsSync(path.join(userData, 'recovery.mnem'));
  let savedClean = false;
  for (let i = 0; i < 100 && !(savedClean && copyGone()); i++) {
    await nextWin.waitForTimeout(100);
    savedClean = fs.existsSync(savedTo) && (await nextWin.evaluate(() => !window.__mnemosyne.app.doc.dirty));
  }
  assert(savedClean, 'the restored work is saved');
  const nextExited = new Promise((r) => next.process().once('exit', r));
  await next.evaluate(({ dialog, BrowserWindow }) => {
    dialog.showMessageBox = async () => ({ response: 1 }); // "Close Mnemosyne"
    BrowserWindow.getAllWindows()[0].webContents.forcefullyCrashRenderer();
  });
  await Promise.race([nextExited, new Promise((r) => setTimeout(r, 20000))]);
  assert(copyGone(), 'after the restored work is saved, a crash and "Close Mnemosyne" leave no old copy to offer back');
  fs.rmSync(home, { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

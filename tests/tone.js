// End-to-end test for v1.1: Levels and Curves, and the faster editing that
// only works through the part of a layer an edit can change.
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

(async () => {
  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron') });
  const win = await app.firstWindow();
  const errors = [];
  win.on('console', (m) => m.type() === 'error' && errors.push(m.text()));
  win.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  await win.waitForTimeout(800);

  const M = (fn, arg) => win.evaluate(fn, arg);
  const px = (x, y) => M(([x, y]) => Array.from(window.__mnemosyne.app.doc.activeLayer.ctx.getImageData(x, y, 1, 1).data), [x, y]);
  const run = (name, args = {}, source = 'user') => M(([name, args, source]) => window.__mnemosyne.execute(name, args, { source }), [name, args, source]);
  const fails = (name, args) =>
    M(([name, args]) => {
      try {
        window.__mnemosyne.execute(name, args);
        return null;
      } catch (e) {
        return e.message;
      }
    }, [name, args]);
  const undo = () => M(() => window.__mnemosyne.history.undo());
  const redo = () => M(() => window.__mnemosyne.history.redo());
  // A fingerprint of the whole active layer, to check nothing else changed.
  const sum = () =>
    M(() => {
      const l = window.__mnemosyne.app.doc.activeLayer;
      const d = l.ctx.getImageData(0, 0, l.canvas.width, l.canvas.height).data;
      let h = 0;
      for (let i = 0; i < d.length; i++) h = (h * 31 + d[i]) | 0;
      return h;
    });
  const fresh = async (w = 200, h = 100) => {
    await M(() => (window.__mnemosyne.app.doc ? (window.__mnemosyne.app.doc.dirty = false) : null));
    await M(([w, h]) => window.__mnemosyne.newDocument({ width: w, height: h, background: 'white' }), [w, h]);
    await win.waitForTimeout(150);
  };
  // A left-to-right ramp from black to white: pixel x has brightness x (for a 256-wide image).
  const ramp = () => run('draw_gradient', { type: 'linear', start: [0, 0], end: [256, 0], stops: [{ offset: 0, color: '#000000' }, { offset: 1, color: '#ffffff' }] });

  // ---------- the tables ----------
  const luts = await M(() => {
    const { levelsLut, curveLut } = window.__mnemosyne.tone;
    const a = (l) => Array.from(l);
    return {
      same: a(levelsLut({})),
      stretched: a(levelsLut({ black: 50, white: 200 })),
      bright: a(levelsLut({ gamma: 2 })),
      faded: a(levelsLut({ output_black: 40, output_white: 220 })),
      line: a(curveLut([[0, 0], [255, 255]])),
      lifted: a(curveLut([[0, 0], [128, 180], [255, 255]])),
      s: a(curveLut([[0, 0], [64, 40], [192, 216], [255, 255]])),
      flat: a(curveLut([[0, 0], [100, 200], [101, 200], [255, 200]])),
    };
  });
  assert(luts.same.every((v, i) => v === i), 'Levels with no settings changes nothing');
  assert(luts.stretched[50] === 0 && luts.stretched[30] === 0 && luts.stretched[200] === 255 && luts.stretched[230] === 255 && luts.stretched[125] === 128, 'Levels stretches between the black and white points');
  assert(luts.bright[64] > 120 && luts.bright[0] === 0 && luts.bright[255] === 255, `a midtone setting above 1 brightens the middle only (${luts.bright[64]})`);
  assert(luts.faded[0] === 40 && luts.faded[255] === 220, 'Levels output range squeezes the result');
  assert(luts.line.every((v, i) => v === i), 'a straight curve changes nothing');
  assert(luts.lifted[128] === 180 && luts.lifted[0] === 0 && luts.lifted[255] === 255, 'a curve passes through its points');
  const rising = (l) => l.every((v, i) => i === 0 || v >= l[i - 1]);
  assert(rising(luts.lifted) && rising(luts.s) && luts.s[64] === 40 && luts.s[192] === 216, 'curves rise smoothly without overshooting');
  assert(Math.max(...luts.flat) === 200 && Math.min(...luts.flat) === 0, 'a curve never goes above its highest point');

  // ---------- the commands ----------
  await fresh(256, 20);
  await ramp();
  const before = await sum();
  await run('adjust_levels', { black: 50, white: 200 });
  assert((await px(40, 10))[0] === 0 && (await px(210, 10))[0] === 255, 'adjust_levels clips shadows to black and highlights to white');
  let p = await px(125, 10);
  assert(Math.abs(p[0] - 128) <= 3 && p[3] === 255, `adjust_levels keeps the middle in the middle (${p})`);
  assert((await undo()) === 'Levels' && (await sum()) === before, 'Undo brings the layer back exactly');
  await redo();
  assert((await px(40, 10))[0] === 0, 'Redo applies Levels again');
  await undo();
  assert(/white point/.test(await fails('adjust_levels', { black: 200, white: 100 })), 'Levels refuses a white point below the black point');

  await run('adjust_curves', { points: [[0, 0], [128, 180], [255, 255]] });
  p = await px(128, 10);
  assert(Math.abs(p[0] - 180) <= 3 && Math.abs(p[1] - 180) <= 3, `adjust_curves brightens the midtones (${p})`);
  await undo();
  await run('adjust_curves', { points: [[0, 0], [255, 0]], channel: 'red' });
  p = await px(200, 10);
  assert(p[0] === 0 && p[1] > 190 && p[2] > 190, `Curves can change one color only (${p})`);
  await undo();
  assert(/at least 2/.test(await fails('adjust_curves', { points: [[0, 0]] })), 'Curves needs at least two points');
  await run('adjust_levels', { gamma: 2 }, 'ai');
  assert((await px(64, 10))[0] > 115, 'the AI can use adjust_levels');
  await undo();
  const tools = await win.evaluate(async () => (await import('./renderer/commands.js')).listCommands({ ai: true }).map((c) => c.name));
  assert(tools.includes('adjust_levels') && tools.includes('adjust_curves'), 'the AI has both new tools');

  // ---------- edits stay inside the selection, and leave the rest alone ----------
  // A duller ramp (60 to 190), so Auto Tone has something to fix.
  await run('adjust_levels', { output_black: 60, output_white: 190 });
  // A dark bar in the middle, so blurs have an edge to soften.
  await run('draw_rectangle', { x: 124, y: 0, width: 3, height: 20, fill: '#202020' });
  await run('select_rectangle', { x: 100, y: 5, width: 50, height: 10 });
  const base = await sum();
  const outsideSame = async (label, name, args) => {
    const out = [await px(20, 10), await px(240, 10), await px(120, 2), await px(120, 17), await px(99, 10), await px(150, 10)];
    const inside = await px(125, 10);
    await run(name, args);
    const out2 = [await px(20, 10), await px(240, 10), await px(120, 2), await px(120, 17), await px(99, 10), await px(150, 10)];
    const changed = String(await px(125, 10)) !== String(inside);
    await undo();
    assert(changed && String(out) === String(out2) && (await sum()) === base, `${label} changes the selected area only, and Undo restores it`);
  };
  await outsideSame('Levels', 'adjust_levels', { gamma: 3 });
  await outsideSame('Curves', 'adjust_curves', { points: [[0, 255], [255, 0]] });
  await outsideSame('Invert', 'invert_colors', {});
  await outsideSame('Brightness/Contrast', 'adjust_brightness_contrast', { brightness: 60 });
  await outsideSame('Hue/Saturation', 'adjust_hue_saturation', { lightness: -60 });
  await outsideSame('Auto Tone', 'auto_tone', {});
  await outsideSame('Gaussian Blur', 'filter_gaussian_blur', { radius: 8 });
  await outsideSame('Motion Blur', 'filter_motion_blur', { distance: 30 });
  await outsideSame('Mosaic', 'filter_pixelate', { cell_size: 16 });
  await outsideSame('Find Edges', 'filter_find_edges', {});
  await outsideSame('Threshold', 'adjust_threshold', { level: 100 });
  await outsideSame('Fill', 'fill_layer', { color: '#ff0000' });
  await outsideSame('a brush stroke', 'brush_stroke', { points: [[0, 10], [255, 10]], size: 30, color: '#00ff00' });
  await outsideSame('a shape', 'draw_rectangle', { x: 0, y: 0, width: 256, height: 20, fill: '#0000ff' });

  // A blur inside a selection gives the same pixels as blurring everything
  // and keeping the selected part (it looks far enough past the edges).
  await run('filter_gaussian_blur', { radius: 6 });
  const partial = [await px(101, 10), await px(125, 10), await px(149, 10)];
  await undo();
  await run('deselect');
  await run('filter_gaussian_blur', { radius: 6 });
  const whole = [await px(101, 10), await px(125, 10), await px(149, 10)];
  await undo();
  assert(String(partial) === String(whole), `a blur inside a selection matches a blur of the whole layer (${partial[0]} / ${whole[0]})`);
  await undo(); // the deselect

  // ---------- brush strokes remember only the part they touched ----------
  await fresh(2000, 1500);
  const blank = await sum();
  const mem0 = await M(() => window.__mnemosyne.history.memoryUsed());
  await run('brush_stroke', { points: [[100, 100], [160, 130]], size: 20, color: '#ff0000', hardness: 1 });
  const used = (await M(() => window.__mnemosyne.history.memoryUsed())) - mem0;
  assert((await px(130, 115))[1] < 30 && (await px(130, 400))[1] === 255, 'the stroke painted where it should');
  assert(used > 0 && used < 100 * 60 * 8 * 2, `Undo keeps only the stroke's own area (${used} bytes for a 3-megapixel layer)`);
  await undo();
  assert((await sum()) === blank, 'Undo removes the stroke completely');
  await redo();
  assert((await px(130, 115))[1] < 30, 'Redo paints it again');
  await undo();
  // Strokes that start or end outside the image, or miss it entirely.
  await run('brush_stroke', { points: [[-50, -50], [30, 30]], size: 40, color: '#0000ff' });
  assert((await px(10, 10))[0] < 30, 'a stroke that starts outside the image paints the part inside');
  await undo();
  await run('brush_stroke', { points: [[-500, -500], [-400, -400]], size: 20, color: '#0000ff' });
  assert((await sum()) === blank, 'a stroke entirely outside the image changes nothing');
  await run('erase_stroke', { points: [[1990, 1490], [2100, 1600]], size: 30 });
  assert((await px(1995, 1495))[3] === 0 && (await px(1900, 1400))[3] === 255, 'the eraser works at the far corner');
  await undo();
  assert((await sum()) === blank, 'Undo brings the erased corner back');

  // ---------- the dialogs ----------
  await fresh(256, 20);
  await ramp();
  await win.click('#workspace', { position: { x: 5, y: 5 } });
  await M(() => window.__mnemosyne.menu('adjust.levels'));
  await win.waitForSelector('#form-dialog[open]');
  assert((await win.textContent('#form-dialog-title')) === 'Levels' && (await win.locator('#form-dialog .tone-graph').count()) === 1, 'Image > Adjustments > Levels opens with a brightness graph');
  const setRange = (index, value) =>
    win.evaluate(([index, value]) => {
      const el = document.querySelectorAll('#form-dialog-body input[type=range]')[index];
      el.value = value;
      el.dispatchEvent(new Event('input', { bubbles: true }));
    }, [index, value]);
  await setRange(0, 60);
  await setRange(2, 180);
  await win.waitForTimeout(150);
  assert((await px(40, 10))[0] === 40, 'the preview leaves the layer itself alone until OK');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(200);
  assert((await px(40, 10))[0] === 0 && (await px(200, 10))[0] === 255, 'OK applies the Levels settings');
  assert((await undo()) === 'Levels', 'the dialog made one Undo step');

  await M(() => window.__mnemosyne.menu('adjust.curves'));
  await win.waitForSelector('#form-dialog[open]');
  const box = await win.locator('#form-dialog .curve-editor').boundingBox();
  assert(Boolean(box) && box.width >= 256 && box.width <= 258, 'Image > Adjustments > Curves opens with a curve to drag');
  // Grab the middle of the line and pull it up: brighter midtones.
  const cx = box.x + box.width / 2;
  const cy = box.y + box.height / 2;
  await win.mouse.move(cx, cy);
  await win.mouse.down();
  await win.mouse.move(cx, cy - 50, { steps: 5 });
  await win.mouse.up();
  await win.waitForTimeout(150);
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(200);
  p = await px(128, 10);
  assert(p[0] > 160 && p[0] < 200 && (await px(0, 10))[0] === 0 && (await px(255, 10))[0] === 255, `dragging the curve up brightens the midtones (${p})`);
  assert((await undo()) === 'Curves', 'the Curves dialog made one Undo step');
  await M(() => window.__mnemosyne.menu('adjust.curves'));
  await win.waitForSelector('#form-dialog[open]');
  await win.keyboard.press('Escape');
  await win.waitForTimeout(150);
  assert((await px(128, 10))[0] === 128 && !(await win.isVisible('#form-dialog')), 'Esc cancels without changing the image');

  assert(errors.length === 0, 'no errors: ' + (errors.join('; ') || 'none'));
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await app.close();
  fs.rmSync(path.dirname(userData), { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

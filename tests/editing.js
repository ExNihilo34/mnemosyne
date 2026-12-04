// End-to-end test for the v0.3 editing tools: brush, eraser, eyedropper, move,
// crop, Image Size, Canvas Size, rotate, flip and color adjustments.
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
  const px = (x, y, layer = 'active') =>
    M(([x, y, layer]) => {
      const d = window.__mnemosyne.app.doc;
      const l = layer === 'active' ? d.activeLayer : d.layers[layer];
      return Array.from(l.ctx.getImageData(x, y, 1, 1).data);
    }, [x, y, layer]);
  // Converts image coordinates to a point on screen.
  const screen = async (x, y) => {
    const box = await win.locator('#view-canvas').boundingBox();
    const v = await M(() => ({ ...window.__mnemosyne.view }));
    return { x: box.x + v.panX + x * v.zoom, y: box.y + v.panY + y * v.zoom };
  };
  const drag = async (from, to, { steps = 12, alt = false } = {}) => {
    const a = await screen(...from);
    const b = await screen(...to);
    if (alt) await win.keyboard.down('Alt');
    await win.mouse.move(a.x, a.y);
    await win.mouse.down();
    await win.mouse.move(b.x, b.y, { steps });
    await win.mouse.up();
    if (alt) await win.keyboard.up('Alt');
    await win.waitForTimeout(50);
  };
  const size = () => M(() => [window.__mnemosyne.app.doc.width, window.__mnemosyne.app.doc.height]);
  const undo = () => M(() => window.__mnemosyne.menu('edit.undo'));

  await M(() => window.__mnemosyne.newDocument({ width: 400, height: 300, background: 'white' }));
  await win.waitForTimeout(200);
  await win.click('#workspace', { position: { x: 5, y: 5 } });

  // Brush
  await win.keyboard.press('b');
  assert((await win.textContent('#options-tool')) === 'Brush Tool', 'B selects the brush');
  assert((await win.locator('#options-controls .opt').count()) === 3, 'brush shows size, hardness and opacity');
  await M(() => { const c = window.__mnemosyne.colors; c.fg = '#ff0000'; });
  await drag([50, 50], [150, 50]);
  let p = await px(100, 50);
  assert(p[0] > 240 && p[1] < 20 && p[2] < 20, `brush painted red (${p})`);
  assert((await px(100, 120))[1] === 255, 'brush left the rest white');
  await win.keyboard.press(']');
  assert((await win.locator('#options-controls .opt-value').first().textContent()) === '25px', '] makes the brush bigger');

  // Eraser
  await win.keyboard.press('e');
  await drag([200, 150], [300, 150]);
  p = await px(250, 150);
  assert(p[3] === 0, `eraser made pixels transparent (${p})`);

  // Eyedropper
  await win.keyboard.press('i');
  const a = await screen(100, 50);
  await win.mouse.click(a.x, a.y);
  assert((await M(() => window.__mnemosyne.colors.fg)) === '#ff0000', 'eyedropper picked red');
  const w = await screen(100, 200);
  await win.keyboard.down('Alt');
  await win.mouse.click(w.x, w.y);
  await win.keyboard.up('Alt');
  assert((await M(() => window.__mnemosyne.colors.bg)) === '#ffffff', 'Alt+click picks the background color');

  // Move (on a separate layer)
  await M(() => window.__mnemosyne.execute('add_layer', { name: 'Dot' }));
  await M(() => window.__mnemosyne.execute('draw_rectangle', { x: 10, y: 10, width: 10, height: 10, fill: 'blue' }));
  await win.keyboard.press('v');
  await drag([15, 15], [45, 35]);
  assert((await px(15, 15))[3] === 0 && (await px(45, 35))[2] === 255, 'move tool moved the layer by dragging');
  await win.keyboard.press('ArrowRight');
  assert((await px(47, 35))[2] === 255 && (await px(40, 30))[3] === 0, 'arrow key nudged the layer');

  // Crop
  await win.keyboard.press('c');
  await drag([20, 20], [220, 170]);
  assert((await win.locator('#options-controls .btn').count()) === 2, 'crop shows Cancel and Crop buttons');
  await win.keyboard.press('Enter');
  await win.waitForTimeout(100);
  assert(JSON.stringify(await size()) === '[200,150]', 'crop tool cropped to 200x150');
  assert((await win.textContent('#status-size')).includes('200 x 150'), 'status bar shows new size');
  await undo();
  assert(JSON.stringify(await size()) === '[400,300]', 'undo restores the size after crop');

  // Image Size dialog with keep proportions
  await M(() => window.__mnemosyne.menu('image.size'));
  await win.waitForSelector('#form-dialog[open]');
  await win.fill('#form-dialog-body input[type=number] >> nth=0', '200');
  assert((await win.inputValue('#form-dialog-body input[type=number] >> nth=1')) === '150', 'keep proportions fills in height');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(100);
  assert(JSON.stringify(await size()) === '[200,150]', 'Image Size resized to 200x150');
  p = await px(50, 25, 0);
  assert(p[0] > 200 && p[1] < 80, `resized image still shows the red stroke (${p})`);
  // Pressing Enter in a dialog presses OK, not Cancel
  await undo();
  await M(() => window.__mnemosyne.menu('image.size'));
  await win.waitForSelector('#form-dialog[open]');
  await win.fill('#form-dialog-body input[type=number] >> nth=0', '200');
  const sameOrder = await M(() => {
    const [cancel, ok] = document.querySelectorAll('#form-dialog .modal-actions button:not([hidden])');
    return cancel.value === 'cancel' && ok.value === 'ok' && cancel.getBoundingClientRect().x < ok.getBoundingClientRect().x;
  });
  assert(sameOrder, 'Tab reaches the dialog buttons in the order they appear (Cancel, then OK)');
  await win.press('#form-dialog-body input[type=number] >> nth=0', 'Enter');
  await win.waitForTimeout(100);
  assert(JSON.stringify(await size()) === '[200,150]', 'Enter in the Image Size dialog presses OK');

  // Canvas size, rotate, flip
  await M(() => window.__mnemosyne.execute('resize_canvas', { width: 300, height: 150, anchor: 'left' }));
  assert(JSON.stringify(await size()) === '[300,150]' && (await px(250, 75, 0))[3] === 0, 'Canvas Size added transparent space');
  await M(() => window.__mnemosyne.menu('image.rotate90'));
  assert(JSON.stringify(await size()) === '[150,300]', 'rotate 90 swaps width and height');
  await M(() => window.__mnemosyne.menu('image.flipH'));
  await undo();
  await undo();
  await undo();
  assert(JSON.stringify(await size()) === '[200,150]', 'undo walks back through canvas changes');

  // Adjustments with dialog preview
  await M(() => window.__mnemosyne.execute('select_layer', { layer_id: window.__mnemosyne.app.doc.layers[0].id }));
  const before = await px(150, 100);
  await M(() => window.__mnemosyne.menu('adjust.brightnessContrast'));
  await win.waitForSelector('#form-dialog[open]');
  await win.fill('#form-dialog-body input[type=number] >> nth=0', '-50');
  await win.waitForTimeout(100);
  assert(await M(() => Boolean(window.__mnemosyne.app.preview)), 'live preview is shown while the dialog is open');
  assert(JSON.stringify(await px(150, 100)) === JSON.stringify(before), 'preview does not change the layer yet');
  await win.click('#form-dialog-form button[value=cancel]');
  await win.waitForTimeout(50);
  assert(JSON.stringify(await px(150, 100)) === JSON.stringify(before) && !(await M(() => window.__mnemosyne.app.preview)), 'Cancel leaves the image unchanged');
  await M(() => window.__mnemosyne.menu('adjust.brightnessContrast'));
  await win.waitForSelector('#form-dialog[open]');
  await win.fill('#form-dialog-body input[type=number] >> nth=0', '-50');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(50);
  p = await px(150, 100);
  assert(p[0] < before[0], `Brightness/Contrast darkened the image (${before} -> ${p})`);
  await undo();

  await M(() => window.__mnemosyne.execute('adjust_hue_saturation', { hue: 120 }));
  p = await px(50, 25);
  assert(p[1] > 200 && p[0] < 80, `Hue +120 turned red into green (${p})`);
  await M(() => window.__mnemosyne.menu('adjust.desaturate'));
  p = await px(50, 25);
  assert(p[0] === p[1] && p[1] === p[2], `Desaturate made it grey (${p})`);
  await M(() => window.__mnemosyne.menu('adjust.invert'));
  p = await px(150, 100);
  assert(p[0] < 10, `Invert turned white to black (${p})`);

  // The AI can use every new tool
  const aiTools = await win.evaluate(async () => {
    const m = await import('./renderer/commands.js');
    return m.listCommands({ ai: true }).map((c) => c.name);
  });
  const wanted = ['brush_stroke', 'erase_stroke', 'sample_color', 'move_layer', 'crop_image', 'resize_image', 'resize_canvas', 'rotate_image', 'flip_image', 'adjust_brightness_contrast', 'adjust_hue_saturation', 'invert_colors', 'desaturate'];
  assert(wanted.every((n) => aiTools.includes(n)), `AI has all ${wanted.length} new tools (${aiTools.length} total)`);
  const sampled = await M(() => window.__mnemosyne.execute('sample_color', { x: 150, y: 100 }, { source: 'ai' }));
  assert(sampled.hex === '#000000', 'AI can sample colors: ' + sampled.hex);

  console.log('errors:', errors.length ? errors : 'none');
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await app.close();
  fs.rmSync(path.dirname(userData), { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

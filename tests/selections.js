// End-to-end test for v0.4: selections, filters, blend modes, layer commands
// and the clipboard.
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
  const X = (name, args = {}, source = 'user') => M(([n, a, s]) => window.__mnemosyne.execute(n, a, { source: s }), [name, args, source]);
  const px = (x, y, layer = 'active') =>
    M(([x, y, layer]) => {
      const d = window.__mnemosyne.app.doc;
      const l = layer === 'active' ? d.activeLayer : d.layers[layer];
      return Array.from(l.ctx.getImageData(x, y, 1, 1).data);
    }, [x, y, layer]);
  const screen = async (x, y) => {
    const box = await win.locator('#view-canvas').boundingBox();
    const v = await M(() => ({ ...window.__mnemosyne.view }));
    return { x: box.x + v.panX + x * v.zoom, y: box.y + v.panY + y * v.zoom };
  };
  const drag = async (from, to, { steps = 12, key = null } = {}) => {
    const a = await screen(...from);
    const b = await screen(...to);
    if (key) await win.keyboard.down(key);
    await win.mouse.move(a.x, a.y);
    await win.mouse.down();
    await win.mouse.move(b.x, b.y, { steps });
    await win.mouse.up();
    if (key) await win.keyboard.up(key);
    await win.waitForTimeout(50);
  };
  const sel = () => M(() => window.__mnemosyne.app.doc.selection && { ...window.__mnemosyne.app.doc.selection.bounds });
  const menu = (c) => M((c) => window.__mnemosyne.menu(c), c);
  const undo = () => menu('edit.undo');
  const layerCount = () => M(() => window.__mnemosyne.app.doc.layers.length);

  await M(() => window.__mnemosyne.newDocument({ width: 400, height: 300, background: 'white' }));
  await win.waitForTimeout(200);
  await win.click('#workspace', { position: { x: 5, y: 5 } });

  // ---------- Marquee ----------
  await win.keyboard.press('m');
  assert((await win.textContent('#options-tool')) === 'Marquee Tool', 'M selects the marquee');
  await drag([50, 50], [150, 120]);
  let s = await sel();
  assert(s && s.x === 50 && s.y === 50 && s.width === 100 && s.height === 70, `marquee selects a rectangle (${JSON.stringify(s)})`);
  await M(() => window.__mnemosyne.execute('fill_layer', { color: '#0000ff' }));
  assert((await px(100, 80))[2] === 255 && (await px(100, 80))[0] === 0, 'fill inside the selection is blue');
  assert((await px(200, 200))[0] === 255, 'fill stayed inside the selection');
  await undo();

  // Shift adds, Alt subtracts
  await drag([200, 50], [300, 120], { key: 'Shift' });
  s = await sel();
  assert(s.x === 50 && s.width === 250, `Shift+drag adds to the selection (${JSON.stringify(s)})`);
  await drag([40, 40], [160, 130], { key: 'Alt' });
  s = await sel();
  assert(s.x === 200 && s.width === 100, `Alt+drag subtracts (${JSON.stringify(s)})`);
  // Click deselects
  const c = await screen(10, 10);
  await win.mouse.click(c.x, c.y);
  await win.waitForTimeout(50);
  assert((await sel()) === null, 'a click without dragging deselects');
  await undo();
  assert((await sel()) !== null, 'Undo brings the selection back');

  // Ellipse
  await M(() => {
    const o = document.querySelector('#options-controls select');
    o.value = 'ellipse';
    o.dispatchEvent(new Event('change'));
  });
  await drag([100, 100], [200, 200]);
  await X('fill_layer', { color: '#00ff00' });
  assert((await px(150, 150))[1] === 255 && (await px(150, 150))[0] === 0, 'ellipse center filled');
  assert((await px(102, 102))[0] === 255, 'ellipse corner left white');
  await undo();

  // ---------- Select menu ----------
  await menu('select.all');
  s = await sel();
  assert(s.width === 400 && s.height === 300, 'Select > All');
  await menu('select.none');
  assert((await sel()) === null, 'Select > Deselect');
  await X('select_rectangle', { x: 0, y: 0, width: 200, height: 300 });
  await menu('select.inverse');
  s = await sel();
  assert(s.x === 200 && s.width === 200, `Select > Inverse (${JSON.stringify(s)})`);
  await X('feather_selection', { radius: 10 });
  await X('fill_layer', { color: '#000000' });
  const edge = await px(200, 150);
  const deep = await px(260, 150);
  assert(edge[0] > 40 && edge[0] < 220 && deep[0] < 5, `feathered fill fades at the edge (${edge[0]} at edge, ${deep[0]} inside)`);
  await undo();
  await undo();
  await X('deselect');

  // ---------- Lasso ----------
  await win.keyboard.press('l');
  const pts = [[60, 60], [160, 60], [160, 160], [60, 160], [60, 62]];
  const a = await screen(...pts[0]);
  await win.mouse.move(a.x, a.y);
  await win.mouse.down();
  for (const p of pts.slice(1)) {
    const b = await screen(...p);
    await win.mouse.move(b.x, b.y, { steps: 8 });
  }
  await win.mouse.up();
  s = await sel();
  assert(s && Math.abs(s.x - 60) <= 1 && Math.abs(s.width - 100) <= 2, `lasso selects the drawn area (${JSON.stringify(s)})`);
  await X('deselect');

  // ---------- Magic wand ----------
  await X('draw_rectangle', { x: 250, y: 50, width: 100, height: 100, fill: '#ff0000' });
  await win.keyboard.press('w');
  const r = await screen(300, 100);
  await win.mouse.click(r.x, r.y);
  await win.waitForTimeout(50);
  s = await sel();
  assert(s && s.x === 250 && s.y === 50 && s.width === 100 && s.height === 100, `magic wand selects the red square (${JSON.stringify(s)})`);
  const wand = await X('select_color', { x: 5, y: 5, tolerance: 10, contiguous: false }, 'ai');
  assert(wand.selected && wand.selected.width === 400, 'AI can use the magic wand (selects the white background)');

  // ---------- Layer via copy, move selection, merge ----------
  await X('select_rectangle', { x: 250, y: 50, width: 100, height: 100 });
  const n0 = await layerCount();
  await menu('layer.viaCopy');
  assert((await layerCount()) === n0 + 1, 'Layer via Copy adds a layer');
  assert((await px(300, 100))[0] === 255 && (await px(10, 10))[3] === 0, 'the new layer holds only the selected pixels');
  await X('select_rectangle', { x: 250, y: 50, width: 100, height: 100 });
  await X('move_layer', { dx: -200, dy: 0 });
  assert((await px(100, 100))[0] === 255 && (await px(300, 100))[3] === 0, 'Move moves the selected pixels');
  assert((await sel()).x === 50, 'the selection moves with them');
  await X('deselect');
  await menu('layer.mergeDown');
  assert((await layerCount()) === n0, 'Merge Down removes a layer');
  assert((await px(100, 100))[0] === 255 && (await px(100, 100))[1] === 0, 'merged pixels landed on the layer below');

  // Duplicate and arrange
  await menu('layer.duplicate');
  assert((await layerCount()) === n0 + 1, 'Duplicate Layer');
  const order1 = await M(() => window.__mnemosyne.app.doc.layers.map((l) => l.name));
  await menu('layer.down');
  const order2 = await M(() => window.__mnemosyne.app.doc.layers.map((l) => l.name));
  assert(order1.join() !== order2.join(), `Send Backward reorders layers (${order2})`);
  await undo();
  await undo();

  // ---------- Blend modes ----------
  const top = await X('add_layer', { name: 'Shade' });
  await X('fill_layer', { color: '#808080' });
  await M(() => {
    const b = document.getElementById('layer-blend');
    b.value = 'multiply';
    b.dispatchEvent(new Event('change'));
  });
  let mode = await M(() => window.__mnemosyne.app.doc.activeLayer.blendMode);
  assert(mode === 'multiply', 'blend mode menu sets Multiply');
  const flat = await M(() => {
    const c = window.__mnemosyne.app.doc.composite().canvas;
    return Array.from(c.getContext('2d').getImageData(10, 10, 1, 1).data);
  });
  assert(Math.abs(flat[0] - 128) < 3, `multiply grey over white gives grey (${flat})`);
  await M(() => {
    const o = document.getElementById('layer-opacity');
    o.value = '50';
    o.dispatchEvent(new Event('change'));
  });
  assert((await M(() => window.__mnemosyne.app.doc.activeLayer.opacity)) === 0.5, 'opacity box sets 50%');
  const info = await X('get_document_info', {}, 'ai');
  assert(info.layers[0].blend_mode === 'multiply', 'AI sees blend modes');
  await X('set_layer_blend_mode', { layer_id: top.layer_id, blend_mode: 'screen' }, 'ai');
  assert((await M(() => window.__mnemosyne.app.doc.activeLayer.blendMode)) === 'screen', 'AI can set blend modes');
  await X('delete_layer');

  // ---------- Filters ----------
  await X('add_layer', { name: 'Filters' });
  await X('draw_rectangle', { x: 100, y: 100, width: 100, height: 100, fill: '#000000' });
  await X('filter_gaussian_blur', { radius: 8 });
  let e1 = await px(100, 150);
  assert(e1[3] > 60 && e1[3] < 200, `Gaussian blur softens the edge (alpha ${e1[3]})`);
  assert((await px(150, 150))[3] === 255, 'Gaussian blur keeps the middle solid');
  await undo();
  await M(() => window.__mnemosyne.menu('filter.blur'));
  await win.waitForSelector('#form-dialog[open]');
  await win.waitForTimeout(100);
  assert((await M(() => Boolean(window.__mnemosyne.app.preview))), 'blur dialog shows a live preview');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(50);
  e1 = await px(100, 150);
  assert(e1[3] > 30 && e1[3] < 230, `Filter > Gaussian Blur dialog applies (alpha ${e1[3]})`);
  await undo();
  await X('select_rectangle', { x: 0, y: 0, width: 150, height: 300 });
  await X('filter_gaussian_blur', { radius: 8 });
  await X('deselect');
  assert((await px(200, 150))[3] === 0 && (await px(199, 150))[3] === 255, 'blur stays inside the selection');
  await undo();
  await undo();
  await undo();
  for (const [name, args] of [
    ['filter_motion_blur', { distance: 20, angle: 0 }],
    ['filter_sharpen', { amount: 150, radius: 2 }],
    ['filter_add_noise', { amount: 20 }],
    ['filter_pixelate', { cell_size: 16 }],
    ['filter_find_edges', {}],
    ['filter_emboss', {}],
    ['adjust_posterize', { levels: 3 }],
    ['adjust_threshold', { level: 100 }],
  ]) {
    let ok = true;
    try {
      await X(name, args, 'ai');
      await undo();
    } catch (err) {
      ok = String(err);
    }
    assert(ok === true, `${name} runs for the AI ${ok === true ? '' : ok}`);
  }
  await X('fill_layer', { color: '#ff0000' });
  await X('filter_pixelate', { cell_size: 16 });
  assert((await px(5, 5))[0] === 255, 'mosaic keeps flat colors');
  await X('adjust_threshold', { level: 128 });
  const p = await px(5, 5);
  assert(p[0] === 0 && p[1] === 0, `threshold turns dark red black (${p})`);
  await X('delete_layer');

  // ---------- Clipboard ----------
  await X('select_rectangle', { x: 250, y: 50, width: 100, height: 100 });
  const before = await layerCount();
  await menu('edit.copy');
  await win.waitForTimeout(150);
  await menu('edit.paste');
  await win.waitForTimeout(300);
  assert((await layerCount()) === before + 1, 'Copy + Paste makes a new layer');
  assert((await px(300, 100))[0] === 255 && (await px(10, 10))[3] === 0, 'pasted in the same place it was copied from');
  assert((await sel()) === null, 'paste clears the selection');

  // Delete key clears the selection area; without a selection it doesn't wipe the layer
  await X('select_rectangle', { x: 250, y: 50, width: 50, height: 100 });
  await win.click('#workspace', { position: { x: 5, y: 5 } });
  await win.keyboard.press('Delete');
  assert((await px(270, 100))[3] === 0 && (await px(320, 100))[3] === 255, 'Delete clears the selected area');
  await X('deselect');
  await win.keyboard.press('Delete');
  assert((await px(320, 100))[3] === 255, 'Delete with nothing selected leaves the layer alone');
  await menu('layer.flatten');
  assert((await layerCount()) === 1, 'Flatten Image leaves one layer');

  // ---------- Crop to selection, Ctrl+Z keeps working ----------
  await X('select_rectangle', { x: 10, y: 20, width: 120, height: 80 });
  await menu('select.crop');
  assert(JSON.stringify(await M(() => [window.__mnemosyne.app.doc.width, window.__mnemosyne.app.doc.height])) === '[120,80]', 'Crop to Selection');
  assert((await sel()) === null, 'cropping clears the selection');
  await undo();
  assert((await sel()) !== null && (await M(() => window.__mnemosyne.app.doc.width)) === 400, 'Undo restores size and selection');

  // The AI has all the v0.4 tools
  const aiTools = await M(async () => (await import('./renderer/commands.js')).listCommands({ ai: true }).map((c) => c.name));
  const wanted = ['select_all', 'deselect', 'invert_selection', 'select_rectangle', 'select_ellipse', 'select_polygon', 'select_color', 'feather_selection', 'crop_to_selection', 'duplicate_layer', 'layer_via_copy', 'merge_down', 'flatten_image', 'move_layer_in_stack', 'set_layer_blend_mode', 'filter_gaussian_blur', 'filter_sharpen'];
  assert(wanted.every((n) => aiTools.includes(n)), `AI has the v0.4 tools (${aiTools.length} total)`);

  console.log('errors:', errors.length ? errors : 'none');
  assert(errors.length === 0, 'no errors in the console');
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  await app.close();
  fs.rmSync(path.dirname(userData), { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});

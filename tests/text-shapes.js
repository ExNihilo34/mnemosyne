// End-to-end test for v0.5: editable text layers, the Type, Shape, Gradient
// and Paint Bucket tools, and .mnem project files.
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
  const flat = (x, y) => M(([x, y]) => Array.from(window.__mnemosyne.app.doc.composite().canvas.getContext('2d').getImageData(x, y, 1, 1).data), [x, y]);
  const screen = async (x, y) => {
    const box = await win.locator('#view-canvas').boundingBox();
    const v = await M(() => ({ ...window.__mnemosyne.view }));
    return { x: box.x + v.panX + x * v.zoom, y: box.y + v.panY + y * v.zoom };
  };
  const drag = async (from, to, { steps = 10, key = null } = {}) => {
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
  const click = async (x, y) => {
    const p = await screen(x, y);
    await win.mouse.click(p.x, p.y);
    await win.waitForTimeout(50);
  };
  const menu = (c) => M((c) => window.__mnemosyne.menu(c), c);
  const undo = () => menu('edit.undo');
  const layers = () => M(() => window.__mnemosyne.app.doc.layers.map((l) => ({ name: l.name, text: l.text && l.text.text, blend: l.blendMode })));
  // Darkest pixel in a rectangle of the flattened image (to find text).
  const darkest = (x, y, w, h) =>
    M(([x, y, w, h]) => {
      const d = window.__mnemosyne.app.doc.composite().canvas.getContext('2d').getImageData(x, y, w, h).data;
      let min = 255;
      for (let i = 0; i < d.length; i += 4) min = Math.min(min, d[i]);
      return min;
    }, [x, y, w, h]);

  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 500, height: 300, background: 'white' })));
  await win.waitForTimeout(200);
  await win.click('#workspace', { position: { x: 5, y: 5 } });

  // ---------- Type tool ----------
  await win.keyboard.press('t');
  assert((await win.textContent('#options-tool')) === 'Type Tool', 'T selects the Type tool');
  assert((await win.locator('#options-controls select').count()) === 2, 'Type tool shows font and align choices');
  await click(50, 60);
  assert((await win.locator('.text-editor').count()) === 1, 'clicking opens a text box');
  await win.keyboard.type('Hello');
  await win.keyboard.press('Enter');
  await win.keyboard.type('World');
  await win.keyboard.press('Control+Enter');
  await win.waitForTimeout(80);
  let ls = await layers();
  assert(ls.length === 2 && ls[1].text === 'Hello\nWorld', `Ctrl+Enter makes a text layer (${JSON.stringify(ls[1])})`);
  assert((await darkest(40, 20, 200, 130)) < 60, 'the words are drawn on the image');
  assert((await win.locator('.layer .badge').count()) === 1, 'the Layers panel marks it as text');

  // Edit it by clicking on it
  await click(70, 50);
  assert((await win.locator('.text-editor').inputValue()) === 'Hello\nWorld', 'clicking text reopens it for editing');
  await win.keyboard.press('Control+a');
  await win.keyboard.type('Hi');
  await win.keyboard.press('Control+Enter');
  await win.waitForTimeout(80);
  ls = await layers();
  assert(ls.length === 2 && ls[1].text === 'Hi', 'editing changes the words without adding a layer');
  await undo();
  assert((await layers())[1].text === 'Hello\nWorld', 'Undo brings back the old words');

  // Esc cancels
  await click(300, 200);
  await win.keyboard.type('nope');
  await win.keyboard.press('Escape');
  assert((await layers()).length === 2 && (await win.locator('.text-editor').count()) === 0, 'Esc cancels new text');

  // AI text tools
  const added = await X('add_text_layer', { text: 'SALE', x: 250, y: 150, size: 60, color: '#ff0000', align: 'center', bold: true }, 'ai');
  assert(added.box && added.box.width > 60 && Math.abs(added.box.x + added.box.width / 2 - 250) < 2, `AI add_text_layer returns a centered box (${JSON.stringify(added.box)})`);
  await X('edit_text_layer', { layer_id: added.layer_id, color: '#0000ff' }, 'ai');
  const info = await X('get_document_info', {}, 'ai');
  assert(info.layers[0].text && info.layers[0].text.words === 'SALE' && info.layers[0].text.color === '#0000ff', 'AI sees and edits text layers');
  // Painting on a text layer turns it into pixels; undo makes it text again
  await X('brush_stroke', { points: [[10, 10], [20, 20]], layer_id: added.layer_id });
  assert(!(await M(() => window.__mnemosyne.app.doc.activeLayer.text)), 'painting on text turns it into pixels');
  await undo();
  assert(Boolean(await M(() => window.__mnemosyne.app.doc.activeLayer.text)), 'Undo makes it editable text again');
  // Crop keeps text editable and moves it
  await X('crop_image', { x: 50, y: 0, width: 400, height: 300 });
  const t = await M(() => window.__mnemosyne.app.doc.activeLayer.text);
  assert(t && t.x === 200, `cropping keeps text editable and moves it (x ${t && t.x})`);
  await undo();

  // ---------- Shape tool ----------
  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 400, height: 300, background: 'white' })));
  await win.waitForTimeout(100);
  await M(() => Object.assign(window.__mnemosyne.colors, { fg: '#00aa00', bg: '#000000' }));
  await win.keyboard.press('u');
  assert((await win.textContent('#options-tool')) === 'Shape Tool', 'U selects the Shape tool');
  await drag([50, 50], [150, 120]);
  ls = await layers();
  assert(ls.length === 2 && ls[1].name.startsWith('Rectangle'), 'a shape goes on its own new layer');
  let p = await flat(100, 80);
  assert(p[1] === 170 && p[0] === 0, `rectangle filled with the foreground color (${p})`);
  await undo();
  assert((await layers()).length === 1, 'one Undo removes the shape and its layer');
  await M(() => {
    const s = document.querySelector('#options-controls select');
    s.value = 'ellipse';
    s.dispatchEvent(new Event('change'));
  });
  await drag([100, 100], [200, 160], { key: 'Shift' });
  p = await flat(150, 150);
  const corner = await flat(105, 105);
  assert(p[1] === 170 && corner[1] === 255 && corner[0] === 255, 'Shift draws a circle');
  await M(() => {
    const s = document.querySelector('#options-controls select');
    s.value = 'line';
    s.dispatchEvent(new Event('change'));
  });
  await drag([20, 250], [380, 250]);
  p = await flat(200, 250);
  assert(p[1] === 170, `line tool draws a line (${p})`);

  // ---------- Gradient tool ----------
  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 400, height: 300, background: 'white' })));
  await win.waitForTimeout(100);
  await M(() => Object.assign(window.__mnemosyne.colors, { fg: '#000000', bg: '#ffffff' }));
  await win.keyboard.press('g');
  await drag([0, 150], [400, 150]);
  const left = await px(5, 150);
  const mid = await px(200, 150);
  const right = await px(395, 150);
  assert(left[0] < 20 && right[0] > 235 && mid[0] > 100 && mid[0] < 160, `gradient tool goes from black to white (${left[0]}, ${mid[0]}, ${right[0]})`);

  // ---------- Paint bucket ----------
  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 400, height: 300, background: 'white' })));
  await win.waitForTimeout(100);
  await X('draw_rectangle', { x: 100, y: 100, width: 100, height: 100, stroke: '#000000', stroke_width: 6 });
  await M(() => (window.__mnemosyne.colors.fg = '#ff0000'));
  await win.keyboard.press('k');
  assert((await win.textContent('#options-tool')) === 'Paint Bucket Tool', 'K selects the Paint Bucket');
  await click(150, 150);
  p = await px(150, 150);
  const outside = await px(20, 20);
  assert(p[0] === 255 && p[1] === 0 && outside[1] === 255, 'bucket fills inside the box only');
  await X('fill_area', { x: 20, y: 20, color: '#0000ff' }, 'ai');
  assert((await px(20, 20))[2] === 255 && (await px(150, 150))[0] === 255, 'AI fill_area fills the outside only');

  // ---------- Project files ----------
  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 320, height: 200, background: 'white' })));
  await win.waitForTimeout(100);
  await X('add_layer', { name: 'Shade' });
  await X('fill_layer', { color: '#808080' });
  await X('set_layer_blend_mode', { layer_id: (await X('get_document_info')).active_layer_id, blend_mode: 'multiply' });
  await X('set_layer_opacity', { layer_id: (await X('get_document_info')).active_layer_id, opacity: 0.5 });
  await X('add_text_layer', { text: 'Title', x: 20, y: 20, size: 40 });
  const json = await M(() => window.__mnemosyne.toProject(window.__mnemosyne.app.doc));
  const file = path.join(os.tmpdir(), 'mnemosyne-test.mnem');
  fs.writeFileSync(file, json);
  const before = await flat(200, 150);
  await M(() => (window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false), window.__mnemosyne.newDocument({ width: 50, height: 50 })));
  const ok = await M(([j, f]) => window.__mnemosyne.loadProject(j, 'mnemosyne-test.mnem', f), [fs.readFileSync(file, 'utf8'), file]);
  assert(ok, 'project file opens');
  ls = await layers();
  assert(ls.length === 3 && ls[1].name === 'Shade' && ls[1].blend === 'multiply' && ls[2].text === 'Title', `layers, blend modes and text survive (${JSON.stringify(ls)})`);
  assert((await M(() => window.__mnemosyne.app.doc.layers[1].opacity)) === 0.5, 'opacity survives');
  assert(JSON.stringify(await flat(200, 150)) === JSON.stringify(before), 'the image looks the same after reopening');
  const bad = await M(() => window.__mnemosyne.loadProject('{"hello":1}', 'bad.mnem'));
  assert(bad === false && (await win.textContent('#status-left')).includes("isn't a Mnemosyne project"), 'a bad project file gives a clear message');
  const main = await app.evaluate(async (_e, f) => {
    const files = require(require('path').join(process.cwd(), 'src/main/files.js'));
    return { format: files.formatFor(f), read: Boolean(files.readImage(f).project) };
  }, file).catch(() => null);
  assert(!main || (main.format === 'mnem' && main.read), 'the main process reads .mnem files');
  fs.unlinkSync(file);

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

const { _electron: electron } = require('playwright');
const fs = require('fs');
// End-to-end test: launches Mnemosyne, exercises files, layers, undo, zoom,
// and the AI Assistant against fake Claude and local servers (no real AI calls).
// Run with:  npm test   (on Linux servers without a screen: xvfb-run npm test)
const path = require('path');
const os = require('os');
const { fork } = require('child_process');
const root = path.resolve(__dirname, '..');
const S = fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-test-'));
// Its own settings folder, so `npm test` never touches the real Mnemosyne
// settings (saved API key, AI settings, recent files).
const userData = path.join(S, 'profile');
process.env.MOCK_PORT = process.env.MOCK_PORT || '47811';
process.env.MOCK_LOG = path.join(S, 'mock.log');
const mock = fork(path.join(__dirname, 'mock-ai-server.js'), { env: process.env, stdio: 'ignore' });
const assert = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) process.exitCode = 1; };
(async () => {
  await new Promise((r) => setTimeout(r, 500)); // let the fake server start
  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron'),
    env: { ...process.env, ANTHROPIC_BASE_URL: 'http://127.0.0.1:47811' } });
  const win = await app.firstWindow();
  const errors = [];
  win.on('console', m => { if (m.type()==='error') errors.push(m.text()); });
  win.on('pageerror', e => errors.push('pageerror: '+e.message));
  await win.waitForTimeout(800);

  // New document via dialog
  await win.click('#welcome-new');
  await win.selectOption('#new-preset', '1280x720');
  await win.fill('#new-width', '800'); await win.fill('#new-height', '600');
  await win.click('#new-form button.primary');
  await win.waitForTimeout(300);
  let info = await win.evaluate(() => window.__mnemosyne.app.doc.describe());
  assert(info.width === 800 && info.height === 600 && info.layers.length === 1, 'new 800x600 document with Background layer');
  assert(!(await win.isVisible('#welcome')), 'welcome hidden');
  assert((await win.textContent('#status-size')).includes('800 x 600'), 'status shows size');

  // Commands + undo/redo
  const px = (x, y, id) => win.evaluate(([x,y,id]) => { const d = window.__mnemosyne.app.doc; const l = id ? d.getLayer(id) : d.activeLayer; return Array.from(l.ctx.getImageData(x,y,1,1).data); }, [x,y,id]);
  await win.evaluate(() => window.__mnemosyne.execute('add_layer', { name: 'Shapes' }));
  await win.evaluate(() => window.__mnemosyne.execute('draw_rectangle', { x: 100, y: 100, width: 200, height: 100, fill: 'red' }));
  assert(JSON.stringify(await px(150,150)) === '[255,0,0,255]', 'rectangle painted red');
  await win.evaluate(() => window.__mnemosyne.menu('edit.undo')); await win.waitForTimeout(100);
  assert((await px(150,150))[3] === 0, 'Ctrl+Z undid rectangle');
  await win.evaluate(() => window.__mnemosyne.menu('edit.redo')); await win.waitForTimeout(100);
  assert(JSON.stringify(await px(150,150)) === '[255,0,0,255]', 'Ctrl+Shift+Z redid rectangle');
  const err = await win.evaluate(() => { try { window.__mnemosyne.execute('draw_ellipse', { center_x: 1, center_y: 1, radius_x: 5, radius_y: 5, fill: 'nope' }); return 'no error'; } catch (e) { return e.message; } });
  assert(err.includes('not a color'), 'bad color rejected: ' + err);
  const err2 = await win.evaluate(() => { try { window.__mnemosyne.execute('draw_rectangle', { x: 1 }); return 'no error'; } catch (e) { return e.message; } });
  assert(err2.includes('missing required'), 'missing params rejected: ' + err2);
  for (const [name, args] of [
    ['draw_line', { points: [[10,10],[100,50],[200,10]], color: 'blue', width: 6, smooth: true }],
    ['draw_path', { d: 'M 300 300 C 350 250, 400 250, 450 300 Z', fill: 'purple' }],
    ['draw_gradient', { type: 'radial', start: [600,100], end: [700,100], stops: [{offset:0,color:'white'},{offset:1,color:'rgba(255,255,255,0)'}] }],
    ['draw_text', { text: 'Hello', x: 50, y: 550, size: 40, color: '#fff', bold: true, outline: 'black' }],
    ['fill_layer', { color: 'rgba(0,0,0,0.1)' }], ['clear_layer', {}],
    ['set_layer_opacity', { layer_id: info.layers[0].id, opacity: 0.5 }],
  ]) {
    const r = await win.evaluate(([n,a]) => { try { window.__mnemosyne.execute(n, a); return 'ok'; } catch (e) { return e.message; } }, [name, args]);
    assert(r === 'ok', `${name} runs`);
  }
  // Layers panel
  assert(await win.locator('#layer-list .layer').count() === 2, 'layers panel shows 2 layers');
  await win.click('#layer-add'); await win.waitForTimeout(100);
  assert(await win.locator('#layer-list .layer').count() === 3, 'add layer button works');
  await win.click('#layer-delete'); await win.waitForTimeout(100);
  assert(await win.locator('#layer-list .layer').count() === 2, 'delete layer button works');
  await win.locator('#layer-list .layer .eye').first().click(); await win.waitForTimeout(100);
  assert(await win.evaluate(() => window.__mnemosyne.app.doc.activeLayer.visible === false || window.__mnemosyne.app.doc.layers.some(l => !l.visible)), 'eye toggles visibility');
  await win.evaluate(() => window.__mnemosyne.menu('edit.undo')); await win.waitForTimeout(100);

  // Zoom
  const z0 = await win.textContent('#status-zoom');
  await win.evaluate(() => window.__mnemosyne.menu('view.zoomIn'));
  const z1 = await win.textContent('#status-zoom');
  await win.evaluate(() => window.__mnemosyne.menu('view.actual'));
  const z2 = await win.textContent('#status-zoom');
  assert(z0 !== z1 && z2 === '100%', `zoom works (${z0} -> ${z1} -> ${z2})`);
  await win.evaluate(() => window.__mnemosyne.menu('view.fit'));

  // Tool keys
  await win.click('#workspace'); await win.keyboard.press('h');
  assert((await win.textContent('#options-tool')) === 'Hand Tool', 'H selects hand tool');
  await win.keyboard.press('v');

  // Save to PNG + JPEG (bypass dialog by stubbing it in main)
  for (const ext of ['png', 'jpg']) {
    const out = `${S}/out.${ext}`;
    try { fs.unlinkSync(out); } catch {}
    await app.evaluate(({ dialog }, out) => { dialog.showSaveDialog = async () => ({ canceled: false, filePath: out }); }, out);
    await win.evaluate(() => window.__mnemosyne.menu('file.saveAs'));
    // Saving happens in the background: wait for the file (slow machines need longer).
    for (let i = 0; i < 100 && !(fs.existsSync(out) && fs.statSync(out).size > 0); i++) await win.waitForTimeout(100);
    await win.waitForTimeout(300);
    const buf = fs.existsSync(out) ? fs.readFileSync(out) : Buffer.alloc(0);
    const ok = ext === 'png' ? buf.slice(1,4).toString() === 'PNG' : buf[0] === 0xff && buf[1] === 0xd8;
    assert(ok, `saved valid ${ext.toUpperCase()} (${buf.length} bytes)`);
  }
  assert(!(await win.title()).startsWith('*'), 'title shows saved state: ' + await win.title());
  // Writing to a path that wasn't chosen is refused
  const sneaky = await win.evaluate(() => window.mnemosyne.files.write('/tmp/evil.png', 'data:image/png;base64,AAAA'));
  assert(sneaky && sneaky.error, 'refuses writing to unchosen path');

  // Open PNG
  await app.evaluate(({ dialog }, p) => { dialog.showOpenDialog = async () => ({ canceled: false, filePaths: [p] }); }, `${S}/out.png`);
  await win.evaluate(() => window.__mnemosyne.menu('file.open'));
  await win.waitForTimeout(600);
  info = await win.evaluate(() => window.__mnemosyne.app.doc.describe());
  assert(info.name === 'out.png' && info.width === 800 && info.layers.length === 1, 'opened saved PNG as one layer');

  // Undo while typing in the AI box undoes the typing, not the image
  const layersBefore = await win.evaluate(() => window.__mnemosyne.app.doc.layers.length);
  await win.click('#ai-input'); await win.keyboard.type('abc');
  await win.evaluate(() => window.__mnemosyne.menu('edit.undo'));
  assert((await win.evaluate(() => window.__mnemosyne.app.doc.layers.length)) === layersBefore, 'undo in text box leaves image alone');
  await win.fill('#ai-input', '');
  // Edit > Paste from the menu pastes text into the text box
  await app.evaluate(({ clipboard }) => clipboard.writeText('pasted from the menu'));
  await win.click('#ai-input');
  await win.evaluate(() => window.__mnemosyne.menu('edit.paste'));
  await win.waitForTimeout(200);
  assert((await win.inputValue('#ai-input')) === 'pasted from the menu', 'Edit > Paste works in a text box');
  assert((await win.evaluate(() => window.__mnemosyne.app.doc.layers.length)) === layersBefore, 'pasting text leaves the image alone');
  await win.fill('#ai-input', '');

  // ---------- AI: Claude (mock) ----------
  await win.evaluate(() => window.mnemosyne.settings.setApiKey('sk-ant-test-key'));
  await win.evaluate(() => window.mnemosyne.settings.set({ aiProvider: 'claude', claudeModel: 'claude-opus-5-5', claudeEffort: 'medium', sendCanvasImage: true }));
  await win.fill('#ai-input', 'draw a sunset over the sea');
  await win.keyboard.press('Enter');
  await win.waitForSelector('#ai-send:not([hidden])', { timeout: 20000 });
  await win.waitForTimeout(300);
  const chat = await win.locator('#ai-log .msg').allTextContents();
  console.log('   chat:', JSON.stringify(chat));
  info = await win.evaluate(() => window.__mnemosyne.app.doc.describe());
  assert(info.layers.length === 2 && info.layers[0].name.startsWith('AI: draw a sunset'), 'AI drew on its own new layer: ' + info.layers[0].name);
  const sun = await px(400, 420, info.layers[0].id);
  assert(sun[0] === 255 && sun[1] === 215 && sun[3] === 255, 'sun (gold ellipse) drawn: ' + sun);
  assert(chat.some(t => t.includes('Rectangle: "fill" is not a color')), 'bad AI color reported as failed step');
  assert(chat.at(-1).includes('I drew a sunset'), 'final AI reply shown');
  const mlog = JSON.parse(fs.readFileSync(`${S}/mock.log`, 'utf8')).filter(r => r.url.startsWith('/v1/messages'));
  const first = mlog[0];
  assert(first.body.model === 'claude-opus-5-5' && first.body.fallbacks === 'default' && first.body.output_config.effort === 'medium', 'request has model, fallbacks, effort');
  assert((first.headers['anthropic-beta'] || '').includes('server-side-fallback-2026-07-01'), 'fallback beta header sent');
  assert((first.headers['authorization'] === 'Bearer sk-ant-test-key' || first.headers['x-api-key'] === 'sk-ant-test-key'), 'API key sent from main process');
  assert(first.body.messages[0].content[0].type === 'image', 'canvas image attached to request');
  // Pictures go as JPEG (far smaller than PNG), so long chats stay small enough to send
  const isJpeg = (img) => img.source.media_type === 'image/jpeg' && Buffer.from(img.source.data, 'base64').subarray(0, 2).toString('hex') === 'ffd8';
  assert(isJpeg(first.body.messages[0].content[0]), 'canvas image is sent as a JPEG');
  assert(first.body.cache_control && first.body.cache_control.type === 'ephemeral', 'request asks Claude to cache the chat');
  assert(/checkerboard/.test(first.body.system), 'Claude is told see-through areas show as a checkerboard in its pictures');
  assert(first.body.tools.length >= 14 && !JSON.stringify(first.body.tools).includes('"format"'), `tools sent (${first.body.tools.length}), no custom "format" keys`);
  const second = mlog[1].body.messages;
  const results = second.at(-1).content;
  assert(second.at(-2).content[0].type === 'thinking', 'assistant content (incl. thinking) echoed back unchanged');
  assert(results.length === 3 && results[2].content[0].type === 'image', 'tool results returned, view_canvas returns image');
  assert(isJpeg(results[2].content[0]), 'view_canvas image is sent as a JPEG');
  assert(mlog[2].body.messages.at(-1).content[0].is_error === true, 'failed tool marked is_error');
  // One undo removes the whole AI request
  await win.evaluate(() => window.__mnemosyne.menu('edit.undo')); await win.waitForTimeout(150);
  info = await win.evaluate(() => window.__mnemosyne.app.doc.describe());
  assert(info.layers.length === 1, 'single Ctrl+Z undoes the whole AI request');
  await win.evaluate(() => window.__mnemosyne.menu('edit.redo')); await win.waitForTimeout(150);
  assert((await win.evaluate(() => window.__mnemosyne.app.doc.layers.length)) === 2, 'redo restores AI drawing');
  // A chat too big for Claude to accept (HTTP 413) says how to carry on
  await win.fill('#ai-input', 'pretend this chat is too big');
  await win.keyboard.press('Enter');
  await win.waitForSelector('#ai-send:not([hidden])', { timeout: 20000 });
  const tooBig = (await win.locator('#ai-log .msg').allTextContents()).at(-1);
  assert(tooBig.includes('grown too big') && tooBig.includes('New AI Chat'), 'a chat too big to send says to start a new chat: ' + tooBig);

  // ---------- AI: Local (mock) ----------
  await win.evaluate(() => window.mnemosyne.settings.set({ aiProvider: 'local', localBaseUrl: 'http://127.0.0.1:47811/v1', localModel: '' }));
  const models = await win.evaluate(() => window.mnemosyne.ai.localModels('http://127.0.0.1:47811/v1'));
  assert(models.ok && models.models.includes('mock-model'), 'Find models lists local models');
  await win.evaluate(() => window.mnemosyne.settings.set({ localModel: 'mock-model' }));
  await win.selectOption('#ai-provider', 'local');
  await win.fill('#ai-input', 'add a green box');
  await win.keyboard.press('Enter');
  await win.waitForSelector('#ai-send:not([hidden])', { timeout: 20000 });
  await win.waitForTimeout(300);
  const chat2 = await win.locator('#ai-log .msg').allTextContents();
  console.log('   chat:', JSON.stringify(chat2.slice(-4)));
  info = await win.evaluate(() => window.__mnemosyne.app.doc.describe());
  const box = await px(50, 30, info.layers[0].id);
  assert(box[1] === 128 && box[3] === 255, 'local model drew green box (string number accepted): ' + box);
  assert(chat2.at(-1).includes('Added a green box'), 'local final reply shown');
  const llog = JSON.parse(fs.readFileSync(`${S}/mock.log`, 'utf8')).filter(r => r.url === '/v1/chat/completions');
  const toolMsgs = llog[1].body.messages.filter(m => m.role === 'tool');
  assert(toolMsgs.length === 3 && toolMsgs[2].content.includes('not valid JSON'), 'bad JSON from local model handled');
  assert(llog[0].body.tools[0].type === 'function', 'local request uses function tools');
  const localSystem = llog[0].body.messages[0];
  assert(localSystem.role === 'system' && !/checkerboard|pictures of the image you are sent/.test(localSystem.content), 'local models (which get no pictures) are not told about pictures they are sent');

  // Unreachable local server gives a friendly error
  await win.evaluate(() => window.mnemosyne.settings.set({ localBaseUrl: 'http://127.0.0.1:9/v1' }));
  await win.fill('#ai-input', 'hello');
  await win.keyboard.press('Enter');
  await win.waitForSelector('#ai-send:not([hidden])', { timeout: 20000 });
  const lastMsg = (await win.locator('#ai-log .msg').allTextContents()).at(-1);
  assert(lastMsg.includes("Couldn't reach the local AI server"), 'friendly error when local server is off');

  await win.evaluate(() => window.mnemosyne.settings.set({ aiProvider: 'claude', localBaseUrl: 'http://localhost:11434/v1', localModel: '' }));
  await win.evaluate(() => window.mnemosyne.settings.setApiKey(''));
  // Pressing Enter after pasting the key in AI Settings saves it (it used to press Cancel)
  await win.evaluate(() => window.__mnemosyne.menu('ai.settings'));
  await win.waitForSelector('#ai-settings-dialog[open]');
  await win.fill('#set-key', 'sk-ant-enter-key');
  await win.press('#set-key', 'Enter');
  let savedByEnter = false;
  for (let i = 0; i < 20 && !savedByEnter; i++) {
    await win.waitForTimeout(100);
    savedByEnter = (await win.evaluate(() => window.mnemosyne.settings.get())).hasApiKey;
  }
  assert(savedByEnter, 'Enter in AI Settings saves the key');
  await win.evaluate(() => window.mnemosyne.settings.setApiKey(''));

  // The AI's JPEG pictures (sent with each request and by view_canvas) show
  // see-through areas as a grey and white checkerboard, as on screen, so Claude
  // can tell a cut-out from white. Blend modes mix with the layers, not a background.
  await win.evaluate(() => { window.__mnemosyne.app.doc.dirty = false; });
  const aiPicture = () => win.evaluate(async () => {
    const shot = (await import('./renderer/ai-agent.js')).snapshot('image/jpeg');
    const img = new Image();
    img.src = `data:${shot.mediaType};base64,${shot.base64}`;
    await img.decode();
    const c = document.createElement('canvas');
    c.width = img.width; c.height = img.height;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0);
    const at = (x, y) => Array.from(g.getImageData(x, y, 1, 1).data.slice(0, 3));
    return { type: shot.mediaType, grey: at(8, 8), white: at(24, 8), painted: at(40, 40) };
  });
  await win.evaluate(() => window.__mnemosyne.newDocument({ width: 64, height: 64, background: 'transparent' }));
  await win.evaluate(() => window.__mnemosyne.execute('draw_rectangle', { x: 32, y: 32, width: 32, height: 32, fill: '#ffffff' }));
  const cutOut = await aiPicture();
  const near = (p, v) => p.every((c) => Math.abs(c - v) <= 12);
  assert(cutOut.type === 'image/jpeg' && near(cutOut.grey, 214) && near(cutOut.white, 255), `a see-through area shows as a grey and white checkerboard in the AI's picture (${cutOut.grey} / ${cutOut.white})`);
  assert(near(cutOut.painted, 255), `white paint over the checkerboard stays white (${cutOut.painted})`);
  await win.evaluate(() => { window.__mnemosyne.app.doc.dirty = false; });
  await win.evaluate(() => window.__mnemosyne.newDocument({ width: 64, height: 64, background: '#ff0000' }));
  await win.evaluate(() => window.__mnemosyne.execute('set_layer_blend_mode', { layer_id: window.__mnemosyne.app.doc.layers[0].id, blend_mode: 'difference' }));
  const blended = (await aiPicture()).grey;
  assert(blended[0] > 230 && blended[1] < 30 && blended[2] < 30, `a bottom layer in Difference mode looks as on screen in the AI's picture, not inverted (${blended})`);
  console.log('errors:', errors.length ? errors : 'none');
  await win.evaluate(() => { window.__mnemosyne.app.doc.dirty = false; });
  await app.close();
  mock.kill();
  fs.rmSync(S, { recursive: true, force: true });
  console.log(process.exitCode ? 'SOME TESTS FAILED' : 'ALL TESTS PASSED');
})().catch(e => { console.error(e); mock.kill(); process.exit(1); });

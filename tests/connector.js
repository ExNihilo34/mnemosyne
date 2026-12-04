// End-to-end test for v0.6: the Claude desktop app connector (MCP bridge),
// image generation (with a fake Stable Diffusion server), Remove Background,
// Select Subject, Auto Tone and new_document.
// Run with:  npm test   (on Linux servers without a screen: xvfb-run npm test)
const { _electron: electron } = require('playwright');
const { spawn } = require('child_process');
const http = require('http');
const fs = require('fs');
const path = require('path');
const os = require('os');
const root = path.resolve(__dirname, '..');
// Each run gets its own settings folder, so `npm test` never touches the real
// Mnemosyne settings (saved API key, AI settings, recent files).
const userData = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'mnemosyne-profile-')), 'profile');
const assert = (c, m) => {
  console.log((c ? 'PASS ' : 'FAIL ') + m);
  if (!c) process.exitCode = 1;
};

// A pretend Stable Diffusion server that always paints a red square.
function fakeGenerator(png) {
  const calls = [];
  const server = http.createServer((req, res) => {
    let body = '';
    req.on('data', (c) => (body += c));
    req.on('end', () => {
      calls.push({ url: req.url, body: body ? JSON.parse(body) : null });
      res.writeHead(200, { 'Content-Type': 'application/json' });
      if (req.url === '/sdapi/v1/sd-models') return res.end(JSON.stringify([{ model_name: 'fake-xl' }]));
      if (req.url === '/sdapi/v1/txt2img') return res.end(JSON.stringify({ images: [png] }));
      res.writeHead(404);
      res.end('{}');
    });
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve({ server, calls, url: `http://127.0.0.1:${server.address().port}` })));
}

// Talks MCP to the bridge the way the Claude app does.
function startBridge(infoFile, extraArgs = []) {
  const child = spawn(process.execPath, [path.join(root, 'src', 'mcp-bridge.js'), '--info', infoFile, ...extraArgs], { stdio: ['pipe', 'pipe', 'pipe'] });
  let buf = '';
  const waiting = new Map();
  child.stdout.on('data', (d) => {
    buf += d;
    let i;
    while ((i = buf.indexOf('\n')) >= 0) {
      const line = buf.slice(0, i);
      buf = buf.slice(i + 1);
      const msg = JSON.parse(line);
      const w = waiting.get(msg.id);
      if (w) {
        waiting.delete(msg.id);
        w(msg);
      }
    }
  });
  let id = 0;
  const request = (method, params) =>
    new Promise((resolve) => {
      const n = ++id;
      waiting.set(n, resolve);
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: n, method, params }) + '\n');
    });
  const notify = (method) => child.stdin.write(JSON.stringify({ jsonrpc: '2.0', method }) + '\n');
  return { child, request, notify };
}

(async () => {
  const app = await electron.launch({ args: ['--no-sandbox', `--user-data-dir=${userData}`, root], executablePath: require('electron') });
  const win = await app.firstWindow();
  const errors = [];
  win.on('console', (m) => m.type() === 'error' && errors.push(m.text()));
  win.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  await win.waitForTimeout(800);

  const M = (fn, arg) => win.evaluate(fn, arg);
  const X = (name, args = {}, source = 'user') => M(([n, a, s]) => window.__mnemosyne.execute(n, a, { source: s }), [name, args, source]);
  const px = (x, y) => M(([x, y]) => Array.from(window.__mnemosyne.app.doc.activeLayer.ctx.getImageData(x, y, 1, 1).data), [x, y]);
  const fresh = (w, h, bg = 'white') => M(([w, h, bg]) => ((window.__mnemosyne.app.doc && (window.__mnemosyne.app.doc.dirty = false)), window.__mnemosyne.newDocument({ width: w, height: h, background: bg })), [w, h, bg]);
  const original = await M(() => window.mnemosyne.settings.get());

  // ---------- Remove Background / Select Subject ----------
  await fresh(300, 200);
  await X('draw_ellipse', { center_x: 150, center_y: 100, radius_x: 50, radius_y: 50, fill: '#cc2222', layer_id: await M(() => window.__mnemosyne.app.doc.activeLayerId) });
  const sub = await X('select_subject', {}, 'ai');
  assert(sub.selected && Math.abs(sub.selected.x - 100) <= 2 && Math.abs(sub.selected.width - 100) <= 3, `Select Subject finds the circle (${JSON.stringify(sub.selected)})`);
  await X('deselect');
  const rb = await X('remove_background', {}, 'ai');
  assert((await px(5, 5))[3] === 0 && (await px(150, 100))[3] === 255, `Remove Background clears the white and keeps the circle (removed ${rb.removed_percent}%)`);
  await M(() => window.__mnemosyne.menu('edit.undo'));
  assert((await px(5, 5))[3] === 255, 'Undo brings the background back');
  await M(() => window.__mnemosyne.menu('image.removeBackground'));
  await win.waitForSelector('#form-dialog[open]');
  await win.waitForTimeout(100);
  assert(await M(() => Boolean(window.__mnemosyne.app.preview)), 'Remove Background dialog previews');
  await win.click('#form-dialog-ok');
  await win.waitForTimeout(50);
  assert((await px(5, 5))[3] === 0, 'Image > Remove Background works from the menu');

  // ---------- Auto Tone ----------
  await fresh(256, 10);
  await X('draw_gradient', { type: 'linear', start: [0, 0], end: [256, 0], stops: [{ offset: 0, color: '#606060' }, { offset: 1, color: '#a0a0a0' }] });
  await M(() => window.__mnemosyne.menu('image.autoTone'));
  const lo = await px(1, 5);
  const hi = await px(254, 5);
  assert(lo[0] < 15 && hi[0] > 240, `Auto Tone stretches a dull gradient (${lo[0]} to ${hi[0]})`);

  // ---------- Image generation ----------
  const png = await M(() => {
    const c = document.createElement('canvas');
    c.width = c.height = 64;
    const g = c.getContext('2d');
    g.fillStyle = '#ff0000';
    g.fillRect(0, 0, 64, 64);
    return c.toDataURL('image/png').split(',')[1];
  });
  const gen = await fakeGenerator(png);
  await M((url) => window.mnemosyne.settings.set({ imageGenUrl: url }), gen.url);
  const test = await M((url) => window.mnemosyne.imageGen.test(url), gen.url);
  assert(test.ok && test.models[0] === 'fake-xl', 'AI Settings > Test finds the generator');
  await fresh(400, 300);
  const g1 = await X('generate_image', { prompt: 'a red square', steps: 12 }, 'ai');
  const req = gen.calls.find((c) => c.url === '/sdapi/v1/txt2img');
  assert(req && req.body.prompt === 'a red square' && req.body.steps === 12 && req.body.width % 8 === 0, `generate_image sends the prompt (${req && req.body.width}x${req && req.body.height})`);
  assert(g1.layer_id && (await px(200, 150))[0] === 255 && (await px(200, 150))[1] === 0, 'the picture lands on a new layer, filling the image');
  const g2 = await X('generate_image', { prompt: 'small', x: 10, y: 10, width: 50, height: 50 }, 'ai');
  assert((await px(30, 30))[0] === 255 && (await px(100, 100))[3] === 0, 'generate_image can fill just an area');
  gen.server.close();
  await M(() => window.mnemosyne.settings.set({ imageGenUrl: 'http://127.0.0.1:9' }));
  let msg = '';
  try {
    await X('generate_image', { prompt: 'x' }, 'ai');
  } catch (e) {
    msg = String(e);
  }
  assert(/No image generator answered/.test(msg), 'a missing generator gives a clear message');
  // Stop cancels a picture that is still being made (here: a server that never answers)
  const hang = http.createServer(() => {});
  await new Promise((r) => hang.listen(0, '127.0.0.1', r));
  await M((url) => window.mnemosyne.settings.set({ imageGenUrl: url }), `http://127.0.0.1:${hang.address().port}`);
  // AI Settings > Test gives up after a few seconds (checked below, while Stop is tested)
  const testSlow = M((url) => window.mnemosyne.imageGen.test(url), `http://127.0.0.1:${hang.address().port}`);
  const slow = X('generate_image', { prompt: 'x' }, 'ai').then(() => '', (e) => String(e));
  await win.waitForTimeout(500);
  await M(async () => (await import('./renderer/smart-tools.js')).cancelGenerate());
  msg = await Promise.race([slow, new Promise((r) => setTimeout(() => r('still waiting'), 5000))]);
  assert(/Stopped/.test(msg), `Stop cancels image generation (${msg})`);
  const tested = await testSlow;
  assert(!tested.ok && /didn't answer in time/.test(tested.error) && !/10 minutes/.test(tested.error), `AI Settings > Test explains a server that doesn't answer (${tested.error})`);
  hang.closeAllConnections();
  hang.close();

  // ---------- new_document ----------
  await M(() => (window.__mnemosyne.app.doc.dirty = true));
  msg = '';
  try {
    await X('new_document', { width: 100, height: 100 }, 'ai');
  } catch (e) {
    msg = String(e);
  }
  assert(/unsaved changes/.test(msg), 'new_document never throws away unsaved work');
  await M(() => (window.__mnemosyne.app.doc.dirty = false));
  const nd = await X('new_document', { width: 120, height: 80 }, 'ai');
  assert(nd.width === 120 && nd.height === 80, 'new_document starts a new image');

  // ---------- Claude app connector ----------
  const st = await M(() => window.mnemosyne.connector.setEnabled(true));
  assert(st.running && fs.existsSync(st.infoFile), 'turning the connector on starts it');
  // It also saves its tool list for the bridge, so the list stays right after an update.
  const toolsFile = path.join(path.dirname(st.infoFile), 'connector-tools.json');
  let savedOnStart = null;
  for (let i = 0; i < 20 && !savedOnStart; i++) {
    await win.waitForTimeout(100);
    try {
      savedOnStart = JSON.parse(fs.readFileSync(toolsFile, 'utf8'));
    } catch {}
  }
  assert(Array.isArray(savedOnStart) && savedOnStart.some((t) => t.name === 'draw_rectangle'), 'turning the connector on saves its tool list for the Claude app');
  const snippet = JSON.parse(await M(() => window.mnemosyne.connector.snippet()));
  const entry = snippet.mcpServers && snippet.mcpServers.mnemosyne;
  assert(entry && entry.env.ELECTRON_RUN_AS_NODE === '1' && entry.args[0].endsWith(path.join('src', 'mcp-bridge.js')) && entry.args.includes('--info'), 'Copy setup gives a working Claude app entry');

  const bridge = startBridge(st.infoFile);
  const init = await bridge.request('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'test', version: '1' } });
  assert(init.result && init.result.protocolVersion === '2025-06-18' && init.result.serverInfo.name === 'mnemosyne' && init.result.capabilities.tools, 'MCP initialize');
  bridge.notify('notifications/initialized');
  const list = await bridge.request('tools/list', {});
  const names = list.result.tools.map((t) => t.name);
  assert(names.includes('draw_rectangle') && names.includes('select_subject') && names.includes('generate_image') && list.result.tools.every((t) => t.inputSchema && t.inputSchema.type === 'object'), `tools/list offers Mnemosyne's tools (${names.length})`);
  const info = await bridge.request('tools/call', { name: 'get_document_info', arguments: {} });
  assert(JSON.parse(info.result.content[0].text).width === 120, 'the Claude app can read the document');
  const layersBefore = await M(() => window.__mnemosyne.app.doc.layers.length);
  const drew = await bridge.request('tools/call', { name: 'draw_rectangle', arguments: { x: 10, y: 10, width: 50, height: 30, fill: '#0000ff' } });
  assert(!drew.result.isError, 'the Claude app can draw');
  const ls = await M(() => window.__mnemosyne.app.doc.layers.map((l) => l.name));
  assert(ls.length === layersBefore + 1 && ls.at(-1) === 'Claude app', `its drawing goes on a "Claude app" layer (${ls})`);
  assert((await px(20, 20))[2] === 255, 'the rectangle is really there');
  const label = await M(async () => (await import('./renderer/history.js')).labels().undo);
  assert(label === 'Claude app: Rectangle', `it is one Undo step (${label})`);
  const view = await bridge.request('tools/call', { name: 'view_canvas', arguments: {} });
  assert(view.result.content[0].type === 'image' && view.result.content[0].mimeType === 'image/png' && view.result.content[0].data.length > 100, 'view_canvas sends Claude a picture');
  const bad = await bridge.request('tools/call', { name: 'draw_rectangle', arguments: { x: 1 } });
  assert(bad.result.isError && /missing required/.test(bad.result.content[0].text), 'mistakes come back as clear tool errors');
  const nope = await bridge.request('tools/call', { name: 'paste', arguments: {} });
  assert(nope.result.isError, 'menu-only commands are not offered to the Claude app');
  const unknown = await bridge.request('resources/list', {});
  assert(unknown.error && unknown.error.code === -32601, 'unknown MCP methods get a proper error');

  await M(() => window.mnemosyne.connector.setEnabled(false));
  assert(!fs.existsSync(st.infoFile), 'turning the connector off removes its address file');
  const off = await bridge.request('tools/call', { name: 'get_document_info', arguments: {} });
  assert(off.result.isError && /not running/.test(off.result.content[0].text), 'with the connector off, Claude is told to turn it on');
  bridge.child.kill();

  // The Claude app asks for the tool list every time it starts. When Mnemosyne
  // isn't reachable, the bridge answers from the saved list instead of opening it.
  const marker = path.join(path.dirname(st.infoFile), 'launched.txt');
  const launcher = path.join(path.dirname(st.infoFile), 'pretend-launch.js');
  fs.writeFileSync(launcher, `require('fs').writeFileSync(${JSON.stringify(marker)}, 'opened');`);
  const quiet = startBridge(st.infoFile, ['--launch', process.execPath, launcher]);
  await quiet.request('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'test', version: '1' } });
  const saved = await quiet.request('tools/list', {});
  await new Promise((r) => setTimeout(r, 500));
  assert(saved.result && saved.result.tools.length === names.length && !fs.existsSync(marker), 'starting the Claude app does not open Mnemosyne (tools/list uses the saved list)');
  quiet.child.kill();

  // With no saved list yet (for example right after updating from 1.0.0), the
  // first tools/list has to open Mnemosyne. That list is saved too, so the next
  // Claude app start doesn't open it again. A pretend Mnemosyne answers here.
  const firstDir = path.join(path.dirname(st.infoFile), 'first-run');
  fs.mkdirSync(firstDir);
  const firstInfo = path.join(firstDir, 'connector.json');
  const firstTools = path.join(firstDir, 'connector-tools.json');
  const launches = path.join(firstDir, 'launches.txt');
  const pretend = path.join(firstDir, 'pretend-mnemosyne.js');
  fs.writeFileSync(
    pretend,
    `const fs = require('fs');
const info = ${JSON.stringify(firstInfo)};
fs.appendFileSync(${JSON.stringify(launches)}, 'opened\\n');
const server = require('http').createServer((req, res) => {
  req.resume();
  req.on('end', () => {
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ tools: [{ name: 'pretend_tool', inputSchema: { type: 'object' } }] }), () => {
      fs.rmSync(info, { force: true });
      setTimeout(() => process.exit(0), 100);
    });
  });
});
server.listen(0, '127.0.0.1', () => fs.writeFileSync(info, JSON.stringify({ port: server.address().port, token: 'pretend' })));
setTimeout(() => process.exit(0), 30000);
`
  );
  const opens = () => (fs.existsSync(launches) ? fs.readFileSync(launches, 'utf8').trim().split('\n').length : 0);
  const claudeStart = async () => {
    const b = startBridge(firstInfo, ['--launch', process.execPath, pretend]);
    await b.request('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'test', version: '1' } });
    const l = await b.request('tools/list', {});
    b.child.kill();
    return (l.result && l.result.tools.map((t) => t.name).join()) || JSON.stringify(l.error);
  };
  const first = await claudeStart();
  let savedFirst = null;
  try {
    savedFirst = JSON.parse(fs.readFileSync(firstTools, 'utf8'));
  } catch {}
  assert(first === 'pretend_tool' && opens() === 1 && Array.isArray(savedFirst) && savedFirst[0].name === 'pretend_tool', `with no saved list, the first tools/list opens Mnemosyne once and saves the list (${first}, opened ${opens()})`);
  for (let i = 0; i < 50 && fs.existsSync(firstInfo); i++) await new Promise((r) => setTimeout(r, 100));
  const second = await claudeStart();
  await new Promise((r) => setTimeout(r, 500));
  assert(second === 'pretend_tool' && opens() === 1, `the next Claude app start uses that saved list and doesn't open Mnemosyne again (opened ${opens()})`);

  // AI Settings shows the new sections
  await M(() => window.__mnemosyne.menu('ai.settings'));
  await win.waitForSelector('#ai-settings-dialog[open]');
  assert((await win.locator('#set-connector').count()) === 1 && (await win.locator('#set-imagegen-url').count()) === 1, 'AI Settings has Claude app and image generation sections');
  await win.click('#ai-settings-dialog button[value=cancel]');

  await M((s) => window.mnemosyne.settings.set({ imageGenUrl: s.imageGenUrl, connectorEnabled: s.connectorEnabled }), original);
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

// Mnemosyne - the Claude app connector (main process).
//
// When "Let the Claude app use Mnemosyne" is on, Mnemosyne listens on a
// private address on this computer (127.0.0.1, a random port, and a secret
// token). The Claude desktop app starts src/mcp-bridge.js, which reads that
// address from connector.json and passes Claude's tool calls to the window,
// where they run as ordinary Mnemosyne commands.
const { app, dialog } = require('electron');
const http = require('http');
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

let server = null;
let token = null;
let getWindow = () => null;
const pending = new Map(); // call id -> { resolve, timer }
let nextId = 1;

const infoFile = () => path.join(app.getPath('userData'), 'connector.json');
// The tool list the bridge answers with while Mnemosyne is closed (see src/mcp-bridge.js).
const toolsFile = () => path.join(app.getPath('userData'), 'connector-tools.json');

function init(windowGetter, ipcMain) {
  getWindow = windowGetter;
  ipcMain.on('connector:result', (_e, id, result) => {
    const p = pending.get(id);
    if (!p) return;
    clearTimeout(p.timer);
    pending.delete(id);
    p.resolve(result);
  });
}

function callWindow(tool, args) {
  const win = getWindow();
  if (!win || win.isDestroyed()) return Promise.resolve({ error: 'Mnemosyne has no window open.' });
  const id = nextId++;
  return new Promise((resolve) => {
    const timer = setTimeout(() => {
      pending.delete(id);
      resolve({ error: 'Mnemosyne took too long to answer.' });
    }, 10 * 60 * 1000);
    pending.set(id, { resolve, timer });
    win.webContents.send('connector:call', id, tool, args);
  });
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (c) => {
      size += c.length;
      if (size > 50 * 1024 * 1024) {
        reject(new Error('too large'));
        req.destroy();
      } else chunks.push(c);
    });
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    req.on('error', reject);
  });
}

function send(res, status, body) {
  res.writeHead(status, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify(body));
}

async function handle(req, res) {
  const auth = req.headers.authorization || '';
  const given = Buffer.from(auth.replace(/^Bearer /, ''));
  const expected = Buffer.from(token || '');
  if (!token || given.length !== expected.length || !crypto.timingSafeEqual(given, expected)) return send(res, 401, { error: 'not allowed' });
  if (req.method !== 'POST' || req.url !== '/call') return send(res, 404, { error: 'not found' });
  try {
    const { tool, args } = JSON.parse(await readBody(req));
    if (typeof tool !== 'string') return send(res, 400, { error: 'missing tool' });
    send(res, 200, await callWindow(tool, args || {}));
  } catch (err) {
    send(res, 400, { error: String(err.message || err) });
  }
}

function start() {
  if (server) return Promise.resolve(status());
  token = crypto.randomBytes(24).toString('hex');
  server = http.createServer((req, res) => handle(req, res));
  return new Promise((resolve) => {
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address();
      fs.mkdirSync(path.dirname(infoFile()), { recursive: true });
      fs.writeFileSync(infoFile(), JSON.stringify({ port, token, pid: process.pid }), { mode: 0o600 });
      saveToolList();
      resolve(status());
    });
  });
}

// Saves the current tool list for the bridge each time the connector starts,
// so it stays right after an update adds or renames tools.
function saveToolList() {
  callWindow('__list', {}).then((res) => {
    if (res && Array.isArray(res.tools)) fs.writeFile(toolsFile(), JSON.stringify(res.tools), () => {});
  });
}

function stop() {
  if (server) server.close();
  server = null;
  token = null;
  try {
    fs.unlinkSync(infoFile());
  } catch {}
  return status();
}

function status() {
  return { running: Boolean(server), infoFile: infoFile(), claudeConfigFile: claudeConfigFile() };
}

// ---------- adding Mnemosyne to the Claude desktop app ----------

function claudeConfigFile() {
  return path.join(app.getPath('appData'), 'Claude', 'claude_desktop_config.json');
}

// The entry the Claude app needs: run the bridge script with Mnemosyne's own
// program in "Node" mode, so nothing else has to be installed.
function serverEntry() {
  const appDir = app.getAppPath();
  const bridge = path.join(appDir.replace(/app\.asar$/, 'app.asar.unpacked'), 'src', 'mcp-bridge.js');
  const args = [bridge, '--info', infoFile(), '--launch', process.execPath];
  if (!app.isPackaged) args.push(appDir); // running from source: the app folder is needed too
  return { command: process.execPath, args, env: { ELECTRON_RUN_AS_NODE: '1' } };
}

function configSnippet() {
  return JSON.stringify({ mcpServers: { mnemosyne: serverEntry() } }, null, 2);
}

async function addToClaudeApp(win) {
  const file = claudeConfigFile();
  const { response } = await dialog.showMessageBox(win, {
    type: 'question',
    buttons: ['Add Mnemosyne', 'Cancel'],
    defaultId: 0,
    cancelId: 1,
    title: 'Add Mnemosyne to the Claude app',
    message: 'Add Mnemosyne to the Claude desktop app?',
    detail: `This adds a "mnemosyne" entry to the Claude app's settings file:\n${file}\n\nA backup copy of that file is saved next to it first. Restart the Claude app afterwards.`,
  });
  if (response !== 0) return { ok: false, cancelled: true };
  let config = {};
  if (fs.existsSync(file)) {
    const text = fs.readFileSync(file, 'utf8');
    try {
      config = text.trim() ? JSON.parse(text) : {};
    } catch {
      return { ok: false, error: "The Claude app's settings file isn't valid JSON, so Mnemosyne left it alone. Use Copy setup instead." };
    }
    fs.copyFileSync(file, file + '.mnemosyne-backup');
  }
  config.mcpServers = { ...(config.mcpServers || {}), mnemosyne: serverEntry() };
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, JSON.stringify(config, null, 2));
  return { ok: true, file };
}

module.exports = { init, start, stop, status, configSnippet, addToClaudeApp, claudeConfigFile };

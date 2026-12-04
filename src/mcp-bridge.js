// Mnemosyne - bridge between the Claude desktop app and Mnemosyne.
//
// The Claude app starts this small program and talks to it using the Model
// Context Protocol (MCP): JSON messages, one per line, over stdin/stdout.
// It passes each request on to the running Mnemosyne window (see
// src/main/connector.js), starting Mnemosyne first if it isn't open.
//
// Arguments: --info <connector.json path> --launch <Mnemosyne program> [app folder]
// It uses only Node's built-in modules, so Mnemosyne's own program can run it
// (with ELECTRON_RUN_AS_NODE=1) and nothing else needs installing.
'use strict';
const fs = require('fs');
const path = require('path');
const http = require('http');
const { spawn } = require('child_process');
const readline = require('readline');

const SERVER_NAME = 'mnemosyne';
const SUPPORTED = ['2025-11-25', '2025-06-18', '2025-03-26', '2024-11-05'];

function arg(name) {
  const i = process.argv.indexOf(name);
  return i >= 0 ? process.argv[i + 1] : null;
}
const infoPath = arg('--info');
const launchExe = arg('--launch');
const launchIndex = process.argv.indexOf('--launch');
const launchArgs = launchIndex >= 0 ? process.argv.slice(launchIndex + 2) : [];
// The last tool list Mnemosyne gave, so starting the Claude app doesn't have to open Mnemosyne.
const toolsCache = infoPath ? path.join(path.dirname(infoPath), 'connector-tools.json') : null;

function saveTools(tools) {
  try {
    fs.writeFileSync(toolsCache, JSON.stringify(tools));
  } catch {}
}

function log(...a) {
  process.stderr.write('[mnemosyne-bridge] ' + a.join(' ') + '\n');
}

function readInfo() {
  try {
    const info = JSON.parse(fs.readFileSync(infoPath, 'utf8'));
    if (info && info.port && info.token) return info;
  } catch {}
  return null;
}

function post(info, body) {
  return new Promise((resolve, reject) => {
    const data = JSON.stringify(body);
    const req = http.request(
      { host: '127.0.0.1', port: info.port, path: '/call', method: 'POST', headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(data), Authorization: `Bearer ${info.token}` } },
      (res) => {
        const chunks = [];
        res.on('data', (c) => chunks.push(c));
        res.on('end', () => {
          try {
            resolve(JSON.parse(Buffer.concat(chunks).toString('utf8')));
          } catch (e) {
            reject(e);
          }
        });
      }
    );
    req.on('error', reject);
    req.setTimeout(11 * 60 * 1000, () => req.destroy(new Error('timed out')));
    req.end(data);
  });
}

let launched = false;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// Talks to Mnemosyne, starting it if needed (waits up to 30 seconds).
// With launch = false it only talks to a Mnemosyne that is already running.
async function call(tool, args, launch = true) {
  let info = readInfo();
  if (info) {
    try {
      return await post(info, { tool, args });
    } catch (err) {
      if (err.code !== 'ECONNREFUSED') throw err;
    }
  }
  if (!launchExe || !launch) throw new Error('Mnemosyne is not running. Open it, and turn on AI Settings > "Let the Claude app use Mnemosyne".');
  if (!launched) {
    launched = true;
    const env = { ...process.env };
    delete env.ELECTRON_RUN_AS_NODE;
    log('starting Mnemosyne');
    spawn(launchExe, launchArgs, { detached: true, stdio: 'ignore', env }).unref();
  }
  for (let i = 0; i < 60; i++) {
    await sleep(500);
    info = readInfo();
    if (!info) continue;
    try {
      return await post(info, { tool, args });
    } catch {}
  }
  throw new Error('Mnemosyne did not answer. Open it, and check AI Settings > "Let the Claude app use Mnemosyne" is on.');
}

// ---------- MCP messages ----------

function reply(id, result) {
  process.stdout.write(JSON.stringify({ jsonrpc: '2.0', id, result }) + '\n');
}
function replyError(id, code, message) {
  process.stdout.write(JSON.stringify({ jsonrpc: '2.0', id, error: { code, message } }) + '\n');
}

const INSTRUCTIONS =
  'Mnemosyne is an image editor on this computer. These tools edit the image open in it, exactly like its own menus do: drawing, layers, selections, text, filters and adjustments. Coordinates are image pixels from the top-left. Call get_document_info first, use new_document if no image is open, and call view_canvas to check your work. Each tool call is one Undo step in Mnemosyne.';

async function onMessage(msg) {
  const { id, method, params } = msg;
  const isRequest = id !== undefined && id !== null;
  try {
    if (method === 'initialize') {
      const wanted = params && params.protocolVersion;
      return reply(id, {
        protocolVersion: SUPPORTED.includes(wanted) ? wanted : SUPPORTED[0],
        capabilities: { tools: { listChanged: false } },
        serverInfo: { name: SERVER_NAME, title: 'Mnemosyne', version: '1' },
        instructions: INSTRUCTIONS,
      });
    }
    if (method === 'ping') return reply(id, {});
    if (method === 'tools/list') {
      // The Claude app asks for the tool list every time it starts. Answer from
      // a running Mnemosyne, else from the saved list, and only open Mnemosyne
      // if there is no saved list yet. A tool call still opens it.
      let res = null;
      try {
        res = await call('__list', {}, false);
      } catch {}
      if (res && Array.isArray(res.tools)) {
        saveTools(res.tools);
        return reply(id, { tools: res.tools });
      }
      try {
        const saved = JSON.parse(fs.readFileSync(toolsCache, 'utf8'));
        if (Array.isArray(saved)) return reply(id, { tools: saved });
      } catch {}
      res = await call('__list', {});
      if (res.error) throw new Error(res.error);
      if (Array.isArray(res.tools)) saveTools(res.tools);
      return reply(id, { tools: res.tools });
    }
    if (method === 'tools/call') {
      const res = await call(params.name, params.arguments || {});
      if (res.error) return reply(id, { content: [{ type: 'text', text: res.error }], isError: true });
      const content = [];
      if (res.image) content.push({ type: 'image', data: res.image, mimeType: 'image/png' });
      content.push({ type: 'text', text: res.text || 'Done.' });
      return reply(id, { content, isError: Boolean(res.isError) });
    }
    if (!isRequest) return; // notifications such as notifications/initialized need no answer
    replyError(id, -32601, `Unknown method: ${method}`);
  } catch (err) {
    if (isRequest) {
      if (method === 'tools/call') reply(id, { content: [{ type: 'text', text: String(err.message || err) }], isError: true });
      else replyError(id, -32603, String(err.message || err));
    }
  }
}

const rl = readline.createInterface({ input: process.stdin });
rl.on('line', (line) => {
  if (!line.trim()) return;
  let msg;
  try {
    msg = JSON.parse(line);
  } catch {
    return replyError(null, -32700, 'Parse error');
  }
  onMessage(msg);
});
rl.on('close', () => process.exit(0));

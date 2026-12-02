// The window side of the Claude app connector: answers tool calls coming from
// the Claude desktop app (through src/main/connector.js) by running the same
// commands the built-in AI Assistant uses.
import { app } from './document.js';
import { listCommands, getCommand, execute, CommandError } from './commands.js';
import * as history from './history.js';
import { emit } from './events.js';
import { snapshot, imageNote, TurnState, isRunning } from './ai-agent.js';

function stripFormat(schema) {
  if (Array.isArray(schema)) return schema.map(stripFormat);
  if (!schema || typeof schema !== 'object') return schema;
  const out = {};
  for (const [k, v] of Object.entries(schema)) if (k !== 'format' && k !== 'additionalProperties') out[k] = stripFormat(v);
  return out;
}

export function toolList() {
  return listCommands({ ai: true })
    .sort((a, b) => a.name.localeCompare(b.name))
    .map((c) => ({ name: c.name, title: c.label, description: c.description, inputSchema: { type: 'object', ...stripFormat(c.params || { properties: {} }) } }));
}

// Drawing from the Claude app goes on its own layer, like the built-in
// assistant. A new layer is started after a few quiet minutes or a new image.
let session = null;
function currentSession() {
  const now = Date.now();
  if (!session || session.doc !== app.doc || now - session.last > 3 * 60 * 1000) session = { turn: new TurnState('Claude app'), doc: app.doc, last: now };
  session.last = now;
  return session;
}

export async function handleCall(tool, args) {
  if (tool === '__list') return { tools: toolList() };
  const cmd = getCommand(tool);
  if (!cmd || !cmd.ai) return { error: `Mnemosyne has no tool called "${tool}".` };
  if (isRunning()) return { error: "Mnemosyne's own AI Assistant is busy right now. Try again when it has finished." };
  if (document.querySelector('dialog[open]')) return { error: 'A dialog is open in Mnemosyne. Ask the person to close it first.' };
  if (cmd.needsDocument !== false && !app.doc) return { error: 'No image is open in Mnemosyne. Use new_document to start one, or ask the person to open an image.' };
  try {
    const s = cmd.needsDocument === false ? null : currentSession();
    let result;
    const mine = history.beginGroup(`Claude app: ${cmd.label}`);
    try {
      if (s) s.turn.beforeCommand(cmd, args);
      result = await execute(tool, args, { source: 'ai' });
    } finally {
      if (mine) history.endGroup();
    }
    emit('status', `Claude app: ${cmd.label}`);
    if (tool === 'view_canvas') {
      const shot = snapshot();
      return { image: shot.base64, text: `Here is the image as it looks now. ${imageNote(shot)}` };
    }
    return { text: JSON.stringify(result ?? { ok: true }) };
  } catch (err) {
    if (err instanceof CommandError) return { text: `Error: ${err.message}`, isError: true };
    return { text: `Error: ${err.message || err}`, isError: true };
  }
}

export function initConnector() {
  window.mnemosyne.connector.onCall(async (id, tool, args) => {
    let result;
    try {
      result = await handleCall(tool, args);
    } catch (err) {
      result = { error: String(err.message || err) };
    }
    window.mnemosyne.connector.result(id, result);
  });
}

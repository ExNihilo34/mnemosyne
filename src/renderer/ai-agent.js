// The AI Assistant's "brain loop".
// It sends your request (plus a picture of the canvas) to Claude or a local
// model, runs the drawing commands the AI asks for, sends back the results,
// and repeats until the AI says it's done. The whole request becomes one undo
// step.
import { app } from './document.js';
import { execute, listCommands, getCommand, CommandError } from './commands.js';
import * as history from './history.js';

const MAX_STEPS = 40; // safety limit on back-and-forth turns per request
const IMAGE_MAX_SIDE = 1568; // larger pictures are shrunk before sending

export const SYSTEM_PROMPT = `You are the AI assistant built into Mnemosyne, a desktop image editor similar to Photoshop. The person you're helping is a beginner, so keep replies short, friendly and free of jargon.

You change the image only through the tools provided. Each tool is a real Mnemosyne command, the same one the person can use from the menus.

How the image works:
- Coordinates are in image pixels. (0, 0) is the top-left corner; x grows to the right and y grows downward.
- The image is a stack of layers. Drawing tools paint on the active layer unless you pass layer_id.
- When you start drawing, Mnemosyne gives you a fresh layer named after the request, so your drawing stays separate from the person's work. Use add_layer when separate parts deserve their own layers (for example "Sky", "Mountains", "Sun").
- Editing tools (adjust_*, filter_*, invert_colors, desaturate, erase_stroke, move_layer) change an existing layer: pick the right one with select_layer or layer_id. For "make the photo warmer/brighter" that's usually the layer holding the photo.
- Selections: select_rectangle, select_ellipse, select_polygon (lasso) and select_color (magic wand) choose an area. While something is selected, painting, fills, filters and adjustments only change pixels inside it, so use a selection to limit an edit to one part ("blur only the background", "make the sky bluer"). get_document_info shows the current selection. If the person had already selected something, they usually mean "do it there". If you made a selection only to limit your own edit, call deselect when you're done.
- Text: use add_text_layer for words (titles, captions, signs). It returns the text box size, so you can center it; edit_text_layer changes it later. get_document_info shows text layers and their words.
- Smart tools: generate_image makes a realistic or painted picture from a description using the image generator on this computer (if it isn't set up, say so and draw with shapes instead); remove_background cuts the subject out of a plain background; select_subject selects it; auto_tone fixes a dull or tinted photo.
- Tone: adjust_levels (black point, white point and midtone gamma) is the best first fix for a flat, hazy, too dark or too bright photo; adjust_curves bends brightness with a smooth curve (an S-curve adds contrast, lifting the middle brightens). Both can work on one color channel (red, green or blue) to fix a color tint.
- fill_area is a paint bucket: it fills a flat-colored area (like the inside of a shape) with a new color.
- Layer tools: duplicate_layer, layer_via_copy (copy the selected part to its own layer), merge_down, move_layer_in_stack, set_layer_blend_mode (multiply for shadows, screen for glows, overlay/soft-light for color and contrast).
- crop_image, crop_to_selection, resize_image, resize_canvas, rotate_image, flip_image and flatten_image change the whole image. Only use them when the person asks.
- Paint back to front: backgrounds first, then midground, then details and highlights.

Doing a good job:
- Plan the composition from the image size before drawing. Keep important things inside the image.
- Build richer results from many simple shapes: gradients for skies and lighting, draw_path for organic shapes, brush_stroke with soft brushes (hardness 0 to 0.3) and low opacity for shading, glows, clouds and texture, and highlights and shadows for depth.
- sample_color reads a color from the image, handy for matching existing colors.
- After drawing, call view_canvas to check the result, then fix anything that looks wrong. One or two checks is usually enough.
- Don't delete, clear or cover the person's existing layers unless they ask.
- If a request isn't something these tools can do (for example editing a photo's pixels in ways not offered yet), say so plainly and offer what you can do instead.
- When finished, reply in one or two sentences describing what you did.`;

function stripFormat(schema) {
  if (Array.isArray(schema)) return schema.map(stripFormat);
  if (!schema || typeof schema !== 'object') return schema;
  const out = {};
  for (const [k, v] of Object.entries(schema)) if (k !== 'format') out[k] = stripFormat(v);
  return out;
}

function aiCommands() {
  return listCommands({ ai: true }).sort((a, b) => a.name.localeCompare(b.name)); // stable order helps caching
}

function claudeTools() {
  return aiCommands().map((c) => ({ name: c.name, description: c.description, input_schema: stripFormat(c.params) }));
}

function localTools() {
  return aiCommands().map((c) => ({ type: 'function', function: { name: c.name, description: c.description, parameters: stripFormat(c.params) } }));
}

// A picture of the image. The AI Assistant's chat sends a JPEG: it is about
// 7 times smaller than a PNG, and every picture in a chat is sent again with
// each request, so PNGs of photos made a chat too big to send after a few
// requests. JPEG has no see-through parts, so those are shown on a grey and
// white checkerboard, as on screen (plain white would hide a cut-out made on a
// white background). The layers are blended first, so blend modes mix with
// the layers below them, not with the checkerboard.
const CHECKER_SQUARE = 16;
export function snapshot(type = 'image/png') {
  const jpeg = type === 'image/jpeg';
  const { canvas, scale } = app.doc.composite({ maxSize: IMAGE_MAX_SIDE });
  if (jpeg) {
    const tile = document.createElement('canvas');
    tile.width = tile.height = CHECKER_SQUARE * 2;
    const t = tile.getContext('2d');
    t.fillStyle = '#ffffff';
    t.fillRect(0, 0, tile.width, tile.height);
    t.fillStyle = '#d6d6d6';
    t.fillRect(0, 0, CHECKER_SQUARE, CHECKER_SQUARE);
    t.fillRect(CHECKER_SQUARE, CHECKER_SQUARE, CHECKER_SQUARE, CHECKER_SQUARE);
    const ctx = canvas.getContext('2d');
    ctx.globalCompositeOperation = 'destination-over'; // behind the image
    ctx.fillStyle = ctx.createPattern(tile, 'repeat');
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.globalCompositeOperation = 'source-over';
  }
  const dataUrl = jpeg ? canvas.toDataURL('image/jpeg', 0.85) : canvas.toDataURL('image/png');
  return { base64: dataUrl.slice(dataUrl.indexOf(',') + 1), mediaType: jpeg ? 'image/jpeg' : 'image/png', width: canvas.width, height: canvas.height, scale };
}

export function imageNote(shot) {
  if (shot.scale >= 1) return `This picture is the image at full size (${shot.width}x${shot.height}).`;
  return `This picture is shrunk to ${shot.width}x${shot.height} to save space. The real image is ${app.doc.width}x${app.doc.height}; always use real image coordinates (divide picture coordinates by ${shot.scale.toFixed(4)}).`;
}

function docSummary() {
  return JSON.stringify(app.doc.describe());
}

// Conversation memory, kept per provider so you can switch between them.
const conversations = { claude: [], local: [] };

export function newChat() {
  conversations.claude = [];
  conversations.local = [];
}

let running = null;

export function isRunning() {
  return Boolean(running);
}

export async function stop() {
  if (!running) return;
  running.cancelled = true;
  if (running.requestId) await window.mnemosyne.ai.cancel(running.requestId);
  // A picture being generated is stopped too (smart-tools.js is already loaded by app.js).
  await (await import('./smart-tools.js')).cancelGenerate();
}

// Runs one AI request. `onEvent` receives progress for the chat panel:
// {type: 'text' | 'tool' | 'error' | 'done', ...}
export async function ask(prompt, settings, onEvent) {
  if (running) throw new Error('The AI is already working on something.');
  if (!app.doc) throw new Error('Open or create an image first.');
  running = { cancelled: false, requestId: null };

  const label = `AI: ${prompt.length > 40 ? prompt.slice(0, 40) + '...' : prompt}`;
  const turn = new TurnState(label);
  history.beginGroup(label);
  try {
    if (settings.aiProvider === 'local') await runLocal(prompt, settings, onEvent, turn);
    else await runClaude(prompt, settings, onEvent, turn);
  } catch (err) {
    if (running.cancelled) onEvent({ type: 'error', message: 'Stopped.' });
    else onEvent({ type: 'error', message: err.message || String(err) });
  } finally {
    turn.cleanUp();
    history.endGroup();
    running = null;
    onEvent({ type: 'done' });
  }
}

// Tracks the layer the AI gets for this request.
export class TurnState {
  constructor(label) {
    this.layerName = label;
    this.chosenLayer = false; // true once the AI picked or made a layer itself
    this.autoLayerId = null;
  }

  beforeCommand(cmd, args) {
    if (cmd.name === 'add_layer' || cmd.name === 'select_layer') this.chosenLayer = true;
    if (cmd.draws && !args.layer_id && !this.chosenLayer && !this.autoLayerId) {
      const res = execute('add_layer', { name: this.layerName }, { source: 'ai' });
      this.autoLayerId = res.layer_id;
      this.chosenLayer = true;
    }
  }

  // Removes the automatic layer again if the AI never drew on it.
  cleanUp() {
    if (!this.autoLayerId || !app.doc) return;
    const layer = app.doc.getLayer(this.autoLayerId);
    if (layer && layer.isEmpty() && app.doc.layers.length > 1) {
      try {
        execute('delete_layer', { layer_id: layer.id }, { source: 'ai' });
      } catch {}
    }
  }
}

// Runs one tool call and returns { text, isError, image }.
async function runTool(name, input, turn, onEvent) {
  const cmd = getCommand(name);
  try {
    if (!cmd || !cmd.ai) throw new CommandError(`there is no tool called "${name}"`);
    turn.beforeCommand(cmd, input || {});
    const result = await execute(name, input || {}, { source: 'ai' });
    onEvent({ type: 'tool', name, label: cmd.label, ok: true });
    if (name === 'view_canvas') return { image: snapshot('image/jpeg'), text: 'Here is the image as it looks now.' };
    return { text: JSON.stringify(result ?? { ok: true }) };
  } catch (err) {
    onEvent({ type: 'tool', name, label: cmd ? cmd.label : name, ok: false, message: err.message });
    return { text: `Error: ${err.message}`, isError: true };
  }
}

function checkCancelled() {
  if (running.cancelled) throw new Error('Stopped.');
}

// ---------- Claude ----------

// Only Claude is sent pictures (local models can't see them).
const CLAUDE_EXTRA = `

Note: in the pictures of the image you are sent, see-through (transparent) areas show as a grey and white checkerboard, the same way Mnemosyne shows them on screen. The checkerboard is not part of the image.`;

async function runClaude(prompt, settings, onEvent, turn) {
  const messages = conversations.claude;
  const userContent = [];
  if (settings.sendCanvasImage) {
    const shot = snapshot('image/jpeg');
    userContent.push({ type: 'image', source: { type: 'base64', media_type: shot.mediaType, data: shot.base64 } });
    userContent.push({ type: 'text', text: `Current image. ${imageNote(shot)}` });
  }
  userContent.push({ type: 'text', text: `Document: ${docSummary()}` });
  userContent.push({ type: 'text', text: prompt });

  // Two "user" turns in a row are merged (happens after a cancelled request).
  const last = messages.at(-1);
  const merged = Boolean(last && last.role === 'user');
  const previousContent = merged ? last.content : null;
  if (merged) last.content = [...toArray(last.content), ...userContent];
  else messages.push({ role: 'user', content: userContent });

  const tools = claudeTools();
  let firstCall = true;
  for (let step = 0; step < MAX_STEPS; step++) {
    checkCancelled();
    running.requestId = crypto.randomUUID();
    const res = await window.mnemosyne.ai.claude(running.requestId, {
      model: settings.claudeModel,
      effort: settings.claudeEffort,
      system: SYSTEM_PROMPT + CLAUDE_EXTRA,
      tools,
      messages,
    });
    checkCancelled();
    if (!res.ok) {
      if (firstCall) {
        // Undo the message we just added so the person can simply try again.
        if (merged) last.content = previousContent;
        else messages.pop();
      }
      throw new Error(res.error.message);
    }
    firstCall = false;
    const msg = res.message;
    messages.push({ role: 'assistant', content: msg.content }); // keep everything (thinking, fallback notes) as-is

    for (const block of msg.content) if (block.type === 'text' && block.text.trim()) onEvent({ type: 'text', text: block.text });

    if (msg.stop_reason === 'refusal') throw new Error("Claude declined this request. Try rephrasing it.");
    if (msg.stop_reason === 'pause_turn') continue;

    const toolUses = msg.content.filter((b) => b.type === 'tool_use');
    if (msg.stop_reason === 'max_tokens' && !toolUses.length) throw new Error('The reply got too long and was cut off. Try a smaller request.');
    if (!toolUses.length) return;

    const results = [];
    for (const use of toolUses) {
      if (running.cancelled) {
        results.push({ type: 'tool_result', tool_use_id: use.id, content: 'Cancelled by the user.', is_error: true });
        continue;
      }
      const r = await runTool(use.name, use.input, turn, onEvent);
      const content = r.image
        ? [
            { type: 'image', source: { type: 'base64', media_type: r.image.mediaType, data: r.image.base64 } },
            { type: 'text', text: `${r.text} ${imageNote(r.image)}` },
          ]
        : r.text;
      results.push({ type: 'tool_result', tool_use_id: use.id, content, ...(r.isError ? { is_error: true } : {}) });
    }
    messages.push({ role: 'user', content: results });
  }
  throw new Error('The AI took too many steps and was stopped. Try breaking the request into smaller parts.');
}

function toArray(content) {
  return typeof content === 'string' ? [{ type: 'text', text: content }] : content;
}

// ---------- Local models (Ollama, LM Studio, ...) ----------

async function runLocal(prompt, settings, onEvent, turn) {
  if (!settings.localModel) throw new Error('Choose a local model in AI Settings first.');
  const messages = conversations.local;
  messages.push({ role: 'user', content: `Document: ${docSummary()}\n\n${prompt}` });
  const tools = localTools();

  for (let step = 0; step < MAX_STEPS; step++) {
    checkCancelled();
    running.requestId = crypto.randomUUID();
    const res = await window.mnemosyne.ai.local(running.requestId, settings.localBaseUrl, {
      model: settings.localModel,
      messages: [{ role: 'system', content: SYSTEM_PROMPT + LOCAL_EXTRA }, ...messages],
      tools,
    });
    checkCancelled();
    if (!res.ok) {
      if (step === 0) messages.pop();
      throw new Error(res.error.message);
    }
    const choice = res.message.choices && res.message.choices[0];
    if (!choice) throw new Error('The local model sent an empty reply.');
    const msg = choice.message || {};
    const toolCalls = msg.tool_calls || [];
    messages.push({ role: 'assistant', content: msg.content || '', ...(toolCalls.length ? { tool_calls: toolCalls } : {}) });
    if (msg.content && msg.content.trim()) onEvent({ type: 'text', text: msg.content });
    if (!toolCalls.length) return;

    for (const call of toolCalls) {
      let r;
      if (running.cancelled) r = { text: 'Cancelled by the user.' };
      else {
        let args;
        try {
          args = typeof call.function.arguments === 'string' ? JSON.parse(call.function.arguments || '{}') : call.function.arguments || {};
        } catch {
          args = null;
        }
        if (args === null) {
          r = { text: 'Error: the tool settings were not valid JSON.' };
          onEvent({ type: 'tool', name: call.function.name, label: call.function.name, ok: false, message: 'invalid settings' });
        } else r = await runTool(call.function.name, args, turn, onEvent);
      }
      const text = r.image ? 'Seeing the image is not available with local models. Use get_document_info to check the layers.' : r.text;
      messages.push({ role: 'tool', tool_call_id: call.id, name: call.function.name, content: text });
    }
  }
  throw new Error('The AI took too many steps and was stopped. Try breaking the request into smaller parts.');
}

const LOCAL_EXTRA = `

Note: you can't see pictures, so view_canvas won't show you the image. Plan coordinates carefully from the image size instead.`;

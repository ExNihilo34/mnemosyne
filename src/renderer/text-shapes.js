// v0.5: editable text layers, the Type, Shape, Gradient and Paint Bucket
// tools, and the fill_area (paint bucket) command.
import { app, Layer, newCanvas, markChanged } from './document.js';
import { defineCommand, execute, CommandError, doc, targetLayer, paint, P, obj } from './commands.js';
import { record, grouped } from './history.js';
import { insertLayer } from './select-commands.js';
import { colorRangeMask } from './selection.js';
import { registerToolHandler, addOverlay, requestRender, currentTool, view } from './view.js';
import { colors } from './colors.js';
import { shapeOptions, textOptions, gradientOptions, bucketOptions } from './tool-options.js';
import { emit, on } from './events.js';

// ---------- text layers ----------

export const FONTS = ['Segoe UI', 'Arial', 'Georgia', 'Times New Roman', 'Verdana', 'Trebuchet MS', 'Courier New', 'Impact', 'Comic Sans MS', 'Palatino Linotype'];

const TEXT_DEFAULTS = { size: 48, font: 'Segoe UI', color: '#000000', bold: false, italic: false, align: 'left', line_height: 1.2, outline: null, outline_width: 2 };

function cssFont(t) {
  const family = String(t.font || 'Segoe UI').replace(/[;{}"]/g, '');
  return `${t.italic ? 'italic ' : ''}${t.bold ? 'bold ' : ''}${t.size}px "${family}", sans-serif`;
}

// The rectangle the text covers, in image pixels.
export function textBox(t) {
  const g = newCanvas(1, 1).getContext('2d');
  g.font = cssFont(t);
  const lines = t.text.split('\n');
  const width = Math.max(1, ...lines.map((l) => g.measureText(l).width));
  const height = lines.length * t.size * t.line_height;
  const left = t.align === 'center' ? t.x - width / 2 : t.align === 'right' ? t.x - width : t.x;
  return { x: left, y: t.y, width, height };
}

function renderText(layer) {
  const t = layer.text;
  const ctx = layer.ctx;
  ctx.save();
  ctx.clearRect(0, 0, layer.canvas.width, layer.canvas.height);
  ctx.font = cssFont(t);
  ctx.textAlign = t.align;
  ctx.textBaseline = 'top';
  ctx.lineJoin = 'round';
  t.text.split('\n').forEach((line, i) => {
    const y = t.y + i * t.size * t.line_height;
    if (t.outline) {
      ctx.strokeStyle = t.outline;
      ctx.lineWidth = t.outline_width;
      ctx.strokeText(line, t.x, y);
    }
    ctx.fillStyle = t.color;
    ctx.fillText(line, t.x, y);
  });
  ctx.restore();
}

// Changes a text layer's settings and redraws it, with Undo.
function setText(layer, next, label) {
  const before = { text: layer.text, pixels: layer.snapshot(), name: layer.name };
  layer.text = next;
  renderText(layer);
  const after = { text: next, pixels: layer.snapshot(), name: layer.name };
  const apply = (s) => {
    layer.text = s.text;
    layer.name = s.name;
    layer.restore(s.pixels);
    markChanged({ layers: true });
  };
  record({ label, bytes: layer.canvas.width * layer.canvas.height * 8, undo: () => apply(before), redo: () => apply(after) });
  markChanged({ layers: true });
}

const textParams = {
  text: { type: 'string', maxLength: 5000, description: 'The words. Use \\n for a new line.' },
  x: { type: 'number', description: 'Where the text starts horizontally (its left edge for left-aligned, middle for centered, right edge for right-aligned).' },
  y: { type: 'number', description: 'Top of the first line, in pixels from the top.' },
  size: { type: 'number', minimum: 1, maximum: 2000, description: 'Font size in pixels. Default 48.' },
  color: { ...P.fill, description: 'Text color. Default black.' },
  font: { type: 'string', maxLength: 100, description: `Font family. Common choices: ${FONTS.join(', ')}.` },
  bold: { type: 'boolean' },
  italic: { type: 'boolean' },
  align: { type: 'string', enum: ['left', 'center', 'right'] },
  line_height: { type: 'number', minimum: 0.5, maximum: 5, description: 'Line spacing as a multiple of the size. Default 1.2.' },
  outline: { ...P.stroke, description: 'Outline color around the letters (optional).' },
  outline_width: { type: 'number', minimum: 0.1, maximum: 200, description: 'Outline thickness. Default 2.' },
};

defineCommand({
  name: 'add_text_layer',
  label: 'Type',
  ai: true,
  description:
    'Adds an editable text layer (preferred over draw_text). The text stays editable afterwards with edit_text_layer, and by the person with the Type tool. Returns the layer id and the text box size, so you can center or align it.',
  params: obj({ ...textParams, name: { type: 'string', maxLength: 80, description: 'Layer name. Defaults to the text.' } }, ['text', 'x', 'y']),
  run: (a) => {
    const d = doc();
    const { name, ...t } = a;
    const layer = new Layer(name || a.text.split('\n')[0].slice(0, 40) || 'Text', d.width, d.height);
    layer.text = { ...TEXT_DEFAULTS, ...t };
    renderText(layer);
    grouped('Type', () => insertLayer(layer, d.indexOf(d.activeLayerId) + 1, 'Type'));
    return { layer_id: layer.id, box: roundBox(textBox(layer.text)) };
  },
});

defineCommand({
  name: 'edit_text_layer',
  label: 'Edit Text',
  ai: true,
  description: 'Changes the words, position, font, size, color or style of an existing text layer. Only give the settings you want to change.',
  params: obj({ layer_id: { type: 'string', description: 'Id of the text layer.' }, ...textParams }, ['layer_id']),
  run: (a) => {
    const layer = targetLayer(a);
    if (!layer.text) throw new CommandError('that layer is not a text layer (it may have been painted on, which turns text into pixels)');
    const { layer_id, ...changes } = a;
    setText(layer, { ...layer.text, ...changes }, 'Edit Text');
    return { layer_id: layer.id, box: roundBox(textBox(layer.text)) };
  },
});

function roundBox(b) {
  return { x: Math.round(b.x), y: Math.round(b.y), width: Math.round(b.width), height: Math.round(b.height) };
}

// ---------- paint bucket ----------

defineCommand({
  name: 'fill_area',
  label: 'Paint Bucket',
  ai: true,
  description: 'Paint bucket: fills the area of similar color around x, y with a new color (like clicking with a paint bucket). Stays inside the selection if there is one.',
  params: obj(
    {
      x: P.x,
      y: P.y,
      color: { ...P.fill, description: 'Fill color.' },
      tolerance: { type: 'number', minimum: 0, maximum: 255, description: 'How different a color can be and still be filled, 0-255. Default 32.' },
      contiguous: { type: 'boolean', description: 'true (default): only the connected area. false: every matching pixel.' },
      sample_all_layers: { type: 'boolean', description: 'Look at the whole visible image to find the area (default false: the target layer only).' },
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['x', 'y', 'color']
  ),
  run: (a) => {
    const d = doc();
    const layer = targetLayer(a);
    const source = a.sample_all_layers ? d.composite().canvas : layer.canvas;
    const img = source.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, d.width, d.height);
    const mask = colorRangeMask(img, a.x, a.y, a.tolerance ?? 32, a.contiguous ?? true);
    const fill = newCanvas(d.width, d.height);
    const g = fill.getContext('2d');
    g.fillStyle = a.color;
    g.fillRect(0, 0, d.width, d.height);
    g.globalCompositeOperation = 'destination-in';
    g.drawImage(mask, 0, 0);
    paint(layer, 'Paint Bucket', (ctx) => {
      ctx.globalAlpha = a.opacity ?? 1;
      ctx.drawImage(fill, 0, 0);
    });
  },
});

// ---------- helpers for the tools ----------

function run(name, args) {
  try {
    return execute(name, args, { source: 'user' });
  } catch (err) {
    if (err instanceof CommandError) emit('status', `Can't do that: ${err.message}`);
    else throw err;
  }
}

function constrain(start, end, square) {
  let w = end.x - start.x;
  let h = end.y - start.y;
  if (square) {
    const s = Math.max(Math.abs(w), Math.abs(h));
    w = Math.sign(w || 1) * s;
    h = Math.sign(h || 1) * s;
  }
  return { x: Math.min(start.x, start.x + w), y: Math.min(start.y, start.y + h), width: Math.abs(w), height: Math.abs(h), end: { x: start.x + w, y: start.y + h } };
}

// ---------- Shape tool ----------

let shapeDrag = null;
let shapeCount = 0;

registerToolHandler('shape', {
  cursor: 'crosshair',
  down(p, e) {
    if (app.doc) shapeDrag = { start: p, end: p, square: e.shiftKey };
  },
  move(p, e) {
    if (shapeDrag) Object.assign(shapeDrag, { end: p, square: e.shiftKey });
  },
  up() {
    if (!shapeDrag) return;
    const o = shapeOptions;
    const r = constrain(shapeDrag.start, shapeDrag.end, shapeDrag.square && o.shape !== 'line');
    const lineStart = shapeDrag.start;
    const lineEnd = shapeDrag.square ? snap45(shapeDrag.start, shapeDrag.end) : shapeDrag.end;
    shapeDrag = null;
    if (r.width < 2 && r.height < 2) return requestRender();
    const fill = o.fill ? colors.fg : undefined;
    const stroke = o.stroke ? colors.bg : undefined;
    if (o.shape !== 'line' && !fill && !stroke) return emit('status', 'Turn on Fill or Stroke first.');
    const names = { rectangle: 'Rectangle', rounded: 'Rounded Rectangle', ellipse: 'Ellipse', line: 'Line' };
    grouped(names[o.shape], () => {
      run('add_layer', { name: `${names[o.shape]} ${++shapeCount}` });
      if (o.shape === 'ellipse') run('draw_ellipse', { center_x: r.x + r.width / 2, center_y: r.y + r.height / 2, radius_x: r.width / 2, radius_y: r.height / 2, fill, stroke, stroke_width: o.strokeWidth });
      else if (o.shape === 'line') run('draw_line', { points: [[lineStart.x, lineStart.y], [lineEnd.x, lineEnd.y]], color: colors.fg, width: o.strokeWidth });
      else run('draw_rectangle', { x: r.x, y: r.y, width: r.width, height: r.height, corner_radius: o.shape === 'rounded' ? o.radius : 0, fill, stroke, stroke_width: o.strokeWidth });
    });
    requestRender();
  },
});

on('tool', () => (shapeDrag = null));

function snap45(a, b) {
  const dx = b.x - a.x;
  const dy = b.y - a.y;
  const angle = Math.round(Math.atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
  const len = Math.hypot(dx, dy);
  return { x: a.x + Math.cos(angle) * len, y: a.y + Math.sin(angle) * len };
}

// ---------- Gradient tool ----------

let gradDrag = null;
registerToolHandler('gradient', {
  cursor: 'crosshair',
  down(p, e) {
    if (app.doc) gradDrag = { start: p, end: p, snap: e.shiftKey };
  },
  move(p, e) {
    if (gradDrag) Object.assign(gradDrag, { end: p, snap: e.shiftKey });
  },
  up() {
    if (!gradDrag) return;
    const start = gradDrag.start;
    const end = gradDrag.snap ? snap45(start, gradDrag.end) : gradDrag.end;
    gradDrag = null;
    if (Math.hypot(end.x - start.x, end.y - start.y) < 2) return requestRender();
    const o = gradientOptions;
    const stops = o.toTransparent
      ? [
          { offset: 0, color: colors.fg },
          { offset: 1, color: 'rgba(0,0,0,0)' },
        ]
      : [
          { offset: 0, color: colors.fg },
          { offset: 1, color: colors.bg },
        ];
    run('draw_gradient', { type: o.type, start: [start.x, start.y], end: [end.x, end.y], stops });
    requestRender();
  },
});

// ---------- Paint Bucket tool ----------

registerToolHandler('bucket', {
  cursor: 'crosshair',
  down(p) {
    const d = app.doc;
    if (!d || p.x < 0 || p.y < 0 || p.x >= d.width || p.y >= d.height) return;
    run('fill_area', { x: Math.floor(p.x), y: Math.floor(p.y), color: colors.fg, tolerance: bucketOptions.tolerance, contiguous: bucketOptions.contiguous, sample_all_layers: bucketOptions.sampleAll });
  },
});

// Outlines while dragging a shape or gradient.
addOverlay((ctx, v) => {
  const t = currentTool();
  const S = (p) => [v.panX + p.x * v.zoom, v.panY + p.y * v.zoom];
  ctx.lineWidth = 1;
  if (t === 'shape' && shapeDrag) {
    const o = shapeOptions;
    ctx.setLineDash([4, 4]);
    ctx.strokeStyle = '#fff';
    ctx.beginPath();
    if (o.shape === 'line') {
      const end = shapeDrag.square ? snap45(shapeDrag.start, shapeDrag.end) : shapeDrag.end;
      ctx.moveTo(...S(shapeDrag.start));
      ctx.lineTo(...S(end));
    } else {
      const r = constrain(shapeDrag.start, shapeDrag.end, shapeDrag.square);
      const [x, y] = S(r);
      const w = r.width * v.zoom;
      const h = r.height * v.zoom;
      if (o.shape === 'ellipse') ctx.ellipse(x + w / 2, y + h / 2, w / 2, h / 2, 0, 0, Math.PI * 2);
      else ctx.rect(x, y, w, h);
    }
    ctx.stroke();
    ctx.strokeStyle = '#000';
    ctx.lineDashOffset = 4;
    ctx.stroke();
  }
  if (t === 'gradient' && gradDrag) {
    const end = gradDrag.snap ? snap45(gradDrag.start, gradDrag.end) : gradDrag.end;
    const [x1, y1] = S(gradDrag.start);
    const [x2, y2] = S(end);
    ctx.strokeStyle = '#000';
    ctx.lineWidth = 3;
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.stroke();
    ctx.strokeStyle = '#fff';
    ctx.lineWidth = 1;
    ctx.stroke();
    for (const [x, y] of [
      [x1, y1],
      [x2, y2],
    ]) {
      ctx.fillStyle = '#fff';
      ctx.fillRect(x - 3, y - 3, 6, 6);
      ctx.strokeStyle = '#000';
      ctx.strokeRect(x - 3.5, y - 3.5, 7, 7);
    }
  }
});

// ---------- Type tool ----------
// Click to start typing, or click on a text layer to edit it. The words are
// typed into a box floating over the canvas. Ctrl+Enter or clicking elsewhere
// finishes; Esc cancels.

let editor = null; // { box, layer (existing text layer or null), at: {x, y} }

function textAt(p) {
  const d = app.doc;
  // Topmost visible text layer under the click.
  for (const layer of [...d.layers].reverse()) {
    if (!layer.text || !layer.visible) continue;
    const b = textBox(layer.text);
    if (p.x >= b.x - 4 && p.x <= b.x + b.width + 4 && p.y >= b.y - 4 && p.y <= b.y + b.height + 4) return layer;
  }
  return null;
}

function currentTextStyle(layer) {
  if (layer) return { ...layer.text };
  const o = textOptions;
  return { ...TEXT_DEFAULTS, size: o.size, font: o.font, bold: o.bold, italic: o.italic, align: o.align, color: colors.fg };
}

function placeEditor() {
  if (!editor) return;
  const t = editor.style;
  const ta = editor.box;
  const z = view.zoom;
  const workspace = document.getElementById('workspace').getBoundingClientRect();
  const canvasBox = document.getElementById('view-canvas').getBoundingClientRect();
  const left = canvasBox.left - workspace.left + view.panX + t.x * z;
  ta.style.top = `${canvasBox.top - workspace.top + view.panY + t.y * z}px`;
  ta.style.font = cssFont({ ...t, size: t.size * z });
  ta.style.lineHeight = String(t.line_height);
  ta.style.color = t.color;
  ta.style.textAlign = t.align;
  // Size the box to its text.
  const lines = ta.value.split('\n');
  const g = newCanvas(1, 1).getContext('2d');
  g.font = cssFont({ ...t, size: t.size * z });
  const w = Math.max(40, ...lines.map((l) => g.measureText(l).width)) + t.size * z;
  ta.style.width = `${w}px`;
  ta.style.height = `${lines.length * t.size * z * t.line_height + 4}px`;
  ta.style.left = `${t.align === 'center' ? left - w / 2 : t.align === 'right' ? left - w : left}px`;
}

function openEditor(p) {
  const existing = textAt(p);
  const style = currentTextStyle(existing);
  if (!existing) {
    style.x = Math.round(p.x);
    style.y = Math.round(p.y - style.size * 0.6);
  }
  const ta = document.createElement('textarea');
  ta.className = 'text-editor';
  ta.spellcheck = false;
  ta.value = existing ? existing.text.text : '';
  document.getElementById('workspace').appendChild(ta);
  editor = { box: ta, layer: existing, style };
  if (existing) {
    // Hide the layer's pixels while its words are being edited.
    app.preview = { layerId: existing.id, draw: () => {} };
  }
  placeEditor();
  ta.addEventListener('input', placeEditor);
  ta.addEventListener('keydown', (e) => {
    e.stopPropagation();
    if (e.key === 'Escape') {
      e.preventDefault();
      closeEditor(false);
    } else if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      closeEditor(true);
    }
  });
  setTimeout(() => ta.focus(), 0);
  requestRender();
}

export function closeEditor(commit = true) {
  if (!editor) return;
  const { box, layer, style } = editor;
  editor = null;
  const text = box.value.replace(/\s+$/, '');
  box.remove();
  if (layer) app.preview = null;
  if (commit) {
    if (layer && text && text !== layer.text.text) run('edit_text_layer', { layer_id: layer.id, text });
    else if (layer && !text) run('delete_layer', { layer_id: layer.id });
    else if (!layer && text) {
      const { x, y, size, font, color, bold, italic, align } = style;
      run('add_text_layer', { text, x, y, size, font, color, bold, italic, align });
    }
  }
  requestRender();
}

// Applies Type tool option changes to the text being edited.
export function updateEditorStyle() {
  if (!editor) return;
  const o = textOptions;
  Object.assign(editor.style, { size: o.size, font: o.font, bold: o.bold, italic: o.italic, align: o.align, color: colors.fg });
  placeEditor();
  if (editor.layer) {
    const { size, font, bold, italic, align, color } = editor.style;
    run('edit_text_layer', { layer_id: editor.layer.id, size, font, bold, italic, align, color });
    app.preview = { layerId: editor.layer.id, draw: () => {} };
  }
  editor.box.focus();
}

registerToolHandler('text', {
  cursor: 'text',
  down(p) {
    if (!app.doc) return;
    if (editor) return closeEditor(true);
    openEditor(p);
  },
});

on('zoom', placeEditor);
on('render', placeEditor);
on('tool', (id) => id !== 'text' && closeEditor(true));
on('document', () => closeEditor(false));
on('colors', () => editor && updateEditorStyle());
on('text-options', () => editor && updateEditorStyle());

export function isEditingText() {
  return Boolean(editor);
}

// The hands-on tools: Brush, Eraser, Eyedropper, Move and Crop.
// Each tool previews its change while the mouse is down, then runs the
// matching command when you let go, so it lands in Undo like everything else.
import { app } from './document.js';
import { execute, CommandError } from './commands.js';
import { sampleColor } from './edit-commands.js';
import { Stroke } from './brush.js';
import { colors, setColor } from './colors.js';
import { brushOptions, eraserOptions, refreshOptions } from './tool-options.js';
import { registerToolHandler, addOverlay, requestRender, pointer, currentTool, isTyping } from './view.js';
import { emit, on } from './events.js';

function status(text) {
  emit('status', text);
}

function run(name, args) {
  try {
    return execute(name, args, { source: 'user' });
  } catch (err) {
    if (err instanceof CommandError) status(`Can't do that: ${err.message}`);
    else throw err;
  }
}

function activeLayerOrWarn() {
  const layer = app.doc && app.doc.activeLayer;
  if (layer && !layer.visible) {
    status('The active layer is hidden. Show it (click its eye) to work on it.');
    return null;
  }
  return layer;
}

// ---------- Brush and Eraser ----------

function strokeTool(mode) {
  let stroke = null;
  let layer = null;
  const opts = () => (mode === 'paint' ? brushOptions : eraserOptions);
  return {
    cursor: 'crosshair',
    down(p) {
      layer = activeLayerOrWarn();
      if (!layer) return;
      const o = opts();
      stroke = new Stroke(app.doc.width, app.doc.height, { size: o.size, hardness: o.hardness, opacity: o.opacity, color: colors.fg, mode });
      stroke.add(p.x, p.y);
      app.preview = { layerId: layer.id, draw: (ctx, l, x, y, w, h) => stroke.previewDraw(ctx, l, x, y, w, h) };
    },
    move(p) {
      if (stroke) stroke.add(p.x, p.y);
    },
    up() {
      if (!stroke) return;
      const s = stroke;
      stroke = null;
      app.preview = null;
      let points = s.points;
      if (points.length > 20000) points = points.filter((_, i) => i % Math.ceil(points.length / 20000) === 0);
      const o = opts();
      if (mode === 'paint') run('brush_stroke', { points, size: o.size, hardness: o.hardness, opacity: o.opacity, color: colors.fg, layer_id: layer.id });
      else run('erase_stroke', { points, size: o.size, hardness: o.hardness, opacity: o.opacity, layer_id: layer.id });
      requestRender();
    },
  };
}

registerToolHandler('brush', strokeTool('paint'));
registerToolHandler('eraser', strokeTool('erase'));

// Round outline showing the brush size under the mouse.
addOverlay((ctx, view) => {
  const t = currentTool();
  if ((t !== 'brush' && t !== 'eraser') || !pointer.inside || !pointer.screen || !app.doc) return;
  const o = t === 'brush' ? brushOptions : eraserOptions;
  const r = Math.max(1, (o.size / 2) * view.zoom);
  const { x, y } = pointer.screen;
  ctx.lineWidth = 1;
  ctx.strokeStyle = 'rgba(0,0,0,0.8)';
  ctx.beginPath();
  ctx.arc(x, y, r, 0, Math.PI * 2);
  ctx.stroke();
  ctx.strokeStyle = 'rgba(255,255,255,0.9)';
  ctx.beginPath();
  ctx.arc(x, y, r + 1, 0, Math.PI * 2);
  ctx.stroke();
});

// ---------- Eyedropper ----------

registerToolHandler('eyedropper', {
  cursor: 'crosshair',
  down(p, e) {
    this.pick(p, e);
  },
  move(p, e) {
    this.pick(p, e);
  },
  pick(p, e) {
    try {
      const c = sampleColor(p.x, p.y);
      setColor(e.altKey ? 'bg' : 'fg', c.hex);
      status(`Picked ${c.hex} as the ${e.altKey ? 'background' : 'foreground'} color`);
    } catch {}
  },
});

// ---------- Move ----------

let move = null;
registerToolHandler('move', {
  cursor: 'move',
  down(p) {
    const layer = activeLayerOrWarn();
    if (!layer) return;
    move = { layer, start: p, dx: 0, dy: 0 };
    app.preview = {
      layerId: layer.id,
      draw: (ctx, l, x, y, w, h) => {
        const z = w / l.canvas.width;
        ctx.save();
        ctx.beginPath();
        ctx.rect(x, y, w, h);
        ctx.clip();
        ctx.drawImage(l.canvas, x + move.dx * z, y + move.dy * z, w, h);
        ctx.restore();
      },
    };
  },
  move(p) {
    if (!move) return;
    move.dx = Math.round(p.x - move.start.x);
    move.dy = Math.round(p.y - move.start.y);
  },
  up() {
    if (!move) return;
    const { layer, dx, dy } = move;
    move = null;
    app.preview = null;
    if (dx || dy) run('move_layer', { dx, dy, layer_id: layer.id });
    requestRender();
  },
});

// ---------- Crop ----------

export const crop = { rect: null, dragging: null };

function normRect(a, b) {
  const d = app.doc;
  const x1 = Math.max(0, Math.min(d.width, Math.round(Math.min(a.x, b.x))));
  const y1 = Math.max(0, Math.min(d.height, Math.round(Math.min(a.y, b.y))));
  const x2 = Math.max(0, Math.min(d.width, Math.round(Math.max(a.x, b.x))));
  const y2 = Math.max(0, Math.min(d.height, Math.round(Math.max(a.y, b.y))));
  return { x: x1, y: y1, width: x2 - x1, height: y2 - y1 };
}

export function applyCrop() {
  if (!crop.rect || crop.rect.width < 1 || crop.rect.height < 1) return status('Drag on the image to choose the area to keep first.');
  const r = crop.rect;
  crop.rect = null;
  run('crop_image', r);
  status(`Cropped to ${r.width} x ${r.height}`);
  requestRender();
}

export function cancelCrop() {
  crop.rect = null;
  requestRender();
}

registerToolHandler('crop', {
  cursor: 'crosshair',
  down(p) {
    if (!app.doc) return;
    crop.dragging = { start: p };
    crop.rect = normRect(p, p);
  },
  move(p) {
    if (crop.dragging) crop.rect = normRect(crop.dragging.start, p);
  },
  up() {
    crop.dragging = null;
    if (crop.rect && (crop.rect.width < 2 || crop.rect.height < 2)) crop.rect = null;
    if (crop.rect) status(`Crop area ${crop.rect.width} x ${crop.rect.height}. Press Enter to crop, Esc to cancel.`);
  },
});

addOverlay((ctx, view) => {
  if (!crop.rect || !app.doc || currentTool() !== 'crop') return;
  const d = app.doc;
  const X = view.panX;
  const Y = view.panY;
  const z = view.zoom;
  const r = { x: X + crop.rect.x * z, y: Y + crop.rect.y * z, w: crop.rect.width * z, h: crop.rect.height * z };
  ctx.fillStyle = 'rgba(0,0,0,0.55)';
  ctx.beginPath();
  ctx.rect(X, Y, d.width * z, d.height * z);
  ctx.rect(r.x, r.y, r.w, r.h);
  ctx.fill('evenodd');
  ctx.strokeStyle = '#fff';
  ctx.lineWidth = 1;
  ctx.strokeRect(r.x + 0.5, r.y + 0.5, r.w, r.h);
  ctx.strokeStyle = 'rgba(255,255,255,0.35)';
  ctx.beginPath();
  for (const f of [1 / 3, 2 / 3]) {
    ctx.moveTo(r.x + r.w * f, r.y);
    ctx.lineTo(r.x + r.w * f, r.y + r.h);
    ctx.moveTo(r.x, r.y + r.h * f);
    ctx.lineTo(r.x + r.w, r.y + r.h * f);
  }
  ctx.stroke();
});

on('tool', (id) => {
  if (id !== 'crop') crop.rect = null;
  requestRender();
});
on('document', () => (crop.rect = null));

// ---------- keyboard ----------

document.addEventListener('keydown', (e) => {
  if (isTyping(e) || document.querySelector('dialog[open]') || !app.doc) return;
  const t = currentTool();
  if (t === 'crop' && crop.rect) {
    if (e.key === 'Enter') {
      e.preventDefault();
      applyCrop();
    } else if (e.key === 'Escape') cancelCrop();
  }
  if ((t === 'brush' || t === 'eraser') && (e.key === '[' || e.key === ']')) {
    const o = t === 'brush' ? brushOptions : eraserOptions;
    const step = o.size < 10 ? 1 : o.size < 50 ? 5 : o.size < 100 ? 10 : 25;
    o.size = Math.max(1, Math.min(500, o.size + (e.key === ']' ? step : -step)));
    refreshOptions();
    requestRender();
  }
  if (t === 'move' && e.key.startsWith('Arrow') && !e.ctrlKey) {
    e.preventDefault();
    const n = e.shiftKey ? 10 : 1;
    const dx = e.key === 'ArrowLeft' ? -n : e.key === 'ArrowRight' ? n : 0;
    const dy = e.key === 'ArrowUp' ? -n : e.key === 'ArrowDown' ? n : 0;
    run('move_layer', { dx, dy });
  }
});

// The selection tools: Marquee (rectangle or ellipse), Lasso and Magic Wand.
// Hold Shift to add to the selection, Alt to subtract, Shift+Alt to keep only
// the overlap. A plain click without dragging removes the selection.
import { app } from './document.js';
import { execute, CommandError } from './commands.js';
import { selectOptions } from './tool-options.js';
import { registerToolHandler, addOverlay, requestRender, currentTool } from './view.js';
import { emit, on } from './events.js';
import { currentSelection } from './selection.js';

function run(name, args) {
  try {
    return execute(name, args, { source: 'user' });
  } catch (err) {
    if (err instanceof CommandError) emit('status', `Can't do that: ${err.message}`);
    else throw err;
  }
}

function modeFor(e) {
  if (e.shiftKey && e.altKey) return 'intersect';
  if (e.shiftKey) return 'add';
  if (e.altKey) return 'subtract';
  return 'replace';
}

function report() {
  const s = currentSelection();
  emit('status', s ? `Selected ${s.bounds.width} x ${s.bounds.height} px` : 'Nothing selected');
}

// ---------- Marquee ----------

let drag = null; // { start, end, mode, shift }

function marqueeRect() {
  const { start, end } = drag;
  let w = end.x - start.x;
  let h = end.y - start.y;
  if (drag.square) {
    const s = Math.max(Math.abs(w), Math.abs(h));
    w = Math.sign(w || 1) * s;
    h = Math.sign(h || 1) * s;
  }
  return { x: Math.round(Math.min(start.x, start.x + w)), y: Math.round(Math.min(start.y, start.y + h)), width: Math.round(Math.abs(w)), height: Math.round(Math.abs(h)) };
}

registerToolHandler('marquee', {
  cursor: 'crosshair',
  down(p, e) {
    if (!app.doc) return;
    drag = { start: p, end: p, mode: modeFor(e), square: false };
  },
  move(p, e) {
    if (!drag) return;
    drag.end = p;
    // Shift while starting a fresh selection keeps it square/circular.
    drag.square = e.shiftKey && drag.mode === 'replace';
  },
  up() {
    if (!drag) return;
    const r = marqueeRect();
    const mode = drag.mode;
    drag = null;
    if (r.width < 1 || r.height < 1) {
      if (mode === 'replace') run('deselect', {});
    } else {
      const cmd = selectOptions.shape === 'ellipse' ? 'select_ellipse' : 'select_rectangle';
      run(cmd, { ...r, mode, feather: selectOptions.feather || undefined });
    }
    report();
    requestRender();
  },
});

// ---------- Lasso ----------

let lasso = null; // { points, mode }

registerToolHandler('lasso', {
  cursor: 'crosshair',
  down(p, e) {
    if (!app.doc) return;
    lasso = { points: [[p.x, p.y]], mode: modeFor(e) };
  },
  move(p) {
    if (!lasso) return;
    const [lx, ly] = lasso.points.at(-1);
    if (Math.hypot(p.x - lx, p.y - ly) >= 1.5) lasso.points.push([p.x, p.y]);
  },
  up() {
    if (!lasso) return;
    let { points, mode } = lasso;
    lasso = null;
    if (points.length < 3) {
      if (mode === 'replace') run('deselect', {});
    } else {
      if (points.length > 20000) points = points.filter((_, i) => i % Math.ceil(points.length / 20000) === 0);
      run('select_polygon', { points: points.map(([x, y]) => [Math.round(x * 10) / 10, Math.round(y * 10) / 10]), mode, feather: selectOptions.feather || undefined });
    }
    report();
    requestRender();
  },
});

// ---------- Magic Wand ----------

registerToolHandler('wand', {
  cursor: 'crosshair',
  down(p, e) {
    if (!app.doc) return;
    const d = app.doc;
    if (p.x < 0 || p.y < 0 || p.x >= d.width || p.y >= d.height) return;
    run('select_color', {
      x: Math.floor(p.x),
      y: Math.floor(p.y),
      tolerance: selectOptions.tolerance,
      contiguous: selectOptions.contiguous,
      sample_all_layers: selectOptions.sampleAll,
      mode: modeFor(e),
      feather: selectOptions.feather || undefined,
    });
    report();
  },
});

// ---------- outlines while dragging ----------

addOverlay((ctx, view) => {
  const t = currentTool();
  const toScreen = (x, y) => [view.panX + x * view.zoom, view.panY + y * view.zoom];
  ctx.lineWidth = 1;
  ctx.setLineDash([4, 4]);
  if (t === 'marquee' && drag) {
    const r = marqueeRect();
    const [x, y] = toScreen(r.x, r.y);
    const w = r.width * view.zoom;
    const h = r.height * view.zoom;
    ctx.beginPath();
    if (selectOptions.shape === 'ellipse') ctx.ellipse(x + w / 2, y + h / 2, w / 2, h / 2, 0, 0, Math.PI * 2);
    else ctx.rect(x + 0.5, y + 0.5, w, h);
  } else if (t === 'lasso' && lasso) {
    ctx.beginPath();
    lasso.points.forEach(([px, py], i) => {
      const [x, y] = toScreen(px, py);
      i ? ctx.lineTo(x, y) : ctx.moveTo(x, y);
    });
  } else return;
  ctx.strokeStyle = '#fff';
  ctx.stroke();
  ctx.strokeStyle = '#000';
  ctx.lineDashOffset = 4;
  ctx.stroke();
});

on('tool', () => {
  drag = null;
  lasso = null;
});

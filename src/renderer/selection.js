// Selections: the "marching ants" area that limits where painting, filters
// and adjustments land. A selection is a greyscale mask the size of the image:
// fully selected pixels are opaque, unselected ones transparent, and feathered
// edges in between.
import { app, newCanvas, markChanged } from './document.js';
import { record } from './history.js';
import { emit } from './events.js';

export function currentSelection() {
  return (app.doc && app.doc.selection) || null;
}

export function blankMask(w = app.doc.width, h = app.doc.height) {
  return newCanvas(w, h);
}

// Builds the selection record (mask + bounds + outline) for a mask canvas.
// Returns null if nothing is selected.
export function makeSelection(mask) {
  const g = mask.getContext('2d', { willReadFrequently: true });
  const { data } = g.getImageData(0, 0, mask.width, mask.height);
  const w = mask.width;
  const h = mask.height;
  let minX = w,
    minY = h,
    maxX = -1,
    maxY = -1,
    count = 0;
  for (let y = 0; y < h; y++) {
    const row = y * w * 4;
    for (let x = 0; x < w; x++) {
      if (data[row + x * 4 + 3] > 0) {
        count++;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
      }
    }
  }
  if (maxX < 0) return null;
  const bounds = { x: minX, y: minY, width: maxX - minX + 1, height: maxY - minY + 1 };
  return { mask, bounds, pixels: count, outline: outlinePath(data, w, h, bounds), alpha: null };
}

// Traces the edge between selected (alpha >= 128) and unselected pixels.
// The edge pieces are joined into closed outlines, so the marching ants flow
// smoothly around curves instead of restarting at every pixel step.
function outlinePath(data, w, h, b) {
  const path = new Path2D();
  const x0 = b.x;
  const y0 = b.y;
  const bw = b.width;
  const bh = b.height;
  const W = bw + 1; // corners of pixels in the box, per row
  const H = bh + 1;
  // For each pixel corner: bit 1 = an edge runs from it to the right,
  // bit 2 = an edge runs from it downward.
  const edges = new Uint8Array(W * H);
  let left = 0;
  // Which pixels are selected, one row at a time, with an empty pixel on each side.
  let above = new Uint8Array(bw + 2);
  let row = new Uint8Array(bw + 2);
  for (let vy = 0; vy < H; vy++) {
    row.fill(0);
    if (vy < bh) {
      const base = ((y0 + vy) * w + x0) * 4 + 3;
      for (let i = 0; i < bw; i++) row[i + 1] = data[base + i * 4] >= 128 ? 1 : 0;
    }
    for (let vx = 0; vx < W; vx++) {
      let e = 0;
      if (vx < bw && above[vx + 1] !== row[vx + 1]) e |= 1;
      if (vy < bh && row[vx] !== row[vx + 1]) e |= 2;
      if (e) {
        edges[vy * W + vx] = e;
        left += (e & 1) + (e >> 1);
      }
    }
    [above, row] = [row, above];
  }
  // Walk along the edges, turning only at corners, until every edge is used.
  // Directions: 0 right, 1 left, 2 down, 3 up.
  let scan = 0;
  while (left > 0) {
    while (!edges[scan]) scan++;
    let vx = scan % W;
    let vy = (scan - vx) / W;
    const sx = vx;
    const sy = vy;
    path.moveTo(x0 + vx, y0 + vy);
    let dir = -1;
    for (;;) {
      const v = vy * W + vx;
      const right = edges[v] & 1;
      const back = vx > 0 && edges[v - 1] & 1;
      const down = edges[v] & 2;
      const up = vy > 0 && edges[v - W] & 2;
      let next;
      if (dir === 0 && right) next = 0; // keep going straight when possible
      else if (dir === 1 && back) next = 1;
      else if (dir === 2 && down) next = 2;
      else if (dir === 3 && up) next = 3;
      else next = right ? 0 : back ? 1 : down ? 2 : up ? 3 : -1;
      if (next < 0) break;
      if (dir >= 0 && next !== dir) path.lineTo(x0 + vx, y0 + vy); // a corner
      if (next === 0) (edges[v] &= ~1), vx++;
      else if (next === 1) (edges[v - 1] &= ~1), vx--;
      else if (next === 2) (edges[v] &= ~2), vy++;
      else (edges[v - W] &= ~2), vy--;
      left--;
      dir = next;
    }
    path.lineTo(x0 + vx, y0 + vy);
    if (vx === sx && vy === sy) path.closePath();
  }
  return path;
}

// The selection's alpha values (0-255) as one array, for pixel-level work.
export function selectionAlpha(sel = currentSelection()) {
  if (!sel) return null;
  if (!sel.alpha) {
    const { data } = sel.mask.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, sel.mask.width, sel.mask.height);
    const a = new Uint8ClampedArray(data.length / 4);
    for (let i = 0; i < a.length; i++) a[i] = data[i * 4 + 3];
    sel.alpha = a;
  }
  return sel.alpha;
}

// Changes the selection and records it for Undo.
export function setSelection(sel, label = 'Selection') {
  const d = app.doc;
  const before = d.selection || null;
  const apply = (s) => {
    d.selection = s;
    emit('selection', s);
    markChanged({ edit: false });
  };
  apply(sel);
  const bytes = sel ? sel.mask.width * sel.mask.height * 5 : 0;
  record({ label, bytes, undo: () => apply(before), redo: () => apply(sel) });
  return sel;
}

// Drops the selection without an undo step (used when the image changes size).
export function dropSelection() {
  if (app.doc && app.doc.selection) {
    app.doc.selection = null;
    emit('selection', null);
  }
}

// Combines a new shape mask with the current selection.
// mode: replace | add | subtract | intersect
export function combineMasks(shape, mode = 'replace') {
  const current = currentSelection();
  if (mode === 'replace' || !current) {
    if (mode === 'subtract' || mode === 'intersect') return blankMask();
    return shape;
  }
  const out = blankMask();
  const g = out.getContext('2d');
  g.drawImage(current.mask, 0, 0);
  g.globalCompositeOperation = { add: 'source-over', subtract: 'destination-out', intersect: 'destination-in' }[mode] || 'source-over';
  g.drawImage(shape, 0, 0);
  return out;
}

export function featherMask(mask, radius) {
  if (!radius) return mask;
  const out = blankMask(mask.width, mask.height);
  const g = out.getContext('2d');
  g.filter = `blur(${radius / 2}px)`;
  g.drawImage(mask, 0, 0);
  return out;
}

export function invertMask(mask) {
  const out = blankMask(mask.width, mask.height);
  const g = out.getContext('2d');
  g.fillStyle = '#000';
  g.fillRect(0, 0, out.width, out.height);
  g.globalCompositeOperation = 'destination-out';
  g.drawImage(mask, 0, 0);
  return out;
}

// After a layer has been painted, keeps the change only inside the selection:
// result = before * (1 - mask) + after * mask.
// `before` holds the pixels of `area` ({ x, y, w, h }, the whole layer if left
// out) as they were; only that area is touched.
export function clipToSelection(layer, before, area = { x: 0, y: 0, w: layer.canvas.width, h: layer.canvas.height }) {
  const sel = currentSelection();
  if (!sel || sel.mask.width !== layer.canvas.width || sel.mask.height !== layer.canvas.height) return;
  const inside = newCanvas(area.w, area.h);
  const gi = inside.getContext('2d');
  gi.drawImage(layer.canvas, -area.x, -area.y);
  gi.globalCompositeOperation = 'destination-in';
  gi.drawImage(sel.mask, -area.x, -area.y);
  const ctx = layer.ctx;
  ctx.save();
  ctx.putImageData(before, area.x, area.y);
  ctx.beginPath();
  ctx.rect(area.x, area.y, area.w, area.h);
  ctx.clip();
  ctx.globalCompositeOperation = 'destination-out';
  ctx.drawImage(sel.mask, 0, 0);
  ctx.globalCompositeOperation = 'lighter';
  ctx.drawImage(inside, area.x, area.y);
  ctx.restore();
}

// Same idea for raw pixels (used by live previews): blends `changed` into
// `original` according to the selection, in place on `changed`.
export function blendWithSelection(original, changed) {
  const a = selectionAlpha();
  if (!a || a.length * 4 !== changed.length) return;
  for (let p = 0, i = 0; p < a.length; p++, i += 4) {
    const m = a[p];
    if (m === 255) continue;
    if (m === 0) {
      changed[i] = original[i];
      changed[i + 1] = original[i + 1];
      changed[i + 2] = original[i + 2];
      changed[i + 3] = original[i + 3];
      continue;
    }
    const k = m / 255;
    for (let c = 0; c < 4; c++) changed[i + c] = original[i + c] + (changed[i + c] - original[i + c]) * k;
  }
}

// A copy of `source` with everything outside the selection made transparent.
export function maskedCopy(source) {
  const sel = currentSelection();
  const out = newCanvas(source.width, source.height);
  const g = out.getContext('2d');
  g.drawImage(source, 0, 0);
  if (sel) {
    g.globalCompositeOperation = 'destination-in';
    g.drawImage(sel.mask, 0, 0);
  }
  return out;
}

// Magic wand: selects pixels whose color is within `tolerance` (0-255) of the
// clicked pixel. Contiguous = only the connected area.
export function colorRangeMask(imageData, x, y, tolerance, contiguous) {
  const { data, width: w, height: h } = imageData;
  const mask = blankMask(w, h);
  const out = new ImageData(w, h);
  const o = out.data;
  x = Math.floor(x);
  y = Math.floor(y);
  if (x < 0 || y < 0 || x >= w || y >= h) return mask;
  const s = (y * w + x) * 4;
  const r0 = data[s],
    g0 = data[s + 1],
    b0 = data[s + 2],
    a0 = data[s + 3];
  const match = (p) => {
    const i = p * 4;
    return (
      Math.abs(data[i + 3] - a0) <= tolerance &&
      (a0 === 0 && data[i + 3] === 0 ? true : Math.abs(data[i] - r0) <= tolerance && Math.abs(data[i + 1] - g0) <= tolerance && Math.abs(data[i + 2] - b0) <= tolerance)
    );
  };
  const mark = (p) => {
    o[p * 4 + 3] = 255;
  };
  if (!contiguous) {
    for (let p = 0; p < w * h; p++) if (match(p)) mark(p);
  } else {
    const seen = new Uint8Array(w * h);
    const stack = [y * w + x];
    seen[y * w + x] = 1;
    while (stack.length) {
      const p = stack.pop();
      if (!match(p)) continue;
      mark(p);
      const px = p % w;
      if (px > 0 && !seen[p - 1]) (seen[p - 1] = 1), stack.push(p - 1);
      if (px < w - 1 && !seen[p + 1]) (seen[p + 1] = 1), stack.push(p + 1);
      if (p >= w && !seen[p - w]) (seen[p - w] = 1), stack.push(p - w);
      if (p < w * (h - 1) && !seen[p + w]) (seen[p + w] = 1), stack.push(p + w);
    }
  }
  mask.getContext('2d').putImageData(out, 0, 0);
  return mask;
}

// Marching ants, drawn by the view on top of the image.
let antsOffset = 0;
setInterval(() => {
  if (currentSelection()) {
    antsOffset = (antsOffset + 1) % 8;
    emit('overlay');
  }
}, 120);

export function drawSelectionOutline(ctx, view, dpr) {
  const sel = currentSelection();
  if (!sel) return;
  ctx.save();
  ctx.setTransform(dpr * view.zoom, 0, 0, dpr * view.zoom, dpr * view.panX, dpr * view.panY);
  ctx.lineWidth = 1 / view.zoom;
  ctx.setLineDash([4 / view.zoom, 4 / view.zoom]);
  ctx.strokeStyle = '#fff';
  ctx.lineDashOffset = antsOffset / view.zoom;
  ctx.stroke(sel.outline);
  ctx.strokeStyle = '#000';
  ctx.lineDashOffset = (antsOffset + 4) / view.zoom;
  ctx.stroke(sel.outline);
  ctx.restore();
}

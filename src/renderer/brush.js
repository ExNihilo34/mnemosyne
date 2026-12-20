// The brush engine, shared by the Brush and Eraser tools and the AI's
// brush_stroke / erase_stroke commands.
//
// A stroke is built from many overlapping round "dabs" along the mouse path.
// It's drawn onto its own see-through canvas first, so the stroke's opacity
// is even (overlapping dabs don't get darker), then combined with the layer.
import { newCanvas } from './document.js';
import { currentSelection } from './selection.js';

function makeDab(size, hardness, color) {
  const d = Math.max(1, Math.ceil(size)) + 2;
  const c = newCanvas(d, d);
  const g = c.getContext('2d');
  const r = size / 2;
  const cx = d / 2;
  if (hardness >= 0.99 || size < 3) {
    g.fillStyle = color;
    g.beginPath();
    g.arc(cx, cx, Math.max(0.5, r), 0, Math.PI * 2);
    g.fill();
  } else {
    // The soft edge fades the same colour to transparent, so read its RGB values.
    const tmp = newCanvas(1, 1).getContext('2d');
    tmp.fillStyle = color;
    tmp.fillRect(0, 0, 1, 1);
    const [R, G, B] = tmp.getImageData(0, 0, 1, 1).data;
    const grad2 = g.createRadialGradient(cx, cx, 0, cx, cx, r);
    grad2.addColorStop(0, `rgba(${R},${G},${B},1)`);
    grad2.addColorStop(Math.max(0, Math.min(0.99, hardness)), `rgba(${R},${G},${B},1)`);
    grad2.addColorStop(1, `rgba(${R},${G},${B},0)`);
    g.fillStyle = grad2;
    g.fillRect(0, 0, d, d);
  }
  return c;
}

export class Stroke {
  // mode: 'paint' or 'erase'
  constructor(width, height, { size = 20, hardness = 0.8, color = '#000000', opacity = 1, mode = 'paint' } = {}) {
    this.size = size;
    this.opacity = opacity;
    this.mode = mode;
    this.canvas = newCanvas(width, height);
    this.ctx = this.canvas.getContext('2d');
    this.dab = makeDab(size, hardness, mode === 'erase' ? '#000000' : color);
    this.spacing = Math.max(0.5, size * 0.12);
    this.last = null;
    this.leftover = 0;
    this.points = [];
    this.box = null; // the rectangle the dabs have covered so far: [left, top, right, bottom]
  }

  stamp(x, y) {
    const half = this.dab.width / 2;
    this.ctx.drawImage(this.dab, x - half, y - half);
    const b = this.box;
    if (!b) this.box = [x - half, y - half, x + half, y + half];
    else {
      if (x - half < b[0]) b[0] = x - half;
      if (y - half < b[1]) b[1] = y - half;
      if (x + half > b[2]) b[2] = x + half;
      if (y + half > b[3]) b[3] = y + half;
    }
  }

  // Where the stroke painted, so only that part of the layer has to be
  // remembered for Undo (with a pixel to spare on each side).
  bounds() {
    const b = this.box;
    return b ? { x: Math.floor(b[0]) - 1, y: Math.floor(b[1]) - 1, w: Math.ceil(b[2] - b[0]) + 3, h: Math.ceil(b[3] - b[1]) + 3 } : { x: 0, y: 0, w: 0, h: 0 };
  }

  add(x, y) {
    this.points.push([Math.round(x * 10) / 10, Math.round(y * 10) / 10]);
    if (!this.last) {
      this.stamp(x, y);
      this.last = [x, y];
      return;
    }
    const [lx, ly] = this.last;
    const dist = Math.hypot(x - lx, y - ly);
    let t = this.spacing - this.leftover;
    while (t <= dist) {
      const k = t / dist;
      this.stamp(lx + (x - lx) * k, ly + (y - ly) * k);
      t += this.spacing;
    }
    this.leftover = dist - (t - this.spacing);
    this.last = [x, y];
  }

  addAll(points) {
    for (const [x, y] of points) this.add(x, y);
  }

  // Combines the finished stroke with a layer.
  applyTo(layerCtx) {
    layerCtx.save();
    layerCtx.globalAlpha = this.opacity;
    layerCtx.globalCompositeOperation = this.mode === 'erase' ? 'destination-out' : 'source-over';
    layerCtx.drawImage(this.canvas, 0, 0);
    layerCtx.restore();
  }

  // The stroke limited to the current selection (for the on-screen preview;
  // the finished stroke is clipped by the command itself).
  clipped() {
    const sel = currentSelection();
    if (!sel || sel.mask.width !== this.canvas.width || sel.mask.height !== this.canvas.height) return this.canvas;
    if (!this.clip || this.clip.width !== this.canvas.width || this.clip.height !== this.canvas.height) this.clip = newCanvas(this.canvas.width, this.canvas.height);
    const g = this.clip.getContext('2d');
    g.globalCompositeOperation = 'copy';
    g.drawImage(this.canvas, 0, 0);
    g.globalCompositeOperation = 'destination-in';
    g.drawImage(sel.mask, 0, 0);
    g.globalCompositeOperation = 'source-over';
    return this.clip;
  }

  // Draws layer + stroke on screen while the mouse is still down.
  previewDraw(ctx, layer, x, y, w, h) {
    const stroke = this.clipped();
    if (this.mode === 'paint') {
      ctx.drawImage(layer.canvas, x, y, w, h);
      const a = ctx.globalAlpha;
      ctx.globalAlpha = a * this.opacity;
      ctx.drawImage(stroke, x, y, w, h);
      ctx.globalAlpha = a;
      return;
    }
    if (!this.scratch || this.scratch.width !== layer.canvas.width || this.scratch.height !== layer.canvas.height) {
      this.scratch = newCanvas(layer.canvas.width, layer.canvas.height);
    }
    const s = this.scratch.getContext('2d');
    s.globalCompositeOperation = 'copy';
    s.drawImage(layer.canvas, 0, 0);
    s.globalCompositeOperation = 'destination-out';
    s.globalAlpha = this.opacity;
    s.drawImage(stroke, 0, 0);
    s.globalAlpha = 1;
    s.globalCompositeOperation = 'source-over';
    ctx.drawImage(this.scratch, x, y, w, h);
  }
}

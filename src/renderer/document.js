// The image being edited: its size and its stack of layers.
// Each layer is its own transparent canvas; the view stacks them on screen.
import { emit } from './events.js';

let nextLayerId = 1;

// The biggest image Mnemosyne works with: 100 megapixels (for example
// 12,000 x 8,000), at most 16,000 pixels on a side. Bigger ones would need
// several gigabytes of memory and could make the program stop working.
export const MAX_SIDE = 16000;
export const MAX_PIXELS = 100_000_000;

// Says what's wrong with an image size, or null if it's fine.
export function sizeProblem(w, h) {
  if (!(w >= 1 && h >= 1)) return 'the size must be at least 1 x 1 pixel';
  if (w > MAX_SIDE || h > MAX_SIDE) return `the longest side Mnemosyne supports is ${MAX_SIDE.toLocaleString('en-US')} pixels`;
  if (w * h > MAX_PIXELS) return `that would be ${Math.round((w * h) / 1e6)} megapixels, and Mnemosyne supports up to ${MAX_PIXELS / 1e6}`;
  return null;
}

export class Layer {
  constructor(name, width, height) {
    this.id = `layer-${nextLayerId++}`;
    this.name = name;
    this.visible = true;
    this.opacity = 1;
    this.blendMode = 'normal';
    this.text = null; // settings of an editable text layer (see text-shapes.js)
    this.canvas = document.createElement('canvas');
    this.canvas.width = width;
    this.canvas.height = height;
    this.ctx = this.canvas.getContext('2d', { willReadFrequently: true });
  }

  // Swaps in a different canvas (used when the image is cropped, resized or rotated).
  setCanvas(canvas) {
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d', { willReadFrequently: true });
  }

  snapshot() {
    return this.ctx.getImageData(0, 0, this.canvas.width, this.canvas.height);
  }

  restore(imageData) {
    this.ctx.putImageData(imageData, 0, 0);
  }

  isEmpty() {
    const data = this.snapshot().data;
    for (let i = 3; i < data.length; i += 4) if (data[i] !== 0) return false;
    return true;
  }
}

export class ImageDocument {
  constructor({ width, height, name = 'Untitled', background = 'white' }) {
    this.width = width;
    this.height = height;
    this.name = name;
    this.path = null; // where it was last saved or opened from
    this.dirty = false;
    this.changes = 0; // counts edits, so a save knows if more came in while it was writing
    this.selection = null; // see selection.js
    this.layers = []; // bottom to top
    const bg = new Layer('Background', width, height);
    if (background && background !== 'transparent') {
      bg.ctx.fillStyle = background;
      bg.ctx.fillRect(0, 0, width, height);
    }
    this.layers.push(bg);
    this.activeLayerId = bg.id;
  }

  get activeLayer() {
    return this.getLayer(this.activeLayerId);
  }

  getLayer(id) {
    return this.layers.find((l) => l.id === id) || null;
  }

  indexOf(id) {
    return this.layers.findIndex((l) => l.id === id);
  }

  // Flattens all visible layers into one canvas (for saving or for the AI to look at).
  composite({ maxSize = null, background = null } = {}) {
    let scale = 1;
    if (maxSize) scale = Math.min(1, maxSize / Math.max(this.width, this.height));
    const out = document.createElement('canvas');
    out.width = Math.max(1, Math.round(this.width * scale));
    out.height = Math.max(1, Math.round(this.height * scale));
    const ctx = out.getContext('2d');
    if (background) {
      ctx.fillStyle = background;
      ctx.fillRect(0, 0, out.width, out.height);
    }
    ctx.imageSmoothingQuality = 'high';
    for (const layer of this.layers) {
      if (!layer.visible || layer.opacity <= 0) continue;
      ctx.globalAlpha = layer.opacity;
      ctx.globalCompositeOperation = compositeOp(layer.blendMode);
      ctx.drawImage(layer.canvas, 0, 0, out.width, out.height);
    }
    ctx.globalAlpha = 1;
    ctx.globalCompositeOperation = 'source-over';
    return { canvas: out, scale };
  }

  describe() {
    return {
      name: this.name,
      width: this.width,
      height: this.height,
      active_layer_id: this.activeLayerId,
      layers: this.layers
        .map((l, i) => ({ id: l.id, name: l.name, visible: l.visible, opacity: l.opacity, blend_mode: l.blendMode, position_from_bottom: i, ...(l.text ? { text: { words: l.text.text, x: l.text.x, y: l.text.y, size: l.text.size, font: l.text.font, color: l.text.color, align: l.text.align } } : {}) }))
        .reverse(),
      selection: this.selection ? { ...this.selection.bounds, note: 'Painting, filters and adjustments only change pixels inside the selection.' } : null,
    };
  }
}

// Layer blend modes, by the names people know from other editors, mapped to
// the canvas's built-in compositing operations.
export const BLEND_MODES = {
  normal: 'source-over',
  multiply: 'multiply',
  screen: 'screen',
  overlay: 'overlay',
  darken: 'darken',
  lighten: 'lighten',
  'color-dodge': 'color-dodge',
  'color-burn': 'color-burn',
  'hard-light': 'hard-light',
  'soft-light': 'soft-light',
  difference: 'difference',
  exclusion: 'exclusion',
  hue: 'hue',
  saturation: 'saturation',
  color: 'color',
  luminosity: 'luminosity',
};

export function compositeOp(mode) {
  return BLEND_MODES[mode] || 'source-over';
}

// The one document open in the app (multiple tabs can come later).
// `preview` lets a tool show a change on screen before it's applied
// (a brush stroke in progress, an adjustment being tried out, a layer being moved):
// { layerId, draw(ctx, layer, x, y, w, h) }
export const app = { doc: null, preview: null };

export function newCanvas(width, height) {
  const c = document.createElement('canvas');
  c.width = width;
  c.height = height;
  return c;
}

export function setDocument(doc) {
  app.doc = doc;
  emit('document', doc);
  emit('layers', doc);
}

// Tells the screen and panels to update. `edit: false` for changes that aren't
// edits to the image itself (like picking a different layer).
export function markChanged({ layers = false, edit = true } = {}) {
  if (!app.doc) return;
  if (edit) {
    app.doc.dirty = true;
    app.doc.changes++;
  }
  emit('render');
  if (layers) emit('layers', app.doc);
  emit('title');
}

// Editing commands added in v0.3: brush and eraser strokes, color sampling,
// moving layers, cropping, resizing, rotating, flipping and color adjustments.
// Like every command, each one is usable from the menus/tools and by the AI.
import { app, newCanvas, markChanged, sizeProblem } from './document.js';
import { defineCommand, CommandError, doc, targetLayer, paint, editPixels, P, obj } from './commands.js';
import { record } from './history.js';
import { emit } from './events.js';
import { Stroke } from './brush.js';
import { toHex } from './colors.js';
import { currentSelection, maskedCopy, makeSelection, setSelection } from './selection.js';
import { grouped } from './history.js';

const pointsSpec = { type: 'array', minItems: 1, maxItems: 20000, items: P.point, description: 'The path of the stroke as [x, y] points in image pixels, in order.' };
const brushSize = { type: 'number', minimum: 1, maximum: 2000, description: 'Brush diameter in pixels. Default 20.' };
const hardness = { type: 'number', minimum: 0, maximum: 1, description: 'Edge softness: 0 = very soft and airbrushed, 1 = crisp edge. Default 0.8.' };

// ---------- brush and eraser ----------

defineCommand({
  name: 'brush_stroke',
  label: 'Brush',
  ai: true,
  draws: true,
  description:
    'Paints a natural brush stroke along a path, like the Brush tool. Soft brushes (low hardness) are great for shading, glows, fur, clouds and blending; give many points for curves.',
  params: obj({ points: pointsSpec, size: brushSize, hardness, color: { ...P.fill, description: 'Paint color (CSS color). Default black.' }, opacity: P.opacity, layer_id: P.layer_id }, ['points']),
  run: (a) => {
    const layer = targetLayer(a);
    const s = new Stroke(layer.canvas.width, layer.canvas.height, { size: a.size ?? 20, hardness: a.hardness ?? 0.8, color: a.color || '#000000', opacity: a.opacity ?? 1 });
    s.addAll(a.points);
    paint(layer, 'Brush', (ctx) => s.applyTo(ctx), { bounds: s.bounds() });
  },
});

defineCommand({
  name: 'erase_stroke',
  label: 'Eraser',
  ai: true,
  description: 'Erases along a path, like the Eraser tool, making those pixels transparent on the layer.',
  params: obj({ points: pointsSpec, size: brushSize, hardness, opacity: { ...P.opacity, description: 'How strongly to erase, 0 to 1. Default 1.' }, layer_id: P.layer_id }, ['points']),
  run: (a) => {
    const layer = targetLayer(a);
    const s = new Stroke(layer.canvas.width, layer.canvas.height, { size: a.size ?? 20, hardness: a.hardness ?? 0.8, opacity: a.opacity ?? 1, mode: 'erase' });
    s.addAll(a.points);
    paint(layer, 'Eraser', (ctx) => s.applyTo(ctx), { bounds: s.bounds() });
  },
});

// ---------- color sampling ----------

export function sampleColor(x, y, { layerOnly = null } = {}) {
  const d = doc();
  x = Math.floor(x);
  y = Math.floor(y);
  if (x < 0 || y < 0 || x >= d.width || y >= d.height) throw new CommandError('that point is outside the image');
  let px;
  if (layerOnly) px = layerOnly.ctx.getImageData(x, y, 1, 1).data;
  else {
    const c = newCanvas(1, 1).getContext('2d', { willReadFrequently: true });
    for (const l of d.layers) {
      if (!l.visible || l.opacity <= 0) continue;
      c.globalAlpha = l.opacity;
      c.drawImage(l.canvas, x, y, 1, 1, 0, 0, 1, 1);
    }
    px = c.getImageData(0, 0, 1, 1).data;
  }
  return { hex: toHex(px[0], px[1], px[2]), rgba: `rgba(${px[0]},${px[1]},${px[2]},${Math.round((px[3] / 255) * 100) / 100})` };
}

defineCommand({
  name: 'sample_color',
  label: 'Eyedropper',
  ai: true,
  description: 'Reads the exact color at a point, like the Eyedropper tool. Useful for matching colors already in the image.',
  params: obj({ x: P.x, y: P.y, layer_id: { type: 'string', description: 'Read from this layer only. Leave out to read the visible image.' } }, ['x', 'y']),
  run: (a) => sampleColor(a.x, a.y, { layerOnly: a.layer_id ? targetLayer(a) : null }),
});

// ---------- move ----------

defineCommand({
  name: 'move_layer',
  label: 'Move',
  ai: true,
  description:
    'Shifts everything on a layer by dx pixels to the right and dy pixels down (negative numbers move left/up). If part of the image is selected, only the selected pixels move (and the selection moves with them). Parts moved past the image edge are cut off.',
  params: obj({ dx: { type: 'number', description: 'Pixels to move right (negative = left).' }, dy: { type: 'number', description: 'Pixels to move down (negative = up).' }, layer_id: P.layer_id }, ['dx', 'dy']),
  run: (a) => {
    const layer = targetLayer(a);
    const dx = Math.round(a.dx);
    const dy = Math.round(a.dy);
    const sel = currentSelection();
    if (!sel) {
      const copy = newCanvas(layer.canvas.width, layer.canvas.height);
      copy.getContext('2d').drawImage(layer.canvas, 0, 0);
      paint(layer, 'Move', (ctx) => {
        ctx.clearRect(0, 0, layer.canvas.width, layer.canvas.height);
        ctx.drawImage(copy, dx, dy);
      });
      return;
    }
    grouped('Move', () => {
      const piece = maskedCopy(layer.canvas);
      paint(
        layer,
        'Move',
        (ctx) => {
          ctx.globalCompositeOperation = 'destination-out';
          ctx.drawImage(sel.mask, 0, 0);
          ctx.globalCompositeOperation = 'source-over';
          ctx.drawImage(piece, dx, dy);
        },
        { clip: false }
      );
      const moved = newCanvas(sel.mask.width, sel.mask.height);
      moved.getContext('2d').drawImage(sel.mask, dx, dy);
      setSelection(makeSelection(moved), 'Move');
    });
  },
});

// ---------- whole-image changes (crop, resize, rotate, flip) ----------

// Replaces every layer's canvas with a new one, remembering the old ones for undo.
function transformDocument(label, newW, newH, drawFn, mapText = () => null) {
  const d = doc();
  const tooBig = sizeProblem(newW, newH);
  if (tooBig) throw new CommandError(tooBig);
  const before = { w: d.width, h: d.height, pairs: d.layers.map((l) => [l, l.canvas, l.text]), selection: d.selection };
  const after = d.layers.map((l) => {
    const c = newCanvas(newW, newH);
    const g = c.getContext('2d');
    g.imageSmoothingQuality = 'high';
    drawFn(g, l.canvas, l);
    return [l, c, l.text ? mapText({ ...l.text }) : null];
  });
  const apply = (w, h, pairs, selection = null) => {
    d.width = w;
    d.height = h;
    for (const [l, c, text] of pairs) {
      l.setCanvas(c);
      l.text = text || null;
    }
    d.selection = selection; // a selection doesn't survive a change of image size
    emit('selection', selection);
    emit('resized');
    markChanged({ layers: true });
  };
  apply(newW, newH, after);
  const bytes = (before.w * before.h + newW * newH) * 4 * d.layers.length;
  record({ label, bytes, undo: () => apply(before.w, before.h, before.pairs, before.selection), redo: () => apply(newW, newH, after) });
  return { width: newW, height: newH };
}

const sizeSpec = (what) => ({ type: 'integer', minimum: 1, maximum: 16000, description: `New ${what} in pixels.` });

defineCommand({
  name: 'crop_image',
  label: 'Crop',
  ai: true,
  description: 'Crops the whole image (every layer) to a rectangle. x/y is the top-left corner of the area to keep. Only do this when asked.',
  params: obj({ x: P.x, y: P.y, width: sizeSpec('width'), height: sizeSpec('height') }, ['x', 'y', 'width', 'height']),
  run: (a) => {
    const d = doc();
    const x = Math.max(0, Math.round(a.x));
    const y = Math.max(0, Math.round(a.y));
    const w = Math.min(d.width - x, Math.round(a.width));
    const h = Math.min(d.height - y, Math.round(a.height));
    if (w < 1 || h < 1) throw new CommandError('the crop area is outside the image');
    return transformDocument('Crop', w, h, (g, old) => g.drawImage(old, -x, -y), (t) => ({ ...t, x: t.x - x, y: t.y - y }));
  },
});

defineCommand({
  name: 'resize_image',
  label: 'Image Size',
  ai: true,
  description: 'Scales the whole image (every layer) to a new size in pixels, stretching the content. Only do this when asked.',
  params: obj({ width: sizeSpec('width'), height: sizeSpec('height') }, ['width', 'height']),
  run: (a) =>
    transformDocument('Image Size', a.width, a.height, (g, old) => {
      // Shrinking a lot in one go looks rough, so halve step by step first.
      let src = old;
      while (src.width / 2 >= a.width && src.height / 2 >= a.height) {
        const half = newCanvas(Math.round(src.width / 2), Math.round(src.height / 2));
        const hg = half.getContext('2d');
        hg.imageSmoothingQuality = 'high';
        hg.drawImage(src, 0, 0, half.width, half.height);
        src = half;
      }
      g.drawImage(src, 0, 0, a.width, a.height);
    }, scaleText(a.width / doc().width, a.height / doc().height)),
});

// Text stays editable when the image is scaled evenly.
function scaleText(sx, sy) {
  return (t) => (Math.abs(sx - sy) < 0.01 ? { ...t, x: t.x * sx, y: t.y * sy, size: t.size * sx, outline_width: t.outline_width * sx } : null);
}

const ANCHORS = ['top-left', 'top', 'top-right', 'left', 'center', 'right', 'bottom-left', 'bottom', 'bottom-right'];

defineCommand({
  name: 'resize_canvas',
  label: 'Canvas Size',
  ai: true,
  description: 'Changes the canvas size without stretching the content: adds transparent space or trims edges. The anchor says which part stays fixed. Only do this when asked.',
  params: obj({ width: sizeSpec('width'), height: sizeSpec('height'), anchor: { type: 'string', enum: ANCHORS, description: 'Where the existing image sits in the new canvas. Default center.' } }, ['width', 'height']),
  run: (a) => {
    const d = doc();
    const anchor = a.anchor || 'center';
    const fx = anchor.includes('left') ? 0 : anchor.includes('right') ? 1 : 0.5;
    const fy = anchor.startsWith('top') ? 0 : anchor.startsWith('bottom') ? 1 : 0.5;
    const ox = Math.round((a.width - d.width) * fx);
    const oy = Math.round((a.height - d.height) * fy);
    return transformDocument('Canvas Size', a.width, a.height, (g, old) => g.drawImage(old, ox, oy), (t) => ({ ...t, x: t.x + ox, y: t.y + oy }));
  },
});

defineCommand({
  name: 'rotate_image',
  label: 'Rotate',
  ai: true,
  description: 'Rotates the whole image clockwise by 90, 180 or 270 degrees. Only do this when asked.',
  params: obj({ degrees: { type: 'integer', minimum: 90, maximum: 270, description: '90, 180 or 270 (clockwise).' } }, ['degrees']),
  run: (a) => {
    if (![90, 180, 270].includes(a.degrees)) throw new CommandError('degrees must be 90, 180 or 270');
    const d = doc();
    const swap = a.degrees !== 180;
    const w = swap ? d.height : d.width;
    const h = swap ? d.width : d.height;
    return transformDocument(`Rotate ${a.degrees}°`, w, h, (g, old) => {
      g.translate(w / 2, h / 2);
      g.rotate((a.degrees * Math.PI) / 180);
      g.drawImage(old, -old.width / 2, -old.height / 2);
    });
  },
});

defineCommand({
  name: 'flip_image',
  label: 'Flip',
  ai: true,
  description: 'Mirrors the whole image horizontally (left-right) or vertically (upside down).',
  params: obj({ direction: { type: 'string', enum: ['horizontal', 'vertical'], description: 'Which way to mirror.' } }, ['direction']),
  run: (a) => {
    const d = doc();
    const hz = a.direction === 'horizontal';
    return transformDocument(hz ? 'Flip Horizontal' : 'Flip Vertical', d.width, d.height, (g, old) => {
      g.translate(hz ? old.width : 0, hz ? 0 : old.height);
      g.scale(hz ? -1 : 1, hz ? 1 : -1);
      g.drawImage(old, 0, 0);
    });
  },
});

// ---------- color adjustments ----------
// Each works on one layer's pixels. The pure functions are also used for the
// live preview in the adjustment dialogs.

// Changes red, green and blue through a table of 256 answers worked out once,
// instead of doing the sum again for every pixel. `channel` is 'rgb' (all
// three) or 'red', 'green' or 'blue'.
export function applyLut(data, lut, channel = 'rgb') {
  const n = data.length;
  if (channel === 'rgb') {
    for (let i = 0; i < n; i += 4) {
      data[i] = lut[data[i]];
      data[i + 1] = lut[data[i + 1]];
      data[i + 2] = lut[data[i + 2]];
    }
  } else {
    for (let i = { red: 0, green: 1, blue: 2 }[channel] || 0; i < n; i += 4) data[i] = lut[data[i]];
  }
}

export function brightnessContrast(data, brightness = 0, contrast = 0) {
  const b = brightness * 1.5; // -150..150
  const c = contrast * 2.55;
  const f = (259 * (c + 255)) / (255 * (259 - c));
  const lut = new Uint8ClampedArray(256);
  for (let v = 0; v < 256; v++) lut[v] = f * (v + b - 128) + 128;
  applyLut(data, lut);
}

function hue2rgb(p, q, t) {
  if (t < 0) t += 1;
  if (t > 1) t -= 1;
  if (t < 1 / 6) return p + (q - p) * 6 * t;
  if (t < 1 / 2) return q;
  if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
  return p;
}

// Each pixel goes from red/green/blue to hue/saturation/lightness and back.
// The sums are written out in the loop (no helper lists per pixel), which
// makes this several times faster on big photos.
export function hueSaturation(data, hue = 0, saturation = 0, lightness = 0) {
  const hs = hue / 360;
  const sf = 1 + saturation / 100;
  const lf = lightness / 100;
  for (let i = 0; i < data.length; i += 4) {
    if (data[i + 3] === 0) continue;
    const r = data[i] / 255;
    const g = data[i + 1] / 255;
    const b = data[i + 2] / 255;
    const max = r > g ? (r > b ? r : b) : g > b ? g : b;
    const min = r < g ? (r < b ? r : b) : g < b ? g : b;
    let l = (max + min) / 2;
    let h = 0;
    let s = 0;
    if (max !== min) {
      const d = max - min;
      s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
      if (max === r) h = (g - b) / d + (g < b ? 6 : 0);
      else if (max === g) h = (b - r) / d + 2;
      else h = (r - g) / d + 4;
      h /= 6;
    }
    h = (h + hs + 1) % 1;
    s *= sf;
    if (s > 1) s = 1;
    else if (s < 0) s = 0;
    l = lf >= 0 ? l + (1 - l) * lf : l * (1 + lf);
    if (s === 0) {
      data[i] = data[i + 1] = data[i + 2] = Math.round(l * 255);
      continue;
    }
    const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
    const p = 2 * l - q;
    data[i] = Math.round(hue2rgb(p, q, h + 1 / 3) * 255);
    data[i + 1] = Math.round(hue2rgb(p, q, h) * 255);
    data[i + 2] = Math.round(hue2rgb(p, q, h - 1 / 3) * 255);
  }
}

export function invert(data) {
  // Four bytes at a time: flips red, green and blue and leaves opacity alone.
  if (data.byteOffset % 4 === 0 && data.length % 4 === 0) {
    const px = new Uint32Array(data.buffer, data.byteOffset, data.length / 4);
    for (let i = 0; i < px.length; i++) px[i] ^= 0x00ffffff;
    return;
  }
  for (let i = 0; i < data.length; i += 4) {
    data[i] = 255 - data[i];
    data[i + 1] = 255 - data[i + 1];
    data[i + 2] = 255 - data[i + 2];
  }
}

export function desaturate(data) {
  for (let i = 0; i < data.length; i += 4) {
    const y = Math.round(0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2]);
    data[i] = data[i + 1] = data[i + 2] = y;
  }
}

// Runs a color adjustment on a layer (only on the selected area, if there is one).
export function adjust(label, layer, fn) {
  editPixels(layer, label, (img) => fn(img.data));
}

const layerNote = ' Applies to one layer (the active layer unless layer_id is given).';

defineCommand({
  name: 'adjust_brightness_contrast',
  label: 'Brightness/Contrast',
  ai: true,
  description: 'Makes a layer brighter or darker and changes its contrast.' + layerNote,
  params: obj(
    {
      brightness: { type: 'number', minimum: -100, maximum: 100, description: '-100 (darker) to 100 (brighter). 0 = no change.' },
      contrast: { type: 'number', minimum: -100, maximum: 100, description: '-100 (flatter) to 100 (punchier). 0 = no change.' },
      layer_id: P.layer_id,
    },
    []
  ),
  run: (a) => adjust('Brightness/Contrast', targetLayer(a), (d) => brightnessContrast(d, a.brightness || 0, a.contrast || 0)),
});

defineCommand({
  name: 'adjust_hue_saturation',
  label: 'Hue/Saturation',
  ai: true,
  description: 'Shifts colors around the color wheel (hue), makes them more vivid or more grey (saturation), and lighter or darker (lightness).' + layerNote,
  params: obj(
    {
      hue: { type: 'number', minimum: -180, maximum: 180, description: 'Degrees to rotate colors, -180 to 180. 0 = no change.' },
      saturation: { type: 'number', minimum: -100, maximum: 100, description: '-100 (grey) to 100 (very vivid). 0 = no change.' },
      lightness: { type: 'number', minimum: -100, maximum: 100, description: '-100 (black) to 100 (white). 0 = no change.' },
      layer_id: P.layer_id,
    },
    []
  ),
  run: (a) => adjust('Hue/Saturation', targetLayer(a), (d) => hueSaturation(d, a.hue || 0, a.saturation || 0, a.lightness || 0)),
});

defineCommand({
  name: 'invert_colors',
  label: 'Invert',
  ai: true,
  description: 'Turns a layer into its negative (black becomes white, blue becomes orange).' + layerNote,
  params: obj({ layer_id: P.layer_id }),
  run: (a) => adjust('Invert', targetLayer(a), invert),
});

defineCommand({
  name: 'desaturate',
  label: 'Desaturate',
  ai: true,
  description: 'Turns a layer black and white (greyscale).' + layerNote,
  params: obj({ layer_id: P.layer_id }),
  run: (a) => adjust('Desaturate', targetLayer(a), desaturate),
});

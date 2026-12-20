// Filters (v0.4): blur, motion blur, sharpen, noise, mosaic, find edges,
// emboss, plus the Posterize and Threshold adjustments.
// The pixel math is in plain functions (so dialogs can preview them); each
// one is also a command that the menus and the AI use.
import { defineCommand, targetLayer, editPixels, P, obj } from './commands.js';

// ---------- pixel math ----------

// Works with colors multiplied by their opacity, so see-through pixels
// don't bleed dark fringes into their neighbours when blurring.
function premultiplied(data) {
  const f = new Float32Array(data.length);
  for (let i = 0; i < data.length; i += 4) {
    const a = data[i + 3] / 255;
    f[i] = data[i] * a;
    f[i + 1] = data[i + 1] * a;
    f[i + 2] = data[i + 2] * a;
    f[i + 3] = data[i + 3];
  }
  return f;
}

function writeBack(f, data) {
  for (let i = 0; i < data.length; i += 4) {
    const a = f[i + 3];
    data[i + 3] = a;
    if (a > 0) {
      const k = 255 / a;
      data[i] = f[i] * k;
      data[i + 1] = f[i + 1] * k;
      data[i + 2] = f[i + 2] * k;
    }
  }
}

// One box-blur pass along rows (horizontal) or columns, edges clamped.
function boxPass(src, dst, w, h, r, horizontal) {
  const len = horizontal ? w : h;
  const lines = horizontal ? h : w;
  const step = horizontal ? 4 : w * 4;
  const div = 2 * r + 1;
  for (let l = 0; l < lines; l++) {
    const base = horizontal ? l * w * 4 : l * 4;
    for (let c = 0; c < 4; c++) {
      let sum = 0;
      for (let k = -r; k <= r; k++) sum += src[base + Math.min(len - 1, Math.max(0, k)) * step + c];
      for (let i = 0; i < len; i++) {
        dst[base + i * step + c] = sum / div;
        sum += src[base + Math.min(len - 1, i + r + 1) * step + c] - src[base + Math.max(0, i - r) * step + c];
      }
    }
  }
}

// Three box blurs in a row look almost exactly like a true Gaussian blur.
function boxSizes(sigma, n = 3) {
  const ideal = Math.sqrt((12 * sigma * sigma) / n + 1);
  let wl = Math.floor(ideal);
  if (wl % 2 === 0) wl--;
  const wu = wl + 2;
  const m = Math.round((12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4 * wl - 4));
  return Array.from({ length: n }, (_, i) => ((i < m ? wl : wu) - 1) / 2);
}

function blurFloat(f, w, h, radius) {
  let a = f;
  let b = new Float32Array(f.length);
  for (const r of boxSizes(radius)) {
    if (r < 1) continue;
    boxPass(a, b, w, h, r, true);
    boxPass(b, a, w, h, r, false);
  }
  return a;
}

export function gaussianBlur(img, radius) {
  if (!radius || radius < 0.3) return;
  const f = blurFloat(premultiplied(img.data), img.width, img.height, radius);
  writeBack(f, img.data);
}

export function motionBlur(img, angle = 0, distance = 10) {
  const { width: w, height: h, data } = img;
  const n = Math.max(1, Math.round(distance));
  if (n < 2) return;
  const src = premultiplied(data);
  const out = new Float32Array(src.length);
  const rad = (angle * Math.PI) / 180;
  const dx = Math.cos(rad);
  const dy = -Math.sin(rad);
  const ox = new Int32Array(n);
  const oy = new Int32Array(n);
  for (let k = 0; k < n; k++) {
    const t = k - (n - 1) / 2;
    ox[k] = Math.round(dx * t);
    oy[k] = Math.round(dy * t);
  }
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      let r = 0,
        g = 0,
        b = 0,
        a = 0;
      for (let k = 0; k < n; k++) {
        let sx = x + ox[k];
        let sy = y + oy[k];
        if (sx < 0) sx = 0;
        else if (sx >= w) sx = w - 1;
        if (sy < 0) sy = 0;
        else if (sy >= h) sy = h - 1;
        const i = (sy * w + sx) * 4;
        r += src[i];
        g += src[i + 1];
        b += src[i + 2];
        a += src[i + 3];
      }
      const o = (y * w + x) * 4;
      out[o] = r / n;
      out[o + 1] = g / n;
      out[o + 2] = b / n;
      out[o + 3] = a / n;
    }
  }
  writeBack(out, data);
}

export function unsharpMask(img, amount = 100, radius = 1, threshold = 0) {
  const { data } = img;
  const copy = new ImageData(new Uint8ClampedArray(data), img.width, img.height);
  gaussianBlur(copy, radius);
  const blurred = copy.data;
  const k = amount / 100;
  for (let i = 0; i < data.length; i += 4) {
    for (let c = 0; c < 3; c++) {
      const diff = data[i + c] - blurred[i + c];
      if (Math.abs(diff) * 2 >= threshold) data[i + c] = data[i + c] + diff * k;
    }
  }
}

export function addNoise(img, amount = 10, monochrome = false) {
  const { data } = img;
  const spread = (amount / 100) * 255;
  for (let i = 0; i < data.length; i += 4) {
    if (data[i + 3] === 0) continue;
    if (monochrome) {
      const n = (Math.random() * 2 - 1) * spread;
      data[i] += n;
      data[i + 1] += n;
      data[i + 2] += n;
    } else {
      data[i] += (Math.random() * 2 - 1) * spread;
      data[i + 1] += (Math.random() * 2 - 1) * spread;
      data[i + 2] += (Math.random() * 2 - 1) * spread;
    }
  }
}

export function pixelate(img, size = 10) {
  const { width: w, height: h, data } = img;
  size = Math.max(2, Math.round(size));
  for (let by = 0; by < h; by += size) {
    for (let bx = 0; bx < w; bx += size) {
      let r = 0,
        g = 0,
        b = 0,
        a = 0,
        n = 0;
      const ex = Math.min(w, bx + size);
      const ey = Math.min(h, by + size);
      for (let y = by; y < ey; y++)
        for (let x = bx; x < ex; x++) {
          const i = (y * w + x) * 4;
          const al = data[i + 3];
          r += data[i] * al;
          g += data[i + 1] * al;
          b += data[i + 2] * al;
          a += al;
          n++;
        }
      const out = a ? [r / a, g / a, b / a, a / n] : [0, 0, 0, 0];
      for (let y = by; y < ey; y++)
        for (let x = bx; x < ex; x++) {
          const i = (y * w + x) * 4;
          data[i] = out[0];
          data[i + 1] = out[1];
          data[i + 2] = out[2];
          data[i + 3] = out[3];
        }
    }
  }
}

// Works out each pixel's red, green and blue from its 3 x 3 neighbourhood
// (edge pixels count their nearest neighbour twice). fn gets the nine values:
//   a b c
//   d e f
//   g h i
function convolve3(img, fn) {
  const { width: w, height: h, data } = img;
  const src = new Uint8ClampedArray(data);
  for (let y = 0; y < h; y++) {
    const r0 = (y > 0 ? y - 1 : 0) * w * 4;
    const r1 = y * w * 4;
    const r2 = (y < h - 1 ? y + 1 : y) * w * 4;
    for (let x = 0; x < w; x++) {
      const xl = (x > 0 ? x - 1 : 0) * 4;
      const xc = x * 4;
      const xr = (x < w - 1 ? x + 1 : x) * 4;
      for (let c = 0; c < 3; c++) {
        data[r1 + xc + c] = fn(src[r0 + xl + c], src[r0 + xc + c], src[r0 + xr + c], src[r1 + xl + c], src[r1 + xc + c], src[r1 + xr + c], src[r2 + xl + c], src[r2 + xc + c], src[r2 + xr + c]);
      }
    }
  }
}

// White paper with dark lines where colors change sharply.
export function findEdges(img) {
  convolve3(img, (a, b, c, d, e, f, g, h, i) => {
    const gx = -a - 2 * d - g + c + 2 * f + i;
    const gy = -a - 2 * b - c + g + 2 * h + i;
    return 255 - Math.min(255, Math.hypot(gx, gy));
  });
}

// Grey relief, as if pressed into metal.
export function emboss(img) {
  convolve3(img, (a, b, c, d, e, f, g, h, i) => 128 - a - b - d + f + h + i);
  const { data } = img;
  for (let i = 0; i < data.length; i += 4) {
    const y = 0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2];
    data[i] = data[i + 1] = data[i + 2] = y;
  }
}

export function posterize(img, levels = 4) {
  const { data } = img;
  const n = Math.max(2, Math.round(levels)) - 1;
  for (let i = 0; i < data.length; i += 4) for (let c = 0; c < 3; c++) data[i + c] = Math.round((data[i + c] / 255) * n) * (255 / n);
}

export function threshold(img, level = 128) {
  const { data } = img;
  for (let i = 0; i < data.length; i += 4) {
    const y = 0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2];
    data[i] = data[i + 1] = data[i + 2] = y >= level ? 255 : 0;
  }
}

// ---------- commands ----------

const note = ' Applies to one layer (the active layer unless layer_id is given), and only inside the selection if there is one.';

// `pad` says how far outside the selected area a filter has to look (a blur
// mixes in its neighbours), so a filter on a small selection only works
// through that part of a big photo instead of all of it.
function filterCommand({ name, label, description, params = {}, required = [], apply, pad = () => 0 }) {
  defineCommand({
    name,
    label,
    ai: true,
    description: description + note,
    params: obj({ ...params, layer_id: P.layer_id }, required),
    run: (a) => editPixels(targetLayer(a), label, (img) => apply(img, a), { pad: Math.ceil(pad(a)) }),
  });
}

filterCommand({
  name: 'filter_gaussian_blur',
  label: 'Gaussian Blur',
  description: 'Blurs (softens) a layer evenly.',
  params: { radius: { type: 'number', minimum: 0.1, maximum: 250, description: 'Blur strength in pixels (1-3 = slight, 10 = strong, 50+ = very strong).' } },
  required: ['radius'],
  pad: (a) => a.radius * 3 + 3,
  apply: (img, a) => gaussianBlur(img, a.radius),
});

filterCommand({
  name: 'filter_motion_blur',
  label: 'Motion Blur',
  description: 'Streaks a layer in one direction, as if it were moving fast.',
  params: {
    angle: { type: 'number', minimum: -360, maximum: 360, description: 'Direction in degrees (0 = horizontal, 90 = vertical).' },
    distance: { type: 'number', minimum: 1, maximum: 200, description: 'Length of the streaks in pixels.' },
  },
  required: ['distance'],
  pad: (a) => a.distance,
  apply: (img, a) => motionBlur(img, a.angle || 0, a.distance),
});

filterCommand({
  name: 'filter_sharpen',
  label: 'Unsharp Mask',
  description: 'Sharpens a layer (unsharp mask), making edges and details crisper.',
  params: {
    amount: { type: 'number', minimum: 1, maximum: 500, description: 'Strength in percent. Default 100.' },
    radius: { type: 'number', minimum: 0.1, maximum: 100, description: 'Size of the details to sharpen, in pixels. Default 1.' },
    threshold: { type: 'number', minimum: 0, maximum: 255, description: 'Ignore differences smaller than this (protects smooth areas). Default 0.' },
  },
  pad: (a) => (a.radius ?? 1) * 3 + 3,
  apply: (img, a) => unsharpMask(img, a.amount ?? 100, a.radius ?? 1, a.threshold ?? 0),
});

filterCommand({
  name: 'filter_add_noise',
  label: 'Add Noise',
  description: 'Adds random grain to a layer, like film grain.',
  params: {
    amount: { type: 'number', minimum: 0.1, maximum: 100, description: 'Grain strength in percent. Default 10.' },
    monochrome: { type: 'boolean', description: 'true for grey grain, false (default) for colored grain.' },
  },
  apply: (img, a) => addNoise(img, a.amount ?? 10, a.monochrome ?? false),
});

filterCommand({
  name: 'filter_pixelate',
  label: 'Mosaic',
  description: 'Turns a layer into big square pixels (mosaic / pixelate).',
  params: { cell_size: { type: 'number', minimum: 2, maximum: 500, description: 'Size of each square in pixels. Default 10.' } },
  pad: () => Infinity, // the squares are counted from the layer's corner
  apply: (img, a) => pixelate(img, a.cell_size ?? 10),
});

filterCommand({
  name: 'filter_find_edges',
  label: 'Find Edges',
  description: 'Turns a layer into outlines: dark lines where colors change, white elsewhere. Looks like a sketch.',
  pad: () => 2,
  apply: (img) => findEdges(img),
});

filterCommand({
  name: 'filter_emboss',
  label: 'Emboss',
  description: 'Turns a layer into a grey raised relief.',
  pad: () => 2,
  apply: (img) => emboss(img),
});

filterCommand({
  name: 'adjust_posterize',
  label: 'Posterize',
  description: 'Reduces the number of color shades, for a flat poster look.',
  params: { levels: { type: 'integer', minimum: 2, maximum: 255, description: 'Shades per color channel. Default 4.' } },
  apply: (img, a) => posterize(img, a.levels ?? 4),
});

filterCommand({
  name: 'adjust_threshold',
  label: 'Threshold',
  description: 'Turns a layer pure black and white: pixels lighter than the level become white, darker ones black.',
  params: { level: { type: 'number', minimum: 1, maximum: 255, description: 'Brightness cut-off, 1-255. Default 128.' } },
  apply: (img, a) => threshold(img, a.level ?? 128),
});

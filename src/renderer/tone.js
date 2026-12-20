// Tone adjustments (v1.1): Levels and Curves.
// Both work the same way: they build a table that says, for each of the 256
// brightness values, what it becomes, then run every pixel through it.
// The tables are plain functions so the dialogs can preview them; each
// adjustment is also a command that the menus and the AI use.
import { defineCommand, CommandError, targetLayer, P, obj } from './commands.js';
import { adjust, applyLut } from './edit-commands.js';

export const CHANNELS = ['rgb', 'red', 'green', 'blue'];

// Levels: everything at or below `black` becomes black, everything at or
// above `white` becomes white, and `gamma` bends the middle (above 1 = brighter
// midtones, below 1 = darker). The output values squeeze the result into a
// smaller range (for a faded look).
export function levelsLut({ black = 0, white = 255, gamma = 1, output_black = 0, output_white = 255 } = {}) {
  const lut = new Uint8ClampedArray(256);
  const span = Math.max(1, white - black);
  const power = 1 / Math.max(0.01, gamma);
  for (let v = 0; v < 256; v++) {
    let t = (v - black) / span;
    t = t <= 0 ? 0 : t >= 1 ? 1 : Math.pow(t, power);
    lut[v] = output_black + t * (output_white - output_black);
  }
  return lut;
}

// Curves: a smooth line through the given [input, output] points. The line
// never overshoots between points (a "monotone" curve), so a gentle S-curve
// can't produce strange bright or dark bands.
export function curveLut(points) {
  const pts = (points || [])
    .map(([x, y]) => [Math.min(255, Math.max(0, x)), Math.min(255, Math.max(0, y))])
    .sort((a, b) => a[0] - b[0])
    .filter((p, i, all) => i === 0 || p[0] > all[i - 1][0]);
  const lut = new Uint8ClampedArray(256);
  const n = pts.length;
  if (n === 0) {
    for (let v = 0; v < 256; v++) lut[v] = v;
    return lut;
  }
  if (n === 1) return lut.fill(pts[0][1]);
  const xs = pts.map((p) => p[0]);
  const ys = pts.map((p) => p[1]);
  // Slope of each straight piece, then a slope at each point that keeps the curve from overshooting.
  const d = [];
  for (let i = 0; i < n - 1; i++) d.push((ys[i + 1] - ys[i]) / (xs[i + 1] - xs[i]));
  const m = [d[0]];
  for (let i = 1; i < n - 1; i++) m.push(d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2);
  m.push(d[n - 2]);
  for (let i = 0; i < n - 1; i++) {
    if (d[i] === 0) {
      m[i] = m[i + 1] = 0;
      continue;
    }
    const a = m[i] / d[i];
    const b = m[i + 1] / d[i];
    const s = a * a + b * b;
    if (s > 9) {
      const k = 3 / Math.sqrt(s);
      m[i] = k * a * d[i];
      m[i + 1] = k * b * d[i];
    }
  }
  let seg = 0;
  for (let v = 0; v < 256; v++) {
    if (v <= xs[0]) lut[v] = ys[0];
    else if (v >= xs[n - 1]) lut[v] = ys[n - 1];
    else {
      while (v > xs[seg + 1]) seg++;
      const h = xs[seg + 1] - xs[seg];
      const t = (v - xs[seg]) / h;
      const t2 = t * t;
      const t3 = t2 * t;
      lut[v] = (2 * t3 - 3 * t2 + 1) * ys[seg] + (t3 - 2 * t2 + t) * h * m[seg] + (-2 * t3 + 3 * t2) * ys[seg + 1] + (t3 - t2) * h * m[seg + 1];
    }
  }
  return lut;
}

export function levels(data, settings = {}) {
  applyLut(data, levelsLut(settings), settings.channel || 'rgb');
}

export function curves(data, points, channel = 'rgb') {
  applyLut(data, curveLut(points), channel);
}

// How many pixels have each brightness (0-255), for the little graph in the
// Levels and Curves dialogs. Big images are sampled, which is plenty for a graph.
export function histogram(data, channel = 'rgb') {
  const hist = new Uint32Array(256);
  const step = Math.max(1, Math.floor(data.length / 4 / 400000)) * 4;
  const one = { red: 0, green: 1, blue: 2 }[channel];
  for (let i = 0; i < data.length; i += step) {
    if (data[i + 3] === 0) continue;
    hist[one === undefined ? Math.round(0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2]) : data[i + one]]++;
  }
  return hist;
}

// ---------- commands ----------

const layerNote = ' Applies to one layer (the active layer unless layer_id is given), and only inside the selection if there is one.';
const channel = { type: 'string', enum: CHANNELS, description: 'Which colors to change: "rgb" (all, the default) or just "red", "green" or "blue" (for fixing a color tint).' };
const level = (description) => ({ type: 'number', minimum: 0, maximum: 255, description });

defineCommand({
  name: 'adjust_levels',
  label: 'Levels',
  ai: true,
  description:
    'Sets the black point, white point and midtone brightness of a layer. The best first fix for a photo that looks flat, hazy, too dark or too bright: raise black until the darkest parts are truly black, lower white until the brightest parts are truly white, then use gamma for the overall brightness.' +
    layerNote,
  params: obj({
    black: level('Brightness (0-255) that becomes pure black. Default 0.'),
    white: level('Brightness (0-255) that becomes pure white. Default 255. Must be above black.'),
    gamma: { type: 'number', minimum: 0.1, maximum: 9.99, description: 'Midtones: 1 = no change, above 1 brightens (1.3 is a gentle lift), below 1 darkens.' },
    output_black: level('Darkest value in the result. Default 0. Raise it for a faded, matte look.'),
    output_white: level('Brightest value in the result. Default 255.'),
    channel,
    layer_id: P.layer_id,
  }),
  run: (a) => {
    if ((a.black ?? 0) >= (a.white ?? 255)) throw new CommandError('the white point must be above the black point');
    adjust('Levels', targetLayer(a), (data) => levels(data, a));
  },
});

defineCommand({
  name: 'adjust_curves',
  label: 'Curves',
  ai: true,
  description:
    'Reshapes brightness with a smooth curve through [input, output] points (0-255 each). [[0,0],[255,255]] changes nothing. An S-curve such as [[0,0],[64,48],[192,208],[255,255]] adds contrast; [[0,0],[128,160],[255,255]] brightens the midtones; [[0,30],[255,255]] lifts the shadows for a faded look.' +
    layerNote,
  params: obj(
    {
      points: {
        type: 'array',
        minItems: 2,
        maxItems: 16,
        items: { type: 'array', minItems: 2, maxItems: 2, items: { type: 'number', minimum: 0, maximum: 255 }, description: '[input, output]' },
        description: 'Points the curve passes through, as [input, output] pairs from 0 to 255.',
      },
      channel,
      layer_id: P.layer_id,
    },
    ['points']
  ),
  run: (a) => adjust('Curves', targetLayer(a), (data) => curves(data, a.points, a.channel || 'rgb')),
});

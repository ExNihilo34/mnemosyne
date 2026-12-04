// v0.6 smart tools: AI image generation (local Stable Diffusion), Remove
// Background, Select Subject and Auto Tone. All are commands the AI can use.
import { app, Layer } from './document.js';
import { defineCommand, CommandError, doc, targetLayer, paint, P, obj } from './commands.js';
import { grouped } from './history.js';
import { insertLayer } from './select-commands.js';
import { makeSelection, setSelection, combineMasks, featherMask, invertMask, blankMask } from './selection.js';

// ---------- background detection ----------

// Finds the background by flooding in from the image edges: a pixel joins if
// it's close in color to its neighbour AND to the edge color it spread from.
// Works well for plain or softly graded backgrounds (studio shots, product
// photos, logos, skies), not for busy scenes.
export function backgroundMask(img, tolerance = 32) {
  const { data, width: w, height: h } = img;
  const seedOf = new Int32Array(w * h).fill(-1);
  const stack = [];
  const near = (a, b, tol) => {
    const i = a * 4;
    const j = b * 4;
    if (data[i + 3] < 16 && data[j + 3] < 16) return true; // both see-through
    return Math.abs(data[i] - data[j]) <= tol && Math.abs(data[i + 1] - data[j + 1]) <= tol && Math.abs(data[i + 2] - data[j + 2]) <= tol && Math.abs(data[i + 3] - data[j + 3]) <= tol;
  };
  const seed = (p) => {
    if (seedOf[p] >= 0) return;
    seedOf[p] = p;
    stack.push(p);
  };
  for (let x = 0; x < w; x++) {
    seed(x);
    seed((h - 1) * w + x);
  }
  for (let y = 0; y < h; y++) {
    seed(y * w);
    seed(y * w + w - 1);
  }
  const step = Math.max(4, tolerance / 3);
  const far = tolerance * 2;
  while (stack.length) {
    const p = stack.pop();
    const s = seedOf[p];
    const x = p % w;
    const visit = (q) => {
      if (seedOf[q] >= 0) return;
      if (near(q, p, step) && near(q, s, far)) {
        seedOf[q] = s;
        stack.push(q);
      }
    };
    if (x > 0) visit(p - 1);
    if (x < w - 1) visit(p + 1);
    if (p >= w) visit(p - w);
    if (p < w * (h - 1)) visit(p + w);
  }
  const out = new ImageData(w, h);
  let count = 0;
  for (let p = 0; p < w * h; p++) {
    if (seedOf[p] >= 0) {
      out.data[p * 4 + 3] = 255;
      count++;
    }
  }
  const mask = blankMask(w, h);
  mask.getContext('2d').putImageData(out, 0, 0);
  return { mask, fraction: count / (w * h) };
}

function layerPixels(layer) {
  return layer.ctx.getImageData(0, 0, layer.canvas.width, layer.canvas.height);
}

defineCommand({
  name: 'remove_background',
  label: 'Remove Background',
  ai: true,
  description:
    'Makes the background of a layer transparent, keeping the main subject. Finds the background by spreading in from the image edges, so it works best on plain or smoothly graded backgrounds (product photos, portraits on a wall, logos, sky). Check the result with view_canvas.',
  params: obj({
    tolerance: { type: 'number', minimum: 1, maximum: 200, description: 'How different background colors may be. Raise it if some background is left, lower it if the subject gets eaten. Default 32.' },
    softness: { type: 'number', minimum: 0, maximum: 20, description: 'Edge softness in pixels. Default 1.' },
    layer_id: P.layer_id,
  }),
  run: (a) => {
    const layer = targetLayer(a);
    const { mask, fraction } = backgroundMask(layerPixels(layer), a.tolerance ?? 32);
    if (fraction > 0.97) throw new CommandError('almost everything looks like background. Try a lower tolerance.');
    const soft = featherMask(mask, a.softness ?? 1);
    paint(layer, 'Remove Background', (ctx) => {
      ctx.globalCompositeOperation = 'destination-out';
      ctx.drawImage(soft, 0, 0);
    });
    return { removed_percent: Math.round(fraction * 100) };
  },
});

defineCommand({
  name: 'select_subject',
  label: 'Select Subject',
  ai: true,
  description: 'Selects the main subject (everything that is not plain background), using the same edge-spreading method as remove_background.',
  params: obj({
    tolerance: { type: 'number', minimum: 1, maximum: 200, description: 'Default 32.' },
    sample_all_layers: { type: 'boolean', description: 'Look at the whole visible image (default true) instead of the active layer.' },
    mode: { type: 'string', enum: ['replace', 'add', 'subtract', 'intersect'] },
  }),
  run: (a) => {
    const d = doc();
    const source = a.sample_all_layers === false ? d.activeLayer.canvas : d.composite().canvas;
    const img = source.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, d.width, d.height);
    const { mask } = backgroundMask(img, a.tolerance ?? 32);
    const sel = makeSelection(combineMasks(invertMask(mask), a.mode || 'replace'));
    setSelection(sel, 'Select Subject');
    if (!sel) throw new CommandError("couldn't find a subject: the whole image looks like background");
    return { selected: sel.bounds };
  },
});

// ---------- Auto Tone ----------

// Stretches each color channel so the darkest 0.5% becomes black and the
// brightest 0.5% white: fixes dull, hazy or tinted photos in one step.
export function autoTone(img) {
  const { data } = img;
  const n = data.length / 4;
  const lows = [];
  const highs = [];
  for (let c = 0; c < 3; c++) {
    const hist = new Uint32Array(256);
    let counted = 0;
    for (let i = 0; i < data.length; i += 4) {
      if (data[i + 3] < 8) continue;
      hist[data[i + c]]++;
      counted++;
    }
    const clip = Math.max(1, Math.floor((counted || n) * 0.005));
    let lo = 0;
    for (let sum = 0; lo < 255 && (sum += hist[lo]) <= clip; lo++);
    let hi = 255;
    for (let sum = 0; hi > 0 && (sum += hist[hi]) <= clip; hi--);
    // A channel with only one value (a plain white layer, say) is left alone
    // rather than stretched into black.
    if (hi <= lo) {
      lo = 0;
      hi = 255;
    }
    lows.push(lo);
    highs.push(hi);
  }
  for (let i = 0; i < data.length; i += 4) {
    for (let c = 0; c < 3; c++) data[i + c] = ((data[i + c] - lows[c]) * 255) / (highs[c] - lows[c]);
  }
}

defineCommand({
  name: 'auto_tone',
  label: 'Auto Tone',
  ai: true,
  description: 'Automatically fixes dull, hazy or color-tinted photos by stretching the colors to use the full range from black to white.',
  params: obj({ layer_id: P.layer_id }),
  run: (a) => {
    const layer = targetLayer(a);
    paint(layer, 'Auto Tone', (ctx) => {
      const img = ctx.getImageData(0, 0, layer.canvas.width, layer.canvas.height);
      autoTone(img);
      ctx.putImageData(img, 0, 0);
    });
  },
});

// ---------- image generation ----------

let genCount = 0;
let currentGenId = null;

// The AI panel's Stop button: cancels the picture being made, if any.
export function cancelGenerate() {
  if (currentGenId) return window.mnemosyne.imageGen.cancel(currentGenId);
}

// Generator sizes must be multiples of 8 and not too large.
function genSize(w, h, max = 1024) {
  const s = Math.min(1, max / Math.max(w, h));
  const r8 = (v) => Math.max(64, Math.round((v * s) / 8) * 8);
  return { width: r8(w), height: r8(h) };
}

defineCommand({
  name: 'generate_image',
  label: 'Generate Image',
  ai: true,
  description:
    'Creates a picture from a text description with the image generator on this computer (Stable Diffusion) and puts it on a new layer. Good for photos, paintings and detailed scenes that would be hard to draw with shapes. Describe the subject, style, lighting and colors in English. Fills the whole image unless x, y, width, height are given. Fails with a clear message if no generator is set up; then fall back to drawing.',
  params: obj(
    {
      prompt: { type: 'string', maxLength: 2000, description: 'What the picture should show, e.g. "a cozy cabin in a snowy forest at dusk, warm window light, oil painting".' },
      negative_prompt: { type: 'string', maxLength: 1000, description: 'Things to avoid, e.g. "blurry, text, watermark".' },
      x: P.x,
      y: P.y,
      width: { type: 'number', minimum: 16, description: 'Width of the area to fill (default: the whole image).' },
      height: { type: 'number', minimum: 16, description: 'Height of the area to fill (default: the whole image).' },
      steps: { type: 'integer', minimum: 1, maximum: 150, description: 'Quality steps. Default 25.' },
      seed: { type: 'integer', description: 'Use the same number to get the same picture again. Default: random.' },
      name: { type: 'string', maxLength: 80, description: 'Layer name.' },
    },
    ['prompt']
  ),
  run: async (a) => {
    const d = doc();
    const area = { x: a.x ?? 0, y: a.y ?? 0, width: a.width ?? d.width, height: a.height ?? d.height };
    const size = genSize(area.width, area.height);
    const requestId = `gen-${Date.now()}-${++genCount}`;
    currentGenId = requestId;
    let res;
    try {
      res = await window.mnemosyne.imageGen.generate(requestId, { prompt: a.prompt, negative_prompt: a.negative_prompt, width: size.width, height: size.height, steps: a.steps, seed: a.seed });
    } finally {
      if (currentGenId === requestId) currentGenId = null;
    }
    if (!res || !res.ok) throw new CommandError(res ? res.error : 'image generation failed');
    if (app.doc !== d) throw new CommandError('the image was closed while the picture was being made');
    const img = new Image();
    img.src = res.dataUrl;
    await img.decode();
    const layer = new Layer(a.name || `Generated: ${a.prompt.slice(0, 30)}`, d.width, d.height);
    layer.ctx.imageSmoothingQuality = 'high';
    layer.ctx.drawImage(img, area.x, area.y, area.width, area.height);
    grouped('Generate Image', () => insertLayer(layer, d.indexOf(d.activeLayerId) + 1, 'Generate Image'));
    return { layer_id: layer.id, generated_size: size, placed_at: area };
  },
});


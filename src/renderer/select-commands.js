// Selection commands (v0.4) and the layer commands that work with them:
// select all / none / inverse, rectangle, ellipse, lasso and magic wand
// selections, feathering, crop to selection, layer via copy, duplicate,
// merge down and flatten. All of them are usable by the AI.
import { Layer, newCanvas, markChanged, compositeOp } from './document.js';
import { defineCommand, execute, CommandError, doc, targetLayer, paint, P, obj } from './commands.js';
import { record, grouped } from './history.js';
import { currentSelection, makeSelection, setSelection, combineMasks, featherMask, invertMask, blankMask, colorRangeMask, maskedCopy } from './selection.js';

const mode = {
  type: 'string',
  enum: ['replace', 'add', 'subtract', 'intersect'],
  description: 'How to combine with the current selection: replace (default), add, subtract, or intersect (keep only the overlap).',
};
const feather = { type: 'number', minimum: 0, maximum: 500, description: 'Softens the selection edge by this many pixels. Default 0 (crisp).' };

function applyShape(shape, a, label) {
  const mask = featherMask(combineMasks(shape, a.mode || 'replace'), a.feather || 0);
  const sel = makeSelection(mask);
  setSelection(sel, label);
  return sel ? { selected: sel.bounds } : { selected: null, note: 'Nothing is selected now.' };
}

function shapeMask(draw) {
  const m = blankMask();
  const g = m.getContext('2d');
  g.fillStyle = '#000';
  draw(g);
  return m;
}

defineCommand({
  name: 'select_all',
  label: 'Select All',
  ai: true,
  description: 'Selects the whole image.',
  params: obj({}),
  run: () => applyShape(shapeMask((g) => g.fillRect(0, 0, doc().width, doc().height)), {}, 'Select All'),
});

defineCommand({
  name: 'deselect',
  label: 'Deselect',
  ai: true,
  description: 'Removes the selection, so tools work on the whole layer again.',
  params: obj({}),
  run: () => {
    if (currentSelection()) setSelection(null, 'Deselect');
    return { selected: null };
  },
});

defineCommand({
  name: 'invert_selection',
  label: 'Select Inverse',
  ai: true,
  description: 'Selects everything that is not selected now (and unselects what is).',
  params: obj({}),
  run: () => {
    const sel = currentSelection();
    const mask = sel ? invertMask(sel.mask) : blankMask();
    const next = makeSelection(mask);
    setSelection(next, 'Select Inverse');
    return { selected: next ? next.bounds : null };
  },
});

defineCommand({
  name: 'select_rectangle',
  label: 'Rectangular Marquee',
  ai: true,
  description: 'Selects a rectangle. Later painting, filters and adjustments then only affect the selected area.',
  params: obj({ x: P.x, y: P.y, width: { type: 'number', minimum: 1 }, height: { type: 'number', minimum: 1 }, mode, feather }, ['x', 'y', 'width', 'height']),
  run: (a) => applyShape(shapeMask((g) => g.fillRect(Math.round(a.x), Math.round(a.y), Math.round(a.width), Math.round(a.height))), a, 'Rectangular Marquee'),
});

defineCommand({
  name: 'select_ellipse',
  label: 'Elliptical Marquee',
  ai: true,
  description: 'Selects an ellipse (or circle) that fits inside the rectangle x, y, width, height.',
  params: obj({ x: P.x, y: P.y, width: { type: 'number', minimum: 1 }, height: { type: 'number', minimum: 1 }, mode, feather }, ['x', 'y', 'width', 'height']),
  run: (a) =>
    applyShape(
      shapeMask((g) => {
        g.beginPath();
        g.ellipse(a.x + a.width / 2, a.y + a.height / 2, a.width / 2, a.height / 2, 0, 0, Math.PI * 2);
        g.fill();
      }),
      a,
      'Elliptical Marquee'
    ),
});

defineCommand({
  name: 'select_polygon',
  label: 'Lasso',
  ai: true,
  description: 'Selects the area inside an outline (lasso). The outline closes automatically from the last point back to the first.',
  params: obj({ points: { type: 'array', minItems: 3, maxItems: 20000, items: P.point, description: 'Outline as [x, y] points in image pixels.' }, mode, feather }, ['points']),
  run: (a) =>
    applyShape(
      shapeMask((g) => {
        g.beginPath();
        a.points.forEach(([x, y], i) => (i ? g.lineTo(x, y) : g.moveTo(x, y)));
        g.closePath();
        g.fill();
      }),
      a,
      'Lasso'
    ),
});

defineCommand({
  name: 'select_color',
  label: 'Magic Wand',
  ai: true,
  description:
    'Magic wand: selects pixels with a similar color to the pixel at x, y. Good for selecting a sky, a plain background or a solid shape. Use get_document_info and view_canvas to choose the point.',
  params: obj(
    {
      x: P.x,
      y: P.y,
      tolerance: { type: 'number', minimum: 0, maximum: 255, description: 'How different a color can be and still be selected, 0-255. Default 32.' },
      contiguous: { type: 'boolean', description: 'true (default): only the connected area around the point. false: every matching pixel in the image.' },
      sample_all_layers: { type: 'boolean', description: 'true: look at the whole visible image. false (default): look at the active layer only.' },
      layer_id: P.layer_id,
      mode,
      feather,
    },
    ['x', 'y']
  ),
  run: (a) => {
    const d = doc();
    const source = a.sample_all_layers ? d.composite().canvas : targetLayer(a).canvas;
    const img = source.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, d.width, d.height);
    const shape = colorRangeMask(img, a.x, a.y, a.tolerance ?? 32, a.contiguous ?? true);
    return applyShape(shape, a, 'Magic Wand');
  },
});

defineCommand({
  name: 'feather_selection',
  label: 'Feather',
  ai: true,
  description: 'Softens the edge of the current selection, so later changes fade out gradually.',
  params: obj({ radius: { type: 'number', minimum: 0.5, maximum: 500, description: 'Feather radius in pixels.' } }, ['radius']),
  run: (a) => {
    const sel = currentSelection();
    if (!sel) throw new CommandError('nothing is selected');
    const next = makeSelection(featherMask(sel.mask, a.radius));
    setSelection(next, 'Feather');
    return { selected: next ? next.bounds : null };
  },
});

defineCommand({
  name: 'crop_to_selection',
  label: 'Crop to Selection',
  ai: true,
  description: 'Crops the whole image to the rectangle around the current selection. Only do this when asked.',
  params: obj({}),
  run: () => {
    const sel = currentSelection();
    if (!sel) throw new CommandError('nothing is selected');
    const b = sel.bounds;
    return execute('crop_image', { x: b.x, y: b.y, width: b.width, height: b.height });
  },
});

// ---------- layers ----------

// Puts a layer into the stack at `index` and makes it active, with Undo.
export function insertLayer(layer, index, label) {
  const d = doc();
  const prevActive = d.activeLayerId;
  const apply = () => {
    d.layers.splice(index, 0, layer);
    d.activeLayerId = layer.id;
    markChanged({ layers: true });
  };
  apply();
  record({
    label,
    bytes: layer.canvas.width * layer.canvas.height * 4,
    undo: () => {
      d.layers.splice(d.indexOf(layer.id), 1);
      d.activeLayerId = prevActive;
      markChanged({ layers: true });
    },
    redo: apply,
  });
  return layer;
}

function copyLayerProps(from, to) {
  to.opacity = from.opacity;
  to.blendMode = from.blendMode;
  to.visible = from.visible;
}

defineCommand({
  name: 'duplicate_layer',
  label: 'Duplicate Layer',
  ai: true,
  description: 'Copies a layer (the active one unless layer_id is given) into a new layer just above it. Returns the new layer id.',
  params: obj({ layer_id: P.layer_id, name: { type: 'string', maxLength: 80 } }),
  run: (a) => {
    const d = doc();
    const src = targetLayer(a);
    const layer = new Layer(a.name || `${src.name} copy`, d.width, d.height);
    layer.ctx.drawImage(src.canvas, 0, 0);
    copyLayerProps(src, layer);
    insertLayer(layer, d.indexOf(src.id) + 1, 'Duplicate Layer');
    return { layer_id: layer.id, name: layer.name };
  },
});

defineCommand({
  name: 'layer_via_copy',
  label: 'Layer via Copy',
  ai: true,
  description:
    'Copies the selected part of a layer into a new layer just above it (with cut: true it is removed from the original). Without a selection, copies the whole layer. Returns the new layer id.',
  params: obj({ layer_id: P.layer_id, cut: { type: 'boolean', description: 'true to cut instead of copy.' }, name: { type: 'string', maxLength: 80 } }),
  run: (a) => {
    const d = doc();
    const src = targetLayer(a);
    const label = a.cut ? 'Layer via Cut' : 'Layer via Copy';
    return grouped(label, () => {
      const piece = maskedCopy(src.canvas);
      const layer = new Layer(a.name || (a.cut ? 'Cut layer' : 'Copied layer'), d.width, d.height);
      layer.ctx.drawImage(piece, 0, 0);
      if (a.cut) paint(src, 'Cut', (ctx) => ctx.clearRect(0, 0, d.width, d.height));
      insertLayer(layer, d.indexOf(src.id) + 1, label);
      return { layer_id: layer.id, name: layer.name };
    });
  },
});

defineCommand({
  name: 'merge_down',
  label: 'Merge Down',
  ai: true,
  description: 'Merges a layer (the active one unless layer_id is given) into the layer below it, keeping how it looks.',
  params: obj({ layer_id: P.layer_id }),
  run: (a) => {
    const d = doc();
    const top = targetLayer(a);
    const i = d.indexOf(top.id);
    if (i <= 0) throw new CommandError('there is no layer below to merge into');
    const below = d.layers[i - 1];
    return grouped('Merge Down', () => {
      if (top.visible) {
        paint(
          below,
          'Merge Down',
          (ctx) => {
            ctx.globalAlpha = top.opacity;
            ctx.globalCompositeOperation = compositeOp(top.blendMode);
            ctx.drawImage(top.canvas, 0, 0);
          },
          { clip: false }
        );
      }
      removeLayer(top, 'Merge Down', below.id);
      return { layer_id: below.id };
    });
  },
});

defineCommand({
  name: 'flatten_image',
  label: 'Flatten Image',
  ai: true,
  description: 'Combines all visible layers into a single layer (hidden layers are thrown away). Only do this when asked.',
  params: obj({}),
  run: () => {
    const d = doc();
    const before = { layers: [...d.layers], active: d.activeLayerId };
    const flat = new Layer('Background', d.width, d.height);
    flat.ctx.drawImage(d.composite().canvas, 0, 0);
    const apply = (layers, active) => {
      d.layers = layers;
      d.activeLayerId = active;
      markChanged({ layers: true });
    };
    apply([flat], flat.id);
    record({ label: 'Flatten Image', bytes: before.layers.length * d.width * d.height * 4, undo: () => apply(before.layers, before.active), redo: () => apply([flat], flat.id) });
    return { layer_id: flat.id };
  },
});

function removeLayer(layer, label, nextActive) {
  const d = doc();
  const index = d.indexOf(layer.id);
  const prevActive = d.activeLayerId;
  const apply = () => {
    d.layers.splice(d.indexOf(layer.id), 1);
    d.activeLayerId = nextActive;
    markChanged({ layers: true });
  };
  apply();
  record({
    label,
    bytes: layer.canvas.width * layer.canvas.height * 4,
    undo: () => {
      d.layers.splice(index, 0, layer);
      d.activeLayerId = prevActive;
      markChanged({ layers: true });
    },
    redo: apply,
  });
}

defineCommand({
  name: 'move_layer_in_stack',
  label: 'Arrange Layer',
  ai: true,
  description: 'Moves a layer up or down in the layer stack (in front of or behind other layers).',
  params: obj({ layer_id: P.layer_id, direction: { type: 'string', enum: ['up', 'down', 'top', 'bottom'], description: 'up/down = one step; top = in front of everything; bottom = behind everything.' } }, ['direction']),
  run: (a) => {
    const d = doc();
    const layer = targetLayer(a);
    const from = d.indexOf(layer.id);
    const last = d.layers.length - 1;
    const to = { up: Math.min(last, from + 1), down: Math.max(0, from - 1), top: last, bottom: 0 }[a.direction];
    if (to === from) return { layer_id: layer.id, position_from_bottom: from };
    const move = (f, t) => {
      d.layers.splice(f, 1);
      d.layers.splice(t, 0, layer);
      markChanged({ layers: true });
    };
    move(from, to);
    record({ label: 'Arrange Layer', undo: () => move(to, from), redo: () => move(from, to) });
    return { layer_id: layer.id, position_from_bottom: to };
  },
});

// ---------- clipboard (menus only) ----------

function canvasToDataUrl(c) {
  return c.toDataURL('image/png');
}

// The selected pixels (or the whole layer) cropped to their bounds.
function selectedPiece(layer) {
  const sel = currentSelection();
  const full = maskedCopy(layer.canvas);
  const b = sel ? sel.bounds : { x: 0, y: 0, width: full.width, height: full.height };
  const out = newCanvas(b.width, b.height);
  out.getContext('2d').drawImage(full, -b.x, -b.y);
  return { canvas: out, x: b.x, y: b.y };
}

export const clipboardState = { x: 0, y: 0, width: 0, height: 0 };

defineCommand({
  name: 'copy',
  label: 'Copy',
  ai: false,
  description: 'Copies the selected pixels of the active layer to the clipboard.',
  params: obj({ cut: { type: 'boolean' } }),
  run: async (a) => {
    const layer = targetLayer({});
    const piece = selectedPiece(layer);
    const url = canvasToDataUrl(piece.canvas);
    Object.assign(clipboardState, { x: piece.x, y: piece.y, width: piece.canvas.width, height: piece.canvas.height });
    await window.mnemosyne.clipboard.writeImage(url);
    if (a.cut) paint(layer, 'Cut', (ctx) => ctx.clearRect(0, 0, layer.canvas.width, layer.canvas.height));
    return { ok: true };
  },
});

defineCommand({
  name: 'paste',
  label: 'Paste',
  ai: false,
  description: 'Pastes the image on the clipboard as a new layer.',
  params: obj({}),
  run: async () => {
    const url = await window.mnemosyne.clipboard.readImage();
    if (!url) throw new CommandError('there is no image on the clipboard');
    const img = new Image();
    img.src = url;
    await img.decode();
    const d = doc();
    // Same place it was copied from (if it came from Mnemosyne), else centered.
    const ours = img.width === clipboardState.width && img.height === clipboardState.height;
    const x = ours ? clipboardState.x : Math.round((d.width - img.width) / 2);
    const y = ours ? clipboardState.y : Math.round((d.height - img.height) / 2);
    const layer = new Layer('Pasted layer', d.width, d.height);
    layer.ctx.drawImage(img, x, y);
    grouped('Paste', () => {
      insertLayer(layer, d.indexOf(d.activeLayerId) + 1, 'Paste');
      if (currentSelection()) setSelection(null, 'Paste');
    });
    return { layer_id: layer.id };
  },
});


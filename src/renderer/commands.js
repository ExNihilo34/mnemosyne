// The command engine.
// Every action in Mnemosyne is a "command" with a name, a description and a
// list of settings (parameters). Buttons, menus and the AI all run the same
// commands, so anything the app can do, the AI can do too.
import { app, Layer, markChanged, BLEND_MODES } from './document.js';
import { record } from './history.js';
import { clipToSelection, currentSelection } from './selection.js';

const registry = new Map();

export function defineCommand(cmd) {
  registry.set(cmd.name, cmd);
}

export function getCommand(name) {
  return registry.get(name) || null;
}

export function listCommands({ ai } = {}) {
  return [...registry.values()].filter((c) => (ai ? c.ai : true));
}

export class CommandError extends Error {}

// Checks the settings given to a command against its description, so a
// mistake (from a person or an AI) gives a clear message instead of a crash.
export function validate(schema, args, where = 'input') {
  if (args === undefined || args === null) args = {};
  if (typeof args !== 'object' || Array.isArray(args)) throw new CommandError(`${where} must be an object`);
  const props = schema.properties || {};
  for (const key of schema.required || []) {
    if (args[key] === undefined || args[key] === null) throw new CommandError(`missing required setting "${key}"`);
  }
  const out = {};
  for (const [key, value] of Object.entries(args)) {
    const spec = props[key];
    if (!spec) throw new CommandError(`unknown setting "${key}"`);
    if (value === null || value === undefined) continue;
    out[key] = checkValue(spec, value, key);
  }
  return out;
}

function checkValue(spec, value, path) {
  const t = spec.type;
  if (t === 'number' || t === 'integer') {
    if (typeof value === 'string' && value.trim() !== '' && !isNaN(Number(value))) value = Number(value); // local models sometimes send "12"
    if (typeof value !== 'number' || !isFinite(value)) throw new CommandError(`"${path}" must be a number`);
    if (t === 'integer') value = Math.round(value);
    if (spec.minimum !== undefined && value < spec.minimum) throw new CommandError(`"${path}" must be at least ${spec.minimum}`);
    if (spec.maximum !== undefined && value > spec.maximum) throw new CommandError(`"${path}" must be at most ${spec.maximum}`);
    return value;
  }
  if (t === 'string') {
    if (typeof value !== 'string') throw new CommandError(`"${path}" must be text`);
    if (spec.enum && !spec.enum.includes(value)) throw new CommandError(`"${path}" must be one of: ${spec.enum.join(', ')}`);
    if (spec.maxLength && value.length > spec.maxLength) throw new CommandError(`"${path}" is too long`);
    if (spec.format === 'color' && !isColor(value)) throw new CommandError(`"${path}" is not a color Mnemosyne understands: ${value}`);
    return value;
  }
  if (t === 'boolean') {
    if (value === 'true') value = true;
    if (value === 'false') value = false;
    if (typeof value !== 'boolean') throw new CommandError(`"${path}" must be true or false`);
    return value;
  }
  if (t === 'array') {
    if (!Array.isArray(value)) throw new CommandError(`"${path}" must be a list`);
    if (spec.minItems && value.length < spec.minItems) throw new CommandError(`"${path}" needs at least ${spec.minItems} items`);
    if (spec.maxItems && value.length > spec.maxItems) throw new CommandError(`"${path}" can have at most ${spec.maxItems} items`);
    return value.map((v, i) => checkValue(spec.items, v, `${path}[${i}]`));
  }
  if (t === 'object') return validate(spec, value, path);
  return value;
}

export function isColor(value) {
  return typeof value === 'string' && value.length < 64 && CSS.supports('color', value);
}

// Runs a command by name. `source` is 'user' or 'ai'.
export function execute(name, args = {}, { source = 'user' } = {}) {
  const cmd = registry.get(name);
  if (!cmd) throw new CommandError(`there is no command called "${name}"`);
  if (source === 'ai' && !cmd.ai) throw new CommandError(`"${name}" can't be used by the AI`);
  if (cmd.needsDocument !== false && !app.doc) throw new CommandError('no image is open');
  const clean = validate(cmd.params || { type: 'object', properties: {} }, args);
  return cmd.run(clean, { source }) ?? { ok: true };
}

// ---------- helpers used by the commands below ----------

export function doc() {
  return app.doc;
}

export function targetLayer(args) {
  const d = doc();
  const layer = args.layer_id ? d.getLayer(args.layer_id) : d.activeLayer;
  if (!layer) throw new CommandError(`there is no layer with id "${args.layer_id}"`);
  return layer;
}

// Finds the rectangle of pixels that differ between two snapshots
// (compared 4 bytes at a time, so it's quick even on big images).
function changedBox(a, b) {
  const w = a.width;
  const h = a.height;
  const A = new Uint32Array(a.data.buffer, a.data.byteOffset, w * h);
  const B = new Uint32Array(b.data.buffer, b.data.byteOffset, w * h);
  let minX = w,
    minY = h,
    maxX = -1,
    maxY = -1;
  for (let y = 0; y < h; y++) {
    const row = y * w;
    let x = 0;
    while (x < w && A[row + x] === B[row + x]) x++;
    if (x === w) continue;
    let x2 = w - 1;
    while (A[row + x2] === B[row + x2]) x2--;
    if (x < minX) minX = x;
    if (x2 > maxX) maxX = x2;
    if (y < minY) minY = y;
    maxY = y;
  }
  return maxX < 0 ? null : { x: minX, y: minY, w: maxX - minX + 1, h: maxY - minY + 1 };
}

function crop(img, box) {
  const out = new ImageData(box.w, box.h);
  for (let y = 0; y < box.h; y++) {
    const from = ((box.y + y) * img.width + box.x) * 4;
    out.data.set(img.data.subarray(from, from + box.w * 4), y * box.w * 4);
  }
  return out;
}

// The part of a layer an edit can touch, as whole pixels inside the layer.
export function paintArea(layer, clip = true, bounds = null) {
  const W = layer.canvas.width;
  const H = layer.canvas.height;
  let x1 = 0,
    y1 = 0,
    x2 = W,
    y2 = H;
  const shrink = (b) => {
    x1 = Math.max(x1, Math.floor(b.x));
    y1 = Math.max(y1, Math.floor(b.y));
    x2 = Math.min(x2, Math.ceil(b.x + b.w));
    y2 = Math.min(y2, Math.ceil(b.y + b.h));
  };
  if (bounds) shrink(bounds);
  const sel = clip ? currentSelection() : null;
  if (sel && sel.mask.width === W && sel.mask.height === H) shrink({ x: sel.bounds.x, y: sel.bounds.y, w: sel.bounds.width, h: sel.bounds.height });
  // Nothing inside the layer: keep one pixel so the rest of the code has something to hold.
  if (x2 <= x1 || y2 <= y1) return { x: 0, y: 0, w: 1, h: 1 };
  return { x: x1, y: y1, w: x2 - x1, h: y2 - y1 };
}

// Draws on a layer and records an undo step with the before/after pixels
// (only the part that changed, to save memory).
// If part of the image is selected, only the selected area changes
// (pass { clip: false } for commands that handle the selection themselves).
//
// Remembering the whole layer before and after every edit is slow on big
// photos (a 24-megapixel layer is 96 MB each time), so only the part that can
// change is looked at: the selected area when there is a selection, and the
// `bounds` rectangle ({ x, y, w, h }) when the command knows where it draws
// (a brush stroke, for example).
export function paint(layer, label, drawFn, { clip = true, bounds = null } = {}) {
  const area = paintArea(layer, clip, bounds);
  const ctx = layer.ctx;
  const before = ctx.getImageData(area.x, area.y, area.w, area.h);
  ctx.save();
  try {
    if (area.w < layer.canvas.width || area.h < layer.canvas.height) {
      // Keeps the drawing inside the area. (putImageData ignores this, so
      // commands that use it get `area` and must stay inside it themselves.)
      ctx.beginPath();
      ctx.rect(area.x, area.y, area.w, area.h);
      ctx.clip();
    }
    drawFn(ctx, area);
  } finally {
    ctx.restore();
  }
  if (clip) clipToSelection(layer, before, area);
  const after = ctx.getImageData(area.x, area.y, area.w, area.h);
  // Painting on a text layer turns its words into ordinary pixels.
  const text = layer.text || null;
  layer.text = null;
  const box = changedBox(before, after);
  if (!box && !text) return markChanged();
  const b = box ? crop(before, box) : null;
  const a = box ? crop(after, box) : null;
  if (box) {
    // From here on the box is measured from the layer's corner, not the area's.
    box.x += area.x;
    box.y += area.y;
  }
  record({
    label,
    bytes: box ? box.w * box.h * 8 : 0,
    undo: () => {
      if (b) layer.ctx.putImageData(b, box.x, box.y);
      layer.text = text;
      markChanged({ layers: Boolean(text) });
    },
    redo: () => {
      if (a) layer.ctx.putImageData(a, box.x, box.y);
      layer.text = null;
      markChanged({ layers: Boolean(text) });
    },
  });
  markChanged({ layers: Boolean(text) });
}

// For edits that work on raw pixels (adjustments and filters). Reads only the
// area that can change, hands it to fn as an ImageData to change in place, and
// writes it back. `pad` is how many extra pixels around the area fn needs to
// see (a blur looks at its neighbours); Infinity means the whole layer.
export function editPixels(layer, label, fn, { pad = 0 } = {}) {
  paint(layer, label, (ctx, area) => {
    const x = Math.max(0, area.x - pad);
    const y = Math.max(0, area.y - pad);
    const w = Math.min(layer.canvas.width, area.x + area.w + pad) - x;
    const h = Math.min(layer.canvas.height, area.y + area.h + pad) - y;
    const img = ctx.getImageData(x, y, w, h);
    fn(img);
    ctx.putImageData(img, x, y, area.x - x, area.y - y, area.w, area.h);
  });
}

function applyStyle(ctx, a) {
  ctx.globalAlpha = a.opacity ?? 1;
  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';
}

function fillAndStroke(ctx, a, path) {
  if (!a.fill && !a.stroke) throw new CommandError('give a fill color, a stroke color, or both');
  if (a.fill) {
    ctx.fillStyle = a.fill;
    path ? ctx.fill(path) : ctx.fill();
  }
  if (a.stroke) {
    ctx.strokeStyle = a.stroke;
    ctx.lineWidth = a.stroke_width ?? 2;
    path ? ctx.stroke(path) : ctx.stroke();
  }
}

function rotateAround(ctx, cx, cy, degrees) {
  if (!degrees) return;
  ctx.translate(cx, cy);
  ctx.rotate((degrees * Math.PI) / 180);
  ctx.translate(-cx, -cy);
}

// Shared parameter descriptions, so every drawing command speaks the same language.
export const P = {
  layer_id: { type: 'string', description: 'Layer to draw on. Leave out to use the active layer.' },
  fill: { type: 'string', format: 'color', description: 'Fill color, any CSS color: "#ff8800", "rgb(255,136,0)", "rgba(0,0,0,0.5)", "skyblue".' },
  stroke: { type: 'string', format: 'color', description: 'Outline color (CSS color). Leave out for no outline.' },
  stroke_width: { type: 'number', minimum: 0.1, maximum: 2000, description: 'Outline thickness in pixels. Default 2.' },
  opacity: { type: 'number', minimum: 0, maximum: 1, description: 'Opacity from 0 (invisible) to 1 (solid). Default 1.' },
  rotation: { type: 'number', minimum: -360, maximum: 360, description: 'Rotation in degrees, clockwise, around the shape center.' },
  x: { type: 'number', description: 'Pixels from the left edge of the image.' },
  y: { type: 'number', description: 'Pixels from the top edge of the image.' },
  point: { type: 'array', minItems: 2, maxItems: 2, items: { type: 'number' }, description: '[x, y] in image pixels' },
};
export const obj = (properties, required = []) => ({ type: 'object', properties, required, additionalProperties: false });

// ---------- document and layer commands ----------

defineCommand({
  name: 'get_document_info',
  label: 'Document info',
  ai: true,
  description: 'Returns the image size and the list of layers (top layer first) with their ids, names, visibility and opacity, plus which layer is active.',
  params: obj({}),
  run: () => doc().describe(),
});

defineCommand({
  name: 'add_layer',
  label: 'New Layer',
  ai: true,
  description: 'Adds a new empty transparent layer directly above the active layer and makes it the active layer. Returns its id.',
  params: obj({ name: { type: 'string', maxLength: 80, description: 'Name shown in the Layers panel.' } }),
  run: (a) => {
    const d = doc();
    const layer = new Layer(a.name || `Layer ${d.layers.length}`, d.width, d.height);
    const index = d.indexOf(d.activeLayerId) + 1;
    const prevActive = d.activeLayerId;
    const apply = () => {
      d.layers.splice(index, 0, layer);
      d.activeLayerId = layer.id;
      markChanged({ layers: true });
    };
    apply();
    record({
      label: 'New Layer',
      bytes: layer.canvas.width * layer.canvas.height * 4,
      undo: () => {
        d.layers.splice(d.indexOf(layer.id), 1);
        d.activeLayerId = prevActive;
        markChanged({ layers: true });
      },
      redo: apply,
    });
    return { layer_id: layer.id, name: layer.name };
  },
});

defineCommand({
  name: 'select_layer',
  label: 'Select Layer',
  ai: true,
  description: 'Makes a layer the active layer, so drawing commands without a layer_id go onto it.',
  params: obj({ layer_id: { type: 'string', description: 'Id of the layer to make active.' } }, ['layer_id']),
  run: (a) => {
    const d = doc();
    if (!d.getLayer(a.layer_id)) throw new CommandError(`there is no layer with id "${a.layer_id}"`);
    d.activeLayerId = a.layer_id;
    markChanged({ layers: true, edit: false });
    return { active_layer_id: a.layer_id };
  },
});

function layerPropertyCommand(name, label, prop, spec, description, param = prop) {
  defineCommand({
    name,
    label,
    ai: true,
    description,
    params: obj({ layer_id: { type: 'string', description: 'Id of the layer.' }, [param]: spec }, ['layer_id', param]),
    run: (a) => {
      const layer = doc().getLayer(a.layer_id);
      if (!layer) throw new CommandError(`there is no layer with id "${a.layer_id}"`);
      const before = layer[prop];
      const after = a[param];
      layer[prop] = after;
      record({
        label,
        undo: () => {
          layer[prop] = before;
          markChanged({ layers: true });
        },
        redo: () => {
          layer[prop] = after;
          markChanged({ layers: true });
        },
      });
      markChanged({ layers: true });
      return { layer_id: layer.id, [param]: after };
    },
  });
}

layerPropertyCommand('rename_layer', 'Rename Layer', 'name', { type: 'string', maxLength: 80, description: 'New name.' }, 'Renames a layer.');
layerPropertyCommand('set_layer_visibility', 'Layer Visibility', 'visible', { type: 'boolean', description: 'true to show, false to hide.' }, 'Shows or hides a layer.');
layerPropertyCommand(
  'set_layer_blend_mode',
  'Blend Mode',
  'blendMode',
  { type: 'string', enum: Object.keys(BLEND_MODES), description: 'How the layer mixes with the layers below: normal, multiply (darkens, good for shadows), screen (lightens, good for glows), overlay/soft-light (adds contrast and color), color (recolors), etc.' },
  'Sets how a layer blends with the layers below it.',
  'blend_mode'
);
layerPropertyCommand('set_layer_opacity', 'Layer Opacity', 'opacity', { type: 'number', minimum: 0, maximum: 1, description: '0 to 1.' }, 'Sets how see-through a whole layer is.');

defineCommand({
  name: 'delete_layer',
  label: 'Delete Layer',
  ai: true,
  description: 'Deletes a layer. The last remaining layer cannot be deleted.',
  params: obj({ layer_id: { type: 'string', description: 'Id of the layer. Leave out to delete the active layer.' } }),
  run: (a) => {
    const d = doc();
    const layer = targetLayer(a);
    if (d.layers.length <= 1) throw new CommandError("the last layer can't be deleted");
    const index = d.indexOf(layer.id);
    const prevActive = d.activeLayerId;
    const apply = () => {
      d.layers.splice(d.indexOf(layer.id), 1);
      if (d.activeLayerId === layer.id) d.activeLayerId = d.layers[Math.max(0, index - 1)].id;
      markChanged({ layers: true });
    };
    apply();
    record({
      label: 'Delete Layer',
      bytes: layer.canvas.width * layer.canvas.height * 4,
      undo: () => {
        d.layers.splice(index, 0, layer);
        d.activeLayerId = prevActive;
        markChanged({ layers: true });
      },
      redo: apply,
    });
    return { deleted_layer_id: layer.id };
  },
});

// ---------- drawing commands ----------

defineCommand({
  name: 'fill_layer',
  label: 'Fill',
  ai: true,
  draws: true,
  description: 'Fills a layer with one color (covers everything on that layer, or only the selected area if there is a selection).',
  params: obj({ color: { ...P.fill, description: 'Fill color (CSS color).' }, opacity: P.opacity, layer_id: P.layer_id }, ['color']),
  run: (a) => {
    const layer = targetLayer(a);
    paint(layer, 'Fill', (ctx) => {
      ctx.globalAlpha = a.opacity ?? 1;
      ctx.fillStyle = a.color;
      ctx.fillRect(0, 0, layer.canvas.width, layer.canvas.height);
    });
  },
});

defineCommand({
  name: 'clear_layer',
  label: 'Clear Layer',
  ai: true,
  draws: true,
  description: 'Erases everything on a layer (or only the selected area if there is a selection), leaving it transparent.',
  params: obj({ layer_id: P.layer_id }),
  run: (a) => {
    const layer = targetLayer(a);
    paint(layer, 'Clear Layer', (ctx) => ctx.clearRect(0, 0, layer.canvas.width, layer.canvas.height));
  },
});

defineCommand({
  name: 'draw_rectangle',
  label: 'Rectangle',
  ai: true,
  draws: true,
  description: 'Draws a rectangle (optionally with rounded corners). x/y is the top-left corner.',
  params: obj(
    {
      x: P.x,
      y: P.y,
      width: { type: 'number', minimum: 0, description: 'Width in pixels.' },
      height: { type: 'number', minimum: 0, description: 'Height in pixels.' },
      corner_radius: { type: 'number', minimum: 0, description: 'Rounded corner radius in pixels. Default 0.' },
      fill: P.fill,
      stroke: P.stroke,
      stroke_width: P.stroke_width,
      rotation: P.rotation,
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['x', 'y', 'width', 'height']
  ),
  run: (a) =>
    paint(targetLayer(a), 'Rectangle', (ctx) => {
      applyStyle(ctx, a);
      rotateAround(ctx, a.x + a.width / 2, a.y + a.height / 2, a.rotation);
      ctx.beginPath();
      ctx.roundRect(a.x, a.y, a.width, a.height, a.corner_radius || 0);
      fillAndStroke(ctx, a);
    }),
});

defineCommand({
  name: 'draw_ellipse',
  label: 'Ellipse',
  ai: true,
  draws: true,
  description: 'Draws a circle or ellipse around a center point.',
  params: obj(
    {
      center_x: P.x,
      center_y: P.y,
      radius_x: { type: 'number', minimum: 0, description: 'Horizontal radius in pixels.' },
      radius_y: { type: 'number', minimum: 0, description: 'Vertical radius in pixels. Same as radius_x for a circle.' },
      fill: P.fill,
      stroke: P.stroke,
      stroke_width: P.stroke_width,
      rotation: P.rotation,
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['center_x', 'center_y', 'radius_x', 'radius_y']
  ),
  run: (a) =>
    paint(targetLayer(a), 'Ellipse', (ctx) => {
      applyStyle(ctx, a);
      ctx.beginPath();
      ctx.ellipse(a.center_x, a.center_y, a.radius_x, a.radius_y, ((a.rotation || 0) * Math.PI) / 180, 0, Math.PI * 2);
      fillAndStroke(ctx, a);
    }),
});

defineCommand({
  name: 'draw_line',
  label: 'Line',
  ai: true,
  draws: true,
  description:
    'Draws a line through a list of points, like a brush stroke. Set smooth=true for a flowing curve through the points. Set closed=true (with fill) to make a filled polygon.',
  params: obj(
    {
      points: { type: 'array', minItems: 2, maxItems: 2000, items: P.point, description: 'List of [x, y] points in image pixels.' },
      color: { ...P.stroke, description: 'Line color (CSS color).' },
      width: { type: 'number', minimum: 0.1, maximum: 2000, description: 'Line thickness in pixels. Default 4.' },
      smooth: { type: 'boolean', description: 'Curve smoothly through the points instead of straight segments. Default false.' },
      closed: { type: 'boolean', description: 'Connect the last point back to the first. Default false.' },
      fill: { ...P.fill, description: 'Fill color for the closed shape. Only used when closed=true.' },
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['points']
  ),
  run: (a) =>
    paint(targetLayer(a), 'Line', (ctx) => {
      applyStyle(ctx, a);
      const pts = a.points;
      ctx.beginPath();
      ctx.moveTo(pts[0][0], pts[0][1]);
      if (a.smooth && pts.length > 2) {
        for (let i = 1; i < pts.length - 1; i++) {
          const mx = (pts[i][0] + pts[i + 1][0]) / 2;
          const my = (pts[i][1] + pts[i + 1][1]) / 2;
          ctx.quadraticCurveTo(pts[i][0], pts[i][1], mx, my);
        }
        ctx.lineTo(pts.at(-1)[0], pts.at(-1)[1]);
      } else {
        for (const [x, y] of pts.slice(1)) ctx.lineTo(x, y);
      }
      if (a.closed) ctx.closePath();
      if (a.closed && a.fill) {
        ctx.fillStyle = a.fill;
        ctx.fill();
      }
      if (a.color || !(a.closed && a.fill)) {
        ctx.strokeStyle = a.color || '#000000';
        ctx.lineWidth = a.width ?? 4;
        ctx.stroke();
      }
    }),
});

defineCommand({
  name: 'draw_path',
  label: 'Path',
  ai: true,
  draws: true,
  description:
    'Draws any shape from an SVG path string (the "d" attribute: M, L, C, Q, A, Z and so on), in image pixel coordinates. Best for organic or detailed shapes: leaves, clouds, letters, silhouettes.',
  params: obj(
    {
      d: { type: 'string', maxLength: 50000, description: 'SVG path data, e.g. "M 10 10 C 40 0, 60 0, 90 10 L 50 80 Z".' },
      fill: P.fill,
      stroke: P.stroke,
      stroke_width: P.stroke_width,
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['d']
  ),
  run: (a) => {
    let path;
    try {
      path = new Path2D(a.d);
    } catch {
      throw new CommandError('the path data could not be read');
    }
    paint(targetLayer(a), 'Path', (ctx) => {
      applyStyle(ctx, a);
      fillAndStroke(ctx, a, path);
    });
  },
});

defineCommand({
  name: 'draw_gradient',
  label: 'Gradient',
  ai: true,
  draws: true,
  description:
    'Paints a smooth color gradient. Linear: colors change along the line from start to end. Radial: colors spread out in a circle from start, reaching the last color at the distance to end. Fills the whole layer unless a rectangle (x, y, width, height) is given. Great for skies, lighting and backgrounds.',
  params: obj(
    {
      type: { type: 'string', enum: ['linear', 'radial'], description: 'Gradient shape.' },
      start: P.point,
      end: P.point,
      stops: {
        type: 'array',
        minItems: 2,
        maxItems: 32,
        description: 'Colors along the gradient, in order.',
        items: obj({ offset: { type: 'number', minimum: 0, maximum: 1, description: '0 = start, 1 = end.' }, color: { ...P.fill, description: 'CSS color.' } }, ['offset', 'color']),
      },
      x: { type: 'number', description: 'Left edge of the area to fill (optional).' },
      y: { type: 'number', description: 'Top edge of the area to fill (optional).' },
      width: { type: 'number', minimum: 0, description: 'Width of the area to fill (optional).' },
      height: { type: 'number', minimum: 0, description: 'Height of the area to fill (optional).' },
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['type', 'start', 'end', 'stops']
  ),
  run: (a) => {
    const layer = targetLayer(a);
    paint(layer, 'Gradient', (ctx) => {
      applyStyle(ctx, a);
      const [x1, y1] = a.start;
      const [x2, y2] = a.end;
      const g =
        a.type === 'radial' ? ctx.createRadialGradient(x1, y1, 0, x1, y1, Math.max(1, Math.hypot(x2 - x1, y2 - y1))) : ctx.createLinearGradient(x1, y1, x2, y2);
      for (const s of a.stops) g.addColorStop(s.offset, s.color);
      ctx.fillStyle = g;
      const hasRect = [a.x, a.y, a.width, a.height].every((v) => v !== undefined);
      if (hasRect) ctx.fillRect(a.x, a.y, a.width, a.height);
      else ctx.fillRect(0, 0, layer.canvas.width, layer.canvas.height);
    });
  },
});

defineCommand({
  name: 'draw_text',
  label: 'Text',
  ai: true,
  draws: true,
  description: 'Writes a line of text. x/y is where the text starts, measured at the text baseline (the line letters sit on).',
  params: obj(
    {
      text: { type: 'string', maxLength: 2000, description: 'The words to write.' },
      x: P.x,
      y: P.y,
      size: { type: 'number', minimum: 1, maximum: 2000, description: 'Font size in pixels. Default 48.' },
      color: { ...P.fill, description: 'Text color (CSS color). Default black.' },
      font: { type: 'string', maxLength: 100, description: 'Font family, e.g. "Georgia", "Arial", "serif". Default "Segoe UI".' },
      bold: { type: 'boolean', description: 'Bold text. Default false.' },
      italic: { type: 'boolean', description: 'Italic text. Default false.' },
      align: { type: 'string', enum: ['left', 'center', 'right'], description: 'Which part of the text sits at x. Default left.' },
      outline: { ...P.stroke, description: 'Outline color around the letters (optional).' },
      outline_width: { type: 'number', minimum: 0.1, maximum: 200, description: 'Outline thickness. Default 2.' },
      rotation: P.rotation,
      opacity: P.opacity,
      layer_id: P.layer_id,
    },
    ['text', 'x', 'y']
  ),
  run: (a) =>
    paint(targetLayer(a), 'Text', (ctx) => {
      applyStyle(ctx, a);
      rotateAround(ctx, a.x, a.y, a.rotation);
      const family = (a.font || 'Segoe UI').replace(/[;{}]/g, '');
      ctx.font = `${a.italic ? 'italic ' : ''}${a.bold ? 'bold ' : ''}${a.size ?? 48}px "${family}", sans-serif`;
      ctx.textAlign = a.align || 'left';
      ctx.textBaseline = 'alphabetic';
      if (a.outline) {
        ctx.strokeStyle = a.outline;
        ctx.lineWidth = a.outline_width ?? 2;
        ctx.strokeText(a.text, a.x, a.y);
      }
      ctx.fillStyle = a.color || '#000000';
      ctx.fillText(a.text, a.x, a.y);
    }),
});

// ---------- looking at the image (AI only) ----------

defineCommand({
  name: 'view_canvas',
  label: 'View Canvas',
  ai: true,
  description:
    'Takes a fresh picture of the whole image as it looks now (all visible layers combined), so you can check your work. Use it after drawing to see the result.',
  params: obj({}),
  run: () => ({ image: true }), // the AI assistant turns this into a real picture
});

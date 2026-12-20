// Mnemosyne - the app window's starting point.
// Connects the menus, keyboard shortcuts, panels and file handling.
import { app, ImageDocument, Layer, setDocument, markChanged, BLEND_MODES, sizeProblem, MAX_PIXELS, MAX_SIDE } from './document.js';
import { insertLayer } from './select-commands.js';
import { on, emit } from './events.js';
import { execute, CommandError, defineCommand, obj } from './commands.js';
import * as history from './history.js';
import { initView, zoomIn, zoomOut, fitOnScreen, actualPixels, isTyping, view } from './view.js';
import { initToolbar, selectTool, toolForKey } from './tools.js';
import { initAiPanel, openSettings, focusInput, newChat } from './ai-panel.js';
import { isRunning as aiRunning } from './ai-agent.js';
import './edit-commands.js';
import { brightnessContrast, hueSaturation } from './edit-commands.js';
import { applyCrop } from './canvas-tools.js';
import { colors, setColor, swapColors, resetColors } from './colors.js';
import { showForm } from './forms.js';
import { newCanvas } from './document.js';
import { toProject, fromProject, canvasToDataUrl } from './project.js';
import { backgroundMask } from './smart-tools.js';
import { initConnector } from './connector.js';
import { initAutosave, offerRecovery, showRecent, showHistory, showShortcuts, showGettingStarted, showPreferences, loadPreferences } from './polish.js';
import './select-commands.js';
import './selection-tools.js';
import { closeEditor, isEditingText } from './text-shapes.js';
import * as filters from './filters.js';
import { blendWithSelection, currentSelection } from './selection.js';
import { levels, curves, histogram, levelsLut, curveLut } from './tone.js';
import { levelsGraph, curveEditor } from './curve-editor.js';

const VERSION = new URLSearchParams(window.location.search).get('version') || '?';
const $ = (id) => document.getElementById(id);

function status(text) {
  $('status-left').textContent = text;
}

function updateTitle() {
  const d = app.doc;
  document.title = d ? `${d.dirty ? '* ' : ''}${d.name} - Mnemosyne ${VERSION}` : `Mnemosyne ${VERSION}`;
}

// Runs a command from a button or menu and reports problems in the status bar.
function run(name, args) {
  try {
    return execute(name, args, { source: 'user' });
  } catch (err) {
    if (err instanceof CommandError) status(`Can't do that: ${err.message}`);
    else throw err;
  }
}

// ---------- files ----------

function newDocumentDialog() {
  const dlg = $('new-dialog');
  dlg.showModal();
}

function initNewDialog() {
  const preset = $('new-preset');
  preset.addEventListener('change', () => {
    if (preset.value === 'custom') return;
    const [w, h] = preset.value.split('x');
    $('new-width').value = w;
    $('new-height').value = h;
  });
  for (const id of ['new-width', 'new-height']) $(id).addEventListener('input', () => (preset.value = 'custom'));
  $('new-dialog').addEventListener('close', () => {
    if ($('new-dialog').returnValue !== 'ok') return;
    const width = Math.min(16000, Math.max(1, parseInt($('new-width').value, 10) || 1));
    const height = Math.min(16000, Math.max(1, parseInt($('new-height').value, 10) || 1));
    newDocument({ width, height, background: $('new-bg').value });
  });
}

export async function newDocument({ width, height, background = 'white', name = 'Untitled' }) {
  const tooBig = sizeProblem(width, height);
  if (tooBig) return status(`Can't make that image: ${tooBig}.`);
  if (!(await confirmDiscard())) return;
  history.clear();
  setDocument(new ImageDocument({ width, height, background, name }));
  status(`New image, ${width} x ${height}`);
  updateTitle();
}

// The AI (built-in or the Claude app) can start a new image, but never
// throws away unsaved work.
defineCommand({
  name: 'new_document',
  label: 'New Image',
  ai: true,
  needsDocument: false,
  description: 'Starts a new blank image. Only use it when no image is open or the person asks for a new one. Refuses if the open image has unsaved changes.',
  params: obj(
    {
      width: { type: 'integer', minimum: 1, maximum: 16000, description: 'Width in pixels.' },
      height: { type: 'integer', minimum: 1, maximum: 16000, description: 'Height in pixels.' },
      background: { type: 'string', enum: ['white', 'black', 'transparent'], description: 'Default white.' },
    },
    ['width', 'height']
  ),
  run: (a) => {
    if (app.doc && app.doc.dirty) throw new CommandError('the open image has unsaved changes. Ask the person to save or close it first.');
    const tooBig = sizeProblem(a.width, a.height);
    if (tooBig) throw new CommandError(tooBig);
    history.clear();
    setDocument(new ImageDocument({ width: a.width, height: a.height, background: a.background || 'white' }));
    updateTitle();
    return app.doc.describe();
  },
});

// Asks before replacing an image that has unsaved changes.
async function confirmDiscard() {
  if (!app.doc || !app.doc.dirty) return true;
  return window.mnemosyne.confirmDiscard(app.doc.name);
}

async function openFile() {
  if (!(await confirmDiscard())) return;
  const res = await window.mnemosyne.files.open();
  await openResult(res);
}

// Drag and drop: a picture dropped on an open image becomes a new layer;
// otherwise (or for a .mnem project) it opens.
function initDrop() {
  const ws = $('workspace');
  ws.addEventListener('dragover', (e) => {
    e.preventDefault();
    e.dataTransfer.dropEffect = 'copy';
  });
  ws.addEventListener('drop', async (e) => {
    e.preventDefault();
    const file = e.dataTransfer.files && e.dataTransfer.files[0];
    if (!file) return;
    const res = await window.mnemosyne.files.openDropped(file);
    if (!res || res.error) return status(res ? res.error : "Couldn't open that file.");
    if (app.doc && res.dataUrl) return placeAsLayer(res.dataUrl, res.name);
    if (await confirmDiscard()) openResult(res);
  });
}

async function placeAsLayer(dataUrl, name) {
  const img = new Image();
  img.src = dataUrl;
  try {
    await img.decode();
  } catch {
    return status(`Couldn't read ${name}.`);
  }
  const d = app.doc;
  // Shrink to fit if it's bigger than the image, and center it.
  const s = Math.min(1, d.width / img.naturalWidth, d.height / img.naturalHeight);
  const w = Math.round(img.naturalWidth * s);
  const h = Math.round(img.naturalHeight * s);
  const layer = new Layer(name.replace(/\.[^.]+$/, '').slice(0, 80) || 'Placed', d.width, d.height);
  layer.ctx.imageSmoothingQuality = 'high';
  layer.ctx.drawImage(img, Math.round((d.width - w) / 2), Math.round((d.height - h) / 2), w, h);
  insertLayer(layer, d.indexOf(d.activeLayerId) + 1, 'Place');
  status(`Placed ${name} as a new layer`);
}

// Opens what the main process read from disk (Open dialog, a double-clicked
// file, or a file dropped on the window).
async function openResult(res) {
  if (!res) return;
  if (res.error) return status(res.error);
  if (res.project !== undefined) return loadProject(res.project, res.name, res.path);
  await loadImage(res.dataUrl, res.name, res.path);
}

async function loadProject(json, name, path = null) {
  try {
    const doc = await fromProject(json, name);
    history.clear();
    doc.path = path;
    setDocument(doc);
    status(`Opened ${name} (${doc.width} x ${doc.height}, ${doc.layers.length} layer${doc.layers.length === 1 ? '' : 's'})`);
    updateTitle();
    return true;
  } catch (err) {
    status(`Couldn't open ${name}: ${err.message}`);
    return false;
  }
}

function loadImage(dataUrl, name, path = null) {
  return new Promise((resolve) => {
    const img = new Image();
    img.onload = () => {
      history.clear();
      let w = img.naturalWidth;
      let h = img.naturalHeight;
      // A picture bigger than Mnemosyne can handle opens at a smaller size,
      // as a new image, so saving can't overwrite the full-size original.
      const shrink = Math.min(1, MAX_SIDE / Math.max(w, h), Math.sqrt(MAX_PIXELS / (w * h)));
      if (shrink < 1) {
        w = Math.max(1, Math.floor(w * shrink));
        h = Math.max(1, Math.floor(h * shrink));
      }
      const doc = new ImageDocument({ width: w, height: h, background: 'transparent', name: shrink < 1 ? name.replace(/(\.[^.]+)?$/, ' (smaller)$1') : name });
      doc.layers[0].ctx.imageSmoothingQuality = 'high';
      doc.layers[0].ctx.drawImage(img, 0, 0, w, h);
      // Only formats Mnemosyne can write keep their path, so Save can't put PNG
      // data into a .gif or .bmp file; for those, Save asks where to save.
      doc.path = shrink < 1 || !/\.(png|jpe?g|webp)$/i.test(path || '') ? null : path;
      setDocument(doc);
      if (shrink < 1) status(`${name} is ${img.naturalWidth} x ${img.naturalHeight}, more than Mnemosyne can edit, so it opened at ${w} x ${h}. Your original file is unchanged.`);
      else status(`Opened ${name} (${w} x ${h})`);
      updateTitle();
      resolve(true);
    };
    img.onerror = () => {
      status(`Couldn't read ${name}. The file may be damaged.`);
      resolve(false);
    };
    img.src = dataUrl;
  });
}

let saving = false;

async function saveFile({ askWhere = false } = {}) {
  const d = app.doc;
  if (!d || saving) return;
  saving = true;
  try {
    await writeDocument(d, askWhere);
  } catch (err) {
    status(`Couldn't save: ${err.message || err}`);
  } finally {
    saving = false;
  }
}

async function writeDocument(d, askWhere) {
  let target = d.path;
  if (askWhere || !target) {
    // Layered work is suggested as a project file so nothing is lost.
    const layered = d.layers.length > 1 || d.layers.some((l) => l.text);
    const suggested = d.name.replace(/\.[^.]+$/, '') + (layered ? '.mnem' : '.png');
    const choice = await window.mnemosyne.files.chooseSavePath(suggested);
    if (!choice) return;
    target = choice.path;
  }
  closeEditor(true);
  const format = await window.mnemosyne.files.formatFor(target);
  const changesAtSave = d.changes;
  status('Saving...');
  let data;
  if (format === 'mnem') {
    try {
      data = await toProject(d);
    } catch (err) {
      // Far too long to hold as one piece of text, so far over the 500 MB a project can be.
      if (err instanceof RangeError) return status('Not saved: this project would be over 500 MB, too big for Mnemosyne to open again. Merge or delete some layers, or save it as a PNG or JPEG picture instead.');
      throw err;
    }
  } else {
    const { canvas } = d.composite({ background: format === 'jpeg' ? '#ffffff' : null });
    data = await canvasToDataUrl(canvas, `image/${format}`, 0.92);
  }
  const res = await window.mnemosyne.files.write(target, data);
  if (!res || res.error) return status(res ? res.error : 'Save failed.');
  d.path = res.path;
  d.name = res.name;
  // Edits made while the file was being written still count as unsaved.
  d.dirty = d.changes !== changesAtSave;
  emit('title'); // also tells crash recovery the work is safe
  const note = format !== 'mnem' && d.layers.length > 1 ? ' (layers combined into one picture; use Save As > Mnemosyne project to keep them)' : '';
  status(`Saved ${res.name}${note}`);
}

// ---------- panels ----------

function renderLayers() {
  refreshLayerProps();
  const list = $('layer-list');
  list.innerHTML = '';
  const d = app.doc;
  if (!d) {
    list.innerHTML = '<li class="empty">No image open.</li>';
    return;
  }
  for (const layer of [...d.layers].reverse()) {
    const li = document.createElement('li');
    li.className = 'layer' + (layer.id === d.activeLayerId ? ' active' : '') + (layer.visible ? '' : ' hidden-layer');
    li.dataset.id = layer.id;

    const eye = document.createElement('button');
    eye.className = 'eye';
    eye.title = layer.visible ? 'Hide layer' : 'Show layer';
    eye.textContent = layer.visible ? '◉' : '○';
    eye.addEventListener('click', (e) => {
      e.stopPropagation();
      run('set_layer_visibility', { layer_id: layer.id, visible: !layer.visible });
    });

    const thumb = document.createElement('canvas');
    thumb.className = 'thumb';
    const s = Math.min(36 / d.width, 28 / d.height);
    thumb.width = Math.max(1, Math.round(d.width * s));
    thumb.height = Math.max(1, Math.round(d.height * s));
    thumb.getContext('2d').drawImage(layer.canvas, 0, 0, thumb.width, thumb.height);

    const name = document.createElement('span');
    name.className = 'name';
    name.textContent = layer.name;
    name.title = 'Double-click to rename';
    name.addEventListener('dblclick', (e) => {
      e.stopPropagation();
      startRename(name, layer);
    });

    if (layer.text) {
      const badge = document.createElement('span');
      badge.className = 'badge';
      badge.textContent = 'T';
      badge.title = 'Text layer: click its words with the Type tool to edit';
      li.append(eye, badge, name);
    } else li.append(eye, thumb, name);
    li.addEventListener('click', () => run('select_layer', { layer_id: layer.id }));
    list.appendChild(li);
  }
}

// Blend mode and opacity of the active layer, above the layer list.
function initLayerProps() {
  const blend = $('layer-blend');
  const names = { 'color-dodge': 'Color Dodge', 'color-burn': 'Color Burn', 'hard-light': 'Hard Light', 'soft-light': 'Soft Light' };
  for (const mode of Object.keys(BLEND_MODES)) {
    const o = document.createElement('option');
    o.value = mode;
    o.textContent = names[mode] || mode[0].toUpperCase() + mode.slice(1);
    blend.appendChild(o);
  }
  blend.addEventListener('change', () => {
    const layer = app.doc && app.doc.activeLayer;
    if (layer) run('set_layer_blend_mode', { layer_id: layer.id, blend_mode: blend.value });
  });
  const opacity = $('layer-opacity');
  opacity.addEventListener('change', () => {
    const layer = app.doc && app.doc.activeLayer;
    const v = Math.max(0, Math.min(100, Number(opacity.value) || 0));
    if (layer) run('set_layer_opacity', { layer_id: layer.id, opacity: v / 100 });
  });
  opacity.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') opacity.blur();
  });
}

function refreshLayerProps() {
  const layer = app.doc && app.doc.activeLayer;
  $('layer-blend').disabled = $('layer-opacity').disabled = !layer;
  if (!layer) return;
  $('layer-blend').value = layer.blendMode;
  if (document.activeElement !== $('layer-opacity')) $('layer-opacity').value = Math.round(layer.opacity * 100);
}

function startRename(span, layer) {
  const input = document.createElement('input');
  input.className = 'rename';
  input.value = layer.name;
  span.replaceWith(input);
  input.focus();
  input.select();
  let done = false;
  const finish = (save) => {
    if (done) return;
    done = true;
    const value = input.value.trim();
    if (save && value && value !== layer.name) run('rename_layer', { layer_id: layer.id, name: value.slice(0, 80) });
    else renderLayers();
  };
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') finish(true);
    if (e.key === 'Escape') finish(false);
    e.stopPropagation();
  });
  input.addEventListener('blur', () => finish(true));
}

// Thumbnails redraw a moment after changes, not on every single change.
let thumbTimer = null;
function scheduleLayerRefresh() {
  clearTimeout(thumbTimer);
  thumbTimer = setTimeout(renderLayers, 150);
}

function initColors() {
  const input = $('color-input');
  let editing = 'fg';
  const paint = () => {
    $('swatch-fg').style.background = colors.fg;
    $('swatch-bg').style.background = colors.bg;
  };
  for (const which of ['fg', 'bg']) {
    $(`swatch-${which}`).addEventListener('click', () => {
      editing = which;
      input.value = colors[which];
      input.click();
    });
  }
  input.addEventListener('input', () => setColor(editing, input.value));
  on('colors:swap', swapColors);
  on('colors:reset', resetColors);
  on('colors', paint);
  paint();
}

// ---------- Image menu: dialogs with live preview ----------

// Shows an adjustment on the active layer while its dialog is open.
function previewAdjustment(layer, fn) {
  const c = newCanvas(layer.canvas.width, layer.canvas.height);
  const g = c.getContext('2d', { willReadFrequently: true });
  const original = layer.ctx.getImageData(0, 0, c.width, c.height);
  let pending = null;
  let frame = 0;
  app.preview = { layerId: layer.id, draw: (ctx, l, x, y, w, h) => ctx.drawImage(c, x, y, w, h) };
  const update = (values) => {
    pending = values;
    if (frame) return;
    frame = requestAnimationFrame(() => {
      frame = 0;
      const img = new ImageData(new Uint8ClampedArray(original.data), original.width, original.height);
      fn(img.data, pending, img);
      blendWithSelection(original.data, img.data);
      g.putImageData(img, 0, 0);
      emit('render');
    });
  };
  update({});
  return update;
}

function needLayer() {
  if (!app.doc) {
    status('Open or create an image first.');
    return null;
  }
  return app.doc.activeLayer;
}

async function adjustmentDialog(heading, fields, applyFn, command, tidy = (v) => v) {
  const layer = needLayer();
  if (!layer) return;
  if (!layer.visible) return status('The active layer is hidden. Show it (click its eye) first.');
  const update = previewAdjustment(layer, applyFn);
  update(Object.fromEntries(fields.filter((f) => f.type !== 'custom').map((f) => [f.id, f.value])));
  const values = await showForm({ heading, fields, onInput: (v) => update(v) });
  app.preview = null;
  emit('render');
  if (values) run(command, { ...tidy(values), layer_id: layer.id });
}

const brightnessContrastDialog = () =>
  adjustmentDialog(
    'Brightness/Contrast',
    [
      { id: 'brightness', label: 'Brightness', type: 'range', min: -100, max: 100, value: 0 },
      { id: 'contrast', label: 'Contrast', type: 'range', min: -100, max: 100, value: 0 },
    ],
    (data, v) => brightnessContrast(data, v.brightness || 0, v.contrast || 0),
    'adjust_brightness_contrast'
  );

const hueSaturationDialog = () =>
  adjustmentDialog(
    'Hue/Saturation',
    [
      { id: 'hue', label: 'Hue', type: 'range', min: -180, max: 180, value: 0 },
      { id: 'saturation', label: 'Saturation', type: 'range', min: -100, max: 100, value: 0 },
      { id: 'lightness', label: 'Lightness', type: 'range', min: -100, max: 100, value: 0 },
    ],
    (data, v) => hueSaturation(data, v.hue || 0, v.saturation || 0, v.lightness || 0),
    'adjust_hue_saturation'
  );

// Levels and Curves show a graph of the layer's brightness (how much of the
// picture is dark, medium and bright) to steer by.
const CHANNEL_FIELD = {
  id: 'channel',
  label: 'Colors',
  type: 'select',
  value: 'rgb',
  options: [
    ['rgb', 'All (RGB)'],
    ['red', 'Red only'],
    ['green', 'Green only'],
    ['blue', 'Blue only'],
  ],
};

function layerHistogram() {
  const layer = app.doc && app.doc.activeLayer;
  return layer ? histogram(layer.ctx.getImageData(0, 0, layer.canvas.width, layer.canvas.height).data) : null;
}

function levelsDialog() {
  if (!needLayer()) return;
  const hist = layerHistogram();
  // The black point always stays below the white point.
  const tidy = (v) => ({ ...v, white: Math.max(v.white ?? 255, (v.black ?? 0) + 1) });
  return adjustmentDialog(
    'Levels',
    [
      { id: 'graph', type: 'custom', build: (box) => levelsGraph(box, hist) },
      { id: 'black', label: 'Black point (darker shadows)', type: 'range', min: 0, max: 254, value: 0 },
      { id: 'gamma', label: 'Midtones (above 1 = brighter)', type: 'range', min: 0.1, max: 3, step: 0.01, value: 1 },
      { id: 'white', label: 'White point (brighter highlights)', type: 'range', min: 1, max: 255, value: 255 },
      CHANNEL_FIELD,
    ],
    (data, v) => levels(data, tidy(v)),
    'adjust_levels',
    tidy
  );
}

function curvesDialog() {
  if (!needLayer()) return;
  const hist = layerHistogram();
  return adjustmentDialog(
    'Curves',
    [{ id: 'points', type: 'custom', build: (box, changed) => curveEditor(box, changed, hist) }, CHANNEL_FIELD],
    (data, v) => curves(data, v.points || [], v.channel),
    'adjust_curves'
  );
}

// Filters and extra adjustments. Big images preview slowly with heavy
// filters, so the preview only runs on images up to about 4 megapixels.
function filterDialog(heading, fields, fn, command) {
  const d = app.doc;
  const big = d && d.width * d.height > 4_000_000;
  return adjustmentDialog(heading, fields, big ? () => {} : (_data, v, img) => fn(img, v), command);
}

const FILTERS = {
  'filter.blur': () => filterDialog('Gaussian Blur', [{ id: 'radius', label: 'Radius (px)', type: 'range', min: 0.5, max: 100, step: 0.5, value: 4 }], (img, v) => filters.gaussianBlur(img, v.radius), 'filter_gaussian_blur'),
  'filter.motionBlur': () =>
    filterDialog(
      'Motion Blur',
      [
        { id: 'angle', label: 'Angle', type: 'range', min: -90, max: 90, value: 0 },
        { id: 'distance', label: 'Distance (px)', type: 'range', min: 1, max: 200, value: 20 },
      ],
      (img, v) => filters.motionBlur(img, v.angle, v.distance),
      'filter_motion_blur'
    ),
  'filter.sharpen': () =>
    filterDialog(
      'Unsharp Mask',
      [
        { id: 'amount', label: 'Amount (%)', type: 'range', min: 1, max: 500, value: 100 },
        { id: 'radius', label: 'Radius (px)', type: 'range', min: 0.1, max: 50, step: 0.1, value: 1 },
        { id: 'threshold', label: 'Threshold', type: 'range', min: 0, max: 255, value: 0 },
      ],
      (img, v) => filters.unsharpMask(img, v.amount, v.radius, v.threshold),
      'filter_sharpen'
    ),
  'filter.noise': () =>
    filterDialog(
      'Add Noise',
      [
        { id: 'amount', label: 'Amount (%)', type: 'range', min: 1, max: 100, value: 10 },
        { id: 'monochrome', label: 'Monochromatic', type: 'checkbox', value: false },
      ],
      (img, v) => filters.addNoise(img, v.amount, v.monochrome),
      'filter_add_noise'
    ),
  'filter.pixelate': () => filterDialog('Mosaic', [{ id: 'cell_size', label: 'Cell size (px)', type: 'range', min: 2, max: 200, value: 10 }], (img, v) => filters.pixelate(img, v.cell_size), 'filter_pixelate'),
  'filter.edges': () => run('filter_find_edges', {}),
  'filter.emboss': () => run('filter_emboss', {}),
  'adjust.posterize': () => filterDialog('Posterize', [{ id: 'levels', label: 'Levels', type: 'range', min: 2, max: 32, value: 4 }], (img, v) => filters.posterize(img, v.levels), 'adjust_posterize'),
  'adjust.threshold': () => filterDialog('Threshold', [{ id: 'level', label: 'Level', type: 'range', min: 1, max: 255, value: 128 }], (img, v) => filters.threshold(img, v.level), 'adjust_threshold'),
};

async function generateDialog() {
  if (!needLayer()) return;
  const d = app.doc;
  const values = await showForm({
    heading: 'Generate Image',
    fields: [
      { id: 'prompt', label: 'Describe the picture', type: 'text', value: '' },
      { id: 'negative_prompt', label: 'Avoid (optional)', type: 'text', value: 'blurry, text, watermark' },
      { id: 'steps', label: 'Quality steps', type: 'number', min: 1, max: 150, value: 25 },
    ],
    okLabel: 'Generate',
  });
  if (!values || !values.prompt.trim()) return;
  status('Generating... this can take a while.');
  try {
    await execute('generate_image', { prompt: values.prompt.trim(), negative_prompt: values.negative_prompt || undefined, steps: Math.round(values.steps) }, { source: 'user' });
    status('Generated a new layer.');
  } catch (err) {
    status(`Can't do that: ${err.message}`);
  }
}

async function removeBackgroundDialog() {
  const layer = needLayer();
  if (!layer) return;
  await adjustmentDialog(
    'Remove Background',
    [{ id: 'tolerance', label: 'Tolerance', type: 'range', min: 1, max: 150, value: 32 }],
    (data, v, img) => {
      const { mask } = backgroundMask(img, v.tolerance || 32);
      const m = mask.getContext('2d').getImageData(0, 0, img.width, img.height).data;
      for (let i = 3; i < data.length; i += 4) if (m[i]) data[i] = 0;
    },
    'remove_background'
  );
}

async function featherDialog() {
  if (!needLayer()) return;
  if (!currentSelection()) return status('Select something first.');
  const values = await showForm({ heading: 'Feather Selection', fields: [{ id: 'radius', label: 'Feather radius (px)', type: 'number', min: 0.5, max: 500, value: 5 }] });
  if (values) run('feather_selection', { radius: values.radius });
}

// Cut, copy and paste work on text while typing in a text box, and on the image otherwise.
function typingInField() {
  const el = document.activeElement;
  return Boolean(el && (el.tagName === 'TEXTAREA' || (el.tagName === 'INPUT' && ['text', 'number', 'password', 'search', ''].includes(el.type))));
}

function clipboardAction(kind) {
  if (typingInField()) return kind === 'paste' ? window.mnemosyne.clipboard.pasteText() : document.execCommand(kind);
  if (document.querySelector('dialog[open]')) return;
  if (kind === 'paste') {
    if (!app.doc) return status('Open or create an image first.');
    return Promise.resolve(run('paste', {})).then(() => status('Pasted as a new layer'));
  }
  if (!needLayer()) return;
  return Promise.resolve(run('copy', { cut: kind === 'cut' })).then(() => status(kind === 'cut' ? 'Cut to the clipboard' : 'Copied to the clipboard'));
}

function selectAll() {
  if (typingInField()) return document.execCommand('selectAll');
  if (needLayer()) run('select_all', {});
}

function fillWith(which) {
  const layer = needLayer();
  if (!layer) return;
  run('fill_layer', { color: colors[which] });
}

async function imageSizeDialog() {
  if (!needLayer()) return;
  const d = app.doc;
  const ratio = d.width / d.height;
  const values = await showForm({
    heading: 'Image Size',
    fields: [
      { id: 'width', label: 'Width (px)', type: 'number', min: 1, max: 16000, value: d.width },
      { id: 'height', label: 'Height (px)', type: 'number', min: 1, max: 16000, value: d.height },
      { id: 'keep', label: 'Keep proportions', type: 'checkbox', value: true },
    ],
    onInput: (v, changed) => {
      if (!v.keep) return null;
      if (changed === 'width' && v.width > 0) return { height: Math.max(1, Math.round(v.width / ratio)) };
      if (changed === 'height' && v.height > 0) return { width: Math.max(1, Math.round(v.height * ratio)) };
      return null;
    },
  });
  if (values) run('resize_image', { width: Math.round(values.width), height: Math.round(values.height) });
}

async function canvasSizeDialog() {
  if (!needLayer()) return;
  const d = app.doc;
  const values = await showForm({
    heading: 'Canvas Size',
    fields: [
      { id: 'width', label: 'Width (px)', type: 'number', min: 1, max: 16000, value: d.width },
      { id: 'height', label: 'Height (px)', type: 'number', min: 1, max: 16000, value: d.height },
      {
        id: 'anchor',
        label: 'Keep the image at',
        type: 'select',
        value: 'center',
        options: [
          ['center', 'Center'],
          ['top-left', 'Top left'],
          ['top', 'Top'],
          ['top-right', 'Top right'],
          ['left', 'Left'],
          ['right', 'Right'],
          ['bottom-left', 'Bottom left'],
          ['bottom', 'Bottom'],
          ['bottom-right', 'Bottom right'],
        ],
      },
    ],
  });
  if (values) run('resize_canvas', { width: Math.round(values.width), height: Math.round(values.height), anchor: values.anchor });
}

function cropMenu() {
  if (!needLayer()) return;
  selectTool('crop');
  applyCrop();
}

// ---------- menus and keys ----------

// When typing in a text box, Ctrl+Z should undo the typing, not the image.
// An empty box (like the AI chat box right after sending) undoes the image.
function textFieldFocused() {
  const el = document.activeElement;
  return Boolean(el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') && el.value !== '');
}

function doUndo() {
  if (textFieldFocused()) return document.execCommand('undo');
  if (document.querySelector('dialog[open]')) return;
  if (aiRunning()) return status('Wait for the AI to finish (or press Stop) before undoing.');
  const label = history.undo();
  status(label ? `Undid: ${label}` : 'Nothing to undo.');
}

function doRedo() {
  if (textFieldFocused()) return document.execCommand('redo');
  if (document.querySelector('dialog[open]')) return;
  if (aiRunning()) return;
  const label = history.redo();
  status(label ? `Redid: ${label}` : 'Nothing to redo.');
}

const MENU = {
  'file.new': newDocumentDialog,
  'file.open': openFile,
  'file.save': () => saveFile(),
  'file.saveAs': () => saveFile({ askWhere: true }),
  'edit.undo': doUndo,
  'edit.history': () => !document.querySelector('dialog[open]') && showHistory(),
  'help.start': () => !document.querySelector('dialog[open]') && showGettingStarted(),
  'help.shortcuts': () => !document.querySelector('dialog[open]') && showShortcuts(),
  'edit.preferences': () => !document.querySelector('dialog[open]') && showPreferences(),
  'edit.redo': doRedo,
  'edit.cut': () => clipboardAction('cut'),
  'edit.copy': () => clipboardAction('copy'),
  'edit.paste': () => clipboardAction('paste'),
  'edit.clear': () => {
    if (!needLayer()) return;
    if (!currentSelection()) return status('Select an area first (or use Layer > Delete Layer to remove the whole layer).');
    run('clear_layer', {});
  },
  'edit.fillFg': () => fillWith('fg'),
  'edit.fillBg': () => fillWith('bg'),
  'layer.new': () => run('add_layer', {}),
  'layer.duplicate': () => run('duplicate_layer', {}),
  'layer.delete': () => run('delete_layer', {}),
  'layer.viaCopy': () => run('layer_via_copy', {}),
  'layer.viaCut': () => run('layer_via_copy', { cut: true }),
  'layer.up': () => run('move_layer_in_stack', { direction: 'up' }),
  'layer.down': () => run('move_layer_in_stack', { direction: 'down' }),
  'layer.top': () => run('move_layer_in_stack', { direction: 'top' }),
  'layer.bottom': () => run('move_layer_in_stack', { direction: 'bottom' }),
  'layer.mergeDown': () => run('merge_down', {}),
  'layer.flatten': () => run('flatten_image', {}),
  'select.all': selectAll,
  'select.none': () => run('deselect', {}),
  'select.inverse': () => run('invert_selection', {}),
  'select.feather': featherDialog,
  'select.subject': () => run('select_subject', {}),
  'image.autoTone': () => run('auto_tone', {}),
  'image.removeBackground': removeBackgroundDialog,
  'ai.generate': generateDialog,
  'select.crop': () => run('crop_to_selection', {}),
  ...FILTERS,
  'adjust.brightnessContrast': brightnessContrastDialog,
  'adjust.hueSaturation': hueSaturationDialog,
  'adjust.levels': levelsDialog,
  'adjust.curves': curvesDialog,
  'adjust.invert': () => run('invert_colors', {}),
  'adjust.desaturate': () => run('desaturate', {}),
  'image.size': imageSizeDialog,
  'image.canvasSize': canvasSizeDialog,
  'image.crop': cropMenu,
  'image.rotate90': () => run('rotate_image', { degrees: 90 }),
  'image.rotate180': () => run('rotate_image', { degrees: 180 }),
  'image.rotate270': () => run('rotate_image', { degrees: 270 }),
  'image.flipH': () => run('flip_image', { direction: 'horizontal' }),
  'image.flipV': () => run('flip_image', { direction: 'vertical' }),
  'view.zoomIn': () => zoomIn(),
  'view.zoomOut': () => zoomOut(),
  'view.fit': () => fitOnScreen(),
  'view.actual': () => actualPixels(),
  'ai.settings': openSettings,
  'ai.focus': focusInput,
  'ai.newChat': newChat,
};

export function menu(command) {
  const fn = MENU[command];
  if (fn) fn(); // not awaited: many open a dialog that waits for the person
}

function initKeys() {
  document.addEventListener('keydown', (e) => {
    if (isTyping(e) || document.querySelector('dialog[open]')) return;
    if (e.key === 'Delete' || (e.key === 'Backspace' && !e.ctrlKey && !e.altKey && !e.metaKey)) {
      e.preventDefault();
      return menu('edit.clear');
    }
    if (e.key === 'Backspace' && e.altKey) {
      e.preventDefault();
      return menu('edit.fillFg');
    }
    if (e.key === 'Backspace' && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      return menu('edit.fillBg');
    }
    if (e.ctrlKey || e.metaKey || e.altKey) {
      // Ctrl+Y as a second Redo shortcut, like many Windows apps.
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') {
        e.preventDefault();
        doRedo();
      }
      return;
    }
    const k = e.key.toLowerCase();
    if (k === 'x') return emit('colors:swap');
    if (k === 'd') return emit('colors:reset');
    const tool = toolForKey(e.key);
    if (tool) selectTool(tool.id);
  });
}

// ---------- start ----------

function init() {
  document.title = `Mnemosyne ${VERSION}`;
  $('version').textContent = `Version ${VERSION}`;
  $('status-version').textContent = `Mnemosyne ${VERSION}`;
  $('welcome-new').addEventListener('click', newDocumentDialog);
  $('welcome-open').addEventListener('click', openFile);
  $('layer-add').addEventListener('click', () => run('add_layer', {}));
  $('layer-delete').addEventListener('click', () => run('delete_layer', {}));
  $('layer-duplicate').addEventListener('click', () => run('duplicate_layer', {}));
  initLayerProps();

  initToolbar();
  initView();
  initColors();
  initNewDialog();
  initKeys();
  initAiPanel();
  initConnector();
  initAutosave();
  loadPreferences();
  offerRecovery(loadProject);
  showRecent();
  // Something unexpected went wrong: say so instead of failing silently.
  window.addEventListener('error', (e) => status(`Something went wrong: ${e.message}`));
  window.addEventListener('unhandledrejection', (e) => status(`Something went wrong: ${(e.reason && e.reason.message) || e.reason}`));

  window.mnemosyne.onMenu(menu);
  initDrop();
  window.mnemosyne.onOpenFile(async (res) => {
    if (await confirmDiscard()) openResult(res);
  });

  const showSize = () => ($('status-size').textContent = app.doc ? `${app.doc.width} x ${app.doc.height} px` : '');
  on('document', (d) => {
    $('welcome').hidden = Boolean(d);
    if (!d) showRecent();
    showSize();
    renderLayers();
  });
  on('size', showSize);
  on('layers', renderLayers);
  on('render', scheduleLayerRefresh);
  on('title', updateTitle);
  on('history', updateTitle);
  on('status', status);
  on('zoom', (z) => ($('status-zoom').textContent = `${Math.round(z * 1000) / 10}%`));
  on('cursor', (p) => ($('status-cursor').textContent = p ? `X ${p.x}, Y ${p.y}` : ''));

  // Ask before closing with unsaved work (the main process shows the question).
  window.addEventListener('beforeunload', (e) => {
    if (app.doc && app.doc.dirty) {
      e.preventDefault();
      e.returnValue = false;
    }
  });
}

// For automated tests and future plugins: a small window into the app.
window.__mnemosyne = { app, execute, history, menu, newDocument, loadImage, loadProject, placeAsLayer, toProject, markChanged, colors, selectTool, view, filters, tone: { levelsLut, curveLut } };

init();

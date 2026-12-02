// The settings shown in the bar above the canvas for the current tool
// (brush size, hardness, opacity...).
import { emit } from './events.js';

export const brushOptions = { size: 20, hardness: 0.8, opacity: 1 };
export const eraserOptions = { size: 40, hardness: 0.8, opacity: 1 };
export const shapeOptions = { shape: 'rectangle', fill: true, stroke: false, strokeWidth: 4, radius: 20 };
export const textOptions = { font: 'Segoe UI', size: 48, bold: false, italic: false, align: 'left' };
export const gradientOptions = { type: 'linear', toTransparent: false };
export const bucketOptions = { tolerance: 32, contiguous: true, sampleAll: false };
export const selectOptions = { shape: 'rectangle', feather: 0, tolerance: 32, contiguous: true, sampleAll: false };

function choice(label, options, get, set) {
  const wrap = document.createElement('label');
  wrap.className = 'opt';
  const text = document.createElement('span');
  text.textContent = label;
  const sel = document.createElement('select');
  for (const [value, name] of options) {
    const o = document.createElement('option');
    o.value = value;
    o.textContent = name;
    sel.appendChild(o);
  }
  sel.value = get();
  sel.addEventListener('change', () => set(sel.value));
  wrap.append(text, sel);
  wrap.refresh = () => (sel.value = get());
  return wrap;
}

function check(label, get, set) {
  const wrap = document.createElement('label');
  wrap.className = 'opt';
  const box = document.createElement('input');
  box.type = 'checkbox';
  box.checked = get();
  box.addEventListener('change', () => set(box.checked));
  const text = document.createElement('span');
  text.textContent = label;
  wrap.append(box, text);
  wrap.refresh = () => (box.checked = get());
  return wrap;
}

function slider(label, min, max, step, get, set, format = (v) => v) {
  const wrap = document.createElement('label');
  wrap.className = 'opt';
  const text = document.createElement('span');
  text.textContent = label;
  const range = document.createElement('input');
  range.type = 'range';
  range.min = min;
  range.max = max;
  range.step = step;
  range.value = get();
  const value = document.createElement('span');
  value.className = 'opt-value';
  value.textContent = format(get());
  range.addEventListener('input', () => {
    set(Number(range.value));
    value.textContent = format(Number(range.value));
    emit('render');
  });
  wrap.append(text, range, value);
  wrap.refresh = () => {
    range.value = get();
    value.textContent = format(get());
  };
  return wrap;
}

function button(label, onClick, primary = false) {
  const b = document.createElement('button');
  b.className = 'btn small' + (primary ? ' primary' : '');
  b.textContent = label;
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

let refreshers = [];

export function renderOptions(tool, extras = {}) {
  const box = document.getElementById('options-controls');
  box.innerHTML = '';
  refreshers = [];
  const hint = document.getElementById('options-hint');
  hint.textContent = tool.ready ? tool.hint || '' : 'This tool arrives in a later version. Meanwhile, the AI Assistant can help.';
  if (tool.id === 'brush' || tool.id === 'eraser') {
    const o = tool.id === 'brush' ? brushOptions : eraserOptions;
    const px = (v) => `${v}px`;
    const pct = (v) => `${Math.round(v * 100)}%`;
    const items = [
      slider('Size', 1, 500, 1, () => o.size, (v) => (o.size = v), px),
      slider('Hardness', 0, 1, 0.01, () => o.hardness, (v) => (o.hardness = v), pct),
      slider('Opacity', 0.01, 1, 0.01, () => o.opacity, (v) => (o.opacity = v), pct),
    ];
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'marquee' || tool.id === 'lasso' || tool.id === 'wand') {
    const o = selectOptions;
    const items = [];
    if (tool.id === 'marquee')
      items.push(
        choice(
          'Shape',
          [
            ['rectangle', 'Rectangle'],
            ['ellipse', 'Ellipse'],
          ],
          () => o.shape,
          (v) => (o.shape = v)
        )
      );
    if (tool.id === 'wand') {
      items.push(slider('Tolerance', 0, 255, 1, () => o.tolerance, (v) => (o.tolerance = v)));
      items.push(check('Contiguous', () => o.contiguous, (v) => (o.contiguous = v)));
      items.push(check('Sample all layers', () => o.sampleAll, (v) => (o.sampleAll = v)));
    }
    items.push(slider('Feather', 0, 100, 1, () => o.feather, (v) => (o.feather = v), (v) => `${v}px`));
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'shape') {
    const o = shapeOptions;
    const items = [
      choice('Shape', [['rectangle', 'Rectangle'], ['rounded', 'Rounded Rectangle'], ['ellipse', 'Ellipse'], ['line', 'Line']], () => o.shape, (v) => (o.shape = v)),
      check('Fill (foreground)', () => o.fill, (v) => (o.fill = v)),
      check('Stroke (background)', () => o.stroke, (v) => (o.stroke = v)),
      slider('Width', 1, 100, 1, () => o.strokeWidth, (v) => (o.strokeWidth = v), (v) => `${v}px`),
      slider('Corners', 0, 200, 1, () => o.radius, (v) => (o.radius = v), (v) => `${v}px`),
    ];
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'text') {
    const o = textOptions;
    const changed = () => emit('text-options');
    const items = [
      choice('Font', (extras.fonts || ['Segoe UI']).map((f) => [f, f]), () => o.font, (v) => ((o.font = v), changed())),
      slider('Size', 6, 400, 1, () => o.size, (v) => ((o.size = v), changed()), (v) => `${v}px`),
      check('Bold', () => o.bold, (v) => ((o.bold = v), changed())),
      check('Italic', () => o.italic, (v) => ((o.italic = v), changed())),
      choice('Align', [['left', 'Left'], ['center', 'Center'], ['right', 'Right']], () => o.align, (v) => ((o.align = v), changed())),
    ];
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'gradient') {
    const o = gradientOptions;
    const items = [
      choice('Type', [['linear', 'Linear'], ['radial', 'Radial']], () => o.type, (v) => (o.type = v)),
      check('Foreground to transparent', () => o.toTransparent, (v) => (o.toTransparent = v)),
    ];
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'bucket') {
    const o = bucketOptions;
    const items = [
      slider('Tolerance', 0, 255, 1, () => o.tolerance, (v) => (o.tolerance = v)),
      check('Contiguous', () => o.contiguous, (v) => (o.contiguous = v)),
      check('Sample all layers', () => o.sampleAll, (v) => (o.sampleAll = v)),
    ];
    box.append(...items);
    refreshers = items.map((i) => i.refresh);
  }
  if (tool.id === 'crop') box.append(button('Cancel', extras.cancelCrop || (() => {})), button('Crop', extras.applyCrop || (() => {}), true));
}

export function refreshOptions() {
  refreshers.forEach((r) => r());
}

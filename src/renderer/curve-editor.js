// The little graphs inside the Curves and Levels dialogs.
// Each builds itself inside a box given by the form (see forms.js, field type
// "custom") and returns { get, update }: `get` gives the field's value and
// `update` redraws it when other fields in the dialog change.
import { curveLut } from './tone.js';

const SIZE = 256;

function makeCanvas(box, height, className) {
  const dpr = window.devicePixelRatio || 1;
  const c = document.createElement('canvas');
  c.className = className;
  c.width = SIZE * dpr;
  c.height = height * dpr;
  box.appendChild(c);
  const g = c.getContext('2d');
  g.scale(dpr, dpr);
  return { c, g };
}

function drawHistogram(g, hist, height) {
  if (!hist) return;
  // The tallest bar is ignored when it towers over the rest (a plain white
  // background, say), so the rest of the graph stays readable.
  const sorted = Array.from(hist).sort((a, b) => b - a);
  const top = Math.max(1, sorted[0] > sorted[1] * 4 ? sorted[1] : sorted[0]);
  g.fillStyle = 'rgba(141, 144, 151, 0.55)';
  for (let v = 0; v < 256; v++) {
    const bar = Math.min(height, (hist[v] / top) * height);
    if (bar > 0) g.fillRect(v, height - bar, 1, bar);
  }
}

// Levels: the brightness graph with a line at the black point and the white point.
export function levelsGraph(box, hist) {
  const H = 72;
  const { g } = makeCanvas(box, H, 'tone-graph');
  const draw = (v = {}) => {
    g.clearRect(0, 0, SIZE, H);
    drawHistogram(g, hist, H);
    g.fillStyle = 'rgba(0, 0, 0, 0.45)';
    const black = v.black ?? 0;
    const white = v.white ?? 255;
    g.fillRect(0, 0, black, H);
    g.fillRect(white + 1, 0, SIZE - white - 1, H);
    g.fillStyle = '#8fa8ff';
    g.fillRect(black, 0, 1, H);
    g.fillRect(white, 0, 1, H);
  };
  draw();
  return { get: () => undefined, update: draw };
}

// Curves: click the line to add a point, drag points to bend the curve, drag
// a point out of the box (or double-click it) to remove it.
export function curveEditor(box, changed, hist) {
  const { c, g } = makeCanvas(box, SIZE, 'tone-graph curve-editor');
  let points = [
    [0, 0],
    [255, 255],
  ];
  let dragging = -1;

  const hint = document.createElement('p');
  hint.className = 'help';
  hint.textContent = 'Click the line to add a point, then drag it. Up is brighter, down is darker. Drag a point out of the box to remove it.';
  box.appendChild(hint);

  const draw = () => {
    g.clearRect(0, 0, SIZE, SIZE);
    drawHistogram(g, hist, SIZE);
    g.strokeStyle = 'rgba(141, 144, 151, 0.3)';
    g.lineWidth = 1;
    g.beginPath();
    for (const f of [0.25, 0.5, 0.75]) {
      g.moveTo(f * SIZE + 0.5, 0);
      g.lineTo(f * SIZE + 0.5, SIZE);
      g.moveTo(0, f * SIZE + 0.5);
      g.lineTo(SIZE, f * SIZE + 0.5);
    }
    g.moveTo(0, SIZE);
    g.lineTo(SIZE, 0);
    g.stroke();
    const lut = curveLut(points);
    g.strokeStyle = '#dcdde0';
    g.lineWidth = 1.5;
    g.beginPath();
    for (let v = 0; v < 256; v++) v ? g.lineTo(v + 0.5, 255.5 - lut[v]) : g.moveTo(0.5, 255.5 - lut[0]);
    g.stroke();
    points.forEach(([x, y], i) => {
      g.fillStyle = i === dragging ? '#8fa8ff' : '#dcdde0';
      g.fillRect(x - 3, 255 - y - 3, 7, 7);
    });
  };

  const at = (e) => {
    const r = c.getBoundingClientRect();
    return [((e.clientX - r.left) / r.width) * 255, 255 - ((e.clientY - r.top) / r.height) * 255];
  };
  const nearest = (x, y) => {
    let best = -1;
    let bestDist = 12;
    points.forEach((p, i) => {
      const dist = Math.hypot(p[0] - x, p[1] - y);
      if (dist < bestDist) {
        best = i;
        bestDist = dist;
      }
    });
    return best;
  };
  // The first and last points stay on the left and right edges; the ones in
  // between stay between their neighbours.
  const place = (i, x, y) => {
    const lo = i === 0 ? 0 : points[i - 1][0] + 2;
    const hi = i === points.length - 1 ? 255 : points[i + 1][0] - 2;
    if (i === 0) x = 0;
    if (i === points.length - 1) x = 255;
    points[i] = [Math.round(Math.min(hi, Math.max(lo, x))), Math.round(Math.min(255, Math.max(0, y)))];
  };
  const remove = (i) => {
    if (i <= 0 || i >= points.length - 1) return false;
    points.splice(i, 1);
    return true;
  };

  c.addEventListener('pointerdown', (e) => {
    const [x, y] = at(e);
    let i = nearest(x, y);
    if (i < 0) {
      if (points.length >= 12) return;
      i = points.findIndex((p) => p[0] > x);
      // Too close to a neighbour to fit a new point in between.
      if (i <= 0 || x - points[i - 1][0] < 3 || points[i][0] - x < 3) return;
      points.splice(i, 0, [x, y]);
      place(i, x, y);
    }
    dragging = i;
    c.setPointerCapture(e.pointerId);
    draw();
    changed();
  });
  c.addEventListener('pointermove', (e) => {
    if (dragging < 0) return;
    const [x, y] = at(e);
    const outside = x < -40 || x > 295 || y < -40 || y > 295;
    if (outside && remove(dragging)) dragging = -1;
    else place(dragging, x, y);
    draw();
    changed();
  });
  const stop = () => {
    dragging = -1;
    draw();
  };
  c.addEventListener('pointerup', stop);
  c.addEventListener('pointercancel', stop);
  c.addEventListener('dblclick', (e) => {
    const [x, y] = at(e);
    if (remove(nearest(x, y))) {
      draw();
      changed();
    }
  });

  draw();
  return { get: () => points.map((p) => [p[0], p[1]]), update: () => {} };
}

// The canvas view: shows the image on screen and handles zooming and moving
// around (panning). It never changes the image itself.
import { app, compositeOp } from './document.js';
import { drawSelectionOutline } from './selection.js';
import { on, emit } from './events.js';

const ZOOM_STEPS = [1 / 32, 1 / 24, 1 / 16, 1 / 12, 1 / 8, 1 / 6, 1 / 4, 1 / 3, 1 / 2, 2 / 3, 1, 1.5, 2, 3, 4, 5, 6, 8, 12, 16, 24, 32];
const MIN_ZOOM = ZOOM_STEPS[0];
const MAX_ZOOM = ZOOM_STEPS.at(-1);

export const view = { zoom: 1, panX: 0, panY: 0 }; // panX/Y = screen position of the image's top-left corner
export const pointer = { screen: null, inside: false }; // where the mouse is, for tool outlines

let canvas, ctx, workspace, checker;
let stage, stageCtx; // layers are stacked here first, so blend modes mix with layers, not the checkerboard
let frameRequested = false;
// The stacked layers are kept between frames and only stacked again when the
// image or the view changed, so the marching ants and the brush outline stay
// cheap to draw even on big images with many layers.
let layersChanged = true;
let stageKey = '';
let tool = 'move';
let spaceHeld = false;
let drag = null;

export function initView() {
  workspace = document.getElementById('workspace');
  canvas = document.getElementById('view-canvas');
  ctx = canvas.getContext('2d');
  checker = makeChecker();

  new ResizeObserver(() => resize()).observe(workspace);
  on('render', requestRender);
  on('overlay', requestOverlay);
  on('selection', requestRender);
  on('document', () => {
    fitOnScreen({ allowEnlarge: false });
    requestRender();
  });
  on('resized', () => {
    fitOnScreen({ allowEnlarge: false });
    emit('size');
  });
  on('tool', (id) => {
    tool = id;
    updateCursor();
  });

  canvas.addEventListener('wheel', onWheel, { passive: false });
  canvas.addEventListener('pointerdown', onPointerDown);
  canvas.addEventListener('pointermove', onPointerMove);
  canvas.addEventListener('pointerup', onPointerUp);
  canvas.addEventListener('pointercancel', onPointerUp);
  canvas.addEventListener('pointerleave', () => {
    pointer.inside = false;
    emit('cursor', null);
    requestOverlay();
  });
  window.addEventListener('keydown', (e) => {
    if (e.code === 'Space' && !isTyping(e)) {
      if (!spaceHeld) {
        spaceHeld = true;
        updateCursor();
      }
      e.preventDefault();
    }
  });
  window.addEventListener('keyup', (e) => {
    if (e.code === 'Space') {
      spaceHeld = false;
      updateCursor();
    }
  });
  resize();
}

export function isTyping(e) {
  const t = e.target;
  return t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable);
}

function makeChecker() {
  const c = document.createElement('canvas');
  c.width = c.height = 16;
  const g = c.getContext('2d');
  g.fillStyle = '#ffffff';
  g.fillRect(0, 0, 16, 16);
  g.fillStyle = '#d6d6d6';
  g.fillRect(0, 0, 8, 8);
  g.fillRect(8, 8, 8, 8);
  return c;
}

function resize() {
  const r = workspace.getBoundingClientRect();
  const dpr = window.devicePixelRatio || 1;
  const prevW = canvas.width / dpr;
  const prevH = canvas.height / dpr;
  canvas.width = Math.max(1, Math.round(r.width * dpr));
  canvas.height = Math.max(1, Math.round(r.height * dpr));
  canvas.style.width = r.width + 'px';
  canvas.style.height = r.height + 'px';
  // Keep the image centred in the same spot when the window changes size.
  if (prevW > 1) {
    view.panX += (r.width - prevW) / 2;
    view.panY += (r.height - prevH) / 2;
  }
  requestRender();
}

// Redraws everything: use after the image changed.
export function requestRender() {
  layersChanged = true;
  requestOverlay();
}

// Redraws only what sits on top of the image (selection outline, tool outlines).
export function requestOverlay() {
  if (frameRequested) return;
  frameRequested = true;
  requestAnimationFrame(() => {
    frameRequested = false;
    render();
  });
}

function render() {
  const dpr = window.devicePixelRatio || 1;
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  const d = app.doc;
  if (!d) return;
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

  const x = view.panX;
  const y = view.panY;
  const w = d.width * view.zoom;
  const h = d.height * view.zoom;

  // Shadow and checkerboard (shows where the image is transparent).
  ctx.save();
  ctx.shadowColor = 'rgba(0,0,0,0.5)';
  ctx.shadowBlur = 12;
  ctx.fillStyle = '#fff';
  ctx.fillRect(x, y, w, h);
  ctx.restore();
  ctx.save();
  ctx.beginPath();
  ctx.rect(x, y, w, h);
  ctx.clip();
  ctx.fillStyle = ctx.createPattern(checker, 'repeat');
  ctx.fillRect(x, y, w, h);

  // The layers, bottom to top. Sharp pixels when zoomed in, smooth when zoomed out.
  if (!stage) {
    stage = document.createElement('canvas');
    stageCtx = stage.getContext('2d');
  }
  if (stage.width !== canvas.width || stage.height !== canvas.height) {
    stage.width = canvas.width;
    stage.height = canvas.height;
    layersChanged = true;
  }
  const key = [d.width, d.height, view.zoom, x, y, dpr].join();
  if (layersChanged || app.preview || key !== stageKey) {
    layersChanged = false;
    stageKey = key;
    const g = stageCtx;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.clearRect(0, 0, stage.width, stage.height);
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    g.imageSmoothingEnabled = view.zoom < 2;
    g.imageSmoothingQuality = 'high';
    const preview = app.preview;
    for (const layer of d.layers) {
      if (!layer.visible || layer.opacity <= 0) continue;
      g.globalAlpha = layer.opacity;
      g.globalCompositeOperation = compositeOp(layer.blendMode);
      if (preview && preview.layerId === layer.id) preview.draw(g, layer, x, y, w, h);
      else g.drawImage(layer.canvas, x, y, w, h);
    }
    g.globalAlpha = 1;
    g.globalCompositeOperation = 'source-over';
  }
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.drawImage(stage, 0, 0);
  ctx.restore();
  drawSelectionOutline(ctx, view, dpr);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

  // Tool overlays (brush outline, crop box) drawn in screen coordinates.
  for (const fn of overlays) {
    ctx.save();
    try {
      fn(ctx, view);
    } finally {
      ctx.restore();
    }
  }
}

const overlays = new Set();
export function addOverlay(fn) {
  overlays.add(fn);
}

// Tools that work on the image (brush, crop...) register here to get mouse events
// in image coordinates.
const toolHandlers = new Map();
export function registerToolHandler(id, handler) {
  toolHandlers.set(id, handler);
}

export function workspaceSize() {
  const r = workspace.getBoundingClientRect();
  return { width: r.width, height: r.height };
}

// ---------- zoom ----------

function clampPan() {
  const d = app.doc;
  if (!d) return;
  const r = workspace.getBoundingClientRect();
  const w = d.width * view.zoom;
  const h = d.height * view.zoom;
  const margin = 60; // always keep a bit of the image on screen
  view.panX = Math.min(r.width - margin, Math.max(margin - w, view.panX));
  view.panY = Math.min(r.height - margin, Math.max(margin - h, view.panY));
}

export function setZoom(z, anchor) {
  if (!app.doc) return;
  z = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, z));
  const r = workspace.getBoundingClientRect();
  const ax = anchor ? anchor.x : r.width / 2;
  const ay = anchor ? anchor.y : r.height / 2;
  // Keep the point under the anchor in the same place on screen.
  const ix = (ax - view.panX) / view.zoom;
  const iy = (ay - view.panY) / view.zoom;
  view.zoom = z;
  view.panX = ax - ix * z;
  view.panY = ay - iy * z;
  clampPan();
  emit('zoom', view.zoom);
  requestRender();
}

export function zoomIn(anchor) {
  setZoom(ZOOM_STEPS.find((s) => s > view.zoom * 1.001) ?? MAX_ZOOM, anchor);
}

export function zoomOut(anchor) {
  setZoom([...ZOOM_STEPS].reverse().find((s) => s < view.zoom / 1.001) ?? MIN_ZOOM, anchor);
}

export function fitOnScreen({ allowEnlarge = true } = {}) {
  const d = app.doc;
  if (!d) return;
  const r = workspace.getBoundingClientRect();
  let z = Math.min((r.width - 48) / d.width, (r.height - 48) / d.height);
  if (!allowEnlarge) z = Math.min(z, 1);
  z = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, z));
  view.zoom = z;
  view.panX = (r.width - d.width * z) / 2;
  view.panY = (r.height - d.height * z) / 2;
  emit('zoom', view.zoom);
  requestRender();
}

export function actualPixels() {
  const d = app.doc;
  if (!d) return;
  setZoom(1);
  const r = workspace.getBoundingClientRect();
  view.panX = (r.width - d.width) / 2;
  view.panY = (r.height - d.height) / 2;
  clampPan();
  requestRender();
}

// ---------- mouse ----------

function local(e) {
  const r = canvas.getBoundingClientRect();
  return { x: e.clientX - r.left, y: e.clientY - r.top };
}

export function screenToImage(p) {
  return { x: (p.x - view.panX) / view.zoom, y: (p.y - view.panY) / view.zoom };
}

function onWheel(e) {
  if (!app.doc) return;
  e.preventDefault();
  if (e.ctrlKey || e.altKey) {
    // Ctrl + wheel (or a touchpad pinch) zooms around the mouse.
    const factor = Math.exp(-e.deltaY * 0.0025);
    setZoom(view.zoom * factor, local(e));
  } else {
    const dx = e.shiftKey ? e.deltaY : e.deltaX;
    const dy = e.shiftKey ? 0 : e.deltaY;
    view.panX -= dx;
    view.panY -= dy;
    clampPan();
    requestRender();
  }
}

function panning() {
  return spaceHeld || tool === 'hand';
}

function onPointerDown(e) {
  if (!app.doc) return;
  const p = local(e);
  if (e.button === 1 || (e.button === 0 && panning())) {
    drag = { kind: 'pan', start: p, panX: view.panX, panY: view.panY };
    canvas.setPointerCapture(e.pointerId);
    canvas.style.cursor = 'grabbing';
    e.preventDefault();
    return;
  }
  if (e.button === 0 && tool === 'zoom') {
    e.altKey ? zoomOut(p) : zoomIn(p);
    return;
  }
  const handler = toolHandlers.get(tool);
  if (e.button === 0 && handler) {
    drag = { kind: 'tool', handler };
    canvas.setPointerCapture(e.pointerId);
    handler.down(screenToImage(p), e);
    requestRender();
    return;
  }
  if (e.button === 0 && !['zoom', 'hand'].includes(tool)) {
    emit('status', 'This tool arrives in a later version. Try asking the AI Assistant instead.');
  }
}

function onPointerMove(e) {
  const p = local(e);
  if (drag && drag.kind === 'pan') {
    view.panX = drag.panX + (p.x - drag.start.x);
    view.panY = drag.panY + (p.y - drag.start.y);
    clampPan();
    requestRender();
  }
  pointer.screen = p;
  pointer.inside = true;
  const handler = toolHandlers.get(tool);
  if (drag && drag.kind === 'tool') drag.handler.move && drag.handler.move(screenToImage(p), e);
  else if (handler && handler.hover) handler.hover(screenToImage(p), e);
  if (drag) requestRender(); // a tool may be painting
  else if (handler) requestOverlay(); // only the tool outline moves
  if (app.doc) {
    const ip = screenToImage(p);
    const inside = ip.x >= 0 && ip.y >= 0 && ip.x < app.doc.width && ip.y < app.doc.height;
    emit('cursor', inside ? { x: Math.floor(ip.x), y: Math.floor(ip.y) } : null);
  }
}

function onPointerUp(e) {
  if (drag && drag.kind === 'tool' && drag.handler.up) drag.handler.up(screenToImage(local(e)), e);
  if (drag) {
    drag = null;
    try {
      canvas.releasePointerCapture(e.pointerId);
    } catch {}
    updateCursor();
  }
}

function updateCursor() {
  if (!canvas) return;
  const handler = toolHandlers.get(tool);
  if (panning()) canvas.style.cursor = 'grab';
  else if (tool === 'zoom') canvas.style.cursor = 'zoom-in';
  else if (handler && handler.cursor) canvas.style.cursor = handler.cursor;
  else canvas.style.cursor = 'default';
}

export function currentTool() {
  return tool;
}

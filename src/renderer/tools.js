// The tool bar on the left. Tools that do something in this version are
// marked ready; the rest show what's coming.
import { emit } from './events.js';
import { renderOptions } from './tool-options.js';
import { applyCrop, cancelCrop } from './canvas-tools.js';
import { FONTS } from './text-shapes.js';

export const TOOLS = [
  { id: 'move', name: 'Move Tool', key: 'V', ready: true, hint: 'Drag to move the active layer. Arrow keys nudge by 1 pixel (Shift: 10).', icon: '<path d="M12 2l3 3h-2v6h6V9l3 3-3 3v-2h-6v6h2l-3 3-3-3h2v-6H5v2l-3-3 3-3v2h6V5H9z"/>' },
  { id: 'marquee', name: 'Marquee Tool', key: 'M', ready: true, hint: 'Drag to select. Shift adds, Alt subtracts. Click to deselect.', icon: '<rect x="4" y="5" width="16" height="14" fill="none" stroke="currentColor" stroke-width="2" stroke-dasharray="3 2"/>' },
  { id: 'lasso', name: 'Lasso Tool', key: 'L', ready: true, hint: 'Draw around an area to select it. Shift adds, Alt subtracts.', icon: '<ellipse cx="12" cy="10" rx="8" ry="5" fill="none" stroke="currentColor" stroke-width="2"/><path d="M8 14c-1 3 1 6 3 6" fill="none" stroke="currentColor" stroke-width="2"/>' },
  { id: 'wand', name: 'Magic Wand Tool', key: 'W', ready: true, hint: 'Click a color to select it. Shift adds, Alt subtracts.', icon: '<path d="M4 20L15 9" stroke="currentColor" stroke-width="2.5"/><path d="M17 2l1 3 3 1-3 1-1 3-1-3-3-1 3-1z"/>' },
  { id: 'crop', name: 'Crop Tool', key: 'C', ready: true, hint: 'Drag to choose the area to keep, then press Enter.', icon: '<path d="M6 2v16h16M2 6h16v16" fill="none" stroke="currentColor" stroke-width="2"/>' },
  { id: 'eyedropper', name: 'Eyedropper Tool', key: 'I', ready: true, hint: 'Click to pick a color. Alt+click picks the background color.', icon: '<path d="M18 3l3 3-4 4 1 1-2 2-1-1-8 8H4v-3l8-8-1-1 2-2 1 1z"/>' },
  { id: 'brush', name: 'Brush Tool', key: 'B', ready: true, hint: '[ and ] change size.', icon: '<path d="M20 3c-3 2-8 7-10 10l2 2c3-2 8-7 10-10z"/><path d="M8 15c-2 0-4 2-4 4 0 1-1 2-2 2 3 1 7 0 8-3z"/>' },
  { id: 'clone', name: 'Clone Stamp Tool', key: 'S', icon: '<rect x="5" y="15" width="14" height="4" rx="1"/><path d="M10 15V9a2 2 0 1 1 4 0v6z"/><circle cx="12" cy="5" r="3"/>' },
  { id: 'eraser', name: 'Eraser Tool', key: 'E', ready: true, hint: '[ and ] change size.', icon: '<path d="M14 3l7 7-9 9H7l-4-4z" fill="none" stroke="currentColor" stroke-width="2"/><path d="M14 3l7 7-5 5-7-7z"/>' },
  { id: 'gradient', name: 'Gradient Tool', key: 'G', ready: true, hint: 'Drag to paint a gradient from the foreground to the background color. Shift snaps to 45°.', icon: '<defs><linearGradient id="g"><stop offset="0" stop-color="currentColor"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/></linearGradient></defs><rect x="3" y="5" width="18" height="14" fill="url(#g)" stroke="currentColor"/>' },
  { id: 'bucket', name: 'Paint Bucket Tool', key: 'K', ready: true, hint: 'Click to fill an area of similar color with the foreground color.', icon: '<path d="M5 11l7-7 7 7-7 7z" fill="none" stroke="currentColor" stroke-width="2"/><path d="M5 11h14l-7 7z"/><path d="M20 14c1 2 2 3 2 4a2 2 0 0 1-4 0c0-1 1-2 2-4z"/>' },
  { id: 'text', name: 'Type Tool', key: 'T', ready: true, hint: 'Click to type, or click text to edit it. Ctrl+Enter finishes, Esc cancels.', icon: '<path d="M4 4h16v4h-2V6h-5v13h2v2H9v-2h2V6H6v2H4z"/>' },
  { id: 'shape', name: 'Shape Tool', key: 'U', ready: true, hint: 'Drag to draw a shape on a new layer. Shift makes squares and circles.', icon: '<rect x="4" y="6" width="16" height="12" rx="1"/>' },
  { id: 'hand', name: 'Hand Tool', key: 'H', ready: true, hint: 'Drag to move around the image. Tip: hold Space with any tool.', icon: '<path d="M8 11V5a1.5 1.5 0 0 1 3 0v5V3.5a1.5 1.5 0 0 1 3 0V10V5a1.5 1.5 0 0 1 3 0v8c0 5-3 8-7 8-3 0-5-2-6-4l-2-4a1.5 1.5 0 0 1 2.5-1.5z"/>' },
  { id: 'zoom', name: 'Zoom Tool', key: 'Z', ready: true, hint: 'Click to zoom in, Alt+click to zoom out. Ctrl+mouse wheel also zooms.', icon: '<circle cx="10" cy="10" r="6" fill="none" stroke="currentColor" stroke-width="2"/><path d="M14.5 14.5L21 21" stroke="currentColor" stroke-width="2.5"/>' },
];

let activeTool = 'move';

export function initToolbar() {
  const bar = document.getElementById('toolbar');
  bar.innerHTML = '';
  for (const tool of TOOLS) {
    const btn = document.createElement('button');
    btn.className = 'tool' + (tool.id === activeTool ? ' active' : '') + (tool.ready ? '' : ' later');
    btn.title = `${tool.name} (${tool.key})${tool.ready ? '' : ' - coming in a later version'}`;
    btn.setAttribute('aria-label', tool.name);
    btn.dataset.tool = tool.id;
    btn.innerHTML = `<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">${tool.icon}</svg>`;
    btn.addEventListener('click', () => selectTool(tool.id));
    bar.appendChild(btn);
  }
  selectTool('move');
}

export function selectTool(id) {
  const tool = TOOLS.find((t) => t.id === id);
  if (!tool) return;
  activeTool = id;
  document.querySelectorAll('.tool').forEach((b) => b.classList.toggle('active', b.dataset.tool === id));
  document.getElementById('options-tool').textContent = tool.name;
  renderOptions(tool, { applyCrop, cancelCrop, fonts: FONTS });
  emit('tool', id);
}

export function toolForKey(key) {
  return TOOLS.find((t) => t.key === key.toUpperCase()) || null;
}

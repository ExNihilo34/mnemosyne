// Mnemosyne project files (.mnem): keep every layer, its name, visibility,
// opacity, blend mode and editable text, so work can continue later.
// The file is plain JSON with each layer stored as a PNG picture.
import { ImageDocument, Layer, sizeProblem } from './document.js';

export const PROJECT_FORMAT = 'mnemosyne-project';
export const PROJECT_VERSION = 1;

// Turns a canvas into a data: URL without freezing the window: the browser
// copies the pixels right away and compresses them in the background.
export function canvasToDataUrl(canvas, type = 'image/png', quality) {
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (!blob) return reject(new Error('the picture could not be prepared for saving'));
        const reader = new FileReader();
        reader.onload = () => resolve(reader.result);
        reader.onerror = () => reject(new Error('the picture could not be prepared for saving'));
        reader.readAsDataURL(blob);
      },
      type,
      quality
    );
  });
}

// Everything is captured at the moment of the call, so edits made while the
// pictures are being compressed don't end up half in the file.
export async function toProject(doc) {
  const head = {
    format: PROJECT_FORMAT, // must stay first: the file is recognized by how it starts
    version: PROJECT_VERSION,
    width: doc.width,
    height: doc.height,
    active: doc.layers.findIndex((l) => l.id === doc.activeLayerId),
  };
  const layers = doc.layers.map((l) => ({
    name: l.name,
    visible: l.visible,
    opacity: l.opacity,
    blend_mode: l.blendMode,
    text: l.text ? { ...l.text } : null,
  }));
  const pictures = await Promise.all(doc.layers.map((l) => canvasToDataUrl(l.canvas)));
  pictures.forEach((png, i) => (layers[i].png = png));
  return JSON.stringify({ ...head, layers });
}

function loadPicture(url) {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.onload = () => resolve(img);
    img.onerror = () => reject(new Error('a layer picture is damaged'));
    img.src = url;
  });
}

// Rebuilds a document from a project file's text. Throws if it isn't one.
export async function fromProject(json, name) {
  let data;
  try {
    data = JSON.parse(json);
  } catch {
    throw new Error("this isn't a Mnemosyne project file");
  }
  if (!data || data.format !== PROJECT_FORMAT) throw new Error("this isn't a Mnemosyne project file");
  if (data.version > PROJECT_VERSION) throw new Error('this project was saved by a newer Mnemosyne. Please update.');
  const w = Math.round(data.width);
  const h = Math.round(data.height);
  const tooBig = sizeProblem(w, h);
  if (tooBig) throw new Error(`the image size in this project is not valid (${tooBig})`);
  if (!Array.isArray(data.layers) || !data.layers.length) throw new Error('this project has no layers');
  const doc = new ImageDocument({ width: w, height: h, background: 'transparent', name });
  doc.layers = [];
  for (const [i, entry] of data.layers.entries()) {
    const layer = new Layer(String(entry.name || `Layer ${i + 1}`).slice(0, 80), w, h);
    layer.visible = entry.visible !== false;
    layer.opacity = Math.max(0, Math.min(1, Number(entry.opacity ?? 1)));
    layer.blendMode = typeof entry.blend_mode === 'string' ? entry.blend_mode : 'normal';
    layer.text = entry.text && typeof entry.text.text === 'string' ? entry.text : null;
    if (typeof entry.png === 'string' && entry.png.startsWith('data:image/png;base64,')) layer.ctx.drawImage(await loadPicture(entry.png), 0, 0);
    doc.layers.push(layer);
  }
  const active = doc.layers[data.active] || doc.layers.at(-1);
  doc.activeLayerId = active.id;
  return doc;
}

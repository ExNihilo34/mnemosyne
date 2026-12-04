// Mnemosyne - opening and saving image files (main process).
const { dialog } = require('electron');
const fs = require('fs');
const path = require('path');

const OPEN_TYPES = { mnem: 'application/x-mnemosyne', png: 'image/png', jpg: 'image/jpeg', jpeg: 'image/jpeg', webp: 'image/webp', gif: 'image/gif', bmp: 'image/bmp' };
const MAX_OPEN_BYTES = 200 * 1024 * 1024;
// Project files keep every layer, so they get bigger than pictures. They may be
// up to 500 MB: that still fits in the longest text the app can read in one go,
// and saving refuses anything bigger, so every saved project opens again.
const MAX_PROJECT_BYTES = 500 * 1024 * 1024;
const PROJECT_TOO_BIG =
  'Not saved: this project would be over 500 MB, too big for Mnemosyne to open again. Merge or delete some layers, or save it as a PNG or JPEG picture instead.';

async function openImage(win) {
  const { canceled, filePaths } = await dialog.showOpenDialog(win, {
    title: 'Open Image',
    properties: ['openFile'],
    filters: [
      { name: 'Images and Mnemosyne projects', extensions: Object.keys(OPEN_TYPES) },
      { name: 'Mnemosyne project', extensions: ['mnem'] },
      { name: 'All Files', extensions: ['*'] },
    ],
  });
  if (canceled || !filePaths.length) return null;
  return readImage(filePaths[0]);
}

function readImage(filePath) {
  const ext = path.extname(filePath).slice(1).toLowerCase();
  const mime = OPEN_TYPES[ext];
  if (!mime) return { error: `Mnemosyne can't open .${ext} files yet.` };
  const size = fs.statSync(filePath).size;
  const limit = ext === 'mnem' ? MAX_PROJECT_BYTES : MAX_OPEN_BYTES;
  if (size > limit) return { error: `That file is too large to open (over ${limit / (1024 * 1024)} MB).` };
  if (ext === 'mnem') return { path: filePath, name: path.basename(filePath), project: fs.readFileSync(filePath, 'utf8') };
  const data = fs.readFileSync(filePath).toString('base64');
  return { path: filePath, name: path.basename(filePath), dataUrl: `data:${mime};base64,${data}` };
}

// Asks where to save. Returns the chosen path and which format it needs.
async function chooseSavePath(win, suggestedName) {
  const filters = [
    { name: 'Mnemosyne project (keeps layers)', extensions: ['mnem'] },
    { name: 'PNG image', extensions: ['png'] },
    { name: 'JPEG image', extensions: ['jpg', 'jpeg'] },
    { name: 'WebP image', extensions: ['webp'] },
  ];
  // The type matching the suggested name comes first, so it's picked by default.
  const ext = path.extname(suggestedName || '').slice(1).toLowerCase();
  filters.sort((a, b) => b.extensions.includes(ext) - a.extensions.includes(ext));
  const res = await dialog.showSaveDialog(win, {
    title: 'Save As',
    defaultPath: suggestedName || 'Untitled.png',
    filters,
  });
  if (res.canceled || !res.filePath) return null;
  return { path: res.filePath, name: path.basename(res.filePath), format: formatFor(res.filePath) };
}

// Writes a flattened PNG or JPEG made by the canvas, or a project file.
function writeImage(filePath, dataUrl) {
  const ext = path.extname(filePath).toLowerCase();
  if (ext && !['.png', '.jpg', '.jpeg', '.webp', '.mnem'].includes(ext)) return { error: `Mnemosyne can't save ${ext} files. Use File > Save As and choose PNG, JPEG, WebP or a Mnemosyne project.` };
  if (formatFor(filePath) === 'mnem') {
    if (typeof dataUrl !== 'string' || !dataUrl.startsWith('{"format":"mnemosyne-project"')) return { error: 'Project data does not match the file name.' };
    if (Buffer.byteLength(dataUrl, 'utf8') > MAX_PROJECT_BYTES) return { error: PROJECT_TOO_BIG };
    fs.writeFileSync(filePath, dataUrl, 'utf8');
    return { path: filePath, name: path.basename(filePath) };
  }
  const m = /^data:image\/(png|jpeg|webp);base64,(.*)$/s.exec(String(dataUrl));
  if (!m) return { error: 'Nothing to save.' };
  if (formatFor(filePath) !== m[1]) return { error: 'Image format does not match the file name.' };
  fs.writeFileSync(filePath, Buffer.from(m[2], 'base64'));
  return { path: filePath, name: path.basename(filePath) };
}

function formatFor(filePath) {
  if (/\.mnem$/i.test(filePath || '')) return 'mnem';
  if (/\.webp$/i.test(filePath || '')) return 'webp';
  return /\.jpe?g$/i.test(filePath || '') ? 'jpeg' : 'png';
}

module.exports = { openImage, readImage, chooseSavePath, writeImage, formatFor };

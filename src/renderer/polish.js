// v0.8 comforts: crash recovery (autosave), recent files on the welcome
// screen, the Undo History list, the Help windows, and (v0.9) Preferences.
import { app } from './document.js';
import { on, emit } from './events.js';
import * as history from './history.js';
import { toProject } from './project.js';
import { showForm } from './forms.js';

const $ = (id) => document.getElementById(id);

// ---------- autosave for crash recovery ----------

let changedSinceAutosave = false;
let recoveryOnDisk = false;
let autosaveTimer = null;
let autosaving = false;

// minutes = 0 turns the recovery copies off.
function scheduleAutosave(minutes) {
  clearInterval(autosaveTimer);
  autosaveTimer = minutes > 0 ? setInterval(autosave, minutes * 60 * 1000) : null;
}

export function initAutosave() {
  on('history', () => (changedSinceAutosave = true));
  scheduleAutosave(1);
  // A clean (saved or untouched) image needs no recovery copy.
  on('title', () => {
    if (recoveryOnDisk && app.doc && !app.doc.dirty) clearRecovery();
  });
}

export async function autosave() {
  const d = app.doc;
  if (!d || !d.dirty || !changedSinceAutosave || autosaving) return false;
  changedSinceAutosave = false;
  autosaving = true;
  try {
    await window.mnemosyne.recovery.save(await toProject(d), d.name);
    recoveryOnDisk = true;
    return true;
  } catch {
    changedSinceAutosave = true; // try again next time
    return false;
  } finally {
    autosaving = false;
  }
}

function clearRecovery() {
  recoveryOnDisk = false;
  window.mnemosyne.recovery.clear();
}

// On start: offer to bring back work from a session that ended unexpectedly.
export async function offerRecovery(loadProject) {
  const info = await window.mnemosyne.recovery.check();
  if (!info) return;
  const when = new Date(info.time).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
  $('recovery-text').textContent = `Mnemosyne closed before "${info.name}" was saved. A copy from ${when} was kept.`;
  $('recovery').hidden = false;
  $('recovery-restore').onclick = async () => {
    const json = await window.mnemosyne.recovery.load();
    $('recovery').hidden = true;
    if (!json) return emit('status', 'The recovered copy could not be read.');
    const ok = await loadProject(json, info.name.replace(/\.[^.]+$/, '') + ' (recovered)');
    if (ok && app.doc) {
      app.doc.dirty = true; // still unsaved
      recoveryOnDisk = true; // so saving the restored work deletes the copy
      emit('title');
    }
  };
  $('recovery-discard').onclick = () => {
    $('recovery').hidden = true;
    clearRecovery();
  };
}

// ---------- recent files on the welcome screen ----------

export async function showRecent() {
  const list = await window.mnemosyne.files.recent();
  const ul = $('recent-list');
  ul.innerHTML = '';
  $('recent').hidden = !list.length;
  for (const p of list.slice(0, 6)) {
    const li = document.createElement('li');
    const b = document.createElement('button');
    const name = p.split(/[\\/]/).pop();
    b.textContent = name;
    const dir = document.createElement('span');
    dir.className = 'path';
    dir.textContent = p.slice(0, p.length - name.length - 1);
    b.appendChild(dir);
    b.title = p;
    b.addEventListener('click', () => window.mnemosyne.files.openRecent(p));
    li.appendChild(b);
    ul.appendChild(li);
  }
}

// ---------- info windows ----------

function showInfo(title, html) {
  $('info-title').textContent = title;
  $('info-body').innerHTML = html;
  $('info-dialog').showModal();
}

export function showHistory() {
  const { done, undone } = history.steps();
  const list = document.createElement('ul');
  list.className = 'history-list';
  const add = (label, count, cls) => {
    const li = document.createElement('li');
    li.className = cls;
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = label;
    b.addEventListener('click', () => {
      history.goTo(count);
      showHistory();
    });
    li.appendChild(b);
    list.appendChild(li);
  };
  add('Start (nothing done yet)', 0, done.length === 0 ? 'current' : '');
  done.forEach((label, i) => add(label, i + 1, i === done.length - 1 ? 'current' : ''));
  undone.forEach((label, i) => add(label, done.length + i + 1, 'undone'));
  $('info-title').textContent = 'Undo History';
  const body = $('info-body');
  body.innerHTML = '<p class="help">Click a step to go back (or forward) to it.</p>';
  body.appendChild(list);
  if (!$('info-dialog').open) $('info-dialog').showModal();
  const cur = list.querySelector('.current');
  if (cur) {
    cur.scrollIntoView({ block: 'nearest' });
    cur.querySelector('button').focus();
  }
}

const SHORTCUTS = [
  ['Files', [['Ctrl+N', 'New image'], ['Ctrl+O', 'Open'], ['Ctrl+S', 'Save'], ['Ctrl+Shift+S', 'Save As (choose .mnem to keep layers)']]],
  ['Edit', [['Ctrl+Z', 'Undo'], ['Ctrl+Shift+Z or Ctrl+Y', 'Redo'], ['Ctrl+Alt+Z', 'Undo History'], ['Ctrl+X / C / V', 'Cut / Copy / Paste'], ['Delete', 'Clear the selected area'], ['Alt+Backspace', 'Fill with foreground color'], ['Ctrl+Backspace', 'Fill with background color']]],
  ['Tools', [['V', 'Move'], ['M', 'Marquee'], ['L', 'Lasso'], ['W', 'Magic Wand'], ['C', 'Crop'], ['I', 'Eyedropper'], ['B', 'Brush'], ['E', 'Eraser'], ['G', 'Gradient'], ['K', 'Paint Bucket'], ['T', 'Type'], ['U', 'Shape'], ['H', 'Hand'], ['Z', 'Zoom'], ['[ and ]', 'Smaller / bigger brush'], ['X', 'Swap colors'], ['D', 'Default colors (black and white)']]],
  ['Selections', [['Ctrl+A', 'Select all'], ['Ctrl+D', 'Deselect'], ['Ctrl+Shift+I', 'Inverse'], ['Shift+F6', 'Feather'], ['Shift while selecting', 'Add to the selection'], ['Alt while selecting', 'Subtract from it']]],
  ['Layers', [['Ctrl+Shift+N', 'New layer'], ['Ctrl+J', 'Layer via Copy'], ['Ctrl+Shift+J', 'Layer via Cut'], ['Ctrl+E', 'Merge Down'], ['Ctrl+] / Ctrl+[', 'Bring forward / Send backward']]],
  ['Image', [['Ctrl+L', 'Levels'], ['Ctrl+M', 'Curves'], ['Ctrl+U', 'Hue/Saturation'], ['Ctrl+I', 'Invert'], ['Ctrl+Shift+U', 'Desaturate'], ['Ctrl+Shift+L', 'Auto Tone'], ['Ctrl+Alt+I', 'Image Size'], ['Ctrl+Alt+C', 'Canvas Size']]],
  ['View', [['Ctrl+= / Ctrl+-', 'Zoom in / out'], ['Ctrl+0', 'Fit on screen'], ['Ctrl+1', 'Actual pixels'], ['Space+drag', 'Move around'], ['Ctrl+mouse wheel', 'Zoom']]],
  ['AI', [['Ctrl+/', 'Ask the AI Assistant'], ['Ctrl+K', 'AI Settings']]],
  ['Other', [['Ctrl+,', 'Preferences'], ['F1', 'Getting Started'], ['Ctrl+F1', 'This list']]],
];

export function showShortcuts() {
  const esc = (t) => t.replace(/&/g, '&amp;').replace(/</g, '&lt;');
  const html = SHORTCUTS.map(([group, rows]) => `<h3>${group}</h3><table>${rows.map(([k, v]) => `<tr><td>${esc(k)}</td><td>${esc(v)}</td></tr>`).join('')}</table>`).join('');
  showInfo('Keyboard Shortcuts', html);
}

export function showGettingStarted() {
  showInfo(
    'Getting Started',
    `<ol>
      <li><b>Start</b>: File &gt; New, or open a photo (or drag one onto the window).</li>
      <li><b>Pick a tool</b> on the left. The bar at the top shows its settings and a tip.</li>
      <li><b>Layers</b> (right) keep things separate. Make a new one before trying something, so it's easy to undo or hide.</li>
      <li><b>Select</b> an area (Marquee, Lasso or Magic Wand) to change only that part.</li>
      <li><b>Undo</b> anything with Ctrl+Z, or jump back several steps with Edit &gt; Undo History.</li>
      <li><b>Save</b> with Ctrl+S. Choose "Mnemosyne project (.mnem)" to keep layers and editable text; PNG or JPG for sharing.</li>
    </ol>
    <h3>Ask the AI</h3>
    <ul>
      <li>Type in the AI Assistant box, e.g. <i>"draw a cozy cabin in the snow"</i>, <i>"make the photo warmer"</i> or <i>"remove the background"</i>.</li>
      <li>Set it up in AI &gt; AI Settings: a Claude API key, a free local model (Ollama or LM Studio), or let the Claude desktop app drive Mnemosyne.</li>
      <li>Everything the AI does is one Ctrl+Z, and its drawings go on their own layer.</li>
    </ul>
    <p class="help">Press F1 any time to see this again, or Ctrl+F1 for all keyboard shortcuts.</p>`
  );
}

// ---------- Preferences ----------

export const PREF_DEFAULTS = { undoSteps: 100, undoMemoryMB: 1024, autosaveMinutes: 1 };
const clamp = (v, lo, hi, fallback) => (Number.isFinite(v) ? Math.min(hi, Math.max(lo, Math.round(v))) : fallback);

// Puts saved preferences into effect (at start, and after the dialog).
export function applyPreferences(s) {
  const p = {
    undoSteps: clamp(s.undoSteps, 10, 1000, PREF_DEFAULTS.undoSteps),
    undoMemoryMB: clamp(s.undoMemoryMB, 128, 8192, PREF_DEFAULTS.undoMemoryMB),
    autosaveMinutes: clamp(s.autosaveMinutes, 0, 30, PREF_DEFAULTS.autosaveMinutes),
  };
  history.configure({ limit: p.undoSteps, budget: p.undoMemoryMB * 1024 * 1024 });
  scheduleAutosave(p.autosaveMinutes);
  return p;
}

export async function loadPreferences() {
  return applyPreferences(await window.mnemosyne.settings.get());
}

export async function showPreferences() {
  const current = applyPreferences(await window.mnemosyne.settings.get());
  const values = await showForm({
    heading: 'Preferences',
    okLabel: 'Save',
    fields: [
      { id: 'undoSteps', label: 'Undo steps to remember (10 to 1000)', type: 'number', min: 10, max: 1000, value: current.undoSteps },
      { id: 'undoMemoryMB', label: 'Memory Undo may use, in MB (128 to 8192)', type: 'number', min: 128, max: 8192, step: 128, value: current.undoMemoryMB },
      {
        id: 'autosaveMinutes',
        label: 'Keep a recovery copy of unsaved work',
        type: 'select',
        value: String(current.autosaveMinutes),
        options: [
          ['1', 'Every minute'],
          ['2', 'Every 2 minutes'],
          ['5', 'Every 5 minutes'],
          ['10', 'Every 10 minutes'],
          ['0', 'Never (not recommended)'],
        ],
      },
    ],
  });
  if (!values) return null;
  const p = applyPreferences({ undoSteps: values.undoSteps, undoMemoryMB: values.undoMemoryMB, autosaveMinutes: Number(values.autosaveMinutes) });
  await window.mnemosyne.settings.set(p);
  emit('status', 'Preferences saved');
  return p;
}

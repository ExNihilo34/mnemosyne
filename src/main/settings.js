// Mnemosyne - settings storage (main process).
// Normal settings live in settings.json inside the app's user-data folder.
// The Claude API key is encrypted with Windows' own protection (safeStorage)
// and never sent to the app window.
const { app, safeStorage } = require('electron');
const fs = require('fs');
const path = require('path');

const DEFAULTS = {
  aiProvider: 'claude', // 'claude' or 'local'
  claudeModel: 'claude-opus-5-5',
  claudeEffort: 'medium',
  localBaseUrl: 'http://localhost:11434/v1', // Ollama's address; LM Studio uses http://localhost:1234/v1
  localModel: '',
  sendCanvasImage: true,
  connectorEnabled: false, // let the Claude desktop app use Mnemosyne
  imageGenUrl: 'http://127.0.0.1:7860', // a Stable Diffusion server (Forge / AUTOMATIC1111 API)
  undoSteps: 100, // Edit > Preferences
  undoMemoryMB: 1024,
  autosaveMinutes: 1, // crash-recovery copies; 0 = off
};

// Allowed ranges for number settings.
const RANGES = { undoSteps: [10, 1000], undoMemoryMB: [128, 8192], autosaveMinutes: [0, 30] };

let cache = null;
let sessionOnlyKey = null; // used only if this computer can't encrypt secrets

const file = () => path.join(app.getPath('userData'), 'settings.json');

function load() {
  if (cache) return cache;
  try {
    cache = { ...DEFAULTS, ...JSON.parse(fs.readFileSync(file(), 'utf8')) };
  } catch {
    cache = { ...DEFAULTS };
  }
  return cache;
}

function save() {
  fs.mkdirSync(path.dirname(file()), { recursive: true });
  fs.writeFileSync(file(), JSON.stringify(cache, null, 2));
}

// Settings the window is allowed to see and change (never the key itself).
const PUBLIC_KEYS = Object.keys(DEFAULTS);

function getPublic() {
  const s = load();
  const out = {};
  for (const k of PUBLIC_KEYS) out[k] = s[k];
  out.hasApiKey = Boolean(getApiKey());
  out.keyStorage = safeStorage.isEncryptionAvailable() ? 'encrypted' : 'session';
  return out;
}

function setPublic(patch) {
  const s = load();
  for (const k of PUBLIC_KEYS) {
    if (!patch || !(k in patch) || typeof patch[k] !== typeof DEFAULTS[k]) continue;
    if (RANGES[k]) {
      const [lo, hi] = RANGES[k];
      if (Number.isFinite(patch[k])) s[k] = Math.min(hi, Math.max(lo, Math.round(patch[k])));
    } else s[k] = patch[k];
  }
  save();
  return getPublic();
}

function setApiKey(key) {
  const s = load();
  key = String(key || '').trim();
  if (!key) {
    delete s.apiKeyEncrypted;
    sessionOnlyKey = null;
  } else if (safeStorage.isEncryptionAvailable()) {
    s.apiKeyEncrypted = safeStorage.encryptString(key).toString('base64');
    sessionOnlyKey = null;
  } else {
    sessionOnlyKey = key; // remembered until the app closes
  }
  save();
  return getPublic();
}

function getApiKey() {
  const s = load();
  if (sessionOnlyKey) return sessionOnlyKey;
  if (s.apiKeyEncrypted && safeStorage.isEncryptionAvailable()) {
    try {
      return safeStorage.decryptString(Buffer.from(s.apiKeyEncrypted, 'base64'));
    } catch {
      return null;
    }
  }
  return null;
}

// Settings only the main process uses (recent files, window position).
function get(key) {
  return load()[key];
}

function set(key, value) {
  load()[key] = value;
  try {
    save();
  } catch {}
}

module.exports = { getPublic, setPublic, setApiKey, getApiKey, get, set };

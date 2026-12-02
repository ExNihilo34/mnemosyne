// The AI Assistant panel: the chat, the provider switch and AI Settings.
import * as agent from './ai-agent.js';
import { app } from './document.js';
import { on } from './events.js';

let settings = null;
const $ = (id) => document.getElementById(id);

export async function initAiPanel() {
  settings = await window.mnemosyne.settings.get();
  $('ai-provider').value = settings.aiProvider;
  $('ai-provider').addEventListener('change', async (e) => {
    settings = await window.mnemosyne.settings.set({ aiProvider: e.target.value });
    showReadiness();
  });
  $('ai-settings').addEventListener('click', openSettings);
  $('ai-new-chat').addEventListener('click', newChat);
  $('ai-form').addEventListener('submit', (e) => {
    e.preventDefault();
    send();
  });
  $('ai-input').addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      send();
    }
  });
  $('ai-stop').addEventListener('click', () => agent.stop());
  initSettingsDialog();
  on('document', showReadiness);
  showReadiness();
}

export function focusInput() {
  $('ai-input').focus();
}

export function newChat() {
  if (agent.isRunning()) return;
  agent.newChat();
  $('ai-log').innerHTML = '';
  showReadiness();
}

function providerName() {
  return settings.aiProvider === 'local' ? `Local AI${settings.localModel ? ` (${settings.localModel})` : ''}` : 'Claude';
}

// A friendly note at the top of an empty chat about what's needed.
function showReadiness() {
  const log = $('ai-log');
  if (log.querySelector('.msg:not(.note)')) return;
  log.innerHTML = '';
  if (settings.aiProvider === 'claude' && !settings.hasApiKey) {
    addNote('To use Claude, add your API key in AI Settings.', 'Open AI Settings', openSettings);
  } else if (settings.aiProvider === 'local' && !settings.localModel) {
    addNote('To use a local model, start Ollama or LM Studio, then choose a model in AI Settings.', 'Open AI Settings', openSettings);
  } else if (!app.doc) {
    addNote(`${providerName()} is ready. Create or open an image, then ask for something to be drawn.`);
  } else {
    addNote(`${providerName()} is ready. Try "draw a sunset over the sea" or "add a red circle in the middle".`);
  }
}

function addNote(text, buttonLabel, onClick) {
  const div = addMessage('note', text);
  if (buttonLabel) {
    const b = document.createElement('button');
    b.className = 'btn small';
    b.textContent = buttonLabel;
    b.type = 'button';
    b.addEventListener('click', onClick);
    div.appendChild(document.createElement('br'));
    div.appendChild(b);
  }
}

function addMessage(kind, text) {
  const log = $('ai-log');
  const div = document.createElement('div');
  div.className = `msg ${kind}`;
  div.textContent = text;
  log.appendChild(div);
  log.scrollTop = log.scrollHeight;
  return div;
}

function setBusy(busy) {
  $('ai-send').hidden = busy;
  $('ai-stop').hidden = !busy;
  $('ai-input').disabled = busy;
  $('ai-status').textContent = busy ? 'Working...' : '';
}

async function send() {
  const input = $('ai-input');
  const text = input.value.trim();
  if (!text || agent.isRunning()) return;
  if (!app.doc) {
    addMessage('error', 'Create or open an image first (File > New or File > Open).');
    return;
  }
  settings = await window.mnemosyne.settings.get();
  if (settings.aiProvider === 'claude' && !settings.hasApiKey) {
    addNote('Add your Claude API key first.', 'Open AI Settings', openSettings);
    return;
  }
  $('ai-log').querySelectorAll('.note').forEach((n) => n.remove());
  addMessage('user', text);
  input.value = '';
  setBusy(true);
  let steps = 0;
  try {
    await agent.ask(text, settings, (ev) => {
      if (ev.type === 'text') addMessage('assistant', ev.text);
      else if (ev.type === 'tool') {
        steps++;
        $('ai-status').textContent = `Working... (${steps} step${steps === 1 ? '' : 's'})`;
        if (ev.name === 'view_canvas' || ev.name === 'get_document_info') return; // looking, not changing
        addMessage(ev.ok ? 'step' : 'step failed', ev.ok ? ev.label : `${ev.label}: ${ev.message}`);
      } else if (ev.type === 'error') addMessage('error', ev.message);
    });
  } finally {
    setBusy(false);
    input.focus();
  }
}

// ---------- AI Settings dialog ----------

function initSettingsDialog() {
  const dlg = $('ai-settings-dialog');
  $('set-local-preset').addEventListener('change', (e) => {
    if (e.target.value) $('set-local-url').value = e.target.value;
    e.target.value = '';
  });
  $('set-find-models').addEventListener('click', findModels);
  // Claude desktop app connector: switches on/off straight away.
  $('set-connector').addEventListener('change', async (e) => {
    const st = await window.mnemosyne.connector.setEnabled(e.target.checked);
    showConnectorStatus(st);
  });
  $('set-connector-add').addEventListener('click', async () => {
    if (!$('set-connector').checked) {
      $('set-connector').checked = true;
      await window.mnemosyne.connector.setEnabled(true);
    }
    const res = await window.mnemosyne.connector.addToClaude();
    if (res.ok) $('set-connector-status').textContent = 'Added. Restart the Claude app, then ask it something like "draw a lighthouse in Mnemosyne".';
    else if (res.error) $('set-connector-status').textContent = res.error;
  });
  $('set-connector-copy').addEventListener('click', async () => {
    await window.mnemosyne.connector.snippet();
    $('set-connector-status').textContent = 'Setup copied. Paste it into the Claude app: Settings > Developer > Edit Config, then restart the Claude app.';
  });
  $('set-imagegen-test').addEventListener('click', async () => {
    const st = $('set-imagegen-status');
    st.textContent = 'Checking...';
    const res = await window.mnemosyne.imageGen.test($('set-imagegen-url').value.trim());
    st.textContent = res.ok ? `Connected. Models: ${res.models.slice(0, 5).join(', ') || 'none found'}` : res.error;
  });
  $('set-key-remove').addEventListener('click', async () => {
    settings = await window.mnemosyne.settings.setApiKey('');
    $('set-key').value = '';
    showKeyStatus();
    showReadiness();
  });
  dlg.addEventListener('close', async () => {
    if (dlg.returnValue !== 'ok') return;
    const key = $('set-key').value.trim();
    if (key) settings = await window.mnemosyne.settings.setApiKey(key);
    settings = await window.mnemosyne.settings.set({
      claudeModel: $('set-claude-model').value,
      claudeEffort: $('set-claude-effort').value,
      sendCanvasImage: $('set-send-image').checked,
      localBaseUrl: $('set-local-url').value.trim() || 'http://localhost:11434/v1',
      localModel: $('set-local-model').value.trim(),
      imageGenUrl: $('set-imagegen-url').value.trim() || 'http://127.0.0.1:7860',
    });
    $('set-key').value = '';
    showReadiness();
  });
}

function showConnectorStatus(st) {
  $('set-connector-status').textContent = st.running
    ? 'On. The Claude app can use Mnemosyne while it is open.'
    : 'Off. Turn it on, then click "Add to Claude app" once.';
}

function showKeyStatus() {
  $('set-key-status').textContent = settings.hasApiKey
    ? settings.keyStorage === 'encrypted'
      ? 'A key is saved (encrypted). Type a new one to replace it.'
      : 'A key is set for this session only (this computer cannot encrypt it).'
    : 'No key saved yet.';
}

export async function openSettings() {
  settings = await window.mnemosyne.settings.get();
  $('set-key').value = '';
  showKeyStatus();
  $('set-claude-model').value = settings.claudeModel;
  $('set-claude-effort').value = settings.claudeEffort;
  $('set-send-image').checked = settings.sendCanvasImage;
  $('set-local-url').value = settings.localBaseUrl;
  $('set-local-model').value = settings.localModel;
  $('set-local-status').textContent = '';
  $('set-connector').checked = settings.connectorEnabled;
  showConnectorStatus(await window.mnemosyne.connector.status());
  $('set-imagegen-url').value = settings.imageGenUrl;
  $('set-imagegen-status').textContent = '';
  $('ai-settings-dialog').showModal();
}

async function findModels() {
  const status = $('set-local-status');
  status.textContent = 'Looking...';
  const res = await window.mnemosyne.ai.localModels($('set-local-url').value.trim());
  if (!res.ok) {
    status.textContent = res.error.message;
    return;
  }
  const list = $('local-model-list');
  list.innerHTML = '';
  for (const m of res.models) {
    const o = document.createElement('option');
    o.value = m;
    list.appendChild(o);
  }
  if (res.models.length && !$('set-local-model').value) $('set-local-model').value = res.models[0];
  status.textContent = res.models.length ? `Found: ${res.models.join(', ')}` : 'The server is running but has no models. Download one in Ollama or LM Studio first.';
}

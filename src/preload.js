// Mnemosyne - preload script.
// The safe bridge between the app window and the rest of the computer.
// The window can only use the functions listed here.
const { contextBridge, ipcRenderer, webUtils } = require('electron');

contextBridge.exposeInMainWorld('mnemosyne', {
  platform: process.platform,
  confirmDiscard: (name) => ipcRenderer.invoke('dialog:confirm-discard', name),
  onMenu: (callback) => ipcRenderer.on('menu', (_e, command) => callback(command)),
  onOpenFile: (callback) => ipcRenderer.on('open-file', (_e, res) => callback(res)),
  files: {
    open: () => ipcRenderer.invoke('file:open'),
    chooseSavePath: (suggestedName) => ipcRenderer.invoke('file:choose-save-path', suggestedName),
    write: (filePath, dataUrl) => ipcRenderer.invoke('file:write', filePath, dataUrl),
    formatFor: (filePath) => ipcRenderer.invoke('file:format-for', filePath),
    recent: () => ipcRenderer.invoke('recent:list'),
    openRecent: (filePath) => ipcRenderer.invoke('recent:open', filePath),
    // A file dragged onto the window: read it through the main process.
    openDropped: (file) => ipcRenderer.invoke('file:open-path', webUtils.getPathForFile(file)),
  },
  connector: {
    onCall: (callback) => ipcRenderer.on('connector:call', (_e, id, tool, args) => callback(id, tool, args)),
    result: (id, result) => ipcRenderer.send('connector:result', id, result),
    status: () => ipcRenderer.invoke('connector:status'),
    setEnabled: (on) => ipcRenderer.invoke('connector:set-enabled', on),
    addToClaude: () => ipcRenderer.invoke('connector:add-to-claude'),
    snippet: () => ipcRenderer.invoke('connector:snippet'),
  },
  imageGen: {
    generate: (requestId, params) => ipcRenderer.invoke('imagegen:generate', requestId, params),
    test: (url) => ipcRenderer.invoke('imagegen:test', url),
    cancel: (requestId) => ipcRenderer.invoke('imagegen:cancel', requestId),
  },
  recovery: {
    save: (json, name) => ipcRenderer.invoke('recovery:save', json, name),
    check: () => ipcRenderer.invoke('recovery:check'),
    load: () => ipcRenderer.invoke('recovery:load'),
    clear: () => ipcRenderer.invoke('recovery:clear'),
  },
  clipboard: {
    writeImage: (dataUrl) => ipcRenderer.invoke('clipboard:write-image', dataUrl),
    readImage: () => ipcRenderer.invoke('clipboard:read-image'),
    pasteText: () => ipcRenderer.invoke('clipboard:paste-text'),
  },
  settings: {
    get: () => ipcRenderer.invoke('settings:get'),
    set: (patch) => ipcRenderer.invoke('settings:set', patch),
    setApiKey: (key) => ipcRenderer.invoke('settings:set-api-key', key),
  },
  ai: {
    claude: (requestId, params) => ipcRenderer.invoke('ai:claude', requestId, params),
    local: (requestId, baseUrl, body) => ipcRenderer.invoke('ai:local', requestId, baseUrl, body),
    localModels: (baseUrl) => ipcRenderer.invoke('ai:local-models', baseUrl),
    cancel: (requestId) => ipcRenderer.invoke('ai:cancel', requestId),
  },
});

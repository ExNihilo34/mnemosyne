// Mnemosyne - main process.
// Starts the app, creates the window, builds the menu bar and handles the
// jobs the window isn't allowed to do itself (files, settings, AI requests).
const { app, BrowserWindow, Menu, dialog, shell, ipcMain, clipboard, ClipboardItem, screen } = require('electron');
const path = require('path');
const fs = require('fs');
const settings = require('./main/settings');
const ai = require('./main/ai');
const files = require('./main/files');
const connector = require('./main/connector');
const imagegen = require('./main/imagegen');

const APP_NAME = 'Mnemosyne';
const APP_VERSION = app.getVersion();

let mainWindow = null;
// Files the window may write to: ones the person opened or picked in a Save dialog.
const writablePaths = new Set();

// A picture or project given when starting (double-clicking a .mnem file,
// "Open with", or dragging a file onto the program icon).
function fileFromArgs(argv) {
  return argv.slice(1).find((a) => /\.(mnem|png|jpe?g|webp|gif|bmp)$/i.test(a) && fs.existsSync(a)) || null;
}

// Reads a file for the window; a file that was moved or deleted gives a message, not a crash.
function readForWindow(filePath) {
  try {
    return files.readImage(filePath);
  } catch {
    return { error: `Couldn't open ${path.basename(filePath)}. It may have been moved or deleted.` };
  }
}

function openPathInWindow(filePath) {
  if (!filePath || !mainWindow) return;
  const res = readForWindow(filePath);
  if (res && res.path) remember(res.path);
  mainWindow.webContents.send('open-file', res);
}

// ---------- crash recovery ----------
// While an image has unsaved changes, the window saves a copy every minute.
// If Mnemosyne closes unexpectedly, the next start offers to bring it back.
const recoveryFile = () => path.join(app.getPath('userData'), 'recovery.mnem');
const recoveryInfo = () => path.join(app.getPath('userData'), 'recovery.json');

function clearRecovery() {
  for (const f of [recoveryFile(), recoveryInfo()]) {
    try {
      fs.unlinkSync(f);
    } catch {}
  }
}

// A file the person opened or saved: the window may write to it, and it goes
// to the top of File > Open Recent.
function remember(filePath) {
  writablePaths.add(filePath);
  const list = [filePath, ...(settings.get('recentFiles') || []).filter((p) => p !== filePath)].slice(0, 10);
  settings.set('recentFiles', list);
  buildMenu();
}

function recentMenu() {
  const list = (settings.get('recentFiles') || []).filter((p) => fs.existsSync(p));
  if (!list.length) return [{ label: 'No recent files', enabled: false }];
  return [
    ...list.map((p, i) => ({ label: `${i + 1}  ${path.basename(p)}`, toolTip: p, click: () => openPathInWindow(p) })),
    { type: 'separator' },
    {
      label: 'Clear Recent Files',
      click: () => {
        settings.set('recentFiles', []);
        buildMenu();
      },
    },
  ];
}

// The window opens where it was last time (if that place is still on a screen).
function savedBounds() {
  const b = settings.get('windowBounds');
  if (!b || !b.width) return { width: 1400, height: 900 };
  const area = screen.getDisplayMatching(b).workArea;
  const visible = b.x < area.x + area.width - 100 && b.x + b.width > area.x + 100 && b.y >= area.y - 20 && b.y < area.y + area.height - 100;
  return visible ? b : { width: b.width, height: b.height };
}

function saveBounds() {
  if (!mainWindow || mainWindow.isDestroyed()) return;
  settings.set('windowBounds', { ...mainWindow.getNormalBounds(), maximized: mainWindow.isMaximized() });
}

function createWindow() {
  const bounds = savedBounds();
  mainWindow = new BrowserWindow({
    ...bounds,
    minWidth: 900,
    minHeight: 600,
    title: `${APP_NAME} ${APP_VERSION}`,
    backgroundColor: '#1e1f22',
    icon: path.join(__dirname, 'icon.png'),
    show: false,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
    },
  });

  mainWindow.loadFile(path.join(__dirname, 'index.html'), { query: { version: APP_VERSION } });
  mainWindow.once('ready-to-show', () => {
    if (bounds.maximized) mainWindow.maximize();
    mainWindow.show();
  });
  mainWindow.on('close', saveBounds);

  mainWindow.webContents.setWindowOpenHandler(({ url }) => {
    if (url.startsWith('https://')) shell.openExternal(url);
    return { action: 'deny' };
  });
  mainWindow.webContents.on('will-navigate', (e) => e.preventDefault());

  // The window asks before closing when there are unsaved changes.
  mainWindow.webContents.on('will-prevent-unload', (event) => {
    const choice = dialog.showMessageBoxSync(mainWindow, {
      type: 'question',
      buttons: ['Close without saving', 'Cancel'],
      defaultId: 1,
      cancelId: 1,
      title: 'Unsaved changes',
      message: 'This image has unsaved changes.',
      detail: 'If you close now, your changes will be lost.',
    });
    if (choice === 0) {
      clearRecovery(); // they chose to throw the work away
      event.preventDefault();
    }
  });

  // If the window's drawing part crashes or freezes, offer to reload it.
  // Unsaved work comes back through crash recovery.
  let reloadingAfterHang = false;
  let keepRecovery = false; // closing after a crash keeps the copy for the next start
  mainWindow.webContents.on('render-process-gone', async (_e, details) => {
    if (details.reason === 'clean-exit' || !mainWindow) return;
    if (reloadingAfterHang) {
      reloadingAfterHang = false;
      return;
    }
    const { response } = await dialog.showMessageBox(mainWindow, {
      type: 'error',
      buttons: ['Reload', 'Close Mnemosyne'],
      defaultId: 0,
      cancelId: 0,
      title: 'Mnemosyne stopped working',
      message: 'Part of Mnemosyne stopped working.',
      detail: 'Reload to carry on. If you had unsaved work, Mnemosyne will offer the copy it kept (the last one is at most a few minutes old).',
    });
    if (!mainWindow) return;
    if (response === 0) mainWindow.webContents.reload();
    else {
      keepRecovery = true;
      mainWindow.destroy();
    }
  });
  let askingAboutHang = false;
  mainWindow.on('unresponsive', async () => {
    if (askingAboutHang || !mainWindow) return;
    askingAboutHang = true;
    const { response } = await dialog.showMessageBox(mainWindow, {
      type: 'warning',
      buttons: ['Wait', 'Reload'],
      defaultId: 0,
      cancelId: 0,
      title: 'Mnemosyne is busy',
      message: 'Mnemosyne is taking a long time to respond.',
      detail: 'Big images and strong filters can take a while. Wait, or reload Mnemosyne (unsaved work will be offered back from its recovery copy).',
    });
    askingAboutHang = false;
    if (response === 1 && mainWindow) {
      reloadingAfterHang = true;
      mainWindow.webContents.forcefullyCrashRenderer();
      mainWindow.webContents.reload();
    }
  });

  mainWindow.on('closed', () => {
    mainWindow = null;
    // Closed on purpose (saved, or the person chose to throw work away), so
    // there is nothing to recover next time. After a crash, the copy is kept.
    if (!keepRecovery) clearRecovery();
  });
}

// The MIT licence text: next to the program when installed, in the project
// folder when run from the source code.
const licenceFile = () => (app.isPackaged ? path.join(process.resourcesPath, 'LICENSE.txt') : path.join(__dirname, '..', 'LICENSE'));

// Sends a menu choice to the window, which carries out the command.
const send = (command) => () => mainWindow && mainWindow.webContents.send('menu', command);
const item = (label, command, accelerator) => ({ label, accelerator, click: send(command) });
const soon = (label, accelerator) => ({ label, accelerator, enabled: false });
// Shows the shortcut in the menu, but the window handles the key itself
// (so the key still works normally while typing in a text box).
const shown = (label, command, accelerator) => ({ label, accelerator, registerAccelerator: false, click: send(command) });

function buildMenu() {
  const template = [
    {
      label: 'File',
      submenu: [
        item('New...', 'file.new', 'CmdOrCtrl+N'),
        item('Open...', 'file.open', 'CmdOrCtrl+O'),
        { label: 'Open Recent', submenu: recentMenu() },
        { type: 'separator' },
        item('Save', 'file.save', 'CmdOrCtrl+S'),
        item('Save As...', 'file.saveAs', 'CmdOrCtrl+Shift+S'),
        { type: 'separator' },
        { role: 'quit', label: 'Exit' },
      ],
    },
    {
      label: 'Edit',
      submenu: [
        item('Undo', 'edit.undo', 'CmdOrCtrl+Z'),
        item('Redo', 'edit.redo', 'CmdOrCtrl+Shift+Z'),
        item('Undo History...', 'edit.history', 'CmdOrCtrl+Alt+Z'),
        { type: 'separator' },
        item('Cut', 'edit.cut', 'CmdOrCtrl+X'),
        item('Copy', 'edit.copy', 'CmdOrCtrl+C'),
        item('Paste', 'edit.paste', 'CmdOrCtrl+V'),
        shown('Clear', 'edit.clear', 'Delete'),
        { type: 'separator' },
        shown('Fill with Foreground Color', 'edit.fillFg', 'Alt+Backspace'),
        shown('Fill with Background Color', 'edit.fillBg', 'CmdOrCtrl+Backspace'),
        { type: 'separator' },
        item('Preferences...', 'edit.preferences', 'CmdOrCtrl+,'),
        item('AI Settings...', 'ai.settings', 'CmdOrCtrl+K'),
      ],
    },
    {
      label: 'Image',
      submenu: [
        {
          label: 'Adjustments',
          submenu: [
            item('Levels...', 'adjust.levels', 'CmdOrCtrl+L'),
            item('Curves...', 'adjust.curves', 'CmdOrCtrl+M'),
            item('Brightness/Contrast...', 'adjust.brightnessContrast'),
            item('Hue/Saturation...', 'adjust.hueSaturation', 'CmdOrCtrl+U'),
            { type: 'separator' },
            item('Invert', 'adjust.invert', 'CmdOrCtrl+I'),
            item('Desaturate', 'adjust.desaturate', 'CmdOrCtrl+Shift+U'),
            item('Posterize...', 'adjust.posterize'),
            item('Threshold...', 'adjust.threshold'),
          ],
        },
        item('Auto Tone', 'image.autoTone', 'CmdOrCtrl+Shift+L'),
        item('Remove Background...', 'image.removeBackground'),
        { type: 'separator' },
        item('Image Size...', 'image.size', 'CmdOrCtrl+Alt+I'),
        item('Canvas Size...', 'image.canvasSize', 'CmdOrCtrl+Alt+C'),
        item('Crop', 'image.crop'),
        {
          label: 'Image Rotation',
          submenu: [
            item('180\u00B0', 'image.rotate180'),
            item('90\u00B0 Clockwise', 'image.rotate90'),
            item('90\u00B0 Counter Clockwise', 'image.rotate270'),
            { type: 'separator' },
            item('Flip Horizontal', 'image.flipH'),
            item('Flip Vertical', 'image.flipV'),
          ],
        },
      ],
    },
    {
      label: 'Layer',
      submenu: [
        item('New Layer', 'layer.new', 'CmdOrCtrl+Shift+N'),
        item('Duplicate Layer', 'layer.duplicate'),
        item('Delete Layer', 'layer.delete'),
        { type: 'separator' },
        item('Layer via Copy', 'layer.viaCopy', 'CmdOrCtrl+J'),
        item('Layer via Cut', 'layer.viaCut', 'CmdOrCtrl+Shift+J'),
        { type: 'separator' },
        {
          label: 'Arrange',
          submenu: [
            item('Bring to Front', 'layer.top', 'CmdOrCtrl+Shift+]'),
            item('Bring Forward', 'layer.up', 'CmdOrCtrl+]'),
            item('Send Backward', 'layer.down', 'CmdOrCtrl+['),
            item('Send to Back', 'layer.bottom', 'CmdOrCtrl+Shift+['),
          ],
        },
        item('Merge Down', 'layer.mergeDown', 'CmdOrCtrl+E'),
        item('Flatten Image', 'layer.flatten'),
      ],
    },
    {
      label: 'Select',
      submenu: [
        item('All', 'select.all', 'CmdOrCtrl+A'),
        item('Deselect', 'select.none', 'CmdOrCtrl+D'),
        item('Inverse', 'select.inverse', 'CmdOrCtrl+Shift+I'),
        item('Subject', 'select.subject'),
        { type: 'separator' },
        item('Feather...', 'select.feather', 'Shift+F6'),
        item('Crop to Selection', 'select.crop'),
      ],
    },
    {
      label: 'Filter',
      submenu: [
        { label: 'Blur', submenu: [item('Gaussian Blur...', 'filter.blur'), item('Motion Blur...', 'filter.motionBlur')] },
        { label: 'Sharpen', submenu: [item('Unsharp Mask...', 'filter.sharpen')] },
        { label: 'Noise', submenu: [item('Add Noise...', 'filter.noise')] },
        { label: 'Pixelate', submenu: [item('Mosaic...', 'filter.pixelate')] },
        { label: 'Stylize', submenu: [item('Find Edges', 'filter.edges'), item('Emboss', 'filter.emboss')] },
      ],
    },
    {
      label: 'AI',
      submenu: [item('Ask AI...', 'ai.focus', 'CmdOrCtrl+/'), item('New AI Chat', 'ai.newChat'), item('Generate Image...', 'ai.generate'), { type: 'separator' }, item('AI Settings...', 'ai.settings')],
    },
    {
      label: 'View',
      submenu: [
        item('Zoom In', 'view.zoomIn', 'CmdOrCtrl+='),
        item('Zoom Out', 'view.zoomOut', 'CmdOrCtrl+-'),
        item('Fit on Screen', 'view.fit', 'CmdOrCtrl+0'),
        item('Actual Pixels', 'view.actual', 'CmdOrCtrl+1'),
        { type: 'separator' },
        { role: 'togglefullscreen', label: 'Full Screen' },
        { role: 'toggleDevTools', label: 'Developer Tools' },
      ],
    },
    {
      label: 'Help',
      submenu: [
        item('Getting Started', 'help.start', 'F1'),
        item('Keyboard Shortcuts', 'help.shortcuts', 'CmdOrCtrl+F1'),
        { type: 'separator' },
        { label: 'Report a Problem...', click: () => shell.openExternal('https://github.com/ExNihilo34/mnemosyne/issues') },
        { label: 'Open Settings Folder', click: () => shell.openPath(app.getPath('userData')) },
        { type: 'separator' },
        { label: 'View Licence', click: () => shell.openPath(licenceFile()) },
        {
          label: `About ${APP_NAME}`,
          click: async () => {
            const { response } = await dialog.showMessageBox(mainWindow, {
              type: 'info',
              title: `About ${APP_NAME}`,
              message: `${APP_NAME} ${APP_VERSION}`,
              detail: `A free, AI-first desktop image editor.\n\nFree and open source under the MIT licence: anyone may use, change and share it.\n\nElectron ${process.versions.electron}, Chromium ${process.versions.chrome}, Node ${process.versions.node}`,
              buttons: ['OK', 'View Licence'],
              defaultId: 0,
              cancelId: 0,
            });
            if (response === 1) shell.openPath(licenceFile());
          },
        },
      ],
    },
  ];
  Menu.setApplicationMenu(Menu.buildFromTemplate(template));
}

function registerIpc() {
  // Files
  ipcMain.handle('file:open', async () => {
    const res = await files.openImage(mainWindow);
    if (res && res.path) remember(res.path);
    return res;
  });
  ipcMain.handle('file:open-path', (_e, filePath) => {
    if (typeof filePath !== 'string' || !filePath || !fs.existsSync(filePath)) return { error: "Couldn't find that file." };
    const res = readForWindow(filePath);
    if (res && res.path) remember(res.path);
    return res;
  });
  ipcMain.handle('file:choose-save-path', async (_e, suggestedName) => {
    const res = await files.chooseSavePath(mainWindow, suggestedName);
    if (res) writablePaths.add(res.path);
    return res;
  });
  ipcMain.handle('file:write', (_e, filePath, dataUrl) => {
    if (!writablePaths.has(filePath)) return { error: 'Choose where to save first.' };
    try {
      const res = files.writeImage(filePath, dataUrl);
      if (res && res.path) remember(res.path);
      return res;
    } catch (err) {
      return { error: `Couldn't save: ${err.message}` };
    }
  });
  ipcMain.handle('recent:list', () => (settings.get('recentFiles') || []).filter((p) => fs.existsSync(p)));
  ipcMain.handle('recent:open', (_e, filePath) => {
    if ((settings.get('recentFiles') || []).includes(filePath)) openPathInWindow(filePath);
  });
  ipcMain.handle('recovery:save', (_e, json, name) => {
    if (typeof json !== 'string' || !json.startsWith('{"format":"mnemosyne-project"')) return false;
    fs.mkdirSync(app.getPath('userData'), { recursive: true });
    fs.writeFileSync(recoveryFile(), json);
    fs.writeFileSync(recoveryInfo(), JSON.stringify({ name: String(name || 'Untitled').slice(0, 200), time: Date.now() }));
    return true;
  });
  ipcMain.handle('recovery:check', () => {
    try {
      if (!fs.existsSync(recoveryFile())) return null;
      return JSON.parse(fs.readFileSync(recoveryInfo(), 'utf8'));
    } catch {
      return null;
    }
  });
  ipcMain.handle('recovery:load', () => {
    try {
      return fs.readFileSync(recoveryFile(), 'utf8');
    } catch {
      return null;
    }
  });
  ipcMain.handle('recovery:clear', () => clearRecovery());
  ipcMain.handle('file:format-for', (_e, filePath) => files.formatFor(filePath));

  ipcMain.handle('dialog:confirm-discard', (_e, name) => {
    const choice = dialog.showMessageBoxSync(mainWindow, {
      type: 'question',
      buttons: ['Discard changes', 'Cancel'],
      defaultId: 1,
      cancelId: 1,
      title: 'Unsaved changes',
      message: `"${String(name).slice(0, 100)}" has unsaved changes.`,
      detail: 'Do you want to discard them?',
    });
    return choice === 0;
  });

  // Settings
  // Images on the system clipboard, so you can copy between Mnemosyne and other apps.
  ipcMain.handle('clipboard:write-image', async (_e, dataUrl) => {
    const prefix = 'data:image/png;base64,';
    if (typeof dataUrl !== 'string' || !dataUrl.startsWith(prefix)) return false;
    const blob = new Blob([Buffer.from(dataUrl.slice(prefix.length), 'base64')], { type: 'image/png' });
    await clipboard.write([new ClipboardItem({ 'image/png': blob })]);
    return true;
  });
  // Edit > Paste while typing in a text box. The page itself isn't allowed to
  // paste, so the main process does it, the same way Ctrl+V does.
  ipcMain.handle('clipboard:paste-text', (e) => e.sender.paste());
  ipcMain.handle('clipboard:read-image', async () => {
    for (const item of await clipboard.read()) {
      if (!item.types.includes('image/png')) continue;
      const blob = await item.getType('image/png');
      return 'data:image/png;base64,' + Buffer.from(await blob.arrayBuffer()).toString('base64');
    }
    return null;
  });

  connector.init(() => mainWindow, ipcMain);
  ipcMain.handle('connector:status', () => connector.status());
  ipcMain.handle('connector:set-enabled', async (_e, on) => {
    settings.setPublic({ connectorEnabled: Boolean(on) });
    return on ? connector.start() : connector.stop();
  });
  ipcMain.handle('connector:add-to-claude', () => connector.addToClaudeApp(mainWindow));
  ipcMain.handle('connector:snippet', () => {
    const text = connector.configSnippet();
    clipboard.writeText(text);
    return text;
  });
  ipcMain.handle('imagegen:generate', (_e, requestId, params) => imagegen.generate(requestId, settings.getPublic().imageGenUrl, params));
  ipcMain.handle('imagegen:test', (_e, url) => imagegen.test(url));
  ipcMain.handle('imagegen:cancel', (_e, requestId) => imagegen.cancel(requestId));

  ipcMain.handle('settings:get', () => settings.getPublic());
  ipcMain.handle('settings:set', (_e, patch) => settings.setPublic(patch));
  ipcMain.handle('settings:set-api-key', (_e, key) => settings.setApiKey(key));

  // AI
  ipcMain.handle('ai:claude', (_e, requestId, params) => ai.claudeMessage(requestId, params));
  ipcMain.handle('ai:local', (_e, requestId, baseUrl, body) => ai.localChat(requestId, baseUrl, body));
  ipcMain.handle('ai:local-models', (_e, baseUrl) => ai.localModels(baseUrl));
  ipcMain.handle('ai:cancel', (_e, requestId) => ai.cancel(requestId));
}

// Only one Mnemosyne at a time: opening it again brings the open window forward.
const gotLock = app.requestSingleInstanceLock();
if (!gotLock) app.quit();
app.on('second-instance', (_e, argv) => {
  if (!mainWindow) return;
  if (mainWindow.isMinimized()) mainWindow.restore();
  mainWindow.focus();
  openPathInWindow(fileFromArgs(argv));
});

app.whenReady().then(() => {
  if (!gotLock) return;
  registerIpc();
  buildMenu();
  createWindow();
  // The Claude app connector starts once the window is ready to answer.
  mainWindow.webContents.once('did-finish-load', () => {
    if (settings.getPublic().connectorEnabled) connector.start();
    openPathInWindow(fileFromArgs(process.argv));
  });
  app.on('activate', () => {
    if (BrowserWindow.getAllWindows().length === 0) createWindow();
  });
});

app.on('will-quit', () => connector.stop());

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') app.quit();
});

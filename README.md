# Mnemosyne

A free, AI-first desktop image editor for Windows. Do anything by hand, or just ask.

**Current version: 1.1.0.** What's new and what's in it, in plain words: [RELEASE_NOTES.md](RELEASE_NOTES.md).

- Create new images, open PNG/JPG/WebP/GIF/BMP files, and save as PNG, JPG or WebP
- Zoom (Ctrl + mouse wheel, Ctrl +/-, Zoom tool) and move around (Hand tool, or hold Space and drag)
- Layers panel: add, delete, hide, rename (double-click)
- Undo and redo for everything (Ctrl+Z, Ctrl+Shift+Z or Ctrl+Y), and **Undo History** (Ctrl+Alt+Z) to jump back several steps at once. Small edits on big images use little memory, so you get many more undo steps.
- Brush (soft or hard, with size, hardness and opacity), Eraser, Eyedropper and Move tools. Press `[` and `]` to change the brush size.
- Crop tool, Image Size, Canvas Size, rotate and flip (Image menu)
- Adjustments with live preview: **Levels** (Ctrl+L) and **Curves** (Ctrl+M) with a brightness graph, Brightness/Contrast, Hue/Saturation (Ctrl+U), Invert (Ctrl+I), Desaturate (Ctrl+Shift+U)
- Selections: Marquee (rectangle or ellipse), Lasso and Magic Wand tools, Select All / Deselect / Inverse, Feather, Crop to Selection. Hold Shift to add, Alt to subtract. Painting, filters and adjustments stay inside the selection.
- Filters: Gaussian Blur, Motion Blur, Unsharp Mask, Add Noise, Mosaic, Find Edges, Emboss, plus Posterize and Threshold
- Layers: blend modes (Multiply, Screen, Overlay and 12 more), opacity, Duplicate, Layer via Copy (Ctrl+J), Merge Down (Ctrl+E), Flatten, Bring Forward / Send Backward
- Type tool: click to type, click text later to change it. Text layers stay editable.
- Shape tool (rectangle, rounded rectangle, ellipse, line), Gradient tool, Paint Bucket
- **Project files (.mnem)** keep your layers, text, blend modes and opacity so you can carry on later. A project file can be up to 500 MB; if a project would be bigger (a very big photo with many layers), Mnemosyne says so instead of saving it. PNG and JPG saves combine the layers into one picture.
- Smart tools: Remove Background, Select Subject, Auto Tone (Ctrl+Shift+L), and **Generate Image** with Stable Diffusion on your own computer
- **Claude desktop app connector**: ask Claude in the Claude app and it edits your image in Mnemosyne
- Double-click installer for Windows, `.mnem` files open in Mnemosyne, and you can drag pictures onto the window (onto an open image they become a new layer)
- Cut, Copy and Paste images, including to and from other apps
- **Crash recovery**: unsaved work is copied every minute, and if Mnemosyne closes unexpectedly it offers to bring it back next time
- Open Recent (File menu and the welcome screen), the window remembers its size and place, and the Help menu has a Getting Started guide (F1) and all keyboard shortcuts (Ctrl+F1)
- **Preferences** (Edit > Preferences, Ctrl+,): how many undo steps to keep, how much memory Undo may use, and how often to keep a recovery copy
- Quick on big photos: a brush stroke, or an edit inside a selection, only works through the part of the picture it changes, so it stays fast even on a 24-megapixel photo
- Built to stay steady: images up to 100 megapixels (bigger photos open at a size Mnemosyne can handle, and your original file is left alone), saving big files doesn't freeze the window, and if the window ever crashes or hangs, Mnemosyne offers to reload it and bring your work back
- **AI Assistant**: ask Claude or a free local AI model to draw for you. Everything the AI draws goes on its own layer, and one Ctrl+Z undoes a whole AI request. The AI can use every tool above too, e.g. *"make it brighter"*, *"blur only the background"* or *"paint soft clouds"*. Select an area first and the AI will work there.

## Installing on Windows

1. On this GitHub page, open **Releases** (right-hand side) and download `Mnemosyne-Setup-<version>.exe`.
   (No release yet? Open the **Actions** tab, click the latest **Build Windows installer** run, and download **Mnemosyne-installer** at the bottom. It's a zip with the installer inside.)
2. Double-click it. Windows may say *"Windows protected your PC"* because the installer isn't signed with a paid certificate yet: click **More info**, then **Run anyway**.
3. Pick where to install and finish. Mnemosyne appears in the Start menu and on the desktop.

### Making a new installer

Open the **Actions** tab, choose **Build Windows installer**, and click **Run workflow**. About 10 minutes later the installer is attached to that run. It also builds automatically for pull requests that change the packaging (for example a version number). Pushing a version tag such as `v1.0.0` publishes it as a Release, with `RELEASE_NOTES.md` as the description.

## Running it from the source code (for tinkering)

1. Install **Node.js** (the "LTS" version) from https://nodejs.org.
2. Download this code (green **Code** button > **Download ZIP**) and unzip it.
3. Open a terminal in that folder (type `cmd` in File Explorer's address bar and press Enter).
4. Run `npm install` once, then `npm start` to open Mnemosyne.
5. `npm run dist` builds the Windows installer into the `dist` folder (on a Windows PC).
6. To get a desktop and Start menu shortcut that opens this copy without a terminal, right-click `scripts/install-local.ps1` and choose **Run with PowerShell** (after `npm install`). To update later, download the new code into the same folder and run `npm install` again; the shortcut keeps working.

## Setting up the AI Assistant

Open **AI > AI Settings** (or the gear icon on the AI Assistant panel).

**Claude** (best results, small cost per request)
1. Create an account at https://platform.claude.com, add a little credit, and create an API key.
2. Paste the key into AI Settings and click Save. It's stored encrypted on your computer.
3. Pick "Claude" in the AI Assistant panel and ask away, e.g. *"draw a sunset over the sea"*.

**Local AI** (free and private, runs on your PC)
1. Install [Ollama](https://ollama.com) or [LM Studio](https://lmstudio.ai) and download a model that supports tools, e.g. `ollama pull qwen2.5:7b`.
2. In AI Settings, choose the Ollama or LM Studio preset, click **Find models**, pick one and Save.
3. Pick "Local AI" in the AI Assistant panel.

Local models can't see the image, so Claude gives better results for detailed drawings.

**Claude desktop app** (use your Claude app instead of an API key)
1. In AI Settings, tick **Let the Claude app use Mnemosyne**, then click **Add to Claude app**.
2. Restart the Claude app. Ask it, for example, *"In Mnemosyne, draw a lighthouse at night"*, and watch Mnemosyne.
3. If Mnemosyne is closed, the Claude app opens it for you. Each thing Claude does is one Ctrl+Z in Mnemosyne.
(**Copy setup** copies the settings instead, for pasting into Claude's Settings > Developer > Edit Config.)

**Image generation** (free, runs on your PC, needs a decent graphics card)
1. Install [Stable Diffusion WebUI Forge](https://github.com/lllyasviel/stable-diffusion-webui-forge) (or AUTOMATIC1111) and start it with the `--api` option.
2. In AI Settings, check the server address (usually `http://127.0.0.1:7860`) and click **Test**.
3. Use **AI > Generate Image...**, or ask the AI Assistant for a realistic picture.

## Backups

Every version gets a zipped copy of its source code in the `backups` folder, named with its version number (for example `backups/Mnemosyne_v0.1.0.zip`).

To make a backup after raising the version number in `package.json`:
```
npm run backup
```
The backup needs the `git` command. On Windows, install [Git for Windows](https://git-scm.com) (GitHub Desktop alone doesn't add it). The backup leaves out anything `.gitignore` keeps private, such as `.env` files, keys and certificates.

## Roadmap

| Version | What it adds |
|---|---|
| 0.1 | Foundation: app window, tool bar, panels, menus |
| 0.2 | AI Canvas: open and save, zoom and pan, undo and redo, layers, and the AI Assistant (Claude and local models) that draws on request |
| 0.3 | AI Editing: brush, eraser, color picker, crop and resize, brightness/contrast/saturation, all usable by you and the AI |
| 0.4 | Selections (rectangle, ellipse, lasso, magic wand), filters (blur, sharpen, noise), layer blend modes |
| 0.5 | Text tool, shapes, and a project file that keeps your layers |
| 0.6 | Claude desktop app connector, smart AI tools like background removal |
| 0.7 | A double-click Windows installer |
| 0.8 | Undo History, crash recovery, recent files, help |
| 0.9 | Stability: size limits, Preferences, crash reload, faster drawing |
| **1.0** | **First public release, MIT licence** |
| **1.1** | **Levels and Curves, and much faster editing on big photos** |
| 1.x (next) | Layer masks, clone stamp, healing brush, PSD files |

## How the code is organized

The key idea: every action is a **command** (in `src/renderer/commands.js`) with a name, a description and its settings. Buttons, menus and the AI all run the same commands, so every new feature is automatically available to the AI.

- `src/main.js` starts the app, builds the menu bar and handles files, settings and AI requests.
- `src/main/ai.js` talks to Claude (using Anthropic's official SDK) and to local model servers. Your API key stays here, never in the window.
- `src/main/settings.js` stores settings; `src/main/files.js` opens and saves images.
- `src/main/connector.js` lets the Claude app reach Mnemosyne; `src/mcp-bridge.js` is the small program the Claude app runs to talk to it (Model Context Protocol). `src/main/imagegen.js` talks to Stable Diffusion.
- `src/preload.js` is the safe bridge between the window and your computer.
- `src/index.html` lays out the window (menus, tool bar, panels); `src/styles.css` is its look; `src/icon.png` is the window icon.
- `src/renderer/` runs inside the window:
  - `polish.js` crash recovery, recent files, Preferences, the Undo History window and the Help windows
  - `commands.js` the command engine and drawing commands; `edit-commands.js` brush, crop, resize, rotate and adjustment commands
  - `selection.js` selection masks and marching ants; `select-commands.js` selection and layer commands; `selection-tools.js` the Marquee, Lasso and Magic Wand; `filters.js` the filters
  - `tone.js` Levels and Curves; `curve-editor.js` the graphs in their dialogs
  - `text-shapes.js` text layers and the Type, Shape, Gradient and Paint Bucket tools; `project.js` reading and writing .mnem project files
  - `smart-tools.js` Remove Background, Select Subject, Auto Tone and Generate Image; `connector.js` answers the Claude app
  - `brush.js` the brush engine; `canvas-tools.js` what each tool does with the mouse; `tool-options.js` the tool settings bar; `colors.js` foreground and background colors; `forms.js` settings dialogs
  - `document.js` the image and its layers; `history.js` undo and redo
  - `view.js` showing the image, zooming and panning
  - `ai-agent.js` the AI loop (ask, run commands, check the result, repeat); `ai-panel.js` the chat panel and AI Settings
  - `app.js` connects menus, shortcuts and panels; `tools.js` the tool bar
- `scripts/backup.js` makes the versioned backup zips; `scripts/install-local.ps1` puts a Mnemosyne shortcut on the desktop and Start menu that runs this folder's code (see below).
- `build/icon.png` is the app icon; the `build` section of `package.json` describes the installer.
- `.github/workflows/` runs the tests on every pull request, builds the Windows installer, and runs a secret scan. The scan checks every push and pull request (and the whole history once a week) and flags any key or password it finds, so it can be removed and the key changed. It runs after the upload, so it can't stop one, and it doesn't look inside the backup zips.
- `tests/` holds the automated tests (see Tests below); `backups/` holds the compressed copy of each earlier version.
- At the top: `RELEASE_NOTES.md` (what's in this version, in plain words), `CHANGELOG.md` (every change, version by version), `VERSION` (the current version number), `SECURITY.md` (how keys stay safe and how to report a problem), `LICENSE` (MIT), and `package.json` / `package-lock.json` (the app's settings and the exact parts it's built from).

## Tests

`npm test` opens Mnemosyne automatically and checks files, layers, undo, zoom, the painting and editing tools, selections, filters, Levels and Curves, blend modes, the clipboard, text, shapes, project files, smart tools, the Claude app connector, crash recovery (including a real crash and reload), recent files, Undo History, Preferences, size limits, and the AI Assistant. The AI part uses a fake Claude and a fake local server, so it costs nothing and needs no API key. Each test run uses its own temporary settings folder, so your saved API key and settings are left alone.

## Licence

Mnemosyne is free and open source under the [MIT licence](LICENSE): anyone may use, change and share it, as long as the licence text stays with it. In the app: Help > View Licence.

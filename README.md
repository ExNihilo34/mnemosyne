# Mnemosyne

A free, AI-first image editor for Windows. Do anything by hand, or just ask.

What's new, in plain words: [RELEASE_NOTES.md](RELEASE_NOTES.md). Every change in every version: [CHANGELOG.md](CHANGELOG.md).

Mnemosyne is a native Windows program: it opens in under a second and has no web browser inside.

## What it can do

- Open PNG, JPG, WebP, GIF and BMP pictures (or drop them on the window), place them as layers, and save as PNG, JPG or WebP
- **Photoshop files (.psd, .psb)** open with their layers, masks and blend modes. Adjustment layers, layer effects and editable text are not taken over yet; Mnemosyne tells you when a file has some. **Save As can write .psd files too**, with layers, masks, blend modes and clipped layers
- **Mnemosyne projects (.mnem)** keep layers, editable text, blend modes and opacity. Projects from version 1 open as before.
- **Layers** with 16 blend modes, opacity, duplicate, merge and flatten. Drag a layer up or down to change what is in front, or right-click it.
- **Layer masks**: hide parts of a layer by painting on its mask, and bring them back any time
- **Outline and Shadow**: give words, shapes and cut-out pictures an outline, a shadow or a glow that follows every later change
- **Healing Brush** (J): paint over a spot, a wire or a small object to make it disappear
- **Free Transform** (Ctrl+T): resize, turn, stretch or mirror a layer or a selected part, with the mouse or exact numbers
- **Export** (Ctrl+Shift+E): a JPEG, PNG or WebP copy to share, with the finished file and its size on screen before you save it
- **Search** (Ctrl+F) finds every command and tool, also by other words for it
- **Night or Day**: dark or light colors, or the same as Windows (Edit > Preferences)
- **Bigger text and buttons** in four sizes, for big screens and tired eyes (Edit > Preferences)
- **Selection Edge** (Ctrl+Alt+R): grow, shrink, smooth and soften a selection while you watch its outline
- **Rulers and guide lines** (Ctrl+R) that things snap to, kept in projects and Photoshop files
- **Remove** (Shift+Delete): what you selected disappears, and the place is filled with what is around it
- **Clip to Layer Below** (Ctrl+Alt+G): a photo inside words or a shape, or an adjustment for one layer only
- **Only the picture** (F) hides the panels, and holding \ shows how the picture was when you opened it
- **Snapping and align buttons**: layers fall into line with the picture and with each other, or go to an edge or the middle with one click
- **Tools**: Move, Marquee, Lasso, Magic Wand, Crop, Eyedropper, Brush, Clone Stamp, Healing Brush, Retouch Brush, Eraser, Gradient, Paint Bucket, Type, Shape, Hand and Zoom
- **Selections**: painting, filters and adjustments stay inside them. Add with Shift, subtract with Alt, feather, inverse, select the subject.
- **Adjust panel**: looks and adjustments as layers of their own. See every look on your own picture, pick one, and change or remove it at any time, even after saving a project
- **Light and Color** (Ctrl+Shift+A): brightness, contrast, warmth and more for photos in one window, with ready-made looks
- **Adjustments** that show on the picture while you change them: Levels, Curves, Brightness/Contrast, Hue/Saturation, Invert, Desaturate, Posterize, Threshold, Auto Tone
- **Filters**: Gaussian Blur, Motion Blur, Unsharp Mask, Add Noise, Mosaic, Find Edges, Emboss
- Image Size, Canvas Size, rotate, flip, Remove Background
- Cut, copy and paste, also with other programs
- Undo and redo for everything, and an **Undo History** (Ctrl+Alt+Z) to jump back several steps
- **Crash recovery**: unsaved work is copied every minute and offered back after a crash or power cut
- **AI Assistant**: ask Claude or a free local model to draw or change something. Each request is one Ctrl+Z.
- **Claude desktop app**: ask Claude in its own window and watch it work in Mnemosyne
- **Generate Image** with Stable Diffusion on your own computer
- A calm, modern look with round floating panels and neutral gray around your picture. Its rules are in [DESIGN.md](DESIGN.md)
- Everything works with the keyboard too. Press F1 for a short guide and Ctrl+F1 for all shortcuts.

Pictures can be up to 100 megapixels and 16,000 pixels on a side. Bigger photos open at a smaller size, and your original file is left alone.

## Installing on Windows

1. On this GitHub page, open **Releases** (right-hand side) and download `Mnemosyne-Setup-<version>.exe`.
   (No release yet? Open the **Actions** tab, click the latest **Build Windows installer** run, and download **Mnemosyne-installer** at the bottom. It's a zip with the setup file inside.)
2. Double-click it. Windows may say *"Windows protected your PC"* because the file isn't signed with a paid certificate: click **More info**, then **Run anyway**.
3. Click **Install**. Mnemosyne appears in the Start menu and on the desktop, for you only. No administrator needed.

You don't have to install it: click **Cancel** and use Mnemosyne straight from the setup file.

To remove it: Windows **Settings > Apps > Installed apps > Mnemosyne > Uninstall**. Your pictures, projects and settings stay.

**Coming from version 1?** Your settings, saved key and recent files are taken over the first time you start version 2. Version 1 is a separate program and keeps working; uninstall it when you no longer want it.

## Running it from the code

1. Install the free **.NET 11 SDK** (Windows, x64) from https://dotnet.microsoft.com/download/dotnet/11.0.
2. Download this code (green **Code** button > **Download ZIP**) and unzip it.
3. Double-click **Open Mnemosyne.cmd**. The first time it builds the program, which takes about a minute and needs the internet once.
4. In Mnemosyne, choose **Help > Add to Start Menu and Desktop** to open it like any other program.

After changing the code or downloading a newer version, run `scripts\build.ps1` (right-click > **Run with PowerShell**) with Mnemosyne closed. `scripts\build.ps1 -Setup` makes the setup file in the `dist` folder.

## Setting up the AI Assistant

Open **AI > AI Settings** (or the gear on the AI Assistant panel).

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
1. In AI Settings, click **Add to Claude app** and confirm.
2. Restart the Claude app. Ask it, for example, *"In Mnemosyne, draw a lighthouse at night"*, and watch Mnemosyne.
3. If Mnemosyne is closed, the Claude app opens it for you. Each thing Claude does is one Ctrl+Z in Mnemosyne.
(**Copy setup** copies the settings instead, for pasting into Claude's Settings > Developer > Edit Config. If you set this up in version 1, click **Add to Claude app** once more, so the Claude app opens version 2.)

**Image generation** (free, runs on your PC, needs a decent graphics card)
1. Install [Stable Diffusion WebUI Forge](https://github.com/lllyasviel/stable-diffusion-webui-forge) (or AUTOMATIC1111) and start it with the `--api` option.
2. In AI Settings, check the server address (usually `http://127.0.0.1:7860`) and click **Test**.
3. Use **AI > Generate Image...**, or ask the AI Assistant for a realistic picture.

## Where things are kept

Settings, the encrypted key and recovery copies are in `%APPDATA%\Mnemosyne` (Help > Open Settings Folder). Version 2 writes `settings-v2.json` and only reads the older `settings.json`.

## How the code is organized

The key idea: every action is a **command** with a name, a description and settings. Menus, buttons, the AI Assistant and the Claude app all run the same commands, so every new feature is available to the AI too.

- `src/Mnemosyne.Core` is the engine, with no windows in it
  - `Resources/commands.json` lists all commands and their settings; `Commands.cs` carries them out
  - `ImageDocument.cs`, `Layer.cs`, `Raster.cs`, `Selection.cs`: the picture, its layers, their pixels, the selection
  - `Editor.cs`, `History.cs`: changing the picture and undoing it; `StrokeSession.cs`: brush strokes
  - `Adjust.cs`, `Filters.cs`, `TextRenderer.cs`: the pixel work
  - `ImageFiles.cs`, `ProjectFile.cs`: reading and writing files
  - `Services/`: settings, crash recovery, Claude and local models, Stable Diffusion, and the link to the Claude app
- `src/Mnemosyne.App` is the program you see
  - `Program.cs` starts it; `MainWindow*.cs` is the window with its menus and files; `Panels.cs` the panels on the right
  - `CanvasView.cs` shows the picture; `Tools.cs`, `ToolOptions.cs` and `TypeTool.cs` are the tools
  - `Dialogs.cs`, `Graphs.cs`, `AiSettings.cs`: the dialogs; `Theme.xaml`: colors and control styles
  - `Installer.cs`: the setup file, Start menu icons and uninstalling
- `tests/Mnemosyne.Tests` checks the engine, including 90 scenes that must look the same as in version 1.1
- `tests/Mnemosyne.UiTests` uses the real program like a person would; `tests/Mnemosyne.TestHands` gives it the pretend mouse, keyboard and clipboard
- `scripts/`: `build.ps1`, `test.ps1`, `backup.ps1`, which puts a zip of the code in a `backups` folder on your computer, and `open-old-version.ps1`, which opens version 1.1.0 from there

Libraries: [SkiaSharp](https://github.com/mono/SkiaSharp) for drawing, HarfBuzz for text, and Microsoft's ProtectedData for the key. Exact versions are in the `packages.lock.json` files; they are downloaded into this folder only.

## Tests

`scripts\test.ps1` runs the quick tests in a few seconds. `scripts\test.ps1 -Window` also opens the real program and uses it like a person would, which takes about two minutes. That happens on a hidden desktop with a mouse, keyboard and clipboard of its own, so you can go on using the computer. The tests use temporary folders and made-up keys, never your own settings, and talk to a stand-in for Claude on your computer, so they cost nothing.

GitHub runs the quick tests before it builds a setup file, and scans every upload for keys and passwords.

## Roadmap

| Version | What it adds |
|---|---|
| 0.1 to 0.9 | Foundation, AI, editing tools, selections and filters, text and projects, Claude app link, installer |
| 1.0, 1.1 | First public release; Levels and Curves |
| **2.0** | **Rebuilt as a native Windows program: faster, safer, Clone Stamp, live previews** |
| 2.x (next) | Adjustment layers |

## Licence

Mnemosyne is free and open source under the [MIT licence](LICENSE): anyone may use, change and share it, as long as the licence text stays with it. The libraries inside are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

# Mnemosyne 1.1

A free, AI-first image editor for Windows. Do anything by hand, or just ask.

## New in 1.1

- **Levels** (Ctrl+L): fix a flat, hazy, dark or washed-out photo by setting where black, white and the midtones sit, with a graph of the picture's brightness to steer by.
- **Curves** (Ctrl+M): click the line, drag up to brighten or down to darken. An S-shape adds contrast.
- Both work on all colors or on red, green or blue alone, show the result live, and can be used by the AI ("fix the haze", "add contrast").
- **Much faster on big photos.** Brush strokes and edits inside a selection now only work through the part of the picture they change. On a 24-megapixel photo a brush stroke is about 9 times faster, and a blur inside a small selection takes a twentieth of a second instead of three and a half seconds.
- Find Edges, Emboss and Motion Blur are 4 to 6 times faster on the whole picture.
- All the fixes made since 1.0 (see CHANGELOG.md): AI chats no longer fail with "error 413" after a few requests, project files up to 500 MB, safer crash recovery, and more.

## Install

1. Download `Mnemosyne-Setup-1.1.0.exe` below and double-click it.
2. Windows may say "Windows protected your PC", because the installer isn't signed with a paid certificate yet. Click **More info**, then **Run anyway**.
3. Pick where to install it. Mnemosyne gets a Start menu entry and a desktop shortcut, and `.mnem` project files open in it with a double-click.

Your images and settings stay on your computer. Nothing is sent anywhere unless you use an online AI (Claude), and then only what you ask it to work on.

## What it can do

**Editing**
- Open PNG, JPG, WebP, GIF and BMP pictures (or drag them onto the window). Save as PNG, JPG or WebP, or as a **Mnemosyne project (.mnem)** that keeps layers and editable text.
- Layers with 16 blend modes, opacity, duplicate, merge and flatten.
- Brush, Eraser, Eyedropper, Move, Crop, Gradient, Paint Bucket, Type and Shape tools.
- Selections: Marquee, Lasso, Magic Wand, Select Subject, Feather, Inverse. Painting, filters and adjustments stay inside the selection.
- Adjustments with live preview: Levels, Curves, Brightness/Contrast, Hue/Saturation, Invert, Desaturate, Posterize, Threshold, Auto Tone.
- Filters: Gaussian Blur, Motion Blur, Unsharp Mask, Add Noise, Mosaic, Find Edges, Emboss.
- Image Size, Canvas Size, rotate and flip. Cut, copy and paste, also with other programs.

**AI**
- The **AI Assistant** panel: ask in plain words, e.g. "draw a cozy cabin in the snow", "make the photo warmer" or "blur only the background". It can use every tool in Mnemosyne, looks at the result, and fixes its own mistakes.
- Works with **Claude** (add an API key in AI > AI Settings) or a **free local model** on your own computer (Ollama or LM Studio).
- The **Claude desktop app** can drive Mnemosyne too: one click in AI Settings connects them.
- **Remove Background**, **Select Subject** and **Auto Tone** in one click, and **Generate Image** with Stable Diffusion running on your own computer (optional).
- Everything the AI draws goes on its own layer, and one Ctrl+Z undoes a whole AI request.

**Safety nets**
- Undo for everything, plus **Undo History** (Ctrl+Alt+Z) to jump back several steps at once.
- **Crash recovery**: unsaved work is copied every minute. If Mnemosyne closes unexpectedly, it offers to bring the work back.
- If the window ever crashes or freezes, Mnemosyne offers to reload it.
- Open Recent, remembered window position, and **Preferences** (Ctrl+,) for undo and recovery settings.
- Help > Getting Started (F1) and Help > Keyboard Shortcuts (Ctrl+F1).

## Good to know

- Images can be up to 100 megapixels (for example 12,000 × 8,000). Bigger photos open at a smaller size, and the original file is never changed.
- Photoshop (.psd) files, layer masks, the clone stamp and the healing brush are not in yet. They are next on the list.
- Using Claude costs a little per request on your Anthropic account. Local models are free but need a reasonably strong computer.

## Licence

Mnemosyne is free and open source under the MIT licence. Anyone may use, change and share it. See Help > View Licence.

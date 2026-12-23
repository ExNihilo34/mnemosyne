# Mnemosyne 2

A free image editor for Windows. Do anything by hand, or just ask the AI.

## New in version 2

Mnemosyne was rebuilt from the ground up. Version 1 was a web page inside a hidden browser; version 2 is a real Windows program. It does everything version 1 did, opens your projects, and keeps your settings and saved Claude key.

**Easier**

- **Light and Color** (Ctrl+Shift+A): brightness, contrast, warmth and more in one window, with ready-made looks for photos.
- **See it before you apply it.** Every adjustment and filter shows its result on the picture while you change it.
- **Free Transform** (Ctrl+T) and a **Crop** frame you can grab: resize, turn, stretch, mirror and straighten with the mouse.
- Drag layers to reorder them, right-click for a menu, and pick fonts by how they look.

**New things you can do**

- **Healing Brush** (J): paint over a spot, a wire or a small object and it disappears.
- **Outline and Shadow**: give words, shapes and cut-out pictures an outline, a shadow or a glow. Words stay editable.
- **Layer masks**: hide parts of a layer without erasing them, and bring them back any time.
- **Photoshop files** (.psd, .psb) open with their layers, masks and blend modes.
- **Clone Stamp** (S): Alt+click a spot, then paint a copy of it somewhere else.

**Faster and safer**

- It opens in under a second. On a 24-megapixel photo, Gaussian Blur, Levels, Hue/Saturation and Find Edges finish 5 to 9 times sooner than in version 1, and the window doesn't freeze while they work.
- Saving can't damage the file you had. Unsaved work comes back after a crash, and saving a PNG copy can't lose your layers without a question.
- When a file is missing, damaged or in use, Mnemosyne says what is wrong and what to do.

The full list is in CHANGELOG.md.

## Install

1. Download the `Mnemosyne-Setup` file below and double-click it.
2. Windows may say "Windows protected your PC", because the file isn't signed with a paid certificate yet. Click **More info**, then **Run anyway**.
3. Click **Install**. Mnemosyne gets a Start menu entry and a desktop shortcut, and `.mnem` project files open in it with a double-click.

It needs Windows 10 or 11 (64-bit) and nothing else. Your images and settings stay on your computer. Nothing is sent anywhere unless you use an online AI (Claude), and then only what you ask it to work on.

**Coming from version 1?** Version 2 is a separate program, so both can stay installed. Your projects and settings are picked up by themselves, and version 1's own settings file is not changed. When you no longer want version 1, remove it in Windows Settings > Apps.

## Good to know

- Images can be up to 100 megapixels (for example 12,000 × 8,000). Bigger photos open at a smaller size, and the original file is never changed.
- From Photoshop files, adjustment layers, layer effects and editable text are not taken over yet. Mnemosyne tells you when a file has some. It opens these files but saves its own kind (.mnem) or a picture.
- Using Claude costs a little per request on your Anthropic account. Local models are free but need a reasonably strong computer.

## Licence

Mnemosyne is free and open source under the MIT licence. Anyone may use, change and share it.

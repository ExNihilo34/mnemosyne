# Mnemosyne 2

A free image editor for Windows. Do anything by hand, or just ask the AI.

## New in 2.0

Mnemosyne was rebuilt from the ground up. Version 1 was a web page inside a hidden browser; version 2 is a real Windows program. It does everything version 1 did, opens your projects, and keeps your settings and saved Claude key.

- **Much faster.** It opens in under a second. On a 24-megapixel photo, Gaussian Blur, Levels, Hue/Saturation and Find Edges finish 5 to 9 times sooner, and the window never freezes while they work.
- **Clone Stamp** (S): Alt+click a spot, then paint a copy of it over something you want gone.
- **See it before you apply it.** Every adjustment and filter shows its result on the picture while you change it, in a window beside the picture.
- **Safer.** Saving can't damage the file you had, and work kept after a crash can't be overwritten. File > Restore Unsaved Work brings it back at any time.
- **Clearer messages.** When a file is missing, damaged or in use, Mnemosyne says what is wrong and what to do.
- Phone photos open the right way up.

The full list is in CHANGELOG.md.

## Install

1. Download the `Mnemosyne-Setup` file below and double-click it.
2. Windows may say "Windows protected your PC", because the file isn't signed with a paid certificate yet. Click **More info**, then **Run anyway**.
3. Click **Install**. Mnemosyne gets a Start menu entry and a desktop shortcut, and `.mnem` project files open in it with a double-click.

It needs Windows 10 or 11 (64-bit) and nothing else. Your images and settings stay on your computer. Nothing is sent anywhere unless you use an online AI (Claude), and then only what you ask it to work on.

**Coming from version 1?** Version 2 is a separate program, so both can stay installed. Your projects and settings are picked up by themselves, and version 1's own settings file is not changed. When you no longer want version 1, remove it in Windows Settings > Apps.

## Good to know

- Images can be up to 100 megapixels (for example 12,000 × 8,000). Bigger photos open at a smaller size, and the original file is never changed.
- Photoshop (.psd) files, layer masks and the healing brush are not in yet.
- Using Claude costs a little per request on your Anthropic account. Local models are free but need a reasonably strong computer.

## Licence

Mnemosyne is free and open source under the MIT licence. Anyone may use, change and share it.

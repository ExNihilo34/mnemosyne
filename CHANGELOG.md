# Changelog

All notable changes to Mnemosyne. Versions follow MAJOR.MINOR.FIX. Full details of each release are in [RELEASE_NOTES.md](RELEASE_NOTES.md).

## 1.1.0 (2026-12-20)
- New: **Levels** (Image > Adjustments > Levels, Ctrl+L). Set the black point, the white point and the midtones while watching a graph of the picture's brightness. The best first fix for a flat, hazy, dark or washed-out photo.
- New: **Curves** (Image > Adjustments > Curves, Ctrl+M). Click the line to add a point and drag it up to brighten or down to darken that part of the brightness range. The curve is smooth and never overshoots.
- Levels and Curves can work on all colors or on red, green or blue alone (to fix a color tint), have a live preview, stay inside the selection, and are available to the AI Assistant and the Claude app as `adjust_levels` and `adjust_curves`.
- Much faster on big photos. Mnemosyne used to copy the whole layer before and after every edit; now it only looks at the part an edit can change (the brush stroke's own area, or the selected area). Measured on a 24-megapixel photo: a brush stroke takes 14 ms instead of 131 ms, a fill in a small selection 9 ms instead of 157 ms, a Hue/Saturation change in a small selection 19 ms instead of 1.2 seconds, and a Gaussian Blur in a small selection 0.05 seconds instead of 3.6 seconds.
- Faster filters on the whole picture too: Find Edges and Emboss are about 4 times faster, Motion Blur about 6 times, Brightness/Contrast and Invert almost twice.
- `scripts/install-local.ps1` adds a desktop and Start menu shortcut that runs Mnemosyne straight from a downloaded copy of the code.
- `npm run backup` now also works from a Git Bash terminal on Windows (it picked up the wrong `tar` program there and failed).
- The crash-recovery test now also passes on Windows (it restarted Mnemosyne before Windows had finished closing the crashed one).
- The secret scan now also checks the whole history once a week, and the README describes it correctly: it flags keys after an upload so they can be removed and changed; it does not block uploads.
- The automatic checks use the current versions of GitHub's actions (the old ones were being retired), and the installer build only gets permission to change the repository in the final step that publishes a release.
- SECURITY.md now says plainly that pictures of your image are sent to Anthropic when you use Claude (the AI Assistant or the Claude desktop app), and what stays on your computer. It also explains how to ask for a private contact if the "Report a vulnerability" button isn't shown.
- `.mnem` project files now show the Mnemosyne icon in Windows File Explorer (the installer registered a PNG, which Windows can't use as a file icon).
- `npm run backup` now leaves out private files that `.gitignore` blocks (such as `.env` files, keys and certificates), so they can't end up in a backup zip that gets uploaded. Backups now also include CHANGELOG.md, SECURITY.md and VERSION. The backup now needs Git installed (on Windows, Git for Windows; GitHub Desktop alone isn't enough).
- The AI Assistant's Stop button now also stops a picture that Generate Image is still making, and image generation gives up with a clear message after 10 minutes if the Stable Diffusion server stops answering. The Test button in AI Settings also says plainly when the server doesn't answer.
- The Claude desktop app no longer opens Mnemosyne every time the Claude app starts. After the first use, Mnemosyne opens only when Claude actually uses one of its tools. Mnemosyne saves its list of tools for the Claude app each time the connector starts, so the list stays current after an update.
- Edit > Paste from the menu now pastes text into text boxes (the API key field, the AI chat box). Before, only Ctrl+V worked there.
- Opening a recent file that was moved or deleted now shows a short message instead of an error.
- Save (Ctrl+S) on an opened GIF or BMP picture now asks where to save instead of overwriting the original with PNG data under the old name.
- Pressing Enter in a dialog (New Image, Image Size and the other settings boxes, AI Settings) now presses OK or Save. Before, it pressed Cancel, so a Claude API key pasted in AI Settings was silently thrown away.
- `npm test` now uses its own temporary settings folder. Before, running the tests on a PC where Mnemosyne is set up deleted the saved Claude API key and reset the AI settings.
- The AI Assistant now sends Claude its pictures of your image as JPEG instead of PNG, which makes them many times smaller (see-through parts show as a grey and white checkerboard in these pictures, as they do on screen, so Claude can still check a cut-out made with Remove Background). Before, a chat about a photo got too big to send after a few requests, and every later request failed with "Claude error 413". If a chat still grows too big, Mnemosyne now says to start a new chat. Requests also ask Claude to cache the chat, so follow-up requests cost less.
- Project files (.mnem) can now be up to 500 MB. Before, a layered project over 200 MB (for example a big photo with a few layers) saved without a warning but then refused to open. Saving a project that would be over 500 MB now stops with a clear message instead of writing a file Mnemosyne can't open again.
- If part of Mnemosyne stops working and you choose "Close Mnemosyne", the copy of your unsaved work is now kept, and the next start offers it back as the message promises. Before, closing this way deleted the copy. Saving work you brought back from a copy now deletes that copy, so work that was already saved is not offered back later.

## 1.0.0 (2026-12-02)
- First public release, MIT licence
- Added an automatic secret scan (gitleaks) on every push and pull request
- Added SECURITY.md, CHANGELOG.md and VERSION
- .gitignore now blocks env files, keys and certificates

## 0.1.0 to 0.9.0
- Foundation, AI canvas, AI editing, selections and filters, text and shapes, Claude app connector and smart tools, Windows installer, polish, stability. See the Roadmap in the README.

# Changelog

All notable changes to Mnemosyne. Versions follow MAJOR.MINOR.FIX. Full details of each release are in [RELEASE_NOTES.md](RELEASE_NOTES.md).

## 4.14.0 (2026-12-24)
- **Getting Started** (F1) is now a page of cards for what people want to do: make a photo better, remove something, cut something out, share it.
- As long as no AI is set up, the Adjust panel with its looks comes first instead of an empty AI panel. When you set up an AI, its panel opens.
- The start screen points new people to the short guide (F1).
- The AI Assistant knows where your guide lines are.
- Fixed: Esc now gives up a guide line while you pull it out of a ruler.
- New tests go from a new picture to a finished file with the keyboard alone, and check that everything Tab reaches has a name for screen readers.

## 4.13.0 (2026-12-24)
- **Selection Edge** (Ctrl+Alt+R, or Edge on the small bar): make what you selected bigger, smaller, smoother or softer. The outline on the picture follows the sliders.
- **Select what is on a layer**: Ctrl+click its little picture in the Layers panel, for example to get the shape of words. With Shift it is added, with Alt taken away.

## 4.12.0 (2026-12-24)
- **Rulers** (Ctrl+R) along the top and the left of the picture. They count in image pixels and show where the mouse is.
- **Guide lines**: drag one out of a ruler onto the picture. Whatever you move snaps to it with its edges and its middle. The Move tool takes a guide to another place; drag it off the picture and it is gone.
- View > Guides puts one at an exact place, adds two through the middle, or clears them all. The AI can do it too.
- Guides are saved in projects and in Photoshop files, and read from them. They are never part of an exported picture.

## 4.11.0 (2026-12-24)
- **Remove** (Shift+Delete): select a person, a sign or a stain, and it disappears. The place is filled with what is around it.
- The filling is much better in big areas, also for the Healing Brush: a horizon or a coast line goes on behind the thing you remove. In four test pictures where the right answer is known, less than half as many pixels are clearly wrong as before. Things that exist only once in a picture, such as half a face, can't be made up this way.
- **A small bar for what is selected**: Remove, To new layer, Invert and Deselect, right where you work. It makes room while you draw, and View > Selection Bar turns it off and on.

## 4.10.0 (2026-12-24)
- **Save as a Photoshop file**: Save As can write .psd files with your layers, masks, blend modes, opacity and clipped layers. Words, outlines and shadows, and adjustment layers look the same there but become part of the picture; Mnemosyne says so and offers to save a project too.
- Mnemosyne never writes over a Photoshop file that another program made, because it can hold things Mnemosyne doesn't know.
- **A small card after saving or exporting** offers the next step: "Show in folder" after an export, or "Save a project too" when layers would be lost. It goes away by itself or when you go on working.

## 4.9.0 (2026-12-24)
- **Clip to Layer Below** (Ctrl+Alt+G): a layer shows only where the layer below it is, such as a photo inside words, or a texture on one object. An adjustment layer that is clipped changes only that one layer. In the Layers panel, clipped layers stand a little to the right with an arrow.
- Clipped layers from Photoshop files stay clipped layers now. Before, they got a mask instead.
- Projects with clipped layers need Mnemosyne 4.9.0 or newer. An older version says so when you open one there.

## 4.8.0 (2026-12-24)
- **Bigger text and buttons**: choose one of four sizes in Edit > Preferences. It changes at once, in every window and menu. The picture itself stays exactly as sharp as before, and in a small window everything grows only as far as it fits.

## 4.7.0 (2026-12-24)
- **Retouch Brush** (O): paint over a part of a photo to make only that part lighter, darker, more or less colorful, softer or sharper. It does what Dodge, Burn, Sponge, Blur and Sharpen do in Photoshop, in one tool. The AI Assistant can use it too.

## 4.6.0 (2026-12-24)
- **Search** (Ctrl+F, or the button at the top right): type what you want to do and press Enter. It finds every command and tool, also by other words ("cut out", "black and white", "jpg") and with a typing mistake. Commands that can't be used yet say what is missing, and anything else can be handed to the AI Assistant.

## 4.5.0 (2026-12-24)
- **Light colors**: Edit > Preferences > Colors now has "Day" beside "Night", and "The same as Windows". Mnemosyne offers to start again so you see them right away. Night stays what you get if you change nothing.
- Every word in both looks has the contrast that WCAG asks for, and a test checks it.

## 4.4.0 (2026-12-24)
- **Only the picture** (F, or View > Only the Picture): the panels go away and the picture gets the whole window. Tools and keys keep working, and messages show over the picture for a moment. F or Esc brings everything back.
- **Compare with the original**: hold down \ or the new button beside the zoom to see the picture as it was when you opened it.

## 4.3.0 (2026-12-24)
- **Export** (File > Export, Ctrl+Shift+E): makes a JPEG, PNG or WebP copy to share. The window shows the finished file as others will see it, with its real size in KB or MB, while you choose the quality and the size in pixels. Each kind says what it is good for.
- See-through pictures can get white or black behind them, or stay see-through.
- Exporting never touches your own work: the project keeps its layers, its name and its "Not saved". Export refuses to write over the picture you are working on.
- Mnemosyne remembers the kind and quality you used last.

## 4.2.0 (2026-12-24)
- **Layers snap into line** while you move them, with the edges and the middle of the picture and with other layers. A pink line shows what they line up with. Hold Ctrl to move freely, or untick Snap in the bar at the top. Free Transform does the same.
- **Six align buttons** in the bar of the Move tool put a layer at an edge or in the middle, in one step. The AI Assistant can do it too.
- **Pick by clicking**: tick it to take the layer you click on in the picture, without looking for it in the list.
- In a small window every tool can be reached again: the tools stand in two columns, and options that have no room drop their sliders but keep their boxes. In 4.0.0 and 4.1.0 the last five tools were hidden in a window lower than about 750 pixels.
- See-through pictures have a checkerboard behind them on the start screen, so dark words on them can be read.

## 4.1.0 (2026-12-24)
- **Your projects show their picture** on the start screen, as photos already did. Each card also says when the file was last changed, and files that are not there any more are dimmed.
- After a crash, the offer to restore your work shows a picture of it.
- Outlines and shadows stay in sight while you use Free Transform, move a selected part, or try a filter. Before, they went away until you were done.
- Files: projects now start with a small picture. Older versions skip it and open them as before.

## 4.0.0 (2026-12-24)
The part that puts your layers together was rebuilt, and color changes no longer have to be final.
- **Adjust panel**, next to the AI Assistant: seven looks shown on your own picture, and nine adjustments (Light and Color, Levels, Curves, Brightness/Contrast, Hue/Saturation, Black and White, Invert, Posterize, Threshold).
- **Adjustment layers**: each one becomes a layer that changes the colors below it and leaves your picture alone. Click it to get its sliders back, hide it to compare, delete it to be rid of it. With something selected it only works there, and you can paint on its mask.
- The picture follows the sliders at once. However long you drag, it is one step in Undo.
- **More room**: the two color squares moved to the foot of the tool bar, so the layers and sliders are taller, most of all on a laptop.
- The AI Assistant and the Claude app can add and change adjustment layers too.
- Rebuilt inside: the window, saved files, thumbnails and the AI now draw layers with one and the same code. Before there were two, which had to be kept the same by hand.
- The adjustments in the Image menu still change the layer itself, as before.
- Files: projects without adjustment layers can still be opened by older versions. A project with them needs 4.0.0; an older version says so and leaves the file alone.
- Changed: the color code is no longer written next to the color squares. Hold the mouse over a square to see it, or click it.

## 3.0.0 (2026-12-23)
A new look, called "Night", taken from the app icon. Everything works as before and your files and settings stay the same.
- **One title bar** instead of two rows: the menus, the name of your picture, "Not saved" while it has unsaved changes, and the window buttons. You can still drag the window by it and double-click it.
- **Floating panels** with round corners on a darker window, so the picture stands out. The area around the picture is now pure gray, because a tint there changes how you see the colors of a photo.
- **New start screen** with large buttons, and your recent files as cards that show the photo itself.
- **New icons** for every tool, drawn in one style and sorted in groups. The bar above the picture shows the tool you are using.
- **AI Assistant** in the coral and violet of the icon, with one box for your words and the Send button. When it is ready, it offers four ideas; a click only fills in the box.
- Every window, menu, list, slider and message redrawn to match, with a calm fade that stays off when Windows is set to show no animations.
- A small light at the bottom left shows ready (green), busy (gold) or a problem (red).
- Words are easy to read everywhere: a new automatic test measures the contrast of the colors (4.5 to 1 or better).
- Fixed: the dashed frame around words you type now grows with them, and the last step in the Undo History is no longer cut off.
- The rules for the look are written down in [DESIGN.md](DESIGN.md), so every later version builds on them.

## 2.13.0 (2026-12-23)
- Clearer messages: when a file is damaged, or no image generator is running, Mnemosyne says what you can do. Before, a missing image generator was reported as if the program itself had failed.

## 2.12.0 (2026-12-23)
- Double-click a slider to put it back: every slider in the adjustment and filter windows, layer opacity, brush opacity, and the size and angle of Free Transform and Crop.
- The active layer always comes fully into view in the Layers panel, however many layers there are.
- Checked with robots that clicked, dragged, typed and used menus at random in the real window, about 1,500 times: no errors.

## 2.11.0 (2026-12-23)
- New: Layer > Outline and Shadow, also as a button in the Type tool. Give words, shapes or cut-out pictures an outline, a shadow or a glow, with a live preview. It follows every later change: edit the words and the outline goes along.
- A small "fx" in the Layers panel shows which layers have one. Click it to change it.
- The AI Assistant and the Claude app can use outlines and shadows too.

## 2.10.0 (2026-12-23)
- Safer saving: a project stays a project when you save a PNG or JPEG copy of it. Before, the window silently went on in the copy, and the next Ctrl+S saved only the flat picture.
- When only a flat picture was saved, closing asks about exactly that: keep only the picture, or save the project with its layers too.

## 2.9.0 (2026-12-23)
- The font list shows every font in its own look.
- Sliders that go both ways, such as Brightness, are filled from 0 in the middle, so you see at a glance what was changed and in which direction.
- Fixed: dragging a selected part completely out of the picture on the right could fail halfway and leave a hole.
- Fixed: a brush stroke to a point extremely far away, for example after a wrong number from an AI, froze the program.
- Safer: if a step made of several changes breaks halfway, everything it did is taken back.
- New test: hundreds of random commands with odd settings on every test run. It found the two bugs above; after the fixes, 13,500 random commands ran without a problem.

## 2.8.0 (2026-12-23)
- **Opens Photoshop files** (.psd and the large .psb) with their layers: names, opacity, blend modes, masks, groups that are hidden or faded, and layers clipped to the one below (as masks). RGB, grayscale, CMYK, Lab and indexed colors, with 8, 16 or 32 bits per color. No Photoshop needed, and nothing is uploaded.
- What Mnemosyne has no match for, such as adjustment layers and layer effects, is named in the status line, and a hidden top layer shows how the picture looked in Photoshop. Words come as pictures, not as editable text.
- Your Photoshop file is never changed: Save asks for a new place and suggests a Mnemosyne project.
- **File > Place as Layer** adds a picture from a file on top of the open one. Until now this only worked by dropping it on the window. A Photoshop file is added as one layer.

## 2.7.0 (2026-12-23)
- **Healing Brush** (J): paint over a spot, a wire or a small object and it disappears. Mnemosyne fills the place with matching texture from around it and evens out the light, so no edge is left. Works offline and takes about a second, even in a big photo.
- The AI Assistant and the Claude app use it for requests like "remove the sign".

## 2.6.0 (2026-12-23)
- **Layer masks**: hide parts of a layer without erasing them. Click the mask button in the Layers panel and paint: black hides, white brings back. Select something first and only that part stays visible. Shift+click the mask to turn it off for a moment.
- The colors switch to black and white while you work on a mask, and your own colors come back afterwards.
- **Remove Background** can now hide the background with a mask, so you can bring parts back with the brush.
- Masks move, turn and resize along with their layer, and are saved in .mnem projects. (Version 1 can still open such a project, but shows the whole layer.)
- The AI Assistant and the Claude app can add, turn off, invert and remove masks.

## 2.5.0 (2026-12-23)
- **Light and Color** (Image menu, Ctrl+Shift+A): one window with what a photo needs most: brightness, contrast, bright parts, dark parts, warmth, tint and vividness. Making a photo brighter doesn't burn out the bright parts.
- **Ready-made looks** in that window: Brighter, Vivid, Warm evening, Cool morning, Soft and faded, Dark and moody, Black and white. A look only sets the sliders, so you can fine-tune it.
- The AI Assistant and the Claude app use it for requests like "make the photo warmer".
- The line at the bottom now says what was done ("Done: Gaussian Blur") instead of still showing an older message.

## 2.4.0 (2026-12-23)
- **Better Crop tool**: the frame stays until you press Enter, and you can drag its corners and sides, move it with the mouse or the arrow keys, and turn it. Before, every correction meant starting over.
- **Fixed shapes** for cropping: square, 4:3, 3:2, 16:9, upright and phone shapes, or the shape of the picture itself.
- **Straighten**: a tilted photo gets straight with a slider or by dragging the round handle. The frame never reaches past the picture, so there are no empty corners.
- The AI Assistant and the Claude app can straighten pictures too.

## 2.3.0 (2026-12-23)
- **Free Transform** (Ctrl+T, or the button of the Move tool): resize, turn, stretch, mirror and move what is on a layer, or only the selected part. Drag the corners and sides, the round handle to turn, or type exact numbers. You see the result while you drag, and it is one step in Undo. Before, there was no way to change the size of something you had pasted.
- Words that only get bigger or smaller stay editable.
- The AI Assistant and the Claude app can use it too ("make the logo half as big and turn it a little").
- A pasted picture that is bigger than your image is made smaller to fit, instead of losing its edges.

## 2.2.0 (2026-12-23)
- Drag a layer up or down in the Layers panel to change what is in front. A blue line shows where it will go, Esc gives up, and it is one step in Undo.
- Right-click a layer, or the picture, for a menu with what you can do there.
- Zoom buttons at the bottom right: smaller, actual size (click the percentage), bigger, and show the whole picture.
- Drag the line between Layers and AI Assistant to give one of them more room. Mnemosyne remembers it. Layers also starts out a little taller.
- The small pictures in the Layers panel show see-through parts as a checkerboard instead of white.

## 2.1.0 (2026-12-23)
- Painting with the Brush while a text layer is active now goes on a new layer right above it, so the words stay editable. Before, they silently turned into ordinary pixels.
- When an edit has to turn words into pixels (Invert, Gaussian Blur and the like, on a text layer), Mnemosyne now says so and how to get them back.
- Closing Mnemosyne during a slow task no longer asks you to try again later: it finishes the task and then closes by itself, after asking about unsaved work.
- When Windows shuts down during a slow task, Mnemosyne waits for it (up to 3 seconds) and still keeps a copy of your unsaved work, including words you were just typing.
- The tests that use the real window now run on a hidden desktop with a mouse, keyboard and clipboard of their own, so they no longer get in the way. New ones: dropping files, closing in the middle of a task, Windows shutting down, and being killed while saving.

## 2.0.0 (2026-12-23)
Mnemosyne was rebuilt from the ground up as a native Windows program. It used to be a web page inside a hidden copy of the Chrome browser (Electron); now it is a normal Windows program (C#, .NET 11, WPF, with the Skia drawing library). Everything it could do is still there, and your projects, settings, recent files and saved Claude key carry over by themselves.

**New**
- Clone Stamp tool (S): Alt+click a spot, then paint a copy of it somewhere else.
- Every adjustment and filter shows its result on the picture while you change it, with a check box to compare with the original.
- Adjustment windows open beside the picture instead of on top of it.
- Layers can be brought to the front or sent to the back in one step (Ctrl+Shift+] and Ctrl+Shift+[).
- Opening a second file from File Explorer uses the window that is already open.
- Help > Add to Start Menu and Desktop, for copies that were not installed with the setup file.
- On a very wide window the AI Assistant gets a column of its own.

**Better**
- Much faster on big photos: edits use every processor core, and slow ones run in the background, so the window keeps answering. A bar says what is happening.
- Crash recovery is safer: work kept after a crash is set aside under its own name, so starting something new can never overwrite it. File > Restore Unsaved Work brings it back at any time.
- Saving writes a new file first and then swaps it in, so a full disk or a power cut can't damage the file you had.
- Messages about files say what is wrong and what to do: missing, in use by another program, not allowed, disk full, damaged.
- Turned phone photos (EXIF) open the right way up.
- The API key is stored with Windows' own protection, as before, in a new settings file. The file from version 1 is only read, never changed, so version 1 still works next to version 2.
- The setup file is a single file and needs no administrator.

**Changed or removed**
- The "Developer Tools" and "Reload" menu items are gone: they belonged to the browser inside version 1.
- "Mnemosyne stopped responding, reload?" is gone for the same reason. If something goes wrong inside version 2, it says so, keeps your picture open and offers to save.
- Version 1 made by the old installer is a separate program. You can remove it in Windows Settings > Apps when you no longer want it.
- Building it needs the free .NET 11 SDK instead of Node.js. The backups folder is no longer uploaded to GitHub.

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

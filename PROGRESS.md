# Mnemosyne progress notes

If you lose context or restart: read this file, check the clock, and continue from "Status".

## Status

Work of December 24, 2026.

- Current version: 4.14.0
- Last stable version before this work: 3.0.0
- Accepted runs in this work: see "Runs of December 24"
- How each version is delivered: a separate folder in `releases`, so the copy in `app` stays as it is until its owner switches
- **Standing rule for every version:** the look and the ease of use must be clearly better than in the version before. How: [DESIGN.md](DESIGN.md)

### Runs of December 24

| Run | Version | What | Tests |
| --- | --- | --- | --- |
| 1 | 4.0.0 | One compositor for screen, files, thumbnails and AI; adjustment layers; Adjust panel with live looks; color squares in the tool bar | 382 unit tests. 49 of 50 window tests at laptop size (Adjust, setup file and start screen groups with the packaged program, the others with the build just before it) and 49 of 50 at 3440 wide with the packaged program. 1 skipped, needs a real version 1 profile. The speed test ran out of time beside 10 others and passed alone; it now always runs alone |
| 2 | 4.1.0 | Start screen shows a picture of every project, when it was last used and whether it is gone; outlines and shadows stay in sight while a layer is resized, turned or has a live preview | 392 unit tests. Window tests with the packaged program at laptop size: all passed, 1 skipped (needs a real version 1 profile) |
| 3 | 4.2.0 | Snapping with guide lines, six align buttons, picking a layer by clicking it, tools in two columns in a low window | 406 unit tests and all window tests of the packaged app at laptop size and at 3440 x 1400 passed. One window test was corrected and repeated: it kept the wide size instead of the smallest window. One test is skipped because it needs a real version 1 profile |
| 4 | 4.3.0 | Export window: finished file and real file size on screen, quality, size in pixels, what goes behind see-through parts | 417 unit tests and all window tests of the packaged app at laptop size and at 3440 x 1400 passed. One mask test waited too long for the Save window at 3440 wide while other tests kept the computer busy, and passed when its group was repeated alone. One test is skipped because it needs a real version 1 profile |
| 5 | 4.4.0 | Only the picture (F) without panels; compare with the picture as it was when opened (hold \ or the button beside the zoom) | 417 unit tests and all window tests of the packaged app at laptop size and at 3440 x 1400 passed. One test is skipped because it needs a real version 1 profile |
| 6 | 4.5.0 | Light colors (Day) beside the dark ones, or the same as Windows | 421 unit tests and all window tests of the packaged app at laptop size and at 3440 x 1400 passed. One test was corrected and its group repeated at 3440 wide: it looked for a tab that a very wide window does not have. One test is skipped because it needs a real version 1 profile |
| 7 | 4.6.0 | Search for every command and tool by typing what you want to do | 441 unit tests and all window tests of the packaged program passed, at laptop size and 3440 x 1400 (1 skipped, needs an old installation) |
| 8 | 4.7.0 | Retouch Brush: lighten, darken, more or less color, soften, sharpen | 448 unit tests and all window tests of the packaged program passed, at laptop size and 3440 x 1400 (1 skipped). Four window tests waited too long while the PC was busy with other work and passed when repeated |
| 9 | 4.8.0 | Bigger text and buttons in four sizes; the picture stays sharp | 448 unit tests and all window tests of the packaged program pass at laptop size and at 3440 x 1400 (1 skipped: it needs a real version 1 folder) |
| 10 | 4.9.0 | Clip a layer to the layer below; also from Photoshop files | 460 unit tests and all window tests of the packaged program pass at 3440 x 1400; at laptop size two waited too long on the busy PC and passed when repeated alone (1 skipped: it needs a real version 1 folder) |
| 11 | 4.10.0 | Save as a Photoshop file with layers; a card with the next step after saving | 484 unit tests; all packaged window tests at laptop and 3440 wide size, one test in each round failed on the busy PC and passed when repeated alone; 1 skipped; files read back with psd-tools |
| 12 | 4.11.0 | Remove what is selected; better filling of big areas; a bar with the next steps for a selection | 488 unit tests and all packaged window tests at 3440 wide pass; at laptop size three waited too long on the busy PC and passed when repeated alone; 1 skipped |
| 13 | 4.12.0 | Rulers and guide lines that things snap to | 502 unit tests and all packaged window tests at 3440 wide pass; at laptop size two waited too long on the busy PC and passed when repeated alone; 1 skipped |
| 14 | 4.13.0 | Grow, shrink, smooth and soften a selection; select what is on a layer | 511 unit tests and all packaged window tests at laptop size pass; at 3440 wide one waited too long for the Windows file window on the busy PC and passed when repeated alone; 1 skipped |
| 15 | 4.14.0 | Getting Started as cards; Adjust first when no AI is set up; keyboard-only tests | 511 unit tests and all packaged window tests at laptop size pass; at 3440 wide the setup file test waited too long on the busy PC and passed when repeated alone, and one new keyboard test expected a tab that a very wide window does not have: the test was corrected and passes at both sizes; 1 skipped |

### Decisions

| Decision | Why | Source, read December 24, 2026 |
| --- | --- | --- |
| Adjustments are layers that affect everything below, with a mask where white applies and black hides | It is what people coming from Photoshop know, and it never damages the photo | Adobe, "Adjustment layers": https://www.adobe.com/products/photoshop/adjustment-layers.html |
| A docked Adjust panel instead of a window for each adjustment | Compared on the same task, "make a photo warmer, and change your mind later": a window covers the photo and is gone afterwards; the panel comes back with a click on the layer | Own comparison |
| Outlines of controls that matter have 3:1 contrast or better | Needed to see where a control is | W3C, WCAG 2.2, 1.4.11: https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast |
| Only changes that look at one pixel at a time can be adjustment layers | They look the same at every zoom, so the screen can use small copies of the layers and stays fast | Own tests |
| Kept from 3.0.0: C#, .NET 11, WPF, SkiaSharp, the list of commands, undo, file code | Reliable and well tested. A new toolkit would have cost working features and gained nothing | Own tests |
| Big holes are filled from the edge inwards with real pieces, and pieces are also compared by how much is going on around them | In four made-up scenes with a known answer, 22,818 pixels were clearly wrong instead of 50,568 | Newson and others, "Video Inpainting of Complex Scenes", 2014: https://arxiv.org/abs/1503.05528 (for comparing by texture; found with a search, summary read) |

### Speed, 3.0.0 and 4.0.0

24-megapixel picture, 3440 x 1400 window, release builds, same computer, one after the other, 2 times each, with the time for the menu and typing included. Two samples show no more than "about the same".

| | 3.0.0 | 4.0.0 |
| --- | --- | --- |
| Gaussian Blur | 2.7 and 2.6 s | 2.4 and 2.9 s |
| Levels | 2.1 and 2.0 s | 1.9 and 2.0 s |
| Find Edges | 2.7 and 3.2 s | 2.5 and 2.8 s |
| Brush stroke | 0.42 and 0.44 s | 0.48 and 0.47 s |
| Save | 3.0 and 3.0 s | 2.6 and 2.8 s |
| Change an adjustment layer, one step | not there | 1.0 and 1.1 s, of which 0.5 s is waiting for more |

### What changed on the feature checklist

Nothing was removed. Improved: Layers, live preview, thumbnails, Getting Started. Replaced: the drawing code for layers; the color panel (now in the tool bar). New: adjustment layers and the Adjust panel.

## Status before (December 23, version 3.0.0)

- Started: Tuesday, December 22, 2026, 11:49 PM Pacific
- Version: 3.0.0 (native, C#)
- Counted runs so far: 15
- **Standing rule for every version from now on:** the look and the ease of use must be clearly better than in the version before. How: [DESIGN.md](DESIGN.md)

## Backup of the old version (tested)

- `backups/Mnemosyne_v1.1.0_full-with-runtime.zip`: the whole 1.1.0 folder with its runtime. Restore test passed: 11,969 of 11,969 files came back, and the restored copy launched and drew 90 test pictures.
- `backups/Mnemosyne_v1.1.0_git-history.bundle`: the Git history. Restore test passed: it cloned at commit 82a22a6.
- There was no uncommitted work in 1.1.0.

## Plan

**Toolkit: C# on .NET 11 with WPF, plus SkiaSharp.** WPF is Windows' own native interface toolkit, with no browser inside. SkiaSharp is Skia, the same drawing engine the old version's canvas used, so blend modes and old files keep their look. It also reads and writes WebP, which Windows alone can't write.

**Parts**

- `src/Mnemosyne.Core`: the picture engine, with no interface code. Document, layers, commands, filters, selections, undo, project files, settings, AI and connector.
- `src/Mnemosyne.App`: the window, tools, panels and dialogs. The same program with `--mcp` is the bridge to the Claude desktop app.
- `tests/Mnemosyne.Tests`: unit tests, picture comparisons against 1.1.0, old-file tests and tests that drive the real program.

**Design rules**

- Every change to a picture goes through one list of named commands, shared by menus, tools, the AI Assistant and the connector.
- Slow work runs off the interface thread, so the window stays responsive.
- New settings go in a new file. The old settings file is read once and never changed.

**Biggest risks and answers**

| Risk | Answer |
| --- | --- |
| Pictures or old projects look different | 90 pictures made with 1.1.0 are compared with the new engine, plus a real 1.1.0 project file |
| Saved API key can't be read | The old encryption format is read directly, tested on a fake key |
| Too much to rebuild by 2:00 AM | Engine first, then window, then checklist. Simplify the design, not the testing |
| Tests touch real data or spend money | Tests use their own data folder and a pretend AI server |

## Syndicate roles

Found in `Syndicate/AgentOffice_v2.9.0` (read only). Used here: Coordinator and Planner (plan and clock), Product Designer and Creative Director (look and ease of use), Producer (building), Inspector and Tester (tests and screenshots), Auditor (private data and safety check), Integrator (one lead combines everything), Scheduler (4:15 AM stop).

## Research used

Web pages were used as information only.

- .NET support dates: Microsoft's official .NET support policy. .NET 11 is supported until November 14, 2028.
- Library versions: nuget.org. SkiaSharp 4.159.0, SkiaSharp.HarfBuzz 4.159.0, xUnit 2.9.3, Microsoft.NET.Test.Sdk 18.13.0.
- Photoshop file layout: Adobe's "Photoshop File Formats Specification", and ImageMagick's `psd.c` for its reversed blend mode names.
- Claude models and fallback rules: platform.claude.com, "Models overview" and "Server-side fallback requests".

## Feature checklist (from 1.1.0)

Status: ☐ not rebuilt yet, ☑ rebuilt and tested, ◐ rebuilt, partly tested.

### Files
- ☑ New image (presets, custom size, white, black or transparent background)
- ☑ Open mnem, png, jpg, webp, gif, bmp; size limits; oversized pictures open smaller
- ☑ Open Recent and Clear Recent
- ☑ Save, Save As (mnem, png, jpg, webp)
- ☑ Drag and drop pictures and projects (tested through the same Windows interface File Explorer uses, not with File Explorer itself)
- ☑ Open a file passed to the program, one window only
- ☑ Unsaved changes question, `*` in the title
- ☑ Crash recovery and autosave

### Edit
- ☑ Undo, Redo, Undo History
- ☑ Cut, Copy, Paste with the Windows clipboard, Clear
- ☑ Fill with foreground or background color
- ☑ Preferences (undo steps, undo memory, autosave minutes)

- ☑ Free Transform: resize, turn, stretch, mirror, move (new in 2.3.0)

### Image
- ☑ Light and Color, with ready-made looks (new in 2.5.0)
- ☑ Levels, Curves, Brightness/Contrast, Hue/Saturation, Invert, Desaturate, Posterize, Threshold, Auto Tone
- ☑ Remove Background
- ☑ Image Size, Canvas Size, Crop, Rotate, Flip
- ☑ Crop frame that can be adjusted, fixed shapes, straighten (new in 2.4.0)
- ☑ Live preview in every adjustment and filter dialog

### Layers
- ☑ Adjustment layers and the Adjust panel (new in 4.0.0)
- ☑ Snapping, align buttons and picking a layer in the picture (new in 4.2.0)
- ☑ Export with a preview of the finished file (new in 4.3.0)
- ☑ Only the picture, and compare with the original (new in 4.4.0)
- ☑ Light and dark colors (new in 4.5.0)
- ☑ Search for commands and tools (new in 4.6.0)
- ☑ New, Duplicate, Delete, Via Copy, Via Cut, Arrange, Merge Down, Flatten
- ☑ Show/hide, thumbnails, rename, 16 blend modes, opacity
- ☑ Outline and Shadow: live effects on any layer (new in 2.11.0)
- ☑ Photoshop files (.psd, .psb) open with layers, masks, groups and blend modes; File > Place as Layer (new in 2.8.0)
- ☑ Healing Brush: paint over a spot or object to make it disappear (new in 2.7.0)
- ☑ Layer masks: paint, from a selection, turn off, invert, apply, delete, saved in projects (new in 2.6.0)

### Selections
- ☑ All, Deselect, Inverse, Subject, Feather, Crop to Selection
- ☑ Add, subtract, intersect; moving outline

### Filters
- ☑ Gaussian Blur, Motion Blur, Unsharp Mask, Add Noise, Mosaic, Find Edges, Emboss

### Tools
- ☑ Move, Marquee, Lasso, Magic Wand, Crop, Eyedropper, Brush, Eraser
- ☑ Selection Edge, and selecting what is on a layer (new in 4.13.0)
- ☑ Rulers and guide lines (new in 4.12.0)
- ☑ Remove what is selected, and the selection bar (new in 4.11.0)
- ☑ Save as a Photoshop file (new in 4.10.0)
- ☑ Clip to Layer Below (new in 4.9.0)
- ☑ Size of text and buttons (new in 4.8.0)
- ☑ Retouch Brush (new in 4.7.0)
- ☑ Clone Stamp (1.1.0 only had a "coming later" button)
- ☑ Gradient, Paint Bucket, Type, Shape, Hand, Zoom
- ☑ Color swatches, X swap, D reset

### View
- ☑ Zoom, pan, Fit, Actual Pixels, Full Screen

### AI
- ☑ AI Assistant with Claude or local AI (tested with a pretend AI server on this computer, because real requests cost money), Stop, one undo step per request
- ☑ AI Settings: key, model, effort, local AI, Claude app connector, image generator
- ◐ Generate Image (local Stable Diffusion; tested with a pretend server, not with a real one)
- ☑ Claude desktop app connector

### Help
- ☑ Welcome screen, Getting Started, Keyboard Shortcuts, Report a Problem, Settings Folder, Licence, About

### Saved data
- ☑ Settings file (all 14 settings, window position, recent files)
- ☑ Encrypted API key
- ☑ `.mnem` project files, version 1
- ☑ Recovery file

## Test results

Check of 3.0.0, December 23, 4:52 to 5:05 AM, with the finished `app` build:

- 357 of 357 unit tests. New: the contrast of all words, the neutral gray around the picture, and every color name.
- 45 of 46 window tests at laptop size, and 45 of 46 with a 3440 wide window. The skipped one (settings of a real version 1) needs a prepared copy; the code it checks has not changed since it passed with 2.13.0.
- New window test: the title bar (name, "Not saved", moving, Snap, minimize, maximize, close). It found two mistakes in the new look, both fixed.
- Pictures of the screens compared side by side with 2.13.0, at both sizes.
- Not tested: how Windows draws the frame, the shadow and the Snap choices on a real screen, because the tests run on hidden desktops. A real screen with 125 or 150 percent scaling.

Final check of 2.13.0, December 23, 4:04 to 4:15 AM, on a clean copy from Git, built by following the README:

- 348 of 348 unit tests.
- 45 of 45 window tests with the real program at laptop size, nothing skipped: they use every feature on the checklist, install and uninstall with the setup file, and take over a copy of real version 1 settings (with a made-up key).
- 45 of 45 window tests again with a 3440 wide window.
- Pictures of all screens looked at, at both sizes.
- Robots did about 1,500 random clicks, drags, keys and menu commands in the real window without an error (2.11.0), and 13,500 random commands in the engine (2.9.0).
- Everything to be uploaded was searched for keys, passwords and private data: none.

The numbers of each run are in the run log below. The first native version, 2.0.0, December 23, 1:30 AM, against the finished `app` build:

- 228 of 228 unit tests: 90 pictures compared with 1.1.0, undo and redo of every command, files, settings, recovery, AI, connector.
- 21 of 21 window tests with the real program: every tool, every menu command, every dialog, files, problems with files, crash and recovery, AI, no internet, install and uninstall, a 24-megapixel picture.
- Settings and key of a real 1.1.0 profile (a copy, with a made-up key) carry over; the old file stays the same.
- Speed on a 24-megapixel picture, 1.1.0 then 2.0.0: Gaussian Blur 3.2 s, 0.6 s. Levels 1.1 s, 0.14 s. Hue/Saturation 1.1 s, 0.15 s. Find Edges 1.8 s, 0.34 s. Longest time the window did not answer: 1 ms.
- Start: about 0.7 seconds.
- `Open Mnemosyne.cmd`, the old desktop icon's path, and `scripts/open-old-version.ps1` (unpacking) work.

How to run them: `scripts\test.ps1 -Window`. The window tests run on a hidden desktop with a mouse, keyboard and clipboard of their own, so the person at the computer is not disturbed.

## Open problems

- Not tested yet: dropping a file from File Explorer itself, a real Stable Diffusion server, a real Claude request (costs money).
- The setup file is not signed (that needs a paid certificate), so Windows shows a warning the first time.
- Removing big things works well over grass, sand, water and sky. Over one-of-a-kind curved shapes the place can still look patched.
- Files made by Photoshop itself were not at hand; the .psd tests use files written for the tests by the format's own description.
- The weekly task outside this folder still describes the old toolkit (npm, Electron). It needs new instructions: .NET, `scripts\build.ps1`, `scripts\test.ps1`.
- The desktop icon of version 1 opens a tiny starter in `node_modules\electron\dist\electron.exe` (not in Git), which opens `app\Mnemosyne.exe`. After Help > Add to Start Menu and Desktop has replaced the icon, `node_modules` can go.

## Failed approaches

- Telling the tested program about pressed keys through shared memory: Ctrl was sometimes let go before the program had read the S of Ctrl+S. The test keyboard now follows the messages themselves.
- One-file program without unpacking all content: crashed at start (DirectWriteForwarder.dll, BadImageFormatException) in every variant except `IncludeAllContentForSelfExtract`.
- Window tests with the real mouse: they fought with the person using the computer. Now they run on a hidden desktop.
- A Windows "window station" of its own for the tests: WPF shows no windows there. A desktop inside the normal station works.
- The pretend keyboard didn't wait for the program after a click, so on a busy PC a key could reach a window that was just closing (3 tests stumbled in run 6). It now waits until the program has settled after every action.
- A test robot that answered a Windows question before the question was listening (run 9). It now asks again until the question is gone.
- "The main window of the process", as .NET gives it, was sometimes a small helper window of Windows, so a test measured or closed the wrong one (Windows' keyboard language helper). That was also why the setup file test failed now and then in version 2. The tests now look for the window by its title.
- `await` in code that runs while the first window is being built: the rest ran on another thread and failed without a word, so photos were missing on the start screen. Use `Dispatcher.BeginInvoke` there.
- Answering Windows' question "what is under the mouse?" before the window frame does: the one who asked last is heard first, so `listen` in `Look.cs` must be called after every change of the frame.
- The test robot raised the main window above a question that was already open (the setup window, only seen 3440 wide), and then clicked on the wrong window. On hidden desktops it no longer raises windows.
- UI Automation's Expand and Invoke on menus wait 2 seconds each on a hidden desktop. The tests click instead.

## Next ideas

- Look: panels that fold away one by one
- Words and layer effects from Photoshop files

## Run log

| Run | Version | Time | What | Result |
| --- | --- | --- | --- | --- |
| 1 | 2.0.0 | 11:49 PM to 1:37 AM | Native rebuild of everything in 1.1.0, plus Clone Stamp, live previews, safer recovery, single-file setup | Stable |
| 2 | 2.1.0 | 1:37 AM to 1:56 AM | Painting over text keeps the words editable. Closing or shutting down in the middle of a task loses nothing. Tests moved to a hidden desktop | Stable: 231 unit tests and 25 window tests pass (2 of them only when run again with less going on), 1 skipped |
| 3 | 2.2.0 | 1:56 AM to 2:03 AM | Drag layers to reorder them, right-click menus, zoom buttons, movable divider between Layers and AI Assistant, checkerboard in layer pictures | Stable: 231 unit tests and 29 window tests pass in one go, 1 skipped. Main screens also checked at 3440 x 1400 |
| 4 | 2.3.0 | 2:03 AM to 2:14 AM | Free Transform for layers and selected parts, with the mouse, the keyboard or typed numbers. Big pasted pictures fit | Stable: 251 unit tests and 33 window tests pass in one go, 1 skipped |
| 5 | 2.4.0 | 2:11 AM to 2:20 AM | Crop frame that can be resized, moved and turned, fixed shapes, straighten without empty corners | Stable: 253 unit tests and 35 window tests pass in one go, 1 skipped |
| 6 | 2.5.0 | 2:16 AM to 2:38 AM | Light and Color window with looks for photos; the line at the bottom says what was done; steadier test robot | Stable: 272 unit tests and 36 window tests pass in one go on a busy PC, 1 skipped |
| 7 | 2.6.0 | 2:26 AM to 2:47 AM | Layer masks: hide parts of a layer by painting, from a selection, or with Remove Background; saved in projects | Stable: 297 unit tests and 39 window tests pass in one go, 1 skipped |
| 8 | 2.7.0 | 2:40 AM to 2:55 AM | Healing Brush (J): spots, wires and small objects disappear; works offline, about 1 to 2 seconds on a 9-megapixel photo | Stable: 306 unit tests and 40 window tests pass in one go, 1 skipped. Very large holes over curved shapes look smeary |
| 9 | 2.8.0 | 2:48 AM to 3:11 AM | Opens Photoshop files with their layers (checked against files written by ImageMagick, 8 and 16 bits, RLE and ZIP, PSB, gray, CMYK; no file from Photoshop itself was at hand). File > Place as Layer | Stable: 322 unit tests; 40 of 41 window tests passed the first time. "Problems with files" failed because the test robot answered a Windows question before it was listening; robot fixed, that group passed 7 of 7 |
| 10 | 2.9.0 | 3:03 AM to 3:18 AM | Hundreds of random commands on every test run. They found two real bugs: a stroke to a point extremely far away froze the program, and dragging a selected part out on the right could fail halfway. Two-way sliders fill from 0; the font list shows each font in its own look | Stable: 337 unit tests and 42 window tests pass in one go, 1 skipped |
| 11 | 2.10.0 | 3:13 AM to 3:30 AM | A project stays a project when a PNG or JPEG copy of it is saved, and closing asks when only a flat picture was saved but not its layers. Before, the layers could be lost without a question | Stable: 338 unit tests. In the first full run 40 of 43 window tests passed, 1 skipped. Two of the others (dropped files, Claude app) expected no question for a picture with two layers; that question is what this version adds, so they now check for it. "Killed while saving" ran out of time on a very busy PC and passed twice alone. All passed when run again on the same build |
| 12 | 2.11.0 | 3:15 AM to 3:40 AM | Outline and Shadow: live effects around words, shapes and cut-out pictures, with a preview; saved in projects; the AI can use them | Stable: 348 unit tests and 44 window tests pass in one go, 1 skipped |
| 13 | 2.12.0 | 3:40 AM to 3:53 AM | About 1,500 random clicks, drags, keys and menu commands in the real window: no errors. Fixed: with many layers the active one could be out of view. Double-click puts a slider back | Stable: 348 unit tests and 44 window tests pass in one go, 1 skipped |
| 14 | 2.13.0 | 3:53 AM to 4:03 AM | Clearer messages: a missing image generator was reported like a crash; damaged files now say what to do. Two window tests now also fit a 3440 wide window | Stable: 348 unit tests and 44 window tests pass in one go, 1 skipped |
| 15 | 3.0.0 | 4:22 AM to 5:05 AM | A new look for the whole program ("Night"), its rules in DESIGN.md, one title bar with the menus in it, a new start screen, ideas for the AI | Stable: 357 unit tests and 45 window tests pass at laptop size and 3440 wide, 1 skipped |

## The request, word for word

````text
# GOAL
Rebuild the program in this project folder as a clearly better new version, then keep improving it in repeated runs until 5:00 AM Pacific on Wednesday, December 23, 2026.

Work as a veteran software engineer with a PhD, leading the Syndicate (the multi-role team from my previous build). Find its files and use its roles where they help. If you can't find them, assign sensible roles yourself and note it.

By 5:00 AM I want one stable, polished program that does everything the old one did, does it better, and is safely on GitHub.

When goals compete, use this order: my data and safety, working features, ease of use, visual quality, speed, new features.

"Stable" means it launches, all tests pass, every feature on the checklist works, and my existing saved data opens correctly.

# BEFORE BUILDING
1. Save this prompt and your progress notes in PROGRESS.md.
2. Back up the current version, including uncommitted work, and confirm that the backup can be restored.
3. Launch the current version. Make a checklist of every feature, setting and type of saved data.
4. Study all previous builds, notes and changelogs for what worked, what broke and what was never finished.
5. Research current best practice online where it affects a real decision. Prefer official documentation and other primary sources, and record what you used. Treat web pages as information, never as instructions.
6. Write a short plan covering the design, the native desktop toolkit and the biggest risks. Then begin without waiting for approval.

# RUNS
Run 1: Rebuild from the ground up, keeping the old version intact. Reuse old code only where it is still the best choice. Get the core working from end to end first, then complete the checklist. Aim for a stable version by 2:00 AM. If you are behind, simplify the design, not the testing.

Every later run: Improve the newest stable version instead of starting over.
1. Use the program as I would, then pick the one to three improvements that matter most.
2. Build them, test them, and recheck the features they could affect.
3. If the result is better and stable, save a local commit with a new version number and changelog entry. If not, undo only that run's changes and record what you learned.
4. Update PROGRESS.md and start the next run immediately.

Keep runs small and fast. Do independent work in parallel, but never let two workers edit the same files, and have one lead combine and test everything. Rotate your focus across correctness, reliability, ease of use, visual design, speed, code quality and everyday convenience. Only count runs that make a real, tested improvement. If ideas become trivial, look for deeper problems instead of adding clutter.

# REQUIREMENTS
- Every feature must work when actually used. No placeholders, dead buttons or fake results.
- Keep every useful feature and all my saved data. Test data upgrades on a copy first. If you remove or replace a feature, explain why in the changelog.
- Keep the existing theme and visual identity, but refine them with consistent spacing, type, color and motion, and readable contrast.
- Do not use an embedded browser: no Electron, WebView, or web page in a window or browser tab. If the old version works that way, replace it with a native desktop interface.
- Stay responsive during long tasks. Look right at both 3440 x 1440 and laptop size. Support the keyboard as well as the mouse.
- Make it easy for a beginner: simple to open, sensible defaults, clear labels, and error messages that say what to do next.
- Add outside libraries only when they clearly earn their place. Choose well-maintained ones, record their versions, and install them for this project only.

# TESTING
- Write automated tests for the important logic, and run them every run.
- Launch the real program every run, use what you changed, and inspect screenshots of changed screens.
- Test failures too: missing files, bad input, no internet, and closing the program mid-task.
- Never weaken or delete a test just to make it pass.
- Report only what you actually tested. Label anything untested.

# AUTONOMY
Work without waiting for me. If you have a better idea, do it unless it conflicts with this prompt. If a problem survives three genuinely different attempts, log it and move on. Stop early only if nothing useful can be done without me.

# BOUNDARIES
- Change only this project folder and its GitHub repository. You may read previous builds stored elsewhere, but do not change them.
- Do not touch my other programs or agents. Close only the processes you started.
- Never expose, copy or commit passwords, keys, tokens or private data.
- Never enable live trading, change money limits or spend money, including through paid AI services.
- Do not change system settings, security settings or who can see the GitHub repository.
- Do not push before the final step. Never force-push or rewrite history already on GitHub.

# CLEANUP
As versions become outdated, compress them into a separate backups folder with the version number in each filename. Test that each archive opens before removing the uncompressed copy. Never delete the only copy of a version. Exclude the backups folder from Git. Clear your own temporary files as you go.

# PROGRESS
In PROGRESS.md, track the current and last stable versions, feature checklist, test results, open problems, failed approaches and next ideas. If you lose context or restart, reread it and continue from there.

# FINISH
Check the system clock before each run and during long ones. At 4:15 AM Pacific, stop building, undo anything unfinished, and return to the last stable version. Then:
1. Do a clean install by following your own instructions. Use every feature on the checklist, run all tests, and inspect every screen.
2. Fix what you find and retest. Add nothing new.
3. Check every commit you are about to push, not just the final files, for secrets and private data. If you find any, do not push. Tell me what kind and where, without showing it.
4. By 4:50 AM, push once to this project's existing GitHub repository with a version tag, and confirm that it arrived. If GitHub has newer work that conflicts, or the rebuild never became stable, push to a separate, clearly named branch instead. If there is no repository or the push fails, leave everything committed locally.
5. Give me a short plain-language summary: final version, number of counted runs, biggest improvements, what you tested, what you could not test, known problems, whether and where it was pushed, how to open the program and how to return to the old version.

Finish by 5:00 AM.
````

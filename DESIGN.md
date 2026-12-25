# How Mnemosyne looks, and the rule for every new version

**The rule, since December 23, 2026:** every new version must look and work more modern and more professional than the one
before it. A version that only adds functions is not finished. Before each version is saved, compare pictures of the old and the
new screens side by side, at laptop size and at 3440 x 1440, and write down in the changelog what became better to look at and
easier to use.

Modern never goes before readable: if a change looks fresher but is harder to read or to use, leave it out.

## The look: "Night"

It comes from the app icon: an indigo night with a coral M and a star.

- **Depth instead of lines.** The window is nearly black. The panels are islands with round corners on it. Menus and lists that
  open are one step lighter, with a soft shadow.
- **The picture is the brightest thing.** The area around it is pure gray, without any tint, because colors around a photo change
  how you see the photo.
- **Blue to violet** marks what is chosen and the main button. There is one main button in a window.
- **Coral to violet** (the colors of the M) marks AI, and nothing else.
- **Green, gold, red** mean ready, busy or not saved, and problem.

**"Day"** is the same look with the lights on, for people who prefer it or work in a bright room. All colors are in `Night.xaml` and
`Day.xaml` under the same names, and everything else is in `Theme.xaml`. So a new color goes into both, and new screens are checked
in both (`MNEMOSYNE_TEST_LOOK=day` runs the window tests in light colors).

## Numbers

| What | Value |
| --- | --- |
| Space between islands | 8 |
| Space inside an island | 14 |
| Round corners | island 12, menu 11, button 8, box to type in 7, check box 5 |
| Height of a button, list or box | 30 (28 in tight rows, 40 on the first screen) |
| Words | Segoe UI Variable, 12; panel titles 13 semibold; window titles 17 semibold |
| Motion | appear in 90 ms, disappear in 220 ms; none when Windows is set to show no animations |
| Icons | one line width (1.65 of 24), round ends, drawn in `Ui.cs` |

## Where things are (since 4.0.0)

- Left: tools, and the two colors at their foot. Top: the settings of the tool. Right: layers, and below them Adjust and AI.
- Panels that are rarely needed at the same time share a place, with tabs. On a very wide screen each has its own.
- Settings that stay changeable live in a panel. A window that opens on top is only for things that are done once.
- Choices about a picture are shown on that picture, small, and not only named.

## Always

- Words have a contrast of 4.5:1 or better, also white words on colored buttons. `DesignTests.cs` checks this.
- Everything works with the keyboard, and the control that has the keyboard has a visible ring.
- Titles are written like normal words, not in capitals.
- Colors live in `Night.xaml` and `Day.xaml`, corners and motion in `Theme.xaml` and `Look.cs`. Don't write a color anywhere else.
- Never put an effect (shadow, blur) on something with words in it: Windows then draws the words blurred. Put it on a layer below.

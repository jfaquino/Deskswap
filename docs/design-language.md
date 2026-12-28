# Design language

Deskswap's own look, chosen by the owner on 2026-12-28: **every desktop has a color**. It replaces "plain Fluent" as the
starting point for new screens. The settings window (#50) is the first to use it; the overview and the indicator still
have the look of [overview-ux.md](overview-ux.md) §6, and move to this one in work of their own.

## 1. The idea

Deskswap is about knowing which desktop is where. A color per desktop answers that before a number is read: desktop 1 is
coral, 2 is violet, wherever they appear. So color here is information first and decoration second.

- **Color never stands alone.** The desktop's number or name is always there too (color blindness, high contrast).
- **A desktop is shown as it looks.** Where there is room it is a miniature (its wallpaper and windows) in a frame of its
  color, with its number on a chip; where there isn't, a plain tile of its color with the number.
- **Things trade places.** When desktops swap, their tiles travel; they don't blink from one state to another.
- **Quiet around it.** Backgrounds, cards and text are near-neutral, so the desktop colors are the only loud thing.

## 2. The mark

Four rounded tiles, two by two: desktops 1 to 4 in their colors (`Logo`, 32 × 25 units; tiles 14.5 × 11, corners 3). The
tray icon is the same mark. In high contrast it is drawn in the system's highlight color.

The **overview button** on the taskbar has an icon of its own (`Overview.ico`, 16 to 256 px): a dark screen (`#242229`) with
a gray edge (`#9A94AB`), and on it three desktops in coral, violet and teal above two white windows, as the overview
looks. The screen makes it show on light and dark taskbars alike, since a pinned icon can't follow the theme.

## 3. Colors

Desktop colors come from the desktop's **number** and repeat after eight (`DesktopPalette` in Core). Removing or moving a
desktop renumbers the ones after it, so their colors change with their numbers.

| Desktop | Name | On dark | On light |
|---|---|---|---|
| 1, 9 | Coral | `#F0775A` | `#BF4226` |
| 2, 10 | Violet | `#9A8CFF` | `#6655D9` |
| 3, 11 | Teal | `#35C9A0` | `#0B7A5E` |
| 4, 12 | Amber | `#F2B33D` | `#945C00` |
| 5, 13 | Blue | `#5AA9FF` | `#1D69C4` |
| 6, 14 | Pink | `#F07BB4` | `#B83678` |
| 7, 15 | Lime | `#A6CF4A` | `#527410` |
| 8, 16 | Cyan | `#4CC9E0` | `#0A7487` |

Each has a contrast of at least 4.5:1 on a card and under the text drawn on it, checked by a test.

| Role | Dark | Light |
|---|---|---|
| Window and side | `#151418` | `#EFECF3` |
| Page | `#1B1A1F` | `#F8F6FA` |
| Card | `#242229` | `#FFFFFF` |
| Card outline | `#2E2C34` | `#E3DFE9` |
| Text | `#F4F2F7` | `#1D1B22` |
| Secondary text | `#B4AFC0` | `#625D6E` |
| Text on a desktop color | `#1B1A1F` | `#FFFFFF` |

- **Accent:** coral, for switches that are on, the selected page and focus inside lists. Not the Windows accent color.
- **Light and dark** follow Windows. **High contrast** uses only the system's colors.

## 4. Type, shape and icons

- Segoe UI Variable: Display for titles (28), numbers in tiles and the name; Text for the rest (14, details 12).
- Corners: miniatures and cards 8, name tags 7, number chips 5, controls 4.
- Icons are line drawings on a 16-unit grid (`Icons`), 1.4 thick at 18. In a list of settings each sits on a 36 × 36 tile
  washed with its color; colors follow the palette's order down the page.

## 5. Layout of a window

- The side holds the mark, the name and the pages. The page sits on it as a lighter sheet with one rounded corner.
- **The Desktops page comes first.** On top, the monitors as they stand on the desk, each with the desktop it shows; a ring
  marks the monitor the next desktop goes to. Below, every desktop **in number order**, also the ones on a monitor, so
  each keeps its place. A sentence between the two says what to do, then what happened.
- **Dragging is never the only way.** Whatever can be dragged can be done with clicks and with the keyboard, from the
  desktop's own menu.
- Settings are cards: icon, name, one line of detail, and the control on the right. Changes apply at once.
- **It adapts.** Under 760 DIPs the side keeps only its icons; in a row under 440 the control goes below its words; the
  monitors' picture grows and shrinks with the page; cards are 148 to 222 wide, as many side by side as fit
  (`DesktopShelf` in Core). Windows' text size scales everything.

## 6. Motion

- Miniatures that trade monitors travel for 350 ms, easing in and out, like the slide between desktops. One that comes
  from no monitor grows into place in 260 ms.
- A switch's knob takes 120 ms. With Windows' "Animation effects" off, nothing travels.

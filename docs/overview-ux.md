# Overview (`Win+Tab`) — UX specification

Status: v5 (2026-12-08). v5: the strip fits many desktops (§3.1): cards rest small and magnify near the pointer
(Dock-style); the row scrolls only when even small cards don't fit.
v4 (2026-11-20): wallpaper backdrop, desktop cards drawn from their windows, names that morph
into cards, reordering by dragging cards, a dragged window that shrinks near the strip. v3: the strip stays expanded once
reached, dragging never switches desktops, windows get captions and a larger macOS-style layout.
v2 added the macOS research (§10) and the decisions taken from it: a
collapsed desktop strip that expands on hover, the app windows view, edge drag, `Win+Ctrl+↑`, layout that
keeps windows in their places, and optional grouping by app.
Behavior rules (swap, remove, move) come from [design.md](design.md); this document defines how the
overview looks, moves and responds. Where they disagree, update both.

## 1. Goals

- **Glanceable:** in under a second, see every desktop and the windows on this monitor's desktop.
- **Direct:** everything the shortcuts do can be done by pointing, clicking and dragging.
- **Per monitor:** each monitor gets its own overview of the desktop it shows; all open together.
- **Native:** looks and feels like part of Windows 11 (Fluent), in light and dark.
- **Fast:** first frame in under 150 ms; never janky while dragging.

## 2. Opening and closing

| Opens with | Notes |
|---|---|
| `Win+Tab` | Toggles. Replaces Windows Task View while Deskswap runs (design §6.1). |
| `Win+Ctrl+↑` | Same as `Win+Tab` (macOS `Control+↑`). |
| Tray icon left-click | Right-click keeps the tray menu. |
| Overview button on the taskbar | Off by default; can be pinned, and then also starts Deskswap (design §6.5). |
| 4-finger swipe up | Via Windows' custom gesture → `Win+Tab` (documented in the help screen). |

- Opens on **every monitor at once**. Keyboard focus starts on the monitor under the mouse.
- Closes with `Esc`, `Win+Tab`, clicking empty space, or choosing a window or desktop. While it is open, Deskswap's
  keyboard hook owns `Esc` (cancel a rename or a drag, else close), so it works even if Windows didn't give the
  overview the keyboard. `Esc` is never taken from other apps while the overview is closed.
- While open, Deskswap's other shortcuts still work (e.g. `Win+Ctrl+→` switches and updates the overview).

## 3. Layout (per monitor)

```
┌────────────────────────────────── Monitor ──────────────────────────────────┐
│   ┌────┐ ┌────┐ ┌────┐ ┌────┐  ┌───┐                                         │
│   │ 1  │ │ 2● │ │ 3◐ │ │ 4  │  │ + │        desktop strip (all desktops)     │
│   └────┘ └────┘ └────┘ └────┘  └───┘                                         │
│    Mail   Work   Music                                                        │
│                                                                              │
│        ┌──────────────┐   ┌───────────────────┐   ┌──────────┐               │
│        │   Chrome     │   │     VS Code       │   │  Slack   │  windows of   │
│        └──────────────┘   └───────────────────┘   └──────────┘  this monitor's│
│                  ┌──────────┐   ┌──────┐                         desktop,     │
│                  │ Terminal │   │ 📌 Spotify │                    spread out   │
│                  └──────────┘   └──────┘                                      │
└──────────────────────────────────────────────────────────────────────────────┘
● shown on this monitor (accent outline)   ◐ shown on another monitor (monitor badge)
```

- **Backdrop:** the monitor's **wallpaper**, softly blurred and dimmed (as macOS has done since OS X Yosemite:
  the desktop picture shows through, without copies of the windows). If Windows doesn't report a wallpaper,
  the monitor's image is blurred instead. A "Fill" wallpaper taller than the monitor is cropped as Windows crops it:
  a third of the overflow from the top, two thirds from the bottom (measured; Windows doesn't center it), so the
  overview's copy lines up with the real one.
- **Desktop strip** (top, centered), macOS-style in two states:
  - **Collapsed** (default): a slim row of desktop **names** ("Mail", "Work", "Desktop 4", …) and a round `+`
    at the right end; the one on this monitor is highlighted in the accent color, one shown on another monitor
    carries a small monitor badge. Clicking a name works like clicking its card.
  - **Expanded:** when the pointer reaches the strip, or a dragged window comes near it, it grows into
    thumbnail cards, and **stays expanded until the overview closes** (as macOS does: the bar only opens
    collapsed). Each card:
  - a preview of the desktop in miniature: its monitor's wallpaper with its windows drawn in their places and
    stacking order, each from the last picture Deskswap took of it on screen (its icon if never seen). It is
    rebuilt whenever the overview's state changes, so a window dropped on a desktop appears on its card at once.
  - the desktop's **name** below (or "Desktop N"), editable in place;
  - **state:** accent outline = shown on *this* monitor; a small monitor badge (e.g. "◐ Left") = shown on
    another monitor; nothing = hidden;
  - on hover: a round close button in the card's top-right corner (dark translucent, red on hover, as Windows
    close buttons), hidden when no desktop can be removed. A desktop shown on another monitor has a small
    monitor badge in its bottom-left corner.
- **`+` (new desktop):** a round button pinned at the **right end** of the strip, as macOS puts it at the far right
  of the Spaces bar. Its size and place never depend on the number of desktops or the scroll, so going there always
  means "new desktop": 30 DIPs beside the names while collapsed; once expanded, 44 DIPs, 28 DIPs from the monitor's
  edge and level with the top of the cards (macOS puts it in the top-right corner). Through the expand it only
  grows; it doesn't morph into a card. The `+` is drawn as two round-capped strokes (crisp at any size), and the
  ring is not clipped, so it stays a clean circle.
  - It is glass, not a card: a faint tint of the text color with a fine ring, so it sits lightly on any wallpaper.
    Pointing at it brightens the glass and the ring and grows it a little (1.08×); selecting it with the keyboard or
    dragging a window over it gives it the accent outline cards get (and 1.12× as a drop target). Its tooltip opens
    to its left, away from the monitor's edge.
  - It is not part of the row, so it doesn't magnify, and the cards settle when the pointer reaches it.
  - At the limit (16 desktops) it stays, faint and without the accent outline, with "You can have up to 16 desktops"
    as its tooltip; clicking it shows that indicator.
  - Holding `Ctrl+N` adds one desktop, not one per key repeat.
  - A new desktop's card **grows into place** (≈280 ms, slight overshoot), so it is clear where it went.
- **Many desktops:** see §3.1.
- **Window area** (below the strip): the windows of this monitor's desktop, as large as the space allows, like
  macOS Mission Control. They keep their relative sizes and their order on screen: windows high on the screen
  go in the top rows, and left-to-right order is kept within a row (rows of similar width, the row count that
  gives the largest previews wins). Under every preview: the app icon and window title (always shown, so
  windows are easy to tell apart). The caption ends with a **pin button** (design §3.6): a filled accent pin on pinned windows, always shown; an
  outline pin on other windows while they are pointed at. Clicking it pins or unpins the window. Minimized
  windows are included, slightly dimmed.
- **Group by app** (setting, off by default, as on macOS; a feature after the core, design §14): windows of the same app are placed next to each
  other with the app's icon and name above the group.
- **Empty desktop:** the window area shows "No windows on this desktop" in secondary text.

### 3.1 Many desktops

Up to 16 desktops (design §3.2) share one strip per monitor, so the strip must look deliberate with 2 desktops
and with 16, on a laptop and on a wide monitor, and every desktop must always be reachable (`+` is pinned, §3). The
row of desktops uses the width left of the `+`. As in macOS
Mission Control, the strip **shrinks before it scrolls**, and, as in the macOS Dock with magnification on, the
cards nearest the pointer **grow** so small cards are easy to read, aim at and drop on.

1. **Preferred size:** cards are 12 % of the monitor's height (76–140 DIPs tall) with the monitor's shape, 16 DIPs
   apart, and the row is centered on the monitor (or, if that would reach the `+`, as near the middle as it can be
   while clear of it). A few desktops always get this size, and nothing magnifies.
2. **Rest small, magnify near the pointer:** when the row (cards, gaps and a 48 DIP margin at each end) no longer
   fits at the preferred size, cards and gaps shrink in **a few fixed steps** and the cards rest smaller.
   - The steps run from the preferred size down to the size that fits 16 desktops, evenly spaced by ratio, with as
     few in between as keep each step at least 70 % of the one before: usually **four sizes**, so the size changes
     three times between 1 and 16 desktops. Cards take the largest step whose row fits, magnified. (With steps of
     55 %, only three sizes, 8 desktops at 1080p got 141 DIP cards where 206 fit.)
   - Neither extreme of the alternatives: a size that changes with every desktop added (macOS) makes the strip
     shift all the time; going straight from full size to the size for 16 is a drastic jump and leaves cards tiny
     with only a few more desktops.
   - A change of step is **animated** like magnification: cards and gaps ease to the new size (≈200 ms, fast start,
     soft end). The card under the pointer eases from its magnified size at the old step to the one at the new step
     (it doesn't first jump to the new step's magnification and grow back), and the row moves smoothly between being
     centered on the monitor and centered left of the `+`. Cards keep their pictures through the change; pictures
     are redrawn for the new size once the cards are still.
   - A **removed desktop's card shrinks away** in its place (with its gap), on the same ease, while it fades out
     (120 ms). It magnifies like any card while it shrinks, so at first the row is exactly as it was and nothing
     jumps; the cards on either side then slide together. Magnification holds still where the pointer is while the
     row closes up, so the next card slides under the pointer and grows there. Cards of desktops that didn't change
     are kept as they are (only a new or changed desktop's card is drawn again), so the frames as cards start to
     move are not slowed by redrawing every picture.
   - The card under the pointer grows back toward the preferred size, at most **1.6×**; its neighbours grow less,
     falling off smoothly (a raised cosine) to resting size 2.5 cards away on each side. Gaps don't grow.
   - Magnification is centered on **the card under the pointer** and stays on it while the pointer is anywhere on
     that card as magnified (its close button in the corner included), so the card holds still under the pointer
     and is easy to click or close. It moves on only when the pointer leaves the card, to the card whose resting
     place is under the pointer (which, magnified, is under the pointer too, so it never flips back). The row
     spreads out from the magnified card and stays inside the margins; the room the grown cards need is left free
     when the cards are sized, so the magnified row never runs off the monitor.
   - As magnification **glides from one card to the next**, every card moves one way only, smoothly, and cards
     beyond the magnified ones don't move at all. The row is placed by how much of its growth lies before the
     magnification's center: all of a card's growth when the center is half a card or more past it, none when the
     center is half a card or more before it, and for the card in between the share that keeps the growth before the
     center at half the row's growth. With the center on a card, that card is exactly centered on it, as before.
     (The row used to keep the point under the center fixed, with the gaps not growing. That works for a pointer, but
     a gliding center crosses a gap in a frame or two, and each time every card stopped or turned back for those
     frames and then went on, cards far away jumping several pixels: moving slowly from card to card, the cards
     flickered.)
   - Cards hang from the top and grow downward. The strip always keeps room for a card at its preferred size (the
     most a card grows to), so it is **the same height whatever the number of desktops**: the window area doesn't
     move while magnifying, nor when desktops are added or removed (live previews are drawn above the overview's
     content, so a card must never grow into them).
   - **From the first size step on, names under the cards are hidden**, and only the pointed-at card's name shows:
     it fades in (120 ms) 150 ms after that card becomes the pointed-at one, once it has about stopped growing, so
     text never moves with the animation, and fades out (80 ms) when the pointer moves on or leaves. A name being
     edited always shows. With few desktops (the preferred size, nothing magnifies) every name shows, as wide as its
     card.
   - Magnification is kept mild (1.6×; it was 2.2×): moving from one card to the next shrinks
     one while the other grows, and the larger the growth, the more that swap reads as a jolt. Less growth also
     needs less room kept free, so cards rest a little larger.
   - Motion **starts fast and eases out softly**, with no overshoot: each move (to another card, growing in,
     settling back) begins at full speed and slows into place along an exponential curve, over about **200 ms**
     (95 % of the way; time constant ≈67 ms). It runs on critically damped springs, so a move already under way in the same direction
     keeps its speed and sweeping across the row is one fluid movement rather than a run of restarts. Cards settle when the pointer leaves the strip or reaches the `+`.
   - It follows attention, not only the mouse: a **dragged window** near the strip magnifies the cards it passes
     (the drop target is the magnified card under it); the **keyboard selection** (`Tab`, arrows) and a desktop
     being **renamed** are magnified as if the pointer were on them. While a **card is dragged to reorder**, the
     cards settle to their resting size so slots stay put.
   - Cards rest no smaller than 56 DIPs on their longer side. Examples (resting card width, by number of desktops):

     | Monitor | Preferred | Middle steps | Last step (fits 16) |
     |---|---|---|---|
     | 1920×1080 at 100 % | 1–7: 230 | 8: ≈170 (grows to 230) · 9–11: ≈126 (grows to ≈202) | 12–16: ≈93 (grows to ≈149) |
     | 1920×1080 at 125 % | 1–6: 184 | 7–8: ≈134 (grows to 184) · 9–11: ≈98 (grows to ≈157) | 12–16: ≈71 (grows to ≈114) |
     | 1920×1080 at 150 % | 1–6: 154 | 7–8: ≈110 (grows to 154) · 9–11: ≈79 (grows to ≈126) | 12–16: 57 (grows to ≈91) |
     | 2560×1440 at 100 % | 1–9: 249 | 10–11: ≈180 (grows to 249) | 12–16: ≈130 (grows to ≈207) |
   - With little room for full magnification, cards magnify less; below 1.2× they don't magnify at all.
   - Card pictures are drawn at magnified size and shown smaller at rest, so they stay sharp as they grow. Each is
     drawn **once into a bitmap** (in device pixels) that the GPU scales as the card grows, rather than re-rendering
     its wallpaper and window pictures at every new size.
   - Text is laid out as little as possible while cards move: a name that fits keeps its own width and is only
     centered under its growing card (only a name too long for its card takes the card's width, to be shortened),
     and what can't be seen (the collapsed names once expanded, the picture while collapsed) is out of layout.
   - The animation stops once it is within a quarter pixel of rest, since cards land on whole pixels anyway.
   - Animations move by the time **each frame is drawn for** (WPF's rendering time, as its own animations do), not
     by the time the frame's handler happens to run: that varies by several milliseconds from frame to frame, most of
     all in the first frames after a pause, when a glide is fastest, and gave evenly shown frames uneven steps (one
     frame moved 3 ms worth, the next 28). A frame handled twice moves once.
   - An animation's first frame moves it by one frame of the display as measured while animating (not a fixed
     1/60 s, which on a 120 Hz display made the first step twice the size of the next ones).
3. **Scroll (last resort):** if even resting cards don't fit (e.g. a narrow portrait monitor), nothing magnifies and
   the row scrolls sideways:
   - an edge with more desktops beyond it **fades out** (40 DIPs) and shows a round **arrow** button; clicking it
     pages the row (everything visible but one card, which stays in sight for context);
   - the **mouse wheel** over the strip scrolls it a card per notch (down/toward you = later desktops); tilting the
     wheel or a two-finger sideways swipe scrolls it too;
   - when the strip expands, it opens with **this monitor's desktop centered**;
   - the **keyboard selection** (`Tab`, arrows) and a desktop being **renamed** are scrolled into view;
   - **dragging** a window or a card near either end (72 DIPs) scrolls the row, faster the closer to the edge, so
     the last desktop can be reached in one drag (the `+` is always in reach). The card under a still pointer keeps updating as the row
     moves, and a drop lands on the card highlighted at that moment. Cards scrolled out of view are not drop targets.
4. **Animation effects off:** nothing magnifies (growth that follows the pointer is motion). The same steps, the
   last being what fits 16 desktops down to 96 DIPs on its longer side, and changes of step are instant; past that the
   row scrolls as in 3.
5. **Collapsed names** follow the same rule: names keep their full width while they fit; otherwise the longest are
   shortened (with an ellipsis) to a common width, never below 56 DIPs. If they still don't fit, the row is
   scrolled to keep this monitor's desktop in the middle, with faded edges. The names row is not scrolled by hand
   and doesn't magnify: pointing at it expands it.

The strip's width is what the overview window really lays out on its monitor (not a value computed from a cached
DPI scale), so each monitor's strip is right at its own DPI, and it refits when a monitor's scale changes while the
overview is open. The sizing, magnification and scrolling math is pure and unit-tested (`StripLayout` in Core).

## 4. App windows view (`Win+Ctrl+↓`)

macOS App Exposé, extended to every desktop: shows **every window of the app you are using, on every
desktop**, on the monitor of the focused window.

- Grouped by desktop: a header per desktop ("Desktop 3 · Music", with its monitor badge if shown) and that
  desktop's windows of the app below it, laid out like the overview.
- Click a window: if its desktop is on screen (on any monitor), the window just gets focus there. If its
  desktop is hidden, that desktop is shown on the monitor that last showed it (where its windows are; this
  monitor if that one is gone), then the window gets focus. `Esc`, `Win+Ctrl+↓` or clicking empty space closes it.
- Arrow keys move between windows; `Enter` chooses.
- Opening it while the overview is open switches to it, and `Win+Tab` switches back.
- The app is the one of the window you were using; windows count as the same app when they run the same
  executable. The header shows the app's icon and name.
- Windows on screen have live previews; windows on hidden desktops show the last picture Deskswap took of
  them (their icon if never seen), so every window can be recognized.
- It is for picking a window: no dragging, menus or pin buttons here.

## 5. Interactions

| Action | Result |
|---|---|
| Click a window | Close the overview and focus that window. |
| Click a desktop card | This monitor shows that desktop (swap if another monitor shows it), and the overview closes by **zooming into it**: its windows grow from the card to their real places, as on macOS (§7). |
| Drag a window onto a desktop card | The window moves to that desktop (design §3.4). **The view never switches while dragging**: what each monitor shows changes only when you click a desktop. The card under the dragged window highlights. |
| Drag a window onto the `+` card | A new desktop is created with that window on it. |
| Click `+` (or `Enter` on it) | Adds a desktop; at the limit, shows why not (§3). |
| Drag a window into another monitor's window area | The window moves to the desktop shown there. |
| Drag a desktop card along the strip | Reorders desktops (design §3.2), as on macOS: the card follows the pointer and the others slide aside to show where it will land; a click without moving still shows the desktop. Names and windows go with it. |
| Drag a desktop card into another monitor's window area | That monitor shows it (swap if needed). |
| `×` on a card | Removes the desktop (design §3.2: its windows merge into the desktop that takes its place). Not allowed below one desktop per monitor — the button is disabled with a tooltip. |
| Double-click a card's name, or `F2` | Rename in place; `Enter` saves, `Esc` cancels; empty clears the name. |
| Click a window's pin button | Pins it to every desktop of its monitor, or unpins it (design §3.6). Clicking the rest of the caption picks the window. |
| Right-click a window | Menu: **Move to ▸** (desktops), **Pin to all desktops** / **Unpin**. |
| Right-click a card | Menu: **Rename**, **Remove**. |
| Point at the collapsed strip | It expands to thumbnails and stays expanded until the overview closes. |
| Mouse wheel (or tilt) over the strip, or click an edge arrow | Scrolls the strip when it has more desktops than fit (§3.1). |
| Drag a window or card near either end of the strip | Scrolls the strip that way (§3.1). |

**Keyboard** (on the monitor that has focus; `Tab` moves focus between the strip and the window area):

| Key | Action |
|---|---|
| Arrow keys | Move the selection (windows in the area, cards in the strip; the strip scrolls to keep it in view) |
| `Enter` / `Space` | Activate the selection (focus window / show desktop) |
| `1`…`9` | Show desktop N on this monitor |
| `Ctrl+N` | Add a desktop (holding it adds one) |
| `Delete` | Remove the selected desktop card |
| `F2` | Rename the selected desktop |
| `P` | Pin or unpin the selected window |
| `Ctrl+←` / `Ctrl+→` | Move keyboard focus to the overview on the monitor to the left/right |
| `Esc` | Close |

## 6. Visual design (Fluent)

New screens follow [design-language.md](design-language.md); the overview and the indicator move to it later.

- **Theme:** follows Windows light/dark (`AppsUseLightTheme`) and the system **accent color**; high
  contrast themes use system colors and drop translucency.
- **Typography:** Segoe UI Variable. Card names: Body (14 px). Window titles: Caption (12 px).
  Empty-state text: Subtitle (20 px), secondary color.
- **Icons** in the strip (close `×`, page arrows, the monitor mark of a desktop shown elsewhere) are line icons drawn
  as vector shapes, not icon-font characters: they don't depend on an icon font being there, stay crisp at any
  scale and take any color.
- **Shape:** windows 8 px corner radius, cards 6 px, buttons 4 px. A card's picture fills it to its rounded edge
  and the **outline is drawn over it**, so the picture's corners always follow the outline's curve and no sliver of
  the card's background shows between them (which flickers as a card grows and moves). Every frame, a card's
  edges (outline and clip) land on **whole device pixels**: a thin outline between pixels is drawn fainter and wider,
  so a card moving or growing by fractions of a pixel would shimmer along its edges. Its picture starts at the card's
  whole-pixel corner and is as wide as the card's exact width rounded to whole pixels, running on a few pixels past
  the right and bottom edges (cut off by the clip), so it always covers the card. It changes size only when the card's
  size changes by a pixel, never back and forth: with both edges rounded, a card sliding along at about one size is a
  pixel wider one frame and narrower the next, and a picture filling the rounded card was scaled anew each time and
  flickered.
- **Elevation:** window tiles shadow 8 (hover 16); cards shadow 4; dragged item shadow 28.
- **Selection/focus:** 2 px accent outline + 1 px inner contrast stroke (visible on any content).
- **Spacing:** 8 px grid; strip cards 16 px apart (down to 8 px with many desktops, §3.1); window tiles at least 24 px apart.
- **Strip arrows:** 28 px round buttons, dark translucent like the close button (accent on hover), centered on the
  cards 8 px from the row's edge (the right one left of the `+`); only on an edge with more desktops beyond it.
- **Desktop indicator** (restyled, design §6.2): a translucent, Acrylic-like pill 40 px below the top of the
  switching monitor's work area, centered, showing the desktop name or number, an optional second line (e.g.
  "New desktop") and a row of dots, one per desktop (at most 16): filled accent = shown on this monitor,
  ring = shown on another monitor, faint = hidden. The surface is the theme's base color, slightly translucent,
  with a soft shadow; there is no live blur behind it (the pill is a layered window, and blurring what is behind
  it would mean capturing the screen on every switch). High contrast: opaque system colors, a 2 px border, no
  shadow. Fades after ~1 s. The elevated-window message (design §6.4) uses the same surface as a wider panel
  without dots (8 px corners, left-aligned wrapped text, stays several seconds). One reusable window per monitor;
  it never takes focus or the mouse and stays topmost. Screen readers hear its text (UI Automation live region).

## 7. Motion

All durations halve to fades if Windows "Animation effects" is off.

| Moment | Motion |
|---|---|
| Open | The first frame is the screen itself: wallpaper, and live previews exactly over their windows. Each window then shrinks to its tile (280 ms, ease-out) while the wallpaper blurs and dims and the taskbar fades; the strip slides down 12 px while fading in. Timed from the first frame drawn. |
| Close | Reverse (180 ms, ease-in "accelerate"). Choosing a window: it grows back to its real place; the others fade. |
| Hover | Tile scales to 1.03 and lifts to shadow 16 (120 ms). Strip cards scale to 1.04, unless they magnify (§3.1). |
| Strip magnification | The card under the pointer and its neighbours grow. Every move starts fast and eases out (exponential, 95 % in ≈200 ms), with no overshoot; a move already going the same way keeps its speed. Moving from card to card, every card moves one way only and cards beyond the magnified ones stay still (§3.1). |
| New desktop | Its card grows in from half size and fades in (≈280 ms, slight overshoot). |
| Card size step | When adding or removing a desktop changes the size step (§3.1), cards and gaps ease to the new size (≈200 ms, fast start, soft end), the pointed-at card's size included. |
| Removed desktop | Its card fades out (120 ms) while shrinking away in place with its gap; the cards on either side slide together (≈200 ms, fast start, soft end). |
| `+` | Grows from 30 to 44 DIPs as the strip expands; pointing at it brightens it and grows it to 1.08× (120 ms). |
| Strip expand | Each name morphs into its card: the pill grows into the card's size and corners while the name fades out and the desktop picture fades in; names reappear under the cards (260 ms ease-out). The window area moves down in step. |
| Strip scroll | Wheel, arrows and keeping the selection in view glide (220 ms ease-out); edge scrolling while dragging runs at up to 1400 DIPs/s. Arrows fade in and out (120 ms). While the strip expands, each name moves from its place in the names row to its card's place. |
| Drag | The lifted window scales to 0.95 and follows the pointer; nearing the strip it shrinks smoothly toward card size so it is easy to drop on a card (as on macOS). Drop targets highlight (100 ms). |
| Choose a desktop (click its card, `Enter` on a card, `1`…`9`) | **Zoom into it**, as macOS does when you click a Space: each of the chosen desktop's windows grows from its spot in the card to its real place (300 ms, ease-out "decelerate"), so the motion ends exactly on the real desktop with nothing left to jump or dissolve. The wallpaper doesn't move: it stays where it is and sharpens and loses its dimming over the same 300 ms. Over the last 150 ms the real desktop fades in on top of it, so the desktop icons appear softly rather than all at once as the overview goes. (The card used to grow into the desktop with the wallpaper, but the owner preferred the wallpaper still, and a growing wallpaper flickered.) Meanwhile the rest of the overview leaves: the strip, card included, fades out, and this desktop's window tiles sink slightly (to 0.95) and fade (150 ms). Choosing the desktop this monitor already shows closes like Close. A swap: each switching monitor zooms into the desktop it ends up showing, from that desktop's card in its own strip; monitors that don't switch close like Close. Chosen with `1`…`9` while the strip is still collapsed to names, the zoom starts from a card-sized rectangle around the desktop's name. With animation effects off: a 150 ms crossfade to the chosen desktop (it fades in, in place, over the overview, while the strip and tiles fade out). |
| Switch desktop (in overview, staying open) | E.g. `Win+Ctrl+→` while the overview is up: the window area cross-slides in the direction of the desktop's position (300 ms, ease-out "decelerate": most of the way in the first 100 ms, then a soft 200 ms ease-out; 200 ms in all stopped too abruptly): the old desktop's tiles slide out of the monitor the way the content moves (left when going to a higher number) as the new one's slide in from the other side, and the strip's highlight moves to the new card. The new desktop's tiles slide in as their windows' last pictures, drawn by WPF with their frames and captions, and each shows its live preview once it is in place and its window has painted (the slide's rule, §9), fading it in over the picture (200 ms, on the preview thread, §9) so the change never pops. (Live previews moved from the UI thread land a frame before what WPF draws with them, so tiles that slid in live trailed their frames and flickered as they switched from picture to preview mid-slide.) Windows on both desktops (pinned) glide to their new places. A leaving tile goes once it is off the monitor (about 200 ms in), and from an empty desktop, where nothing leaves, the new tiles start where the first of them reaches the screen: frames with nothing on screen moving come late (§9). With animation effects off the old tiles fade out (100 ms) and the new ones are in place at once. |
| Switch desktop (no overview) | The monitor's content slides horizontally (350 ms, the standard curve cubic-bezier(0.4, 0, 0.2, 1): gathers speed briefly, glides into place): left when going to a higher number, right when going to a lower one. As on macOS the old desktop slides out while the new one slides in beside it (§9), then it dissolves into the real desktop (100 ms); the indicator pill appears above it. A swap is different, so it reads as two desktops changing places: both monitors go black and each desktop travels to the other monitor (350 ms, same curve), crossing on the way, the one arriving under the mouse in front, then dissolves in (100 ms). Pressing the same way again while it slides carries it on: the next desktop joins the moving row, which continues at speed (cubic-bezier(0, 0, 0.2, 1), 350 ms) to it; any other shortcut finishes the current animation instantly. With animation effects off the old picture fades out in 175 ms. Details: design §6.2. |
| Indicator pill | Fades in (150 ms) while dropping 6 px into place, stays ~1.1 s, fades out (250 ms). A new indicator on the same monitor replaces the text at once and restarts the timer (no queue; during a fade-out it comes straight back). With animation effects off it just appears and disappears. |

## 8. Accessibility

- Fully usable with the keyboard; focus always visible.
- UI Automation names: "Desktop 3, Work, shown on this monitor", "Chrome — window, desktop 2".
- Respects text scaling, high contrast, and reduced motion.

## 9. Performance and technical notes

- **Live previews** use DWM thumbnails (`DwmRegisterThumbnail`): the compositor draws them, at no CPU
  cost to Deskswap. They exist for every window on screen. For most **minimized** windows Windows keeps no content
  (tested: it hands back a generic 200×108 stand-in, and by the time a minimize is reported even `PrintWindow`
  only gets a title bar), so a live preview is used only when its size matches the restored window. Otherwise,
  and for windows on hidden desktops, the tile shows the window's last picture; with no picture either, its icon.
- **Minimized windows** (setting, default *last content*): so that a window has a picture when it gets minimized,
  Deskswap takes a card-sized picture (360 px wide) of the window in use every 3 seconds, from the screen, in
  memory only. It skips the picture while the overview or an indicator is on screen, for windows partly off their
  monitor, and when nothing changed since the last one (same window, same place, no keyboard or mouse input). The
  other choice, *app icon*, takes no such pictures and shows minimized windows with their icon.
- **Previews follow their window:** a preview shows the window's visible frame (without its invisible resize
  borders), computed from the preview's own source size (`DwmQueryThumbnailSourceSize`), so it stays right for
  windows Windows scales for DPI. It is computed again whenever the window is minimized, restored, maximized or
  resized while the overview is open (window events refresh just that tile). A minimized window has no frame to
  measure, so the borders learned while it was on screen are used.
- **Desktop cards** are composed, not screenshots: wallpaper (decoded once, cached) plus each window's last
  picture, cut from a monitor image taken when the overview opens and when a desktop is hidden. A window moved on
  its own to a desktop no monitor shows (dropped on its card, or by shortcut) is pictured from its own content
  instead (`PrintWindow`, skipped for windows not responding): a cut from the screen holds whatever covered it,
  hidden under the same windows on its old card but plain on the card it goes to. Where the window draws nothing
  (some games, protected video) its last picture stays. Pictures are kept in memory only, dropped when their
  window closes, and never written to disk. A picture cut from the screen while other windows covered more than a
  sliver of the window shows those windows: fine on a desktop's card, which draws its windows over each other the
  same way, but a window's own tile (a hidden desktop's, or one sliding in or out) shows its icon instead.
- **Chromium windows stay live:** the overview windows are tool windows (`WS_EX_TOOLWINDOW`). Chrome and other
  Chromium browsers stop drawing a window they think is covered by others, and they don't count tool windows; a
  full-screen overview otherwise left a browser shown under it (by a switch) grey in its live preview.
- **Memory stays flat:** when the overview closes, its windows drop every image, card and state they held, and
  window pictures are kept at card size (at most 360 px wide). Two seconds after closing, Deskswap runs one
  compacting garbage collection (large object heap included) and logs the result ("Memory after overview"),
  because an idle tray app otherwise rarely gives back the several megabytes of images each opening allocates.
  (Background garbage collection stays on: blocking collections would make animations stutter.)
- **First opening:** at startup each overview window is drawn once, cloaked (`DWMWA_CLOAK`: drawn but never put on
  screen) and with Windows' fade turned off, so the first `Win+Tab` doesn't pay WPF's one-time costs (graphics setup,
  shaders, code compilation) and nothing flashes at startup. If the window can't be cloaked, it isn't warmed up.
- **Window layout** (exposé) is computed in Core: pure, unit-tested, deterministic.
- **UI technology:** WPF on .NET 10 in its own project (`Deskswap.Ui`), one borderless per-monitor window.
  The backdrop is the monitor's image taken at opening, blurred and tinted (it looks like Acrylic and works on
  every monitor). The tray, hooks and engine stay as they are. The app owns the model: the overview shows an
  `OverviewState` and reports what the user wants through `IOverviewActions`.
- **What the compositor covers:** DWM thumbnails are drawn above the overview's own content, so anything that
  must appear over a preview (the dragged window) is a separate small window; captions go under previews, and the
  window area always starts below the strip (it moves down when the strip expands).
- **Smooth opening:** the backdrop is blurred once, on a small copy of the monitor's image, and faded in;
  no blur or shadow effects are re-rendered per frame. Animations are timed from the first frame drawn.
- **Smooth motion (open, close, re-layout):** only the live previews move, on a thread of their own that makes
  exactly one update per frame the compositor draws (`DwmFlush` paces it). Previews are drawn by the compositor,
  not WPF, so moving them from the UI thread tied them to WPF's frame timing and to whatever else that thread was
  doing, and WPF-drawn frames and shadows trailed them by a frame. While a preview moves, its tile's frame,
  shadow and caption wait at the destination, hidden, and fade in when it arrives (on close they don't come back:
  the real window takes its place). Small motions (hover) and tiles without a live preview still move on the UI
  thread. Each animation logs its frame times (frames, typical and worst gap, late frames, work per frame) for
  both threads, to compare machines and changes.
- **Only WPF's own motion runs from `CompositionTarget.Rendering`:** WPF raises it at the screen's rate (8.3 ms at
  120 Hz) only while each frame has something for WPF to draw. A frame with nothing to draw (only live previews
  changing, which the compositor draws) comes on a timer of about 60 Hz (15.4 ms, `tools/Deskswap.CaptureBench`
  `pace`), and unevenly. So anything that changes only live previews (a fade, a move) runs on the preview thread
  above, never from `Rendering`. The cross-slide's preview fade-in ran from `Rendering` until December 2026: its
  200 ms ran at about 60 Hz with gaps up to 30 ms, and it was most of the 20–27 % "late" frames every cross-slide
  logged (CaptureBench `overview`: 27 % before, 0 % after, on both of the owner's monitors, 120 Hz and 59.94 Hz).
  For the same reason no WPF motion runs past what is on screen: going to an empty desktop, the leaving tiles were
  off the monitor about 200 ms into the 300 ms slide, and its last 100 ms came on that timer (10–12 late frames of
  about 30, #35). A leaving tile now goes once it is off the monitor, and arriving tiles with nothing leaving start
  where the first of them reaches the screen (`OverviewMotion.HasLeftScreen`, `ArrivalLeadMs`).
- **Zooming into a chosen desktop (§7):** the switch runs first, under the overview, which still covers the
  monitor. The chosen desktop's windows are then really on screen and have live previews, so nothing extra is
  captured, and the click-to-switch cost stays the switch's own (design §12, ≤ 50 ms). During that time the card
  stays where it is, so nothing jumps. Then, on the preview thread above (one step per composed frame):
  - each of the chosen desktop's windows on this monitor moves from its rectangle inside the card (where the card
    drew it, measured on screen as the card was when clicked: magnified, scrolled or grown on hover) to its real
    rectangle, as a live preview, in its stacking order (its preview is registered anew, bottom-most first, so the
    compositor stacks them as the windows are stacked);
  - under them, the wallpaper stays where it is: the sharp, full-resolution wallpaper (decoded once, cached) fades
    in at full size over the overview's blurred, dimmed backdrop, on the same curve and clock as the previews (both
    timed from the zoom's first frame drawn). Until per-desktop wallpapers exist (M5) it is the monitor's wallpaper.
    It is drawn by WPF (anything under the previews must be), on the UI thread. The taskbar's picture comes back over
    it (as on Close), so the last frame is the real screen. (It first grew from the card's rectangle; the owner
    preferred it still, and a wallpaper scaled every frame flickered.)
  - Over the zoom's last 150 ms the real desktop fades in over that wallpaper: a live preview of the shell's desktop
    window (`Progman`: wallpaper and icons exactly as Windows draws them), of this monitor's work area only (the
    taskbar's picture stays), registered before the windows' previews so the compositor draws it under them. It is
    drawn above everything WPF draws, so it waits until no card picture stands in for a window; if one keeps its
    picture to the end, the desktop isn't shown and the icons appear as the overview goes. Not with animation
    effects off.
  - A window shown moments ago may not have painted yet, as with the slide (design §6.2). Its card picture
    stands in for it (drawn by WPF, moving on the same curve) until its live preview has content, using the slide's
    rule for that wait (one shared rule, `PaintWait`: the switch has landed, then two frames and 30 ms; cut short
    150 ms after the switch, and the landing given up on after 250 ms). The wait also lasts while a window still looks
    undrawn: only its background, or its title bar, where its card picture had content (`WindowDetail`, measured at
    the card picture's size, design §6.2;
    each window draws its picture on request, `PrintWindow`, on a thread of its own so the zoom doesn't stutter), up
    to 300 ms after the switch. Its preview then joins the motion where it is, on the motion thread, and the picture
    goes a frame later. A window whose preview still has no content keeps its picture to the end. The cross-slide's
    arriving tiles wait the same way, except that their watch for undrawn windows starts only once the slide has
    stopped moving: its previews can't show before their tiles are in place anyway, and each round of the watch has
    the compositor draw every window it checks (`PrintWindow` with `PW_RENDERFULLCONTENT`), which cost the screen a
    frame about 50 ms into the slide, its fastest part. The 300 ms limit still counts from the switch, so it waits for
    the same windows as before; the previews show a frame or two later, where nothing moves. The log line says how
    long it waited, or names the windows it gave up on. The cross-slide's line covers its motion only (about 300 ms);
    the preview fade-in that follows is a "Preview motion" line.
  - Minimized windows aren't part of the zoom (they stay minimized). Pinned windows are on every desktop, so they
    grow back to their real place from their tiles, as in Close.
  - The old desktop's tiles are taken off their live previews (their windows are being hidden) and sink and fade as
    their windows' last pictures: right before a switch hides windows while the overview is on screen, each one's
    picture is put under its live preview (no capture: the pictures taken as the overview opened), so a tile never
    shows a blank frame between its window being hidden and the tile going. A picture shows only from the next frame
    WPF draws, while a hidden window's preview goes blank at once, so when a desktop is chosen (or switched to by
    shortcut while the overview is open, for the cross-slide) the pictures go under
    every live preview (minimized windows' excepted: theirs are translucent) and the switch waits until the frame
    that draws them is on screen (the next frame after it, part of the click-to-switch time). Without that wait the
    backdrop flashed where the windows had been. It is the "queue" of a shortcut's switch in the overview's log line
    (11–30 ms on the owner's machine, against 0.3 ms without the overview): the frame after the one with the pictures
    has nothing for WPF to draw, so it comes on WPF's ~60 Hz timer (above), not 8 ms later at 120 Hz. Left as it is:
    forcing an earlier frame would save about 7 ms, but whether the pictures are then really on screen before the
    hide is untested.

  When the zoom ends, the overview window goes away (at once, without Windows' fade: its live previews vanish the
  moment it starts hiding while the rest fades, so windows blinked; the same for Close) and the real desktop is
  exactly where the previews were. It hides before releasing its live previews: they go the moment they are
  released, so releasing them first showed the backdrop for a frame where the windows are (a flicker on every
  monitor wherever windows cover the wallpaper, on Close too);
  its top window gets focus, as after any switch (the switch focuses it under the overview, which no longer takes
  the keyboard back). A new shortcut, click, key or `Esc` during the zoom finishes it at once (as during Close).
  The zoom logs its frame times like the other animations ("Overview zoom on …, UI thread (…)" with how many
  previews were live and how many pictures were still standing in at the end, and the motion thread's "Preview
  motion" line).
- **Screenshots and recordings see Deskswap:** its windows are not hidden from capture, so the overview and
  indicators can be shown in screenshots, recordings and screen sharing. Deskswap's own snapshots are taken only
  while its windows are hidden (the overview closes first and Deskswap waits for the compositor to draw a frame
  without it), or, for an indicator still on screen, hide it from capture only for that snapshot. While the
  overview is open, hiding a desktop keeps the pictures taken as it opened (nothing else was on screen since).
- **Slide animation (design §6.2):** right before a shortcut switches a monitor, Deskswap takes one full-size picture
  of its work area (the whole monitor when a full-screen window, a browser in F11 included, leaves or arrives there: it covers the taskbar's
  place too, so a work-area slide left its bottom edge standing still; indicators left out of it, as for any
  snapshot) and covers that area with it: a plain Win32
  window, topmost, click-through, never activated, painted once before it becomes visible, so there is no frame
  without it. To keep that short, the cover's window is made on the slide thread while the picture is taken and waits
  at alpha 0 (invisible, to the screen and to captures), so only painting it and making it opaque are left once the
  picture is there; all switching monitors are read at once (a swap's two in one read of the screen); and no frame is
  awaited before the read, because a GDI read of the screen already reflects a window just hidden, destroyed or left
  out of captures (`tools/Deskswap.CaptureBench`, design §12). The switch happens underneath; the cover then moves aside each frame and is cut off at the work area's
  edge (a window region), so nothing spills onto a neighbouring monitor, and the compositor just moves it (no
  redrawing). Covers live on a thread of their own paced by `DwmFlush`, like the previews above, so the switch's own
  work on the UI thread can't make them stutter. After the switch, that thread waits for it to land (hiding and
  showing are asynchronous: each app does it when it gets to it, so until every hidden window is gone and every shown
  one visible, the screen still mixes the two desktops; at most 250 ms, for apps that aren't responding), then at least
  two more frames and 30 ms for the new desktop's windows to paint, captures it, again while a window it showed still
  looks undrawn, up to 300 ms after the switch (design §6.2) (the covers are left out of captures
  for their whole life: changing that mid-slide can make a window blink; the indicators until then), and puts that
  picture beside the old one, just under it, clipped the same way; both then move together, and the new picture then
  fades out over the real desktop (100 ms) so any difference dissolves instead of popping. Windows' own show/hide fade
  (`DWMWA_TRANSITIONS_FORCEDISABLED`) is turned off for the windows the switch hides and shows, and on the covers
  themselves; without that the capture caught old windows fading out over the new ones. It is turned back on once the
  new desktop is captured (assuming the app hadn't turned it off itself, which apps rarely do). A swap's pictures
  instead travel, uncut, from one monitor to the other over a black backdrop on each (prepared with the covers, transparent, and shown with them; made only once the pictures moved, it could appear a frame late and let the moved windows show through; removed the moment they land, or
  the dissolve would dim through black); nothing is captured after a swap, because relocated windows are still
  rescaling and repainting for a moment. Each monitor's pictures form a row with a scroll position: a shortcut
  pressed the same way again keeps the row (no new cover before the switch; the outgoing capture is only for the
  overview's cards, and sees the real desktop because the covers are left out of captures), then captures the
  new desktop and adds it to the end, and the row heads there from where it is, starting at speed; pictures scrolled
  past are released. That capture always waits for the switch to land, including that of an earlier switch carried on
  before it landed (an overdue picture is taken at the next press, once the previous switch has landed and before the
  next one starts): capturing on a timer alone, while a slow switch was still hiding windows, put the old desktop's
  windows in the new picture for a few frames. It also waits for the new windows to paint (two frames and 30 ms), cut
  short only 150 ms after the switch: counted from the cover, as first done, a switch that took over 100 ms (it often
  does) left no time to paint, and the picture caught the new windows before they had drawn. A
  shortcut the other way stops the row where it is and keeps it, still left out of captures, until the new slide's
  cover is up above it; taking it off first showed the real desktop for the length of a capture. Before this, every
  press took the slide off the screen at once: tapping or holding an arrow showed a string of half-started slides. A first version only slid the old picture off, uncovering the real desktop:
  it was quicker to start, but read as a flash rather than a slide. The pictures are native memory (a 4K monitor is about 33 MB each), released the moment the
  slide ends or is cut short into a small pool of buffers (at most 3, two per size) that the next switch reuses
  instead of allocating again; the pool is freed 10 s after its last use, on a display change, on pause and on exit,
  so an idle Deskswap holds none of them. The new desktop's picture after the switch is taken into a cover made ahead
  too, while the switch lands. The desktop cards' window pictures are cut from a
  card-sized copy of the old one after the switch, so no extra capture before the switch; without the slide, the
  picture for the cards is taken full size the same way, and cut after the switch too. Each slide logs its frame
  times like the other animations ("Desktop slide: …"), how long after the switch the new desktop was captured and
  how long that took, and what the slide cost before the switch, from the key press to the switch landing: queue,
  preparation, pictures (screen read, buffers, card pictures), covers (slide thread, painting, how many were made
  ahead), then the switch itself ("Before the switch: covered … ms after the key (…); switch applied … ms later"). Deskswap's own
  snapshots never include a cover: they take it off the screen first (or, for a slide carrying on, it is left out of
  captures). Screenshots and
  recordings don't see a slide's covers (they see the real desktop under it); they do see a swap's.
- Overview windows belong to Deskswap's process, so they are never managed as desktop windows.

## 10. macOS research and decisions

How Deskswap compares with macOS Mission Control and Spaces (Apple Support, current macOS guides):

| Area | macOS | Deskswap |
|---|---|---|
| Spaces bar | Collapsed to names, expands to thumbnails when the pointer reaches the top | Same (§3) |
| Add / remove / reorder desktops | `+` at the far right of the bar; `×` on hover; drag to reorder (numbers update) | Same (`+` pinned at the right end, faint at the limit), plus keyboard |
| Desktop names | Fixed "Desktop N"; renaming needs third-party apps | **Editable** |
| Switch desktops | Swipe, `Control+←/→`; `Control+1…9` exist but are **off by default** | `Win+Ctrl+←/→`, `Win+Ctrl+1…9` **on by default**, swipe via custom gesture |
| Move a window to another desktop | Drag in Mission Control, or to the screen edge; **no keyboard shortcut** | Drag in the overview, **and** `Win+Ctrl+Shift+←/→/1…9`. No edge drag (design §15) |
| Move a window to another display | Drag onto the other display's Spaces bar | Drag into the other monitor's overview, or `Win+Ctrl+Shift+N` |
| App windows | App Exposé (`Control+↓`): current app's windows | `Win+Ctrl+↓`, across **all** desktops (§4) |
| Group windows by app | Setting | Setting, off by default |
| Open Mission Control | `Control+↑`, F3, swipe up, hot corner, drag window to top edge | `Win+Tab`, `Win+Ctrl+↑`, tray click, swipe up. Not the top edge: on Windows it opens Snap layouts |
| Choose a Space in Mission Control | The chosen Space grows from its thumbnail to fill the display | Same: the card grows into the desktop, its windows growing to their places (§7) |
| Switch to an app's Space when activated | On by default | Same (design §5.4) |
| Assign app to desktop | Dock › Options › All Desktops / This Desktop / Desktop on Display / None | App rules (a feature after the core, design §5.2, §14) |
| After a restart | Spaces come back; the system reopens apps ("Reopen windows when logging back in"); each app decides where its windows go, and many put them all on the first Space | Desktops come back; apps reopen through Windows or the user; Deskswap puts each window back on its desktop (design §5.3). It opens no apps itself: workspaces do that on purpose |
| Rearrange by recent use | Option; many users turn it off because numbers shift | Not planned |
| Full-screen apps as Spaces | Yes | Deferred (not M3) |
| Limit | 16 desktops | 16 desktops |
| Many Spaces in the bar | Thumbnails shrink to fit the display's width; no magnification (that is the Dock's) | Shrink to fit, resting small, and the cards near the pointer grow as Dock icons do with magnification; scroll only as a last resort (§3.1) |

Decided from the prototype review: strip on top; clicking a desktop switches **and closes** (as macOS);
indicator with dots. After trying the first build: no spring-loaded switch while dragging (dragging only
moves windows), and the expanded strip stays open like macOS.

Sources: [Mission Control](https://support.apple.com/guide/mac-help/view-open-windows-spaces-mission-control-mh35798/mac),
[multiple Spaces](https://support.apple.com/guide/mac-help/work-in-multiple-spaces-mh14112/mac),
[Desktop & Dock settings](https://support.apple.com/guide/mac-help/change-desktop-dock-settings-mchlp1119/mac),
[keyboard shortcuts](https://support.apple.com/en-us/102650), [gestures](https://support.apple.com/en-us/102482),
[Split View](https://support.apple.com/guide/mac-help/use-apps-in-split-view-mchl4fbe2921/mac),
and community guides on the Spaces bar ([Mac Sales](https://eshop.macsales.com/blog/49131-tips-for-using-mission-control-on-a-mac/),
[MacMost](https://macmost.com/23-tips-for-using-desktop-spaces-on-your-mac.html)).

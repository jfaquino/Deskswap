# Deskswap.CaptureBench

A developer tool, not part of the shipped app. It measures what the slide animation (design §6.2) costs right
before a switch, and checks what screen captures see, without running Deskswap or hiding anyone's windows. Run it
from the repository root:

```powershell
dotnet run -c Release --project tools/Deskswap.CaptureBench -- all 60
```

Modes (the number is how many runs per measurement, default 60):

| Mode | What it does |
|---|---|
| `check` | Puts five small colored squares at the top left of the first monitor for a moment and reports whether a capture sees them: plain, layered and per-pixel layered windows must be seen; windows left out of captures (`WDA_EXCLUDEFROMCAPTURE`) must not. |
| `capture [n]` | Captures each monitor's work area full size: Deskswap's own `ScreenImage.Capture`, and plain GDI with and without `CAPTUREBLT`, into a new or a reused buffer. |
| `slide [n]` | Deskswap's own path before a switch: the covers prepared on the slide thread (`SlideAnimator.Prepare`) while the pictures are taken (`ScreenImage.CaptureAll`), then covered (`SlideAnimator.Cover`), for one monitor and for a swap of the first two, in a burst and first after idle (kept buffers freed before each run). The covers show exactly what is under them and go within milliseconds. |
| `cards [n]` | The picture of a monitor taken before a switch without a slide, for the overview's desktop cards: card-sized (640 wide, halftone) straight from the screen, or full size into a kept buffer (`ScreenImage`) to cut down after the switch. On 1080p: 26 ms against 17 (median). |
| `immediate [n]` | Whether a GDI capture taken at once (no wait for the compositor) already reflects a window just left out of captures, hidden or destroyed. |
| `dxgi [n]` | DXGI Desktop Duplication: cold start, warm reads, and whether its picture matches GDI's. |
| `fresh [n]` | How far behind the screen a Desktop Duplication frame is (a small window changes color; how long until the duplication shows it). |
| `probe [n]`, `coverprobe [n]` | Where GDI's capture time goes, and what each step of putting up a cover costs. |
| `stack [n]` | How long showing six hidden windows of six busy processes (each takes 2–8 ms per window message) holds up the caller, when they are all on screen, and whether they end up in the wanted stacking order: synchronous `SetWindowPos` one by one, `ShowWindowAsync`, and async `SetWindowPos` below Deskswap's own anchor windows (`StackingAnchors`, design §3.3). Briefly shows six small windows at the top left. |
| `taskbar [n]` | Whether taskbar buttons keep their order when windows are hidden and shown again (design §9), and what each way of showing costs. Starts six windows in six busy child processes, each with its own AppUserModelID so each gets its own button, and reads the buttons' order through UI Automation (`Appid: …` buttons on `Shell_TrayWnd`/`Shell_SecondaryTrayWnd`). Compares synchronous shows in stacking order, async shows below anchors, (a) the same shows chained in taskbar order (Deskswap's way since this mode was added, also run through `ChangeApplier` itself), (b) today's shows then `ITaskbarList::DeleteTab`/`AddTab` in order, (c) `AddTab` before showing; then one app hung. Environment: `DESKSWAP_BENCH_MONITOR=n` puts the windows on monitor n, `DESKSWAP_BENCH_ONLY=text` runs only the ways whose name contains it, `DESKSWAP_BENCH_VERBOSE=1` prints each wrong order, `DESKSWAP_BENCH_SETTLE=ms` waits before (b) reorders, `DESKSWAP_BENCH_FRAMES=file.png` films the taskbar during one show and reorder instead, `DESKSWAP_BENCH_IMPLICIT=1` lets Windows work out the children's IDs from their executables (each runs from its own copy), `DESKSWAP_BENCH_DELAY=ms` sets how long each child takes per message. Briefly shows six small windows and their buttons. |
| `taskbar-read [n]` | Reads the real taskbars n times through Deskswap's own `TaskbarReader` (design §9) and prints each read's time, the buttons, the visible windows with the app IDs `AppIds` finds for them, and how `TaskbarButtons` matches them. Read only: it touches no window, so it is safe with Deskswap running. On the owner's machine: 15–21 ms a read (59 ms the first), every window matched but Telegram, whose ID is set for its process and can't be read. |
| `fingerprints [n]` | What reading the layout's window fingerprints costs (design §5.3, §12), through Deskswap's own `WindowFingerprints`, on the visible windows Deskswap would manage, n rounds: every window new with its app id not read yet (Deskswap's first save), new with its app id read (a window that just opened), every title changed, and nothing changed; then stamping and comparing the snapshot. Prints what `layout.json` would hold for each window (app id, exe, class, title, monitor, placement). Read only: it touches no window, so it is safe with Deskswap running. On the owner's machine, 10 windows: 45 µs a new window (23 with its app id read), 1 µs a changed title; Calculator's app id is its AUMID. |
| `taskbar-shared [n]` | An app with a window on each of two desktops, plus a window never hidden between buttons, switched n times each way through Deskswap's `ChangeApplier` with `KeepSharedButtons` off and on (design §9). Both desktops' buttons stand `0 1 x`. The children run from their own copies of the executable, so the app IDs Deskswap reads are their paths. On the owner's machine: off, 20 of 20 switches came back `1 0 x`; on, 0 of 20 out of order. `DESKSWAP_BENCH_VERBOSE=1` prints each wrong order. |
| `journal [n]` | What a journal write costs (design §8.1): `HiddenWindowJournal` as a switch uses it (record, then forget: two writes through its mapped view), and the same JSON written with file calls: a temp file renamed over the target as the journal was written before (with each step timed), the same with a forced flush to disk, and an overwrite in place; for 10 and 30 windows. Then Deskswap's other files: a log line appended as `Log` did and `layout.json` saved as `LayoutStore` did, each also queued to a `BackgroundFileWriter` as they are now (what the caller waits for). Prints how many runs took over 20 ms and, for the journal, the page faults a run against the same JSON allocated without it. Uses a folder of its own in the temp folder. |
| `journal-load [n]` | The same while a thread writes 2 GB files through the file cache as fast as it can (alternating two files, so up to 4 GB on the temp folder's drive, deleted afterwards; `DESKSWAP_BENCH_LOAD_DIR` puts them elsewhere), as a game download, a build or a backup does. Waits 5 s first for unwritten pages to pile up. |
| `seams [n]` | Whether the screen ever shows a slide's pictures half moved. Two solid pictures slide left over a blue window, moved as the slide moves its row (one window call per picture per frame); Desktop Duplication films every frame, and blue inside the area means the desktop showed through, at the seam between the pictures or at an edge. A magenta frame around stands for a neighbouring monitor (a picture spilling onto it). Compares the old order (first picture first) with the new (last first), each also with the thread held up 4 ms between the two moves. Also checks that a cover goes up whole. Briefly shows a colored strip across the last monitor. |
| `coverup [n]` | Whether the screen shows the desktop between a slide's cover going up and the switch under it. A magenta window stands for the wallpaper, a blue one above it for the old desktop's window; a cover (red, left in captures here, unlike a real one) goes up and the blue window is hidden right after, as a switch does; Desktop Duplication films every frame, and magenta is the wallpaper showing. After the screen sat still `DESKSWAP_BENCH_IDLE=s,s,…` seconds (default 0.2,3,15), waiting `DESKSWAP_BENCH_FLUSHES=n,n,…` compositor frames (`DwmFlush`) between the two (default 0,1). Also reports how long each wait took and, from Desktop Duplication's present times, when the cover first reached the screen. `DESKSWAP_BENCH_MONITOR=i` uses monitor i (default the last), `DESKSWAP_BENCH_FULL=1` covers the whole work area instead of a strip, `DESKSWAP_BENCH_COVER=ulw` uses a bare test window given its content with `UpdateLayeredWindow` instead of Deskswap's `ScreenCover`. Briefly shows a colored strip across the monitor. |
| `unhide [n]` | What a window hidden for a while shows in its first frames once shown again (the slide captures the new desktop a couple of frames after its switch lands). Starts an Edge app window of its own (own profile, a topmost tool window so Deskswap leaves it alone), hides it as Deskswap does, waits, shows it with Windows' fade off, and captures it every frame for a second, comparing each frame with a picture taken before it was hidden. `DESKSWAP_BENCH_AWAY=s,s,…` sets how long it stays hidden (default 1,10,60,180 seconds), `n` runs each. `DESKSWAP_BENCH_HOST=exe` uses another test window instead, an exe taking `x y width height profileFolder page.html` that opens a window titled "Deskswap unhide bench" (a WebView2 host, as WhatsApp is). `DESKSWAP_BENCH_DIR` is where its files and the first frame not drawn go. Shows a small window at the bottom right of the last monitor. |
| `undrawn [n]` | Whether the slide's check for undrawn windows (`WindowDetail`, design §6.2) takes drawn windows for undrawn ones. For each visible window, n rounds: the work area captured, the window's card picture made from it as the slide makes it (the screen shrunk to 640 px wide, then the window to 360), and the same capture measured against it at full size (as before #36) and at the card picture's size (now). Both show the window drawn, so any window found undrawn is a false positive; prints its grids. Read only: touches no window and saves nothing, so it is safe with Deskswap running. |
| `pace [n]` | How evenly WPF draws an animation moved from `CompositionTarget.Rendering`, as the overview's are. A window like the overview's on each monitor (a band at the bottom of its work area) moves a block across for 300 ms, n times: on each monitor alone, on all, with nothing moving (`Rendering` handled, nothing for WPF to draw), and moved only once per refresh of a slower monitor. Reports the UI thread's frame gaps (one per new `RenderingTime`) and, through Desktop Duplication, the gaps between updates of each animated monitor's picture (a rough check: on the owner's 59.94 Hz monitor updates came every 8.4 ms, so they aren't its refreshes). Briefly shows a band on every monitor. |
| `overview [n]` | The overview's cross-slide (overview-ux.md §7) as a shortcut drives it, through Deskswap's own `OverviewHost`: opened on every monitor with test windows of its own (on a thread of their own, as other apps' are) standing in for each monitor's desktop, plus a spare desktop with the same number of windows and an empty one for the monitor under test, then switched back and forth n times on each monitor (every other trip away to the empty desktop; pictures under the previews, the hides and shows, the new state), and the overview's own frame-timing lines collected, reported to windows and to the empty desktop apart. Then the shown desktop is removed with the overview open (its windows merge into the next desktop, which slides in), `DESKSWAP_BENCH_REMOVALS=n` times (default 6) with the strip collapsed and as many expanded. `DESKSWAP_BENCH_WINDOWS=n` sets the windows a desktop (default 2), `DESKSWAP_BENCH_MONITOR=i` tests only monitor i, `DESKSWAP_BENCH_VERBOSE=1` prints every line, `DESKSWAP_BENCH_TRACE=n` prints every `Rendering` gap of the first n switches, `DESKSWAP_BENCH_NOPICTURES=1` gives the tiles no pictures (so nothing watches the windows draw). Covers both screens for about 20 s a monitor; never takes the keyboard. |
| `all [n]` | `check`, `capture`, `dxgi` and `slide`. |

To compare with an earlier version, check that version out and run the same command; `capture` and `slide` call the
product code (`Deskswap.Platform`, `Deskswap.Ui`) of whatever is checked out.

## Results (December 2026)

Two 1920×1080 monitors (work area 1920×1032), 12 logical processors, 60 runs; median (p90) in ms. "Before" is
commit 47ec415 (the old `slide` mode: pictures, then covers made on the slide thread).

| Before the switch | Pictures | Covers | Total |
|---|---|---|---|
| One monitor, before | 22–24 (25) | 12.5 (15) | 35–36 (39) |
| One monitor, after | 24–26.5 (27–29) | 3 (5) | 28–30 (31–33) |
| Swap, before | 48 (50) | 37 (45) | 85 (94) |
| Swap, after | 40 (44) | 9 (12) | 48–50 (54–55) |

What stays is the screen read itself. A GDI read waits for the compositor (about 8 ms, `probe`) and then copies about
16 ms per 1080p monitor. `CAPTUREBLT` and a reused buffer make little difference on their own, but one read of both
monitors saves the second wait. Other findings:

- `immediate`: a GDI read taken at once already reflects a window just left out of captures, hidden or destroyed
  (0 misses in 40), so Deskswap no longer waits a frame before capturing.
- `check`: a layered window at alpha 0, which is how a cover waits ahead of the switch, is invisible to captures.
- `dxgi`, `fresh`: Desktop Duplication reads a warm frame in 3–9 ms. But its frame lags the screen by 18–38 ms
  (median 29): it was stale in 20 of 20 changes even after a `DwmFlush`, while GDI was stale 0 times. It also costs a
  250–310 ms device and about 26 MB of working set (+41 MB private). A stale frame would put a just-hidden indicator
  or a slide's own cover into the picture, so it isn't used.

## Switch results (December 2026)

Same machine, 30 runs; median in ms.

| Showing 6 windows of busy processes | Caller held up | All shown | Out of order |
|---|---|---|---|
| `SetWindowPos`, one by one | 88 | 88 | 0 of 30 |
| `ShowWindowAsync` | 0.4 | 21 | 30 of 30 |
| Async `SetWindowPos` below own anchors | 1.8 | 22 | 0 of 30 |

A synchronous call waits for each app in turn; a plain async show lets every app answer at once, but Windows puts
each shown window on top, so they land in whatever order the apps answer. Stacking Deskswap's own hidden windows
first and posting each window below its own anchor keeps the order exact without waiting.

Journal writes: `HiddenWindowJournal` record + forget (two writes, each flushed to disk, as before this change) took
5.8 ms with 10 windows and 7.5 ms with 30. One temp file replaced without a flush takes about 1.8 ms, and an
overwrite in place 0.4 ms. Deskswap now writes once before the hides, through the file cache and still atomically
(about 3 ms in the app), and forgets shown windows after the switch.

## Journal under disk load (11 December 2026)

300 runs each; median / max in ms. "Loaded" is `journal-load`: the bench's own thread writing 2 GB files through the
file cache at about 0.9 GB/s, on the same SSD.

| | Idle, 10 windows | Idle, 30 | Loaded, 10 | Loaded, 30 |
|---|---|---|---|---|
| Temp file + rename, no flush (the journal before) | 1.5 / 4.6 | 1.5 / 4.3 | 2.1 / 726 | 1.8 / 1243 |
| The same with a flush to disk | 2.5 / 3.5 | 2.4 / 9.0 | 7.6 / 243 | 9.3 / 430 |
| Overwrite in place, no flush | 0.4 / 0.9 | 0.3 / 1.1 | 0.4 / 1.1 | 0.4 / 0.9 |
| `HiddenWindowJournal` record + forget, mapped (2 writes) | 0.0 / 0.2 | 0.1 / 1.8 | 0.0 / 0.1 | 0.1 / 1.4 |

- Loaded, 6 and 3 of 300 temp-file writes took over 20 ms, and 2 and 43 with the flush; none of the mapped writes did.
- In the stalled temp-file writes, the time went into writing the new file (1027 of 1250 ms with 10 windows) and
  the rename (1495 of 1591 ms with 30). Creating and closing the file took 0–2 ms.
- The mapped journal took 1.1 page faults a run with 10 windows (5.8 allocating the same JSON without it) and 0 with
  30 (0.4): the garbage collector's fresh pages, not the view, whose pages are locked in memory.
- The log and the layout (smoke-test P10), 1000 runs, median / max in ms:

  | | Idle | Loaded |
  |---|---|---|
  | Log line appended on the caller's thread (before) | 0.3 / 0.8 | 0.4 / 209 (491 in another run) |
  | `layout.json` saved, temp file + rename (before) | 1.4 / 19.9 | 1.9 / 1278 (2354 in another run) |
  | Log line queued to `BackgroundFileWriter` | 0.0 / 0.2 | 0.0 / 0.2 |
  | Layout save queued | 0.0 / 0.0 | 0.0 / 0.2 |

  The writer's thread caught up 4 ms (idle) and 6 ms (loaded) after the last request.
- With the journal of `main` and a separate PowerShell process writing 4 GB files: the old `HiddenWindowJournal`
  (two temp-file writes) took 474 ms at worst with 10 windows and 68 ms with 30, and a single temp-file write 1.2 s.

## Taskbar order (December 2026)

Same machine, "Combine taskbar buttons: always", "Show my taskbar apps on: taskbar where window is open"; six
windows of six busy processes, 10 runs, both taskbars; median in ms.

| Showing the windows again | Caller held up | All shown | Buttons out of order |
|---|---|---|---|
| `SetWindowPos`, one by one, stacking order (before #18) | 91 | 91 | 10 of 10 (always in stacking order) |
| Async below anchors (since #18) | 1.9 | 26 | 10 of 10 (random) |
| (a) the same, chained: next window posted once the previous one shows | 0 | 87–89 | 0 of 10 |
| (b) since #18, then `DeleteTab`/`AddTab` in order | 1.9 (+13–15 of calls into Explorer) | 21–27 | 1–3 of 10, even 1.5 s later |
| (c) `AddTab` in order before showing | 2.0 (+1.1) | 24 | 10 of 10 |
| Deskswap's `ChangeApplier`, its show chain thread asking for the next show on each window shown | 1.8 | 85.5 | 0 of 10 |
| The same, with its caller kept busy 40 ms after the switch (as the app's UI thread is) | 2.0 | 86 | 0 of 10 |
| An earlier version, polled or only on a 15 ms timer | 2.2–2.5 | 88–93 / 204–208 | 0 of 96 |

- Explorer appends a button whenever a window is shown: a window hidden and shown again goes to the end.
- `AddTab` gives a hidden window no button, so (c) changes nothing.
- (b) races with Explorer's own handling: the same window kept ending up last. Filmed, the buttons only appear
  400–500 ms after the windows show, animating in, and a reordered button can leave a gap.
- (a) serializes the shows: the last window lands after the sum of the apps' times, not the longest one (these
  test apps wait 2–8 ms in every move message). With one app hung, a 50 ms limit per window held the others
  back to 123 ms (30 without chaining); its button lands at the end when it recovers.

## Slide glitches (December 2026)

Same machine, monitors at 120 Hz.

`seams 30`, a 1600×120 strip, 30 slides each:

| Moving the row | Slides showing the desktop through or a picture spilling over |
|---|---|
| First picture first (before) | 0 of 30 |
| First picture first, thread held up 4 ms between the two moves | 3 of 30 (another run: 6 of 20) |
| Last picture first (now) | 0 of 30 |
| Last picture first, held up 4 ms | 0 of 30 |

Covers went up whole every time (no frame with part of the picture missing). Moving both pictures in one
`DeferWindowPos` batch didn't help: each picture's clip (`SetWindowRgn`) can't join the batch, so with the thread held
up an edge strip or a spill onto the neighbour still showed in 4–6 of 20. `DwmGetCompositionTimingInfo` can't tell a
frame drawn between two moves: `cFrame` counts every monitor's compositions and `qpcCompose` is the next composition's
time, so the app logs how long the moves took instead.

`unhide`, hidden as a switch hides it, then shown with the fade off; ms after the show:

| Test window | Hidden for | Visible | Drawn |
|---|---|---|---|
| Edge app window (`--app`, own profile) | 1 s – 10 min | 24–41 | the same frame |
| WebView2 in a WinForms window | 1 s – 10 min | 21–33 | the same frame |

The slide captures the new desktop about 75 ms after the show, so neither would be caught blank. WhatsApp (WinUI 3
hosting WebView2) was seen white in the slide; it wasn't tried, since hiding the owner's windows while their Deskswap
runs would confuse it.

`coverup`, a 1600×120 strip, switches with any frame showing the wallpaper between the cover and the switch:

| Before the switch | After 0.2 s still | 3 s | 15 s | All |
|---|---|---|---|---|
| Nothing (before) | 12 of 18 | 15 of 18 | 6 of 8 | 33 of 44 |
| One frame (`DwmFlush`) | 4 of 18 | 4 of 18 | 1 of 8 | 9 of 44 |
| Two frames | 0 of 30 | 1 of 30 | 1 of 20 | 2 of 80 |
| Three frames (#28) | 0 of 10 | 0 of 30 | 0 of 20 | 0 of 60 |
| Nothing, cover handed over in one `UpdateLayeredWindow` call (now), 120 Hz monitor | 0 of 20 | 0 of 20 | 0 of 20 | 0 of 60 |
| The same, 59.94 Hz monitor | 0 of 20 | 0 of 20 | 0 of 20 | 0 of 60 |

Why the wait was needed: filmed, a cover painted with GDI and made opaque (`SetLayeredWindowAttributes`) reached the
screen 7–32 ms after it went up on the strip, 13–36 ms covering a whole 1080p work area (20 of 20 switches made at
once showed the wallpaper), while a hide asked for right after it vanished sooner. Given its picture with
`UpdateLayeredWindow` (the call copies it: about 1 ms for the strip, 4 ms for a 1080p work area), the cover reached
the screen 3–22 ms after it went up, and never after the hide: the compositor seems to take the picture with the call,
in order with the window changes after it. Deskswap's covers now work that way, and the switch no longer waits three
frames (about 20 ms at 120 Hz). `seams` still passes (0 of 30 slides, last picture first, held up or not; window
regions clip a cover given its content that way too). `slide`, the same machine, 60 runs, median (p90) in ms:

| Before the switch | Pictures | Covers | Total |
|---|---|---|---|
| One monitor, three frames' wait (#28) | 20–22 (22–24) | 21–22 (22–26) | 42 (43–50) |
| One monitor, now | 21–23 (23–25) | 4.4–5 (5–5.5) | 26–28 (28–29) |
| Swap, three frames' wait (#28) | 32 (34–35) | 27 (28–31) | 58 (59–66) |
| Swap, now | 34–37 (37–40) | 10 (11) | 44–47 (46–51) |

## Overview cross-slide frames (December 2026)

The owner's log showed every cross-slide (a switch by shortcut with the overview open) with 8–14 late frames out of
40–55 (about 20 %), worst 25–55 ms, before and after the slide-glitches change. Monitors: `\\.\DISPLAY1` 120 Hz
(primary), `\\.\DISPLAY2` 59.94 Hz, both 1080p.

- `pace`: a block moved every frame runs at 8.3 ms on either monitor (5–6 % late, 3 % on the 120 Hz screen's
  picture), so the mixed refresh rates aren't the cause. With nothing for WPF to draw, `Rendering` comes every
  15.4 ms: a timer of about 60 Hz, not the screen's rate. Moving the slower monitor's block only once per its refresh
  made it worse (45 % late): each frame without a change falls back to that timer.
- `overview`, before: 27 % late on both monitors, as in the owner's log. Every `Rendering` gap of a cross-slide:
  8.3 ms while the tiles slide (about 300 ms), then 15–16 ms with gaps up to 37 ms for the next 200 ms, the
  live previews' fade-in, stepped from `Rendering` though only the previews change. One more missed frame about
  50 ms in: the watch for undrawn windows taking its first pictures (`PrintWindow` with full content, drawn by the
  compositor); with `DESKSWAP_BENCH_NOPICTURES=1` it was gone (0 late). Starting the watch right after a
  composition (`DwmFlush`) didn't help.
- After (fade on the preview thread; the watch starts once the slide stops moving): 0 late in 30 cross-slides with
  2 windows a desktop (worst 11.3 ms), 2 late in 24 with 6; the fade logs 27 frames in 216 ms, 0 late.
- To an empty desktop (#35; the bench had always had windows arriving): 6–8 late in each cross-slide, on both
  monitors. Only the leaving tiles move, and on the decelerate curve they are off the monitor about 200 ms in; the
  rest of the 300 ms had nothing for WPF to draw, so `Rendering` came on its 15 ms timer. Coming back, the arriving
  tiles start a monitor's width away, and the first frame or two had nothing to draw either. Leaving tiles now go
  once off the monitor, and arriving ones with nothing leaving start where the first reaches the screen. Two runs of
  30 switches a monitor: to empty 40–45 late → 0–1 (at most 1 in a slide), to windows 14–29 → 0–6 (at most 1).
  Both monitors at 60 Hz: `main` 10–11 late to empty, gaps up to 58 ms; after, 0. With only the left monitor at
  60 Hz the frame gaps stay 8.3 ms: WPF's clock follows the primary.
- Removing the shown desktop with the overview open: 2–3 late frames at the start of its slide at 120 Hz (`main`
  up to 6), 0 at 60 Hz. Not the strip: they stay with the strip not updated at all.
- The "key to switch" (the queue of the switch's log line) is 15–22 ms here, 11–30 ms in the owner's log: the
  switch waits for the frame after the one that draws the pictures under the previews, which has nothing for WPF to
  draw, so it comes on that 60 Hz timer.

## Undrawn check (December 2026)

`undrawn 5`, the owner's windows on screen. Measured at full size, a small Store window (ApplicationFrameHost,
mostly thin text on a plain page) looked undrawn in 5 of 5 rounds: its card picture had 35 cells with detail, the
full-size capture only 20, the rest falling between the points measured. At the card picture's size: 0 of 5. A
fresh Notepad and a dark Terminal: 0 of 5 either way.

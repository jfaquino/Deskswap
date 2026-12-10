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
| `taskbar-shared [n]` | An app with a window on each of two desktops, plus a window never hidden between buttons, switched n times each way through Deskswap's `ChangeApplier` with `KeepSharedButtons` off and on (design §9). Both desktops' buttons stand `0 1 x`. The children run from their own copies of the executable, so the app IDs Deskswap reads are their paths. On the owner's machine: off, 20 of 20 switches came back `1 0 x`; on, 0 of 20 out of order. `DESKSWAP_BENCH_VERBOSE=1` prints each wrong order. |
| `journal [n]` | What a journal write costs (design §8): `HiddenWindowJournal` as a switch uses it, and a temp file replaced with and without a forced flush to disk, or overwritten in place, for 10 and 30 windows. |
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

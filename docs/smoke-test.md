# Smoke test

A reusable checklist for a milestone's smoke test on a real machine: every item of the edge-case checklist
([design.md](design.md) §13) plus a pass over the features of the milestone ([overview-ux.md](overview-ux.md)). Copy
the results columns for a new run; keep the steps.

Each item is in one of four buckets:

- **(a) Unit test:** covered by a test in `tests/`, run with `dotnet test`.
- **(b) Bench:** checked with `tools/Deskswap.CaptureBench` (or another tool) without anyone at the screen.
- **(c) On screen:** needs the real desktop: a person at the machine, or a script driving it (see "Driving the
  on-screen steps by script").
- **(d) Later milestone:** not built yet; skipped with the milestone named.

## Runs

| Run | Date | Commit | Machine | Who |
|---|---|---|---|---|
| M3 | 2026-12-10 | `505c155` (main), Release | Windows 11 Pro 26300, two 1920×1080 monitors (left `\\.\DISPLAY2`, right `\\.\DISPLAY1`, primary), both pacing about 8.3 ms (no 60 Hz monitor), RTX 4060 Ti, taskbar "combine: always", "show apps on the taskbar where the window is open" | A Claude session drove every on-screen step by script, judged from the log and window state. Owner: started Deskswap, approved the UAC prompt, one real key press (focus check) and one real click (S1.15). |
| M4, part 1 of 3 | 2026-12-28 | `1c6601a` (main), Release | The same PC and monitors, Windows 11 Pro build 26300, keyboard US-International, taskbar as before, with Deskswap's overview button pinned | A Claude session, by script, judged from the log, the files, UI Automation and window positions. Owner: approved the run and one Explorer restart. Results: [M4 run](#results-of-the-m4-run). |
| M4, part 2 of 3 | 2026-12-28 | `1c6601a` (main), Release | The same | A Claude session, by script, judged from the same data **and from screenshots of both monitors that it looked at**. Owner: approved and signed in for each sign-out and the restart, answered Windows' permission prompts. Results: [Part 2](#part-2-sign-out-restart-administrator-start). |
| M4, part 3 of 3 | 2026-12-28 | `1c6601a` (main), Release | The same | As part 2. Owner: unplugged the left monitor's cable and plugged it back in when asked. Results: [Part 3](#part-3-starting-with-a-monitor-missing). |

Result: **pass**, **fail** (with an issue draft below), **partial**, or **skipped** (with the reason).

## Before you start

1. Close nothing: Deskswap is meant to be tested with the windows you work with. Have at least: Chrome (two
   windows), File Explorer, Notepad, Calculator (a Store app), WhatsApp or another WebView2 app if you use one, and a
   video you can play full screen.
2. Build a Release of the commit under test, from the repository root:

   ```powershell
   dotnet build -c Release src\Deskswap.App
   ```

3. Start it from your own terminal, or from a script by WMI (below). Not from a terminal inside the Claude app: a
   process started there sees a virtualized copy of `%LOCALAPPDATA%`, so its log and journal aren't the real ones.

   ```powershell
   Start-Process .\src\Deskswap.App\bin\Release\net10.0-windows\Deskswap.exe
   ```

4. After each batch, copy the log where the reviewing session can read it (`*.log` is ignored by git):

   ```powershell
   Copy-Item $env:LOCALAPPDATA\Deskswap\deskswap.log .\smoke-run.log -Force
   ```

5. Exit with the tray icon → **Exit** when done (it shows every hidden window first). Never end it from Task
   Manager except in the kill tests (S2.10, S2.11).

### Driving the on-screen steps by script

The M3 run was driven this way, so the steps are repeatable and judged by the log rather than by eye.

- **Input:** `SendInput` from a process that runs outside the Claude app's sandbox reaches Deskswap's keyboard hook
  (same session, medium integrity). Keys, clicks and drags all work, the taskbar included (absolute mouse moves).
  From inside the sandbox they don't arrive.
- **Focus under injected input:** Deskswap's focus after a switch often logs "focus failed" with injected keys,
  never with real ones. Windows only grants the foreground to a process that just received real input. In the M3
  run one real key press gave "focus direct". Don't read "focus failed" in a scripted run as a bug.
- **The log:** a script inside the Claude app reads a stale, virtualized copy. Copy the real file through a process
  started by WMI, which runs outside the package:
  `Invoke-CimMethod Win32_Process -MethodName Create -Arguments @{ CommandLine = 'cmd /c copy /y "%LOCALAPPDATA%\Deskswap\deskswap.log" "<dest>"' }`.
  Start Deskswap the same way.
- **Window state:** `IsWindowVisible` together with the DWM cloaked flag, `GetWindowRect`, `MonitorFromWindow`, the
  owner, and the foreground window. Taskbar buttons are read through UI Automation (buttons whose AutomationId starts
  with "Appid: ").
- **Screenshots** (`CopyFromScreen`) **do show** the settled overview, the desktop indicator, the paused message and the
  Settings window (seen in the M4 run). Windows of Deskswap's are left out of captures only for moments. A picture of a
  slide in progress was not tried again: in the M3 run it showed the real desktop under it. Windows' "apps are preventing
  you from signing out" page and its permission prompts can't be captured, and no program can be started while the
  first one is up.
- **A Store app's window** belongs to `ApplicationFrameHost`: `Get-Process CalculatorApp` has no window title even while
  Calculator is open. Look for the window itself.
- **Windows PowerShell 5.1** compiles only C# 5 in `Add-Type`: no `=>` members, no `$"..."`, no `out var`.

## (a) Unit tests

`dotnet test -c Release` from the repository root. M3 run: 324 passed, 0 failed.

| § 13 item | Tests | M3 result | Note |
|---|---|---|---|
| Swap between monitors of different size or DPI: scaled and clamped | `WindowGeometryTests.Relocate_*` (5), `DesktopPoolSwitchingTests.GoTo_desktop_shown_on_other_monitor_swaps_and_windows_travel` | pass | The on-screen half is S2.3 (skipped). |
| Next/previous skip desktops shown elsewhere and stop at the ends | `DesktopPoolSwitchingTests.GoToNext_skips_desktop_shown_on_other_monitor`, `GoToNext_at_the_end_reports_edge_and_changes_nothing`, `GoToNext_reports_edge_when_all_following_desktops_are_shown_elsewhere`, `GoToPrevious_skips_shown_desktops_and_stops_at_the_start` | pass | On screen: S1.4. |
| Removing a shown desktop, a hidden one, and the last one allowed | `DesktopPoolLifecycleTests.RemoveDesktop_hidden_moves_its_windows_to_target_desktop_and_shows_them`, `RemoveDesktop_shown_switches_to_previous_free_desktop_and_merges_windows`, `RemoveDesktop_shown_uses_next_free_desktop_when_none_before_it`, `RemoveDesktop_below_monitor_count_is_not_allowed` | pass | On screen: S1.16, S1.21, S2.7. |
| Go to N when N doesn't exist | `DesktopPoolSwitchingTests.GoTo_missing_number_reports_not_available` | pass | On screen: S1.5. |
| Monitor unplugged: hidden, recoverable, back on reconnect | `DesktopPoolMonitorTests.Disconnecting_hides_the_desktop_and_keeps_it_in_the_pool`, `Windows_moved_by_Windows_after_a_disconnect_stay_on_their_desktop_and_are_hidden`, `Reconnecting_gives_the_monitor_its_desktop_back_from_wherever_windows_are`, `Hold_mode_*` | pass | On screen: S2.12 **failed** (issue 3); **passed** after #34, which added `WindowPlacementsTests`, `WindowPutBackTests` and two `Windows_*_by_Windows_after_a_disconnect_*` tests. |
| Dock/undock: monitor count and `\\.\DISPLAYn` names change | `DesktopPoolMonitorTests.A_new_monitor_with_no_free_desktop_gets_a_new_one`, `Reconnecting_after_the_desktop_was_taken_uses_the_lowest_free_desktop`, `Remembered_monitors_survive_a_snapshot_round_trip`; `MonitorLayoutTests.*` | pass | On screen: S2.12 (count only), S2.13 skipped. |
| Window handle reused by a new window | `DesktopPoolWindowTests.Windows_with_the_same_handle_but_another_process_are_different`, `HiddenWindowJournalTests.Same_handle_from_another_process_is_a_separate_entry` | pass | Can't be made to happen on demand. |
| An app shows its own hidden window: activation switches | `DesktopPoolActivationTests.*` (6), `ChangeApplierSummonTests.*` (5) | pass | On screen: S1.12, S1.13. |
| An app that re-shows itself right after being hidden doesn't ping-pong | `DesktopPoolActivationTests.Windows_that_may_not_activate_are_hidden_instead`, `Enforce_mode_hides_instead_of_switching`, `When_two_hidden_desktops_ask_at_once_the_foreground_window_wins` | pass | On screen: S1.13 (a script re-showing a hidden window three times). |
| Moving the focused window to the next desktop: it follows | `DesktopPoolMoveAndPinTests.MoveWindowToNext_moves_it_and_the_monitor_follows`, `MoveWindowTo_hidden_desktop_follows_the_window` | pass | Focus and stacking are on screen: S1.8. |
| Undrawn window detection (the slide's wait) | `WindowDetailTests.*` (11) | pass | On screen: S2.1 (partial). |
| Corrupt journal is kept as a backup | `HiddenWindowJournalTests.Corrupt_file_is_quarantined_not_deleted` | pass | `settings.json` itself is M4. |

## (b) Benches

Run from the repository root with Deskswap not running. Each briefly shows test windows or a colored strip.

| § 13 item | Command | M3 result | Note |
|---|---|---|---|
| A slide whose thread is held up never shows the desktop between its pictures | `dotnet run -c Release --project tools/Deskswap.CaptureBench -- seams 30` | pass | Two runs. Last picture first, held up 4 ms: 0 seam frames in 60 slides. But 3 of those 60 slides showed the desktop for one frame at an **edge** (2 + 1 frames), where the README's run had 0 in 30; not held up: 0 in 60. The old order, held up: 15 and 6 of 30. Polish P1. |
| Switching after the screen sat still never flashes the wallpaper | `$env:DESKSWAP_BENCH_FLUSHES='2,3'; dotnet run -c Release --project tools/Deskswap.CaptureBench -- coverup 20` (the default `0,1` doesn't include Deskswap's wait of 3 frames) | pass | Waiting 3 frames (Deskswap's): 0 of 60 switches, idle 0.2 / 3 / 15 s. 2 frames: 1 of 60. 1 frame: 15 of 60; at once: 39 of 60. |
| Cross-slide: 0–1 late frames on the 120 Hz and the 60 Hz monitor | `dotnet run -c Release --project tools/Deskswap.CaptureBench -- overview 30` (covers both screens for about 20 s each) | pass | 30 cross-slides a monitor, 2 windows a desktop: `DISPLAY2` 1 late of 1165 frames, `DISPLAY1` 2 late of 1162; worst gap median 9.0–9.1 ms; key to switch 19–21 ms. Both monitors paced about 8.2 ms here, so there was no 60 Hz half. On the real desktop the cross-slide failed (S1.19). |

## (c) On screen

Two sittings of about 20 minutes, least disruptive first. "Left" and "right" are the two monitors; the mouse
decides which monitor a shortcut acts on (the target monitor, design §3.3), so keep it on the monitor named. Times
in the notes are from the M3 run's log (2026-12-10).

Set up before S1: on the **right** monitor, put WhatsApp (or any WebView2 app: Teams, the new Outlook) on a desktop
of its own (desktop 3: `Win+Ctrl+D` adds one), go back with `Win+Ctrl+←`, and don't visit desktop 3 until S2.1. It
needs to be away for at least 5 minutes.

### Sitting 1: switching, overview, windows (about 20 min)

| # | Do | Expect | M3 result | Note |
|---|---|---|---|---|
| S1.1 | Start Deskswap (above). | Tray icon. Log: "Started with 2 monitors and N desktops." No window moves or vanishes. | pass | 15:09:31 "Started with 2 monitors and 6 desktops." |
| S1.2 | Mouse on the left monitor: `Win+Ctrl+→`, then `Win+Ctrl+←`. | The left monitor slides left, then right (350 ms); the right monitor doesn't move. Pill at the top center of the left monitor: "Desktop 2" with dots. The taskbar stays put. | pass | Over the whole run: 121 slides, 94 with 0 late frames, 11 with 1, 16 with 2–9 (the worst ones with The Finals running, S2.6). One monitor (114 slides), median: key to covered 44 ms, key to switch 47 ms (p90 58), the switch itself 3.4 ms (max 25). The first switch after start: 91 ms. |
| S1.3 | Same, five times quickly, and once holding `Win+Ctrl+→`. | Slides carry on, no wallpaper flash, no old window flashing in, no blank (white or dark) window sliding in. | pass | "Switch (slide carried on)" at 15:18:18–19. Holding the key switches once: by design, the matcher swallows auto-repeat (`ShortcutMatcherTests.Auto_repeat_is_swallowed_without_repeating_the_action`), though design §6.2 says "pressed repeatedly or held" (polish P7). No flash: see the coverup bench. Blank windows: S2.1. |
| S1.4 | On the left monitor go to the last desktop and press `Win+Ctrl+→` again; go to the first and press `Win+Ctrl+←`. Then with the right monitor showing desktop 2, from desktop 1 on the left press `Win+Ctrl+→`. | At the ends: the pill only (no slide, nothing changes). Next skips the desktop the right monitor shows. | pass | Next at the last desktop and previous at the first changed nothing; next skipped the desktop shown on the right. |
| S1.5 | `Win+Ctrl+9` (with fewer than 9 desktops). | A pill says there's no such desktop; nothing switches. | pass | Nothing switched; the pill appeared 36 ms after the key. |
| S1.6 | Left monitor: `Win+Ctrl+2` while the right monitor shows desktop 2. | A swap: both monitors go black and the two desktops cross to the other monitor, the one arriving under the mouse in front. Windows land at the same relative place. | pass | Windows crossed by exactly ±1920 px, maximized stayed maximized, 0 late frames on both monitors, swapping back put everything back. But the swap's switch took 62.6 and 65.8 ms, over §12's 50 ms (P2). |
| S1.7 | Maximize Chrome, minimize Notepad, on one desktop. Switch away and back, swap that desktop to the other monitor (`Win+Ctrl+N`), swap it back. | Chrome comes back maximized on the right monitor each time; Notepad stays minimized (its taskbar button there) and restores normally. | pass | Maximized and minimized kept through a switch and a swap there and back. |
| S1.8 | Click into Notepad, `Win+Ctrl+Shift+→`. Type a few letters. | The monitor slides to the next desktop with Notepad on it, on top, and the letters go into Notepad. | pass | Notepad followed, stayed in front and on top. The typed letters couldn't be checked (Windows 11 Notepad shows no `*` in its title). The taskbar check then logged a mismatch for the moved window (P3). |
| S1.9 | In Notepad, open **File → Open** (leave the dialog open). Switch away and back. | The dialog leaves and comes back with Notepad, still in front of it. | **fail** | The Open dialog (`#32770`, owned by Notepad) stayed on screen on the desktop switched to, while Notepad was hidden. Issue 1. |
| S1.10 | Taskbar order: on one desktop with Chrome, Explorer, Notepad, Calculator, drag one taskbar button to a new place. Switch away and back three times. | Buttons come back in the order you left them, your drag included. Log: "Taskbar order learned …", then "Taskbar order check …: as expected." | pass | Without a drag, the order was kept in every round. Terminal dragged before Steam: learned at 15:47:35, kept in 2 of 2 rounds. A button dragged in front of Chrome or Sticky Notes (pinned apps) isn't kept: Windows puts it back after them, and Deskswap then learns Windows' order (P4). |
| S1.11 | Calculator (a Store app) on desktop 2 of the left monitor; go to desktop 1. | Calculator's button stays on the taskbar while it's hidden (known limit, design §7). | pass | |
| S1.12 | Click Calculator's taskbar button from desktop 1. | The monitor slides to desktop 2 and Calculator is in front. Log: "Brought to the front while hidden …". | pass | "Brought to the front while hidden (its taskbar button?): Calculator. Following it to its desktop."; Calculator in front. |
| S1.13 | Activation by an app: with Chrome on a hidden desktop, click a link in another app (or a notification of an app whose window is hidden). | The monitor switches to that window's desktop (no slide for an app's own request) and the window is in front. | pass | Another process called `ShowWindow` + `SetForegroundWindow` on a hidden Notepad: its desktop was shown. Ping-pong guard: the 1st and 2nd re-shows within 10 s were followed, "Window 30BDC keeps showing itself; not following it for 60 s" was logged, and the 3rd was hidden again on its desktop. |
| S1.14 | `Win+Tab`; then `Win+Tab` again. `Win+Ctrl+↑`; `Esc`. Tray icon left-click; click empty space. | The overview opens on both monitors at once (windows shrink to tiles, wallpaper blurs) and closes by each way. Right-click on the tray icon still shows the menu. | pass | Each way opens and closes it on both monitors. 27 openings took 281–289 ms with 0–7 late frames; at 15:26:01.978 one stalled 154 ms on both monitors (P5). The tray menu works (S2.9, S2.14). |
| S1.15 | `Win+Ctrl+↓` with Chrome focused. | Every Chrome window on every desktop, grouped by desktop. Click one on a hidden desktop: that desktop is shown and the window focused. | **fail** | The view is right: Notepad's windows grouped under "Desktop 3 · On this monitor" and "Desktop 4". But clicking the Desktop 4 window goes there and straight back to desktop 3: "Brought to the front while hidden …: Untitled - Notepad. Following it to its desktop." Twice by script, and once more with the owner's own real click (15:55:18). Issue 2. The header shows "Notepad.exe" (P6). |
| S1.16 | Overview: point at the strip (it expands to cards). Click `+`; `Ctrl+N`. Double-click a new card's name, type "Test", `Enter`. Drag that card to the first place. Point at it and click its `×`. | A desktop is added each time (card grows in); the name shows on the card and in the pill later; the card moves and the others slide aside; × removes it (card shrinks away). | pass | Cards shrink a size step as desktops are added; names under cards hide from the first size step on (by design, overview-ux §3.1). |
| S1.17 | Overview: drag a window tile onto another desktop's card; onto `+`; into the other monitor's window area. | The window moves there each time; the view never switches while dragging; the target card highlights; the card picture updates at once. | pass | All three; onto `+` made a new desktop holding the window. |
| S1.18 | Overview: click another desktop's card. Then open it again and press `2`. | Zoom: the chosen desktop's windows grow from the card into place, wallpaper sharpens in place, desktop icons fade in; nothing jumps at the end. | pass | Zoom by click: 36 frames, 3 late; by digit: 1 late. |
| S1.19 | Overview open: `Win+Ctrl+→` and `Win+Ctrl+←`, on each monitor, a few times. | The window area cross-slides; arriving tiles fade into live previews without popping; the strip's highlight moves. Log: "Preview motion" lines with 0–1 late on both monitors. | **fail** | "Preview motion": 0 late. But "Overview cross-slide": 1–4 late with windows arriving, and 10–12 late of 28–30 frames to an empty desktop, on both monitors. Issue 4. |
| S1.20 | Pin: focus Notepad, `Win+Ctrl+Shift+P`; switch desktops on its monitor; unpin with the overview's pin button. | Pill "Window pinned to every desktop"; Notepad stays through switches; after unpinning it stays on the desktop shown. | pass | The overview showed the pin filled; Notepad stayed through switches; after unpinning it was hidden with its desktop. The taskbar check logs a mismatch for the pinned window (known, design §9; P3). |
| S1.21 | `Win+Ctrl+D`, then `Win+Ctrl+F4` on that empty desktop. | Add slides to the new desktop; remove goes back without a slide. | pass | |
| S1.22 | Copy the log (above). | | pass | |
| S1.23 | Settings (since M4, #50): tray → **Settings…**. On Desktops, choose the right monitor and click the desktop the left one shows; drag it back; rename, move and remove a new desktop from its `…` menu. Turn the slide off on General and switch. `Esc`. | The two desktops trade places and Settings stays in front. The pictures show the real windows, never Settings itself. No slide while it is off, also after a restart. | not run | Added after the M3 run. Driven by script on 2026-12-28: pass. |

### Sitting 2: harder cases, then the disruptive ones (about 20 min)

| # | Do | Expect | M3 result | Note |
|---|---|---|---|---|
| S2.1 | Right monitor: go to desktop 3 (WhatsApp, away 5+ minutes). Do it two more times after 2–3 minutes away. | WhatsApp slides in drawn, never white. Log: the slide line says "Taken n times … until the windows in it had drawn" or names what wasn't drawn ("Plain in it …"). | **partial** | The wait works: 27 slides waited and took the new desktop again once its windows had drawn. Back on desktop 3 after 3 minutes away (15:36:41), Chrome's page was still blank under the slide 370 ms after the key and drawn by 500 ms; the slide waited 336 ms and slid it in drawn. But 8 of 121 slides hit the 300 ms limit and "slid in as it was": WhatsApp in 5, Terminal in 5, also Notepad, Explorer, Chrome and Steam, sometimes after only 2–20 s away. Issue 5. |
| S2.2 | The same in the overview: leave desktop 3 for a few minutes, open the overview, click desktop 3's card; and once with the overview open, `Win+Ctrl+→` onto it. | Its previews never show white or dark in the zoom or cross-slide. | skipped | Needs an eye. The overview is left out of screen captures, so a script can't see a white preview, and no log line says so. |
| S2.3 | Mixed DPI (optional): Settings → Display → right monitor → Scale 125%. Swap a desktop with windows between the monitors (`Win+Ctrl+N`) and back. Set the scale back. | Windows land scaled and inside the monitor, not cut off. Known: they rescale just after the zoom/slide. | skipped | Both monitors are 1920×1080 at the same scale, and changing the owner's display scale was left out of the scripted run. The unit tests cover scaling and clamping. |
| S2.4 | A slide cut short: hold `Win+Ctrl+→` and press `Win+Ctrl+2` during it; and switch while an app opens a window (start Notepad from Run and switch at once). | The slide stops, the desktop shows as it is. Log: "Desktop slide (cut short by …)". | pass | "Desktop slide (cut short by the overview)" (`Win+Tab` 150 ms into a slide, 15:33:41). "… (cut short by a switch to the desktop of Untitled - Notepad (it showed itself))" (15:35:40). A second switch during a slide carries on instead, as designed ("Carried on through 1 more switches"). A new window opening, or a window moved by its app, during a slide left it running. |
| S2.5 | Full screen: Chrome `F11` on the left monitor, switch away and back; a YouTube video full screen, same. | The whole monitor slides (no band left standing). The taskbar may come back over the slide when leaving. | **partial** | Chrome `F11` (right monitor, `[0,0,1920,1080]`): hidden and back full screen, same rectangle, slides 1–2 late. Whether the whole monitor slid can't be seen by script. Chrome's "Restore pages?" bubble and its full-screen toast were still on screen 150 and 300 ms after leaving (under the slide). Whether they stayed after it wasn't checked; likely issue 1. The YouTube video wasn't run. |
| S2.6 | Full-screen game (exclusive mode if you have one; else borderless "fullscreen windowed"): start it on the left monitor, switch desktops on the right monitor while it's in front, `Win+Ctrl+→` and back on its own monitor, `Alt+Tab` out and back in. | The game keeps its mode (no flicker to windowed, no crash, input still works after coming back); it may stutter as a slide passes or show a stale picture in it. The whole monitor slides. | **partial** | The Finals, borderless, on the right monitor (launched through Steam; window after 139 s). The other monitor's switches left it untouched and in front. On its own monitor it was hidden and came back at the same rectangle, running and drawing (screenshot). With the game running, slides had 9, 6, 2 and 4 late frames, and the return slide had the game and every other window "Not drawn yet … (#000000)", slid in as it was (15:40:55). `Alt+Tab` and input after the return weren't tested; exclusive mode stays untested. |
| S2.7 | Removing desktops: with 4+ desktops, from the overview remove a hidden one with windows, then the shown one, then keep removing until two are left (one per monitor). | Windows of a removed desktop merge into the one that takes its place. With two left the `×` is gone/disabled (tooltip); `Win+Ctrl+F4` shows a pill and nothing happens. | pass | With test Notepads on desktops 4 and 5. Removing the hidden one moved its Notepad onto the shown desktop. Removing the shown one cross-slid to desktop 3 with both Notepads. At two desktops no `×` shows on either card, and `Win+Ctrl+F4` shows "Each monitor needs a desktop". The owner's 6 desktops were put back afterwards. |
| S2.8 | Elevated: open Terminal **as administrator**. Switch desktops with the mouse on its monitor while it is in front; click another window and switch. | It stays visible on every desktop. A one-time tray tip about administrator windows. With it in front, shortcuts don't work and a panel says so on that monitor. | pass | An elevated PowerShell console. With it in front, `Win+Ctrl+→` did nothing and "An app running as administrator is in front (ConsoleWindowClass); Windows doesn't pass its keys to Deskswap's shortcuts." was logged once. With Steam in front, the switch ran and the console stayed visible. The panel itself is left out of captures. |
| S2.9 | Emergency: `Win+Ctrl+Shift+F12`; again. Then tray → **Show all windows and pause** → **Resume**. | Every window shows and Deskswap pauses (shortcuts go to Windows); the second press resumes. | pass | With desktop 3 hidden, the key showed its windows ("Paused; showed 6 hidden windows.", 6 of the 7 watched) and pressing again hid them again ("Resumed."). The tray menu items: "Paused" / "Resumed" at 15:32:13 / 15:32:17, with nothing hidden at the time. |
| S2.10 | Kill test, watchdog: have windows on hidden desktops on both monitors. Kill only the main process (the watchdog is the same exe started with `--watchdog`): `Get-CimInstance Win32_Process -Filter "Name='Deskswap.exe'" \| Where-Object { $_.CommandLine -notlike '*--watchdog*' } \| ForEach-Object { Stop-Process -Id $_.ProcessId -Force }` | Within a second or two every hidden window shows. Log: "Watchdog restored n hidden windows." | pass | 11 of 11 watched windows visible 249 ms after the kill; "Watchdog restored 10 hidden windows." The watchdog then exits. |
| S2.11 | Kill test, restart: start Deskswap again, hide windows again (switch so both monitors have hidden desktops with windows). Kill both processes, watchdog first: `Get-CimInstance Win32_Process -Filter "Name='Deskswap.exe'" \| Sort-Object { $_.CommandLine -notlike '*--watchdog*' } \| ForEach-Object { Stop-Process -Id $_.ProcessId -Force }`. Windows stay hidden. Start Deskswap. | On start every hidden window shows. Log: "Recovered n hidden windows at startup." | pass | After the kill, 0 of 11 visible. 356 ms after the start, all 11 were visible: "Recovered 10 hidden windows at startup.", then "Started with 2 monitors and 6 desktops." |
| S2.12 | Monitor unplug (optional): with windows on both monitors' desktops, unplug the right monitor's cable (or Win+P → "PC screen only"), wait 10 s, plug it back (Win+P → "Extend"). | The right monitor's windows don't pile onto the left; they come back on the right with their desktop on reconnect. Log: "Displays are changing …", "Monitors changed: now 1/2". | **fail** | `DisplaySwitch.exe /internal` (turns off the left, non-primary monitor), 10 s, then `/extend`. The 4 left-monitor windows didn't pile onto the right; Deskswap hid them. But after reconnect they came back **minimized**, and restoring them put them on the right monitor. With Deskswap paused, Windows alone brought all 4 back in place, restored. Issue 3. |
| S2.13 | Dock/undock a laptop (optional; needs a laptop). | Monitor count and names change; desktops follow their monitors. | skipped | No laptop. Monitor count changes: S2.12. |
| S2.14 | Exit from the tray, copy the log. | "Exited; showed n hidden windows." Every window visible. | pass | With desktop 3 hidden: "Exited; showed 10 hidden windows.", 7 of 7 visible, no Deskswap process left. |
| S2.15 | Sign out (since M4, #49): draw something in Paint, don't save, and put it on a hidden desktop. Start menu → your account → **Sign out**. When Paint asks to save, cancel (if Windows shows "This app is preventing you from signing out", press **Cancel** there first). | Paint and its "Save?" prompt are visible. After cancelling, the desktops are as before and Paint is hidden again. Log: "Session ending: saved the layout, showed n hidden windows (sign-out).", then "Session end cancelled; resumed." | **fail** | 2026-12-28, for real, twice: the hidden windows are shown, but Deskswap exits before the sign-out is cancelled and doesn't come back (issue M4-3). Simulated before that by sending the messages to Deskswap's own window (title "Deskswap session end"); never broadcast them. |
| S2.16 | Start with Windows (since M4, #51), without signing out. Settings → General → turn on "Start Deskswap with Windows"; look at `Deskswap` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Turn it off for Deskswap in Windows' Settings → Apps → Startup and go back to Deskswap's settings. Turn it on again there, then off in Deskswap. | The value is the quoted path and `--startup`. Off in Windows: General shows it off, says why, and has a button to that page; no restart or reopening needed. Off in Deskswap: the value is gone, and other apps' values are untouched. | **pass** | Added after the M3 run. 2026-12-28, by script, with other apps' entries unchanged. Start Deskswap by WMI: from inside the Claude app it sees a private copy of the registry. Go back to Settings with a real click: a scripted focus change isn't always seen, and the page then catches up within 2 s. |
| S2.17 | A real sign-in: turn it on, check that the monitors have a desktop to switch to, sign out and back in. | Deskswap runs with its icon in the tray, and shortcuts work. Log: "Started by Windows at sign-in." If Explorer was slow: "Tray icon: … adding it again until it does.", then "on the taskbar at check n". | **pass** | 2026-12-28, after a sign-out (O2) and after a restart (B1). The tray icon was found by UI Automation; it is in the hidden part of the tray. After a third start of the PC that part happened to be open, and the picture shows the icon. |
| S2.18 | Start as administrator (since M4, #55), without signing out. Settings → General: turn on "Start as administrator", say **No** to Windows; turn it on again and say **Yes**. Look at the task `Deskswap startup <SID>` and the Run value. Disable the task in Task Scheduler (as administrator) and go back to Settings. Turn it on again, then off. | No: the switch goes back to off, with "Nothing changed". Yes: one question; the task is there, the Run value is gone, both switches are on. Disabled: the switch is off within 2 s and the text says why. Off: no task, and the Run value is back. Log: "Start as administrator: not turned on, the user declined…", "turned on.", "turned off." | **partial** | 2026-12-28: turned on with **Yes**, and off, pass (A1, A2). Saying No and disabling the task were not repeated; they passed by script at `b3611f0`. The owner has to answer Windows' question. |
| S2.19 | A real sign-in as administrator: with S2.18's option on, sign out and in. Open Terminal as administrator and press `Win+Ctrl+→` in it. Restart Explorer from Task Manager. | Tray icon there, without "Restart as administrator"; the shortcut works; the desktops are back; Deskswap has normal priority. The icon comes back after Explorer restarts. Log: "Started by Windows at sign-in, as administrator (by the scheduled task)." | **pass** | 2026-12-28 (A1, A2), with Character Map as the administrator window. A script needs to run as administrator to see Deskswap's windows or send keys then. |
| S2.20 | A standard user opens Settings → General. | No "Start as administrator". | not run | The rule has unit tests (`StartupChoicesTests`). |

## (d) Later milestones

These were M4's when the list was made. They ran in the [M4 run](#results-of-the-m4-run).

| § 13 item | How | M3 result | M4 result |
|---|---|---|---|
| Reboot: layout restores within the restore period | Restart the PC with the owner's apps on several desktops | skipped: M4 | **pass**: passes after a simulated restart (R1–R7). After the real restart (B1) every window that was opened again went back. A new window after the restore period stays where it opened (C3, without a restart). Few of the owner's apps were open |
| Two windows of the same app with different titles restore to their own desktops | Three Chrome windows on desktops 3, 4 and 5 | skipped: M4 | **pass**: after a simulated restart (R1, R4), a sign-out (O2), a real restart (B1) and an administrator sign-in (A1) |
| Corrupt `settings.json`: backup and defaults; shortcuts not lost on upgrade | Garbage in `settings.json` → the last good copy; garbage in its `.bak` too → the defaults. Unit tests: `BackedUpFileTests.*`, `SettingsJsonTests.*`, `ShortcutBindingsTests.*` | skipped: M4 | **pass** (G9–G10). The upgrade merge by unit tests |
| A shortcut already registered by another app: report the conflict in Settings | A test tool holds `Ctrl+Alt+K`; record it in Settings → Shortcuts | skipped: M4 | **pass** (K3) |

## Results of the M4 run

**M4 can't be closed yet:** three checks fail. All three parts ran on 2026-12-28 at `1c6601a`.

- **Fail:** a cancelled sign-out leaves Deskswap closed (S2.15, issue M4-3).
- **Fail:** "Minimized windows: app icon" still shows their last content (G2, issue M4-2).
- **Fail:** started with a monitor missing and that monitor connected later, desktops shown on it leave their windows on the
  other monitor (C5, issue M4-6).
- **Missed target:** some switches take over 50 ms, mostly the first after a start (issue M4-1).
- **To decide:** a Windows permission prompt can make a monitor switch to a hidden Store app's desktop (issue M4-4).
- **Open question:** a Store app hidden while Explorer restarted lost its taskbar button (seen once, issue M4-5).
- **To decide:** a window that waited for its monitor comes back on it, but not where it was (C4, issue M4-7).
- **Not proved:** a monitor that is missing when the PC itself starts.
- **Skipped:** the check with Telegram on the main taskbar (T1).

Deskswap's data was backed up before and put back after each script, checked by hash. Every window of the owner's was
where it had been after each script (not compared after the Explorer restart).

### Settings: General and `settings.json` (#47, #50, #51)

| # | Check | Result | Note |
|---|---|---|---|
| G1 | Slide animation off | **pass** | No slide logged from the next switch on; 2 slides in the 2 switches before. |
| G2 | Minimized windows: app icon | **fail** | The choice is saved at once and kept after a start, but in the overview a minimized window still shows its last content, the same as with "Last content" (seen in a picture; issue M4-2). |
| G3 | Overview button off and on | **pass** | Off: gone from both taskbars in 31 ms, only the owner's pin left. On: back in 47 ms. |
| G4 | Restore period, and putting windows back off | **pass** for the setting | Saved at once, and the period is grayed out while it is off. A restore with these values was not run. |
| G5 | Start with Windows on and off | **pass** | The Run value is the quoted path and `--startup`; off removes it. A real sign-in: O2 and B1. |
| G6 | Start as administrator | see part 2 | A1 and A2 below. At `b3611f0` a script passed 23 of 23 checks without signing out. |
| G7 | Exit and start with every choice changed | **pass** | The page and the file say the same as before; no slide and no overview button after the start. |
| G8 | `Esc` closes Settings; opened again from the tray while covered, the same window comes forward | **pass** | |
| G9 | Garbage in `settings.json` | **pass** | Log: "Settings file was corrupt and was moved to …", "Settings were loaded from the last good copy". The choices and shortcuts are back, the damaged file is kept, and Settings says so on Desktops and General. The tray notice was not checked: Do Not Disturb hides it on this PC. |
| G10 | Garbage in `settings.json` and its `.bak` | **pass** | Log: "Settings were reset to the defaults: no good copy was left." Settings says so and the default shortcuts work. |

### Shortcut editor (#54)

| # | Check | Result | Note |
|---|---|---|---|
| K1 | Change "Next desktop" to `Win+Alt+→` | **pass** | The new one works at once and after an exit and a start; the old one no longer does. |
| K2 | Refusals: another command's shortcut, a key alone, removing the last pause shortcut | **pass** | Each with its reason, and none of them ran. `Esc` ends the recording and leaves Settings open. |
| K3 | A shortcut another app holds (`Ctrl+Alt+K`) | **pass** | "Another app uses this shortcut"; pressed, it runs Deskswap's command and not the tool's. |
| K4 | `Ctrl+Alt+E` for a command, then right Alt+E in a text box | **pass** | Types é (U+00E9) and runs nothing. Left Ctrl+left Alt+E runs the command. Right Alt+E can't be recorded. |
| K5 | "Reset all" and "Undo reset" | **pass** | The file's shortcuts are the defaults again, letter for letter. |
| K6 | What Narrator would read | **partial** | By UI Automation: every control that takes the keyboard has a name (General 14, Shortcuts 91, Desktops 26, About 5), such as "Change Win+Ctrl+Right arrow: Next desktop", "Replaces a Windows shortcut". Nobody listened to Narrator itself. |
| K7 | `Win+L` while recording | skipped | It locks the PC. Unit tests cover it. |

### Restore after a restart, simulated (#49, #52, #53)

The saved layout was given another sign-in's time and other window ids, and Deskswap was started as Windows starts it
(`--startup`). Test windows: three of Chrome's on desktops 3–5, Calculator on 6, Character Map pinned.

| # | Check | Result | Note |
|---|---|---|---|
| R1 | A click and `Enter` in another app, then Chrome comes back by itself | **pass** | Its windows went to desktops 3, 4 and 5; both monitors stayed. |
| R2 | A click on the taskbar, then Chrome opens | **pass** | The monitor followed: "click in explorer (Shell_TrayWnd) 1.3 s before". |
| R3 | Calculator opened from Start, `Enter` held for 1 s | **pass** | Followed to desktop 6: "Enter in SearchHost … 0.4 s before". |
| R4 | Chrome comes back right after R3 | **pass** | Back on its desktops, not followed: one press opens one app. |
| R5 | Calculator opened from Command Palette | **pass** | Skipped until now. Followed: "Enter in Microsoft.CmdPal.UI … 0.5 s before". |
| R6 | A shortcut double-clicked in File Explorer | **pass** | Followed: "click in explorer (CabinetWClass) 0.5 s before". |
| R7 | Paused in the middle of a restore | **pass** | Pausing showed every window; Calculator, opened meanwhile, was left alone. Resumed: all five windows went to their desktops or pin and were hidden again, and the monitors stayed. |

### Taskbar order and the overview button (#68)

| # | Check | Result | Note |
|---|---|---|---|
| T1 | Telegram on the main taskbar beside idle pins | **skipped** | It means moving Telegram's window to the main screen, and the owner said no. Only tested on the left taskbar, which has no idle pins. |
| T2 | The owner's other apps beside the idle pins (File Explorer, Visual Studio Code, To Do): switch away and back once | **pass** | Every button was back in its place. This doesn't stand in for T1: Telegram is the app whose ID can't be read. |
| T3 | A click opens the overview, a second closes it, the keyboard goes back | **pass** | 3 of 3 on each taskbar, open in 82–128 ms. |
| T4 | Not in `Alt+Tab` | **pass** | Judged by pixels: 0 rows of its icon, 9 with a test window that has the same icon. |
| T5 | No helper window seen on any monitor | **pass** | Just started, turned on, overview opened and closed from each taskbar, another desktop, back, paused, and after an Explorer restart. Looked at every few ms: 4,625 and 3,022 looks, 0 sightings. |
| T6 | Paused, a click on it | **pass** | A message after 48 ms, and no overview. |
| T7 | One Explorer restart, not as administrator | **pass** | See below. |

**Explorer restart.** The script ended Explorer and waited for it to be gone (114 ms). Windows started it again by
itself, and the script started none. Both taskbars were back 0.3 s after the end, and the tray icon and both overview
buttons after 2.1 s. Clicks and switching worked. The taskbars answered every time in the next 8 s, so nothing froze.
In an earlier script the taskbar froze for about 90 s when a second Explorer was started before the first had closed.
With Deskswap running and one Explorer at a time it didn't happen, so nothing here points to Deskswap; the cause of that
freeze isn't proved. Windows itself put the buttons of the left taskbar in another order after the restart.

### Timing against § 12

Key to switch applied, in ms, from the logs that were kept (34 switches by injected keys, 16 starts).

| | Switches | Median | Max | Over 50 ms |
|---|---|---|---|---|
| Slide on, after the first switch | 19 | 37 | 68 | **4** (50.4, 51.4, 65.3, 67.7) |
| Slide off, after the first switch | 4 | 18 | 27 | 0 |
| The first switch after a start, slide on | 9 | 86 | 113 | **9** |
| The first switch after a start, slide off | 2 | 62 | 64 | **2** |

The slow first switch is known (52–94 ms before). The scripts started Deskswap often, so most switches here come soon
after a start. In normal use the share over 50 ms should be smaller, but that wasn't measured.

### Part 2: sign-out, restart, administrator start

Test windows: three of Chrome's on desktops 3-5, Calculator on 6, Character Map pinned. After each sign-in the script
opened them again and compared everything with what was saved before. "Agrees" means the pictures of both monitors
show the same as the log, `layout.json` and the window state.

| # | Check | Result | Data | Pictures |
|---|---|---|---|---|
| O1 | S2.15: a sign-out that is cancelled, with an unsaved Paint drawing on a hidden desktop | **fail** | Asked at 18:01:25.688. Both hidden windows were visible within 0.4 s, which is right. But Deskswap was told that the session ends in the same 10 ms, and exited. The app that refused was only asked 2.6 s later. After the cancel at 18:02:26 nothing hides the windows again and there is no "Session end cancelled; resumed." | Agrees after the cancel: the drawing is intact and on screen. While Windows waits no picture is possible |
| O2 | S2.17: sign out and in | **pass** | Layout saved, started by Windows, all 5 test windows and the owner's 2 open ones back on their desktops, both monitors on the same desktops | Agrees, each desktop looked at |
| B1 | S2.17 and Reboot: a real restart of the PC | **pass** | The boot time changed; 17 of 17: the same as O2. "Restored 7 of 8 windows (7 by title)"; the eighth is an app that wasn't opened | Agrees, each desktop looked at |
| A1 | S2.18, S2.19: "Start as administrator" on, then sign out and in | **pass** | The task is there and the Run value is gone. "Started by Windows at sign-in, as administrator (by the scheduled task)." Every window is back. The script marked the right monitor's desktop as wrong (6, not 2), but it was on 6 when the user signed out: see issue M4-4 | Agrees: the picture before the sign-out already shows desktop 6 |
| A2 | S2.19: rights, tray menu, administrator window | **pass** | Both processes at normal priority; no "Restart as administrator"; with an administrator window in front the shortcut works and hides that window with its desktop. That it comes back was not proved here: the script returned to another desktop | Agrees: the menu, and the window there and gone |
| A2 | S2.19: Explorer ended once, as administrator | **pass** | Explorer was back by itself after 0.6 s, the tray icon after 1.7 s, both overview buttons after 2.0 s. Open question: Calculator, hidden then, lost its taskbar button (issue M4-5) | Agrees for the taskbars and the buttons. The tray icon is in the hidden part of the tray: data only |
| A2 | Both start settings off | **pass** | No task, no Run value, nothing left in Windows' list of startup apps | Agrees: both switches off |

No errors in the log in any of them, and no blank or undrawn window, stray title bar or error box in any picture
taken while Deskswap ran. Afterwards Deskswap's data was put back, checked by hash. The last picture showed a test Calculator that the script had
reported as closed (issue M4-5); it was then ended by its process id, and the frame it left was hidden.

**Not covered:** few of the owner's apps were open, so the restart says little about a full desk. Opening a new window
after the restore period was only tried in part 3.

**Timing (§ 12)** in O2, B1, A1 and A2, slide on: the first switch after each sign-in took 52, 53 and 62 ms. The other 15
took 22-35 ms, 28 ms in the middle.

### Part 3: starting with a monitor missing

The plan was to unplug the left monitor while the PC was off. At that start both monitors were connected, so it tested
nothing, and the owner chose to go on without another shutdown. Instead the layout was saved with both monitors and given
another sign-in's time, Deskswap was exited, the test windows were closed and the left monitor's cable was pulled. Then
Deskswap was started as Windows starts it, with a restore period of 30 s. The left monitor showed desktop 1 and the
right one desktop 2.

| # | Check | Result | Data | Pictures |
|---|---|---|---|---|
| C1 | Started with one monitor | **pass** | "Started with 1 monitors and 6 desktops", every test window on its desktop, the right monitor still on desktop 2, tray icon there. Desktop 1's three windows wait hidden, and the log says so: "3 hidden until their monitor is connected" | Agrees: nothing of desktop 1 piles up on the right monitor |
| C2 | Overview and switching with one monitor | **pass** | Desktop 3 and back | Agrees: the overview lists all 6 desktops |
| C3 | A new window after the restore period | **pass** | Stays on desktop 2, where it opened | Agrees |
| C4 | The left monitor plugged back in | **partial** | Each monitor shows its desktop again and the overview button is on both taskbars. The test window is back on the left monitor, but at its left edge: 420 px from where it was (issue M4-7) | Agrees |
| C5 | After that, another desktop shown on the left monitor | **fail** | Its window stays on the right monitor and is then taken as moved there by the user (issue M4-6) | Agrees: the left monitor is empty, the window is on the right one |
| - | Touchpad gestures | skipped | This PC has no touchpad | - |

The owner's Telegram was still minimized after the monitor came back. Windows minimizes windows when their monitor is
unplugged, and Deskswap wasn't running then, so this says nothing about Deskswap.

**Compared for C5**, with the left monitor turned off by `DisplaySwitch.exe` and each window's position read every few ms:

| | Desktop 4's window | Desktop 5's window |
|---|---|---|
| Both monitors connected all the time | moves to the left monitor | moves to the left monitor |
| Deskswap started without the left monitor, which then came back | never moves | never moves |

### What each result rests on

| Evidence | Checks |
|---|---|
| Data and pictures | G2 (fails), G9, T3, T5, T6 (part 1's checks, repeated with pictures), O2, B1, A1, A2 as said above, O1 after the cancel, and C1-C5 |
| Data only | Every other check of part 1; O1 while Windows waits; the tray icon |
| Not proved | Narrator's speech (K6), the tray notice for a damaged file (G9), an administrator window coming back with its desktop (A2; passed at `b3611f0`), and a monitor missing when the PC itself starts |

The pictures are private and are not in the repository.

### Issue drafts from the M4 run

Filed on 2026-12-28 with the owner's OK, as #73 (M4-1), #74 (M4-2), #75 (M4-3), #76 (M4-4), #77 (M4-5), #78 (M4-6), #79 (M4-7).

#### Issue M4-1: The first switches after a start take more than 50 ms

Filed as #73.

Severity: **fix soon** (§12 asks for under 50 ms; nothing is lost and it passes after a few switches).

**Steps**

1. Exit Deskswap and start it.
2. Press `Win+Ctrl+→`, then `Win+Ctrl+←`, on a monitor whose desktop has windows. Read the "ms after the key" values in the log.

**Expected:** Under 50 ms from the key to the switch, the first time too.

**Actual:** The first switch after a start took 60–113 ms with the slide (9 of 9 over 50 ms) and 59 and 64 ms without
it. Four of the 19 later ones with the slide took 50–68 ms; the others 37 ms (median).

**Where the time went** (the breakdown in the same log lines):

- The first switch: the pictures took 21–42 ms, against about 20 ms later on, and the rest of the preparation was slower too.
- The four later ones: showing the windows took 23–42 ms for 3–7 windows. These were the first times those windows came
  back after the start. Windows that had come back once already took 2–6 ms.

**Not known:** Why showing a window is slow the first time.

#### Issue M4-2: "Minimized windows: app icon" still shows their last content

Filed as #74.

Severity: **fix soon** (a setting that does nothing for these windows).

**Steps**

1. Settings → General → "Minimized windows in the overview": choose the app icon.
2. Minimize a window on a desktop that is shown (Character Map in the test) and open the overview.

**Expected:** The window is shown with its icon (`overview-ux.md`).

**Actual:** It is shown with its last content, exactly as with "Last content". The log says "4 windows, 4 live".

**Cause (from the code, not tested with a fix):** `MonitorOverview.CreateThumbnail` uses Windows' live preview for a minimized
window whenever that has content, and doesn't look at the setting. Only `PictureFor` in
`DeskswapController.Overview.cs` does, and it isn't reached then.

#### Issue M4-3: A cancelled sign-out leaves Deskswap closed

Filed as #75.

Severity: **fix soon** (no window is lost, but Deskswap must be started by hand). Design §8.5 promises the opposite.

**Steps**

1. Draw something in Paint, don't save, and move it to a hidden desktop.
2. Sign out. When Windows says that an app is preventing it, cancel.

**Expected:** The hidden windows are shown while Windows waits; after the cancel they are hidden again and Deskswap goes on.

**Actual:** They are shown, but Deskswap exits at once. After the cancel it isn't running and everything stays on
screen. 2 of 2 sign-outs that an app refused.

```
18:01:26.001 Session ending: saved the layout, showed 2 hidden windows (sign-out).
18:01:26.011 Session ended (sign-out); exiting.
18:01:28.625 (the test app that refuses is asked)
18:02:26.096 (cancelled)
```

**Cause:** Windows doesn't wait for every app's answer before it says that the session ends. It sends each app
`WM_ENDSESSION` with `TRUE` right after that app says yes, and only then asks the next one. A test window that said yes got it in the same
millisecond. Deskswap asks to be first, so it has always exited before another app can refuse. The simulated test sent
`FALSE` after the question, which Windows didn't do here.

#### Issue M4-4: A Windows permission prompt can switch a monitor to a hidden Store app's desktop

Filed as #76.

Severity: **to decide** (a surprise, nothing is lost).

**Steps**

1. Put Calculator on a desktop that isn't shown.
2. Do something that makes Windows ask for permission, and answer Yes.

**Expected:** The monitors stay on their desktops.

**Actual:** The monitor switches to Calculator's desktop. 2 of 2 prompts. The log only says "Taskbar order: to the end
(shown by its app): Calculator.", with no reason for the switch.

**Likely cause (not proved):** Windows shows the app's window again when the prompt closes, and Deskswap takes it for an
app that shows its own window (design §5.4). Not known: whether other Store apps, `Win+L` or answering No do the same.

#### Issue M4-5: A Store app that is hidden while Explorer restarts may lose its taskbar button

Filed as #77.

Severity: **to check** (seen once; not known to be Deskswap's fault).

**Steps**

1. Put Calculator on a desktop that isn't shown, and leave Sticky Notes on one that is.
2. Restart Explorer. Then exit Deskswap, which shows every window.

**Expected:** Calculator has its taskbar button and closes normally.

**Actual:** It had no button from the Explorer restart on. Shown again, it was drawn and its processes were alive, but it
ignored the close message and the title bar's close command. Ending its process left an empty window frame, which belongs
to Windows' host for all Store apps and had to be hidden. Sticky Notes, which was visible during the restart, was fine.

**Not known:** Whether it happens every time, whether a real click on the X works, and whether Windows does the same to a window
that any other program hides. Deskswap ran as administrator; the same case without that wasn't looked at.

#### Issue M4-6: After a start with a monitor missing, desktops shown on that monitor leave their windows behind

Filed as #78.

Severity: **fix soon** (nothing is lost, but the monitor looks empty and the windows change desktop).

**Steps**

1. With two monitors, have a Chrome window on desktop 4, last shown on the right monitor. Exit Deskswap.
2. Unplug the left monitor (or `DisplaySwitch.exe /internal`) and start Deskswap.
3. Connect the left monitor again and wait until its desktop is back.
4. With the pointer on the left monitor, press `Win+Ctrl+4`.

**Expected:** Desktop 4 and its window are on the left monitor (design §3.5).

**Actual:** The left monitor is empty and the window appears on the right one, where it was. Deskswap then takes it for a window the user moved
there: it joins desktop 2. 3 of 3 windows in two runs; 0 of 2 when the monitor had been connected all the time.

**What is known:** The log counts one moved window for that switch ("move 2.5 (1)"), but the window's position never
changed. A plain `SetWindowPos` by the test script moved another hidden Chrome window to the left monitor in the same session.

**Not known:** The cause; whether other apps than Chrome are affected; whether it also happens when Deskswap was
already running when the monitor went away (M3's S2.12 didn't switch desktops afterwards).

#### Issue M4-7: A window that waited for a missing monitor doesn't come back where it was

Filed as #79.

Severity: **to decide** (cosmetic; measured once).

**Steps**

1. Have a window in the middle of the left monitor (its left edge at -1500). Exit Deskswap and unplug that monitor.
2. Start Deskswap, open the app again and plug the monitor back in after the restore period.

**Expected:** The saved position, since it is the same monitor as saved (`m4-plan.md` §2.1.3).

**Actual:** The right monitor and size, but at the left edge (-1920).

**Likely cause (from the code, not proved):** The app opened the window on the only monitor there was. When the other one came back,
Deskswap moved it from there, keeping its relative position. The saved position is used only when a window is
restored to a monitor that is connected.

## Results of the M3 run

**M3 can't be closed yet.** Three items fail outright and need a fix first (issues 1–3). Two more need a fix soon
(issues 4–5). Everything else passed or was skipped with a reason.

### § 13, item by item

| § 13 item | Result | Where |
|---|---|---|
| Swap between monitors of different resolution or DPI | pass (unit tests); same-size swap on screen passes; mixed DPI skipped | (a), S1.6, S2.3 |
| Next/previous skip shown desktops and stop at the ends | pass | (a), S1.4 |
| Removing a shown, an unshown and the last allowed desktop | pass | (a), S2.7 |
| Go to N when N doesn't exist | pass | (a), S1.5 |
| Monitor unplugged: hidden, recoverable, back on reconnect | **fail**; **pass** after #34 | S2.12, issue 3 |
| Dock/undock changes count and names | pass (unit tests); count change on screen; names not changed on this machine | (a), S2.12, S2.13 |
| Window handle reused | pass (unit tests) | (a) |
| An app shows its own hidden window: activation switches | pass | (a), S1.12, S1.13 |
| Minimized and maximized survive switches, swaps, travel | pass | S1.7 |
| Owned dialogs and modal windows follow their owner | **fail**; **pass** after #32 | S1.9, issue 1 |
| Elevated windows stay visible, with a one-time tip | pass | S2.8 |
| No ping-pong | pass | (a), S1.13 |
| Moving the focused window keeps it focused and on top | pass | (a), S1.8 |
| Cloaked, UWP and Store apps; class changes; empty titles | pass for what was on the desktop: Calculator (Store), Sticky Notes, WhatsApp, Steam, Terminal hid and showed in every switch. No window with a changing class or an empty title was seen | S1.11, S1.12, all slides |
| Full-screen apps and games; don't break exclusive full screen | partial: Chrome `F11` and a borderless game pass; exclusive mode untested (no such game) | S2.5, S2.6 |
| Held-up slide never shows the desktop between its pictures | pass (P1) | (b) seams |
| An undrawn window doesn't slide in blank; neither do overview previews | partial: 8 of 121 slides slid in as they were; previews not checked; after #36 0 of 26 (a short session) | S2.1, S2.2, issue 5 |
| No wallpaper flash after the screen sat still | pass | (b) coverup |
| Cross-slide 0–1 late frames, previews fade in smoothly | **fail** on the real desktop (bench passes); "Preview motion" 0 late; **pass** after #35 | (b), S1.19, issue 4 |
| A slide cut short says why | pass | S2.4 |
| Killed with windows hidden: watchdog and restart restore them | pass | S2.10, S2.11 |
| Reboot, same-app restore, corrupt settings, shortcut conflict | skipped: M4 | (d) |

### M3 features (overview-ux.md)

| Feature | Result | Where |
|---|---|---|
| Open/close: `Win+Tab`, `Win+Ctrl+↑`/`↓`, tray left-click, `Esc`, empty space | pass, except a click in the `Win+Ctrl+↓` view fails (issue 2); **pass** after #33 | S1.14, S1.15 |
| Drag a window to another desktop (card, `+`, the other monitor) | pass | S1.17 |
| Add, remove, rename, reorder desktops | pass | S1.16, S1.21, S2.7 |
| Zoom (click a card, digit) | pass | S1.18 |
| Cross-slide (shortcut with the overview open) | fail: late frames (issue 4); **pass** after #35 | S1.19 |
| Indicator (pill) | pass: names, dots, "no such desktop", "Each monitor needs a desktop" | S1.2, S1.5, S2.7 |
| Slide | pass; the wait for undrawn windows partial (issue 5); drawn windows no longer waited for after #36 | S1.2, S1.3, S2.1, S2.4 |

### Timing against § 12

From the log of the whole run (15:09–15:52, 121 slides). Medians; p90 in brackets.

| | M3 run | § 12 |
|---|---|---|
| Switch itself (hide + show + focus), one monitor | 3.4 ms (6.1), max 25 ms | under 50 ms |
| Switch itself, swap (4 swaps) | 15.5, 18.0, 62.6, 65.8 ms | under 50 ms: **2 of 4 over** (P2) |
| Key to switch applied, slide on, one monitor | 47 ms (58) | 28–31 ms (4–5 windows, one desktop) |
| Key to covered, one monitor | 44 ms: pictures 21 (screen read 19), covers 21 (almost all "for the screen to show it") | 28–30 ms |
| Key to covered / to switch, swap | 62–74 ms / 81–140 ms | 48–50 ms covered |
| Key to switch applied, slide off (9 switches) | 19 ms | 8–30 ms |
| Last window landed after the switch (58 switches) | 27 ms (43), max 86 ms; one app over 50 ms once | about 20 ms |

The key-to-switch time with the slide on is about 16 ms over §12's table. Nearly all of it is the cover waiting about
20 ms "for the screen to show it", which §12 counts as about 3 ms of painting. This desktop had 6–7 windows on
the right monitor, against 4–5 in §12. Worth a look when issue 4 is worked on (P8).

### Known polish items, as seen in this run

- **A covered window's tile shows the app icon:** not checked (it would need an eye on the overview).
- **Center/Tile/Span wallpaper styles:** not applicable; the owner's wallpaper style isn't one of them.
- **A mixed-DPI swap rescales windows after the zoom:** not tested (S2.3 skipped).
- **The busy cursor over Chrome during a slide:** not visible to a script (the cursor isn't in captures).
- **A window sliding in white:** 8 slides slid in a window the slide found undrawn (issue 5, log lines there).

## Re-runs after the M3 fixes

The three blocking issues were filed as #32 (issue 1), #33 (issue 2) and #34 (issue 3) and fixed one PR each. Each
fix re-ran its lines here, on the same machine, from a Release build of its branch, driven by script as above, with
the owner's real keys where focus matters.

| Line | Issue | Result | Note |
|---|---|---|---|
| S1.9 | #32 | **pass** | 2026-12-10, owned-windows branch. Notepad on the left monitor with **File → Open**; `Win+Ctrl+→`: Notepad and the dialog hidden 300 ms later ("hide … (6 and 1 owned)"); `Win+Ctrl+←`: both back, the dialog above Notepad, "focus … deferred, its dialog". With the owner's real keys the dialog was the foreground window 120 ms after the switch ("focus direct") and `Esc` closed it. With injected keys Windows refuses the focus (as before) but the dialog still lands above Notepad. A dialog an app opens for a window on a hidden desktop was hidden about 40 ms later ("Owned windows on screen while their owner is hidden; hidden with it: …") and came back above its owner. The switch's own cost for the owned windows: 0.1–0.3 ms ("owned" in the switch line; 4.6 ms on the first switch after start). Unit tests: `OwnedWindowsTests` (15), `ChangeApplierOwnedTests` (6). |
| S1.15 | #33 | **pass** | 2026-12-10, app-view-follow branch (stacked on #32's). Notepad A on desktop 4, Notepad B on desktop 3 in front; `Win+Ctrl+↓`, then a click on A's picture (found by its automation name). 45 ms later A was shown and B hidden, at 75 ms A was in front, and 3 s later it still was. Log: "In front before its hide landed (Windows passing the focus on): Untitled - Notepad. Not followed." That line is the cause: the view closes before the switch, Windows gives the focus to B, the switch hides B, and before the fix Deskswap found B hidden and in front and followed it back. |
| S1.12 | #33 | **pass** | Same run, the taskbar click must still follow (§5.4): from desktop 4, a real click on Sticky Notes' button (a Store app on desktop 3) slid the monitor to desktop 3 with Sticky Notes in front. Log: "Brought to the front while hidden (its taskbar button?): Sticky Notes. Following it to its desktop." |
| — | #33 | **pass** | The same race without the view: a window in front, `Win+Ctrl+→` four times, the monitor stayed on the desktop switched to each time (switch 4.3–5.8 ms). Unit test: `ChangeApplierSummonTests.A_window_in_front_before_its_hide_landed_is_not_summoned`. |
| S2.12 | #34 | **pass** | 2026-12-10, monitor-return branch (stacked on #33's). Left (non-primary) monitor's desktop 1 with its 6 windows (Claude, Vivaldi, Chrome, WhatsApp, a Qt app) plus two test Notepads, one normal and one maximized; `DisplaySwitch.exe /internal`, 10 s, `/extend`, 12 s; each window's state and rectangle compared before and after. **Windows' "Minimize windows when a monitor is disconnected" on:** Windows minimized 5 of them and moved the maximized Notepad and WhatsApp to the right monitor; all 8 came back on the left exactly as they were, none minimized. Log: "Back with their monitor, where they were before it went away: 7 windows (5 minimized by Windows, restored)." The 7 are all of desktop 1's windows; the 8th window, WhatsApp's second, isn't one Deskswap manages and came back with its app. A first run showed two windows flush with the left edge coming back 7 px in (Windows nudges a restore position that overhangs the screen); they are now also moved to their exact rectangle. **Setting off:** Windows moved all of them, visible, to the right monitor; all came back exactly as they were ("7 windows (0 minimized by Windows, restored)"). Not fixed: in the first setting-off run, on the same build, the Claude app's window came back 7 px shorter (1039 → 1032 tall, the work area's height: its invisible bottom border had overhung the taskbar). It was put back, so the app or Windows trimmed it when shown again; the rerun can't tell, since the window started at 1032. Minor, left as a polish item. Noting the places costs about 0.1 ms a reconcile (33 windows: 0.08 ms). Unit tests: `WindowPlacementsTests` (13), `WindowPutBackTests` (5), and `DesktopPoolMonitorTests.Windows_minimized_by_Windows_after_a_disconnect_*`, `Windows_moved_by_Windows_after_a_disconnect_come_back_*`. |

| S1.19 | #35 | **pass** | 2026-12-11, overview-empty-cross-slide branch. `CaptureBench overview 30` now sends every other trip away to an empty desktop and then removes the shown desktop 6 times (strip collapsed, then expanded). Late frames, `main` → branch (two runs), on each monitor: to an empty desktop 40–45 of about 225 (6–8 in one slide) → 0–1 of about 170 (at most 1); to windows 14–29 of about 870 (up to 3) → 0–6 (at most 1). The left monitor at 60 Hz gave the same, as WPF's frame clock follows the primary (120 Hz). Both monitors at 60 Hz: `main` 10–11 late to an empty desktop (gaps up to 58 ms) and up to 2 to windows; the branch 0 in every case. Test build on the owner's desktop, injected `Win+Tab` and `Win+Ctrl+→`/`←` on each monitor: 10 cross-slides to an empty desktop with 0 late (21 frames in about 150 ms; the M3 run had 10–12 of 28–30), 8 with 4–5 windows arriving with 0 or 1; "Preview motion" 0 late. Removing the shown desktop: at 120 Hz still 2–3 late at its start in the bench (`main` up to 6), 0 at 60 Hz. The M3 run's 120 ms frame wasn't seen again; the bench has only 4 desktops and doesn't refresh the overview as windows land, as the app does. The cross-slide's log line now ends with what WPF draws: windows on both desktops glide on the preview thread, with their own line. Unit tests: `OverviewMotionTests` (`HasLeftScreen`, `ArrivalLeadMs`). |
| P10 | — | **pass** | 2026-12-11, P10 branch (log and layout written off the UI thread, stacked on P9's), Release build. A PowerShell process wrote 4 GB files on C: through the file cache meanwhile (73 GB in 100 s). 20 injected `Win+Ctrl+←`/`→` pairs on the monitor with 4 windows: all 40 switches waited 0.2–0.5 ms in the queue (once 1.8), against 207 and 764 ms before. Key to switch 22–39 ms, apart from the first two (112 and 78 ms, the slide's first run). The journal took 0.0–0.1 ms (1.2 on the first switch). Lines keep landing in the log in order. Deskswap killed right after a hiding switch: "Watchdog restored 4 hidden windows." reached the log, written by the watchdog's own writer before it exited. Exited from the tray: "Exited; showed 0 hidden windows." was written, and `layout.json` was last written at its last change, with no `.tmp` left. |
| P9 | — | **pass** | 2026-12-11, P9 branch (mapped journal), Release build. A PowerShell process wrote 4 GB files on C: through the file cache meanwhile (about 0.8 GB/s). On the right monitor, 10 injected `Win+Ctrl+→`/`←` pairs between desktop 3 (Gmail, Steam, Sticky Notes and one owned window) and the empty desktop 2: "journal 0.0" (once 0.1) in all 10 switches that hid the 4 windows, which took 25–36 ms from key to switch, plus two that waited 207 and 764 ms in the queue (P10). Crash safety: right after a hiding switch, Deskswap's main process was killed and the watchdog logged "Watchdog restored 4 hidden windows." Started again, it hid the 4 again per the saved layout (slot B, sequence 32, carried over from the run before). The watchdog and Deskswap were killed, Gmail and Steam stayed hidden, and the next start logged "Recovered 4 hidden windows at startup." Exited from the tray: "showed 0 hidden windows", `journal.dat` 69,632 bytes (header and two 32 KB slots). The 3 windows were on desktop 3 from the first switch of the run, where the owner remembered them on Main; the log can't tell when they got there. |
| P8, P2 | #37 | **pass** | 2026-12-11, switch-speed branch. Each case 8 times by script (injected `Win+Ctrl+→`/`←` on the right monitor, `Win+Ctrl+1`/`3` there for swaps), right desktop 3 windows (Chrome, Sticky Notes, Steam), left 4, so a swap moves 7. `main` (60e7a48) and the branch, each with the slide on and off, one after the other; key to switch applied, median, switch itself in brackets. Slide on, back to the windows: 47 (3.2) → **30 ms** (4.7). Away from them: 57 (8.2) → 124 (72), but 48 → **31 ms** leaving out the journal write. Slide on, swap: 114 (41) → **53 ms (1.2)**. Slide off, swap: 67 (64) → **3.4 ms (1.4)**. Slide off, back: 7 → 6 ms. Slide off, away: 71 → 165, but 29 → 31 ms leaving out the journal write. Key to covered with the slide: 44–47 → 26–28 ms; "for the screen to show it" 20–21 → 0 ms. The swap's 7 windows were moved after the switch, the last 79–134 ms after it ("Moved after the switch: 7 windows in taskbar order, the last 134 ms after the switch (each took 11, 4, 20, 10, 20, 9, 56 ms; slowest WhatsApp)"). No failed or dropped moves. Journal writes of 70–200 ms in about half the switches that hid windows, on `main` too (P9). Benches: `coverup` 0 of 60 switches made at once showed the wallpaper on each monitor (120 and 59.94 Hz); `seams` 0 of 30 last picture first, held up or not; `overview` 2 and 5 late frames in about 1160 (`main` the same run: 2 and 7); `slide` one monitor 26–28 ms, swap 44–47 ms. Not checked by eye: the swap of a maximized window and the taskbar order after a swap (in the PR's checklist). |
| S2.1 | #36 | **pass** for drawn windows | 2026-12-11, slide-undrawn-check branch (merged with #35's for the run), Release build. `CaptureBench undrawn` (new, read only) measures every window on screen as the slide does. A small Store window (ApplicationFrameHost) looked undrawn though drawn in 5 of 5 rounds at full size (35 cells with detail in its card picture, 20 at full size), and in 0 of 5 at the card picture's size. A fresh Notepad and a dark Terminal: 0 of 5 either way. The owner's own use for 4 minutes (11:36–11:40), 26 desktop slides on both monitors: 0 hit the 300 ms limit (8 of 121 at `505c155`), 6 waited for windows to draw, 72–268 ms after the switch (27 of 121). No drawn window that the old check would have taken for undrawn, and none plain. Key to switch 28–30 ms, swaps about 60 ms. Not covered: desktops away for minutes, real blank windows (handled as before), and the overview's previews (S2.2). |

## Issues found

Drafts, not filed. Severity: **blocks closing M3**, **fix soon**, or **polish**.

### Issue 1: Owned dialogs stay on screen when their owner's desktop is hidden

Filed as #32; fixed (see "Re-runs after the M3 fixes").

Severity: **blocks closing M3** (§13 "Owned dialogs and modal windows follow their owner").

**Steps**

1. Open Notepad on desktop 3 and choose **File → Open**; leave the dialog open.
2. Switch the monitor to desktop 4 (`Win+Ctrl+→`).
3. Switch back to desktop 3.

**Expected:** The dialog leaves with Notepad and comes back with it, in front of it (design §7: owned windows follow
their owner).

**Actual:** The dialog (`#32770` "Open", owner = Notepad) stays on screen over desktop 4 while Notepad is hidden. Back
on desktop 3 it is shown above Notepad but doesn't have the focus, so `Esc` doesn't close it. Likely the same
thing: Chrome's "Restore pages?" bubble and full-screen toast were still on screen over the empty desktop 300 ms
after leaving a full-screen Chrome (S2.5; not checked after the slide).

**Why:** `SW_HIDE` on an owner doesn't hide its owned windows; only minimizing does. Deskswap seems to leave owned
windows out of what it manages and expects them to follow.

**Log:** nothing about the dialog; it never appears in a switch line.

### Issue 2: In the app-windows view, clicking a window on another desktop switches there and straight back

Filed as #33; fixed (see "Re-runs after the M3 fixes"). The cause: the view closes before the switch, so Windows
gives the focus to the window in front on the desktop being left, whose hide is then on its way. Deskswap handled the
foreground event after the switch, found the window hidden, and took it for a taskbar click (§5.4). A hidden window
now counts as brought to the front only once its hide has landed.

Severity: **blocks closing M3** (an M3 feature doesn't work).

**Steps**

1. Right monitor: Notepad on desktop 4; go to desktop 3 and open another Notepad there, in front.
2. `Win+Ctrl+↓`: the view shows "Desktop 3 · On this monitor" and "Desktop 4", one Notepad each.
3. Click the Desktop 4 Notepad.

**Expected:** Desktop 4 is shown and its Notepad is in front.

**Actual:** The monitor ends on desktop 3 with the first Notepad in front; desktop 4's Notepad is hidden. Seen 3 of 3
times, the last with the owner's own real click, so it isn't the injected input.

**Log** (real click):

```
15:55:17.138 INFO Overview opening on Right, UI thread (render tier 2, 2 windows, 1 live, 0 motions handed back): 34 frames in 285 ms, …
15:55:18.102 INFO Brought to the front while hidden (its taskbar button?): Untitled - Notepad. Following it to its desktop.
15:55:18.291 INFO Shown in taskbar order: 7 windows, the last 56 ms after the switch (…): Sticky Notes | New Tab - Google Chrome | … | Untitled - Notepad.
15:55:18.857 INFO Desktop slide: 54 frames in 456 ms, …
```

There is no zoom or closing line for the view. The 7 windows shown are desktop 3's. So the view switched to desktop
4, then the previously focused Notepad, now hidden, was brought to the front: the view returning focus to it, or
Windows activating it as the view closed. Deskswap followed it back.

### Issue 3: After a monitor comes back, its windows return minimized and restore onto the other monitor

Filed as #34; fixed (see "Re-runs after the M3 fixes"). The cause: on disconnect Windows minimizes the monitor's
windows (or moves them) and moves their restore position to the other monitor; Deskswap hides them, so Windows never
puts them back, and on reconnect Deskswap only moved them "from wherever they are", which for a minimized window
kept it minimized with its restore position on the wrong monitor. Deskswap now notes where windows are while the
displays are settled and puts them back exactly there, restored, when their monitor comes back.

Severity: **blocks closing M3** (§13 "Monitor unplugged … come back on reconnect"). It could be downgraded to fix
soon: nothing is lost.

**Steps**

1. Windows on the left (non-primary) monitor's desktop, not minimized.
2. `DisplaySwitch.exe /internal` (Win+P → "PC screen only"); wait 10 s.
3. `DisplaySwitch.exe /extend` (Win+P → "Extend"); wait 10 s.

**Expected:** The left monitor's windows come back on it, where they were.

**Actual:** All 4 come back minimized (`IsIconic`, at −32000). Restoring them puts them on the right monitor, at its
left edge, so they had to be moved back by hand. With Deskswap paused, the same steps bring all 4 back in place,
not minimized: Windows 11 minimizes a disconnected monitor's windows and restores them on reconnect. With
Deskswap they are hidden at that moment, so Windows' restore doesn't happen, and their restore position stays on
the remaining monitor.

**Log:**

```
15:43:52.989 INFO Displays are changing; waiting for them to settle.
15:43:53.747 INFO Monitors changed: now 1.
15:44:03.514 INFO Displays are changing; waiting for them to settle.
15:44:05.046 INFO Monitors changed: now 2.
15:44:05.190 INFO Shown in taskbar order: 4 windows, … Claude | Best Build Guides for Path of Exile 2 … | …
```

The unit tests cover Windows *moving* windows to the remaining monitor (`Windows_moved_by_Windows_after_a_disconnect_*`),
not *minimizing* them, which is Windows 11's default ("Minimize windows when a monitor is disconnected").

### Issue 4: Overview cross-slide drops 10–12 of 30 frames to an empty desktop

Filed as #35; fixed (see "Re-runs after the M3 fixes"). The cause: to an empty desktop only the leaving tiles move,
and on the decelerate curve they are off the monitor after about 200 ms. The slide's last 100 ms had nothing for WPF
to draw, so its frames came on WPF's idle timer (about 15 ms) and were counted late. The bench always had windows
arriving, which kept WPF drawing. A leaving tile now goes once it is off the monitor; from an empty desktop, where
nothing leaves, the arriving tiles start where the first of them reaches the screen.

Severity: **fix soon** (§13 asks for 0–1 late; the bench passes, the real desktop doesn't).

**Steps:** Open the overview (`Win+Tab`) and press `Win+Ctrl+→` / `Win+Ctrl+←` a few times on each monitor,
including onto a desktop with no windows.

**Expected:** "Overview cross-slide" lines with 0–1 late frames.

**Actual:** 1–4 late with windows arriving (1–4 windows). To an empty desktop: 12 and 11 late of 28 on the right, 10 and 10 late
of 29–30 on the left. One cross-slide (a desktop removed in the overview, 15:42:38) had a 120 ms frame.
"Preview motion" lines: 0 late. `CaptureBench overview 30` on the same machine: 1–2 late in about 1160 frames.

**Log:**

```
15:27:43.616 INFO Overview cross-slide on Right, UI thread (1 windows): 35 frames in 307 ms, typical 8.6 ms, worst 22.9 ms, 3 late; work avg 0.06 ms, max 0.33 ms.
15:27:44.743 INFO Overview cross-slide on Right, UI thread (0 windows): 28 frames in 310 ms, typical 8.9 ms, worst 24.8 ms, 12 late; work avg 0.02 ms, max 0.03 ms.
15:27:47.017 INFO Overview cross-slide on Right, UI thread (0 windows): 28 frames in 305 ms, typical 9.0 ms, worst 16.8 ms, 11 late; work avg 0.02 ms, max 0.02 ms.
15:27:48.293 INFO Overview cross-slide on Left, UI thread (0 windows): 30 frames in 311 ms, typical 8.5 ms, worst 23.0 ms, 10 late; work avg 0.03 ms, max 0.05 ms.
15:27:49.439 INFO Overview cross-slide on Left, UI thread (4 windows): 38 frames in 305 ms, typical 8.4 ms, worst 16.6 ms, 1 late; work avg 0.21 ms, max 0.28 ms.
15:42:38.208 INFO Overview cross-slide on Right, UI thread (8 windows): 23 frames in 304 ms, typical 8.0 ms, worst 120.0 ms, 3 late; …
```

Both monitors paced at about 8.3 ms, so the 60 Hz case is still untested.

### Issue 5: About 1 slide in 15 slides in a window it found undrawn

Filed as #36; the false positives are fixed (see "Re-runs after the M3 fixes"). The cause: the check compared the
window's card picture (the screen shrunk to 640 px wide with halftone, then to about 360) with the new desktop's
picture at full size. Thin text on a plain page (Notepad's, a small Store app's, a chat list) blurs into gray detail
in the card picture, but at full size its 1-px strokes fall between the points the check measures, so those cells
looked flat and a drawn window was taken for undrawn and waited for up to the 300 ms limit. The new picture is now
measured at the size of the earlier one. Windows that really haven't drawn are still waited for as before, up to
the same 300 ms.

Severity: **fix soon** (§13 undrawn windows).

**Steps:** Switch desktops on one monitor through a normal session (WhatsApp, Terminal, Chrome, Steam, Notepad,
Explorer on the desktops).

**Expected:** The slide waits until the arriving windows have drawn (at most 300 ms after the switch) and slides them
in drawn.

**Actual:** 27 slides waited and slid in drawn. 8 of 121 hit the limit and slid in as they were. That happened even
after only 2–20 s away (15:21:45, 15:29:30, 15:30:01), where the window can't have been dropped from memory. What
the user saw can't be told by script: the slide is left out of captures.

**Log:**

```
15:21:32.808 … new desktop captured 303 ms after the switch | Not drawn yet in it after 7 retakes, slid in as it was: WindowsTerminal, WhatsApp.Root, steamwebhelper.
15:21:45.900 … captured 308 ms after the switch | Not drawn yet in it after 10 retakes, slid in as it was: Notepad, explorer.
15:22:03.917 … captured 300 ms after the switch | Not drawn yet in it after 8 retakes, slid in as it was: WindowsTerminal, WhatsApp.Root, chrome, chrome, ApplicationFrameHost.
15:23:46.263 … captured 300 ms after the switch | Not drawn yet in it after 9 retakes, slid in as it was: Notepad.
15:29:30.572 … captured 301 ms after the switch | Not drawn yet in it after 7 retakes, slid in as it was: WhatsApp.Root.
15:30:01.512 … captured 303 ms after the switch | Not drawn yet in it after 8 retakes, slid in as it was: WhatsApp.Root, steamwebhelper.
15:40:55.434 … captured 303 ms after the switch | Plain in it, maybe not drawn yet: Discovery-d (#000000), WindowsTerminal (#000000), … Not drawn yet in it after 2 retakes, slid in as it was: Discovery-d, WindowsTerminal, WhatsApp.Root, chrome, steamwebhelper, chrome, ApplicationFrameHost.
15:52:27.441 … captured 322 ms after the switch | Not drawn yet in it after 8 retakes, slid in as it was: WindowsTerminal.
```

WhatsApp and Terminal are in 5 of the 8. Some may be false positives of the undrawn check (a dark Terminal, a
plain WhatsApp side panel) rather than real blank windows: worth checking `WindowDetail` against these apps.

### Polish

- **P1. Seams bench: edge frames when held up.** 3 of 60 held-up slides showed the desktop for a frame at an edge
  (0 of 30 in the README's run).
- **P2. A swap's switch can take over 50 ms.** 62.6 and 65.8 ms in 2 of 4 swaps (key to switch 129 and 140 ms), from
  the synchronous relocations. A known follow-up from #18. **Fixed (#37):** the swap's windows move after the
  switch; switch itself 1.2–1.4 ms (see the re-runs above).
- **P3. The taskbar check expects a moved, pinned or merged window at the end.** A window moved with
  `Win+Ctrl+Shift+→`, a pinned one, or windows merged from a removed desktop are never hidden, so their button stays
  in place. The check then logs a mismatch (15:21:32.824, 15:28:50.566, 15:42:38.611).
- **P4. A taskbar drag in front of a pinned app isn't kept.** Windows puts a re-shown button after the pinned,
  running apps. Deskswap learns the dragged order, logs a mismatch ("expected Steam | New Tab - Google Chrome | …;
  got New Tab - Google Chrome | Sticky Notes | Steam | …", 15:46:32.596), then learns Windows' order. It could
  learn only what Windows can keep, or the doc could say so (design §9).
- **P5. Overview opening: 1–7 late frames, and once a 154 ms stall** (15:26:01.978, both monitors, 2 windows:
  "6 frames in 286 ms, typical 19.9 ms, worst 153.9 ms").
- **P6. The app-windows view's header shows "Notepad.exe"**, the executable's file name, rather than "Notepad".
- **P7. Design §6.2 says a shortcut "pressed repeatedly or held"**, but holding it switches once (the matcher
  swallows auto-repeat by design). Fix the wording.
- **P8. Key to switch with the slide is about 47 ms against §12's 28–31.** It's mostly the wait for the cover to
  reach the screen. Either §12 should count that wait or the wait should get shorter. **Fixed (#37):** the covers
  get their picture in one `UpdateLayeredWindow` call and the switch doesn't wait for them; 30 ms (see the re-runs
  above).
- **P9. The journal write sometimes takes 70–200 ms** (11 December 2026, `main` and the switch-speed branch alike):
  it is written before the hides (design §8), so a switch away from windows took 124–165 ms where it would take
  31 ms. `CaptureBench journal` showed single 180–204 ms writes too. **Fixed (P9 branch):** another app writing a
  lot makes Windows' file cache hold up file writes. `CaptureBench journal-load` (2 GB files written meanwhile)
  stalled the old temp-file-and-rename write for up to 1.2 s, in the write and in the rename. The journal is now a
  file kept mapped into memory, with two slots written in turn (design §8.1). It costs 0.0–0.1 ms median and
  1.8 ms at worst, idle or loaded (§12). See the re-runs above.
- **P10. Switches can wait hundreds of ms for the UI thread while the disk is busy** (11 December 2026, P9 branch,
  4 GB files written meanwhile): 2 of 10 switches away from the windows took 232 and 793 ms from key to switch,
  all of it "queue" (the key waiting for the UI thread). The journal took 0.0 ms in both. A likely cause is the
  log: `Log` appends each line synchronously on the UI thread through the file cache, the kind of write P9 found
  stalling. `layout.json` (saved on a timer) is another file written from the UI thread. **Fixed (P10 branch):**
  confirmed with `CaptureBench journal-load`. Under load, a log line append took up to 209–491 ms and a layout save
  up to 1.3–2.4 s. Both are now written by a thread of their own (`BackgroundFileWriter`), and the caller takes
  0.2 ms at worst (design §12). See the re-runs above.

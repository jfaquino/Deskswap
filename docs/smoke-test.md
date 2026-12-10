# Smoke test

A reusable checklist for a milestone's smoke test on a real machine: every item of the edge-case checklist
([design.md](design.md) §13) plus a pass over the features of the milestone ([overview-ux.md](overview-ux.md)). Copy
the results columns for a new run; keep the steps.

Each item is in one of four buckets:

- **(a) Unit test:** covered by a test in `tests/`, run with `dotnet test`.
- **(b) Bench:** checked with `tools/Deskswap.CaptureBench` (or another tool) without anyone at the screen.
- **(c) On screen:** needs a person at the machine. Input injected by a script (SendInput) doesn't reach Deskswap's
  keyboard hook, so every key step is pressed by hand.
- **(d) Later milestone:** not built yet; skipped with the milestone named.

## Runs

| Run | Date | Commit | Machine | Who |
|---|---|---|---|---|
| M3 | 2026-12-10 | `505c155` (main) | Windows 11 Pro 26300, two 1920×1080 monitors (left `\\.\DISPLAY2`, right `\\.\DISPLAY1`, primary), RTX 4060 Ti, taskbar "combine: always", "show apps on the taskbar where the window is open" | Owner on screen, Claude session for tests, benches and the log |

Result: **pass**, **fail** (with an issue draft), **partial**, or **skipped** (with the reason).

## Before you start

1. Close nothing: Deskswap is meant to be tested with the windows you work with. Have at least: Chrome (two
   windows), File Explorer, Notepad, Calculator (a Store app), WhatsApp or another WebView2 app if you use one, and a
   video you can play full screen.
2. Build a Release of the commit under test, from the repository root, in your own terminal (not one inside the
   Claude app: there the log goes to a virtualized copy of `%LOCALAPPDATA%`):

   ```powershell
   dotnet build -c Release src\Deskswap.App
   ```

3. Start it:

   ```powershell
   Start-Process .\src\Deskswap.App\bin\Release\net10.0-windows\Deskswap.exe
   ```

4. After each batch, copy the log where the reviewing session can read it (`*.log` is ignored by git):

   ```powershell
   Copy-Item $env:LOCALAPPDATA\Deskswap\deskswap.log .\smoke-run.log -Force
   ```

5. Exit with the tray icon → **Exit** when done (it shows every hidden window first). Never end it from Task
   Manager except in the kill tests (S2.10, S2.11).

## (a) Unit tests

`dotnet test -c Release` from the repository root.

| § 13 item | Tests | M3 result | Note |
|---|---|---|---|
| Swap between monitors of different size or DPI: scaled and clamped | `WindowGeometryTests.Relocate_*` (5), `DesktopPoolSwitchingTests.GoTo_desktop_shown_on_other_monitor_swaps_and_windows_travel` | pass | The on-screen half is S2.3. |
| Next/previous skip desktops shown elsewhere and stop at the ends | `DesktopPoolSwitchingTests.GoToNext_skips_desktop_shown_on_other_monitor`, `GoToNext_at_the_end_reports_edge_and_changes_nothing`, `GoToNext_reports_edge_when_all_following_desktops_are_shown_elsewhere`, `GoToPrevious_skips_shown_desktops_and_stops_at_the_start` | pass | On screen: S1.4. |
| Removing a shown desktop, a hidden one, and the last one allowed | `DesktopPoolLifecycleTests.RemoveDesktop_hidden_moves_its_windows_to_target_desktop_and_shows_them`, `RemoveDesktop_shown_switches_to_previous_free_desktop_and_merges_windows`, `RemoveDesktop_shown_uses_next_free_desktop_when_none_before_it`, `RemoveDesktop_below_monitor_count_is_not_allowed` | pass | On screen: S1.16, S1.21, S2.7. |
| Go to N when N doesn't exist | `DesktopPoolSwitchingTests.GoTo_missing_number_reports_not_available` | pass | On screen: S1.5. |
| Monitor unplugged: hidden, recoverable, back on reconnect | `DesktopPoolMonitorTests.Disconnecting_hides_the_desktop_and_keeps_it_in_the_pool`, `Windows_moved_by_Windows_after_a_disconnect_stay_on_their_desktop_and_are_hidden`, `Reconnecting_gives_the_monitor_its_desktop_back_from_wherever_windows_are`, `Hold_mode_*` | pass | On screen: S2.12. |
| Dock/undock: monitor count and `\\.\DISPLAYn` names change | `DesktopPoolMonitorTests.A_new_monitor_with_no_free_desktop_gets_a_new_one`, `Reconnecting_after_the_desktop_was_taken_uses_the_lowest_free_desktop`, `Remembered_monitors_survive_a_snapshot_round_trip`; `MonitorLayoutTests.*` | pass | On screen: S2.12 (count only). |
| Window handle reused by a new window | `DesktopPoolWindowTests.Windows_with_the_same_handle_but_another_process_are_different`, `HiddenWindowJournalTests.Same_handle_from_another_process_is_a_separate_entry` | pass | Can't be made to happen by hand. |
| An app shows its own hidden window: activation switches | `DesktopPoolActivationTests.*` (6), `ChangeApplierSummonTests.*` (5) | pass | On screen: S1.12, S1.13. |
| An app that re-shows itself right after being hidden doesn't ping-pong | `DesktopPoolActivationTests.Windows_that_may_not_activate_are_hidden_instead`, `Enforce_mode_hides_instead_of_switching`, `When_two_hidden_desktops_ask_at_once_the_foreground_window_wins` | pass | No app known to do it on demand; the log's "keeps showing itself" line is watched in every batch. |
| Moving the focused window to the next desktop: it follows | `DesktopPoolMoveAndPinTests.MoveWindowToNext_moves_it_and_the_monitor_follows`, `MoveWindowTo_hidden_desktop_follows_the_window` | pass | Focus and stacking are on screen: S1.8. |
| Undrawn window detection (the slide's wait) | `WindowDetailTests.*` (11) | pass | On screen: S2.1. |
| Corrupt journal is kept as a backup | `HiddenWindowJournalTests.Corrupt_file_is_quarantined_not_deleted` | pass | `settings.json` itself is M4. |

## (b) Benches

Run from the repository root with Deskswap not running. Each briefly shows test windows or a colored strip.

| § 13 item | Command | M3 result | Note |
|---|---|---|---|
| A slide whose thread is held up never shows the desktop between its pictures | `dotnet run -c Release --project tools/Deskswap.CaptureBench -- seams 30` | pass | Two runs. Last picture first, held up 4 ms: 0 seam frames in 60 slides. But 3 of those 60 slides showed the desktop for one frame at an **edge** (2 + 1 frames), where the README's run had 0 in 30; not held up: 0 in 60. The old order, held up: 15 and 6 of 30. Polish note P1. |
| Switching after the screen sat still never flashes the wallpaper | `$env:DESKSWAP_BENCH_FLUSHES='2,3'; dotnet run -c Release --project tools/Deskswap.CaptureBench -- coverup 20` (the default `0,1` doesn't include Deskswap's wait of 3 frames) | pass | Waiting 3 frames (Deskswap's): 0 of 60 switches, idle 0.2 / 3 / 15 s. 2 frames: 1 of 60. 1 frame: 15 of 60; at once: 39 of 60. |
| Cross-slide: 0–1 late frames on the 120 Hz and the 60 Hz monitor | `dotnet run -c Release --project tools/Deskswap.CaptureBench -- overview 30` (covers both screens for about 20 s each) | pass | 30 cross-slides a monitor, 2 windows a desktop: `DISPLAY2` 1 late of 1165 frames, `DISPLAY1` 2 late of 1162; worst gap median 9.0–9.1 ms; key to switch 19–21 ms. Both monitors paced about 8.2 ms here, so the 60 Hz half rests on S1.19. |

## (c) On screen

Two sittings of about 20 minutes, least disruptive first. "Left" and "right" are the two monitors; the mouse
decides which monitor a shortcut acts on (the target monitor, design §3.3), so keep it on the monitor named.

Set up before S1: on the **right** monitor, put WhatsApp (or any WebView2 app: Teams, the new Outlook) on a desktop
of its own (desktop 3: `Win+Ctrl+D` adds one), go back with `Win+Ctrl+←`, and don't visit desktop 3 until S2.1. It
needs to be away for at least 5 minutes.

### Sitting 1: switching, overview, windows (about 20 min)

| # | Do | Expect | M3 result | Note |
|---|---|---|---|---|
| S1.1 | Start Deskswap (above). | Tray icon. Log: "Started with 2 monitors and N desktops." No window moves or vanishes. | | |
| S1.2 | Mouse on the left monitor: `Win+Ctrl+→`, then `Win+Ctrl+←`. | The left monitor slides left, then right (350 ms); the right monitor doesn't move. Pill at the top center of the left monitor: "Desktop 2" with dots. The taskbar stays put. | | |
| S1.3 | Same, five times quickly, and once holding `Win+Ctrl+→`. | Slides carry on, no wallpaper flash, no old window flashing in, no blank (white or dark) window sliding in. | | |
| S1.4 | On the left monitor go to the last desktop and press `Win+Ctrl+→` again; go to the first and press `Win+Ctrl+←`. Then with the right monitor showing desktop 2, from desktop 1 on the left press `Win+Ctrl+→`. | At the ends: the pill only (no slide, nothing changes). Next skips the desktop the right monitor shows. | | |
| S1.5 | `Win+Ctrl+9` (with fewer than 9 desktops). | A pill says there's no such desktop; nothing switches. | | |
| S1.6 | Left monitor: `Win+Ctrl+2` while the right monitor shows desktop 2. | A swap: both monitors go black and the two desktops cross to the other monitor, the one arriving under the mouse in front. Windows land at the same relative place. | | |
| S1.7 | Maximize Chrome, minimize Notepad, on one desktop. Switch away and back, swap that desktop to the other monitor (`Win+Ctrl+N`), swap it back. | Chrome comes back maximized on the right monitor each time; Notepad stays minimized (its taskbar button there) and restores normally. | | |
| S1.8 | Click into Notepad, `Win+Ctrl+Shift+→`. Type a few letters. | The monitor slides to the next desktop with Notepad on it, on top, and the letters go into Notepad. | | |
| S1.9 | In Notepad, open **File → Open** (leave the dialog open). Switch away and back. | The dialog leaves and comes back with Notepad, still in front of it. | | |
| S1.10 | Taskbar order: on one desktop with Chrome, Explorer, Notepad, Calculator, drag one taskbar button to a new place. Switch away and back three times. | Buttons come back in the order you left them, your drag included. Log: "Taskbar order learned …", then "Taskbar order check …: as expected." | | |
| S1.11 | Calculator (a Store app) on desktop 2 of the left monitor; go to desktop 1. | Calculator's button stays on the taskbar while it's hidden (known limit, design §7). | | |
| S1.12 | Click Calculator's taskbar button from desktop 1. | The monitor slides to desktop 2 and Calculator is in front. Log: "Brought to the front while hidden …". | | |
| S1.13 | Activation by an app: with Chrome on a hidden desktop, click a link in another app (or a notification of an app whose window is hidden). | The monitor switches to that window's desktop (no slide for an app's own request) and the window is in front. | | |
| S1.14 | `Win+Tab`; then `Win+Tab` again. `Win+Ctrl+↑`; `Esc`. Tray icon left-click; click empty space. | The overview opens on both monitors at once (windows shrink to tiles, wallpaper blurs) and closes by each way. Right-click on the tray icon still shows the menu. | | |
| S1.15 | `Win+Ctrl+↓` with Chrome focused. | Every Chrome window on every desktop, grouped by desktop. Click one on a hidden desktop: that desktop is shown and the window focused. | | |
| S1.16 | Overview: point at the strip (it expands to cards). Click `+`; `Ctrl+N`. Double-click a new card's name, type "Test", `Enter`. Drag that card to the first place. Point at it and click its `×`. | A desktop is added each time (card grows in); the name shows on the card and in the pill later; the card moves and the others slide aside; × removes it (card shrinks away). | | |
| S1.17 | Overview: drag a window tile onto another desktop's card; onto `+`; into the other monitor's window area. | The window moves there each time; the view never switches while dragging; the target card highlights; the card picture updates at once. | | |
| S1.18 | Overview: click another desktop's card. Then open it again and press `2`. | Zoom: the chosen desktop's windows grow from the card into place, wallpaper sharpens in place, desktop icons fade in; nothing jumps at the end. | | |
| S1.19 | Overview open: `Win+Ctrl+→` and `Win+Ctrl+←`, on each monitor, a few times. | The window area cross-slides; arriving tiles fade into live previews without popping; the strip's highlight moves. Log: "Preview motion" lines with 0–1 late on both monitors. | | |
| S1.20 | Pin: focus Notepad, `Win+Ctrl+Shift+P`; switch desktops on its monitor; unpin with the overview's pin button. | Pill "Window pinned to every desktop"; Notepad stays through switches; after unpinning it stays on the desktop shown. | | |
| S1.21 | `Win+Ctrl+D`, then `Win+Ctrl+F4` on that empty desktop. | Add slides to the new desktop; remove goes back without a slide. | | |
| S1.22 | Copy the log (above). | | | |

### Sitting 2: harder cases, then the disruptive ones (about 20 min)

| # | Do | Expect | M3 result | Note |
|---|---|---|---|---|
| S2.1 | Right monitor: go to desktop 3 (WhatsApp, away 5+ minutes). Do it two more times after 2–3 minutes away. | WhatsApp slides in drawn, never white. Log: the slide line says "Taken n times … until the windows in it had drawn" or names what wasn't drawn ("Plain in it …"). | | |
| S2.2 | The same in the overview: leave desktop 3 for a few minutes, open the overview, click desktop 3's card; and once with the overview open, `Win+Ctrl+→` onto it. | Its previews never show white or dark in the zoom or cross-slide. | | |
| S2.3 | Mixed DPI (optional): Settings → Display → right monitor → Scale 125%. Swap a desktop with windows between the monitors (`Win+Ctrl+N`) and back. Set the scale back. | Windows land scaled and inside the monitor, not cut off. Known: they rescale just after the zoom/slide. | | |
| S2.4 | A slide cut short: hold `Win+Ctrl+→` and press `Win+Ctrl+2` during it; and switch while an app opens a window (start Notepad from Run and switch at once). | The slide stops, the desktop shows as it is. Log: "Desktop slide (cut short by …)". | | |
| S2.5 | Full screen: Chrome `F11` on the left monitor, switch away and back; a YouTube video full screen, same. | The whole monitor slides (no band left standing). The taskbar may come back over the slide when leaving. | | |
| S2.6 | Exclusive full-screen game (if you have one): start it, `Alt+Tab` out, switch desktops on the other monitor, go back into it; `Win+Ctrl+→` while it's in front. | The game keeps exclusive mode (no flicker to windowed, no crash), may stutter as a slide passes. | | |
| S2.7 | Removing desktops: with 4+ desktops, from the overview remove a hidden one with windows, then the shown one, then keep removing until two are left (one per monitor). | Windows of a removed desktop merge into the one that takes its place. With two left the `×` is gone/disabled (tooltip); `Win+Ctrl+F4` shows a pill and nothing happens. | | |
| S2.8 | Elevated: open Terminal **as administrator**. Switch desktops with the mouse on its monitor while it is in front; click another window and switch. | It stays visible on every desktop. A one-time tray tip about administrator windows. With it in front, shortcuts don't work and a panel says so on that monitor. | | |
| S2.9 | Emergency: `Win+Ctrl+Shift+F12`; again. Then tray → **Show all windows and pause** → **Resume**. | Every window shows and Deskswap pauses (shortcuts go to Windows); the second press resumes. | | |
| S2.10 | Kill test, watchdog: have windows on hidden desktops on both monitors. Kill only the main process (the watchdog is the same exe started with `--watchdog`): `Get-CimInstance Win32_Process -Filter "Name='Deskswap.exe'" \| Where-Object { $_.CommandLine -notlike '*--watchdog*' } \| ForEach-Object { Stop-Process -Id $_.ProcessId -Force }` | Within a second or two every hidden window shows. Log: "Watchdog restored n hidden windows." | | |
| S2.11 | Kill test, restart: start Deskswap again, hide windows again (switch so both monitors have hidden desktops with windows). Kill both processes, watchdog first: `Get-CimInstance Win32_Process -Filter "Name='Deskswap.exe'" \| Sort-Object { $_.CommandLine -notlike '*--watchdog*' } \| ForEach-Object { Stop-Process -Id $_.ProcessId -Force }`. Windows stay hidden. Start Deskswap. | On start every hidden window shows. Log: "Recovered n hidden windows at startup." | | |
| S2.12 | Monitor unplug (optional): with windows on both monitors' desktops, unplug the right monitor's cable (or Win+P → "PC screen only"), wait 10 s, plug it back (Win+P → "Extend"). | The right monitor's windows don't pile onto the left; they come back on the right with their desktop on reconnect. Log: "Displays are changing …", "Monitors changed: now 1/2". | | |
| S2.13 | Dock/undock a laptop (optional; needs a laptop). | Monitor count and names change; desktops follow their monitors. | | |
| S2.14 | Exit from the tray, copy the log. | "Exited; showed n hidden windows." Every window visible. | | |

## (d) Later milestones

| § 13 item | Milestone | M3 result |
|---|---|---|
| Reboot: layout restores within the restore period | M4 (auto-remember and restore after reboot) | skipped: M4 |
| Two windows of the same app with different titles restore to their own desktops | M4 (same) | skipped: M4 |
| Corrupt `settings.json`: backup and defaults; shortcuts not lost on upgrade | M4 (the settings file comes with the settings window; until then Deskswap runs with defaults) | skipped: M4 |
| A shortcut already registered by another app: report the conflict in Settings | M4 (settings window with shortcut editor) | skipped: M4 |

## Results of the M3 run

Filled in as the run goes.

## Issues found

None yet.

# Deskswap Design

Status: draft v1 (2026-11-20). This is the source of truth for behavior. Code and tests follow it.
When a decision changes, update this document in the same change.

## 1. Goal

Give Windows 11 multi-monitor users the macOS experience of virtual desktops: switching one screen
leaves the others alone. Deskswap keeps **one shared pool of desktops**, and each monitor shows one of them.

**Core first, then features.** The core is independent desktops per monitor, and it must be excellent: switching,
swap, slide, overview, never losing a window, monitors coming and going, finding your desktops after a restart,
settings and shortcuts (M1–M5). Features are built on it and come after it: workspaces, app rules, group by app in
the overview, per-desktop wallpaper and icons (§14).

**Non-goals**
- Changing or patching Windows' own virtual desktops (they always switch every monitor at once).
- Window tiling or snapping.
- Windows 10 support. Windows 10 is out of support, so we target Windows 11 only.

## 2. Glossary

| Term | Meaning |
|---|---|
| **Pool** | The ordered list of Deskswap desktops. Position in the list = desktop **number** (1-based). |
| **Desktop** | A set of windows, with a stable internal id, an optional **name** and (later) a wallpaper. |
| **Monitor** | A connected display, identified by a stable hardware id, not `\\.\DISPLAYn`. |
| **Shown** | The desktop a monitor currently displays. Its windows are visible. |
| **Managed window** | A top-level window Deskswap assigns to exactly one desktop. |
| **Pinned window** | Visible on every desktop of the monitor it's on. |
| **Unmanaged window** | Ignored by Deskswap: not eligible (§7), or elevated (§6.4). |
| **Target monitor** | The monitor a shortcut acts on: **the monitor under the mouse cursor**. |

## 3. Desktop model

### 3.1 Invariants

1. Every connected monitor shows exactly one desktop.
2. A desktop is shown on at most one monitor.
3. Pool size ≥ number of connected monitors. Maximum 16 desktops. Direct shortcuts cover 1–9.
4. Every managed window belongs to exactly one desktop. Its visibility = "its desktop is shown".
5. Pinned and unmanaged windows are never hidden by Deskswap.
6. Desktop numbers change only when the user adds, removes or reorders desktops. Never automatically.

### 3.2 Lifecycle (macOS-style)

- **First run:** the pool has one desktop per connected monitor. Monitor *k* (left to right) shows desktop *k*.
- Desktops are created and removed **only explicitly**. Empty desktops are kept.
- **Add** (`Win+Ctrl+D`): append a desktop at the end and switch the target monitor to it.
  The overview "+" only appends; it doesn't switch.
- **Remove** (`Win+Ctrl+F4` removes the desktop shown on the target monitor; the overview "×" removes any desktop):
  - Not allowed if it would break invariant 3. Show an indicator explaining why.
  - If the desktop is shown on monitor M, M switches to the nearest desktop not shown elsewhere
    (previous first, then next), and the removed desktop's windows move there.
  - If it isn't shown, its windows move to the desktop shown on the target monitor.
  - Desktops after it shift down by one.
- **Reorder:** drag in the overview (later milestone). Names and windows stay with their desktop.

### 3.3 Switching

| Action | Behavior |
|---|---|
| **Go to N** (`Win+Ctrl+N`) | If the target monitor already shows N: show the indicator only. If another monitor shows N: **swap**, so the two monitors trade desktops. Otherwise the target monitor shows N. If N doesn't exist: show the indicator only. |
| **Next / previous** (`Win+Ctrl+→/←`) | Move the target monitor to the next/previous desktop number that **isn't shown on another monitor** (skip those). At the end, stop: no wrap, indicator only. |
| **Swap** | Each monitor shows the other's desktop. Windows travel with their desktop (§3.5). |

On every switch the incoming desktop's windows come back **in the stacking order they had**, and its top-most
window gets focus (or the dialog it has open, §7). That is the window that was active when the desktop was left, so no separate "last active"
tracking is needed.

A switch never waits for another app. Showing or moving another process's window synchronously waits until
that app handles the message (Chrome took 7–12 ms per window), so windows are shown asynchronously: each app
shows its own window when it gets to it. Windows puts every shown window on top, so async shows would land in
whatever order the apps answer. To keep the order exact, Deskswap first stacks hidden windows of its own
("anchors", one per shown window) at the top in the wanted order, which doesn't wait since they are its own,
then posts each shown window to go right below its anchor. Topmost windows go to the top of the topmost band
instead. Where a window lands doesn't depend on when it is posted, so the shows are posted one after another in
taskbar order, each once the window before has shown, to keep the taskbar's buttons in place (§9). Nothing waits
for that: the first show is posted during the switch, the others by a thread of Deskswap's own (the show chain) as
Windows reports each window shown. The window to focus is focused right after its show is posted. Focus is set directly when Windows allows it
(`SetForegroundWindow`); otherwise Deskswap briefly attaches to the foreground app's input, which waits for that app.

### 3.4 Moving windows

| Action | Behavior |
|---|---|
| **Move focused window to next/previous** (`Win+Ctrl+Shift+→/←`) | Target = next/previous desktop not shown on another monitor (same skip rule). The window moves there and the monitor **follows** (switches to it). At the end: indicator only. |
| **Move focused window to N** (`Win+Ctrl+Shift+N`) | If N is shown on another monitor, the window moves to that monitor and gets focus. Otherwise the window moves to N and its monitor follows. |
| **User drags a window to another monitor** | It joins the desktop shown on that monitor. |
| **Overview drag and drop** | Move a window to any desktop. The view doesn't follow. |

### 3.5 Windows travel with their desktop

When a desktop is shown on a different monitor than last time (swap, reconnect), its windows move to
the new monitor:
- Position and size are scaled to the new monitor's work area, then clamped to fit.
- Maximized windows stay maximized on the new monitor. Minimized windows stay minimized.
- Each window's position relative to the desktop's last monitor is remembered. Moving it back restores
  its exact rectangle when the monitor is the same.

### 3.6 Pinning

- **Pin window**: `Win+Ctrl+Shift+P` toggles the focused window (later also from the overview). The window
  stays visible on every desktop **of its monitor**, and stays on that monitor. Pins are saved in the layout.
- **Pin app**: a rule (§5.2) that pins every window of an app.
- Unpinning a window assigns it to the desktop currently shown on its monitor.

## 4. Monitors

- **Identity:** use a stable id from the Windows Display Configuration APIs (device interface path and
  EDID manufacturer/product/serial). `\\.\DISPLAYn` names change after docking or reboot.
- **Order** for "monitor k": left to right by position, then top to bottom.
- **Disconnect:** Deskswap hides the windows of the desktop that monitor was showing. The desktop
  **stays in the pool** and Deskswap remembers which monitor showed it. Windows moves the windows of a
  disconnected monitor elsewhere, or minimizes them ("Minimize windows when a monitor is disconnected", on by
  default in Windows 11) with their restore position moved elsewhere. Either way their position on screen is no
  longer where the user left them, and Windows doesn't put them back on reconnect: they are hidden by then.
- **Where windows were:** while the displays are settled (not while they settle, nor in the 3 s hold below),
  every reconcile notes where each window on screen is and how it is shown (normal, maximized or minimized). It
  costs about 0.1 ms. When a monitor goes away, what was noted for its windows is kept, and nothing Windows does
  to them afterwards is noted over it.
- **Wait for displays to settle, then hold:** Windows changes the display arrangement in several steps
  (a reconnected monitor first appears with a temporary arrangement) and moves windows on its own while it
  does, both on disconnect and, with "remember window locations", on reconnect. Before every pass Deskswap
  compares a cheap display fingerprint (monitor handles, bounds, work areas) with its layout. If they differ,
  or a window is on an unknown monitor, it **stops all window decisions and ignores shortcuts** until the
  fingerprint has been stable for 0.75 s; it never reconciles with an incomplete view (missing windows would
  look closed). Then it applies the change and, for **3 s**, holds the layout: a window found on another
  monitor than its desktop's is moved back instead of being treated as dragged by the user.
- **Reconnect:** the monitor shows the desktop it showed before, if no other monitor is showing it.
  Otherwise it shows the lowest-numbered desktop not shown anywhere. If there is none, a desktop is
  added (invariant 3). A desktop that comes back on the same monitor gets its windows back **exactly where
  they were**, as they were: a window Windows minimized is restored (without activation, just ahead of the rest
  of its desktop), a maximized one is maximized there again, and one that was minimized stays minimized. A window
  with nothing noted (it appeared while the displays were settling), or a desktop shown on another monitor, is
  moved from wherever it actually is instead (§3.5). The log says how many were put back and names any that
  weren't.
- **Resolution, DPI or arrangement changes:** re-clamp the windows on affected desktops. No change of
  desktop assignment.
- **Always:** if Deskswap loses track of a monitor, every window ever hidden for it must still be
  recoverable (§8).

## 5. New windows, rules and restore

### 5.1 Default placement

A new eligible window joins **the desktop shown on the monitor where it appears**.

### 5.2 Rules (explicit, user-defined)

A feature after the core (§14), not in M4.

A rule matches windows by **app** and optionally by **window class** or a **title pattern** (case-insensitive,
with `*` and `?` wildcards). The app is the one the taskbar shows the window under (§9, `AppIds`): the window's
AppUserModelID, else its Store app's, else its executable path. Every Store app's window belongs to
`ApplicationFrameHost.exe`, and Chromium gives each browser profile and each installed web app an AppUserModelID of
its own, so matching by executable path alone couldn't tell those apart. Its action is one of:
- **Always on desktop N** (by desktop id, so it survives reordering).
- **All desktops** (pin).
- **Ignore** (unmanaged, like an elevated window, §6.4).

Rules apply to every new window, at any time, and take priority over everything else. The first rule that matches
wins. If a ruled window opens on a desktop that isn't shown and the window is in the foreground (you just launched
it), its desktop is shown (§5.4). Otherwise it waits there hidden. If the rule's desktop is shown on another
monitor, the window moves there (§3.4). A rule acts when a window appears, and again if its title changes in the
first few seconds (a title pattern may only match once the title settles), but it never holds a window: a ruled
window the user moves elsewhere stays there. A rule whose desktop was removed does nothing until it is edited.

### 5.3 Auto-remember (restore after a reboot)

**Deskswap never opens apps.** After a restart the desktops come back at once (their number, names and order, and
which monitor shows which). Windows come back only when their apps reopen: through Windows' "Automatically save my
restartable apps and restart them when I sign back in", startup apps, or the user, and many apps then restore their
own windows (browsers, editors, Office). Deskswap's part is only to put each of those windows back on the desktop it
was on, rather than letting them all pile up on the desktop that happens to be shown. An app nobody reopens leaves
its desktop as it is. Settings → General → "Put windows back on their desktops after a restart" (on by default) turns
this off; the desktops still come back. Opening apps on purpose is what workspaces are for (§14,
[workspaces.md](workspaces.md)).

macOS works the same way: Spaces survive a restart, the system reopens apps ("Reopen windows when logging back in"),
and each app decides where its windows go. Many put every window on the first Space, since apps have no public way to
choose one (m4-plan.md §2.0). Deskswap recognizes the windows from outside, so it can do it for every app.

- Deskswap saves a **layout snapshot**: pool (order, names), monitor → desktop mapping, and for each
  managed window (pinned ones too) its **fingerprint**: app identity (app as in §5.2, exe path, class, title),
  monitor and placement (rectangle, and normal, minimized or maximized), next to its desktop.
  - The app is the taskbar's (§9): the window's AppUserModelID, else its Store app's, else the exe path. So Chrome
    profiles, installed web apps and Store apps each have their own; Calculator is
    `Microsoft.WindowsCalculator_8wekyb3d8bbwe!App`, not `ApplicationFrameHost.exe`. A Store frame read before its
    hosted app is there keeps being read until it is, at each save (never in a switch).
  - Classes are saved without the parts that change with every process (WinForms' `.app.0.<hash>_r6_ad1`, WPF's
    `HwndWrapper[…;<guid>]`, and the addresses in ATL's and MFC's) or with an update of the app (Qt's version, in
    Telegram's `Qt51518QWindowIcon`).
  - A window is read when it joins the pool and its title again when it changes (`EVENT_OBJECT_NAMECHANGE`), both at
    the next save rather than as it happens. Its monitor and placement are where Deskswap last saw it on screen
    (§4), so a hidden window keeps where it was.
  - The snapshot also records the boot and sign-in it was taken in (the session's sign-in time, so restarting
    Deskswap as administrator is still the same sign-in).
  - It is saved at session end (§8). Titles change all the time (the active tab), so a change of title or placement
    alone is saved at most once a minute; a change to the pool within 2 s.
- **Deskswap restarted, windows still alive:** match by window handle + process id + process start time.
  The layout returns exactly.
- **After a reboot or sign-in** (the snapshot is from another boot or sign-in): the pool and monitor mapping are
  restored at once. For a **restore period** (2 minutes after Deskswap starts, configurable), each new window is
  matched **one-to-one** against unused snapshot entries: same app, then the best title match. Windows already open
  when Deskswap starts count as new. A match puts the window back on its saved desktop. Windows without a match use
  rules, then default placement.
  - A Store app's window is matched once its app is known (it is reported a moment after the window appears).
    After 2 s without one, only an identical title matches: the frame host's path stands for every Store app.
  - The executable path of an app that updates into a versioned folder (`app-1.2.3\`) still matches, also when the path
    is its app id (Slack).
  - Titles settle after a window appears (a browser shows "New Tab" until its page loads), so for a few seconds a
    match stays provisional (10 s from when the window appeared): while the app's windows' titles change they may trade
    entries. Once the user moves, pins or clicks a window, it stays put. An exact title doesn't make a match final: "New
    Tab" may be a saved window's exact title and every new one's.
  - **Which entry is best** (`RestoreMatcher`): the same title, the same class, the same version's path, then the words in common, in tenths
    and without those all the app's titles share. Ties go to the entry the window already has, then to the desktops the
    monitors showed, then by desktop number, with pinned windows last, so identical titles always end the same way.
  - A window that closes while its app is still matched, untouched by the user, frees its entry (a splash screen, an app
    that restarts itself).
  - **A second reboot in the middle:** saved windows that haven't come back stay in the layouts saved meanwhile, until
    they are matched or expire. Time passes while Deskswap is paused, but they expire only once it resumes.
  - **An app opened later:** within 30 minutes of Deskswap starting, an app's first launch whose windows still have
    unused entries gets its windows matched for 15 seconds from its first window (opening Chrome at minute 5 puts
    its restored windows back on desktops 3 and 4). Later launches of the same app don't.
  - **Where a window goes** (`LayoutRestore` decides, `DesktopPool.Reconcile` applies it with everything else, so hides are
    journaled as always): to its saved desktop, and pinned if it was pinned. If that desktop is on another monitor than
    the one the window opened on, it travels there (§3.5), to its saved rectangle if that is on that monitor. A window
    that loses its match goes back to where it opened.
  - **The monitors keep the desktops they show** while windows come back. A window that shows itself again while it loads
    doesn't switch its monitor (§5.4) for 10 s, unless the user opened it, clicked it, brought it
    to the front or has made a launch press (below) since.
  - **An app the user just opened** is followed: if all its windows went to hidden desktops, its monitor switches to the
    desktop of the one in front, or opening it would seem to do nothing. After the restore period, being in front is
    enough. During it, Windows and startup apps open windows in front too, so the user must also have made a
    launch press in the 10 s before the window appeared. When unsure, the monitor stays as it is: a window the user can
    find on its desktop is better than a monitor that changes by itself. If the app may still open a window that belongs on screen,
    the switch waits up to 2 s for it.
  - **A launch press** is a click, or Enter with the keyboard there, on something apps are opened from (`PressedWindow`):
    any window of the program that is Windows' shell (taskbar, tray, desktop, File Explorer), or a launcher. Start,
    Search, PowerToys' launchers and tray apps' menus are known by what they are, not by name: their app has the window
    in front and no ordinary window (one that gets a taskbar button). An app with one is an app the user works in: a
    click there doesn't count, so an app opened from a link or from a terminal isn't followed during the period.
    Overlays and the touch keyboard never take the keyboard, so they don't count; nor does the lock screen.
    - One press opens one app. A press that brought another open window to the front opened none. It stays used while it
      is held; only a new press counts again, and a held key's repeats and its release are no new press.
    - What was pressed before Deskswap started, or is still held then, doesn't count. Nor does a click on the overview
      button (§6.5), although it is on the taskbar.
    - A launcher closes as soon as it gets the press, so the window in front one reading earlier counts too.
    - Still possible: the user opens an app, and an app Windows reopens comes to the front first.
  - **Clicks and Enter** are read every 30 ms, only during the restore period and for 10 s after a window appears. That
    is often enough to see the button down: Windows' "pressed since you last asked" is shared by every app, so another
    one can use it up, and asking only when a window appears missed clicks.
  - **Log:** one line when a restore starts, or why it isn't needed; one for each window placed; why an app was followed
    ("was just opened (click in explorer (Shell_TrayWnd) 1.2 s before)"); "Restored n of m windows (k by title, j by
    app only)" and the windows not seen when the period ends, or "Restore cut short" if Deskswap exits before.
  - Plan and details: [m4-plan.md](m4-plan.md) §2.1.
- **Outside these periods, auto-remember is off.** A new Chrome window you open on desktop 1 stays
  on desktop 1, even though Chrome "lived" on desktop 3 before. Only explicit rules move new windows.

### 5.4 Activation (macOS "switch to a Space with open windows")

When a window on a hidden desktop asks for attention, its monitor **switches to that desktop** and the
window comes to the front. Examples: an app shows its own hidden window, you click its notification,
or you relaunch an app that brings its existing window forward.

Detected as: an eligible window of a hidden desktop is visible without Deskswap having shown it. Window
events (show, foreground, title change, …) trigger a check within about 40 ms. The monitor the window is on
switches to its desktop; the rest of that desktop is brought from wherever it is.

A window Deskswap hid that **becomes the foreground window while still hidden** asks for attention too. That
is what clicking a Store app's taskbar button does while its window is on a hidden desktop (§7): the button
stays, and each click activates the hidden window without showing it, so on its own it would do nothing.

- **The foreground event is the trigger**, never the foreground window a later check finds: the window Deskswap
  just hid may still be the foreground one, for instance when the desktop switched to has no window to focus.
  It counts even within the 1.5 s after Deskswap hid it, **once its hide has landed** (Deskswap has seen the
  window's hide event): only a click or its app makes a hidden window the foreground window. Before that it
  doesn't count. When the window in front is hidden, or the overview closes, Windows hands the focus to the next
  window, which may be one whose hide is still on its way; Deskswap handles events after the fact and would find
  it hidden and take it for a click, undoing the switch the user just asked for. A hide that never lands (the app
  is hung) stops holding it back after 1.5 s.
- **It comes back as a taskbar click brings a window back:** in front of the rest of its desktop, focused, and
  restored if it was minimized (it may have been minimized when its desktop was left). The switch slides like a
  shortcut's, with its indicator (§6.2): the window wasn't on screen.
- **It doesn't count toward the "no ping-pong" rule below** and isn't held back by it: the user chose it.
- Once it is shown, a click on its button minimizes it, as for any window in front.

- **Deskswap's own hides don't count.** Hiding is asynchronous, so a window Deskswap hid less than 1.5 s ago
  is treated as hidden even if it still looks visible.
- **Several at once:** the foreground window wins; windows of other hidden desktops are hidden again.
- **Enforce, don't follow, when the layout is being re-applied:** at startup, on resume and after a display
  change, visible windows of hidden desktops are hidden instead.
- **No ping-pong:** a window that triggers two switches within 10 s (an app that keeps showing itself right
  after being hidden) is not followed for a minute; it is hidden instead, and the log says so.

## 6. Shortcuts, input and feedback

### 6.1 Default shortcuts

All of these can be changed in Settings. Deskswap takes over the Windows shortcuts it uses through a
low-level keyboard hook.

| Shortcut | Action |
|---|---|
| `Win+Ctrl+←` / `Win+Ctrl+→` | Previous / next desktop on the target monitor (§3.3) |
| `Win+Ctrl+1…9` | Go to desktop N (swap if shown elsewhere) |
| `Win+Ctrl+Shift+←` / `Win+Ctrl+Shift+→` | Move the focused window to the previous / next desktop, following it |
| `Win+Ctrl+Shift+1…9` | Move the focused window to desktop N (if another monitor shows N, the window moves to that monitor). Replaces Windows' "open taskbar app N as administrator". |
| `Win+Ctrl+Shift+P` | Pin the focused window to every desktop of its monitor, or unpin it |
| `Win+Ctrl+D` | Add a desktop and switch the target monitor to it |
| `Win+Ctrl+F4` | Remove the desktop shown on the target monitor |
| `Win+Tab` / `Win+Ctrl+↑` | Toggle the Deskswap overview on every monitor |
| `Win+Ctrl+↓` | App windows: every window of the focused app, on every desktop (overview-ux.md §4) |
| `Win+Ctrl+Shift+F12` | **Emergency:** show all windows and pause Deskswap; press again to resume |

- **Touchpad:** Windows gestures don't send keys by default. The help screen explains how to set the
  4-finger swipes to custom shortcuts in Settings → Bluetooth & devices → Touchpad → Advanced gestures:
  left/right → `Win+Ctrl+←/→`, up → `Win+Tab`.
- **Mouse side buttons** that send `Win+Ctrl+←/→` work automatically.
- **The shortcut editor** (Settings → Shortcuts; `ShortcutEditor` in Core) lists every command with its shortcuts. Each
  can be changed, removed or reset, a command can have several, and "Reset all" can be undone until the next change. A
  change applies at once.
  - It refuses, with the reason: a key alone or with only Shift, what Windows never gives up (`Win+L`,
    `Ctrl+Alt+Del`), and a shortcut another command has.
  - **Typing with AltGr always wins.** Windows reports AltGr (right Alt on many layouts) as Ctrl+Alt, so `Ctrl+Alt+E`
    would otherwise take the é of US-International or the € of Spanish. The Ctrl that Windows adds has a scan code of its
    own (`0x21D`; undocumented, seen on build 26300), so AltGr never matches a Ctrl+Alt shortcut and can't be recorded as
    one. With a Ctrl that is really held, Windows adds none, so Ctrl with either Alt runs it, on every layout. With Win
    held nothing is typed, and AltGr counts as Alt.
  - **There is always a shortcut that pauses Deskswap and shows every window.** Its last one can be changed but not
    removed. If a settings file leaves none that works, the pause command gets `Win+Ctrl+Shift+F12` back at startup; if
    another command has it, the first free one from `Win+Ctrl+Shift+F11` down to `F1`. A notice says which.
  - **Recording:** the keyboard hook hands the shortcut pressed to the editor and to nobody else. Letting it through
    instead would make Windows act on it: `Win+Ctrl+D` would add one of Windows' own desktops. The pause shortcut still
    pauses. Recording lasts only while the recording box has the keyboard, and the hook also checks that Settings is the
    window in front, so shortcuts can't stay off.
- **Conflicts with other apps.** Deskswap's hook sees a key before Windows turns it into another app's hotkey
  (`RegisterHotKey`), so Deskswap wins those, as it does Explorer's `Win+Ctrl+D`. Settings (when its Shortcuts page opens, and
  for each new shortcut) reports a chord another
  app registered as a hotkey: it tries to register the chord itself, and failing with "already registered" means
  it is taken (no API says by whom). Chords in Deskswap's list of Windows' own shortcuts are shown as replaced, not as
  conflicts. Other apps' low-level hooks (AutoHotkey, PowerToys Keyboard Manager) can't be detected; one started
  after Deskswap sees keys first.
- Bindings are kept across upgrades: a new command gets its default keys unless the user already uses them for
  something else (§10).

### 6.2 Feedback

- **Indicator:** a pill near the top center of the monitor that changed shows "Desktop 3" (or the desktop's
  name) and a row of dots, one per desktop (this monitor's, other monitors', hidden), for about 1 second. It
  also appears at the ends of next/previous, and when an action isn't allowed. Look and motion:
  [overview-ux.md](overview-ux.md) §6 and §7.
- **Slide animation:** when a shortcut switches a monitor's desktop, that monitor's content slides horizontally,
  350 ms: left when going to a higher desktop number, right when going to a lower one. As on macOS, the old desktop
  slides out while the new one slides in beside it, gathering speed briefly and gliding into place, then dissolves
  into the real desktop (100 ms). Only the monitors that switch slide. A swap (§3.2) looks different, so it is clear
  the two desktops changed places: both monitors go black and each desktop travels across to the other monitor
  (350 ms, same curve), the two crossing on the way, the one arriving under the mouse in front, then dissolves into
  the real desktop there. It applies to go to N, next/previous, add, and moving a window with the monitor following
  it. It doesn't apply in the overview (that has its own, overview-ux.md §7), to removing a desktop (its windows stay
  on screen, merged into the desktop that takes its place), to switches an app's window asks for (§5.4: that window is
  already on screen; but a window brought forward through its taskbar button while hidden isn't, so that switch
  slides like a shortcut's), or while displays are settling or Deskswap is paused. Desktops with a full-screen window (a game
  or video) slide like any other, by choice; skipping or fading them instead was tried and read as broken next to the
  other switches. Wherever the taskbar is (any edge, any size, hiding itself) the slide covers only the work area, so
  the taskbar stays put and its buttons change in place. When a full-screen window (a game, a video, a browser in F11)
  is in front it hides the taskbar, so on that monitor the whole screen slides rather than just the work area; one
  behind other windows leaves the taskbar showing and gets the normal slide. Whether it is in front is read from the
  screen (a window above that monitor's taskbar covering the whole monitor, maximized or not), not from which window
  is in use. Leaving it, Windows brings the taskbar back about a tenth of a second after the switch, over the slide;
  it stays there, in place, and the new desktop's picture leaves it out. Putting the slide back over it each frame was
  tried: it showed as a blink of the taskbar, worse than letting it be. So was sliding the taskbar with every desktop:
  Windows animates its buttons for about a quarter of a second after a switch, so the new desktop's picture caught
  them half drawn, and the taskbar coming to the front flickered over the slide. Some games may stutter for a moment
  as the slide passes over them, or show a stale or black picture in it (§13).
  - **How:** right before the switch, each switching monitor's work area is covered with a picture of itself (the
    taskbar stays put). The cover's picture is handed to the compositor in one call (`UpdateLayeredWindow`), which
    puts it on screen no later than the hides the switch asks for right after, so the switch doesn't wait for it.
    Painted with GDI and made opaque instead, a cover showed up a few frames late, while the windows the switch hid
    vanished at once and the ones it showed hadn't drawn yet, so the wallpaper flashed in between (the owner saw it;
    in 33 of 44 test switches made at once). Waiting three compositor frames stopped that (0 of 60) but cost about
    20 ms before every switch; the cover handed over in one call flashed it in 0 of 120 switches made at once, on a
    120 Hz and a 59.94 Hz monitor, after the screen sat still 0.2 to 15 s (`tools/Deskswap.CaptureBench coverup`).
    The log's "for the screen to show it" is that wait, now 0. The switch then happens underneath at full speed, with Windows' own show/hide fade turned
    off for the windows it hides and shows (turned back on right after), or the next step would catch them half
    faded. Once it has landed (every hidden window gone, every shown one visible: apps do this asynchronously) and
    the new desktop's windows have had a couple of frames to paint, it is captured from under the cover and both
    pictures slide; at the end the new desktop's picture dissolves into the real desktop, so an app that repainted
    meanwhile never pops. Each picture is a window of its own, moved once per frame, and the compositor can draw a frame
    between two moves when the slide's thread is held up for a few milliseconds (it is, now and then: in about one
    slide in five a frame's work took over 8 ms). Moving the first picture first, such a frame showed a strip of the
    real desktop between the old and the new desktop's pictures (3 slides in 30 with the thread held up 4 ms,
    `tools/Deskswap.CaptureBench seams`); they move last first, so such a frame shows them overlapping by a few pixels
    instead (0 in 30). The slide's log line says in how many frames moving the pictures was held up.
  - A window that hasn't drawn since it was shown again is caught blank in the new desktop's picture, slides in
    blank and then fades into its real content. WhatsApp (WinUI 3 hosting WebView2) was seen white in it a few times
    after its desktop had been away a few minutes; saving the pictures on the owner's machine showed Chrome's page
    area, Explorer and Claude caught dark, and one window white, often (60–80 ms after the switch, drawn by 400 ms).
    So the new desktop's picture is taken again, each frame or so, while a window the switch showed looks undrawn in
    it, until 300 ms after the switch; then it slides as it is. Undrawn is told from the window's picture from before
    it was hidden (the one its card shows): on an 8 by 8 grid, at least 4 cells, and 40% of those that held anything,
    are one flat color now. The new picture is measured at the size of the earlier one, as if shrunk to it: at full
    size, thin text on a plain page (Notepad's, a small Store app's, a chat list) fell between the points measured
    while the card picture blurs it into gray detail, so a drawn window looked undrawn and was waited for up to the
    limit (#36; `tools/Deskswap.CaptureBench undrawn` checks the windows on screen). Parts that were empty, content
    that changed (a video) and windows over it look alike either way, so a drawn window is not waited for. On the owner's saved pictures this flagged every slide whose
    windows were caught undrawn and none of the rest. The log line says "Taken n times, … until the windows in it had
    drawn", or names those still not drawn when it gave up, each with its grid before and now ("detail
    00FF3C3C00000000 before, 0000000000000000 now", one bit a cell holding anything). It also names drawn windows the
    check measured at full size would have taken for undrawn. The overview's zoom and cross-slide wait for their live
    previews the same way (one rule, `PaintGate`, overview-ux.md §9), with each window's picture drawn on request. It couldn't be reproduced with windows of our own: an Edge app window and
    a WebView2 page in a WinForms window, hidden 1 s to 10 min as a switch hides them and shown again with the fade
    off, both drew on their first frame on screen, 22–41 ms after the show, well before the slide captures (about
    75 ms; `tools/Deskswap.CaptureBench unhide`). The slide's log line names any window the switch showed that is
    one plain color in the new desktop's picture ("Plain in it, maybe not drawn yet: WhatsApp.Root (#FFFFFF)"), which
    covers windows with no earlier picture. Input isn't delayed by the wait, only the slide's start. If the new desktop can't be captured, the old picture slides off on its own, uncovering
    it. A swap needs no capture after the switch: its two pictures are the desktops that move. The indicator pill
    appears with the switch, above the slide.
  - It never delays input, and the switch only by taking that picture and putting up the covers (the same capture the overview's desktop cards
    use, §12). Slides never queue. A shortcut that switches the same monitor the same way again while it slides
    (pressed repeatedly or held) carries it on: the next desktop joins the end of the moving row and the slide
    continues from where it is, at speed, to the new desktop; a desktop passed before its picture was taken is
    skipped, and while a key is held a new picture is taken at least every 150 ms so the row keeps moving. A new
    desktop's picture is never taken before its switch has landed, even then: taken earlier, it showed the old
    desktop's windows, which slid in and then vanished. A shortcut the other way stops the slide where it is and keeps
    it on screen until the new slide's cover is up over it (after its own switch lands, at most 100 ms), so the
    desktop never shows in between. Any other shortcut (a swap, another kind), opening the overview, pause, the
    emergency shortcut, a display change or any error takes it off the screen at once, and so does any other change to
    windows while it runs (an app showing or hiding a window of its own, a window moved): the desktop then shows as it
    is, without the rest of the slide. A change that hides, shows and moves no window leaves it running: an indicator
    alone (a shortcut pressed again at the end of the row, "no desktop that way") or a focus change used to take it
    off too, so the real desktop jumped into view mid-slide (twice in an afternoon of the owner's use). The slide's log line says what cut it short ("Desktop slide (cut
    short by …)"). It never takes focus or the
    mouse.
  - On by default; it can be turned off (`DeskswapSettings.SlideAnimation`, in Settings from M4). With Windows
    "Animation effects" off, the picture fades instead, in half the time.
- **Desktop names:** set in the overview or in the settings window (§10). Shown in the indicator, the overview and the
  settings window. The tray menu has no desktops (dropped, #8).
- **Overview button:** optional, on the taskbar (§6.5).

### 6.3 Overview (`Win+Tab`)

Full UX specification: [overview-ux.md](overview-ux.md). Summary:


Opens on every monitor at once. It shows:
- a strip of all desktops with live previews; with many desktops its cards rest small and the ones nearest the
  pointer grow (like the macOS Dock's magnification), and only if even small cards don't fit does it scroll, so every
  desktop and "+" stay reachable;
- the windows of the desktop shown on that monitor;
- "+" to add a desktop and "×" to remove one;
- drag and drop for windows (to any desktop) and desktops (to reorder);
- the ability to rename desktops.

`Esc` or `Win+Tab` closes it. Choosing a desktop zooms into it, as on macOS: the switch runs under the overview,
then its windows grow from the card to their places while the wallpaper sharpens in place (overview-ux.md §7, §9). A switch by shortcut while it stays open cross-slides
its window area. Thumbnails are captured **only while the overview is open**, using DWM thumbnails where possible.

### 6.4 Elevated (administrator) windows

Deskswap runs as a normal user, so Windows won't let it hide windows of apps running at a higher
integrity level (as administrator, or system processes). Such windows are detected by comparing the
process's integrity level with Deskswap's (a process whose level can't be read counts as higher) and are
left **unmanaged**: always visible, never moved. A one-time tray tip per session explains why.

The same rule (User Interface Privilege Isolation) keeps the keys typed into an elevated window from Deskswap's
keyboard hook, so **Deskswap's shortcuts don't work while an elevated window is in front** (Task Manager runs
elevated on Windows 11). This is Windows' security boundary, not something a normal app can work around. The
first time an elevated window comes to the front, a message on that monitor says so for a few seconds (on
screen, not as a notification, which Windows may silence). The tray menu has **Restart as administrator**
(Windows asks first; hidden when already elevated), which lasts until Deskswap is next started normally. Ways
to make it permanent:

- **M4:** an opt-in "Start as administrator" (Settings → General; a scheduled task with highest privileges), so
  shortcuts work everywhere and elevated windows can be managed too; the cost is that Deskswap runs with full
  rights. A Run-key entry can't do it: Windows blocks elevation in the sign-in path. Registering the task needs
  administrator rights, so turning the option on asks once (UAC). It is offered only to administrator accounts
  (for a standard user, "highest privileges" are the normal ones). The task starts Deskswap at normal priority
  (Task Scheduler's default, 7, is a background priority: below-normal CPU, low I/O and memory priority), with no
  time limit (the default stops a task after 3 days), on battery too. While it is on, the normal Run-key start is
  off; turning it off puts that back, and turning "Start Deskswap with Windows" off removes both.
  - **The change** is made by `Deskswap.exe --startup-task register|unregister <user SID>`, run through `runas`, with
    `schtasks`; its exit code says how it ended (`StartupTaskExit`). It refuses to register for another account than the
    one it runs as. When Deskswap itself runs as administrator, it makes the change without a question. The Run value
    changes only once the task was read back, so saying no, or a failure, changes nothing. At startup, a Run value found
    beside a working task is removed: it could start first and leave Deskswap without its rights.
  - **The task** is `Deskswap startup <user SID>`, one per user. The user may read it (Settings shows what it does without
    asking for rights); only administrators may change it. Its definition goes to `schtasks` in a folder only
    administrators can write to: in the user's temp folder, another program could change it before it is read.
    Task Scheduler's "End" may not kill Deskswap, because that would take the watchdog, in the same job, with it.
  - **Settings shows what the task does now**, read every 2 s with the normal start: on only if the task and its sign-in
    trigger are enabled, it has the highest rights, and the copy it starts is there. Otherwise it is off, and the text says
    why (turned off or changed in Task Scheduler; copy gone; Windows said no). Turning it on sets the task up again.
    A moved copy can't fix the task by itself as it does the Run value, so a tray notice says so at start.
  - **Who sees it:** an administrator with a filtered token, also while Deskswap runs as administrator (their token is
    then the full one of the pair, and the taskbar's process must be theirs), and anyone who has a working or broken task.
    A standard user doesn't, nor does anyone with UAC off, whose apps all have full rights already.
  - **The folder matters.** Windows starts the copy with full rights without asking, so whoever can write to its folder
    can get those rights. When an account other than Administrators, SYSTEM or TrustedInstaller can change the folder, a
    file in it or a folder above (`FileTampering`), the setting warns and says to move Deskswap to Program Files. It
    doesn't refuse: until the installer (M5) every copy is a portable one. M5 must install per machine, in Program Files,
    and can then refuse elsewhere; it should register the task for the installed path, remove it when uninstalling, and
    ship self-contained, since a user's environment variables (`DOTNET_ROOT`, startup hooks, profilers) also reach an
    elevated .NET app.
  - **Running as administrator otherwise:** the watchdog gets the same rights, so it can show administrator windows
    again. The sign-in time in the layout is the session's, not the token's, so restore works the same. Windows keeps
    Explorer's "new taskbar" message from elevated windows, so Deskswap asks for it (`TrayIconCheck.AllowTaskbarCreated`);
    otherwise its icon would be lost when Explorer restarts. A copy started by hand meanwhile may not open the running
    one's mutex, which counts as "already running". Deskswap opens nothing but Windows' Settings page, by its
    `ms-settings:` address, which Windows starts with normal rights.
- **M5:** UI Access (`uiAccess="true"` in the manifest), which lets a normal-rights app receive input over
  elevated windows. Windows grants it only to signed apps installed in a secure location (Program Files), so it
  comes with the signed installer.

### 6.5 The overview button on the taskbar

Settings → General → "Show the overview button on the taskbar" (off by default, #68) puts a button on the taskbar that
opens the overview, where Windows has its Task View button. A click does what `Win+Tab` does. It has its own icon and
name, apart from the settings window's button.

- **How:** the button belongs to a window that never opens (`OverviewButtonWindows` in App, `TaskbarTab` in Platform).
  - The window is minimized and has `WS_EX_NOACTIVATE`, so Windows gives it no button; `ITaskbarList.AddTab` adds it.
    That is the one kind of window found that has a button but isn't in `Alt+Tab` or Task View. `WS_EX_APPWINDOW`, a
    hidden owner and cloaking all give a button and an `Alt+Tab` entry. Nothing documents the difference, so a Windows
    update may change it; then the button would also show in `Alt+Tab`, and nothing else would break.
  - It is never seen. Windows parks other minimized windows at -32000, but gives a minimized `WS_EX_NOACTIVATE` window a
    place at the bottom left of the main monitor, where its title bar shows. So the window changes that place to -32000 as
    Windows asks about it (`WM_WINDOWPOSCHANGING`), before it is drawn. `SetWindowPlacement` can't: Windows moves such a
    place back onto the screen. Its normal place stays on its monitor, which decides the taskbar its button is on.
  - A click asks the window to open (`WM_SYSCOMMAND`), which it refuses. The first click with an administrator's window in
    front sometimes only brings it to the front (`WM_ACTIVATE`), so that counts too when the mouse is on a taskbar. Both
    usually come, a millisecond apart, and count once.
  - It has its own AppUserModelID (`Deskswap.Overview`), and the settings window has another (`Deskswap.Settings`), or it
    would join the button of the pin that started Deskswap. These IDs must not change: pins are tied to them.
- **One per taskbar, or one in all.** When Windows shows buttons only on the "taskbar where window is open", each
  monitor with a taskbar gets a button window. Otherwise there is one, on the main monitor: two on one taskbar would share
  a button, and a click would open Windows' list of windows. Which of the two applies is read from the registry
  (`MMTaskbarMode`, undocumented) every 5 s, since nothing announces a change.
- **The keyboard goes back** to the window the user was in when the overview is closed. By the time of the click the
  button's own window is in front, so Deskswap remembers the last window in front that wasn't a taskbar or a flyout.
- **Pinning** is up to the user: apps aren't allowed to do it, and the setting says how. A pinned button keeps its place,
  and starts `Deskswap.exe --overview`, which opens the overview once it can. If Deskswap runs already (the setting is
  off, or the button was clicked with the middle button), the new copy passes the click on and exits (`OverviewRequest`), also to
  a copy that runs as administrator. The pin's icon is `Overview.ico`, next to the program. Turning the setting off
  leaves the pin, which still works.
- **Its place:** Deskswap never moves it. A new button goes to the end of the taskbar, but a switch takes the windows'
  buttons off and puts them back at the end (§9), so after the first one it is to their left. Unpinned, it goes to the end
  again each time Deskswap starts; a pin stays where it is, and can be dragged next to the other pins.
- **In each state:**
  - *Paused* (also by "Show all windows and pause"): the button stays, and a click says on screen that Deskswap is paused and how to
    resume. It doesn't resume by itself, because that hides windows.
  - *Displays changing, or the session ending*: a click does nothing. After a display change the buttons follow the monitors.
  - *Explorer restarts*: the button is added again when Windows announces the new taskbar.
  - *"Close window"* in its menu does nothing: the setting takes the button away.
  - *Deskswap exits*: the button goes, and a pin stays.
- **It is no app window:** it isn't managed (§7), saved in the layout or used for the taskbar order (§9,
  `TaskbarButtons.WithoutOwn`). A click on it isn't a launch press (§5.3): it opened no app.
- **Windows' own Task View button** can be hidden in Windows' taskbar settings, which the settings page opens. Deskswap
  doesn't change it.

## 7. Window eligibility

Deskswap manages a window only if **all** of these hold:
- top-level, visible, not owned by another window;
- not cloaked by DWM (`DWMWA_CLOAKED`), which excludes suspended UWP apps and windows on other
  Windows desktops;
- has a non-empty title;
- not a tool window, unless it has `WS_EX_APPWINDOW`;
- not a shell or system class: `Progman`, `WorkerW`, `Shell_TrayWnd`, `Shell_SecondaryTrayWnd`,
  `Windows.UI.Core.CoreWindow`, `XamlExplorerHostIslandWindow`, and others found by testing;
- not one of Deskswap's own windows;
- on the **current Windows desktop**. Windows cloaks windows on other Windows desktops, so the cloaked check
  already excludes them. The documented `IVirtualDesktopManager.IsWindowOnCurrentVirtualDesktop` is a fallback,
  used only if testing shows gaps. Users should keep a single Windows desktop.

**Owned windows** (dialogs, modal or not, tool palettes, a browser's bubbles and toasts) aren't managed on their own:
they belong to whatever desktop their owner (the window at the top of their owner chain) is on. Windows doesn't take
them along: hiding a window leaves the windows it owns on screen (only minimizing hides them), so Deskswap does it
(`OwnedWindows`):

- **Leaving:** when a switch hides a window, its owned windows on screen are hidden with it, journaled first like any
  window Deskswap hides (§8), and their stacking rank is recorded with the rest.
- **Coming back:** they are shown with their owner, each right after it and below an anchor of its own (§3.3), so they
  land above it. Windows keeps an owned window above its owner only when the owner moves, not when the owned window is
  placed below it, so an owned window that would land below its owner (its owner was brought to the front, §5.4) goes
  right above it instead. A window with a modal dialog open is disabled and takes no input, so focus goes to the dialog
  (the top-most of its owned windows that takes input): `Esc` and `Enter` work at once.
- **Appearing while the owner is hidden** (a dialog or toast opened late, or shown again by its app): hidden too, and
  it comes back with its owner. One its app shows again more than 3 times while the owner stays hidden is left on
  screen, so Deskswap and an app never take turns.
- **The owner came back without a switch** (its app showed it, §5.4): its owned windows are shown on top.
- Owned windows have no taskbar button, so they are never followed on their own (§5.4) and take no part in the taskbar
  order (§9). They move with their owner to another monitor (§3.5).

**Store (packaged) apps** such as Calculator and Sticky Notes are managed like any other app. Their window is an
`ApplicationFrameWindow` of `ApplicationFrameHost.exe`, one host process for all of them. Hiding it works: it
leaves the screen and stays hidden. But **its taskbar button stays** while it is hidden, on every desktop:
Explorer follows these apps through their app view, not the frame window. Nothing documented removes that button
from another process (tested on Windows 11 in December 2026):

- `ITaskbarList.DeleteTab`, on the frame or on the app's own `Windows.UI.Core.CoreWindow` inside it;
- adding `WS_EX_TOOLWINDOW`, or minimizing before hiding;
- `DWMWA_CLOAK` is refused with access denied for another process's window.

Cloaking through the undocumented `IApplicationView.SetCloak` (what komorebi and GlazeWM do) hides the window but
**keeps the button too**, even after a `DeleteTab`. Tested in December 2026, and GlazeWM's code says the same:
cloaked windows "are normally always shown in the taskbar". What takes the buttons of Windows' own desktops away
is which Windows desktop a window is on, and moving another app's window between those needs the internal
virtual-desktop interfaces, whose IDs change between Windows builds. Both are off limits (§9), and cloaking would
buy nothing here. GlazeWM has the same open issue (glzr-io/glazewm#315).

So the button stays, and clicking it switches to the window's desktop (§5.4) instead of doing nothing. The
taskbar order (§9) has to tolerate a button whose window is hidden. A later setting could instead leave Store apps
unmanaged (always visible, like elevated windows, §6.4), so that the window and its button always agree.

## 8. Safety: never lose a window

1. **Write-ahead journal:** before hiding a window (owned windows hidden with their owner included, §7), record it
   (handle, pid, process start time, title) in `journal.dat`. The journal only has to outlive Deskswap's process:
   if Windows itself crashes or restarts, the hidden windows are gone too. So Deskswap keeps the file open and
   mapped into memory for its whole life, and a write is a copy into the mapped pages, with no call into the file
   system. Those pages belong to the file, not to the process: every other process that opens the file sees a
   write the moment it is made, even if Deskswap is killed right after, and Windows writes them to the disk in its
   own time. The pages are locked in memory, so a write never waits for one to be read back.
   - **Format** (`HiddenWindowJournal`, format version 2): a 4 KB header (magic, version, slot size), then two
     slots, A and B. Each slot has a sequence number, the payload's length and CRC-32C, and the payload: the
     entries as JSON. A write fills the slot not in use and stores its sequence number last. A write cut short
     leaves the other slot as it was, and a reader takes the valid slot with the higher sequence number. A file
     where no slot is valid though one was written is quarantined (§10). The slots start at 32 KB, about 100
     windows with long titles. Once a write fills more than half a slot, they double after the switch: the latest
     state is copied to slot A, which stays in place, and then the header moves slot B to the new end of the file,
     so some slot is readable at every step. Only a single write too big for its slot grows them during a switch.
   - **Why mapped:** up to version 1 the journal was `journal.json`, replaced through a temp file and a rename
     on every switch that hid windows (about 3 ms). While another app wrote a lot (a game download, a build, a
     backup), Windows' file cache made writers wait: the write into the new temp file and the rename each stalled
     for up to 1.2 s (§12). Overwriting a file in place stalled less often (5–8 of 1000 writes), and a write cut
     short would then corrupt the only copy. The mapped A/B file has neither problem. Two other designs were rejected:
     - *Hand the record to the watchdog* over shared memory or a pipe, and let it write the file later. That costs
       about as much as the mapped write, but if Deskswap and the watchdog die together before the watchdog
       writes, the record is lost, so the next start (step 3) can't show the windows.
     - *Journal ahead of time off the UI thread:* keep the windows on screen recorded in advance, so a switch skips
       the write when its hide set is already recorded. That still writes files, now from a second thread that
       must be kept in step with the switch. And recovery would show every recorded window, including one its app
       hid itself (to the tray) since it was recorded.
   - An old `journal.json` is read once at start into `journal.dat` and then deleted.

   A window is removed from the journal after it is shown again, once the switch is done. Until then the file can
   list windows already shown, which recovery skips since they are visible.
   A show that was posted (§3.3) stays in the app's own message queue, so it still lands if Deskswap dies
   right after posting it. Until a posted show lands (at most 1.5 s, or longer while the app is hung),
   Deskswap treats the window as shown.
2. **Watchdog process:** a small helper started by Deskswap. If the main process dies unexpectedly,
   the watchdog shows every journaled window.
3. **Startup recovery:** on start, show every window left in the journal (checking pid + start time so
   a reused handle isn't touched), then rebuild state.
4. **Show all windows** (tray menu, and `Win+Ctrl+Shift+F12`): shows everything and pauses Deskswap
   until resumed from the tray menu or by pressing `Win+Ctrl+Shift+F12` again. While paused, every other
   shortcut is left to Windows.
5. **Exit, update, uninstall:** show every hidden window first. **Signing out and shutting down** are an exit too:
   Deskswap asks to hear of it before ordinary apps (`SetProcessShutdownParameters`), saves the layout and shows
   every hidden window, so a "Save changes?" prompt of an app on a hidden desktop can be seen (hidden, it would block
   the shutdown with nothing to click) and apps save their windows as visible. If the sign-out is cancelled, the
   windows are hidden again.
   - **On `WM_QUERYENDSESSION`** (it reaches a hidden top-level window of its own, `SessionEndWindow`; message-only
     windows never get it): save the layout, wait at most 2 s for it to be on disk, show every hidden window, and
     answer yes. From then on nothing is managed or saved: apps are closing, and the layout just saved is the one to
     restore.
   - **On `WM_ENDSESSION` with `FALSE`** (cancelled): the windows of hidden desktops are hidden again. If the user had
     paused Deskswap, it stays paused.
   - **On `WM_ENDSESSION` with `TRUE`:** exit. The Restart Manager (`ENDSESSION_CLOSEAPP`, an installer closing apps)
     sends the same messages and waits for the app to exit by itself.
   - **No answer:** if neither comes within 60 s, and Windows neither says it is shutting down nor shows anything but
     the user's desktop, the session end counts as cancelled.
   - **The watchdog** asks to be ended last, so it still shows the windows if Deskswap is ended without being asked.
     It has no windows, so it is never asked itself, and it exits when Deskswap does.
6. **Any unexpected error** in a switch or move: show all windows of the affected monitor, log the
   error, and keep running. Never crash with windows hidden.

## 9. Coexisting with Windows

- Hidden windows disappear from the taskbar and `Alt+Tab`. This is expected: it is how per-monitor
  desktops look. For the best taskbar experience, recommend the Windows setting
  *Show my taskbar apps on → taskbar where window is open*.
- **A desktop shown again gets its taskbar buttons back in the order they had**, on each monitor, so an app's icon
  is where the user left it, including after the user drags buttons into a new order.
  - **How:**
    - Windows puts a window's button at the end of the taskbar whenever the window is shown, and has no documented
      way to read, set or watch the buttons' order (`docs/research/taskbar-order.md`). So Deskswap remembers it
      (`TaskbarOrder`): the order windows appeared in, a window going to the end whenever it appears, its app shows
      it again, or it moves to another monitor.
    - **Learning the user's order.** About 50 ms after the user presses and releases on a taskbar (a click, a drag,
      a pin; `EVENT_SYSTEM_CAPTUREEND` on a window of `Shell_TrayWnd`/`Shell_SecondaryTrayWnd`, or the foreground
      leaving a taskbar), and once at startup, Deskswap reads that taskbar's app buttons through UI Automation, on a
      thread of its own (`TaskbarReader`, 15–25 ms a read, 500 ms timeout). Each button is matched to the windows of
      its app (`TaskbarButtons`): the window's AppUserModelID, else its package's (a Store app's frame: the hosted
      app's), else its executable's path, which is how the taskbar names apps without an ID (`AppIds`). What is
      left without a match is matched by other evidence, below (an app can set an ID for its whole process that
      no API can read). A button of an app whose windows Deskswap hid doesn't count: Windows keeps a button for a
      hidden Store app's frame. Nor do Deskswap's own buttons (§6.5). The matched windows then take, among themselves,
      the places they had, in the order read (`TaskbarOrder.Learn`). A read is not learned from while a switch's buttons are still moving (600 ms after
      Deskswap hid or showed windows); it is tried again, 3 times at most.
    - **Apps whose ID can't be read** (Telegram, for one). A taskbar also has buttons without a window
      (pinned apps that aren't running), so counting what is left isn't enough. Only buttons and apps without a match
      are looked at, in this order (`TaskbarButtons`):
      1. *The executable the button starts*: the target of the app's entry in `shell:AppsFolder`, Windows' list of Start
         menu shortcuts by ID (`AppTargets`; documented shell calls, on the reader's thread, a few ms per app, then
         cached). It must be the window's executable, or have its name and be in a folder above it
         (`Discord\Discord.exe` and `Discord\app-1.0\Discord.exe`). File Explorer's entry names a shell folder, so its executable is filled in.
      2. *Elimination*: the only app left gets the only button left that could be its own. A button can't be if it
         starts an executable in an unrelated folder, is named by a path, or is a Store app's (those IDs can be read;
         only a Store app's frame that hasn't found its app yet may take one).

      In doubt (two buttons that start the same executable, two apps left), nothing is matched: those windows keep the
      order they had, and the log says "no button found for". Button names aren't used, since they are localized.
    - **An app with windows on both desktops** of a monitor keeps its button in place: Windows takes an app's button
      off only when its last window there is hidden, so one of its incoming windows is shown before the switch's
      hides, and the button never leaves (`SharedButtons`). Walking the incoming desktop's apps from the left, apps
      are kept while each has windows leaving and coming, in one process (so its show reaches the app before its
      hide), and comes after the last one kept in today's order; the first app whose button must come back ends the
      walk, since buttons that come back go after those that stay. Kept windows go below their anchors like the
      others, so stacking is unchanged; for a moment both of the app's windows may show, under the slide's cover when
      it slides. The log says "kept in place". `DESKSWAP_KEEP_SHARED_BUTTONS=off` turns it off, for diagnosis.
    - About 700 ms after a switch's last window has shown, its taskbar is read once more, only to log whether the
      buttons came back as intended ("Taskbar order check"). Windows without a button are named as not checked.
    - A switch then shows its windows one after another in that order, each once the one before has shown.
    - The stacking order stays exact (§3.3).
    - A window slower than 50 ms to show (a busy or hung app) doesn't hold up the rest: the next goes ahead, and the
      slow window's button lands at the end, until the desktop is next shown.
  - **Why this way:** measured with `tools/Deskswap.CaptureBench taskbar` (§12).
    - Since the shows were made asynchronous, they landed in whatever order the apps answered, so the buttons came
      back in a random order. Before that they came back in stacking order.
    - `ITaskbarList::DeleteTab`/`AddTab` after the switch still left buttons out of order in 1–3 switches of 10,
      even 1.5 s later, and made them jump.
    - `AddTab` before the windows show does nothing: hidden windows get no button.
    - An app with a window on each desktop and a window never hidden between buttons (`taskbar-shared`, through
      `ChangeApplier`): with the hides first, 20 of 20 switches put the app's button after the never-hidden one; with
      one of its windows shown first, 0 of 20.
    - Reading the taskbar is the only way to learn a drag: Explorer forgets a drag once a button leaves the
      taskbar, a drag raises no UI Automation event, and everyone who keeps the order otherwise injects code into
      `explorer.exe`. UI Automation is documented, but the taskbar's tree under it is not: if a taskbar with windows
      on it shows no app buttons 3 times in a row, reading is off until Deskswap restarts, and the order buttons
      appeared in is kept. `DESKSWAP_TASKBAR_READER=off` turns reading off, for diagnosis.
  - **Limits:**
    - *Show my taskbar apps on → all taskbars*: a desktop's buttons keep their order among themselves but come back
      after the other monitors' buttons.
    - Windows that are never hidden (pinned to all desktops, §3.6; administrator windows, §6.4) keep their place,
      so a desktop's buttons left of them come back right of them, once.
    - At startup Deskswap learns only the desktops shown then. For a desktop hidden by a previous run, it assumes
      the order the apps' processes started in, so the first time that desktop comes back its buttons may move once.
    - An unpinned button dragged in among buttons that never leave the taskbar (pinned apps on the main taskbar,
      windows never hidden) comes back after them: Explorer always appends. Pinning the app keeps it in its slot.
    - An app with windows on both desktops whose place today doesn't fit the incoming desktop's order (it comes after
      an app that must come back, or before another kept app it should follow) is hidden first and comes back at the
      end of the chain, in its learned place among the buttons that come back. So does one whose windows on the two
      desktops belong to different processes.
    - Whatever order the taskbar shows when the user presses it is what Deskswap learns, including a button that
      landed at the end because its app was slow to show.
    - An app whose ID can't be read and that has no Start menu shortcut with that ID (a portable copy) is matched by
      elimination only. If a pin of the same executable under another ID is idle, that pin is taken for its button.
    - "Show all windows", pause and exit show windows in stacking order, and their buttons follow that order.
    - Pinned apps keep their slot whatever Deskswap does. With buttons combined, the order of an app's windows
      inside its button follows the same rule; that order and *Combine taskbar buttons → never* are checked on
      screen only, since the bench reads the buttons through UI Automation, which shows one per app when combined.
- Deskswap takes over `Win+Ctrl+←/→`, `Win+Ctrl+D`, `Win+Ctrl+F4` and `Win+Tab`, so Windows' own
  desktops are effectively unused. Deskswap only manages windows on the current Windows desktop (§7).
- No undocumented COM interfaces. No injection into `explorer.exe`.

## 10. Persistence

All files live in `%LOCALAPPDATA%\Deskswap\` as JSON (System.Text.Json source generation), each with
a `schemaVersion`. The journal is the exception: a mapped file holding two JSON copies (§8.1).

| File | Contents | Written |
|---|---|---|
| `settings.json` | Shortcuts, animation, restore period, minimized windows in the overview (last content or app icon), whether windows go back to their desktops after a restart, how far the offer to start with Windows got (`DeskswapSettings`) | On change; the previous good copy is kept as `settings.json.bak` |
| `rules.json` | User rules (§5.2), once rules exist | On change; previous good copy as `rules.json.bak` |
| `layout.json` | Pool, monitor mapping, window snapshot with fingerprints (§5.3); schema 2 since M4 (a schema 1 file loads, without fingerprints) | Within 2 s of a change to the pool; at most once a minute when only titles or placements changed; at session end, on pause and on exit |
| `journal.dat` | Hidden windows (§8) | Before every hide, and after a switch that showed windows, through a mapped view (§8.1); kept, empty, after a clean exit |

- Writes are atomic: write a temp file, then replace. The journal is written to whichever of its two slots isn't in use instead (§8.1).
- No file is written on the UI thread: the log and `layout.json` are written by a thread of their own (§12), and the journal through its mapped view (§8.1).
- A corrupt file is renamed `*.corrupt-<timestamp>` and defaults are used, with a tray notice. For `settings.json`
  and `rules.json`, the last good copy (`*.bak`, kept by every save) is used before defaults, so a damaged file
  doesn't cost the user their shortcuts. A file is corrupt only if it isn't JSON: a value that can't be read falls
  back to its default alone, and the rest of the file applies.
- New settings keys get defaults. Existing values, including shortcut bindings, are never reset by an upgrade.
  Keys an older version doesn't know are kept when it saves, so going back a version loses nothing.
- **`settings.json`, schema 1** (camelCase; `DeskswapSettings`, `SettingsJson`):

  ```json
  {
    "schemaVersion": 1,
    "slideAnimation": true,
    "minimizedWindows": "lastContent",
    "overviewButton": false,
    "restoreWindows": true,
    "restorePeriodSeconds": 120,
    "startWithWindowsOffer": "done",
    "shortcuts": [
      { "command": "toggleOverview", "keys": ["Win+Tab", "Win+Ctrl+Up"] },
      { "command": "goToDesktop", "argument": 3, "keys": ["Win+Ctrl+3"] }
    ]
  }
  ```

  - `minimizedWindows` is `lastContent` or `appIcon`; `restorePeriodSeconds` is a whole number from 10 to 1800;
    `startWithWindowsOffer` is `notYet`, `inTray` or `done`.
  - Shortcuts are one entry per command (and desktop number) with all its keys; an empty `keys` means unbound. A key
    is written `Win+Ctrl+Shift+Alt+Key`, modifiers in that order, with key names such as `Left`, `3`, `D`, `F12`,
    `Tab`, `Num7`, or a virtual-key code (`0xBA`) for a key without a name.
  - Every bindable command is written, so a new command's keys (or its starting unbound because they were taken) are
    decided once, at the first start of the version that adds it.
  - A save merges into the file as it was read: only settings that changed are rewritten, so unknown keys, entries for
    commands this version doesn't know, and values it couldn't read stay as they were.
  - The file is read once at startup, before the hooks start (the one file call on the UI thread). Edits by hand while
    Deskswap runs are read at the next start. Comments and trailing commas are accepted, but a save doesn't keep
    comments.
  - Each start that loads a good file also makes it the `.bak`, so the copy used after a corruption is the last one
    that loaded. A file that can't be read at all (locked, no access) isn't quarantined: Deskswap runs with the
    defaults and doesn't save over it until the next start.
- **Start with Windows** isn't stored in a file of Deskswap's: it is the Run value under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (which Windows' Startup apps page can turn off; Deskswap
  shows that, and doesn't override it) or, started as administrator, the scheduled task (§6.4). Never both.
  - The value is named `Deskswap` and holds `"<full path>\Deskswap.exe" --startup`. General → "Start Deskswap with
    Windows" adds and removes it.
  - Windows' own switch is the first byte of the value of the same name under
    `…\Explorer\StartupApproved\Run`: odd means off, even or no value means on. The format is undocumented, so
    Deskswap only reads it. Off there, the setting shows off and can't be turned on; a button opens the Startup apps
    page (`ms-settings:startupapps`).
  - Settings reads both when General is shown, when its window comes back to the front, and every 2 s while General is
    visible (a window opened without the foreground isn't told when it is clicked later).
  - **A stale path** is fixed at every start, off the UI thread: the value is pointed at the running copy only if it is
    written as Deskswap writes it and the copy it names is gone (a portable copy that was moved). While that copy exists
    it keeps its place, so a development build run beside an installed Deskswap doesn't take it over; General then names
    the copy Windows starts, and turning the setting off and on chooses the running one. A copy on a drive or share that
    isn't connected isn't taken as gone, and a command edited by hand is left alone. If the installed copy was moved or
    removed, the first copy started takes its place, a development build too.
  - **Off by default, offered once** (m4-plan Q4): a tray notice on the first start, whose click opens Settings, and,
    because Do Not Disturb drops notices without a trace, a card on the Desktops page the first time Settings opens.
    `startWithWindowsOffer` in `settings.json` remembers it. Someone who already has it on, or off in Windows, isn't
    asked, and an offer waits its turn if there is a problem to tell.
  - **`--startup`** marks a start at sign-in: it is logged, and the tray doesn't offer anything. Everything else is the
    same. Explorer may start later than Deskswap or be too busy to answer. Windows Forms adds the tray icon when a new
    taskbar is announced, but not when an existing one failed to take it, so Deskswap asks the taskbar for its icon
    every 5 s until it is there, for up to 2 minutes, and adds it again (`TrayIconKeeper`). This runs at every start.

- **The settings window** (`SettingsHost` in Ui) opens from "Settings…" in the tray menu, one at a time, on the monitor
  under the mouse. Every change applies and saves at once; `Esc` closes it. It is Deskswap's own window, so it belongs to
  no desktop (§7) and stays on screen when a monitor switches. If the settings file was damaged or couldn't be read at
  startup, its Desktops and General pages say so until the next start: Windows' Do Not Disturb hides the tray notice. Its look is
  Deskswap's own ([design-language.md](design-language.md)): WPF's Fluent styles for the controls, merged into this
  window only.
  - **Desktops**, its first page, shows each monitor with a miniature of its desktop, and every desktop below in order.
    Choosing a monitor and then a desktop, or dragging the desktop there, shows it (trading places if another monitor has
    it, §3.3); the focus stays in Settings, which
    stays in front of the windows shown. Desktops are also named, added, removed and moved here, with the same
    operations as in the overview. It follows switches made elsewhere, and says so when Deskswap is paused.
  - The miniatures are the overview's window pictures (§12, overview-ux.md §9). Fresh ones are taken right before the
    window opens. A window under it keeps the picture it has, since a new one would show the settings window.
  - **General** has the desktops at a glance and the settings. Among them is the overview button (§6.5), with how to pin
    it and a button that opens Windows' taskbar settings. Under "After a restart"
    comes starting with Windows, then the restore settings, which are saved but do nothing until #53.
  - **Shortcuts** is the shortcut editor (§6.1), with help on touchpad gestures and other keyboard tools.

## 11. Localization

- **English and Spanish** from the first release. The language follows the Windows display language.
  There is no override in Settings for now (M4 decided against it); one can come later if asked for.
- All UI strings live in `.resx` resources. Code, logs and docs are in English.

## 12. Performance targets

- Switching (hide + show + focus) finishes in under **50 ms**, not counting animation, with 30 windows. Choosing a
  desktop in the overview adds nothing before the switch but putting the pictures the overview already has under the
  previews of windows about to hide: no capture (the monitors under it keep the pictures taken as it opened), and the
  zoom is set up after the switch.
- Idle CPU is about 0%. Deskswap is event-driven (WinEvent hooks). Its safety-net reconciliation scan
  runs every **5 s** at most and does no work when nothing changed.
- No disk writes while idle. Live thumbnails only while the overview is open; the one exception is an
  in-memory snapshot of a monitor taken right before its desktop is hidden (overview-ux.md §9). It is full size,
  held in memory only for the slide (about 400 ms), or without the slide only until the desktop cards' pictures are
  cut from it right after the switch, so it is still one capture before the switch. (A card-sized read of the screen
  cost more: about 26 ms against 17 per 1080p monitor, `tools/Deskswap.CaptureBench cards`.) Its buffer goes
  back to a small pool (at most 3, two per size), freed 10 s after its last use, on a display change, on pause and
  on exit, so a run of switches doesn't allocate a full-size picture each time. The new desktop's
  picture is captured once after the switch, on the slide's own thread, so it never delays it. (Capturing it again
  and again while it slid in was tried: each screen capture stalls the compositor, and the slide dropped from about
  44 frames to 14.)
- **The slide's cost before the switch** (key pressed to cover up), measured with `tools/Deskswap.CaptureBench` on
  two 1080p monitors: about 26–28 ms for one monitor (was 35–36) and 44–47 ms for a swap (was 85). A wait of three
  frames for the covers to reach the screen (§6.2) made it 42 and 58 ms for a while; the covers handed over in one
  call need no wait. Nearly all of it is the screen read: a GDI read waits about 8 ms for the compositor and copies about 16 ms per 1080p monitor, so a
  4K monitor costs about 70 ms. To get there:
  - all sliding monitors are read at once (one wait; side-by-side monitors in one read when that reads at most 10%
    more pixels);
  - no wait for a frame first, since a read already reflects a window just hidden, destroyed or left out of captures;
  - the covers' windows are made on the slide thread while the pictures are taken, at alpha 0 (invisible to
    captures), so only handing each its picture is left (about 4–5 ms per 1080p monitor: the call copies it);
  - a swap's black backdrops are prepared the same way, under the pictures, and shown with them (made after the
    switch instead, a new window could reach the screen a frame late and the moved windows showed through).
  Desktop Duplication (DXGI) reads a frame in 3–9 ms, but its frame lags the screen by about 30 ms even after waiting
  for one. It would put a just-hidden indicator or a slide's own cover in the picture. It also costs a 250–300 ms
  device and about 40 MB, so it isn't used. The log line ("Before the switch: covered X ms after the key (…); switch
  applied X ms later, Y ms after the key") breaks this down on every switch.
- **The switch itself** waits for no app (§3.3). Measured on one monitor with 4 windows (first column) and 5 (the
  next two), Chrome among them, on one desktop and the others empty; key pressed to switch applied, median. "Waits
  for no app" is the async shows and journal change; "After #19" adds the direct focus and the full-size cards
  picture. The last two columns were measured on 11 December 2026, 8 switches each, the right monitor's desktop with
  3 windows (Chrome among them) and the left's with 4, so a swap moves 7: `main` then (60e7a48) and now. "Now" hands
  the covers their picture in one call (§6.2) and moves a swap's windows after the switch (below). In brackets, the
  switch itself:

  | | Before | Waits for no app | After #19 | 11 Dec, `main` | Now |
  |---|---|---|---|---|---|
  | Slide on, back to the windows | 72 ms | 33 ms | 28 ms | 47 ms (3.2) | 30 ms (4.7) |
  | Slide on, away from them | 29 ms | 28 ms | 31 ms | 57 ms (8.2); 48 without the journal | 124 ms (72); 31 without the journal |
  | Slide off, back to the windows | 51 ms | 12 ms | 8 ms | 7 ms (5.0) | 6 ms (4.0) |
  | Slide off, away from them | 41 ms | 41 ms | 30 ms | 71 ms (24); 29 without the journal | 165 ms (145); 31 without the journal |
  | Slide on, swap | | | | 114 ms (41) | 53 ms (1.2) |
  | Slide off, swap | | | | 67 ms (64) | 3.4 ms (1.4) |

  With the slide, `main` covered the screen 44–47 ms after the key, 20–21 ms of it waiting three frames for the
  covers; now 26–28 ms. On 11 December the journal written before the hides (§8), which took 3 ms, took 70–200 ms in
  about half the switches that hid windows, with `main` as with this change (`main`'s away runs had 50–200 ms writes
  too, and `CaptureBench journal` in a temporary folder: 3.5 ms median, single writes of 180–204 ms), so the rows
  away from the windows depend on the disk that day; without the journal they are 29–31 ms. The mapped journal
  (below) no longer stalls.

  A swap's windows stay on screen while they cross to the other monitor, and moving a window on screen waits for its
  app (one synchronous call; a maximized window's place can't be changed any other way): 6–56 ms a window, so a
  swap of 7–10 windows spent 38–140 ms in its switch. They are now moved after the switch, one after another in
  taskbar order so their buttons arrive on the other taskbar in order (§9), from a thread of their own
  (`MoveChain`); the 7 windows were all moved 85–134 ms after the switch, the slowest WhatsApp (31–56 ms). The
  pictures crossing over hide them meanwhile. Until a window has moved, Deskswap sees it on the monitor it is going
  to: still on the one it left, it would look as if the user had moved it there (§3.4), and change desktop. A window
  that hides or shows in the same switch moves during it, as before, so it never appears in the wrong place, and a
  window coming back with its monitor is put back during it (§4); a switch that moves a window itself first waits, at
  most 250 ms, for an earlier switch's moves of it still queued. A "Moved after the switch:" line logs when the last
  window moved, how long each took and the slowest.

  Before, showing 4 windows took 18–26 ms (one synchronous call per window), focus 20–33 ms (attaching to the
  foreground app's input after a synchronous `BringWindowToTop`) and each journal write 4–9 ms (forced to disk,
  twice per switch). Now the shows take 2–12 ms to post, focus 3–5 ms (set directly; reading the foreground window
  back right after made every switch fall back to attaching, 6–9 ms, since it only changes once the app handles the
  activation) and the journal 3 ms, once (since the mapped journal, under 0.2 ms; see below). The windows land on screen about 20 ms after the switch ("Last switch
  landed after X ms"). With the slide off, leaving a desktop with windows first takes the overview cards' picture of
  it: 17–23 ms full size, where the card-sized read took about 34. With the slide on, what is left before the switch
  is the slide's own picture (about 20 ms, see above).
  Since the shows go one after another in taskbar order (§9), the switch itself is unchanged (the first show is
  posted during it, about 2 ms with 6 windows), but the last window lands after the sum of the apps' times rather
  than the longest. With 6 test windows that each wait 2–8 ms per message (`CaptureBench taskbar`): 88 ms against
  26 ms all at once, and no switch with buttons out of order in about 100, against 10 of 10 all at once. Real apps are much quicker
  to show a window than those: one by one, 4 windows took 18–26 ms in all (see above), about as long as they take to
  land now. With the slide on this happens under the slide, which already waits for the windows to land; with it
  off, they appear one after another within a frame or two. A window that takes over 50 ms lets the next go ahead.
  The remaining shows are posted by a thread of their own (`ShowChain`), as Windows reports each window shown, with
  a 10 ms timer (about 15 ms in practice) as a fallback; with the timer alone, the 6 test windows took 208 ms. At
  first the UI thread did this, but it is busy for 35–60 ms after a switch (indicators, journal, overview), so on a
  real desktop the first window, shown within a few ms, was only noticed then, and 3 windows took 45–69 ms and 5
  took 55–79 ms; after it, each next window followed in 1–6 ms. On its own thread the shows don't depend on that
  (the bench with its caller kept busy 40 ms after the switch: 86 ms, as without). On the same real desktop, 4
  windows are now all shown 19–43 ms after the switch (median 23), the first within 3–5 ms; the slowest switch had
  one app take 31 ms to show its window. A "Shown in taskbar order:"
  line logs when each window was seen shown, how many shows were asked for on an event or on the timer, how many
  took over 50 ms, and how focus went when it waited for other windows.
  Every switch logs its breakdown: with the slide, at the end of the slide's line; without it, in a "Switch:" line
  ("switch X = fade off + titles + journal + order + hide (n) + move (n, and m after the switch) + show (n) + focus (direct, attached,
  failed, none, or deferred until the windows before it in taskbar order are shown) + forget"). To measure with
  the slide off, set `"slideAnimation": false` in `settings.json`, or start Deskswap with the environment variable
  `DESKSWAP_SLIDE_ANIMATION=off`, which turns it off for that run without changing the file.
- **The journal costs well under a millisecond, even while the disk is busy** (§8.1). The stalls above came from
  another app writing a lot. `CaptureBench journal-load` reproduces them with a thread writing 2 GB files through the
  file cache (about 0.9 GB/s), and `journal` measures the same writes with the disk idle. 300 runs each, median / max
  in ms:

  | | Idle, 10 windows | Idle, 30 | Loaded, 10 | Loaded, 30 |
  |---|---|---|---|---|
  | Journal before (temp file + rename, no flush) | 1.5 / 4.6 | 1.5 / 4.3 | 2.1 / **726** | 1.8 / **1243** |
  | The same with a flush to disk | 2.5 / 3.5 | 2.4 / 9.0 | 7.6 / 243 | 9.3 / 430 |
  | Overwrite in place, no flush | 0.4 / 0.9 | 0.3 / 1.1 | 0.4 / 1.1 | 0.4 / 0.9 |
  | `HiddenWindowJournal` record + forget (2 writes, mapped) | 0.0 / 0.2 | 0.1 / 1.8 | 0.0 / 0.1 | 0.1 / 1.4 |

  Of the old path's stalled writes, the time went into writing the new temp file (1027 of 1250 ms with 10 windows) and the
  rename (1495 of 1591 ms with 30), not into creating or closing it. Writing a new file waits while the file
  cache holds too many pages not yet written. A rename changes the file system's own records, which wait for its log.
  The mapped journal makes no file-system call, and it took about one page fault a run, fewer than the same JSON
  allocated without it (the faults are the garbage collector's fresh pages). In the app, with a separate process
  writing 4 GB files meanwhile, the journal took 0.0–0.1 ms in each of 10 switches that hid 3 windows and an owned one,
  and those switches took 25–36 ms from key to switch (8 of 10). The other two waited 207 and 764 ms for the UI thread
  before the switch began (the key's "queue" time), not in the journal: the log and `layout.json`, below.
- **No file call on the UI thread** (smoke-test P10). Under the same load (1000 runs), appending a log line took up to
  209–491 ms and saving `layout.json` (4 KB, temp file and rename) up to 1.3–2.4 s, so a line logged after a switch
  could hold up the next key. The log and the layout are now handed to a thread of their own
  (`BackgroundFileWriter`, through `AppFiles.Writer`). The caller only queues: 0.0 ms median and 0.2 ms at worst,
  idle or loaded, and the thread caught up 6 ms after the last request. Lines are stamped when logged and appended
  in order, several in one write. A layout save waiting behind another keeps only the newest content. Exiting
  (and the watchdog) waits up to 5 s for what is queued. A crash loses what is still queued, at most a few lines.
  Past about 2 MB waiting, lines are left out and a note says how many. In the app, with 4 GB files written
  meanwhile, 40 switches waited 0.2–0.5 ms in the queue (once 1.8) and took 22–39 ms from key to switch (the first
  two, 112 and 78 ms, prepared the slide).
- **The layout's fingerprints stay out of the switch** (§5.3). They are read when the layout is checked for saving,
  every 2 s on the UI thread, not when a window joins the pool (which can happen at the start of a switch). A title
  change only marks the window; its title is read at that check. `CaptureBench fingerprints` on the owner's machine,
  10 windows: a new window costs about 45 µs (23 µs when the taskbar already read its app id), a changed title about
  1 µs, and stamping and comparing the snapshot about 1 µs a window. Only a change to the pool is written at once,
  so browsing rewrites `layout.json` about once a minute rather than every 2 s.
- **The overview's animations run at the screen's rate.** WPF raises `CompositionTarget.Rendering` at the screen's
  rate only while each frame has something for WPF to draw; otherwise on a timer of about 60 Hz, unevenly
  (`tools/Deskswap.CaptureBench pace`: 15.4 ms on a 120 Hz screen). So the overview moves and fades live previews
  only on its preview thread, paced by the compositor (overview-ux.md §9). The cross-slide (switching by shortcut
  with the overview open) logged 20–27 % late frames on every switch, on both the owner's 120 Hz and 59.94 Hz
  monitors, from two causes: its live previews' fade-in ran from `Rendering` (half rate, gaps up to 30 ms), and the
  watch for undrawn windows (§6.2) had the compositor draw each new window (`PrintWindow`) about 50 ms in, which cost
  a frame. Now the fade runs on the preview thread and the watch starts once the slide stops moving (its time limit
  unchanged): 0 late frames in 30 cross-slides with 2 windows a desktop, 2 in 24 with 6 (`CaptureBench overview`,
  Deskswap's own overview with test windows, on the owner's machine). The cross-slide's log line now covers its
  motion only; its fade is a "Preview motion" line.
  To an empty desktop it still logged 10–12 late frames of about 30 (#35): only the leaving tiles move, and they are
  off the monitor about 200 ms in, so its last 100 ms had nothing for WPF to draw. A leaving tile now goes once it
  is off the monitor, and from an empty desktop the arriving tiles start where the first reaches the screen: 0–1
  late in every case, with the primary monitor at 120 Hz and with both at 60 Hz (`CaptureBench overview`, which now
  goes to an empty desktop every other time).
- Hook callbacks only enqueue work. All processing happens on the UI thread, except for the show chain's thread
  (§3.3), which only posts a switch's remaining shows and focuses its window (its hook does that and returns), and
  the move chain's thread, which only moves a swap's windows to their new monitor.

## 13. Edge-case checklist

Each item needs a Core unit test, or a manual smoke-test step for Platform behavior.

- [x] Swap between two monitors with different resolutions or DPI. Windows are scaled and clamped.
- [x] Next/previous skip desktops shown elsewhere and stop at the ends.
- [x] Removing a shown desktop, an unshown one, and the last one allowed by invariant 3.
- [x] Go to N when N doesn't exist.
- [x] Monitor unplugged while its desktop has windows. They stay hidden and recoverable, and come back on reconnect.
- [x] Laptop dock/undock changes the monitor count and every `\\.\DISPLAYn` name.
- [x] Window handle reused by a new window after the old one closed. Never confuse the two.
- [x] An app shows its own hidden window. Activation switches the desktop (§5.4).
- [x] Minimized and maximized windows survive switches, swaps and travel.
- [x] Owned dialogs and modal windows follow their owner.
- [x] Elevated windows stay visible, with a one-time tip.
- [x] An app that re-shows itself right after being hidden doesn't make two desktops ping-pong.
- [x] Moving the focused window to the next desktop keeps it focused and on top.
- [x] Cloaked, UWP and Store apps; apps whose window class changes; windows with an empty title.
- [ ] Full-screen apps and games. Don't break exclusive full screen.
- [x] A slide whose thread is held up never shows the desktop between its pictures (`CaptureBench seams`).
- [ ] A window that hasn't drawn yet (WhatsApp white, Chrome, Explorer, Claude dark, after their desktop was away a
  while) doesn't slide in blank: the slide waits for it, at most 300 ms after the switch (§6.2); neither does its live
  preview in the overview's zoom or cross-slide.
- [x] Switching after the screen sat still for a while never flashes the wallpaper before the slide (`CaptureBench
  coverup`).
- [x] Switching by shortcut with the overview open: the cross-slide logs 0–1 late frames, on a 120 Hz and a 60 Hz
  monitor, and the arriving previews fade in smoothly (`CaptureBench overview`; a "Preview motion" line with 0 late).
- [x] A slide cut short says why in the log: by the next switch, or by windows changing while it ran (§6.2).
- [x] Deskswap killed with windows hidden. The watchdog restores them; so does a restart.
- [ ] Signing out with an unsaved document on a hidden desktop. Its prompt can be seen; cancelling hides it again (§8.5).
- [ ] Reboot. Layout restores within the restore period; a new window afterwards stays where it opened.
- [ ] Two windows of the same app with different titles restore to their own desktops.
- [ ] Corrupt `settings.json`. Backup and defaults; shortcuts aren't silently lost on upgrade.
- [ ] A shortcut already registered by another app. Report the conflict in Settings.

## 14. Milestones

| # | Scope | You can… |
|---|---|---|
| **M1** | Pool model with go to / next / previous / swap / add / remove; show/hide per monitor; eligibility; journal, watchdog and startup recovery; keyboard hook with default shortcuts; indicator; tray menu (Show all windows, Pause, Exit); restore pool and monitor mapping after a Deskswap restart; English and Spanish resources | Replace your current app for daily use |
| **M2** | Event-driven new-window placement; activation switches desktop; move-window shortcuts; pinning; elevated windows left unmanaged; monitor connect/disconnect; windows travel with their desktop | Work without ever placing windows by hand |
| **M3** | Overview (`Win+Tab`) with live previews and drag and drop, add/remove/rename/reorder; Fluent UI in WPF; restyled indicator; slide animation ([overview-ux.md](overview-ux.md)) | Manage desktops visually |
| **M4** | Restore after a restart: desktops, and each reopened window back on its desktop (§5.3); settings window with shortcut editor (same Fluent UI); `settings.json`; start with Windows, and as administrator (§6.4); sign-out and shutdown handled as an exit (§8). Plan: [m4-plan.md](m4-plan.md) | Restart and find your desktops where they were |
| **M5** | Installer, code signing, auto-update | Share it with others |

M1–M5 are the core. The features come after it, in this order unless decided otherwise:

| # | Feature | You can… |
|---|---|---|
| **M6** | Workspaces: a saved set of apps and their places, opened together on a desktop ([workspaces.md](workspaces.md)) | Start a whole setup in one step |
| Later | App rules (§5.2); overview group by app (overview-ux.md §3); per-desktop wallpaper (per monitor, documented `IDesktopWallpaper`); per-desktop icons, the icons following the main monitor's desktop ([desktop-icons.md](desktop-icons.md)) | — |

## 15. Deferred and open questions

- **Full-screen apps on their own desktop** (macOS behavior): deferred. Full-screen windows behave like normal windows for now.
- **Edge drag** (macOS: drag a window against the screen edge to move it to the next Space): not planned.
  Moving a window to another desktop is done with the move-window shortcuts (§3.4) and by dragging it in the
  overview (overview-ux.md §5).
- **Reordering desktops by most recent use** (a macOS option): not planned.
- **Running elevated to manage admin windows:** opt-in startup task since M4, UI Access with the signed installer
  in M5 (§6.4).
- **Distribution** (MSIX/Store vs installer), **code signing** and the **license** are decided before M5.

# M4 plan: Settings and restore

Status: proposal (2026-12-11), for the owner's review. No issues are filed yet.

M4's goal (design §14) is **"Reboot and find everything where it was."** Its scope:

- app rules;
- auto-remember and restore after a reboot;
- a settings window with a shortcut editor, in the same Fluent UI;
- start with Windows, plus an opt-in "start as administrator";
- `settings.json` with a corrupt-file backup and defaults;
- group by app in the overview (#7);
- desktops in the tray menu, with rename (#8).

This document:

- describes where the code stands today (§1);
- settles the questions where the design was thin (§2);
- proposes 14 issue-sized tasks in a recommended order (§3, §4);
- ends with the decisions only the owner should make (§5).

The design.md changes made alongside this plan are listed in §6.

## 1. Where the code stands

| Area | Today | What M4 needs |
|---|---|---|
| **Settings** | `DeskswapSettings` (Core) is a record with two fields, `MinimizedWindows` and `SlideAnimation`. Their defaults are its property initializers. Nothing is loaded from disk: the controller uses `DeskswapSettings.Default`, and `DESKSWAP_SLIDE_ANIMATION=off` is the only override (`TrayApplicationContext`). `AppPaths` has no settings path. | A store, a file format, every setting design §10 lists, and shortcut bindings. |
| **Layout** | `LayoutStore` (App) saves a `PoolSnapshot` (schema 1) to `layout.json` through `BackgroundFileWriter`, at most every 2 s and only when it changed, and on exit. A file that isn't valid JSON is moved to `*.corrupt-<stamp>`. The snapshot holds the desktops (id, name, last monitor), the monitor → desktop mapping, `WindowAssignment(WindowId, DesktopId)` and pinned `WindowId`s. | Each window's **app identity**, monitor and placement. `WindowId` is (handle, pid, process start), and after a reboot nothing in it matches. |
| **Startup** | `Initialize` first shows everything left in the journal. Then `DesktopPool.Restore`, then `Reconcile(Enforce)`. Restore keeps saved window assignments, so after a Deskswap restart, live windows go back to their desktops. After a reboot, `Reconcile` drops every saved window ("not seen") and adopts every visible window onto the desktop shown on its monitor (`DesktopPool.Reconcile`, the `Assign(window.Id, desktopOnMonitor)` branch). | A matching step between "new to the pool" and "default placement" (design §5.3). |
| **Journal and recovery** | `HiddenWindowJournal` (mapped A/B `journal.dat`), `WindowRecovery.RestoreAll`, `Watchdog`. | Nothing new for restore. The journal only has to outlive the process (§8.1), and after a reboot the hidden windows are gone anyway. |
| **Session end** | Nothing handles `WM_QUERYENDSESSION`/`WM_ENDSESSION`. At sign-out or shutdown, Deskswap is ended like any app: the layout may be up to 2 s stale, and hidden windows stay hidden. | §2.6 |
| **Window identity** | `WindowInspector.GetTitle`, `GetClassName`, `GetAppPath` (image path). `AppIds.Of` returns the taskbar's app: the window's AppUserModelID, else the hosted Store app's (`ApplicationFrameWindow`), else the package's app ID, else the exe path. It is cached per window and per process. | §2.1. Note: `AppIds` caches a Store frame's id even when the hosted app isn't there yet, so it gets `ApplicationFrameHost.exe`'s path. |
| **Shortcuts** | `ShortcutMap.Defaults` (Core) is the only map. `KeyboardHook` (WH_KEYBOARD_LL) matches with `ShortcutMatcher`. `TrayApplicationContext.UpdateShortcutMap` switches between the defaults, pause-only (`Only(TogglePause)`) and overview (`WhileOverviewOpen`, which adds bare Esc). `KeyChord` is (`KeyModifiers`, virtual key), and a command can have several chords (`ToggleOverview`: `Win+Tab` and `Win+Ctrl+↑`). | A user map, its persistence, and a conflict check. |
| **Tray menu** | Built in `TrayApplicationContext`: a version line, Show all windows and pause / Resume, Restart as administrator (hidden when elevated), Exit. Left click opens the overview. | Desktops with rename (#8), Settings…. |
| **UI** | `Deskswap.Ui` is WPF written in code, with no XAML, and its own Fluent look (`Theme.cs`, Segoe Fluent Icons). It runs on the app's UI thread. Renaming exists (`DesktopPool.Rename`, `DeskswapController.RenameDesktop`). | A settings window and a rename dialog. |

## 2. Research and decisions

### 2.1 Matching windows after a reboot

After a reboot no `WindowId` survives. Windows come back in three ways:

- Windows' "Restart apps" (`RegisterApplicationRestart`);
- startup apps;
- the user launching apps, many of which restore their own windows (Chrome and Edge "continue where you left off", Office, VS Code, Terminal).

Deskswap only has to recognize these windows: it doesn't relaunch apps (§5, Q8). What each identity signal is worth:

| Signal | Survives reboot | Pitfalls | Use |
|---|---|---|---|
| **App id** (`AppIds.Of`: the window's AUMID, else the Store app's, else the exe path) | Yes | Store apps: every frame is `ApplicationFrameHost.exe`, and the hosted app's id shows up a moment after the frame. Chromium puts the profile in the window's AUMID (`<BaseAppId>[.profile]`, only for profiles other than the default), and installed web apps get their own AUMID. So the id tells profiles and PWAs apart, and the exe path doesn't. | **Primary key.** Don't decide on a Store frame until its hosted id is known: wait up to 2 s, then fall back to the exe path. |
| **Exe path** | Usually | Apps that update into versioned folders change it: Squirrel apps such as Discord and Slack (`app-1.0.9xxx\`), and Store packages (`WindowsApps\Name_1.2.3.0_x64__…`, though those have an AUMID). | Fallback when the app id isn't an AUMID. Compare the full path; if it differs, the same file name under the same root with a version-looking folder counts too. |
| **Class** | Mostly | WinForms (`WindowsForms10.Window.8.app.0.<hash>_r6_ad1`) and WPF (`HwndWrapper[App.exe;;<guid>]`) classes have per-process parts. Chromium windows all share `Chrome_WidgetWin_1`. | A filter after normalizing (strip the per-process parts). Score it, never require it. |
| **Title** | Often, but late | Titles settle after the window appears: Chrome starts at "New Tab" or the URL, then the page title; Store apps start empty. They also change all the time (active tab, open file, cwd). | **Tie-breaker** between windows of the same app, with a short provisional period (below). |
| Monitor, rectangle | Rectangle: if the app restores it | The monitor set may have changed (§2.1.4). | Where to put the window, not which entry it is. |

#### 2.1.1 The matching step

Design §5.3 says a new window is matched "one-to-one against unused snapshot entries: same app, then the best title match". Made concrete:

- **Candidates.** The unused entries with the same app id, or the same exe path when the window has no AUMID (with the version-folder tolerance above). If every candidate has a class and the window's normalized class matches none of them, there is no match.
- **Scoring by title.** An exact title match wins. Otherwise compare the titles word by word, ignoring the words every title of that app shares (such as " - Google Chrome"). The highest overlap wins if it is clearly better than the next one; otherwise the window takes the entry of the app's most recently used desktop. A single candidate is taken regardless of title.
- **Assignment.** Decide the windows of one app together: the best one-to-one assignment of the app's provisional windows to its unused entries (greedy by score is enough for the handful of windows an app has).
- **Provisional for 10 s.** A matched window may be re-matched among its app's provisional windows while its title changes, for 10 s after it appeared. Chrome restoring three windows names them correctly only once their pages load. A window stops being provisional, keeping its desktop, when:
  - its 10 s are up;
  - its title matches an entry exactly;
  - the user acts on it: moves it to another desktop or monitor, pins it, or focuses it by clicking.

  Re-matching only moves windows that are still provisional, so nothing the user touched moves.
- **Windows already open when Deskswap starts are new windows too.** When Deskswap starts after the apps (started by hand, or late at logon), they are matched at once, with settled titles: the easiest case.
- **More windows than entries:** the extra ones go through rules (§5.2), then default placement. **More entries than windows:** the unused entries expire at the end of the restore period.

#### 2.1.2 How long to keep matching

- At logon, Run-key apps start a few seconds after Explorer. "Restart apps" and the apps' own session restore finish within about a minute on a typical machine. Design §5.3's **2 minutes after Deskswap starts** (configurable) covers that.
- It doesn't cover the user opening Chrome 5 minutes after logon, though, and that is exactly when Chrome restores the windows that lived on desktops 3 and 4. Q2 proposes an app's **first launch after the reboot** as a second, short restore period.
- The restore period applies only when the snapshot is from an earlier boot or sign-in. The snapshot records the boot time (`Environment.TickCount64` subtracted from now, rounded) and the logon session. A Deskswap restart in the same session keeps today's matching by `WindowId`, which is exact.

#### 2.1.3 Where a matched window goes

- **Its saved desktop.** If that desktop is hidden, the window is hidden there, journaled first like any hide. It is on screen for one event pass (about 40 ms), as any new window is today.
- **Its desktop's monitor.** If the desktop is shown on another monitor than the one the window opened on, the window travels there (§3.5): its saved rectangle if it is the same monitor as saved, otherwise scaled. Deskswap doesn't otherwise set rectangles: apps restore their own (Q3).
- **Pinned** entries come back pinned on their saved monitor, or on the monitor the window opened on if that monitor is gone.
- **The user just launched it.** If it is the foreground window and none of its app's restored windows lands on a shown desktop, its monitor switches to its desktop (as a ruled window does, §5.2). Otherwise clicking Chrome after the restore period would seem to do nothing, because its windows went to hidden desktops.
- **Log:** "Restored n of m windows (k by title, j by app only); not seen: …" at the end of the restore period.

#### 2.1.4 The monitor set changed

`DesktopPool.Restore` already handles this:

- a saved monitor that is connected gets its desktop back;
- a missing monitor's desktop is remembered for it (§4) and stays hidden;
- monitors without a saved desktop get the lowest free one.

Restore adds no rule of its own. A window whose desktop is hidden because its monitor is missing waits hidden, as at a disconnect. It comes back on reconnect, or when the user shows that desktop elsewhere (travel, §3.5).

A laptop booted undocked therefore keeps its external monitors' windows hidden. That is consistent with §4, but the user may not expect it, so the restore log line says how many windows wait on missing monitors.

### 2.2 What rules mean

- **Rules act when a window appears** (design §5.2: "every new window, at any time"). They don't hold a window in place: a user who moves a ruled window keeps it where it was moved until it closes. Design §5.2 now says so.
- **Rules versus restore:** §5.2 says rules "take priority over everything else". Followed literally, a rule beats the snapshot even for a window the user had moved off its rule's desktop before rebooting. Q1 asks to confirm that. It is the simple, predictable choice, and it is the recommendation.
- **The "app" in a rule is the app id** (§2.1): the AUMID, so Store apps, Chrome profiles and PWAs can each have their own rule; else the exe path. Rules created from a running window take that window's id. Class and title pattern are optional. The title pattern is a case-insensitive wildcard (`*`, `?`), not a regex.
- **Order:** the first matching rule wins. The rules page orders them.
- **Title patterns and late titles:** a rule with a title pattern is checked again when the window's title changes, during the same 10 s provisional period as restore (§2.1.1). Rules without a title decide at once.
- **"Always on desktop N"** (by desktop id):
  - if N is shown on another monitor, the window moves there (as `Win+Ctrl+Shift+N`, §3.4);
  - if N is hidden, the window is hidden there, unless it is the foreground window (§5.2: its monitor switches to N).
- **A removed desktop:** its rules stay, marked "desktop removed" on the rules page, and do nothing until edited. Retargeting them silently to the desktop that took the windows would surprise the user later.
- **"Ignore"** makes the app's windows unmanaged (§7), like an elevated window: always visible, never moved. This is also the setting design §7 suggested for Store apps whose taskbar button stays, so no separate setting is needed.

### 2.3 Settings file

- **Format:** `settings.json`, camelCase JSON written with System.Text.Json source generation, with `"schemaVersion": 1`, like `layout.json`.
- **Contents:**
  - every setting in design §10, plus group by app (#7) and the restore period;
  - shortcuts as **one entry per command, with all its chords**, in readable text: `{ "command": "goToDesktop", "argument": 3, "keys": ["Win+Ctrl+3"] }`. An empty `keys` means the user unbound it.
- **Upgrades** (design §10: "existing values … are never reset"):
  - a command missing from the file (new in this version) gets its default chords, unless the user already uses one of them for something else; then it starts unbound, and Settings says so;
  - a change to a default in a later version doesn't touch a user's saved binding.
- **Downgrades:** unknown properties are kept and written back (`[JsonExtensionData]`), so running an older build doesn't drop a newer build's settings.
- **Bad values:** a value that can't be read (an unknown key name, an out-of-range number) falls back to its default, field by field, and is logged. The rest of the file still applies. Only a file that isn't JSON at all is treated as corrupt.
- **Corrupt file, with a backup:**
  - Every save replaces the file atomically and keeps the previous good copy as `settings.json.bak` (`File.Replace` with a backup path, on the writer thread).
  - A corrupt `settings.json` is moved to `settings.json.corrupt-<stamp>`, as today's layout. Deskswap then loads `settings.json.bak` if it is good, and only otherwise the defaults. A tray notice says which.
  - This is what smoke-test §(d) means by "backup and defaults": a damaged file doesn't cost the user their shortcuts.
- **Start with Windows is not stored** in `settings.json`. Its truth is Windows' own:
  - the Run value, plus its `StartupApproved` state (the Startup apps page in Settings and Task Manager can turn it off);
  - the scheduled task, for the elevated start.

  The settings window reads them each time it opens, so the two can't disagree. Design §10 changed.
- **Edits by hand** while Deskswap runs aren't watched for. They are read at the next start. Out of scope.
- **Reading at startup is a file call on the UI thread**, once, before the hooks start, as `LayoutStore.Load` already does. Writes go through `AppFiles.Writer`.

### 2.4 Shortcut editor and conflicts

- **Who wins a chord:**
  - *Over `RegisterHotKey`:* Deskswap's low-level hook sees a key before Windows turns it into another app's hotkey, so for chords that hotkeys use, Deskswap wins. This is already shown in practice: Deskswap takes `Win+Ctrl+D` and `Win+Tab` from Explorer.
  - *Over other apps' low-level hooks:* nothing can be learned. Windows calls them most recent first, so an AutoHotkey script or PowerToys Keyboard Manager started after Deskswap sees the key first.
- **What can be detected:** whether a chord is registered as a hotkey by someone. Register it with `RegisterHotKey`; `ERROR_HOTKEY_ALREADY_REGISTERED` (1409) means taken. Unregister at once. No API says who owns a hotkey. Many `Win` chords fail because the shell owns them.
- **What Settings shows** for each chord:
  - **Replaces a Windows shortcut:** in a built-in list of Windows' own `Win` shortcuts (`Win+Ctrl+←/→/D/F4`, `Win+Tab`, `Win+Ctrl+Shift+1…9` and so on). Shown as information, not a conflict: taking these over is the point.
  - **Used by another app:** the probe fails and the chord isn't in that list. Shown as a warning: "Another app uses this shortcut; Deskswap will take it over while it runs." Smoke-test §(d)'s "report the conflict in Settings" is this.
  - **Can't be used:**
    - chords Windows never passes to hooks: `Ctrl+Alt+Del`, `Win+L`;
    - a bare key, or `Shift` alone with a key, which would break typing;
    - a modifier as the main key;
    - a chord already bound to another Deskswap command.

    Rejected while recording, with the reason.
  - **Other hooks:** not detectable. The help text names AutoHotkey and PowerToys as possible sources if a shortcut doesn't work.
- **When the probe runs:** when Settings opens and for each chord recorded, on the UI thread. It is one register/unregister pair per chord and can't wait on another process. Never in a hook callback.
- **Recording:** while the editor records, the hook is paused for everything except the pause toggle, so pressing a current Deskswap shortcut records it instead of switching. The editor then reads the chord from the window's own key events.
- **Live:** a saved change rebuilds the hook's map at once. `UpdateShortcutMap`'s pause-only and overview variants are derived from the user's map instead of `ShortcutMap.Defaults`.
- **Reset:** per command, and "Reset all to defaults".

### 2.5 Start with Windows

| | Run key (`HKCU\…\CurrentVersion\Run`) | Scheduled task, logon trigger | `StartupTask` (MSIX) |
|---|---|---|---|
| Needs | Nothing | Admin to register one with highest privileges | A packaged app |
| Elevated start | **No:** Windows blocks elevation in the logon path for Run entries | **Yes:** `RunLevel=HighestAvailable` | No |
| User can turn it off in Settings → Apps → Startup | Yes (`StartupApproved`) | No (Task Scheduler only) | Yes |
| M4 | **Normal start** | **"Start as administrator"** (opt-in) | Only if M5 picks MSIX; behind the same interface |

- **The normal start is a Run value**, `"…\Deskswap.exe" --startup`:
  - Turned on and off from Settings → General.
  - If `StartupApproved\Run` says the user turned it off in Windows, Settings shows it as off "in Windows' Startup apps", with a button that opens `ms-settings:startupapps`. Deskswap doesn't flip that flag itself: its byte format is undocumented.
  - If the exe moved (a portable copy), an existing value of Deskswap's is updated to the current path at startup.
- **The elevated start is a scheduled task:**
  - Offered only to an administrator account that runs Deskswap with a filtered token (`TokenElevationTypeLimited`). For a standard user, "highest available" is the same as normal.
  - Turning it on runs `Deskswap.exe --startup-task register` through `runas` (one UAC prompt), which registers the task with `schtasks /Create /XML`. Turning it off uses `unregister`.
  - The task:
    - a logon trigger for this user;
    - an interactive token;
    - `HighestAvailable`;
    - **`Priority` 5** (the default 7 is a background priority: below-normal CPU, low I/O and memory priority, wrong for an app whose job is a 50 ms switch);
    - `ExecutionTimeLimit` `PT0S` (the default stops it after 3 days);
    - starts and keeps running on battery;
    - `MultipleInstancesPolicy` `IgnoreNew`.
  - While the task is on, the Run value is removed, and turning the task off puts it back: they are exclusive, and the single-instance mutex covers a race anyway.
  - "Restart as administrator" in the tray stays as it is.

### 2.6 Session end (found while planning restore)

When Windows signs out or shuts down, nothing in Deskswap reacts today. Two problems follow:

- **The layout may be stale.** It is saved at most every 2 s, and titles (the restore key) change constantly.
- **Prompts stay hidden.** An app on a hidden desktop that asks "Save changes?" during shutdown shows an owned dialog. Deskswap hides owned windows whose owner is hidden (§7), so the user faces "This app is preventing shutdown" with nothing to click.

Design §8.5 already says exit shows every hidden window first. Session end is an exit and should do the same, early:

- Call `SetProcessShutdownParameters` with a high level, so Deskswap gets `WM_QUERYENDSESSION` before ordinary apps.
- On it, flush the layout synchronously (within the session-end time limit), then show all windows as "Show all windows" does.
- If the session end is cancelled (`WM_ENDSESSION` with `FALSE`), resume, hiding them again.

This also means apps that save their own window state at shutdown save their windows as visible.

### 2.7 Layout writes with identity

- A window's title changes with every tab switch, so saving the snapshot on every change would rewrite `layout.json` every 2 s while the user browses.
- **Changes to the pool** (desktops, assignments, pins, monitors) keep today's 2 s debounce.
- **Title-only changes** are saved at most once a minute.
- **Session end and exit** always save.
- A crash or power loss therefore loses at most a minute of title changes, and never an assignment.

## 3. Proposed issues

Sizes: **S** is about a day; **M** a few days; **L** a week or more, or several on-screen rounds.

### 1. Settings file: `settings.json` with versioning, a last-good backup and defaults (M)

- **Problem:** Deskswap runs with hard-coded defaults. Nothing the settings window, rules or #7 need can persist.
- **Scope:**
  - Core: `DeskswapSettings` gets every field in §2.3 (slide animation, minimized windows, group by app, language, restore period). Shortcut bindings get a text format (`Win+Ctrl+Left`, parse and print, round-trip tested) and the merge rules of §2.3.
  - App: a `SettingsStore` that:
    - loads at startup;
    - applies field-by-field defaults;
    - keeps unknown properties;
    - saves through `AppFiles.Writer` with `File.Replace` and a `.bak`;
    - quarantines a corrupt file and falls back to `.bak`, then to defaults, with a tray notice.

    The controller and hook take their settings and map from it. `DESKSWAP_SLIDE_ANIMATION=off` stays as an override for measurements.
  - Out: any UI (issue 4); rules (`rules.json`, issue 9).
- **Acceptance:**
  - Unit tests:
    - round-trip;
    - a missing field gets its default;
    - a bad field falls back alone;
    - unknown keys survive a save;
    - a new command gets its defaults unless they are taken;
    - a corrupt file falls back to `.bak`, then to defaults.
  - On screen (owner):
    - write `"slideAnimation": false` by hand and start: no slide;
    - put garbage in `settings.json` and start: a tray notice, and the previous settings are back from `.bak`; delete `.bak` too and start: defaults and a notice;
    - smoke-test §(d) row 3.
- **Design:** §10, §6.1, §2.3 here.
- **Depends on:** nothing.

### 2. Layout snapshot v2: each window's app identity, monitor and placement (M)

- **Problem:** the snapshot identifies windows only by `WindowId`, which a reboot invalidates.
- **Scope:**
  - Core: `WindowAssignment` (and the pinned list) gets an optional fingerprint: app id, exe path, normalized class, title, monitor, placement (normal rectangle and show state). `PoolSnapshot` records the boot and logon session it was taken in. Schema 2; a schema 1 file loads with no fingerprints.
  - Platform: read the fingerprint when a window joins the pool and when its title changes (`EVENT_OBJECT_NAMECHANGE` already arrives), from the cached `AppIds`. Don't cache a Store frame's id until its hosted app is known.
  - App: the save cadence of §2.7.
  - Out: using the fingerprint (issue 6).
- **Acceptance:**
  - Unit tests: v1 → v2 load; round-trip; class normalization (WinForms and WPF examples); title-only changes don't trigger the 2 s save.
  - On screen: with Chrome (two profiles if available), Calculator and Notepad open, `layout.json` shows each window's app id. Calculator's is its AUMID, not `ApplicationFrameHost.exe`. Browsing for a minute rewrites the file at most once or twice.
- **Design:** §5.3, §10.
- **Depends on:** nothing (in parallel with 1).

### 3. Session end: save the layout and show hidden windows when Windows signs out or shuts down (S)

- **Problem:** §2.6. A prompt from an app on a hidden desktop can block shutdown invisibly, and the snapshot may be up to 2 s (titles: a minute) stale.
- **Scope:**
  - `SetProcessShutdownParameters`;
  - handle `WM_QUERYENDSESSION`/`WM_ENDSESSION` in the tray's message window;
  - a synchronous layout flush;
  - show all on query, and resume if cancelled;
  - log lines.
  - Out: anything about restore.
- **Acceptance:**
  - On screen: put Paint with an unsaved drawing on a hidden desktop and sign out. Its "Save?" prompt is visible. Cancel: the desktops are as before and Paint is hidden again.
  - Log: "Session ending: saved the layout, showed n hidden windows" and "Session end cancelled; resumed".
- **Design:** §8 item 5 (updated).
- **Depends on:** 2 (for the flush to be worth it; it can land before it).

### 4. Settings window: shell and General page (M)

- **Problem:** no place for preferences.
- **Scope:**
  - A WPF settings window in `Deskswap.Ui`, in the Fluent look (Q5), with navigation for General, Shortcuts, Rules and About. Pages land with their issues.
  - General: slide animation; minimized windows in the overview; restore period; language (applies after a restart, Q6).
  - Opened from a new tray item "Settings…" and, later, from the overview.
  - One instance: opening it again brings it to the front. Deskswap's own window, never managed (§7).
  - Changes apply and save at once (no OK/Apply), as Windows 11 Settings does.
  - English and Spanish strings.
  - Out: shortcuts, rules, startup, group-by-app (their issues add their controls).
- **Acceptance:**
  - On screen:
    - open from the tray; it looks native in light and dark, at 100% and 150% scale;
    - turning the slide off takes effect on the next switch;
    - after a restart the choice is still there;
    - keyboard navigation and Narrator read the controls;
    - Esc closes.
  - It opens in under 300 ms warm.
- **Design:** §6.2, §10, §11; overview-ux.md §8 (accessibility).
- **Depends on:** 1.

### 5. Start with Windows (S)

- **Problem:** restore only works if Deskswap starts at logon.
- **Scope:**
  - The Run value with `--startup`, and its `StartupApproved` state, per §2.5.
  - A General toggle.
  - Fixing a stale path at startup.
  - A first-run tray tip that offers it (Q4).
  - Out: the elevated task (issue 11).
- **Acceptance:**
  - Unit test: the path quoting.
  - On screen:
    - turn it on and sign out and in: Deskswap is running;
    - turn it off in Windows' Startup apps page: Settings shows it off "in Windows" with the link;
    - turn it off in Deskswap: the Run value is gone.
- **Design:** §6.4, §10, §15.
- **Depends on:** 4.

### 6. Restore after reboot, part 1: the matcher (Core) (M)

- **Problem:** design §5.3's matching has no implementation, and its rules were too thin to test (§2.1).
- **Scope:**
  - Core `RestoreMatcher`:
    - unused entries from the snapshot;
    - candidates by app id or exe path (with version-folder tolerance) and normalized class;
    - title scoring;
    - one-to-one assignment per app;
    - provisional windows re-matched on title change for 10 s and locked by user action;
    - expiry at the end of the restore period (and Q2's first-launch period if accepted).
  - Pure and deterministic, with a clock passed in.
  - Out: wiring and Platform.
- **Acceptance:** unit tests for:
  - two Chrome windows whose titles settle after they appear;
  - two Notepad windows with different files;
  - Chrome profiles (different AUMIDs, same exe);
  - a Squirrel app whose path changed version;
  - a Store app;
  - a WinForms app's class;
  - more windows than entries, and the reverse;
  - a window the user moved during its provisional period isn't re-matched;
  - nothing matches after the period ends.
- **Design:** §5.3 (updated).
- **Depends on:** 2.

### 7. Restore after reboot, part 2: apply it at startup (M, several on-screen rounds)

- **Problem:** the milestone's goal.
- **Scope:**
  - Start the restore period only when the snapshot is from another boot or session (§2.1.2).
  - Windows already open at start go through the matcher first. New windows go through it in `Reconcile`'s adoption, before default placement, and after rules (Q1).
  - Placement per §2.1.3: travel to the desktop's monitor, pins, hidden desktops, and the launched-app switch.
  - The restore log line.
  - Out: rules (issue 9). Rectangles beyond travel (Q3).
- **Acceptance:** on screen (owner):
  1. Set up two monitors:
     - Chrome with 3 windows on desktops 1, 3 and 4;
     - two Notepad windows with different files on desktops 2 and 3;
     - Calculator on desktop 4;
     - Terminal pinned on the left monitor.

     Set Chrome to continue where you left off, Windows to restart apps, and Deskswap to start with Windows. Reboot.

     Within 2 minutes every window is on its desktop, Terminal is pinned again, and each monitor shows the desktop it showed. Log: "Restored n of n".
  2. Same, but open Chrome by hand 30 s after logon: its windows go to 1, 3 and 4, and the monitor you launched it on doesn't stay on a desktop without it.
  3. After the period, a new Chrome window stays where it opened.
  4. Smoke-test §(d) rows 1–2.
  5. Restart Deskswap without rebooting: no restore period is logged, and the windows keep their desktops.
- **Design:** §5.3, §4.
- **Depends on:** 6, 5 (to test at logon), 3 (for a fresh snapshot).

### 8. Shortcut editor with conflict report (L)

- **Problem:** design §6.1 says every shortcut can be changed in Settings, and smoke-test §(d) row 4 expects conflicts to be reported.
- **Scope:**
  - A Shortcuts page:
    - commands grouped (switch, move, desktops, overview, safety), each with its chords;
    - add, record, remove and reset per command, and reset all;
    - recording with the hook paused (§2.4);
    - rejections with reasons;
    - the per-chord status: replaces a Windows shortcut / used by another app / free.
  - A Platform `HotkeyProbe`.
  - A live map update, with the pause-only and overview maps derived from it.
  - Help text on touchpad gestures (§6.1) and other keyboard tools.
  - Out: mouse buttons and gestures as triggers.
- **Acceptance:**
  - Unit tests: the chord text format, duplicates, the forbidden list.
  - On screen:
    - rebind "next desktop" to `Win+Alt+→`: it works at once and survives a restart;
    - an app that registers `Ctrl+Alt+K` (the test tool can) is reported as "used by another app" when that chord is recorded;
    - `Win+L` is rejected;
    - "Reset all" restores §6.1;
    - smoke-test §(d) row 4.
- **Design:** §6.1 (updated).
- **Depends on:** 1, 4.

### 9. Rules: model, `rules.json` and placement of new windows (L)

- **Problem:** design §5.2 has no implementation.
- **Scope:**
  - Core `Rule`: match by app id, optional class and title wildcard; action is desktop id, all desktops, or ignore. First match wins. Applied in `Reconcile`'s adoption and re-checked on title changes during the provisional period. Placement per §2.2.
  - `rules.json` with the same store, backup and corrupt handling as issue 1.
  - "Ignore" makes windows unmanaged (eligibility).
  - Rules come before restore (Q1).
  - Out: UI (issue 10).
- **Acceptance:**
  - Unit tests:
    - each action;
    - a desktop shown on another monitor, and a hidden one;
    - the foreground switch;
    - a rule for a removed desktop does nothing;
    - first match wins;
    - a user's manual move of a ruled window sticks;
    - a title rule that matches only after the title settles;
    - rule versus restore precedence.
  - On screen with a hand-written `rules.json`:
    - "Spotify → desktop 3": launching Spotify on desktop 1 switches that monitor to 3;
    - "Calculator → ignore": Calculator stays visible on every desktop.
- **Design:** §5.2 (updated), §7, §10.
- **Depends on:** 1, 2. Issue 6's provisional mechanism can be shared if it lands first.

### 10. Rules page in Settings, and "Assign to desktop" from the overview (M)

- **Problem:** rules need a UI. overview-ux.md §10 promises macOS's "Assign to" options.
- **Scope:**
  - A Rules page:
    - list, add (pick from running apps, or browse for an exe), edit, delete, reorder;
    - the desktop picker shows names and numbers;
    - a removed desktop is flagged.
  - In the overview, a window's context menu gets "Assign app to → This desktop / All desktops / None", which creates or removes the app's rule (macOS Dock › Options).
  - Out: rules by monitor.
- **Acceptance:** on screen:
  - add a rule from a running Notepad; it shows in the list, and works for the next Notepad window;
  - assign Spotify to desktop 3 from the overview; the rule appears in Settings;
  - "None" removes it.
- **Design:** §5.2; overview-ux.md §3 and §10 (the Rules row).
- **Depends on:** 4, 9.

### 11. Start with Windows as administrator (M)

- **Problem:** design §6.4 and §15 promise an opt-in elevated start, so shortcuts work over administrator windows and those windows are managed.
- **Scope:**
  - The task, per §2.5: `--startup-task register|unregister` through `runas`, the XML, and exclusivity with the Run value.
  - Offered only to admin accounts with a filtered token.
  - The General page explains the cost (Deskswap runs with full rights).
  - Out: UI Access (M5).
- **Acceptance:**
  - Unit test: the task XML (trigger, run level, priority 5, no time limit, battery settings).
  - On screen:
    - turning it on asks for UAC once; after signing out and in, Deskswap runs elevated (the tray has no "Restart as administrator") and `Win+Ctrl+→` works with an administrator Terminal in front;
    - Task Manager shows Deskswap at normal priority;
    - turning it off removes the task and restores the Run value;
    - a standard user doesn't see the option.
- **Design:** §6.4 (updated), §15.
- **Depends on:** 5.

### 12. Overview: group windows by app (#7) (M)

#7 can stand as it is. Add to it:

- the setting comes from issue 1 and its toggle goes on General (issue 4);
- the group header shows the app's display name, which needs the same "Notepad, not Notepad.exe" name as #37 P6 (fix both with one helper).

Acceptance (on screen):

- with Group by app on, Chrome's three windows and Notepad's two sit together under their headers;
- off, the layout is as today;
- the zoom and cross-slide still land each window in place.

Design: overview-ux.md §3. Depends on 1 and 4.

### 13. Desktops in the tray menu, with rename (#8) (S–M)

#8 needs its scope settled (Q7). Proposed text to add:

- **The menu:** a "Desktops" submenu with one item per desktop, showing its number and name, with a check on those shown and the monitor name beside a desktop shown on another monitor.
- **Clicking a desktop:** goes to it on the monitor the tray is on, swapping as `Win+Ctrl+N` does.
- **Rename:** each desktop item has "Rename…", which opens a small Fluent dialog (shared with the settings window's styles).
- **Menu order:** "Settings…" comes before "Exit".

Acceptance (on screen):

- rename desktop 2 from the tray: the indicator and overview show the new name;
- go to desktop 3 from the tray;
- the menu follows adds and removes.

Design: §6.2. Depends on 4 (the dialog's styles), or nothing if the dialog is standalone.

### 14. M4 smoke test (M)

- Run smoke-test §(d) and each issue's on-screen checks on the owner's two monitors, including one real reboot with the owner's own apps and a monitor missing at boot.
- Record the results in `docs/smoke-test.md` as for M3.
- Depends on all.

## 4. Recommended order

| # | Issue | Size | Can run beside |
|---|---|---|---|
| 1 | Settings file | M | 2 |
| 2 | Layout snapshot v2 | M | 1 |
| 3 | Session end | S | 4 |
| 4 | Settings window shell and General | M | 3, 6 |
| 5 | Start with Windows | S | 6 |
| 6 | Restore 1: matcher | M | 4, 5, 8 |
| 7 | Restore 2: apply at startup | M | 8 |
| 8 | Shortcut editor | L | 6, 7, 9 |
| 9 | Rules: model and placement | L | 8 |
| 10 | Rules page and overview "Assign to" | M | 11, 12 |
| 11 | Start as administrator | M | 10, 12, 13 |
| 12 | Group by app (#7) | M | 10, 11, 13 |
| 13 | Tray desktops and rename (#8) | S–M | 10, 11, 12 |
| 14 | M4 smoke test | M | — |

- **Why this order:** plumbing first (1, 2). Then the cheap safety fix (3), the window (4), and start with Windows (5), so the restore work (6, 7) can be checked at a real logon early: restore is the goal and needs the most on-screen rounds.
- **Then the rest:** shortcuts and rules come next. #7 and #8 are independent polish and can fill gaps.
- **Parallel work:** "Can run beside" pairs touch different files. Issues 8 and 9 both touch `TrayApplicationContext`/the controller lightly, so run them in separate worktrees and merge one after the other.
- **Total:** 2 S, 8 M, 2 L and 2 S–M or M with several rounds, about 4–5 weeks of sessions.

## 5. Open questions for the owner

1. **Rules or restore first?** A window has a rule ("Slack → desktop 3"), but before the reboot the user had moved it to desktop 2. Where does it come back?
   **Recommend: the rule wins (desktop 3).** That is what §5.2's "priority over everything" says, it is predictable, and the user can remove the rule.
2. **Restore an app launched after the 2 minutes?** Opening Chrome at minute 5 restores its session windows, which lived on desktops 3 and 4. With §5.3 as written they all land on the current desktop.
   **Recommend: add a first-launch period.** Within 30 minutes of the restore start, an app's first launch whose windows still have unused entries gets its windows matched for 15 s from its first window. Later launches don't. Together with §2.1.3's launched-app switch, this restores the browser case without bringing back "auto-remember forever".
3. **Restore window rectangles?**
   **Recommend: no**, beyond moving a window to its desktop's monitor (§3.5). Apps restore their own size and place, and setting them fights apps that do (Chrome, Office). Revisit if the smoke test shows apps that don't.
4. **Start with Windows: on or off by default?** Deskswap is a portable exe until the M5 installer.
   **Recommend: off, with a one-time tray tip on first run that offers it**, and on by default once the installer can offer it during setup.
5. **The settings window's look.** WPF's own Fluent theme (`ThemeMode`) is still experimental in .NET 10: using it from code raises WPF0001, which the build treats as an error, and Microsoft says the styles are in progress. The overview already has its own Fluent look in code (`Theme.cs`).
   **Recommend:** merge WPF's Fluent resource dictionary (`PresentationFramework.Fluent`, by its pack URI, which is not the experimental API) into the settings window only, with `Theme.cs`'s colors on top. Fall back to hand-made styles for the few controls it gets wrong. Decide after a one-day spike at the start of issue 4.
6. **Language override: live, or after a restart?** Switching every open string (tray, indicator, overview, settings) live is a lot of plumbing for a rare action.
   **Recommend: after a restart.** The page says so, and offers "Restart now".
7. **Tray desktops (#8): what a click does.**
   **Recommend: go to the desktop on the monitor the tray is on**, with Rename in each desktop's submenu (§3, issue 13). The alternative, a submenu with only renames, makes the tray list less useful.
8. **Should Deskswap relaunch apps after a reboot?** macOS reopens apps, but Windows has its own "Restart apps" setting and browsers restore themselves.
   **Recommend: no.** Deskswap restores where windows go, not which apps run. The help and README say to turn on Windows' "Automatically save my restartable apps" for the full effect.
9. **The restore period after a Deskswap restart in the same session.**
   **Recommend: none.** Matching by `WindowId` is exact there, and a restart shouldn't send a window the user opens next to an old desktop.
10. **`settings.json.bak`:** confirm the last-good backup (§2.3) in addition to the `.corrupt-` copy. Design §10 now says so.

## 6. Changes to design.md in this PR

- **§5.2:**
  - a rule's app is the app id (AUMID, else exe path), so Store apps, browser profiles and PWAs can be ruled;
  - title patterns are wildcards;
  - the first match wins;
  - rules act when a window appears and don't undo a manual move;
  - a rule whose desktop was removed does nothing.
- **§5.3:**
  - what the snapshot records (app id, normalized class);
  - windows already open at start are matched too;
  - matching stays provisional while titles settle;
  - the restore period runs only after a reboot or sign-in;
  - the snapshot is saved at session end.
- **§6.1:** what "a shortcut already registered by another app" means and how it is found (`RegisterHotKey` probe); the hook wins over hotkeys; other hooks can't be detected.
- **§6.4:** the Run key can't start an elevated app at logon, so the task is needed. Its settings (priority, no time limit, battery), the one UAC prompt, and admin accounts only.
- **§8 item 5:** sign-out and shutdown count as an exit: save the layout and show every hidden window, early, and hide them again if the session end is cancelled.
- **§10:**
  - "start with Windows" isn't stored in `settings.json`;
  - `settings.json.bak` as the last good copy;
  - bad values fall back per field;
  - unknown keys are kept;
  - title-only layout changes are saved at most once a minute.

Sources:

- [Chromium: Windows shortcut and taskbar handling](https://chromium.googlesource.com/chromium/src/+/main/docs/windows_shortcut_and_taskbar_handling.md)
- [UAC: elevations are blocked in the user's logon path](https://learn.microsoft.com/en-us/archive/blogs/uac/elevations-are-now-blocked-in-the-users-logon-path)
- [Task Scheduler `Priority` element](https://learn.microsoft.com/en-us/windows/win32/taskschd/taskschedulerschema-priority-settingstype-element)
- [`RegisterHotKey`](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey)
- [WPF in .NET 9: Fluent theme (`ThemeMode`, WPF0001)](https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net90)
- [Configure startup applications in Windows](https://support.microsoft.com/en-us/help/4558286)

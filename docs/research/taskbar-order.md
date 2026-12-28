# Taskbar button order: research and plan

Status: research, 2026-12-10. Nothing here is built yet. Base: PR #23 (`TaskbarOrder`, the show chain, design §3.3, §9 and §12).

**Goal.** When a monitor's desktop is left and shown again, its taskbar buttons come back where the user put them. That includes an order the user made by dragging buttons. Then an app's button is always in the same place and can be found without looking.

**Short answer.**
- Windows has no documented way to read, set or watch the taskbar's button order.
- On Windows 11, everyone who keeps the user's dragged order injects code into `explorer.exe`.
- Deskswap can still get most of the way within its rules, in three steps:
  1. **Read** the order through UI Automation, in the background, right after the user touches a taskbar.
  2. **Replay** that order when a desktop comes back. The show chain from PR #23 already does the replaying.
  3. **Keep in place** the button of an app that has a window on both desktops. Showing the incoming window before hiding the outgoing one keeps its button where it is.
- What stays out of reach: an unpinned button dragged among buttons that never leave the taskbar always comes back after them.

Sources are marked **[1st]** (Microsoft docs or employee blogs, source code, maintainer or developer comments) or **[hs]** (hearsay: other users, third-party articles). Measurements are from this machine (§4.1).

---

## 1. Official APIs

| API | Documented | Windows | What it does for top-level buttons |
|---|---|---|---|
| `ITaskbarList::AddTab` / `DeleteTab` | Yes [1st] | 2000/XP+ | Adds or removes a button. `AddTab` takes no position, and the docs don't say where the button lands. Measured: a hidden window gets no button (PR #23). Delete-then-add in order left 1–3 switches of 10 wrong, with visible jumps (PR #23). |
| `ITaskbarList3::RegisterTab` / `SetTabOrder` / `SetTabActive`, `ITaskbarList4::SetTabProperties` | Yes [1st] | 7+ | For MDI and tabbed apps: they order **thumbnails inside one app's group flyout**. `hwndTab` "must already be registered" through `RegisterTab`. Measured on top-level windows of other processes: `SetTabOrder` and `SetTabActive` return `E_FAIL` and change nothing. `RegisterTab(window, otherWindow)` succeeds but doesn't move any button, and `UnregisterTab` then **removed** the window's button. Not usable. |
| `ITaskbarList2::MarkFullscreenWindow` | Yes [1st] | XP+ | Only changes the taskbar's z-order. |
| AppUserModelIDs: `SHGetPropertyStoreForWindow` + `PKEY_AppUserModel_ID`, `GetApplicationUserModelId`, `PreventPinning`, `Relaunch*` | Yes [1st] | 7+ (packaged IDs 8+) | They decide **which button** a window joins, not where the button is. A window-level ID overrides the process-level one. Docs: apps "cannot retrieve a system-assigned AppUserModelID", and no API reads another process's explicit ID. Measured: 7 of the owner's 8 windows map to their button by documented IDs (§4.1). |
| Pinning, Jump Lists | Yes [1st] | 7+; `TaskbarManager` 16299+ | "Applications cannot programmatically pin themselves" (ITaskbarList3 docs). `TaskbarManager.RequestPinCurrentAppAsync` pins only the calling app, after the user confirms; a Limited Access Feature until KB5074105 (Jan 2026). Nothing can unpin or reorder pins. Raymond Chen: pinned apps "never lose their place"; unpinned apps go to the end [1st]. |
| UI Automation on the taskbar | API yes, **tree no** [1st] | XP+ | No Microsoft page documents the taskbar's tree. The UIA docs warn that AutomationIds are "not guaranteed to be stable across different releases or builds". Measured: buttons are `Button` elements named `Appid: <AUMID or path>` under `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`; a read takes about 30 ms; **a drag raises no UIA event** (§4.1). Threading guidance: call UIA from an MTA thread that owns no windows. |
| DWM cloaking: `DWMWA_CLOAK`, `DWMWA_CLOAKED` | Yes [1st] | 8+ | `DWMWA_CLOAK` is documented for the caller's own windows (`DWM_CLOAKED_APP`). Measured: on another process's window it returns `E_ACCESSDENIED`, and an app-cloaked window **keeps** its button. The shell's cloak, which Windows' virtual desktops use, can only be reached through the undocumented `IApplicationView::SetCloak`, and is excluded by our rules. |
| `IVirtualDesktopManager` | Yes [1st] | 10+ | Three methods (is-on-current, get-desktop-id, move). It can't switch desktops and has nothing to do with taskbar order. |
| Windows' own desktops: "On the taskbar, show all open windows: only on the desktop I'm using" | Setting yes [1st]; how order is kept, no | 10+ | Explorer filters buttons instead of removing them. Even so, switching desktops loses the dragged order: ExplorerPatcher calls it "a Windows bug" (#3782) [1st], and Windhawk has a mod just to fix it [1st]. |
| Multi-monitor taskbars (`MMTaskbarMode`), combine (`TaskbarGlomLevel`, `MMTaskbarGlomLevel`) | Settings yes; registry values no [hs] | 11 (never-combine since the Sept 2023 config update / KB5031455) [1st] | Nothing documents order per taskbar. Measured on the owner's 26H2 (build 26300), mode 2: a secondary taskbar shows pinned apps **only while they have a window there**, in no fixed slot (Chrome, pinned, sat 3rd after Calculator and WhatsApp). The main taskbar shows all pins in fixed slots. |
| Shell hooks: `RegisterShellHookWindow`, `HSHELL_*` | Yes, but "not intended for general use" [1st] | 2000+ | Create, destroy, activate and similar codes. No reorder code. |
| WinEvents (`SetWinEventHook`) | Yes [1st] | 2000+ | `EVENT_OBJECT_REORDER` and `EVENT_OBJECT_DRAGSTART`/`DRAGCOMPLETE` exist, but nothing documents the taskbar raising them. Measured: a drag raises only `EVENT_SYSTEM_CAPTURESTART`/`CAPTUREEND` on the taskbar's input window (the end 2–3 ms after release), plus a foreground change to `Shell_TrayWnd` on the first touch. These are documented events, raised by any press on the taskbar. |
| `Taskband\Favorites` registry value (pinned order) | No [hs] | — | Undocumented; not used. |

**Conclusion.** Nothing documented reads or sets the order of top-level buttons, or reports a drag. The tab APIs apply only to an app's own thumbnails. The one documented signal that a drag ended is "mouse capture ended on a taskbar". The one documented way to see the order is UI Automation, whose tree shape is an implementation detail.

Sources: [ITaskbarList](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-itaskbarlist), [ITaskbarList3](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-itaskbarlist3), [SetTabOrder](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-itaskbarlist3-settaborder), [Taskbar Extensions](https://learn.microsoft.com/en-us/windows/win32/shell/taskbar-extensions), [The Taskbar](https://learn.microsoft.com/en-us/windows/win32/shell/taskbar), [AppUserModelIDs](https://learn.microsoft.com/en-us/windows/win32/shell/appids), [GetApplicationUserModelId](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-getapplicationusermodelid), [pin to taskbar](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/pin-to-taskbar), [UIA property ids](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-automation-element-propids), [UIA threading](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-threading), [DWMWINDOWATTRIBUTE](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute), [Chen: cloaked windows](https://devblogs.microsoft.com/oldnewthing/20200302-00/?p=103507), [Chen: no pin API](https://devblogs.microsoft.com/oldnewthing/20141230-00/?p=43273), [Chen: pinned apps keep their place](https://devblogs.microsoft.com/oldnewthing/20190725-00/?p=102733), [IVirtualDesktopManager](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ivirtualdesktopmanager), [Configure multiple desktops](https://support.microsoft.com/windows/configure-multiple-desktops-in-windows-36f52e38-5b4a-557b-2ff9-e1a60c976434), [KB5031455](https://support.microsoft.com/en-US/servicing/os/windows-11/2023/10/october-31-2023-kb5031455-os-builds-22621-2506-and-22631-2506-preview), [RegisterShellHookWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registershellhookwindow), [event constants](https://learn.microsoft.com/en-us/windows/win32/winauto/event-constants).

## 2. How other apps do it

| Tool | How it hides | Taskbar order | Injection / undocumented COM |
|---|---|---|---|
| **VirtuaWin** | `SetWindowPos(SWP_HIDEWINDOW)` by default; per window also "move" (25000 px off) or minimize. It can hide just the button by toggling `WS_EX_TOOLWINDOW`. [1st, source] | Option "On desktop change preserve": *Static taskbar order* (its own creation-order list), *Z order*, both, or *Dynamic taskbar* (reads Explorer's order before each switch). It re-sorts by posting **fake `HSHELL_WINDOWDESTROYED`/`CREATED` messages** to the taskbar. Dynamic mode **reads Explorer's memory** at hard-coded Win7 offsets; the v4.5 notes (2021) say it "should probably be rechecked on newer win versions". A Win7 user still saw the order revert [hs]. [1st: `VirtuaWin.c`, `HISTORY.TXT`, help] | Optional global `WH_CALLWNDPROC` hook DLL; `ReadProcessMemory` on Explorer. No COM. |
| **Dexpot** | Hides by default; per class `move` (off-screen) or `keepbutton`. [1st-ish, moderator] | "Static taskbar reordering since 1.5.1" (developer) [1st]. Users report dragged orders reset on switching (2008–2011) [hs]. | Unknown (closed source). |
| **Sysinternals Desktops** | A separate Win32 desktop per desktop (`CreateDesktop`/`SwitchDesktop`), each with its own Explorer. [1st] | Untouched: buttons are never removed (inferred). Windows can't move between desktops. | None. |
| **mDesktop** | AHK `WinHide`/`WinShow`; a `taskbar` option makes windows transparent and 0×0 instead, keeping buttons. [1st, source] | Not handled. | None. |
| **BetterDesktopTool** | Unknown; the site is gone and the project is abandoned (1.96, 2020) [hs]. | Unknown. | Unknown. |
| **Actual Window Manager** | Windows "disappear from the screen and from the taskbar"; per-monitor desktop sets. [1st] | Draws **its own** taskbars, with "Enable taskbar buttons reordering". Undocumented whether the order survives a switch. [1st] | Injects `aimemb.dll` "into each running program". [1st] |
| **DisplayFusion** | No desktops of its own; scripting for Windows' desktops (v11). [1st] | Its own taskbars keep a `ButtonOrder` key. The v11 changelog says "taskbar buttons no longer shuffle when switching between Windows virtual desktops". Staff: removing buttons from Windows' taskbar is buggy; "There must be an undocumented API somewhere". [1st] | Hooks the Windows taskbar ("Disable Hooking the Windows Taskbar" setting). [1st] |
| **komorebi** | Cloaks by default via undocumented `IApplicationView::SetCloak` (`CLSID_ImmersiveShell`); Hide (SW_HIDE) is "END OF LIFE". [1st, docs, source] | Buttons are never removed, so order survives. But the taskbar shows **every workspace's** windows, "the intended behaviour" (#1478). [1st] | Undocumented COM; no injection. Refuses the VD COM interfaces: they "frequently break with Windows updates" (#505). [1st] |
| **GlazeWM** | Cloak (default, undocumented COM), `hide`, or `place_in_corner`. [1st, source] | PR #792 says SW_HIDE "would completely remove the window from the taskbar", so it switched to cloaking. `show_all_in_taskbar: false` filters with `ITaskbarList` `DeleteTab`/`AddTab`, which re-appends buttons (our measurement (b)). No order handling. [1st] | Undocumented COM; no injection. |
| **FancyWM** | Uses Windows' own desktops (global, not per monitor) through per-build undocumented `IVirtualDesktopManagerInternal`; broke on 24H2 (#301) [hs]. | Explorer's own behavior. | Undocumented COM. |
| **workspacer** | `ShowWindow(SW_HIDE)` / `SW_SHOWNOACTIVATE`. [1st, source] | Lost, like Deskswap before PR #23; no issue filed. | None. Dormant since 2023. |
| **Seelen UI** | Minimizes windows of inactive workspaces; uses undocumented cloak only for animations; notes that `DWMWA_CLOAK` gives `E_ACCESSDENIED` on others' windows. [1st, source] | Replaces the taskbar with its own dock, which keeps a stored order. Won't follow the native order (#827). [1st] | Injects `sluhk.dll` into Explorer to hide the native taskbars (PR #2043). [1st] |
| **PowerToys Workspaces / FancyZones** | Doesn't hide; launches and places apps with public APIs. [1st] | "There is no ordering implemented" (#34613, open; also lost on virtual-desktop switches). Staff on #2194: "i don't know if that is a public API to reorder stuff there". [1st] | None. |
| **7+ Taskbar Tweaker** | — | Drag within and between groups; `virtual_desktop_order_fix` option. Its Tweaking Library reorders for other programs, which it calls "virtually impossible" with the documented API. **No Windows 11 taskbar support** ("probably never will"). [1st] | Injects into Explorer. |
| **Windhawk mods** | — | *Virtual Desktop Preserve Taskbar Order*: records drags per desktop and changes Explorer's insert index (hooks `CTaskListWnd::_CreateTBGroup`, `DPA_InsertPtr`, …). *Taskbar App Memory*: puts chosen apps back in their old place, learning drags. *Taskbar Spatial Order*: re-sorts by removing and re-adding buttons through Explorer internals. [1st, source] | Inject into Explorer and hook `taskbar.dll` internals. |
| **ExplorerPatcher / StartAllBack** | — | EP #3782 (order lost on desktop switch): "a Windows bug", Won't Fix, left to Windhawk. [1st] StartAllBack: nothing found. | Load into Explorer (EP via a proxy DLL [hs]). |
| **RBTray** | `SW_MINIMIZE` then `SW_HIDE`; restores with `SW_RESTORE`/`SW_SHOW`. [1st, source] | Not handled: a restored window's button goes to the end. | None. |

Sources: [VirtuaWin source and help](https://sourceforge.net/p/virtuawin/src/ci/master/tree/), [Dexpot forum (developer)](https://www.dexpot.de/forum/viewtopic.php?p=29759), [Sysinternals Desktops](https://learn.microsoft.com/en-us/sysinternals/downloads/desktops), [mDesktop source](https://github.com/octalmage/mdesktop), [Actual: virtual desktops](https://actualtools.com/windowmanager/help/features/virtualdesktops.php), [Actual: reordering](https://www.actualtools.com/windowmanager/help/howto/mm_tb_reordering.php), [DisplayFusion changelog](https://www.displayfusion.com/ChangeLog/), [DisplayFusion forum](https://www.displayfusion.com/Discussions/View/taskbar-icons-order-randomizes/?ID=5bb1e98e-620f-4c39-a01c-b5266f2d51b7), [komorebi hiding behaviour](https://lgug2z.github.io/komorebi/cli/window-hiding-behaviour.html), [komorebi #1478](https://github.com/LGUG2Z/komorebi/issues/1478), [komorebi #505](https://github.com/LGUG2Z/komorebi/issues/505), [GlazeWM #792](https://github.com/glzr-io/glazewm/pull/792), [FancyWM](https://github.com/FancyWM/fancywm), [workspacer](https://github.com/workspacer/workspacer), [Seelen UI #827](https://github.com/eythaann/Seelen-UI/issues/827), [Seelen UI #2043](https://github.com/eythaann/Seelen-UI/pull/2043), [PowerToys #34613](https://github.com/microsoft/PowerToys/issues/34613), [PowerToys #2194](https://github.com/microsoft/PowerToys/issues/2194), [7+ Taskbar Tweaker](https://ramensoftware.com/7-taskbar-tweaker), [7+ Tweaking Library](https://ramensoftware.com/?p=1391), [Windhawk: Virtual Desktop Preserve Taskbar Order](https://github.com/ramensoftware/windhawk-mods/blob/main/mods/virtual-desktop-taskbar-order.wh.cpp), [Windhawk: Taskbar App Memory](https://github.com/ramensoftware/windhawk-mods/blob/main/mods/taskbar-app-memory.wh.cpp), [ExplorerPatcher #3782](https://github.com/valinet/ExplorerPatcher/issues/3782), [RBTray source](https://github.com/benbuck/rbtray).

## 3. Common practice

There are five approaches. Which one a tool takes decides what its users get:

1. **Remove buttons and accept the loss.** workspacer, RBTray, mDesktop, GlazeWM's filter, and Deskswap before PR #23. Nobody files issues; users live with it.
2. **Re-add buttons in an order the tool keeps itself.** VirtuaWin static, Dexpot static, Deskswap's PR #23. This keeps the order the tool saw, not the user's drags. Users of Dexpot noticed exactly this gap [hs].
3. **Never remove buttons.** komorebi and GlazeWM cloak through undocumented COM; others minimize or move windows off-screen. The order survives, but the taskbar shows every workspace's apps. That defeats per-monitor desktops, and komorebi users ask for filtering (#1478).
4. **Inject into Explorer and change where buttons are inserted.** 7+ Taskbar Tweaker (pre-Win11) and the Windhawk mods. This is the only approach that truly keeps dragged orders on Windows 11. It breaks with Explorer updates and is outside Deskswap's rules.
5. **Replace the taskbar.** DisplayFusion, Actual Window Manager, Seelen UI. They keep their own stored order, but hook or inject to hide or augment Explorer's taskbar.

The problem is widely raised: PowerToys #34613, ExplorerPatcher #3782, DisplayFusion forums, the Dexpot forum, Old New Thing comments, and Microsoft Q&A threads where the advice is "pin it" [hs]. Even Windows' own virtual desktops lose dragged orders.

**Nobody found has solved dragged-order restore without injection.** The closest is VirtuaWin's dynamic mode, which read Explorer's memory and is dead since Windows 7.

What Deskswap can do differs from all of them. It reads the order through UI Automation, a documented API that serves as the taskbar's accessibility view. It then replays the order with approach 2, whose replay PR #23 already measured exact (0 wrong in about 100 switches). Nobody else found does this.

## 4. Measurements

### 4.1 This machine

Setup:
- Windows 11 26H2, build 26300.
- Two 1080p monitors.
- `TaskbarGlomLevel` 0 (combine always) and `MMTaskbarMode` 2 (taskbar where the window is open).
- The owner's Deskswap (PR #23 build) was running. The probe used only its own windows, at the bottom left of the primary monitor.

The probe:
- A scratch probe, not in the repo. Its source is in the session notes, `taskbar-order-research/TaskbarProbe`.
- Its child processes each set their own AppUserModelID, so each gets its own button.
- It reads buttons the way `CaptureBench taskbar` does.

| Question | Result |
|---|---|
| Cost of reading both taskbars' app buttons (12 buttons), 40 runs | **About 30 ms** median, p90 33, max 37 (cache request; 34 ms without). Same on MTA and STA threads. Finding the two taskbar elements again costs about 28 ms more, so keep them, and find them again only after Explorer restarts. |
| Owner's windows → buttons by documented IDs | **7 of 8.** Window property (Chrome, Vivaldi, Sticky Notes' frame) or packaged process ID (Claude, Terminal, WhatsApp). Telegram sets a process-level ID, which no API can read, so it had no match. |
| `ITaskbarList3` tab APIs on top-level windows | `SetTabOrder` and `SetTabActive` return `E_FAIL`, no change. `RegisterTab` + `SetTabOrder` succeed, no change; `UnregisterTab` then removed the button. |
| `DWMWA_CLOAK` on another process's window | `E_ACCESSDENIED`. A window that cloaks itself keeps its button. |
| An app with a window on each desktop (one process, two windows; buttons `0 1 S 2 3`) | Today's order (hide A, then show B, both posted): S's button went to the **end 10 of 10**. Show B, then hide A: S **kept its place 10 of 10**. |
| A drag (synthetic, on the probe's own buttons) | Explorer reordered the buttons (`0 1 S 2 3` → `1 S 0 2 3`). **No UIA event** (structure, bounding rectangle, name, layout invalidated, selection). The UIA subscription was checked: a hide and show of a window raised ChildAdded/ChildRemoved and property events. WinEvents from Explorer during the drag: `EVENT_SYSTEM_CAPTURESTART` at press, `EVENT_SYSTEM_CAPTUREEND` 2–3 ms after release (both on the taskbar's `Windows.UI.Input.InputSite.WindowClass` child), `EVENT_SYSTEM_FOREGROUND` → `Shell_TrayWnd` at the first press. Idle: 0 events in 1.5 s. |
| When a read sees a dragged order | A read started at release returned the new order 38 ms later. |
| A dragged button whose window is hidden and shown again | Goes to the **end** (`1 2 0 S 3` → `2 0 S 3 1`): Explorer forgets drags. |

Unexplained once: in one of three starts, the shared-app test button appeared first, not last. I couldn't tell if the running Deskswap had re-shown the windows.

### 4.2 From PR #23 (`CaptureBench taskbar`)

- Explorer appends a button whenever a window is shown.
- Chained shows in a remembered order: 0 wrong in about 100 switches.
- New buttons animate in 400–500 ms after the show.

## 5. Plan for Deskswap

### 5.1 Rules it must keep

- Documented APIs only. No injection into Explorer, no undocumented COM, no fake shell messages (VirtuaWin's trick), no reading Explorer's memory.
- The switch itself (50 ms median, §12) gets no new work: no UIA call, no wait.
- Stacking and focus exactly as §3.3.

UI Automation is a documented API, but the taskbar's tree and its `Appid:` names are not a contract. So everything read through it is a **hint**: if it is missing or odd, Deskswap behaves exactly as PR #23 does today.

### 5.2 What the user sees and can rely on

The promise, in one sentence for the docs:

> **When you come back to a desktop, its taskbar buttons come back in the order you left them, including after you drag them, as long as Windows lets the button leave the taskbar.**

| Situation | What happens |
|---|---|
| **Secondary taskbar** (mode 2; the owner's left monitor) | No button stays there except those of windows Deskswap never hides. Pinned apps show only while they have a window there. So the **whole order comes back**, drags included. |
| **Main taskbar, pinned apps** | Pinned buttons never move; Windows keeps them. Running unpinned apps come back after the last pinned app, in the user's order. |
| **Main taskbar, an unpinned app dragged among pinned ones** | Comes back after the pinned apps. Explorer always appends, so this can't be fixed. The fix is to **pin the app**: pinned buttons keep their place whatever happens. |
| **Combined buttons** (combine always) | The order of **apps** is learned and restored. Inside one app's button, its windows keep Deskswap's own order (the order they appeared in). Windows 11 can't reorder windows inside a group anyway. |
| **Uncombined buttons** (never combine) | Apps keep the learned order, and each app's windows stay together in Deskswap's order. A window button dragged between another app's window buttons is learned only when its title is unique among that app's buttons (§5.3); otherwise it keeps its place within its app. Checked on screen only. |
| **An app with windows on both desktops of a monitor** (Chrome on the owner's left monitor) | Its button **stays put** through the switch, with no disappear-and-reappear animation, whenever its place agrees with the incoming desktop's order (§5.4). Otherwise it goes where the incoming desktop had it. |
| **Windows never hidden** (pinned to all desktops in Deskswap, administrator windows) | They keep their place. Buttons coming back go after them. |
| **A new window** | Its button goes at the end, as Windows does. It is learned there, or wherever the user then drags it. |
| **A window that is slow to show** (over 50 ms) | Its button lands at the end once; it is put back right the next time the desktop comes back. |
| **Show all windows / pause** | All windows shown, in stacking order. Buttons append in that order, and Deskswap learns that new order (it is what the user now sees). On resume, desktops come back in their learned orders. |
| **Exit** | Same as Show all. |
| **Deskswap restarts** | It reads the taskbars once at start and learns their current order. Desktops hidden by a crash and recovered by the journal come back in stacking order. Stage 3 adds a saved order that survives restarts and reboots. |
| **Explorer restarts** | Explorer rebuilds the visible buttons in its own order. Deskswap does **not** learn that order (it wasn't the user's). It finds the taskbars again (`TaskbarCreated`), and the user's order returns the next time each desktop is switched away and back. |
| **"Show my taskbar apps on: all taskbars"** | A desktop's buttons keep their order among themselves, after the other monitors' buttons (as today). |

### 5.3 How Deskswap learns the order, drags included

- **The trigger.** A WinEvent hook (out of context, on Explorer's process) on `EVENT_SYSTEM_CAPTUREEND`. When the window that loses capture has `Shell_TrayWnd` or `Shell_SecondaryTrayWnd` as its root (`GetAncestor(GA_ROOT)`), the user has just pressed and released on that taskbar: a click, a drag, or a pin or unpin from its menu.
  - As a fallback, the same check runs when the foreground leaves `Shell_TrayWnd`.
  - Both events are documented. Neither fires while idle (0 events in 1.5 s).
- **The read.**
  - The **taskbar reader** reads that one taskbar on its own MTA thread, about 50 ms after release. Measured, the new order shows 38 ms after release.
  - It uses the UIA COM client (`IUIAutomation` via CsWin32) with a cache request: AutomationId and bounding rectangle of the `Button` descendants named `Appid: …`, sorted left to right (top to bottom on a vertical taskbar).
  - The taskbar elements are kept and found again only after `TaskbarCreated`.
  - One read in flight at most; triggers during a read set a "read again" flag.
  - UIA calls have a timeout (`IUIAutomation2` connection and transaction timeouts, e.g. 500 ms), so a hung Explorer only stalls this thread.
- **Mapping buttons to windows.** For each window Deskswap follows on that monitor, the app ID is:
  1. its window-level AppUserModelID (`SHGetPropertyStoreForWindow`);
  2. else its package's ID (`GetApplicationUserModelId`), for the frame's hosted app if it is an `ApplicationFrameWindow`;
  3. else its executable's path, which is what the AutomationId shows for apps without an ID. Compare after expanding known-folder GUIDs with `SHGetKnownFolderPath`.

  Computed once per window and cached by `(pid, start time)`.
  - A button no window maps to is **matched by elimination**: one unmatched button and one unmatched app on that taskbar. That is Telegram's case.
    **Not enough** (2026-12-28): a pinned app that isn't running is an unmatched button too, so with idle pins Telegram was never matched. Its button is now found by the executable its `shell:AppsFolder` entry starts (`System.Link.TargetParsingPath`; 3 ms for Telegram on this machine), and elimination comes after that (design §9).
  - Otherwise those windows keep their current order.
  - With uncombined buttons, windows of one app are told apart by button name = window title, when unique.
- **When to learn.** Only when the read is a calm picture of what the user arranged:
  - no switch or show chain is in progress, and none ended in the last 600 ms (Explorer animates new buttons in for 400–500 ms);
  - the set of app IDs read equals the set expected from the windows visible on that monitor. Otherwise retry after 250 ms, at most 3 times, then give up until the next trigger.
- **What learning does.** It hands the order to Core: `TaskbarOrder.Learn(monitorWindowsLeftToRight)`.
  - The windows of that taskbar take the ranks they already hold, re-dealt in the order read.
  - The windows inside one button keep their relative order.
  - Other monitors' windows aren't touched.
  - Being pure Core logic, this is unit-tested like the rest of `TaskbarOrder`.
- **Startup.** One read of every taskbar, learned under the same rules. This replaces "assume process start order" for windows that are visible.
- **Checking.** About 700 ms after a show chain completes (skipped if another switch started), the reader reads that taskbar and **logs** whether it matches the order Deskswap aimed for:
  - match: "Taskbar order check: as expected";
  - mismatch: "Taskbar order check: expected A B C, got A C B (…)".

  It never learns from this read. It is how a Windows change or an unhandled case shows up in the owner's log.

### 5.4 Apps with windows on both desktops

Measured: if the incoming window's show is posted before the outgoing window's hide, the app's button never empties and keeps its place (10/10). Today's order, hide then show, sends it to the end (10/10).

The rule decides per switch, in Core, from the learned order:

1. **The final order.** After the switch, a taskbar shows:
   - the buttons that stay (pinned to the taskbar on the main taskbar, never-hidden windows, and kept shared apps), in their current order;
   - then the returning buttons, in chain order.
2. **Which shared apps to keep.** Walk the incoming desktop's learned order from the left. Keep each app whose button will still be on the taskbar, as long as it comes in the same relative order as now.
   - Stop at the first button that must come back.
   - A shared app after that point is not kept. It is hidden first and re-appended in its learned place, as today.
3. **What it changes in the switch.**
   - For each kept app, one of its incoming windows is posted first in the chain, before the outgoing windows of that app are hidden. The rest of the chain is unchanged.
   - When the outgoing and incoming windows belong to different processes with the same ID (rare), their messages could be handled in either order. Then the hide waits for the show, with the show chain's 50 ms limit. Otherwise it is posted at once, as today.

In the owner's case (Chrome on both desktops of the left monitor, usually leftmost), Chrome's button simply stays where it is.

**Cost.** One reordering of the posted messages; nothing waits. Both messages go to the same app thread and are handled back to back, so at worst both windows are visible for one frame. With the slide on, that frame is under the cover. Stacking is unchanged: the window still goes below its anchor.

### 5.5 What it can't promise, and how the user is told

Can't promise:
- an unpinned button's place among buttons that stay;
- the order of windows inside a combined button beyond the order they appeared in;
- the visible desktop's order right after Explorer restarts;
- apps Deskswap can't map: they keep the appearance order;
- anything if a Windows update changes the taskbar's UIA tree: it falls back to today's behavior.

How the user is told:
- **No pop-ups or toasts.** The limits are about Windows, and they show up rarely.
- One short "Taskbar" section in the user docs and help, with the promise sentence from §5.2, "pin an app to give it a fixed place on the main taskbar", and the recommendation of *Show my taskbar apps on → taskbar where window is open* (already in §9).
- The log, for the owner and bug reports: learned orders, checks, mismatches, fallback.

### 5.6 Settings

| Candidate | Verdict |
|---|---|
| On/off for learning the order | **No.** It costs nothing visible, and off would only make things worse. An undocumented `DESKSWAP_TASKBAR_READER=off` environment variable for diagnosis is enough, like `DESKSWAP_SLIDE_ANIMATION`. |
| "Keep apps on both desktops in place" | **No.** It is the right default, and it falls out of the learned order. |
| Recommend or change Windows' taskbar settings | **No change** to Windows settings. Keep the existing advice to use *taskbar where window is open*. |
| Per-app "fixed slot" list (like Windhawk's Taskbar App Memory) | **Not now.** It is what pinning already does on the main taskbar, and on secondary taskbars the learned order covers it. |

### 5.7 Discoverability

There is nothing to find or turn on. Users drag buttons as they always have, and the order sticks. The one thing worth teaching is "pin it for a fixed slot on the main taskbar", in the help's Taskbar section. If the overview's help or the tray's About ever lists tips, add it there too.

### 5.8 Failure modes and fallbacks

| Failure | Detection | Fallback |
|---|---|---|
| UIA tree changed (no `Shell_TrayWnd` element, no `Appid:` buttons, buttons we can't place) | A read with visible windows yields no app buttons, 3 times in a row | Reader off for the session, one log line. The order is then PR #23's appearance order. |
| Explorer hung or slow | UIA timeout on the reader thread | That read is dropped; the next trigger tries again. The switch is never affected. |
| Explorer restarted | `TaskbarCreated` message (documented) | Find the taskbars again; don't learn the reshuffle. The next switch restores. |
| A read during Explorer's add animation or a switch | The rules in §5.3 | Retry, then skip. |
| An app's ID can't be read | No mapping | The executable the button starts, then elimination, else keep its current place. |
| Shared-app trick reaches a multi-process app | Different pids for the pair | The hide waits for the show (≤ 50 ms), or the button is re-appended as today. |
| A check finds a mismatch | Log line | None automatic; it is diagnostic. |

### 5.9 Performance and timing

| Where | Cost |
|---|---|
| Switch (key to switch applied) | **0 added.** The learned order is already in `TaskbarOrder`'s ranks; the shared-app rule is a sort over the switch's windows. |
| Show chain | Unchanged. A kept shared app's window goes first, and its show doesn't move any button. |
| Learning | One read of one taskbar, about 15–30 ms, on the reader thread, once per press on a taskbar. |
| Checking | One read about 700 ms after each switch's shows complete. Optional: run it only while the log level is verbose, if it ever shows up in profiles. |
| Idle | 0: a WinEvent hook on two events of Explorer's process, no UIA event subscriptions (they would make Explorer marshal events to us), no polling. |
| Memory | UIAutomationCore loaded in Deskswap's process (a few MB). |

### 5.10 On-screen test checklist

Two monitors, combine always, mode 2, unless a line says otherwise. "Away and back" means switch the monitor to another desktop and back with `Win+Ctrl+→/←`.

1. Main taskbar: drag two unpinned apps into a new order, away and back. They come back in the new order, after the pinned apps.
2. Main taskbar: drag an unpinned app between two pinned ones, away and back. It comes back after the pinned ones (documented limit). Pin it, repeat: it stays.
3. Secondary taskbar: drag buttons (including a pinned app with a window there, e.g. Chrome), away and back. The whole order comes back.
4. Chrome with windows on both desktops of the left monitor: switch back and forth 10 times. Chrome's button never animates out and in; the others come back in order.
5. As 4, but drag Chrome to the end on desktop 2 only. On desktop 1 it stays where it was; on desktop 2 it is last.
6. Open a new window on a desktop: it goes to the end. Drag it, away and back: it stays where dragged.
7. Swap the two monitors' desktops (`Win+Ctrl+N` to a desktop shown on the other monitor). Each desktop's buttons appear on the other taskbar in its learned order.
8. A window Deskswap never hides (pinned to all desktops, or an admin window) sits in the middle. Buttons coming back go after it (documented limit).
9. Show all windows, then pause and resume: buttons follow stacking order, then each desktop comes back in its order after away and back.
10. Exit, start Deskswap again, away and back: the taskbar's order at start is kept.
11. Restart Explorer: buttons reshuffle. Away and back on each monitor: the user's order returns. Log shows no "learned" line for the restart.
12. Telegram (an app whose ID can't be read): drag it, away and back. It comes back where dragged when it is the only unmatched app; check the log for the elimination.
13. *Combine never* on both taskbars: repeat 1 and 3 with two windows of one app.
14. *All taskbars* mode: a desktop's buttons keep their order among themselves.
15. Log: one "Taskbar order check: as expected" per switch, no mismatch during 1–14 except the documented limits.
16. Timing: the "Switch:" and "Shown in taskbar order:" lines show no change from before (median within noise).

The bench should cover what it can without a person: shared-app show-then-hide, the read cost, and learning from a synthetic drag on its own windows. Port the probe's `shared`, `read` and `drag` checks into `CaptureBench taskbar` with stage 1.

### 5.11 Stages

| Stage | What it adds | Cost |
|---|---|---|
| **1. Learn the user's order** (recommended first) | **Platform:** the taskbar reader (UIA COM client on an MTA thread, capture-end and foreground triggers, `TaskbarCreated`) and app-ID lookup. **Core:** `TaskbarOrder.Learn` and the button-to-window matching (elimination, title for uncombined). **App:** wiring and logs. Learning at startup. Order checks in the log. Bench checks. Design §9 rewritten. | About one PR, like #23. No switch cost. New dependency: UIAutomationCore, plus an undocumented tree shape, guarded by the fallback. **This is what fixes the owner's report: drags stick.** |
| **2. Keep shared apps in place** | The §5.4 rule in Core (`ShowSequence`/`PoolChanges` ordering), the early show in `ChangeApplier`. | Small. No added wait. Removes the taskbar animation for apps on both desktops. Needs stage 1's app IDs to know which windows share a button (process id alone is wrong for Chrome profiles). |
| **3. Remember across restarts** | The learned order saved in the layout snapshot (§5.3 of design), per desktop, by app identity (AUMID, else exe path), never by HWND. Restores the order after a Deskswap restart or a reboot, with auto-remember. | Small, plus a schema version bump. Only worth it once auto-remember (M4) exists. |
| **4. Maybe later** | Re-showing Deskswap's own "pinned to all desktops" windows in sequence under the slide's cover, so they can sit in the middle of a learned order. | A hide and show of windows that aren't switching, and a flash without the slide. Probably not worth it. |
| **Not planned** | Cloaking (undocumented COM, and it shows every desktop's buttons), `DeleteTab`/`AddTab` re-sorting (measured unreliable and jumpy), fake shell-hook messages, injection, a replacement taskbar. | — |

# Per-desktop icons: plan

Status: plan (2026-12-15), a feature after the core (design §14), after workspaces and next to per-desktop wallpaper.
Nothing is built until the spike (§6) says it can be done well. The behavior rules of [design.md](design.md) apply,
above all §8: never lose a window, and here also never lose a file.

## 1. The idea

Each desktop has its own desktop icons. Desktop 1 shows your usual icons; desktop 2 can hold only the project files
for what you do there; desktop 3 can be clean.

What the user sees:

- **Off by default.** Settings → General: "Each desktop has its own icons".
- **Desktop 1 keeps your Desktop folder.** Turning the feature on changes nothing you already have. Every other
  desktop starts empty, with its own folder (for example `%USERPROFILE%\Desktops\Desktop 2`).
- **Dropping a file on a desktop puts it in that desktop's folder.** It shows only there.
- **It survives a restart.** The icons are ordinary files in ordinary folders: after a reboot each desktop shows its
  own again.
- **The icons follow the desktop on the main monitor.** Windows draws one layer of icons across all monitors, while
  Deskswap shows a different desktop on each. So the icons change when the main monitor changes desktop (by
  switching, swapping or the overview), and not when another monitor does.
- **Some icons are on every desktop:** Recycle Bin, This PC, and shortcuts installed for all users (the Public
  Desktop folder). Windows owns those; they can't be split.
- **Removing a desktop never deletes a file.** Its items move to desktop 1's folder, as its windows merge into
  another desktop (design §3.2). A name already taken gets " (2)".
- **Turning the feature off** points Windows back at your own Desktop folder and offers to move the other desktops'
  items onto it. Declined, they stay in their folders, which remain ordinary folders.

## 2. Prior art

- **macOS** shows the same icons on every Space: the desktop is one folder, `~/Desktop`. Users ask for per-Space
  icons, and attempts to hide icons on one Space don't work. What macOS does give each Space is its own wallpaper.
- **Dexpot** (Windows) has "Customize desktop icons" with "a separate folder for each desktop": it changes the
  Desktop folder when the desktop changes. This plan does the same.
- **Stardock Fences** has "desktop pages": pages of icons you swipe between, not tied to Windows' virtual desktops.
  Users linked the two with AutoHotkey, for two desktops only.
- **Windows** itself can't: Microsoft's forums have years of requests, answered with third-party tools.

## 3. How it works

- **The switch.** After a switch puts a new desktop on the main monitor, Deskswap points the Desktop known folder at
  that desktop's folder with `SHSetKnownFolderPath(FOLDERID_Desktop)` (documented), and Windows redraws the icons.
  This runs **after** the window switch, never before it: switching keeps its 50 ms target (design §12) and the icons follow
  a moment later. A quick run of switches changes the folder once, to the last desktop.
- **Icon positions.** Windows remembers where icons sit per screen layout, not per folder, so a new folder would
  scramble them. Before a change Deskswap saves the positions of the icons it is leaving, and after it puts the new
  desktop's icons back where they were, through the desktop's documented shell view (`IFolderView`:
  `GetItemPosition`, `SelectAndPositionItems`). New icons go where Windows puts them.
- **Storage.** Each desktop's folder path and icon positions are saved with the layout (`layout.json`), by the
  desktop's stable id, so renaming or reordering desktops doesn't mix them up.
- **The overview** shows the real desktop at the end of a zoom (overview-ux.md §9). With this feature it shows the
  icons of the desktop being zoomed into once Windows has redrawn them; the cards don't draw icons.

## 4. Safety

Windows must never be left pointing at another desktop's folder while Deskswap isn't running. Otherwise apps save to
that folder and the user's usual icons seem gone.

- **The original path is recorded** in the journal (design §8) before the first change, the same place that records
  hidden windows.
- **Every exit puts it back:** a normal exit; sign-out and shutdown (design §8 item 5); a crash, through the watchdog; and
  startup recovery, if both died together.
- **The folders are never deleted** by Deskswap, not even empty ones, and a file is only ever moved, never
  overwritten.
- **If the change fails** (the folder is gone, access denied, a policy blocks it), the icons stay as they are, the
  switch is unaffected, and the tray says why once.

## 5. Limits, said in Settings

- **"Save to Desktop" follows the main monitor.** An app that saves to the Desktop folder saves into the folder of
  the desktop the main monitor shows at that moment.
- **OneDrive.** If OneDrive backs up the Desktop folder (Known Folder Move), changing it fights OneDrive, and some
  organizations block it by policy. Deskswap detects this and either keeps the backup working or doesn't offer the
  feature, saying why. The spike decides which.
- **Tools that manage desktop icons themselves** (Fences and the like) may not expect the folder to change. Deskswap
  offers no support for running both.

## 6. Test first: the spike

Before any issue, a one-day spike on the owner's PC answers:

1. **Speed:** how long from the folder change to the new icons drawn, with 10 and with 100 icons. Does the desktop
   flash or show an empty frame?
2. **Positions:** do saved positions come back exactly, at 100% and 150% scale, on both monitors?
3. **OneDrive:** what happens with Known Folder Move on, and with its policy.
4. **Other effects:** Explorer windows open on the Desktop folder, open file dialogs, apps that watch the folder,
   and the Desktop's `desktop.ini`.

Go if a change draws in well under a second without a flash and positions come back. Otherwise ship the fallback
(§8).

## 7. Issues, if the spike says go

| # | Issue | Size |
|---|---|---|
| 1 | Spike: §6, with measurements, and the go/no-go | S |
| 2 | Core: each desktop's icon folder and positions in the pool and snapshot; merge rules on removal (unit tests) | S |
| 3 | Platform: change the Desktop folder; save and restore icon positions | M |
| 4 | Safety: the original path in the journal; restore on exit, sign-out, crash (watchdog) and startup | M |
| 5 | Settings toggle with the limits, the OneDrive check, turning it off with the offer to move items | M |
| 6 | Smoke test: switching, swap, overview, removing a desktop, a reboot, and a killed Deskswap | S |

## 8. The fallback: icons on one desktop only

If changing the folder is too slow or too risky, a smaller option: "Show desktop icons only on desktop 1". The icons
hide while the main monitor shows any other desktop, so the other desktops are clean. No folder changes and no file
moves. The catch: Windows has no documented way to turn desktop icons on and off instantly (the "Show desktop icons"
menu item), so this needs the spike too.

## 9. Where it fits

After workspaces, next to per-desktop wallpaper: both make each desktop look like its own, and they can ship together.

Sources:

- [Apple Community: Why can't I keep icons on a different desktop?](https://discussions.apple.com/thread/252365801)
- [Apple Community: Hiding folder icons on just one Space](https://discussions-cn-prz.apple.com/thread/255948488)
- [Apple: Work in multiple spaces on Mac](https://support.apple.com/guide/mac-help/mh14112/mac)
- [Microsoft Q&A: Dexpot's "Customize desktop icons"](https://learn.microsoft.com/en-us/answers/a/7990073)
- [Microsoft Tech Community: different desktop icons per virtual desktop](https://techcommunity.microsoft.com/discussions/windowsinsiderprogram/windows-11-different-desktop-icons-per-virtual-desktop/3778480)
- [Stardock: Fences desktop pages](https://stardock.atlassian.net/wiki/x/G4D3Vg)
- [Stardock forum: multi-desktop, unique apps per page](https://forums.stardock.com/484733/multi-desktop-unique-apps-per-page)
- [`SHSetKnownFolderPath`](https://learn.microsoft.com/windows/win32/api/shlobj_core/nf-shlobj_core-shsetknownfolderpath)
- [`IFolderView::SelectAndPositionItems`](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifolderview-selectandpositionitems)

# Workspaces: concept

Status: concept (2026-12-14), the first feature after the core (design §14, M6). Nothing here is decided until it is
planned. The behavior rules of [design.md](design.md) apply.

## 1. The idea

A **workspace** is a saved set of apps, each with its place on screen. Running it opens them together on a desktop,
laid out as saved.

- **A programmer's "Dev":** VS Code with a project folder on the left two thirds, Chrome with the Work profile and the
  project's pages on the right third, Terminal below it.
- **A designer's "Design":** Photoshop maximized, Illustrator, and a reference folder in Explorer.
- **"Mail and chat":** Outlook and Teams side by side, on a desktop of their own.

It answers a different question than restore (M4):

| | Restore (M4, core) | Workspaces (feature) |
|---|---|---|
| Question | "Put back what I had" | "Start the setup I designed" |
| Opens apps | Never: it places the windows apps reopen | Yes: that is the point |
| When | Automatically, after a restart | When you run it |
| Defined by | What was on screen | You, once |

## 2. What a workspace holds

- **Name**, and optionally a shortcut.
- **Where it opens:** a new desktop on the monitor under the cursor (the default), or a chosen desktop.
- **Its apps.** For each:
  - **What to launch:** an exe or a Store app (by its AppUserModelID), with arguments: VS Code with a folder, Chrome with
    a profile (`--profile-directory`) and URLs, Photoshop with a file.
  - **Where its window goes:** a rectangle as fractions of the monitor's work area (so it fits any monitor, resolution
    and DPI), or maximized.
  - **If it is already running:** use its existing window (move it here) or open a new one. Apps that allow one window
    only (Spotify, Photoshop) can only use the existing one.

## 3. Making one

- **"Save this desktop as a workspace"** (from the overview's desktop card, or the tray): Deskswap records the apps on
  the desktop and where each window is. Arranging windows once is easier than typing coordinates.
- **Then edit it** in Settings → Workspaces: remove apps, add arguments (the folder, the URLs), choose where it opens.
- What Deskswap can't see, it asks for: the folder VS Code had open, or Chrome's tabs, aren't readable from outside the
  app, so the saved workspace starts each app plainly until arguments are added.

## 4. Running one

- From the tray (a Workspaces submenu), its shortcut, the overview's "+" (add a desktop, or a workspace's), or the
  command line (`Deskswap.exe --workspace "Dev"`), which also makes a Start menu or taskbar shortcut possible.
- **Already open** (the desktop it opened last time is still there with its windows): switch to it instead of opening a
  second copy.
- Deskswap adds a desktop (or switches to the chosen one), launches each app, and puts each window in place as it
  appears: the same matching and placement as restore (m4-plan.md §2.1), told in advance which app to expect.
- The indicator says "Opening Dev…" while apps start, and the log says which windows arrived and which didn't.

## 5. The hard parts

- **Finding the right window.** Apps show splash screens (Photoshop), sign-in windows, or restore their own last
  session too (Chrome may reopen yesterday's windows besides the URLs asked for). A workspace waits for a while for each
  app's main window (about 30 s, longer for known slow starters), and leaves extra windows where they open.
- **Single-instance apps.** Launching one that is already running just activates it; its window may be on another
  desktop. The workspace's choice (§2) decides whether it moves here.
- **Administrator apps.** Deskswap can't place their windows unless it runs as administrator itself (design §6.4).
- **Launching Store apps** goes through the documented `IApplicationActivationManager`, not the exe.
- **Never lose a window:** every window a workspace hides or moves follows design §8 like any other.

## 6. Out of scope for the first version

- Restoring each app's internal state (open files, tabs): only what can be passed as arguments.
- Closing a workspace's apps ("close this workspace").
- Workspaces spanning several monitors at once (each workspace is one desktop).

## 7. Prior art

- **[PowerToys Workspaces](https://learn.microsoft.com/windows/powertoys/workspaces)** (v0.84, 2024) captures a set of
  apps and their positions and launches them again, from its editor or a desktop shortcut; apps already running are
  repositioned rather than launched again. It doesn't work with desktops at all (Task View's switch every monitor at
  once anyway). Deskswap's version opens a workspace on **one monitor's desktop**, leaving the others as they are,
  which is Deskswap's whole point.
- **macOS** has no built-in equivalent; Stage Manager groups and third-party launchers come closest.

## 8. Questions for when it is planned

1. A new desktop each time, or a workspace "owns" a desktop (named after it) that it reuses?
2. Should "Save this desktop as a workspace" try to read app state it can (Explorer's folder, a document's path from its
   title), or keep to apps and places?
3. Should a workspace be able to include a rule-like "and new windows of these apps open here" while it is open?

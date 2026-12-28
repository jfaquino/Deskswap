namespace Deskswap.Core;

/// <summary>A taskbar button, as read from the taskbar.</summary>
/// <param name="AppId">
/// The app it stands for: an AppUserModelID, or an executable's full path for apps without one. Compared ignoring case.
/// </param>
/// <param name="Name">The button's name: the app's name, or the window's title when buttons aren't combined.</param>
/// <param name="Target">
/// The executable the app's Start menu entry starts, as a full path; <see langword="null"/> if unknown. It tells which
/// app an AppUserModelID stands for when the app's windows don't.
/// </param>
public readonly record struct TaskbarButton(string AppId, string Name, string? Target = null);

/// <summary>A window that may have a button on a taskbar.</summary>
/// <param name="Id">The window.</param>
/// <param name="AppId">The app it belongs to, as its button shows it; <see langword="null"/> if unknown.</param>
/// <param name="Title">The window's title.</param>
public readonly record struct TaskbarWindow(WindowId Id, string? AppId, string Title);

/// <summary>Which window each button of a taskbar stands for (<see cref="TaskbarButtons.Arrange"/>).</summary>
/// <param name="LeftToRight">The windows with a button, in the buttons' order.</param>
/// <param name="WithoutButton">The windows no button was found for: they keep their places.</param>
/// <param name="ByTarget">The apps matched to the button that starts their executable (for the log).</param>
/// <param name="ByElimination">The app matched to the one button left over, if any (for the log).</param>
public sealed record TaskbarArrangement(
    IReadOnlyList<WindowId> LeftToRight, IReadOnlyList<WindowId> WithoutButton, IReadOnlyList<string> ByTarget, string? ByElimination);

/// <summary>Matches a taskbar's buttons to the windows they stand for (design §9).</summary>
public static class TaskbarButtons
{
    /// <summary>
    /// Leaves out Deskswap's own buttons (the overview's, the settings window's). They stand for no window on a desktop,
    /// and left in, one could be taken for an app whose ID can't be read.
    /// </summary>
    /// <param name="leftToRight">The taskbar's buttons, first first.</param>
    /// <returns>The other apps' buttons, in the same order.</returns>
    public static IReadOnlyList<TaskbarButton> WithoutOwn(IReadOnlyList<TaskbarButton> leftToRight)
    {
        ArgumentNullException.ThrowIfNull(leftToRight);
        return [.. leftToRight.Where(b => !OverviewButton.OwnAppIds.Contains(b.AppId, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// Puts windows in the order of their taskbar's buttons. Each button stands for the windows of its app; a combined
    /// button for all of them, in the order given. When an app has several buttons (not combined), a button whose name is
    /// the title of exactly one of the app's windows stands for that window, and the others take the app's windows in
    /// the order given. Some apps set an ID no API can read (design §9). Such an app is matched to the button that starts
    /// its executable; else, when it is the only app left without a match, to the only button left that isn't known to
    /// be another app's. In doubt, nothing is matched.
    /// </summary>
    /// <param name="leftToRight">The taskbar's buttons, first first.</param>
    /// <param name="windows">The windows that may have a button there, in Deskswap's current order.</param>
    /// <param name="hiddenApps">
    /// Apps of windows Deskswap hid. Windows keeps a button for some hidden windows (Store apps' frames); such a button,
    /// when no window here matches it, is left out rather than taken for an app whose ID can't be read.
    /// </param>
    /// <returns>The windows in their buttons' order, and those without a button.</returns>
    public static TaskbarArrangement Arrange(IReadOnlyList<TaskbarButton> leftToRight, IReadOnlyList<TaskbarWindow> windows, IEnumerable<string>? hiddenApps = null)
    {
        ArgumentNullException.ThrowIfNull(leftToRight);
        ArgumentNullException.ThrowIfNull(windows);

        var byApp = new Dictionary<string, List<TaskbarWindow>>(StringComparer.OrdinalIgnoreCase);
        var withoutApp = new List<WindowId>();
        foreach (var window in windows.DistinctBy(w => w.Id))
        {
            if (window.AppId is null)
            {
                withoutApp.Add(window.Id);
            }
            else if (byApp.TryGetValue(window.AppId, out var list))
            {
                list.Add(window);
            }
            else
            {
                byApp[window.AppId] = [window];
            }
        }

        var hidden = new HashSet<string>(hiddenApps ?? [], StringComparer.OrdinalIgnoreCase);
        leftToRight = [.. leftToRight.Where(b => byApp.ContainsKey(b.AppId) || !hidden.Contains(b.AppId))];

        // Some apps' IDs can't be read. The executable a button starts tells which app it is; what is left is matched by
        // elimination, among the buttons not known to be another app's (idle pins are buttons without a window).
        var leftOverButtons = leftToRight.Where(b => !byApp.ContainsKey(b.AppId)).DistinctBy(b => b.AppId, StringComparer.OrdinalIgnoreCase).ToList();
        var leftOverApps = byApp.Keys.Where(id => !leftToRight.Any(b => string.Equals(b.AppId, id, StringComparison.OrdinalIgnoreCase))).ToList();
        var buttonApp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byTarget = new List<string>();
        MatchByTarget(IsSamePath);
        MatchByTarget(IsVersionOf);

        string? byElimination = null;
        if (leftOverApps.Count == 1 && leftOverButtons.Where(b => CouldBe(b, leftOverApps[0])).ToList() is [var only])
        {
            byElimination = buttonApp[only.AppId] = leftOverApps[0];
        }

        // Only pairs that fit no other way: two buttons may start the same executable (Java apps, browser profiles).
        void MatchByTarget(Func<string, string, bool> fits)
        {
            var pairs = leftOverButtons.Where(b => b.Target is not null)
                .SelectMany(b => leftOverApps.Where(app => fits(b.Target!, app)).Select(app => (Button: b, App: app))).ToList();
            foreach (var (button, app) in pairs.Where(p => pairs.Count(q => q.Button == p.Button || q.App == p.App) == 1))
            {
                buttonApp[button.AppId] = app;
                byTarget.Add(app);
                leftOverButtons.Remove(button);
                leftOverApps.Remove(app);
            }
        }

        var buttonsOf = leftToRight.GroupBy(b => buttonApp.GetValueOrDefault(b.AppId, b.AppId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var placed = new List<WindowId>();
        var done = new HashSet<WindowId>();
        var seenButtons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var button in leftToRight)
        {
            string app = buttonApp.GetValueOrDefault(button.AppId, button.AppId);
            if (!byApp.TryGetValue(app, out var appWindows))
            {
                continue;
            }

            int seen = seenButtons[app] = seenButtons.GetValueOrDefault(app) + 1;
            var remaining = appWindows.Where(w => !done.Contains(w.Id)).ToList();
            if (remaining.Count == 0)
            {
                continue;
            }

            if (seen == buttonsOf[app])
            {
                // The app's only button (combined), or its last: it stands for every window not placed yet.
                placed.AddRange(remaining.Select(w => w.Id));
                done.UnionWith(remaining.Select(w => w.Id));
                continue;
            }

            var named = remaining.Where(w => string.Equals(w.Title, button.Name, StringComparison.Ordinal)).ToList();
            var window = named.Count == 1 ? named[0] : remaining[0];
            placed.Add(window.Id);
            done.Add(window.Id);
        }

        var withoutButton = windows.Select(w => w.Id).Distinct().Where(w => !done.Contains(w)).ToList();
        return new TaskbarArrangement(placed, withoutButton, byTarget, byElimination);
    }

    private static bool IsSamePath(string target, string app) => string.Equals(target, app, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether an app is its launcher's namesake in a folder below it (<c>Discord\app-1.0\Discord.exe</c>).</summary>
    private static bool IsVersionOf(string target, string app) =>
        IsBelowFolderOf(target, app) && string.Equals(FileName(target), FileName(app), StringComparison.OrdinalIgnoreCase);

    private static bool IsBelowFolderOf(string target, string app) =>
        app.StartsWith(target[..(target.LastIndexOf('\\') + 1)], StringComparison.OrdinalIgnoreCase);

    private static string FileName(string path) => path[(path.LastIndexOf('\\') + 1)..];

    /// <summary>
    /// Whether a button without a match may be the button of an app without one: not if it is known to be another app's.
    /// </summary>
    private static bool CouldBe(TaskbarButton button, string app)
    {
        if (button.Target is { } target)
        {
            return IsBelowFolderOf(target, app); // The launcher may start another executable next to it or below it.
        }

        if (button.AppId.Contains('!', StringComparison.Ordinal))
        {
            // A Store app's ID can be read, except its frame's until it has found the app it hosts.
            return string.Equals(FileName(app), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
        }

        return !button.AppId.Contains(":\\", StringComparison.Ordinal); // An app without an ID is named by its path, which would have matched.
    }
}

namespace Deskswap.Core;

/// <summary>A taskbar button, as read from the taskbar.</summary>
/// <param name="AppId">
/// The app it stands for: an AppUserModelID, or an executable's full path for apps without one. Compared ignoring case.
/// </param>
/// <param name="Name">The button's name: the app's name, or the window's title when buttons aren't combined.</param>
public readonly record struct TaskbarButton(string AppId, string Name);

/// <summary>A window that may have a button on a taskbar.</summary>
/// <param name="Id">The window.</param>
/// <param name="AppId">The app it belongs to, as its button shows it; <see langword="null"/> if unknown.</param>
/// <param name="Title">The window's title.</param>
public readonly record struct TaskbarWindow(WindowId Id, string? AppId, string Title);

/// <summary>Which window each button of a taskbar stands for (<see cref="TaskbarButtons.Arrange"/>).</summary>
/// <param name="LeftToRight">The windows with a button, in the buttons' order.</param>
/// <param name="WithoutButton">The windows no button was found for: they keep their places.</param>
/// <param name="ByElimination">The app matched to the one button left over, if any (for the log).</param>
public sealed record TaskbarArrangement(IReadOnlyList<WindowId> LeftToRight, IReadOnlyList<WindowId> WithoutButton, string? ByElimination);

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
    /// the order given. When exactly one button and one app are left without a match, they are matched to each other:
    /// some apps set an ID no API can read (design §9).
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

        // Some apps' IDs can't be read: one button and one app left over belong together.
        var leftOverButtons = leftToRight.Select(b => b.AppId).Where(id => !byApp.ContainsKey(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var leftOverApps = byApp.Keys.Where(id => !leftToRight.Any(b => string.Equals(b.AppId, id, StringComparison.OrdinalIgnoreCase))).ToList();
        string? byElimination = null;
        var buttonApp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (leftOverButtons.Count == 1 && leftOverApps.Count == 1)
        {
            buttonApp[leftOverButtons[0]] = leftOverApps[0];
            byElimination = leftOverApps[0];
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
        return new TaskbarArrangement(placed, withoutButton, byElimination);
    }
}

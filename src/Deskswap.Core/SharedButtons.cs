namespace Deskswap.Core;

/// <summary>
/// Keeps in place the taskbar button of an app that has windows on both desktops of a switch (design §9). Windows
/// takes an app's button off only when its last window there is hidden, and puts it back at the end. So when a window
/// of the app is shown before the app's outgoing windows are hidden, its button never leaves, and stays where it is.
/// </summary>
public static class SharedButtons
{
    /// <summary>
    /// Chooses the windows to show before a switch's hides, on one taskbar: one incoming window per app to keep in place.
    /// An app is kept when it has windows among those leaving and those coming, and where its button is now agrees with
    /// the order the incoming desktop had: buttons that stay can't move, and buttons that come back go after them. So,
    /// walking the incoming desktop's apps from the left, apps are kept as long as each is shared and comes after the
    /// last one kept in today's order; the first app that must come back, or comes too early, ends the walk.
    /// </summary>
    /// <param name="visibleNow">The windows visible on the taskbar now, in their buttons' order, with their apps.</param>
    /// <param name="leaving">The windows the switch hides there.</param>
    /// <param name="comingInOrder">The windows the switch shows there, in their buttons' order, with their apps.</param>
    /// <returns>The incoming windows to show first, in the order to show them.</returns>
    public static IReadOnlyList<WindowId> ShowFirst(
        IReadOnlyList<TaskbarWindow> visibleNow, IReadOnlySet<WindowId> leaving, IReadOnlyList<TaskbarWindow> comingInOrder)
    {
        ArgumentNullException.ThrowIfNull(visibleNow);
        ArgumentNullException.ThrowIfNull(leaving);
        ArgumentNullException.ThrowIfNull(comingInOrder);

        var comparer = StringComparer.OrdinalIgnoreCase;
        var staying = visibleNow.Where(w => !leaving.Contains(w.Id) && w.AppId is not null).Select(w => w.AppId!).ToHashSet(comparer);
        var outgoing = visibleNow.Where(w => leaving.Contains(w.Id) && w.AppId is not null).GroupBy(w => w.AppId!, comparer)
            .ToDictionary(g => g.Key, g => g.ToList(), comparer);

        // An app's hide and show must reach the same app in the order they are posted: one process only.
        var firstOf = new Dictionary<string, WindowId>(comparer);
        foreach (var window in comingInOrder)
        {
            if (window.AppId is { } app && !staying.Contains(app) && !firstOf.ContainsKey(app)
                && outgoing.TryGetValue(app, out var leavingWindows) && leavingWindows.All(o => o.Id.ProcessId == window.Id.ProcessId))
            {
                firstOf[app] = window.Id;
            }
        }

        var today = visibleNow.Where(w => w.AppId is not null && firstOf.ContainsKey(w.AppId)).Select(w => w.AppId!).Distinct(comparer).ToList();
        var result = new List<WindowId>();
        int next = 0;
        foreach (string? app in comingInOrder.Select(w => w.AppId).Distinct(comparer))
        {
            if (app is not null && staying.Contains(app))
            {
                continue; // Its button stays wherever it is, whatever Deskswap does.
            }

            int at = app is null || !firstOf.ContainsKey(app) ? -1 : today.FindIndex(next, a => comparer.Equals(a, app));
            if (at < 0)
            {
                break; // It comes back at the end, so no button after it can stay.
            }

            result.Add(firstOf[app!]);
            next = at + 1;
        }

        return result;
    }
}

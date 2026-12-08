using Deskswap.Core;
using Deskswap.Platform;

namespace Deskswap.Ui.Indicator;

/// <summary>
/// Shows desktop indicators (overview-ux.md §6, design §6.2): one reusable pill window per monitor, so showing many
/// indicators never adds windows or memory. The windows belong to Deskswap's process, so they are never managed as
/// desktop windows. Use from the UI thread only.
/// </summary>
public sealed class IndicatorHost : IDisposable
{
    private readonly Dictionary<MonitorId, IndicatorPill> _pills = [];

    /// <summary>Gets a value indicating whether an indicator is on screen (including while it fades out).</summary>
    public bool AnyVisible => _pills.Values.Any(p => p.IsVisible);

    /// <summary>Shows an indicator on a monitor; one already there is replaced at once, never queued.</summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="content">What to show.</param>
    public void Show(DisplayMonitor monitor, IndicatorContent content)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(content);
        if (!_pills.TryGetValue(monitor.Id, out var pill))
        {
            pill = new IndicatorPill();
            _pills[monitor.Id] = pill;
        }

        // Read each time: light/dark, the accent and high contrast can change while Deskswap runs.
        pill.Present(monitor, content, Theme.Current());
    }

    /// <summary>Hides every indicator now, e.g. when the overview opens.</summary>
    /// <returns><see langword="true"/> if one was on screen.</returns>
    public bool HideAll()
    {
        bool any = false;
        foreach (var pill in _pills.Values.Where(p => p.IsVisible))
        {
            pill.HideNow();
            any = true;
        }

        return any;
    }

    /// <summary>Puts the indicators on screen back on top of every other topmost window, e.g. above a slide.</summary>
    public void BringToTop()
    {
        foreach (var pill in _pills.Values.Where(p => p.IsVisible))
        {
            WindowStyling.BringToTop(pill.Handle);
        }
    }

    /// <summary>
    /// Leaves the indicators on screen out of screen captures, or lets captures see them again. Used only around
    /// Deskswap's own snapshots, so screenshots and recordings show indicators as usual (overview-ux.md §9).
    /// </summary>
    /// <param name="hidden">Whether captures should leave them out.</param>
    /// <returns><see langword="true"/> if one was on screen.</returns>
    public bool SetHiddenFromCapture(bool hidden)
    {
        bool any = false;
        foreach (var pill in _pills.Values.Where(p => p.IsVisible))
        {
            WindowStyling.SetHiddenFromCapture(pill.Handle, hidden);
            any = true;
        }

        return any;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var pill in _pills.Values)
        {
            pill.Close();
        }

        _pills.Clear();
    }
}

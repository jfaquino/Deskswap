using Deskswap.App.Resources;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Indicator;

namespace Deskswap.App;

/// <summary>
/// Turns pool <see cref="Indicator"/>s into on-screen pills (design §6.2): localized text plus the row of desktop
/// dots. The pills themselves, one reusable window per monitor, live in <see cref="IndicatorHost"/>.
/// </summary>
internal sealed class IndicatorPresenter : IDisposable
{
    private readonly IndicatorHost _host = new();

    /// <summary>Gets a value indicating whether an indicator is on screen.</summary>
    public bool AnyVisible => _host.AnyVisible;

    /// <summary>Shows indicators on their monitors.</summary>
    /// <param name="indicators">The indicators from the last operation.</param>
    /// <param name="layout">The current monitor layout.</param>
    /// <param name="desktops">The pool's desktops after the operation, for the row of dots.</param>
    public void Show(IEnumerable<Indicator> indicators, MonitorLayout layout, IReadOnlyList<DesktopInfo> desktops)
    {
        foreach (var indicator in indicators)
        {
            if (!layout.TryGet(indicator.Monitor, out var monitor))
            {
                continue;
            }

            var (title, subtitle) = Describe(indicator);
            _host.Show(monitor, new IndicatorContent(title, subtitle, DesktopDots.For(desktops, indicator.Monitor), IndicatorContent.DefaultDuration));
        }
    }

    /// <summary>Shows a message on a monitor for long enough to read it (several lines are fine).</summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="title">The main line.</param>
    /// <param name="detail">The explanation.</param>
    /// <param name="durationMs">How long it stays.</param>
    public void ShowNotice(DisplayMonitor monitor, string title, string detail, int durationMs)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        _host.Show(monitor, new IndicatorContent(title, detail, [], TimeSpan.FromMilliseconds(durationMs), IsNotice: true));
    }

    /// <summary>Hides every indicator now, e.g. when the overview opens.</summary>
    /// <returns><see langword="true"/> if one was on screen.</returns>
    public bool HideAll() => _host.HideAll();

    /// <summary>Puts the indicators on screen back on top, e.g. above a slide that just covered a monitor.</summary>
    public void BringToTop() => _host.BringToTop();

    /// <summary>
    /// Leaves the indicators on screen out of screen captures, or lets captures see them again. Used only around
    /// Deskswap's own snapshots, so screenshots and recordings show indicators as usual.
    /// </summary>
    /// <param name="hidden">Whether captures should leave them out.</param>
    /// <returns><see langword="true"/> if one was on screen.</returns>
    public bool SetHiddenFromCapture(bool hidden) => _host.SetHiddenFromCapture(hidden);

    public void Dispose() => _host.Dispose();

    private static (string Title, string? Subtitle) Describe(Indicator indicator)
    {
        string desktop = indicator.Name ?? Strings.DesktopNumber(indicator.Number);
        return indicator.Kind switch
        {
            IndicatorKind.Added => (desktop, Strings.IndicatorAdded),
            IndicatorKind.Removed => (desktop, Strings.IndicatorRemoved),
            IndicatorKind.EdgeReached => (desktop, Strings.IndicatorEdge),
            IndicatorKind.NotAvailable => (Strings.IndicatorNotAvailable(indicator.Number), null),
            IndicatorKind.Pinned => (desktop, Strings.IndicatorPinned),
            IndicatorKind.Unpinned => (desktop, Strings.IndicatorUnpinned),
            IndicatorKind.WindowMoved => (desktop, Strings.IndicatorWindowMoved),
            IndicatorKind.NotAllowed when indicator.Reason == NotAllowedReason.MaximumDesktopsReached =>
                (desktop, Strings.IndicatorMaximumReached(DesktopPool.MaxDesktops)),
            IndicatorKind.NotAllowed => (desktop, Strings.IndicatorMinimumReached),
            _ => (desktop, null),
        };
    }
}

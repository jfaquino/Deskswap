using Deskswap.Core;

namespace Deskswap.Ui.Indicator;

/// <summary>What one indicator pill shows (overview-ux.md §6, design §6.2).</summary>
/// <param name="Title">The main line: the desktop's name or "Desktop N", or a notice's title.</param>
/// <param name="Subtitle">An optional second line; may span several lines for a notice.</param>
/// <param name="Dots">One dot per desktop, from <see cref="DesktopDots.For"/>; empty for a notice.</param>
/// <param name="Duration">How long it stays fully shown before fading out.</param>
/// <param name="IsNotice">
/// A message meant to be read (several lines, longer duration): a wider pill with smaller corners and wrapped text.
/// </param>
public sealed record IndicatorContent(
    string Title,
    string? Subtitle,
    IReadOnlyList<DesktopDot> Dots,
    TimeSpan Duration,
    bool IsNotice = false)
{
    /// <summary>Gets how long an indicator stays by default (about a second, design §6.2).</summary>
    public static TimeSpan DefaultDuration { get; } = TimeSpan.FromMilliseconds(1100);
}

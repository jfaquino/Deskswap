using Deskswap.Core.Input;

namespace Deskswap.Core;

/// <summary>
/// What the overview shows for a minimized window. Windows keeps no picture of most minimized windows, so showing
/// their content means Deskswap keeps one itself.
/// </summary>
public enum MinimizedWindowPreview
{
    /// <summary>
    /// The window's last content: Deskswap keeps a recent picture of the window in use (taken from the screen every
    /// few seconds, card-sized, in memory only), so it is there when the window gets minimized.
    /// </summary>
    LastContent,

    /// <summary>The app's icon. Deskswap takes no pictures beyond those the overview and desktop cards need.</summary>
    AppIcon,
}

/// <summary>
/// The user's preferences (design §10, <c>settings.json</c>; m4-plan §2.3). The property initializers are the
/// defaults, which a missing or unreadable value in the file falls back to, one field at a time (<see cref="SettingsJson"/>).
/// </summary>
public sealed record DeskswapSettings
{
    /// <summary>The shortest restore period that can be set.</summary>
    public static readonly TimeSpan MinRestorePeriod = TimeSpan.FromSeconds(10);

    /// <summary>The longest restore period that can be set.</summary>
    public static readonly TimeSpan MaxRestorePeriod = TimeSpan.FromMinutes(30);

    /// <summary>Gets the settings Deskswap starts with when it has no file.</summary>
    public static DeskswapSettings Default { get; } = new();

    /// <summary>Gets what the overview shows for minimized windows.</summary>
    public MinimizedWindowPreview MinimizedWindows { get; init; } = MinimizedWindowPreview.LastContent;

    /// <summary>
    /// Gets a value indicating whether a monitor's content slides when it switches desktops from a shortcut
    /// (design §6.2). With Windows "Animation effects" off it is a short fade instead.
    /// </summary>
    public bool SlideAnimation { get; init; } = true;

    /// <summary>Gets a value indicating whether the taskbar has a button that opens the overview (design §6.5; off by default).</summary>
    public bool OverviewButton { get; init; }

    /// <summary>
    /// Gets a value indicating whether windows go back to their desktops after a restart (design §5.3; on by default,
    /// m4-plan Q1). Off, every reopened window lands on the desktop shown where it opens.
    /// </summary>
    public bool RestoreWindows { get; init; } = true;

    /// <summary>
    /// Gets how long after Deskswap starts new windows are matched to the saved layout (design §5.3), from
    /// <see cref="MinRestorePeriod"/> to <see cref="MaxRestorePeriod"/>.
    /// </summary>
    public TimeSpan RestorePeriod { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets how far the one-time offer to start with Windows got. Whether Deskswap does start with Windows isn't kept
    /// here: Windows' own registration is the truth (design §10).
    /// </summary>
    public StartupOffer StartWithWindowsOffer { get; init; } = StartupOffer.NotYet;

    /// <summary>Gets the shortcuts (design §6.1).</summary>
    public ShortcutBindings Shortcuts { get; init; } = ShortcutBindings.Defaults;
}

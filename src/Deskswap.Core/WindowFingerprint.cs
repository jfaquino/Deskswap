using System.Text.RegularExpressions;

namespace Deskswap.Core;

/// <summary>
/// What a window can be recognized by after a reboot, when its <see cref="WindowId"/> means nothing (design §5.3,
/// m4-plan §2.1): its app, executable, class and title, and where it was.
/// </summary>
/// <param name="AppId">
/// The app its taskbar button stands for: the window's AppUserModelID, else its Store app's, else the executable's path.
/// Tells Chrome profiles, installed web apps and Store apps apart. The matcher's primary key.
/// </param>
/// <param name="ExePath">The full path of its executable; the fallback when <paramref name="AppId"/> is a path too.</param>
/// <param name="WindowClass">Its class, without the parts that change with every process (<see cref="WindowClasses.Normalize"/>).</param>
/// <param name="Title">Its title when last read. Titles change all the time: a tie-breaker between an app's windows.</param>
/// <param name="Monitor">The monitor it was last seen on, if known.</param>
/// <param name="Placement">Where it was and how it was shown when last seen on screen, if known.</param>
public sealed record WindowFingerprint(
    string? AppId,
    string? ExePath,
    string? WindowClass,
    string? Title,
    MonitorId? Monitor = null,
    WindowPlacement? Placement = null);

/// <summary>Window class names as they survive a restart of their app (design §5.3).</summary>
public static partial class WindowClasses
{
    /// <summary>
    /// Removes the parts of a class name that change with every process of the same app:
    /// <list type="bullet">
    /// <item>WinForms (<c>WindowsForms10.Window.8.app.0.141b42a_r6_ad1</c>) keeps up to <c>.app</c>;</item>
    /// <item>WPF (<c>HwndWrapper[App.exe;;0f9cbe7e-…]</c>) loses its GUID;</item>
    /// <item>ATL (<c>ATL:00007FF6A1B2C3D0</c>) and MFC (<c>Afx:00400000:8:…</c>) lose the addresses in them;</item>
    /// <item>Qt (<c>Qt51518QWindowIcon</c>, Telegram's) loses its version, which an update of the app changes.</item>
    /// </list>
    /// Any other class is returned as it is.
    /// </summary>
    /// <param name="className">The class name as Windows reports it.</param>
    /// <returns>The normalized class name.</returns>
    public static string Normalize(string className)
    {
        ArgumentNullException.ThrowIfNull(className);
        if (WinForms().Match(className) is { Success: true } winForms)
        {
            return winForms.Groups[1].Value;
        }

        if (Wpf().Match(className) is { Success: true } wpf)
        {
            return wpf.Groups[1].Value + "]";
        }

        if (Qt().Match(className) is { Success: true } qt)
        {
            return "Qt" + qt.Groups[1].Value;
        }

        return Atl().IsMatch(className) ? "ATL:"
            : Mfc().IsMatch(className) ? "Afx:"
            : className;
    }

    /// <summary><c>WindowsForms10.&lt;class&gt;[.&lt;style&gt;].app.&lt;domain&gt;.&lt;hash&gt;_r&lt;n&gt;_ad&lt;n&gt;</c>.</summary>
    [GeneratedRegex(@"^(WindowsForms\d+\.[^.]+(?:\.[0-9A-Fa-f]+)?\.app)\..+$", RegexOptions.CultureInvariant)]
    private static partial Regex WinForms();

    /// <summary><c>HwndWrapper[&lt;app&gt;;&lt;thread&gt;;&lt;guid&gt;]</c>.</summary>
    [GeneratedRegex(@"^(HwndWrapper\[[^;\]]*;[^;\]]*;)[0-9A-Fa-f-]{32,36}\]$", RegexOptions.CultureInvariant)]
    private static partial Regex Wpf();

    /// <summary><c>ATL:&lt;address&gt;</c>.</summary>
    [GeneratedRegex(@"^ATL:[0-9A-Fa-f]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Atl();

    /// <summary><c>Afx:&lt;module&gt;:&lt;style&gt;:&lt;cursor&gt;:&lt;brush&gt;:&lt;icon&gt;</c>, all in hexadecimal.</summary>
    [GeneratedRegex(@"^Afx:[0-9A-Fa-f:]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Mfc();

    /// <summary><c>Qt&lt;version&gt;QWindow&lt;flags&gt;</c>.</summary>
    [GeneratedRegex(@"^Qt\d+(QWindow.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Qt();
}

/// <summary>
/// The boot and sign-in a snapshot was taken in (m4-plan §2.1.2). A snapshot from the same session means Deskswap
/// restarted and its windows are alive; from another one, the computer restarted or the user signed in again.
/// </summary>
/// <param name="BootTime">When Windows started, to the second (from the time since boot, so it may drift a little).</param>
/// <param name="SignInTime">When the user's Windows session signed in, if it could be read.</param>
public sealed record SessionStamp(DateTimeOffset BootTime, DateTimeOffset? SignInTime)
{
    /// <summary>
    /// Gets how far apart two readings of the same boot time may be. The time since boot is read against the clock,
    /// which a time sync or a change of time zone rules can move.
    /// </summary>
    public static TimeSpan BootTolerance { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets a value indicating whether a snapshot stamped <paramref name="other"/> was taken in this same boot and
    /// sign-in. When both sign-in times are known they decide; otherwise the boot times do.
    /// </summary>
    /// <param name="other">The other stamp; <see langword="null"/> (a schema 1 file) is never the same session.</param>
    /// <returns><see langword="true"/> for the same session.</returns>
    public bool IsSameSession(SessionStamp? other) =>
        other is not null
        && (SignInTime is { } mine && other.SignInTime is { } theirs
            ? (mine - theirs).Duration() < TimeSpan.FromSeconds(1)
            : (BootTime - other.BootTime).Duration() <= BootTolerance);
}

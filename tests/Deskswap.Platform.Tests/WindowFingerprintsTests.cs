using System.Diagnostics;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Deskswap.Platform.Tests;

/// <summary>
/// Design §5.3: what identifies a window after a reboot is read from the window itself. The windows here are the
/// test's own, off screen.
/// </summary>
public sealed class WindowFingerprintsTests : IDisposable
{
    private readonly List<HWND> _windows = [];

    [Fact]
    public void A_window_is_read_when_it_joins()
    {
        var window = Create("Fingerprint test");
        var fingerprints = new WindowFingerprints(new AppIds());

        fingerprints.Refresh([window]);

        var read = fingerprints.Get(window);
        Assert.NotNull(read);
        Assert.Equal("Fingerprint test", read.Title);
        Assert.Equal("Static", read.WindowClass);
        Assert.Equal(Environment.ProcessPath, read.ExePath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(read.ExePath, read.AppId); // No AppUserModelID of its own: the taskbar's app is the executable.
        Assert.Equal(1, fingerprints.LastReads);
    }

    [Fact]
    public void A_title_is_read_again_when_it_changes()
    {
        var window = Create("Before");
        var fingerprints = new WindowFingerprints(new AppIds());
        fingerprints.Refresh([window]);

        PInvoke.SetWindowText(new HWND((nint)window.Handle), "After");
        fingerprints.Refresh([window]);
        Assert.Equal("Before", fingerprints.Get(window)!.Title); // No event, no read.
        Assert.Equal(0, fingerprints.LastReads);

        fingerprints.NoteRenamed((nint)window.Handle);
        fingerprints.Refresh([window]);
        Assert.Equal("After", fingerprints.Get(window)!.Title);
        Assert.Equal(1, fingerprints.LastReads);
    }

    [Fact]
    public void A_window_that_left_the_pool_is_forgotten()
    {
        var window = Create("Leaving");
        var fingerprints = new WindowFingerprints(new AppIds());
        fingerprints.Refresh([window]);

        fingerprints.Refresh([]);

        Assert.Null(fingerprints.Get(window));
    }

    [Fact]
    public void An_ordinary_window_s_app_is_settled_at_once()
    {
        var window = Create("Settled");
        var appIds = new AppIds();

        Assert.NotNull(appIds.Of(window));
        Assert.True(appIds.IsSettled(window));
    }

    [Fact]
    public void The_session_has_a_boot_and_a_sign_in_before_now()
    {
        var session = WindowFingerprints.ReadSession();

        Assert.NotNull(session.SignInTime);
        Assert.True(session.BootTime <= DateTimeOffset.UtcNow);
        Assert.True(session.SignInTime <= DateTimeOffset.UtcNow);
        Assert.True(session.SignInTime >= session.BootTime - SessionStamp.BootTolerance);
        Assert.True(WindowFingerprints.ReadSession().IsSameSession(session));
    }

    [Fact]
    public void Reading_a_window_costs_well_under_a_millisecond()
    {
        var windows = Enumerable.Range(0, 20).Select(i => Create($"Cost {i}")).ToList();
        var fingerprints = new WindowFingerprints(new AppIds());
        fingerprints.Refresh([Create("Warm-up")]);

        long started = Stopwatch.GetTimestamp();
        fingerprints.Refresh(windows);
        double each = Stopwatch.GetElapsedTime(started).TotalMilliseconds / windows.Count;

        Assert.Equal(windows.Count, fingerprints.LastReads);
        Assert.True(each < 1, $"{each:0.000} ms per window");
    }

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            PInvoke.DestroyWindow(window);
        }
    }

    /// <summary>Creates a visible window off screen, with no taskbar button.</summary>
    private unsafe WindowId Create(string title)
    {
        var hwnd = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
            "STATIC",
            title,
            WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE,
            -20000,
            -20000,
            120,
            90,
            HWND.Null,
            null,
            null,
            null);
        Assert.False(hwnd.IsNull);
        _windows.Add(hwnd);
        Assert.True(WindowInspector.TryGetId((nint)hwnd.Value, out var id));
        return id;
    }
}

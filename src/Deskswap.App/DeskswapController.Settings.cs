using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Settings;

namespace Deskswap.App;

/// <summary>What the settings window's Desktops page shows and asks for (design §10).</summary>
internal sealed partial class DeskswapController : IDesktopActions
{
    /// <summary>Gets or sets what gives the settings window's handle, or 0 while it is closed.</summary>
    public Func<nint>? SettingsWindow { get; set; }

    /// <summary>
    /// Takes fresh pictures of the windows on screen for the settings window's miniatures. Call before that window opens,
    /// so it isn't in them; hidden desktops keep the pictures taken when they were hidden.
    /// </summary>
    public void PictureDesktopsForSettings()
    {
        if (IsPaused || _displaysSettling || _overview?.IsOnScreen == true)
        {
            return;
        }

        Guard(() =>
        {
            FinishSlides("the settings window");
            _wallpapers = Wallpapers.Read(_layout);
            bool hidIndicators = _indicators.SetHiddenFromCapture(true);
            try
            {
                ScreenCapture.WaitForCompositor(); // The tray menu that was just closed.
                foreach (var monitor in _layout.Monitors)
                {
                    if (ScreenCapture.Capture(monitor.Bounds, BackdropWidth) is { } picture)
                    {
                        RememberWindowImages(picture, monitor, WindowsShownOn(monitor.Id));
                    }
                }
            }
            finally
            {
                if (hidIndicators)
                {
                    _indicators.SetHiddenFromCapture(false);
                }
            }
        });
    }

    /// <summary>
    /// Tells whether the settings window is over a window. A picture cut from the screen would show it, so such a window
    /// keeps the picture it has.
    /// </summary>
    private bool IsUnderSettings(WindowId window, ScreenRect frame)
    {
        if (SettingsWindow?.Invoke() is not { } handle || handle == 0 || WindowInspector.IsMinimized(handle)
            || !WindowInspector.TryGetFrame(handle, out var settings, out _) || settings.Intersect(frame) is null)
        {
            return false;
        }

        var id = new WindowId(handle, 0, 0);
        return WindowOperations.TopMostFirst([window, id])[0] == id;
    }

    /// <inheritdoc/>
    DesktopsState IDesktopActions.Read()
    {
        var desktops = _pool.GetDesktops();
        return new DesktopsState(
            BuildMonitors(),
            [.. desktops.Select(BuildDesktop)],
            CanAdd: desktops.Count < DesktopPool.MaxDesktops,
            CanRemove: desktops.Count > _pool.Monitors.Count,
            IsPaused);
    }

    /// <inheritdoc/>
    /// <remarks>Without the focus a switch usually moves: the user is still in the settings window.</remarks>
    void IDesktopActions.Show(MonitorId monitor, DesktopId desktop) =>
        RunPoolOperation(() => _pool.GoTo(monitor, _pool.GetNumber(desktop)) with { Focus = null });

    /// <inheritdoc/>
    void IDesktopActions.Rename(DesktopId desktop, string? name) => RenameDesktop(desktop, name);

    /// <inheritdoc/>
    void IDesktopActions.Add() => AddDesktop(_layout.Primary.Id);

    /// <inheritdoc/>
    void IDesktopActions.Remove(DesktopId desktop)
    {
        // A desktop no monitor shows leaves its windows on the monitor that last showed it.
        var last = _pool.GetDesktops().FirstOrDefault(d => d.Id == desktop)?.LastMonitor;
        var target = last is { } id && _layout.TryGet(id, out _) ? id : _layout.Primary.Id;
        RunPoolOperation(() => _pool.RemoveDesktop(_pool.GetNumber(desktop), target) with { Focus = null });
    }

    /// <inheritdoc/>
    void IDesktopActions.Move(DesktopId desktop, int number) => MoveDesktop(desktop, number);
}

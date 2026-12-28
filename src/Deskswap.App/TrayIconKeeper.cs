using System.Reflection;
using Deskswap.Platform;

namespace Deskswap.App;

/// <summary>
/// Makes sure the tray icon got onto the taskbar. At sign-in Explorer may start later than Deskswap or be too busy to
/// answer. <see cref="NotifyIcon"/> adds its icon again when Windows announces a new taskbar, but it doesn't notice when
/// a taskbar that is already there didn't take the icon, which would leave Deskswap running without one.
/// </summary>
/// <param name="icon">The icon, visible.</param>
internal sealed class TrayIconKeeper(NotifyIcon icon)
{
    /// <summary>How many checks to make before giving up: 2 minutes of the 5 s sweep. Each may wait for a busy Explorer.</summary>
    private const int MaxChecks = 24;

    // NotifyIcon doesn't tell how its icon can be found, so these are read from its private fields.
    private static readonly FieldInfo? WindowField = typeof(NotifyIcon).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? IdField = typeof(NotifyIcon).GetField("_id", BindingFlags.Instance | BindingFlags.NonPublic);

    private int _checks;
    private bool _done;

    /// <summary>Adds the icon again if the taskbar doesn't have it. Does nothing once it was seen there. Call now and then.</summary>
    public void Check()
    {
        if (_done)
        {
            return;
        }

        if (WindowField?.GetValue(icon) is not NativeWindow window || IdField?.GetValue(icon) is not uint id)
        {
            _done = true;
            Log.Info("Tray icon: can't check that the taskbar has it (NotifyIcon changed).");
            return;
        }

        if (_checks++ == 0 && Elevation.IsElevated && !TrayIconCheck.AllowTaskbarCreated(window.Handle))
        {
            Log.Info("Tray icon: running as administrator, it won't come back if Explorer restarts.");
        }

        if (TrayIconCheck.IsInTaskbar(window.Handle, id))
        {
            _done = true;
            if (_checks > 1)
            {
                Log.Info($"Tray icon: on the taskbar at check {_checks}.");
            }

            return;
        }

        if (_checks == 1)
        {
            Log.Info("Tray icon: the taskbar doesn't have it yet; adding it again until it does.");
        }
        else if (_checks == MaxChecks)
        {
            _done = true;
            Log.Info("Tray icon: gave up; it is added when Explorer next starts.");
            return;
        }

        icon.Visible = false;
        icon.Visible = true;
    }
}

using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The settings window (design §10): one at a time, opened again it comes to the front. It belongs to Deskswap's
/// process, so it is never managed as a desktop window (design §7). The window is made when it opens and dropped when it
/// closes, so it costs nothing while it isn't used. Use from the UI thread only.
/// </summary>
public sealed class SettingsHost : IDisposable
{
    private readonly SettingsText _text;
    private readonly Func<DeskswapSettings> _current;
    private readonly Action<DeskswapSettings> _update;
    private readonly IDesktopActions _desktops;
    private readonly IStartWithWindows _startup;
    private readonly IShortcutKeys _keys;
    private readonly Action _openTaskbarSettings;
    private readonly BitmapSource? _icon;
    private SettingsWindow? _window;

    /// <summary>Initializes a new instance of the <see cref="SettingsHost"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="current">Reads the current settings.</param>
    /// <param name="update">Applies and saves changed settings; called on every change.</param>
    /// <param name="desktops">What the Desktops page shows and does.</param>
    /// <param name="startup">Turns starting with Windows on and off.</param>
    /// <param name="keys">Records shortcuts.</param>
    /// <param name="openTaskbarSettings">Opens Windows' taskbar settings.</param>
    /// <param name="icon">The window's icon (an <c>HICON</c>, copied), or 0.</param>
    public SettingsHost(
        SettingsText text,
        Func<DeskswapSettings> current,
        Action<DeskswapSettings> update,
        IDesktopActions desktops,
        IStartWithWindows startup,
        IShortcutKeys keys,
        Action openTaskbarSettings,
        nint icon)
    {
        _openTaskbarSettings = openTaskbarSettings ?? throw new ArgumentNullException(nameof(openTaskbarSettings));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _update = update ?? throw new ArgumentNullException(nameof(update));
        _desktops = desktops ?? throw new ArgumentNullException(nameof(desktops));
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        if (icon != 0)
        {
            _icon = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            _icon.Freeze();
        }
    }

    /// <summary>Raised with a line for the log saying how long the window took to open.</summary>
    public event EventHandler<string>? Measured;

    /// <summary>Raised when the window comes to the front.</summary>
    public event EventHandler? Activated;

    /// <summary>Gets a value indicating whether the window is open.</summary>
    public bool IsOpen => _window is not null;

    /// <summary>Gets the open window's handle, or 0.</summary>
    public nint Handle => _window is null ? 0 : new WindowInteropHelper(_window).Handle;

    /// <summary>Opens the window on the monitor under the mouse, or brings it to the front if it is open.</summary>
    /// <param name="notice">What went wrong with the settings file, shown on the pages with settings, or <see langword="null"/>.</param>
    public void Show(string? notice)
    {
        if (_window is not null)
        {
            _window.BringToFront();
            return;
        }

        long asked = Stopwatch.GetTimestamp();
        _window = new SettingsWindow(_text, _current, _update, _desktops, _startup, _keys, _openTaskbarSettings, notice, Theme.Current()) { Icon = _icon };
        _window.Closed += (_, _) => _window = null;
        _window.Activated += (_, _) => Activated?.Invoke(this, EventArgs.Empty);
        _window.ContentRendered += (_, _) => Measured?.Invoke(
            this,
            FormattableString.Invariant($"Settings window opened in {Stopwatch.GetElapsedTime(asked).TotalMilliseconds:0} ms."));
        _window.Open();
    }

    /// <summary>
    /// Shows where the desktops are now, if the window is open. Call after they changed; it is done once the UI thread is
    /// idle, so it never holds up a switch.
    /// </summary>
    public void RefreshDesktops() => _window?.RefreshDesktops();

    /// <inheritdoc/>
    public void Dispose() => _window?.Close();
}

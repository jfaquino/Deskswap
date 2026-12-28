using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Settings;

namespace Deskswap.App;

/// <summary>
/// Starting with Windows, as the settings window and the tray use it (design §10): the switch, and the one-time offer.
/// A registry that can't be read or written is logged and shows as what it is, or as off. Use from the UI thread only.
/// </summary>
internal sealed class StartupSwitch : IStartWithWindows
{
    private readonly RunKeyStartup _registration;
    private readonly SettingsStore _settings;

    /// <summary>Initializes a new instance of the <see cref="StartupSwitch"/> class.</summary>
    /// <param name="registration">How it is registered.</param>
    /// <param name="settings">Remembers the offer.</param>
    public StartupSwitch(RunKeyStartup registration, SettingsStore settings)
    {
        _registration = registration;
        _settings = settings;
    }

    /// <inheritdoc/>
    public StartupState Read()
    {
        try
        {
            return _registration.Read();
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error("Start with Windows: could not read it.", ex);
            return new StartupState(StartupStatus.Off);
        }
    }

    /// <inheritdoc/>
    public StartupState Switch(bool turnOn)
    {
        try
        {
            if (turnOn)
            {
                _registration.TurnOn();
            }
            else
            {
                _registration.TurnOff();
            }

            Log.Info($"Start with Windows: turned {(turnOn ? "on" : "off")}.");
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error($"Start with Windows: could not turn it {(turnOn ? "on" : "off")}.", ex);
        }

        return Read();
    }

    /// <inheritdoc/>
    public void OpenWindowsPage()
    {
        try
        {
            using var page = Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Error("Could not open Windows' Startup apps page.", ex);
        }
    }

    /// <inheritdoc/>
    public bool TakeOffer()
    {
        bool offer = StartWithWindows.ShouldOfferInSettings(_settings.Current.StartWithWindowsOffer, Read().Status);
        Remember(StartupOffer.Done); // Shown now, or not needed.
        return offer;
    }

    /// <summary>Tells whether the tray should offer it now, and remembers that it did.</summary>
    /// <param name="startedByWindows">Whether Windows started this instance at sign-in.</param>
    /// <returns><see langword="true"/> once.</returns>
    public bool TakeTrayOffer(bool startedByWindows)
    {
        var offer = _settings.Current.StartWithWindowsOffer;
        if (offer == StartupOffer.Done)
        {
            return false;
        }

        var status = Read().Status;
        if (status != StartupStatus.Off)
        {
            Remember(StartupOffer.Done); // They have found it already.
            return false;
        }

        if (!StartWithWindows.ShouldOfferInTray(offer, status, startedByWindows))
        {
            return false;
        }

        Remember(StartupOffer.InTray);
        return true;
    }

    /// <summary>
    /// Points the registration at this copy if the one it starts is gone, in the background: looking for a file on a
    /// network drive can take seconds.
    /// </summary>
    public void FixStalePath() => _ = Task.Run(() =>
    {
        try
        {
            if (_registration.FixStalePath() is { } old)
            {
                Log.Info($"Start with Windows: {old} is gone; this copy starts instead.");
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error("Start with Windows: could not check the path.", ex);
        }
    });

    private static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    private void Remember(StartupOffer offer) => _settings.Update(_settings.Current with { StartWithWindowsOffer = offer });
}

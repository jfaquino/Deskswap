using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Deskswap.Core;
using Deskswap.Platform;
using Deskswap.Ui.Settings;

namespace Deskswap.App;

/// <summary>
/// Starting with Windows, as the settings window and the tray use it (design §6.4, §10): the normal start and the one as
/// administrator, and the one-time offer. A registry that can't be read or written is logged and shows as what it is, or
/// as off. Use from the UI thread only; the work is done off it, because Task Scheduler and a gone network drive can be
/// slow, and Windows' question waits for the user.
/// </summary>
internal sealed class StartupSwitch : IStartWithWindows
{
    private readonly RunKeyStartup _normal;
    private readonly ScheduledTaskStartup _task;
    private readonly StartupChoices _choices;
    private readonly SettingsStore _settings;
    private readonly Lock _changing = new(); // One change at a time.

    /// <summary>Initializes a new instance of the <see cref="StartupSwitch"/> class.</summary>
    /// <param name="normal">The normal start.</param>
    /// <param name="task">The start as administrator.</param>
    /// <param name="settings">Remembers the offer.</param>
    public StartupSwitch(RunKeyStartup normal, ScheduledTaskStartup task, SettingsStore settings)
    {
        _normal = normal;
        _task = task;
        _choices = new StartupChoices(normal, task);
        _settings = settings;
    }

    /// <inheritdoc/>
    public StartupView? Last { get; private set; }

    /// <inheritdoc/>
    public async Task<StartupView> ReadAsync() => Last = await Task.Run(() => Read(StartupTaskChange.Done));

    /// <inheritdoc/>
    public Task<StartupView> SwitchAsync(bool turnOn) => ChangeAsync("Start with Windows", turnOn, _choices.Switch);

    /// <inheritdoc/>
    public Task<StartupView> SwitchTaskAsync(bool turnOn) => ChangeAsync("Start as administrator", turnOn, _choices.SwitchTask);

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
        if (Last is not { } view)
        {
            return false; // Not read yet, just after starting: next time.
        }

        bool offer = StartWithWindows.ShouldOfferInSettings(_settings.Current.StartWithWindowsOffer, view.Any.Status);
        Remember(StartupOffer.Done); // Shown now, or not needed.
        return offer;
    }

    /// <summary>
    /// Tells whether the tray should offer it now, and remembers that it did. Call after <see cref="CheckAsync"/>.
    /// </summary>
    /// <param name="startedByWindows">Whether Windows started this instance at sign-in.</param>
    /// <returns><see langword="true"/> once.</returns>
    public bool TakeTrayOffer(bool startedByWindows)
    {
        var offer = _settings.Current.StartWithWindowsOffer;
        if (offer == StartupOffer.Done || Last is not { } view)
        {
            return false;
        }

        var status = view.Any.Status;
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
    /// Puts right what it can at startup: points the normal start at this copy if the one it starts is gone, and removes
    /// it if the task is on too. The task itself needs an administrator to change, so it is only logged.
    /// </summary>
    /// <returns>What is registered then.</returns>
    public async Task<StartupView> CheckAsync() => Last = await Task.Run(() =>
    {
        lock (_changing)
        {
            return Check();
        }
    });

    private StartupView Check()
    {
        try
        {
            if (_normal.FixStalePath() is { } old)
            {
                Log.Info($"Start with Windows: {old} is gone; this copy starts instead.");
            }

            if (_choices.RemoveDouble())
            {
                Log.Info("Start with Windows: the scheduled task is on too; removed the normal start.");
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error("Start with Windows: could not check it.", ex);
        }

        var view = Read(StartupTaskChange.Done);
        if (view.Task.Status != StartupTaskStatus.Off)
        {
            Log.Info($"Start as administrator: {Describe(view.Task)}.");
        }

        return view;
    }

    private async Task<StartupView> ChangeAsync(string name, bool turnOn, Func<bool, StartupTaskChange> change) => Last = await Task.Run(() =>
    {
        lock (_changing)
        {
            return Change(name, turnOn, change);
        }
    });

    private StartupView Change(string name, bool turnOn, Func<bool, StartupTaskChange> change)
    {
        string onOrOff = turnOn ? "on" : "off";
        var result = StartupTaskChange.Failed;
        try
        {
            result = change(turnOn);
            Log.Info(result switch
            {
                StartupTaskChange.Done => $"{name}: turned {onOrOff}.",
                StartupTaskChange.Declined => $"{name}: not turned {onOrOff}, the user declined Windows' question.",
                _ => $"{name}: could not turn it {onOrOff}.",
            });
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error($"{name}: could not turn it {onOrOff}.", ex);
        }

        var view = Read(result);
        Log.Info($"Start with Windows now: normal {view.Normal.Status}, as administrator {Describe(view.Task)}.");
        return view;
    }

    private StartupView Read(StartupTaskChange lastChange)
    {
        try
        {
            return _choices.Read(lastChange);
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            Log.Error("Start with Windows: could not read it.", ex);
            return new StartupView(new StartupState(StartupStatus.Off), _task.Read(), _task.IsAvailable, _task.CanBeTamperedWith, lastChange);
        }
    }

    private static string Describe(StartupTaskState task) =>
        task.OtherCopy is { } other ? $"{task.Status} (it starts {other})" : task.Status.ToString();

    private static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    private void Remember(StartupOffer offer) => _settings.Update(_settings.Current with { StartWithWindowsOffer = offer });
}

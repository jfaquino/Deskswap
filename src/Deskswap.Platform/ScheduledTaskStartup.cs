using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>
/// Starts Deskswap as administrator at sign-in through a scheduled task (design §6.4). Reading needs no rights. Changing
/// it does, so another copy of Deskswap does it as administrator (<see cref="StartupTaskCommand"/>), after Windows asks
/// the user; when Deskswap already runs as administrator it does it itself, without a question.
/// </summary>
public sealed class ScheduledTaskStartup : IStartupTask
{
    private const int ErrorCancelled = 1223;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private readonly string _executable;
    private readonly Action<string> _log;
    private readonly Lazy<bool> _canBeTamperedWith;
    private string? _lastError;

    /// <summary>Initializes a new instance of the <see cref="ScheduledTaskStartup"/> class.</summary>
    /// <param name="executable">The full path of this copy's executable.</param>
    /// <param name="log">Writes a line to the log, on any thread.</param>
    public ScheduledTaskStartup(string executable, Action<string> log)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        ArgumentNullException.ThrowIfNull(log);
        _executable = executable;
        _log = log;
        _canBeTamperedWith = new Lazy<bool>(() => FileTampering.IsPossible(executable));
    }

    /// <inheritdoc/>
    public bool IsAvailable => Elevation.CanBeAdministrator;

    /// <inheritdoc/>
    public bool CanBeTamperedWith => _canBeTamperedWith.Value;

    /// <inheritdoc/>
    public StartupTaskState Read()
    {
        try
        {
            var state = StartupTask.StateOf(TaskSchedulerReader.ReadXml(StartupTask.NameFor(Elevation.UserSid)), _executable, RunKeyStartup.IsGone);
            _lastError = null;
            return state;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or IOException)
        {
            // Settings reads it every 2 s: once in the log is enough.
            if (_lastError != ex.Message)
            {
                _lastError = ex.Message;
                _log($"Start as administrator: could not read the task ({ex.GetType().Name}: {ex.Message}).");
            }

            return new StartupTaskState(StartupTaskStatus.Unknown);
        }
    }

    /// <inheritdoc/>
    public StartupTaskChange TurnOn() => Change(new StartupTaskCommand(Register: true, Elevation.UserSid));

    /// <inheritdoc/>
    public StartupTaskChange TurnOff() => Change(new StartupTaskCommand(Register: false, Elevation.UserSid));

    private StartupTaskChange Change(StartupTaskCommand command)
    {
        StartupTaskExit exit;
        if (Elevation.IsElevated)
        {
            exit = command.Run(_executable, _log);
        }
        else
        {
            try
            {
                using var elevated = Process.Start(new ProcessStartInfo(_executable, command.Arguments) { UseShellExecute = true, Verb = "runas" });
                if (elevated is null || !elevated.WaitForExit(Timeout))
                {
                    _log("Start as administrator: the copy that changes the task didn't finish.");
                    return StartupTaskChange.Failed;
                }

                exit = (StartupTaskExit)elevated.ExitCode;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
                return StartupTaskChange.Declined;
            }
            catch (Win32Exception ex)
            {
                _log($"Start as administrator: Windows could not run Deskswap as administrator ({ex.NativeErrorCode}: {ex.Message}).");
                return StartupTaskChange.Failed;
            }
        }

        if (exit != StartupTaskExit.Done)
        {
            _log($"Start as administrator: changing the task ended with {exit}.");
            return StartupTaskChange.Failed;
        }

        return StartupTaskChange.Done;
    }
}

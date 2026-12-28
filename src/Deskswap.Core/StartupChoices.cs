namespace Deskswap.Core;

/// <summary>How a change to the scheduled task ended.</summary>
public enum StartupTaskChange
{
    /// <summary>It was made.</summary>
    Done,

    /// <summary>The user said no to Windows' question. Nothing changed.</summary>
    Declined,

    /// <summary>It didn't work.</summary>
    Failed,
}

/// <summary>The scheduled task that starts Deskswap as administrator. Reading is quick; changes may ask the user first.</summary>
public interface IStartupTask
{
    /// <summary>
    /// Gets a value indicating whether this user can have it: an administrator, whose apps get normal rights unless
    /// asked. For a standard user "highest available" rights are the normal ones, so it would do nothing.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Gets a value indicating whether programs with normal rights can change this copy's files. With the task on, such
    /// a program could then get full rights without a question from Windows.
    /// </summary>
    bool CanBeTamperedWith { get; }

    /// <summary>Reads what the task does now. Task Scheduler can change it at any time.</summary>
    /// <returns>The state.</returns>
    StartupTaskState Read();

    /// <summary>Registers it for this copy, in place of any there is. Waits for the user's answer to Windows' question.</summary>
    /// <returns>How it ended.</returns>
    StartupTaskChange TurnOn();

    /// <summary>Removes it. Waits for the user's answer to Windows' question.</summary>
    /// <returns>How it ended.</returns>
    StartupTaskChange TurnOff();
}

/// <summary>What the settings window says about starting as administrator.</summary>
public enum StartupTaskMessage
{
    /// <summary>What it does and costs.</summary>
    Explain,

    /// <summary>It starts another copy of Deskswap.</summary>
    OtherCopy,

    /// <summary>It was turned off or changed in Task Scheduler.</summary>
    Changed,

    /// <summary>The copy it starts is gone.</summary>
    CopyGone,

    /// <summary>Windows didn't say whether it is on.</summary>
    Unknown,

    /// <summary>The user said no to Windows' question.</summary>
    Declined,

    /// <summary>The last change didn't work.</summary>
    Failed,
}

/// <summary>What the settings window shows about starting with Windows: what is registered, not what was asked for.</summary>
/// <param name="Normal">The normal start.</param>
/// <param name="Task">The start as administrator.</param>
/// <param name="IsTaskAvailable">Whether this user can have the start as administrator.</param>
/// <param name="CanBeTamperedWith">Whether programs with normal rights can change this copy's files.</param>
/// <param name="LastChange">How the change just asked for ended, if there was one.</param>
public sealed record StartupView(
    StartupState Normal,
    StartupTaskState Task,
    bool IsTaskAvailable,
    bool CanBeTamperedWith,
    StartupTaskChange LastChange = StartupTaskChange.Done)
{
    /// <summary>Gets the state of "Start Deskswap with Windows": on if either way starts it.</summary>
    public StartupState Any => IsTaskOn ? new StartupState(StartupStatus.On) : Normal;

    /// <summary>Gets a value indicating whether Windows starts Deskswap as administrator.</summary>
    public bool IsTaskOn => Task.Status == StartupTaskStatus.On;

    /// <summary>
    /// Gets a value indicating whether to show "as administrator": to who can have it, and to anyone who has a task, so
    /// that it can always be turned off.
    /// </summary>
    public bool ShowsTask => IsTaskAvailable || Task.Status is not (StartupTaskStatus.Off or StartupTaskStatus.Unknown);

    /// <summary>Gets what to say about it.</summary>
    public StartupTaskMessage Message => LastChange switch
    {
        StartupTaskChange.Declined => StartupTaskMessage.Declined,
        StartupTaskChange.Failed => StartupTaskMessage.Failed,
        _ => Task.Status switch
        {
            StartupTaskStatus.On when Task.OtherCopy is not null => StartupTaskMessage.OtherCopy,
            StartupTaskStatus.Changed => StartupTaskMessage.Changed,
            StartupTaskStatus.CopyGone => StartupTaskMessage.CopyGone,
            StartupTaskStatus.Unknown => StartupTaskMessage.Unknown,
            _ => StartupTaskMessage.Explain,
        },
    };
}

/// <summary>
/// The two ways of starting with Windows, kept exclusive (m4-plan §2.5): the Run value for the normal start, and the
/// scheduled task for the start as administrator. Errors of the normal start's registry are thrown. Not thread-safe.
/// </summary>
/// <param name="normal">The normal start.</param>
/// <param name="task">The start as administrator.</param>
public sealed class StartupChoices(IStartupRegistration normal, IStartupTask task)
{
    /// <summary>Reads what is registered now.</summary>
    /// <param name="lastChange">How the change just asked for ended, if there was one.</param>
    /// <returns>What to show.</returns>
    public StartupView Read(StartupTaskChange lastChange = StartupTaskChange.Done) =>
        new(normal.Read(), task.Read(), task.IsAvailable, task.CanBeTamperedWith, lastChange);

    /// <summary>Turns starting with Windows on, the normal way unless the task does it already, or off, both ways.</summary>
    /// <param name="turnOn">Whether to turn it on.</param>
    /// <returns>How it ended. When the task can't be removed, nothing changes.</returns>
    public StartupTaskChange Switch(bool turnOn)
    {
        bool taskOn = task.Read().Status == StartupTaskStatus.On;
        if (turnOn)
        {
            if (!taskOn)
            {
                normal.TurnOn();
            }

            return StartupTaskChange.Done;
        }

        if (taskOn && RemoveTask() is not StartupTaskChange.Done and var change)
        {
            return change;
        }

        normal.TurnOff();
        return StartupTaskChange.Done;
    }

    /// <summary>
    /// Turns starting as administrator on, which removes the normal start, or off, which puts it back. The normal start
    /// changes only once the task was seen to, so a failure never leaves neither.
    /// </summary>
    /// <param name="turnOn">Whether to turn it on.</param>
    /// <returns>How it ended.</returns>
    public StartupTaskChange SwitchTask(bool turnOn)
    {
        if (!turnOn)
        {
            var removed = RemoveTask();
            if (removed == StartupTaskChange.Done)
            {
                normal.TurnOn();
            }

            return removed;
        }

        var change = task.TurnOn();
        if (change != StartupTaskChange.Done)
        {
            return change;
        }

        if (task.Read() is not { Status: StartupTaskStatus.On, OtherCopy: null })
        {
            return StartupTaskChange.Failed;
        }

        normal.TurnOff();
        return StartupTaskChange.Done;
    }

    /// <summary>
    /// Removes the normal start if the task is on too, as after someone turned the task on again in Task Scheduler. With
    /// both, the normal one could start first at sign-in and leave Deskswap without its rights.
    /// </summary>
    /// <returns><see langword="true"/> if it was removed.</returns>
    public bool RemoveDouble()
    {
        if (normal.Read().Status == StartupStatus.Off || task.Read().Status != StartupTaskStatus.On)
        {
            return false;
        }

        normal.TurnOff();
        return true;
    }

    private StartupTaskChange RemoveTask()
    {
        var change = task.TurnOff();
        return change == StartupTaskChange.Done && task.Read().Status != StartupTaskStatus.Off ? StartupTaskChange.Failed : change;
    }
}

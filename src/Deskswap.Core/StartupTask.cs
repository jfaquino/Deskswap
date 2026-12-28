using System.Xml;
using System.Xml.Linq;

namespace Deskswap.Core;

/// <summary>What the scheduled task that starts Deskswap as administrator does now (design §6.4).</summary>
public enum StartupTaskStatus
{
    /// <summary>There is no task.</summary>
    Off,

    /// <summary>It starts Deskswap as administrator at sign-in.</summary>
    On,

    /// <summary>It is there, but it was turned off or changed in Task Scheduler so that it no longer does that.</summary>
    Changed,

    /// <summary>It is on, but the copy it starts is gone, so nothing starts.</summary>
    CopyGone,

    /// <summary>Windows didn't say.</summary>
    Unknown,
}

/// <summary>What the scheduled task does now.</summary>
/// <param name="Status">Whether it works.</param>
/// <param name="OtherCopy">The path it starts when that is another copy of Deskswap than this one; otherwise <see langword="null"/>.</param>
public sealed record StartupTaskState(StartupTaskStatus Status, string? OtherCopy = null);

/// <summary>
/// The scheduled task that starts Deskswap as administrator (m4-plan §2.5): its definition, and what one that is
/// registered does. A Run value can't do it: Windows blocks elevation in the sign-in path.
/// </summary>
public static class StartupTask
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>
    /// Names a user's task. Each user has their own: one name for all would let a second administrator of the PC
    /// replace the first one's.
    /// </summary>
    /// <param name="userSid">The user's security identifier (<c>S-1-5-…</c>).</param>
    /// <returns>The name, in Task Scheduler's root folder.</returns>
    public static string NameFor(string userSid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userSid);
        return $"{ProductInfo.Name} startup {userSid}";
    }

    /// <summary>Writes the task's definition, for <c>schtasks /Create /XML</c>.</summary>
    /// <param name="executable">The full path of Deskswap's executable.</param>
    /// <param name="userSid">The security identifier of the user it starts for.</param>
    /// <returns>The XML. Its declaration says UTF-16, so save it as that.</returns>
    /// <exception cref="ArgumentException">The path isn't a full path, or has a quote in it.</exception>
    public static string Xml(string executable, string userSid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userSid);
        ArgumentException.ThrowIfNullOrEmpty(executable);
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("A full path without quotes is needed.", nameof(executable));
        }

        var task = new XElement(
            Ns + "Task",
            new XAttribute("version", "1.2"),
            new XElement(
                Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "Starts Deskswap as administrator when you sign in. Turn it off in Deskswap: Settings, General."),

                // The user may see it, which Deskswap needs to show whether it is on; only administrators may change it.
                new XElement(Ns + "SecurityDescriptor", $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FR;;;{userSid})")),
            new XElement(
                Ns + "Triggers",
                new XElement(Ns + "LogonTrigger", new XElement(Ns + "Enabled", true), new XElement(Ns + "UserId", userSid))),
            new XElement(
                Ns + "Principals",
                new XElement(
                    Ns + "Principal",
                    new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "HighestAvailable"))),
            new XElement(
                Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", false),
                new XElement(Ns + "StopIfGoingOnBatteries", false),

                // Task Scheduler's "End" would also end the watchdog, which is in the same job, and leave windows hidden.
                new XElement(Ns + "AllowHardTerminate", false),
                new XElement(Ns + "Enabled", true),
                new XElement(Ns + "ExecutionTimeLimit", "PT0S"), // None. The default stops it after 3 days.
                new XElement(Ns + "Priority", 5)), // Normal. The default, 7, is a background priority.
            new XElement(
                Ns + "Actions",
                new XAttribute("Context", "Author"),
                new XElement(
                    Ns + "Exec",
                    new XElement(Ns + "Command", executable),
                    new XElement(Ns + "Arguments", StartWithWindows.Switch))));
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" + task;
    }

    /// <summary>Works out what a registered task does. It may have been changed in Task Scheduler since.</summary>
    /// <param name="xml">Its definition, or <see langword="null"/> if there is no task.</param>
    /// <param name="current">The full path of this copy's executable.</param>
    /// <param name="isGone">Tells whether a file is gone for certain (<see cref="StartWithWindows.IsStale"/>).</param>
    /// <returns>The state.</returns>
    public static StartupTaskState StateOf(string? xml, string current, Func<string, bool> isGone)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(isGone);
        if (xml is null)
        {
            return new StartupTaskState(StartupTaskStatus.Off);
        }

        XElement task;
        try
        {
            task = XElement.Parse(xml);
        }
        catch (XmlException)
        {
            return new StartupTaskState(StartupTaskStatus.Unknown);
        }

        var actions = task.Element(Ns + "Actions")?.Elements().ToList() ?? [];
        string? command = actions is [var exec] && exec.Name == Ns + "Exec" && exec.Element(Ns + "Arguments")?.Value.Trim() == StartWithWindows.Switch
            ? exec.Element(Ns + "Command")?.Value.Trim().Trim('"')
            : null;
        bool works = IsEnabled(task.Element(Ns + "Settings"))
            && (task.Element(Ns + "Triggers")?.Elements(Ns + "LogonTrigger").Any(IsEnabled) ?? false)
            && task.Element(Ns + "Principals")?.Element(Ns + "Principal")?.Element(Ns + "RunLevel")?.Value == "HighestAvailable";
        if (!works || command is null || !Path.IsPathFullyQualified(command))
        {
            return new StartupTaskState(StartupTaskStatus.Changed);
        }

        string? other = StartWithWindows.IsSamePath(command, current) ? null : command;
        return new StartupTaskState(other is not null && isGone(other) ? StartupTaskStatus.CopyGone : StartupTaskStatus.On, other);
    }

    /// <summary>Tells whether settings or a trigger are enabled, which they are unless they say otherwise.</summary>
    private static bool IsEnabled(XElement? element) =>
        element?.Element(Ns + "Enabled")?.Value.Trim() is not ("false" or "0");
}

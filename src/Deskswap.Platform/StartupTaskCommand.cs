using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Deskswap.Core;

namespace Deskswap.Platform;

/// <summary>How <c>--startup-task</c> ended: its exit code.</summary>
public enum StartupTaskExit
{
    /// <summary>The task is registered, or gone.</summary>
    Done = 0,

    /// <summary>The command line isn't right.</summary>
    BadCommand = 2,

    /// <summary>It doesn't run as administrator.</summary>
    NotElevated = 3,

    /// <summary>
    /// It runs as another account than the one that asked, as when a standard user types an administrator's password.
    /// </summary>
    OtherAccount = 4,

    /// <summary>Task Scheduler refused.</summary>
    Failed = 5,
}

/// <summary>
/// <c>Deskswap.exe --startup-task register|unregister [user SID]</c>: registers this copy to start as administrator at
/// sign-in, or removes that (m4-plan §2.5). It has to run as administrator, shows nothing, and exits.
/// </summary>
/// <param name="Register">Whether to register the task or remove it.</param>
/// <param name="UserSid">The user it is for.</param>
public sealed record StartupTaskCommand(bool Register, string UserSid)
{
    /// <summary>The command-line switch.</summary>
    public const string Switch = "--startup-task";

    private const string RegisterWord = "register";
    private const string UnregisterWord = "unregister";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Gets the command line for this command.</summary>
    public string Arguments => $"{Switch} {(Register ? RegisterWord : UnregisterWord)} {UserSid}";

    /// <summary>Reads the command from a command line that starts with <see cref="Switch"/>.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="command">The command. Without a user it is for the current one.</param>
    /// <returns><see langword="false"/> if it isn't written right.</returns>
    public static bool TryParse(string[] args, [NotNullWhen(true)] out StartupTaskCommand? command)
    {
        command = null;
        if (args is not ([Switch, RegisterWord or UnregisterWord] or [Switch, RegisterWord or UnregisterWord, ['S', '-', ..]]))
        {
            return false;
        }

        string user;
        try
        {
            user = args.Length == 3 ? new SecurityIdentifier(args[2]).Value : Elevation.UserSid;
        }
        catch (ArgumentException)
        {
            return false;
        }

        command = new StartupTaskCommand(args[1] == RegisterWord, user);
        return true;
    }

    /// <summary>Does it. Takes up to a second or so: not for the UI thread.</summary>
    /// <param name="executable">The full path of this copy's executable.</param>
    /// <param name="log">Writes a line to the log.</param>
    /// <returns>How it ended.</returns>
    public StartupTaskExit Run(string executable, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!Elevation.IsElevated)
        {
            return StartupTaskExit.NotElevated;
        }

        // The task would start for the wrong person: "highest available" rights are for this account.
        if (Register && UserSid != Elevation.UserSid)
        {
            return StartupTaskExit.OtherAccount;
        }

        try
        {
            string name = StartupTask.NameFor(UserSid);
            if (!Register)
            {
                return TaskSchedulerReader.ReadXml(name) is null || RunSchtasks(log, "/Delete", "/TN", name, "/F")
                    ? StartupTaskExit.Done
                    : StartupTaskExit.Failed;
            }

            var folder = CreateProtectedFolder();
            try
            {
                string file = Path.Combine(folder.FullName, "task.xml");
                File.WriteAllText(file, StartupTask.Xml(executable, UserSid), Encoding.Unicode);
                return RunSchtasks(log, "/Create", "/TN", name, "/XML", file, "/F") ? StartupTaskExit.Done : StartupTaskExit.Failed;
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            log($"Start as administrator: {ex.GetType().Name}: {ex.Message}");
            return StartupTaskExit.Failed;
        }
    }

    /// <summary>
    /// Makes a folder that only administrators can write to. In the user's own temp folder, a program with normal rights
    /// could change the definition before Task Scheduler reads it, and have anything started as administrator.
    /// </summary>
    private static DirectoryInfo CreateProtectedFolder()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var account in new[] { administrators, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
        {
            security.AddAccessRule(new FileSystemAccessRule(
                account, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        // Not from %WINDIR% or %TEMP%, which the user's own environment can change.
        var folder = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"{ProductInfo.Name}-{Guid.NewGuid():N}"));
        folder.Create(security);
        return folder;
    }

    private static bool RunSchtasks(Action<string> log, params string[] arguments)
    {
        // By its full path, so nothing else called schtasks can take its place.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        using var schtasks = Process.Start(start) ?? throw new InvalidOperationException("schtasks didn't start.");
        var output = schtasks.StandardOutput.ReadToEndAsync();
        var error = schtasks.StandardError.ReadToEndAsync();
        if (!schtasks.WaitForExit(Timeout))
        {
            schtasks.Kill();
            log($"Start as administrator: schtasks {arguments[0]} didn't answer.");
            return false;
        }

        if (schtasks.ExitCode != 0)
        {
            Task.WaitAll([output, error], Timeout);
            log($"Start as administrator: schtasks {arguments[0]} failed ({schtasks.ExitCode}): {error.Result.Trim()} {output.Result.Trim()}");
            return false;
        }

        return true;
    }
}

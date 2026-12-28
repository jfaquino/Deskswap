using Deskswap.Core;
using Microsoft.Win32;

namespace Deskswap.Platform;

/// <summary>
/// Starts Deskswap at sign-in through a value of the user's Run key (m4-plan §2.5). Windows' Startup apps page keeps its
/// own switch for that value in <c>StartupApproved</c>, which is read here and never written.
/// </summary>
public sealed class RunKeyStartup : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly string _executable;
    private readonly string _runKey;
    private readonly string _approvedKey;

    /// <summary>Initializes a new instance of the <see cref="RunKeyStartup"/> class.</summary>
    /// <param name="executable">The full path of this copy's executable.</param>
    /// <param name="runKey">The key under <c>HKEY_CURRENT_USER</c> with the commands; another one for tests.</param>
    /// <param name="approvedKey">The key under <c>HKEY_CURRENT_USER</c> with Windows' switches; another one for tests.</param>
    public RunKeyStartup(string executable, string runKey = RunKey, string approvedKey = ApprovedKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        _executable = executable;
        _runKey = runKey;
        _approvedKey = approvedKey;
    }

    /// <summary>Gets the name of the value, in both keys.</summary>
    public static string ValueName => ProductInfo.Name;

    /// <inheritdoc/>
    public StartupState Read()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey);
        return StartWithWindows.StateOf(ReadCommand(), approved?.GetValue(ValueName) as byte[], _executable);
    }

    /// <inheritdoc/>
    public void TurnOn()
    {
        using var run = Registry.CurrentUser.CreateSubKey(_runKey);
        run.SetValue(ValueName, StartWithWindows.Command(_executable), RegistryValueKind.String);
    }

    /// <inheritdoc/>
    public void TurnOff()
    {
        using var run = Registry.CurrentUser.OpenSubKey(_runKey, writable: true);
        run?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// Points the value at this copy if the one it starts is gone (<see cref="StartWithWindows.IsStale"/>). It looks for
    /// a file, which can take seconds on a network drive: don't call it on the UI thread.
    /// </summary>
    /// <returns>The command that was replaced, or <see langword="null"/> if nothing was changed.</returns>
    public string? FixStalePath()
    {
        string? command = ReadCommand();
        if (!StartWithWindows.IsStale(command, _executable, IsGone))
        {
            return null;
        }

        TurnOn();
        return command;
    }

    /// <summary>Tells whether a file is gone, rather than on a drive or share that can't be reached now.</summary>
    internal static bool IsGone(string path) => !File.Exists(path) && Directory.Exists(Path.GetPathRoot(path));

    private string? ReadCommand()
    {
        using var run = Registry.CurrentUser.OpenSubKey(_runKey);
        return run?.GetValue(ValueName) as string;
    }
}

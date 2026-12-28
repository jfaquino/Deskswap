using System.Diagnostics.CodeAnalysis;

namespace Deskswap.Core;

/// <summary>Whether Windows starts Deskswap at sign-in.</summary>
public enum StartupStatus
{
    /// <summary>Not registered.</summary>
    Off,

    /// <summary>Registered, and Windows starts it.</summary>
    On,

    /// <summary>Registered, but the user turned it off in Windows' own Startup apps page or Task Manager.</summary>
    OffInWindows,
}

/// <summary>What is registered to start at sign-in.</summary>
/// <param name="Status">Whether Windows starts it.</param>
/// <param name="OtherCopy">The path registered when it is another copy of Deskswap than this one; otherwise <see langword="null"/>.</param>
public sealed record StartupState(StartupStatus Status, string? OtherCopy = null);

/// <summary>
/// Registers Deskswap to start at sign-in the normal way (design §10): a value of the Run key. The start as administrator
/// is <see cref="IStartupTask"/>; <see cref="StartupChoices"/> keeps only one of them on.
/// </summary>
public interface IStartupRegistration
{
    /// <summary>Reads what is registered now. Windows' own pages can change it at any time.</summary>
    /// <returns>The state.</returns>
    StartupState Read();

    /// <summary>Registers this copy of Deskswap, in place of another copy if there is one.</summary>
    void TurnOn();

    /// <summary>Removes the registration.</summary>
    void TurnOff();
}

/// <summary>How far the one-time offer to start with Windows got (m4-plan Q4).</summary>
public enum StartupOffer
{
    /// <summary>Not offered yet.</summary>
    NotYet,

    /// <summary>
    /// Offered by a tray notice. Do Not Disturb drops those without a trace, so the settings window still offers it once.
    /// </summary>
    InTray,

    /// <summary>Offered in the settings window, or not needed: the user has already turned it on.</summary>
    Done,
}

/// <summary>The rules of starting with Windows (m4-plan §2.5): the command, Windows' own switch, and the offer.</summary>
public static class StartWithWindows
{
    /// <summary>The command-line switch of an instance started by Windows at sign-in.</summary>
    public const string Switch = "--startup";

    private const string AfterPath = "\" " + Switch;

    /// <summary>Writes the command Windows runs at sign-in: the quoted path and <see cref="Switch"/>.</summary>
    /// <param name="executable">The full path of Deskswap's executable.</param>
    /// <returns>The command.</returns>
    /// <exception cref="ArgumentException">The path isn't a full path, or has a quote in it.</exception>
    public static string Command(string executable)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("A full path without quotes is needed.", nameof(executable));
        }

        return $"\"{executable}{AfterPath}";
    }

    /// <summary>Reads the path from a command, only if it is written as <see cref="Command"/> writes it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="executable">The path, when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> if it is a command of Deskswap's; anything else was edited by hand.</returns>
    public static bool TryReadCommand(string? command, [NotNullWhen(true)] out string? executable)
    {
        executable = null;
        if (command is null || command.Length <= AfterPath.Length + 1 || command[0] != '"' || !command.EndsWith(AfterPath, StringComparison.Ordinal))
        {
            return false;
        }

        string path = command[1..^AfterPath.Length];
        if (path.Contains('"', StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        executable = path;
        return true;
    }

    /// <summary>
    /// Reads Windows' own switch for a Run value: the first byte of its <c>StartupApproved</c> data is odd when the user
    /// turned it off (3, then when it was turned off) and even when it is on (2 or 6). No data means it was never
    /// touched, so it is on. The format is undocumented: Deskswap only reads it.
    /// </summary>
    /// <param name="approval">The data, or <see langword="null"/> if there is none.</param>
    /// <returns><see langword="true"/> if the user turned it off in Windows.</returns>
    public static bool IsOffInWindows(byte[]? approval) => approval is [var first, ..] && (first & 1) == 1;

    /// <summary>Works out the state from what is registered.</summary>
    /// <param name="command">The registered command, or <see langword="null"/> if there is none.</param>
    /// <param name="approval">Windows' own switch for it, or <see langword="null"/> if there is none.</param>
    /// <param name="current">The full path of this copy's executable.</param>
    /// <returns>The state.</returns>
    public static StartupState StateOf(string? command, byte[]? approval, string current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (command is null)
        {
            return new StartupState(StartupStatus.Off);
        }

        string? other = TryReadCommand(command, out var path) && !IsSamePath(path, current) ? path : null;
        return new StartupState(IsOffInWindows(approval) ? StartupStatus.OffInWindows : StartupStatus.On, other);
    }

    /// <summary>
    /// Tells whether a registered command should be changed to start this copy: only when it is Deskswap's own and the
    /// copy it starts is gone, as after moving a portable copy. While that copy exists the command stays, so a
    /// development build run beside an installed Deskswap never takes its place.
    /// </summary>
    /// <param name="command">The registered command, or <see langword="null"/> if there is none.</param>
    /// <param name="current">The full path of this copy's executable.</param>
    /// <param name="isGone">
    /// Tells whether a file is gone for certain. One on a drive that isn't connected may come back, so it isn't gone.
    /// </param>
    /// <returns><see langword="true"/> if it should be changed.</returns>
    public static bool IsStale(string? command, string current, Func<string, bool> isGone)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(isGone);
        return TryReadCommand(command, out var path) && !IsSamePath(path, current) && isGone(path);
    }

    /// <summary>Tells whether to offer it in a tray notice: once, and never at sign-in or to someone who has it.</summary>
    /// <param name="offer">How far the offer got.</param>
    /// <param name="status">The state now.</param>
    /// <param name="startedByWindows">Whether Windows started this instance at sign-in.</param>
    /// <returns><see langword="true"/> to offer it.</returns>
    public static bool ShouldOfferInTray(StartupOffer offer, StartupStatus status, bool startedByWindows) =>
        offer == StartupOffer.NotYet && status == StartupStatus.Off && !startedByWindows;

    /// <summary>Tells whether to offer it in the settings window: once, whether or not the tray notice was shown.</summary>
    /// <param name="offer">How far the offer got.</param>
    /// <param name="status">The state now.</param>
    /// <returns><see langword="true"/> to offer it.</returns>
    public static bool ShouldOfferInSettings(StartupOffer offer, StartupStatus status) =>
        offer != StartupOffer.Done && status == StartupStatus.Off;

    internal static bool IsSamePath(string one, string other) =>
        string.Equals(Path.GetFullPath(one), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);
}

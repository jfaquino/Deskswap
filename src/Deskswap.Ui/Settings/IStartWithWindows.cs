using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>What the settings window needs to turn starting with Windows on and off (design §10).</summary>
public interface IStartWithWindows
{
    /// <summary>Gets what was read last, to show while it is read again, or <see langword="null"/>.</summary>
    StartupView? Last { get; }

    /// <summary>Reads whether and how Windows starts Deskswap now.</summary>
    /// <returns>What to show.</returns>
    Task<StartupView> ReadAsync();

    /// <summary>
    /// Turns it on or off. Turning it off while Windows starts Deskswap as administrator waits for the user's answer to
    /// Windows' question.
    /// </summary>
    /// <param name="turnOn">Whether to turn it on.</param>
    /// <returns>What to show after it: it may still be off, in Windows' own Startup apps page or because of an error.</returns>
    Task<StartupView> SwitchAsync(bool turnOn);

    /// <summary>Turns starting as administrator on or off, which waits for the user's answer to Windows' question.</summary>
    /// <param name="turnOn">Whether to turn it on.</param>
    /// <returns>What to show after it: what is registered then, whatever was asked for.</returns>
    Task<StartupView> SwitchTaskAsync(bool turnOn);

    /// <summary>Opens Windows' Startup apps page.</summary>
    void OpenWindowsPage();

    /// <summary>Tells whether the window should offer to turn it on, and remembers that it did.</summary>
    /// <returns><see langword="true"/> once at most.</returns>
    bool TakeOffer();
}

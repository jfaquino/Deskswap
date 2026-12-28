using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>What the settings window needs to turn starting with Windows on and off (design §10).</summary>
public interface IStartWithWindows
{
    /// <summary>Reads whether Windows starts Deskswap now.</summary>
    /// <returns>The state.</returns>
    StartupState Read();

    /// <summary>Turns it on or off.</summary>
    /// <param name="turnOn">Whether to turn it on.</param>
    /// <returns>The state after it: it may still be off, in Windows' own Startup apps page or because of an error.</returns>
    StartupState Switch(bool turnOn);

    /// <summary>Opens Windows' Startup apps page.</summary>
    void OpenWindowsPage();

    /// <summary>Tells whether the window should offer to turn it on, and remembers that it did.</summary>
    /// <returns><see langword="true"/> once at most.</returns>
    bool TakeOffer();
}

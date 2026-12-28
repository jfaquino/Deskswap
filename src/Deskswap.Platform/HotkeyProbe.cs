using System.Runtime.InteropServices;
using Deskswap.Core.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Deskswap.Platform;

/// <summary>
/// Finds out whether someone registered a chord as a hotkey (m4-plan §2.4), by registering it and letting it go at once.
/// Windows doesn't say who did, and nothing tells which chords other apps' keyboard hooks take.
/// </summary>
/// <remarks>It waits for no other process. Never call it from a hook callback.</remarks>
public static class HotkeyProbe
{
    /// <summary>An id of this thread's own; Deskswap registers no other hotkey.</summary>
    private const int ProbeId = 0x4453;

    private const int ErrorHotkeyAlreadyRegistered = 1409;

    /// <summary>Tells whether an app, or Windows, registered a chord.</summary>
    /// <param name="chord">The chord.</param>
    /// <returns><see langword="true"/> if it is taken; <see langword="false"/> if it is free or Windows wouldn't say.</returns>
    public static bool IsRegistered(KeyChord chord)
    {
        var modifiers = default(HOT_KEY_MODIFIERS);
        modifiers |= chord.Modifiers.HasFlag(KeyModifiers.Win) ? HOT_KEY_MODIFIERS.MOD_WIN : 0;
        modifiers |= chord.Modifiers.HasFlag(KeyModifiers.Ctrl) ? HOT_KEY_MODIFIERS.MOD_CONTROL : 0;
        modifiers |= chord.Modifiers.HasFlag(KeyModifiers.Shift) ? HOT_KEY_MODIFIERS.MOD_SHIFT : 0;
        modifiers |= chord.Modifiers.HasFlag(KeyModifiers.Alt) ? HOT_KEY_MODIFIERS.MOD_ALT : 0;
        if (!PInvoke.RegisterHotKey(HWND.Null, ProbeId, modifiers, (uint)chord.VirtualKey))
        {
            return Marshal.GetLastPInvokeError() == ErrorHotkeyAlreadyRegistered;
        }

        PInvoke.UnregisterHotKey(HWND.Null, ProbeId);
        return false;
    }
}

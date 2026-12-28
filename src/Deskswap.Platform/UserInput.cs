using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Deskswap.Platform;

/// <summary>When the user last used the keyboard or mouse (in this session), and whether they clicked.</summary>
public static class UserInput
{
    /// <summary>Gets the tick count (milliseconds since startup, wrapping) of the last keyboard or mouse input.</summary>
    public static uint LastInputTick
    {
        get
        {
            var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
            return PInvoke.GetLastInputInfo(ref info) ? info.dwTime : 0;
        }
    }

    /// <summary>
    /// Reads whether a mouse button or Enter is down, or was pressed since the last call. Call it every few tens of ms:
    /// Windows' "pressed since then" bit is shared by every app that asks, so another one may take a press away, and only
    /// what is down now is certain.
    /// </summary>
    /// <returns>The mouse buttons, and Enter.</returns>
    public static (KeyReading Click, KeyReading Enter) ReadPresses()
    {
        var left = Read(VIRTUAL_KEY.VK_LBUTTON); // Every key is read, so that no old press is left for the next call.
        var right = Read(VIRTUAL_KEY.VK_RBUTTON);
        return (new KeyReading(left.IsDown || right.IsDown, left.WentDown || right.WentDown), Read(VIRTUAL_KEY.VK_RETURN));
    }

    private static KeyReading Read(VIRTUAL_KEY key)
    {
        short state = PInvoke.GetAsyncKeyState((int)key);
        return new KeyReading(IsDown: state < 0, WentDown: (state & 1) != 0);
    }
}

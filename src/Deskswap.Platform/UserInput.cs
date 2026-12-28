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
    /// <returns>Whether a mouse button was pressed, and whether Enter was.</returns>
    public static (bool Clicked, bool PressedEnter) ReadPresses()
    {
        bool left = WasPressed(VIRTUAL_KEY.VK_LBUTTON); // Every key is read, so that no old press is left for the next call.
        bool right = WasPressed(VIRTUAL_KEY.VK_RBUTTON);
        return (left || right, WasPressed(VIRTUAL_KEY.VK_RETURN));
    }

    private static bool WasPressed(VIRTUAL_KEY key) => PInvoke.GetAsyncKeyState((int)key) != 0;
}

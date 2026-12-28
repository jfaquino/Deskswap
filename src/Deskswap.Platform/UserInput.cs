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
    /// Reads whether the user pressed a mouse button or Enter since the last call, from Windows' "pressed since the last
    /// time anyone asked" bit. Another app that asks too may take a press away, so it is only good for a hint.
    /// </summary>
    /// <returns>Whether a mouse button was pressed, and whether Enter was.</returns>
    public static (bool Clicked, bool PressedEnter) TakePresses()
    {
        bool left = WasPressed(VIRTUAL_KEY.VK_LBUTTON); // Every bit is read, so that none is left for the next call.
        bool right = WasPressed(VIRTUAL_KEY.VK_RBUTTON);
        return (left || right, WasPressed(VIRTUAL_KEY.VK_RETURN));
    }

    private static bool WasPressed(VIRTUAL_KEY key) => PInvoke.GetAsyncKeyState((int)key) != 0; // Down now, or since then.
}

using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Deskswap.Platform;

/// <summary>What the user's keyboard has printed on its keys.</summary>
public static class KeyLabels
{
    /// <summary>Gets the character of a key on the current keyboard layout: the same key is <c>;</c> on one and <c>ñ</c> on another.</summary>
    /// <param name="virtualKey">The virtual-key code.</param>
    /// <returns>The character, in upper case, or <see langword="null"/> if the key types none.</returns>
    public static string? CharacterOf(int virtualKey)
    {
        // The top bit marks a dead key, such as an accent, whose character is in the low word all the same.
        char character = (char)(PInvoke.MapVirtualKey((uint)virtualKey, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_CHAR) & 0xFFFF);
        return character <= ' ' ? null : char.ToUpperInvariant(character).ToString();
    }
}

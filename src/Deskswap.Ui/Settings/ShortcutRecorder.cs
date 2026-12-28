using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Deskswap.Core.Input;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The box that waits for a chord. It records exactly while it has the keyboard, so nothing can leave the shortcuts off:
/// Esc, Tab, a click elsewhere, another window coming to the front and closing this one all take the keyboard from it.
/// </summary>
internal sealed class ShortcutRecorder : ContentControl
{
    private readonly ShortcutsText _text;
    private readonly IShortcutKeys _keys;
    private bool _ended;

    /// <summary>Initializes a new instance of the <see cref="ShortcutRecorder"/> class. Focus it to start.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="keys">The keyboard.</param>
    /// <param name="name">What it records, for screen readers.</param>
    public ShortcutRecorder(ShortcutsText text, IShortcutKeys keys, string name)
    {
        _text = text;
        _keys = keys;
        Focusable = true;
        SetResourceReference(StyleProperty, "ShortcutRecorder");
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetHelpText(this, text.PressKeys);
        Content = text.PressKeys;
        Unloaded += (_, _) => End(byUser: false);
    }

    /// <summary>Raised with each chord pressed. It goes on recording until the box is taken away.</summary>
    public event EventHandler<KeyChord>? Pressed;

    /// <summary>Raised once when it stops without a chord. The argument tells whether the user pressed Esc, rather than going elsewhere.</summary>
    public event EventHandler<bool>? Cancelled;

    /// <summary>Stops recording, with a chord that was accepted.</summary>
    public void Finish()
    {
        _ended = true;
        _keys.StopRecording();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (!_ended && Window.GetWindow(this) is { } window)
        {
            _keys.Record(new WindowInteropHelper(window).Handle, chord =>
            {
                if (IsKeyboardFocused)
                {
                    Pressed?.Invoke(this, chord);
                }
            });
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        End(byUser: false);
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        int key = CodeOf(e);
        var held = Held();
        if (key == VirtualKeys.Tab && (held & ~KeyModifiers.Shift) == KeyModifiers.None)
        {
            return; // On to the next control, which ends the recording.
        }

        e.Handled = true;
        if (key == VirtualKeys.Escape && held == KeyModifiers.None)
        {
            End(byUser: true);
        }
        else if (VirtualKeys.ModifierOf(key) != KeyModifiers.None)
        {
            ShowHeld(held);
        }
        else if (key != 0 && !e.IsRepeat)
        {
            // A key that types, alone or with AltGr; any chord too, if the keyboard hook couldn't be installed.
            Pressed?.Invoke(this, new KeyChord(held, key));
        }
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (VirtualKeys.ModifierOf(CodeOf(e)) != KeyModifiers.None)
        {
            e.Handled = true; // Alt alone would open the window's menu.
            ShowHeld(Held());
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static int CodeOf(KeyEventArgs e) => KeyInterop.VirtualKeyFromKey(e.Key switch
    {
        Key.System => e.SystemKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    });

    /// <summary>
    /// Reads the modifiers that make a shortcut. The hook keeps a held Ctrl and Alt from the window but lets AltGr through
    /// (<see cref="ShortcutMatcher.OnKey"/>), so Ctrl with right Alt is AltGr here, which types.
    /// </summary>
    private static KeyModifiers Held()
    {
        var held = KeyModifiers.None;
        foreach (var (key, modifier) in new[]
        {
            (Key.LWin, KeyModifiers.Win), (Key.RWin, KeyModifiers.Win), (Key.LeftCtrl, KeyModifiers.Ctrl), (Key.RightCtrl, KeyModifiers.Ctrl),
            (Key.LeftShift, KeyModifiers.Shift), (Key.RightShift, KeyModifiers.Shift), (Key.LeftAlt, KeyModifiers.Alt), (Key.RightAlt, KeyModifiers.Alt),
        })
        {
            held |= Keyboard.IsKeyDown(key) ? modifier : KeyModifiers.None;
        }

        return Keyboard.IsKeyDown(Key.RightAlt) && held.HasFlag(KeyModifiers.Ctrl | KeyModifiers.Alt)
            ? held & (held.HasFlag(KeyModifiers.Win) ? ~KeyModifiers.Ctrl : ~(KeyModifiers.Ctrl | KeyModifiers.Alt))
            : held;
    }

    private void ShowHeld(KeyModifiers held) =>
        Content = held == KeyModifiers.None ? _text.PressKeys : string.Join(" + ", _text.Modifiers(held).Append("…"));

    private void End(bool byUser)
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        _keys.StopRecording();
        Cancelled?.Invoke(this, byUser);
    }

    /// <summary>What screen readers see: a box to type in, which they name and then read its help text.</summary>
    private sealed class Peer(ShortcutRecorder owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

        protected override string GetClassNameCore() => nameof(ShortcutRecorder);
    }
}

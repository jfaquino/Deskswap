using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Deskswap.Ui.Settings;

/// <summary>
/// A Windows 11 toggle switch, which WPF has no control for. Its look is in <c>SettingsStyles.xaml</c>. Screen readers
/// see what they see in Windows' own Settings: a button that toggles, called a toggle switch.
/// </summary>
internal sealed class ToggleSwitch : ToggleButton
{
    /// <summary>How far the knob travels, in DIPs.</summary>
    private const double Travel = 20;

    private readonly SettingsText _text;
    private TranslateTransform? _offset;

    public ToggleSwitch(SettingsText text)
    {
        _text = text;
        Content = text.Off;
        Checked += (_, _) => OnSwitched();
        Unchecked += (_, _) => OnSwitched();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _offset = GetTemplateChild("PART_Offset") as TranslateTransform;
        MoveKnob(animate: false);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this, _text.ToggleSwitch);

    private void OnSwitched()
    {
        Content = IsChecked == true ? _text.On : _text.Off;
        MoveKnob(animate: IsVisible && SystemParameters.ClientAreaAnimation);
    }

    private void MoveKnob(bool animate)
    {
        double to = IsChecked == true ? Travel : 0;
        _offset?.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(animate ? 120 : 0))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private sealed class Peer(ToggleSwitch owner, string controlType) : ToggleButtonAutomationPeer(owner)
    {
        protected override string GetLocalizedControlTypeCore() => controlType;
    }
}

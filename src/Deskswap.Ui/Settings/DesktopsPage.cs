using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Deskswap.Core;

namespace Deskswap.Ui.Settings;

/// <summary>
/// The Desktops page, the first one: the monitors on top, every desktop below, always in order so each keeps its place.
/// Choose a monitor, then a desktop, or drag one to the other; name, add, remove and reorder desktops here too.
/// </summary>
internal sealed class DesktopsPage : SettingsPage, IShowsDesktops
{
    /// <summary>The narrowest a card may get, in DIPs: room for "Escritorio 10" beside its number and menu.</summary>
    private const double MinCardWidth = 148;
    private const double MaxCardWidth = 222;
    private const double CardGap = 14;

    private readonly SettingsText _text;
    private readonly Theme _theme;
    private readonly IDesktopActions _actions;
    private readonly DesktopStage _stage;
    private readonly TextBlock _message;
    private readonly UniformGrid _shelf = new();
    private readonly Button _add;
    private readonly Dictionary<DesktopId, DesktopCard> _cards = [];
    private DesktopsState _state;

    /// <summary>Initializes a new instance of the <see cref="DesktopsPage"/> class.</summary>
    /// <param name="text">Localized text.</param>
    /// <param name="theme">The theme.</param>
    /// <param name="actions">What to do with desktops.</param>
    /// <param name="notice">What went wrong with the settings file, if anything.</param>
    /// <param name="answerOffer">
    /// Takes the answer to the one-time offer to start with Windows, or <see langword="null"/> not to offer it.
    /// </param>
    public DesktopsPage(SettingsText text, Theme theme, IDesktopActions actions, string? notice, Action<bool>? answerOffer)
        : base(text.Desktops)
    {
        _text = text;
        _theme = theme;
        _actions = actions;
        _state = actions.Read();
        MaxWidth = 1200; // Room for more desktops side by side, unlike rows of text.
        if (notice is not null)
        {
            AddWarning(notice);
        }

        if (answerOffer is not null)
        {
            AddOffer(text, answerOffer);
        }

        _stage = new DesktopStage(theme, _state);
        _stage.ChosenChanged += (_, _) => Say(text.ChooseFor(Label(_stage.Chosen)));
        _stage.Dropped += (_, drop) => ShowOn(drop.Monitor, drop.Desktop);
        _message = Detail(Hint());
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.TextAlignment = TextAlignment.Center;
        _message.Margin = new Thickness(0, 12, 0, 0);
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        Children.Add(Card(new StackPanel { Margin = new Thickness(0, 6, 0, 2), Children = { _stage, _message } }, "HeroBackgroundBrush"));

        _add = new Button { Content = text.NewDesktop, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 5, 12, 6) };
        _add.Click += (_, _) => actions.Add();
        var heading = Text(text.AllDesktops, 14, FontWeights.SemiBold);
        heading.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        Children.Add(new Grid { Margin = new Thickness(0, 14, 0, 10), Children = { heading, _add } });

        _shelf.Margin = new Thickness(-CardGap / 2, 0, -CardGap / 2, 0);
        _shelf.SizeChanged += (_, _) => ArrangeShelf();
        Children.Add(_shelf);
        DrawShelf();
    }

    /// <inheritdoc/>
    public void RefreshDesktops()
    {
        var state = _actions.Read();
        if (state.LooksLike(_state))
        {
            return;
        }

        // What was said last no longer holds once desktops change some other way, such as a shortcut.
        bool outdated = state.IsPaused != _state.IsPaused || !state.Monitors.Select(m => m.Shown).SequenceEqual(_state.Monitors.Select(m => m.Shown))
            || !state.Desktops.Select(d => d.Id).SequenceEqual(_state.Desktops.Select(d => d.Id));
        _state = state;
        _stage.Update(state);
        DrawShelf();
        if (outdated)
        {
            Say(Hint());
        }
    }

    private void AddOffer(SettingsText text, Action<bool> answer)
    {
        var yes = new Button { Content = text.TurnOn, Padding = new Thickness(12, 5, 12, 6) };
        yes.SetResourceReference(StyleProperty, "AccentButtonStyle");
        var no = new Button { Content = text.NotNow, Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        AddRow(Icons.Power, text.StartupOffer, text.StartupOfferDetail, new StackPanel { Orientation = Orientation.Horizontal, Children = { yes, no } });
        var card = Children[^1];
        foreach (var (button, turnOn) in new[] { (yes, true), (no, false) })
        {
            AutomationProperties.SetHelpText(button, text.StartupOffer + " " + text.StartupOfferDetail);
            button.Click += (_, _) =>
            {
                Children.Remove(card);
                answer(turnOn);
            };
        }
    }

    private void DrawShelf()
    {
        // Removing a card would leave the keyboard nowhere, so its neighbor gets it.
        int focused = _shelf.Children.Cast<DesktopCard>().ToList().FindIndex(c => c.IsKeyboardFocusWithin);
        var focusedCard = focused < 0 ? null : (DesktopCard)_shelf.Children[focused];
        foreach (var gone in _cards.Keys.Where(id => !_state.Desktops.Any(d => d.Id == id)).ToList())
        {
            _shelf.Children.Remove(_cards[gone]);
            _cards.Remove(gone);
        }

        for (int i = 0; i < _state.Desktops.Count; i++)
        {
            var desktop = _state.Desktops[i];
            if (_cards.TryGetValue(desktop.Id, out var card))
            {
                card.Update(_state, desktop);
            }
            else
            {
                card = new DesktopCard(_text, _theme, _actions, _state, desktop);
                card.Margin = new Thickness(CardGap / 2, 0, CardGap / 2, 14);
                card.Picked += (_, id) => ShowOn(_stage.Chosen, id);
                _cards[desktop.Id] = card;
            }

            if (i >= _shelf.Children.Count || _shelf.Children[i] != card)
            {
                _shelf.Children.Remove(card);
                _shelf.Children.Insert(i, card);
            }
        }

        ArrangeShelf();
        if (focusedCard is not null && !_shelf.Children.Contains(focusedCard))
        {
            ((DesktopCard)_shelf.Children[Math.Min(focused, _shelf.Children.Count - 1)]).FocusPicture();
        }

        _add.IsEnabled = _state.CanAdd && !_state.IsPaused;
    }

    private void ArrangeShelf()
    {
        if (_shelf.ActualWidth > 0)
        {
            _shelf.Columns = DesktopShelf.Columns(_shelf.ActualWidth, _state.Desktops.Count, MinCardWidth + CardGap, MaxCardWidth + CardGap);
        }
    }

    private void ShowOn(MonitorId monitor, DesktopId desktop)
    {
        var before = _state.Monitors.First(m => m.Id == monitor).Shown;
        string name = _state.Desktops.First(d => d.Id == desktop).Title;
        if (before == desktop)
        {
            Say(_text.NowShowing(Label(monitor), name));
            return;
        }

        bool trade = _state.Monitors.Any(m => m.Shown == desktop);
        string other = _state.Desktops.First(d => d.Id == before).Title;
        (Window.GetWindow(this) as SettingsWindow)?.StayInFront();
        _actions.Show(monitor, desktop);
        RefreshDesktops();
        if (_state.Monitors.FirstOrDefault(m => m.Id == monitor)?.Shown == desktop)
        {
            Say(trade ? _text.TradedPlaces(name, other) : _text.NowShowing(Label(monitor), name));
        }
    }

    private string Label(MonitorId monitor) => _state.Monitors.First(m => m.Id == monitor).Label;

    private string Hint() => _state.IsPaused ? _text.PausedHint : _state.Monitors.Count > 1 ? _text.MonitorsHint : _text.OneMonitorHint;

    private void Say(string message)
    {
        _message.Text = message;
        UIElementAutomationPeer.FromElement(_message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

/// <summary>A page that shows where the desktops are.</summary>
internal interface IShowsDesktops
{
    /// <summary>Shows where the desktops are now.</summary>
    void RefreshDesktops();
}

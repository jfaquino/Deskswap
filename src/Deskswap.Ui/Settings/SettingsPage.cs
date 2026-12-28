using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Deskswap.Ui.Settings;

/// <summary>A page of the settings window: a title over rows of settings, each a card with its control on the right.</summary>
internal class SettingsPage : StackPanel
{
    private int _rows;

    public SettingsPage(string title)
    {
        MaxWidth = 900;
        Margin = new Thickness(24, 12, 24, 24);
        var heading = Text(title, 28, FontWeights.SemiBold);
        heading.FontFamily = SettingsTheme.DisplayFont;
        heading.Margin = new Thickness(0, 0, 0, 16);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        Children.Add(heading);
    }

    /// <summary>Makes the Shortcuts page, which only says its editor comes later (issue #54).</summary>
    /// <param name="text">Localized text.</param>
    /// <returns>The page.</returns>
    public static SettingsPage Shortcuts(SettingsText text) =>
        new(text.Shortcuts) { Children = { Detail(text.ShortcutsLater) } };

    /// <summary>Makes the About page.</summary>
    /// <param name="text">Localized text.</param>
    /// <returns>The page.</returns>
    public static SettingsPage About(SettingsText text) =>
        new(text.About)
        {
            Children =
            {
                Card(
                    new StackPanel
                    {
                        Margin = new Thickness(8, 12, 8, 12),
                        Children = { Logo.Draw(72), Spaced(Text(text.Version, 18, FontWeights.SemiBold), 18), Detail(text.Tagline) },
                    },
                    "HeroBackgroundBrush"),
            },
        };

    /// <summary>Makes text in the page's own color.</summary>
    protected static TextBlock Text(string text, double size, FontWeight weight)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        return block;
    }

    /// <summary>Makes a description, in the secondary color.</summary>
    protected static TextBlock Detail(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    /// <summary>Adds the heading of a group of settings.</summary>
    protected void AddSection(string title)
    {
        var heading = Text(title, 14, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 16, 0, 6);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        Children.Add(heading);
    }

    /// <summary>Adds a setting. Each has an icon, in the next desktop color down the page. Screen readers read its name, then its description, on the control.</summary>
    /// <returns>The description, for a setting whose description changes.</returns>
    protected TextBlock AddRow(Geometry icon, string name, string detail, Control control)
    {
        AutomationProperties.SetName(control, name);
        AutomationProperties.SetHelpText(control, detail);
        return AddRow(icon, name, detail, (FrameworkElement)control);
    }

    /// <summary>Adds a card with an icon, words, and one or more controls whose names for screen readers are already set.</summary>
    /// <returns>The description.</returns>
    protected TextBlock AddRow(Geometry icon, string name, string detail, FrameworkElement control)
    {
        var description = Detail(detail);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(24, 0, 0, 0);
        Grid.SetColumn(control, 2);
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0),
            Children = { Text(name, 14, FontWeights.Normal), description },
        };
        Grid.SetColumn(words, 1);
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto },
            },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children = { IconTile(icon, ++_rows), words, control },
        };
        StackWhenNarrow(row, control);
        Children.Add(Card(row, "CardBackgroundFillColorDefaultBrush"));
        return description;
    }

    /// <summary>Puts a row's control under its words, rather than beside them, while the row is too narrow for both.</summary>
    /// <param name="row">The row: a grid of an icon, words and a control, with a second row to spare.</param>
    /// <param name="control">The control.</param>
    internal static void StackWhenNarrow(Grid row, FrameworkElement control)
    {
        row.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 440;
            Grid.SetColumn(control, narrow ? 1 : 2);
            Grid.SetRow(control, narrow ? 1 : 0);
            control.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            control.Margin = narrow ? new Thickness(16, 10, 0, 0) : new Thickness(24, 0, 0, 0);
        };
    }

    /// <summary>Adds a message that needs attention, such as a settings file that couldn't be read.</summary>
    protected void AddWarning(string message)
    {
        var mark = Icons.Draw(Icons.Warning, 16, Brushes.Black, 1.2);
        mark.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SystemFillColorCautionBrush");
        var words = Text(message, 14, FontWeights.Normal);
        words.Margin = new Thickness(14, 0, 0, 0);
        Grid.SetColumn(words, 1);
        Children.Add(Card(
            new Grid
            {
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
                Children = { mark, words },
            },
            "SystemFillColorCautionBackgroundBrush"));
    }

    private static TextBlock Spaced(TextBlock block, double above)
    {
        block.Margin = new Thickness(0, above, 0, 0);
        return block;
    }

    private static Border IconTile(Geometry icon, int color)
    {
        var mark = Icons.Draw(icon, 18, Brushes.Black, 1.4);
        mark.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, SettingsTheme.DesktopBrush(color));
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Child = mark, VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, SettingsTheme.DesktopWash(color));
        return tile;
    }

    /// <summary>Makes a card.</summary>
    protected static Border Card(UIElement content, string fill)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 6),
            MinHeight = 68,
            Child = content,
        };
        card.SetResourceReference(Border.BackgroundProperty, fill);
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }
}

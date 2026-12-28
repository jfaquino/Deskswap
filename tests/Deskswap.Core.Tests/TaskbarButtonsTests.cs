using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §9: which windows a taskbar's buttons stand for, to learn the order the user arranged.</summary>
public class TaskbarButtonsTests
{
    private static TaskbarButton B(string app, string name = "") => new(app, name);

    private static TaskbarWindow T(int n, string? app, string title = "") => new(W(n), app, title);

    [Fact]
    public void Each_button_stands_for_its_apps_windows_in_the_given_order()
    {
        var result = TaskbarButtons.Arrange(
            [B("Chrome"), B("C:\\Apps\\Editor.exe"), B("Notes")],
            [T(1, "notes"), T(2, "chrome"), T(3, "c:\\apps\\editor.exe"), T(4, "chrome")]);

        Assert.Equal([W(2), W(4), W(3), W(1)], result.LeftToRight);
        Assert.Empty(result.WithoutButton);
        Assert.Null(result.ByElimination);
    }

    [Fact]
    public void Buttons_with_no_window_here_are_skipped_and_windows_with_no_button_are_left_out()
    {
        var result = TaskbarButtons.Arrange(
            [B("Pinned.Todo"), B("Pinned.Code"), B("Chrome")],
            [T(1, "Chrome"), T(2, "Mail"), T(3, null)]);

        Assert.Equal([W(1)], result.LeftToRight);
        Assert.Equal([W(2), W(3)], result.WithoutButton);
    }

    [Fact]
    public void One_button_and_one_app_left_over_are_matched_to_each_other()
    {
        var result = TaskbarButtons.Arrange(
            [B("Telegram.TelegramDesktop"), B("Chrome")],
            [T(1, "Chrome"), T(2, "C:\\Telegram\\Telegram.exe"), T(3, "C:\\Telegram\\Telegram.exe")]);

        Assert.Equal([W(2), W(3), W(1)], result.LeftToRight);
        Assert.Equal("C:\\Telegram\\Telegram.exe", result.ByElimination);
    }

    [Fact]
    public void Two_buttons_left_over_match_nothing()
    {
        var result = TaskbarButtons.Arrange(
            [B("Telegram.TelegramDesktop"), B("Pinned.Todo"), B("Chrome")],
            [T(1, "Chrome"), T(2, "C:\\Telegram\\Telegram.exe")]);

        Assert.Equal([W(1)], result.LeftToRight);
        Assert.Equal([W(2)], result.WithoutButton);
        Assert.Null(result.ByElimination);
    }

    [Fact]
    public void Deskswaps_own_buttons_are_left_out_so_the_elimination_still_works()
    {
        var buttons = TaskbarButtons.WithoutOwn([B("deskswap.overview"), B("Telegram.TelegramDesktop"), B("Chrome"), B("Deskswap.Settings")]);

        Assert.Equal([B("Telegram.TelegramDesktop"), B("Chrome")], buttons);
        var result = TaskbarButtons.Arrange(buttons, [T(1, "Chrome"), T(2, "C:\\Telegram\\Telegram.exe")]);
        Assert.Equal([W(2), W(1)], result.LeftToRight);
    }

    [Fact]
    public void A_button_Windows_kept_for_a_hidden_window_does_not_block_the_elimination()
    {
        var result = TaskbarButtons.Arrange(
            [B("Calculator"), B("Telegram.TelegramDesktop"), B("Chrome")],
            [T(1, "Chrome"), T(2, "C:\\Telegram\\Telegram.exe")],
            hiddenApps: ["calculator"]);

        Assert.Equal([W(2), W(1)], result.LeftToRight);
        Assert.Equal("C:\\Telegram\\Telegram.exe", result.ByElimination);
    }

    [Fact]
    public void Uncombined_buttons_are_told_apart_by_their_windows_titles()
    {
        var result = TaskbarButtons.Arrange(
            [B("Editor", "b.txt"), B("Chrome", "News"), B("Editor", "a.txt")],
            [T(1, "Editor", "a.txt"), T(2, "Editor", "b.txt"), T(3, "Chrome", "News")]);

        Assert.Equal([W(2), W(3), W(1)], result.LeftToRight);
    }

    [Fact]
    public void Uncombined_buttons_with_the_same_title_take_the_windows_in_the_given_order()
    {
        var result = TaskbarButtons.Arrange(
            [B("Explorer", "Home"), B("Chrome", "News"), B("Explorer", "Home")],
            [T(1, "Explorer", "Home"), T(2, "Explorer", "Home"), T(3, "Chrome", "News")]);

        Assert.Equal([W(1), W(3), W(2)], result.LeftToRight);
    }
}

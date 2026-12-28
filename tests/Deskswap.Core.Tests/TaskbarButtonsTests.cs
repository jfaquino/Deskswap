using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §9: which windows a taskbar's buttons stand for, to learn the order the user arranged.</summary>
public class TaskbarButtonsTests
{
    private static readonly TaskbarButton ExplorerPin = B("Microsoft.Windows.Explorer", target: "C:\\Windows\\explorer.exe");
    private static readonly TaskbarButton CodePin = B("Microsoft.VisualStudioCode", target: "C:\\Code\\Code.exe");
    private static readonly TaskbarButton TelegramButton = B("Telegram.TelegramDesktop", target: "C:\\Telegram\\Telegram.exe");

    private static TaskbarButton B(string app, string name = "", string? target = null) => new(app, name, target);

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
    public void An_app_whose_ID_cannot_be_read_is_found_among_idle_pins_by_the_executable_its_button_starts()
    {
        var result = TaskbarButtons.Arrange(
            [ExplorerPin, CodePin, B("Store.Todo_8wekyb3d8bbwe!App"), TelegramButton, B("Chrome", target: "C:\\Chrome\\chrome.exe")],
            [T(1, "Chrome"), T(2, "c:\\telegram\\telegram.exe")]);

        Assert.Equal([W(2), W(1)], result.LeftToRight);
        Assert.Empty(result.WithoutButton);
        Assert.Equal(["c:\\telegram\\telegram.exe"], result.ByTarget);
        Assert.Null(result.ByElimination);
    }

    [Fact]
    public void Two_apps_whose_IDs_cannot_be_read_are_each_found_by_the_executable_their_button_starts()
    {
        var result = TaskbarButtons.Arrange(
            [CodePin, TelegramButton, B("Chrome"), B("Microsoft.Windows.Explorer", target: "C:\\Windows\\explorer.exe")],
            [T(1, "C:\\Windows\\explorer.exe"), T(2, "Chrome"), T(3, "C:\\Telegram\\Telegram.exe")]);

        Assert.Equal([W(3), W(2), W(1)], result.LeftToRight);
        Assert.Empty(result.WithoutButton);
    }

    [Fact]
    public void Two_apps_whose_IDs_cannot_be_read_match_nothing_without_evidence()
    {
        var result = TaskbarButtons.Arrange(
            [B("Unknown.One"), B("Unknown.Two")],
            [T(1, "C:\\One\\one.exe"), T(2, "C:\\Two\\two.exe")]);

        Assert.Empty(result.LeftToRight);
        Assert.Equal([W(1), W(2)], result.WithoutButton);
    }

    [Fact]
    public void One_of_two_apps_found_by_its_executable_leaves_the_other_to_the_elimination()
    {
        var result = TaskbarButtons.Arrange(
            [CodePin, B("Unknown.One"), TelegramButton],
            [T(1, "C:\\Telegram\\Telegram.exe"), T(2, "C:\\One\\one.exe")]);

        Assert.Equal([W(2), W(1)], result.LeftToRight);
        Assert.Equal("C:\\One\\one.exe", result.ByElimination);
    }

    [Fact]
    public void An_app_that_runs_from_a_version_folder_below_its_launcher_is_found_by_it()
    {
        var result = TaskbarButtons.Arrange(
            [CodePin, B("com.squirrel.Chat.Chat", target: "C:\\Chat\\Chat.exe"), B("Chrome")],
            [T(1, "Chrome"), T(2, "C:\\Chat\\app-1.0.9\\Chat.exe")]);

        Assert.Equal([W(2), W(1)], result.LeftToRight);
    }

    [Theory]
    [InlineData("Microsoft.VisualStudioCode", "C:\\Code\\Code.exe")] // Starts another app.
    [InlineData("C:\\Steam\\steam.exe", null)] // An app without an ID, named by its path.
    [InlineData("Store.Todo_8wekyb3d8bbwe!App", null)] // A Store app: its windows' ID can be read.
    public void An_idle_pin_of_another_app_is_not_taken_for_an_app_without_a_button(string pin, string? target)
    {
        var result = TaskbarButtons.Arrange([B(pin, target: target), B("Chrome")], [T(1, "Chrome"), T(2, "C:\\Telegram\\Telegram.exe")]);

        Assert.Equal([W(1)], result.LeftToRight);
        Assert.Equal([W(2)], result.WithoutButton);
    }

    [Fact]
    public void Two_buttons_that_start_the_same_executable_match_nothing()
    {
        var result = TaskbarButtons.Arrange(
            [B("Java.One", target: "C:\\Java\\javaw.exe"), B("Java.Two", target: "C:\\Java\\javaw.exe")],
            [T(1, "C:\\Java\\javaw.exe")]);

        Assert.Empty(result.LeftToRight);
        Assert.Equal([W(1)], result.WithoutButton);
    }

    [Fact]
    public void A_button_with_its_own_window_is_not_given_another_apps_windows()
    {
        // Chrome's web app has an ID of its own; a window of the same executable has no button.
        var result = TaskbarButtons.Arrange(
            [B("Chrome.WebApp", target: "C:\\Chrome\\chrome.exe")],
            [T(1, "Chrome.WebApp"), T(2, "C:\\Chrome\\chrome.exe")]);

        Assert.Equal([W(1)], result.LeftToRight);
        Assert.Equal([W(2)], result.WithoutButton);
    }

    [Fact]
    public void A_Store_apps_button_may_be_its_frame_that_has_not_found_its_app_yet()
    {
        var result = TaskbarButtons.Arrange(
            [CodePin, B("Store.Calculator_8wekyb3d8bbwe!App"), B("Chrome")],
            [T(1, "Chrome"), T(2, "C:\\Windows\\System32\\ApplicationFrameHost.exe")]);

        Assert.Equal([W(2), W(1)], result.LeftToRight);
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

using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §9: an app with windows on both desktops keeps its taskbar button in place through a switch.</summary>
public class SharedButtonsTests
{
    /// <summary>A window of process <paramref name="process"/>.</summary>
    private static TaskbarWindow T(int n, string? app, int process = 0) => new(new WindowId(n, process == 0 ? n : process, 0), app, string.Empty);

    private static WindowId Id(int n, int process = 0) => new(n, process == 0 ? n : process, 0);

    [Fact]
    public void A_shared_app_first_in_both_orders_is_shown_before_the_hides()
    {
        var keep = SharedButtons.ShowFirst(
            [T(1, "Chrome", 100), T(2, "Mail")],
            new HashSet<WindowId> { Id(1, 100), Id(2) },
            [T(3, "Chrome", 100), T(4, "Notes")]);

        Assert.Equal([Id(3, 100)], keep);
    }

    [Fact]
    public void A_shared_app_after_an_app_that_comes_back_is_not_kept()
    {
        var keep = SharedButtons.ShowFirst(
            [T(1, "Chrome", 100), T(2, "Mail")],
            new HashSet<WindowId> { Id(1, 100), Id(2) },
            [T(4, "Notes"), T(3, "Chrome", 100)]);

        Assert.Empty(keep);
    }

    [Fact]
    public void Shared_apps_are_kept_while_they_follow_todays_order()
    {
        var keep = SharedButtons.ShowFirst(
            [T(1, "Chrome", 100), T(2, "Code", 200), T(5, "Mail")],
            new HashSet<WindowId> { Id(1, 100), Id(2, 200), Id(5) },
            [T(6, "Code", 200), T(3, "Chrome", 100), T(4, "Notes")]);

        Assert.Equal([Id(6, 200)], keep); // Chrome comes back after Code, as the incoming desktop had it.
    }

    [Fact]
    public void Apps_whose_button_stays_anyway_are_skipped_over()
    {
        var keep = SharedButtons.ShowFirst(
            [T(9, "Terminal"), T(1, "Chrome", 100), T(2, "Mail")],
            new HashSet<WindowId> { Id(1, 100), Id(2) },
            [T(8, "Terminal"), T(3, "Chrome", 100), T(4, "Notes")]);

        Assert.Equal([Id(3, 100)], keep);
    }

    [Fact]
    public void An_app_whose_windows_are_in_different_processes_is_not_kept()
    {
        var keep = SharedButtons.ShowFirst(
            [T(1, "Chrome", 100)],
            new HashSet<WindowId> { Id(1, 100) },
            [T(3, "Chrome", 300)]);

        Assert.Empty(keep);
    }

    [Fact]
    public void One_window_per_kept_app_is_shown_first()
    {
        var keep = SharedButtons.ShowFirst(
            [T(1, "Chrome", 100), T(2, "Chrome", 100)],
            new HashSet<WindowId> { Id(1, 100), Id(2, 100) },
            [T(3, "Chrome", 100), T(4, "Chrome", 100)]);

        Assert.Equal([Id(3, 100)], keep);
    }
}

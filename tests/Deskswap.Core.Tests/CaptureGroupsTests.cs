namespace Deskswap.Core.Tests;

/// <summary>Which reads of the screen serve the slide's pictures of several monitors (design §6.2, §12).</summary>
public class CaptureGroupsTests
{
    private static readonly ScreenRect LeftWork = new(0, 0, 1920, 1032);
    private static readonly ScreenRect RightWork = new(1920, 0, 3840, 1032);

    [Fact]
    public void One_area_is_one_read()
    {
        var groups = CaptureGroups.Plan([LeftWork]);

        Assert.Equal([new CaptureGroup(LeftWork, [0])], groups, GroupComparer.Instance);
    }

    [Fact]
    public void Two_monitors_side_by_side_are_read_at_once()
    {
        var groups = CaptureGroups.Plan([RightWork, LeftWork]);

        var group = Assert.Single(groups);
        Assert.Equal(new ScreenRect(0, 0, 3840, 1032), group.Capture);
        Assert.Equal([0, 1], group.Members);
    }

    [Fact]
    public void A_slightly_taller_neighbour_still_shares_the_read()
    {
        // 1080 vs 1032 rows: under 5% extra.
        var groups = CaptureGroups.Plan([LeftWork, new ScreenRect(1920, 0, 3840, 1080)]);

        Assert.Single(groups);
    }

    [Fact]
    public void Monitors_far_apart_or_of_very_different_shapes_are_read_on_their_own()
    {
        var portrait = new ScreenRect(1920, -500, 3000, 1420); // 1080×1920, offset up.
        var faraway = new ScreenRect(10000, 0, 11920, 1032);

        Assert.Equal(2, CaptureGroups.Plan([LeftWork, portrait]).Count);
        Assert.Equal(2, CaptureGroups.Plan([LeftWork, faraway]).Count);
    }

    [Fact]
    public void Three_in_a_row_merge_into_one_but_a_gap_is_not_bridged()
    {
        var third = new ScreenRect(3840, 0, 5760, 1032);
        Assert.Single(CaptureGroups.Plan([LeftWork, RightWork, third]));

        // The middle monitor doesn't slide: reading across it would read a whole monitor for nothing.
        var groups = CaptureGroups.Plan([LeftWork, third]);
        Assert.Equal(2, groups.Count);
        Assert.Equal([0], groups[0].Members);
        Assert.Equal([1], groups[1].Members);
    }

    [Fact]
    public void Exact_tiling_only_with_no_allowance()
    {
        Assert.Single(CaptureGroups.Plan([LeftWork, RightWork], maxExtra: 0));
        Assert.Equal(2, CaptureGroups.Plan([LeftWork, new ScreenRect(1920, 0, 3840, 1080)], maxExtra: 0).Count);
    }

    [Fact]
    public void An_empty_area_gets_its_own_group_and_never_merges()
    {
        var groups = CaptureGroups.Plan([LeftWork, new ScreenRect(5, 5, 5, 5), RightWork]);

        Assert.Equal(2, groups.Count);
        Assert.Equal([0, 2], groups[0].Members);
        Assert.Equal([1], groups[1].Members);
    }

    [Fact]
    public void Every_area_is_in_exactly_one_group()
    {
        var areas = new List<ScreenRect>
        {
            new(0, 0, 2560, 1400), new(2560, 0, 5120, 1400), new(-1920, 200, 0, 1232), new(0, 1440, 1920, 2472),
        };

        var members = CaptureGroups.Plan(areas).SelectMany(g => g.Members).Order().ToList();

        Assert.Equal([0, 1, 2, 3], members);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        Assert.Throws<ArgumentNullException>(() => CaptureGroups.Plan(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureGroups.Plan([LeftWork], -0.1));
    }

    /// <summary>Records with list members compare by reference; compare their contents.</summary>
    private sealed class GroupComparer : IEqualityComparer<CaptureGroup>
    {
        public static readonly GroupComparer Instance = new();

        public bool Equals(CaptureGroup? x, CaptureGroup? y) =>
            x is not null && y is not null && x.Capture == y.Capture && x.Members.SequenceEqual(y.Members);

        public int GetHashCode(CaptureGroup obj) => obj.Capture.GetHashCode();
    }
}

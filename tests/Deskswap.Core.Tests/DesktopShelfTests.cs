namespace Deskswap.Core.Tests;

public sealed class DesktopShelfTests
{
    [Theory]
    [InlineData(690, 5, 5)] // All in one row when they fit.
    [InlineData(690, 16, 5)] // As many as fit when they don't.
    [InlineData(690, 2, 3)] // Few desktops: cards stop growing.
    [InlineData(1214, 16, 8)]
    [InlineData(446, 16, 3)]
    [InlineData(100, 4, 1)]
    [InlineData(0, 4, 1)]
    public void Columns_fit_the_width_and_the_desktops(double width, int desktops, int expected) =>
        Assert.Equal(expected, DesktopShelf.Columns(width, desktops, minCard: 138, maxCard: 236));

    [Fact]
    public void Columns_rejects_a_largest_card_under_the_smallest() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DesktopShelf.Columns(500, 4, minCard: 200, maxCard: 100));
}

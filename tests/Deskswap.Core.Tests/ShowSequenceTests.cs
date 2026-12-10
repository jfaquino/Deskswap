using static Deskswap.Core.Tests.PoolTestKit;

namespace Deskswap.Core.Tests;

/// <summary>Design §9: a switch's shows asked for one after another, in taskbar order.</summary>
public class ShowSequenceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(50);

    [Fact]
    public void The_first_window_is_asked_for_at_once_and_the_next_only_once_it_has_landed()
    {
        var landed = new HashSet<WindowId>();
        var sequence = new ShowSequence([W(1), W(2), W(3)], Limit);

        Assert.Equal(W(1), sequence.Next(landed.Contains, Ms(0)));
        Assert.Null(sequence.Next(landed.Contains, Ms(0)));
        Assert.Null(sequence.Next(landed.Contains, Ms(49)));

        landed.Add(W(1));
        Assert.Equal(W(2), sequence.Next(landed.Contains, Ms(49)));
        Assert.Null(sequence.Next(landed.Contains, Ms(49)));
        Assert.False(sequence.IsDone);
        Assert.Equal(0, sequence.WaitedOut);
    }

    [Fact]
    public void A_window_slower_than_the_limit_lets_the_next_go_ahead()
    {
        var sequence = new ShowSequence([W(1), W(2)], Limit);
        sequence.Next(_ => false, Ms(0));

        Assert.Equal(W(2), sequence.Next(_ => false, Ms(50)));

        Assert.True(sequence.IsDone);
        Assert.Equal(1, sequence.WaitedOut);
        Assert.Null(sequence.Next(_ => true, Ms(100)));
    }

    [Fact]
    public void Windows_that_have_already_landed_or_are_gone_are_passed_at_once()
    {
        var sequence = new ShowSequence([W(1), W(2), W(3)], Limit);
        var asked = new List<WindowId>();

        while (sequence.Next(_ => true, Ms(0)) is { } next)
        {
            asked.Add(next);
        }

        Assert.Equal([W(1), W(2), W(3)], asked);
    }

    [Fact]
    public void Windows_hidden_again_are_never_asked_for_and_the_rest_can_be_taken_at_once()
    {
        var sequence = new ShowSequence([W(1), W(2), W(3), W(4)], Limit);
        sequence.Next(_ => false, Ms(0));

        sequence.Remove([W(3)]);

        Assert.Equal([W(2), W(4)], sequence.TakeRest());
        Assert.True(sequence.IsDone);
    }

    [Fact]
    public void A_window_listed_twice_is_asked_for_once()
    {
        var sequence = new ShowSequence([W(1), W(1)], Limit);

        Assert.Equal(W(1), sequence.Next(_ => true, Ms(0)));
        Assert.Null(sequence.Next(_ => true, Ms(0)));
    }

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
}

namespace Deskswap.Core.Tests;

/// <summary>The pool that keeps slide picture buffers for the next slide a few seconds (design §12).</summary>
public class ReusePoolTests
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);

    [Fact]
    public void A_returned_item_is_taken_again_for_the_same_kind_only()
    {
        var pool = new ReusePool<string, int>(maxItems: 3, maxPerKey: 2, Idle);

        Assert.Empty(pool.Return("1080p", 1, At(0)));

        Assert.False(pool.TryTake("4K", out _));
        Assert.True(pool.TryTake("1080p", out int item));
        Assert.Equal(1, item);
        Assert.False(pool.TryTake("1080p", out _));
        Assert.Equal(0, pool.Count);
    }

    [Fact]
    public void The_most_recently_returned_item_is_taken_first()
    {
        var pool = new ReusePool<string, int>(maxItems: 3, maxPerKey: 2, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("a", 2, At(1));

        Assert.True(pool.TryTake("a", out int item));

        Assert.Equal(2, item);
    }

    [Fact]
    public void Beyond_the_limit_per_kind_the_oldest_of_that_kind_goes()
    {
        var pool = new ReusePool<string, int>(maxItems: 5, maxPerKey: 2, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("b", 2, At(1));
        pool.Return("a", 3, At(2));

        var dropped = pool.Return("a", 4, At(3));

        Assert.Equal([1], dropped);
        Assert.Equal(3, pool.Count);
    }

    [Fact]
    public void Beyond_the_overall_limit_the_oldest_of_any_kind_goes()
    {
        var pool = new ReusePool<string, int>(maxItems: 2, maxPerKey: 2, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("b", 2, At(1));

        var dropped = pool.Return("c", 3, At(2));

        Assert.Equal([1], dropped);
        Assert.False(pool.TryTake("a", out _));
        Assert.True(pool.TryTake("c", out _));
    }

    [Fact]
    public void With_a_limit_of_zero_nothing_is_kept()
    {
        var pool = new ReusePool<string, int>(maxItems: 0, maxPerKey: 2, Idle);

        Assert.Equal([7], pool.Return("a", 7, At(0)));
        Assert.Equal(0, pool.Count);
        Assert.Null(pool.NextExpiry);
    }

    [Fact]
    public void Items_unused_for_the_idle_time_are_let_go_oldest_first()
    {
        var pool = new ReusePool<string, int>(maxItems: 3, maxPerKey: 3, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("a", 2, At(4));

        Assert.Equal(At(10), pool.NextExpiry);
        Assert.Empty(pool.Trim(At(9.9)));
        Assert.Equal([1], pool.Trim(At(10)));
        Assert.Equal(At(14), pool.NextExpiry);
        Assert.Equal([2], pool.Trim(At(60)));
        Assert.Null(pool.NextExpiry);
    }

    [Fact]
    public void Taking_an_item_out_leaves_the_others_due_as_before()
    {
        var pool = new ReusePool<string, int>(maxItems: 3, maxPerKey: 3, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("b", 2, At(5));

        pool.TryTake("a", out _);

        Assert.Equal(At(15), pool.NextExpiry);
    }

    [Fact]
    public void Clear_lets_go_of_everything()
    {
        var pool = new ReusePool<string, int>(maxItems: 3, maxPerKey: 2, Idle);
        pool.Return("a", 1, At(0));
        pool.Return("b", 2, At(1));

        Assert.Equal([1, 2], pool.Clear());
        Assert.Equal(0, pool.Count);
        Assert.Null(pool.NextExpiry);
    }

    [Fact]
    public void Memory_stays_bounded_over_many_uses()
    {
        var pool = new ReusePool<(int, int), int>(maxItems: 3, maxPerKey: 2, Idle);
        int made = 0;
        int freed = 0;
        for (int i = 0; i < 1000; i++)
        {
            var size = (i % 3 == 0) ? (3840, 1032) : (1920, 1032);
            int item = pool.TryTake(size, out int kept) ? kept : ++made;
            freed += pool.Return(size, item, At(i * 0.5)).Count;
            Assert.True(pool.Count <= 3);
        }

        Assert.True(made <= 3, $"made {made}");
        Assert.Equal(made, freed + pool.Count);
    }

    [Fact]
    public void Limits_must_make_sense()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReusePool<string, int>(-1, 1, Idle));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReusePool<string, int>(1, -1, Idle));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReusePool<string, int>(1, 1, TimeSpan.Zero));
    }

    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
}

namespace Deskswap.Core;

/// <summary>
/// Keeps a few items that are expensive to make (large picture buffers) for reuse, for a short while after they were
/// last used: at most <c>maxItems</c> in all and <c>maxPerKey</c> of each kind, each for at most <c>maxIdle</c>.
/// The pool only decides; freeing what it lets go is up to the caller, which gets those items back from every call
/// that drops some. The time is passed in, so the rules are deterministic. Not thread-safe.
/// </summary>
/// <typeparam name="TKey">What makes two items interchangeable (e.g. a buffer's size).</typeparam>
/// <typeparam name="TItem">The items.</typeparam>
public sealed class ReusePool<TKey, TItem>
    where TKey : notnull
{
    private readonly List<Entry> _entries = []; // Oldest first.
    private readonly int _maxItems;
    private readonly int _maxPerKey;
    private readonly TimeSpan _maxIdle;

    /// <summary>Initializes a new instance of the <see cref="ReusePool{TKey, TItem}"/> class.</summary>
    /// <param name="maxItems">The most items kept in all.</param>
    /// <param name="maxPerKey">The most items of one kind kept.</param>
    /// <param name="maxIdle">How long an item is kept unused.</param>
    /// <exception cref="ArgumentOutOfRangeException">A limit is negative, or the idle time isn't positive.</exception>
    public ReusePool(int maxItems, int maxPerKey, TimeSpan maxIdle)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxItems);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPerKey);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxIdle, TimeSpan.Zero);
        _maxItems = maxItems;
        _maxPerKey = maxPerKey;
        _maxIdle = maxIdle;
    }

    /// <summary>Gets how many items are kept.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Gets when the oldest item kept is due to be let go (the time <see cref="Trim"/> frees it at), or
    /// <see langword="null"/> when nothing is kept.
    /// </summary>
    public TimeSpan? NextExpiry => _entries.Count == 0 ? null : _entries[0].ReturnedAt + _maxIdle;

    /// <summary>Takes an item of a kind, the one used most recently, if one is kept.</summary>
    /// <param name="key">The kind.</param>
    /// <param name="item">The item, if there was one.</param>
    /// <returns><see langword="true"/> if an item was taken.</returns>
    public bool TryTake(TKey key, out TItem item)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (EqualityComparer<TKey>.Default.Equals(_entries[i].Key, key))
            {
                item = _entries[i].Item;
                _entries.RemoveAt(i);
                return true;
            }
        }

        item = default!;
        return false;
    }

    /// <summary>
    /// Keeps an item that is no longer used, for reuse. To stay within the limits the oldest items go first (of its
    /// kind, then of any kind); with a limit of zero, the item itself.
    /// </summary>
    /// <param name="key">The item's kind.</param>
    /// <param name="item">The item.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The items let go, for the caller to free (possibly <paramref name="item"/> itself).</returns>
    public IReadOnlyList<TItem> Return(TKey key, TItem item, TimeSpan now)
    {
        var dropped = new List<TItem>();
        if (_maxItems == 0 || _maxPerKey == 0)
        {
            dropped.Add(item);
            return dropped;
        }

        int sameKind = _entries.Count(e => EqualityComparer<TKey>.Default.Equals(e.Key, key));
        for (int i = 0; i < _entries.Count && sameKind >= _maxPerKey; i++)
        {
            if (EqualityComparer<TKey>.Default.Equals(_entries[i].Key, key))
            {
                dropped.Add(_entries[i].Item);
                _entries.RemoveAt(i--);
                sameKind--;
            }
        }

        while (_entries.Count >= _maxItems)
        {
            dropped.Add(_entries[0].Item);
            _entries.RemoveAt(0);
        }

        _entries.Add(new Entry(key, item, now));
        return dropped;
    }

    /// <summary>Lets go of the items kept unused for <c>maxIdle</c> or longer.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>The items let go, for the caller to free.</returns>
    public IReadOnlyList<TItem> Trim(TimeSpan now)
    {
        var dropped = new List<TItem>();
        while (_entries.Count > 0 && now - _entries[0].ReturnedAt >= _maxIdle)
        {
            dropped.Add(_entries[0].Item);
            _entries.RemoveAt(0);
        }

        return dropped;
    }

    /// <summary>Lets go of every item (e.g. the displays changed, so no size will come back).</summary>
    /// <returns>The items let go, for the caller to free.</returns>
    public IReadOnlyList<TItem> Clear()
    {
        var dropped = _entries.Select(e => e.Item).ToList();
        _entries.Clear();
        return dropped;
    }

    private readonly record struct Entry(TKey Key, TItem Item, TimeSpan ReturnedAt);
}

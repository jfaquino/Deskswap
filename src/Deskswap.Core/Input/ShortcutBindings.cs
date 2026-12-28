using System.Collections.ObjectModel;

namespace Deskswap.Core.Input;

/// <summary>One command's shortcuts: the action and every chord that triggers it. No chords means unbound.</summary>
public sealed record ShortcutBinding
{
    /// <summary>Initializes a new instance of the <see cref="ShortcutBinding"/> class.</summary>
    /// <param name="action">The action.</param>
    /// <param name="keys">The chords, in the order they are shown and saved.</param>
    public ShortcutBinding(ShortcutAction action, IEnumerable<KeyChord> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Action = action;
        Keys = keys.Distinct().ToArray().AsReadOnly();
    }

    /// <summary>Gets the action.</summary>
    public ShortcutAction Action { get; }

    /// <summary>Gets the chords that trigger the action; empty when the user unbound it.</summary>
    public ReadOnlyCollection<KeyChord> Keys { get; }

    /// <inheritdoc/>
    public bool Equals(ShortcutBinding? other) =>
        other is not null && Action == other.Action && Keys.SequenceEqual(other.Keys);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Action);
        foreach (var key in Keys)
        {
            hash.Add(key);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// The user's shortcuts: one <see cref="ShortcutBinding"/> per bindable action (design §6.1, m4-plan §2.3), in the
/// order of <see cref="Defaults"/>. Immutable; compares by value.
/// </summary>
public sealed class ShortcutBindings : IEquatable<ShortcutBindings>
{
    private readonly ReadOnlyCollection<ShortcutBinding> _bindings;

    /// <summary>Initializes a new instance of the <see cref="ShortcutBindings"/> class.</summary>
    /// <param name="bindings">The bindings; at most one per action, each for a bindable action.</param>
    /// <exception cref="ArgumentException">An action appears twice or isn't bindable.</exception>
    public ShortcutBindings(IEnumerable<ShortcutBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var list = bindings.ToList();
        var seen = new HashSet<ShortcutAction>();
        foreach (var binding in list)
        {
            ArgumentNullException.ThrowIfNull(binding, nameof(bindings));
            if (!IsBindable(binding.Action) || !seen.Add(binding.Action))
            {
                throw new ArgumentException($"Duplicate or unbindable action {binding.Action}.", nameof(bindings));
            }
        }

        _bindings = list.AsReadOnly();
    }

    /// <summary>Gets the default shortcuts (design §6.1), one binding per bindable action.</summary>
    public static ShortcutBindings Defaults { get; } = FromMap(ShortcutMap.Defaults);

    /// <summary>Gets the bindings, one per action.</summary>
    public IReadOnlyList<ShortcutBinding> All => _bindings;

    /// <summary>
    /// Gets a value indicating whether an action can be bound by the user. <see cref="ShortcutCommand.CloseOverview"/>
    /// can't (it is bare Esc while the overview is open), and a desktop number must be from 1 to
    /// <see cref="DesktopPool.MaxDesktops"/>.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns><see langword="true"/> if it can be bound.</returns>
    public static bool IsBindable(ShortcutAction action) => action.Command switch
    {
        ShortcutCommand.GoToDesktop or ShortcutCommand.MoveWindowToDesktop => action.Argument is >= 1 and <= DesktopPool.MaxDesktops,
        ShortcutCommand.CloseOverview => false,
        _ => Enum.IsDefined(action.Command) && action.Argument == 0,
    };

    /// <summary>
    /// Completes the bindings read from a file with the defaults of the actions it doesn't have (m4-plan §2.3): such an
    /// action is new in this version, or its entry couldn't be read. It gets its default chords, unless one of them is
    /// already bound to another action; then it starts unbound. Bindings in the file are never changed.
    /// </summary>
    /// <param name="saved">The bindings the file has.</param>
    /// <param name="defaults">The defaults, usually <see cref="Defaults"/>.</param>
    /// <param name="leftUnbound">The actions that start unbound because their default chords were taken.</param>
    /// <returns>One binding per action of <paramref name="defaults"/> and of <paramref name="saved"/>, in default order.</returns>
    public static ShortcutBindings Merge(IEnumerable<ShortcutBinding> saved, ShortcutBindings defaults, out IReadOnlyList<ShortcutAction> leftUnbound)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(defaults);
        var savedByAction = new Dictionary<ShortcutAction, ShortcutBinding>();
        foreach (var binding in saved)
        {
            savedByAction.TryAdd(binding.Action, binding);
        }

        var taken = savedByAction.Values.SelectMany(binding => binding.Keys).ToHashSet();
        var unbound = new List<ShortcutAction>();
        var merged = new List<ShortcutBinding>();
        foreach (var binding in defaults.All)
        {
            if (savedByAction.Remove(binding.Action, out var kept))
            {
                merged.Add(kept);
            }
            else if (binding.Keys.Any(taken.Contains))
            {
                merged.Add(new ShortcutBinding(binding.Action, []));
                unbound.Add(binding.Action);
            }
            else
            {
                merged.Add(binding);
                taken.UnionWith(binding.Keys);
            }
        }

        merged.AddRange(savedByAction.Values); // Saved actions with no default, such as "go to desktop 12".
        leftUnbound = unbound.AsReadOnly();
        return new ShortcutBindings(merged);
    }

    /// <summary>Gets the binding of an action.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Its binding, or <see langword="null"/> if it has none.</returns>
    public ShortcutBinding? Find(ShortcutAction action) => _bindings.FirstOrDefault(binding => binding.Action == action);

    /// <summary>
    /// Builds the map the keyboard hook matches. A chord bound to two actions (only possible in a file edited by hand)
    /// triggers the first.
    /// </summary>
    /// <returns>The map.</returns>
    public ShortcutMap ToMap()
    {
        var map = new Dictionary<KeyChord, ShortcutAction>();
        foreach (var binding in _bindings)
        {
            foreach (var key in binding.Keys)
            {
                map.TryAdd(key, binding.Action);
            }
        }

        return new ShortcutMap(map);
    }

    /// <inheritdoc/>
    public bool Equals(ShortcutBindings? other) => other is not null && _bindings.SequenceEqual(other._bindings);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as ShortcutBindings);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var binding in _bindings)
        {
            hash.Add(binding);
        }

        return hash.ToHashCode();
    }

    private static ShortcutBindings FromMap(ShortcutMap map) =>
        new(map.Bindings
            .GroupBy(pair => pair.Value)
            .OrderBy(group => group.Key.Command)
            .ThenBy(group => group.Key.Argument)
            .Select(group => new ShortcutBinding(group.Key, group.Select(pair => pair.Key).OrderBy(DefaultChordOrder))));

    /// <summary>Orders a command's default chords so the one design §6.1 names first comes first (Win+Tab before Win+Ctrl+Up).</summary>
    private static int DefaultChordOrder(KeyChord chord) => (int)chord.Modifiers;
}

using System.Collections.ObjectModel;

namespace Deskswap.Core.Input;

/// <summary>Why a chord can't be given to a command (design §6.1).</summary>
public enum ShortcutRefusal
{
    /// <summary>It can.</summary>
    None,

    /// <summary>The main key is itself a modifier.</summary>
    NoMainKey,

    /// <summary>A key alone, or with Shift alone: it would break typing.</summary>
    WouldBreakTyping,

    /// <summary>Windows keeps it for itself whatever a hook does (<c>Win+L</c>, <c>Ctrl+Alt+Del</c>).</summary>
    KeptByWindows,

    /// <summary>The command already has it.</summary>
    AlreadyHere,

    /// <summary>Another command has it.</summary>
    UsedByCommand,
}

/// <summary>What is known about a chord a command has.</summary>
public enum ShortcutStatus
{
    /// <summary>Nothing else is known to use it.</summary>
    Free,

    /// <summary>Windows uses it, and Deskswap takes it over.</summary>
    ReplacesWindows,

    /// <summary>Another app registered it, and Deskswap takes it over.</summary>
    UsedByAnotherApp,

    /// <summary>It never runs this command: Windows keeps it, or an earlier command has it too. Only a file edited by hand has one.</summary>
    DoesNotWork,
}

/// <summary>
/// The rules for changing shortcuts (design §6.1, m4-plan §2.4). A chord belongs to one command, and there is always one
/// that pauses Deskswap and shows every window.
/// </summary>
public static class ShortcutEditor
{
    private const KeyModifiers WinCtrlShift = KeyModifiers.Win | KeyModifiers.Ctrl | KeyModifiers.Shift;

    /// <summary>The command that must keep a working shortcut.</summary>
    private static readonly ShortcutAction Pause = new(ShortcutCommand.TogglePause);

    /// <summary>Tells whether a command can be given a chord.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="chord">The chord.</param>
    /// <param name="usedBy">The command that has it, for <see cref="ShortcutRefusal.UsedByCommand"/>.</param>
    /// <returns>Why not, or <see cref="ShortcutRefusal.None"/>.</returns>
    public static ShortcutRefusal Check(ShortcutBindings bindings, ShortcutAction action, KeyChord chord, out ShortcutAction usedBy)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        usedBy = default;
        if (VirtualKeys.ModifierOf(chord.VirtualKey) != KeyModifiers.None)
        {
            return ShortcutRefusal.NoMainKey;
        }

        if ((chord.Modifiers & ~KeyModifiers.Shift) == KeyModifiers.None)
        {
            return ShortcutRefusal.WouldBreakTyping;
        }

        if (WindowsShortcuts.IsKeptByWindows(chord))
        {
            return ShortcutRefusal.KeptByWindows;
        }

        if (OwnerOf(bindings, chord, except: action) is { } owner)
        {
            usedBy = owner;
            return ShortcutRefusal.UsedByCommand;
        }

        return bindings.Find(action)?.Keys.Contains(chord) == true ? ShortcutRefusal.AlreadyHere : ShortcutRefusal.None;
    }

    /// <summary>Gives a command a chord.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="chord">The chord; <see cref="Check"/> must allow it.</param>
    /// <param name="replacing">The command's chord whose place it takes, or <see langword="null"/> to add it at the end.</param>
    /// <returns>The changed shortcuts.</returns>
    /// <exception cref="ArgumentException">The command can't have that chord.</exception>
    public static ShortcutBindings Put(ShortcutBindings bindings, ShortcutAction action, KeyChord chord, KeyChord? replacing = null)
    {
        if (Check(bindings, action, chord, out _) is not ShortcutRefusal.None and var refusal)
        {
            throw new ArgumentException($"{action} can't have {ShortcutText.Format(chord)}: {refusal}.", nameof(chord));
        }

        var keys = KeysOf(bindings, action).ToList();
        int index = replacing is { } old ? keys.IndexOf(old) : -1;
        if (index >= 0)
        {
            keys[index] = chord;
        }
        else
        {
            keys.Add(chord);
        }

        return With(bindings, new ShortcutBinding(action, keys));
    }

    /// <summary>Tells whether a chord can be taken from a command: not the last one that pauses Deskswap.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="chord">One of its chords.</param>
    /// <returns><see langword="true"/> if it can.</returns>
    public static bool CanRemove(ShortcutBindings bindings, ShortcutAction action, KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        return action != Pause || KeysOf(bindings, action).Any(key => key != chord && Works(bindings, action, key));
    }

    /// <summary>Takes a chord from a command.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="chord">One of its chords; <see cref="CanRemove"/> must allow it.</param>
    /// <returns>The changed shortcuts.</returns>
    /// <exception cref="InvalidOperationException">It is the last one that pauses Deskswap.</exception>
    public static ShortcutBindings Remove(ShortcutBindings bindings, ShortcutAction action, KeyChord chord) =>
        CanRemove(bindings, action, chord)
            ? With(bindings, new ShortcutBinding(action, KeysOf(bindings, action).Where(key => key != chord)))
            : throw new InvalidOperationException("Deskswap must keep a shortcut that pauses it.");

    /// <summary>Tells whether a command has the chords it starts with (none, for a command without defaults).</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <returns><see langword="true"/> if it does.</returns>
    public static bool IsDefault(ShortcutBindings bindings, ShortcutAction action) =>
        KeysOf(bindings, action).SequenceEqual(KeysOf(ShortcutBindings.Defaults, action));

    /// <summary>Finds what keeps a command from going back to its default chords: another command that has one of them.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <returns>That command and the chord, or <see langword="null"/> if <see cref="Reset"/> can be used.</returns>
    public static (ShortcutAction Owner, KeyChord Chord)? BlocksReset(ShortcutBindings bindings, ShortcutAction action)
    {
        foreach (var chord in KeysOf(ShortcutBindings.Defaults, action))
        {
            if (OwnerOf(bindings, chord, except: action) is { } owner)
            {
                return (owner, chord);
            }
        }

        return null;
    }

    /// <summary>Gives a command its default chords back.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command; <see cref="BlocksReset"/> must be <see langword="null"/>.</param>
    /// <returns>The changed shortcuts.</returns>
    /// <exception cref="InvalidOperationException">Another command has one of them.</exception>
    public static ShortcutBindings Reset(ShortcutBindings bindings, ShortcutAction action) =>
        BlocksReset(bindings, action) is { } blocked
            ? throw new InvalidOperationException($"{blocked.Owner} has {ShortcutText.Format(blocked.Chord)}.")
            : With(bindings, new ShortcutBinding(action, KeysOf(ShortcutBindings.Defaults, action)));

    /// <summary>Gives every command its default chords back; one without defaults, such as "go to desktop 12", loses its own.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <returns>The changed shortcuts.</returns>
    public static ShortcutBindings ResetAll(ShortcutBindings bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        return new(bindings.All.Select(binding => new ShortcutBinding(binding.Action, KeysOf(ShortcutBindings.Defaults, binding.Action)))
            .UnionBy(ShortcutBindings.Defaults.All, binding => binding.Action));
    }

    /// <summary>Tells what is known about a chord a command has.</summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="action">The command.</param>
    /// <param name="chord">One of its chords.</param>
    /// <param name="isRegistered">Whether Windows says someone registered the chord as a hotkey.</param>
    /// <returns>The status.</returns>
    public static ShortcutStatus StatusOf(ShortcutBindings bindings, ShortcutAction action, KeyChord chord, bool isRegistered) =>
        !Works(bindings, action, chord) ? ShortcutStatus.DoesNotWork
        : WindowsShortcuts.IsUsedByWindows(chord) ? ShortcutStatus.ReplacesWindows
        : isRegistered ? ShortcutStatus.UsedByAnotherApp
        : ShortcutStatus.Free;

    /// <summary>
    /// Makes sure a chord pauses Deskswap and shows every window, for shortcuts read from a file. If none works, the
    /// command gets its default chord too. If another command has that one, it gets the first of <c>Win+Ctrl+Shift+F11</c>
    /// down to <c>F1</c> that is free, so no choice of the user's is undone; only if all are taken does it take the default.
    /// </summary>
    /// <param name="bindings">The shortcuts.</param>
    /// <param name="added">The chord it got, or <see langword="null"/> if nothing was changed.</param>
    /// <returns>The shortcuts, with one that works.</returns>
    public static ShortcutBindings KeepPause(ShortcutBindings bindings, out KeyChord? added)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        added = null;
        var keys = KeysOf(bindings, Pause);
        if (keys.Any(key => Works(bindings, Pause, key)))
        {
            return bindings;
        }

        var preferred = KeysOf(ShortcutBindings.Defaults, Pause)[0];
        var chord = Enumerable.Range(1, 11)
            .Select(back => new KeyChord(WinCtrlShift, VirtualKeys.F12 - back))
            .Prepend(preferred)
            .Cast<KeyChord?>()
            .FirstOrDefault(candidate => OwnerOf(bindings, candidate!.Value, except: Pause) is null) ?? preferred;
        added = chord;

        // Chords that don't work are dropped: they belong to another command or never arrive.
        var others = bindings.All
            .Where(binding => binding.Action != Pause && binding.Keys.Contains(chord))
            .Select(binding => new ShortcutBinding(binding.Action, binding.Keys.Where(key => key != chord)));
        return others.Append(new ShortcutBinding(Pause, [chord])).Aggregate(bindings, With);
    }

    private static bool Works(ShortcutBindings bindings, ShortcutAction action, KeyChord chord) =>
        !WindowsShortcuts.IsKeptByWindows(chord)
        && bindings.All.FirstOrDefault(binding => binding.Keys.Contains(chord))?.Action == action;

    private static ShortcutAction? OwnerOf(ShortcutBindings bindings, KeyChord chord, ShortcutAction except) =>
        bindings.All.FirstOrDefault(binding => binding.Action != except && binding.Keys.Contains(chord))?.Action;

    private static ReadOnlyCollection<KeyChord> KeysOf(ShortcutBindings bindings, ShortcutAction action) => bindings.Find(action)?.Keys ?? ReadOnlyCollection<KeyChord>.Empty;

    private static ShortcutBindings With(ShortcutBindings bindings, ShortcutBinding changed) =>
        bindings.Find(changed.Action) is null
            ? new(bindings.All.Append(changed))
            : new(bindings.All.Select(binding => binding.Action == changed.Action ? changed : binding));
}

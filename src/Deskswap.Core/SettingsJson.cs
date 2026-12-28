using System.Diagnostics.CodeAnalysis;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deskswap.Core.Input;

namespace Deskswap.Core;

/// <summary>
/// What <see cref="SettingsJson.Read"/> found in a settings document.
/// </summary>
/// <param name="Settings">The settings: the file's readable values, the defaults for the rest.</param>
/// <param name="Document">The document as read, which <see cref="SettingsJson.Write"/> merges changes into.</param>
/// <param name="Problems">Values that couldn't be read and fell back to their defaults, in English, for the log.</param>
/// <param name="LeftUnbound">Commands new to the file that start unbound because their default keys are taken.</param>
/// <param name="PauseShortcutAdded">
/// The chord the pause toggle got because the document left it without one that works (<see cref="ShortcutEditor.KeepPause"/>),
/// or <see langword="null"/>. <see cref="SettingsJson.Write"/> saves it.
/// </param>
public sealed record SettingsRead(
    DeskswapSettings Settings,
    JsonObject Document,
    IReadOnlyList<string> Problems,
    IReadOnlyList<ShortcutAction> LeftUnbound,
    KeyChord? PauseShortcutAdded = null);

/// <summary>
/// The <c>settings.json</c> format (design §10, m4-plan §2.3): camelCase JSON with a <c>schemaVersion</c>, read field
/// by field so a value that can't be read falls back to its default alone, and written by merging into the document
/// that was read, so keys this version doesn't know and values it couldn't read survive a save unless the user
/// changed that setting.
/// </summary>
/// <remarks>
/// Shortcuts are one entry per command with all its keys:
/// <c>{ "command": "goToDesktop", "argument": 3, "keys": ["Win+Ctrl+3"] }</c>. An empty <c>keys</c> means unbound.
/// An entry for a command this version doesn't know is kept as it is.
/// </remarks>
public static class SettingsJson
{
    /// <summary>The current format version.</summary>
    public const int SchemaVersion = 1;

    private const string SchemaVersionKey = "schemaVersion";
    private const string SlideAnimationKey = "slideAnimation";
    private const string MinimizedWindowsKey = "minimizedWindows";
    private const string OverviewButtonKey = "overviewButton";
    private const string RestoreWindowsKey = "restoreWindows";
    private const string RestorePeriodKey = "restorePeriodSeconds";
    private const string StartupOfferKey = "startWithWindowsOffer";
    private const string ShortcutsKey = "shortcuts";
    private const string CommandKey = "command";
    private const string ArgumentKey = "argument";
    private const string KeysKey = "keys";

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonWriterOptions WriteOptions = new()
    {
        Indented = true,

        // Keeps "Win+Ctrl+Left" readable: the default encoder writes '+' as +. The file is never put in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Parses a settings file's text. Only text that isn't a JSON object counts as corrupt (design §10): values inside
    /// it are checked by <see cref="Read"/>.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="document">The document, when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> if the text is a JSON object.</returns>
    public static bool TryParse(string text, [NotNullWhen(true)] out JsonObject? document)
    {
        ArgumentNullException.ThrowIfNull(text);
        document = null;
        try
        {
            if (JsonNode.Parse(text, documentOptions: ReadOptions) is not JsonObject root)
            {
                return false;
            }

            _ = root.Count; // Reads every property now, so a duplicate key fails here rather than later.
            document = root;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false; // A key appears twice.
        }
    }

    /// <summary>Reads the settings from a document, field by field.</summary>
    /// <param name="document">The document, or <see langword="null"/> for none (every setting gets its default).</param>
    /// <returns>The settings and what couldn't be read.</returns>
    public static SettingsRead Read(JsonObject? document)
    {
        var root = (JsonObject?)document?.DeepClone() ?? [];
        var problems = new List<string>();
        var defaults = DeskswapSettings.Default;

        var savedBindings = ReadShortcuts(root, problems);
        var shortcuts = ShortcutBindings.Merge(savedBindings, ShortcutBindings.Defaults, out var leftUnbound);
        foreach (var action in leftUnbound)
        {
            problems.Add($"Shortcut {Describe(action)} is new but its default keys are taken, so it starts unbound.");
        }

        shortcuts = ShortcutEditor.KeepPause(shortcuts, out var pauseAdded);
        if (pauseAdded is { } chord)
        {
            problems.Add($"No shortcut paused Deskswap, so {ShortcutText.Format(chord)} does now.");
        }

        var settings = new DeskswapSettings
        {
            SlideAnimation = ReadBool(root, SlideAnimationKey, defaults.SlideAnimation, problems),
            MinimizedWindows = ReadEnum(root, MinimizedWindowsKey, defaults.MinimizedWindows, problems),
            OverviewButton = ReadBool(root, OverviewButtonKey, defaults.OverviewButton, problems),
            RestoreWindows = ReadBool(root, RestoreWindowsKey, defaults.RestoreWindows, problems),
            RestorePeriod = ReadRestorePeriod(root, defaults.RestorePeriod, problems),
            StartWithWindowsOffer = ReadEnum(root, StartupOfferKey, defaults.StartWithWindowsOffer, problems),
            Shortcuts = shortcuts,
        };

        return new SettingsRead(settings, root, problems.AsReadOnly(), leftUnbound, pauseAdded);
    }

    /// <summary>
    /// Writes settings into the document they were read from: a setting that differs from what was read, or that the
    /// document lacks, is written; everything else in it (unknown keys, values that couldn't be read and weren't
    /// changed, entries for unknown commands) is kept as it is.
    /// </summary>
    /// <param name="settings">The settings to write.</param>
    /// <param name="basis">What was read, or the result of <c>Read(null)</c> for a new file.</param>
    /// <returns>A new document; <paramref name="basis"/> is not changed.</returns>
    public static JsonObject Write(DeskswapSettings settings, SettingsRead basis)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(basis);
        var root = (JsonObject)basis.Document.DeepClone();
        var old = basis.Settings;

        int savedVersion = root[SchemaVersionKey] is JsonValue version && version.TryGetValue(out int number) ? number : 0;
        root[SchemaVersionKey] = Math.Max(savedVersion, SchemaVersion); // Never claim an older format than a newer build wrote.
        Set(root, SlideAnimationKey, settings.SlideAnimation != old.SlideAnimation, settings.SlideAnimation);
        Set(root, MinimizedWindowsKey, settings.MinimizedWindows != old.MinimizedWindows, CamelCase(settings.MinimizedWindows.ToString()));
        Set(root, OverviewButtonKey, settings.OverviewButton != old.OverviewButton, settings.OverviewButton);
        Set(root, RestoreWindowsKey, settings.RestoreWindows != old.RestoreWindows, settings.RestoreWindows);
        Set(root, RestorePeriodKey, settings.RestorePeriod != old.RestorePeriod, (int)settings.RestorePeriod.TotalSeconds);
        Set(root, StartupOfferKey, settings.StartWithWindowsOffer != old.StartWithWindowsOffer, CamelCase(settings.StartWithWindowsOffer.ToString()));
        WriteShortcuts(root, settings.Shortcuts, old.Shortcuts, basis.PauseShortcutAdded);
        return root;
    }

    /// <summary>Gets a document's text: indented, with '+' left readable.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriteOptions))
        {
            document.WriteTo(writer);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Gets the name a command has in the file, such as <c>goToDesktop</c>.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The name.</returns>
    public static string CommandName(ShortcutCommand command) => CamelCase(command.ToString());

    private static void Set(JsonObject root, string key, bool changed, JsonNode value)
    {
        if (changed || !root.ContainsKey(key))
        {
            root[key] = value;
        }
    }

    private static bool ReadBool(JsonObject root, string key, bool fallback, List<string> problems)
    {
        if (!root.TryGetPropertyValue(key, out var node))
        {
            return fallback;
        }

        if (node?.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            return node.GetValue<bool>();
        }

        problems.Add($"\"{key}\" is not true or false; using the default, {(fallback ? "true" : "false")}.");
        return fallback;
    }

    private static T ReadEnum<T>(JsonObject root, string key, T fallback, List<string> problems)
        where T : struct, Enum
    {
        if (!root.TryGetPropertyValue(key, out var node))
        {
            return fallback;
        }

        if (node is JsonValue value && value.TryGetValue(out string? text) && TryParseName(text, out T parsed))
        {
            return parsed;
        }

        problems.Add($"\"{key}\" is not one of {string.Join(", ", Enum.GetNames<T>().Select(CamelCase))}; using the default, {CamelCase(fallback.ToString())}.");
        return fallback;
    }

    private static TimeSpan ReadRestorePeriod(JsonObject root, TimeSpan fallback, List<string> problems)
    {
        if (!root.TryGetPropertyValue(RestorePeriodKey, out var node))
        {
            return fallback;
        }

        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue(out int seconds))
        {
            var period = TimeSpan.FromSeconds(seconds);
            if (period >= DeskswapSettings.MinRestorePeriod && period <= DeskswapSettings.MaxRestorePeriod)
            {
                return period;
            }
        }

        problems.Add($"\"{RestorePeriodKey}\" must be a whole number from {DeskswapSettings.MinRestorePeriod.TotalSeconds} to {DeskswapSettings.MaxRestorePeriod.TotalSeconds}; using the default, {fallback.TotalSeconds}.");
        return fallback;
    }

    /// <summary>Reads the shortcut entries whose command and keys are all valid. The rest get defaults in the merge.</summary>
    private static List<ShortcutBinding> ReadShortcuts(JsonObject root, List<string> problems)
    {
        var bindings = new List<ShortcutBinding>();
        if (!root.TryGetPropertyValue(ShortcutsKey, out var node))
        {
            return bindings;
        }

        if (node is not JsonArray entries)
        {
            problems.Add($"\"{ShortcutsKey}\" is not a list; every shortcut gets its default.");
            return bindings;
        }

        var seen = new HashSet<ShortcutAction>();
        foreach (var entry in entries)
        {
            if (!TryReadAction(entry, out var action))
            {
                problems.Add($"Shortcut entry {Compact(entry)} has a command or argument this version can't use; it is kept in the file and ignored.");
                continue;
            }

            if (!seen.Add(action))
            {
                problems.Add($"Shortcut {Describe(action)} appears twice; the first entry applies.");
                continue;
            }

            if (TryReadKeys(entry![KeysKey], out var keys))
            {
                bindings.Add(new ShortcutBinding(action, keys));
            }
            else
            {
                problems.Add($"Shortcut {Describe(action)} has keys that can't be read: {Compact(entry[KeysKey])}; it gets its default keys.");
            }
        }

        return bindings;
    }

    private static void WriteShortcuts(JsonObject root, ShortcutBindings shortcuts, ShortcutBindings old, KeyChord? pauseAdded)
    {
        if (root[ShortcutsKey] is not JsonArray entries)
        {
            if (root.ContainsKey(ShortcutsKey) && shortcuts.Equals(old) && pauseAdded is null)
            {
                return; // Unreadable and unchanged: kept for the user to see.
            }

            entries = [];
            root[ShortcutsKey] = entries;
        }

        // The first entry of each known action, as Read used it.
        var indexOf = new Dictionary<ShortcutAction, int>();
        for (int i = 0; i < entries.Count; i++)
        {
            if (TryReadAction(entries[i], out var action))
            {
                indexOf.TryAdd(action, i);
            }
        }

        foreach (var binding in shortcuts.All)
        {
            if (!indexOf.TryGetValue(binding.Action, out int index))
            {
                entries.Add(ToEntry(binding)); // New to the file: written, so a binding left unbound stays so.
            }
            else if (!Equals(old.Find(binding.Action), binding) || (pauseAdded is { } chord && DiffersOver(chord, entries[index], binding)))
            {
                entries[index] = ToEntry(binding);
            }
        }
    }

    /// <summary>Tells whether an entry has a chord its binding lacks, or the other way around.</summary>
    private static bool DiffersOver(KeyChord chord, JsonNode? entry, ShortcutBinding binding) =>
        binding.Keys.Contains(chord) != (TryReadKeys(entry?[KeysKey], out var keys) && keys.Contains(chord));

    private static JsonObject ToEntry(ShortcutBinding binding)
    {
        var entry = new JsonObject { [CommandKey] = CommandName(binding.Action.Command) };
        if (TakesArgument(binding.Action.Command))
        {
            entry[ArgumentKey] = binding.Action.Argument;
        }

        entry[KeysKey] = new JsonArray([.. binding.Keys.Select(key => (JsonNode)ShortcutText.Format(key))]);
        return entry;
    }

    private static bool TryReadAction(JsonNode? entry, out ShortcutAction action)
    {
        action = default;
        if (entry is not JsonObject item
            || item[CommandKey] is not JsonValue commandValue
            || !commandValue.TryGetValue(out string? name)
            || !TryParseName(name, out ShortcutCommand command))
        {
            return false;
        }

        int argument = 0;
        if (item.TryGetPropertyValue(ArgumentKey, out var argumentNode)
            && !(argumentNode is JsonValue argumentValue && argumentValue.GetValueKind() == JsonValueKind.Number && argumentValue.TryGetValue(out argument)))
        {
            return false;
        }

        action = new ShortcutAction(command, argument);
        return ShortcutBindings.IsBindable(action);
    }

    private static bool TryReadKeys(JsonNode? node, out List<KeyChord> keys)
    {
        keys = [];
        if (node is not JsonArray array)
        {
            return false;
        }

        foreach (var item in array)
        {
            if (item is not JsonValue value || !value.TryGetValue(out string? text) || !ShortcutText.TryParse(text, out var chord))
            {
                return false;
            }

            keys.Add(chord);
        }

        return true;
    }

    private static bool TakesArgument(ShortcutCommand command) =>
        command is ShortcutCommand.GoToDesktop or ShortcutCommand.MoveWindowToDesktop;

    /// <summary>Parses an enum member by its name, ignoring case. Numbers are not names.</summary>
    private static bool TryParseName<T>(string? text, out T value)
        where T : struct, Enum
    {
        value = default;
        return !string.IsNullOrEmpty(text) && char.IsLetter(text[0]) && Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value);
    }

    private static string Describe(ShortcutAction action) =>
        TakesArgument(action.Command) ? $"{CommandName(action.Command)} {action.Argument}" : CommandName(action.Command);

    private static string Compact(JsonNode? node) => node?.ToJsonString() ?? "null";

    private static string CamelCase(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}

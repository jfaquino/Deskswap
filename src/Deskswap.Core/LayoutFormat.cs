using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deskswap.Core;

/// <summary>
/// The text of <c>layout.json</c> (design §10): a <see cref="PoolSnapshot"/> with its <c>schemaVersion</c>.
/// <list type="bullet">
/// <item>Schema 1 (M1–M3): windows by <see cref="WindowId"/> only.</item>
/// <item>Schema 2 (M4): each window's <see cref="WindowFingerprint"/>, and the session the snapshot was taken in.</item>
/// </list>
/// A schema 1 file reads as a snapshot without fingerprints. Reading and writing only: the app does the file calls.
/// </summary>
public static class LayoutFormat
{
    /// <summary>The schema this version writes.</summary>
    public const int SchemaVersion = 2;

    /// <summary>Writes a snapshot as <c>layout.json</c>'s text.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>The JSON.</returns>
    public static string Write(PoolSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(new LayoutFile(SchemaVersion, snapshot), LayoutJsonContext.Default.LayoutFile);
    }

    /// <summary>Reads <c>layout.json</c>'s text, of any schema so far. A newer schema is read as far as this version understands it.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The snapshot, or <see langword="null"/> if the file holds none.</returns>
    /// <exception cref="JsonException">The text isn't JSON, or not a layout.</exception>
    public static PoolSnapshot? Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var header = JsonSerializer.Deserialize(json, LayoutJsonContext.Default.LayoutHeader);
        if (header is null)
        {
            return null;
        }

        var snapshot = header.SchemaVersion <= 1
            ? JsonSerializer.Deserialize(json, LayoutJsonContext.Default.LayoutFileV1)?.Pool?.ToCurrent()
            : JsonSerializer.Deserialize(json, LayoutJsonContext.Default.LayoutFile)?.Pool;
        return snapshot is { Desktops: not null, Monitors: not null, Windows: not null } ? snapshot : null;
    }
}

/// <summary>The schema version alone, read first to pick the format.</summary>
/// <param name="SchemaVersion">The file format version.</param>
internal sealed record LayoutHeader(int SchemaVersion);

/// <summary>The current format of <c>layout.json</c>.</summary>
/// <param name="SchemaVersion">The file format version.</param>
/// <param name="Pool">The saved pool.</param>
internal sealed record LayoutFile(int SchemaVersion, PoolSnapshot? Pool);

/// <summary>Schema 1 of <c>layout.json</c>.</summary>
/// <param name="SchemaVersion">The file format version.</param>
/// <param name="Pool">The saved pool.</param>
internal sealed record LayoutFileV1(int SchemaVersion, PoolSnapshotV1? Pool);

/// <summary>Schema 1's pool: pinned windows were bare <see cref="WindowId"/>s, and nothing identified a window beyond them.</summary>
/// <param name="Desktops">The desktops.</param>
/// <param name="Monitors">The monitor → desktop mapping.</param>
/// <param name="Windows">The window → desktop mapping.</param>
/// <param name="Pinned">The pinned windows; absent in the earliest files.</param>
internal sealed record PoolSnapshotV1(
    IReadOnlyList<DesktopSnapshot> Desktops,
    IReadOnlyList<MonitorAssignment> Monitors,
    IReadOnlyList<WindowAssignment> Windows,
    IReadOnlyList<WindowId>? Pinned = null)
{
    /// <summary>The same pool in the current format, without fingerprints or session.</summary>
    /// <returns>The snapshot.</returns>
    public PoolSnapshot ToCurrent() =>
        new(Desktops, Monitors, Windows, Pinned?.Select(w => new PinnedWindow(w)).ToList());
}

/// <summary>Source-generated JSON metadata for <c>layout.json</c>.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(LayoutHeader))]
[JsonSerializable(typeof(LayoutFile))]
[JsonSerializable(typeof(LayoutFileV1))]
internal sealed partial class LayoutJsonContext : JsonSerializerContext;

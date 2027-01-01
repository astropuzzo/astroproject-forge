using System.Text.Json;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.Core.Scanning;
using AstroForge.Core.Sessions;
using AstroForge.Core.Validation;

namespace AstroForge.Core.Export;

/// <summary>
/// A project folder read back from its own copies, so a night can be added when the drive the earlier ones came from is
/// no longer connected. <see cref="KnownSources"/> are the originals already copied: scanning them again adds nothing.
/// </summary>
public sealed record ExistingProject(string Root, string Name, IReadOnlyList<FrameMetadata> Frames, IReadOnlySet<string> KnownSources, int MissingCopies)
{
    private static string ManifestPath(string root) => Path.Combine(root, "_AstroForge", "manifest.json");

    public static bool IsProject(string folder) => File.Exists(ManifestPath(folder));

    public static async Task<ExistingProject> OpenAsync(string root, SessionSettings settings, CancellationToken cancellationToken = default, IHeaderCache? cache = null)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(ManifestPath(root), cancellationToken));
        var document = manifest.RootElement;
        if (Text(document, "application") != "AstroProject Forge" || !document.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Not an AstroProject Forge folder: {root}");

        var records = new Dictionary<string, JsonElement>(PathIdentity.Comparer);
        var known = new HashSet<string>(PathIdentity.Comparer);
        var missing = 0;
        foreach (var file in files.EnumerateArray())
        {
            if (Text(file, "destination") is not { Length: > 0 } destination || Text(file, "role") == "excluded-light") continue;
            var copy = Path.GetFullPath(Path.Combine(root, destination));
            if (!PathIdentity.IsWithin(copy, root)) continue;
            if (!File.Exists(copy)) { missing++; continue; }
            records[copy] = file;
            if (Text(file, "source") is { Length: > 0 } source) known.Add(source);
        }

        // Whatever was put in the project stays in it, even frames that would be left out of a folder today.
        var frames = await new ProjectScanner().ScanAsync(records.Keys, settings, null, cancellationToken, cache, keepProcessed: true);
        foreach (var frame in frames)
            if (records[frame.Path].TryGetProperty("metadata", out var metadata)) Restore(frame, metadata);
        return new(root, Text(document, "project_name") ?? Path.GetFileName(root), frames, known, missing);
    }

    /// <summary>
    /// What the copy's own headers do not say. Masters are renamed on export, so a gain that came from the library folder
    /// would be lost; and a filter or Flat Set the user chose is not in any header.
    /// </summary>
    private static void Restore(FrameMetadata frame, JsonElement metadata)
    {
        if (Enum.TryParse<FrameKind>(Text(metadata, "kind"), true, out var kind)) frame.Kind = kind;
        if (metadata.TryGetProperty("IsMaster", out var master) && master.ValueKind is JsonValueKind.True or JsonValueKind.False) frame.IsMaster = master.GetBoolean();
        Fill(frame.Gain, Number(metadata, "gain"));
        Fill(frame.Offset, Number(metadata, "offset_value"));
        Fill(frame.ExposureSeconds, Number(metadata, "exposure_s"));
        if (frame.EffectiveTemperatureC is null) Fill(frame.SetTemperatureC, Number(metadata, "temperature_c"));
        Choice(frame.FilterName, "filter");
        Choice(frame.FlatSetId, "flat_set");
        Choice(frame.SessionId, "session");
        FrameValidator.Revalidate(frame);

        static void Fill(MetadataField<double?> field, double? value) { if (field.Value is null && value is not null) field.SetOriginal(value, MetadataSource.LibraryPath); }
        void Choice(MetadataField<string?> field, string key)
        {
            if (metadata.TryGetProperty("provenance", out var provenance) && Text(provenance, key) == nameof(MetadataSource.UserOverride)) field.SetOverride(Text(metadata, key));
        }
    }

    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static double? Number(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}

using System.Text.Json;
using System.Text.Json.Serialization;
using AstroForge.Core.Equipment;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.Core.Persistence;

namespace AstroForge.App.Services;

/// <summary>What the app remembers between runs. A project is its folder: nothing about it is saved here but where it is.</summary>
public sealed class AppState
{
    public int SchemaVersion { get; set; } = 3;
    public List<MasterLibraryDefinition> MasterLibraries { get; set; } = [];
    public string? BaseFolder { get; set; }
    public bool CreatePixInsightOutputFolder { get; set; } = true;
    public string PixInsightOutputFolderName { get; set; } = "PixInsight Output";
    public double ExportMarginPercent { get; set; } = 10;
    public double ExportMinimumReserveGiB { get; set; } = 1;
    public List<string> RecentProjects { get; set; } = [];
    public int SessionBoundaryHour { get; set; } = 12;
    public double? ProjectDefaultGain { get; set; }
    public double? ProjectDefaultOffset { get; set; }
    public double? ProjectDefaultTemperatureC { get; set; }
    public string UiLanguage { get; set; } = "English";
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Downloads a new version by itself; installing it is always asked.</summary>
    public bool DownloadUpdates { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public string UpdateChannel { get; set; } = "Stable";
    /// <summary>Manual choices by file: which Flat Set, Dark or Bias a frame uses.</summary>
    public Dictionary<string, FrameOverrides> Overrides { get; set; } = new(PathIdentity.Comparer);
    /// <summary>Camera key → normalised wheel name → catalogue filter id.</summary>
    public Dictionary<string, Dictionary<string, string>> FilterWheelProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, EquipmentOverride> EquipmentProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Settings of versions before 2.0, kept so that going back loses nothing.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Older { get; set; }

    internal string? OlderText(string name) => Older?.TryGetValue(name, out var value) == true && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public sealed class MasterLibraryDefinition
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public int Priority { get; set; } = 1;
    public bool Enabled { get; set; } = true;
}

public sealed class FrameOverrides
{
    public bool HasGain { get; set; }
    public double? Gain { get; set; }
    public bool HasOffset { get; set; }
    public double? Offset { get; set; }
    public bool HasTemperature { get; set; }
    public double? Temperature { get; set; }
    public bool HasFilter { get; set; }
    public string? Filter { get; set; }
    public bool HasFlatSet { get; set; }
    public string? FlatSet { get; set; }
    public bool HasSession { get; set; }
    public string? Session { get; set; }
    public bool HasManualDark { get; set; }
    public string? ManualDarkPath { get; set; }
    public bool HasManualBias { get; set; }
    public string? ManualBiasPath { get; set; }
    public FrameKind? Kind { get; set; }
    [JsonIgnore] public bool IsEmpty => !(HasGain || HasOffset || HasTemperature || HasFilter || HasFlatSet || HasSession || HasManualDark || HasManualBias || Kind is not null);

    public void ApplyTo(FrameMetadata frame)
    {
        if (HasGain) frame.Gain.SetOverride(Gain);
        if (HasOffset) frame.Offset.SetOverride(Offset);
        if (HasTemperature) frame.SetTemperatureC.SetOverride(Temperature);
        if (HasFilter) frame.FilterName.SetOverride(Filter);
        if (HasFlatSet) frame.FlatSetId.SetOverride(FlatSet);
        if (HasSession) frame.SessionId.SetOverride(Session);
        if (HasManualDark) frame.ManualDarkPath.SetOverride(ManualDarkPath);
        if (HasManualBias) frame.ManualBiasPath.SetOverride(ManualBiasPath);
        if (Kind is { } kind) frame.Kind = kind;
    }
}

public static class AppStateStore
{
    private static readonly string FilePath = AppDataPaths.Combine("state.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppState Load()
    {
        if (!File.Exists(FilePath)) return new() { ProjectDefaultGain = 100, ProjectDefaultOffset = 51 };
        try
        {
            var state = JsonSerializer.Deserialize<AppState>(SettingsMigration.Migrate(File.ReadAllText(FilePath)), Options) ?? new();
            state.Overrides = new(state.Overrides, PathIdentity.Comparer);
            state.EquipmentProfiles = EquipmentOverride.Normalize(state.EquipmentProfiles);
            if (state.UpdateChannel is not ("Stable" or "Beta")) state.UpdateChannel = "Stable";
            if (state.BaseFolder is null)
            {
                // The file as 1.x left it, once, for whoever wants to go back.
                if (state.Older is not null && !File.Exists(FilePath + ".1x")) File.Copy(FilePath, FilePath + ".1x");
                AdoptOlder(state);
            }
            return state;
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The unreadable file is set aside, not overwritten by the first save.
            try { File.Copy(FilePath, FilePath + ".unreadable", true); } catch (IOException) { }
            return new();
        }
    }

    /// <summary>1.x asked for a destination per project and people made one folder each: the place they keep projects in is its parent.</summary>
    private static void AdoptOlder(AppState state)
    {
        if (state.OlderText("DestinationPath") is not { Length: > 0 } destination) return;
        var name = state.OlderText("ProjectName") ?? "";
        var ownFolder = name.Length > 0 && string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(destination)), name, StringComparison.OrdinalIgnoreCase);
        state.BaseFolder = ownFolder ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(destination)) : destination;
        try
        {
            if (Directory.Exists(destination))
                state.RecentProjects.AddRange(Directory.EnumerateDirectories(destination).Where(AstroForge.Core.Export.ExistingProject.IsProject));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    public static void Save(AppState state)
    {
        Directory.CreateDirectory(AppDataPaths.Root);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, Options));
        File.Move(temporary, FilePath, true);
    }
}

using System.Text.Json.Serialization;

namespace AstroForge.Core.Equipment;

/// <summary>Where an instrument value comes from: the FITS headers, the equipment catalogue, or the user's own profile.</summary>
public enum EquipmentSource
{
    Header,
    Catalog,
    User
}

/// <summary>
/// What the user says their train really is, stored per camera key next to the filter wheel profile. Every field is
/// optional: null keeps what Forge detected. A catalogue <see cref="TelescopeId"/> names the optics; <see cref="TelescopeName"/>,
/// <see cref="ApertureMm"/> and <see cref="FocalMm"/> describe optics the catalogue lacks, or correct its values.
/// </summary>
public sealed record EquipmentOverride
{
    /// <summary>Catalogue camera id (<see cref="CatalogCamera.Id"/>): the camera that really shot the frames.</summary>
    public string? CameraId { get; init; }
    /// <summary>Free name for a camera the catalogue does not list.</summary>
    public string? CameraName { get; init; }
    /// <summary>Sensor type of a camera named freely; a catalogue pick carries its own.</summary>
    public CameraSensorType? CameraType { get; init; }
    /// <summary>Catalogue telescope id (<see cref="CatalogTelescope.Id"/>).</summary>
    public string? TelescopeId { get; init; }
    /// <summary>Free name for optics the catalogue does not list.</summary>
    public string? TelescopeName { get; init; }
    public double? ApertureMm { get; init; }
    /// <summary>Native focal length, without reducer; wins over the catalogue value when both are set.</summary>
    public double? FocalMm { get; init; }
    /// <summary>Reducer or barlow factor on the native focal (0.8 = reducer, 1 = none); null keeps the detected one.</summary>
    public double? ReducerFactor { get; init; }
    /// <summary>Native (unbinned) pixel pitch in µm.</summary>
    public double? PixelUm { get; init; }
    /// <summary>The focal length the files carried when this was said, and the telescope they named: what was said is about that train.</summary>
    public double? SaidAtFocalMm { get; init; }
    public string? SaidOfTelescope { get; init; }

    /// <summary>
    /// What was said, as it applies to files with this focal length and telescope name. The same camera behind a reducer keeps its
    /// telescope and takes the factor from the files; on another telescope it keeps only what was said about the camera itself.
    /// A value typed to correct these very files always wins over them.
    /// </summary>
    public EquipmentOverride ForTrain(string? telescopeName, double? focalMm, EquipmentCatalog catalog)
    {
        if (focalMm is not > 0 || !HasTelescope && ReducerFactor is not > 0) return this;
        if ((FocalMm is > 0 ? FocalMm : catalog.FindTelescope(TelescopeId)?.FocalMm) is not { } native || native <= 0) return this;
        var focal = focalMm.Value;
        if (Close(focal, native * (ReducerFactor ?? 1))) return this;
        var corrected = SaidAtFocalMm is > 0 ? Close(focal, SaidAtFocalMm.Value) : FocalMm is > 0 || ReducerFactor is > 0 and not 1;
        if (corrected) return this;
        var named = (telescopeName ?? "").Trim();
        var same = SaidOfTelescope is null || string.Equals(SaidOfTelescope.Trim(), named, StringComparison.OrdinalIgnoreCase);
        var another = EquipmentRecognizer.Telescope(named, focal, catalog).Telescope is { } known && known.Id != TelescopeId && Close(known.FocalMm, focal);
        var factor = Math.Round(focal / native, 2);
        return same && !another && factor is (>= 0.5 and <= 0.96) or (>= 1.1 and <= 5)
            ? this with { ReducerFactor = factor }
            : this with { TelescopeId = null, TelescopeName = null, ApertureMm = null, FocalMm = null, ReducerFactor = null };
    }

    private static bool Close(double value, double expected) => Math.Abs(value - expected) <= 0.03 * expected;

    /// <summary>True when the user named the optics or gave their aperture or focal length.</summary>
    [JsonIgnore]
    public bool HasTelescope => !string.IsNullOrWhiteSpace(TelescopeId) || !string.IsNullOrWhiteSpace(TelescopeName) || ApertureMm is > 0 || FocalMm is > 0;

    /// <summary>True when the user said which camera it really was, instead of what INSTRUME says.</summary>
    [JsonIgnore]
    public bool HasCamera => !string.IsNullOrWhiteSpace(CameraId) || !string.IsNullOrWhiteSpace(CameraName);

    [JsonIgnore]
    public bool IsEmpty => !HasCamera && !HasTelescope && ReducerFactor is not > 0 && PixelUm is not > 0;

    /// <summary>The camera the user chose: the catalogue entry, or a free name with the sensor type they gave.</summary>
    public CameraIdentity? UserCamera(EquipmentCatalog? catalog = null)
    {
        if (!HasCamera) return null;
        catalog ??= EquipmentCatalog.Default;
        if (catalog.FindCamera(CameraId) is { } known) return new(known.Name, known, known.Type, 1);
        var name = (CameraName ?? "").Trim();
        if (name.Length == 0) return null;
        var type = CameraType is { } given and not CameraSensorType.Unknown ? given : EquipmentRecognizer.Camera(name, catalog).Type;
        return new(name, null, type, 1);
    }

    /// <summary>A case-insensitive copy of a deserialized profile map, dropping empty entries; null (an older state file) gives an empty map.</summary>
    public static Dictionary<string, EquipmentOverride> Normalize(IEnumerable<KeyValuePair<string, EquipmentOverride>>? profiles)
    {
        var result = new Dictionary<string, EquipmentOverride>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in profiles ?? [])
            if (!string.IsNullOrWhiteSpace(key) && value is { IsEmpty: false }) result[key] = value;
        return result;
    }
}

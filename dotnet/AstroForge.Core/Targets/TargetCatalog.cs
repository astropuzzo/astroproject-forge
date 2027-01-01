using System.Text.Json;

namespace AstroForge.Core.Targets;

/// <summary>An object people photograph: where its usual framing is centred and how large it looks.</summary>
public sealed record CatalogTarget(string Designation, double RaDeg, double DecDeg, double SizeArcmin, string? Italian = null, string? English = null);

/// <summary>The objects Forge can name from where the telescope was pointing, when the capture software wrote no name.</summary>
public static class TargetCatalog
{
    public static IReadOnlyList<CatalogTarget> All { get; } = Load();

    /// <summary>
    /// The object framed at a point of the sky: the one whose centre is nearest in units of its own size, so a small galaxy
    /// beats the large nebula it happens to sit in only when the telescope was really pointing at it.
    /// </summary>
    public static CatalogTarget? At(double raDeg, double decDeg) => All
        .Select(target => (Target: target, Distance: Analysis.SkyPointings.Separation(raDeg, decDeg, target.RaDeg, target.DecDeg)))
        .Select(item => (item.Target, Score: item.Distance / (Math.Min(item.Target.SizeArcmin, 240) / 120 + 0.3)))
        .Where(item => item.Score <= 1)
        .OrderBy(item => item.Score).Select(item => item.Target).FirstOrDefault();

    private static IReadOnlyList<CatalogTarget> Load()
    {
        using var stream = typeof(TargetCatalog).Assembly.GetManifestResourceStream("AstroForge.Catalog.targets.json") ?? throw new InvalidOperationException("targets.json");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("targets").EnumerateArray().Select(row => new CatalogTarget(
            row[0].GetString()!, row[1].GetDouble(), row[2].GetDouble(), row[3].GetDouble(),
            row.GetArrayLength() > 4 ? row[4].GetString() : null, row.GetArrayLength() > 5 ? row[5].GetString() : null)).ToArray();
    }
}

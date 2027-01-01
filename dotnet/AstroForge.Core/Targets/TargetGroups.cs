using System.Globalization;
using System.Text.RegularExpressions;
using AstroForge.Core.Analysis;
using AstroForge.Core.Models;

namespace AstroForge.Core.Targets;

/// <summary>The Lights of one object: what becomes one project.</summary>
/// <param name="Name">As the capture software wrote it, tidied; the catalogue's designation when it wrote none; empty when nothing says what this is.</param>
/// <param name="NamedBySky">The name comes from where the telescope was pointing.</param>
public sealed record TargetGroup(string Key, string Name, IReadOnlyList<FrameMetadata> Lights, double? RaDeg, double? DecDeg, bool NamedBySky)
{
    public double Seconds => Lights.Sum(light => light.ExposureSeconds.Value ?? 0);
}

/// <summary>
/// Separates the objects of a folder. A night often holds two or three of them, and registering M 51 on M 101 is not a project.
/// The name decides first, in any spelling; Lights with no name go with the ones that point at the same place; two names on one
/// framing are one object.
/// </summary>
public static partial class TargetGroups
{
    /// <summary>The same, with a project on screen: its own Lights are one object whatever their headers say, and it keeps its name.</summary>
    /// <param name="joined">Key of the object that was added to the project; the two are one, and it keeps this key.</param>
    public static IReadOnlyList<TargetGroup> Split(IEnumerable<FrameMetadata> lights, string project, Func<FrameMetadata, bool> isInProject, string? joined)
    {
        var groups = Split(lights);
        var key = TargetName.Key(project);
        var own = groups.Where(group => group.Key == (joined ?? key) || group.Key == key || group.Lights.Any(isInProject)).ToList();
        var placed = own.FirstOrDefault(group => group.RaDeg is not null);
        return [new(joined ?? key, project, own.SelectMany(group => group.Lights).ToList(), placed?.RaDeg, placed?.DecDeg, false), .. groups.Except(own)];
    }

    /// <summary>What WBPP must not register together: the objects, and the panels of each mosaic. Two spellings of one name are one field.</summary>
    public static IReadOnlyList<TargetGroup> Fields(IEnumerable<FrameMetadata> lights) => Split(lights, TargetName.FieldKey);

    public static IReadOnlyList<TargetGroup> Split(IEnumerable<FrameMetadata> lights) => Split(lights, TargetName.Key);

    private static IReadOnlyList<TargetGroup> Split(IEnumerable<FrameMetadata> lights, Func<string?, string> keyOf)
    {
        var frames = lights.Select(light => (Light: light, Name: NameOf(light), Place: SkyPointings.FromHeaders(light.Headers))).ToList();
        var groups = frames.Where(item => keyOf(item.Name).Length > 0).GroupBy(item => keyOf(item.Name))
            .Select(group => new Group(group.Select(item => (item.Light, item.Name, item.Place)))).ToList();

        // Two names, one framing: somebody renamed the target between two nights.
        for (var index = 0; index < groups.Count; index++)
            for (var other = groups.Count - 1; other > index; other--)
                if (groups[index].Near(groups[other], 0.3))
                {
                    groups[index].Add(groups[other]);
                    groups.RemoveAt(other);
                }

        foreach (var (light, _, place) in frames.Where(item => keyOf(item.Name).Length == 0))
        {
            var alone = new Group([(light, null, place)]);
            // Without a name and a place nothing tells this Light from the others: with one object it is that one, with several it is asked apart.
            var host = place is null ? groups.Count == 1 ? groups[0] : groups.FirstOrDefault(group => group.IsNameless && group.Centre is null)
                : groups.Where(group => group.Near(alone, 0.5)).MinBy(group => group.Distance(alone));
            if (host is null) groups.Add(alone); else host.Add(alone);
        }

        var whole = keyOf == TargetName.Key;
        // Framings apart that the catalogue gives one name, as two nameless panels of the North America: one project, and for WBPP still two fields.
        return groups.Select(group => group.Finish(whole ? TargetName.Display : name => name.Trim())).GroupBy(group => group.Key)
            .SelectMany(same => whole ? [same.First() with { Lights = same.SelectMany(group => group.Lights).ToList() }]
                : same.Select((group, index) => index == 0 || group.Name.Length == 0 ? group : group with { Name = $"{group.Name} {index + 1}" }))
            .OrderByDescending(group => group.Seconds).ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ASIAIR writes no OBJECT: the target is only in the file name ("Light_M 31_300.0s_Bin1_…").
    private static string? NameOf(FrameMetadata light) => !TargetName.IsPlaceholder(light.ObjectName.Value) ? light.ObjectName.Value!.Trim()
        : AsiairName().Match(light.FileName) is { Success: true } match && !TargetName.IsPlaceholder(match.Groups[1].Value) ? match.Groups[1].Value.Trim() : null;

    [GeneratedRegex(@"^Light_(.+?)_\d+(?:\.\d+)?m?s_", RegexOptions.IgnoreCase)]
    private static partial Regex AsiairName();

    private sealed class Group(IEnumerable<(FrameMetadata Light, string? Name, SkyPointing? Place)> items)
    {
        private readonly List<(FrameMetadata Light, string? Name, SkyPointing? Place)> _items = items.ToList();
        private (double Ra, double Dec)? _centre;

        public (double Ra, double Dec)? Centre => _centre ??= _items.Any(item => item.Place is not null)
            ? SkyPointings.Centre(_items.Where(item => item.Place is not null).Select(item => (item.Place!.RaDeg, item.Place.DecDeg))) : null;

        public bool IsNameless => _items.All(item => item.Name is null);
        public double Distance(Group other) => Centre is { } a && other.Centre is { } b ? SkyPointings.Separation(a.Ra, a.Dec, b.Ra, b.Dec) : double.MaxValue;
        /// <summary>Closer than a share of the short side of the field: the same framing, allowing for dithering and a night's re-centring.</summary>
        public bool Near(Group other, double share) => Distance(other) <= Math.Clamp(Field(_items[0].Light) * share, 0.05, 1);

        public void Add(Group other) { _items.AddRange(other._items); _centre = null; }

        public TargetGroup Finish(Func<string, string> show)
        {
            var lights = _items.Select(item => item.Light).ToList();
            var written = _items.Where(item => item.Name is not null).GroupBy(item => show(item.Name!), StringComparer.OrdinalIgnoreCase).MaxBy(group => group.Count())?.Key;
            var centre = Centre;
            var sky = written is null && centre is { } at ? TargetCatalog.At(at.Ra, at.Dec) : null;
            var name = written ?? sky?.Designation ?? "";
            return new(TargetName.Key(name) is { Length: > 0 } key ? key : centre is { } place ? string.Create(CultureInfo.InvariantCulture, $"@{place.Ra:0.0}{place.Dec:+0.0;-0.0}") : "",
                name, lights, centre?.Ra, centre?.Dec, sky is not null);
        }

        private static double Field(FrameMetadata light)
        {
            var pixel = light.Headers.GetValueOrDefault("XPIXSZ") is { } value && double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ? size : 0;
            return light.FocalLengthMm.Value is > 0 and var focal && light.Height.Value is > 0 and var height && pixel > 0 ? 2 * Math.Atan(pixel * height / 1000 / (2 * focal)) * 180 / Math.PI : 1;
        }
    }
}

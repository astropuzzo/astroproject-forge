using System.Text.RegularExpressions;
using AstroForge.Core.Models;

namespace AstroForge.Core.Filters;

/// <summary>
/// The filter of frames whose files do not name one, read from the folder they were put in: "FILTER_HOO\DAY_1\LIGHT", "Ha\Flat",
/// "2026-03-29\FLAT\HOO". Without a wheel the capture software leaves the field empty for a night, and people sort those files by hand.
/// A filter written in the file always wins.
/// </summary>
public static partial class FolderFilterResolver
{
    private const int Levels = 6;
    private static readonly HashSet<string> NotFilters = new(StringComparer.OrdinalIgnoreCase)
    {
        "light", "lights", "flat", "flats", "dark", "darks", "bias", "offset", "darkflat", "darkflats", "flatdark", "autorun", "plan", "raw", "images", "immagini", "master", "masters", "day", "night", "notte", "none", "no filter", "nofilter", "senza filtro"
    };

    public static void Apply(IReadOnlyCollection<FrameMetadata> frames)
    {
        var nameless = frames.Where(frame => frame.Kind is FrameKind.Light or FrameKind.Flat && frame.FilterName is { Value: null, HasOverride: false } && frame.RawFilterName is null).ToList();
        if (nameless.Count == 0) return;
        // The names the files of the same folders use: the folder's spelling follows theirs, so "FILTER_SIIOIII" joins the frames that say "SIOIII".
        var labels = frames.Where(frame => frame.Kind is FrameKind.Light or FrameKind.Flat).Select(frame => (frame.RawFilterName ?? frame.FilterName.Value)?.Trim()).OfType<string>().Where(name => name.Length > 0)
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()).Select(group => group.Key).ToList();
        // Flats with no filter next to Flats that name it are not more of the same: they were shot with the filter out.
        var flats = frames.Where(frame => frame.Kind == FrameKind.Flat && frame.FilterName.Value is not null).Select(frame => (Path.GetDirectoryName(frame.Path) ?? "", frame.FilterName.Value!)).ToHashSet();
        // "L" and "B" alone are as likely Lights and Bias; next to "R" and "G" they are luminance and blue.
        var folders = nameless.SelectMany(frame => (Path.GetDirectoryName(frame.Path) ?? "").Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var letters = folders.Contains("R") && folders.Contains("G");
        var known = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var frame in nameless)
        {
            var (own, folder) = (Path.GetDirectoryName(frame.Path) ?? "", Path.GetDirectoryName(frame.Path));
            for (var level = 0; level < Levels && !string.IsNullOrEmpty(folder); level++, folder = Path.GetDirectoryName(folder))
            {
                var name = Path.GetFileName(folder);
                if (name.Length == 0) break;
                if (!known.TryGetValue(name, out var filter)) known[name] = filter = FilterOf(name, labels, letters);
                if (filter is null) continue;
                if (frame.Kind == FrameKind.Flat && flats.Contains((own, filter))) break;
                frame.FilterName.SetOriginal(filter, MetadataSource.Inferred);
                break;
            }
        }
    }

    /// <summary>
    /// Frames whose file names one filter and whose folder, sorted by hand, names another: a wheel turned without telling the computer, or a file
    /// in the wrong place. Only the person knows which, so it is worth asking.
    /// </summary>
    public static IReadOnlyList<FilterDoubt> Doubts(IReadOnlyCollection<FrameMetadata> frames)
    {
        var labels = frames.Where(frame => frame.Kind is FrameKind.Light or FrameKind.Flat).Select(Written).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var known = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? Said(FrameMetadata frame)
        {
            // Only a folder that says "filter": the "HOO" N.I.N.A. makes by itself repeats what is in the file.
            var folder = Path.GetDirectoryName(frame.Path);
            for (var level = 0; level < Levels && !string.IsNullOrEmpty(folder); level++, folder = Path.GetDirectoryName(folder))
            {
                var name = Path.GetFileName(folder);
                if (!SaidRegex().IsMatch(name)) continue;
                if (!known.TryGetValue(name, out var filter)) known[name] = filter = FilterOf(name, labels);
                return filter;
            }
            return null;
        }
        return frames.Where(frame => frame is { Kind: FrameKind.Light or FrameKind.Flat, IsMaster: false, FilterName.HasOverride: false } && Written(frame) is not null)
            .Select(frame => (Frame: frame, Written: Written(frame)!, Folder: Said(frame))).Where(item => item.Folder is not null && !Same(item.Folder, item.Written))
            .GroupBy(item => (item.Written, item.Folder, item.Frame.Kind, Night: item.Frame.SessionId.Value))
            .Select(group => new FilterDoubt(group.Key.Kind, group.Key.Night, group.Key.Written, group.Key.Folder!, group.Select(item => item.Frame).ToList())).ToList();

        static string? Written(FrameMetadata frame) => frame.FilterName.OriginalSource == MetadataSource.Inferred ? null : (frame.RawFilterName ?? frame.FilterName.Value)?.Trim() is { Length: > 0 } name ? name : null;
        static bool Same(string left, string right) => FilterRecognizer.Normalize(left) == FilterRecognizer.Normalize(right)
            || FilterRecognizer.Recognize(left, true) is { Lines.Count: > 0 } a && FilterRecognizer.Recognize(right, true) is { } b && a.Lines.SequenceEqual(b.Lines);
    }

    private static string? FilterOf(string folder, IReadOnlyList<string> labels, bool letters = false)
    {
        var said = SaidRegex().Match(folder);
        var token = (said.Success ? said.Groups[1].Value : folder).Trim();
        if (token.Length == 0 || NotFilters.Contains(token)) return null;
        // "Filtro 3" is the name of a slot, not filter number three.
        if (said.Success && token.All(char.IsDigit)) token = folder;
        if (labels.FirstOrDefault(label => FilterRecognizer.Normalize(label) == FilterRecognizer.Normalize(token)) is { } same) return same;
        var identity = FilterRecognizer.Recognize(token, true);
        var real = identity.IsRecognized && identity.Kind != FilterKind.None;
        if (!said.Success && !(real && (IsWhole(token, identity) || letters && token.Length == 1))) return null;
        if (real)
        {
            var alike = labels.Where(label => FilterRecognizer.Recognize(label, true) is { IsRecognized: true } other && other.Kind == identity.Kind && other.Lines.Count > 0 && other.Lines.SequenceEqual(identity.Lines)).ToList();
            if (alike.Count == 1) return alike[0];
        }
        return token;
    }

    /// <summary>
    /// Without the word "filter" a folder counts only when its whole name is one. "S2" and "N2" are a session and a night, "Moon" and "Deep Sky" what was
    /// shot, and "D2" the second day rather than the Askar.
    /// </summary>
    private static bool IsWhole(string token, FilterIdentity identity)
    {
        var plain = FilterRecognizer.Normalize(token).Replace(" ", "");
        return WholeRegex().IsMatch(plain) || plain.Length > 2 && identity.Product is { } product && FilterRecognizer.IsNameOf(token, product);
    }

    [GeneratedRegex(@"^(?:ha|halpha|oiii|o3|sii|hb|hbeta|nii|hoo|sho|hso|hos|soo|sioiii|siioiii|soiii|haoiii|hoiii|dualband|duoband|triband|tribanda|quad|quadband|quadribanda|lum|luminance|luminanza|red|green|blue|rosso|verde|blu)(?:\d+nm)?$")]
    private static partial Regex WholeRegex();
    [GeneratedRegex(@"^(?:filter|filtro|filt)[\s_\-]+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SaidRegex();
}

/// <summary>A night's frames that say one filter and are kept under another.</summary>
public sealed record FilterDoubt(FrameKind Kind, string? Night, string Written, string Folder, IReadOnlyList<FrameMetadata> Frames);

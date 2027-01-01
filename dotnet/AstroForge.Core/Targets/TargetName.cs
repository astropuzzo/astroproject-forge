using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AstroForge.Core.Targets;

/// <summary>Names of objects as people and capture programs write them: "m51", "M 51" and "Messier 51" are one object.</summary>
public static partial class TargetName
{
    private static readonly (string Key, string Shown)[] Prefixes =
    [
        ("messier", "M"), ("m", "M"), ("ngc", "NGC"), ("ic", "IC"), ("sh2", "Sh2"), ("sh 2", "Sh2"), ("sharpless 2", "Sh2"), ("sharpless", "Sh2"), ("vdb", "vdB"), ("ldn", "LDN"),
        ("lbn", "LBN"), ("barnard", "B"), ("b", "B"), ("abell", "Abell"), ("ugc", "UGC"), ("arp", "Arp"), ("ctb", "CTB"), ("wr", "WR"), ("pgc", "PGC"), ("caldwell", "Caldwell")
    ];
    /// <summary>Catalogues as they are left when the numbers after them are cut off, the ones above included.</summary>
    private static readonly HashSet<string> Catalogues = [.. Prefixes.Select(prefix => prefix.Key), "sh", "c", "cr", "collinder", "mel", "melotte", "tr", "trumpler", "stock", "gum", "rcw", "ced", "cederblad", "hcg", "hickson", "pk", "dwb", "simeis"];
    private static readonly HashSet<string> Filler = ["nebulosa", "nebula", "galassia", "galassie", "galaxy", "galaxies", "ammasso", "cluster", "the", "di", "del", "della", "dell", "dei", "d", "of", "s", "che"];
    /// <summary>What capture programs write when nobody named the target.</summary>
    private static readonly HashSet<string> Placeholders = ["target", "snapshot", "untitled", "sequence", "light", "lights", "preview", "unknown", "none", "object", "flatwizard", "default", "test"];
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Common = new(CommonNames);

    public static bool IsPlaceholder(string? name) => string.IsNullOrWhiteSpace(name) || Placeholders.Contains(Words(name));

    /// <summary>The same text for every way of writing an object's name; empty when there is no name.</summary>
    public static string Key(string? name)
    {
        if (IsPlaceholder(name)) return "";
        var words = Words(Parts(name!).Whole);
        if (Designation(words) is { } designation) return Compact(designation);
        var bare = Bare(words);
        // "M 81-82" is not M 8182.
        return Common.Value.TryGetValue(bare, out var known) ? Compact(known) : Compact(TwoNumbersRegex().Replace(words, "+"));
    }

    /// <summary>As <see cref="Key"/>, with the panels of a mosaic kept apart: they are one project, and different fields.</summary>
    internal static string FieldKey(string? name) => Key(name) is { Length: > 0 } key ? Parts(name!).Panel is { } panel ? $"{key}|{Words(panel)}" : key : "";

    /// <summary>The name to show: catalogue designations in their usual form, anything else as it was written, without the panel of a mosaic.</summary>
    public static string Display(string name)
    {
        var whole = Parts(name).Whole;
        return Designation(Words(whole)) ?? whole;
    }

    /// <summary>A name and the panel of a mosaic after it. The numbers stay when only a catalogue would be left without them: "M 65-66" is a pair of galaxies.</summary>
    private static (string Whole, string? Panel) Parts(string name)
    {
        name = name.Trim();
        if (PanelRegex().Match(name) is not { Success: true } panel) return (name, null);
        var whole = name[..panel.Index].Trim();
        return whole.Length == 0 || Catalogues.Contains(Words(whole)) ? (name, null) : (whole, panel.Value);
    }

    private static string? Designation(string words)
    {
        foreach (var (key, shown) in Prefixes)
            if (words.StartsWith(key, StringComparison.Ordinal) && NumberRegex().Match(words[key.Length..]) is { Success: true } number)
                return $"{shown} {number.Groups[1].Value}";
        return null;
    }

    private static string Words(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var letter in name.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) text.Append(char.IsLetterOrDigit(letter) ? letter : ' ');
        return string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Bare(string words) => string.Join(' ', words.Split(' ').Where(word => !Filler.Contains(word)));
    private static string Compact(string text) => text.Replace(" ", "").ToLowerInvariant();

    private static IReadOnlyDictionary<string, string> CommonNames()
    {
        var found = new Dictionary<string, string?>();
        foreach (var target in TargetCatalog.All)
            foreach (var bare in new[] { target.Italian, target.English }.OfType<string>().Select(name => Bare(Words(name))).Where(name => name.Length > 0).Distinct())
                // A name two objects share (the Medusa, the Butterfly) tells neither.
                found[bare] = found.ContainsKey(bare) && found[bare] != target.Designation ? null : target.Designation;
        return found.Where(item => item.Value is not null).ToDictionary(item => item.Key, item => item.Value!);
    }

    [GeneratedRegex(@"^ ?0*([1-9]\d{0,5})$")]
    private static partial Regex NumberRegex();
    [GeneratedRegex(@"(?<=\d) (?=\d)")]
    private static partial Regex TwoNumbersRegex();
    // N.I.N.A. "M 31 Panel 2", ASIAIR "M 31_1-2", Telescopius "M31 - Pane 3", and the "P2" people type.
    [GeneratedRegex(@"(?:[\s_\-]+(?:panel|pane|pannello|riquadro|mosaic|mosaico|tile)[\s_\-]*\d+(?:[\s_\-x]\d+)?|[\s_]\d{1,2}-\d{1,2}|[\s_\-]+p\d{1,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex PanelRegex();
}

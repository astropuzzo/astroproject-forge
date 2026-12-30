using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.Filters;
using AstroForge.Core.Matching;
using AstroForge.Core.Models;
using Avalonia.Media;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>One thing that could calibrate a row, with the reason when it cannot.</summary>
public sealed record Candidate(FrameMetadata Frame, string Title, string Detail, bool Fits, bool Chosen);

public sealed record CalibrationCell(NightRow Row, FrameKind Kind, string Text, bool NeedsYou, string Tip)
{
    public bool Settled => !NeedsYou;
}

/// <summary>A night in one filter and exposure: what a person thinks of as "the session", and one line of the table.</summary>
public sealed class NightRow
{
    private readonly ProjectSession _session;
    public IReadOnlyList<LightCalibrationAnalysis> Items { get; }
    public IReadOnlyList<FrameMetadata> Lights { get; }

    private NightRow(ProjectSession session, IReadOnlyList<LightCalibrationAnalysis> items)
    {
        _session = session;
        Items = items;
        Lights = items.Select(item => item.Light).ToList();
        var first = Lights[0];
        var kept = Lights.Count(light => !session.IsExcluded(light));
        var identity = session.FilterOf(first);
        Included = kept > 0;
        Night = UiFormat.Night(first.SessionId.Value);
        IsNew = session.Existing is not null && Lights.Any(session.IsNew);
        Filter = (first.FilterName.HasOverride ? first.FilterName.Value : first.RawFilterName ?? first.FilterName.Value) ?? T("Nessun filtro", "No filter");
        FilterDetail = first.FilterName.Value is null ? "" : identity.NeedsConfirmation ? T("Quale filtro è?", "Which filter is it?") : identity.Product is null ? "" : identity.DisplayName;
        FilterUnknown = first.FilterName.Value is not null && identity.NeedsConfirmation;
        Swatch = SwatchOf(identity);
        var exposure = first.ExposureSeconds.Value ?? 0;
        Count = $"{(kept == Lights.Count || kept == 0 ? Lights.Count : $"{kept}/{Lights.Count}")} × {UiFormat.Number(exposure)} s";
        Seconds = exposure * (kept == 0 ? Lights.Count : kept);
        Total = UiFormat.Duration(Seconds);
        Flat = CellOf(FrameKind.Flat, items.Select(item => item.Flat).ToList());
        Dark = CellOf(FrameKind.Dark, items.Select(item => item.Dark).ToList());
        Bias = CellOf(FrameKind.Bias, items.Select(item => item.Bias).ToList());
        Spoken = $"{Night}, {Filter}, {Count}";
    }

    public bool Included { get; }
    public double Opacity => Included ? 1 : 0.45;
    public string Night { get; }
    public bool IsNew { get; }
    public string NewLabel => T("nuova", "new");
    public string Filter { get; }
    public string FilterDetail { get; }
    public bool HasFilterDetail => FilterDetail.Length > 0;
    public bool FilterUnknown { get; }
    public IReadOnlyList<IBrush> Swatch { get; }
    public string Count { get; }
    public string Total { get; }
    public double Seconds { get; }
    /// <summary>Length of the row's bar: the longest night fills the column.</summary>
    public double BarWidth { get; private set; }
    public string Key => $"{Lights[0].SessionId.Value}|{Filter}|{Lights[0].ExposureSeconds.Value:0}";
    public CalibrationCell Flat { get; }
    public CalibrationCell Dark { get; }
    public CalibrationCell Bias { get; }
    public string Spoken { get; }

    public static IReadOnlyList<NightRow> Build(ProjectSession session)
    {
        var rows = session.Lights
            .GroupBy(item => (Night: item.Light.SessionId.Value ?? "", Filter: item.Light.FilterName.Value ?? "", Exposure: Math.Round(item.Light.ExposureSeconds.Value ?? 0, 1), Camera: item.Light.Camera.Value ?? "", Focal: Math.Round(item.Light.FocalLengthMm.Value ?? 0)))
            .OrderByDescending(group => group.Key.Night, StringComparer.Ordinal).ThenBy(group => group.Key.Filter, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Key.Exposure)
            .Select(group => new NightRow(session, group.OrderBy(item => item.Light.CapturedAt.Value).ToList())).ToList();
        var longest = rows.Count == 0 ? 1 : Math.Max(1, rows.Max(row => row.Seconds));
        foreach (var row in rows) row.BarWidth = Math.Max(3, row.Seconds / longest * 384);
        return rows;
    }

    private CalibrationCell CellOf(FrameKind kind, IReadOnlyList<MatchResult> results)
    {
        var open = results.Where(result => !result.IsAccepted).ToList();
        if (open.Count > 0)
        {
            var choose = open.Any(result => result.Candidates.Any(candidate => candidate.Compatible && candidate.MissingRequired.Count == 0));
            var part = open.Count == results.Count ? "" : $" ({open.Count}/{results.Count})";
            return new(this, kind, (choose ? T($"Scegli {kind}", $"Choose {kind}") : T($"Manca {kind}", $"{kind} missing")) + part, true,
                choose ? T("Più di uno va bene: scegli quale usare", "More than one fits: choose which to use") : T("Apri per sapere perché", "Open to see why"));
        }
        var frames = results.Select(result => result.Selected!.Frame).Distinct().ToList();
        var text = kind switch
        {
            FrameKind.Flat => $"{Items.Select(item => item.FlatGroup).OfType<CalibrationGroup>().Distinct().Sum(group => group.Frames.Count)} Flat",
            FrameKind.Dark when Items.Select(item => item.DarkSet).OfType<CalibrationGroup>().Distinct().Sum(set => set.Frames.Count) is > 0 and var subs => $"{subs} Dark",
            FrameKind.Dark => frames[0].EffectiveTemperatureC is { } temperature ? $"Dark {UiFormat.Celsius(temperature)}" : "Dark",
            _ when results[0].RequestedKind == FrameKind.DarkFlat => "Dark Flat",
            _ when Items.Select(item => item.BiasSet).OfType<CalibrationGroup>().Distinct().Sum(set => set.Frames.Count) is > 0 and var subs => $"{subs} Bias",
            _ => "Bias"
        };
        return new(this, kind, text, false, string.Join('\n', frames.Select(frame => frame.FileName).Take(4)));
    }

    /// <summary>Everything on hand for a cell: what fits first, then the nearest misses with what is different.</summary>
    public IReadOnlyList<Candidate> CandidatesFor(FrameKind kind)
    {
        var results = Items.Select(item => kind switch { FrameKind.Flat => item.Flat, FrameKind.Dark => item.Dark, _ => item.Bias }).ToList();
        var result = results.FirstOrDefault(item => !item.IsAccepted) ?? results[0];
        var light = Items[results.IndexOf(result)].Light;
        return result.Candidates
            .Select(candidate =>
            {
                var different = Differences(light, candidate.Frame, result.RequestedKind);
                var fits = candidate.Compatible && candidate.MissingRequired.Count == 0;
                var detail = fits ? candidate.Frame.FileName
                    : different.Count > 0 ? string.Join(" · ", different)
                    : T($"dati mancanti nel file: {Names(candidate.MissingRequired)}", $"missing in the file: {Names(candidate.MissingRequired)}");
                return (Candidate: new Candidate(candidate.Frame, TitleOf(candidate.Frame, kind), detail, fits, ReferenceEquals(result.Selected?.Frame, candidate.Frame)), Misses: different.Count);
            })
            .OrderByDescending(item => item.Candidate.Chosen).ThenByDescending(item => item.Candidate.Fits).ThenBy(item => item.Misses).ThenBy(item => item.Candidate.Title, StringComparer.CurrentCulture)
            .Select(item => item.Candidate).Take(8).ToList();
    }

    /// <summary>The files behind a candidate: a Flat stands for its whole set.</summary>
    public IReadOnlyList<FrameMetadata> FramesOf(FrameKind kind, FrameMetadata frame) =>
        kind == FrameKind.Flat && _session.Analysis?.FlatGroups.FirstOrDefault(group => ReferenceEquals(group.Representative, frame)) is { } set ? set.Frames.ToList() : [frame];

    private static string Names(IEnumerable<string> fields) => string.Join(", ", fields.Select(field => field switch
    {
        "temperatura" => T("temperatura", "temperature"), "esposizione" => T("esposizione", "exposure"), "filtro" => T("filtro", "filter"),
        "larghezza" => T("larghezza", "width"), "altezza" => T("altezza", "height"), _ => field
    }));

    private string TitleOf(FrameMetadata frame, FrameKind kind)
    {
        if (kind == FrameKind.Flat)
        {
            var frames = _session.Analysis?.FlatGroups.FirstOrDefault(group => ReferenceEquals(group.Representative, frame))?.Frames.Count ?? 1;
            return $"{UiFormat.Night(frame.SessionId.Value)} · {frame.FilterName.Value ?? T("senza filtro", "no filter")} · {frames} Flat";
        }
        var parts = new List<string>();
        if (kind == FrameKind.Dark && frame.ExposureSeconds.Value is { } exposure) parts.Add($"{UiFormat.Number(exposure)} s");
        if (frame.EffectiveTemperatureC is { } temperature) parts.Add(UiFormat.Celsius(temperature));
        if (frame.Gain.Value is { } gain) parts.Add($"gain {UiFormat.Number(gain)}");
        if (frame.Offset.Value is { } offset) parts.Add($"offset {UiFormat.Number(offset)}");
        return parts.Count == 0 ? frame.FileName : string.Join(" · ", parts);
    }

    private static List<string> Differences(FrameMetadata light, FrameMetadata other, FrameKind kind)
    {
        var list = new List<string>();
        void Compare(string name, double? mine, double? theirs, double tolerance, string unit = "")
        {
            if (mine is { } a && theirs is { } b && Math.Abs(a - b) > tolerance) list.Add(T($"{name} {UiFormat.Number(b)}{unit}, serve {UiFormat.Number(a)}{unit}", $"{name} {UiFormat.Number(b)}{unit}, needs {UiFormat.Number(a)}{unit}"));
        }
        if (light.Camera.Value is { } camera && other.Camera.Value is { } otherCamera && !string.Equals(camera, otherCamera, StringComparison.OrdinalIgnoreCase)) list.Add(T($"altra camera ({otherCamera})", $"another camera ({otherCamera})"));
        if (kind == FrameKind.Flat && !string.Equals(light.FilterName.Value ?? "", other.FilterName.Value ?? "", StringComparison.OrdinalIgnoreCase)) list.Add(T("altro filtro", "another filter"));
        Compare("gain", light.Gain.Value, other.Gain.Value, 0);
        Compare("offset", light.Offset.Value, other.Offset.Value, 0);
        Compare("binning", light.XBin.Value, other.XBin.Value, 0);
        if (light.Width.Value != other.Width.Value || light.Height.Value != other.Height.Value) list.Add(T($"dimensioni {other.Width.Value}×{other.Height.Value}", $"size {other.Width.Value}×{other.Height.Value}"));
        if (kind == FrameKind.Dark)
        {
            Compare(T("esposizione", "exposure"), light.ExposureSeconds.Value, other.ExposureSeconds.Value, 0.5, " s");
            Compare(T("temperatura", "temperature"), light.EffectiveTemperatureC, other.EffectiveTemperatureC, 2, " °C");
        }
        if (kind == FrameKind.Flat && light.FocalLengthMm.Value is { } focal) Compare(T("focale", "focal length"), focal, other.FocalLengthMm.Value, focal * 0.01, " mm");
        return list;
    }

    private static IReadOnlyList<IBrush> SwatchOf(FilterIdentity identity)
    {
        static IBrush Of(string hex) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(hex));
        if (identity.Lines.Count > 0)
            return identity.Lines.OrderByDescending(line => line.WavelengthNm).Select(line => Of(line.Name switch { "SII" => "#B8433F", "Hα" or "NII" => "#E8604F", "OIII" => "#46C2B0", _ => "#5B9BE6" })).Distinct().ToList();
        return [Of((identity.Product?.Channel ?? identity.DisplayName) switch { "R" => "#E8604F", "G" => "#5DB075", "B" => "#5B9BE6", "L" => "#D5D8DC", _ => "#7C828A" })];
    }
}

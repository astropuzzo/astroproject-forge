using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.Core.Matching;
using AstroForge.Core.Models;
using Avalonia.Media;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>One thing that could calibrate a row, with the reason when it cannot.</summary>
/// <param name="OtherName">It fits in everything but the name of the filter.</param>
public sealed record Candidate(FrameMetadata Frame, string Title, string Detail, bool Fits, bool Chosen, bool OtherName = false);

/// <param name="Text">Short, for the table.</param>
/// <param name="Value">What is used, in full.</param>
/// <param name="Why">What it has in common with the Lights, or what to do about it.</param>
public sealed record CalibrationCell(NightRow Row, FrameKind Kind, string Text, string Value, string Why, bool NeedsYou, string Tip)
{
    public string Name => Kind.ToString();
    public bool Settled => !NeedsYou;
}

/// <summary>A night in one filter and exposure: what a person thinks of as "the session", and one line of the list.</summary>
public sealed class NightRow
{
    private readonly ProjectSession _session;
    /// <summary>The frames in the project, or all of them when the whole night is left out.</summary>
    public IReadOnlyList<LightCalibrationAnalysis> Items { get; }
    public IReadOnlyList<FrameMetadata> Lights { get; }
    public FilterIdentity Identity { get; }

    private NightRow(ProjectSession session, IReadOnlyList<LightCalibrationAnalysis> items)
    {
        _session = session;
        Lights = items.Select(item => item.Light).ToList();
        var light = Lights[0];
        var kept = Lights.Count(item => !session.IsExcluded(item));
        // Frames left out ask for nothing.
        Items = items = kept == 0 ? items : items.Where(item => !session.IsExcluded(item.Light)).ToList();
        Identity = session.FilterOf(light);
        Included = kept > 0;
        Night = UiFormat.Night(light.SessionId.Value);
        IsNew = session.Existing is not null && Lights.Any(session.IsNew);
        Filter = (light.FilterName.HasOverride ? light.FilterName.Value : light.RawFilterName ?? light.FilterName.Value) ?? T("Nessun filtro", "No filter");
        FilterUnknown = light.FilterName.Value is not null && Identity.NeedsConfirmation;
        FilterDetail = light.FilterName.Value is null ? "" : FilterUnknown ? T("Quale filtro è?", "Which filter is it?") : Identity.Product is null ? "" : Identity.DisplayName;
        Swatch = SwatchOf(Identity);
        var exposure = light.ExposureSeconds.Value ?? 0;
        Count = $"{(kept == Lights.Count || kept == 0 ? Lights.Count : $"{kept}/{Lights.Count}")} × {UiFormat.Seconds(exposure)}";
        Seconds = exposure * (kept == 0 ? Lights.Count : kept);
        Total = UiFormat.Duration(Seconds);
        Flat = CellOf(FrameKind.Flat, items.Select(item => item.Flat).ToList());
        Dark = CellOf(FrameKind.Dark, items.Select(item => item.Dark).ToList());
        Bias = CellOf(FrameKind.Bias, items.Select(item => item.Bias).ToList());
        Cells = [Flat, Dark, Bias];
        Spoken = $"{Night}, {Filter}, {Count}";
    }

    public bool Included { get; }
    public double Opacity => Included ? 1 : 0.5;
    public string Night { get; }
    public bool IsNew { get; }
    public string NewLabel => T("nuova", "new");
    public string Filter { get; }
    public string FilterDetail { get; }
    public string FilterFull => FilterDetail.Length == 0 || FilterDetail == Filter ? Filter : FilterUnknown ? FilterDetail : $"{Filter}, {FilterDetail}";
    public bool FilterUnknown { get; }
    public IReadOnlyList<IBrush> Swatch { get; }
    public string Count { get; }
    public string Total { get; }
    public double Seconds { get; }
    /// <summary>The focal length these frames were shot at: the corrected one when the person corrected it.</summary>
    public string Focal => (GearOf(_session, Lights[0])?.FocalMm ?? Lights[0].FocalLengthMm.Value) is { } focal ? $"{UiFormat.Number(focal, "0")} mm" : "";

    /// <summary>The camera and telescope a frame was shot with, among those of the project.</summary>
    public static InstrumentProfile? GearOf(ProjectSession session, FrameMetadata light)
    {
        var camera = PhysicalFilterResolver.CameraKey(light);
        var mine = session.Gear.Where(gear => string.Equals(gear.CameraKey, camera, StringComparison.OrdinalIgnoreCase)).ToList();
        return light.FocalLengthMm.Value is { } focal ? mine.MinBy(gear => Math.Abs((gear.HeaderFocalMm ?? focal) - focal)) : mine.FirstOrDefault();
    }
    public string Key => $"{Lights[0].SessionId.Value}|{Filter}|{Lights[0].ExposureSeconds.Value:0}|{Lights[0].FocalLengthMm.Value:0}|{Lights[0].Camera.Value}";
    public CalibrationCell Flat { get; }
    public CalibrationCell Dark { get; }
    public CalibrationCell Bias { get; }
    public IReadOnlyList<CalibrationCell> Cells { get; }
    /// <summary>What is missing, on the closed line: a night with everything in order says nothing.</summary>
    public IReadOnlyList<CalibrationCell> Open => Cells.Where(cell => cell.NeedsYou).ToList();
    public bool HasOpen => FilterUnknown || Open.Count > 0;
    public string Spoken { get; }
    /// <summary>What the files say about how they were shot.</summary>
    public string DataText
    {
        get
        {
            string? One(Func<FrameMetadata, double?> of, Func<double, string> write) => Lights.Select(of).Distinct().Take(2).ToList() is [{ } only] ? write(only) : Lights.Any(light => of(light) is not null) ? T("misti", "mixed") : null;
            var parts = new List<string?> { One(light => light.Gain.Value, value => $"gain {UiFormat.Number(value)}"), One(light => light.Offset.Value, value => $"offset {UiFormat.Number(value)}"), One(light => light.EffectiveTemperatureC is { } temperature ? Math.Round(temperature) : null, UiFormat.Celsius) };
            return string.Join(", ", parts.OfType<string>()) is { Length: > 0 } text ? text : T("i file non dicono nulla", "the files do not say");
        }
    }

    public static IReadOnlyList<NightRow> Build(ProjectSession session) => session.Lights
        .GroupBy(item => (Night: item.Light.SessionId.Value ?? "", Filter: item.Light.FilterName.Value ?? "", Exposure: Math.Round(item.Light.ExposureSeconds.Value ?? 0, 1), Camera: item.Light.Camera.Value ?? "", Focal: Math.Round(item.Light.FocalLengthMm.Value ?? 0)))
        .OrderByDescending(group => group.Key.Night, StringComparer.Ordinal).ThenBy(group => group.Key.Filter, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Key.Exposure)
        .Select(group => new NightRow(session, group.OrderBy(item => item.Light.CapturedAt.Value).ThenBy(item => item.Light.Path, StringComparer.OrdinalIgnoreCase).ToList())).ToList();

    private CalibrationCell CellOf(FrameKind kind, IReadOnlyList<MatchResult> results)
    {
        var open = results.Where(result => !result.IsAccepted).ToList();
        if (open.Count > 0)
        {
            var choose = open.Any(result => result.Candidates.Any(candidate => candidate.Compatible && candidate.MissingRequired.Count == 0));
            var some = open.Count < results.Count;
            var said = choose ? T($"Scegli {kind}", $"Choose {kind}") + (some ? T($" per {open.Count}", $" for {open.Count}") : "")
                : some ? T($"{open.Count} senza {kind}", $"{open.Count} without {kind}") : T($"Manca {kind}", $"{kind} missing");
            var why = choose ? T("Più di uno va bene: scegli quale usare", "More than one fits: choose which to use") : T("Apri per vedere i più vicini e che cosa li distingue", "Open to see the nearest ones and how they differ");
            var full = some && !choose ? T($"{UiFormat.Count(open.Count, "posa", "pose")} senza {kind}", $"{UiFormat.Count(open.Count, "frame", "frames")} without {kind}") : said;
            return new(this, kind, said, full, why, true, why);
        }
        var index = results.ToList().FindIndex(result => result.Selected is not null);
        var frames = results.Select(result => result.Selected!.Frame).Distinct().ToList();
        var used = frames[0];
        int Subs(Func<LightCalibrationAnalysis, CalibrationGroup?> of) => Items.Select(of).OfType<CalibrationGroup>().Distinct().Sum(group => group.Frames.Count);
        var (text, value) = kind switch
        {
            FrameKind.Flat => ($"{Subs(item => item.FlatGroup)}, {UiFormat.Night(used.SessionId.Value)}", used.IsMaster ? T($"Master Flat del {UiFormat.Night(used.SessionId.Value)}", $"Master Flat, {UiFormat.Night(used.SessionId.Value)}")
                : T($"{Subs(item => item.FlatGroup)} Flat del {UiFormat.Night(used.SessionId.Value)}", $"{Subs(item => item.FlatGroup)} Flats, {UiFormat.Night(used.SessionId.Value)}")),
            FrameKind.Dark => (ShortDark(used), Subs(item => item.DarkSet) is > 0 and var subs ? $"{subs} Dark, {TitleOf(used, kind)}" : $"Master Dark, {TitleOf(used, kind)}"),
            _ when results[0].RequestedKind == FrameKind.DarkFlat => ("Dark Flat", $"Dark Flat, {TitleOf(used, FrameKind.Dark)}"),
            _ => (used.Gain.Value is { } gain ? $"gain {UiFormat.Number(gain)}" : "Bias", Subs(item => item.BiasSet) is > 0 and var subs ? $"{subs} Bias, {TitleOf(used, kind)}" : $"Master Bias, {TitleOf(used, kind)}")
        };
        if (frames.Count > 1) value += T($", e altri {frames.Count - 1}", $", and {frames.Count - 1} more");
        return new(this, kind, text, value, WhyOf(Items[index].Light, used, results[0].RequestedKind, kind), false, string.Join('\n', frames.Select(frame => frame.FileName).Take(4)));
    }

    private static string ShortDark(FrameMetadata dark) => string.Join(", ", new[] { dark.ExposureSeconds.Value is { } exposure ? $"{UiFormat.Seconds(exposure)}" : null, dark.EffectiveTemperatureC is { } temperature ? UiFormat.Celsius(Math.Round(temperature)) : null }.OfType<string>()) is { Length: > 0 } text ? text : "Dark";

    /// <summary>How far the camera was turned between a Light and its Flat; null when one of them does not say.</summary>
    internal static double? Turned(FrameMetadata light, FrameMetadata flat)
    {
        // Exactly 0 is what N.I.N.A. writes with the rotator off: no angle at all, as the matcher takes it.
        if (light.RotatorAngleDeg.Value is not { } turn || flat.RotatorAngleDeg.Value is not { } other || turn == 0 || other == 0) return null;
        // Half a turn is the other side of the meridian: the same Flat serves both.
        var apart = Math.Abs(turn - other) % 180;
        return Math.Min(apart, 180 - apart);
    }
    internal static string TurnedText(double apart) => T($"camera ruotata di {UiFormat.Number(apart, "0.#")}°", $"camera turned by {UiFormat.Number(apart, "0.#")}°");

    /// <summary>The reason in a few words: what is the same, and the one thing worth checking when something is not.</summary>
    private static string WhyOf(FrameMetadata light, FrameMetadata used, FrameKind requested, FrameKind kind)
    {
        if (kind switch { FrameKind.Flat => light.FlatSetId.HasOverride, FrameKind.Dark => light.ManualDarkPath.HasOverride, _ => light.ManualBiasPath.HasOverride }) return T("Scelto da te", "Your choice");
        var same = new List<string>();
        var differ = new List<string>();
        void Compare(string name, double? mine, double? theirs, double tolerance, Func<double, string> write)
        {
            if (mine is not { } a || theirs is not { } b) return;
            if (Math.Abs(a - b) <= tolerance) same.Add(name); else differ.Add($"{name} {write(b)}");
        }
        if (kind == FrameKind.Flat)
        {
            if (light.FilterName.Value is not null) same.Add(T("filtro", "filter"));
            Compare(T("focale", "focal length"), light.FocalLengthMm.Value, used.FocalLengthMm.Value, (light.FocalLengthMm.Value ?? 0) * 0.01, value => $"{UiFormat.Number(value, "0")} mm");
            if (Turned(light, used) is { } apart) { if (apart <= 0.5) same.Add(T("rotazione", "rotation")); else differ.Add(TurnedText(apart)); }
        }
        if (requested is FrameKind.Dark or FrameKind.DarkFlat && kind == FrameKind.Dark)
        {
            Compare(T("posa", "exposure"), light.ExposureSeconds.Value, used.ExposureSeconds.Value, 0.5, value => $"{UiFormat.Seconds(value)}");
            Compare(T("temperatura", "temperature"), light.EffectiveTemperatureC, used.EffectiveTemperatureC, 0.5, UiFormat.Celsius);
        }
        Compare("gain", light.Gain.Value, used.Gain.Value, 0, value => UiFormat.Number(value));
        if (kind != FrameKind.Flat) Compare("offset", light.Offset.Value, used.Offset.Value, 0, value => UiFormat.Number(value));
        if (kind == FrameKind.Flat && light.SessionId.Value == used.SessionId.Value) same.Add(T("notte", "night"));
        // "Stessa posa, gain e offset": the adjective follows the first word.
        var text = same.Count == 0 ? "" : T(same[0] is "posa" or "temperatura" or "focale" or "rotazione" or "notte" ? "Stessa " : "Stesso ", "Same ") + Join(same);
        return differ.Count == 0 ? text : text.Length == 0 ? string.Join(", ", differ) : $"{text}; {string.Join(", ", differ)}";

        static string Join(List<string> words) => words.Count == 1 ? words[0] : $"{string.Join(", ", words.Take(words.Count - 1))} {T("e", "and")} {words[^1]}";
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
                // Flats shot with the name of the filter before still on, or with none: the person knows, and one click is enough to say it.
                var (mine, written) = (light.FilterName.Value, candidate.Frame.FilterName.Value);
                var renamed = kind == FrameKind.Flat && !fits && different.Count == 1 && mine is not null && !string.Equals(mine, written, StringComparison.OrdinalIgnoreCase) && candidate.MissingRequired.All(field => field == "filtro");
                return (Candidate: new Candidate(candidate.Frame, TitleHere(candidate.Frame, kind), !renamed ? detail
                    : written is null ? T($"Il file non dice il filtro. Usali come {mine}", $"The file does not say the filter. Use them as {mine}") : T($"Il file dice {written}. Usali come {mine}", $"The file says {written}. Use them as {mine}"),
                    fits, ReferenceEquals(result.Selected?.Frame, candidate.Frame), renamed), Misses: different.Count + candidate.MissingRequired.Count, Files: FramesOf(kind, candidate.Frame).Count);
            })
            .OrderByDescending(item => item.Candidate.Chosen).ThenByDescending(item => item.Candidate.Fits).ThenBy(item => item.Misses).ThenByDescending(item => item.Files).ThenBy(item => item.Candidate.Title, StringComparer.CurrentCulture)
            // The same master in two folders is one choice, not two.
            .Select(item => item.Candidate).DistinctBy(item => (item.Title, item.Detail)).Take(8).ToList();
    }

    /// <summary>What the frame that waits asks for, and the one thing that explains why nothing fits: a sensor that was not being cooled.</summary>
    public string? Asked(FrameKind kind)
    {
        if (kind == FrameKind.Flat || Items.FirstOrDefault(item => !(kind == FrameKind.Dark ? item.Dark : item.Bias).IsAccepted)?.Light is not { } light) return null;
        var asked = T($"Serve: {TitleOf(light, kind)}.", $"Needed: {TitleOf(light, kind)}.");
        return light.SensorTemperatureC.Value is { } sensor && light.SetTemperatureC.Value is { } set && Math.Abs(sensor - set) > 3
            ? asked + T($" Il sensore era a {UiFormat.Celsius(Math.Round(sensor))}: non era raffreddato.", $" The sensor was at {UiFormat.Celsius(Math.Round(sensor))}: it was not being cooled.") : asked;
    }

    /// <summary>What a choice is for: the frames that wait for it, or the whole night when nothing waits. The ones already settled keep what they have.</summary>
    public IReadOnlyList<FrameMetadata> Asking(FrameKind kind) => Items.Where(item => !(kind switch { FrameKind.Flat => item.Flat, FrameKind.Dark => item.Dark, _ => item.Bias }).IsAccepted).Select(item => item.Light).ToList() is { Count: > 0 } open ? open : Lights;

    /// <summary>The files behind a candidate: a Flat stands for its whole set.</summary>
    public IReadOnlyList<FrameMetadata> FramesOf(FrameKind kind, FrameMetadata frame) =>
        kind == FrameKind.Flat && _session.Analysis?.FlatGroups.FirstOrDefault(group => ReferenceEquals(group.Representative, frame)) is { } set ? set.Frames.ToList() : [frame];

    private static string Names(IEnumerable<string> fields) => string.Join(", ", fields.Select(field => field switch
    {
        "temperatura" => T("temperatura", "temperature"), "esposizione" => T("esposizione", "exposure"), "filtro" => T("filtro", "filter"),
        "larghezza" => T("larghezza", "width"), "altezza" => T("altezza", "height"), _ => field
    }));

    private string TitleHere(FrameMetadata frame, FrameKind kind)
    {
        if (kind == FrameKind.Flat)
        {
            var frames = _session.Analysis?.FlatGroups.FirstOrDefault(group => ReferenceEquals(group.Representative, frame))?.Frames.Count ?? 1;
            return $"{UiFormat.Night(frame.SessionId.Value)}, {frame.FilterName.Value ?? T("senza filtro", "no filter")}, {(frame.IsMaster ? "Master Flat" : $"{frames} Flat")}";
        }
        return TitleOf(frame, kind);
    }

    /// <summary>What tells one Dark or Bias from another.</summary>
    internal static string TitleOf(FrameMetadata frame, FrameKind kind)
    {
        var parts = new List<string>();
        if (kind == FrameKind.Dark && frame.ExposureSeconds.Value is { } exposure) parts.Add($"{UiFormat.Seconds(exposure)}");
        if (frame.EffectiveTemperatureC is { } temperature) parts.Add(UiFormat.Celsius(Math.Round(temperature)));
        if (frame.Gain.Value is { } gain) parts.Add($"gain {UiFormat.Number(gain)}");
        if (frame.Offset.Value is { } offset) parts.Add($"offset {UiFormat.Number(offset)}");
        return parts.Count == 0 ? frame.FileName : string.Join(", ", parts);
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

    public static IReadOnlyList<IBrush> SwatchOf(FilterIdentity identity)
    {
        static IBrush Of(string hex) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(hex));
        // One colour for each filter, two-line ones included: it has to be told from the others at a glance, not analysed.
        var lines = identity.Lines.Select(line => line.Name).ToHashSet();
        if (lines.Count > 2) return [Of("#DDBB72")];
        if (lines.Count == 2) return [Of(lines.Contains("SII") ? "#E27A70" : lines.Contains("Hα") ? "#58C4B4" : "#9A8FE0")];
        if (lines.Count == 1) return [Of(lines.Single() switch { "SII" => "#C85A78", "Hα" or "NII" => "#EE6E58", "OIII" => "#4FB9C8", _ => "#6E9BE8" })];
        return [Of((identity.Product?.Channel ?? identity.DisplayName) switch { "R" => "#E8604F", "G" => "#5DB075", "B" => "#5B9BE6", "L" => "#D5D8DC", _ => "#7C828A" })];
    }
}

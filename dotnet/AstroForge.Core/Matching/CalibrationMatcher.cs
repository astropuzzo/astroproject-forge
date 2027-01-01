using AstroForge.Core.Models;

namespace AstroForge.Core.Matching;

public enum MatchStatus
{
    Exact,
    WithinTolerance,
    Ambiguous,
    InsufficientMetadata,
    Missing,
    Incompatible
}

public sealed record CalibrationPolicy(
    double DarkExposureToleranceSeconds = 0.5,
    double TemperatureToleranceC = 2.0,
    double RotatorToleranceDegrees = 0.5,
    double RotatorSlackDegrees = 2,
    double FocalLengthRelativeTolerance = 0.01);

public sealed class MatchCandidate
{
    public required FrameMetadata Frame { get; init; }
    public bool Compatible { get; set; } = true;
    public int Score { get; set; }
    public bool Exact { get; set; } = true;
    /// <summary>How far exposure and temperature sit from the target, in units of their tolerance: 0 is an exact Dark or Bias.</summary>
    public double Deviation { get; set; }
    public List<string> Reasons { get; } = [];
    public List<string> MissingRequired { get; } = [];

    internal MatchCandidate Clone()
    {
        var copy = new MatchCandidate { Frame = Frame, Compatible = Compatible, Score = Score, Exact = Exact, Deviation = Deviation };
        copy.Reasons.AddRange(Reasons);
        copy.MissingRequired.AddRange(MissingRequired);
        return copy;
    }
}

public sealed record MatchResult(FrameKind RequestedKind, MatchStatus Status, MatchCandidate? Selected, IReadOnlyList<MatchCandidate> Candidates)
{
    public bool IsAccepted => Status is MatchStatus.Exact or MatchStatus.WithinTolerance;
}

public static class CalibrationMatcher
{
    public static MatchResult Find(FrameMetadata target, IEnumerable<FrameMetadata> frames, FrameKind requestedKind, CalibrationPolicy? policy = null)
    {
        policy ??= new();
        var evaluated = frames.Where(frame => frame.Kind == requestedKind).Select(frame => Evaluate(target, frame, requestedKind, policy)).ToArray();
        if (evaluated.Length == 0) return new(requestedKind, MatchStatus.Missing, null, []);
        // A candidate with every required field comes before one that only scores higher on bonuses, and between
        // equal scores the Dark or Bias closest in exposure and temperature wins: -10 °C beats -8 °C for a -10 °C Light.
        var compatible = evaluated.Where(candidate => candidate.Compatible)
            .OrderBy(candidate => candidate.MissingRequired.Count > 0).ThenByDescending(candidate => candidate.Score).ThenBy(candidate => candidate.Deviation)
            .ThenBy(candidate => candidate.Frame.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (compatible.Length == 0) return new(requestedKind, MatchStatus.Incompatible, null, evaluated);
        var best = compatible[0];
        var complete = best.MissingRequired.Count == 0;
        if (compatible.Count(candidate => candidate.MissingRequired.Count == 0 == complete && candidate.Score == best.Score && candidate.Deviation - best.Deviation < DeviationTie) > 1)
            return new(requestedKind, MatchStatus.Ambiguous, null, compatible);
        if (!complete) return new(requestedKind, MatchStatus.InsufficientMetadata, null, compatible);
        return new(requestedKind, best.Exact ? MatchStatus.Exact : MatchStatus.WithinTolerance, best, compatible);
    }

    // Two candidates closer than this (1% of a tolerance) are the same distance from the target.
    private const double DeviationTie = 0.01;

    /// <summary>
    /// The target fields that <see cref="Evaluate"/> reads for a kind: two targets with the same signature get the same
    /// result against the same candidates. Keep it in step with <see cref="Evaluate"/>.
    /// </summary>
    internal static TargetSignature Signature(FrameMetadata target, FrameKind requestedKind)
    {
        var flat = requestedKind == FrameKind.Flat;
        var dark = requestedKind is FrameKind.Dark or FrameKind.DarkFlat;
        return new(target.Camera.Value, target.Width.Value, target.Height.Value, target.XBin.Value, target.YBin.Value,
            target.Gain.Value, target.Offset.Value, target.ReadoutMode.Value, target.BayerPattern.Value,
            flat ? target.FilterName.Value : null, flat ? target.RotatorAngleDeg.Value : null, flat ? target.FocalLengthMm.Value : null, flat ? target.SessionId.Value : null,
            dark ? target.ExposureSeconds.Value : null, dark || requestedKind == FrameKind.Bias ? target.EffectiveTemperatureC : null);
    }

    internal readonly record struct TargetSignature(
        string? Camera, int? Width, int? Height, int? XBin, int? YBin, double? Gain, double? Offset, string? ReadoutMode, string? BayerPattern,
        string? Filter, double? Rotator, double? FocalLength, string? SessionId, double? Exposure, double? Temperature);

    private static MatchCandidate Evaluate(FrameMetadata target, FrameMetadata candidate, FrameKind requestedKind, CalibrationPolicy policy)
    {
        var result = new MatchCandidate { Frame = candidate };
        SameText(result, "camera", target.Camera.Value, candidate.Camera.Value, 8, true);
        Same(result, "larghezza", target.Width.Value, candidate.Width.Value, 8, true);
        Same(result, "altezza", target.Height.Value, candidate.Height.Value, 8, true);
        Same(result, "binning X", target.XBin.Value, candidate.XBin.Value, 8, true);
        Same(result, "binning Y", target.YBin.Value, candidate.YBin.Value, 8, true);
        Same(result, "gain", target.Gain.Value, candidate.Gain.Value, 7, true);
        Same(result, "offset", target.Offset.Value, candidate.Offset.Value, 5, requestedKind is FrameKind.Dark or FrameKind.Bias);
        SameText(result, "readout", target.ReadoutMode.Value, candidate.ReadoutMode.Value, 6, false);
        SameText(result, "Bayer", target.BayerPattern.Value, candidate.BayerPattern.Value, 5, false);

        if (requestedKind == FrameKind.Flat)
        {
            // A colour camera without a wheel writes no FILTER on Lights or Flats: that is the same train, not missing data.
            if (target.FilterName.Value is null && candidate.FilterName.Value is null) Pass(result, "filtro", 20);
            else SameText(result, "filtro", target.FilterName.Value, candidate.FilterName.Value, 20, true);
            AngularWithin180(result, "rotatore", target.RotatorAngleDeg.Value, candidate.RotatorAngleDeg.Value, policy, 6);
            Relative(result, "focale", target.FocalLengthMm.Value, candidate.FocalLengthMm.Value, policy.FocalLengthRelativeTolerance, 6);
            if (target.SessionId.Value is not null && target.SessionId.Value == candidate.SessionId.Value) { result.Score += 2; result.Reasons.Add("stessa sessione"); }
        }
        else if (requestedKind == FrameKind.Dark)
        {
            Within(result, "esposizione", target.ExposureSeconds.Value, candidate.ExposureSeconds.Value, policy.DarkExposureToleranceSeconds, 20, true);
            Within(result, "temperatura", target.EffectiveTemperatureC, candidate.EffectiveTemperatureC, policy.TemperatureToleranceC, 14, true);
        }
        else if (requestedKind == FrameKind.DarkFlat)
        {
            // A few seconds of exposure collect no dark current worth matching: the temperature is only a preference.
            Within(result, "esposizione", target.ExposureSeconds.Value, candidate.ExposureSeconds.Value, policy.DarkExposureToleranceSeconds, 20, true);
            Preferred(result, "temperatura", target.EffectiveTemperatureC, candidate.EffectiveTemperatureC, policy.TemperatureToleranceC, 8);
        }
        else if (requestedKind == FrameKind.Bias)
            Preferred(result, "temperatura", target.EffectiveTemperatureC, candidate.EffectiveTemperatureC, policy.TemperatureToleranceC, 8);

        var leftover = candidate is { IsMaster: true, IsProcessed: true } && !FromConfiguredLibrary(candidate);
        if (requestedKind == FrameKind.Flat)
        {
            // Flats belong to a night: which one counts, not whether somebody has already integrated them or where they are kept.
            if (leftover && candidate.SessionId.Value is null) { result.Score--; result.Reasons.Add("Master di un'elaborazione precedente, senza data"); }
            else if (candidate.IsMaster) result.Reasons.Add("Master riconosciuto");
            return result;
        }
        // A Master WBPP made last time from these same subs is a copy of them: it serves when the subs are gone, and never ties with them.
        if (leftover) { result.Score--; result.Reasons.Add("Master di un'elaborazione precedente"); }
        else if (candidate.IsMaster) { result.Score++; result.Reasons.Add("Master riconosciuto"); }
        if (FromConfiguredLibrary(candidate))
        {
            var libraryBonus = Math.Max(1, 7 - (candidate.ConfiguredLibraryPriority ?? 3));
            result.Score += libraryBonus;
            result.Reasons.Add($"Master dalla libreria configurata · priorità {candidate.ConfiguredLibraryPriority ?? 1}");
        }
        return result;
    }

    private static bool FromConfiguredLibrary(FrameMetadata frame) =>
        frame.ConfiguredLibraryPriority is not null ||
        frame.Gain.OriginalSource == MetadataSource.LibraryPath ||
        frame.SetTemperatureC.OriginalSource == MetadataSource.LibraryPath ||
        frame.Offset.OriginalSource == MetadataSource.LibraryPath;

    private static void SameText(MatchCandidate result, string label, string? left, string? right, int points, bool required)
    {
        if (left is null && right is null && !required) return;
        if (left is null || right is null) { Missing(result, label, required); return; }
        if (Normalize(left) == Normalize(right)) Pass(result, label, points); else Fail(result, label, left, right);
    }
    private static void Same<T>(MatchCandidate result, string label, T? left, T? right, int points, bool required) where T : struct
    {
        if (!left.HasValue && !right.HasValue && !required) return;
        if (!left.HasValue || !right.HasValue) { Missing(result, label, required); return; }
        if (EqualityComparer<T>.Default.Equals(left.Value, right.Value)) Pass(result, label, points); else Fail(result, label, left.Value, right.Value);
    }
    private static void Within(MatchCandidate result, string label, double? left, double? right, double tolerance, int points, bool required)
    {
        if (!left.HasValue && !right.HasValue && !required) return;
        if (!left.HasValue || !right.HasValue) { Missing(result, label, required); return; }
        var difference = Math.Abs(left.Value - right.Value);
        if (difference <= tolerance) Pass(result, label, points); else Fail(result, label, left.Value, right.Value);
        if (difference > 1e-9 && result.Compatible) result.Exact = false;
        if (tolerance > 0) result.Deviation += difference / tolerance;
    }
    /// <summary>A preference, not a requirement: a Bias hardly changes with temperature, so a colder or warmer one still calibrates.</summary>
    private static void Preferred(MatchCandidate result, string label, double? left, double? right, double tolerance, int points)
    {
        if (!left.HasValue && !right.HasValue) return;
        if (!left.HasValue || !right.HasValue) { Missing(result, label, false); return; }
        var difference = Math.Abs(left.Value - right.Value);
        if (difference <= tolerance) Pass(result, label, points);
        else result.Reasons.Add($"{label}: {right.Value:0.#} °C contro {left.Value:0.#} °C, accettata");
        if (difference > 1e-9) result.Exact = false;
        if (tolerance > 0) result.Deviation += difference / tolerance;
    }
    private static void Relative(MatchCandidate result, string label, double? left, double? right, double tolerance, int points)
    {
        if (!left.HasValue && !right.HasValue) return;
        if (!left.HasValue || !right.HasValue) { Missing(result, label, false); return; }
        if (Math.Abs(left.Value - right.Value) <= Math.Abs(left.Value) * tolerance) Pass(result, label, points); else Fail(result, label, left.Value, right.Value);
        if (left is not null && right is not null && Math.Abs(left.Value - right.Value) > 1e-9 && result.Compatible) result.Exact = false;
    }
    /// <summary>
    /// The camera's angle can only speak against a Flat. Exactly 0 is what N.I.N.A. writes when the rotator is not connected, as it often is
    /// when the Flats are shot: it says nothing, and a set that says nothing must not lose to an older one that happens to agree.
    /// </summary>
    private static void AngularWithin180(MatchCandidate result, string label, double? left, double? right, CalibrationPolicy policy, int points)
    {
        if (left is 0) left = null;
        if (right is 0) right = null;
        if (!left.HasValue && !right.HasValue) return;
        // A Light that does not say its angle agrees with no Flat more than with another: points here would hand it to an old set.
        if (!left.HasValue) { Missing(result, label, false); return; }
        if (!right.HasValue) { Missing(result, label, false); result.Score += points; return; }
        var normalized = Math.Abs(left.Value - right.Value) % 180d;
        var distance = Math.Min(normalized, 180d - normalized);
        if (distance <= policy.RotatorToleranceDegrees) { result.Score += points; result.Reasons.Add($"{label}: compatibile modulo 180° (Δ {distance:0.###}°)"); }
        else
        {
            // Capture programs stop a degree or so from the angle asked for: so little says less than being shot the same night.
            if (distance <= policy.RotatorSlackDegrees) result.Score += points - 1;
            result.Exact = false;
            result.Reasons.Add($"{label}: differenza {distance:0.###}° oltre la preferenza di {policy.RotatorToleranceDegrees:0.###}° · verificare se il treno ottico è stato mosso");
        }
        if (distance > 1e-9) result.Exact = false;
    }
    // An optional field that neither frame carries (no rotator, a mono camera without BAYERPAT) is no difference:
    // callers return before reaching this, so a match with nothing to compare is not downgraded to "within tolerance".
    private static void Missing(MatchCandidate result, string label, bool required)
    {
        result.Exact = false;
        result.Reasons.Add($"{label}: dato incompleto");
        if (required) result.MissingRequired.Add(label);
    }
    private static void Pass(MatchCandidate result, string label, int points) { result.Score += points; result.Reasons.Add($"{label}: compatibile"); }
    private static void Fail<T>(MatchCandidate result, string label, T left, T right) { result.Compatible = false; result.Reasons.Add($"{label}: incompatibile ({left} vs {right})"); }
    private static string Normalize(string value) => string.Join(' ', value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

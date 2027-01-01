using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.Equipment;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>The Darks on hand for one way of shooting, by exposure and temperature, with the ones the open project uses or waits for.</summary>
/// <param name="Have">Exposure and temperature of the Darks that are there.</param>
/// <param name="Need">The Darks the project uses, and the ones it waits for.</param>
public sealed record DarkShelf(string Title, IReadOnlyList<double> Exposures, IReadOnlyList<int> Temperatures, IReadOnlySet<(double, int)> Have, IReadOnlySet<(double, int)> Need)
{
    public IReadOnlyList<(double Exposure, int Temperature)> Missing => Need.Except(Have).OrderBy(item => item).ToList();

    public static IReadOnlyList<DarkShelf> Of(IEnumerable<FrameMetadata> masters, IEnumerable<LightCalibrationAnalysis> lights)
    {
        // A Light with its Dark points at that one, wherever it is kept and whatever the tenths of a degree; one without asks for a Dark like itself.
        // A warm frame in a night that has its Dark is one to leave out, not a reason to shoot Darks at 31 °C.
        var asked = lights.GroupBy(item => (item.Light.SessionId.Value, item.Light.FilterName.Value, Math.Round(item.Light.ExposureSeconds.Value ?? 0)))
            .SelectMany(night => night.Any(item => item.Dark.IsAccepted) ? night.Where(item => item.Dark.IsAccepted).Select(item => item.Dark.Selected!.Frame) : night.Select(item => item.Light))
            .Where(frame => frame.ExposureSeconds.Value is > 0 && frame.EffectiveTemperatureC is not null).DistinctBy(frame => frame.Path, PathIdentity.Comparer).ToList();
        var darks = masters.Concat(asked).Where(frame => frame.Kind == FrameKind.Dark && frame.ExposureSeconds.Value is > 0).DistinctBy(frame => frame.Path, PathIdentity.Comparer).ToList();
        var cameras = darks.Concat(asked).Select(CameraOf).Distinct().Count() > 1;
        static (double, int) Spot(FrameMetadata frame) => (Math.Round(frame.ExposureSeconds.Value!.Value), (int)Math.Round(frame.EffectiveTemperatureC ?? 0));
        static string Way(FrameMetadata frame) => $"{CameraOf(frame)}|{frame.Gain.Value}|{frame.Offset.Value}";
        return darks.Select(frame => (Frame: frame, Needed: false)).Concat(asked.Select(frame => (Frame: frame, Needed: true))).GroupBy(item => Way(item.Frame)).Select(way =>
        {
            var (have, need) = (way.Where(item => !item.Needed).Select(item => Spot(item.Frame)).ToHashSet(), way.Where(item => item.Needed).Select(item => Spot(item.Frame)).ToHashSet());
            var all = have.Union(need).ToList();
            var first = way.First().Frame;
            var title = string.Join(", ", new[] { cameras ? CameraOf(first) : "", first.Gain.Value is { } gain ? $"gain {UiFormat.Number(gain)}" : "", first.Offset.Value is { } offset ? $"offset {UiFormat.Number(offset)}" : "" }.Where(part => part.Length > 0));
            return new DarkShelf(title.Length == 0 ? "Dark" : char.ToUpper(title[0], Culture) + title[1..], all.Select(item => item.Item1).Distinct().Order().ToList(), all.Select(item => item.Item2).Distinct().OrderDescending().ToList(), have, need);
        }).OrderByDescending(shelf => shelf.Need.Count).ThenByDescending(shelf => shelf.Have.Count).ToList();
    }

    private static string CameraOf(FrameMetadata frame) => EquipmentRecognizer.Camera(frame.RawCameraName ?? frame.Camera.Value).DisplayName;
}

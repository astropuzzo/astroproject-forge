using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using Avalonia.Media;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>A folder of the project as it will be on disk, in the words people use for it.</summary>
public sealed class FolderNode
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Detail { get; init; } = "";
    /// <summary>Where it is inside the project, as the disk will call it.</summary>
    public string Folder { get; init; } = "";
    public IReadOnlyList<IBrush>? Colours { get; init; }
    public NightRow? Night { get; init; }
    public bool IsNight => Night is not null;
    public bool IsFolder => Night is null;
    public IReadOnlyList<FrameMetadata> Frames { get; init; } = [];
    public IReadOnlyList<FolderNode> Children { get; init; } = [];
    public string Count => Frames.Count == 0 ? "" : UiFormat.Number(Frames.Count);
    /// <summary>"Manca Dark": what stops this night, on its own line.</summary>
    public string Ask => Night is not { Included: true, HasOpen: true } night ? "" : night.Open.Count > 0 ? night.Open[0].Text : night.FilterDetail;
    public bool HasAsk => Ask.Length > 0;
    public double Opacity => Night is { Included: false } ? 0.5 : 1;
    public bool IsExpanded { get; set; } = true;

    public IEnumerable<FolderNode> All => Children.SelectMany(child => child.All).Prepend(this);

    public static IReadOnlyList<FolderNode> Build(ProjectSession session, IReadOnlyList<NightRow> rows)
    {
        var layout = session.Layout;
        string Place(IEnumerable<FrameMetadata> frames, string otherwise) => frames.Select(frame => layout.TryGetValue(frame.Path, out var path) ? Path.GetDirectoryName(path) : null).FirstOrDefault(path => path is not null) ?? otherwise;
        var several = session.Gear.Count > 1;
        var nodes = new List<FolderNode>();
        var filters = rows.GroupBy(row => row.Filter, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).Select(filter =>
        {
            var nights = filter.Select(row => new FolderNode
            {
                Key = row.Key, Title = row.Night, Night = row, Frames = row.Lights, Folder = Place(row.Lights, ""),
                // The focal length tells two nights apart only when the project has two.
                Detail = several && row.Lights[0].FocalLengthMm.Value is { } focal ? $"{row.Count}, {UiFormat.Number(focal, "0")} mm" : row.Count
            }).ToList();
            return new FolderNode
            {
                Key = "L|" + filter.Key, Title = filter.Key, Colours = filter.First().Swatch, Children = nights, Frames = filter.SelectMany(row => row.Lights).ToList(),
                Detail = UiFormat.Duration(filter.Where(row => row.Included).Sum(row => row.Seconds)), Folder = nights.Select(night => night.Folder).FirstOrDefault(path => path.Length > 0)?.Split(Path.DirectorySeparatorChar) is { Length: > 1 } parts ? Path.Combine(parts[0], parts[1]) : "Light"
            };
        }).ToList();
        if (filters.Count > 0) nodes.Add(new() { Key = "Light", Title = "Light", Folder = "Light", Children = filters, Frames = filters.SelectMany(filter => filter.Frames).ToList() });

        var kept = session.KeptLights;
        Add("Flat", kept.Select(item => item.FlatGroup).OfType<CalibrationGroup>().Distinct().OrderByDescending(group => group.Representative.SessionId.Value, StringComparer.Ordinal)
            .Select(group => Leaf("F|" + group.Id, group.Frames, $"{FilterName(group.Representative)}, {UiFormat.Night(group.Representative.SessionId.Value)}", group.Representative.IsMaster ? "Master" : "",
                rows.FirstOrDefault(row => string.Equals(row.Lights[0].FilterName.Value, group.Representative.FilterName.Value, StringComparison.OrdinalIgnoreCase))?.Swatch)));
        Add("Dark", kept.Where(item => item.Dark.IsAccepted).Select(item => (item.DarkSet, item.Dark.Selected!.Frame)).Concat(kept.Where(item => item.DarkFlat?.IsAccepted == true).Select(item => (item.DarkFlatSet, item.DarkFlat!.Selected!.Frame)))
            .DistinctBy(pair => pair.Frame.Path, PathIdentity.Comparer).OrderBy(pair => pair.Frame.ExposureSeconds.Value)
            .Select(pair => Leaf("D|" + pair.Frame.Path, pair.Item1?.Frames ?? [pair.Frame], NightRow.TitleOf(pair.Frame, FrameKind.Dark), pair.Frame.IsMaster ? "Master" : pair.Frame.Kind == FrameKind.DarkFlat ? "Dark Flat" : "", null)));
        Add("Bias", kept.Where(item => item.Bias is { IsAccepted: true, RequestedKind: FrameKind.Bias }).Select(item => (item.BiasSet, item.Bias.Selected!.Frame)).DistinctBy(pair => pair.Frame.Path, PathIdentity.Comparer)
            .Select(pair => Leaf("B|" + pair.Frame.Path, pair.BiasSet?.Frames ?? [pair.Frame], NightRow.TitleOf(pair.Frame, FrameKind.Bias), pair.Frame.IsMaster ? "Master" : "", null)));
        if (session.State.CreatePixInsightOutputFolder && nodes.Count > 0)
            nodes.Add(new() { Key = "Results", Title = session.State.PixInsightOutputFolderName, Folder = session.State.PixInsightOutputFolderName, Detail = T("vuota, per WBPP", "empty, for WBPP") });
        return nodes;

        FolderNode Leaf(string key, IReadOnlyList<FrameMetadata> frames, string title, string detail, IReadOnlyList<IBrush>? colours) => new() { Key = key, Title = title, Detail = detail, Frames = frames, Colours = colours, Folder = Place(frames, "") };
        void Add(string name, IEnumerable<FolderNode> children)
        {
            var list = children.ToList();
            if (list.Count > 0) nodes.Add(new() { Key = name, Title = name, Folder = name, Children = list, Frames = list.SelectMany(child => child.Frames).ToList() });
        }
        static string FilterName(FrameMetadata frame) => frame.RawFilterName ?? frame.FilterName.Value ?? T("senza filtro", "no filter");
    }
}

/// <summary>One file, as the list shows it.</summary>
public sealed record FileRow(FrameMetadata Frame, string Name, string Time, string Exposure, string Temperature, string Size, bool CanLeave, bool Included, string State, bool Wide)
{
    public double Opacity => Included ? 1 : 0.5;
    /// <summary>Flats and masters also say which day.</summary>
    public double TimeWidth => Frame.Kind == FrameKind.Light ? 58 : 104;

    /// <param name="wide">There is room for what is the same in every row.</param>
    public static FileRow Of(FrameMetadata frame, ProjectSession session, bool wide) => new(frame, frame.FileName,
        Core.Sessions.AstronomicalSessionResolver.LocalTime(frame, TimeZoneInfo.Local) is { } at ? at.ToString(frame.Kind == FrameKind.Light ? "HH:mm" : "d MMM HH:mm", Culture) : "",
        frame.ExposureSeconds.Value is { } exposure ? $"{UiFormat.Seconds(exposure)}" : "", frame.EffectiveTemperatureC is { } temperature ? UiFormat.Celsius(Math.Round(temperature, 1)) : "",
        frame.Length > 0 ? UiFormat.Size(frame.Length) : "", frame is { Kind: FrameKind.Light, IsMaster: false }, !session.IsExcluded(frame),
        session.Existing is null ? "" : session.IsNew(frame) ? T("da copiare", "to copy") : T("già nel progetto", "in the project"), wide);
}

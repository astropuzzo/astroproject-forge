using System.Globalization;
using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.Core.IO;
using AstroForge.Core.Matching;
using AstroForge.Core.Models;
using AstroForge.Core.Scanning;
using AstroForge.Core.Sessions;
using AstroForge.CrossPlatform.Project;
using AstroForge.CrossPlatform.Views;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>The project as a map: nights across, filters down, and under them what calibrates them.</summary>
public sealed partial class MainWindow
{
    private bool _asList;

    private Point? _droppedAt;

    private void PrepareMap()
    {
        MapArea.LayoutUpdated += (_, _) => PlaceMap();
        Map.Moved += ShowAround;
        Map.SkyChanged += ShowAround;
        Map.Hovered += (item, box) => { _tipWait.Stop(); HideTip(); if (item is null) return; (_tipOf, _tipAt) = (item, box); _tipWait.Start(); };
        Map.Picked += MapPicked;
        Map.Toggled += session => { if (_copying is null && session.Tag is NightRow row) _session.Include(row.Lights, !row.Included); };
        _tipWait.Tick += (_, _) => { _tipWait.Stop(); ShowTip(); };
        HideTip();
    }

    // ---- What is under the pointer, in words ----

    private readonly DispatcherTimer _tipWait = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private object? _tipOf;
    private Rect _tipAt;

    private void HideTip() => Tip.Opacity = 0;

    internal void ShowTip()
    {
        TipLines.Children.Clear();
        switch (_tipOf)
        {
            case MapSession { Tag: NightRow row }:
                Head($"{row.Count}, {row.Total}");
                Say(row.DataText);
                foreach (var cell in row.Cells) Pair(cell.Name, cell.NeedsYou ? cell.Why : cell.Why.Length > 0 ? cell.Why : cell.Value, cell.NeedsYou);
                Hint(row.Included ? T("Clicca per vedere i file", "Click to see the files") : T("È fuori dal progetto. Aprila per rimetterla", "It is out of the project. Open it to put it back"));
                break;
            case MapTrack { Tag: CalibrationCell cell } track:
                Head(cell.Value);
                if (cell.Why.Length > 0 && cell.Why != cell.Value) Say(cell.Why);
                Say(T($"Per {UiFormat.Count(track.Serves.Sum(FramesOf), "posa", "pose")} in {UiFormat.Count(track.Serves.Count, "sessione", "sessioni")}", $"For {UiFormat.Count(track.Serves.Sum(FramesOf), "frame", "frames")} in {UiFormat.Count(track.Serves.Count, "session", "sessions")}"));
                if (!cell.NeedsYou && track.Files.Count == 1) Say(Path.GetFileName(track.Files[0]));
                Hint(cell.NeedsYou ? T("Clicca per scegliere", "Click to choose") : T("Clicca per cambiarlo", "Click to change it"));
                break;
            case MapLane { Tag: NightRow row } lane:
                Head(row.FilterFull);
                if (lane.Bands.Count > 0) Say(T("Lascia passare ", "Lets through ") + string.Join(", ", lane.Bands.Select(band => band.To - band.From < 30 ? $"{UiFormat.Number((band.From + band.To) / 2, "0")} nm" : T($"da {UiFormat.Number(band.From, "0")} a {UiFormat.Number(band.To, "0")} nm", $"{UiFormat.Number(band.From, "0")} to {UiFormat.Number(band.To, "0")} nm"))));
                if (row.Lights[0].FilterName.Value is not null) Hint(T("Clicca se è un altro filtro", "Click if it is another filter"));
                break;
            case MapRig { Tag: InstrumentProfile gear } rig:
                Head(gear.Camera.DisplayName);
                Say(Optics(gear));
                if (Field(gear) is { } field) Say(field);
                Say(T("Il disco è la Luna piena, alla stessa scala", "The disc is the full Moon, to the same scale"));
                Hint(T("Clicca per correggere camera e telescopio", "Click to correct camera and telescope"));
                break;
            default: return;
        }
        // The size asked for counts the margin: the last place must not weigh on the new one.
        Tip.Margin = default;
        Tip.Measure(new(Root.Bounds.Width, Root.Bounds.Height));
        var (size, gap) = (Tip.DesiredSize, 12);
        // Beside a night, above a line: never over what it explains.
        var beside = _tipOf is MapSession;
        var end = Detail.IsVisible ? Root.Bounds.Width - Map.Inset.Right : Root.Bounds.Width - 12;
        var x = beside ? _tipAt.Right + gap + size.Width < end ? _tipAt.Right + gap : _tipAt.X - gap - size.Width : Math.Clamp(_tipAt.X, 12, Math.Max(12, end - size.Width));
        var y = beside ? _tipAt.Y : _tipAt.Y - size.Height - gap > 56 ? _tipAt.Y - size.Height - gap : _tipAt.Bottom + gap;
        Tip.Margin = new(Math.Max(12, x), Math.Clamp(y, 56, Math.Max(56, Root.Bounds.Height - size.Height - 12)), 0, 0);
        Tip.Opacity = 1;
        AutomationProperties.SetHelpText(Map, string.Join(". ", TipLines.Children.SelectMany(line => line is TextBlock text ? [text.Text] : line is Grid pair ? pair.Children.OfType<TextBlock>().Select(part => part.Text) : [])));

        int FramesOf(int session) => _rows.Count == 0 ? 0 : ((NightRow)Map.Data!.Sessions[session].Tag).Items.Count;
        void Head(string text) => TipLines.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 2) });
        void Say(string text) => TipLines.Children.Add(Quiet(text));
        void Hint(string text) => TipLines.Children.Add(new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, Margin = new(0, 5, 0, 0) });
        void Pair(string name, string text, bool asks)
        {
            var (label, said) = (new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeight.Medium }, new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Brush(asks ? "Ask" : "Quiet") });
            Grid.SetColumn(said, 1);
            TipLines.Children.Add(new Grid { ColumnDefinitions = new("42,*"), Children = { label, said } });
        }
    }

    private async void MapPicked(object? item, Rect box) => await Safely(async () =>
    {
        if (_copying is not null) return;
        _tipWait.Stop();
        HideTip();
        Anchor.Margin = new(Math.Clamp(box.X + 12, 0, Math.Max(0, Root.Bounds.Width - 20)), box.Bottom, 0, 0);
        switch (item)
        {
            case MapSession { Tag: NightRow row }: if (_open?.Key == row.Key) Open_(null); else OpenNight(row.Key); break;
            case MapTrack { Tag: CalibrationCell cell }: ShowCandidates(Anchor, cell); break;
            case MapLane { Tag: NightRow row }: ShowFilters(Anchor, row); break;
            case MapRig { Tag: InstrumentProfile gear }: await CorrectGearAsync(gear); break;
            default: Open_(null); break;
        }
    });

    private double DetailWidth => Map.Low ? ProjectPage.Bounds.Width < 900 ? ProjectPage.Bounds.Width : 820 : Math.Clamp(ProjectPage.Bounds.Width * 0.38, 440, 720);

    /// <summary>In the list the open night takes the place of the table; on the map it lies beside it, and the nights make room.</summary>
    private void PlaceDetail()
    {
        var wide = DetailWidth;
        var beside = !_asList && Detail.IsVisible;
        (Detail.HorizontalAlignment, Detail.Width) = _asList ? (Avalonia.Layout.HorizontalAlignment.Stretch, double.NaN) : (Avalonia.Layout.HorizontalAlignment.Right, wide);
        Detail.Margin = _asList ? new(Panes.ColumnDefinitions[0].Width.Value + Panes.ColumnSpacing, 0, 0, 0) : default;
        // With little room left it covers the last nights instead: thinner columns could not be read.
        MapArea.Margin = new(0, 0, beside && ProjectPage.Bounds.Width - wide > 620 ? wide + 20 : 0, 0);
        DetailClose.Content = _asList ? T("‹ Tutte le sessioni", "‹ Every session") : T("Chiudi", "Close");
    }

    private void PlaceMap()
    {
        if (!MapArea.IsEffectivelyVisible || MapArea.Bounds.Width < 1 || MapArea.TranslatePoint(default, Map) is not { } corner) return;
        Map.Inset = new(corner.X, corner.Y, Map.Bounds.Width - corner.X - MapArea.Bounds.Width, Map.Bounds.Height - corner.Y - MapArea.Bounds.Height);
        if (LibraryButton.TranslatePoint(new(LibraryButton.Bounds.Width / 2, LibraryButton.Bounds.Height / 2), Map) is { } library) Map.Library = library;
    }

    /// <summary>Title and bar leave the window to the sky, and come back with the nights.</summary>
    private void ShowAround()
    {
        var around = _asList ? 1 : Map.Around;
        (TopLeft.Opacity, TopRight.Opacity, ProjectPage.Opacity, SaveBar.Opacity) = (around, around, around, around);
        SaveBar.RenderTransform = around < 1 ? new TranslateTransform(0, 26 * (1 - around)) : null;
        TopLeft.IsHitTestVisible = TopRight.IsHitTestVisible = ProjectPage.IsHitTestVisible = SaveBar.IsHitTestVisible = around > 0.5;
        if (Map.Landed is { } landed) Summary.Text = SummaryOf(landed.Seconds, landed.Frames, landed.Nights);
        else if (_counting) Summary.Text = SummaryOf();
        _counting = Map.Landed is not null;
    }
    private bool _counting;

    private void View_Click(object? sender, RoutedEventArgs e) => ShowAsList(!_asList);
    internal void ShowAsList(bool list)
    {
        _asList = list;
        ShowView();
        if (!list && _session.IsReading && Map.IsEmpty) Map.Watch(null, _session.Sources.Count == 0);
        ShowPane();
    }
    private void ShowView()
    {
        Map.IsVisible = MapArea.IsVisible = !_asList;
        Panes.IsVisible = _asList;
        ViewButton.Content = _asList ? T("Mappa", "Map") : T("Elenco", "List");
        PlaceDetail();
        ShowAround();
    }

    private string? _offered;

    private void ShowMap()
    {
        ShowView();
        if (_rows.Count > 0)
        {
            // With a night or two there is room to say everything about the last one at once.
            var project = $"{_session.Target?.Key}|{string.Join('|', _session.Sources)}|{_session.Existing?.Root}";
            if (!_asList && _open is null && _offered != project && MapPlan.Gutter + 240 * _rows.Select(row => row.Lights[0].SessionId.Value).Distinct().Count() + DetailWidth + 20 <= ProjectPage.Bounds.Width) OpenNight(_rows[0].Key);
            Map.Show(MapOf(), _offered is not null && _offered != project && !Map.InSky, _droppedAt);
            _offered = project;
        }
        else if (_session.IsReading && Map.IsEmpty && !_asList) Map.Watch(_droppedAt, _session.Sources.Count == 0);
        else if (!_session.IsReading) Map.Clear();
    }

    /// <summary>Files just read take their place in the sky. Read again with the map already drawn, they stay where they are.</summary>
    private void Seen(ScanProgress progress)
    {
        if (!Map.InSky || progress.Read is not { } read) return;
        Map.Expect(progress.Total);
        Map.Read(read.Select(FileOf));
    }

    private MapFile FileOf(FrameMetadata frame)
    {
        var name = frame.RawFilterName ?? frame.FilterName.Value;
        var lit = frame.Kind is FrameKind.Light or FrameKind.Flat;
        if (lit && !_lights.ContainsKey(name ?? "")) _lights[name ?? ""] = ColoursOf(NightRow.SwatchOf(_session.FilterOf(frame)));
        return new(frame.Path, frame.Kind switch { FrameKind.Light => name ?? T("Senza filtro", "No filter"), FrameKind.Unknown => T("Altro", "Other"), FrameKind.DarkFlat => "Dark Flat", _ => frame.Kind.ToString() }, lit ? _lights[name ?? ""] : [], frame.ExposureSeconds.Value ?? 1);
    }
    private readonly Dictionary<string, IReadOnlyList<Color>> _lights = [];

    internal MapData MapOf()
    {
        // The same filter behind two telescopes is two stories.
        var focals = _rows.Select(row => row.Focal).Distinct().Count() > 1;
        string KeyOf(NightRow row) => focals ? $"{row.Filter}|{row.Focal}" : row.Filter;
        string NightOf(NightRow row) => row.Lights[0].SessionId.Value ?? "";
        var nights = _rows.Select(NightOf).Distinct().Order(StringComparer.Ordinal).ToList();
        var lanes = _rows.GroupBy(KeyOf, StringComparer.OrdinalIgnoreCase).OrderByDescending(lane => lane.Sum(row => row.Lights.Sum(light => light.ExposureSeconds.Value ?? 0))).ToList();
        var rows = _rows.OrderBy(NightOf, StringComparer.Ordinal).ThenByDescending(row => row.Lights[0].ExposureSeconds.Value).ToList();
        int LaneOf(NightRow row) => lanes.FindIndex(lane => string.Equals(lane.Key, KeyOf(row), StringComparison.OrdinalIgnoreCase));
        return new(Columns(nights), lanes.Select(lane => LaneFor([.. lane], focals)).ToList(), rows.Select(row => new MapSession(row.Key, nights.IndexOf(NightOf(row)), LaneOf(row), row.Lights[0].ExposureSeconds.Value ?? 0,
            row.Lights.Select(light => light.Path).ToList(), row.Lights.Where(_session.IsExcluded).Select(light => light.Path).ToHashSet(PathIdentity.Comparer), row)).ToList(), Tracks(rows, LaneOf), Rig(rows));
    }

    private List<MapNight> Columns(IReadOnlyList<string> nights)
    {
        string? before = null;
        return nights.Select(night =>
        {
            var moon = Moon.Of(night) ?? (0, true);
            var known = DateTime.TryParseExact(night, "yyyy-MM-dd", null, DateTimeStyles.None, out var date);
            // The year is written where it starts, not on every night.
            var month = known ? date.ToString(before?[..4] == night[..4] ? "MMM" : "MMM yyyy", Culture) : T("senza data", "no date");
            before = known ? night : before;
            return new MapNight(night, known ? date.Day.ToString(Culture) : "?", month, moon.Item1, moon.Item2, _rows.Any(row => row.Lights[0].SessionId.Value == night && row.IsNew));
        }).ToList();
    }

    private static MapLane LaneFor(IReadOnlyList<NightRow> rows, bool focals)
    {
        var identity = rows[0].Identity;
        var bands = identity.Product is { Bands.Count: > 0 } product ? product.Bands.Select(band => (band.FromNm, band.ToNm)).ToList()
            : identity.Lines.Count > 0 ? identity.Lines.Select(line => (line.WavelengthNm - (identity.BandwidthNm ?? 7) / 2, line.WavelengthNm + (identity.BandwidthNm ?? 7) / 2)).ToList()
            : (identity.Product?.Channel ?? identity.DisplayName) switch { "L" => [(400, 700)], "R" => [(590, 690)], "G" => [(490, 580)], "B" => [(400, 500)], _ => [] };
        return new(focals && rows[0].Focal.Length > 0 ? $"{rows[0].Filter}, {rows[0].Focal}" : rows[0].Filter, rows[0].FilterDetail == rows[0].Filter ? "" : rows[0].FilterDetail, ColoursOf(rows[0].Swatch), bands, rows[0]);
    }

    internal static IReadOnlyList<Color> ColoursOf(IEnumerable<IBrush> swatch) => swatch.OfType<ISolidColorBrush>().Select(brush => brush.Color).ToList();

    private List<MapTrack> Tracks(List<NightRow> rows, Func<NightRow, int> laneOf)
    {
        var tracks = new List<MapTrack>();
        var used = rows.Where(row => row.Included).ToList();
        IReadOnlyList<int> Served(IEnumerable<NightRow> some) => some.Select(row => rows.IndexOf(row)).ToList();
        // Frame by frame, not night by night: a single frame without its Dark leaves the others with theirs.
        foreach (var group in used.SelectMany(row => row.Items.GroupBy(item => item.Flat.IsAccepted ? item.FlatGroup : null).Select(part => (Row: row, Set: part.Key)))
            .GroupBy(part => (Lane: laneOf(part.Row), Set: part.Set?.Id ?? "?" + part.Row.Flat.Text)))
        {
            var set = group.First().Set;
            var (cell, rows_) = (CellOf(group.Select(part => part.Row.Flat), set is null), group.Select(part => part.Row));
            var day = DayOf(set?.Representative.SessionId.Value);
            // Dust and vignetting turn with the camera: worth reading without having to point at it.
            var turned = set is null ? 0 : rows_.SelectMany(row => row.Items).Where(item => item.FlatGroup?.Id == set.Id).Max(item => NightRow.Turned(item.Light, set.Representative) ?? 0);
            var note = turned > 1 ? ", " + NightRow.TurnedText(turned) : "";
            tracks.Add(new(MapTrackKind.Flat, group.Key.Lane, Served(rows_), set is null ? [cell.Text, cell.Text.Split(" (")[0], cell.Name + "?"]
                : set is { Frames.Count: > 1 } ? [T($"{set.Frames.Count} Flat del {day}", $"{set.Frames.Count} Flats, {day}") + note, T($"{set.Frames.Count} Flat del {day}", $"{set.Frames.Count} Flats, {day}"), $"{set.Frames.Count} Flat", "Flat"] : [T($"Master Flat del {day}", $"Master Flat, {day}") + note, T($"Master Flat del {day}", $"Master Flat, {day}"), "Flat"],
                set is null, set?.Frames.Select(frame => frame.Path).ToList() ?? [], cell));
        }
        foreach (var (kind, cellOf, resultOf) in new (MapTrackKind, Func<NightRow, CalibrationCell>, Func<LightCalibrationAnalysis, MatchResult>)[] { (MapTrackKind.Dark, row => row.Dark, item => item.Dark), (MapTrackKind.Bias, row => row.Bias, item => item.Bias) })
            foreach (var group in used.SelectMany(row => row.Items.GroupBy(item => resultOf(item) is { IsAccepted: true, Selected.Frame: var frame } ? frame : null).Select(part => (Row: row, Frame: part.Key)))
                .GroupBy(part => part.Frame?.Path ?? $"?{cellOf(part.Row).Text}|{part.Row.Lights[0].ExposureSeconds.Value}"))
            {
                var frame = group.First().Frame;
                var cell = CellOf(group.Select(part => cellOf(part.Row)), frame is null);
                var exposure = group.First().Row.Lights[0].ExposureSeconds.Value is { } seconds ? $"{UiFormat.Seconds(seconds)}" : "";
                IReadOnlyList<string> texts = frame is null ? [.. kind == MapTrackKind.Dark && exposure.Length > 0 ? [$"{cell.Text}, {exposure}"] : Array.Empty<string>(), cell.Text, cell.Text.Split(" (")[0], cell.Name + "?"]
                    : [$"{cell.Name} {NightRow.TitleOf(frame, cell.Kind)}", $"{cell.Name} {ShortOf(frame, kind)}", cell.Name];
                tracks.Add(new(kind, -1, Served(group.Select(part => part.Row)), texts, frame is null, frame is null ? [] : [frame.Path], cell));
            }
        return tracks;

        // The cell that speaks for a track: a settled one for what is there, an open one for what is missing.
        static CalibrationCell CellOf(IEnumerable<CalibrationCell> cells, bool missing) => cells.OrderByDescending(cell => cell.NeedsYou == missing).First();
        static string ShortOf(FrameMetadata frame, MapTrackKind kind) => kind == MapTrackKind.Bias ? frame.Gain.Value is { } gain ? $"gain {UiFormat.Number(gain)}" : "" : frame.ExposureSeconds.Value is { } time ? $"{UiFormat.Seconds(time)}" : "";
        static string DayOf(string? night) => DateTime.TryParseExact(night, "yyyy-MM-dd", null, DateTimeStyles.None, out var date) ? date.ToString("d MMM", Culture) : T("data ignota", "unknown date");
    }

    private MapRig? Rig(IReadOnlyList<NightRow> rows)
    {
        var gear = NightRow.GearOf(_session, rows.MaxBy(row => row.Seconds)!.Lights[0]);
        if (gear?.FieldOfView is not { } field) return null;
        var focal = gear.FocalMm is { } length ? $"{UiFormat.Number(length, "0")} mm{(gear.FocalRatio is { } ratio ? $" f/{UiFormat.Number(ratio, "0.#")}" : "")}" : "";
        return new(field.Width, field.Height, focal, $"{UiFormat.Number(field.Width, "0.0")}° × {UiFormat.Number(field.Height, "0.0")}°", gear);
    }
}

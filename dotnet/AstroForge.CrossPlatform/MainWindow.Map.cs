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

    private void PrepareMap()
    {
        MapArea.LayoutUpdated += (_, _) => PlaceMap();
        Map.Moved += ShowAround;
        Map.SkyChanged += () => { if (!Map.InSky && !_session.IsEmpty) Sky.IsVisible = false; ShowAround(); };
        Map.Tell = Tell;
        Map.Hovered += (_, _) => AutomationProperties.SetHelpText(Map, string.Join(". ", Map.Telling ?? []));
        Map.Picked += MapPicked;
        Map.Toggled += session => { if (_copying is null && session.Tag is NightRow row) _session.Include(row.Lights, !row.Included); };
    }

    // ---- What is under the pointer, in words ----

    /// <summary>What the middle of the rings says about a calibration, a filter or the telescope: the name first, then what matters most.</summary>
    private IReadOnlyList<string> Tell(object item)
    {
        var says = new List<string>();
        switch (item)
        {
            case MapTrack { Tag: CalibrationCell cell } track:
                var frames = track.Serves.Sum(session => ((NightRow)Map.Data!.Sessions[session].Tag).Items.Count);
                Name(cell.Value);
                // What was being looked for says more than how many wait for it.
                if (cell.NeedsYou && cell.Row.Asked(cell.Kind) is { Length: > 0 } asked) says.AddRange(asked.TrimEnd('.').Split(". "));
                else if (!cell.NeedsYou && cell.Why.Length > 0 && cell.Why != cell.Value) says.Add(cell.Why);
                if (!cell.NeedsYou) says.Add(T($"Per {UiFormat.Count(frames, "posa", "pose")} in {UiFormat.Count(track.Serves.Count, "sessione", "sessioni")}", $"For {UiFormat.Count(frames, "frame", "frames")} in {UiFormat.Count(track.Serves.Count, "session", "sessions")}"));
                says.Add(cell.NeedsYou ? T("Clicca per scegliere", "Click to choose") : T("Clicca per cambiarlo", "Click to change it"));
                break;
            case MapLane { Tag: NightRow row } lane:
                Name(row.FilterFull);
                if (lane.Bands.Count > 0) says.Add(T("Lascia passare ", "Lets through ") + string.Join(", ", lane.Bands.Select(band => band.To - band.From < 30 ? $"{UiFormat.Number((band.From + band.To) / 2, "0")} nm" : T($"da {UiFormat.Number(band.From, "0")} a {UiFormat.Number(band.To, "0")} nm", $"{UiFormat.Number(band.From, "0")} to {UiFormat.Number(band.To, "0")} nm"))));
                if (row.Lights[0].FilterName.Value is not null) says.Add(T("Clicca se è un altro filtro", "Click if it is another filter"));
                break;
            case MapRig { Tag: InstrumentProfile gear }:
                says.Add(gear.Camera.DisplayName);
                says.Add(Optics(gear));
                says.Add(T("Il disco è la Luna piena, in scala", "The disc is the full Moon, to scale"));
                says.Add(T("Clicca per correggerli", "Click to correct them"));
                break;
        }
        return says;

        // "Master Dark, 300 s, gain 100" is a name and its details.
        void Name(string text) => says.AddRange(text.Split(", ", 2));
    }

    private async void MapPicked(object? item, Rect box) => await Safely(async () =>
    {
        if (_copying is not null) return;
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

    private double DetailWidth => Map.Low ? 820 : Math.Clamp(ProjectPage.Bounds.Width * 0.38, 440, 720);

    /// <summary>In the list the open night takes the place of the table; on the map it lies beside it, and the nights make room.</summary>
    private void PlaceDetail()
    {
        // Where the rings would be too small to read it takes the whole page, rather than half of them.
        var fits = ProjectPage.Bounds.Width - DetailWidth - 20 > (Map.Low ? 620 : 400);
        var wide = fits ? DetailWidth : ProjectPage.Bounds.Width;
        var beside = !_asList && Detail.IsVisible;
        (Detail.HorizontalAlignment, Detail.Width) = _asList ? (Avalonia.Layout.HorizontalAlignment.Stretch, double.NaN) : (Avalonia.Layout.HorizontalAlignment.Right, wide);
        Detail.Margin = _asList ? new(Panes.ColumnDefinitions[0].Width.Value + Panes.ColumnSpacing, 0, 0, 0) : default;
        MapArea.Margin = new(0, 0, beside && fits ? wide + 20 : 0, 0);
        DetailClose.Content = _asList ? T("‹ Tutte le sessioni", "‹ Every session") : T("Chiudi", "Close");
    }

    private void PlaceMap()
    {
        if (!MapArea.IsEffectivelyVisible || MapArea.Bounds.Width < 1 || MapArea.TranslatePoint(default, Map) is not { } corner) return;
        Map.Inset = new(corner.X, corner.Y, Map.Bounds.Width - corner.X - MapArea.Bounds.Width, Map.Bounds.Height - corner.Y - MapArea.Bounds.Height);
    }

    /// <summary>Title and bar leave the window to the sky, and come back with the nights.</summary>
    private void ShowAround()
    {
        var around = _asList ? 1 : Map.Around;
        (TopLeft.Opacity, TopRight.Opacity, ProjectPage.Opacity, SaveBar.Opacity) = (around, around, around, around);
        SaveBar.RenderTransform = around < 1 ? new TranslateTransform(0, 26 * (1 - around)) : null;
        TopLeft.IsHitTestVisible = TopRight.IsHitTestVisible = ProjectPage.IsHitTestVisible = SaveBar.IsHitTestVisible = around > 0.5;
        // The sky of the start page goes as the one of the reading comes, from the same pole.
        if (_session.IsEmpty || !Sky.IsVisible || !Map.InSky) return;
        Sky.Opacity = Math.Max(0, 1 - Map.Opened / 0.9);
        Sky.IsVisible = Sky.Opacity > 0;
    }

    private void View_Click(object? sender, RoutedEventArgs e) => ShowAsList(!_asList);
    internal void ShowAsList(bool list)
    {
        _asList = list;
        ShowView();
        if (!list && _session.IsReading && Map.IsEmpty) Map.Watch(_session.Sources.Count == 0);
        ShowPane();
    }
    private void ShowView()
    {
        Map.IsVisible = MapArea.IsVisible = !_asList;
        Panes.IsVisible = _asList;
        ViewButton.Content = _asList ? T("Notti", "Nights") : T("Elenco", "List");
        PlaceDetail();
        ShowAround();
    }

    private string? _offered;

    private void ShowMap()
    {
        ShowView();
        if (_rows.Count > 0)
        {
            var project = $"{_session.Target?.Key}|{string.Join('|', _session.Sources)}|{_session.Existing?.Root}";
            Map.Show(MapOf(), _offered is not null && _offered != project && !Map.InSky);
            _offered = project;
        }
        else if (_session.IsReading && Map.IsEmpty && !_asList) Map.Watch(_session.Sources.Count == 0);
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
        return new(Columns(nights), Apart(lanes.Select(lane => LaneFor([.. lane], focals)).ToList()), rows.Select(row => new MapSession(row.Key, nights.IndexOf(NightOf(row)), LaneOf(row), row.Lights[0].ExposureSeconds.Value ?? 0,
            row.Lights.Select(light => light.Path).ToList(), row.Lights.Where(_session.IsExcluded).Select(light => light.Path).ToHashSet(PathIdentity.Comparer), row.Lights.Select(light => HourOf(light)).ToList(), SaysOf(row), row)).ToList(), Tracks(rows, LaneOf), Rig(rows));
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
            return new MapNight(night, known ? date.Day.ToString(Culture) : "?", month, moon.Item1, moon.Item2, _rows.Any(row => row.Lights[0].SessionId.Value == night && row.IsNew), MoonOver(night));
        }).ToList();
    }

    /// <summary>When a frame began, on the clock of the place: 25.5 is half past one in the night that began the day before.</summary>
    private static double? HourOf(FrameMetadata light) => light.CapturedAt.Value is { } at && DateTime.TryParseExact(light.SessionId.Value, "yyyy-MM-dd", null, DateTimeStyles.None, out var night)
        && ((light.SiteUtcOffset is null ? at.LocalDateTime : at.DateTime) - night).TotalHours is > 6 and < 42 and var hour ? hour : null;

    private IReadOnlyList<(double From, double To)> MoonOver(string? night)
    {
        if (!DateOnly.TryParseExact(night, "yyyy-MM-dd", out var date) || _rows.FirstOrDefault(row => row.Lights[0].SessionId.Value == night)?.Lights[0] is not { CapturedAt.Value: { } at } light
            || Degrees("SITELAT", "LAT-OBS") is not { } latitude || Degrees("SITELONG", "LONG-OBS") is not { } longitude || latitude == 0 && longitude == 0) return [];
        return Moon.Up(date, latitude, longitude, light.SiteUtcOffset ?? TimeZoneInfo.Local.GetUtcOffset(at), 12, 36);

        double? Degrees(params string[] names)
        {
            var text = names.Select(name => Convert.ToString(light.Headers.GetValueOrDefault(name), CultureInfo.InvariantCulture)?.Trim()).FirstOrDefault(value => !string.IsNullOrEmpty(value));
            var parts = text?.TrimStart('+', '-').Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries).Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN).ToArray();
            if (parts is not { Length: > 0 } || parts.Any(double.IsNaN)) return null;
            return (text!.StartsWith('-') ? -1 : 1) * parts.Take(3).Select((part, rank) => part / Math.Pow(60, rank)).Sum();
        }
    }

    /// <summary>A night as one would tell it: when, how much, from what hour to what hour, and under which Moon.</summary>
    private List<string> SaysOf(NightRow row)
    {
        static string Clock(double hour) { var minutes = (int)Math.Round(hour * 60) % 1440; return $"{minutes / 60}:{minutes % 60:00}"; }
        var night = row.Lights[0].SessionId.Value;
        var says = new List<string> { DateTime.TryParseExact(night, "yyyy-MM-dd", null, DateTimeStyles.None, out var date) ? date.ToString("d MMMM", Culture) : T("Senza data", "No date"), $"{row.Total}, {row.Count}" };
        var hours = row.Lights.Select(HourOf).OfType<double>().ToList();
        var exposure = (row.Lights[0].ExposureSeconds.Value ?? 0) / 3600;
        says.Add(row.Filter + (hours.Count == 0 ? T(", ora non scritta nei file", ", the files do not say the hour") : T($", dalle {Clock(hours.Min())} alle {Clock(hours.Max() + exposure)}", $", from {Clock(hours.Min())} to {Clock(hours.Max() + exposure)}")));
        if (Moon.Of(night) is { } moon)
        {
            var (up, lit) = (MoonOver(night), T($"Luna {moon.Lit * 100:0}%", $"Moon {moon.Lit * 100:0}%"));
            var (rises, sets) = (up.Select(span => span.From).FirstOrDefault(hour => hour is > 18 and < 30), up.Select(span => span.To).FirstOrDefault(hour => hour is > 18 and < 30));
            says.Add(lit + (up.Count == 0 ? "" : rises > 0 ? T($", sorge alle {Clock(rises)}", $", rises at {Clock(rises)}") : sets > 0 ? T($", tramonta alle {Clock(sets)}", $", sets at {Clock(sets)}")
                : up.Any(span => span.From <= 18 && span.To >= 30) ? T(", su tutta la notte", ", up all night") : T(", sotto l’orizzonte", ", below the horizon")));
        }
        if (!row.Included) says.Add(T("Fuori dal progetto", "Out of the project"));
        return says;
    }

    /// <summary>Two filters of one colour could not be told apart: the next ones are paler.</summary>
    private static List<MapLane> Apart(List<MapLane> lanes)
    {
        var used = new Dictionary<Color, int>();
        return lanes.Select(lane =>
        {
            var (tone, times) = (lane.Colours[0], used.GetValueOrDefault(lane.Colours[0]));
            used[tone] = times + 1;
            byte Paler(byte part) => (byte)(part + (245 - part) * Math.Min(0.75, times * 0.42));
            return times == 0 ? lane : lane with { Colours = [Color.FromRgb(Paler(tone.R), Paler(tone.G), Paler(tone.B))] };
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
            tracks.Add(new(MapTrackKind.Flat, group.Key.Lane, Served(rows_), set is null ? [cell.Text, cell.Name + "?"]
                : set is { Frames.Count: > 1 } ? [T($"{set.Frames.Count} del {day}", $"{set.Frames.Count} from {day}") + note, T($"{set.Frames.Count} del {day}", $"{set.Frames.Count} from {day}")] : [T($"Master del {day}", $"Master from {day}") + note, T($"Master del {day}", $"Master from {day}")],
                set is null, set?.Frames.Select(frame => frame.Path).ToList() ?? [], cell));
        }
        foreach (var (kind, cellOf, resultOf) in new (MapTrackKind, Func<NightRow, CalibrationCell>, Func<LightCalibrationAnalysis, MatchResult>)[] { (MapTrackKind.Dark, row => row.Dark, item => item.Dark), (MapTrackKind.Bias, row => row.Bias, item => item.Bias) })
            foreach (var group in used.SelectMany(row => row.Items.GroupBy(item => resultOf(item) is { IsAccepted: true, Selected.Frame: var frame } ? frame : null).Select(part => (Row: row, Frame: part.Key)))
                .GroupBy(part => part.Frame?.Path ?? $"?{cellOf(part.Row).Text}|{part.Row.Lights[0].ExposureSeconds.Value}"))
            {
                var frame = group.First().Frame;
                var cell = CellOf(group.Select(part => cellOf(part.Row)), frame is null);
                var exposure = group.First().Row.Lights[0].ExposureSeconds.Value is { } seconds ? $"{UiFormat.Seconds(seconds)}" : "";
                IReadOnlyList<string> texts = frame is null ? [.. kind == MapTrackKind.Dark && exposure.Length > 0 ? [$"{cell.Text}, {exposure}"] : Array.Empty<string>(), cell.Text, cell.Name + "?"]
                    : [NightRow.TitleOf(frame, cell.Kind), ShortOf(frame, kind) is { Length: > 0 } brief ? brief : cell.Name];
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

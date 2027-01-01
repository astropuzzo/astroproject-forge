using Avalonia;
using Avalonia.Media;

namespace AstroForge.CrossPlatform.Views;

public sealed record MapNight(string Key, string Day, string Month, double MoonLit, bool MoonGrowing, bool IsNew);

/// <param name="Bands">What the glass lets through, in nanometres.</param>
public sealed record MapLane(string Filter, string Product, IReadOnlyList<Color> Colours, IReadOnlyList<(double From, double To)> Bands, object Tag);

/// <param name="Id">The same night and filter keep it when everything is read again.</param>
/// <param name="Files">In the order they were shot; <paramref name="Out"/> says which are left out.</param>
public sealed record MapSession(string Id, int Night, int Lane, double Exposure, IReadOnlyList<string> Files, IReadOnlySet<string> Out, object Tag);

public enum MapTrackKind { Flat, Dark, Bias }

/// <summary>A set of Flats, a Dark or a Bias, as long as the nights it calibrates.</summary>
/// <param name="Texts">What it says, from the longest to the shortest: the first that fits is written.</param>
/// <param name="Missing">Nothing fits: the place is there, and empty.</param>
public sealed record MapTrack(MapTrackKind Kind, int Lane, IReadOnlyList<int> Serves, IReadOnlyList<string> Texts, bool Missing, IReadOnlyList<string> Files, object Tag)
{
    public string Id => $"{Kind}|{Lane}|{Missing}|{Texts[0]}";
}

/// <summary>What the telescope framed.</summary>
public sealed record MapRig(double WidthDeg, double HeightDeg, string Optics, string Field, object Tag);

public sealed record MapData(IReadOnlyList<MapNight> Nights, IReadOnlyList<MapLane> Lanes, IReadOnlyList<MapSession> Sessions, IReadOnlyList<MapTrack> Tracks, MapRig? Rig);

/// <summary>How much is said beside the light: everything, the essential, or for many filters only names and lines, with the rest under the pointer.</summary>
internal sealed record MapDensity(double Label, double Flat, double Base, double Gap, double LeastPitch)
{
    public static readonly MapDensity Roomy = new(84, 36, 36, 26, 5.5), Compact = new(46, 36, 34, 20, 5.5), Dense = new(34, 13, 32, 13, 4);
    public bool NamesFlats => Flat > 20;
}

/// <summary>
/// Where everything goes. A frame is a stroke as long as its exposure and a row is always the same time, so the height of a night is its
/// hours whatever the exposures, and nights and filters can be compared by eye.
/// </summary>
internal sealed class MapPlan
{
    public const double Gutter = 236;
    private const double MostPitch = 14;
    private static readonly double[] RowTimes = [300, 600, 900, 1200, 1800, 3600, 7200, 14400];

    private readonly MapData _data;
    private readonly (double Left, double Lift, int Across, double Step)[] _stacks;
    private readonly double[] _tops, _bases;

    /// <summary>The room for the dates. In a low window Moon and day share a line.</summary>
    public double Axis { get; }
    public bool Low { get; }
    public double Column { get; }
    /// <summary>From one row to the next.</summary>
    public double Pitch { get; }
    /// <summary>How long a full row is, in seconds.</summary>
    public double RowTime { get; }
    public MapDensity Density { get; }
    /// <summary>Lower than the room there is when the map has to scroll.</summary>
    public double Bottom { get; }
    public Dictionary<MapTrack, List<Rect>> Boxes { get; } = new(ReferenceEqualityComparer.Instance);
    /// <summary>How far the words of a track may go before the next one.</summary>
    public Dictionary<MapTrack, double> Room { get; } = new(ReferenceEqualityComparer.Instance);
    public Rect[] Cells { get; }

    /// <param name="before">How long a row was until now: a line of text more or less below the map must not turn the strokes into others.</param>
    public MapPlan(MapData data, Size size, double before = 0, bool low = false)
    {
        (_data, Low, Axis) = (data, low, low ? 50 : 92);
        // Years of nights still fit side by side: thin, but all there.
        Column = Math.Clamp((size.Width - Gutter - 2) / Math.Max(1, data.Nights.Count), 2, Math.Clamp(size.Width / 5, 240, 400));
        var edge = Math.Clamp(Column * 0.055, Math.Min(2, Column * 0.12), 10);
        var around = Math.Min(4, Column * 0.12);
        var inner = Column - 2 * edge;
        var lines = Lines(data);
        // A row holds as many lines as the filter has: two bands need more height than one, and four more than two.
        var good = 7 + 1.2 * data.Lanes.Select(lane => lane.Colours.Count).DefaultIfEmpty(1).Max();
        Density = MapDensity.Dense;
        foreach (var density in new[] { MapDensity.Roomy, MapDensity.Compact, MapDensity.Dense })
        {
            var free = size.Height - Axis - 8 - data.Lanes.Count * (density.Gap + 6) - lines.Sum(group => group.Lines.Count * (group.Lane < 0 ? density.Base : density.Flat));
            var best = double.MinValue;
            foreach (var time in RowTimes)
            {
                var pitch = PitchFor(time, free, density);
                if (pitch > 0 && WorthOf(time, pitch) is var worth && worth > best) (best, RowTime, Pitch, Density) = (worth, time, pitch, density);
            }
            if (best > double.MinValue) break;
        }
        // Nothing fits: the map scrolls, and then the strokes can be as tall as they like.
        if (RowTime == 0) (RowTime, Pitch) = (RowTimes.MaxBy(time => WorthOf(time, good) - Math.Max(0, Enumerable.Range(0, data.Lanes.Count).Select(lane => RowsOf(lane, time)).DefaultIfEmpty(0).Max() * good - 80) * 0.12), good);

        // Strokes of light: closer they blur, farther they fall apart; shorter than four points they are dots, longer than seventy-odd they are bars.
        // Every frame has its say, so a few short ones do not decide for the rest.
        double WorthOf(double time, double pitch)
        {
            var (frames, lost) = (0, 0d);
            foreach (var session in data.Sessions)
            {
                var length = inner / Across(session.Exposure, time);
                frames += session.Files.Count;
                lost += session.Files.Count * (Math.Max(0, 4 - length) * 4 + Math.Max(0, length - 76) * 0.15);
            }
            return -Math.Abs(pitch - good) - lost / Math.Max(1, frames) + (time == before ? 3 : 0);
        }

        _tops = new double[data.Lanes.Count];
        _bases = new double[data.Lanes.Count];
        var y = Axis;
        for (var lane = 0; lane < data.Lanes.Count; lane++)
        {
            _tops[lane] = y;
            _bases[lane] = y += Math.Max(Density.Label, RowsOf(lane, RowTime) * Pitch + 4);
            y += 6;
            foreach (var line in lines.Where(group => group.Lane == lane).SelectMany(group => group.Lines)) { Put(line, y, Density.Flat); y += Density.Flat; }
            y += Density.Gap;
        }
        foreach (var line in lines.Where(group => group.Lane < 0).SelectMany(group => group.Lines)) { Put(line, y, Density.Base); y += Density.Base; }
        Bottom = y;

        var lifts = new Dictionary<(int, int), double>();
        _stacks = new (double, double, int, double)[data.Sessions.Count];
        Cells = new Rect[data.Sessions.Count];
        for (var index = 0; index < data.Sessions.Count; index++)
        {
            var session = data.Sessions[index];
            var across = Across(session.Exposure, RowTime);
            var lift = lifts.GetValueOrDefault((session.Night, session.Lane));
            var tall = Math.Ceiling(session.Files.Count / (double)across) * Pitch;
            lifts[(session.Night, session.Lane)] = lift + tall + Pitch * 0.8;
            _stacks[index] = (Left(session.Night) + edge, lift, across, inner / across);
            Cells[index] = new(Left(session.Night) + edge - around, Base(session.Lane) - lift - Math.Max(tall, 22) - 4, inner + 2 * around, Math.Max(tall, 22) + 6);
        }

        void Put(List<MapTrack> line, double top, double height)
        {
            for (var index = 0; index < line.Count; index++)
            {
                var track = line[index];
                var boxes = new List<Rect>();
                foreach (var night in NightsOf(data, track).Distinct().Order())
                {
                    var box = new Rect(Left(night) + edge, top, inner, height - Math.Min(4, height * 0.15));
                    // Nights next to each other are one piece.
                    if (boxes.Count > 0 && box.X - boxes[^1].Right < 2 * edge + 1) boxes[^1] = boxes[^1].WithWidth(box.Right - boxes[^1].X); else boxes.Add(box);
                }
                Boxes[track] = boxes;
                var next = index + 1 < line.Count ? Left(NightsOf(data, line[index + 1]).Min()) : Math.Max(size.Width, Left(data.Nights.Count));
                Room[track] = next - boxes[0].X - 8;
            }
        }
    }

    /// <summary>The largest pitch at which every filter's tallest night fits.</summary>
    private double PitchFor(double time, double free, MapDensity density)
    {
        for (var pitch = MostPitch; pitch >= density.LeastPitch; pitch -= 0.25)
            if (Enumerable.Range(0, _data.Lanes.Count).Sum(lane => Math.Max(density.Label, RowsOf(lane, time) * pitch + 4)) <= free) return pitch;
        return 0;
    }

    private double RowsOf(int lane, double time) => _data.Sessions.Where(session => session.Lane == lane).GroupBy(session => session.Night)
        .Select(cell => cell.Sum(session => Math.Ceiling(session.Files.Count / (double)Across(session.Exposure, time))) + (cell.Count() - 1) * 0.8).DefaultIfEmpty(0).Max();

    private static int Across(double exposure, double time) => Math.Max(1, (int)Math.Round(time / Math.Max(0.01, exposure)));
    private static IEnumerable<int> NightsOf(MapData data, MapTrack track) => track.Serves.Select(session => data.Sessions[session].Night);

    /// <summary>Tracks that do not meet share a line: two Darks on different nights, two sets of Flats.</summary>
    private static List<(int Lane, List<List<MapTrack>> Lines)> Lines(MapData data)
    {
        var groups = new List<(int, List<List<MapTrack>>)>();
        foreach (var group in data.Tracks.GroupBy(track => (track.Kind, Lane: track.Kind == MapTrackKind.Flat ? track.Lane : -1)).OrderBy(group => group.Key.Kind).ThenBy(group => group.Key.Lane))
        {
            var lines = new List<List<MapTrack>>();
            foreach (var track in group.OrderBy(track => NightsOf(data, track).Min()))
            {
                var from = NightsOf(data, track).Min();
                var line = lines.FirstOrDefault(line => NightsOf(data, line[^1]).Max() < from);
                if (line is null) lines.Add(line = []);
                line.Add(track);
            }
            groups.Add((group.Key.Lane, lines));
        }
        return groups;
    }

    /// <summary>The same nights, filters and tracks, perhaps in other places.</summary>
    public bool Fits(MapData data) => data.Nights.Count == _data.Nights.Count && data.Lanes.Count == _data.Lanes.Count && data.Sessions.Count == _data.Sessions.Count && data.Tracks.Count == _data.Tracks.Count;
    /// <summary>Where a track begins; one of other data is taken by its rank.</summary>
    public Point Start(MapTrack track) => (Boxes.TryGetValue(track, out var boxes) ? boxes : Boxes[_data.Tracks[Math.Min(_data.Tracks.Count - 1, RankOf(track))]])[0].TopLeft;
    private int RankOf(MapTrack track) => Math.Max(0, _data.Tracks.ToList().FindIndex(item => item.Id == track.Id));

    public double Left(int night) => Gutter + night * Column;
    public double Top(int lane) => _tops[lane];
    public double Base(int lane) => _bases[lane];

    /// <summary>The stroke of one frame: where it starts, the middle of its height, and how long it is.</summary>
    public (double X, double Y, double Length) PlaceOf(int session, int file)
    {
        var (left, lift, across, step) = _stacks[session];
        // A gap that can be seen, but never wider than the light it separates.
        var gap = Math.Min(2.5, step * 0.28);
        return (left + file % across * step + gap / 2, Base(_data.Sessions[session].Lane) - lift - (file / across + 0.5) * Pitch, step - gap);
    }
}

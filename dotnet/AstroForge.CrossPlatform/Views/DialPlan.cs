using AstroForge.Core.IO;
using Avalonia;
using Avalonia.Media;

namespace AstroForge.CrossPlatform.Views;

/// <param name="MoonUp">When the Moon was above the horizon, in hours of the night: 25 is one in the morning. Empty when the files do not say where they were shot.</param>
public sealed record MapNight(string Key, string Day, string Month, double MoonLit, bool MoonGrowing, bool IsNew, IReadOnlyList<(double From, double To)> MoonUp);

/// <param name="Bands">What the glass lets through, in nanometres.</param>
public sealed record MapLane(string Filter, string Product, IReadOnlyList<Color> Colours, IReadOnlyList<(double From, double To)> Bands, object Tag);

/// <param name="Id">The same night and filter keep it when everything is read again.</param>
/// <param name="Files">In the order they were shot; <paramref name="Out"/> says which are left out.</param>
/// <param name="Hours">When each was shot, as hours of the night; null where the file does not say.</param>
/// <param name="Says">The night in words, from the title down.</param>
public sealed record MapSession(string Id, int Night, int Lane, double Exposure, IReadOnlyList<string> Files, IReadOnlySet<string> Out, IReadOnlyList<double?> Hours, IReadOnlyList<string> Says, object Tag);

public enum MapTrackKind { Flat, Dark, Bias }

/// <summary>A set of Flats, a Dark or a Bias, with the nights it calibrates.</summary>
/// <param name="Texts">What it says, from the longest to the shortest: the first that fits is written.</param>
/// <param name="Missing">Nothing fits: the place is there, and empty.</param>
public sealed record MapTrack(MapTrackKind Kind, int Lane, IReadOnlyList<int> Serves, IReadOnlyList<string> Texts, bool Missing, IReadOnlyList<string> Files, object Tag)
{
    public string Id => $"{Kind}|{Lane}|{Missing}|{Texts[0]}";
}

/// <summary>What the telescope framed.</summary>
public sealed record MapRig(double WidthDeg, double HeightDeg, string Optics, string Field, object Tag);

public sealed record MapData(IReadOnlyList<MapNight> Nights, IReadOnlyList<MapLane> Lanes, IReadOnlyList<MapSession> Sessions, IReadOnlyList<MapTrack> Tracks, MapRig? Rig);

/// <summary>
/// The nights as rings around the pole, the way stars draw them: the angle is the hour, from dusk on the left to dawn on the right, and the oldest
/// night is the innermost. What calibrates them is written below, or beside them in a low window.
/// </summary>
internal sealed class DialPlan
{
    /// <summary>Under the base line: day, Moon and month.</summary>
    public const double Dates = 60;
    private const double Row = 24, HourRoom = 52;
    private readonly (double From, double To)[][] _hours;

    public Point Centre { get; }
    public double Inner { get; }
    public double Outer { get; }
    public double Pitch { get; }
    public double Thick { get; }
    /// <summary>The hours at the two ends of the base line.</summary>
    public double From { get; }
    public double To { get; }
    /// <summary>Calibrations stand beside the nights instead of under them.</summary>
    public bool Beside { get; }
    /// <summary>One column for Flats, one for Darks, one for Bias.</summary>
    public Rect[] Columns { get; }
    /// <summary>How many lines a column has, and where each is.</summary>
    public int Lines { get; }
    public IReadOnlyDictionary<MapLane, Rect> Lanes { get; }
    /// <summary>What the thin line along a night is, after the filters; null when nobody knows where the Moon was.</summary>
    public Rect? MoonKey { get; }
    public Rect Rig { get; } = new(0, 0, 200, 58);

    public DialPlan(MapData data, Size size)
    {
        _hours = data.Sessions.Select(HoursOf).ToArray();
        var shot = _hours.SelectMany(files => files).ToList();
        From = Math.Min(18, Math.Floor(shot.Select(file => file.From).DefaultIfEmpty(18).Min()));
        To = Math.Max(30, Math.Ceiling(shot.Select(file => file.To).DefaultIfEmpty(30).Max()));
        Beside = size.Height < 430;
        var most = Enum.GetValues<MapTrackKind>().Max(kind => data.Tracks.Count(track => track.Kind == kind));
        Lines = Math.Clamp(most, 1, !Beside ? 3 : size.Height < 224 ? 1 : 2);
        // "nuova" takes a line of its own under the dates.
        var extra = data.Nights.Any(night => night.IsNew) ? 12 : 0;
        var under = Beside ? 0 : 42 + extra + Lines * Row;
        var moon = data.Nights.Any(night => night.MoonUp.Count > 0);
        var keys = data.Lanes.Count + (moon ? 1 : 0);
        // Beside an open night a long list of filters goes above the rings.
        var narrow = !Beside && size.Width < 800;
        var above = narrow && keys > 3 ? keys * 21 + 6 : 0;
        var (left, right) = Beside ? (214d, 236d) : keys > 3 && !narrow ? (0d, 226d) : (0d, 0d);
        var middle = size.Height - under - Dates - (Beside ? extra : 0);
        Outer = Math.Max(70, Math.Min(middle - 24 - above, (size.Width - left - right) / 2 - HourRoom));
        Centre = new(left + (size.Width - left - right) / 2, middle);
        var nights = Math.Max(1, data.Nights.Count);
        // The words in the middle need their room; with few nights the rings stay near the rim rather than growing fat.
        Inner = Math.Min(Outer * 0.8, Math.Max(122, Outer - nights * 34));
        Pitch = (Outer - Inner) / nights;
        Thick = Math.Clamp(Pitch * 0.38, Math.Min(1, Pitch * 0.8), 11);

        if (Beside) Columns = Enumerable.Range(0, 3).Select(column => new Rect(size.Width - 220, column * size.Height / 3, 220, size.Height / 3 - 4)).ToArray();
        else
        {
            var wide = Math.Min(size.Width, Math.Max(2 * Outer, 760));
            var start = Math.Clamp(Centre.X - wide / 2, 0, Math.Max(0, size.Width - wide));
            Columns = Enumerable.Range(0, 3).Select(column => new Rect(start + column * wide / 3, size.Height - under + 12 + extra, wide / 3 - 20, under - 12 - extra)).ToArray();
        }
        var lanes = new Dictionary<MapLane, Rect>(ReferenceEqualityComparer.Instance);
        Rect Key(int row) => Beside ? new(0, 66 + row * 21, 206, 21) : keys > 3 ? new(size.Width - 250, 2 + row * 21, 250, 21)
            : new(Math.Min(Centre.X + Inner - 10, size.Width - 216), Centre.Y + 5 + row * 19, 216, 19);
        for (var lane = 0; lane < data.Lanes.Count; lane++) lanes[data.Lanes[lane]] = Key(lane);
        Lanes = lanes;
        if (moon && Pitch >= 8) MoonKey = Key(data.Lanes.Count);
    }

    /// <summary>When each file began and ended. Files that do not say follow the one before, or start in the evening.</summary>
    private static (double, double)[] HoursOf(MapSession session)
    {
        var (next, all) = (21d, new (double, double)[session.Files.Count]);
        for (var file = 0; file < all.Length; file++)
        {
            var began = file < session.Hours.Count && session.Hours[file] is { } known ? known : next;
            all[file] = (began, next = began + session.Exposure / 3600);
        }
        return all;
    }

    public double Angle(double hour) => Math.PI + (hour - From) / (To - From) * Math.PI;
    public double Radius(int night) => Inner + (night + 0.5) * Pitch;
    public (double From, double To) Hours(int session, int file) => _hours[session][file];
    public Rect Line(int column, int line) => new(Columns[column].X, Columns[column].Y + 22 + line * Row, Columns[column].Width, Row);

    /// <summary>Frames shot one after the other are one line of light; <paramref name="same"/> says which may be joined.</summary>
    public IEnumerable<(double From, double To, int File)> Runs(int session, Func<int, int, bool> same)
    {
        var files = _hours[session];
        for (var first = 0; first < files.Length;)
        {
            var last = first;
            while (last + 1 < files.Length && same(last, last + 1) && files[last + 1].From >= files[last].From && files[last + 1].From - files[last].To < Math.Max(0.06, (files[last].To - files[last].From) * 0.7)) last++;
            yield return (files[first].From, files[last].To, first);
            first = last + 1;
        }
    }

    public static Point On(Point centre, double radius, double angle) => new(centre.X + radius * Math.Cos(angle), centre.Y + radius * Math.Sin(angle));
}

using System.Globalization;
using System.Numerics;
using AstroForge.App.Services;
using AstroForge.Core.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using static AstroForge.CrossPlatform.Text;
using Vector = Avalonia.Vector;

namespace AstroForge.CrossPlatform.Views;

/// <summary>A file as it is read: what it is, the light it holds, and how long it gathered it.</summary>
public sealed record MapFile(string Path, string Label, IReadOnlyList<Color> Colours, double Seconds);

/// <summary>
/// The project as it takes shape. While the files are read they turn around the pole like stars in a long exposure, and each opens into the
/// colours of its filter when it is recognised. Then each flies to its night. Under the nights lie the Flats, Darks and Bias, as long as the
/// nights they calibrate; what is missing leaves an empty place. During the copy every file lights up when it has been checked.
/// </summary>
public sealed partial class ProjectMap : MovingControl
{
    /// <summary>One file, as a stroke of light.</summary>
    private sealed class Ray
    {
        public string? Path;
        public object? Owner;
        public IReadOnlyList<Color> Colours = White;
        // In the sky.
        public bool InSky;
        public float Angle, Radius, Arc, Magnitude = 1, Born, Read = float.MaxValue;
        public Vector2 Origin;
        // On its way.
        public readonly Vector2[] From = new Vector2[Joints];
        public float FromThick, FromApart, Start = float.MaxValue, Time, Bend;
        // In its place: the left end, the height of each line and the distance between them.
        public float X, Y, Length, Thick, Apart;
        public bool HeadRight, Leaving, Out, Waiting, Loose;
        public float Shade, Flash = -10;
    }

    private const int Joints = 19;
    private const float FlashTime = 0.45f;
    private static readonly Color[] White = [Color.Parse("#F2EFE8")];
    private static readonly IBrush Ink = Of("#F2F0EC"), Quiet = Of("#B3B0AA"), Ask = Of("#F5B252"), Line = Of("#1FFFFFFF"), Raised = Of("#0FFFFFFF");
    private static readonly IPen Empty = new ImmutablePen(Of("#F5B252"), 1.5, new ImmutableDashStyle([4, 3], 0)), Chosen = new ImmutablePen(Of("#C8FFFFFF"), 1.5), Frame = new ImmutablePen(Of("#DEDAD1"), 1.5);
    private static readonly FontFamily Face = FontFamily.Parse("avares://AstroProjectForge/Assets/Fonts#Forge Sans");

    private readonly List<Ray> _rays = [];
    private readonly Dictionary<string, Ray> _byPath = new(PathIdentity.Comparer);
    private readonly Dictionary<(string, double, FontWeight, IBrush), FormattedText> _words = [];
    private readonly Queue<MapFile> _unseen = [];
    private readonly Dictionary<string, (int Count, IReadOnlyList<Color> Colours)> _tally = [];
    private readonly Random _random = new(11);
    private MapData? _data, _pending;
    private MapPlan? _plan, _before;
    private double _skyFrom = -10, _labelsFrom = -10, _tracksFrom = -10, _sortedAt = -10, _replanned = -10;
    private float _focus;
    private int _shown;
    private bool _sky, _moving, _copying;
    private object? _hover;
    private string? _selected, _last;
    private HashSet<object>? _related;
    private double[] _landed = [];

    public ProjectMap() => (ClipToBounds, Focusable) = (true, true);

    /// <summary>The sky takes the whole window; the map stays inside these margins, clear of the title and of the bar below.</summary>
    public Thickness Inset
    {
        get => _inset;
        set { if (_inset == value) return; _inset = value; if (_data is { } data) Arrange(data, false); }
    }
    private Thickness _inset = new(28, 104, 28, 150);
    private Rect Area => new Rect(Bounds.Size).Deflate(_inset);
    /// <summary>The window is low: the dates take less, and the nights more.</summary>
    public bool Low { get => _low; set { if (_low == value) return; _low = value; if (_data is { } data) Arrange(data, false); } }
    private bool _low;
    /// <summary>The files are still turning: nothing has its place yet.</summary>
    public bool InSky => _sky;
    public bool IsEmpty => _data is null && !_sky;
    /// <summary>The sky turns and nobody has said yet where the files go.</summary>
    public bool IsWaiting => _sky && _pending is null;
    public MapData? Data => _data;
    /// <summary>The files are turning or on their way.</summary>
    public bool IsMoving => _sky || Landed is not null;
    /// <summary>Everything goes to its place at once: movement is turned off, or nobody is looking because the list is on screen.</summary>
    private bool Still => Motion.Reduced && !Manual || !IsVisible;
    /// <summary>The sky has started, or has just let the files go.</summary>
    public event Action? SkyChanged;
    /// <summary>How much of what surrounds the map should be seen: nothing while the sky turns, then it comes up with the nights.</summary>
    public double Around => _sky ? 0 : _labelsFrom < 0 ? 1 : Motion.Out((Clock - _labelsFrom) / 0.9);
    /// <summary>What has reached its place so far, while the files are on their way.</summary>
    public (double Seconds, int Frames, int Nights)? Landed { get; private set; }
    /// <summary>Something has moved.</summary>
    public event Action? Moved;
    /// <summary>Where the masters of the library come from.</summary>
    public Point Library { get; set; } = new(1000, 20);
    /// <summary>The night that is open beside the map, by its <see cref="MapSession.Id"/>.</summary>
    public string? Selected { get => _selected; set { _selected = value; InvalidateVisual(); } }
    /// <summary>A night, a track, a filter or the field is under the pointer, or nothing; and where it is.</summary>
    public event Action<object?, Rect>? Hovered;
    /// <summary>One of them was chosen; nothing is the empty ground.</summary>
    public event Action<object?, Rect>? Picked;
    /// <summary>A night goes into the project, or out of it.</summary>
    public event Action<MapSession>? Toggled;

    private static ImmutableSolidColorBrush Of(string colour) => new(Color.Parse(colour));

    // ---- The sky ----

    /// <summary>Files are about to be read: they will turn until it is known what they are.</summary>
    /// <param name="from">Where they were dropped.</param>
    /// <param name="brief">A project already known: a glance is enough.</param>
    public void Watch(Point? from = null, bool brief = false)
    {
        Clear();
        if (Still) return;
        (_sky, _skyFrom, _skyLasts, _brief, _dropped, _nextStar) = (true, Clock, brief ? 1.1 : 2.1, brief, from, 1);
        SkyChanged?.Invoke();
        Wake();
    }

    /// <summary>How many files there are: one star each.</summary>
    public void Expect(int files)
    {
        if (!_sky || files <= _rays.Count) return;
        var origin = _dropped ?? Pole;
        var size = Bounds.Size;
        for (var last = _nextStar + files * 20; _rays.Count < files && _nextStar < last; _nextStar++)
        {
            var index = _nextStar;
            // Even without being regular, as stars are, and clear of the words at the pole.
            var (x, y) = ((Halton(index, 2) * 1.04 - 0.02) * size.Width - Pole.X, (Halton(index, 3) * 1.04 - 0.02) * size.Height - Pole.Y);
            if (x * x / (210 * 210) + y * y / (130 * 130) < 1) continue;
            _rays.Add(new()
            {
                InSky = true, Angle = (float)Math.Atan2(y, x), Radius = (float)Math.Sqrt(x * x + y * y), Arc = 0.005f, Magnitude = 0.4f + 0.6f * MathF.Pow((float)_random.NextDouble(), 1.6f), Born = (float)(Clock + _random.NextDouble() * 0.3), Origin = new((float)origin.X, (float)origin.Y)
            });
        }
        Wake();

        static double Halton(int index, int by) { double part = 1, sum = 0; while (index > 0) { part /= by; sum += part * (index % by); index /= by; } return sum; }
    }

    private double _skyLasts;
    private bool _brief;
    private Point? _dropped;
    private int _nextStar;

    /// <summary>These have been read.</summary>
    public void Read(IEnumerable<MapFile> files)
    {
        foreach (var file in files) if (_known.Add(file.Path)) _unseen.Enqueue(file);
        Expect(_known.Count);
    }
    private readonly HashSet<string> _known = new(PathIdentity.Comparer);

    private Point Pole => new(Bounds.Width / 2, Bounds.Height * 0.48);

    private void Recognise()
    {
        // At the pace of the eye when the files come all at once, as they do the second time.
        var allowed = (int)(_rays.Count * Motion.InOut((float)((Clock - _skyFrom - 0.15 * _skyLasts) / (0.7 * _skyLasts))));
        while (_unseen.Count > 0 && _shown < Math.Min(allowed, _rays.Count))
        {
            var file = _unseen.Dequeue();
            var ray = _rays[_shown++];
            (ray.Path, ray.Read, ray.Colours) = (file.Path, (float)Clock, file.Colours.Count > 0 ? file.Colours : White);
            ray.Arc = 0.21f * (float)Math.Clamp(Math.Sqrt(file.Seconds / 600), 0.06, 1.3);
            _byPath.TryAdd(file.Path, ray);
            var (count, colours) = _tally.GetValueOrDefault(file.Label, (0, file.Colours));
            _tally[file.Label] = (count + 1, colours);
        }
        if (_pending is { } ready && _unseen.Count == 0 && Clock - _skyFrom > _skyLasts) { _pending = null; Arrange(ready, true); }
    }

    // ---- The project ----

    /// <summary>Puts every file in its place: from the sky one night after the other, otherwise gliding from where it was.</summary>
    /// <param name="anew">Another target: the nights drawn fall away, and its own come one by one from where it was chosen.</param>
    public void Show(MapData data, bool anew = false, Point? from = null)
    {
        _from = from;
        if (_sky)
        {
            // A project opened again is not read file by file: its files are all known at once.
            Read(data.Sessions.SelectMany(session => session.Files.Select(file => new MapFile(file, data.Lanes[session.Lane].Filter, data.Lanes[session.Lane].Colours, session.Exposure))));
            _pending = data;
            Wake();
            return;
        }
        Arrange(data, (anew || _data is null) && !Still);
    }
    private Point? _from;

    public void Clear()
    {
        _rays.Clear(); _byPath.Clear(); _unseen.Clear(); _tally.Clear(); _known.Clear();
        var turning = _sky;
        if (_hover is not null) Hovered?.Invoke(null, default);
        (_data, _pending, _plan, _sky, _copying, _shown, _selected, _hover, _related, _picked, _focus, _labelsFrom, _tracksFrom) = (null, null, null, false, false, 0, null, null, null, null, 0, -10, -10);
        if (turning) SkyChanged?.Invoke();
        InvalidateVisual();
    }

    private void Arrange(MapData data, bool sort)
    {
        var still = Still;
        var hovered = IdOf(_hover);
        var turning = _sky;
        (_data, _sky, _picked) = (data, false, null);
        if (turning) SkyChanged?.Invoke();
        // What was under the pointer belongs to the data just replaced.
        _hover = Find(hovered);
        _related = Related(_hover);
        if (hovered is not null && _hover is null) Hovered?.Invoke(null, default);
        var area = Area;
        // Words slide with what they name, as long as there is the same to name.
        (_before, _replanned) = (_plan is { } old && !sort && !still && old.Fits(data) ? old : null, Clock);
        _plan = new MapPlan(data, area.Size, _plan is { } drawn && drawn.Fits(data) ? drawn.RowTime : 0, _low);
        _landed = new double[data.Lanes.Count];
        if (!sort) foreach (var session in data.Sessions) _landed[session.Lane] += session.Exposure * (session.Files.Count - session.Out.Count);
        _scrollTo = sort ? 0 : Math.Min(_scrollTo, Overflow);
        if (sort || still) _scroll = _scrollTo;
        var spare = new Queue<Ray>(_rays.Where(ray => ray.Path is null));
        var used = new HashSet<Ray>();
        var last = Clock;
        var slow = Math.Min(0.17, 1.7 / Math.Max(1, data.Nights.Count)) * (_brief ? 0.6 : 1);
        for (var index = 0; index < data.Sessions.Count; index++)
        {
            var session = data.Sessions[index];
            var colours = data.Lanes[session.Lane].Colours;
            for (var file = 0; file < session.Files.Count; file++)
            {
                var (x, y, length) = _plan.PlaceOf(index, file);
                var ray = Take(session.Files[file], session, colours, true);
                ray.Out = session.Out.Contains(session.Files[file]);
                // One night after the other, in the order they were lived.
                var delay = sort ? session.Night * slow + session.Lane * 0.06 + file * Math.Min(0.007, 0.55 / session.Files.Count) + _random.NextDouble() * 0.06 : 0;
                Send(ray, area.X + x, area.Y + y, length, Lines(_plan.Pitch - Math.Max(1.5, _plan.Pitch * 0.3), colours.Count), still ? 0 : delay, still ? 0 : sort ? 1.1 : 0.5, sort ? (_random.NextDouble() - 0.5) * 240 : 0, sort);
                last = Math.Max(last, ray.Start + ray.Time);
            }
        }
        var order = 0;
        foreach (var track in data.Tracks.Where(track => !track.Missing).OrderBy(track => track.Kind).ThenBy(track => track.Lane))
        {
            var boxes = _plan.Boxes[track];
            var colours = track.Kind == MapTrackKind.Flat ? data.Lanes[track.Lane].Colours : track.Kind == MapTrackKind.Dark ? DarkTone : BiasTone;
            var whole = boxes.Sum(box => box.Width);
            var files = track.Files.Count == 0 ? ["?"] : track.Files;
            var wait = sort ? last - Clock - 0.5 + order++ * 0.14 : 0;
            if (files.Count == 1)
                // One file stretches under all the nights it serves.
                foreach (var box in boxes) Lay(files[0], box.X, box.Width, wait);
            else
                for (var file = 0; file < files.Count; file++)
                {
                    var (at, step) = (whole * file / files.Count, whole / files.Count);
                    var box = boxes[0];
                    foreach (var next in boxes) { box = next; if (at < next.Width - 0.01) break; at -= next.Width; }
                    Lay(files[file], box.X + at, step - Math.Min(2.5, step * 0.3), sort ? wait + file * 0.006 : 0);
                }

            void Lay(string file, double x, double length, double delay)
            {
                // A file laid in two places, under nights that are apart or under two filters, is two strokes.
                var name = file;
                for (var again = 1; _byPath.TryGetValue(name, out var taken) && used.Contains(taken); again++) name = $"{file}#{again}";
                var ray = Take(name, track, colours, false);
                ray.Out = false;
                Send(ray, area.X + x, area.Y + boxes[0].Y + 4, length, Lines(3.6, colours.Count), still ? 0 : delay, still ? 0 : sort ? 1.1 : 0.5, sort ? -120 : 0, sort);
            }
        }
        // With nothing moving, what leaves is simply gone.
        if (still)
        {
            foreach (var ray in _rays.Where(ray => !used.Contains(ray)).ToList()) { _rays.Remove(ray); if (ray.Path is not null) _byPath.Remove(ray.Path); }
            foreach (var ray in _rays) ray.Shade = Aim(ray);
        }
        foreach (var ray in _rays.Where(ray => !used.Contains(ray) && !ray.Leaving))
        {
            // Not of this project: a falling star.
            var (from, _) = (HeadOf(ray), ray.Leaving = true);
            ray.Owner = null;
            Send(ray, from.X + 90 + _random.NextDouble() * 120, from.Y + 150 + _random.NextDouble() * 160, 2, (ray.Thick, 0), _random.NextDouble() * 0.5, still ? 0 : 0.8, 0, false);
        }
        if (sort) (_labelsFrom, _tracksFrom, _sortedAt) = (Clock + 0.05, last - 0.35, last);
        else if (_labelsFrom < 0) (_labelsFrom, _tracksFrom) = (Clock - 5, Clock - 5);
        Wake();

        static (double Thick, double Apart) Lines(double tall, int lines) => lines <= 1 ? (tall, 0) : ((tall - (lines - 1) * Math.Min(1, tall * 0.2)) / lines, (tall - (lines - 1) * Math.Min(1, tall * 0.2)) / lines + Math.Min(1, tall * 0.2));

        Ray Take(string path, object owner, IReadOnlyList<Color> colours, bool frame)
        {
            if (!_byPath.TryGetValue(path, out var ray))
            {
                if (spare.Count > 0) ray = spare.Dequeue();
                else
                {
                    // A master that was not among the files comes from the library; a frame added later rises from below.
                    _rays.Add(ray = new() { Thick = 1.6f });
                    var (x, y) = !frame ? (Library.X, Library.Y) : _from is { } start ? (start.X + (_random.NextDouble() - 0.5) * 60, start.Y) : (Bounds.Width / 2 + (_random.NextDouble() - 0.5) * 200, Bounds.Height + 30);
                    (ray.X, ray.Y, ray.Length, ray.Start) = ((float)x, (float)y, 1, (float)Clock);
                    Array.Fill(ray.From, new((float)x, (float)y));
                }
                ray.Path = path;
                _byPath[path] = ray;
            }
            used.Add(ray);
            (ray.Owner, ray.Colours, ray.Leaving) = (owner, colours, false);
            return ray;
        }
    }

    private const float SkyThick = 1.4f, SkyApart = 2.3f;
    private static readonly Color[] DarkTone = [Color.Parse("#8F8C86")], BiasTone = [Color.Parse("#5D5B57")];

    /// <summary>From where it is now to a new place, by way of a curve.</summary>
    private void Send(Ray ray, double x, double y, double length, (double Thick, double Apart) lines, double delay, double time, double bend, bool flash)
    {
        // A bar that changes height while the files fly moves their places a little: they go on, to the new ones.
        if (!flash && ray.Loose && Clock < _sortedAt && Clock < ray.Start + ray.Time && !ray.Leaving)
        {
            (ray.X, ray.Y, ray.Length, ray.Thick, ray.Apart) = ((float)x, (float)y, (float)length, (float)lines.Thick, (float)lines.Apart);
            return;
        }
        // One still turning leaves from wherever the sky has carried it; one caught on its way leaves from there.
        if (ray.InSky && Clock >= ray.Start) ray.InSky = false;
        if (!ray.InSky)
        {
            Span<Vector2> spine = stackalloc Vector2[Joints];
            Shape(ray, (float)Clock, spine, out ray.FromThick, out ray.FromApart);
            spine.CopyTo(ray.From);
        }
        else (ray.FromThick, ray.FromApart) = (SkyThick, SkyApart);
        (ray.X, ray.Y, ray.Length, ray.Thick, ray.Apart) = ((float)x, (float)y, (float)length, (float)lines.Thick, (float)lines.Apart);
        (ray.Start, ray.Time, ray.Bend) = ((float)(Clock + Math.Max(0, delay)), (float)time, (float)bend);
        // Sorting, each goes its own way; making room, they move as one: crossing each other they would add up to white.
        ray.Loose = flash;
        if (flash) ray.HeadRight = x + length / 2 > (ray.InSky ? SkyPoint(ray, 0, ray.Start).X : ray.From[0].X);
        if (flash) ray.Flash = ray.Start + ray.Time * 0.9f;
    }

    private Vector2 SkyPoint(Ray ray, float share, float now)
    {
        // Counter-clockwise, as the northern sky turns; the trail grows behind from the moment the file is known.
        var grown = MathF.Max(2.4f / ray.Radius, ray.Arc * Motion.Out((now - ray.Read) / 0.9f));
        var angle = ray.Angle - (now - (float)_skyFrom - 1) * 0.13f + share * grown;
        var place = new Vector2((float)Pole.X + ray.Radius * MathF.Cos(angle), (float)Pole.Y + ray.Radius * MathF.Sin(angle));
        var out_ = Motion.Out((now - ray.Born) / 0.9f);
        return out_ >= 1 ? place : Vector2.Lerp(ray.Origin, place, out_);
    }

    /// <summary>The stroke at this moment, from its head to its tail.</summary>
    private void Shape(Ray ray, float now, Span<Vector2> spine, out float thick, out float apart)
    {
        var at = now < ray.Start ? 0 : ray.Time <= 0 ? 1 : Math.Clamp((now - ray.Start) / ray.Time, 0, 1);
        if (ray.InSky && (_sky || at <= 0))
        {
            for (var joint = 0; joint < spine.Length; joint++) spine[joint] = SkyPoint(ray, joint / (float)(spine.Length - 1), now);
            (thick, apart) = (SkyThick, SkyApart * Motion.Out((now - ray.Read) / 0.7f));
            return;
        }
        // In flight it stays as thin as a star's trail, and opens to its height as it lands.
        var open = Motion.InOut(ray.Loose ? (at - 0.62f) / 0.38f : at);
        (thick, apart) = (ray.FromThick + (ray.Thick - ray.FromThick) * open, ray.FromApart + (ray.Apart - ray.FromApart) * open);
        for (var joint = 0; joint < spine.Length; joint++)
        {
            var share = joint / (float)(spine.Length - 1);
            var to = new Vector2(ray.X + ray.Length * (ray.HeadRight ? 1 - share : share), ray.Y);
            if (at >= 1) { spine[joint] = to; continue; }
            // The head leaves first and the tail follows: in flight the stroke stretches, and it gathers itself on arrival.
            var moved = Motion.InOut(ray.Loose ? Math.Clamp(at * 1.22f - share * 0.22f, 0, 1) : at);
            var from = ray.InSky ? SkyPoint(ray, share, ray.Start) : ray.From[joint * (Joints - 1) / (spine.Length - 1)];
            var way = to - from;
            var far = way.Length();
            // A star leaves the way it was going, along its circle, and bends towards its night; anything else takes a plain curve.
            var turn = ray.InSky ? new Vector2(from.Y - (float)Pole.Y, (float)Pole.X - from.X) : new(-way.Y, way.X);
            var by = from + (ray.InSky ? turn / MathF.Max(1, turn.Length()) * MathF.Min(360, far * 0.55f) : way / 2 + turn / MathF.Max(1, far) * ray.Bend);
            spine[joint] = Vector2.Lerp(Vector2.Lerp(from, by, moved), Vector2.Lerp(by, to, moved), moved);
        }
    }

    private Vector2 HeadOf(Ray ray) { Span<Vector2> spine = stackalloc Vector2[Joints]; Shape(ray, (float)Clock, spine, out _, out _); return spine[0]; }

    // ---- The copy ----

    /// <summary>The copy starts: what has to be copied goes dark, to light up again once copied and checked.</summary>
    public void StartCopy(IEnumerable<string> files)
    {
        Hover(null);
        _copying = true;
        foreach (var file in files) foreach (var ray in RaysOf(file)) ray.Waiting = true;
        Wake();
    }

    public void Done(string file)
    {
        foreach (var ray in RaysOf(file).Where(ray => ray.Waiting)) (ray.Waiting, ray.Shade, ray.Flash) = (false, 1, Still ? -10 : (float)Clock);
        Wake();
    }

    private IEnumerable<Ray> RaysOf(string file)
    {
        for (var (name, again) = (file, 1); _byPath.TryGetValue(name, out var ray); name = $"{file}#{again++}") if (!ray.Leaving) yield return ray;
    }

    /// <summary>The copy is over. When it went well, one wave of light runs from the first night to the last.</summary>
    public void EndCopy(bool made)
    {
        _copying = false;
        foreach (var ray in _rays)
        {
            ray.Waiting = false;
            if (made && !Still && !ray.Leaving && !ray.Out) ray.Flash = (float)(Clock + 0.1 + ray.X / Math.Max(1, Bounds.Width) * 0.9);
        }
        Wake();
    }

    // ---- Time ----

    protected override bool Step(double seconds)
    {
        var (now, soft) = (Clock, 1 - MathF.Exp(-(float)seconds * 13));
        _moving = _sky || now < _tracksFrom + 1.5 || _before is not null && now < _replanned + GlideTime;
        if (_sky) Recognise();
        Near(ref _focus, _related is null ? 0 : 1);
        if (Math.Abs(_scrollTo - _scroll) > 0.5) { _scroll += (_scrollTo - _scroll) * soft; _moving = true; } else _scroll = _scrollTo;
        if (_data is not null) Array.Clear(_landed);
        var (landed, flying) = (0, 0);
        var nights = new HashSet<int>();
        foreach (var ray in _rays)
        {
            Near(ref ray.Shade, Aim(ray));
            if (now < ray.Start + ray.Time + 0.05 || now < ray.Flash + FlashTime && ray.Flash > 0) _moving = true;
            if (ray is not { Out: false, Leaving: false, Owner: MapSession session }) continue;
            if (now < _sortedAt && now < ray.Start + ray.Time * 0.9) { flying++; continue; }
            _landed[session.Lane] += session.Exposure;
            landed++;
            nights.Add(session.Night);
        }
        _rays.RemoveAll(ray =>
        {
            if (!ray.Leaving || ray.Shade > 0.01f || now < ray.Start) return false;
            if (ray.Path is not null) _byPath.Remove(ray.Path);
            return true;
        });
        Landed = flying > 0 && !_sky ? (_landed.Sum(), landed, nights.Count) : null;
        Moved?.Invoke();
        return _moving;

        void Near(ref float value, float target)
        {
            if (Math.Abs(target - value) < 0.006f) { value = target; return; }
            value += (target - value) * soft;
            _moving = true;
        }
    }

    /// <summary>How bright a stroke should be now.</summary>
    private float Aim(Ray ray) => ray.Leaving ? ray.Start > Clock ? ray.Shade : 0 : _sky || ray.Owner is null ? ray.Read <= Clock ? 1 : 0.85f
        : (ray.Waiting ? 0.16f : ray.Out ? 0.2f : 1) * (_related is not null && (!_related.Contains(ray.Owner) || _picked?.Contains(ray.Path ?? "") == false) ? 0.26f : 1);

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_data is { } data && e.NewSize.Width > 50) Arrange(data, false);
    }
}

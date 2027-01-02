using AstroForge.App.Services;
using AstroForge.Core.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Views;

/// <summary>A file as it is read: what it is, the light it holds, and how long it gathered it.</summary>
public sealed record MapFile(string Path, string Label, IReadOnlyList<Color> Colours, double Seconds);

/// <summary>
/// The project as the sky drew it. While the files are read they turn around the pole like stars in a long exposure; still turning, they gather into
/// rings, one for each night, each frame at the hour it was shot. During the copy the rings light up again, file by file, once checked.
/// </summary>
public sealed partial class ProjectMap : MovingControl
{
    /// <summary>One file, as a star.</summary>
    private sealed class Star
    {
        public double Radius, Angle, Tail, Light, Born, Late;
        public double Read = double.MaxValue;
        public Color Colour = White;
        // Where it goes: a night, an hour; or nowhere, and it fades.
        public int Night = -1;
        public double To, Length;
        public Color Becomes = White;
    }

    private static readonly Color White = Color.Parse("#DEDCE6");
    private static readonly IBrush Ink = Of("#F2F0EC"), Quiet = Of("#B3B0AA"), Ask = Of("#F5B252"), Raised = Of("#12FFFFFF");
    private static readonly IPen Empty = new ImmutablePen(Of("#F5B252"), 1.5, new ImmutableDashStyle([4, 3], 0)), Chosen = new ImmutablePen(Of("#C8FFFFFF"), 1.5), Frame = new ImmutablePen(Of("#DEDAD1"), 1.5);
    private static readonly FontFamily Face = FontFamily.Parse("avares://AstroProjectForge/Assets/Fonts#Forge Sans");

    private readonly List<Star> _stars = [];
    private readonly (double Radius, double Angle, double Light)[] _field;
    private readonly Dictionary<(string, double, FontWeight, IBrush), FormattedText> _words = [];
    private readonly Queue<MapFile> _unseen = [];
    private readonly Dictionary<string, (int Count, Color Colour)> _tally = [];
    private readonly HashSet<string> _known = new(PathIdentity.Comparer), _waiting = new(PathIdentity.Comparer);
    private readonly Dictionary<string, double> _shades = [], _radii = [], _began = [];
    private readonly Random _random = new(11);
    private MapData? _data, _pending;
    private DialPlan? _plan;
    private Point _centre;
    private double _skyFrom = -10, _skyLasts, _sortedFrom = -10, _sortLasts, _settled = -10, _labels = -10, _wave = -10, _middle;
    private int _shown;
    private bool _sky, _brief, _copying, _low;
    private object? _hover;
    private string? _selected, _last;
    private (double Radius, double Hour)? _newest;
    private HashSet<object>? _related;

    public ProjectMap()
    {
        (ClipToBounds, Focusable) = (true, true);
        var random = new Random(5);
        _field = Enumerable.Range(0, 420).Select(_ => (Math.Sqrt(random.NextDouble()), random.NextDouble() * Math.Tau, 0.08 + 0.5 * Math.Pow(random.NextDouble(), 3))).ToArray();
    }

    /// <summary>The sky takes the whole window; the nights stay inside these margins, clear of the title and of the bar below.</summary>
    public Thickness Inset { get => _inset; set { if (_inset == value) return; _inset = value; if (_data is { } data) Arrange(data); } }
    private Thickness _inset = new(28, 104, 28, 150);
    private Rect Area => new Rect(Bounds.Size).Deflate(_inset);
    public bool Low { get => _low; set { if (_low == value) return; _low = value; if (_data is { } data) Arrange(data); } }

    /// <summary>The files are still turning: nothing has its place yet.</summary>
    public bool InSky => _sky;
    public bool IsEmpty => _data is null && !_sky;
    /// <summary>The sky turns and nobody has said yet where the files go.</summary>
    public bool IsWaiting => _sky && _pending is null;
    /// <summary>The files are turning or on their way.</summary>
    public bool IsMoving => _sky || _data is not null && Clock < _settled;
    public MapData? Data => _data;
    /// <summary>How much of what surrounds the nights should be seen: nothing while the sky turns, then it comes up with them.</summary>
    public double Around => _sky ? 0 : _labels < 0 ? 1 : Motion.Out((Clock - _labels) / 1.1);
    /// <summary>The night that is open beside the rings, by its <see cref="MapSession.Id"/>.</summary>
    public string? Selected { get => _selected; set { if (_selected == value) return; _selected = value; Wake(); } }
    /// <summary>The sky has started, or has just let the files go.</summary>
    public event Action? SkyChanged;
    /// <summary>Where the sky of the start page turned: the next one begins there, and comes to the middle.</summary>
    public Point? Pole { get; set; }
    /// <summary>For how long the sky has been turning.</summary>
    public double Opened => Clock - _skyFrom;
    /// <summary>The words for a calibration, a filter or the telescope.</summary>
    public Func<object, IReadOnlyList<string>>? Tell { get; set; }
    /// <summary>What the middle of the rings says now; null for the whole project.</summary>
    public IReadOnlyList<string>? Telling => _sky || _copying ? null : Speaking is { } night ? night.Says : _hover is not null ? _told : null;
    private IReadOnlyList<string>? _told, _said;
    private bool _ofNight;
    /// <summary>Something has moved.</summary>
    public event Action? Moved;
    /// <summary>A night, a calibration, a filter or the field is under the pointer, or nothing; and where it is.</summary>
    public event Action<object?, Rect>? Hovered;
    /// <summary>One of them was chosen; nothing is the empty ground.</summary>
    public event Action<object?, Rect>? Picked;
    /// <summary>A night goes into the project, or out of it.</summary>
    public event Action<MapSession>? Toggled;

    /// <summary>Everything goes to its place at once: movement is turned off, or nobody is looking because the list is on screen.</summary>
    private bool Still => Motion.Reduced && !Manual || !IsVisible;
    private static ImmutableSolidColorBrush Of(string colour) => new(Color.Parse(colour));

    // ---- The sky ----

    /// <summary>Files are about to be read: they will turn until it is known what they are.</summary>
    /// <param name="brief">A project already known: a glance is enough.</param>
    public void Watch(bool brief = false)
    {
        Clear();
        if (Still) return;
        (_sky, _skyFrom, _skyLasts, _brief) = (true, Clock, brief ? 1.2 : 2.8, brief);
        _centre = Pole ?? Middle_;
        Pole = null;
        SkyChanged?.Invoke();
        Wake();
    }

    private Point Middle_ => new(Bounds.Width / 2, Bounds.Height * 0.56);

    /// <summary>How many files there are: one star each.</summary>
    public void Expect(int files)
    {
        if (!_sky || files <= _stars.Count) return;
        var far = new Vector(Bounds.Width, Bounds.Height).Length * 0.56;
        while (_stars.Count < files)
            _stars.Add(new()
            {
                Radius = 150 + Math.Pow(_random.NextDouble(), 0.7) * Math.Max(50, far - 150), Angle = _random.NextDouble() * Math.Tau, Tail = 0.1 + _random.NextDouble() * 0.24,
                Light = 0.25 + 0.75 * _random.NextDouble(), Born = Clock + _random.NextDouble() * 0.4, Late = _random.NextDouble()
            });
        Wake();
    }

    /// <summary>These have been read.</summary>
    public void Read(IEnumerable<MapFile> files)
    {
        foreach (var file in files) if (_known.Add(file.Path)) _unseen.Enqueue(file);
        Expect(_known.Count);
    }

    private void Recognise()
    {
        // At the pace of the eye when the files come all at once, as they do the second time.
        var allowed = (int)(_stars.Count * Motion.InOut((float)((Clock - _skyFrom - 0.1 * _skyLasts) / Math.Max(0.01, 0.8 * _skyLasts))));
        while (_unseen.Count > 0 && _shown < Math.Min(allowed, _stars.Count))
        {
            var (file, star) = (_unseen.Dequeue(), _stars[_shown++]);
            (star.Read, star.Becomes) = (Clock, file.Colours.Count > 0 ? file.Colours[0] : White);
            _tally[file.Label] = (_tally.GetValueOrDefault(file.Label).Count + 1, file.Label is "Flat" ? White : star.Becomes);
        }
        if (_pending is { } ready && _unseen.Count == 0 && Clock - _skyFrom > _skyLasts) Settle(ready);
    }

    private const double Speed = 0.15;
    private double AngleOf(Star star, double now) => star.Angle + (now - _skyFrom) * Speed;

    /// <summary>The turning sky closes into rings like a fan: every star keeps its order around the pole, so that none crosses another.</summary>
    private void Settle(MapData data)
    {
        _pending = null;
        _sky = false;
        (_sortedFrom, _sortLasts) = (Clock, _brief ? 2.4 : 3.8);
        _settled = Clock + _sortLasts + 0.6;
        _labels = _settled - 0.9;
        Arrange(data);
        var places = data.Sessions.SelectMany((session, index) => Enumerable.Range(0, session.Files.Count).Where(file => !session.Out.Contains(session.Files[file]))
            .Select(file => (session.Night, Hours: _plan!.Hours(index, file), data.Lanes[session.Lane].Colours[0]))).OrderBy(place => place.Hours.From).ToList();
        // From just before dusk all the way around: each has a little way to go, always forward.
        var start = Math.PI - Math.Tau + Math.PI - 0.45;
        double Turned(Star star) => start + ((AngleOf(star, Clock) - start) % Math.Tau + Math.Tau) % Math.Tau;
        foreach (var star in _stars) (star.Colour, star.Night, star.Angle) = (Mix(White, star.Becomes, Seen(star)), -1, Turned(star));
        var goers = _stars.OrderBy(star => star.Late).Take(places.Count).OrderBy(star => star.Angle).ToList();
        for (var rank = 0; rank < goers.Count; rank++)
        {
            var place = places[(int)((long)rank * places.Count / goers.Count)];
            var (from, to) = (_plan!.Angle(place.Hours.From), _plan.Angle(place.Hours.To));
            (goers[rank].Night, goers[rank].To, goers[rank].Length, goers[rank].Becomes) = (place.Night, from, to - from, place.Item3);
        }
        SkyChanged?.Invoke();
        Wake();
    }

    private double Seen(Star star) => star.Read > Clock ? 0 : Motion.InOut((float)((Clock - star.Read) / 1.2));
    private static Color Mix(Color one, Color other, double share) => Color.FromRgb((byte)(one.R + (other.R - one.R) * share), (byte)(one.G + (other.G - one.G) * share), (byte)(one.B + (other.B - one.B) * share));

    // ---- The project ----

    /// <param name="anew">Another target: its nights are drawn again from dusk.</param>
    public void Show(MapData data, bool anew = false)
    {
        if (_sky)
        {
            // A project opened again is not read file by file: its files are all known at once.
            Read(data.Sessions.SelectMany(session => session.Files.Select(file => new MapFile(file, data.Lanes[session.Lane].Filter, data.Lanes[session.Lane].Colours, session.Exposure))));
            _pending = data;
            Wake();
            return;
        }
        var first = _data is null;
        if (anew || first) { _stars.Clear(); _began.Clear(); _radii.Clear(); _shades.Clear(); }
        Arrange(data);
        // Nights not seen before are drawn as they were shot, from dusk to dawn.
        var late = 0;
        foreach (var night in data.Nights.Where(night => !_began.ContainsKey(night.Key))) _began[night.Key] = Still ? -10 : Clock + Math.Min(0.8, late++ * 0.07);
        if (!Still && late > 0) _settled = Math.Max(_settled, Clock + Math.Min(0.8, late * 0.07) + Sweep);
        if (first) _labels = Still ? -10 : Clock + 0.1;
        Wake();
    }
    private const double Sweep = 1.3;

    public void Clear()
    {
        _stars.Clear(); _unseen.Clear(); _tally.Clear(); _known.Clear(); _waiting.Clear(); _shades.Clear(); _radii.Clear(); _began.Clear();
        var turning = _sky;
        if (_hover is not null) Hovered?.Invoke(null, default);
        (_data, _pending, _plan, _sky, _copying, _shown, _selected, _hover, _related, _picked, _labels, _settled, _wave, _newest, _middle) = (null, null, null, false, false, 0, null, null, null, null, -10, -10, -10, null, 0);
        if (turning) SkyChanged?.Invoke();
        InvalidateVisual();
    }

    private void Arrange(MapData data)
    {
        var hovered = IdOf(_hover);
        var fresh = _data is null;
        (_data, _picked) = (data, null);
        // What was under the pointer belongs to the data just replaced.
        _hover = Find(hovered);
        _related = Related(_hover);
        _told = _hover is null or MapSession ? null : Tell?.Invoke(_hover);
        if (hovered is not null && _hover is null) Hovered?.Invoke(null, default);
        _plan = new DialPlan(data, Area.Size);
        if (Clock < _settled && _stars.Count > 0)
        {
            foreach (var (night, rank) in data.Nights.Select((night, rank) => (night.Key, rank))) (_began[night], _radii[night]) = (-10, _plan.Radius(rank));
            Wake();
            return;
        }
        if (fresh || Still) { _centre = _plan.Centre + new Vector(_inset.Left, _inset.Top); foreach (var (night, rank) in data.Nights.Select((night, rank) => (night.Key, rank))) _radii[night] = _plan.Radius(rank); }
        Wake();
    }

    // ---- The copy ----

    /// <summary>The copy starts: what has to be copied goes dark, to light up again once copied and checked.</summary>
    public void StartCopy(IEnumerable<string> files)
    {
        Hover(null);
        _copying = true;
        _newest = null;
        _waiting.UnionWith(files);
        Wake();
    }

    public void Done(string file)
    {
        if (!_waiting.Remove(file) || _data is not { } data || _plan is not { } plan) return;
        for (var session = 0; session < data.Sessions.Count; session++)
            if (data.Sessions[session].Files is List<string> files && files.IndexOf(file) is >= 0 and var at) _newest = (plan.Radius(data.Sessions[session].Night), plan.Hours(session, at).To);
        Wake();
    }

    /// <summary>The copy is over. When it went well, dawn goes once around the nights.</summary>
    public void EndCopy(bool made)
    {
        (_copying, _newest) = (false, null);
        _waiting.Clear();
        if (made && !Still) _wave = Clock;
        Wake();
    }

    // ---- Time ----

    protected override bool Step(double seconds)
    {
        var (soft, moving) = (Still ? 1 : 1 - Math.Exp(-seconds * 8), _sky || Clock < Math.Max(_settled, _labels + 1.2) || Clock < _wave + Wave || _copying && _newest is not null);
        if (_sky)
        {
            _centre += (Middle_ - _centre) * (1 - Math.Exp(-seconds * 1.7));
            Recognise();
        }
        if (_data is { } data && _plan is { } plan)
        {
            if (Clock >= _settled && _stars.Count > 0) _stars.Clear();
            var centre = plan.Centre + new Vector(_inset.Left, _inset.Top);
            var sorting = Clock < _settled && _stars.Count > 0;
            if (sorting) _centre += (centre - _centre) * (1 - Math.Exp(-seconds * 2.2));
            else if ((centre - _centre) is var way && Math.Abs(way.X) + Math.Abs(way.Y) > 0.3) { _centre += way * soft; moving = true; }
            else _centre = centre;
            for (var night = 0; night < data.Nights.Count; night++) Near(_radii, data.Nights[night].Key, plan.Radius(night), 0.1);
            _lit = _related ?? (Speaking is { } open ? Related(open) : null);
            foreach (var session in data.Sessions) Near(_shades, session.Id, Lit(session) ? 1 : 0.2, 0.01);
            foreach (var track in data.Tracks) Near(_shades, track.Id, Lit(track) ? 1 : 0.34, 0.01);
            foreach (var lane in data.Lanes) Near(_shades, IdOf(lane)!, Lit(lane) ? 1 : 0.34, 0.01);
            if (Telling is { } telling) (_said, _ofNight) = (telling, Speaking is not null);
            var aim = Telling is null ? 0 : 1;
            if (Math.Abs(aim - _middle) > 0.01) { _middle += (aim - _middle) * soft; moving = true; } else _middle = aim;
        }
        Moved?.Invoke();
        return moving;

        void Near(Dictionary<string, double> of, string key, double target, double enough)
        {
            var now = of.GetValueOrDefault(key, target);
            if (Math.Abs(target - now) <= enough) { of[key] = target; return; }
            of[key] = now + (target - now) * soft;
            moving = true;
        }
    }
    private const double Wave = 2.6;

    /// <summary>What stays lit: what goes with the thing under the pointer, or else with the night that is open.</summary>
    private HashSet<object>? _lit;
    private bool Lit(object item) => _lit is null || _lit.Contains(item) || item is MapLane lane && _data!.Sessions.Any(session => ReferenceEquals(_data.Lanes[session.Lane], lane) && _lit.Contains(session));
    /// <summary>The night the words in the middle are about.</summary>
    private MapSession? Speaking => _sky || _copying ? null : _hover as MapSession ?? (_hover is null ? _data?.Sessions.FirstOrDefault(session => session.Id == _selected) : null);

    protected override void OnSizeChanged(Avalonia.Controls.SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_data is { } data && e.NewSize.Width > 50) Arrange(data);
    }
}

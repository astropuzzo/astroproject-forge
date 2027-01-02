using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AstroForge.CrossPlatform.Views;

/// <summary>A project in the sky of the start page: the hours of light it holds, filter by filter.</summary>
public sealed record SkyProject(IReadOnlyList<(IReadOnlyList<Color> Colours, double Seconds)> Filters);

/// <summary>
/// The sky of the start page. Every hour of light in the projects made so far is a trail of fifteen degrees around the pole, which is how far
/// the real sky turns in an hour, in the colours of its filter. It opens like a long exposure, and turns while a folder is over the window.
/// </summary>
public sealed class StartSky : MovingControl
{
    private sealed record Trail(int Project, float Radius, float Angle, float Arc, IReadOnlyList<Color> Colours, float Magnitude, float Wait) { public float Shade = 1; }

    private const float Hour = MathF.PI / 12;
    private static readonly Color Star = Color.Parse("#F2EFE8");
    private readonly List<Trail> _trails = [];
    private readonly List<(float Radius, float Angle, float Magnitude)> _stars = [];
    private IReadOnlyList<SkyProject> _projects = [];
    private double _opened = -10;
    private float _turned, _speed;
    private bool _turning;
    private int _lit = -1;
    private Point _pole;
    private Rect _hidden, _words;

    public StartSky() => ClipToBounds = true;

    /// <summary>A folder is over the window: the sky turns, ready for it.</summary>
    public bool Turning { get => _turning; set { value &= Manual || !Motion.Reduced; if (_turning == value) return; _turning = value; Wake(); } }
    /// <summary>The project to pick out, or -1.</summary>
    public int Lit { get => _lit; set { if (_lit == value) return; _lit = value; Wake(); } }
    /// <summary>What everything turns around.</summary>
    public Point Pole => _pole;
    /// <summary>The project under the pointer, or -1; and the one pressed.</summary>
    public event Action<int>? Pointed, Picked;

    /// <summary>Opens the sky again when the projects, or the room around the words, are not the ones it was laid out for.</summary>
    /// <param name="pole">What everything turns around: the words are there.</param>
    /// <param name="hidden">What covers part of the sky: no trail is wasted behind it.</param>
    /// <param name="words">Words written over the sky: no trail crosses them.</param>
    public void Show(IReadOnlyList<SkyProject> projects, Point pole, Rect hidden, Rect words)
    {
        var same = ReferenceEquals(projects, _projects);
        if (same && Near(pole, _pole) && Near(hidden.TopLeft, _hidden.TopLeft) && Near(words.TopLeft, _words.TopLeft) && _trails.Count + _stars.Count > 0) return;
        (_projects, _pole, _hidden, _words) = (projects, pole, hidden, words);
        Lay();
        if (!same) _opened = Motion.Reduced && !Manual ? Clock - 10 : Clock;
        Wake();

        static bool Near(Point left, Point right) => Math.Abs(left.X - right.X) < 2 && Math.Abs(left.Y - right.Y) < 2;
    }

    private void Lay()
    {
        _trails.Clear();
        _stars.Clear();
        var random = new Random(7);
        var place = 1;
        for (var project = 0; project < _projects.Count; project++)
            foreach (var (colours, seconds) in _projects[project].Filters)
                for (var left = seconds / 3600; left > 0.05; left--)
                    if (Next(Hour / 2) is var (radius, angle)) _trails.Add(new(project, radius, angle, Hour * (float)Math.Min(1, left), colours, 0.6f + 0.4f * (float)random.NextDouble(), (float)random.NextDouble() * 0.7f));
        for (var index = 0; index < 150; index++) if (Next(0) is var (radius, angle)) _stars.Add((radius, angle, 0.14f + 0.4f * MathF.Pow((float)random.NextDouble(), 3)));

        // Even without being regular, as stars are; clear of the words at the pole and of what covers the sky.
        (float Radius, float Angle)? Next(float half)
        {
            for (var tries = 0; tries < 400; tries++, place++)
            {
                var (x, y) = (Halton(place, 2) * Bounds.Width, Halton(place, 3) * Bounds.Height);
                var (dx, dy) = (x - _pole.X, y - _pole.Y);
                if (dx * dx / (290 * 290) + dy * dy / (190 * 190) < 1 || _hidden.Inflate(10).Contains(new Point(x, y))) continue;
                var (radius, angle) = (Math.Sqrt(dx * dx + dy * dy), Math.Atan2(dy, dx));
                if (Enumerable.Range(-4, 9).Any(part => _words.Inflate(8).Contains(new Point(_pole.X + radius * Math.Cos(angle + half * part / 4), _pole.Y + radius * Math.Sin(angle + half * part / 4))))) continue;
                place++;
                return ((float)radius, (float)angle - half);
            }
            return null;
        }
        static double Halton(int index, int by) { double part = 1, sum = 0; while (index > 0) { part /= by; sum += part * (index % by); index /= by; } return sum; }
    }

    protected override bool Step(double seconds)
    {
        // It gathers speed and loses it, like something heavy.
        _speed += ((_turning ? 0.16f : 0) - _speed) * (1 - MathF.Exp(-(float)seconds * (_turning ? 3 : 2)));
        _turned += _speed * (float)seconds;
        var moving = _turning || _speed > 0.002f || Clock - _opened < 2.8;
        foreach (var trail in _trails)
        {
            var aim = _lit < 0 || _lit == trail.Project ? 1 : 0.25f;
            if (Math.Abs(aim - trail.Shade) < 0.01f) trail.Shade = aim;
            else { trail.Shade += (aim - trail.Shade) * (1 - MathF.Exp(-(float)seconds * 12)); moving = true; }
        }
        return moving;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        var layer = new LightLayer(new(Bounds.Size), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Span<Vector2> spine = stackalloc Vector2[13];
        var dusk = Motion.Out((Clock - _opened) / 0.9);
        foreach (var (radius, angle, magnitude) in _stars)
        {
            Lay(spine[..2], radius, angle, 2f / radius);
            layer.Stroke(spine[..2], 0.9f, 0, Star, magnitude * dusk, magnitude * dusk);
        }
        foreach (var trail in _trails)
        {
            var grown = trail.Arc * Motion.Out((Clock - _opened - trail.Wait) / 2);
            if (grown <= 0) continue;
            Lay(spine, trail.Radius, trail.Angle + (trail.Arc - grown) / 2, MathF.Max(2f / trail.Radius, grown));
            var shade = trail.Shade * trail.Magnitude;
            for (var line = 0; line < trail.Colours.Count; line++)
            {
                var aside = (line - (trail.Colours.Count - 1) / 2f) * 3.4f;
                layer.Stroke(spine, 1, aside, trail.Colours[line], shade, shade * 0.25f);
                layer.Halo(spine, 7, aside, trail.Colours[line], shade * 0.13f, shade * 0.03f);
            }
        }
        context.Custom(layer);
    }

    private void Lay(Span<Vector2> spine, float radius, float angle, float arc)
    {
        // Counter-clockwise, as the northern sky turns: the head is where the star is now.
        for (var joint = 0; joint < spine.Length; joint++)
        {
            var at = angle - _turned + arc * joint / (spine.Length - 1);
            spine[joint] = new((float)_pole.X + radius * MathF.Cos(at), (float)_pole.Y + radius * MathF.Sin(at));
        }
    }

    private int At(Point point)
    {
        var (dx, dy) = ((float)(point.X - _pole.X), (float)(point.Y - _pole.Y));
        var (radius, angle) = (MathF.Sqrt(dx * dx + dy * dy), MathF.Atan2(dy, dx) + _turned);
        return _trails.Where(trail => Math.Abs(trail.Radius - radius) < 9 && MathF.IEEERemainder(angle - trail.Angle - trail.Arc / 2, 2 * MathF.PI) is var off && Math.Abs(off) < trail.Arc / 2 + 6 / trail.Radius)
            .OrderBy(trail => Math.Abs(trail.Radius - radius)).Select(trail => trail.Project).FirstOrDefault(-1);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var under = At(e.GetPosition(this));
        Cursor = under < 0 ? Cursor.Default : Hand;
        Pointed?.Invoke(under);
    }
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); Pointed?.Invoke(-1); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (At(e.GetPosition(this)) is >= 0 and var under) Picked?.Invoke(under); }
}

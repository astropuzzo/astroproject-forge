using Avalonia;
using Avalonia.Input;
using Vector = Avalonia.Vector;

namespace AstroForge.CrossPlatform.Views;

/// <summary>What the pointer and the keyboard do on the rings.</summary>
public sealed partial class ProjectMap
{
    /// <summary>What belongs together: a night with what calibrates it, a Dark with the nights it serves, a filter with all its nights.</summary>
    private HashSet<object>? Related(object? target)
    {
        if (_data is not { } data || target is null or MapRig) return null;
        var sessions = target switch
        {
            MapTrack track => track.Serves.ToList(),
            MapSession session => [data.Sessions.ToList().IndexOf(session)],
            MapLane lane => Enumerable.Range(0, data.Sessions.Count).Where(index => ReferenceEquals(data.Lanes[data.Sessions[index].Lane], lane)).ToList(),
            _ => []
        };
        var related = new HashSet<object>(ReferenceEqualityComparer.Instance) { target };
        foreach (var index in sessions) related.Add(data.Sessions[index]);
        if (target is not MapTrack) foreach (var track in data.Tracks.Where(track => track.Serves.Any(sessions.Contains))) related.Add(track);
        return related;
    }

    private object? At(Point point)
    {
        if (_data is not { } data || _plan is not { } plan) return null;
        foreach (var (track, box) in Written()) if (box.Contains(point)) return track;
        foreach (var (lane, box) in plan.Lanes) if (box.Contains(point)) return lane;
        if (data.Rig is { } rig && plan.Rig.Contains(point)) return rig;
        // A ring all along its night, or its date under the base line.
        var away = point - plan.Centre;
        var far = away.Y <= 3 ? Math.Sqrt(away.X * away.X + away.Y * away.Y) : away.Y < DialPlan.Dates && away.X < 0 ? -away.X : 0;
        var night = (int)Math.Floor((far - plan.Inner) / plan.Pitch);
        if (far <= 0 || night < 0 || night >= data.Nights.Count) return null;
        var hour = plan.From + (Math.Atan2(away.Y, away.X) is var angle && angle > 0 ? 0 : (angle + Math.PI) / Math.PI) * (plan.To - plan.From);
        return Enumerable.Range(0, data.Sessions.Count).Where(session => data.Sessions[session].Night == night)
            .MinBy(session => Enumerable.Range(0, data.Sessions[session].Files.Count).Min(file => plan.Hours(session, file) is var shot && hour < shot.From ? shot.From - hour : Math.Max(0, hour - shot.To))) is var nearest && data.Sessions.Count > 0 ? data.Sessions[nearest] : null;
    }

    /// <summary>Leaves only these files' nights lit, while something elsewhere in the window is about them; null lights everything again.</summary>
    public void PickOut(IEnumerable<string>? files)
    {
        if (_data is not { } data || _copying) return;
        _picked = files?.ToHashSet(Core.IO.PathIdentity.Comparer);
        var owners = _picked is null ? null : data.Sessions.Where(session => session.Files.Any(_picked.Contains)).Cast<object>().Concat(data.Tracks.Where(track => track.Files.Any(_picked.Contains))).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        _related = owners is { Count: > 0 } ? owners : Related(_hover);
        Wake();
    }
    private HashSet<string>? _picked;

    private static string? IdOf(object? item) => item switch { MapSession session => session.Id, MapTrack track => track.Id, MapLane lane => "lane|" + lane.Filter, MapRig => "rig", _ => null };
    private object? Find(string? id) => id is null || _data is not { } data ? null : data.Sessions.Cast<object>().Concat(data.Tracks).Concat(data.Lanes).Concat(data.Rig is { } rig ? [rig] : []).FirstOrDefault(item => IdOf(item) == id);

    /// <summary>The place of something, inside the margins.</summary>
    private Rect? BoxOf(object item)
    {
        if (_data is not { } data || _plan is not { } plan) return null;
        switch (item)
        {
            case MapSession session:
                var index = data.Sessions.ToList().IndexOf(session);
                var (from, to) = plan.Hours(index, session.Files.Count / 2);
                return new Rect(DialPlan.On(plan.Centre, plan.Radius(session.Night), plan.Angle((from + to) / 2)), new Size()).Inflate(Math.Min(6, plan.Pitch / 2));
            case MapTrack track: return Written().FirstOrDefault(written => ReferenceEquals(written.Track, track)) is { Track: not null } place ? place.Box : plan.Columns[(int)track.Kind];
            case MapLane lane: return plan.Lanes.TryGetValue(lane, out var box) ? box : null;
            case MapRig: return plan.Rig;
            default: return null;
        }
    }
    private Rect Outside(Rect box) => box.Translate(new(_inset.Left, _inset.Top));

    /// <summary>The calibrations that have a line now: all of them, or with too many first what is missing and what belongs to the night being looked at.</summary>
    private IEnumerable<(MapTrack Track, Rect Box)> Written()
    {
        if (_data is not { } data || _plan is not { } plan) yield break;
        foreach (var kind in data.Tracks.GroupBy(track => track.Kind))
        {
            var all = kind.ToList();
            // The one under the pointer must not run away from it.
            var wanted = _hover is MapSession or MapLane ? _related : Speaking is { } night ? Related(night) : null;
            var shown = all.Count <= plan.Lines ? all : all.OrderByDescending(track => wanted?.Contains(track) == true).ThenByDescending(track => track.Missing).ThenByDescending(track => track.Serves.Count).Take(plan.Lines).ToList();
            for (var line = 0; line < shown.Count; line++) yield return (shown[line], plan.Line((int)kind.Key, line));
        }
    }

    private bool _byKey;
    private void Hover(object? target, bool byKey = false)
    {
        if (ReferenceEquals(target, _hover) && byKey == _byKey) return;
        (_hover, _byKey) = (target, byKey);
        _related = Related(target);
        _told = target is null or MapSession ? null : Tell?.Invoke(target);
        Cursor = target is null ? Cursor.Default : Hand;
        Hovered?.Invoke(target, target is not null && BoxOf(target) is { } box ? Outside(box) : default);
        Wake();
    }
    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (!_copying && !IsMoving && !Deaf) Hover(At(Inside(e.GetPosition(this)))); }
    /// <summary>Takes no notice of the real pointer: whoever is at the computer must not change what a film or a check is doing.</summary>
    internal bool Deaf { get; set; }
    private Point Inside(Point at) => at - new Point(_inset.Left, _inset.Top);
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (!Deaf) Hover(null); }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // A click on the way is for getting there.
        if (IsMoving) { Skip(); return; }
        if (!_copying) Pick(At(Inside(e.GetPosition(this))));
    }

    /// <summary>Chooses something as a click on it would.</summary>
    internal void Go(Func<MapData, object?> find)
    {
        if (_data is not { } data || IsMoving || _copying || find(data) is not { } target) return;
        Hover(target, true);
        Pick(target);
    }

    /// <summary>As if the pointer were pressed where it is.</summary>
    internal void Click() => Pick(_hover);
    private void Pick(object? target) => Picked?.Invoke(target, target is not null && BoxOf(target) is { } box ? Outside(box) : default);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _data is not { } data || IsMoving || _copying) return;
        // Left and right go through the nights, up and down through what is written around them.
        var nights = data.Sessions.Cast<object>().ToList();
        var words = data.Lanes.Cast<object>().Concat(data.Tracks.OrderBy(track => track.Kind)).Concat(data.Rig is { } rig ? [rig] : []).ToList();
        var here = _hover ?? Find(_last);
        object? Next(List<object> among, int way) => among.Count == 0 ? here : here is not null && among.FindIndex(item => ReferenceEquals(item, here)) is >= 0 and var at ? among[Math.Clamp(at + way, 0, among.Count - 1)] : way > 0 ? among[0] : among[^1];
        var next = e.Key switch { Key.Left => Next(nights, -1), Key.Right => Next(nights, 1), Key.Up => Next(words, -1), Key.Down => Next(words, 1), _ => null };
        if (next is not null) { Hover(next, true); _last = IdOf(_hover); }
        else if (e.Key == Key.Enter && here is not null) Pick(here);
        else if (e.Key == Key.Space && here is MapSession session) Toggled?.Invoke(session);
        else return;
        e.Handled = true;
    }
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        // Reached with the keyboard it shows where it is, as everything else does.
        if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional && _data is not null && !IsMoving && !_copying) Hover(Find(_last) ?? _data.Sessions.LastOrDefault(), true);
    }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); if (_byKey) Hover(null); }

    /// <summary>Straight to the end of what is moving.</summary>
    internal void Skip()
    {
        if (_sky) { if (_pending is { } ready && _unseen.Count == 0) Settle(ready); else { _skyLasts = 0; Wake(); } return; }
        _stars.Clear();
        foreach (var night in _began.Keys.ToList()) _began[night] = -10;
        (_settled, _labels) = (Clock, Math.Min(_labels, Clock - 0.6));
        Wake();
    }
    protected override void Hurry() { if (IsMoving) Skip(); }

    /// <summary>As if the pointer were on something, for the film and the self-check.</summary>
    internal void Point(Point? at) => Hover(at is { } point ? At(Inside(point)) : null);

    /// <summary>The middle of something, for the same two.</summary>
    internal Point Find(Func<MapData, object?> find) => _data is null || find(_data) is not { } item || BoxOf(item) is not { } box ? default : Outside(box).Center;
}

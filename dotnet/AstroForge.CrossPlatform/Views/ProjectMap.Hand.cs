using Avalonia;
using Avalonia.Input;
using Vector = Avalonia.Vector;

namespace AstroForge.CrossPlatform.Views;

/// <summary>What the pointer and the keyboard do on the map.</summary>
public sealed partial class ProjectMap
{
    /// <summary>What belongs together: a night with what calibrates it, a Dark with the nights it serves, a filter with all its nights.</summary>
    private HashSet<object>? Related(object? target)
    {
        if (_data is not { } data || target is null) return null;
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
        foreach (var (track, boxes) in plan.Boxes) if (boxes.Any(box => box.Inflate(2).Contains(point)) || BoxOf(track)?.Contains(point) == true) return track;
        for (var index = 0; index < data.Sessions.Count; index++) if (plan.Cells[index].Contains(point)) return data.Sessions[index];
        return new object?[] { data.Rig }.Concat(data.Lanes).FirstOrDefault(item => item is not null && BoxOf(item)?.Contains(point) == true);
    }

    /// <summary>Leaves only these files lit, while something elsewhere in the window is about them; null lights everything again.</summary>
    public void PickOut(IEnumerable<string>? files)
    {
        if (_data is null || _copying) return;
        var owners = files?.Select(file => _byPath.GetValueOrDefault(file)?.Owner).OfType<object>().Distinct(ReferenceEqualityComparer.Instance).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        (_picked, _related) = (files?.ToHashSet(Core.IO.PathIdentity.Comparer), owners is { Count: > 0 } ? owners : Related(_hover));
        Wake();
    }
    private HashSet<string>? _picked;

    private static string? IdOf(object? item) => item switch { MapSession session => session.Id, MapTrack track => track.Id, MapLane lane => "lane|" + lane.Filter, MapRig => "rig", _ => null };
    private object? Find(string? id) => id is null || _data is not { } data ? null : data.Sessions.Cast<object>().Concat(data.Tracks).Concat(data.Lanes).Concat(data.Rig is { } rig ? [rig] : []).FirstOrDefault(item => IdOf(item) == id);

    /// <summary>The place of something on the map, inside its margins.</summary>
    private Rect? BoxOf(object item)
    {
        if (_data is not { } data || _plan is not { } plan) return null;
        switch (item)
        {
            case MapSession session: return plan.Cells[data.Sessions.ToList().IndexOf(session)];
            case MapTrack track: return plan.Boxes[track][0];
            case MapLane lane:
                var height = plan.Density.Label;
                return new(-8, plan.Base(data.Lanes.ToList().IndexOf(lane)) - height - 4, MapPlan.Gutter - 16, height + 12);
            case MapRig: return new(-8, -4, MapPlan.Gutter - 16, plan.Low ? 46 : 70);
            default: return null;
        }
    }
    private Rect Outside(object item, Rect box) => box.Translate(new(_inset.Left, _inset.Top - (item is MapRig ? 0 : _scroll)));

    // ---- More filters than the window is tall ----

    private double _scroll, _scrollTo;
    private bool _dragging;
    private double Overflow => _plan is null ? 0 : Math.Max(0, _plan.Bottom - Area.Height);
    private double Axis => _plan?.Axis ?? 0;
    private Rect Thumb
    {
        get
        {
            var (top, room) = (_inset.Top + Axis, Area.Height - Axis);
            var tall = Math.Max(36, room * room / (room + Overflow));
            return new(Bounds.Width - _inset.Right + 11, top + (room - tall) * _scroll / Math.Max(1, Overflow), 4, tall);
        }
    }

    private void ScrollTo(double place) { _scrollTo = Math.Clamp(place, 0, Overflow); if (Motion.Reduced) _scroll = _scrollTo; Wake(); }
    private void ScrollWith(double y) => ScrollTo((y - _inset.Top - Axis - Thumb.Height / 2) / Math.Max(1, Area.Height - Axis - Thumb.Height) * Overflow);
    /// <summary>What the arrows reach is brought into view.</summary>
    private void Reveal(Rect box)
    {
        if (box.Y - _scrollTo < Axis) ScrollTo(box.Y - Axis - 8);
        else if (box.Bottom - _scrollTo > Area.Height) ScrollTo(box.Bottom - Area.Height + 8);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Overflow <= 0 || _sky) return;
        ScrollTo(_scrollTo - e.Delta.Y * 90);
        e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); _dragging = false; InvalidateVisual(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _dragging = false; }

    private bool _byKey;
    private void Hover(object? target, bool byKey = false)
    {
        if (ReferenceEquals(target, _hover) && byKey == _byKey) return;
        (_hover, _byKey) = (target, byKey);
        if (Related(target is MapRig ? null : target) is { } related) _related = related; else _related = null;
        Cursor = target is null ? Cursor.Default : Hand;
        if (target is not null && BoxOf(target) is { } box)
        {
            if (byKey && target is not MapRig) Reveal(box);
            Hovered?.Invoke(target, Outside(target, box));
        }
        else Hovered?.Invoke(target, default);
        Wake();
    }
    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_dragging) ScrollWith(e.GetPosition(this).Y); else if (!_copying && !_sky && !Deaf && Clock >= _sortedAt) Hover(At(Inside(e.GetPosition(this)))); }
    /// <summary>Takes no notice of the real pointer: whoever is at the computer must not change what a film or a check is doing.</summary>
    internal bool Deaf { get; set; }
    private Point Inside(Point at)
    {
        var point = at - new Point(_inset.Left, _inset.Top);
        return point.Y < Axis - 12 ? point : point.Y > Area.Height + 4 && Overflow > 0 ? new(-1000, -1000) : point + new Point(0, _scroll);
    }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (!Deaf) Hover(null); }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // A click on the way is for getting there.
        if (_sky || Landed is not null) { Skip(); return; }
        if (Overflow > 0 && e.GetPosition(this).X > Bounds.Width - _inset.Right + 4) { _dragging = true; e.Pointer.Capture(this); ScrollWith(e.GetPosition(this).Y); return; }
        if (!_copying) Pick(At(Inside(e.GetPosition(this))));
    }
    /// <summary>Brings something into view and chooses it, as a click on it would.</summary>
    internal void Go(Func<MapData, object?> find)
    {
        if (_data is not { } data || IsMoving || _copying || find(data) is not { } target) return;
        Hover(target, true);
        _scroll = _scrollTo;
        Pick(target);
    }

    /// <summary>As if the pointer were pressed where it is.</summary>
    internal void Click() => Pick(_hover);
    private void Pick(object? target) => Picked?.Invoke(target, target is not null && BoxOf(target) is { } box ? Outside(target, box) : default);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _data is null || IsMoving || _copying) return;
        var way = e.Key switch { Key.Left => new Vector(-1, 0), Key.Right => new(1, 0), Key.Up => new(0, -1), Key.Down => new(0, 1), _ => default };
        // Where the arrows had got to, even if the window has been left in the meantime.
        var here = _hover ?? Find(_last);
        if (way != default) { Hover(Beside(here, way), true); _last = IdOf(_hover); }
        else if (e.Key == Key.Enter && here is not null) Pick(here);
        else if (e.Key == Key.Space && here is MapSession session) Toggled?.Invoke(session);
        else return;
        e.Handled = true;
    }
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        // Reached with the keyboard it shows where it is, as everything else does.
        if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional && _data is not null && !_sky && !_copying) Hover(Find(_last) ?? _data.Sessions.LastOrDefault(), true);
    }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); if (_byKey) Hover(null); }

    /// <summary>The nearest thing in that direction; the last night when nothing is chosen yet.</summary>
    private object? Beside(object? from, Vector way)
    {
        var all = _data!.Sessions.Cast<object>().Concat(_data.Tracks).Concat(_data.Lanes).Concat(_data.Rig is { } rig ? [rig] : []).ToList();
        if (from is null || BoxOf(from) is not { } here) return _data.Sessions.LastOrDefault();
        return all.Where(item => !ReferenceEquals(item, from)).Select(item =>
        {
            var step = BoxOf(item)!.Value.Center - here.Center;
            var (along, aside) = (step.X * way.X + step.Y * way.Y, Math.Abs(step.X * way.Y) + Math.Abs(step.Y * way.X));
            return (Item: item, Far: along < 6 ? double.MaxValue : along + aside * 2.5);
        }).MinBy(item => item.Far) is { Far: < double.MaxValue } best ? best.Item : from;
    }

    /// <summary>Straight to the end of what is moving.</summary>
    internal void Skip()
    {
        if (_sky) { if (_pending is { } ready && _unseen.Count == 0) { _pending = null; Arrange(ready, true); } else { _skyLasts = 0; Wake(); } return; }
        foreach (var ray in _rays.Where(ray => Clock < ray.Start + ray.Time)) (ray.InSky, ray.Start, ray.Time, ray.Flash) = (false, (float)Clock, 0, -10);
        (_tracksFrom, _sortedAt) = (Math.Min(_tracksFrom, Clock - 1), Clock);
        Wake();
    }

    protected override void Hurry() { if (IsMoving) Skip(); }

    /// <summary>As if the pointer were on something, for the film and the self-check.</summary>
    internal void Point(Point? at) => Hover(at is { } point ? At(Inside(point)) : null);

    /// <summary>The middle of a night's stack or of a track, for the same two.</summary>
    internal Point Find(Func<MapData, object?> find) => _data is null || find(_data) is not { } item || BoxOf(item) is not { } box ? default : Outside(item, box).Center;
}

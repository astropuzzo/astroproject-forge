using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using AstroForge.App.Services;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Views;

/// <summary>How the rings are drawn: words and lines with Avalonia, light with <see cref="LightLayer"/>.</summary>
public sealed partial class ProjectMap
{
    private readonly record struct Arc(double Radius, double From, double To, Color Colour, double Light, bool Strong);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        var gone = _sky ? 0 : Motion.InOut((float)((Clock - _sortedFrom) / 2.6));
        var flying = _sky || _stars.Count > 0;
        if (flying) using (context.PushClip(new Rect(0, 0, Bounds.Width, _sky ? Bounds.Height : _centre.Y + (Bounds.Height - _centre.Y) * (1 - gone)))) DrawSky(context, gone);
        if (_sky) { DrawCount(context, 1); return; }
        if (_data is not { } data || _plan is not { } plan) return;
        if (flying) DrawCount(context, 1 - Motion.InOut((float)((Clock - _settled + 1.6) / 0.6)));
        var shown = _labels < 0 ? 1 : Motion.InOut((float)((Clock - _labels) / 1.1));
        if (shown <= 0) return;
        using (context.PushOpacity(shown)) DrawFace(context, data, plan);
        DrawNights(context, data, plan, flying ? Motion.InOut((float)((Clock - _settled + 0.9) / 0.9)) : 1);
        using (context.PushOpacity(shown))
        {
            DrawMiddle(context, data);
            using var _ = context.PushTransform(Matrix.CreateTranslation(_inset.Left, _inset.Top));
            DrawLanes(context, data, plan);
            DrawCalibrations(context, data, plan);
            DrawRig(context, data, plan);
        }
    }

    // ---- The sky ----

    private void DrawSky(DrawingContext context, double gone)
    {
        var layer = new LightLayer(new(Bounds.Size), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Span<Vector2> spine = stackalloc Vector2[9];
        var (rise, grown) = (Motion.InOut((float)((Clock - _skyFrom) / 0.8)), Motion.InOut((float)((Clock - _skyFrom) / 3)));
        var still = _sky ? 0 : Math.Clamp((Clock - _sortedFrom) / (_sortLasts + 0.6), 0, 1);
        // The sky slows down as the nights take shape, and never turns back.
        var turned = _sky ? (Clock - _skyFrom) * Speed : (_sortedFrom - _skyFrom) * Speed + Speed * (_sortLasts + 0.6) * (still - still * still / 2);
        var far = new Avalonia.Vector(Bounds.Width, Bounds.Height).Length * 0.62;
        var light = (float)(rise * (1 - Motion.InOut((float)((still - 0.45) / 0.5))));
        foreach (var (radius, angle, strength) in _field)
        {
            Lay(spine[..4], radius * far, angle + turned, 0.01 + 0.09 * grown);
            layer.Stroke(spine[..4], 0.45f, 0, White, (float)strength * light, (float)strength * light * 0.3f);
        }
        var solid = _sky ? 0 : Motion.InOut((float)((Clock - _settled + 0.7) / 0.6));
        foreach (var star in _stars)
        {
            var born = Motion.InOut((float)((Clock - star.Born) / 0.9));
            if (_sky)
            {
                Lay(spine, star.Radius, AngleOf(star, Clock), star.Tail * (0.15 + 0.85 * grown));
                var bright = (float)(star.Light * born);
                layer.Stroke(spine, 0.6f, 0, Mix(White, star.Becomes, Seen(star)), bright, bright * 0.25f);
                continue;
            }
            var at = Math.Clamp((Clock - _sortedFrom - star.Late * 0.5) / _sortLasts, 0, 1);
            // First each finds its ring, still as thin as a star; then the trails close up, and only then the night lights.
            var near = Smooth(Math.Min(1, at / 0.84));
            var drift = Speed * _sortLasts * (at - at * at / 2);
            if (star.Night < 0)
            {
                var left = (float)(star.Light * born * (1 - Motion.InOut((float)(at * 1.7))));
                Lay(spine, star.Radius, star.Angle + drift, star.Tail);
                layer.Stroke(spine, 0.6f, 0, star.Colour, left, left * 0.25f);
                continue;
            }
            var radius = star.Radius + (_plan!.Radius(star.Night) - star.Radius) * near;
            var turn = star.To - star.Angle - Speed * _sortLasts / 2;
            Lay(spine, radius, star.Angle + drift + turn * near, star.Tail + (star.Length * 1.15 - star.Tail) * Smooth(Math.Clamp((at - 0.5) / 0.5, 0, 1)));
            var strong = (float)((star.Light + (1 - star.Light) * near) * born * (1 - solid));
            layer.Stroke(spine, 0.6f, 0, Mix(star.Colour, star.Becomes, near), strong, strong * (float)(0.25 + 0.75 * near));
        }
        context.Custom(layer);

        static double Smooth(double x) => x * x * x * (x * (x * 6 - 15) + 10);
    }

    /// <summary>A piece of circle around the pole, from its head: the sky turns clockwise, as it does looking south.</summary>
    private void Lay(Span<Vector2> spine, double radius, double angle, double length)
    {
        for (var joint = 0; joint < spine.Length; joint++)
        {
            var at = angle + length * (1 - joint / (double)(spine.Length - 1));
            spine[joint] = new((float)(_centre.X + radius * Math.Cos(at)), (float)(_centre.Y + radius * Math.Sin(at)));
        }
    }

    private void DrawCount(DrawingContext context, double light)
    {
        if (light <= 0) return;
        using var _ = context.PushOpacity(light * Motion.InOut((float)((Clock - _skyFrom - 0.2) / 0.8)));
        if (_stars.Count == 0) { Middle(context, T("Cerco le immagini…", "Looking for images…"), 17, FontWeight.Medium, Ink, -30); return; }
        Middle(context, _shown.ToString("N0", Culture), 54, FontWeight.SemiBold, Ink, -98);
        Middle(context, _shown < _stars.Count ? T($"file letti su {_stars.Count:N0}", $"files read of {_stars.Count:N0}") : _shown == 1 ? T("file letto", "file read") : T("file letti", "files read"), 14.5, FontWeight.Normal, Quiet, -36);
        var parts = _tally.OrderByDescending(item => item.Value.Count).Take(4).Select(item => (Words: Words($"{item.Key} {item.Value.Count}", 13, FontWeight.Medium, Ink), item.Value.Colour)).ToList();
        if (!_sky) return;
        var x = _centre.X - parts.Sum(part => part.Words.Width + 38) / 2 + 8;
        foreach (var (words, colour) in parts)
        {
            context.DrawRectangle(new ImmutableSolidColorBrush(colour), null, new Rect(x, _centre.Y + 5, 13, 5), 2.5, 2.5);
            context.DrawText(words, new(x + 20, _centre.Y - 1));
            x += words.Width + 38;
        }
    }

    // ---- The rings ----

    private double RadiusOf(int night) => _radii.GetValueOrDefault(_data!.Nights[night].Key, _plan!.Radius(night));

    private void DrawFace(DrawingContext context, MapData data, DialPlan plan)
    {
        var rail = new ImmutablePen(Of(data.Nights.Count > 30 ? "#08FFFFFF" : "#10FFFFFF"), 1);
        for (var night = 0; night < data.Nights.Count; night++) Curve(context, rail, RadiusOf(night), Math.PI, Math.Tau);
        // Hours around the rim, the two ends beside the base line.
        var every = plan.Outer < 250 ? 3 : 2;
        for (var hour = Math.Ceiling(plan.From / every) * every; hour <= plan.To; hour += every)
        {
            if (hour - plan.From < 1 && hour > plan.From || plan.To - hour < 1 && hour < plan.To) continue;
            var words = Words(Clockwork(hour), 12, FontWeight.Normal, Quiet);
            var at = hour <= plan.From ? _centre + new Point(-plan.Outer - 10 - words.Width, -words.Height + 2) : hour >= plan.To ? _centre + new Point(plan.Outer + 10, -words.Height + 2)
                : DialPlan.On(_centre, plan.Outer + 15, plan.Angle(hour)) + new Point(-words.Width / 2 + Math.Cos(plan.Angle(hour)) * words.Width / 3, -words.Height / 2);
            context.DrawText(words, at);
        }
        // Dates under the left side. When they are many, one speaks for its neighbours, and the one being looked at for itself.
        var speaking = Speaking?.Night ?? -1;
        var step = Math.Max(1, (int)Math.Ceiling(19 / plan.Pitch));
        if (step > 1) step = (int)Math.Ceiling(28 / plan.Pitch);
        var written = Enumerable.Range(0, data.Nights.Count).Where(night => night == speaking || (data.Nights.Count - 1 - night) % step == 0 && (speaking < 0 || Math.Abs(night - speaking) >= step)).ToList();
        foreach (var night in written)
        {
            var (item, x) = (data.Nights[night], _centre.X - RadiusOf(night));
            var lit = data.Sessions.Where(session => session.Night == night).Select(session => _shades.GetValueOrDefault(session.Id, 1)).DefaultIfEmpty(1).Max();
            using var _ = context.PushOpacity(0.25 + 0.75 * lit);
            var day = Words(item.Day, 12.5, FontWeight.SemiBold, Ink);
            context.DrawText(day, new(x - day.Width / 2, _centre.Y + 8));
            MoonMark.Draw(context, new(x, _centre.Y + 33), 5, item.MoonLit, item.MoonGrowing);
        }
        // New nights one after the other share one word.
        for (var first = 0; first < data.Nights.Count; first++)
        {
            if (!data.Nights[first].IsNew) continue;
            var last = first;
            while (last + 1 < data.Nights.Count && data.Nights[last + 1].IsNew) last++;
            var fresh = Words(last > first ? T("nuove", "new") : T("nuova", "new"), 11, FontWeight.Medium, Ink);
            context.DrawText(fresh, new(_centre.X - (RadiusOf(first) + RadiusOf(last)) / 2 - fresh.Width / 2, _centre.Y + 42));
            first = last;
        }
        // Each month in the middle of its dates, where there is room for it; the year where it begins.
        var (edge, fresher) = (double.MaxValue, data.Nights.Any(night => night.IsNew) ? 13 : 0);
        for (var first = 0; first < written.Count;)
        {
            static string MonthOf(MapNight night) => night.Month.Split(' ')[0];
            var last = first;
            while (last + 1 < written.Count && MonthOf(data.Nights[written[last + 1]]) == MonthOf(data.Nights[written[first]])) last++;
            var x = _centre.X - (RadiusOf(written[first]) + RadiusOf(written[last])) / 2;
            var said = new[] { data.Nights[written[first]].Month, MonthOf(data.Nights[written[first]]) }.Select(text => Words(text, 11.5, FontWeight.Normal, Quiet)).FirstOrDefault(words => x + words.Width / 2 < edge - 3 && words.Width < Math.Max(34, (last - first + 1.6) * plan.Pitch * step));
            if (said is not null) { context.DrawText(said, new(x - said.Width / 2, _centre.Y + 43 + fresher)); edge = x - said.Width / 2; }
            first = last + 1;
        }
    }

    private static string Clockwork(double hour) { var minutes = (int)Math.Round(hour * 60) % 1440; return $"{minutes / 60}:{minutes % 60:00}"; }

    private void DrawNights(DrawingContext context, MapData data, DialPlan plan, double light)
    {
        // The trails are already in place: the night swells out of them.
        var thick = 1.2 + (plan.Thick - 1.2) * light;
        var arcs = new List<Arc>();
        for (var index = 0; index < data.Sessions.Count; index++)
        {
            var (session, number) = (data.Sessions[index], index);
            var (radius, shade) = (RadiusOf(session.Night), _shades.GetValueOrDefault(session.Id, 1));
            var drawn = Motion.InOut((float)((Clock - _began.GetValueOrDefault(data.Nights[session.Night].Key, -10)) / Sweep));
            if (drawn <= 0) continue;
            var until = Math.PI + Math.PI * drawn;
            double Of(int file) => session.Out.Contains(session.Files[file]) ? 0.2 : _waiting.Contains(session.Files[file]) ? 0.14 : _picked is { } picked && _related is not null && !picked.Contains(session.Files[file]) ? 0.3 : 1;
            foreach (var (from, to, file) in plan.Runs(number, (one, other) => Of(one) == Of(other)))
            {
                var (start, end) = (plan.Angle(from), Math.Min(until, plan.Angle(to)));
                if (end > start) arcs.Add(new(radius, start, end, data.Lanes[session.Lane].Colours[0], Of(file) * shade, ReferenceEquals(session, Speaking)));
            }
        }
        var layer = new LightLayer(new(Bounds.Size), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Span<Vector2> spine = stackalloc Vector2[40];
        foreach (var arc in arcs)
        {
            var joints = spine[..Math.Clamp((int)((arc.To - arc.From) * 14) + 2, 2, 40)];
            Lay(joints, arc.Radius, arc.From, arc.To - arc.From);
            var glow = (float)((arc.Strong ? 0.2 + 0.12 * _middle : 0.1) * arc.Light * light);
            layer.Halo(joints, (float)(plan.Thick / 2 + (arc.Strong ? 13 : Math.Min(9, plan.Pitch * 0.5))), 0, arc.Colour, glow, glow);
        }
        context.Custom(layer);
        foreach (var arc in arcs)
        {
            // Round ends, inside the hours they stand for.
            var end = Math.Min(thick / 2 / arc.Radius, (arc.To - arc.From) / 2 - 0.0005);
            var colour = arc.Colour;
            Curve(context, new ImmutablePen(new ImmutableSolidColorBrush(colour, Math.Clamp(arc.Light * light, 0, 1)), thick, lineCap: PenLineCap.Round), arc.Radius, arc.From + end, Math.Max(arc.From + end + 0.0005, arc.To - end));
        }
        if (plan.Pitch >= 8)
            for (var night = 0; night < data.Nights.Count; night++)
            {
                var lit = data.Sessions.Where(session => session.Night == night).Select(session => _shades.GetValueOrDefault(session.Id, 1)).DefaultIfEmpty(1).Max();
                var thread = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#ECE6D5"), 0.36 * lit * light), 1);
                foreach (var (from, to) in data.Nights[night].MoonUp)
                    if (Math.Min(to, plan.To) > Math.Max(from, plan.From)) Curve(context, thread, RadiusOf(night) - plan.Thick / 2 - 3, plan.Angle(Math.Max(from, plan.From)), plan.Angle(Math.Min(to, plan.To)));
            }
        DrawDawn(context, arcs, plan);
    }

    /// <summary>The file just checked shines; and when the copy is over, one light goes round from dusk to dawn.</summary>
    private void DrawDawn(DrawingContext context, List<Arc> arcs, DialPlan plan)
    {
        var at = (Clock - _wave) / Wave;
        if (_newest is null && at is < 0 or >= 1) return;
        var layer = new LightLayer(new(Bounds.Size), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Span<Vector2> spine = stackalloc Vector2[16];
        if (_newest is { } newest && _copying)
        {
            var head = plan.Angle(newest.Hour) - plan.Thick / 2 / newest.Radius;
            Lay(spine, newest.Radius, head - 0.07, 0.07);
            layer.Halo(spine, (float)plan.Thick / 2 + 12, 0, White, 0.55f, 0);
            Curve(context, new ImmutablePen(Of("#F2F0EC"), plan.Thick, lineCap: PenLineCap.Round), newest.Radius, head - 0.004, head);
        }
        if (at is >= 0 and < 1)
        {
            // It swells and fades without an edge.
            const double wide = 1.3, step = 0.04;
            var head = Math.PI + (Math.PI + wide) * Motion.InOut((float)at);
            float Light(double angle) => (float)Math.Pow(Math.Sin(Math.PI * Math.Clamp((head - angle) / wide, 0, 1)), 2);
            foreach (var arc in arcs.Where(arc => arc.Light > 0.95))
            {
                var round = Math.Min(plan.Thick / 2 / arc.Radius, (arc.To - arc.From) / 2 - 0.0005);
                for (var from = Math.Max(arc.From + round, head - wide); from < Math.Min(arc.To - round, head); from += step)
                {
                    var to = Math.Min(from + step, Math.Min(arc.To - round, head));
                    if (Light((from + to) / 2) is > 0.01f and var light && to > from) Curve(context, new ImmutablePen(new ImmutableSolidColorBrush(Mix(arc.Colour, Colors.White, 0.5 * light)), plan.Thick, lineCap: PenLineCap.Round), arc.Radius, from, to);
                }
            }
        }
        context.Custom(layer);
    }

    private void Curve(DrawingContext context, IPen pen, double radius, double from, double to)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(DialPlan.On(_centre, radius, from), false);
            path.ArcTo(DialPlan.On(_centre, radius, to), new(radius, radius), 0, to - from > Math.PI, SweepDirection.Clockwise);
            path.EndFigure(false);
        }
        context.DrawGeometry(null, pen, shape);
    }

    // ---- Words ----

    private void DrawMiddle(DrawingContext context, MapData data)
    {
        // One leaves before the other comes: never two texts at once.
        if (_middle < 0.5) using (context.PushOpacity(1 - 2 * _middle))
        {
            var kept = data.Sessions.Sum(session => session.Files.Count - session.Out.Count);
            Middle(context, UiFormat.Duration(data.Sessions.Sum(session => session.Exposure * (session.Files.Count - session.Out.Count))), _plan!.Inner < 112 ? 21 : 30, FontWeight.SemiBold, Ink, _plan.Inner < 112 ? -54 : -70);
            Middle(context, T($"{UiFormat.Count(kept, "posa", "pose")} in {UiFormat.Count(data.Nights.Count, "notte", "notti")}", $"{UiFormat.Count(kept, "frame", "frames")} in {UiFormat.Count(data.Nights.Count, "night", "nights")}"), 14, FontWeight.Normal, Quiet, -30);
        }
        if (_middle <= 0.5 || _said is null) return;
        using var _ = context.PushOpacity(2 * _middle - 1);
        // In a low window the innermost ring leaves room for the first lines only.
        var tight = _plan!.Inner < 112;
        var (first, next) = tight ? (19, 17) : _ofNight ? (29, 20) : (24, 18);
        var lines = Math.Min(_said.Count, Math.Max(2, 1 + (int)((_plan.Inner - 16 - first) / next)));
        var y = -(first + next * (lines - 1)) - (_ofNight && !tight ? 13d : 4);
        // One size for all the lines under the name: the largest that every one of them fits in.
        var size = tight ? 12.5 : 13.5;
        for (var (line, at) = (1, y + first); line < lines; line++, at += next) size = Math.Min(size, Fitting(_said[line], size, line == 1 ? FontWeight.Medium : FontWeight.Normal, at));
        for (var line = 0; line < lines; line++)
        {
            Middle(context, _said[line], line > 0 ? size : tight ? 14 : _ofNight ? 21 : 17, line == 0 ? FontWeight.SemiBold : line == 1 ? FontWeight.Medium : FontWeight.Normal, line < 2 ? Ink : Quiet, y);
            y += line == 0 ? first : next;
        }
    }

    private double Room(double y, double size) => _plan is { } plan && !_sky ? 2 * Math.Sqrt(Math.Max(900, (plan.Inner - 4) * (plan.Inner - 4) - (y + size * 0.3) * (y + size * 0.3))) : 0;
    private double Fitting(string text, double size, FontWeight weight, double y)
    {
        while (size > 11 && Words(text, size, weight, Ink).Width > Room(y, size)) size = Math.Max(11, size - 0.5);
        return size;
    }

    /// <summary>A line centred over the pole, cut to what the innermost ring leaves at that height.</summary>
    private void Middle(DrawingContext context, string text, double size, FontWeight weight, IBrush brush, double y)
    {
        var room = Room(y, size);
        if (room > 0) size = Fitting(text, size, weight, y);
        var words = Words(text, size, weight, brush);
        if (room > 0 && words.Width > room) words = Words(text, size, weight, brush, room);
        context.DrawText(words, new(_centre.X - words.Width / 2, _centre.Y + y));
    }

    private void DrawLanes(DrawingContext context, MapData data, DialPlan plan)
    {
        for (var lane = 0; lane < data.Lanes.Count; lane++)
        {
            var (item, number) = (data.Lanes[lane], lane);
            var box = plan.Lanes[item];
            using var _ = context.PushOpacity(_shades.GetValueOrDefault(IdOf(item)!, 1));
            if (ReferenceEquals(_hover, item)) context.DrawRectangle(Raised, _byKey ? Chosen : null, box, 6, 6);
            context.DrawRectangle(new ImmutableSolidColorBrush(item.Colours[0]), null, new Rect(box.X + 8, box.Center.Y - 3, 15, 6), 3, 3);
            var time = Words(UiFormat.Duration(data.Sessions.Where(session => session.Lane == number).Sum(session => session.Exposure * (session.Files.Count - session.Out.Count))), 12.5, FontWeight.Normal, Quiet);
            var name = Words(item.Filter, 13, FontWeight.SemiBold, Ink, box.Width - time.Width - 52);
            context.DrawText(name, new(box.X + 31, box.Center.Y - name.Height / 2));
            context.DrawText(time, new(box.X + 31 + name.Width + 10, box.Center.Y - time.Height / 2));
        }
        if (plan.MoonKey is not { } key) return;
        context.DrawLine(new ImmutablePen(Of("#90ECE6D5"), 1), new(key.X + 8, key.Center.Y), new(key.X + 23, key.Center.Y));
        var moon = Words(T("Luna sopra l’orizzonte", "Moon above the horizon"), 12.5, FontWeight.Normal, Quiet);
        context.DrawText(moon, new(key.X + 31, key.Center.Y - moon.Height / 2));
    }

    private void DrawCalibrations(DrawingContext context, MapData data, DialPlan plan)
    {
        foreach (var kind in Enum.GetValues<MapTrackKind>()) context.DrawText(Words(kind.ToString(), 12.5, FontWeight.Normal, Quiet), plan.Columns[(int)kind].TopLeft + new Point(0, 1));
        foreach (var (track, box) in Written())
        {
            using var _ = context.PushOpacity(_shades.GetValueOrDefault(track.Id, 1) * (track.Files.Any(_waiting.Contains) ? 0.4 : 1));
            var place = box.Deflate(new Thickness(0, 1));
            if (track.Missing) context.DrawRectangle(ReferenceEquals(track, _hover) ? Raised : null, Empty, place.Deflate(0.75), 6, 6);
            else if (ReferenceEquals(track, _hover)) context.DrawRectangle(Raised, _byKey ? Chosen : null, place.Inflate(new Thickness(7, 0, 0, 0)), 6, 6);
            var x = box.X + (track.Missing ? 9 : 0);
            if (track.Kind == MapTrackKind.Flat && !track.Missing && data.Lanes.Count > 1) { context.DrawRectangle(new ImmutableSolidColorBrush(data.Lanes[track.Lane].Colours[0]), null, new Rect(x, box.Center.Y - 2.5, 12, 5), 2.5, 2.5); x += 19; }
            var room = box.Right - x - 8;
            var words = track.Texts.Select(text => Words(text, 13.5, FontWeight.Medium, track.Missing ? Ask : Ink)).FirstOrDefault(words => words.Width <= room) ?? Words(track.Texts[^1], 13, FontWeight.Medium, track.Missing ? Ask : Ink, room);
            context.DrawText(words, new(x, box.Center.Y - words.Height / 2));
        }
        foreach (var kind in data.Tracks.GroupBy(track => track.Kind).Where(kind => kind.Count() > plan.Lines))
        {
            var title = Words(kind.Key.ToString(), 12.5, FontWeight.Normal, Quiet);
            context.DrawText(Words(T($"{kind.Count()} in tutto", $"{kind.Count()} in all"), 12.5, FontWeight.Normal, Quiet), plan.Columns[(int)kind.Key].TopLeft + new Point(title.Width + 10, 1));
        }
    }

    /// <summary>The field of the camera, with the full Moon in it for scale.</summary>
    private void DrawRig(DrawingContext context, MapData data, DialPlan plan)
    {
        if (data.Rig is not { } rig) return;
        if (ReferenceEquals(_hover, rig)) context.DrawRectangle(Raised, _byKey ? Chosen : null, plan.Rig.Inflate(new Thickness(8, 0, 0, 0)), 7, 7);
        const double moon = 0.52;
        var scale = Math.Min(66 / rig.WidthDeg, Math.Min(44 / rig.HeightDeg, 60));
        var box = new Rect(1, 7, rig.WidthDeg * scale, rig.HeightDeg * scale);
        context.DrawRectangle(null, Frame, box, 2, 2);
        if (moon * scale < box.Height * 1.4) MoonMark.Draw(context, box.Center, moon * scale / 2, 1, true);
        context.DrawText(Words(rig.Optics, 13, FontWeight.Medium, Ink, 196 - box.Right), new(box.Right + 12, 11));
        context.DrawText(Words(rig.Field, 12.5, FontWeight.Normal, Quiet, 196 - box.Right), new(box.Right + 12, 30));
    }

    private FormattedText Words(string text, double size, FontWeight weight, IBrush brush, double most = 0)
    {
        var key = ($"{text}|{most:0}", size, weight, brush);
        if (_words.TryGetValue(key, out var words)) return words;
        if (_words.Count > 400) _words.Clear();
        words = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face, FontStyle.Normal, weight), size, brush);
        if (most > 0) { words.MaxTextWidth = Math.Max(10, most); words.MaxLineCount = 1; words.Trimming = TextTrimming.CharacterEllipsis; }
        return _words[key] = words;
    }
}

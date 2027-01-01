using System.Globalization;
using System.Numerics;
using AstroForge.App.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Views;

/// <summary>How the map is drawn: words and lines with Avalonia, light with <see cref="LightLayer"/>.</summary>
public sealed partial class ProjectMap
{
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        // What scrolls stays between the dates and the bar; what is still flying goes where it likes.
        var whole = new Rect(Bounds.Size);
        var window = Overflow > 0 ? new Rect(0, _inset.Top + Axis - 12, Bounds.Width, Math.Max(0, Area.Height - Axis + 16)) : whole;
        if (_data is { } data && _plan is { } plan)
        {
            using (context.PushTransform(Matrix.CreateTranslation(_inset.Left, _inset.Top))) { DrawNights(context, data, plan); DrawRig(context, data, plan); }
            using (context.PushClip(window))
            using (context.PushTransform(Matrix.CreateTranslation(_inset.Left, _inset.Top - _scroll)))
            {
                DrawUnder(context, data, plan);
                DrawLanes(context, data, plan);
                DrawTracks(context, data, plan);
            }
            if (Overflow > 0) context.DrawRectangle(_dragging ? Ink : Quiet, null, Thumb, 2, 2);
        }
        else if (_sky) DrawTally(context);
        using (context.PushClip(Clock < _sortedAt + 0.5 ? whole : window))
        using (context.PushTransform(Matrix.CreateTranslation(0, -_scroll))) DrawLight(context);
    }

    private void DrawLight(DrawingContext context)
    {
        var layer = new LightLayer(new Rect(Bounds.Size).Translate(new(0, _scroll)), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Span<Vector2> spine = stackalloc Vector2[Joints];
        var now = (float)Clock;
        // A short arc is round with few joints, a long flight needs more. Thousands of files get by with fewer, and stay smooth on a laptop.
        var (arc, flight) = _rays.Count > 1500 ? (5, 10) : (7, 19);
        foreach (var ray in _rays)
        {
            if (ray.Shade <= 0.005f) continue;
            var settled = !_sky && now >= ray.Start + ray.Time;
            var joints = spine[..(settled ? 2 : _sky || ray.InSky && now < ray.Start ? arc : flight)];
            Shape(ray, now, joints, out var thick, out var apart);
            var flash = now < ray.Flash ? 0 : MathF.Max(0, 1 - (now - ray.Flash) / FlashTime);
            flash *= flash;
            // In the sky the trail thins out behind; on the map a frame is as bright at its end as at its start.
            var turning = _sky || ray.InSky && now < ray.Start;
            var flying = settled || !turning && !ray.Loose ? 0 : turning ? 1 : 1 - Motion.InOut((now - ray.Start) / ray.Time * 1.15f - 0.15f);
            var tail = 1 - (turning ? 0.75f : 0.97f) * flying;
            var shade = ray.Shade * (1 - flying * (1 - ray.Magnitude));
            var count = ray.Colours.Count;
            // Lines are laid from the top down, whichever way the stroke points.
            var down = ray.HeadRight && !_sky ? -1 : 1;
            for (var line = 0; line < count; line++)
            {
                var colour = Lighter(ray.Colours[line], flash * 0.4f);
                var aside = (line - (count - 1) / 2f) * apart * down;
                layer.Stroke(joints, thick / 2, aside, colour, shade, shade * tail);
            }
            // One halo for all its lines, in the colour they make together. Short strokes stand close: with a full one each they would add up to white.
            var glow = (0.08f + 0.16f * flying + 0.42f * flash) * (settled ? Math.Clamp(ray.Length / 14, 0.15f, 1) : 1);
            layer.Halo(joints, thick * count / 2 + apart * (count - 1) / 2 + 4 + flash * 5, 0, Lighter(Together(ray.Colours), flash * 0.4f), shade * glow, shade * tail * glow);
        }
        context.Custom(layer);

        static Color Together(IReadOnlyList<Color> colours)
        {
            if (colours.Count == 1) return colours[0];
            var (red, green, blue) = (0, 0, 0);
            foreach (var colour in colours) (red, green, blue) = (red + colour.R, green + colour.G, blue + colour.B);
            return Color.FromRgb((byte)(red / colours.Count), (byte)(green / colours.Count), (byte)(blue / colours.Count));
        }
        static Color Lighter(Color colour, float by) => by <= 0 ? colour : Color.FromRgb((byte)(colour.R + (255 - colour.R) * by), (byte)(colour.G + (255 - colour.G) * by), (byte)(colour.B + (255 - colour.B) * by));
    }

    private void DrawTally(DrawingContext context)
    {
        using var shown = context.PushOpacity(Motion.Out((Clock - _skyFrom) / 0.6));
        if (_rays.Count == 0)
        {
            var looking = Words(T("Cerco le immagini…", "Looking for images…"), 17, FontWeight.Medium, Ink);
            context.DrawText(looking, new(Pole.X - looking.Width / 2, Pole.Y - looking.Height / 2));
            return;
        }
        var number = Words(_shown.ToString("N0", Culture), 64, FontWeight.SemiBold, Ink);
        context.DrawText(number, new(Pole.X - number.Width / 2, Pole.Y - 78));
        var said = Words(_shown < _rays.Count ? T($"file letti su {_rays.Count:N0}", $"files read of {_rays.Count:N0}") : _shown == 1 ? T("file letto", "file read") : T("file letti", "files read"), 15, FontWeight.Normal, Quiet);
        context.DrawText(said, new(Pole.X - said.Width / 2, Pole.Y));
        var parts = _tally.OrderByDescending(item => item.Value.Count).Take(4).Select(item => (Words: Words($"{item.Key} {item.Value.Count}", 14, FontWeight.Medium, Ink), item.Value.Colours)).ToList();
        var x = Pole.X - parts.Sum(part => part.Words.Width + 34) / 2 + 8;
        foreach (var (words, colours) in parts)
        {
            Swatch(context, new(x, Pole.Y + 37, 11, 11), colours.Count > 0 ? colours : DarkTone);
            context.DrawText(words, new(x + 17, Pole.Y + 33));
            x += words.Width + 34;
        }
    }

    private static void Swatch(DrawingContext context, Rect box, IReadOnlyList<Color> colours)
    {
        var tall = (box.Height - (colours.Count - 1)) / colours.Count;
        for (var line = 0; line < colours.Count; line++) context.FillRectangle(new ImmutableSolidColorBrush(colours[line]), new(box.X, box.Y + line * (tall + 1), box.Width, tall), 1);
    }

    /// <summary>The ground under what the pointer or the choice is on.</summary>
    private void DrawUnder(DrawingContext context, MapData data, MapPlan plan)
    {
        for (var index = 0; index < data.Sessions.Count; index++)
        {
            var (here, chosen, which) = (ReferenceEquals(data.Sessions[index], _hover), _selected is not null && data.Sessions[index].Id == _selected, index);
            if (!here && !chosen) continue;
            var cell = new Rect(Now(at => at.Cells[which].X), Now(at => at.Cells[which].Y), Now(at => at.Cells[which].Width), Now(at => at.Cells[which].Height));
            context.DrawRectangle(Raised, chosen || _byKey ? Chosen : null, cell.Inflate(2), 8, 8);
        }
        if (_hover is MapTrack track && (_byKey || !track.Missing)) foreach (var box in plan.Boxes[track]) context.DrawRectangle(Raised, _byKey ? Chosen : null, box.Inflate(new Thickness(4, 2, 4, 1)), 7, 7);
        if (_byKey && _hover is MapLane lane && BoxOf(lane) is { } around) context.DrawRectangle(null, Chosen, around, 7, 7);
    }

    private double Dim(bool lit) => lit ? 1 : 1 - 0.68 * _focus;

    /// <summary>A place in the plan, or on the way to it from the plan before.</summary>
    private double Now(Func<MapPlan, double> of)
    {
        if (_before is not { } before || Clock >= _replanned + GlideTime) return of(_plan!);
        var at = Motion.InOut((float)((Clock - _replanned) / GlideTime));
        return of(before) + (of(_plan!) - of(before)) * at;
    }
    private const double GlideTime = 0.5;

    private void DrawNights(DrawingContext context, MapData data, MapPlan plan)
    {
        var every = Math.Max(1, (int)Math.Ceiling(26 / plan.Column));
        // A date has the room of the ones it stands for, and says the year that began among them.
        var (room, year) = (plan.Column * every, "");
        for (var night = 0; night < data.Nights.Count; night++)
        {
            var (item, column) = (data.Nights[night], night);
            if (item.Month.IndexOf(' ') is > 0 and var space && char.IsDigit(item.Month[^1])) year = item.Month[(space + 1)..];
            if (night % every != 0) continue;
            var rise = Motion.Out((Clock - _labelsFrom - night * 0.05) / 0.6);
            if (rise <= 0) continue;
            var middle = Now(at => at.Left(column) + at.Column / 2);
            using var _ = context.PushOpacity(rise * Dim(_related is null || data.Sessions.Any(session => session.Night == night && _related.Contains(session))));
            using var __ = context.PushTransform(Matrix.CreateTranslation(0, 10 * (1 - rise)));
            if (plan.Low) { DrawLow(item, middle); continue; }
            MoonMark.Draw(context, new(middle, 12), plan.Column < 40 ? 6 : 8, item.MoonLit, item.MoonGrowing);
            var day = Words(item.Day, plan.Column < 40 ? 15 : 22, FontWeight.SemiBold, Ink);
            context.DrawText(day, new(middle - day.Width / 2, 26));
            var month = Words(item.Month, 12.5, FontWeight.Normal, Quiet);
            var whole = month.Width <= room - 4 && item.Month.Contains(year);
            if (!whole) month = Words(item.Month.Split(' ')[0], plan.Column < 30 ? 11 : 12.5, FontWeight.Normal, Quiet);
            if (month.Width <= room + 2) context.DrawText(month, new(middle - month.Width / 2, 55));
            if (item.IsNew && Words(T("nuova", "new"), 12, FontWeight.Medium, Ink) is var fresh && fresh.Width < room) context.DrawText(fresh, new(middle - fresh.Width / 2, 70));
            else if (!whole && year.Length > 0 && Words(year, 11, FontWeight.Normal, Quiet) is var began) context.DrawText(began, new(middle - began.Width / 2, 69));
            year = "";
        }

        void DrawLow(MapNight item, double middle)
        {
            var day = Words(item.Day, plan.Column < 40 ? 13.5 : 17, FontWeight.SemiBold, Ink);
            var moon = plan.Column > day.Width + 20 ? 16 : 0;
            if (moon > 0) MoonMark.Draw(context, new(middle - (day.Width + moon) / 2 + 5.5, 11.5), 5.5, item.MoonLit, item.MoonGrowing);
            context.DrawText(day, new(middle - (day.Width + moon) / 2 + moon, 11.5 - day.Height / 2));
            var months = item.Month.Split(' ')[0];
            var said = new[] { item.IsNew ? $"{item.Month}, {T("nuova", "new")}" : item.Month, item.IsNew ? $"{months}, {T("nuova", "new")}" : months, months }.Select(text => Words(text, plan.Column < 30 ? 10.5 : 12, FontWeight.Normal, Quiet)).FirstOrDefault(words => words.Width <= plan.Column + 2);
            if (said is not null) context.DrawText(said, new(middle - said.Width / 2, 22));
        }
    }

    private void DrawLanes(DrawingContext context, MapData data, MapPlan plan)
    {
        for (var lane = 0; lane < data.Lanes.Count; lane++)
        {
            var (item, row) = (data.Lanes[lane], lane);
            var bottom = Now(at => at.Base(row));
            var rise = Motion.Out((Clock - _labelsFrom - 0.1 - lane * 0.1) / 0.8);
            context.FillRectangle(Line, new(MapPlan.Gutter, bottom + 1, data.Nights.Count * Now(at => at.Column) * rise, 1));
            using var _ = context.PushOpacity(rise * Dim(_related is null || data.Sessions.Any(session => session.Lane == lane && _related.Contains(session))));
            var wide = MapPlan.Gutter - 32;
            var roomy = plan.Density == MapDensity.Roomy;
            var time = Words(UiFormat.Duration(_landed[lane]), roomy ? 16 : 14, FontWeight.Medium, Ink);
            var name = Words(item.Filter, roomy ? 22 : plan.Density == MapDensity.Compact ? 18 : 16, FontWeight.SemiBold, Ink, wide - time.Width - 14);
            var head = bottom - (plan.Density == MapDensity.Dense ? 31 : !roomy ? 40 : item.Product.Length == 0 ? 50 : 82);
            context.DrawText(name, new(0, head));
            context.DrawText(time, new(wide - time.Width, head + name.Baseline - time.Baseline));
            if (roomy) context.DrawText(Words(item.Product, 12.5, FontWeight.Normal, Quiet, wide, 2), new(0, head + 30));
            DrawSpectrum(context, new(0, bottom - 7, wide, 7), item.Bands);
        }
    }

    /// <summary>Visible light from violet to deep red, dark where the filter stops it and lit where it lets it through.</summary>
    private static void DrawSpectrum(DrawingContext context, Rect box, IReadOnlyList<(double From, double To)> bands)
    {
        const double first = 430, last = 690;
        context.DrawRectangle(Dimmed, null, box, box.Height / 2, box.Height / 2);
        foreach (var (from, to) in bands)
        {
            var (left, right) = (Math.Clamp((from - first) / (last - first), 0, 1), Math.Clamp((to - first) / (last - first), 0, 1));
            // A 3 nm band would be a hair: wide enough to be seen, centred where it is.
            var wide = Math.Max(5 / box.Width, right - left);
            left = Math.Clamp((left + right - wide) / 2, 0, 1 - wide);
            var band = new ImmutableLinearGradientBrush(Enumerable.Range(0, 5).Select(step => new ImmutableGradientStop(step / 4d, LightAt(left + wide * step / 4))).ToList(), startPoint: new(0, 0, RelativeUnit.Relative), endPoint: new(1, 0, RelativeUnit.Relative));
            context.DrawRectangle(band, null, new Rect(box.X + left * box.Width, box.Y, wide * box.Width, box.Height), 1.5, 1.5);
        }
    }
    private static readonly (double At, Color Colour)[] Rainbow = [(0, Color.Parse("#5B4BE0")), (0.14, Color.Parse("#3F7BF0")), (0.26, Color.Parse("#25C6D0")), (0.4, Color.Parse("#3FD66E")), (0.55, Color.Parse("#E8E04A")), (0.68, Color.Parse("#F08A3C")), (0.85, Color.Parse("#EE4B3A")), (1, Color.Parse("#B42A32"))];
    private static readonly IBrush Dimmed = new ImmutableLinearGradientBrush(Rainbow.Select(stop => new ImmutableGradientStop(stop.At, Color.FromArgb(56, stop.Colour.R, stop.Colour.G, stop.Colour.B))).ToList(), startPoint: new(0, 0, RelativeUnit.Relative), endPoint: new(1, 0, RelativeUnit.Relative));
    private static Color LightAt(double at)
    {
        var next = Math.Clamp(Array.FindIndex(Rainbow, stop => stop.At >= at), 1, Rainbow.Length - 1);
        var ((low, from), (high, to)) = (Rainbow[next - 1], Rainbow[next]);
        var share = Math.Clamp((at - low) / (high - low), 0, 1);
        return Color.FromRgb((byte)(from.R + (to.R - from.R) * share), (byte)(from.G + (to.G - from.G) * share), (byte)(from.B + (to.B - from.B) * share));
    }

    private void DrawTracks(DrawingContext context, MapData data, MapPlan plan)
    {
        var order = 0;
        foreach (var track in data.Tracks.OrderBy(track => track.Kind).ThenBy(track => track.Lane))
        {
            var shown = Motion.Out((Clock - _tracksFrom - order++ * 0.12) / 0.7);
            if (shown <= 0) continue;
            var boxes = plan.Boxes[track];
            using var _ = context.PushOpacity(shown * Dim(_related is null || _related.Contains(track)));
            if (track.Missing) foreach (var box in boxes) context.DrawRectangle(ReferenceEquals(track, _hover) ? Raised : null, Empty, box.Deflate(new Thickness(0.75, 1, 0.75, Math.Min(3, box.Height * 0.1))), Math.Min(7, box.Height / 3), Math.Min(7, box.Height / 3));
            if (track.Missing && track.Kind == MapTrackKind.Flat && !plan.Density.NamesFlats) continue;
            // What is missing is said inside its empty place; the rest may run on to the next track.
            if (track.Kind == MapTrackKind.Flat && !track.Missing && !plan.Density.NamesFlats) continue;
            var room = track.Missing ? boxes[0].Width : Math.Max(plan.Room[track], boxes[0].Width);
            var brush = track.Missing ? Ask : track.Kind == MapTrackKind.Bias ? Quiet : Ink;
            var words = track.Texts.Select(text => Words(text, 13, FontWeight.Medium, brush)).FirstOrDefault(words => words.Width <= room - (track.Missing ? 18 : 0)) ?? Words(track.Texts[^1], 12, FontWeight.Medium, brush, room);
            context.DrawText(words, new(Now(at => at.Start(track).X) + (track.Missing ? 9 : 0), Now(at => at.Start(track).Y) + (track.Missing ? 6 : 10)));
        }
    }

    /// <summary>The field of the camera, with the full Moon next to it for scale.</summary>
    private void DrawRig(DrawingContext context, MapData data, MapPlan plan)
    {
        if (data.Rig is not { } rig) return;
        using var _ = context.PushOpacity(Motion.Out((Clock - _labelsFrom - 0.3) / 0.7) * Dim(_related is null));
        if (_byKey && ReferenceEquals(_hover, rig) && BoxOf(rig) is { } around) context.DrawRectangle(null, Chosen, around, 7, 7);
        const double moon = 0.52;
        var (wide, tall, top) = plan.Low ? (54, 36, 2) : (78, 52, 4);
        var scale = Math.Min(wide / rig.WidthDeg, Math.Min(tall / rig.HeightDeg, 60));
        var box = new Rect(1, top, rig.WidthDeg * scale, rig.HeightDeg * scale);
        context.DrawRectangle(null, Frame, box, 2, 2);
        if (moon * scale < box.Height * 1.4) MoonMark.Draw(context, box.Center, moon * scale / 2, 1, true);
        context.DrawText(Words(rig.Optics, 13.5, FontWeight.Medium, Ink, MapPlan.Gutter - box.Right - 26), new(box.Right + 12, plan.Low ? 1 : 10));
        context.DrawText(Words(rig.Field, 12.5, FontWeight.Normal, Quiet, MapPlan.Gutter - box.Right - 26), new(box.Right + 12, plan.Low ? 20 : 30));
    }

    private FormattedText Words(string text, double size, FontWeight weight, IBrush brush, double most = 0, int lines = 1)
    {
        var key = ($"{text}|{most:0}|{lines}", size, weight, brush);
        if (_words.TryGetValue(key, out var words)) return words;
        if (_words.Count > 400) _words.Clear();
        words = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face, FontStyle.Normal, weight), size, brush);
        if (most > 0) { words.MaxTextWidth = Math.Max(10, most); words.MaxLineCount = lines; words.Trimming = TextTrimming.CharacterEllipsis; }
        return _words[key] = words;
    }
}

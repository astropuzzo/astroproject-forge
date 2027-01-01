using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AstroForge.CrossPlatform.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AstroForge.CrossPlatform;

/// <summary>
/// A short film of a project taking shape, from somebody's folder: <c>--film out.mp4 --open folder</c>. Every picture is drawn at its own
/// moment, so it is smooth whatever the computer. Nothing is copied: the copy in the film only shows how it looks. Needs ffmpeg.
/// </summary>
internal static class Film
{
    private const int Rate = 60;
    private const double Start = 4, Lasts = Start + 21.4;

    /// <param name="only">Moments in seconds, separated by commas: saved as pictures instead of a film.</param>
    /// <param name="part">"2/4": only the second of four pieces, so that several can be drawn at once and joined.</param>
    public static async Task ShootAsync(MainWindow window, string folder, string file, string? only, string? part)
    {
        var page = window.FindControl<Panel>("Root")!;
        var (width, height) = ((int)page.Width / 2 * 2, (int)page.Height / 2 * 2);
        var (piece, pieces) = part?.Split('/') is [var which, var all] ? (int.Parse(which, CultureInfo.InvariantCulture), int.Parse(all, CultureInfo.InvariantCulture)) : (1, 1);
        var moments = only?.Split(',').Select(at => double.Parse(at, CultureInfo.InvariantCulture)).ToList();
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        var pixels = new byte[width * height * 4];
        using var encoder = only is not null ? null : Process.Start(new ProcessStartInfo("ffmpeg", $"-v error -y -f rawvideo -pix_fmt bgra -s {width}x{height} -r {Rate} -i - -c:v libx264 -preset medium -crf 16 -pix_fmt yuv420p -movflags +faststart \"{file}\"") { RedirectStandardInput = true, UseShellExecute = false })!;

        var hand = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L0,17.5 L4.2,13.6 L6.9,19.8 L9.6,18.6 L6.9,12.6 L12.6,12.2 Z"), Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var carried = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E6343438")), CornerRadius = new(8), Padding = new(11, 7, 13, 7), Margin = new(14, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { new FolderIcon { VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.Split('|')[0])), FontWeight = FontWeight.Medium } } }
        };
        page.Children.Add(carried);
        page.Children.Add(hand);
        hand.IsHitTestVisible = carried.IsHitTestVisible = false;
        void Hand(Point? at, bool carries)
        {
            (hand.IsVisible, carried.IsVisible) = (at is not null, at is not null && carries);
            if (at is { } place) hand.RenderTransform = carried.RenderTransform = new TranslateTransform(place.X, place.Y);
        }

        // The start page: a folder is carried over it, and the sky of the projects made so far begins to turn.
        var sky = window.FindControl<StartSky>("Sky")!;
        sky.Manual = true;
        await Settle();
        var zone = window.FindControl<StackPanel>("DropZone")!;
        var drop = zone.TranslatePoint(new(zone.Bounds.Width / 2 - 40, zone.Bounds.Height + 46), page) ?? default;
        var outside = new Point(page.Width * 0.36, page.Height + 30);
        for (var frame = 0; frame < Start * Rate; frame++)
        {
            var now = (double)frame / Rate;
            var carried_ = Motion.InOut((float)((now - 1.9) / 1.4));
            Hand(now < 1.9 ? null : outside + (drop - outside) * carried_, true);
            window.ReadyForDrop(now > 2.3);
            sky.Advance(now);
            Shoot(frame);
        }
        Hand(null, false);

        // Read before the camera looks again: how long it takes here says nothing about anywhere else.
        var map = window.FindControl<ProjectMap>("Map")!;
        await window.Session.AddAsync(folder.Split('|'));
        await Settle();
        map.Manual = map.Deaf = true;
        var data = window.MapOf();
        var files = data.Sessions.SelectMany(session => session.Files.Select(path => new MapFile(path, data.Lanes[session.Lane].Filter, data.Lanes[session.Lane].Colours, session.Exposure)))
            .Concat(data.Tracks.Where(track => track.Kind == MapTrackKind.Flat).SelectMany(track => track.Files.Select(path => new MapFile(path, "Flat", data.Lanes[track.Lane].Colours, 2)))).DistinctBy(item => item.Path).OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var copied = window.Session.FilesToCopy();
        var bytes = window.Session.ToCopy()?.Bytes ?? 0;
        map.Advance(0);
        map.Watch(drop);
        map.Read(files);
        map.Show(data);

        Point Night(int rank) => map.Find(shown => shown.Sessions.OrderByDescending(session => session.Files.Count).ElementAtOrDefault(rank) ?? shown.Sessions[0]);
        Point Track(MapTrackKind kind) => map.Find(shown => shown.Tracks.LastOrDefault(track => track.Kind == kind) ?? shown.Tracks[0]);
        var path = new List<(double At, Func<Point> Where)>
        {
            (6.4, () => new(page.Width * 0.62, page.Height + 30)), (7.2, () => Night(0)), (9.0, () => Night(0)), (9.6, () => Track(MapTrackKind.Dark)), (11.1, () => Track(MapTrackKind.Dark)), (11.7, () => Night(1)), (12.1, () => Night(1)), (14.2, () => Night(1)), (15.0, () => new(page.Width - 150, page.Height - 78))
        };
        var steps = new Queue<(double At, Action Do)>([(12.1, map.Click), (14.3, map.Click), (15.3, () => Copy(0)), (19.6, () => window.Rehearse(null))]);
        void Copy(int count) => window.Rehearse(new(count, copied.Count, "", bytes * count / Math.Max(1, copied.Count), bytes, Source: count > 0 ? copied[count - 1] : null));
        var (under, since, done) = ((object?)null, 0d, 0);
        map.Hovered += (item, _) => (under, since) = (item, double.NaN);
        for (var frame = 0; frame < (Lasts - Start) * Rate; frame++)
        {
            var now = (double)frame / Rate;
            while (steps.Count > 0 && steps.Peek().At <= now) steps.Dequeue().Do();
            if (now > 15.6) for (var until = Math.Min(copied.Count, (int)((now - 15.6) / 3.9 * copied.Count)); done < until;) Copy(++done);
            Move(now);
            // The explanation waits for the pointer to rest, in the time of the film.
            if (double.IsNaN(since)) since = now;
            if (under is not null && now - since > 0.25) { window.ShowTip(); under = null; }
            map.Advance(now);
            if (!Shoot((int)(Start * Rate) + frame)) break;
        }
        if (encoder is null) return;
        encoder.StandardInput.Close();
        await encoder.WaitForExitAsync();

        void Move(double now)
        {
            if (now < path[0].At || now >= 15.3) { Hand(null, false); map.Point(null); return; }
            var next = path.FindIndex(step => step.At > now);
            var (from, to) = (path[next < 0 ? ^1 : next - 1], path[next < 0 ? ^1 : next]);
            var at = to.At <= from.At ? 1 : Motion.InOut((float)((now - from.At) / (to.At - from.At)));
            var place = from.Where() + (to.Where() - from.Where()) * at;
            Hand(place, false);
            map.Point(place);
        }

        // False once this piece of the film is finished.
        bool Shoot(int frame)
        {
            if (frame >= Lasts * Rate * piece / pieces) return false;
            var mine = frame >= Lasts * Rate * (piece - 1) / pieces;
            // What fades does so in real time: a few pictures before its piece begins are enough to catch up.
            if (mine || frame >= Lasts * Rate * (piece - 1) / pieces - 40 || frame % 20 == 0) Dispatcher.UIThread.RunJobs();
            if (!mine || moments?.Any(at => Math.Abs(at - (double)frame / Rate) < 0.5 / Rate) == false) return true;
            bitmap.Render(page);
#pragma warning disable CS0618 // PNG at the default level is all a picture for review needs.
            if (moments is not null) { bitmap.Save($"{file}-{((double)frame / Rate).ToString("00.0", CultureInfo.InvariantCulture)}.png"); return true; }
#pragma warning restore CS0618
            var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(0, 0, width, height), pinned.AddrOfPinnedObject(), pixels.Length, width * 4); } finally { pinned.Free(); }
            encoder!.StandardInput.BaseStream.Write(pixels);
            return true;
        }

        static async Task Settle() { for (var pass = 0; pass < 20; pass++) { await Task.Delay(30); Dispatcher.UIThread.RunJobs(); } }
    }
}

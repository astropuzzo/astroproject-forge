using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.Core.Quality;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AstroForge.CrossPlatform.Project;

/// <summary>How sharp a frame is: star width in pixels, and how many stars said so.</summary>
public sealed record Sharpness(double Fwhm, int Stars);

/// <summary>Pictures and measurements of the person's own frames, made in the background and kept while they are useful.</summary>
public sealed class Darkroom
{
    private const int Side = 1500, Kept = 8;
    private readonly LinkedList<(string Path, Bitmap Picture)> _pictures = [];
    private readonly ConcurrentDictionary<string, Sharpness> _measured = new(PathIdentity.Comparer);
    private readonly SemaphoreSlim _rendering = new(2);

    public Bitmap? Ready(string path) => _pictures.FirstOrDefault(item => PathIdentity.Equals(item.Path, path)).Picture;
    public Sharpness? SharpnessOf(string path) => _measured.GetValueOrDefault(path);

    /// <summary>Null when the file has no picture to show (XISF, or damaged).</summary>
    public async Task<Bitmap?> DevelopAsync(FrameMetadata frame, CancellationToken cancellationToken)
    {
        if (Ready(frame.Path) is { } ready) return ready;
        await _rendering.WaitAsync(cancellationToken);
        FramePicture picture;
        try { picture = await Task.Run(() => FramePicture.Render(frame.Path, frame.BayerPattern.Value, Side, cancellationToken), cancellationToken); }
        catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException or UnauthorizedAccessException or FormatException or InvalidCastException) { return null; }
        finally { _rendering.Release(); }
        if (Ready(frame.Path) is { } meanwhile) return meanwhile;
        var bitmap = ToBitmap(picture);
        _pictures.AddFirst((frame.Path, bitmap));
        // Dropped pictures are left to the collector: one of them may still be on screen, fading out.
        while (_pictures.Count > Kept) _pictures.RemoveLast();
        return bitmap;
    }

    public async Task MeasureAsync(IEnumerable<FrameMetadata> frames, Action measured, CancellationToken cancellationToken)
    {
        var waiting = frames.Where(frame => !_measured.ContainsKey(frame.Path) && !frame.Path.EndsWith(".xisf", StringComparison.OrdinalIgnoreCase)).ToList();
        await Parallel.ForEachAsync(waiting, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4), CancellationToken = cancellationToken }, async (frame, token) =>
        {
            try
            {
                var metrics = await FitsQualityAnalyzer.AnalyzeAsync(frame.Path, token);
                _measured[frame.Path] = new(metrics.FwhmPixels, metrics.StarCount);
            }
            catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException or UnauthorizedAccessException) { _measured[frame.Path] = new(0, 0); }
            measured();
        });
    }

    /// <summary>
    /// Frames clearly softer than the rest of their night: four deviations over the median, and at least 25% wider,
    /// so an even night has none.
    /// </summary>
    public IReadOnlySet<string> Soft(IEnumerable<FrameMetadata> frames)
    {
        var widths = frames.Select(frame => (frame.Path, Width: SharpnessOf(frame.Path)?.Fwhm ?? 0)).Where(item => item.Width > 0).ToList();
        if (widths.Count < 6) return new HashSet<string>();
        var ordered = widths.Select(item => item.Width).Order().ToArray();
        var median = ordered[ordered.Length / 2];
        var spread = ordered.Select(value => Math.Abs(value - median)).Order().ElementAt(ordered.Length / 2) * 1.4826;
        var limit = Math.Max(median + 4 * spread, median * 1.25);
        return widths.Where(item => item.Width > limit).Select(item => item.Path).ToHashSet(PathIdentity.Comparer);
    }

    /// <summary>A project's cover: one of its own Lights, kept as a small file so the start page opens at once.</summary>
    public static async Task<Bitmap?> CoverAsync(string root)
    {
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant())))[..16];
        var file = AppDataPaths.Combine("covers", name + ".bin");
        try
        {
            return await Task.Run(() =>
            {
                if (File.Exists(file) && File.GetLastWriteTimeUtc(file) >= File.GetLastWriteTimeUtc(Path.Combine(root, "_AstroForge", "manifest.json")))
                {
                    var bytes = File.ReadAllBytes(file);
                    int width = BitConverter.ToInt32(bytes, 0), height = BitConverter.ToInt32(bytes, 4);
                    if (bytes.Length == 8 + width * height * 4) return ToBitmap(new(width, height, bytes[8..]));
                }
                var lights = Directory.EnumerateFiles(Path.Combine(root, "Light"), "*.fit*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();
                if (lights.Count == 0) return null;
                var light = lights[lights.Count / 2];
                var bayer = AstroForge.Core.Parsing.FitsHeaderReader.Read(light).GetValueOrDefault("BAYERPAT")?.ToString();
                var picture = FramePicture.Render(light, bayer, 1200);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, [.. BitConverter.GetBytes(picture.Width), .. BitConverter.GetBytes(picture.Height), .. picture.Bgra]);
                return ToBitmap(picture);
            });
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    private static Bitmap ToBitmap(FramePicture picture)
    {
        var bitmap = new WriteableBitmap(new PixelSize(picture.Width, picture.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var target = bitmap.Lock();
        for (var row = 0; row < picture.Height; row++)
            System.Runtime.InteropServices.Marshal.Copy(picture.Bgra, row * picture.Width * 4, target.Address + row * target.RowBytes, picture.Width * 4);
        return bitmap;
    }
}

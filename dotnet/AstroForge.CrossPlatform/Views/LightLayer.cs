using System.Collections.Concurrent;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace AstroForge.CrossPlatform.Views;

/// <summary>
/// Thousands of strokes of light in one go. They add up where they cross, as light does, and each can bend and fade along its length;
/// Avalonia's own strokes do neither, and one call each would not keep up with the screen.
/// </summary>
internal sealed class LightLayer : ICustomDrawOperation
{
    private const int MostPoints = 12_000, MostCorners = 49_500;

    private sealed class Mesh
    {
        public readonly SKPoint[] Points = new SKPoint[MostPoints];
        public readonly SKColor[] Colours = new SKColor[MostPoints];
        public readonly ushort[] Corners = new ushort[MostCorners];
        public int PointCount, CornerCount;
    }

    private static readonly ConcurrentBag<Mesh> Spare = [];
    private readonly List<Mesh> _meshes = [];
    private readonly float _edge;

    public LightLayer(Rect bounds, double scale)
    {
        Bounds = bounds;
        // Half a pixel of the screen on each side: a straight edge without steps, and no more blur than that.
        _edge = (float)(0.5 / Math.Max(0.5, scale));
    }

    public Rect Bounds { get; }
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    /// <summary>A stroke with clean edges, strongest at the head.</summary>
    /// <param name="spine">From the head to the tail.</param>
    /// <param name="aside">How far to the side of the spine it runs.</param>
    public void Stroke(ReadOnlySpan<Vector2> spine, float half, float aside, Color colour, float head, float tail)
    {
        if (half <= 0 || (head <= 0.004f && tail <= 0.004f)) return;
        // Thinner than a pixel is a pixel with less light in it.
        var strength = MathF.Min(1, half / _edge);
        var (inner, outer) = (MathF.Max(0, half - _edge), half + _edge);
        Span<float> across = [-outer, -inner, inner, outer];
        Span<float> light = [0, strength, strength, 0];
        Ribbon(spine, across, light, aside, _edge, colour, head, tail);
    }

    /// <summary>The halo around a stroke: light that fades away from it.</summary>
    public void Halo(ReadOnlySpan<Vector2> spine, float reach, float aside, Color colour, float head, float tail)
    {
        if (reach <= 0 || (head <= 0.004f && tail <= 0.004f)) return;
        Span<float> across = [-reach, -reach * 0.4f, 0, reach * 0.4f, reach];
        Span<float> light = [0, 0.36f, 1, 0.36f, 0];
        Ribbon(spine, across, light, aside, reach * 0.6f, colour, head, tail);
    }

    private void Ribbon(ReadOnlySpan<Vector2> spine, ReadOnlySpan<float> across, ReadOnlySpan<float> light, float aside, float end, Color colour, float head, float tail)
    {
        var (columns, rows) = (spine.Length + 2, across.Length);
        var mesh = Room(columns * rows, (columns - 1) * (rows - 1) * 6);
        var first = mesh.PointCount;
        var heading = new Vector2(1, 0);
        for (var column = 0; column < columns; column++)
        {
            // One more step past each end, where the light is gone.
            var at = Math.Clamp(column - 1, 0, spine.Length - 1);
            var along = spine[Math.Min(at + 1, spine.Length - 1)] - spine[Math.Max(at - 1, 0)];
            if (along.LengthSquared() > 1e-6f) heading = Vector2.Normalize(along);
            var side = new Vector2(-heading.Y, heading.X);
            var place = spine[at] + side * aside + heading * (column == 0 ? -end : column == columns - 1 ? end : 0);
            var share = spine.Length == 1 ? 0 : at / (float)(spine.Length - 1);
            var strength = column == 0 || column == columns - 1 ? 0 : head + (tail - head) * share;
            for (var row = 0; row < rows; row++)
            {
                var point = place + side * across[row];
                mesh.Points[mesh.PointCount] = new(point.X, point.Y);
                mesh.Colours[mesh.PointCount++] = new(colour.R, colour.G, colour.B, (byte)Math.Clamp(strength * light[row] * 255, 0, 255));
            }
        }
        for (var column = 0; column < columns - 1; column++)
            for (var row = 0; row < rows - 1; row++)
            {
                var corner = first + column * rows + row;
                var (a, b, c, d) = ((ushort)corner, (ushort)(corner + 1), (ushort)(corner + rows), (ushort)(corner + rows + 1));
                var into = mesh.Corners.AsSpan(mesh.CornerCount, 6);
                (into[0], into[1], into[2], into[3], into[4], into[5]) = (a, b, c, b, d, c);
                mesh.CornerCount += 6;
            }
    }

    private Mesh Room(int points, int corners)
    {
        if (_meshes.Count > 0 && _meshes[^1] is var last && last.PointCount + points <= MostPoints && last.CornerCount + corners <= MostCorners) return last;
        if (!Spare.TryTake(out var mesh)) mesh = new();
        (mesh.PointCount, mesh.CornerCount) = (0, 0);
        _meshes.Add(mesh);
        return mesh;
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (_meshes.Count == 0 || context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
        using var lease = feature.Lease();
        using var paint = new SKPaint { BlendMode = SKBlendMode.Plus, Color = SKColors.White.WithAlpha((byte)Math.Clamp(lease.CurrentOpacity * 255, 0, 255)) };
        foreach (var mesh in _meshes)
        {
            // Skia takes whole arrays: what this frame does not use is folded onto one point, which draws nothing.
            Array.Clear(mesh.Corners, mesh.CornerCount, MostCorners - mesh.CornerCount);
            using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, mesh.Points, null, mesh.Colours, mesh.Corners);
            lease.SkCanvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
        }
    }

    public void Dispose()
    {
        foreach (var mesh in _meshes) Spare.Add(mesh);
        _meshes.Clear();
    }
}

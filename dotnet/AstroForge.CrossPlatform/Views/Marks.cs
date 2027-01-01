using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AstroForge.CrossPlatform.Views;

/// <summary>A folder, in the colour of the light its filter lets through: two bands for a dual-band filter, grey when it holds more than one.</summary>
public sealed class FolderIcon : Control
{
    private static readonly IBrush Plain = new ImmutableSolidColorBrush(Color.Parse("#8E8C88"));
    private static readonly Geometry Shape = Geometry.Parse("M1.5,3 C1.5,2.2 2.2,1.5 3,1.5 H6.4 L8.2,3.4 H15 C15.8,3.4 16.5,4.1 16.5,4.9 V12 C16.5,12.8 15.8,13.5 15,13.5 H3 C2.2,13.5 1.5,12.8 1.5,12 Z");
    public static readonly StyledProperty<IReadOnlyList<IBrush>?> ColoursProperty = AvaloniaProperty.Register<FolderIcon, IReadOnlyList<IBrush>?>(nameof(Colours));
    static FolderIcon() => AffectsRender<FolderIcon>(ColoursProperty);
    public IReadOnlyList<IBrush>? Colours { get => GetValue(ColoursProperty); set => SetValue(ColoursProperty, value); }
    protected override Size MeasureOverride(Size available) => new(18, 15);

    public override void Render(DrawingContext context)
    {
        if (Colours is not { Count: > 0 } colours) { context.DrawGeometry(Plain, null, Shape); return; }
        using var _ = context.PushGeometryClip(Shape);
        for (var index = 0; index < colours.Count; index++) context.FillRectangle(colours[index], new(0, 15d * index / colours.Count, 18, 15d / colours.Count + 0.5));
    }
}

/// <summary>The colour of a filter next to its name.</summary>
public sealed class FilterDot : Control
{
    public static readonly StyledProperty<IReadOnlyList<IBrush>?> ColoursProperty = AvaloniaProperty.Register<FilterDot, IReadOnlyList<IBrush>?>(nameof(Colours));
    static FilterDot() => AffectsRender<FilterDot>(ColoursProperty);
    public IReadOnlyList<IBrush>? Colours { get => GetValue(ColoursProperty); set => SetValue(ColoursProperty, value); }
    protected override Size MeasureOverride(Size available) => new(10, 10);

    public override void Render(DrawingContext context)
    {
        if (Colours is not { Count: > 0 } colours) return;
        using var _ = context.PushClip(new RoundedRect(new(Bounds.Size), Bounds.Height / 2));
        for (var index = 0; index < colours.Count; index++) context.FillRectangle(colours[index], new(0, Bounds.Height * index / colours.Count, Bounds.Width, Bounds.Height / colours.Count));
    }
}

/// <summary>The Moon as it was that night.</summary>
public static class MoonMark
{
    private static readonly IBrush Dark = new ImmutableSolidColorBrush(Color.Parse("#33FFFFFF")), Bright = new ImmutableSolidColorBrush(Color.Parse("#E8E2D0"));

    public static void Draw(DrawingContext context, Point centre, double radius, double lit, bool growing)
    {
        if (lit > 0.985) { context.DrawEllipse(Bright, null, centre, radius, radius); return; }
        context.DrawEllipse(Dark, null, centre, radius, radius);
        if (lit < 0.015) return;
        // The lit limb is half a circle, the terminator half an ellipse: bulging into the dark side after the quarter.
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            Point top = new(centre.X, centre.Y - radius), bottom = new(centre.X, centre.Y + radius);
            path.BeginFigure(top, true);
            path.ArcTo(bottom, new(radius, radius), 0, false, growing ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            path.ArcTo(top, new(Math.Max(0.01, radius * Math.Abs(1 - 2 * lit)), radius), 0, false, lit > 0.5 == growing ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            path.EndFigure(true);
        }
        context.DrawGeometry(Bright, null, shape);
    }
}

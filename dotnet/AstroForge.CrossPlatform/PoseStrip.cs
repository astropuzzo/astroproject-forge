using AstroForge.App.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AstroForge.CrossPlatform;

public sealed record Pose(string Path, double Width, bool Soft, bool Out);

/// <summary>
/// Every frame of a night as one bar, as tall as its stars are wide: an even row is a steady night, a tall bar a frame to look at.
/// Click, drag or use the arrows to go through them; Delete takes one out or back in.
/// </summary>
public sealed class PoseStrip : Control
{
    private static readonly IBrush Plain = new ImmutableSolidColorBrush(Color.Parse("#B8FFFFFF")), Waiting = new ImmutableSolidColorBrush(Color.Parse("#40FFFFFF")),
        Soft = new ImmutableSolidColorBrush(Color.Parse("#F5B252")), Current = Brushes.White, Hit = Brushes.Transparent;
    private static readonly IPen OutPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#80FFFFFF")), 1), FocusPen = new ImmutablePen(Brushes.White, 1);
    private IReadOnlyList<Pose> _poses = [];
    private int _index;

    public PoseStrip()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        Height = 58;
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) => InvalidateVisual();
    }

    public event Action<int>? Picked;
    public event Action? Toggled;

    public void Show(IReadOnlyList<Pose> poses, int index)
    {
        _poses = poses;
        _index = index;
        AutomationProperties.SetName(this, Text.T($"Posa {index + 1} di {poses.Count}", $"Frame {index + 1} of {poses.Count}"));
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Hit, IsFocused && IsKeyboardFocusWithin ? FocusPen : null, new Rect(Bounds.Size).Deflate(0.5), 4, 4);
        if (_poses.Count == 0) return;
        var slot = Slot;
        var measured = _poses.Where(pose => pose.Width > 0).Select(pose => pose.Width).Order().ToArray();
        // The scale starts at zero, so twice the height is twice the width; one ruined frame must not flatten the others.
        var top = measured.Length == 0 ? 1 : Math.Max(measured[(int)((measured.Length - 1) * 0.95)] * 1.25, measured[measured.Length / 2] * 1.6);
        for (var index = 0; index < _poses.Count; index++)
        {
            var pose = _poses[index];
            var tall = pose.Width <= 0 ? 6 : Math.Max(4, Math.Min(1, pose.Width / top) * (Bounds.Height - 12));
            var bar = new Rect(4 + index * slot, Bounds.Height - 5 - tall, Math.Max(1, slot - (slot > 4 ? 2 : slot > 2 ? 1 : 0)), tall);
            if (pose.Out) { if (slot > 4) context.DrawRectangle(null, OutPen, bar.Deflate(0.5)); }
            else context.DrawRectangle(index == _index ? Current : pose.Width <= 0 ? Waiting : pose.Soft ? Soft : Plain, null, bar);
            if (index == _index) context.DrawRectangle(Current, null, new Rect(bar.X - 1, Bounds.Height - 3, Math.Max(4, bar.Width + 2), 2));
        }
    }

    private double Slot => Math.Min(16, (Bounds.Width - 8) / Math.Max(1, _poses.Count));
    private void PickAt(double x)
    {
        if (_poses.Count == 0) return;
        var index = Math.Clamp((int)((x - 4) / Slot), 0, _poses.Count - 1);
        if (index != _index) Picked?.Invoke(index);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); Focus(); e.Pointer.Capture(this); PickAt(e.GetPosition(this).X); }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (ReferenceEquals(e.Pointer.Captured, this)) PickAt(e.GetPosition(this).X); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); e.Pointer.Capture(null); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.Key switch { Key.Left => -1, Key.Right => 1, _ => 0 };
        if (step != 0) Picked?.Invoke(Math.Clamp(_index + step, 0, Math.Max(0, _poses.Count - 1)));
        else if (e.Key is Key.Delete or Key.X) Toggled?.Invoke();
        else return;
        e.Handled = true;
    }
}

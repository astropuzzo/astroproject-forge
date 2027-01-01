using Avalonia;
using Avalonia.Controls;

namespace AstroForge.CrossPlatform.Views;

/// <summary>Something that moves: a picture for every refresh of the screen while there is movement, and none at all at rest.</summary>
public abstract class MovingControl : Control
{
    private bool _running;

    /// <summary>Seconds of movement since it was made.</summary>
    protected internal double Clock { get; private set; }
    /// <summary>Set by whoever draws picture by picture, for a film: it then moves only through <see cref="Advance"/>.</summary>
    internal bool Manual { get; set; }

    /// <summary>Everything to where it should be after this long; true while something is still on its way.</summary>
    protected abstract bool Step(double seconds);

    /// <summary>The movement cannot be drawn in time: arriving is worth more than the way there.</summary>
    protected virtual void Hurry() { }

    protected void Wake()
    {
        InvalidateVisual();
        if (_running || Manual || TopLevel.GetTopLevel(this) is not { } top) return;
        _running = true;
        TimeSpan? first = null;
        var (from, last, slow) = (Clock, TimeSpan.Zero, 0);
        top.RequestAnimationFrame(Tick);

        void Tick(TimeSpan time)
        {
            if (Manual) { _running = false; return; }
            first ??= last = time;
            // One pause is nothing; picture after picture this slow is a computer without its graphics card, as over some remote connections.
            slow = time - last > TimeSpan.FromMilliseconds(90) ? slow + 1 : 0;
            last = time;
            if (slow == 6) { slow = 0; Hurry(); }
            if (Advance(from + (time - first.Value).TotalSeconds) && IsEffectivelyVisible) top.RequestAnimationFrame(Tick); else _running = false;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Hidden halfway, it goes on from there when it is seen again.
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>()) Wake();
    }

    internal bool Advance(double clock)
    {
        // A pause (a menu, a computer busy elsewhere) must not become a leap.
        var seconds = Math.Clamp(clock - Clock, 0, 0.1);
        Clock = clock;
        InvalidateVisual();
        return Step(seconds);
    }
}

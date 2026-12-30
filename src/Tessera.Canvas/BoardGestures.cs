using Avalonia;
using Avalonia.Input;

namespace Tessera.Canvas;

public sealed partial class BoardView
{
    readonly Dictionary<IPointer, Point> contacts = [];
    bool navigating;
    Point touchDown;
    long palmUntil;
    public bool DrawWithTouch { get; set; } = true;

    void RegisterGestures()
    {
        PointerTouchPadGestureMagnify += (_, e) =>
        {
            if (drag == null && !navigating)
                ScaleAt(e.GetPosition(this), Math.Max(.01, 1 + (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X)));
            e.Handled = true;
        };
        ScrollGesture += (_, e) =>
        {
            if (drag == null && !navigating) Pan(-e.Delta);
            e.Handled = true;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            contacts.Clear();
            navigating = false;
            if (drag != null) Cancel();
        };
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (drag == null && !navigating)
        {
            var d = e.Delta;
            // Windows can deliver precision scrolling as fractional wheel ticks.
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ScaleAt(e.GetPosition(this), Math.Pow(1.15, d.Y));
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Pan(new(48 * (d.X != 0 ? d.X : d.Y), 0));
            else if (d.X != 0 || Math.Abs(d.Y % 1) > .0001) Pan(d * 48);
            else ScaleAt(e.GetPosition(this), Math.Pow(1.15, d.Y));
        }
        e.Handled = true;
    }

    // One pointer owns the editing transaction. A second touch takes over
    // both captures for viewport navigation without committing the draft.
    bool BeginContact(PointerPressedEventArgs e)
    {
        var p = e.Pointer;
        if (p.Type == PointerType.Pen)
        {
            palmUntil = Environment.TickCount64 + 300;
            if (dragPointer?.Type == PointerType.Touch) Cancel();
            contacts.Clear();
            navigating = false;
        }
        if (p.Type != PointerType.Touch) return navigating || dragPointer != null;
        if (dragPointer is { Type: not PointerType.Touch } || Environment.TickCount64 < palmUntil || contacts.Count >= 2)
        { e.Handled = true; return true; }
        contacts[p] = e.GetPosition(this);
        p.Capture(this);
        if (contacts.Count == 1) { touchDown = contacts[p]; return false; }
        if (drag != null) Cancel();
        Finish();
        navigating = true;
        e.Handled = true;
        return true;
    }

    bool NavigateContact(PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Touch) return navigating;
        if (!contacts.TryGetValue(e.Pointer, out var before)) return true;
        var after = e.GetPosition(this);
        contacts[e.Pointer] = after;
        if (!navigating) return false;
        if (contacts.Count == 1) origin += after - before;
        else
        {
            var other = contacts.First(pair => pair.Key != e.Pointer).Value;
            var anchor = World((before + other) / 2);
            double DistanceTo(Point p) => Math.Max(12, ((Vector)(p - other)).Length);
            ZoomAround(anchor, (after + other) / 2, DistanceTo(after) / DistanceTo(before));
        }
        InvalidateVisual();
        if (drag is not (null or "pan") || editingId != null) motion.InvalidateVisual();
        e.Handled = true;
        return true;
    }

    bool EndContact(IPointer p)
    {
        if (p.Type == PointerType.Pen) palmUntil = Environment.TickCount64 + 300;
        if (p.Type != PointerType.Touch) return navigating;
        if (!contacts.Remove(p)) return true;
        if (!navigating) return false;
        navigating = contacts.Count != 0;
        if (p.Captured == this) p.Capture(null);
        Updated();
        return true;
    }
}

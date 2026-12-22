#nullable enable
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Zoom and pan in place on the drawing pane (Griffin review 1.4 and 2.3, row 10472 W2 item 2; Ian 21 Dec: the Click to zoom window
/// goes). The wheel zooms at the pointer, a drag moves the drawing, <see cref="Fit"/> shows it whole again. The drawing keeps its fitted
/// layout (Stretch Uniform); the zoom is a transform on it, so WPF draws it from the stored picture at the size shown, not from the fitted
/// one. Never smaller than fitted, at most <see cref="Most"/> times it.
/// Covers (PreviewZoomPanTests): the point under the pointer stays under it, the limits, turns in and out come back to fitted, a drag
/// moves by the drag, Keep never pulls the drawing out of sight (the static; that Set applies it is not tested), Fit. Does not cover:
/// whether the stored picture has enough pixels to read at the largest zoom.
/// </summary>
internal sealed class PreviewZoomPan
{
    internal const double Step = 1.2, Most = 12.0;

    private readonly FrameworkElement _drawing;
    private readonly FrameworkElement _surface;
    private readonly MatrixTransform _transform = new(Matrix.Identity);
    private Point _grabbed;
    private Matrix _atGrab;
    private bool _dragging;

    /// <param name="drawing">What zooms (the preview image).</param>
    /// <param name="surface">Where the wheel and the drag are read (the pane around it, with a background so it is hit).</param>
    internal PreviewZoomPan(FrameworkElement drawing, FrameworkElement surface)
    {
        _drawing = drawing;
        _surface = surface;
        drawing.RenderTransform = _transform;
        surface.MouseWheel += (_, e) => { if (Wheel(e.Delta, e.GetPosition(_drawing))) e.Handled = true; };
        surface.MouseLeftButtonDown += (_, e) => { if (Grab(e.GetPosition(_surface))) e.Handled = true; };
        surface.MouseMove += (_, e) => Drag(e.GetPosition(_surface));
        surface.MouseLeftButtonUp += (_, _) => Let();
        surface.LostMouseCapture += (_, _) => _dragging = false;
    }

    internal Matrix Matrix => _transform.Matrix;

    internal bool IsFitted => _transform.Matrix.IsIdentity;

    /// <summary>Raised when the view changes between fitted and not (a host shows its Fit button then).</summary>
    internal event Action? Changed;

    /// <summary>Shows this view again (the same drawing, read again).</summary>
    internal void Show(Matrix view)
    {
        Let();
        Set(view);
    }

    internal void Fit()
    {
        Let(); // a drag held while the drawing changes does not bring the old view back on the next move
        Set(Matrix.Identity);
    }

    /// <summary>A wheel turn over the pane: zooms at that point of the drawing (in the drawing's own coordinates).</summary>
    internal bool Wheel(int delta, Point atOnDrawing)
    {
        if (_drawing.Visibility != Visibility.Visible || delta == 0) return false;
        Set(ZoomAt(_transform.Matrix, atOnDrawing, delta > 0 ? Step : 1 / Step));
        return true;
    }

    internal bool Grab(Point onSurface)
    {
        if (_drawing.Visibility != Visibility.Visible) return false;
        _grabbed = onSurface;
        _atGrab = _transform.Matrix;
        _dragging = true;
        _surface.CaptureMouse();
        return true;
    }

    internal void Drag(Point onSurface)
    {
        if (!_dragging) return;
        var moved = _atGrab;
        moved.Translate(onSurface.X - _grabbed.X, onSurface.Y - _grabbed.Y);
        Set(moved);
    }

    internal void Let()
    {
        _dragging = false;
        if (_surface.IsMouseCaptured) _surface.ReleaseMouseCapture();
    }

    /// <summary>The view zoomed by <paramref name="factor"/> about a point of the drawing, which stays where it is on the screen. The
    /// zoom stays between fitted (1) and <see cref="Most"/>; back at fitted the drawing is where it was fitted.</summary>
    internal static Matrix ZoomAt(Matrix view, Point atOnDrawing, double factor)
    {
        var scale = Math.Clamp(view.M11 * factor, 1, Most);
        if (scale <= 1 + 1e-6) return Matrix.Identity; // turns in and out again never leave it a hair over fitted
        var by = scale / view.M11;
        var zoom = Matrix.Identity;
        zoom.ScaleAt(by, by, atOnDrawing.X, atOnDrawing.Y);
        return Matrix.Multiply(zoom, view);
    }

    /// <summary>The view moved no further than to leave <see cref="Kept"/> pixels of the drawing (of this laid-out size) in its place:
    /// a drag never pulls it out of sight.</summary>
    internal static Matrix Keep(Matrix view, Size drawing)
    {
        if (drawing.Width <= 0 || drawing.Height <= 0) return view;
        double Within(double offset, double length)
        {
            var kept = Math.Min(Kept, length / 2);
            return Math.Clamp(offset, kept - length * view.M11, length - kept);
        }

        view.OffsetX = Within(view.OffsetX, drawing.Width);
        view.OffsetY = Within(view.OffsetY, drawing.Height);
        return view;
    }

    internal const double Kept = 60;

    private void Set(Matrix view)
    {
        var was = IsFitted;
        _transform.Matrix = view.IsIdentity ? view : Keep(view, new Size(_drawing.ActualWidth, _drawing.ActualHeight));
        if (was != IsFitted) Changed?.Invoke();
    }
}

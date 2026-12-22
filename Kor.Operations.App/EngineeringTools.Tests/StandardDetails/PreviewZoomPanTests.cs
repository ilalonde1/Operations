#nullable enable
using System.Windows;
using System.Windows.Media;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The drawing pane's zoom in place (row 10472 W2 item 2). Covers: the point under the pointer stays where it is on the screen, the zoom
/// never goes under fitted or over the most, turns in and as many out come back to fitted, Keep's limits, a drag moves the view by the
/// drag, Fit (also ending a held drag). Does not cover: the window (the live zoomed-preview render shows it), the mouse wiring itself, or
/// that Set applies Keep to a laid-out drawing (the drag test's element is never laid out, so Keep leaves it alone there); nor a pane
/// that shrinks while zoomed, which is not clamped again until the next wheel, drag or Fit. A same-class fault it would NOT catch: a wheel read against the
/// pane instead of the drawing, which would zoom about a point offset by the drawing's margin.
/// </summary>
public sealed class PreviewZoomPanTests
{
    [Fact]
    public void The_point_under_the_pointer_stays_under_it()
    {
        var view = Matrix.Identity;
        var at = new Point(120, 80);
        foreach (var factor in new[] { 1.2, 1.2, 1.2, 1 / 1.2 })
        {
            view = PreviewZoomPan.ZoomAt(view, at, factor);
            var shown = view.Transform(at);
            Assert.Equal(120, shown.X, 6);
            Assert.Equal(80, shown.Y, 6);
        }

        Assert.Equal(1.2 * 1.2, view.M11, 6);
        // a second point zooms about itself, and the first is where the view put it
        var other = new Point(10, 300);
        var before = view.Transform(other);
        view = PreviewZoomPan.ZoomAt(view, other, 1.2);
        Assert.Equal(before.X, view.Transform(other).X, 6);
        Assert.Equal(before.Y, view.Transform(other).Y, 6);
    }

    [Fact]
    public void Never_under_fitted_nor_over_the_most()
    {
        var view = PreviewZoomPan.ZoomAt(Matrix.Identity, new Point(50, 50), 1 / 1.2);
        Assert.True(view.IsIdentity);

        for (var i = 0; i < 40; i++) view = PreviewZoomPan.ZoomAt(view, new Point(50, 50), 1.2);
        Assert.Equal(PreviewZoomPan.Most, view.M11, 6);

        for (var i = 0; i < 40; i++) view = PreviewZoomPan.ZoomAt(view, new Point(7, 9), 1 / 1.2);
        Assert.True(view.IsIdentity); // back at fitted, where it was fitted
    }

    [Fact]
    public void Turns_in_and_as_many_out_come_back_to_fitted()
    {
        var view = Matrix.Identity;
        var points = new[] { new Point(13, 7), new Point(400, 22), new Point(91, 350), new Point(250, 250), new Point(3, 480) };
        foreach (var at in points) view = PreviewZoomPan.ZoomAt(view, at, PreviewZoomPan.Step);
        foreach (var at in points) view = PreviewZoomPan.ZoomAt(view, at, 1 / PreviewZoomPan.Step);
        Assert.True(view.IsIdentity, $"{view}");
    }

    [Fact]
    public void A_drag_never_pulls_the_drawing_out_of_sight()
    {
        var drawing = new Size(500, 400);
        var far = Matrix.Identity;
        far.Translate(5000, -5000);
        var kept = PreviewZoomPan.Keep(far, drawing);
        Assert.Equal(500 - PreviewZoomPan.Kept, kept.OffsetX, 6);           // its left edge no further right than leaves 60 in sight
        Assert.Equal(PreviewZoomPan.Kept - 400, kept.OffsetY, 6);           // its bottom edge no higher than 60 down
        var zoomed = new Matrix(4, 0, 0, 4, -10000, 0);
        Assert.Equal(PreviewZoomPan.Kept - 2000, PreviewZoomPan.Keep(zoomed, drawing).OffsetX, 6); // 4x: 2000 wide, 60 of it kept
        var inside = new Matrix(2, 0, 0, 2, -100, -50);
        Assert.Equal(inside, PreviewZoomPan.Keep(inside, drawing));        // a move that leaves it in sight is left alone
    }

    [Fact]
    public void A_drag_moves_the_view_and_Fit_shows_it_whole()
    {
        System.Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { DragAndFit(); }
            catch (System.Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private static void DragAndFit()
    {
        var drawing = new FrameworkElement();
        var surface = new System.Windows.Controls.Grid();
        var zoom = new PreviewZoomPan(drawing, surface);
        var changes = 0;
        zoom.Changed += () => changes++;

        Assert.True(zoom.Wheel(120, new Point(40, 40)));
        Assert.True(zoom.Grab(new Point(100, 100)));
        zoom.Drag(new Point(130, 90));
        zoom.Let();
        var zoomed = PreviewZoomPan.ZoomAt(Matrix.Identity, new Point(40, 40), PreviewZoomPan.Step);
        Assert.Equal(zoomed.OffsetX + 30, zoom.Matrix.OffsetX, 6);
        Assert.Equal(zoomed.OffsetY - 10, zoom.Matrix.OffsetY, 6);
        Assert.False(zoom.IsFitted);

        zoom.Fit();
        Assert.True(zoom.IsFitted);
        Assert.Equal(2, changes); // fitted -> zoomed, zoomed -> fitted

        zoom.Wheel(120, new Point(40, 40)); // a drag held while a new drawing is shown (Fit) does not bring the old view back
        zoom.Grab(new Point(10, 10));
        zoom.Fit();
        zoom.Drag(new Point(90, 90));
        Assert.True(zoom.IsFitted);

        drawing.Visibility = Visibility.Collapsed; // nothing shown: the wheel and a press are left alone
        Assert.False(zoom.Wheel(120, new Point(1, 1)));
        Assert.False(zoom.Grab(new Point(1, 1)));
    }
}

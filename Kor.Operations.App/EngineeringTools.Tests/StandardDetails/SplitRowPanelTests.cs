#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// SplitRowPanel's promise, that none of its three parts is covered, with the middle collapsed (the Sheets tab: row 10411, Open list as
/// PDF and Sheet groups covered the Parts tab at every width). Covers: the first and the last side by side when they fit, the last under
/// the first when they do not. Does not cover: the window's own widths (StandardDetailsEngineerWalkTests.Nothing_is_cut_in_a_small_window,
/// on the live catalogue), or a middle that is text (MiddleWraps).
/// </summary>
public sealed class SplitRowPanelTests
{
    [Fact]
    public void With_no_middle_the_last_part_never_covers_the_first()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var width in new[] { 300.0, 200.0 })
                {
                    var first = Box(120, 30);
                    var middle = Box(80, 30);
                    middle.Visibility = Visibility.Collapsed;
                    var last = Box(150, 36);
                    var panel = new SplitRowPanel();
                    panel.Children.Add(first);
                    panel.Children.Add(middle);
                    panel.Children.Add(last);
                    panel.Measure(new Size(width, double.PositiveInfinity));
                    panel.Arrange(new Rect(new Point(0, 0), new Size(width, panel.DesiredSize.Height)));

                    var a = Bounds(first, panel);
                    var b = Bounds(last, panel);
                    Assert.False(a.IntersectsWith(b) && Rect.Intersect(a, b) is { Width: > 0.5, Height: > 0.5 }, $"at {width}: {a} and {b} overlap");
                    Assert.True(b.Right <= width + 0.5, $"at {width}: the last part leaves the panel ({b})");
                    if (width >= 120 + 4 + 150) Assert.True(b.Top < a.Bottom && a.Top < b.Bottom, $"at {width}: they fit, yet are not on one row ({a}, {b})");
                    else Assert.True(b.Top >= a.Bottom, $"at {width}: the last part is not under the first ({a}, {b})");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.True(failure is null, failure?.ToString());
    }

    private static Border Box(double width, double height) => new() { Width = width, Height = height };

    private static Rect Bounds(FrameworkElement of, Visual root) => of.TransformToAncestor(root).TransformBounds(new Rect(of.RenderSize));
}

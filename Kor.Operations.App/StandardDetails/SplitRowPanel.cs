#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// A row of three: the first child at the left, the last at the right, and the middle one between them. When the three do not fit,
/// the middle one takes a second row under them, so none is ever covered or cut (16 Dec: at the smallest window the Thumbnails
/// button was behind Open list as PDF, and the hint beside Approve left no room for the drawing). The first and the last keep
/// their own height. With <see cref="MiddleWraps"/> the middle is text: it goes where the whole takes the least height.
/// </summary>
internal sealed class SplitRowPanel : Panel
{
    private const double Beside = 12, Least = 4, AfterText = 16, LeastText = 120, Below = 8;

    private bool _twoRows;

    public bool MiddleWraps { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
        InternalChildren[0].Measure(endless);
        InternalChildren[2].Measure(endless);
        var (left, _, right) = Parts();
        var first = Math.Max(left.Height, right.Height);
        var middle = InternalChildren[1];
        if (MiddleWraps)
        {
            var room = availableSize.Width - MiddleLeft(left) - (right.Width > 0 ? AfterText + right.Width : 0);
            middle.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            var under = first + Below + middle.DesiredSize.Height;
            _twoRows = room < LeastText;
            if (!_twoRows)
            {
                middle.Measure(new Size(room, double.PositiveInfinity));
                _twoRows = middle.DesiredSize.Height > under;
                if (_twoRows) middle.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            }
        }
        else
        {
            middle.Measure(endless);
            _twoRows = middle.DesiredSize.Width > 0 && MiddleLeft(left) + middle.DesiredSize.Width + Least + right.Width > availableSize.Width;
        }

        var size = middle.DesiredSize;
        return _twoRows
            ? new Size(Math.Min(availableSize.Width, Math.Max(left.Width + Least + right.Width, size.Width)), first + Below + size.Height)
            : new Size(Math.Min(availableSize.Width, MiddleLeft(left) + size.Width + Least + right.Width), Math.Max(first, size.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (left, middle, right) = Parts();
        var first = _twoRows ? Math.Max(left.Height, right.Height) : finalSize.Height;
        InternalChildren[0].Arrange(new Rect(0, (first - left.Height) / 2, left.Width, left.Height));
        InternalChildren[1].Arrange(_twoRows
            ? new Rect(0, first + Below, middle.Width, middle.Height)
            : new Rect(MiddleLeft(left), (first - middle.Height) / 2, middle.Width, middle.Height));
        InternalChildren[2].Arrange(new Rect(Math.Max(0, finalSize.Width - right.Width), (first - right.Height) / 2, right.Width, right.Height));
        return finalSize;
    }

    private static double MiddleLeft(Size left) => left.Width > 0 ? left.Width + Beside : 0;

    private (Size Left, Size Middle, Size Right) Parts()
        => (InternalChildren[0].DesiredSize, InternalChildren[1].DesiredSize, InternalChildren[2].DesiredSize);
}

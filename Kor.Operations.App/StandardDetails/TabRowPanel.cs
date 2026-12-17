#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The row over the list: the tabs at the left, the last child at the right, and what is between them beside the tabs. When the
/// three do not fit, the middle one takes a second row, so none is ever covered or cut (16 Dec: at the smallest window the
/// Thumbnails button was behind Open list as PDF).
/// </summary>
internal sealed class TabRowPanel : Panel
{
    private const double Beside = 12, Least = 4, Below = 8;

    private bool _twoRows;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var (tabs, middle, last) = Parts();
        var oneRow = tabs.Width + (middle.Width > 0 ? Beside + middle.Width : 0) + Least + last.Width;
        _twoRows = middle.Width > 0 && oneRow > availableSize.Width;
        var first = Math.Max(tabs.Height, last.Height);
        return _twoRows
            ? new Size(Math.Min(availableSize.Width, Math.Max(tabs.Width + Least + last.Width, middle.Width)), first + Below + middle.Height)
            : new Size(Math.Min(availableSize.Width, oneRow), Math.Max(first, middle.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (tabs, middle, last) = Parts();
        var first = _twoRows ? Math.Max(tabs.Height, last.Height) : finalSize.Height;
        InternalChildren[0].Arrange(new Rect(0, (first - tabs.Height) / 2, tabs.Width, tabs.Height));
        InternalChildren[1].Arrange(_twoRows
            ? new Rect(0, first + Below, middle.Width, middle.Height)
            : new Rect(tabs.Width + Beside, (first - middle.Height) / 2, middle.Width, middle.Height));
        InternalChildren[2].Arrange(new Rect(Math.Max(0, finalSize.Width - last.Width), (first - last.Height) / 2, last.Width, last.Height));
        return finalSize;
    }

    private (Size Tabs, Size Middle, Size Last) Parts()
        => (InternalChildren[0].DesiredSize, InternalChildren[1].DesiredSize, InternalChildren[2].DesiredSize);
}

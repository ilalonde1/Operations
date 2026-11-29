#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Kor.Operations.Shared;

/// <summary>
/// D16 (row 2451): the one walk up the visual tree from a click, for DataGrid double-click handlers
/// (a double-click on a header or the scrollbar is not a row open) and row-local buttons. It was
/// copied in WorkloadMeetingWindow, PmCapacityWindow, GlProfitLossView and MetricDetailWindow.
/// </summary>
public static class DataGridHitTest
{
    /// <summary>The nearest <typeparamref name="T"/> at or above <paramref name="from"/>, or null.</summary>
    public static T? Ancestor<T>(DependencyObject? from) where T : DependencyObject
    {
        var cur = from;
        while (cur != null && cur is not T)
            cur = VisualTreeHelper.GetParent(cur);
        return cur as T;
    }

    /// <summary>True when the click landed inside a DataGridRow.</summary>
    public static bool IsRowClick(MouseButtonEventArgs e) => Ancestor<DataGridRow>(e.OriginalSource as DependencyObject) != null;

    /// <summary>The DataGridCell the click landed in, or null.</summary>
    public static DataGridCell? ClickedCell(MouseButtonEventArgs e) => Ancestor<DataGridCell>(e.OriginalSource as DependencyObject);
}

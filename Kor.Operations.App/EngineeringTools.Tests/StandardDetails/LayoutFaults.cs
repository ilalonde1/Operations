using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>What a layout check allows on one screen of one window.</summary>
internal sealed class LayoutRules
{
    /// <summary>The fewest rows of height a shown list or grid must have (a row as tall as its first row, or 24 px when it has none).</summary>
    public int MinListRows { get; init; } = 8;

    /// <summary>Lists allowed fewer rows, by x:Name, each with its reason written where the rules are made.</summary>
    public IReadOnlyDictionary<string, int> FewerRowsAllowed { get; init; } = new Dictionary<string, int>();

    /// <summary>Text allowed to be cut (trimmed with "…"), by the x:Name of the TextBlock or of an element around it.</summary>
    public IReadOnlySet<string> CutAllowed { get; init; } = new HashSet<string>();

    /// <summary>Whether to check the rows of the lists at all (the main window's walk keeps its own rules for its one list).</summary>
    public bool CheckLists { get; init; } = true;

    /// <summary>Areas that are not lists but must keep a size to be any use (a drawing, a preview), by x:Name: the least width and height.</summary>
    public IReadOnlyDictionary<string, Size> MinSizes { get; init; } = new Dictionary<string, Size>();
}

/// <summary>
/// ONE layout check for the Standard Details windows (row 10472, office rule 11: the second instance of "a part is squeezed, cut or
/// covered and only a person looking finds it"). It walks the VISUAL tree of what is laid out now - template parts and hosted controls
/// (the shared Details browser) included - and names every fault it finds.
///
/// It checks: (1) every shown list or grid (DataGrid, ListBox) has at least <see cref="LayoutRules.MinListRows"/> rows of height, less
/// its column headers; (2) every shown TextBlock outside a list's rows is whole - one line no wider than its box, wrapped text no taller
/// than its box, and not cut by the room its panel gave it (a layout clip) - unless allowed; (3) no shown control (button, box, combo, check, radio, list, slider) overlaps another one that is not
/// inside it, lies outside the window, or lies outside an ancestor that clips (ClipToBounds); (4) a named area that is no list (the
/// sheet's picture) keeps the least size the rules give it.
///
/// It does NOT check: anything inside a scrolling area - a list's rows, a combo's drop-down, a scrolled panel (it scrolls, and rows trim by design); anything covered by a panel that
/// holds no control (a plain Border drawn over a list); a list hidden on purpose (not shown is not squeezed); colours, focus, or whether
/// the words are the right ones; a control whose box is whole but whose template draws outside it.
///
/// A same-class fault it would miss: a Border with only a TextBlock in it, drawn over the bottom rows of a list, hides those rows while
/// the list keeps its height and no control overlaps another.
/// </summary>
internal static class LayoutFaults
{
    internal static List<string> Of(FrameworkElement root, LayoutRules rules)
    {
        var faults = new List<string>();
        var shown = Walk(root).ToList();
        var bounds = new Rect(root.RenderSize);

        if (rules.CheckLists)
        {
            foreach (var list in shown.OfType<Selector>().Where(x => x is DataGrid or ListBox))
            {
                var name = NameOf(list);
                var need = rules.FewerRowsAllowed.TryGetValue(list.Name, out var fewer) ? fewer : rules.MinListRows;
                var (rows, rowHeight) = RowsOfHeight(list);
                if (rows + 0.05 < need) faults.Add($"{name} shows {rows:0.0} rows of height ({list.ActualHeight:0} px, a row {rowHeight:0} px); it needs {need}");
            }
        }

        foreach (var (areaName, least) in rules.MinSizes)
            if (root.FindName(areaName) is FrameworkElement area && area.IsVisible && (area.ActualWidth + 0.5 < least.Width || area.ActualHeight + 0.5 < least.Height))
                faults.Add(FormattableString.Invariant($"{areaName} is {area.ActualWidth:0} x {area.ActualHeight:0}; it needs {least.Width:0} x {least.Height:0}"));

        foreach (var text in shown.OfType<TextBlock>().Where(x => !string.IsNullOrEmpty(x.Text) && !InsideRows(x, root) && !Allowed(x, root, rules)))
        {
            // Cut by the room its panel gave it (a layout clip narrower or lower than the words).
            if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text) is { } layoutClip
                && (layoutClip.Bounds.Width + 1 < text.ActualWidth || layoutClip.Bounds.Height + 1 < text.ActualHeight))
            {
                faults.Add($"\"{Short(text.Text)}\" is cut by its room ({layoutClip.Bounds.Width:0} x {layoutClip.Bounds.Height:0} of {text.ActualWidth:0} x {text.ActualHeight:0}) in {NameOf(text)}");
                continue;
            }

            var probe = new TextBlock
            {
                Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, FontStyle = text.FontStyle,
                FontStretch = text.FontStretch, TextWrapping = text.TextWrapping, Padding = text.Padding, LineHeight = text.LineHeight,
            };
            if (text.TextWrapping == TextWrapping.NoWrap)
            {
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (probe.DesiredSize.Width > text.ActualWidth + 1) faults.Add($"\"{Short(text.Text)}\" is cut ({text.ActualWidth:0} of {probe.DesiredSize.Width:0} px) in {NameOf(text)}");
            }
            else
            {
                probe.Measure(new Size(Math.Max(1, text.ActualWidth), double.PositiveInfinity));
                if (probe.DesiredSize.Height > text.ActualHeight + 1) faults.Add($"\"{Short(text.Text)}\" is cut ({text.ActualHeight:0} of {probe.DesiredSize.Height:0} px high) in {NameOf(text)}");
            }
        }

        var controls = shown.Where(IsControl).Where(x => !InsideRows(x, root) && !Ancestors(x, root).Any(IsControl)).ToList();
        var boxes = controls.ToDictionary(x => x, x => x.TransformToAncestor(root).TransformBounds(new Rect(x.RenderSize)));
        foreach (var control in controls)
        {
            var box = boxes[control];
            if (!Inside(bounds, box)) faults.Add($"{NameOf(control)} is outside the window ({Describe(box)})");
            foreach (var clip in Ancestors(control, root).Where(a => a.ClipToBounds))
            {
                var clipBox = clip.TransformToAncestor(root).TransformBounds(new Rect(clip.RenderSize));
                if (!Inside(clipBox, box)) { faults.Add($"{NameOf(control)} is cut by {NameOf(clip)} ({Describe(box)} in {Describe(clipBox)})"); break; }
            }
        }

        for (var i = 0; i < controls.Count; i++)
            for (var j = i + 1; j < controls.Count; j++)
                if (Rect.Intersect(boxes[controls[i]], boxes[controls[j]]) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 })
                    faults.Add($"{NameOf(controls[i])} and {NameOf(controls[j])} overlap");

        return faults;
    }

    private static (double Rows, double RowHeight) RowsOfHeight(Selector list)
    {
        double header = 0, row = 24;
        if (list is DataGrid grid)
        {
            header = Find<DataGridColumnHeadersPresenter>(grid).FirstOrDefault()?.ActualHeight ?? 0;
            // The rows laid out now, on average (one title on two lines does not make the whole list a list of tall rows).
            var laid = Find<DataGridRow>(grid).Where(x => x.ActualHeight > 0).Select(x => x.ActualHeight).ToList();
            row = laid.Count > 0 ? laid.Average()
                : grid.RowStyle?.Setters.OfType<Setter>().FirstOrDefault(s => s.Property == FrameworkElement.MinHeightProperty)?.Value as double? ?? 24;
        }
        else if (Find<ListBoxItem>(list).Where(x => x.ActualHeight > 0).Select(x => x.ActualHeight).ToList() is { Count: > 0 } items) row = items.Average();

        return (Math.Max(0, list.ActualHeight - header) / Math.Max(1, row), row);
    }

    private static bool IsControl(FrameworkElement x) => x is ButtonBase or TextBox or ComboBox or DataGrid or ListBox or Slider;

    private static bool InsideRows(DependencyObject x, FrameworkElement root)
        => Ancestors(x, root).Any(a => a is DataGridRow or ListBoxItem or ComboBoxItem or DataGridColumnHeader or ScrollContentPresenter || a.TemplatedParent is ScrollBar);

    private static bool Allowed(FrameworkElement x, FrameworkElement root, LayoutRules rules)
        => rules.CutAllowed.Contains(x.Name) || Ancestors(x, root).Any(a => a.Name.Length > 0 && rules.CutAllowed.Contains(a.Name));

    private static IEnumerable<FrameworkElement> Walk(DependencyObject at)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            if (VisualTreeHelper.GetChild(at, i) is not FrameworkElement child || child.Visibility != Visibility.Visible || child.ActualWidth <= 0 || child.ActualHeight <= 0) continue;
            yield return child;
            foreach (var below in Walk(child)) yield return below;
        }
    }

    private static IEnumerable<FrameworkElement> Ancestors(DependencyObject x, FrameworkElement root)
    {
        for (var at = VisualTreeHelper.GetParent(x); at is not null && !ReferenceEquals(at, root); at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement element) yield return element;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var below in Find<T>(child)) yield return below;
        }
    }

    private static bool Inside(Rect outer, Rect inner)
        => inner.Left >= outer.Left - 0.5 && inner.Top >= outer.Top - 0.5 && inner.Right <= outer.Right + 0.5 && inner.Bottom <= outer.Bottom + 0.5;

    private static string Describe(Rect r) => FormattableString.Invariant($"{r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "…";

    /// <summary>The element's name, or its words, or its kind - with the nearest named ancestor, so a fault says where it is.</summary>
    private static string NameOf(FrameworkElement x)
    {
        var own = x.Name.Length > 0 ? x.Name : x is ContentControl { Content: string s } ? $"\"{s}\"" : x.GetType().Name;
        for (DependencyObject? at = VisualTreeHelper.GetParent(x); at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement { Name.Length: > 0 } named) return $"{own} (in {named.Name})";
        return own;
    }
}

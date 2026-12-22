using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Kor.Operations
{
    /// <summary>
    /// Shows a DataGrid column's tooltip on its heading. A column is not part of the window's tree, so WPF never hands
    /// <c>ToolTipService.ToolTip</c> set on it to anything drawn: 115 heading texts were written that nobody could see (row
    /// 10464, 22 Dec 2026). A heading with a tooltip of its own (from its style or set on it) keeps it, and so does an
    /// element inside a heading. A text wraps, since these run to three sentences. Registered once at startup for every
    /// DataGrid, as <see cref="GridColumnFloor"/> is. Does NOT work for a binding on a column: it has nothing to bind to.
    /// </summary>
    public static class GridHeadingTooltip
    {
        private static bool _registered;

        /// <summary>The tooltip this class put on a heading, so that it can tell its own from the heading's.</summary>
        private static readonly DependencyProperty CarriedProperty =
            DependencyProperty.RegisterAttached("Carried", typeof(object), typeof(GridHeadingTooltip));

        public static void Register()
        {
            if (_registered) return;
            _registered = true;
            // SizeChanged: a heading raises it on its first layout, when it has its column and style. MouseEnter: a grid that
            // draws only the columns in view gives a heading another column later.
            EventManager.RegisterClassHandler(typeof(DataGridColumnHeader), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Apply(s)));
            EventManager.RegisterClassHandler(typeof(DataGridColumnHeader), Mouse.MouseEnterEvent, new MouseEventHandler((s, _) => Apply(s)));
        }

        private static void Apply(object sender)
        {
            if (sender is not DataGridColumnHeader heading) return;
            var tip = heading.Column is { } column ? ToolTipService.GetToolTip(column) : null;
            var carried = heading.GetValue(CarriedProperty);
            if (carried is not null && ReferenceEquals(heading.ReadLocalValue(FrameworkElement.ToolTipProperty), carried))
            {
                if (ReferenceEquals(tip, carried) || (carried as ToolTip)?.Content is TextBlock shown && shown.Text.Equals(tip)) return;
                heading.ClearValue(FrameworkElement.ToolTipProperty);
                heading.ClearValue(CarriedProperty);
            }
            if (tip is null || heading.ToolTip is not null) return;
            if (tip is string text) tip = new ToolTip { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 } };
            heading.SetValue(CarriedProperty, tip);
            heading.ToolTip = tip;
        }
    }
}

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
            // Row 10571, item 13: every other tooltip that is a plain text wraps too (see WrapText). In every window of the app.
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => WrapText(s as ToolTip)));
        }

        /// <summary>The widest a wrapped tooltip text is drawn.</summary>
        internal const double WrapWidth = 460;

        /// <summary>Row 10707, F9: the tallest a tooltip text is drawn. The Net Income one was 824 px, more than a 768 px screen shows;
        /// a text that would be taller takes one of <see cref="WiderWidths"/> instead, whole.</summary>
        internal const double TallestText = 560;

        private static readonly double[] WiderWidths = { 640, 820, 1000 };

        private static readonly System.Collections.Generic.Dictionary<double, DataTemplate> Wrapped = new();

        /// <summary>The narrowest of the widths in which this text is no taller than <see cref="TallestText"/>; else the widest.</summary>
        internal static double WidthFor(string text)
        {
            if (Height(text, WrapWidth) <= TallestText) return WrapWidth;
            foreach (var width in WiderWidths)
                if (Height(text, width) <= TallestText) return width;
            return WiderWidths[^1];
        }

        private static double Height(string text, double width)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = width, FontFamily = SystemFonts.StatusFontFamily, FontSize = SystemFonts.StatusFontSize };
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return block.DesiredSize.Height;
        }

        /// <summary>
        /// Row 10571, item 13: a tooltip whose content is a plain text is drawn wrapped, as the heading texts are. WPF draws a text
        /// tooltip on one line however long it is, and the Financials texts run to several sentences, off the side of the screen.
        /// The content is left as it is (a binding keeps working); only how a text is drawn changes. A tooltip that already says
        /// how to draw its content (a template, a selector or a format) and one whose content is not a text are left alone.
        /// </summary>
        internal static void WrapText(ToolTip? tip)
        {
            if (tip is null) return;
            var ours = tip.ContentTemplate is { } drawn && Wrapped.ContainsValue(drawn);
            if (tip.Content is string text)
            {
                if ((tip.ContentTemplate is null || ours) && tip.ContentTemplateSelector is null && tip.ContentStringFormat is null)
                {
                    var width = WidthFor(text);
                    if (!Wrapped.TryGetValue(width, out var template)) Wrapped[width] = template = WrappedTemplate(width);
                    tip.ContentTemplate = template;
                }
            }
            else if (ours)
            {
                tip.ClearValue(ContentControl.ContentTemplateProperty);   // the same tooltip, now holding something that is not a text
            }
        }

        private static DataTemplate WrappedTemplate(double width)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            text.SetValue(FrameworkElement.MaxWidthProperty, width);
            var template = new DataTemplate { VisualTree = text };
            template.Seal();
            return template;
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
            if (tip is string text) tip = new ToolTip { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = WidthFor(text) } };
            heading.SetValue(CarriedProperty, tip);
            heading.ToolTip = tip;
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using ClosedXML.Excel;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Row 10464 (fin-r2f, Ian 21 Dec #157864): the one copy of what the Billed and the GL P&amp;L presenters show the same
    /// way: the grid's columns, the summary cards' text, the Ask-AI trend lines and the Excel workbook. Each presenter keeps
    /// only what is its own (its result type, its banners, the GL headers' info icons). The trend charts are
    /// <see cref="PnlCharts"/>. Proven unchanged by PnlPresenterDifferentialTests, except the one change Ian chose: the
    /// Billed net-trend bars at the GL screen's 0.55 opacity.
    /// </summary>
    internal static class PnlPresenterParts
    {
        internal static readonly IValueConverter SignToBrush = new SignToBrushConverter();
        internal static readonly IValueConverter LineIndent = new LineIndentConverter();

        /// <summary>The Hide-zeros row filter on the grid's table (both presenters, at bind and when the box is ticked).</summary>
        internal static string RowFilter(bool hideZeroRows) => hideZeroRows ? "IsAllZero = 0" : "";

        // ── what the numbers are: whole months, org, currency ───────────────────────────────────────────────────

        /// <summary>The report reads whole months: the first day of the From month to the last day of the To month.</summary>
        internal static (DateTime First, DateTime Last) WholeMonths(DateTime from, DateTime to)
            => (new DateTime(from.Year, from.Month, 1), new DateTime(to.Year, to.Month, 1).AddMonths(1).AddDays(-1));

        /// <summary>"Whole months Jan 2026 - Apr 2026." for a result's months (yyyymm); blank when it has none.
        /// B6 (row 10464, 21 Dec 2026): "Whole months" is said only of finished months. A range that reaches the month in
        /// progress reads "Months Oct 2026 - Dec 2026. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change."</summary>
        internal static string MonthsLabel(int[] periods, DateTime? today = null)
        {
            if (periods.Length == 0) return "";
            var note = UnfinishedMonthNote(periods, today);
            return $"{(note.Length == 0 ? "Whole months" : "Months")} {Month(periods[0])} - {Month(periods[^1])}.{(note.Length == 0 ? "" : " " + note)}";
        }

        /// <summary>B6: what to say of a range that is not all finished months, with the date the figures run to; blank when
        /// every month has ended. The one wording for the label beside the totals, the Excel workbook and the Ask-AI lines.</summary>
        internal static string UnfinishedMonthNote(int[] periods, DateTime? today = null)
        {
            return PnlMonths.UnfinishedNote(periods, today);   // one wording, shared with the /ask tools (item 5)
        }

        private static string Month(int period) => PrSummaryPeriod.Label(period.ToString(CultureInfo.InvariantCulture));

        /// <summary>B6: the workbook's filter row says so when the range is not all finished months (no cell when it is).</summary>
        internal static IEnumerable<(string, string)> UnfinishedMonthFilter(int[] periods, DateTime? today = null)
            => UnfinishedMonthNote(periods, today) is { Length: > 0 } note ? new[] { ("Not whole months", note) } : Array.Empty<(string, string)>();

        /// <summary>The GL statement a workbook was built from, in words: Deltek's name for the layout without its number
        /// ("1500 - Income Statement Grouped Expenses" → "Income Statement Grouped Expenses, as laid out in Deltek").</summary>
        internal static string StatementName(string? tableDisplay)
        {
            var name = System.Text.RegularExpressions.Regex.Replace(tableDisplay ?? "", @"^\s*\d+\s*-\s*", "").Trim();
            return name.Length == 0 ? "The income statement, as laid out in Deltek" : name + ", as laid out in Deltek";
        }

        /// <summary>The org a result was built with; no org is the three orgs together.</summary>
        internal static string OrgName(string? org) => string.IsNullOrWhiteSpace(org) ? "All (CAD, USA, BCC)" : org.Trim();

        /// <summary>The currency a result is in: one org in its own; all orgs in CAD, US dollars at each year's average rate
        /// (the rule, FxRates; row 10572). With the months of the result, the rate of each of its years is named, and for a
        /// provisional one the days it rests on and the last date.</summary>
        internal static string Currency(string? org, FxRates fx, int[]? periods = null)
            => string.IsNullOrWhiteSpace(org)
                ? (periods is { Length: > 0 }
                    ? "CAD (" + fx.RatesNote(periods[0] / 100, periods[^1] / 100).TrimEnd('.') + ")"
                    : "CAD (US dollars at each year's rate)")
                : OrgFx.IsUsaOrg(org) ? "USD" : "CAD";

        /// <summary>The org and currency in one phrase, for the labels and the drill captions.</summary>
        internal static string Basis(string? org, FxRates fx, int[]? periods = null)
            => "Org " + OrgName(org) + ", amounts in " + Currency(org, fx, periods);

        /// <summary>Third review 1-41: the same for the drill of one month, naming the rate of that month's year. The drill captions
        /// gave no months, so over all orgs they read "CAD (US dollars at each year's rate)" and named no rate.</summary>
        internal static string DrillBasis(string? org, FxRates fx, int period)
            => period > 0 ? Basis(org, fx, new[] { period }) : Basis(org, fx);

        /// <summary>
        /// Third review 1-37: the three trends as Ask is told them, in one sense whatever the sign setting: revenue positive, spend
        /// positive (a month of net credit is negative), net as it is. The posted result's revenue and expense trends are sizes for
        /// the bars, so a loss of revenue growing from -10 to -20 was sent as 10, 20, "direction: rising".
        /// </summary>
        internal static void AppendPostedTrends(StringBuilder sb, GlProfitLossService.BuildResult result)
        {
            var sign = result.FlipSign ? 1m : -1m;   // Deltek's own sign holds revenue negative and spend positive
            AppendTrendBlock(sb, "Net trend" + (result.FlipSign ? "" : " (in Deltek's own sign: a profit is negative)"), result.NetIncomeTrendValues, result.TrendLabels);
            // A result built before the signed series existed (a test) has only the sizes: they are named sizes, with no direction.
            if (result.RevenueTrendSigned.Length == 0 && result.RevenueTrendValues.Length > 0)
            {
                AppendTrendBlock(sb, "Revenue trend, sizes only (no sign)", result.RevenueTrendValues, result.TrendLabels, sayDirection: false);
                AppendTrendBlock(sb, "Expense trend, sizes only (no sign)", result.ExpenseTrendValues, result.TrendLabels, sayDirection: false);
                return;
            }
            AppendTrendBlock(sb, "Revenue trend (revenue positive)", result.RevenueTrendSigned.Select(v => sign * v).ToArray(), result.TrendLabels);
            AppendTrendBlock(sb, "Expense trend (spend positive; a negative month is a net credit)", result.ExpenseTrendSigned.Select(v => -sign * v).ToArray(), result.TrendLabels);
        }

        /// <summary>The two Ask-AI lines naming the filters the numbers were built with (not the pickers, which may have
        /// been edited since).</summary>
        internal static void AppendFilters(StringBuilder sb, int[] periods, string? org, FxRates fx)
        {
            // "all orgs" word for word: Ask's instructions ask the P&L tools for every org only when this line says so.
            sb.AppendLine($"Org filter: {(string.IsNullOrWhiteSpace(org) ? "all orgs (CAD, USA, BCC)" : org.Trim())}. Amounts in {Currency(org, fx, periods)}.");
            if (periods.Length == 0) return;
            var (first, last) = WholeMonths(new DateTime(periods[0] / 100, periods[0] % 100, 1), new DateTime(periods[^1] / 100, periods[^1] % 100, 1));
            var note = UnfinishedMonthNote(periods);
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Range: {first:yyyy-MM-dd} to {last:yyyy-MM-dd} ({(note.Length == 0 ? "whole months" : note)})."));
        }

        /// <summary>A month column as a reader sees it: "Jan-26". The column's own name, "Jan-26 (202601)", is the key the grid, the
        /// totals and the drills read it by, and does not change (row 10707, item 7).</summary>
        internal static string MonthHeading(string column) => System.Text.RegularExpressions.Regex.Replace(column, @" \(\d{6}\)$", "");

        // ── the grid ────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Binds a P&amp;L table to the grid: grouped by Section, sorted by SectionSort then LineSort, Hide zeros applied, a
        /// Line Item column, one column per period, then Current, Prior, MoM, MoM %, YTD, TTM and % Rev.
        /// <paramref name="header"/> makes each column's header from (text, the dictionary's tooltip key): the Billed screen
        /// shows the plain text, the GL screen adds the dictionary's info icon.
        /// </summary>
        internal static void BindGrid(DataGrid grid, DataTable table, IReadOnlyList<string> periodColumns, bool hideZeroRows, Func<string, string, object> header)
        {
            grid.Columns.Clear();
            grid.ItemsSource = null;

            table.DefaultView.RowFilter = RowFilter(hideZeroRows);

            var cvs = new CollectionViewSource { Source = table.DefaultView };
            cvs.GroupDescriptions.Clear();
            cvs.GroupDescriptions.Add(new PropertyGroupDescription("Section"));
            grid.ItemsSource = cvs.View;
            // Row 10464 (fin-r2f): the sort is set on the view AFTER the grid takes it. Set on the source before, it held
            // for the first load only: on every later load the DataGrid cleared it as it changed ItemsSource, and the rows
            // came in the table's order (PnlPresenterDifferentialTests.ASecondLoad_ShowsTheRowsInSectionAndLineOrder).
            var view = grid.Items;
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription("SectionSort", ListSortDirection.Ascending));
            view.SortDescriptions.Add(new SortDescription("LineSort", ListSortDirection.Ascending));

            grid.Columns.Add(MakeLineItemColumn(header("Line Item", "GlPnL_LineItem"), table.Columns.Contains(GlProfitLossService.TotalBucketColumn)));
            foreach (var p in periodColumns)
            {
                var column = MakeNumericTemplateColumn(header(MonthHeading(p), "GlPnL_PeriodColumn"), $"[{p}]", "{0:C0}", 128, NoFigure);   // B9: a month with no figure is a dash; 128: a month's amount and the info icon
                // Third review 1-16a: a posted figure its ledger rows do not explain is underlined and says why when pointed at.
                var tie = GlProfitLossService.TieColumn(p);
                if (table.Columns.Contains(tie) && column.CellTemplate.VisualTree is { } cell)
                {
                    cell.SetBinding(FrameworkElement.ToolTipProperty, new Binding($"[{tie}]") { Converter = TieMarked });
                    cell.SetBinding(TextBlock.TextDecorationsProperty, new Binding($"[{tie}]") { Converter = TieMarked });
                }
                grid.Columns.Add(column);
            }

            // Row 10574: with no complete month in the range there is no Current; it is a dash, as a month not begun is.
            grid.Columns.Add(MakeNumericTemplateColumn(header("Current", "GlPnL_Current"), "[Current]", "{0:C0}", 120, NoFigure));
            grid.Columns.Add(MakeNumericTemplateColumn(header("Prior", "GlPnL_Prior"), "[Prior]", "{0:C0}", 120));
            grid.Columns.Add(MakeNumericTemplateColumn(header("MoM", "GlPnL_MoM"), "[MoM]", "{0:C0}", 120));
            grid.Columns.Add(MakeNumericTemplateColumn(header("MoM %", "GlPnL_MoMPct"), "[MoMPct]", "{0:P1}", 90));
            grid.Columns.Add(MakeNumericTemplateColumn(header("YTD", "GlPnL_YTD"), "[YTD]", "{0:C0}", 120));
            grid.Columns.Add(MakeNumericTemplateColumn(header("TTM", "GlPnL_TTM"), "[TTM]", "{0:C0}", 120));
            grid.Columns.Add(MakeNumericTemplateColumn(header("% Rev", "GlPnL_PctOfRevenue"), "[PctOfRevenue]", "{0:P1}", 90));
        }

        /// <summary>Room for the longest account names (about 50 characters). These columns are made after the grid is on
        /// screen, when <see cref="GridColumnFloor"/> has already run, so each sets its own floor: without one the months
        /// squeezed the names to 20 px and their own headers were cut (row 10464). The grid scrolls sideways instead.</summary>
        internal const double LineItemMinWidth = 320;

        private static DataGridTemplateColumn MakeLineItemColumn(object header, bool namesTotals)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            // A name longer than the column wraps: "Net Income without the dividend from KOR's own US company (account 4500)" was cut.
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            // Row 10707, F7: the GL P&L's totals are shown by what they hold (GlProfitLossService.ShownLineItem); the row keeps its key.
            text.SetBinding(TextBlock.TextProperty, namesTotals ? new Binding { Converter = ShownLine } : new Binding("[LineItem]"));
            text.SetBinding(FrameworkElement.ToolTipProperty, namesTotals ? new Binding { Converter = ShownLine } : new Binding("[LineItem]"));
            text.SetBinding(TextBlock.MarginProperty, new Binding("[RowKind]") { Converter = LineIndent });

            return new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new DataTemplate { VisualTree = text },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = LineItemMinWidth
            };
        }

        /// <summary>B9 (row 10464): what a month cell with no figure shows, on screen and in the workbook (a month that has not begun).</summary>
        internal const string NoFigure = "—";

        /// <summary>Row 10571, item 9: said in a P&amp;L workbook whose TTM column holds nothing, in the dictionary's words for the rule.</summary>
        internal const string TtmBlankNote = "The TTM column is blank: TTM is the 12 months ending at Current, and the range chosen holds fewer than 12 months up to it.";

        private static DataGridTemplateColumn MakeNumericTemplateColumn(object header, string bindingPath, string format, double width, string? nullText = null)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            text.SetValue(TextBlock.MarginProperty, new Thickness(0, 0, 6, 0));
            var value = format == "{0:P1}" ? new Binding(bindingPath) { Converter = PercentText.OneDecimal } : new Binding(bindingPath) { StringFormat = format };
            if (nullText != null) value.TargetNullValue = nullText;
            text.SetBinding(TextBlock.TextProperty, value);
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(bindingPath) { Converter = SignToBrush });

            return new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new DataTemplate { VisualTree = text },
                Width = width,
                MinWidth = width
            };
        }

        // ── the summary cards and the Ask-AI text ───────────────────────────────────────────────────────────────

        /// <summary>
        /// The four summary cards from the range's Revenue, Expenses and Net, signed (D82, Codex 20 Dec: Math.Abs showed a
        /// net -100 revenue month as +100). Margin is net / revenue, by <see cref="GlProfitLossService.ShareOfRevenue"/>.
        /// <paramref name="negateExpenses"/>: the GL table's Net Income is income rows + expense rows, so its card shows
        /// -(Total Expenses) and Revenue - Expenses = Net under either sign setting; the Billed Total Expenses is already
        /// the spend (Net = Revenue + Other Income - Expenses), shown as it is.
        /// </summary>
        /// <param name="revenueIsPositive">False for a GL result shown in Deltek's own sign (the "Show revenue as positive" box not ticked).</param>
        internal static (string Revenue, string Expenses, string Net, string Margin) SummaryCards(decimal revenue, decimal expenses, decimal net, bool negateExpenses, bool revenueIsPositive = true)
        {
            var margin = GlProfitLossService.ShareOfRevenue(net, revenue, revenueIsPositive);
            return (
                revenue.ToString("C0", CultureInfo.CurrentCulture),
                (negateExpenses ? -expenses : expenses).ToString("C0", CultureInfo.CurrentCulture),
                net.ToString("C0", CultureInfo.CurrentCulture),
                margin.HasValue ? PercentText.Of(margin.Value, "P1") : "");
        }

        /// <summary>One trend series for the Ask-AI context (Batch 67): the values the sparklines show, and its direction.</summary>
        internal static void AppendTrendBlock(StringBuilder sb, string label, IReadOnlyList<decimal>? values, IReadOnlyList<string>? periodLabels, bool sayDirection = true)
        {
            if (values == null || values.Count < 2) return;
            sb.Append(label);
            sb.Append(" (oldest → newest): ");
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                if (periodLabels != null && i < periodLabels.Count && !string.IsNullOrWhiteSpace(periodLabels[i]))
                {
                    sb.Append(periodLabels[i]);
                    sb.Append('=');
                }
                sb.Append(values[i].ToString("0", CultureInfo.InvariantCulture));
            }

            var first = values[0];
            var last = values[values.Count - 1];
            if (sayDirection && Math.Abs(first) > 1e-9m)
            {
                var deltaPct = (double)((last - first) / Math.Abs(first)) * 100.0;
                var direction = deltaPct > 2.0 ? "rising"
                    : deltaPct < -2.0 ? "falling"
                    : "flat";
                sb.Append(" (Δ ");
                if (deltaPct >= 0) sb.Append('+');
                sb.Append(deltaPct.ToString("0.#", CultureInfo.InvariantCulture));
                sb.Append("% start→end; direction: ");
                sb.Append(direction);
                sb.Append(')');
            }
            sb.AppendLine();
        }

        // ── the Excel workbook ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Third review D79a: a workbook made ready from the result on screen at the moment Export was clicked: its rows are already
        /// read, so a refresh that starts while the file name is asked for, or while another file is written, cannot change or
        /// empty it. In Both the two are made ready together, before the first dialog.
        /// </summary>
        internal sealed record PreparedExport(string DialogTitle, string FileName, Action<string> Write);

        /// <summary>Asks where to save; null when the dialog is cancelled. The presenters call it through a property a test replaces.</summary>
        internal static string? AskWhereToSave(PreparedExport export, Window? owner)
        {
            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Title = export.DialogTitle,
                Filter = "Excel Workbook|*.xlsx",
                FileName = export.FileName,
                AddExtension = true,
                OverwritePrompt = true
            };
            return (owner != null ? sfd.ShowDialog(owner) : sfd.ShowDialog()) == true ? sfd.FileName : null;
        }

        /// <summary>The export's message box. The presenters call it through a property a test replaces.</summary>
        internal static void ShowExportMessage(Window? owner, string text, MessageBoxImage image)
        {
            if (owner != null) MessageBox.Show(owner, text, "Financials — Export To Excel", MessageBoxButton.OK, image);
            else MessageBox.Show(text, "Financials — Export To Excel", MessageBoxButton.OK, image);
        }

        /// <summary>Asks for the path and writes a prepared workbook, off the UI thread, saying how it ended.</summary>
        internal static async System.Threading.Tasks.Task SaveAsync(PreparedExport export, Window? owner,
            Func<PreparedExport, Window?, string?> pickPath, Action<Window?, string, MessageBoxImage> say, Action<bool> exporting)
        {
            var path = pickPath(export, owner);
            if (path == null) return;
            exporting(true);
            try
            {
                await System.Threading.Tasks.Task.Run(() => export.Write(path)).ConfigureAwait(true);
                say(owner, "Export completed.", MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                say(owner, $"Export failed:\n{ex.Message}", MessageBoxImage.Error);
            }
            finally
            {
                exporting(false);
            }
        }

        /// <summary>Makes a workbook range a table whose headings can be read: white on slate, both set on the cells. (22 Dec 2026: the
        /// table style writes its headings in white, and the P&amp;L's cells had a pale grey fill of their own, so nothing was to be seen.)
        /// Both P&amp;L workbooks and the Overview's utilization workbook use it.</summary>
        internal static void MakeTable(IXLRange range)
        {
            range.CreateTable().Theme = XLTableTheme.TableStyleLight9;
            var headings = range.FirstRow().Style;
            headings.Font.Bold = true;
            headings.Font.FontColor = XLColor.White;
            headings.Fill.BackgroundColor = XLColor.FromHtml("#3F5364");
        }

        /// <summary>How many lines a text takes in a column this many characters wide, broken at its spaces.</summary>
        private static int WrappedLines(string text, double columnWidth)
        {
            var room = Math.Max(1, (int)columnWidth - 1);
            var (lines, used) = (1, 0);
            foreach (var word in text.Split(' '))
            {
                if (used > 0 && used + 1 + word.Length > room) { lines++; used = 0; }
                used += word.Length + (used > 0 ? 1 : 0);
            }
            return lines;
        }

        internal sealed class ExportSnapshot
        {
            public string[] PeriodHeaders { get; init; } = Array.Empty<string>();
            public ExportRow[] Rows { get; init; } = Array.Empty<ExportRow>();
        }

        internal sealed class ExportRow
        {
            public string Section { get; init; } = "";
            public string LineItem { get; init; } = "";
            public string RowKind { get; init; } = "";
            public decimal[] PeriodValues { get; init; } = Array.Empty<decimal>();
            /// <summary>B9: true where the month has no figure (it has not begun); the workbook shows a dash there.</summary>
            public bool[] PeriodBlank { get; init; } = Array.Empty<bool>();
            /// <summary>Third review 1-16a: true where the month's posted figure is not explained by its ledger rows; the workbook underlines the cell.</summary>
            public bool[] PeriodNotExplained { get; init; } = Array.Empty<bool>();
            /// <summary>Null when the range holds no complete month (row 10574); the workbook shows a dash there, as the grid does.</summary>
            public decimal? Current { get; init; } = 0m;
            public decimal? Prior { get; init; }
            public decimal? MoM { get; init; }
            public decimal? MoMPct { get; init; }
            public decimal? YTD { get; init; }
            public decimal? TTM { get; init; }
            public decimal? PctOfRevenue { get; init; }
        }

        /// <summary>The rows the workbook writes, read from the grid's table now (on the UI thread), Hide zeros as it is now.</summary>
        internal static ExportSnapshot BuildExportSnapshot(DataTable table, string[] periodHeaders, bool hideZeros)
        {
            var rows = new List<ExportRow>(Math.Max(32, table.Rows.Count));
            foreach (DataRow r in table.Rows)
            {
                if (hideZeros && r.Table.Columns.Contains("IsAllZero") && r["IsAllZero"] is bool b && b)
                    continue;

                var periodValues = new decimal[periodHeaders.Length];
                for (var i = 0; i < periodHeaders.Length; i++)
                    periodValues[i] = r[periodHeaders[i]] is decimal d ? d : 0m;

                rows.Add(new ExportRow
                {
                    Section = Convert.ToString(r["Section"], CultureInfo.InvariantCulture) ?? "",
                    LineItem = GlProfitLossService.ShownLineItem(r),
                    RowKind = Convert.ToString(r["RowKind"], CultureInfo.InvariantCulture) ?? "",
                    PeriodValues = periodValues,
                    PeriodBlank = periodHeaders.Select(h => r[h] is not decimal).ToArray(),
                    PeriodNotExplained = periodHeaders.Select(h => table.Columns.Contains(GlProfitLossService.TieColumn(h)) && r[GlProfitLossService.TieColumn(h)] is string { Length: > 0 }).ToArray(),
                    Current = r["Current"] is decimal cur ? cur : (decimal?)null,
                    Prior = r["Prior"] is decimal prior ? prior : (decimal?)null,
                    MoM = r["MoM"] is decimal mom ? mom : (decimal?)null,
                    MoMPct = r["MoMPct"] is decimal mp ? mp : (decimal?)null,
                    YTD = r["YTD"] is decimal ytd ? ytd : (decimal?)null,
                    TTM = r["TTM"] is decimal ttm ? ttm : (decimal?)null,
                    PctOfRevenue = r["PctOfRevenue"] is decimal pr ? pr : (decimal?)null
                });
            }

            return new ExportSnapshot { PeriodHeaders = periodHeaders.Select(MonthHeading).ToArray(), Rows = rows.ToArray() };
        }

        /// <summary>
        /// Writes the P&amp;L workbook: sheet "P&amp;L (<paramref name="basis"/>)", its title, one row of the filters the result
        /// was built with (label, value, label, value ...), then the table. Billed: From, To, Org, Currency; GL: Statement, From, To,
        /// Org, Signs, Currency.
        /// </summary>
        /// <param name="resultNotes">Third review D81, 1-36, 1-16a: the result's own notes (an account on two lines, an org outside the
        /// three, the figures their ledger rows do not explain), written first under the table.</param>
        internal static void ExportToExcel(string path, ExportSnapshot snap, string basis, IReadOnlyList<(string Label, string Value)> filters, IReadOnlyList<string>? resultNotes = null)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add($"P&L ({basis})");

            var row = 1;
            ws.Cell(row, 1).Value = $"Profit & Loss ({basis})";
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 16;
            row++;

            var filterRow = row;
            for (var f = 0; f < filters.Count; f++)
            {
                ws.Cell(row, (2 * f) + 1).Value = filters[f].Label;
                ws.Cell(row, (2 * f) + 2).Value = filters[f].Value;
            }
            row += 2;
            // The notes: P10 (round 2), the bad debt note the screen has; row 10652, the assumptions not yet confirmed by accounting that
            // this P&L's totals rest on; row 10571, item 9, why a TTM column with nothing in it is empty. Row 10707, item 6: they stood here,
            // in the frozen rows, 16 to 21 ordinary rows high. They are under the table now, and one line here says so.
            var notes = new List<string> { FinancialCaveats.BadDebtNote, FinancialCaveats.PnlAssumptionsNote(posted: !string.Equals(basis, "Billed", StringComparison.OrdinalIgnoreCase)) };
            var ttmBlank = snap.Rows.Length > 0 && snap.Rows.All(r => r.TTM is null);
            if (ttmBlank) notes.Add(TtmBlankNote);
            if (resultNotes is { Count: > 0 }) notes.InsertRange(0, resultNotes);
            ws.Cell(row, 1).Value = FinancialCaveats.PnlNotesPointer(ttmBlank);
            ws.Cell(row, 1).Style.Font.Italic = true;
            row++;

            var headers = new List<string> { "Section", "Line Item" };
            headers.AddRange(snap.PeriodHeaders);
            headers.AddRange(new[] { "Current", "Prior", "MoM", "MoM %", "YTD", "TTM", "% Rev" });

            for (var c = 0; c < headers.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
            }

            ws.SheetView.FreezeRows(row);

            var dataStart = row + 1;
            row = dataStart;
            foreach (var r in snap.Rows)
            {
                ws.Cell(row, 1).Value = r.Section;
                ws.Cell(row, 2).Value = r.LineItem;

                var colIndex = 3;
                for (var i = 0; i < r.PeriodValues.Length; i++)
                {
                    if (i < r.PeriodNotExplained.Length && r.PeriodNotExplained[i]) ws.Cell(row, colIndex).Style.Font.Underline = XLFontUnderlineValues.Single;
                    if (i < r.PeriodBlank.Length && r.PeriodBlank[i]) ws.Cell(row, colIndex++).Value = NoFigure;
                    else ws.Cell(row, colIndex++).Value = r.PeriodValues[i];
                }

                if (r.Current is { } current) ws.Cell(row, colIndex++).Value = current;
                else ws.Cell(row, colIndex++).Value = NoFigure;
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.Prior);
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.MoM);
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.MoMPct);
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.YTD);
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.TTM);
                BilledFinancialsPresenter.SetNullable(ws.Cell(row, colIndex++), r.PctOfRevenue);

                if (string.Equals(r.RowKind, "GrandTotal", StringComparison.OrdinalIgnoreCase))
                {
                    ws.Range(row, 1, row, headers.Count).Style.Font.Bold = true;
                    ws.Range(row, 1, row, headers.Count).Style.Fill.BackgroundColor = XLColor.FromHtml("#E5E7EB");
                }
                else if (string.Equals(r.RowKind, "SectionTotal", StringComparison.OrdinalIgnoreCase))
                {
                    ws.Range(row, 1, row, headers.Count).Style.Font.Bold = true;
                    ws.Range(row, 1, row, headers.Count).Style.Fill.BackgroundColor = XLColor.FromHtml("#F9FAFB");
                }

                row++;
            }

            var lastRow = row - 1;
            if (lastRow >= dataStart)
            {
                var firstMoneyCol = 3;
                var lastMoneyCol = 2 + snap.PeriodHeaders.Length + 3;
                for (var c = firstMoneyCol; c <= lastMoneyCol; c++)
                    ws.Column(c).Style.NumberFormat.Format = "$#,##0;-$#,##0;0";

                var momPctCol = 2 + snap.PeriodHeaders.Length + 4;
                ws.Column(momPctCol).Style.NumberFormat.Format = "0.0%";

                var ytdCol = 2 + snap.PeriodHeaders.Length + 5;
                var ttmCol = 2 + snap.PeriodHeaders.Length + 6;
                ws.Column(ytdCol).Style.NumberFormat.Format = "$#,##0;-$#,##0;0";
                ws.Column(ttmCol).Style.NumberFormat.Format = "$#,##0;-$#,##0;0";

                var pctRevCol = 2 + snap.PeriodHeaders.Length + 7;
                ws.Column(pctRevCol).Style.NumberFormat.Format = "0.0%";

                // V3 (second code review): from the headings down; the title and the note above them do not set a column's width.
                ws.Columns(1, 2).AdjustToContents(dataStart - 1, lastRow);
                // Room for a heading and its filter button.
                for (var c = 1; c <= headers.Count; c++) ws.Column(c).Width = Math.Max(c < 3 ? ws.Column(c).Width : 14, headers[c - 1].Length + 4);

                MakeTable(ws.Range(dataStart - 1, 1, lastRow, headers.Count));
            }

            // The filters stand side by side, so a long one ("1500 - Income Statement Grouped Expenses") was cut by the next: each
            // wraps in its own column and the row is as high as the longest. The last has nothing on its right and runs on.
            var texts = Enumerable.Range(1, Math.Max(0, (2 * filters.Count) - 1)).Select(c => ws.Cell(filterRow, c)).ToList();
            foreach (var cell in texts) cell.Style.Alignment.WrapText = true;
            ws.Row(filterRow).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Row(filterRow).Height = 15 * texts.Select(c => WrappedLines(c.GetString(), c.WorksheetColumn().Width)).DefaultIfEmpty(1).Max();

            // V3: each note runs over the table's columns, wrapped. Excel does not fit a merged row by itself, so its height is
            // set here, with a line to spare for where the words break. One empty row keeps the notes out of the table.
            var noteWidth = Enumerable.Range(1, headers.Count).Sum(c => ws.Column(c).Width);
            row = lastRow + 2;
            foreach (var text in notes)
            {
                ws.Cell(row, 1).Value = text;
                var note = ws.Range(row, 1, row, headers.Count).Merge();
                note.Style.Font.Italic = true;
                note.Style.Alignment.WrapText = true;
                note.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                ws.Row(row).Height = 15 * (text.Split('\n').Sum(line => WrappedLines(line, noteWidth)) + 1);
                row++;
            }

            wb.SaveAs(path);
        }

        // ── brushes and converters ──────────────────────────────────────────────────────────────────────────────

        internal static Brush FrozenBrush(string hex, double opacity = 1.0)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
            brush.Freeze();
            return brush;
        }

        private sealed class SignToBrushConverter : IValueConverter
        {
            private static readonly Brush Pos = FrozenBrush("#166534");
            private static readonly Brush Neg = FrozenBrush("#B91C1C");
            private static readonly Brush Zero = FrozenBrush("#6B7280");

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                if (value == null || value == DBNull.Value)
                    return Zero;
                try
                {
                    var decimalValue = System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    if (decimalValue > 0m) return Pos;
                    if (decimalValue < 0m) return Neg;
                    return Zero;
                }
                catch
                {
                    return Zero;
                }
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }

        /// <summary>1-16a: a cell with a tie mark (a non-empty text) is underlined; the weight stays the row's own, so a total keeps its bold.</summary>
        internal static readonly IValueConverter TieMarked = new TieMarkedConverter();

        private sealed class TieMarkedConverter : IValueConverter
        {
            public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                var marked = value is string { Length: > 0 };
                if (targetType == typeof(TextDecorationCollection)) return marked ? TextDecorations.Underline : null;
                return marked ? value : null;   // the tooltip: none on a cell with no mark (a DBNull would show an empty one)
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }

        private static readonly IValueConverter ShownLine = new ShownLineConverter();

        private sealed class ShownLineConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
                => value is DataRowView row ? GlProfitLossService.ShownLineItem(row.Row) : "";

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }

        private sealed class LineIndentConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                var kind = value?.ToString() ?? "";
                return new Thickness(string.Equals(kind, "Detail", StringComparison.OrdinalIgnoreCase) ? 14.0 : 0.0, 0, 8, 0);
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }
    }

    /// <summary>
    /// Row 10464 (fin-r2f): the P&amp;L screen's three trend charts (net trend: a sparkline over signed bars; revenue and
    /// expense: stacked bars; a label row under each), drawn the same way for the Billed and the GL result. Holds the last
    /// series shown so a resize can redraw them.
    /// </summary>
    internal sealed class PnlCharts
    {
        /// <summary>Ian 21 Dec (#157864): the net-trend bars at the GL screen's 0.55 on both screens (Billed drew them at 1.0).</summary>
        internal const double NetTrendBarOpacity = 0.55;

        private readonly Canvas _netTrendCanvas;
        private readonly Polyline _netTrendLine;
        private readonly Canvas _revExpCanvas;
        private readonly UniformGrid _netTrendLabelGrid;
        private readonly UniformGrid _revExpLabelGrid;

        private decimal[] _net = Array.Empty<decimal>();
        private decimal[] _revenue = Array.Empty<decimal>();
        private decimal[] _expense = Array.Empty<decimal>();
        private string[] _labels = Array.Empty<string>();

        public PnlCharts(Canvas netTrendCanvas, Polyline netTrendLine, Canvas revExpCanvas, UniformGrid netTrendLabelGrid, UniformGrid revExpLabelGrid)
        {
            _netTrendCanvas = netTrendCanvas ?? throw new ArgumentNullException(nameof(netTrendCanvas));
            _netTrendLine = netTrendLine ?? throw new ArgumentNullException(nameof(netTrendLine));
            _revExpCanvas = revExpCanvas ?? throw new ArgumentNullException(nameof(revExpCanvas));
            _netTrendLabelGrid = netTrendLabelGrid ?? throw new ArgumentNullException(nameof(netTrendLabelGrid));
            _revExpLabelGrid = revExpLabelGrid ?? throw new ArgumentNullException(nameof(revExpLabelGrid));
        }

        /// <summary>Shows a result's trend series (null is an empty series) and draws them.</summary>
        public void Show(decimal[]? net, decimal[]? revenue, decimal[]? expense, string[]? labels)
        {
            _net = net ?? Array.Empty<decimal>();
            _revenue = revenue ?? Array.Empty<decimal>();
            _expense = expense ?? Array.Empty<decimal>();
            _labels = labels ?? Array.Empty<string>();
            Render();
        }

        /// <summary>Draws the last series shown again (the view calls this when a canvas is resized).</summary>
        public void Render()
        {
            _netTrendLine.Points = BuildNetLinePoints(_netTrendCanvas, _net);
            RenderBarsBehindLine(_netTrendCanvas, _netTrendLine, _net, pos: "#93C5FD", neg: "#FCA5A5");
            RenderRevExpTrend(_revExpCanvas, _revenue, _expense);
            RenderLabelGrid(_netTrendLabelGrid, _labels);
            RenderLabelGrid(_revExpLabelGrid, _labels);
        }

        /// <summary>The net-trend chart's one scale, for the bars and the line over them: the bar width and gap, the zero
        /// line, and the height of one dollar (0 when every value is 0).</summary>
        private static (double BarWidth, double Gap, double ZeroY, double PerDollar) NetScale(Canvas canvas, decimal[] values)
        {
            var w = canvas.ActualWidth;
            if (w <= 10) w = 240;
            var h = canvas.Height;
            if (h <= 10) h = 44;
            var maxAbs = (double)Math.Max(Math.Abs(values.Min()), Math.Abs(values.Max()));
            var gap = 2.0;
            return (Math.Max(1.0, (w - (gap * (values.Length - 1))) / values.Length), gap, h / 2.0, maxAbs <= 0.000001 ? 0.0 : h * 0.45 / maxAbs);
        }

        /// <summary>The net line, through the end of each month's bar. It used to run on its own scale (lowest month at the
        /// bottom), so 100 then 110 started at the bottom although both were gains.</summary>
        private static PointCollection BuildNetLinePoints(Canvas canvas, decimal[] values)
        {
            if (values == null || values.Length == 0)
                return new PointCollection();

            var (barW, gap, zeroY, perDollar) = NetScale(canvas, values);
            return new PointCollection(values.Select((v, i) => new Point((i * (barW + gap)) + (barW / 2.0), zeroY - ((double)v * perDollar))));
        }

        private static void RenderBarsBehindLine(Canvas canvas, Polyline line, decimal[] values, string pos, string neg)
        {
            // Ian 21 Dec (row 10464): the old bars go first, so an empty series (a clear) leaves none drawn.
            for (var i = canvas.Children.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(canvas.Children[i], line))
                    canvas.Children.RemoveAt(i);
            }

            if (values == null || values.Length == 0)
                return;

            var (barW, gap, zeroY, perDollar) = NetScale(canvas, values);
            if (perDollar == 0.0)
                return;

            var posBrush = PnlPresenterParts.FrozenBrush(pos, NetTrendBarOpacity);
            var negBrush = PnlPresenterParts.FrozenBrush(neg, NetTrendBarOpacity);

            for (var i = 0; i < values.Length; i++)
            {
                var value = (double)values[i];
                var height = Math.Abs(value) * perDollar;
                var rect = new Rectangle
                {
                    Width = barW,
                    Height = Math.Max(1.0, height),
                    RadiusX = 1,
                    RadiusY = 1,
                    Fill = value >= 0 ? posBrush : negBrush
                };
                Canvas.SetLeft(rect, i * (barW + gap));
                Canvas.SetTop(rect, value >= 0 ? zeroY - height : zeroY);
                Panel.SetZIndex(rect, 0);
                canvas.Children.Add(rect);
            }
        }

        private static void RenderRevExpTrend(Canvas canvas, decimal[] revenue, decimal[] expense)
        {
            // Ian 21 Dec (row 10464): the old bars go first, so an empty series (a clear) leaves none drawn.
            canvas.Children.Clear();
            if (revenue == null || expense == null)
                return;

            var n = Math.Min(revenue.Length, expense.Length);
            if (n <= 0)
                return;

            var w = canvas.ActualWidth;
            if (w <= 10) w = 320;
            var h = canvas.Height;
            if (h <= 10) h = 56;

            var revAbs = revenue.Take(n).Select(v => (double)Math.Abs(v)).ToArray();
            var expAbs = expense.Take(n).Select(v => (double)Math.Abs(v)).ToArray();
            var max = 0d;
            for (var i = 0; i < n; i++)
                max = Math.Max(max, revAbs[i] + expAbs[i]);
            if (max <= 0.000001)
                return;

            var gap = 2.0;
            var barW = Math.Max(2.0, (w - (gap * (n - 1))) / n);
            var padTop = 2.0;
            var innerH = Math.Max(1.0, h - (padTop * 2));
            var revBrush = PnlPresenterParts.FrozenBrush("#22C55E");
            var expBrush = PnlPresenterParts.FrozenBrush("#F97316");

            for (var i = 0; i < n; i++)
            {
                var x = i * (barW + gap);
                var expH = (expAbs[i] / max) * innerH;
                var revH = (revAbs[i] / max) * innerH;

                var expRect = new Rectangle { Width = barW, Height = Math.Max(1.0, expH), RadiusX = 2, RadiusY = 2, Fill = expBrush, Opacity = 0.70 };
                Canvas.SetLeft(expRect, x);
                Canvas.SetTop(expRect, padTop + (innerH - expH));
                canvas.Children.Add(expRect);

                var revRect = new Rectangle { Width = barW, Height = Math.Max(1.0, revH), RadiusX = 2, RadiusY = 2, Fill = revBrush, Opacity = 0.75 };
                Canvas.SetLeft(revRect, x);
                Canvas.SetTop(revRect, padTop + (innerH - expH - revH));
                canvas.Children.Add(revRect);
            }
        }

        private static void RenderLabelGrid(UniformGrid grid, string[] labels)
        {
            grid.Children.Clear();
            if (labels == null || labels.Length == 0)
                return;

            grid.Columns = labels.Length;
            foreach (var label in labels)
            {
                grid.Children.Add(new TextBlock
                {
                    Text = label ?? "",
                    FontSize = 10,
                    Foreground = PnlPresenterParts.FrozenBrush("#6B7280"),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0)
                });
            }
        }
    }
}

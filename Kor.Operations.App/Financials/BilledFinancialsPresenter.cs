#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Core;
using Kor.Operations.Services;
using Microsoft.Win32;

namespace Kor.Operations.Financials
{
    internal sealed class BilledFinancialsPresenter
    {
        private static readonly SignToBrushConverter SignToBrush = new();
        private static readonly LineIndentConverter LineIndent = new();

        private readonly BilledFinancialsService _service;
        private readonly FinancialsOptions _financialsOptions;
        private readonly DataGrid _pnlGrid;
        private readonly Canvas _netTrendCanvas;
        private readonly Polyline _netTrendLine;
        private readonly Canvas _revExpCanvas;
        private readonly UniformGrid _netTrendLabelGrid;
        private readonly UniformGrid _revExpLabelGrid;

        private CancellationTokenSource? _cts;
        private BilledFinancialsResult? _lastResult;
        private decimal[] _lastNetTrend = Array.Empty<decimal>();
        private decimal[] _lastRevenueTrend = Array.Empty<decimal>();
        private decimal[] _lastExpenseTrend = Array.Empty<decimal>();
        private string[] _lastTrendLabels = Array.Empty<string>();

        public BilledFinancialsPresenter(
            BilledFinancialsService service,
            FinancialsOptions financialsOptions,
            DataGrid pnlGrid,
            Canvas netTrendCanvas,
            Polyline netTrendLine,
            Canvas revExpCanvas,
            UniformGrid netTrendLabelGrid,
            UniformGrid revExpLabelGrid)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _pnlGrid = pnlGrid ?? throw new ArgumentNullException(nameof(pnlGrid));
            _netTrendCanvas = netTrendCanvas ?? throw new ArgumentNullException(nameof(netTrendCanvas));
            _netTrendLine = netTrendLine ?? throw new ArgumentNullException(nameof(netTrendLine));
            _revExpCanvas = revExpCanvas ?? throw new ArgumentNullException(nameof(revExpCanvas));
            _netTrendLabelGrid = netTrendLabelGrid ?? throw new ArgumentNullException(nameof(netTrendLabelGrid));
            _revExpLabelGrid = revExpLabelGrid ?? throw new ArgumentNullException(nameof(revExpLabelGrid));
            ViewModel = new BilledFinancialsViewModel(_financialsOptions);
            // D78 (Codex 20 Dec): Hide zeros applies to the grid at once (it used to wait for the next load while the
            // export already used the new setting).
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BilledFinancialsViewModel.HideZeroRows) && _boundTable != null)
                    _boundTable.DefaultView.RowFilter = ViewModel.HideZeroRows ? "IsAllZero = 0" : "";
            };
        }

        private DataTable? _boundTable;
        private int _requestId;

        /// <summary>
        /// D78 (Codex 20 Dec): the filters the result on screen was built with. Export captions and the drill use these,
        /// not the pickers, which may have been edited since without a refresh.
        /// </summary>
        public (DateTime From, DateTime To, string? Org)? AppliedFilters { get; private set; }

        public BilledFinancialsViewModel ViewModel { get; }

        public BilledFinancialsResult? CurrentResult => _lastResult;

        public async Task InitializeAsync()
        {
            var today = DateTime.Today;
            var endOfPrevMonth = new DateTime(today.Year, today.Month, 1).AddDays(-1);
            var fyStartMonth = Math.Clamp(ReadInt(_financialsOptions.FiscalYearStartMonth, 1), 1, 12);
            var startYear = endOfPrevMonth.Month >= fyStartMonth ? endOfPrevMonth.Year : endOfPrevMonth.Year - 1;

            ViewModel.FromDate = new DateTime(startYear, fyStartMonth, 1);
            ViewModel.ToDate = endOfPrevMonth;
            ViewModel.OrgFilter = (_financialsOptions.BilledDefaultOrg ?? "").Trim();
            await RefreshAsync(forceRefresh: false).ConfigureAwait(true);
        }

        public async Task RefreshAsync(bool forceRefresh)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            // D80 (Codex 20 Dec): only the newest request may write the grid, charts and buttons; an earlier one that
            // completes late is dropped.
            var requestId = ++_requestId;

            ViewModel.ClearMessages();
            ViewModel.CanRefresh = false;
            ViewModel.CanExport = false;
            _lastResult = null;

            try
            {
                var from = (ViewModel.FromDate ?? DateTime.Today).Date;
                var to = (ViewModel.ToDate ?? DateTime.Today).Date;
                if (to < from)
                {
                    // D78 (Codex 20 Dec): an invalid range clears the old numbers instead of leaving them under it.
                    ClearStaleData();
                    ViewModel.SetError("Invalid date range: 'To' must be on or after 'From'.");
                    return;
                }

                var org = string.IsNullOrWhiteSpace(ViewModel.OrgFilter) ? null : ViewModel.OrgFilter.Trim();
                var result = await _service.BuildAsync(
                    fromDate: from,
                    toDate: to,
                    orgFilter: org,
                    forceRefresh: forceRefresh,
                    ct: _cts.Token).ConfigureAwait(true);
                if (requestId != _requestId)
                    return;

                ViewModel.ApplySummary(result);
                BindGrid(result);
                _lastResult = result;
                AppliedFilters = (from, to, org);
                ViewModel.CanExport = true;
            }
            catch (OperationCanceledException)
            {
                // ignore
            }
            catch (Exception ex) when (requestId != _requestId)
            {
                // D80: a superseded request's failure is not shown over the newer one.
                _ = ex;
            }
            catch (Exception ex)
            {
                // Clear all stale data on failure — see GlProfitLossPresenter.ClearStaleData
                // for full rationale: without this the error banner appears alongside the
                // previous load's tile values + grid, making them look like they belong
                // to the user's current filter when they don't.
                ClearStaleData();
                ViewModel.SetError($"Unable to load Billed P&L.\n{ex.Message}");
            }
            finally
            {
                if (requestId == _requestId)
                    ViewModel.CanRefresh = true;
            }
        }

        /// <summary>
        /// D80 (Codex 20 Dec): the P&L view calls this on the presenter it is leaving, so a load still running for the
        /// old mode cannot write the shared grid, charts or buttons when it completes.
        /// </summary>
        public void Cancel()
        {
            _requestId++;
            _cts?.Cancel();
            ViewModel.CanRefresh = true;
        }

        private void ClearStaleData()
        {
            _lastResult = null;
            AppliedFilters = null;
            _boundTable = null;
            _lastNetTrend = Array.Empty<decimal>();
            _lastRevenueTrend = Array.Empty<decimal>();
            _lastExpenseTrend = Array.Empty<decimal>();
            _lastTrendLabels = Array.Empty<string>();

            ViewModel.ClearSummary();

            _pnlGrid.Columns.Clear();
            _pnlGrid.ItemsSource = null;

            RenderCharts();
        }

        public void RenderCharts()
        {
            RenderNetTrend(_lastNetTrend);
            RenderRevExpTrend(_lastRevenueTrend, _lastExpenseTrend);
            RenderLabelGrid(_netTrendLabelGrid, _lastTrendLabels);
            RenderLabelGrid(_revExpLabelGrid, _lastTrendLabels);
        }

        public async Task ExportAsync(Window? owner)
        {
            var result = _lastResult;
            if (result == null || !ViewModel.CanExport)
                return;

            // D78 (Codex 20 Dec): the caption and file name are the filters the result was BUILT with, not the pickers.
            if (AppliedFilters is not { } applied)
                return;
            var from = applied.From.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var to = applied.To.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var fromDisplay = applied.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var toDisplay = applied.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var org = applied.Org ?? "";
            var export = BuildExportSnapshot(BuildDataTable(result), result.PeriodColumnNames, ViewModel.HideZeroRows);

            var sfd = new SaveFileDialog
            {
                Title = "Export Billed P&L",
                Filter = "Excel Workbook|*.xlsx",
                FileName = $"PnL_Billed_{from}_{to}.xlsx",
                AddExtension = true,
                OverwritePrompt = true
            };

            var accepted = owner != null ? sfd.ShowDialog(owner) : sfd.ShowDialog();
            if (accepted != true)
                return;

            ViewModel.CanExport = false;
            try
            {
                var path = sfd.FileName;
                await Task.Run(() => ExportToExcel(path, export, fromDisplay, toDisplay, org)).ConfigureAwait(true);
                if (owner != null)
                    MessageBox.Show(owner, "Export completed.", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    MessageBox.Show("Export completed.", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                if (owner != null)
                    MessageBox.Show(owner, $"Export failed:\n{ex.Message}", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Error);
                else
                    MessageBox.Show($"Export failed:\n{ex.Message}", "Financials — Export To Excel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ViewModel.CanExport = true;
            }
        }

        private sealed class ExportSnapshot
        {
            public string[] PeriodHeaders { get; init; } = Array.Empty<string>();
            public ExportRow[] Rows { get; init; } = Array.Empty<ExportRow>();
        }

        private sealed class ExportRow
        {
            public string Section { get; init; } = "";
            public string LineItem { get; init; } = "";
            public string RowKind { get; init; } = "";
            public decimal[] PeriodValues { get; init; } = Array.Empty<decimal>();
            public decimal Current { get; init; }
            public decimal? Prior { get; init; }
            public decimal? MoM { get; init; }
            public decimal? MoMPct { get; init; }
            public decimal? YTD { get; init; }
            public decimal? TTM { get; init; }
            public decimal? PctOfRevenue { get; init; }
        }

        private static ExportSnapshot BuildExportSnapshot(DataTable table, string[] periodHeaders, bool hideZeros)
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
                    LineItem = Convert.ToString(r["LineItem"], CultureInfo.InvariantCulture) ?? "",
                    RowKind = Convert.ToString(r["RowKind"], CultureInfo.InvariantCulture) ?? "",
                    PeriodValues = periodValues,
                    Current = r["Current"] is decimal cur ? cur : 0m,
                    Prior = r["Prior"] is decimal prior ? prior : (decimal?)null,
                    MoM = r["MoM"] is decimal mom ? mom : (decimal?)null,
                    MoMPct = r["MoMPct"] is decimal mp ? mp : (decimal?)null,
                    YTD = r["YTD"] is decimal ytd ? ytd : (decimal?)null,
                    TTM = r["TTM"] is decimal ttm ? ttm : (decimal?)null,
                    PctOfRevenue = r["PctOfRevenue"] is decimal pr ? pr : (decimal?)null
                });
            }

            return new ExportSnapshot { PeriodHeaders = periodHeaders, Rows = rows.ToArray() };
        }

        /// <summary>
        /// D83 (Codex 20 Dec): a comparison the grid leaves blank (no prior, zero denominator, partial window) is a blank
        /// cell in the workbook, not 0 / 0%. Used by both P&amp;L workbooks (Billed and GL).
        /// </summary>
        internal static void SetNullable(IXLCell cell, decimal? value)
        {
            if (value.HasValue)
                cell.Value = value.Value;
        }

        private static void ExportToExcel(string path, ExportSnapshot snap, string fromDisplay, string toDisplay, string org)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("P&L (Billed)");

            var row = 1;
            ws.Cell(row, 1).Value = "Profit & Loss (Billed)";
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 16;
            row++;

            ws.Cell(row, 1).Value = "From";
            ws.Cell(row, 2).Value = fromDisplay;
            ws.Cell(row, 3).Value = "To";
            ws.Cell(row, 4).Value = toDisplay;
            ws.Cell(row, 5).Value = "Org";
            ws.Cell(row, 6).Value = org;
            row += 2;

            var headers = new List<string> { "Section", "Line Item" };
            headers.AddRange(snap.PeriodHeaders);
            headers.AddRange(new[] { "Current", "Prior", "MoM", "MoM %", "YTD", "TTM", "% Rev" });

            for (var c = 0; c < headers.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F3F4F6");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#E5E7EB");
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
                    ws.Cell(row, colIndex++).Value = r.PeriodValues[i];

                ws.Cell(row, colIndex++).Value = r.Current;
                SetNullable(ws.Cell(row, colIndex++), r.Prior);
                SetNullable(ws.Cell(row, colIndex++), r.MoM);
                SetNullable(ws.Cell(row, colIndex++), r.MoMPct);
                SetNullable(ws.Cell(row, colIndex++), r.YTD);
                SetNullable(ws.Cell(row, colIndex++), r.TTM);
                SetNullable(ws.Cell(row, colIndex++), r.PctOfRevenue);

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

                ws.Columns(1, 2).AdjustToContents();
                ws.Columns(3, headers.Count).Width = 14;

                var rng = ws.Range(dataStart - 1, 1, lastRow, headers.Count);
                var tbl = rng.CreateTable();
                tbl.Theme = XLTableTheme.TableStyleLight9;
            }

            wb.SaveAs(path);
        }

        private void BindGrid(BilledFinancialsResult result)
        {
            var table = BuildDataTable(result);
            _boundTable = table;
            _pnlGrid.Columns.Clear();
            _pnlGrid.ItemsSource = null;

            table.DefaultView.RowFilter = ViewModel.HideZeroRows ? "IsAllZero = 0" : "";

            var cvs = new CollectionViewSource { Source = table.DefaultView };
            cvs.GroupDescriptions.Clear();
            cvs.GroupDescriptions.Add(new PropertyGroupDescription("Section"));
            cvs.SortDescriptions.Clear();
            cvs.SortDescriptions.Add(new SortDescription("SectionSort", ListSortDirection.Ascending));
            cvs.SortDescriptions.Add(new SortDescription("LineSort", ListSortDirection.Ascending));
            _pnlGrid.ItemsSource = cvs.View;

            _pnlGrid.Columns.Add(MakeLineItemColumn());
            foreach (var p in result.PeriodColumnNames)
                _pnlGrid.Columns.Add(MakeNumericTemplateColumn(p, $"[{p}]", "{0:C0}", 120));

            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("Current", "[Current]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("Prior", "[Prior]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("MoM", "[MoM]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("MoM %", "[MoMPct]", "{0:P1}", 90));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("YTD", "[YTD]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("TTM", "[TTM]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn("% Rev", "[PctOfRevenue]", "{0:P1}", 90));

            _lastNetTrend = result.NetIncomeTrendValues ?? Array.Empty<decimal>();
            _lastRevenueTrend = result.RevenueTrendValues ?? Array.Empty<decimal>();
            _lastExpenseTrend = result.ExpenseTrendValues ?? Array.Empty<decimal>();
            _lastTrendLabels = result.TrendLabels ?? Array.Empty<string>();
            RenderCharts();
        }

        private DataTable BuildDataTable(BilledFinancialsResult result)
        {
            var dt = new DataTable("BilledPnL");
            dt.Columns.Add("Section", typeof(string));
            dt.Columns.Add("LineItem", typeof(string));
            dt.Columns.Add("RowKind", typeof(string));
            dt.Columns.Add("Account", typeof(string));
            dt.Columns.Add("SectionSort", typeof(int));
            dt.Columns.Add("LineSort", typeof(int));
            dt.Columns.Add("IsAllZero", typeof(bool));

            foreach (var col in result.PeriodColumnNames)
                dt.Columns.Add(col, typeof(decimal));

            dt.Columns.Add("Current", typeof(decimal));
            dt.Columns.Add("Prior", typeof(decimal));
            dt.Columns.Add("MoM", typeof(decimal));
            dt.Columns.Add("MoMPct", typeof(decimal));
            dt.Columns.Add("YTD", typeof(decimal));
            dt.Columns.Add("TTM", typeof(decimal));
            dt.Columns.Add("PctOfRevenue", typeof(decimal));

            foreach (var line in result.Lines)
            {
                var row = dt.NewRow();
                row["Section"] = line.Section;
                row["LineItem"] = line.LineItem;
                row["RowKind"] = line.RowKind;
                row["Account"] = (object?)line.Account ?? DBNull.Value;
                row["SectionSort"] = line.SectionSort;
                row["LineSort"] = line.LineSort;
                for (var i = 0; i < result.Periods.Length; i++)
                {
                    var period = result.Periods[i];
                    row[result.PeriodColumnNames[i]] = line.AmountsByPeriod.TryGetValue(period, out var amount) ? amount : 0m;
                }

                dt.Rows.Add(row);
            }

            ComputeExecutiveColumns(dt, result);
            return dt;
        }

        private void ComputeExecutiveColumns(DataTable dt, BilledFinancialsResult result)
        {
            if (result.Periods.Length == 0)
                return;

            // D77 (Codex 20 Dec): the same comparison windows as the GL P&L (one rule, GlProfitLossService.ExecutiveWindow):
            // TTM is the 12 months ending at Current, not the last 12 displayed; YTD / TTM / Prior are blank when the range
            // does not hold them, instead of a partial sum or an assumed zero prior.
            var fyStartMonth = Math.Clamp(ReadInt(_financialsOptions.FiscalYearStartMonth, 1), 1, 12);
            var window = GlProfitLossService.ExecutiveWindow(result.Periods, result.MaxBilledPeriod, fyStartMonth);
            var curIdx = window.CurrentIndex;
            var priorIdx = window.PriorIndex;
            var curCol = result.PeriodColumnNames[curIdx];
            var priorCol = priorIdx >= 0 ? result.PeriodColumnNames[priorIdx] : null;
            var revenueCurrent = FindGrandValue(dt, "Total Revenue", curCol);

            foreach (DataRow row in dt.Rows)
            {
                var cur = ReadDecimal(row, curCol);
                row["Current"] = cur;
                if (priorCol != null)
                {
                    var prior = ReadDecimal(row, priorCol);
                    var mom = cur - prior;
                    row["Prior"] = prior;
                    row["MoM"] = mom;
                    if (prior != 0m)
                        row["MoMPct"] = mom / prior;
                }
                if (window.YtdIndexes != null) row["YTD"] = Sum(row, window.YtdIndexes.ToList(), result.PeriodColumnNames);
                if (window.TtmIndexes != null) row["TTM"] = Sum(row, window.TtmIndexes.ToList(), result.PeriodColumnNames);
                if (revenueCurrent != 0m)
                    row["PctOfRevenue"] = cur / revenueCurrent;
                row["IsAllZero"] = result.PeriodColumnNames.All(c => ReadDecimal(row, c) == 0m);
            }
        }

        private static decimal FindGrandValue(DataTable dt, string lineItem, string column)
        {
            foreach (DataRow row in dt.Rows)
            {
                if (!string.Equals(Convert.ToString(row["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(Convert.ToString(row["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                    continue;
                return ReadDecimal(row, column);
            }

            return 0m;
        }

        private static decimal Sum(DataRow row, IReadOnlyList<int> indexes, IReadOnlyList<string> columns)
            => indexes.Sum(i => ReadDecimal(row, columns[i]));

        private static decimal ReadDecimal(DataRow row, string column)
            => row.Table.Columns.Contains(column) && row[column] is decimal value ? value : 0m;

        private static int FiscalYearStartPeriod(int period, int fyStartMonth)
        {
            var year = period / 100;
            var month = period % 100;
            var startYear = month >= fyStartMonth ? year : year - 1;
            return (startYear * 100) + fyStartMonth;
        }

        private void RenderNetTrend(decimal[] values)
        {
            _netTrendLine.Points = BuildSparklinePoints(_netTrendCanvas, values);
            RenderBarsBehindLine(_netTrendCanvas, _netTrendLine, values, pos: "#93C5FD", neg: "#FCA5A5");
        }

        private void RenderRevExpTrend(decimal[] revenue, decimal[] expense)
        {
            if (revenue == null || expense == null)
                return;

            var n = Math.Min(revenue.Length, expense.Length);
            if (n <= 0)
                return;

            _revExpCanvas.Children.Clear();
            var w = _revExpCanvas.ActualWidth;
            if (w <= 10) w = 320;
            var h = _revExpCanvas.Height;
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
            var innerH = Math.Max(1.0, h - 4.0);
            var revBrush = FrozenBrush("#22C55E");
            var expBrush = FrozenBrush("#F97316");

            for (var i = 0; i < n; i++)
            {
                var x = i * (barW + gap);
                var expH = (expAbs[i] / max) * innerH;
                var revH = (revAbs[i] / max) * innerH;

                var expRect = new Rectangle { Width = barW, Height = Math.Max(1.0, expH), RadiusX = 2, RadiusY = 2, Fill = expBrush, Opacity = 0.70 };
                Canvas.SetLeft(expRect, x);
                Canvas.SetTop(expRect, 2 + (innerH - expH));
                _revExpCanvas.Children.Add(expRect);

                var revRect = new Rectangle { Width = barW, Height = Math.Max(1.0, revH), RadiusX = 2, RadiusY = 2, Fill = revBrush, Opacity = 0.75 };
                Canvas.SetLeft(revRect, x);
                Canvas.SetTop(revRect, 2 + (innerH - expH - revH));
                _revExpCanvas.Children.Add(revRect);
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
                    Foreground = FrozenBrush("#6B7280"),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0)
                });
            }
        }

        private static PointCollection BuildSparklinePoints(Canvas canvas, decimal[] values)
        {
            if (values == null || values.Length == 0)
                return new PointCollection();

            var w = canvas.ActualWidth;
            if (w <= 10) w = 240;
            var h = canvas.Height;
            if (h <= 10) h = 44;
            var min = values.Min();
            var max = values.Max();
            if (min == max)
            {
                var y = h / 2.0;
                return new PointCollection(Enumerable.Range(0, values.Length)
                    .Select(i => new Point(values.Length == 1 ? w : (w * i / (values.Length - 1)), y)));
            }

            var innerH = Math.Max(1.0, h - 4.0);
            var points = new PointCollection(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                var x = values.Length == 1 ? w : (w * i / (values.Length - 1));
                var t = (double)((values[i] - min) / (max - min));
                points.Add(new Point(x, 2.0 + (1.0 - t) * innerH));
            }

            return points;
        }

        private static void RenderBarsBehindLine(Canvas canvas, Polyline line, decimal[] values, string pos, string neg)
        {
            if (values == null || values.Length == 0)
                return;

            for (var i = canvas.Children.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(canvas.Children[i], line))
                    canvas.Children.RemoveAt(i);
            }

            var w = canvas.ActualWidth;
            if (w <= 10) w = 240;
            var h = canvas.Height;
            if (h <= 10) h = 44;
            var maxAbs = (double)Math.Max(Math.Abs(values.Min()), Math.Abs(values.Max()));
            if (maxAbs <= 0.000001)
                return;

            var gap = 2.0;
            var barW = Math.Max(1.0, (w - (gap * (values.Length - 1))) / values.Length);
            var midY = h / 2.0;
            var posBrush = FrozenBrush(pos);
            var negBrush = FrozenBrush(neg);

            for (var i = 0; i < values.Length; i++)
            {
                var value = (double)values[i];
                var height = Math.Min(1.0, Math.Abs(value) / maxAbs) * (h * 0.45);
                var rect = new Rectangle
                {
                    Width = barW,
                    Height = Math.Max(1.0, height),
                    RadiusX = 1,
                    RadiusY = 1,
                    Fill = value >= 0 ? posBrush : negBrush
                };
                Canvas.SetLeft(rect, i * (barW + gap));
                Canvas.SetTop(rect, value >= 0 ? midY - height : midY);
                Panel.SetZIndex(rect, 0);
                canvas.Children.Add(rect);
            }
        }

        private DataGridTemplateColumn MakeLineItemColumn()
        {
            var root = new FrameworkElementFactory(typeof(StackPanel));
            root.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            root.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetBinding(TextBlock.TextProperty, new Binding("[LineItem]"));
            text.SetBinding(TextBlock.MarginProperty, new Binding("[RowKind]") { Converter = LineIndent });
            root.AppendChild(text);

            return new DataGridTemplateColumn
            {
                Header = "Line Item",
                CellTemplate = new DataTemplate { VisualTree = root },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            };
        }

        private static DataGridTemplateColumn MakeNumericTemplateColumn(object header, string bindingPath, string format, double width)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            text.SetValue(TextBlock.MarginProperty, new Thickness(0, 0, 6, 0));
            text.SetBinding(TextBlock.TextProperty, new Binding(bindingPath) { StringFormat = format });
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(bindingPath) { Converter = SignToBrush });

            return new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new DataTemplate { VisualTree = text },
                Width = width
            };
        }

        private static int ReadInt(string raw, int fallback)
        {
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                return value;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.CurrentCulture, out value))
                return value;
            return fallback;
        }

        private static Brush FrozenBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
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

    internal sealed class BilledFinancialsViewModel : ObservableObject, IAiContextProvider
    {
        private readonly FinancialsOptions _financialsOptions;
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private string _orgFilter = "";
        private bool _hideZeroRows = true;
        private bool _canRefresh = true;
        private bool _canExport;
        private string _errorMessage = "";
        private Visibility _errorVisibility = Visibility.Collapsed;
        private string _summaryRevenue = "";
        private string _summaryExpenses = "";
        private string _summaryNet = "";
        private string _summaryMargin = "";
        private string _reconciliationBanner = "";
        private string _asOfLabel = "";
        private Brush _reconciliationBrush = FrozenBrush("#FF065F46");
        private BilledFinancialsResult? _lastResult;

        public BilledFinancialsViewModel(FinancialsOptions financialsOptions)
        {
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
        }

        public DateTime? FromDate
        {
            get => _fromDate;
            set { _fromDate = value; OnPropertyChanged(); }
        }

        public DateTime? ToDate
        {
            get => _toDate;
            set { _toDate = value; OnPropertyChanged(); }
        }

        public string OrgFilter
        {
            get => _orgFilter;
            set { _orgFilter = value ?? ""; OnPropertyChanged(); }
        }

        public bool HideZeroRows
        {
            get => _hideZeroRows;
            set { _hideZeroRows = value; OnPropertyChanged(); }
        }

        public bool CanRefresh
        {
            get => _canRefresh;
            set { _canRefresh = value; OnPropertyChanged(); }
        }

        public bool CanExport
        {
            get => _canExport;
            set { _canExport = value; OnPropertyChanged(); }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set { _errorMessage = value ?? ""; OnPropertyChanged(); }
        }

        public Visibility ErrorVisibility
        {
            get => _errorVisibility;
            private set { _errorVisibility = value; OnPropertyChanged(); }
        }

        public string SummaryRevenue
        {
            get => _summaryRevenue;
            private set { _summaryRevenue = value ?? ""; OnPropertyChanged(); }
        }

        public string SummaryExpenses
        {
            get => _summaryExpenses;
            private set { _summaryExpenses = value ?? ""; OnPropertyChanged(); }
        }

        public string SummaryNet
        {
            get => _summaryNet;
            private set { _summaryNet = value ?? ""; OnPropertyChanged(); }
        }

        public string SummaryMargin
        {
            get => _summaryMargin;
            private set { _summaryMargin = value ?? ""; OnPropertyChanged(); }
        }

        public string ReconciliationBanner
        {
            get => _reconciliationBanner;
            private set { _reconciliationBanner = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(ReconciliationVisibility)); }
        }

        public string AsOfLabel
        {
            get => _asOfLabel;
            private set { _asOfLabel = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(AsOfVisibility)); }
        }

        public Brush ReconciliationBrush
        {
            get => _reconciliationBrush;
            private set { _reconciliationBrush = value; OnPropertyChanged(); }
        }

        public Visibility ReconciliationVisibility => string.IsNullOrWhiteSpace(ReconciliationBanner) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility AsOfVisibility => FinancialPostingPeriodLabels.VisibleWhenPresent(AsOfLabel);

        public string ReconciliationTooltip =>
            "Billed = invoices issued (LedgerAR). Posted = transactions GL-posted by accounting (GLSummary). The lag is normal; Billed matches the accounting team's invoice register.";

        public void ClearMessages()
        {
            ErrorMessage = "";
            ErrorVisibility = Visibility.Collapsed;
        }

        public void ClearSummary()
        {
            SummaryRevenue = "";
            SummaryExpenses = "";
            SummaryNet = "";
            SummaryMargin = "";
            ReconciliationBanner = "";
            AsOfLabel = "";
        }

        public void SetError(string message)
        {
            ErrorMessage = message ?? "";
            ErrorVisibility = string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        }

        public void ApplySummary(BilledFinancialsResult result)
        {
            _lastResult = result;

            var revenue = SumLineRange(result, "Total Revenue");
            var expenses = SumLineRange(result, "Total Expenses");
            var net = SumLineRange(result, "Net Income");
            // Use signed revenue: net/revenue stays correctly signed regardless of which sign
            // convention the underlying ledgers use (revenue and net carry the same sign so the
            // ratio is sign-stable). |revenue|>0.01 guards both zero and floating-point noise.
            var margin = Math.Abs(revenue) > 0.01m ? (decimal?)(net / revenue) : null;

            // D82 (Codex 20 Dec): signed, as Net Income is (Revenue + Other Income - Expenses); Math.Abs showed a net -100
            // revenue adjustment as +100 and an expense reversal as spend.
            SummaryRevenue = revenue.ToString("C0", CultureInfo.CurrentCulture);
            SummaryExpenses = expenses.ToString("C0", CultureInfo.CurrentCulture);
            SummaryNet = net.ToString("C0", CultureInfo.CurrentCulture);
            SummaryMargin = margin.HasValue ? margin.Value.ToString("P1", CultureInfo.CurrentCulture) : "";
            // D84 (Codex 20 Dec): the label says which whole months the report covers (a one-day range is its whole
            // month) and "billed through" is capped at the range's last month; a historical report used to say "Billed
            // through" the firm's latest invoice month.
            var lastInRange = result.Periods.Length > 0 ? result.Periods[^1] : (int?)null;
            var billedThrough = result.MaxBilledPeriod.HasValue && lastInRange.HasValue
                ? Math.Min(result.MaxBilledPeriod.Value, lastInRange.Value)
                : result.MaxBilledPeriod;
            AsOfLabel = FinancialPostingPeriodLabels.BilledThrough(billedThrough)
                + (result.Periods.Length > 0
                    ? $" Whole months {PrSummaryPeriod.Label(result.Periods[0].ToString(CultureInfo.InvariantCulture))} - {PrSummaryPeriod.Label(result.Periods[^1].ToString(CultureInfo.InvariantCulture))}."
                    : "");

            var rec = result.Reconciliation;
            var recWindow = rec.FromPeriod > 0 && rec.ToPeriod > 0
                ? $" ({PrSummaryPeriod.Label(rec.FromPeriod.ToString(CultureInfo.InvariantCulture))} - {PrSummaryPeriod.Label(rec.ToPeriod.ToString(CultureInfo.InvariantCulture))})"
                : "";
            ReconciliationBanner = $"Billed (range){recWindow}: {rec.BilledRangeCad:C0} | Posted to GL: {rec.PostedRangeCad:C0} | Δ {rec.DeltaCad:C0}";
            ReconciliationBrush = rec.PostedRangeCad > rec.BilledRangeCad ? FrozenBrush("#FFB91C1C") : FrozenBrush("#FF065F46");
        }

        string IAiContextProvider.ProviderName => "Financials (Billed P&L)";

        bool IAiContextProvider.HasData => _lastResult != null;

        string IAiContextProvider.BuildContext()
        {
            var result = _lastResult;
            if (result == null)
                return "";

            var sb = new StringBuilder();
            // Methodology prose removed in Batch 93c - canonical methodology
            // lives in get_billed_pnl [Description] + system prompt KPI block
            // (both server-cached). BuildContext stays scope-only.
            sb.AppendLine(string.IsNullOrWhiteSpace(OrgFilter)
                ? $"Org filter: all orgs, USA converted to CAD at {_financialsOptions.BilledUsdToCadRate.NullIfWhiteSpace() ?? "1.36"}."
                : $"Org filter: {OrgFilter}.");
            sb.AppendLine($"Range: {FromDate:yyyy-MM-dd} to {ToDate:yyyy-MM-dd}.");
            sb.AppendLine($"Revenue (range): {SummaryRevenue}; Expenses (range): {SummaryExpenses}; Net (range): {SummaryNet}; Margin: {SummaryMargin}.");
            sb.AppendLine($"Reconciliation: Billed (range) {result.Reconciliation.BilledRangeCad:C0}; Posted GL (range) {result.Reconciliation.PostedRangeCad:C0}; Delta {result.Reconciliation.DeltaCad:C0}.");
            if (result.MaxBilledPeriod.HasValue)
                sb.AppendLine($"Max billed period: {result.MaxBilledPeriod.Value}.");
            if (result.Reconciliation.MaxPostedPeriod.HasValue)
                sb.AppendLine($"Max posted GL period: {result.Reconciliation.MaxPostedPeriod.Value}.");

            // Trend series (Batch 67). Same on-screen sparklines the user sees
            // — surfacing them in context lets AI answer "is revenue rising?"
            // / "did net flip negative in any period?" from the displayed
            // data, instead of writing a wide query against LedgerAR. The
            // trend arrays live on the BilledFinancialsResult (the
            // Presenter class also caches them as _lastNetTrend etc. for
            // chart rendering, but those private fields are on a sibling
            // class — we read from the result here instead).
            AppendTrendBlock(sb, "Net trend", result.NetIncomeTrendValues, result.TrendLabels);
            AppendTrendBlock(sb, "Revenue trend", result.RevenueTrendValues, result.TrendLabels);
            AppendTrendBlock(sb, "Expense trend", result.ExpenseTrendValues, result.TrendLabels);

            // Methodology emission removed in Batch 92c — MCP get_billed_pnl
            // tool description + system prompt carry the canonical methodology
            // (LedgerAR predicate, account whitelist, FX bucketing). Cached
            // server-side after the first /ask in a 5-min window.
            return sb.ToString();
        }

        private static void AppendTrendBlock(StringBuilder sb, string label, IReadOnlyList<decimal>? values, IReadOnlyList<string>? periodLabels)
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
                sb.Append(values[i].ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            }

            var first = values[0];
            var last = values[values.Count - 1];
            if (Math.Abs(first) > 1e-9m)
            {
                var deltaPct = (double)((last - first) / Math.Abs(first)) * 100.0;
                var direction = deltaPct > 2.0 ? "rising"
                    : deltaPct < -2.0 ? "falling"
                    : "flat";
                sb.Append(" (Δ ");
                if (deltaPct >= 0) sb.Append('+');
                sb.Append(deltaPct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append("% start→end; direction: ");
                sb.Append(direction);
                sb.Append(')');
            }
            sb.AppendLine();
        }

        string IAiContextProvider.BuildLocalContext() => ((IAiContextProvider)this).BuildContext();

        private static decimal SumLineRange(BilledFinancialsResult result, string lineItem)
        {
            var line = result.Lines.FirstOrDefault(l => string.Equals(l.LineItem, lineItem, StringComparison.OrdinalIgnoreCase));
            if (line == null)
                return 0m;
            return line.AmountsByPeriod.Sum(kvp => kvp.Value);
        }

        private static Brush FrozenBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }

    internal static class StringExtensionsForFinancials
    {
        public static string? NullIfWhiteSpace(this string value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

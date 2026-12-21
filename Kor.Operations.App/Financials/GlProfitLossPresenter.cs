#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    internal sealed class GlProfitLossPresenter
    {
        private static readonly SignToBrushConverter SignToBrush = new();
        private static readonly LineIndentConverter LineIndent = new();

        private readonly FrameworkElement _host;
        private readonly GlProfitLossService _service;
        private readonly FinancialsOptions _financialsOptions;
        private readonly DataGrid _pnlGrid;
        private readonly Canvas _netTrendCanvas;
        private readonly Polyline _netTrendLine;
        private readonly Canvas _revExpCanvas;
        private readonly UniformGrid _netTrendLabelGrid;
        private readonly UniformGrid _revExpLabelGrid;

        private CancellationTokenSource? _cts;
        private GlProfitLossService.BuildResult? _lastResult;
        private decimal[] _lastNetTrend = Array.Empty<decimal>();
        private decimal[] _lastRevenueTrend = Array.Empty<decimal>();
        private decimal[] _lastExpenseTrend = Array.Empty<decimal>();
        private string[] _lastTrendLabels = Array.Empty<string>();

        public GlProfitLossPresenter(
            FrameworkElement host,
            GlProfitLossService service,
            FinancialsOptions financialsOptions,
            DataGrid pnlGrid,
            Canvas netTrendCanvas,
            Polyline netTrendLine,
            Canvas revExpCanvas,
            UniformGrid netTrendLabelGrid,
            UniformGrid revExpLabelGrid)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _pnlGrid = pnlGrid ?? throw new ArgumentNullException(nameof(pnlGrid));
            _netTrendCanvas = netTrendCanvas ?? throw new ArgumentNullException(nameof(netTrendCanvas));
            _netTrendLine = netTrendLine ?? throw new ArgumentNullException(nameof(netTrendLine));
            _revExpCanvas = revExpCanvas ?? throw new ArgumentNullException(nameof(revExpCanvas));
            _netTrendLabelGrid = netTrendLabelGrid ?? throw new ArgumentNullException(nameof(netTrendLabelGrid));
            _revExpLabelGrid = revExpLabelGrid ?? throw new ArgumentNullException(nameof(revExpLabelGrid));
            ViewModel = new GlProfitLossViewModel(_financialsOptions);
            // D78 (Codex 20 Dec): Hide zeros applies to the grid at once, as in the Billed presenter.
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GlProfitLossViewModel.HideZeroRows) && _lastResult?.Table is { } t)
                    t.DefaultView.RowFilter = ViewModel.HideZeroRows ? "IsAllZero = 0" : "";
            };
        }

        private int _requestId;

        /// <summary>
        /// D78 (Codex 20 Dec): the filters the result on screen was built with; export and drill use these, not the
        /// pickers.
        /// </summary>
        public (short TableNo, string TableDisplay, DateTime From, DateTime To, string? Org, bool FlipSign)? AppliedFilters { get; private set; }

        public GlProfitLossViewModel ViewModel { get; }

        public GlProfitLossService.BuildResult? CurrentResult => _lastResult;

        public async Task InitializeAsync()
        {
            var today = DateTime.Today;
            var endOfPrevMonth = new DateTime(today.Year, today.Month, 1).AddDays(-1);
            var startOfRange = new DateTime(endOfPrevMonth.Year, endOfPrevMonth.Month, 1).AddMonths(-11);

            ViewModel.FromDate = startOfRange;
            ViewModel.ToDate = endOfPrevMonth;
            ViewModel.FlipSign = ViewModel.ReadFlipSignDefault();
            // Match the Billed P&L initial Org filter so the two P&L tabs default
            // to the same Daler-aligned view (CAD by default at KOR; user can pick
            // "" or "USA" via the in-app dropdown when intentionally needed).
            ViewModel.OrgFilter = (_financialsOptions.BilledDefaultOrg ?? "").Trim();

            await LoadTablesAsync().ConfigureAwait(true);
            await RefreshAsync(forceRefresh: false).ConfigureAwait(true);
        }

        public async Task LoadTablesAsync()
        {
            try
            {
                var tables = await _service.GetTablesAsync(CancellationToken.None).ConfigureAwait(true);

                ViewModel.Tables.Clear();
                foreach (var t in tables)
                    ViewModel.Tables.Add(t);

                ViewModel.SelectedTable ??= PickBestDefaultTable(ViewModel.Tables);
            }
            catch (Exception ex)
            {
                ViewModel.SetError($"Unable to load GL table definitions.\n{ex.Message}");
            }
        }

        public async Task RefreshAsync(bool forceRefresh)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            // D80 (Codex 20 Dec): only the newest request writes the grid, charts and buttons.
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

                if (ViewModel.SelectedTable == null)
                {
                    ClearStaleData();
                    ViewModel.SetError("No GL table selected.");
                    return;
                }

                var table = ViewModel.SelectedTable;
                var org = ViewModel.OrgFilter;
                var flip = ViewModel.FlipSign;
                var result = await _service.BuildProfitLossAsync(
                    tableNo: table.TableNo,
                    fromDate: from,
                    toDate: to,
                    orgFilter: org,
                    flipSign: flip,
                    forceRefresh: forceRefresh,
                    cancelToken: _cts.Token).ConfigureAwait(true);
                if (requestId != _requestId)
                    return;

                ViewModel.ApplySummary(result);
                BindGrid(result);
                _lastResult = result;
                AppliedFilters = (table.TableNo, table.Display ?? "", from, to, org, flip);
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
                // Clear all stale data on failure so the error banner doesn't appear
                // alongside the previous load's tile values + grid (which would
                // misrepresent that the displayed numbers belong to the user's
                // current date/org filter).
                ClearStaleData();
                ViewModel.SetError($"Unable to load GL P&L.\n{ex.Message}");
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

        public Task<IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>> LoadLineItemTransactionsAsync(
            short tableNo,
            short glGroup,
            int period,
            string? orgFilter,
            bool flipSign,
            CancellationToken cancelToken)
        {
            return _service.LoadLineItemTransactionsAsync(tableNo, glGroup, period, orgFilter, flipSign, cancelToken);
        }

        public async Task ExportAsync(Window? owner)
        {
            var result = _lastResult;
            if (result == null || !ViewModel.CanExport)
                return;

            // D78 (Codex 20 Dec): caption and file name from the filters the result was BUILT with.
            if (AppliedFilters is not { } applied)
                return;
            var tableNo = applied.TableNo;
            var from = applied.From.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var to = applied.To.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var fromDisplay = applied.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var toDisplay = applied.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var tableDisplay = applied.TableDisplay;
            var org = applied.Org ?? "";
            var hideZeros = ViewModel.HideZeroRows;

            var export = BuildExportSnapshot(result, hideZeros);

            var sfd = new SaveFileDialog
            {
                Title = "Export GL P&L",
                Filter = "Excel Workbook|*.xlsx",
                FileName = $"PnL_GL_{tableNo}_{from}_{to}.xlsx",
                AddExtension = true,
                OverwritePrompt = true
            };

            var accepted = owner != null ? sfd.ShowDialog(owner) : sfd.ShowDialog();
            if (accepted != true)
                return;

            ViewModel.SetExporting(true);
            try
            {
                var path = sfd.FileName;
                await Task.Run(() => ExportToExcel(path, export, fromDisplay, toDisplay, tableDisplay, org)).ConfigureAwait(true);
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
                ViewModel.SetExporting(false);
            }
        }

        private static GlTableInfo? PickBestDefaultTable(ObservableCollection<GlTableInfo> tables)
        {
            if (tables.Count == 0)
                return null;

            static int Score(string? name)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return 0;

                var n = name.Trim().ToLowerInvariant();
                var score = 0;

                if (n.Contains("income statement")) score += 200;
                if (n.Contains("profit") && n.Contains("loss")) score += 200;
                if (n.Contains("p&l") || n.Contains("pnl")) score += 180;
                if (n.Contains("income")) score += 60;
                if (n.Contains("statement")) score += 20;
                if (n.Contains("operating")) score += 20;
                if (n.Contains("grouped") && n.Contains("expense")) score += 50;
                if (n.Contains("balance sheet")) score -= 200;
                if (n.Contains("cash flow") || n.Contains("cashflow")) score -= 200;
                if (n.Contains("ar ") || n.Contains(" a/r") || n.Contains("accounts receivable")) score -= 60;
                if (n.Contains("ap ") || n.Contains(" a/p") || n.Contains("accounts payable")) score -= 60;

                return score;
            }

            var best = tables
                .Select(t => new { Table = t, Score = Score(t.TableName) })
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            if (best == null || best.Score <= 0)
                return tables[0];

            return best.Table;
        }

        private void BindGrid(GlProfitLossService.BuildResult result)
        {
            var table = result.Table;
            var periodColumns = result.PeriodColumnNames;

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

            foreach (var p in periodColumns)
            {
                _pnlGrid.Columns.Add(MakeNumericTemplateColumn(
                    header: CreateHeaderWithInfo(p, "GlPnL_PeriodColumn"),
                    bindingPath: $"[{p}]",
                    format: "{0:C0}",
                    width: 120));
            }

            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("Current", "GlPnL_Current"), "[Current]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("Prior", "GlPnL_Prior"), "[Prior]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("MoM", "GlPnL_MoM"), "[MoM]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("MoM %", "GlPnL_MoMPct"), "[MoMPct]", "{0:P1}", 90));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("YTD", "GlPnL_YTD"), "[YTD]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("TTM", "GlPnL_TTM"), "[TTM]", "{0:C0}", 120));
            _pnlGrid.Columns.Add(MakeNumericTemplateColumn(CreateHeaderWithInfo("% Rev", "GlPnL_PctOfRevenue"), "[PctOfRevenue]", "{0:P1}", 90));

            _lastNetTrend = result.NetIncomeTrendValues ?? Array.Empty<decimal>();
            _lastRevenueTrend = result.RevenueTrendValues ?? Array.Empty<decimal>();
            _lastExpenseTrend = result.ExpenseTrendValues ?? Array.Empty<decimal>();
            _lastTrendLabels = result.TrendLabels ?? Array.Empty<string>();
            RenderCharts();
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
            var padTop = 2.0;
            var innerH = Math.Max(1.0, h - (padTop * 2));

            var revBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#22C55E"));
            var expBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F97316"));
            revBrush.Freeze();
            expBrush.Freeze();

            for (var i = 0; i < n; i++)
            {
                var x = i * (barW + gap);
                var expH = (expAbs[i] / max) * innerH;
                var revH = (revAbs[i] / max) * innerH;

                var expRect = new Rectangle
                {
                    Width = barW,
                    Height = Math.Max(1.0, expH),
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = expBrush,
                    Opacity = 0.70
                };
                Canvas.SetLeft(expRect, x);
                Canvas.SetTop(expRect, padTop + (innerH - expH));
                _revExpCanvas.Children.Add(expRect);

                var revRect = new Rectangle
                {
                    Width = barW,
                    Height = Math.Max(1.0, revH),
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = revBrush,
                    Opacity = 0.75
                };
                Canvas.SetLeft(revRect, x);
                Canvas.SetTop(revRect, padTop + (innerH - expH - revH));
                _revExpCanvas.Children.Add(revRect);
            }
        }

        private static void RenderLabelGrid(UniformGrid grid, string[] labels)
        {
            grid.Children.Clear();
            if (labels == null || labels.Length == 0)
                return;

            grid.Columns = labels.Length;
            foreach (var l in labels)
            {
                grid.Children.Add(new TextBlock
                {
                    Text = l ?? "",
                    FontSize = 10,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6B7280")),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0)
                });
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

        private static ExportSnapshot BuildExportSnapshot(GlProfitLossService.BuildResult result, bool hideZeros)
        {
            var periodHeaders = result.PeriodColumnNames ?? Array.Empty<string>();
            var rows = new List<ExportRow>(Math.Max(32, result.Table.Rows.Count));

            foreach (DataRow r in result.Table.Rows)
            {
                if (hideZeros && r.Table.Columns.Contains("IsAllZero") && r["IsAllZero"] is bool b && b)
                    continue;

                var periodValues = new decimal[periodHeaders.Length];
                for (var i = 0; i < periodHeaders.Length; i++)
                    periodValues[i] = r[periodHeaders[i]] is decimal d ? d : 0m;

                rows.Add(new ExportRow
                {
                    Section = Convert.ToString(r["Section"]) ?? "",
                    LineItem = Convert.ToString(r["LineItem"]) ?? "",
                    RowKind = Convert.ToString(r["RowKind"]) ?? "",
                    PeriodValues = periodValues,
                    Current = r["Current"] is decimal cur ? cur : 0m,
                    Prior = r["Prior"] is decimal prior ? prior : (decimal?)null,
                    MoM = r["MoM"] is decimal mom ? mom : (decimal?)null,
                    MoMPct = r["MoMPct"] is decimal mp ? mp : (decimal?)null,
                    YTD = r["YTD"] is decimal ytd ? ytd : (decimal?)null,
                    TTM = r["TTM"] is decimal ttm ? ttm : (decimal?)null,
                    PctOfRevenue = r["PctOfRevenue"] is decimal pr ? pr : (decimal?)null,
                });
            }

            return new ExportSnapshot
            {
                PeriodHeaders = periodHeaders,
                Rows = rows.ToArray()
            };
        }

        private static void ExportToExcel(string path, ExportSnapshot snap, string fromDisplay, string toDisplay, string tableDisplay, string org)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("P&L (GL)");

            var row = 1;
            ws.Cell(row, 1).Value = "Profit & Loss (GL)";
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 16;
            row++;

            ws.Cell(row, 1).Value = "From";
            ws.Cell(row, 2).Value = fromDisplay;
            ws.Cell(row, 3).Value = "To";
            ws.Cell(row, 4).Value = toDisplay;
            ws.Cell(row, 5).Value = "Table";
            ws.Cell(row, 6).Value = tableDisplay;
            ws.Cell(row, 7).Value = "Org";
            ws.Cell(row, 8).Value = org;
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

                ws.Columns(1, 2).AdjustToContents();
                ws.Columns(3, headers.Count).Width = 14;

                var rng = ws.Range(dataStart - 1, 1, lastRow, headers.Count);
                var tbl = rng.CreateTable();
                tbl.Theme = XLTableTheme.TableStyleLight9;
            }

            wb.SaveAs(path);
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

            var pad = 2.0;
            var innerH = Math.Max(1.0, h - (pad * 2));
            var pts = new PointCollection(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                var x = values.Length == 1 ? w : (w * i / (values.Length - 1));
                var t = (double)((values[i] - min) / (max - min));
                var y = pad + (1.0 - t) * innerH;
                pts.Add(new Point(x, y));
            }

            return pts;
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

            var min = values.Min();
            var max = values.Max();
            var maxAbs = (double)Math.Max(Math.Abs(min), Math.Abs(max));
            if (maxAbs <= 0.000001)
                return;

            var barCount = values.Length;
            var gap = 2.0;
            var barW = Math.Max(1.0, (w - (gap * (barCount - 1))) / barCount);
            var midY = h / 2.0;

            var posBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pos)) { Opacity = 0.55 };
            var negBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(neg)) { Opacity = 0.55 };
            posBrush.Freeze();
            negBrush.Freeze();

            for (var i = 0; i < barCount; i++)
            {
                var v = (double)values[i];
                var mag = Math.Min(1.0, Math.Abs(v) / maxAbs);
                var bh = mag * (h * 0.45);
                var x = i * (barW + gap);
                var y = v >= 0 ? (midY - bh) : midY;

                var rect = new Rectangle
                {
                    Width = barW,
                    Height = Math.Max(1.0, bh),
                    RadiusX = 1,
                    RadiusY = 1,
                    Fill = v >= 0 ? posBrush : negBrush
                };

                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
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

            var template = new DataTemplate { VisualTree = root };

            return new DataGridTemplateColumn
            {
                Header = CreateHeaderWithInfo("Line Item", "GlPnL_LineItem"),
                CellTemplate = template,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            };
        }

        private object CreateHeaderWithInfo(string text, string tooltipKey)
        {
            var tip = FinancialMetricDefinitions.TryGetTooltipText(tooltipKey);
            if (string.IsNullOrWhiteSpace(tip))
                return text;

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = text });

            var b = new Border { Margin = new Thickness(6, 0, 0, 0) };
            if (_host.TryFindResource("InfoIconBorder") is Style bs) b.Style = bs;
            b.ToolTip = tip;
            var t = new TextBlock();
            if (_host.TryFindResource("InfoIconText") is Style ts) t.Style = ts;
            b.Child = t;
            sp.Children.Add(b);

            sp.ToolTip = tip;
            return sp;
        }

        private static DataGridTemplateColumn MakeNumericTemplateColumn(object header, string bindingPath, string format, double width)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            text.SetValue(TextBlock.MarginProperty, new Thickness(0, 0, 6, 0));

            var bText = new Binding(bindingPath) { StringFormat = format };
            text.SetBinding(TextBlock.TextProperty, bText);

            var bBrush = new Binding(bindingPath) { Converter = SignToBrush };
            text.SetBinding(TextBlock.ForegroundProperty, bBrush);

            var template = new DataTemplate { VisualTree = text };
            return new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = template,
                Width = width
            };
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
                    var d = System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    if (d > 0m) return Pos;
                    if (d < 0m) return Neg;
                    return Zero;
                }
                catch
                {
                    return Zero;
                }
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;

            private static Brush FrozenBrush(string hex)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Freeze();
                return b;
            }
        }

        private sealed class LineIndentConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                var kind = value?.ToString() ?? "";
                var left = string.Equals(kind, "Detail", StringComparison.OrdinalIgnoreCase) ? 14.0 : 0.0;
                return new Thickness(left, 0, 8, 0);
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
                => Binding.DoNothing;
        }
    }

    internal sealed class GlProfitLossViewModel : ObservableObject, IAiContextProvider
    {
        private readonly FinancialsOptions _financialsOptions;
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private string _orgFilter = "";
        private bool _flipSign;
        private bool _hideZeroRows = true;
        private bool _canRefresh = true;
        private bool _isExporting;
        private bool _canExport;
        private string _errorMessage = "";
        private Visibility _errorVisibility = Visibility.Collapsed;
        private GlTableInfo? _selectedTable;
        private string _summaryRevenue = "";
        private string _summaryExpenses = "";
        private string _summaryNet = "";
        private string _summaryMargin = "";
        private PointCollection _netTrendPoints = new();
        private GlProfitLossService.BuildResult? _lastResult;

        public GlProfitLossViewModel(FinancialsOptions financialsOptions)
        {
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
        }

        public ObservableCollection<GlTableInfo> Tables { get; } = new();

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

        public bool FlipSign
        {
            get => _flipSign;
            set { _flipSign = value; OnPropertyChanged(); }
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
            get => !_isExporting && _canExport;
            set { _canExport = value; OnPropertyChanged(); }
        }

        public GlTableInfo? SelectedTable
        {
            get => _selectedTable;
            set { _selectedTable = value; OnPropertyChanged(); }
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

        public int? MaxPostedPeriod { get; private set; }

        public string PostingLagBanner
        {
            get
            {
                return FinancialPostingPeriodLabels.GlPostedThrough(MaxPostedPeriod);
            }
        }

        public Visibility PostingLagVisibility => string.IsNullOrEmpty(PostingLagBanner) ? Visibility.Collapsed : Visibility.Visible;

        public PointCollection NetTrendPoints
        {
            get => _netTrendPoints;
            set { _netTrendPoints = value; OnPropertyChanged(); }
        }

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
        }

        public void SetError(string message)
        {
            ErrorMessage = message ?? "";
            ErrorVisibility = string.IsNullOrWhiteSpace(ErrorMessage) ? Visibility.Collapsed : Visibility.Visible;
        }

        public void SetExporting(bool exporting)
        {
            _isExporting = exporting;
            OnPropertyChanged(nameof(CanExport));
        }

        public bool ReadFlipSignDefault()
        {
            var raw = _financialsOptions.PnLGlFlipSign;
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
        }

        public void ApplySummary(GlProfitLossService.BuildResult result)
        {
            _lastResult = result;
            var table = result.Table;
            var periodColumns = result.PeriodColumnNames ?? Array.Empty<string>();
            if (periodColumns.Length == 0)
                return;

            decimal SumRowRange(string lineItem)
            {
                foreach (DataRow r in table.Rows)
                {
                    if (!string.Equals(Convert.ToString(r["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                        continue;
                    decimal sum = 0m;
                    foreach (var col in periodColumns)
                    {
                        if (table.Columns.Contains(col) && r[col] is decimal d)
                            sum += d;
                    }
                    return sum;
                }
                return 0m;
            }

            var revenue = SumRowRange("Total Revenue");
            var expenses = SumRowRange("Total Expenses");
            var net = SumRowRange("Net Income");
            // Signed division: keeps margin sign correct whether FlipSign is on or off
            // (revenue and net pick up the same sign convention so the ratio is stable).
            var margin = Math.Abs(revenue) > 0.01m ? (decimal?)(net / revenue) : null;

            // D82 (Codex 20 Dec): signed, so Revenue - Expenses = Net on the cards under either sign setting. Net Income is
            // income rows + expense rows, so the expense card shows -(Total Expenses). Math.Abs turned a net -100 revenue
            // month into +100 while net and margin kept the sign.
            SummaryRevenue = revenue.ToString("C0", CultureInfo.CurrentCulture);
            SummaryExpenses = (-expenses).ToString("C0", CultureInfo.CurrentCulture);
            SummaryNet = net.ToString("C0", CultureInfo.CurrentCulture);
            SummaryMargin = margin.HasValue ? margin.Value.ToString("P1", CultureInfo.CurrentCulture) : "";
            MaxPostedPeriod = result.MaxPostedPeriod;
            OnPropertyChanged(nameof(MaxPostedPeriod));
            OnPropertyChanged(nameof(PostingLagBanner));
            OnPropertyChanged(nameof(PostingLagVisibility));
        }

        string IAiContextProvider.ProviderName => "Financials (Posted GL P&L)";

        bool IAiContextProvider.HasData => _lastResult != null;

        string IAiContextProvider.BuildContext()
        {
            var result = _lastResult;
            if (result == null)
                return "";

            var sb = new StringBuilder();
            sb.AppendLine($"Range: {FromDate:yyyy-MM-dd} to {ToDate:yyyy-MM-dd}; Org: {(string.IsNullOrWhiteSpace(OrgFilter) ? "all" : OrgFilter)}.");
            sb.AppendLine($"Revenue (range): {SummaryRevenue}; Expenses (range): {SummaryExpenses}; Net (range): {SummaryNet}; Margin: {SummaryMargin}.");
            if (result.MaxPostedPeriod.HasValue)
                sb.AppendLine($"Max posted GL period: {result.MaxPostedPeriod.Value}.");
            if (!string.IsNullOrWhiteSpace(PostingLagBanner))
                sb.AppendLine(PostingLagBanner);

            // Trend series (Batch 67). Same on-screen sparklines the user sees
            // — surfacing them in context lets AI answer "did GL net flip
            // negative in any month?" or "is posted revenue trending up?"
            // from the displayed data instead of writing a wide GLSummary
            // query the prompt should already know is slow. Trend arrays
            // live on the result; the Presenter caches them as _lastNetTrend
            // etc. on a sibling class but we read from the result here.
            AppendTrendBlock(sb, "Net trend", result.NetIncomeTrendValues, result.TrendLabels);
            AppendTrendBlock(sb, "Revenue trend", result.RevenueTrendValues, result.TrendLabels);
            AppendTrendBlock(sb, "Expense trend", result.ExpenseTrendValues, result.TrendLabels);

            // BuildContext stays scope-only: current filters, displayed totals,
            // posting status, and on-screen trend arrays.
            return sb.ToString();
        }

        string IAiContextProvider.BuildLocalContext() => ((IAiContextProvider)this).BuildContext();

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

    }
}

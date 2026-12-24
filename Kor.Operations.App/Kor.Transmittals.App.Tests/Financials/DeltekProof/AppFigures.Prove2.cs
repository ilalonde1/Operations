#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.PMTools.Inspections;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app's side of the secondary figures (row 10574, groups 2 of 2): the Overview's words and rates, the project page, the Executive
/// detail tables, the P&amp;L drill lists, the Staff Utilization calendar, the Workload Meeting and Inspections. As in the rest of
/// <see cref="AppFigures"/>, the screens' own services, rows, view models and, for the project page, the window itself. WRITES NOTHING:
/// the meeting store is only asked for its lists (EnsureTablesAsync is never called) and the panel is given a store that refuses.
/// DOES NOT COVER: which column of the XAML shows which figure, and the workbooks and the emailed report built from the same rows.
/// </summary>
internal static partial class AppFigures
{
    /// <summary>Row 10572: what the measured items look like today, written beside the kept read. A report, never a comparison.</summary>
    internal static readonly List<string> Measured = new();

    private static double? Ymd(DateTime? d) => d is DateTime v ? v.Year * 10000 + v.Month * 100 + v.Day : null;
    private static string One(string? s) => Prove2Raw.Clean(s);
    /// <summary>The figure at the end of each "name figure" part of a shown line such as "31-60 $1,234 | Over 60 12.3%".</summary>
    private static IEnumerable<(string Name, double? Value)> Parts(string line, char between = '|')
        => line.Split(between).Select(x => x.Trim()).Where(x => x.Contains(' ')).Select(x => (x[..x.LastIndexOf(' ')].Trim(), Shown(x[(x.LastIndexOf(' ') + 1)..])));

    private static async Task Prove2ScopeAsync(Figures f, string scope, FinancialsSnapshot snap, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var p = $"1 Overview / {scope} / ";
        var vm = Filled(snap, scope == "Hot list", odbc, fin);
        f.Put(p + "budget rates, KOR settings [$]", "fee per engineering hour", vm.EngRate);
        f.Put(p + "budget rates, KOR settings [$]", "fee per drafting hour", vm.DraftRate);
        f.Put(p + "budget rates, KOR settings [$]", "both together", vm.CombinedRate);
        f.Put(p + "budget rates, KOR settings [$]", "target fee per hour", vm.TargetBilling);
        Prove3Overview(f, scope, snap.Rows, vm, snap.LaborCodeNote);   // row 10574: the scope buttons, the labour code warning and the grid's colours
        f.One(p + "Jobs with hours left [n]", (double)snap.Headline.JobsWithHoursLeft);
        f.One(p + "Jobs over their hours [n]", (double)snap.Headline.JobsOverHours);
        f.One(p + "Jobs with no budget, not rated [n]", Shown(vm.PortfolioNoBudgetNote.Split(' ')[0]) ?? 0);
        var weeks = await new SqlFinancialPortfolioSnapshotStore(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb)
            .LoadSnapshotsAsync(DateTime.Today.AddDays(-7 * 12), scope == "Hot list" ? PortfolioSnapshotScope.Watchlist : PortfolioSnapshotScope.AllActive, ct);
        foreach (var w in weeks.TakeLast(12))   // the chart shows the last 12 (FinancialsViewModel)
        {
            var k = w.SnapshotDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            f.Put(p + "weekly trend, healthy [n]", k, (double)w.HealthyCount);
            f.Put(p + "weekly trend, watch [n]", k, (double)w.WatchCount);
            f.Put(p + "weekly trend, critical [n]", k, (double)w.CriticalCount);
            f.Put(p + "weekly trend, projects [n]", k, (double)w.TotalProjects);
        }
        foreach (var r in snap.Rows)
        {
            var k = r.Wbs1;
            f.Text(p + "grid Name [n]", k, One(r.Name));
            f.Text(p + "grid Phase [n]", k, One(r.Phase));
            f.Text(p + "grid Construction Type [n]", k, One(r.ConstructionType));
            f.Text(p + "grid Category [n]", k, One(r.ProjectCategory));
            f.Text(p + "grid Drafting Type [n]", k, One(r.DraftingType));
            f.Text(p + "grid Budget Src [n]", k, r.BudgetSource);
            var d = new ProjectFinancialDetailWindow.ProjectFinancialDetailVm(r);
            f.Put(p + "page Fixed Fee [$]", k, d.FixedFee);
            f.Put(p + "page Backlog [$]", k, d.BacklogDollars);
            f.Put(p + "page Backlog % [r]", k, d.BacklogPercent);
            f.Put(p + "page Hours Spent [h]", k, d.HoursSpent);
            f.Put(p + "page Hours Budgeted [h]", k, d.HoursBudgeted);
            f.Put(p + "page Hours Remaining [h]", k, d.HoursRemaining);
            f.Put(p + "page % Hours Spent [r]", k, d.PercentHoursSpent);
            foreach (var x in d.Disciplines)
            {
                f.Put(p + "page discipline hours [h]", k + "/" + x.Discipline, x.Hours);
                f.Put(p + "page discipline share [r]", k + "/" + x.Discipline, x.PercentOfTotal);
            }
        }
        await Prove2WorkloadAsync(f, scope, snap, odbc, fin, ct);
    }

    // ---------------------------------------------------------------- the project page, from the window itself
    /// <summary>Opens the project page (never shown) of every active job, reads its fee breakdown and team; on the hot list also opens
    /// each line's people and their days.</summary>
    private static void ProjectPages(Figures f, FinancialsSnapshot active, FinancialsSnapshot hot, ServiceProvider sp, Action<string> log)
    {
        Kor.Operations.Services.AppServices.Initialize(sp);
        const string p = "1 Overview / project page / ";
        var hotJobs = hot.Rows.Select(r => r.Wbs1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var failed = new List<string>();
        var apart = 0;
        UiThread.Run(async ui =>
        {
            if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };   // closing the first page ended the application (live run 1)
            if (!Application.Current!.Resources.Contains("UnpostedBillingCellStyle")) Application.Current.Resources.MergedDictionaries.Add(ProjectFinancialDetailWindowRenderTests.AppXamlResources());
            var queue = new Queue<FinancialsProjectRow>(active.Rows);
            await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ => { while (queue.TryDequeue(out var r)) await PageAsync(r); }));
        }, timeoutSeconds: 900);
        f.One(p + "pages whose breakdown could not be read [n]", (double)failed.Count);
        f.One(p + "pages whose total differs from the Overview [n]", (double)apart);
        foreach (var x in failed) log("    project page: " + x);

        async Task PageAsync(FinancialsProjectRow row)
        {
            var w = new ProjectFinancialDetailWindow(row);
            T Find<T>(string name) where T : class => (T)w.FindName(name);
            string Text(string name) => Find<TextBlock>(name).Text;
            async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { if (i > 6000) throw new TimeoutException("project page " + row.Wbs1); await Task.Delay(20); } }
            var job = row.Wbs1;
            await Until(() => Find<Border>("FeeBreakdownCard").Visibility == Visibility.Visible);
            if (Find<TextBlock>("FeeBreakdownError").Visibility == Visibility.Visible) { failed.Add(job + ": " + Text("FeeBreakdownError")); w.Close(); return; }
            foreach (var (section, list) in new[] { ("contract", "InitialPhasesList"), ("fixed extras", "FixedExtrasList"), ("tracked", "AbsorbedExtrasList"), ("hourly", "HourlyExtrasList") })
            {
                var lines = ((IEnumerable<FeeBreakdownRow>?)Find<ItemsControl>(list).ItemsSource)?.ToList() ?? new();
                foreach (var line in lines)
                {
                    var k = $"{job}/{section}/{line.Wbs2}/{line.Wbs3}";
                    f.Put(p + "fee line amount [$]", k, line.Fee != 0 ? line.Fee : line.Revenue);
                    f.Put(p + "fee line hours [h]", k, line.Hours);
                    f.Put(p + "fee line dollars per hour [$]", k, line.FeePerHour);
                    if (!hotJobs.Contains(job) || line.Hours == 0 || line.Wbs2.Length == 0) continue;
                    Call(w, "HourlyExtra_DrillDown", new Border { DataContext = line }, null);
                    await Until(() => line.IsDetailLoaded);
                    foreach (var person in line.EmployeeBreakdown.ToList())
                    {
                        var pk = $"{k}/{person.EmployeeCode}/{person.Category}";
                        f.Put(p + "person hours [h]", pk, person.Hours);
                        f.Put(p + "person first month [n]", pk, person.FirstEntry is DateTime a ? a.Year * 100 + a.Month : (double?)null);
                        f.Put(p + "person last month [n]", pk, person.LastEntry is DateTime b ? b.Year * 100 + b.Month : (double?)null);
                        var name = new TextBlock { DataContext = person };
                        _ = new Border { DataContext = line, Child = name };
                        Call(w, "EmployeeEntry_DrillDown", name, null);
                        await Until(() => person.IsDetailLoaded);
                        foreach (var m in person.MonthGroups)
                        {
                            var month = m.Days.First().Date is DateTime d ? d.ToString("yyyyMM", CultureInfo.InvariantCulture) : "no date";
                            f.Put(p + "person month hours [h]", pk + "/" + month, m.TotalHours);
                            foreach (var g in m.Days.GroupBy(x => x.Date?.Date))
                            {
                                var day = pk + "/" + (g.Key is DateTime dd ? dd.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "no date");
                                f.Put(p + "person day hours [h]", day, g.Sum(x => x.Hours));
                                f.Put(p + "person day overtime [h]", day, g.Sum(x => x.OvtHrs));
                            }
                        }
                    }
                }
                if (lines.Count == 0) continue;
                if (section != "tracked") f.Put(p + "subtotals, dollars [$0]", $"{job}/{section}", Shown(Text(section switch { "contract" => "InitialContractSubtotal", "fixed extras" => "FixedExtrasSubtotal", _ => "HourlyExtrasSubtotal" })));
                f.Put(p + "subtotals, hours [h]", $"{job}/{section}", Shown(Text(section switch { "contract" => "InitialContractHrsSubtotal", "fixed extras" => "FixedExtrasHrsSubtotal", "tracked" => "AbsorbedExtrasHrsSubtotal", _ => "HourlyExtrasHoursTotal" })));
            }
            f.Put(p + "subtotals, dollars [$0]", $"{job}/fixed fee total", Shown(Text("FixedFeeTotal")));
            f.Put(p + "subtotals, hours [h]", $"{job}/fixed fee total", Shown(Text("FixedFeeHrsTotal")));
            var total = Text("GrandTotal");
            var overview = (double)typeof(ProjectFinancialDetailWindow).GetField("_projectTotalFee", Any)!.GetValue(w)!;
            if (DiffersFromTheOverview(total, overview)) { apart++; log($"    project page {job}: {total}; the Overview's {overview.ToString("N2", CultureInfo.InvariantCulture)}"); }
            f.Put(p + "subtotals, dollars [$0]", $"{job}/total project value", Shown(total.Split("  (")[0]));
            f.Put(p + "subtotals, hours [h]", $"{job}/total project value", Shown(Text("GrandTotalHours")));
            if (Shown(Text("FixedFeeHrsTotal")) > 0) f.Put(p + "totals, dollars per hour [$0]", $"{job}/fixed fee total", Shown(Text("FixedFeePerHrTotal")));
            if (Shown(Text("GrandTotalHours")) > 0) f.Put(p + "totals, dollars per hour [$0]", $"{job}/total project value", Shown(Text("GrandTotalFeePerHr")));

            Call(w, "TeamBreakdownExpander_Expanded", null, null);
            await Until(() => Find<TextBlock>("TeamBreakdownStatus").Text != "Loading team breakdown...");
            var status = Text("TeamBreakdownStatus");
            if (status.StartsWith("Unable", StringComparison.Ordinal)) throw new InvalidOperationException(job + ": " + status);
            foreach (var t in (IEnumerable<ProjectFinancialDetailWindow.TeamMemberHoursRow>)typeof(ProjectFinancialDetailWindow).GetField("_teamRows", Any)!.GetValue(w)!)
            {
                f.Put(p + "team hours [h]", $"{job}/{t.EmployeeName}", t.TotalHours);
                f.Put(p + "team share [r]", $"{job}/{t.EmployeeName}", t.PercentOfProject);
            }
            w.Close();
        }
    }

    /// <summary>True when the page's total and the Overview's are not the same whole dollar (third review, 2-21c). It was read from the words
    /// "(Overview:", which the page writes only from a dollar up. DOES NOT SEE a difference that both round away: the page keeps no cents.</summary>
    internal static bool DiffersFromTheOverview(string pageTotal, double overview) => Shown(pageTotal.Split("  (")[0]) is not double page || !Figures.SameAsShown(page, overview, 0);

    // ---------------------------------------------------------------- Executive detail tables
    private static async Task ExecutiveDetailsAsync(Figures f, string scope, FinancialsSnapshot snap, ExecutiveSummaryDeltekData d, CancellationToken ct)
    {
        var weekly = (await new SqlFinancialPortfolioSnapshotStore(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb)
            .LoadSnapshotsAsync(DateTime.Now.Date.AddDays(-7 * 12), scope == "Hot list" ? PortfolioSnapshotScope.Watchlist : PortfolioSnapshotScope.AllActive, ct))
            .Select(r => new PortfolioTrendPoint(r.SnapshotDate, r.HealthyCount, r.WatchCount, r.CriticalCount, r.TotalProjects)).ToArray();
        var result = ExecutiveSummaryService.Build(snap, weekly, null, d);
        var fw = "2 Executive / firm-wide / detail ";
        var p = $"2 Executive / {scope} / detail ";
        ExecutiveKpi K(string title) => result.Kpis.Single(k => k.Title == title);
        MetricDetailVm Of(ExecutiveKpi k) => new(MetricKind.Kpi, k.Title, k.ValueText, k.SubText, k.StatusMessage, projectDrilldownRows: k.ProjectDrilldownRows, cashHistoryRows: k.CashHistoryRows,
            cashAccountRows: k.CashAccountRows, arOutstandingRows: k.ArOutstandingRows, arInvoiceRows: k.ArInvoiceRows, backlogRows: k.BacklogRows, billingsRows: k.BillingsRows,
            budgetBurnRows: k.BudgetBurnRows, deliveryRiskRows: k.DeliveryRiskRows, utilizationRows: k.UtilizationRows);
        static string Bucket(DateTime? due, DateTime? issued, int days) => due is null && issued is null ? "undated" : days <= 30 ? "0-30" : days <= 60 ? "31-60" : days <= 90 ? "61-90" : "90+";
        void Summary(string group, string line, params string[] percents)
        {
            foreach (var (name, value) in Parts(line)) f.Put(group + (percents.Contains(name) ? " share [%1]" : " [$0]"), name, value);
        }
        if (scope == "Hot list")
        {
            var ar = K("AR Outstanding");
            foreach (var r in ar.ArOutstandingRows!)
            {
                f.Put(fw + "AR by job, oldest invoice date [n]", r.Wbs1, Ymd(r.OldestInvoiceDate));
                f.Text(fw + "AR by job, name [n]", r.Wbs1, One(r.ProjectName));
                f.Text(fw + "AR by job, PM [n]", r.Wbs1, One(r.Pm));
            }
            foreach (var r in ar.ArInvoiceRows!)
            {
                var k = $"{r.Wbs1}/{r.Invoice}/{Bucket(r.DueDate, r.InvoiceDate, r.DaysPastDue)}";
                f.Put(fw + "invoice, invoice date [n]", k, Ymd(r.InvoiceDate));
                f.Put(fw + "invoice, due date [n]", k, Ymd(r.DueDate));
                f.Put(fw + "invoice, age in days [n]", k, (double)r.DaysPastDue);
                f.Put(fw + "invoice, balance [$]", k, r.Balance);
                f.Text(fw + "invoice, client [n]", k, One(new Kor.Operations.Financials.ArInvoiceRowVm(r.Wbs1, r.ProjectName, r.Pm, r.Invoice, r.ClientId, r.ClientName, r.InvoiceDate, r.DueDate, r.DaysPastDue, r.Balance).ClientDisplay));
            }
            Summary(fw + "AR summary line", Of(ar).ArAgingSummaryText, "Over 60");
            foreach (var r in K("AR > 60 Days").ArOutstandingRows!) f.Put(fw + "AR over 60 by job [$]", r.Wbs1, r.Total);
            foreach (var r in K("AR > 60 Days").ArInvoiceRows!) f.Put(fw + "AR over 60 by invoice [$]", $"{r.Wbs1}/{r.Invoice}/{Bucket(r.DueDate, r.InvoiceDate, r.DaysPastDue)}", r.Balance);
            foreach (var h in K("Cash Position").CashHistoryRows!)
            {
                f.Put(fw + "cash month-ends, CAD column [$]", h.Period, h.Cad);
                f.Put(fw + "cash month-ends, USA column [$]", h.Period, h.Usa);
                f.Put(fw + "cash month-ends, BCC column [$]", h.Period, h.Bcc);
            }
            foreach (var a in K("Cash Position").CashAccountRows!) f.Text(fw + "cash by account, currency [n]", $"{a.Account}/{a.Org}", a.CurrencyCode);
            foreach (var r in K("Utilization").UtilizationRows!)
            {
                f.Put(fw + "utilization by job, non-billable [h]", r.Wbs1, r.NonBillableHours);
                f.Put(fw + "utilization by job, % [r]", r.Wbs1, r.UtilizationPct);
            }
            foreach (var (name, value) in Parts(Of(K("Utilization")).UtilizationSummaryText.Replace(" hrs", "", StringComparison.Ordinal)))
                f.Put(fw + (name.StartsWith("Firmwide", StringComparison.Ordinal) ? "utilization line, share [%1]" : "utilization line, hours [h]"), name, value);
        }
        foreach (var r in K("Projects Over Budget").ProjectDrilldownRows!)
        {
            f.Put(p + "over budget, engineering used [r]", r.Wbs1, r.PercentEngUsed);
            f.Put(p + "over budget, % billed [r]", r.Wbs1, r.PercentBilledWithUnposted);
        }
        foreach (var r in K("Backlog").BacklogRows!)
        {
            f.Put(p + "backlog, Fee [$]", r.Wbs1, r.Fee);
            f.Put(p + "backlog, Billed [$]", r.Wbs1, r.FeeBilledWithUnposted);
            f.Put(p + "backlog, % billed [r]", r.Wbs1, r.PercentBilledWithUnposted);
        }
        Summary(p + "backlog line", Of(K("Backlog")).BacklogSummaryText, "Top 5 concentration");
        foreach (var r in K("Billings To Date").BillingsRows!)
        {
            f.Put(p + "billings, Fee [$]", r.Wbs1, r.Fee);
            f.Put(p + "billings, % billed [r]", r.Wbs1, r.PercentBilledWithUnposted);
        }
        Summary(p + "billings line", Of(K("Billings To Date")).BillingsSummaryText, "Top 5 concentration");
        var risk = K("Portfolio Delivery Risk");
        foreach (var r in risk.DeliveryRiskRows!)
        {
            f.Text(p + "delivery risk, level [n]", r.Wbs1, r.DeliveryRisk);
            f.Text(p + "delivery risk, budget status [n]", r.Wbs1, r.BudgetStatus);
            f.Put(p + "delivery risk, engineering used [r]", r.Wbs1, r.PercentEngUsed);
            f.Put(p + "delivery risk, engineering hours remaining [h]", r.Wbs1, r.RemainingHours);
        }
        f.One(p + "delivery risk, rows listed [n]", (double)risk.DeliveryRiskRows!.Count);
        // Row 10574: the screen names the third count in full; the comparison keeps its key, "Over budget" (the count is the same one).
        foreach (var (name, value) in Parts(Of(risk).DeliveryRiskSummaryText)) f.Put(p + "delivery risk line [n]", name == MetricDetailVm.DeliveryRiskOverLabel ? "Over budget" : name, value);

        // The alert's own table is there only while the alert fires.
        var burn = result.Alerts.SingleOrDefault(a => a.Title.StartsWith("Billing Lagging", StringComparison.Ordinal));
        foreach (var name in new[] { "Hours [h]", "Budget [h]", "% used [r]", "Remaining [h]" })
        {
            if (burn is null) f.One(p + "budget burn, " + name, (double?)null);
            else foreach (var r in burn.BudgetBurnRows!) f.Put(p + "budget burn, " + name, r.Wbs1, name[0] switch { 'H' => r.EngHours, 'B' => r.EngBudget, '%' => r.PercentUsed, _ => r.RemainingHours });
        }

        MetricDetailVm Trend(ExecutiveTrend t) => new(MetricKind.Trend, t.Title, t.ValueText, "", t.StatusMessage, trendValues: t.Values, trendPayerRows: t.TrendPayerRows, deliveryRiskRows: t.DeliveryRiskRows);
        foreach (var t in result.Trends)
        {
            var name = t.Title.StartsWith("Billings", StringComparison.Ordinal) ? "invoiced trend" : t.Title.StartsWith("AR", StringComparison.Ordinal) ? "AR trend" : "critical trend";
            var vm = Trend(t);
            foreach (var (part, value) in Parts(vm.TrendHint, '•')) f.Put(p + "trend lines, lowest, highest and points [$0]", $"{name}/{part}", value);
            f.Put(p + "trend lines, lowest, highest and points [$0]", $"{name}/Latest", Shown(vm.TrendStats));
            if (name == "critical trend")
            {
                foreach (var w in weekly) f.Put(p + "critical trend [n]", w.SnapshotDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture), (double)w.CriticalCount);
                f.One(p + "critical trend, latest as shown [n]", Shown(t.ValueText));
                foreach (var r in t.DeliveryRiskRows!) f.Put(p + "critical trend, jobs listed [n]", r.Wbs1, 1.0);
                f.Declare(p + "critical trend, jobs listed [n]");
                Measured.Add($"{scope}: Portfolio Delivery Risk tile {risk.ValueText}, {risk.DeliveryRiskRows!.Count} rows; critical trend tile {t.ValueText}, {t.DeliveryRiskRows!.Count} rows; {One(t.StatusMessage)}");
                continue;
            }
            foreach (var r in t.TrendPayerRows!.Where(r => Math.Abs(r.BilledAmount ?? 0) > 0.004 || Math.Abs(r.ArOutstandingAmount ?? 0) > 0.004))
            {
                f.Put(p + name + " rows, invoiced [$]", r.Wbs1, r.BilledAmount);
                f.Put(p + name + " rows, AR [$]", r.Wbs1, r.ArOutstandingAmount);
                f.Put(p + name + " rows, AR/Invoiced [%1]", r.Wbs1, Shown(TrendPayerRowVm.Ratio(r.ArOutstandingAmount, r.BilledAmount)));
                f.Text(p + name + " rows, Deltek name [n]", r.Wbs1, One(r.PayerName));
            }
            Summary(p + name + " line", vm.TrendPayerSummaryText, "AR/Invoiced", "AR/Invoiced of these projects");
            if (name != "invoiced trend") continue;
            var status = t.StatusMessage.Split("  •  ");
            var top = status.SingleOrDefault(s => s.StartsWith("Top collection risk:", StringComparison.Ordinal));
            var open = top?.LastIndexOf(" (", StringComparison.Ordinal) ?? 0;
            f.Text(p + "top collection risk, job [n]", "", One(top?["Top collection risk:".Length..open]));
            f.Put(p + "top collection risk [$0]", "over 90 days", Shown(top?[open..].Split("over 90")[0].Replace("(", "", StringComparison.Ordinal)));
            f.Put(p + "top collection risk [$0]", "owing", Shown(top?[open..].Split("old,")[1].Replace(")", "", StringComparison.Ordinal)));
            var none = status.SingleOrDefault(s => s.Contains("no positive billing in", StringComparison.Ordinal));
            f.Put(p + "open AR with no billing in 3 periods [$0]", "projects", none is null ? 0.0 : Shown(none.Split(' ')[0]));
            f.Put(p + "open AR with no billing in 3 periods [$0]", "amount", none is null ? 0.0 : Shown(none.Split('(')[2].Split(')')[0]));
        }
    }

    // ---------------------------------------------------------------- P&L drill lists
    private static async Task DrillsAsync(Figures f, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var today = DateTime.Today;
        var svc = new BilledFinancialsService(odbc, fin);
        var (from, to) = BilledDefault(fin);
        var months = new[] { to.AddDays(1 - to.Day), to.AddDays(1 - to.Day).AddMonths(-1) }.Select(m => m.Year * 100 + m.Month).ToArray();
        var gate = new SemaphoreSlim(6);
        async Task<T> Gated<T>(Func<Task<T>> read) { await gate.WaitAsync(ct); try { return await read(); } finally { gate.Release(); } }
        foreach (var org in new[] { "CAD", "USA", "BCC", "" })
        {
            var p = $"3 Billed P&L / {(org.Length == 0 ? "All orgs" : org)} / drill ";
            var r = await svc.BuildAsync(from, to, org.Length == 0 ? null : org, true, ct);
            var asked = r.Lines.Where(l => l.RowKind == "Detail").SelectMany(l => months.Select(m => (l.Section, Account: l.Account!, Month: m))).ToList();
            var got = await Task.WhenAll(asked.Select(a => Gated(() => svc.LoadLedgerTransactionsAsync(a.Account, a.Month, org.Length == 0 ? null : org, a.Section, ct))));
            foreach (var (a, rows) in asked.Zip(got).Where(x => x.Second.Count > 0))
                Drill(f, p, $"{a.Section}/{a.Account}/{a.Month}", rows.Select(t => (t.Source, t.DocumentNo, t.Account, t.TransType, t.Counterparty, t.Amount, t.EntryCount)));
            foreach (var (a, rows) in asked.Zip(got).Where(x => x.Second.Count > 0))   // row 10574: the Date column of the list
                DrillDates(f, p, $"{a.Section}/{a.Account}/{a.Month}", rows.Select(t => (t.Source, t.DocumentNo, t.Account, t.TransType, t.TransDate)));
        }
        var gl = new GlProfitLossService(odbc, fin);
        var table = GlProfitLossService.DefaultTable(await gl.GetTablesAsync(ct))!.TableNo;
        foreach (var org in new[] { "CAD", "USA", "" })
        {
            var p = $"3 GL P&L / {(org.Length == 0 ? "All orgs" : org)} / drill ";
            var orgOrAll = org.Length == 0 ? null : org;
            var r = await gl.BuildProfitLossAsync(table, new DateTime(today.Year, today.Month, 1).AddMonths(-1), today, orgOrAll, flipSign: true, true, ct);
            var asked = r.Table.Rows.Cast<DataRow>().Where(x => (string)x["RowKind"] == "Detail" && x["LineGroupCode"] is short)
                .SelectMany(x => r.Periods.Select((m, i) => (Code: (short)x["LineGroupCode"], Month: m, Cell: x[r.PeriodColumnNames[i]] is decimal c ? c : 0m))).DistinctBy(x => (x.Code, x.Month)).ToList();
            var got = await Task.WhenAll(asked.Select(a => Gated(() => gl.LoadLineItemTransactionsAsync(table, a.Code, a.Month, orgOrAll, true, ct))));
            // Every line asked, those with no ledger row behind them included (third review, P6).
            var ties = TiesOf(asked.Zip(got).Select(x => ($"{x.First.Code}/{x.First.Month}", x.Second, x.First.Cell)));
            foreach (var (a, rows) in asked.Zip(got).Where(x => x.Second.Count > 0))
            {
                var k = $"{a.Code}/{a.Month}";
                Drill(f, p, k, rows.Select(t => (t.Source, t.DocumentNo, t.Account, t.TransType, t.Counterparty, t.Amount, t.EntryCount)));
                var tie = GlProfitLossService.TieToPostedLine(rows, a.Cell);
                f.Put(p + "posted line [$]", k, tie.PostedLine);
                f.Put(p + "not yet posted [$]", k, tie.NotYetPosted);
                // Row 10574: the Date column of the list, and how many of its entries are marked as not yet in the posted GL.
                DrillDates(f, p, k, rows.Select(t => (t.Source, t.DocumentNo, t.Account, t.TransType, t.TransDate)));
                f.Put(p + "not yet posted, entries [n]", k, (double)tie.NotYetPostedRows);
            }
            foreach (var (k, tie) in ties.Where(t => !t.Tie.Explained)) Measured.Add($"GL drill not explained, {(org.Length == 0 ? "All orgs" : org)} {k}: {tie.Summary}");
            Ties(f, p, ties);

            // The list a total opens: the view's own rows over the default range.
            var (gf, gt) = GlDefault(fin);
            var full = await gl.BuildProfitLossAsync(table, gf, gt, orgOrAll, flipSign: true, true, ct);
            var presenter = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossPresenter));
            typeof(GlProfitLossPresenter).GetField("_lastResult", Any)!.SetValue(presenter, full);
            double count = 0, sum = 0;
            void Contributors() => UiThread.Run(_ =>
            {
                var view = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossView));
                typeof(GlProfitLossView).GetField("_postedDrillPresenter", Any)!.SetValue(view, presenter);
                foreach (var total in new[] { "Total Revenue", "Total Expenses", "Net Income" })
                {
                    var rows = ((System.Collections.IEnumerable)Call(view, "ContributorRows", "GrandTotal", total, "", null)!).Cast<object>().ToList();
                    count = rows.Count;
                    sum = rows.Sum(x => (double)(decimal)x.GetType().GetProperty("CurrentRaw")!.GetValue(x)!);
                    f.Put(p + "contributing lines listed [n]", total, count);
                    f.Put(p + "contributing lines, Current [$]", total, sum);
                }
                return Task.CompletedTask;
            });
            Contributors();
        }

        // Row 10572 (5): a range ending in a month not begun, as the tab's own table and label give it.
        foreach (var (a, b) in new[] { (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 31)), (new DateTime(today.Year + 1, 1, 1), new DateTime(today.Year + 1, 3, 31)), (new DateTime(today.Year, today.Month, 1), new DateTime(today.Year + 1, 1, 31)) })
        {
            var r = await svc.BuildAsync(a, b, null, true, ct);
            var presenter = RuntimeHelpers.GetUninitializedObject(typeof(BilledFinancialsPresenter));
            typeof(BilledFinancialsPresenter).GetField("_financialsOptions", Any)!.SetValue(presenter, fin);
            var t = (DataTable)Call(presenter, "BuildDataTable", r)!;
            var row = t.Rows.Cast<DataRow>().Single(x => (string)x["RowKind"] == "GrandTotal" && (string)x["LineItem"] == "Total Revenue");
            var vm = new BilledFinancialsViewModel(fin);
            vm.ApplySummary(r, null);
            string S(string c) => row[c] is decimal v ? v.ToString("N0", CultureInfo.InvariantCulture) : "(blank)";
            Measured.Add($"Billed P&L {a:yyyy-MM} to {b:yyyy-MM}, Total Revenue: Current {S("Current")}, Prior {S("Prior")}, MoM {S("MoM")}, YTD {S("YTD")}, TTM {S("TTM")}; cells {string.Join(" ", r.PeriodColumnNames.Select(c => c + "=" + S(c)))}; card {vm.SummaryRevenue}; label: {vm.AsOfLabel}");
        }
    }

    /// <summary>Each line of the statement tied to its ledger rows as the app ties it. A line with no rows is tied too when its posted figure is a
    /// cent or more; with neither rows nor a figure there is no line to tie.</summary>
    internal static List<(string Line, GlProfitLossService.PostedTie Tie)> TiesOf(IEnumerable<(string Line, IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow> Rows, decimal Cell)> lines)
        => lines.Where(l => l.Rows.Count > 0 || Math.Abs(l.Cell) >= 0.01m).Select(l => (l.Line, GlProfitLossService.TieToPostedLine(l.Rows, l.Cell))).ToList();

    /// <summary>What the drill's title says of each line: the amount it calls not explained by posting order (0 when it ties), and how many.</summary>
    internal static void Ties(Figures f, string p, IReadOnlyList<(string Line, GlProfitLossService.PostedTie Tie)> ties)
    {
        foreach (var (line, tie) in ties) f.Put(p + "amount not explained by posting order [$]", line, tie.Explained ? 0m : tie.LedgerTotal - tie.PostedLine);
        f.One(p + "lines not explained by posting order [n]", (double)ties.Count(t => !t.Tie.Explained));
    }

    private static void Drill(Figures f, string p, string key, IEnumerable<(string Source, string Doc, string Account, string Type, string Party, decimal Amount, int Entries)> rows)
    {
        var list = rows.ToList();
        f.Put(p + "total [$]", key, list.Sum(r => r.Amount));
        f.Put(p + "entries [n]", key, (double)list.Sum(r => r.Entries));
        f.Put(p + "rows listed [n]", key, (double)list.Count);
        foreach (var g in list.GroupBy(r => DocumentKey(key, r.Source, r.Doc, r.Account, r.Type), StringComparer.OrdinalIgnoreCase))
        {
            f.Put(p + "by document [$]", g.Key, g.Sum(r => r.Amount));
            foreach (var who in g.Select(r => One(r.Party)).Distinct(StringComparer.OrdinalIgnoreCase)) f.Text(p + "counterparty [n]", g.Key, who);
        }
    }

    // ---------------------------------------------------------------- Staff Utilization: the calendar, the weeks of one job
    private static void StaffCalendar(Figures f, ServiceProvider sp, DeltekOdbcOptions odbc, IReadOnlyList<StaffUtilizationRow> staff)
    {
        const string p = "8 Staff Utilization / calendar / ", q = "8 Staff hours detail / 12 weeks / ";
        var today = DateTime.Today;
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        foreach (var person in staff)
        {
            var id = person.EmployeeId;
            var panel = RuntimeHelpers.GetUninitializedObject(typeof(CalendarHeatmapPanel));
            typeof(CalendarHeatmapPanel).GetField("_staff", Any)!.SetValue(panel, person);
            typeof(CalendarHeatmapPanel).GetField("_odbcOptions", Any)!.SetValue(panel, odbc);
            foreach (var (day, entries) in (Dictionary<DateTime, List<DayProjectEntry>>)Call(panel, "ReadDays", today.AddDays(-364), StaffUtilizationPeriod.EndBefore(today))!)
            {
                var cell = new CalendarDayCell();
                cell.Fill(entries, 1);
                var k = $"{id}/{day:yyyyMMdd}";
                f.Put(p + "day hours [h]", k, cell.TotalHours);
                f.Put(p + "day billable % [r]", k, cell.BillablePctLabel.StartsWith((char)0x2014) ? (double?)null : cell.BillablePct);
                f.Put(p + "day billable hours [h]", k, entries.Sum(e => e.BillableHours));
                f.Put(p + "day jobs behind '+N more' [n]", k, Shown(cell.OverflowLabel) ?? 0);
                foreach (var e in entries) { f.Put(p + "day hours by job [h]", k + "/" + e.Wbs1, e.Hours); f.Put(p + "day job is overhead [n]", k + "/" + e.Wbs1, e.IsOverhead ? 1.0 : 0.0); }
            }

            var detail = RuntimeHelpers.GetUninitializedObject(typeof(StaffHoursDetailWindow));
            typeof(StaffHoursDetailWindow).GetField("_staff", Any)!.SetValue(detail, person);
            typeof(StaffHoursDetailWindow).GetField("_odbcOptions", Any)!.SetValue(detail, odbc);
            var (start, end) = StaffHoursDetailWindow.PeriodOf(person);
            f.Put(q + "weeks listed [n]", id, (double)((List<WeekDetailRow>)Call(detail, "LoadWeekRows", cn, start, end)!).Count);
            foreach (var job in (List<ProjectDetailRow>)Call(detail, "LoadProjectRows", cn, start, end)!)
            {
                var k = $"{id}/{job.Wbs1}";
                f.Text(q + "job Name [n]", k, One(job.ProjectName));
                f.Text(q + "job Phase [n]", k, One(job.Phase));
                f.Put(q + "job Total [h]", k, job.TotalHrs);
                var drill = RuntimeHelpers.GetUninitializedObject(typeof(ProjectWeekDrillDownWindow));
                typeof(ProjectWeekDrillDownWindow).GetField("_project", Any)!.SetValue(drill, job);
                typeof(ProjectWeekDrillDownWindow).GetField("_staff", Any)!.SetValue(drill, person);
                typeof(ProjectWeekDrillDownWindow).GetField("_odbcOptions", Any)!.SetValue(drill, odbc);
                foreach (var w in (List<WeekDetailRow>)Call(drill, "LoadWeekRowsForProject", cn, start, end)!)
                {
                    f.Put(q + "one job's weeks, Regular [h]", $"{k}/{w.WeekStart:yyyy-MM-dd}", w.RegHrs);
                    f.Put(q + "one job's weeks, Overtime [h]", $"{k}/{w.WeekStart:yyyy-MM-dd}", w.OvtHrs);
                    f.Put(q + "one job's weeks, Total [h]", $"{k}/{w.WeekStart:yyyy-MM-dd}", w.TotalHrs);
                }
            }
        }
    }

    // ---------------------------------------------------------------- Workload Meeting
    private static async Task Prove2WorkloadAsync(Figures f, string scope, FinancialsSnapshot snap, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var svc = new FinancialsService(odbc, fin);
        var store = new SqlWorkloadMeetingStore(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb);
        var meeting = (await store.GetAllMeetingsAsync(ct))[0];   // the one the window opens on
        var meetingJobs = await store.GetProjectsForMeetingAsync(meeting.Id, ct);
        var deadlines = await svc.GetDeadlinesAsync(ct);
        var drafters = await svc.GetRecentDraftersAsync(PmToolsViewModel.RecentDraftersDays, ct);
        UiThread.Run(async dispatcher =>
        {
            var vm = new PmToolsViewModel(svc, (_, _, _) => Task.FromResult(snap));
            await vm.ReloadAsync(forceRefresh: true);
            if (!string.IsNullOrEmpty(vm.ErrorMessage)) throw new InvalidOperationException(vm.ErrorMessage);
            var panel = new WorkloadMeetingPanelViewModel(System.Reflection.DispatchProxy.Create<IWorkloadMeetingStore, RefusingStore>(), "", Microsoft.Extensions.Logging.Abstractions.NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
            foreach (var j in meetingJobs) panel.CurrentProjects.Add(j);
            panel.SetDeadlines(deadlines);
            // WorkloadMeetingWindow.SyncMeetingPrioritiesToRows, less the notes.
            var set = meetingJobs.GroupBy(j => j.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Priority, StringComparer.OrdinalIgnoreCase);
            foreach (var r in vm.ProjectRows)
            {
                r.NextDeadline = panel.NextDeadlineFor(r.Wbs1);
                r.PastNotCompletedCount = panel.PastNotCompletedFor(r.Wbs1);
                r.MeetingPriority = set.GetValueOrDefault(r.Wbs1);
            }
            foreach (var g in vm.PmGroups) g.RecomputePrioritised();

            var w = $"8 Workload Meeting / {scope} / ";
            f.Put(w + "budget rates, KOR settings [$]", "Eng", vm.EngRate);
            f.Put(w + "budget rates, KOR settings [$]", "Draft", vm.DraftRate);
            f.Put(w + "budget rates, KOR settings [$]", "Combined", vm.CombinedRate);
            f.Put(w + "budget rates, KOR settings [$]", "Target $/hr", vm.TargetBilling);
            foreach (var g in vm.PmGroups)
            {
                f.Put(w + "PM group prioritised jobs [n]", g.PmName, (double)g.PrioritisedCount);
                f.Put(w + "PM group prioritised fee [$]", g.PmName, g.PrioritisedFee);
                f.Put(w + "PM group prioritised unbilled [$]", g.PmName, g.PrioritisedUnbilled);
            }
            foreach (var r in vm.ProjectRows)
            {
                var k = r.Wbs1;
                f.Put(w + "job % of Orig [r]", k, r.PercentBilledOfOriginalText == "-" ? (double?)null : r.PercentBilledOfOriginal);
                f.Put(w + "job Next Due date [n]", k, Ymd(r.NextDeadline?.Date));
                f.Text(w + "job Next Due deliverable [n]", k, One(r.NextDeadline?.What));
                f.Put(w + "job past, not completed [n]", k, (double)r.PastNotCompletedCount);
                f.Put(w + "job Priority [n]", k, (double)r.MeetingPriority);
                f.Text(w + "job Phase [n]", k, One(r.Phase));
                f.Text(w + "job CAD/Revit [n]", k, One(r.DraftingSoftware));
                f.Text(w + "job Drafting Mgr [n]", k, One(r.DraftingManager));
                f.Put(w + "job Eng hours [h]", k, r.EngHrs);
                f.Put(w + "job Eng budget [h]", k, r.EngBudget);
                f.Put(w + "job Eng % [r]", k, r.EngPercentText == "—" ? (double?)null : r.EngPercent);
                f.Put(w + "job Eng remaining [h]", k, r.RemainingEngText == HoursLeftOver.NoBudgetText ? (double?)null : r.RemainingEngHours);
                f.Put(w + "job Draft hours [h]", k, r.DraftHrs);
                f.Put(w + "job Draft budget [h]", k, r.DraftBudget);
                f.Put(w + "job Draft % [r]", k, r.DraftPercentText == "—" ? (double?)null : r.DraftPercent);
                f.Put(w + "job Draft remaining [h]", k, r.RemainingDraftText == HoursLeftOver.NoBudgetText ? (double?)null : r.RemainingDraftHours);
                f.Put(w + "job Insp hours [h]", k, r.InspHrs);
                f.Put(w + "job # Insp [n]", k, (double)r.TotalInspections);
                f.Put(w + "job # Insp last month [n]", k, (double)r.LastMonthInspections);
            }
            Prove3Workload(f, w, vm.ProjectRows);   // row 10574: each job's delivery risk and budget tooltip
            vm.GroupByDraftingManager = true;
            foreach (var g in vm.PmGroups) { f.Put(w + "drafting manager group jobs [n]", g.PmName, (double)g.ProjectCount); f.Put(w + "drafting manager group fee [$]", g.PmName, g.TotalFee); }
            vm.SetRecentDrafters(drafters);
            vm.GroupByDrafter = true;
            foreach (var g in vm.PmGroups) { f.Put(w + "drafter group jobs [n]", g.PmName, (double)g.ProjectCount); f.Put(w + "drafter group unbilled [$]", g.PmName, g.TotalUnbilled); }
            foreach (var (job, names) in drafters) foreach (var name in names) f.Text(w + "drafters of the last 4 weeks [n]", job, One(name));
            if (scope != "Hot list") return;

            const string t = "8 Workload Meeting / top list / ";
            var rows = vm.ProjectRows.ToDictionary(r => r.Wbs1, StringComparer.OrdinalIgnoreCase);
            var others = await svc.GetJobNamesAsync(meetingJobs.Select(j => j.Wbs1).Where(j => !rows.ContainsKey(j)).ToList(), ct);
            panel.RefreshPriorityProjects(j => rows.TryGetValue(j, out var r) ? (r.Name, r.Pm, r.DraftingManager) : others.TryGetValue(j, out var o) ? (o.Name, o.Pm, o.DraftingManager) : (null, null, null));
            foreach (var chip in panel.PriorityChips) f.Put(t + "jobs at each priority [n]", "P" + chip.Priority, (double)chip.Count);
            foreach (var r in panel.PriorityProjects.Where(r => r.Priority > 0)) { f.Text(t + "job name [n]", r.Wbs1, One(r.ProjectName)); f.Text(t + "job PM [n]", r.Wbs1, One(r.PmName)); f.Text(t + "job drafting manager [n]", r.Wbs1, One(r.DraftingManagerName)); }
            foreach (var n in panel.LookAheadChoices)
            {
                panel.LookAheadWeeks = n == 2 ? 2 : n;
                f.Declare(t + "due in the window, date [n]");
                foreach (var r in panel.DueProjects) f.Put(t + "due in the window, date [n]", $"{n} weeks/{r.Wbs1}", Ymd(r.NextDeadline!.Date));
                f.Put(t + "due later [n]", $"{n} weeks", Shown(panel.LaterThanWindowText.Split(' ')[0]) ?? 0);
            }
            f.One(t + "no deadline, count as shown [n]", Shown(panel.NoDeadlineTitle[panel.NoDeadlineTitle.LastIndexOf('(')..].Replace("(", "", StringComparison.Ordinal).Replace(")", "", StringComparison.Ordinal)));
            foreach (var r in panel.NoDeadlineProjects) f.Put(t + "no deadline, jobs [n]", r.Wbs1, 1.0);
        }, timeoutSeconds: 300);
    }

    /// <summary>The panel is given its rows; anything it would ask of or write to the store is refused.</summary>
    public class RefusingStore : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => method!.Name == "get_AllowsNotesWithoutPriority" ? true : throw new InvalidOperationException("the proof does not use the meeting store: " + method.Name);
    }

    // ---------------------------------------------------------------- Inspections
    private static async Task InspectionsAsync(Figures f, ServiceProvider sp, CancellationToken ct)
    {
        const string p = "8 Inspections / default range / ";
        var vm = new InspectionsViewModel(InspectionsDataService.FromAppConfig(sp.GetRequiredService<VpOdbcDsnFactory>(), sp.GetRequiredService<DeltekOdbcOptions>(),
            new Kor.Operations.App.FileSync.FileSyncControlPlaneReader(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb)));
        await vm.RefreshAsync(ct);
        if (vm.HasUnavailable) throw new InvalidOperationException(vm.UnavailableBanner);
        var s = vm.Summary!;
        f.One(p + "Bookings [n]", Shown(vm.BookingsTotalText));
        f.One(p + "Days charged [n]", Shown(vm.DaysChargedTotalText));
        f.One(p + "Reports [n]", Shown(vm.ReportsTotalText));
        f.One(p + "Jobs over their allowance [n]", (double)s.OverAllowanceCount!);
        f.One(p + "Projects flagged [n]", (double)s.Flagged.Count);
        f.One(p + "Bookings on a day already booked [n]", (double)s.SameDayRepeatBookings!);
        foreach (var m in vm.Months)
        {
            var k = m.Month.ToString("yyyyMM", CultureInfo.InvariantCulture);
            f.Put(p + "month Bookings [n]", k, (double?)m.Bookings);
            f.Put(p + "month Days charged [n]", k, (double?)m.DaysCharged);
            f.Put(p + "month Reports [n]", k, (double?)m.Reports);
        }
        foreach (var r in vm.Projects)
        {
            var k = r.Project;
            f.Text(p + "project Name [n]", k, One(r.Name));
            f.Put(p + "project Bookings [n]", k, (double?)r.Bookings);
            f.Put(p + "project Days charged [n]", k, (double?)r.DaysCharged);
            f.Put(p + "project Reports [n]", k, (double?)r.Reports);
            f.Put(p + "project Gap [n]", k, (double?)r.Gap);
            f.Put(p + "project Included [h]", k, r.IncludedText switch { "Unlimited" => 99999.0, "Not set" => 0.0, var t => Shown(t) });
            f.Put(p + "project Used to date [n]", k, Shown(r.UsedText));
            f.Put(p + "project Left [h]", k, Shown(r.LeftText));
            f.Text(p + "project Flag [n]", k, r.Flag);
        }
    }
}

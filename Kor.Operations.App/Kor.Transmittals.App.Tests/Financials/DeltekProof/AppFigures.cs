#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app's side of the Deltek proof: every figure as the screens' own services and view models give it. WRITES NOTHING:
/// it never calls FinancialsViewModel.RefreshAsync (saves the day's portfolio counts), its portfolio store points at no
/// server, and the Analytics view model is told the approved-ID list was unread, which is its own rule for not saving grades.
/// DOES NOT COVER: whether the XAML binds the right figure under the right words.
/// </summary>
internal static partial class AppFigures
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static object? Call(object o, string method, params object?[] args) => o.GetType().GetMethod(method, Any)!.Invoke(o, args);
    private static void Set(object o, string property, object? value) => o.GetType().GetProperty(property, Any)!.SetValue(o, value);

    /// <summary>P9 (round 2): the staff reasons, before and after, from the last capture (printed by the live run).</summary>
    internal static readonly List<string> P9Reasons = new();
    /// <summary>P7 (round 2): each named PM and DM score three ways, from the last capture (written out by the live run).</summary>
    internal static readonly List<string> P7Scores = new();

    private const string HotSnapshot = "snapshot Hot list", ActiveSnapshot = "snapshot All active", InvoicePicker = "Collections picker (this branch's query)",
        InstalledServer = "Collections, the installed server", StaffTable = "Staff Utilization";

    /// <summary>What a part takes from another part of the same read: that one is read again with it.</summary>
    private static IEnumerable<string> Needs(string part) => part switch
    {
        HotSnapshot or ActiveSnapshot => Array.Empty<string>(),
        "Clients" or "Clients, names and clients not listed" or "Clients, US dollars by year" or "Project pages, US dollars by year" => new[] { ActiveSnapshot },
        "Project pages" => new[] { HotSnapshot, ActiveSnapshot },
        InstalledServer => new[] { InvoicePicker },
        "Staff hours detail" or "Staff calendar" => new[] { StaffTable },
        _ when part.Contains(" Hot list", StringComparison.Ordinal) => new[] { HotSnapshot },
        _ when part.Contains(" All active", StringComparison.Ordinal) => new[] { ActiveSnapshot },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// The parts to read again for these cases, in batches with the cases each holds: every part that wrote one of them in the reads so
    /// far, and what those need. Parts that wrote the same case stay together. A batch is closed at about <paramref name="seconds"/> of the
    /// app's time (as the first read took), so that the raw tables are read often while Deltek is in use. A case no part wrote (the app's
    /// side has no such group) is read with every part, less the installed server, whose cases are never read again.
    /// </summary>
    internal static List<(List<string> Cases, HashSet<string> Parts)> Batches(IEnumerable<string> cases, Figures read, double seconds = 45)
    {
        var apart = new List<(List<string> Cases, HashSet<string> Parts)>();
        foreach (var g in cases)
        {
            var mine = (Cases: new List<string> { g }, Parts: read.WrittenBy.TryGetValue(g, out var by) ? by.ToHashSet(StringComparer.Ordinal)
                : read.Parts.Select(p => p.Name).Where(p => p != InstalledServer).ToHashSet(StringComparer.Ordinal));
            foreach (var same in apart.Where(b => b.Parts.Overlaps(mine.Parts)).ToList())
            {
                mine.Cases.AddRange(same.Cases);
                mine.Parts.UnionWith(same.Parts);
                apart.Remove(same);
            }
            apart.Add(mine);
        }
        var order = read.Parts.Select((p, i) => (p.Name, i)).ToDictionary(p => p.Name, p => p.i, StringComparer.Ordinal);
        var took = read.Parts.ToDictionary(p => p.Name, p => p.Seconds, StringComparer.Ordinal);
        var batches = new List<(List<string> Cases, HashSet<string> Parts)>();
        var soFar = double.MaxValue;
        foreach (var b in apart.OrderBy(b => b.Parts.Min(p => order.GetValueOrDefault(p))))
        {
            var takes = b.Parts.Sum(p => took.GetValueOrDefault(p));
            if (soFar + takes > seconds) { batches.Add((new List<string>(), new HashSet<string>(StringComparer.Ordinal))); soFar = 0; }
            batches[^1].Cases.AddRange(b.Cases);
            batches[^1].Parts.UnionWith(b.Parts);
            soFar += takes;
        }
        foreach (var b in batches) foreach (var p in b.Parts.ToList()) b.Parts.UnionWith(Needs(p));
        return batches;
    }

    /// <param name="only">The parts to read, or null for all of them. The figures come back in a new set, never added to an earlier one.</param>
    internal static async Task<Figures> CaptureAsync(ServiceProvider sp, List<string> notReached, Action<string> log, IReadOnlySet<string>? only = null)
    {
        if (only is null) Measured.Clear(); else Measured.Add("READ AGAIN: " + string.Join("; ", only));
        var f = new Figures();
        var odbc = sp.GetRequiredService<DeltekOdbcOptions>();
        var fin = sp.GetRequiredService<FinancialsOptions>();
        var ct = CancellationToken.None;
        async Task Part(string name, Func<Task> body)
        {
            if (only is not null && !only.Contains(name)) return;
            f.Part = name;
            var t = DateTime.Now;
            try { await body(); log($"    app {name}: {(DateTime.Now - t).TotalSeconds:N0} s"); }
            catch (Exception ex) { notReached.Add($"{name}: {(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}"); }
            f.Parts.Add((name, (DateTime.Now - t).TotalSeconds));
        }

        var svc = new FinancialsService(odbc, fin);
        var snaps = new Dictionary<string, FinancialsSnapshot>();
        foreach (var (scope, hot) in new[] { ("Hot list", true), ("All active", false) })
            await Part($"snapshot {scope}", async () => { snaps[scope] = await svc.GetSnapshotAsync(forceRefresh: true, ct, watchlistOnly: hot); f.Rates.Add(Read(snaps[scope].Fx)); });
        foreach (var (scope, snap) in snaps)
        {
            await Part($"Overview {scope}", () => { Overview(f, scope, snap, odbc, fin); return Task.CompletedTask; });
            // Row 10572, part 10: the total's US dollars by the year invoiced and the closing line, as the detail reads them on demand.
            await Part($"Overview {scope}, US dollars by year", async () => OverviewSplit(f, scope, await svc.GetBilledSplitByYearAsync(snap.Rows.Select(r => r.Wbs1).ToList(), ct)));
            await Part($"Overview details {scope}", () => { OverviewDetails(f, scope, snap); return Task.CompletedTask; });
            await Part($"Executive {scope}", () => ExecutiveAsync(f, scope, snap, odbc, fin, ct));
            await Part($"PM Tools {scope}", () => PmToolsAsync(f, scope, snap, svc));
            await Part($"Secondary figures {scope}", () => Prove2ScopeAsync(f, scope, snap, odbc, fin, ct));   // row 10574, groups 2 of 2
        }
        if (snaps.TryGetValue("All active", out var all))
        {
            await Part("Clients", () => { Clients(f, all, odbc, fin); return Task.CompletedTask; });
        }
        await Part("Billed P&L", () => BilledAsync(f, odbc, fin, ct));
        await Part("GL P&L", () => GlAsync(f, odbc, fin, ct));
        await Part("Partner Financials", () => PartnerAsync(f, odbc, fin, ct));
        await Part("Collections picker (this branch's query)", () => { Collections(f, sp, odbc); return Task.CompletedTask; });
        await Part("Collections, the installed server", () => CollectionsServerAsync(f, ct));
        var staff = new List<StaffUtilizationRow>();
        await Part("Staff Utilization", () => { StaffUtilization(f, sp, odbc, fin, staff); return Task.CompletedTask; });
        await Part("Staff hours detail", () => { StaffHoursDetail(f, sp, odbc, staff); return Task.CompletedTask; });
        // row 10574, groups 2 of 2
        await Part("Staff calendar", () => { StaffCalendar(f, sp, odbc, staff); return Task.CompletedTask; });
        await Part("Inspections", () => InspectionsAsync(f, sp, ct));
        await Part("P&L drill lists", () => DrillsAsync(f, odbc, fin, ct));
        await Part("Project pages", () => { ProjectPages(f, snaps["All active"], snaps["Hot list"], sp, log); return Task.CompletedTask; });
        await Part("BD client card", () => { ClientCard(f, sp, odbc, fin); return Task.CompletedTask; });
        // Row 10574, the figures the walk found with no comparison (AppFigures.Prove3.cs); each read is its own part, so one that fails names itself.
        if (snaps.TryGetValue("All active", out var active))
        {
            await Part("Clients, names and clients not listed", () => { Prove3Clients(f, active); return Task.CompletedTask; });
            await Part("Project pages, US dollars by year", () => Prove3PagesAsync(f, active, svc, ct));
            await Part("Clients, US dollars by year", () => Prove3ClientSplitsAsync(f, active, svc, ct));
        }
        await Part("Analytics", () => AnalyticsAsync(f, odbc, fin, ct));
        return f;
    }

    private static FinancialsViewModel NewVm(DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        var svc = new FinancialsService(odbc, fin);
        var store = new SqlFinancialPortfolioSnapshotStore("not a connection string");   // cannot write, and no SqlException for RetryPolicy.Pipeline to count
        return new FinancialsViewModel(svc, store,
            new ExecutiveSummaryViewModel(new ExecutiveSummaryService(svc, store, new ExecutiveSummaryDeltekLoader(odbc, fin))),
            new PartnerFinancialsViewModel(new BilledFinancialsService(odbc, fin), fin), odbc, fin);
    }

    private static FinancialsViewModel Filled(FinancialsSnapshot snap, bool hot, DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        var vm = NewVm(odbc, fin);
        foreach (var r in snap.Rows) { vm.Rows.Add(r); vm.UtilizationRows.Add(UtilizationRow.FromProject(r)); vm.DraftUtilizationRows.Add(DraftUtilizationRow.FromProject(r)); }
        foreach (var c in snap.ClientRollups) vm.ClientRows.Add(c);
        Set(vm, "LastSnapshot", snap);
        Call(vm, "RecalcPortfolio");
        Call(vm, "RecomputeForecast", snap.RevenueHistory, snap.Rows, snap.UsdToCadRate, !hot);
        return vm;
    }

    internal const string SplitUsd = "Total Fee Billed, US dollars by year [$]", SplitCad = "Total Fee Billed, US dollars by year in CAD [$]",
        SplitClosing = "Total Fee Billed, difference from converting the whole at this year's rate [$]";

    /// <summary>The rates a result of the app was converted on (third review, 2-33a), from the result itself and not from another read.</summary>
    internal static Figures.RatesRead Read(FxRates? fx) => fx is { TablesRead: true, DayCount: > 0 }
        ? new(Figures.RatesRead.Stored, fx.DayCount, fx.FinalYears.Count) : new(Figures.RatesRead.Configured, 0, 0);

    private static void OverviewSplit(Figures f, string scope, FxYearSplit? split)
    {
        var p = $"1 Overview / {scope} / ";
        f.Declare(p + SplitUsd);
        f.Declare(p + SplitCad);
        SplitYears(f, p + SplitUsd, p + SplitCad, "", split);   // the one writer of a split's years (AppFigures.Prove3.cs), shared with every detail
        f.One(p + SplitClosing, split?.Difference ?? 0m);
    }

    private static void Overview(Figures f, string scope, FinancialsSnapshot snap, DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        var p = $"1 Overview / {scope} / ";
        Headline(f, p, snap.Headline);
        var vm = Filled(snap, scope == "Hot list", odbc, fin);
        f.One(p + "Risk Exposure fee [$]", vm.PortfolioRiskExposureFee);
        f.One(p + "Critical count [n]", (double)vm.PortfolioCriticalCount);
        f.One(p + "At Risk count [n]", (double)vm.PortfolioAtRiskCount);
        f.One(p + "Watch count [n]", (double)vm.PortfolioWatchCount);
        f.One(p + "High Confidence count [n]", (double)vm.PortfolioHighConfidenceCount);
        OverviewRows(f, p, snap, vm, scope);
    }

    /// <summary>The bar above the Overview's grid.</summary>
    internal static void Headline(Figures f, string p, FinancialsHeadlineKpis h)
    {
        f.One(p + "Projects [n]", (double)h.Projects);
        f.One(p + "Total Fees [$]", h.TotalFees);
        f.One(p + "Total Fee Billed [$]", h.TotalFeeBilledWithUnposted);
        f.One(p + "Total Fee Billed, posted part [$]", h.TotalFeeBilled);
        f.One(p + "Hours Spent [h]", h.HoursSpent);
        f.One(p + "Hours Budgeted [h]", h.HoursBudgeted);
        f.One(p + "Total Unbilled [$]", h.TotalUnbilled);
        f.One(p + "% Fee Unbilled [r]", h.PercentFeeUnbilledText == PercentText.None ? null : h.PercentFeeUnbilled);   // 2-25: blank where the screen shows a dash
        f.One(p + "Hours Remaining [h]", h.HoursRemaining);
        f.One(p + "% Hours Spent [r]", h.PercentHoursSpentText == PercentText.None ? null : h.PercentHoursSpent);
        f.One(p + "Team Days Remaining [d]", h.TeamDaysText == PercentText.None ? null : h.TeamDaysRemaining);
        f.One(p + "Production headcount, 12 weeks [n]", (double)h.ProductionHeadcount);
        f.One(p + "Hours left [h]", h.HoursLeft);
        f.One(p + "Hours over [h]", h.HoursOver);
        f.One(p + "Jobs with no hours budget [n]", (double)h.JobsWithNoBudget);
        f.One(p + "Projects won [n]", (double)h.WonProjects);
        f.One(p + "Projects in pursuit [n]", (double)h.InPursuitProjects);
        f.One(p + "Projects promotional [n]", (double)h.PromotionalProjects);
        f.One(p + "Projects overhead [n]", (double)h.OverheadProjects);
    }

    private static void OverviewRows(Figures f, string p, FinancialsSnapshot snap, FinancialsViewModel vm, string scope)
    {
        foreach (var r in snap.Rows)
        {
            var k = r.Wbs1;
            f.Put(p + "grid Total Fee [$]", k, r.TotalFeeCad);
            f.Put(p + "grid Fee Billed [$]", k, r.FeeBilledCad);
            f.Put(p + "grid Supplier Costs [$]", k, r.SupplierCostCad);
            f.Put(p + "grid % Billed [r]", k, r.PercentBilledWithUnposted);
            f.Put(p + "grid Multiplier [r]", k, r.Multiplier);
            f.Put(p + "grid Margin [r]", k, r.Margin);
            f.Put(p + "grid Profit [$]", k, r.ProfitCad);
            f.Put(p + "grid Eng hours [h]", k, r.EngHrs);
            f.Put(p + "grid Draft hours [h]", k, r.DraftHrs);
            f.Put(p + "grid Insp hours [h]", k, r.InspHrs);
            f.Put(p + "grid # Insp [n]", k, (double)r.TotalInspections);
            f.Put(p + "grid # Insp last month [n]", k, (double)r.LastMonthInspections);
            f.Put(p + "grid Draft Budget [h]", k, r.DraftBudget);
            f.Put(p + "grid Eng Budget [h]", k, r.EngBudget);
            f.Put(p + "grid Draft % [r]", k, r.DraftPercent);
            f.Put(p + "grid Eng % [r]", k, r.EngPercent);
            f.Put(p + "grid Fee/Hours [$]", k, r.FeePerHoursCad);
            f.Put(p + "grid Billed/Hours [$]", k, r.BilledPerHoursCad);
        }
        Capacity(f, p, vm.UtilizationRows, vm.DraftUtilizationRows);

        // Forecast (screen 5): history and pace are firm-wide in both scopes; the backlog follows the scope.
        var q = $"5 Forecast / {scope} / ";
        f.One(q + "Trailing 12 months [$]", vm.ForecastTrailing12);
        f.One(q + "Trailing 3 months [$]", vm.ForecastTrailing3);
        f.One(q + "Backlog [$]", vm.ForecastBacklog);
        f.One(q + "Backlog on jobs idle 6 months [$]", vm.ForecastIdleBacklog);
        f.One(q + "Next 3 months, KOR method [$]", vm.ForecastNext3);
        f.One(q + "Next 12 months, KOR method [$]", vm.ForecastNext12);
        f.One(q + "Months of runway, KOR method [r]", vm.ForecastMonthsOfBacklogDisplay == "—" ? null : vm.ForecastMonthsOfBacklog);
        Prove1Forecast(f, q, vm);   // row 10574
        foreach (var m in vm.ForecastTimeline)
            f.Put(q + (m.IsActual ? "chart, months billed [$]" : "chart, months projected, KOR method [$]"), m.MonthStart.ToString("yyyyMM", CultureInfo.InvariantCulture), m.Revenue);
    }

    private static void Capacity(Figures f, string p, IEnumerable<UtilizationRow> eng, IEnumerable<DraftUtilizationRow> draft)
    {
        foreach (var u in eng)
        {
            f.Put(p + "capacity Eng remaining [h]", u.Wbs1, u.RemainingEngHours);
            f.Put(p + "capacity Eng % used [r]", u.Wbs1, u.PercentEngUsed);
            f.Put(p + "capacity Delivery Risk level [n]", u.Wbs1, (double)(int)u.ConfidenceLevel);
            f.Put(p + "capacity Eng risk status [n]", u.Wbs1, Status(u.RiskStatus));
        }
        foreach (var u in draft)
        {
            f.Put(p + "capacity Draft remaining [h]", u.Wbs1, u.RemainingDraftHours);
            f.Put(p + "capacity Draft % used [r]", u.Wbs1, u.PercentDraftUsed);
            f.Put(p + "capacity Draft risk status [n]", u.Wbs1, Status(u.RiskStatus));
        }
    }

    internal static double Status(string s) => s switch { "Over budget" => 0, "At risk" => 1, "Healthy" => 2, "No budget" => 3, _ => -1 };

    /// <summary>The figures of the closed months, as the tiles and the trends read them. D62a: a scope with no closed month is a page that
    /// says so in words, and its zeros behind the words are no figures; the period's name is blank, which stopped this side too.</summary>
    internal static void ClosedMonths(Figures f, string p, ExecutiveSummaryDeltekData d)
    {
        var none = string.IsNullOrWhiteSpace(d.SeriesLatestPeriod);
        f.One(p + "Latest period [n]", none ? null : double.Parse(d.SeriesLatestPeriod, CultureInfo.InvariantCulture));
        f.One(p + "Invoiced, latest period [$]", none ? null : d.Billed30);
        f.One(p + "Invoiced, last 3 periods [$]", none ? null : d.Billed90);
        f.One(p + "Real-time invoiced since the latest period [$]", none ? null : d.LedgerArInvoicedSinceLatestPosted);
        foreach (var name in new[] { "Invoiced trend [$]", "AR trend [$]", "Invoiced by job, last 3 periods [$]" }) f.Declare(p + name);
        for (var i = 0; i < d.BilledSeries.Length; i++)
        {
            f.Put(p + "Invoiced trend [$]", $"{i:00}", d.BilledSeries[i]);
            f.Put(p + "AR trend [$]", $"{i:00}", d.ArSeries[i]);
        }
    }

    /// <summary>The number in a shown text such as "$1,234", "-$1,234", "2.31", "61 days", "12 projects", "71.4%".</summary>
    internal static double? Shown(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Third review, 2-28: the decimal mark of the culture the screen wrote in, and only between two digits. It took every point for one
        // and dropped every comma, so "1 234,5" read 12345.
        var format = CultureInfo.CurrentCulture.NumberFormat;
        bool Decimal(int i) => i > 0 && i + 1 < text.Length && char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1])
            && text[i].ToString() is var c && (c == format.NumberDecimalSeparator || c == format.CurrencyDecimalSeparator || c == format.PercentDecimalSeparator);
        var digits = new string(text.Select((c, i) => char.IsAsciiDigit(c) ? c : Decimal(i) ? '.' : ' ').Where(c => c != ' ').ToArray());
        if (digits.Length == 0) return null;
        var v = double.Parse(digits, CultureInfo.InvariantCulture);
        if (text.Contains('-') || text.Contains('−') || text.Contains('(')) v = -v;
        return text.Contains('%') ? v / 100 : v;
    }

    private static async Task ExecutiveAsync(Figures f, string scope, FinancialsSnapshot snap, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var d = await new ExecutiveSummaryDeltekLoader(odbc, fin).TryLoadAsync(snap.Rows.Select(r => r.Wbs1), ct) ?? throw new InvalidOperationException("no executive data");
        if (d.LoaderFailureMessages is { Count: > 0 } bad) throw new InvalidOperationException("loader failures: " + string.Join("; ", bad));
        var result = ExecutiveSummaryService.Build(snap, null, null, d);
        var fw = "2 Executive / firm-wide / ";
        var p = $"2 Executive / {scope} / ";
        ExecutiveKpi K(string title) => result.Kpis.Single(k => k.Title == title);
        if (scope == "Hot list")
        {
            f.One(fw + "Cash Position [$]", d.CashCombinedCadEquivalent);
            f.One(fw + "Cash, CAD accounts [$]", d.CashCad);
            f.One(fw + "Cash, USD accounts [$]", d.CashUsa);
            f.One(fw + "Cash, not yet in the summary [$]", d.CashOverlayCadEquivalent);
            f.One(fw + "Cash Position as shown [$0]", Shown(K("Cash Position").ValueText));
            foreach (var h in K("Cash Position").CashHistoryRows!) f.Put(fw + "Cash month-ends [$]", h.Period, h.Total);
            foreach (var a in K("Cash Position").CashAccountRows!) f.Put(fw + "Cash by account [$]", $"{a.Account}/{a.Org}", a.Balance);
            f.One(fw + "Liquidity as shown [$0]", Shown(K("Liquidity (Cash + AR)").ValueText));
            f.One(fw + "AR Outstanding [$]", d.ArFirmwideOutstanding);
            f.One(fw + "AR Outstanding as shown [$0]", Shown(K("AR Outstanding").ValueText));
            f.One(fw + "AR, CAD jobs [$]", d.ArFirmwideOutstandingCad);
            f.One(fw + "AR, USD jobs [$]", d.ArFirmwideOutstandingUsa);
            f.One(fw + "AR over 60 days [$]", d.ArFirmwideOver60);
            f.One(fw + "AR over 60 days as shown [$0]", Shown(K("AR > 60 Days").ValueText));
            foreach (var r in K("AR Outstanding").ArOutstandingRows!)
            {
                f.Put(fw + "AR by job, total [$]", r.Wbs1, r.Total);
                f.Put(fw + "AR by job, 0-30 [$]", r.Wbs1, r.Current);
                f.Put(fw + "AR by job, 31-60 [$]", r.Wbs1, r.Aged31To60);
                f.Put(fw + "AR by job, 61-90 [$]", r.Wbs1, r.Aged61To90);
                f.Put(fw + "AR by job, 90+ [$]", r.Wbs1, r.Aged90Plus);
            }
            foreach (var g in K("AR Outstanding").ArInvoiceRows!.GroupBy(r => r.Wbs1 + "/" + r.Invoice)) f.Put(fw + "AR by invoice [$]", g.Key, g.Sum(r => r.Balance));
            f.One(fw + "Net service revenue, 12 months [$]", d.NetServiceRevenue12Mo);
            f.One(fw + "Direct labour cost, 12 months [$]", d.DirectLaborCost12Mo);
            f.One(fw + "Net Multiplier [r]", d.NetMultiplier);
            f.One(fw + "Net Multiplier as shown [2dp]", Shown(K("Net Multiplier").ValueText));
            f.One(fw + "Labor Margin as shown [$0]", Shown(K("Labor Margin (T12mo)").ValueText));
            f.One(fw + "Net Income 12 months [$]", d.GlNetIncome12Mo);
            f.One(fw + "Net Income 12 months, revenue [$]", d.GlRevenue12Mo);
            f.One(fw + "Net Income 12 months, expenses [$]", d.GlExpenses12Mo);
            f.One(fw + "Net Income as shown [$0]", Shown(K("Net Income (T12mo)").ValueText));
            f.One(fw + "Net Income, dividend left out [$]", d.GlOwnDividend12Mo);
            f.One(fw + "Allowance for doubtful accounts [$]", d.ArDoubtfulAllowance);
            f.One(fw + "Days Sales Outstanding [r]", d.DaysSalesOutstanding);
            f.One(fw + "Utilization [r]", d.UtilizationPct30);
            f.One(fw + "Utilization as shown [%1]", Shown(K("Utilization").ValueText));
            f.One(fw + "Utilization billable hours [h]", d.UtilizationBillableHours30);
            f.One(fw + "Utilization total hours [h]", d.UtilizationTotalHours30);
            foreach (var r in K("Utilization").UtilizationRows!)
            {
                f.Put(fw + "Utilization by job, billable [h]", r.Wbs1, r.BillableHours);
                f.Put(fw + "Utilization by job, total [h]", r.Wbs1, r.TotalHours);
            }
            f.One(fw + "Alert AR over 60 days [$0]", Shown(result.Alerts.Single(a => a.Title.StartsWith("AR", StringComparison.Ordinal)).Message.Replace("Over 60 days:", "").TrimEnd('.')));
        }
        f.One(p + "Backlog as shown [$0]", Shown(K("Backlog").ValueText));
        f.One(p + "Billings To Date as shown [$0]", Shown(K("Billings To Date").ValueText));
        foreach (var r in K("Backlog").BacklogRows!) f.Put(p + "Backlog by job [$]", r.Wbs1, r.Backlog);
        foreach (var r in K("Billings To Date").BillingsRows!)
        {
            f.Put(p + "Billings by job [$]", r.Wbs1, r.FeeBilledWithUnposted);
            f.Put(p + "Billings by job, share [r]", r.Wbs1, r.ContributionPercent);
        }
        f.One(p + "Portfolio Delivery Risk [n]", Shown(K("Portfolio Delivery Risk").ValueText));
        f.One(p + "Projects Over Budget [n]", Shown(K("Projects Over Budget").ValueText));
        foreach (var r in K("Projects Over Budget").ProjectDrilldownRows!) f.Put(p + "Over budget by job, hours over [h]", r.Wbs1, r.OverByHours);
        ClosedMonths(f, p, d);
        f.One(p + "AR of the jobs in scope [$]", d.ArScopedOutstanding);
        f.One(p + "Collection exposure [r]", d.Billed90 > 0.004 ? d.ArScopedOutstanding / d.Billed90 : null);
        f.One(p + "AR Outstanding (Recent Months) as shown [$0]", Shown(result.Trends.Single(t => t.Title.StartsWith("AR Outstanding", StringComparison.Ordinal)).ValueText));
        foreach (var r in d.BilledPayerRows) f.Put(p + "Invoiced by job, last 3 periods [$]", r.Wbs1, r.Amount);
        f.One(p + "Alert Projects Over Budget [n]", Shown(result.Alerts.Single(a => a.Title.StartsWith("Projects Over", StringComparison.Ordinal)).Message.Split(' ')[0]));
        BurnAlert(f, p, result);
        await ExecutiveDetailsAsync(f, scope, snap, d, ct);   // row 10574, groups 2 of 2
        await Prove3ExecutiveAsync(f, scope, result.Kpis, result.Alerts, new FinancialsService(odbc, fin), ct);   // row 10574, the figures the walk found
    }

    private static void Clients(Figures f, FinancialsSnapshot snap, DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        const string p = "4 Clients / ";
        var vm = Filled(snap, hot: false, odbc, fin);
        f.One(p + "Clients [n]", (double)vm.ClientsTotalCount);
        f.One(p + "Repeat clients % [r]", vm.ClientsRepeatPercent);
        f.One(p + "Lifetime Fee [$]", vm.ClientsLifetimeFee);
        f.One(p + "Lifetime Billed [$]", vm.ClientsLifetimeBilled);
        f.One(p + "Outstanding AR [$]", PausedFeatures.Collections ? vm.ClientsOutstandingRegular : vm.ClientsOutstanding);   // the figure on the screen
        f.One(p + "Outstanding AR 90+ [$]", PausedFeatures.Collections ? vm.ClientsOutstanding90PlusRegular : vm.ClientsOutstanding90Plus);
        f.One(p + "Clients at AR risk [n]", (double)vm.ClientsAtRiskCount);
        f.One(p + "Cold clients [n]", (double)vm.ClientsColdCount);
        f.One(p + "Top client fee [$]", vm.TopClientFee);
        f.One(p + "Top client % of total [r]", vm.TopClientPercentOfTotal);
        Prove1Clients(f, snap, vm);   // row 10574
        foreach (var c in snap.ClientRollups)
        {
            var k = ClientKey(c);
            f.Put(p + "grid Projects [n]", k, (double)c.ProjectCount);
            f.Put(p + "grid Active projects [n]", k, (double)c.ActiveProjectCount);
            if (c.ProjectCount > 0) f.Put(p + "grid Tenure start [d]", k, c.FirstProjectDate is DateTime began ? (double)began.Date.Subtract(new DateTime(2000, 1, 1)).Days : (double?)null);
            f.Put(p + "grid Lifetime Fee [$]", k, c.LifetimeFee);
            f.Put(p + "grid Billed [$]", k, c.LifetimeBilledWithUnposted);
            f.Put(p + "grid Average fee [$]", k, c.AvgFeePerProject);
            f.Put(p + "grid % Billed [r]", k, c.PercentBilledWithUnposted);
            f.Put(p + "grid Multiplier [r]", k, c.LifetimeMultiplier);
            f.Put(p + "grid Margin [r]", k, c.LifetimeMargin);
            f.Put(p + "grid Profit [$]", k, c.LifetimeProfitDollars);
            f.Put(p + "grid Outstanding [$]", k, PausedFeatures.Collections ? c.OutstandingRegular : c.Outstanding);
            f.Put(p + "grid Outstanding 90+ [$]", k, PausedFeatures.Collections ? c.Outstanding90PlusRegular : c.Outstanding90Plus);
            foreach (var j in c.Projects)
            {
                f.Put(p + "client's jobs, Total Fee [$]", k + "/" + j.Wbs1, j.TotalFee);
                f.Put(p + "client's jobs, Billed [$]", k + "/" + j.Wbs1, j.FeeBilledWithUnposted);
                f.Put(p + "client's jobs, Outstanding [$]", k + "/" + j.Wbs1, PausedFeatures.Collections ? j.OutstandingRegular : j.Outstanding);
            }
        }
    }

    /// <summary>The range each P&amp;L opens on, as its own window selects it today (third review, 2-26: this was a copy of the rule, which the
    /// other side then took as its own). Only the choice of dates runs: the presenter has no reads, so its first load stops.</summary>
    internal static (DateTime From, DateTime To) BilledDefault(FinancialsOptions fin) { var vm = new BilledFinancialsViewModel(fin); Open(typeof(BilledFinancialsPresenter), vm, fin); return (vm.FromDate!.Value, vm.ToDate!.Value); }
    internal static (DateTime From, DateTime To) GlDefault(FinancialsOptions fin) { var vm = new GlProfitLossViewModel(fin); Open(typeof(GlProfitLossPresenter), vm, fin); return (vm.FromDate!.Value, vm.ToDate!.Value); }
    private static void Open(Type presenter, object viewModel, FinancialsOptions fin)
    {
        var p = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(presenter);
        presenter.GetField("_financialsOptions", Any)!.SetValue(p, fin);
        presenter.GetField("<ViewModel>k__BackingField", Any)!.SetValue(p, viewModel);
        _ = ((Task)Call(p, "InitializeAsync")!).Exception;   // the load that follows the choice has nothing to read with
    }

    private static async Task BilledAsync(Figures f, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var svc = new BilledFinancialsService(odbc, fin);
        var (from, to) = BilledDefault(fin);
        foreach (var org in new[] { "CAD", "USA", "BCC", "" })
        {
            var p = $"3 Billed P&L / {(org.Length == 0 ? "All orgs" : org)} / ";
            var r = await svc.BuildAsync(from, to, org.Length == 0 ? null : org, true, ct);
            f.Rates.Add(Read(r.Fx));
            foreach (var l in r.Lines)
                foreach (var (period, amount) in l.AmountsByPeriod)
                {
                    if (l.RowKind == "Detail") f.Put(p + $"{l.Section} by account and month [$]", $"{l.Account}/{period}", amount);
                    else if (l.RowKind == "GrandTotal") f.Put(p + $"{l.LineItem} by month [$]", period.ToString(CultureInfo.InvariantCulture), amount);
                }
            decimal T(string item) => r.Lines.Single(l => l.RowKind == "GrandTotal" && l.LineItem == item).AmountsByPeriod.Values.Sum();
            f.One(p + "card Revenue [$]", T("Total Revenue"));
            f.One(p + "card Expenses [$]", T("Total Expenses"));
            f.One(p + "card Net Income [$]", T("Net Income"));
            f.One(p + "card Net Margin [r]", Math.Abs(T("Total Revenue")) > 0.01m ? T("Net Income") / T("Total Revenue") : (decimal?)null);
            // The seven columns right of the months, from the tab's own table builder (it reads only the options and this result).
            var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BilledFinancialsPresenter));
            typeof(BilledFinancialsPresenter).GetField("_financialsOptions", Any)!.SetValue(presenter, fin);
            var table = (DataTable)Call(presenter, "BuildDataTable", r)!;
            foreach (DataRow row in table.Rows)
            {
                if ((string)row["RowKind"] == "SectionTotal") continue;
                var key = (string)row["RowKind"] == "Detail" ? $"{row["Section"]}/{row["Account"]}" : (string)row["LineItem"];
                foreach (var c in new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })
                    f.Put(p + $"column {c} [{(c is "MoMPct" or "PctOfRevenue" ? "r" : "$")}]", key, row[c] is decimal d ? d : null);
            }
            f.One(p + "reconciliation, posted [$]", r.Reconciliation.PostedRangeCad);
            f.One(p + "reconciliation, difference [$]", r.Reconciliation.DeltaCad);
        }
    }

    private static async Task GlAsync(Figures f, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var svc = new GlProfitLossService(odbc, fin);
        var table = GlProfitLossService.DefaultTable(await svc.GetTablesAsync(ct))!;
        var (from, to) = GlDefault(fin);
        f.One("3 GL P&L / table opened [n]", (double)table.TableNo);
        foreach (var org in new[] { "CAD", "USA", "" })
        {
            var p = $"3 GL P&L / {(org.Length == 0 ? "All orgs" : org)} / ";
            var r = await svc.BuildProfitLossAsync(table.TableNo, from, to, org.Length == 0 ? null : org, flipSign: true, true, ct);
            f.Rates.Add(Read(r.Fx));
            foreach (DataRow row in r.Table.Rows)
            {
                var kind = (string)row["RowKind"];
                var key = kind == "Detail" ? $"{row["Section"]}/{row["LineGroupCode"]}" : (string)row["LineItem"];
                if (kind == "SectionTotal") key = "Total " + row["Section"];
                foreach (var (col, i) in r.PeriodColumnNames.Select((c, i) => (c, i)))
                    f.Put(p + (kind == "Detail" ? "lines by month [$]" : kind == "SectionTotal" ? "section totals by month [$]" : $"{key} by month [$]"),
                        kind == "GrandTotal" ? r.Periods[i].ToString(CultureInfo.InvariantCulture) : $"{key}/{r.Periods[i]}", (decimal)row[col]);
                if (kind == "SectionTotal") continue;
                foreach (var c in new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })
                    f.Put(p + $"column {c} [{(c is "MoMPct" or "PctOfRevenue" ? "r" : "$")}]", key, row[c] is decimal d ? d : null);
            }
            decimal T(string item) => r.PeriodColumnNames.Sum(c => (decimal)r.Table.Rows.Cast<DataRow>().Single(x => (string)x["RowKind"] == "GrandTotal" && (string)x["LineItem"] == item)[c]);
            f.One(p + "card Revenue [$]", T("Total Revenue"));
            f.One(p + "card Expenses [$]", -T("Total Expenses"));
            f.One(p + "card Net Income [$]", T("Net Income"));
            f.One(p + "card Net Margin [r]", GlProfitLossService.ShareOfRevenue(T("Net Income"), T("Total Revenue")));   // the card's own rule: blank on revenue of zero or less
        }
    }

    internal static void BurnAlert(Figures f, string p, ExecutiveSummaryResult result)
    {
        var burn = result.Alerts.SingleOrDefault(a => a.Title.StartsWith("Billing Lagging", StringComparison.Ordinal));
        f.One(p + "Alert Billing Lagging Burn, shown or not [n]", burn is null ? 0.0 : 1.0);
        f.One(p + "Alert Billing Lagging Burn, jobs listed [n]", burn?.BudgetBurnRows is { } b ? b.Count : (double?)null);
    }

    private static async Task PartnerAsync(Figures f, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        foreach (var year in new[] { DateTime.Today.Year, DateTime.Today.Year - 1 })
        {
            var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(odbc, fin), fin);
            typeof(PartnerFinancialsViewModel).GetField("_selectedYear", Any)!.SetValue(vm, year);
            await vm.RefreshAsync(ct);
            if (vm.HasError) throw new InvalidOperationException(vm.ErrorMessage);
            Partner(f, year, vm);
        }
    }

    /// <summary>One year's page of Partner Financials, once it is loaded.</summary>
    internal static void Partner(Figures f, int year, PartnerFinancialsViewModel vm)
    {
        var details = (Dictionary<PartnerFinancialsFlatRow, List<PartnerFinancialsFlatRow>>)typeof(PartnerFinancialsViewModel).GetField("_detailsByHeader", Any)!.GetValue(vm)!;
        foreach (var (grid, rows) in new[] { ("CAD+USD", vm.CombinedRows), ("CAD", vm.CadRows), ("USD", vm.UsdRows) })
        {
            var p = $"6 Partner / {year} / {grid} / ";
            foreach (var h in rows.ToList())
            {
                Row("partner", h, h.Label);
                foreach (var j in details[h]) Row("job", j, h.Label + "/" + j.Wbs1);
            }
            void Row(string level, PartnerFinancialsFlatRow r, string key)
            {
                for (var m = 0; m < 12; m++) f.Put(p + $"{level} months [$]", $"{key}/{m + 1:00}", r.MonthlyBilled[m]);
                f.Put(p + $"{level} total [$]", key, r.TotalBilled);
                f.Put(p + $"{level} last month [$]", key, r.LastMo);
                f.Put(p + $"{level} month before [$]", key, r.TwoMoAgo);
                f.Put(p + $"{level} streak [n]", key, (double)r.Streak);
                f.Put(p + $"{level} YoY [$]", key, r.YoyDelta);
                PartnerRowDetails(f, p, level, r, key);
            }
        }
        var q = $"6 Partner / {year} / ";
        foreach (var b in vm.MonthBars.Select((b, i) => (b, i))) f.Put(q + "60-month chart totals [$]", $"{b.i:00}", b.b.TotalBilled);
        foreach (var y in vm.YoyRows) { f.Put(q + "YoY last year by month [$]", y.Month, y.LastYear); f.Put(q + "YoY this year by month [$]", y.Month, y.CurrentYear); }
        if (vm.YoyRows.Count == 0) foreach (var g in new[] { "YoY last year by month [$]", "YoY this year by month [$]" }) f.Put(q + g, NoMonthYet, (double?)null);
        PartnerCharts(f, q, vm);
        f.One(q + "YoY last year total [$]", vm.YoyLastYearTotal);
        f.One(q + "YoY this year total [$]", vm.YoyCurrentYearTotal);
        Prove1Partner(f, q, vm);   // row 10574
    }

    private static void Collections(Figures f, ServiceProvider sp, DeltekOdbcOptions odbc)
    {
        const string p = "7 Collections / invoice picker / ";
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(odbc.Catalog)}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var clients = new List<string>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = $"SELECT DISTINCT ClientID FROM {db}.AR WHERE InvBalanceSourceCurrency <> 0";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (!r.IsDBNull(0) && r.GetString(0).Trim().Length > 0) clients.Add(r.GetString(0).Trim());
        }
        foreach (var c in new[] { "Outstanding [$]", "Original [$]", "Paid [$]", "Days outstanding [n]" }) f.Declare(p + c);
        foreach (var client in clients)
        {
            f.Put(p + "clients asked [n]", client, 1.0);
            var sql = Kor.Operations.Mcp.Collections.CollectionsRepository.BuildOpenArSql(client);
            var start = sql.IndexOf("OPENQUERY([DELTEK_VP], '", StringComparison.Ordinal) + "OPENQUERY([DELTEK_VP], '".Length;
            var inner = sql[start..sql.IndexOf("') AS t", start, StringComparison.Ordinal)].Replace("''", "'");
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = inner;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = $"{r.GetString(0).Trim()}/{r.GetString(1).Trim()}";
                double? D(int i) => r.IsDBNull(i) ? null : Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture);
                f.Put(p + "Outstanding [$]", key, D(5));
                f.Put(p + "Original [$]", key, D(4));
                f.Put(p + "Paid [$]", key, D(4) - D(5));
                f.Put(p + "Days outstanding [n]", key, D(7));
            }
        }
    }

    /// <summary>The same picker as the Collections window really gets it today: from the installed MCP server (reads only).</summary>
    private static async Task CollectionsServerAsync(Figures f, CancellationToken ct)
    {
        const string p = "7 Collections / installed server / ";
        var client = new Kor.Operations.Services.CollectionsClient(CompositionHelpers.GetMcpServerOptions());
        f.One("7 Collections / cases / all cases, not in Deltek [n]", (double)(await client.GetAllAsync(ct)).Count);
        f.One("7 Collections / cases / active cases, not in Deltek [n]", (double)(await client.GetActiveAsync(ct)).Count);
        var clients = f.Groups["7 Collections / invoice picker / clients asked [n]"].Keys.ToList();
        foreach (var c in clients)
            foreach (var i in await client.GetArByClientAsync(c, ct))
            {
                var key = $"{i.wbS1.Trim()}/{i.invoiceNumber.Trim()}";
                f.Put(p + "Outstanding [$]", key, i.outstandingBalance);
                f.Put(p + "Original [$]", key, i.originalAmount);
            }
    }

    private static void StaffUtilization(Figures f, ServiceProvider sp, DeltekOdbcOptions odbc, FinancialsOptions fin, List<StaffUtilizationRow> twelveWeeks)
    {
        var today = DateTime.Today;
        var fx = FxRates.Load(fin);
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        foreach (var period in StaffUtilizationPeriod.Options(today))
        {
            var p = $"8 Staff Utilization / {period.Label} / ";
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText = StaffUtilizationWindow.UtilizationSql(DeltekCatalogValidator.ResolveCatalog(odbc.Catalog),
                fx.RateByYearSql("YEAR(t.TransDate)", period.StartFrom(today).Year, StaffUtilizationPeriod.EndBefore(today).AddDays(-1).Year));
            void Dt(DateTime d) => cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = d });
            Dt(StaffUtilizationPeriod.ThisWeekStart(today));
            Dt(StaffUtilizationPeriod.FourWeekStart(today));
            Dt(period.StartFrom(today));
            Dt(StaffUtilizationPeriod.EndBefore(today));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                double D(int i) => r.IsDBNull(i) ? 0 : Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture);
                var row = StaffUtilizationRow.Build(period, today, r.GetString(0).Trim(), r.IsDBNull(1) ? "" : r.GetString(1), D(2), D(3), D(4), D(5), D(6), D(10), (int)D(7), D(8), D(9), D(11) > 0,
                    r.IsDBNull(12) ? null : Convert.ToDateTime(r.GetValue(12), CultureInfo.InvariantCulture));   // A13: the hire date
                var k = row.EmployeeId;
                f.Put(p + "This Week [h]", k, row.WeekHrs);
                f.Put(p + "4-Wk Avg [h]", k, row.FourWkAvg);
                f.Put(p + "Period Total [h]", k, row.PeriodHrs);
                f.Put(p + "Period Avg [h]", k, row.PeriodAvg);
                f.Put(p + "Overtime [h]", k, row.PeriodOvtHrs);
                f.Put(p + "Leave [h]", k, row.LeaveHrs);
                f.Put(p + "Labor Cost [$]", k, row.PeriodLaborCost);
                f.Put(p + "OT Cost [$]", k, row.PeriodOvertimeCost);
                f.Put(p + "Cost per billable hour [$]", k, row.CostPerBillableHr);
                f.Put(p + "Billable % [r]", k, row.BillablePct);
                f.Put(p + "Projects [n]", k, (double)row.ProjectCount);
                f.Put(p + "Utilization % [r]", k, row.UtilizationPct);
                StaffDetails(f, p, row);
                if (ReferenceEquals(period, StaffUtilizationPeriod.Weeks12)) twelveWeeks.Add(row);
            }
        }
    }

    private static async Task PmToolsAsync(Figures f, string scope, FinancialsSnapshot snap, FinancialsService svc)
    {
        var p = $"8 PM Capacity / {scope} / ";
        var vm = new PmToolsViewModel(svc, (_, _, _) => Task.FromResult(snap));
        await vm.ReloadAsync(forceRefresh: true);
        if (!string.IsNullOrEmpty(vm.ErrorMessage)) throw new InvalidOperationException(vm.ErrorMessage);
        f.One(p + "Active projects [n]", (double)vm.TotalProjects);
        f.One(p + "Eng hours remaining [h]", vm.TotalEngHoursRemaining);
        f.One(p + "Draft hours remaining [h]", vm.TotalDraftHoursRemaining);
        f.One(p + "Eng hours over [h]", vm.TotalEngHoursOver);
        f.One(p + "Draft hours over [h]", vm.TotalDraftHoursOver);
        f.One(p + "Over eng budget [n]", (double)vm.OverEngBudgetCount);
        f.One(p + "Over draft budget [n]", (double)vm.OverDraftBudgetCount);
        f.One(p + "Fee remaining [$]", vm.TotalFeeRemaining);
        f.One(p + "Risk exposure fee [$]", vm.PortfolioRiskExposureFee);
        f.One(p + "Critical [n]", (double)vm.PortfolioCriticalCount);
        f.One(p + "At Risk [n]", (double)vm.PortfolioAtRiskCount);
        f.One(p + "Watch [n]", (double)vm.PortfolioWatchCount);
        f.One(p + "High Confidence [n]", (double)vm.PortfolioHighConfidenceCount);
        Capacity(f, p, vm.UtilizationRows, vm.DraftUtilizationRows);

        var w = $"8 Workload Meeting / {scope} / ";
        foreach (var g in vm.PmGroups)
        {
            var k = g.PmName;
            f.Put(w + "PM group jobs [n]", k, (double)g.ProjectCount);
            f.Put(w + "PM group fee [$]", k, g.TotalFee);
            f.Put(w + "PM group unbilled [$]", k, g.TotalUnbilled);
            f.Put(w + "PM group eng hours [h]", k, g.TotalEngHrs);
            f.Put(w + "PM group eng budget [h]", k, g.TotalEngBudget);
            f.Put(w + "PM group draft hours [h]", k, g.TotalDraftHrs);
            f.Put(w + "PM group draft budget [h]", k, g.TotalDraftBudget);
            f.Put(w + "PM group at risk or critical [n]", k, (double)g.AtRiskOrCriticalCount);
        }
        foreach (var r in vm.ProjectRows)
        {
            var k = r.Wbs1;
            f.Put(w + "job Fee [$]", k, r.Fee);
            f.Put(w + "job Original fee [$]", k, r.OriginalFee);
            f.Put(w + "job Extra fee [$]", k, r.ExtraFee);
            f.Put(w + "job Earned [$]", k, r.EarnedFee);
            f.Put(w + "job Labour cost [$]", k, r.LaborCost);
            f.Put(w + "job Billed / earned [r]", k, r.BilledToEarned);
            f.Put(w + "job Billed / cost [r]", k, r.BilledToCost);
            f.Put(w + "job % billed [r]", k, r.PercentBilledWithUnposted);
            f.Put(w + "job Fee per hour [$]", k, r.FeePerHours);
            f.Put(w + "job Billed per hour [$]", k, r.BilledPerHoursWithUnposted);
        }
    }

    private static async Task AnalyticsAsync(Figures f, DeltekOdbcOptions odbc, FinancialsOptions fin, CancellationToken ct)
    {
        var links = await EmployeeIdentityLinkStore.LoadOrExplainAsync(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb, _ => { }, ct);
        if (links.ListUnread) throw new InvalidOperationException("the approved ID list could not be read: " + links.Status);
        var (rows, util, hours, weekly, rates) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(ct, links.Links);
        foreach (var (old, now) in links.Links) f.Put("9 Analytics / approved ID links [n]", old + ">" + now, 1.0);
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetIdentityLinks(links.Links, links.Status, null, listUnread: true);   // GradesMayBeSaved is false: nothing is saved
        if (vm.GradesMayBeSaved) throw new InvalidOperationException("refused: this run would save grades");
        vm.SetUtilization(util);
        vm.SetEmployeeHours(hours);
        vm.SetRows(rows);
        vm.SetQuarterlyHours(new HistoricalAnalyticsService(odbc, fin).LoadQuarterlyEmployeeHoursSync(ct));   // the grades are built on them (#160720)

        const string p = "9 Analytics / project totals / ";
        f.One(p + "Projects shown [n]", (double)vm.Rows.Count);
        f.One(p + "Total Fee [$]", vm.TotalFee);
        f.One(p + "Eng share [r]", vm.WeightedEngPct);
        f.One(p + "Median fee per hour [$]", vm.MedianFeePerHr);
        f.One(p + "Median fee per hour, jobs in the sample [n]", (double)vm.FeePerHrSample);
        f.One(p + "Budget accuracy, KOR method [r]", vm.BudgetAccuracyPct);
        f.One(p + "Typical error, KOR method [r]", vm.MedianAbsError);
        f.One(p + "Firm billable % [r]", vm.FirmBillablePct);
        f.One(p + "Total sub cost [$]", vm.TotalSubCost);
        f.One(p + "Total AR outstanding [$]", vm.TotalArOutstanding);
        foreach (var r in rows)
        {
            var k = r.Wbs1;
            f.Put(p + "every job, Total Fee [$]", k, r.TotalFee);
            // P1 (round 2): first to last timesheet or invoice date, in months; -1 = the job has neither (a dash on screen).
            f.Put(p + "every job, Duration [r]", k, r.DurationMonths ?? -1);
            f.Put(p + "every job, Billed [$]", k, r.FeeBilledWithUnposted);
            f.Put(p + "every job, Labour cost [$]", k, r.LaborCost);
            f.Put(p + "every job, Margin [$]", k, r.Margin);
            foreach (var m in r.RevenueTimeline ?? new()) f.Put(p + "every job, invoices by month [$]", k + "/" + m.Period, m.Billed);
            f.Put(p + "every job, Eng hours [h]", k, r.EngHrs);
            f.Put(p + "every job, Draft hours [h]", k, r.DraftHrs);
            f.Put(p + "every job, All hours [h]", k, r.TotalAllHrs);
            f.Put(p + "every job, Fee per hour [$]", k, r.FeePerHr);
            f.Put(p + "every job, Net fee per hour [$]", k, r.NetFeePerHr);
            f.Put(p + "every job, Sub cost [$]", k, r.SubCost);
            f.Put(p + "every job, AR [$]", k, r.ArTotal);
            f.Put(p + "every job, AR 90+ [$]", k, r.Ar90Plus);
            AnalyticsDetails(f, p, r);
        }
        AnalyticsTables(f, vm);       // item 2: Fee Bands, Construction Type, YoY Trend
        AnalyticsTableRates(f, vm);   // their dollars-per-hour columns, with the rule of item 1
        // P7 (round 2): every named manager's score three ways, on the live rows: ranked on the error in hours (as before), on
        // the error as a percent of the hours estimated (the rule now), and on the mean of each job's own percent. The last
        // call is the rule, so the rows end as the service left them.
        P7Scores.Clear();
        foreach (var (who, list) in new[] { ("PM", vm.PmSummaryRows.ToList()), ("DM", vm.DmSummaryRows.ToList()) })
        {
            var named = list.Where(r => r.IsNamed).ToList();
            double[] Scored(Func<PmPerformanceSummaryRow, (double, int)> by) { PerformanceScoring.ScorePmDmGroups(named, by); return named.Select(r => r.PerformanceScore).ToArray(); }
            var byHours = Scored(r => r.ScoredOnDrafting ? (r.MeanAbsDraftError, r.EstimatedDraftJobs) : (r.MeanAbsEngError, r.EstimatedEngJobs));
            var byJobPct = Scored(r => r.ScoredOnDrafting ? (r.MeanJobDraftErrorPct, r.EstimatedDraftJobs) : (r.MeanJobEngErrorPct, r.EstimatedEngJobs));
            var byPct = Scored(r => r.RankedEstimationError);
            for (var i = 0; i < named.Count; i++)
            {
                var r = named[i];
                var d = r.ScoredOnDrafting;
                P7Scores.Add(string.Format(CultureInfo.InvariantCulture, "| {0} | {1} | {2} | {3:N0} | {4:P0} | {5:P0} | {6:0} | {7:0} | {8:0} |", who, r.Pm,
                    d ? r.EstimatedDraftJobs : r.EstimatedEngJobs, d ? r.MeanAbsDraftError : r.MeanAbsEngError, d ? r.DraftErrorPct : r.EngErrorPct,
                    d ? r.MeanJobDraftErrorPct : r.MeanJobEngErrorPct, byHours[i], byPct[i], byJobPct[i]));
            }
        }
        foreach (var (who, list) in new[] { ("PM Summary", vm.PmSummaryRows.ToList()), ("DM Summary", vm.DmSummaryRows.ToList()) })
        {
            var q = $"9 Analytics / {who} / ";
            foreach (var r in list)
            {
                var k = r.Pm;
                f.Put(q + "Projects [n]", k, (double)r.ProjectCount);
                f.Put(q + "Total Fee [$]", k, r.TotalFee);
                f.Put(q + "% Billed [r]", k, r.WeightedPctBilledWithUnposted);
                f.Put(q + "Eng hours [h]", k, r.TotalEngHrs);
                f.Put(q + "Draft hours [h]", k, r.TotalDraftHrs);
                f.Put(q + "Fee per hour [$]", k, r.AvgFeePerHr);
                f.Put(q + "Sub % of fee [r]", k, r.SubPctOfFee);
                f.Put(q + "AR 90+ [$]", k, r.TotalAr90Plus);
                if (!r.IsNamed) continue;   // the line for jobs with no manager has totals and no score
                f.Put(q + "Score part Delivery, KOR method [r]", k, r.DeliveryHealthScore);
                f.Put(q + "Score part Estimation, KOR method [r]", k, r.EstimationAccuracyScore);
                f.Put(q + "Score part Revenue, KOR method [r]", k, r.RevenueEfficiencyScore);
                f.Put(q + "Score part AR, KOR method [r]", k, r.ArManagementScore);
                f.Put(q + "Score, KOR method [n]", k, r.PerformanceScore);
            }
        }
        // P9 (round 2), a differential on the live rows: each graded person's written reasons with the jobs outside the
        // typical pool compared with typical (as before) and left out (as now). The scores are not read here; they are the
        // "Score, KOR method" figures above, proved against the raw rows.
        P9Reasons.Clear();
        var working = typeof(EmployeeSummaryRow).GetProperty(nameof(EmployeeSummaryRow.Working))!;
        foreach (var role in vm.EmployeeSummaryRows.Where(r => r.HasGrade).GroupBy(r => r.GradeRole ?? ""))
        {
            var typicalBillable = PerformanceScoring.Median(role.Select(r => r.BillablePct).ToList());
            var typicalValue = PerformanceScoring.Median(role.Select(r => r.ValueIndex).ToList());
            foreach (var r in role)
            {
                var now = GradeReasoning.Write(r, typicalBillable, typicalValue) + "\n" + GradeReasoning.WriteActions(r, typicalBillable);
                var kept = r.Working;
                working.SetValue(r, kept.Select(w => w with { InTypicalPool = true }).ToList());
                var before = GradeReasoning.Write(r, typicalBillable, typicalValue) + "\n" + GradeReasoning.WriteActions(r, typicalBillable);
                working.SetValue(r, kept);
                var outside = kept.Count(w => w.Hours > 0 && !w.InTypicalPool);
                if (before == now) { P9Reasons.Add($"SAME | {r.EmployeeName} | score {r.ProductivityScore:0} | {outside} of {kept.Count(w => w.Hours > 0)} jobs outside the pool"); continue; }
                P9Reasons.Add($"CHANGED | {r.EmployeeName} | score {r.ProductivityScore:0} | {outside} of {kept.Count(w => w.Hours > 0)} jobs outside the pool");
                foreach (var l in before.Split('\n').Except(now.Split('\n'))) P9Reasons.Add("    was: " + l);
                foreach (var l in now.Split('\n').Except(before.Split('\n'))) P9Reasons.Add("    now: " + l);
            }
        }
        const string e = "9 Analytics / Performance Summary / ";
        foreach (var r in vm.EmployeeSummaryRows)
        {
            var k = r.EmployeeId;
            f.Put(e + "Projects [n]", k, (double)r.ProjectCount);
            f.Put(e + "Eng hours, 24 months [h]", k, r.TotalEngHrs);
            f.Put(e + "Draft hours, 24 months [h]", k, r.TotalDraftHrs);
            f.Put(e + "Billable hours incl. half BD [h]", k, r.TotalBillableHrs);
            f.Put(e + "BD hours [h]", k, r.BdHrs);
            f.Put(e + "Leave hours [h]", k, r.LeaveHrs);
            f.Put(e + "Available hours [h]", k, r.TotalAllHrs);
            f.Put(e + "Billable % [r]", k, r.BillablePct);
            f.Put(e + "Fee credited [$]", k, r.AttributedFee);
            f.Put(e + "Value index, KOR method [r]", k, r.ValueIndex);
            f.Put(e + "Score, KOR method [n]", k, r.HasGrade ? r.ProductivityScore : null);
        }
        await Prove1AnalyticsAsync(f, vm, rows, links.Links, odbc, fin);   // row 10574
    }
}

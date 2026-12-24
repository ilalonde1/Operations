#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Services;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app's side of the secondary figures (board row 10574): what Analytics (top cards, project list and details, PM and DM
/// lists and details, people), Clients, Revenue Forecast and the year-over-year page of Partner Financials show beside the
/// figures proved before. Same rules as the rest of <see cref="AppFigures"/>: the screens' own services, view models and
/// converters, nothing written (the grades may not be saved: the view model is told the approved list was unread).
/// DOES NOT COVER: a filter other than the one each screen opens on, the sentences of the written reasons and actions (their
/// inputs are compared), colours of the "vs" figures, and the XAML (a right figure under a wrong label).
/// </summary>
internal static partial class AppFigures
{
    private static double Flag(bool on) => on ? 1 : 0;
    private static double? DayOf(DateTime? d) => d is DateTime x ? x.Year * 10000 + x.Month * 100 + x.Day : null;

    // ---- Revenue Forecast ----
    private static void Prove1Forecast(Figures f, string q, FinancialsViewModel vm)
    {
        var parts = vm.ForecastBaselineDisplay.Split('·');   // "$1,234/mo · trend +$56/mo"
        f.One(q + "Baseline pace, KOR method, as shown [$0]", Shown(parts[0]));
        f.One(q + "Trend a month, KOR method, as shown [$0]", parts.Length > 1 ? Shown(parts[1]) : null);
        foreach (var m in vm.ForecastTimeline.Where(m => m.IsActual))
            f.Put(q + "chart, month marked partial [n]", m.MonthStart.ToString("yyyyMM", CultureInfo.InvariantCulture), Flag(m.IsPartial));
        f.Text(q + "months named on the forecast tiles [n]", "3 months", vm.ForecastNext3Span);
        f.Text(q + "months named on the forecast tiles [n]", "12 months", vm.ForecastNext12Span);
        var note = vm.ForecastIdleBacklogNote;   // "$1,234 of the backlog (12%) is on jobs ..."
        f.One(q + "Idle share of the backlog as shown [2dp]", Shown(note[(note.IndexOf('(') + 1)..note.IndexOf(')')]));
    }

    // ---- Clients ----
    private static void Prove1Clients(Figures f, FinancialsSnapshot snap, FinancialsViewModel vm)
    {
        const string p = "4 Clients / ";
        f.One(p + "Repeat clients [n]", (double)vm.ClientsRepeatCount);
        f.One(p + "Clients with a fee or a billing [n]", (double)vm.ClientsWithValuedJobCount);
        f.One(p + "Clients with open AR and no project [n]", (double)snap.ClientRollups.Count(c => c.ProjectCount == 0));
        f.Text(p + "Top client name [n]", "top", vm.TopClientName);
        foreach (var c in snap.ClientRollups)
        {
            var k = ClientKey(c);
            f.Put(p + "grid Tenure, years [2dp]", k, c.YearsAsClient);
            f.Put(p + "grid Last Activity [n]", k, DayOf(c.LastActivityDate));
            f.Put(p + "grid 90+ AR column [$]", k, c.Outstanding90Plus);   // the column binds this, not the figure less collections
            f.Put(p + "grid repeat star [n]", k, Flag(c.IsRepeatClient));
            f.Put(p + "grid AR RISK mark [n]", k, Flag(c.HasArRisk));
            f.Put(p + "grid COLD mark [n]", k, Flag(c.IsCold));
            f.Text(p + "grid Multiplier colour [n]", k, c.LifetimeMultiplierTier);
            f.Text(p + "grid Margin colour [n]", k, c.LifetimeMarginTier);
            foreach (var j in c.Projects)
            {
                var jk = k + "/" + j.Wbs1;
                f.Put(p + "client's jobs, Opened [n]", jk, DayOf(j.OpenDate));
                f.Put(p + "client's jobs, % Billed [r]", jk, j.PercentBilledWithUnposted);
                f.Put(p + "client's jobs, 90+ [$]", jk, j.Outstanding90Plus);
                f.Text(p + "client's jobs, Phase [n]", jk, j.Phase);
                if (!j.IsReceivableOnly) f.Text(p + "client's jobs, Name [n]", jk, j.Name);
            }
        }
    }

    // ---- Partner Financials, year over year ----
    /// <summary>The one row of a by-month group while the year has no complete billed month (each January, 2-27): blank on both sides, each by its own count.</summary>
    internal const string NoMonthYet = "no month compared yet";

    internal static void Prove1Partner(Figures f, string q, PartnerFinancialsViewModel vm)
    {
        f.One(q + "YoY months compared [n]", (double)vm.YoyRows.Count);
        f.One(q + "YoY difference, total as shown [$0]", Shown(vm.YoyDifferenceTotalText));
        foreach (var y in vm.YoyRows)
        {
            f.Put(q + "YoY DIFF by month as shown [$0]", y.Month, Shown(y.DifferenceText));
            f.Put(q + "YoY CHANGE by month as shown [2dp]", y.Month, Shown(y.ChangePercentText));
        }
        if (vm.YoyRows.Count == 0) foreach (var g in new[] { "YoY DIFF by month as shown [$0]", "YoY CHANGE by month as shown [2dp]" }) f.Put(q + g, NoMonthYet, (double?)null);
        foreach (var e in vm.ChartEntries) f.Put(q + "growth chart by partner as shown [$0]", e.PartnerName, Shown(e.YoyDeltaText));
        f.Text(q + "months named above the columns [n]", "last", vm.LastMoPeriodLabel);
        f.Text(q + "months named above the columns [n]", "before", vm.TwoMoAgoPeriodLabel);
    }

    // ---- Analytics ----
    /// <summary>Gives the KOR connection to this capture's own call flow only; anything else running in the process gets what it had, so no
    /// other view model can save grades through it.</summary>
    private sealed class ReadOnlyServices : IServiceProvider
    {
        private readonly IServiceProvider? _others;
        internal static readonly AsyncLocal<bool> Mine = new();
        internal ReadOnlyServices(IServiceProvider? others) => _others = others;
        public object? GetService(Type t) => Mine.Value && t == typeof(DatabaseOptions) ? CompositionHelpers.GetDatabaseOptions() : _others?.GetService(t);
    }

    private static async Task Prove1AnalyticsAsync(Figures f, HistoricalAnalyticsViewModel vm, IReadOnlyList<HistoricalProjectRow> rows, IReadOnlyDictionary<string, string> links, DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        if (vm.GradesMayBeSaved) throw new InvalidOperationException("refused: this run would save grades");
        TopCards(f, vm, rows);
        ProjectDetails(f, vm, rows);
        foreach (var (who, list) in new[] { ("PM Summary", vm.PmSummaryRows.ToList()), ("DM Summary", vm.DmSummaryRows.ToList()) }) ManagerDetails(f, $"9 Analytics / {who} / ", list);

        var svc = new HistoricalAnalyticsService(odbc, fin);
        vm.SetQuarterlyHours(svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None));
        var suggested = await svc.SuggestIdentityLinksAsync(CancellationToken.None);
        // The person's details read the saved grades through the app's own service locator: a reader of the connection only.
        var slot = typeof(AppServices).GetField("_provider", BindingFlags.Static | BindingFlags.NonPublic)!;
        var before = slot.GetValue(null);
        var given = new ReadOnlyServices((IServiceProvider?)before);
        AppServices.Initialize(given);
        ReadOnlyServices.Mine.Value = true;
        try { await PeopleDetailsAsync(f, vm, links, suggested); }
        finally { ReadOnlyServices.Mine.Value = false; if (ReferenceEquals(slot.GetValue(null), given)) slot.SetValue(null, before); }
    }

    internal static void TopCards(Figures f, HistoricalAnalyticsViewModel vm, IReadOnlyList<HistoricalProjectRow> rows)
    {
        const string p = "9 Analytics / top cards / ";
        f.One(p + "Fee per hour, low [$]", vm.P25FeePerHr);
        f.One(p + "Fee per hour, high [$]", vm.P75FeePerHr);
        f.One(p + "Jobs left out of the rates [n]", (double)vm.UnratedCount);
        f.One(p + "Draft share [r]", vm.WeightedDraftPct);
        f.One(p + "Closed jobs the accuracy is measured on [n]", (double)vm.BudgetAccuracySample);
        f.One(p + "Projects loaded [n]", (double)vm.LoadedCount);
        f.One(p + "Projects hidden by filter [n]", (double)vm.ExcludedCount);
        var view = vm.ViewMode;
        vm.ViewMode = "PM Summary"; f.One(p + "PMs shown [n]", (double)vm.KpiCount);
        vm.ViewMode = "DM Summary"; f.One(p + "DMs shown [n]", (double)vm.KpiCount);
        vm.ViewMode = "YoY Trend";
        var text = vm.FilterCountText;   // "2,239 of 10,019 projects shown (123 of the projects shown have no open date ..."
        f.One(p + "Projects shown with no open date [n]", text.Contains('(') ? Shown(text[(text.IndexOf('(') + 1)..].Split(' ')[0]) : 0);
        vm.ViewMode = view;
        var (begin, undated, total, earlier) = YearTrendService.OpenDateCoverage(rows);
        f.Put(p + "Opening dates note [n]", "from", DayOf(begin));
        f.Put(p + "Opening dates note [n]", "jobs with none", (double)undated);
        f.Put(p + "Opening dates note [n]", "of all jobs", (double)total);
        f.Put(p + "Opening dates note [n]", "jobs dated before", (double)earlier);
        // The figures a job's own are set against in its details.
        f.One(p + "vs Net $ per hour, median [$]", vm.AvgNetFeePerHr);
        f.One(p + "vs Fee per hour, median [$]", vm.FeePerHrComparisonRate);
        f.One(p + "vs Eng share, median [r]", vm.AvgEngPct);
        f.One(p + "vs Supplier %, median [r]", vm.AvgSubPct);
        f.One(p + "Net fee per hour, limit of the red rows [$]", vm.P25NetFeePerHr);
        // The red row itself, by the window's own trigger (LessThanConverter on the job's net rate, that limit, and whether the job has a rate).
        var less = new LessThanConverter();
        foreach (var r in vm.Rows)
            f.Put(p + "row marked Low earning rate [n]", r.Wbs1, Flag((bool)less.Convert(new object[] { r.NetFeePerHr, vm.P25NetFeePerHr, r.HoursIncomplete, r.TotalEngDraft }, typeof(bool), "", CultureInfo.InvariantCulture)));
    }

    internal static void ProjectDetails(Figures f, HistoricalAnalyticsViewModel vm, IReadOnlyList<HistoricalProjectRow> rows)
    {
        const string p = "9 Analytics / project totals / every job, ";
        foreach (var r in rows)
        {
            var k = r.Wbs1;
            f.Put(p + "Cost [$]", k, r.TotalCost);
            f.Put(p + "Cost, overhead part [$]", k, r.AllocatedOverhead);
            f.Put(p + "Net Fee [$]", k, r.NetFee);
            f.Text(p + "Type [n]", k, r.ConstructionType);
            f.Text(p + "Category [n]", k, r.ProjectCategory);
            f.Text(p + "Drafting [n]", k, r.DraftingType);
            f.Put(p + "Peers Used [n]", k, (double)r.BudgetPeerCount);
            f.Put(p + "Invoices in months not posted [$]", k, r.UnpostedFeeBilled);
        }
        const string s = "9 Analytics / similar jobs / ";
        foreach (var r in vm.Rows.ToList())
        {
            vm.SelectedRow = r;   // the click: it fills the peers and nothing else
            var k = r.Wbs1;
            f.Put(s + "Peers [n]", k, (double)vm.PeerCount);
            f.Put(s + "Peer Median Eng Hrs [h]", k, vm.PeerMedianEngHrs);
            f.Put(s + "Peer Median Draft Hrs [h]", k, vm.PeerMedianDraftHrs);
            f.Put(s + "Peer Median Total [h]", k, vm.PeerMedianTotalHrs);
            f.Put(s + "Peer Median $ per hour [$]", k, vm.PeerMedianFeePerHr);
            foreach (var peer in vm.SimilarProjects) f.Put(s + "jobs listed [n]", k + "/" + peer.Wbs1, 1.0);
        }
        vm.SelectedRow = null;
    }

    internal static void ManagerDetails(Figures f, string q, List<PmPerformanceSummaryRow> list)
    {
        foreach (var r in list)
        {
            var k = r.Pm;
            var (error, jobs) = r.RankedEstimationError;
            f.Put(q + "E% [r]", k, r.EngPct);
            f.Put(q + "Draft share [r]", k, r.DraftPct);
            f.Put(q + "Billed per hour [$]", k, r.BilledPerHr);
            f.Put(q + "Internal fee per hour [$]", k, r.InternalFeePerHr);
            f.Put(q + "Jobs left out of the rates [n]", k, (double)r.UnratedJobs);
            f.Put(q + "Supplier costs [$]", k, r.TotalSubCost);
            f.Put(q + "AR outstanding [$]", k, r.TotalArOutstanding);
            f.Put(q + "Avg months to first bill [r]", k, r.AvgMonthsToFirstBill);
            f.Put(q + "% billed within 6 months [r]", k, r.PctBilledWithin6Months);
            f.Put(q + "Unique clients [n]", k, (double)r.UniqueClients);
            f.Put(q + "Repeat clients [n]", k, (double)r.RepeatClients);
            f.Put(q + "Repeat rate [r]", k, r.RepeatRate);
            f.Put(q + "Avg Eng Delta, KOR method [h]", k, r.EstimatedEngJobs > 0 ? r.AvgEngDelta : null);
            f.Put(q + "Avg Draft Delta, KOR method [h]", k, r.EstimatedDraftJobs > 0 ? r.AvgDraftDelta : null);
            f.Put(q + "Estimate error, % of hours estimated, KOR method [r]", k, jobs > 0 ? error : null);
            f.Put(q + "Estimate error, hours a job, KOR method [h]", k, jobs > 0 ? (r.ScoredOnDrafting ? r.MeanAbsDraftError : r.MeanAbsEngError) : null);
            f.Put(q + "Estimate error, jobs it is over [n]", k, (double)jobs);
            f.Put(q + "Owed anything, so AR is scored [n]", k, Flag(r.HasArExposure));
            f.Text(q + "Grade letter, KOR method [n]", k, r.PerformanceGrade);
        }
    }

    private static async Task PeopleDetailsAsync(Figures f, HistoricalAnalyticsViewModel vm, IReadOnlyDictionary<string, string> links, IReadOnlyDictionary<string, string> suggested)
    {
        const string e = "9 Analytics / Performance Summary / ";
        var view = vm.ViewMode;
        vm.ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView;
        f.One(e + "Employees shown [n]", (double)vm.KpiCount);
        f.One(e + "Trend wobble, KOR method [r]", vm.TrendBand);
        f.Declare(e + "Possible earlier ID [n]");
        f.Declare(e + "working, time corrections [h]");
        foreach (var r in vm.EmployeeSummaryRows.ToList())
        {
            var k = r.EmployeeId;
            double? Graded(double v) => r.HasGrade ? v : null;
            double? Measured(double v) => r.ValueProjects > 0 ? v : null;   // the panel shows a dash otherwise
            double? Compared(double v) => r.PeerCount >= 2 ? v : null;
            f.Text(e + "Name [n]", k, r.EmployeeName);
            f.Text(e + "Grade letter, KOR method [n]", k, r.ProductivityGrade);
            f.Text(e + "Role [n]", k, r.GradeRole);
            f.Put(e + "Graded people in the role [n]", k, Graded(r.RoleGroupSize));
            f.Put(e + "Billable vs typical, KOR method [r]", k, Graded(r.BillableRateScore));
            f.Put(e + "Value vs typical, KOR method [r]", k, Graded(r.EfficiencyScore));
            f.Put(e + "Likely range, low, KOR method [n]", k, Graded(r.ScoreLow));
            f.Put(e + "Likely range, high, KOR method [n]", k, Graded(r.ScoreHigh));
            f.Text(e + "Band word, KOR method [n]", k, r.HasGrade ? r.Band : "");
            f.Put(e + "Value range, low, KOR method [r]", k, Measured(r.ValueLow));
            f.Put(e + "Value range, high, KOR method [r]", k, Measured(r.ValueHigh));
            f.Put(e + "Value, projects' worth of hours, KOR method [r]", k, r.ValueExposure);
            f.Put(e + "Value, plain average, KOR method [r]", k, Measured(r.RawValueIndex));
            f.Put(e + "Eng share [r]", k, r.EngPct);
            f.Put(e + "Draft share [r]", k, r.DraftPct);   // row 10574: the other half of "Eng / Draft Split"
            f.Put(e + "All hours incl. leave [h]", k, r.TotalAllHrs + r.LeaveHrs);
            f.Put(e + "Non-billable hours [h]", k, r.NonBillableHrs);
            foreach (var (place, i) in r.TopNonBillable.Select((t, i) => (t, i))) f.Put(e + "Largest non-billable places [h]", $"{k}/{i + 1} {place.Code}", place.Hours);
            f.Put(e + "Billed fee per hour [$]", k, r.FeePerHr);
            f.Put(e + "Average project fee [$]", k, r.AvgProjectFee);
            f.Put(e + "Tenure, years [2dp]", k, r.HireDate.HasValue ? r.TenureYears : null);
            f.Text(e + "Primary type [n]", k, r.PrimaryConstructionType);
            f.Put(e + "Peers of the same type [n]", k, (double)r.PeerCount);
            f.Put(e + "Peer median fee per hour [$]", k, Compared(r.PeerGroupMedianFeePerHr));
            f.Put(e + "vs Peers [r]", k, Compared(r.VsPeerPct / 100));
            f.Put(e + "Whole history, production hours [h]", k, r.CareerProductionHrs);
            f.Put(e + "Whole history, billed fee per hour [$]", k, r.CareerFeePerHr);
            f.Put(e + "Whole history, billable % [r]", k, r.CareerBillablePct);
            f.Put(e + "Whole history, projects [n]", k, (double)r.CareerProjectCount);
            f.Put(e + "Trend, 4 quarters before, KOR method [r]", k, r.BillableEarlierVsTypical);
            f.Put(e + "Trend, last 4 quarters, KOR method [r]", k, r.BillableRecentVsTypical);
            f.Text(e + "Trend word, KOR method [n]", k, r.BillableTrend);
            foreach (var w in r.WorkedLines)
            {
                var wk = k + "/" + w.Wbs1;
                f.Put(e + "working, hours on the job [h]", wk, w.Hours);
                f.Put(e + "working, job billed per hour [$]", wk, w.HoursIncomplete ? null : w.ProjectBilledPerHour);
                f.Put(e + "working, times typical, KOR method [r]", wk, w.HoursIncomplete ? null : w.ProjectIndex);
            }
            foreach (var w in r.NetCorrectionLines) f.Put(e + "working, time corrections [h]", k + "/" + w.Wbs1, w.Hours);
            foreach (var old in suggested.Where(s => string.Equals(s.Value, k, StringComparison.OrdinalIgnoreCase) && !links.ContainsKey(s.Key))) f.Put(e + "Possible earlier ID [n]", old.Key + ">" + k, 1.0);

            await vm.SetEmployeeSummaryDetail(r);
            foreach (var m in vm.DetailMetrics.Where(m => m.Label is "Latest Quarter" or "Trajectory" or "Recent Quarters" or "Status" or "Saved quarterly grades"))
            {
                f.Text(e + "saved grades as shown, KOR rows [n]", k + " " + m.Label, m.Value);
                if (m.Label == "Trajectory") f.Text(e + "saved grades, first to last, KOR rows [n]", k, m.Tooltip);
            }
        }
        f.Declare(e + "saved grades, first to last, KOR rows [n]");
        foreach (var w in vm.EmployeeSummaryRows.SelectMany(r => r.WorkedLines).Where(w => !w.HoursIncomplete && w.BandMedianPerHour > 0).GroupBy(w => w.FeeBand)) f.Put(e + "working, typical billed per hour by job size [$]", w.Key, w.First().BandMedianPerHour);
        vm.ViewMode = view;
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.Mcp.Tests.Analytics;
using Kor.Operations.PMTools;
using Kor.Operations.Tests.Financials;

using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The third Codex review of Financials (23 Dec 2026), package 6: Analytics, the grades, the manager scores and their tools. One test
/// or more per row, named by the row. COMPARES: figures and texts of the services, the view model, the review sheet and the tools'
/// answers on built rows; the loader's row shaping on built source rows; and, where a rule lives in SQL, in the window's XAML or in
/// the /ask prompt, the source text. DOES NOT COMPARE: anything live, the SQL run on a server, or how WPF draws a cell.
/// A same-class fault it would NOT catch: a new tool or a new screen that shows one of these figures its own way.
/// </summary>
public sealed class ThirdReviewPackage6Tests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public ThirdReviewPackage6Tests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    internal static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray()));
    private static string Window() => Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
    private static string Ask() => Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
    private static string ProjectSql() => Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");

    private static HistoricalProjectRow Job(string wbs1, double fee = 100_000, double billed = 100_000, double eng = 1_000, double draft = 0,
        string pm = "Ann", string pmId = "", string dm = "", string dmId = "", string status = "C", double est = 0, double sub = 0, double unposted = 0,
        int early = 0, DateTime? open = null, string client = "", double overage = 0) => new()
    {
        Wbs1 = wbs1, Name = "Job " + wbs1, Fee = fee, FeeBilled = billed + overage, UnpostedFeeBilled = unposted, EngHrs = eng, DraftHrs = draft,
        Pm = pm, PmId = pmId, DraftingManager = dm, DraftingManagerId = dmId, Status = status, EstEngBudget = est, SubCost = sub,
        LaborRowsBeforeTimesheets = early, OpenDate = open, ClientId = client, TotalAllHrs = eng + draft,
    };

    private static EmployeeProjectHours Hours(string id, string wbs1, double eng, double draft = 0, string? source = null, bool gradable = true, double? total = null) => new()
    {
        EmployeeId = id, SourceEmployeeId = source ?? id, EmployeeName = "Person " + id, Wbs1 = wbs1, EngHrs = eng, DraftHrs = draft,
        TotalHrs = total ?? eng + draft, BillableHrs = eng + draft, RecentEngHrs = eng, RecentDraftHrs = draft,
        RecentTotalHrs = total ?? eng + draft, RecentBillableHrs = eng + draft, IsGradable = gradable,
    };

    private static List<EmployeeSummaryRow> Grade(IReadOnlyList<HistoricalProjectRow> jobs, params EmployeeProjectHours[] hours)
        => Dated.Build(jobs, hours, Array.Empty<string>());

    private static DetailMetric Metric(HistoricalAnalyticsViewModel vm, string label) => vm.DetailMetrics.First(m => m.Label == label);

    private static DetailMetric Metric(PmPerformanceSummaryRow row, string label)
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetPmSummaryDetail(row, "Project Manager");
        return Metric(vm, label);
    }

    private static async Task<HistoricalAnalyticsViewModel> Open(EmployeeSummaryRow row)
    {
        var vm = new HistoricalAnalyticsViewModel();
        await vm.SetEmployeeSummaryDetail(row);
        return vm;
    }

    private static JsonElement Json(string answer) => JsonDocument.Parse(answer).RootElement.Clone();
    private static bool IsNull(JsonElement row, string name) => row.GetProperty(name).ValueKind == JsonValueKind.Null;

    // ── D29, 3-3: a list that was never read is not an empty list ──


    private static HistoricalAnalyticsViewModel With(EmployeeIdentityLinkStore.Result list)
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetIdentityLinks(list.Links, list.Status, null, list.ListUnread, list.ListAbsent);
        return vm;
    }

    [Fact]
    public async Task D29_ListAbsent_Error208_BlocksSaving()
    {
        // The store's catch reads the error's number through AbsentAt; no SqlException is built here.
        var absent = EmployeeIdentityLinkStore.AbsentAt(208)!;
        Assert.Null(EmployeeIdentityLinkStore.AbsentAt(1205));   // a deadlock is a list not read, not a list that is not there
        Assert.False(absent.WasRead);
        Assert.False(With(absent).GradesMayBeSaved);
        Assert.Contains("not set up", absent.Status, StringComparison.Ordinal);

        var noConnection = await EmployeeIdentityLinkStore.LoadOrExplainAsync("", _ => { }, CancellationToken.None);
        Assert.False(With(noConnection).GradesMayBeSaved);

        // A list that was READ and holds nothing still lets the grades be saved.
        var empty = await EmployeeIdentityLinkStore.LoadAsync(_ => Task.FromResult<IReadOnlyList<(string, string)>>(Array.Empty<(string, string)>()), CancellationToken.None);
        Assert.True(empty.WasRead);
        Assert.True(With(empty).GradesMayBeSaved);
    }

    [Fact]
    public void D29_TheWindow_PassesTheAbsentList_AndSaysTheGradesAreNotSaved()
    {
        var code = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml.cs");
        Assert.Equal(2, Regex.Matches(code, @"links\.ListUnread, links\.ListAbsent\)").Count);
        Assert.Contains("!links.WasRead", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Row3_3_TheReviewSheet_CarriesTheLoadsWarning()
    {
        var row = new EmployeeSummaryRow { EmployeeName = "A", GradeRole = "Engineering", ProductivityScore = 75 };
        Assert.Contains("the list was not read", GradeReviewSheet.Html(row, new DateTime(2026, 12, 23), "the list was not read"), StringComparison.Ordinal);
    }

    // ── 3-4a: a Deltek ID with no company row, or none with a status ──

    private static readonly string[] HourColumns =
    {
        "Employee", "FirstName", "LastName", "WBS1", "EngHrs", "DraftHrs", "BillableHrs", "TotalHrs", "HireDate",
        "RecentEngHrs", "RecentDraftHrs", "RecentBillableHrs", "RecentTotalHrs", "RecentLeaveHrs", "Wbs1Name", "LeaveHrs", "IsActive",
    };

    /// <summary>Source rows as the hours query returns them (one per Deltek ID and job).</summary>
    private static IDataReader SourceRows(params object[][] rows)
    {
        var t = new DataTable();
        foreach (var c in HourColumns)
            t.Columns.Add(c, c is "Employee" or "FirstName" or "LastName" or "WBS1" or "Wbs1Name" ? typeof(string) : c == "HireDate" ? typeof(DateTime) : typeof(double));
        foreach (var r in rows) t.Rows.Add(r);
        return t.CreateDataReader();
    }

    private static object[] Line(string id, string last, string wbs1, double eng, double isActive, double billable = -1, double leave = 0, double total = -1)
    {
        var all = total < 0 ? eng : total;
        var bill = billable < 0 ? eng : billable;
        return new object[] { id, "Sam", last, wbs1, eng, 0.0, bill, all, DBNull.Value, eng, 0.0, bill, all, leave, "", leave, isActive };
    }

    private static List<EmployeeProjectHours> Load(IReadOnlyDictionary<string, string>? links, string[] activeIds, params object[][] rows)
        => EmployeeAnalyticsService.ShapeHours(SourceRows(rows), links ?? new Dictionary<string, string>(), activeIds, CancellationToken.None);

    [Fact]
    public void Row3_4a_NoCompanyRow_IsNotGradedAsActive()
    {
        var sql = Source("Kor.Operations.Business", "Analytics", "EmployeeAnalyticsService.cs");
        var hours = sql[sql.IndexOf("LoadEmployeeProjectHoursSync(IReadOnlyDictionary", StringComparison.Ordinal)..sql.IndexOf("ShapeHours(IDataReader", StringComparison.Ordinal)];
        Assert.DoesNotContain("COALESCE(Status, 'A')", hours, StringComparison.Ordinal);
        Assert.DoesNotContain("COALESCE(ec.IsActive, 1)", hours, StringComparison.Ordinal);
        var ids = sql[sql.IndexOf("List<DeltekEmployeeId> LoadEmployeeIds(", StringComparison.Ordinal)..sql.IndexOf("LoadEmployeeWeeklyUtilizationSync", StringComparison.Ordinal)];
        Assert.DoesNotContain("COALESCE(ec.Status, 'A')", ids, StringComparison.Ordinal);

        // -1 is the query's "no status": not graded, still in the team, and counted for the screen to say.
        var rows = Load(null, new[] { "100" }, Line("100", "One", "1", 600, 1), Line("300", "Two", "1", 600, -1), Line("400", "Three", "1", 600, 0));
        Assert.Equal(new[] { true, false, false }, rows.Select(r => r.IsGradable));
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetIdentityLinks(new Dictionary<string, string>(), "", null, listUnread: true);   // nothing is saved from a test
        vm.SetEmployeeHours(rows);
        vm.SetRows(new List<HistoricalProjectRow> { Job("1") });
        Assert.Contains("1 person with time in the last 24 months has no employment status in Deltek", vm.UnknownStatusText, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.NotConfirmedByPartners, vm.UnknownStatusText, StringComparison.Ordinal);
    }

    // ── 3-4b: a chain of approved IDs ──

    [Fact]
    public async Task Row3_4b_ChainOfThree_EndsAtTheCurrentId()
    {
        async Task<EmployeeIdentityLinkStore.Result> Read(params (string, string)[] pairs)
            => await EmployeeIdentityLinkStore.LoadAsync(_ => Task.FromResult<IReadOnlyList<(string, string)>>(pairs), CancellationToken.None);
        var chain = await Read(("A", "B"), ("B", "C"));
        Assert.Equal(("C", "C"), (chain.Links["A"], chain.Links["B"]));

        // A circle has no current ID: its pairs are refused, and the status says so. The good pair stands.
        var circle = await Read(("A", "B"), ("B", "A"), ("X", "Y"), ("Z", "A"));
        Assert.Equal(new[] { "X" }, circle.Links.Keys);
        Assert.Contains("3 approved pairs run in a circle", circle.Status, StringComparison.Ordinal);
    }

    // ── D30, D32, D98: from source rows through the loader's own shaping (no fault was found; these are the missing tests) ──

    [Fact]
    public void D30_Loader_ALeaver_StaysInTheTeam_AndEachIdHasOneShare()
    {
        var hours = Load(null, new[] { "100", "101" }, Line("100", "Stay", "1", 300, 1), Line("101", "Other", "1", 300, 1), Line("900", "Left", "1", 900, 0));
        Assert.Equal(3, hours.Select(h => h.EmployeeId).Distinct().Count());
        Assert.Equal(3, hours.Count);
        Assert.Equal(new[] { "900" }, hours.Where(h => !h.IsGradable).Select(h => h.EmployeeId));
        var jobs = new Dictionary<string, HistoricalProjectRow> { ["1"] = Job("1") };
        var fit = Dated.Fit(jobs, hours);
        Assert.Equal(0.20, fit["100"].Exposure, 9);   // 300 of 1,500, not 300 of 600
        // Two company rows for one ID are made one by the query: the company table is read grouped by ID before it is joined.
        Assert.Matches(new Regex(@"FROM \[\{_catalog\}\]\.dbo\.EMCompany\s+GROUP BY Employee\s+\) ec ON ec\.Employee = t\.Employee"),
            Source("Kor.Operations.Business", "Analytics", "EmployeeAnalyticsService.cs"));
    }

    [Fact]
    public void D32_Loader_80Billable20Leave_Is100Percent_AndBdCountsHalf()
    {
        var jobs = new[] { Job("1") };
        var row = Assert.Single(Dated.Build(jobs, Load(null, new[] { "100" },
            Line("100", "One", "1", 80, 1), Line("100", "One", "99999-05", 0, 1, billable: 0, leave: 20, total: 20)), Array.Empty<string>()));
        Assert.Equal((1.0, 1.0), (Math.Round(row.BillablePct, 9), Math.Round(row.CareerBillablePct, 9)));

        // 60 on the job, 20 of business development at half weight, 20 of leave left out: 70 of 80, in both periods.
        var bd = Assert.Single(Dated.Build(jobs, Load(null, new[] { "100" },
            Line("100", "One", "1", 60, 1), Line("100", "One", "99999-10", 0, 1, billable: 0, total: 20),
            Line("100", "One", "99999-05", 0, 1, billable: 0, leave: 20, total: 20)), Array.Empty<string>()));
        Assert.Equal((0.875, 0.875), (Math.Round(bd.BillablePct, 9), Math.Round(bd.CareerBillablePct, 9)));
    }

    [Fact]
    public async Task D98_Namesakes_100_200_AndA120Alias_ExactOwners()
    {
        var list = await EmployeeIdentityLinkStore.LoadAsync(_ => Task.FromResult<IReadOnlyList<(string, string)>>(new[] { ("120", "100") }), CancellationToken.None);
        var hours = Load(list.Links, new[] { "100", "200" }, Line("100", "Same", "1", 300, 1), Line("120", "Same", "1", 250, 0), Line("200", "Same", "1", 700, 1));
        var rows = Dated.Build(new[] { Job("1", eng: 2_000) }, hours, Array.Empty<string>());
        var sent = Json(EmployeePerformanceTool.Answer(rows, list.Status, null, 10, 0, 0, 1)).GetProperty("rows").EnumerateArray()
            .ToDictionary(r => r.GetProperty("employeeId").GetString()!, r => r.GetProperty("totalEngHrs").GetDouble());
        Assert.Equal(new Dictionary<string, double> { ["100"] = 550, ["200"] = 700 }, sent);
    }

    // ── D31: a negative correction under another role, or another ID ──

    [Fact]
    public void D31_Corrections_NetAcrossRolesAndIds()
    {
        var jobs = new[] { Job("1"), Job("2") };
        var row = Assert.Single(Grade(jobs, Hours("A", "1", 510), Hours("A", "2", 0, -20)));
        Assert.Equal(490, row.TotalEngHrs + row.TotalDraftHrs, 6);
        Assert.Equal("Engineering", row.GradeRole);
        Assert.Equal((1.0, 0.0), (row.EngPct, row.DraftPct));   // the two shares stay within 0 and 100%
        Assert.False(row.HasGrade);
        Assert.StartsWith("Under 500", row.NoGradeReason, StringComparison.Ordinal);

        // One person, two linked IDs on one job: +60 and -20 is 40 hours, under the 50 a team needs to be in the fit.
        var one = new Dictionary<string, HistoricalProjectRow> { ["1"] = Job("1") };
        Assert.Empty(Dated.Fit(one, new[] { Hours("A", "1", 60), Hours("A", "1", -20, source: "OLD") }));
    }

    // ── D33: a job in a fee band with no typical rate ──

    [Fact]
    public async Task D33_WorkingLine_BandWithNoMedian_SaysSo()
    {
        // Job 2 has 10 h, so its band ($250K to $500K) has no job of 50 h to take a typical rate from.
        var row = Grade(new[] { Job("1"), Job("2", fee: 300_000, billed: 1_000, eng: 10) }, Hours("A", "1", 600), Hours("A", "2", 10), Hours("B", "1", 600)).Single(r => r.EmployeeId == "A");
        var line = row.WorkedLines.Single(w => w.Wbs1 == "2");
        Assert.False(line.HasIndex);
        var shown = Metric(await Open(row), "2 Job 2");
        Assert.Contains("no eligible jobs in this band", shown.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("1.00", shown.Value + shown.Tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain("$0", shown.Value + shown.Tooltip, StringComparison.Ordinal);
        var sheet = Regex.Match(GradeReviewSheet.Html(row, new DateTime(2026, 12, 23)), @"2 Job 2:[^<]*").Value;
        Assert.Contains("no eligible jobs in this band", sheet, StringComparison.Ordinal);
        Assert.DoesNotContain("1.00", sheet, StringComparison.Ordinal);
    }

    // ── D35, 3-2: which rule and which load made a saved grade ──

    private static EmployeeScoreSnapshot Saved(int quarterMonth, int? rule, double score = 61) => new()
    {
        SnapshotDate = new DateTime(2026, quarterMonth, 1), ProductivityScore = score, ProductivityGrade = "C-", BillableRateScore = 90, EfficiencyScore = 95, RuleVersion = rule,
    };

    [Fact]
    public void D35_OldScoreThatFits_IsNotATrend()
    {
        Assert.Equal(61, PerformanceScoring.ScoreFromParts(90, 95));   // the old score fits today's formula by chance
        var one = HistoricalAnalyticsViewModel.SavedQuarterMetrics(new[] { Saved(7, null), Saved(10, EmployeePerformanceService.GradeRuleVersion) });
        Assert.Contains(one, m => m.Value == HistoricalAnalyticsViewModel.CollectingData);
        Assert.DoesNotContain(one, m => m.Label == "Trajectory");
        var two = HistoricalAnalyticsViewModel.SavedQuarterMetrics(new[] { Saved(7, EmployeePerformanceService.GradeRuleVersion), Saved(10, EmployeePerformanceService.GradeRuleVersion) });
        Assert.Contains(two, m => m.Label == "Trajectory");
    }

    [Fact]
    public void D35_AliasRow_NotMaskedByANonFittingCurrentRow()
    {
        var shown = EmployeeScoreSnapshotStore.ChooseTrend(new[] { ("NEW", Saved(7, null, 40)), ("OLD", Saved(7, EmployeePerformanceService.GradeRuleVersion)) }, "NEW");
        Assert.Equal(61, Assert.Single(shown).ProductivityScore);
        // Both of this rule: the current ID's row wins, as before.
        var both = EmployeeScoreSnapshotStore.ChooseTrend(new[] { ("OLD", Saved(7, EmployeePerformanceService.GradeRuleVersion, 50)), ("NEW", Saved(7, EmployeePerformanceService.GradeRuleVersion, 60)) }, "NEW");
        Assert.Equal(60, Assert.Single(both).ProductivityScore);
    }

    private static HistoricalAnalyticsViewModel Saving(Func<DateTime, IReadOnlyList<EmployeeSummaryRow>, Task> saver)
        => new() { GradeSaver = saver };

    [Fact]
    public async Task D35_QuarterComesFromTheLoad_NotTheClock()
    {
        var quarters = new List<DateTime>();
        var vm = Saving((q, _) => { quarters.Add(q); return Task.CompletedTask; });
        vm.SetEmployeeHours(new List<EmployeeProjectHours> { Hours("A", "1", 600) });
        vm.SetRows(new List<HistoricalProjectRow> { Job("1") }, readAt: new DateTime(2025, 12, 31, 23, 59, 0));
        vm.SetQuarterlyHours(Dated.From(new[] { Hours("A", "1", 600) }));
        await vm.GradeSaves;
        Assert.Equal(new DateTime(2025, 10, 1), Assert.Single(quarters));
        Assert.Equal(new DateTime(2025, 12, 31, 23, 59, 0), vm.LoadedAt);
    }

    [Fact]
    public async Task D35_AReload_SavesOnce_AfterTheSaveBeforeIt()
    {
        var log = new List<string>();
        var gate = new TaskCompletionSource();
        var n = 0;
        var vm = Saving(async (_, _) => { var i = ++n; log.Add("start " + i); if (i == 1) await gate.Task; log.Add("end " + i); });
        void Load() { vm.BeginLoad(); vm.SetEmployeeHours(new List<EmployeeProjectHours> { Hours("A", "1", 600) }); vm.SetRows(new List<HistoricalProjectRow> { Job("1") }); vm.SetQuarterlyHours(Dated.From(new[] { Hours("A", "1", 600) })); }
        Load();
        Load();   // its hours arrive before its jobs: nothing is graded, or saved, on one load's hours and the other's jobs
        gate.SetResult();
        await vm.GradeSaves;
        Assert.Equal(new[] { "start 1", "end 1", "start 2", "end 2" }, log);
    }

    [Fact]
    public void D35_TheMigration_AddsTheColumn_AndTheStoreWorksWithoutIt()
    {
        var sql = Source("db", "KorTransmittals", "018_EmployeeScoreRuleVersion.sql");
        Assert.Matches(new Regex(@"IF COL_LENGTH\(N'dbo\.EmployeeScoreSnapshots', N'RuleVersion'\) IS NULL"), sql);
        Assert.Matches(new Regex(@"ALTER TABLE dbo\.EmployeeScoreSnapshots ADD RuleVersion INT NULL"), sql);
        Assert.DoesNotContain("RuleVersion", EmployeeScoreSnapshotStore.SaveSql(versioned: false), StringComparison.Ordinal);
        Assert.Contains("RuleVersion = s.RuleVersion", EmployeeScoreSnapshotStore.SaveSql(versioned: true), StringComparison.Ordinal);
    }

    // ── 3-44: no database name on screen ──

    [Fact]
    public async Task Row3_44_SaveFails_StatusHoldsNoDatabaseName()
    {
        var vm = Saving((_, _) => throw new InvalidOperationException("no connection to KorTransmittals"));
        vm.SetEmployeeHours(new List<EmployeeProjectHours> { Hours("A", "1", 600) });
        vm.SetRows(new List<HistoricalProjectRow> { Job("1") });
        vm.SetQuarterlyHours(Dated.From(new[] { Hours("A", "1", 600) }));
        await vm.GradeSaves;
        Assert.StartsWith("This quarter's grades were not saved", vm.GradeSaveStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("KorTransmittals", vm.GradeSaveStatus, StringComparison.Ordinal);
    }

    // ── D36: a failed quarterly read after a good one, and the reverse ──

    private static List<QuarterlyEmployeeHours> Quarters() => (
        from id in new[] { "A", "B", "C", "D", "E", "F" }
        from q in Enumerable.Range(0, 8)
        let at = DateTime.Today.AddMonths(-3 * q)
        select new QuarterlyEmployeeHours { EmployeeId = id, Wbs1 = "1", Year = at.Year, Quarter = (at.Month - 1) / 3 + 1, EngHrs = 400, BillableHrs = 300 + 10 * (id[0] - 'A') + 5 * q, TotalHrs = 400 }).ToList();

    private static HistoricalAnalyticsViewModel SixPeople()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetIdentityLinks(new Dictionary<string, string>(), "", null, listUnread: true);   // nothing is saved from a test
        Reload(vm);
        return vm;
    }

    private static void Reload(HistoricalAnalyticsViewModel vm)
    {
        vm.BeginLoad();
        vm.SetEmployeeHours(new[] { "A", "B", "C", "D", "E", "F" }.Select(id => Hours(id, "1", 600)).ToList());
        vm.SetRows(new List<HistoricalProjectRow> { Job("1", eng: 3_600) });
    }

    [Fact]
    public async Task D36_QuarterlyRead_FailsAfterSuccess_ShowsFailed()
    {
        var vm = SixPeople();
        vm.SetQuarterlyHours(Quarters());
        Assert.NotNull(vm.TrendBand);
        Assert.Contains(vm.EmployeeSummaryRows, r => r.BillableTrend.Length > 0);
        Reload(vm);
        Assert.Null(vm.TrendBand);
        Assert.Contains("loading", vm.GradePlainTrend, StringComparison.Ordinal);
        await vm.SetQuarterlyHoursFailed();
        Assert.Null(vm.TrendBand);
        Assert.Contains("could not be read", vm.GradePlainTrend, StringComparison.Ordinal);
        Assert.Empty(vm.EmployeeSummaryRows);   // no hours by quarter, no value of work: no grades since 23 Dec (#160720)
        // The reverse: a good read after the failed one, on the same rows.
        vm.SetQuarterlyHours(Quarters());
        Assert.DoesNotContain("could not be read", vm.GradePlainTrend, StringComparison.Ordinal);
        vm.SetQuarterlyHours(Quarters().Take(1).ToList());
        Assert.Contains("not enough quarterly hours", vm.GradePlainTrend, StringComparison.Ordinal);
        Assert.Contains("_vm.BeginLoad();", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml.cs"), StringComparison.Ordinal);
    }

    // ── 3-25: the trend names its quarters, and the sheet says why there is none ──

    [Fact]
    public void Row3_25_Trend_NamesItsQuarters()
    {
        var rows = Grade(new[] { Job("1", eng: 3_600) }, new[] { "A", "B", "C", "D", "E", "F" }.Select(id => Hours(id, "1", 600)).ToArray()).ToList();
        List<QuarterlyEmployeeHours> To2026(int lastQuarter) => (
            from id in new[] { "A", "B", "C", "D", "E", "F" }
            from q in Enumerable.Range(0, 8)
            let i = 2026 * 4 + lastQuarter - 1 - q
            select new QuarterlyEmployeeHours { EmployeeId = id, Wbs1 = "1", Year = i / 4, Quarter = i % 4 + 1, EngHrs = 400, BillableHrs = 300 + 5 * q, TotalHrs = 400 }).ToList();
        EmployeeTrend.Apply(rows, To2026(3), new DateTime(2026, 10, 2));   // a new quarter with no time in it yet
        Assert.Contains("Q4 2025 to Q3 2026", rows[0].BillableTrendExplained, StringComparison.Ordinal);
        Assert.Contains("Q4 2024 to Q3 2025", rows[0].BillableTrendExplained, StringComparison.Ordinal);
        Assert.DoesNotContain("this one so far", rows[0].BillableTrendExplained, StringComparison.Ordinal);
        EmployeeTrend.Apply(rows, To2026(4), new DateTime(2026, 12, 23));
        Assert.Contains("Q1 2026 to Q4 2026, the last one so far", rows[0].BillableTrendExplained, StringComparison.Ordinal);

        string Sheet(EmployeeSummaryRow r) => GradeReviewSheet.Html(r, new DateTime(2026, 12, 23));
        Assert.Contains("had not been read", Sheet(new EmployeeSummaryRow { EmployeeName = "A", GradeRole = "Engineering" }), StringComparison.Ordinal);
        EmployeeTrend.Apply(rows, To2026(4).Where(q => q.Year == 2026).ToList(), new DateTime(2026, 12, 23));
        Assert.Contains("no year of hours on each side", Sheet(rows[0]), StringComparison.Ordinal);
    }

    // ── D37: two sheets at once ──

    [Fact]
    public void D37_TwoSheetsAtOnce_TwoFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-b6-" + Guid.NewGuid().ToString("N"));
        try
        {
            var person = new EmployeeSummaryRow { EmployeeName = "A", EmployeeId = "1" };
            var paths = new string[8];
            Parallel.For(0, paths.Length, i => paths[i] = GradeReviewSheet.ReserveSheetPath(dir, person, new DateTime(2026, 12, 23, 9, 0, 0)));
            Assert.Equal(paths.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        var code = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml.cs");
        Assert.Contains("ReviewSheetBtn.IsEnabled = false;", code, StringComparison.Ordinal);
        Assert.Contains("ReviewSheetBtn.IsEnabled = true;", code, StringComparison.Ordinal);
    }

    // ── D39: the working at a half ──

    [Fact]
    public void D39_ScoreEquation_AtAHalf_ShowsWhyItRounds()
    {
        var up = HistoricalAnalyticsViewModel.ScoreEquation(100.24, 100.26);
        var down = HistoricalAnalyticsViewModel.ScoreEquation(100.26, 100.24);
        Assert.EndsWith("= 75.504 → 76", up, StringComparison.Ordinal);
        Assert.EndsWith("= 75.496 → 75", down, StringComparison.Ordinal);
        Assert.Contains("100.24", up, StringComparison.Ordinal);
        Assert.EndsWith("= 83.0 → 83", HistoricalAnalyticsViewModel.ScoreEquation(110, 100), StringComparison.Ordinal);   // away from a half: as before
    }

    // ── 3-5: the trust text and the rule's date ──

    [Fact]
    public void Row3_5_GradeTrust_DateIsNotOlderThanTheRule()
    {
        // Two dates: the day the tests ran, and the day the spread was doubled, which moves no one past anyone, so the tests still hold. A
        // later change of the rule fails here until the words are looked at again.
        var dates = Regex.Matches(GradeTrust.MeasuredOn, @"\d{1,2} [A-Z][a-z]{2} \d{4}").Select(m => DateTime.ParseExact(m.Value, "d MMM yyyy", CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(new[] { new DateTime(2026, 12, 23), new DateTime(2026, 12, 24) }, dates);
        Assert.True(dates[1] >= EmployeePerformanceService.GradeRuleDate, $"the trust text speaks of the rule up to {dates[1]:d MMM yyyy}, and the grading rule changed on {EmployeePerformanceService.GradeRuleDate:d MMM yyyy}: run the live tests again");
        Assert.EndsWith("The spread was doubled on 24 Dec 2026; before the 0 to 100 limit that leaves the order of people unchanged.", GradeTrust.MeasuredOn, StringComparison.Ordinal);
        // The details' own words quote no figure of the older rule beside it.
        Assert.DoesNotContain("tested 21 Dec 2026", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"), StringComparison.Ordinal);
    }

    // ── 3-6a, 3-6b: managers by ID; the tools name their view ──

    [Fact]
    public void Row3_6a_TwoManagers_OneName_TwoRows()
    {
        var jobs = new[]
        {
            Job("1", pm: "Sam Same", pmId: "100", dm: "Sam Same", dmId: "100"), Job("2", pm: "Sam Same", pmId: "200", dm: "Sam Same", dmId: "200"),
            Job("3", pm: "Sam Same", pmId: "100", dm: "Sam Same", dmId: "100"), Job("4", pm: "Ann", pmId: "300", dm: "Ann", dmId: "300"),
        };
        foreach (var rows in new[] { PmPerformanceService.Build(jobs), DmPerformanceService.Build(jobs) })
            Assert.Equal(new[] { "Ann|300|1", "Sam Same (100)|100|2", "Sam Same (200)|200|1" }, rows.Select(r => $"{r.Pm}|{r.PmId}|{r.ProjectCount}").OrderBy(x => x, StringComparer.Ordinal));
        var sql = ProjectSql();
        Assert.Contains("PmId = GetTrimmed(r, 4)", sql, StringComparison.Ordinal);
        Assert.Contains("DraftingManagerId = GetTrimmed(r, 32)", sql, StringComparison.Ordinal);
        Assert.Equal("100", Json(PmPerformanceTool.Answer(jobs, 5, 1)).GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("projectCount").GetInt32() == 2).GetProperty("pmId").GetString());
    }

    [Fact]
    public void Row3_6b_ManagerTools_NameTheirModeAndFilter()
    {
        var jobs = new[] { Job("1", est: 100), Job("2", est: 0) };
        foreach (var answer in new[] { PmPerformanceTool.Answer(jobs, 5, 1), DmPerformanceTool.Answer(jobs, 5, 1) })
        {
            var view = Json(answer).GetProperty("view");
            Assert.Contains("Has Hours + Fee", view.GetProperty("jobsFilter").GetString(), StringComparison.Ordinal);
            Assert.Contains("Target Rate", view.GetProperty("hoursBudget").GetString(), StringComparison.Ordinal);
            Assert.Equal(2, view.GetProperty("jobs").GetInt32());
        }
        Assert.Contains("the default view of the WPF Historical Analytics PM tab", Ask(), StringComparison.Ordinal);
    }

    // ── 3-9: each load keeps its own rates ──

    private static FxRates At(decimal usd) => FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 6, 2), usd) }, Array.Empty<FxYearFinalRate>(),
        FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36" }), new DateOnly(2026, 12, 22));

    [Fact]
    public void Row3_9_TwoLoads_EachKeepsItsOwnRates()
    {
        var shared = new ProjectAnalyticsService(new DeltekOdbcOptions(), new FinancialsOptions { BilledUsdToCadRate = "1.36", FxRatesSource = new FixedFxRatesSource(At(1.50m)) });
        double Attach(FxRates rates)
        {
            var job = new HistoricalProjectRow { Wbs1 = "1", Org = "USA" };
            shared.AttachRevenueTimelines(new List<HistoricalProjectRow> { job }, new Dictionary<string, List<PeriodRevenue>> { ["1"] = new() { new("202606", 100) } }, rates);
            return job.RevenueTimeline!.Single().Billed;
        }
        Assert.Equal((139.0, 140.0), (Math.Round(Attach(At(1.39m)), 6), Math.Round(Attach(At(1.40m)), 6)));
        // The server's one shared service holds no rate that a second load could replace.
        Assert.DoesNotContain(typeof(ProjectAnalyticsService).GetFields(BindingFlags.Instance | BindingFlags.NonPublic), f => f.FieldType == typeof(FxRates));
        foreach (var caller in new[] { "PmPerformanceTool.cs", "DmPerformanceTool.cs", "ProjectDetailTool.cs", "RevenueTimelineTool.cs" })
            Assert.Matches(new Regex(@"AttachRevenueTimelines\([^;]*\.Rates\)"), Source("Kor.Operations.Mcp", "Tools", caller));
        Assert.Matches(new Regex(@"AttachRevenueTimelines\([^;]*\.Rates\)"), Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsService.cs"));
    }

    // ── 3-10a, 3-10b: one pool of similar jobs ──

    [Fact]
    public void Row3_10a_PeerPool_IsTheSimilarJobsList()
    {
        var jobs = new List<HistoricalProjectRow>
        {
            Job("S", fee: 100_000, billed: 0), Job("near", fee: 101_000, billed: 0), Job("two", fee: 102_000, billed: 0), Job("three", fee: 99_000, billed: 0),
            Job("early", fee: 100_500, billed: 0, early: 2), Job("over", fee: 50_000, billed: 100_000), Job("small", fee: 100_000, billed: 0, eng: 20), Job("open", fee: 100_000, billed: 0, status: "A"),
        };
        var pool = ProjectAnalyticsService.PeerPool(jobs);
        Assert.Equal(100_000, pool.Single(p => p.Wbs1 == "over").Fee);   // the Total Fee, as the list compares
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(jobs);
        vm.SelectedRow = jobs[0];
        Assert.Equal(vm.SimilarProjects.Select(p => p.Wbs1).OrderBy(x => x, StringComparer.Ordinal), pool.Where(p => p.Wbs1 != "S").Select(p => p.Wbs1).OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void Row3_10b_TheJobsRead_HoldsTheTaskLevelEmptyToo()
    {
        var sql = ProjectSql();
        var where = sql[sql.IndexOf("WHERE (pr.WBS2 IS NULL", StringComparison.Ordinal)..sql.IndexOf("ORDER BY pr.Fee DESC", StringComparison.Ordinal)];
        Assert.Contains("(pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')", where, StringComparison.Ordinal);
    }

    // ── 3-11a, 3-11b ──

    [Fact]
    public void Row3_11a_LowNetMark_WithANegativeQuartile()
    {
        object Mark(double net, double limit, bool sample) => new LessThanConverter().Convert(new object[] { net, limit, false, 80.0, sample }, typeof(bool), "", CultureInfo.InvariantCulture);
        Assert.Equal(true, Mark(-20, -10, true));
        Assert.Equal(false, Mark(-5, -10, true));
        Assert.Equal(true, Mark(-5, 0, true));      // a quartile of exactly zero is a limit
        Assert.Equal(false, Mark(-5, 0, false));    // no job to take a quartile from is not
        Assert.Contains("Path=\"DataContext.HasNetRateSample\"", Window(), StringComparison.Ordinal);
    }

    [Fact]
    public void Row3_11b_MonthsToFirstBill_SaysNetBill()
    {
        Assert.Contains("the first month in which its invoices less its credits are above zero", Metric(new PmPerformanceSummaryRow { Pm = "A" }, "Avg Months to First Bill").Tooltip, StringComparison.Ordinal);
        Assert.Contains("invoices less its credits are above zero", Ask(), StringComparison.Ordinal);
    }

    // ── 3-14, 3-19, 3-22: nothing to divide by is a dash; a true zero is a zero ──

    [Fact]
    public void Row3_14_NoFeeJob_ShowsADash_TrueZeroNetRate_ShowsZero()
    {
        static object Show(string format, params object[] values) => new FigureOrDashConverter().Convert(values, typeof(string), format, CultureInfo.InvariantCulture);
        var noFee = Job("1", fee: 0, billed: 0);
        Assert.Equal("—", Show("P0", noFee.PercentBilledWithUnposted, noFee.TotalFee));
        var paidOut = Job("2", fee: 1_000, billed: 0, eng: 100, sub: 1_000);
        Assert.Equal("$0", Show("$#,##0;-$#,##0", paidOut.NetFeePerHr, paidOut.TotalEngDraft, paidOut.HoursIncomplete));
        Assert.Equal("—", Show("$#,##0;-$#,##0", 0.0, 100.0, true));       // labour before 2019: no rate
        Assert.Equal("—", Show("N0", paidOut.EstEngBudget, paidOut.EstEngBudget));
        // A group with hours and suppliers and no fee: a net rate below zero is shown, though its fee per hour is zero.
        Assert.Equal("-$5", Show("$#,##0;-$#,##0", -5.0, 0.0));
        Assert.Equal("-$5", HistoricalAnalyticsViewModel.RateText(-5, 0));

        string Ai(HistoricalProjectRow job)
        {
            var vm = new HistoricalAnalyticsViewModel { SelectedHoursFilter = "All" };
            vm.SetRows(new List<HistoricalProjectRow> { job });
            vm.SelectedRow = job;
            return AnalyticsAiService.BuildContext(vm);
        }
        Assert.Contains("Supplier %: —", Ai(noFee), StringComparison.Ordinal);
        Assert.Contains("Billed: $0 (—)", Ai(noFee), StringComparison.Ordinal);
        Assert.Contains("Est Eng Budget: —", Ai(noFee), StringComparison.Ordinal);
        Assert.Contains("Net $/Hr: $0", Ai(paidOut), StringComparison.Ordinal);
        Assert.Contains("Supplier %: 100", Ai(paidOut), StringComparison.Ordinal);
    }

    /// <summary>Code review of 23 Dec: the "vs" fee per hour is the people's on Performance Summary and the jobs' elsewhere, so a change of view must say it moved.</summary>
    [Fact]
    public void Row3_14_TheVsFeePerHour_FollowsTheView()
    {
        var vm = new HistoricalAnalyticsViewModel { ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView };
        vm.SetRows(new List<HistoricalProjectRow> { Job("1") });
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.ViewMode = "Projects";
        Assert.Contains(nameof(vm.FeePerHrComparisonShown), told);
        Assert.Equal(100.0, vm.FeePerHrComparisonShown);
    }

    [Fact]
    public void Row3_19_ZeroFeeGroup_SupplierShareIsADash()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x", ProjectCount = 1 });
        Assert.Equal("—", Metric(vm, "Supplier %").Value);
        vm.SetConstructionTypeDetail(new ConstructionTypeSummaryRow { ConstructionType = "x", ProjectCount = 1 });
        Assert.Equal("—", Metric(vm, "Supplier %").Value);
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x", ProjectCount = 1, TotalFee = 100, AvgFeePerHr = 10, RatedHours = 10 });
        Assert.StartsWith("0", Metric(vm, "Supplier %").Value, StringComparison.Ordinal);
        Assert.Equal("$0", Metric(vm, "Net Fee Per Hour").Value);   // suppliers took the whole fee: a rate of zero, not no rate
        // 3-14's last part: hours and no fee is a rate of $0; no hours is no rate. In the grids too (FeePerHrCell).
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x", ProjectCount = 1, RatedHours = 10 });
        Assert.Equal(("$0", "$0"), (Metric(vm, "Fee Per Hour").Value, Metric(vm, "Net Fee Per Hour").Value));
        vm.SetConstructionTypeDetail(new ConstructionTypeSummaryRow { ConstructionType = "x", ProjectCount = 1 });
        Assert.Equal(("—", "—"), (Metric(vm, "Fee Per Hour").Value, Metric(vm, "Net Fee Per Hour").Value));
        Assert.Equal((0.0, null, 0.0, null), (new FeeBandSummaryRow { RatedHours = 10 }.FeePerHrCell, new FeeBandSummaryRow().FeePerHrCell,
            new ConstructionTypeSummaryRow { RatedHours = 10 }.FeePerHrCell, new ConstructionTypeSummaryRow().FeePerHrCell));
        Assert.Contains("a job with no production hours has no rate either and is not counted here", Window(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Row3_22_NoDatedJobs_SixMonthShareIsADash()
    {
        var jobs = new[] { Job("1", early: 1), Job("2", early: 1) };   // no open date, no client, every job before 2019
        var row = Assert.Single(PmPerformanceService.Build(jobs));
        foreach (var label in new[] { "% Billed Within 6 Months", "Repeat Rate", "Fee Per Hour", "Billed Per Hour", "Internal Fee/Hr" })
            Assert.StartsWith("—", Metric(row, label).Value, StringComparison.Ordinal);
        var sent = Json(PmPerformanceTool.Answer(jobs, 5, 1)).GetProperty("rows")[0];
        foreach (var field in new[] { "pctBilledWithin6Months", "billedPerHr", "avgFeePerHr", "repeatRate" }) Assert.True(IsNull(sent, field), field);
        // A real base that comes to nothing is 0, not a dash.
        var real = Assert.Single(PmPerformanceService.Build(new[] { Job("3", billed: 0, open: new DateTime(2025, 1, 1), client: "C") }));
        Assert.StartsWith("0", Metric(real, "% Billed Within 6 Months").Value, StringComparison.Ordinal);
        Assert.StartsWith("0", Metric(real, "Repeat Rate").Value, StringComparison.Ordinal);
        Assert.Equal("$0", Metric(real, "Billed Per Hour").Value);
    }

    // ── 3-15, 3-16, 3-38 ──

    [Fact]
    public void Row3_15_NetFeePerHour_IsNotCalledEarned()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x", ProjectCount = 1 });
        Assert.DoesNotContain("real rate", Metric(vm, "Net Fee Per Hour").Tooltip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("billed or not yet", Metric(vm, "Net Fee Per Hour").Tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain("REAL rate the firm earns", Window(), StringComparison.Ordinal);
        Assert.DoesNotContain("the grades' fee bands read", Source("Kor.Operations.Business", "Analytics", "AnalyticsModels.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Row3_16_UnpostedCredit_AiTextMatchesTheGrid()
    {
        var job = Job("1", fee: 100, billed: 100, unposted: -20);
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { job });
        vm.SelectedRow = job;
        var billed = Regex.Match(AnalyticsAiService.BuildContext(vm), @"Billed: [^|\n]*").Value;
        Assert.StartsWith($"Billed: $80 ({job.PercentBilledWithUnposted:P0})", billed, StringComparison.Ordinal);
        Assert.Contains("posted $100", billed, StringComparison.Ordinal);
        // The mark on the cell: a credit not yet posted is unposted billing too (class K8, UnpostedBilling.Has).
        Assert.True(job.HasUnpostedBilling);
        Assert.True(Assert.Single(PmPerformanceService.Build(new[] { job })).HasUnpostedBilling);
        Assert.False(Job("2").HasUnpostedBilling);
    }

    [Fact]
    public void Row3_38_AskPrompt_MarginUsesEveryInvoice()
    {
        Assert.DoesNotContain("(FeeBilled - TotalCost) / FeeBilled", Ask(), StringComparison.Ordinal);
        Assert.Contains("(every invoice - TotalCost) / every invoice, where every invoice = feeBilled + unpostedFeeBilled", Ask(), StringComparison.Ordinal);
    }

    // ── 3-17, 3-24c, 3-42: Ian's rules, built as they are and marked ──

    [Fact]
    public void Row3_17_24c_42_TheRulesAreMarkedAsAssumptions()
    {
        var vm = new HistoricalAnalyticsViewModel();
        Assert.Contains(FinancialCaveats.NotActiveCountsAsClosed, vm.BudgetAccuracyCardTooltip, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.NotActiveCountsAsClosed, Metric(new PmPerformanceSummaryRow { Pm = "A" }, "Estimation Accuracy").Tooltip, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.HoursScopeNote, Window(), StringComparison.Ordinal);
        foreach (var s in new[] { FinancialCaveats.NotActiveCountsAsClosed, FinancialCaveats.HoursScopeNote, EmployeePerformanceService.ProjectHealthRule })
            Assert.Contains(FinancialCaveats.NotConfirmedByPartners, s, StringComparison.Ordinal);
        Assert.Contains(EmployeePerformanceService.ProjectHealthRule, Json(EmployeePerformanceTool.Answer(new List<EmployeeSummaryRow>(), "", null, 1, 0, 0, 1)).GetProperty("methodology").GetString(), StringComparison.Ordinal);
    }

    // ── 3-18: an open invoice with no date ──

    [Fact]
    public void Row3_18_UndatedOpenInvoice_IsShownApart()
    {
        var sql = ProjectSql();
        Assert.Contains("CASE WHEN COALESCE(DueDate, InvoiceDate) IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("inv.DaysPastDue IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("Binding ArUndated", Window(), StringComparison.Ordinal);
        var job = new HistoricalProjectRow { Wbs1 = "1", Pm = "Ann", Fee = 1_000, EngHrs = 10, Status = "C", ArTotal = 300, ArCurrent = 200, ArUndated = 100, ArOpenDebit = 300, ArUndatedDebit = 100 };
        var row = Assert.Single(PmPerformanceService.Build(new[] { job }));
        Assert.Equal("$100", Metric(row, "AR With No Date").Value);
        Assert.Contains("$100 of it has no date in Deltek", Metric(row, "AR Management").Tooltip, StringComparison.Ordinal);
        Assert.Equal(100, Json(ProjectDetailTool.Answer(job, 1)).GetProperty("project").GetProperty("arUndated").GetDouble());
        Assert.Equal(100, Json(PmPerformanceTool.Answer(new[] { job }, 1, 1)).GetProperty("rows")[0].GetProperty("arOpenUndated").GetDouble());
        // None: no line for it.
        Assert.DoesNotContain(PmMetrics(new PmPerformanceSummaryRow { Pm = "A" }), m => m.Label == "AR With No Date");
    }

    private static List<DetailMetric> PmMetrics(PmPerformanceSummaryRow row)
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetPmSummaryDetail(row, "Project Manager");
        return vm.DetailMetrics.ToList();
    }

    // ── 3-20: the year table's words ──

    [Fact]
    public void Row3_20_TheYearTable_SaysWhatItsStartIs()
    {
        HistoricalProjectRow On(int n, int month) => new() { Wbs1 = $"{month}-{n}", OpenDate = new DateTime(2025, month, 2) };
        var note = YearTrendService.OpenDateCoverageNote(Enumerable.Range(1, 4).Select(n => On(n, 1)).Concat(Enumerable.Range(1, 5).Select(n => On(n, 2))).ToList());
        Assert.DoesNotContain("only from", note, StringComparison.Ordinal);
        Assert.Contains("February 2025, the first month with 5 or more dated jobs", note, StringComparison.Ordinal);
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetYearTrendDetail(new YearTrendRow { Year = 2025, ProjectCount = 1 });
        Assert.Equal("—", Metric(vm, "Fee On Active Jobs").Value);
        Assert.Equal("—", Metric(vm, "Supplier %").Value);
    }

    // ── 3-21: what the parts of the manager score count ──

    [Fact]
    public void Row3_21_DeliveryTip_OneOfTwo_SaysOneOfTwo()
    {
        var jobs = new[] { Job("1", eng: 100, est: 100), Job("2", eng: 500, est: 100), Job("3", eng: 10) };
        var row = Assert.Single(PmPerformanceService.Build(jobs));
        var tip = Metric(row, "Delivery Health").Tooltip;
        Assert.Contains("1 of the 2 jobs with an estimate", tip, StringComparison.Ordinal);
        Assert.DoesNotContain("50 means none had one", tip, StringComparison.Ordinal);
        Assert.Contains("a job with no hours yet counts as within it", tip, StringComparison.Ordinal);
        Assert.Contains("the due date where there is one, else the invoice date", Metric(row, "AR Management").Tooltip, StringComparison.Ordinal);
        var sent = Json(PmPerformanceTool.Answer(jobs, 5, 1));
        Assert.Equal((1, 2), (sent.GetProperty("rows")[0].GetProperty("deliveryJobsWithin").GetInt32(), sent.GetProperty("rows")[0].GetProperty("deliveryJobs").GetInt32()));
        foreach (var text in new[] { sent.GetProperty("methodology").GetString()!, Json(DmPerformanceTool.Answer(jobs, 5, 1)).GetProperty("methodology").GetString()!, Ask() })
        {
            Assert.Contains("the due date where there is one, else the invoice date", text, StringComparison.Ordinal);
            Assert.Contains("50 can also be a measured half", text, StringComparison.Ordinal);
        }
    }

    // ── 3-23: billed fee per hour names its hours ──

    [Fact]
    public async Task Row3_23_BilledFeePerHour_NamesItsHours()
    {
        var jobs = new[] { Job("1"), Job("2", early: 1) };
        var row = Assert.Single(Grade(jobs, Hours("A", "1", 100), Hours("A", "2", 600)));
        Assert.Equal((100.0, 600.0), (row.RatedProductionHrs, row.UnratedProductionHrs));
        var shown = Metric(await Open(row), "Billed Fee Per Hour");
        Assert.Equal("$100", shown.Value);
        Assert.Contains("the 100 production hours on jobs that have a rate; 600 h", shown.Tooltip, StringComparison.Ordinal);
        Assert.Contains("over 100 h on jobs that have a rate", GradeReviewSheet.Html(Rated(row, true), new DateTime(2026, 12, 23)), StringComparison.Ordinal);
        var none = Assert.Single(Grade(jobs, Hours("A", "2", 600)));
        Assert.Equal("—", Metric(await Open(none), "Billed Fee Per Hour").Value);
        var sent = Json(EmployeePerformanceTool.Answer(new[] { row, none }, "", null, 5, 0, 0, 1)).GetProperty("rows");
        Assert.Contains(sent.EnumerateArray(), r => r.GetProperty("ratedProductionHrs").GetDouble() == 100 && r.GetProperty("feePerHr").GetDouble() == 100);
        Assert.Contains(sent.EnumerateArray(), r => r.GetProperty("ratedProductionHrs").GetDouble() == 0 && IsNull(r, "feePerHr"));
    }

    private static EmployeeSummaryRow Rated(EmployeeSummaryRow row, bool graded) { row.HasGrade = graded; return row; }

    // ── 3-24a, 3-24b, 3-4c: the employee tool ──

    private static EmployeeSummaryRow Person(string id, string role, double score, bool graded = true) => new()
    {
        EmployeeId = id, EmployeeName = "Person " + id, GradeRole = role, ProductivityScore = score, ScoreLow = score, ScoreHigh = score, HasGrade = graded, BillableRateScore = score, EfficiencyScore = score,
    };

    [Fact]
    public void Row3_24a_TopOne_IsNotChosenByRoleName()
    {
        var top = Json(EmployeePerformanceTool.Answer(new[] { Person("D", "Drafting", 70), Person("E", "Engineering", 90), Person("N", "Engineering", 0, graded: false) }, "", null, 1, 0, 0, 1)).GetProperty("rows");
        Assert.Equal("E", Assert.Single(top.EnumerateArray()).GetProperty("employeeId").GetString());
    }

    [Fact]
    public void Row3_24b_Ungraded_ScoreIsNull()
    {
        var row = Json(EmployeePerformanceTool.Answer(new[] { Person("N", "Engineering", 0, graded: false) }, "", null, 1, 0, 0, 1)).GetProperty("rows")[0];
        foreach (var field in new[] { "productivityScore", "scoreLow", "scoreHigh", "billableRateScore", "efficiencyScore" }) Assert.True(IsNull(row, field), field);
    }

    [Fact]
    public void Row3_4c_Tool_SaysHowManyAreLeftOut()
    {
        Dated.Build(new[] { Job("1") }, new[] { Hours("A", "1", 600), Hours("B", "1", 600), Hours("GONE", "1", 600, gradable: false) }, new[] { "B", "NOTIME", "GONE" }, out var leftOut);
        Assert.Equal(1, leftOut);   // of the three IDs on the list only one person would have had a row
        var sent = Json(EmployeePerformanceTool.Answer(new List<EmployeeSummaryRow>(), "", null, 1, 3, leftOut, 1)).GetProperty("leftOutList");
        Assert.Equal((3, 1), (sent.GetProperty("ids").GetInt32(), sent.GetProperty("peopleLeftOut").GetInt32()));
    }

    // ── The window itself, drawn on made-up jobs with the Everything filter, to be looked at (%TEMP%\kor-package6) ──

    [Fact]
    public void TheWindow_DrawsTheDashes_AndTheUndatedLine() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var window = new HistoricalAnalyticsWindow(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" });
        var vm = (HistoricalAnalyticsViewModel)window.DataContext;
        var losses = Enumerable.Range(1, 6).Select(i => Job("7000" + i, fee: 10_000, billed: 5_000, eng: 100, sub: 10_000 + 1_000 * i, est: 90)).ToList();
        var noFee = Job("80001", fee: 0, billed: 0, eng: 60);
        var undated = new HistoricalProjectRow { Wbs1 = "80002", Name = "Undated invoice", Pm = "Ann", Status = "A", Fee = 1_000, FeeBilled = 1_000, SubCost = 1_000, EngHrs = 100, ArTotal = 300, ArCurrent = 200, ArUndated = 100 };
        vm.SelectedHoursFilter = "All";
        vm.SetRows(losses.Concat(new[] { noFee, undated, Job("80003", fee: 0, billed: 0, eng: 0) }).ToList());
        void Draw(string name) => InspectionsWindowRenderTests.Render(window, new System.Windows.Size(1900, 1500),
            Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-package6")).FullName, name + ".png"));
        List<string> Words() => SmallFaultsRow10707Tests.Under((System.Windows.DependencyObject)window.Content).OfType<System.Windows.Controls.TextBlock>()
            .Select(t => new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text).ToList();

        vm.SelectedRow = noFee;
        Draw("no-fee-job");
        Assert.DoesNotContain("No date", Words());
        Assert.DoesNotContain("NaN", string.Join("|", Words()), StringComparison.Ordinal);
        Assert.Contains("—", Words());
        // 3-11a: the net rates here are -60 to 0, the limit is -50; the one job under it is on a striped row, where no mark was drawn.
        Assert.Equal(-50, vm.P25NetFeePerHr, 6);
        System.Windows.Media.Color Back(HistoricalProjectRow job) => ((System.Windows.Media.SolidColorBrush)SmallFaultsRow10707Tests.Under((System.Windows.DependencyObject)window.Content)
            .OfType<System.Windows.Controls.DataGridRow>().First(r => ReferenceEquals(r.Item, job)).Background).Color;
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xFE, 0xF2, 0xF2), Back(losses[5]));   // low earning rate
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xFF, 0xFB, 0xEB), Back(losses[1]));   // high supplier costs, on a striped row too
        vm.SelectedRow = undated;
        Draw("undated-invoice-and-zero-net-rate");
        var words = Words();
        Assert.Contains("No date", words);
        Assert.Contains("$0", words);
        vm.ViewMode = "PM Summary";
        Draw("pm-summary");
        vm.ViewMode = "Fee Bands";
        Draw("fee-bands");
    });


    // ── What the rows move on KOR's own data: counts only, no name ──

    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    [Trait("Speed", "Slow")]
    public async Task Live_WhatTheRowsMove()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (all, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var dated = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        LiveReport.RequireSample("jobs", all.Count, 100);
        LiveReport.RequireSample("hours rows", hours.Count, 100);
        var shown = all.Where(r => r.HasHoursAndFee).ToList();
        void Say(string row, string text) => _out.WriteLine($"{row}: {text}");
        Say("LIVE", $"{DateTime.Now:yyyy-MM-dd HH:mm}, {all.Count} jobs, {shown.Count} shown by default, {hours.Count} hours rows");

        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var now = EmployeePerformanceService.Build(all, hours, dated, excluded, out var leftOut);
        Say("3-4a", $"{EmployeeAnalyticsService.PeopleWithNoStatus(hours)} people with recent time and no status, {hours.Where(h => h.StatusUnknown).Select(h => h.EmployeeId).Distinct().Count()} with any time; {now.Count} rows, {now.Count(r => r.HasGrade)} graded; {leftOut} left out by the list");
        var lookup = all.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medians = EmployeePerformanceService.BandMedians(lookup.Values);
        var after = ContributionModel.Fit(lookup, dated, EmployeePerformanceService.PersonOf(hours), medians);
        var before = ContributionModel.Fit(lookup, dated.Where(h => h.EngHrs + h.DraftHrs > 0).ToList(), EmployeePerformanceService.PersonOf(hours), medians);
        Say("D31", $"{hours.GroupBy(h => h.EmployeeId).Count(g => g.Sum(h => h.RecentEngHrs) < 0 || g.Sum(h => h.RecentDraftHrs) < 0)} people with a role below zero; {hours.Count(h => h.RecentEngHrs + h.RecentDraftHrs < 0)} negative hours rows; value estimates that move {after.Count(a => !before.TryGetValue(a.Key, out var b) || Math.Abs(a.Value.Effect - b.Effect) > 1e-9)} of {after.Count}, largest {after.Where(a => before.ContainsKey(a.Key)).Select(a => Math.Abs(a.Value.Effect - before[a.Key].Effect)).DefaultIfEmpty().Max():0.0000}");
        var lines = now.SelectMany(r => r.WorkedLines).ToList();
        Say("D33", $"{lines.Count(w => !w.HasIndex && !w.HoursIncomplete)} of {lines.Count} working lines have no typical rate");
        foreach (var (who, rows) in new[] { ("PM", PmPerformanceService.Build(shown)), ("DM", DmPerformanceService.Build(shown)) })
            Say("3-6a, 3-22, 3-18", $"{who}: {rows.Count} lines, {rows.Count(r => r.PmId.Length > 0 && r.Pm.EndsWith($"({r.PmId})", StringComparison.Ordinal))} share a name; no rate {rows.Count(r => !r.HasRate)}, no dated fee {rows.Count(r => !r.HasDatedFee)}, no client {rows.Count(r => !r.HasClients)}; undated AR {rows.Sum(r => r.TotalArUndated):N0}");
        Say("3-18", $"{all.Count(r => r.ArUndated != 0)} jobs with an open invoice of no date, {all.Sum(r => r.ArUndated):N0} CAD of {all.Sum(r => r.ArTotal):N0}");
        Say("3-14", $"no fee {all.Count(r => Math.Abs(r.TotalFee) < 0.01)}, no production hours {all.Count(r => Math.Abs(r.TotalEngDraft) < 0.01)}, no estimate {all.Count(r => r.EstEngBudget <= 0)} of {all.Count} (Everything filter); shown by default: no estimate {shown.Count(r => r.EstEngBudget <= 0)}, a net rate of exactly zero {shown.Count(r => !r.HoursIncomplete && r.NetFeePerHr == 0)}");
        Say("3-16", $"{all.Count(r => r.UnpostedFeeBilled < 0 && r.HasUnpostedBilling)} jobs with a credit not yet posted, {shown.Count(r => r.UnpostedFeeBilled < 0 && r.HasUnpostedBilling)} of them shown by default");
        Say("3-23", $"{now.Count(r => r.UnratedProductionHrs > 0)} people with hours on unrated jobs, {now.Count(r => r.RatedProductionHrs <= 0)} with none rated");
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(all);
        Say("3-11a", $"low net rate limit, default view: {vm.P25NetFeePerHr:N2}");
    }

    // ── 1-44a, 3-35, 3-37: the marks ──

    [Fact]
    public void Row1_44a_TheJobTools_CarryTheArAssumption()
    {
        var job = Job("1", status: "A");
        foreach (var answer in new[] { ProjectDetailTool.Answer(job, 1), AtRiskProjectsTool.Answer(new[] { job }, 1, 1), PmPerformanceTool.Answer(new[] { job }, 1, 1), DmPerformanceTool.Answer(new[] { job }, 1, 1) })
            Assert.Contains(FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed, Json(answer).GetProperty("assumptionsNotConfirmed").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public void Row3_35_37_SupplierAndArFigures_CarryTheirMarks()
    {
        var pm = PmMetrics(new PmPerformanceSummaryRow { Pm = "A", ProjectCount = 1 });
        foreach (var label in new[] { "Supplier %", "Internal Fee/Hr", "Supplier Costs" })
            Assert.Contains(FinancialCaveats.AssumeSupplierCostShort, pm.First(m => m.Label == label).Tooltip, StringComparison.Ordinal);
        foreach (var label in new[] { "AR Outstanding", "AR 90+ Days", "AR Management" })
            Assert.Contains(FinancialCaveats.AssumeLedgerOnlyShort, pm.First(m => m.Label == label).Tooltip, StringComparison.Ordinal);
        var vm = new HistoricalAnalyticsViewModel();
        void Marks()
        {
            foreach (var label in new[] { "Net Fee Per Hour", "Supplier %" }) Assert.Contains(FinancialCaveats.AssumeSupplierCostShort, Metric(vm, label).Tooltip, StringComparison.Ordinal);
            Assert.Contains(FinancialCaveats.AssumeLedgerOnlyShort, Metric(vm, "AR Outstanding").Tooltip, StringComparison.Ordinal);
        }
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x" }); Marks();
        vm.SetConstructionTypeDetail(new ConstructionTypeSummaryRow { ConstructionType = "x" }); Marks();
        vm.SetYearTrendDetail(new YearTrendRow { Year = 2025 }); Marks();

        // The job panel's own labels, and /ask's text of a selected job.
        var xaml = Window();
        foreach (var label in new[] { "\"Supplier Costs\"", "\"Supplier %\"" })
            Assert.Matches(new Regex($@"Text={label} [^>]*{Regex.Escape(FinancialCaveats.AssumeSupplierCostShort)}"), xaml);
        Assert.Matches(new Regex($@"Text=""AR Outstanding"" [^>]*{Regex.Escape(FinancialCaveats.AssumeLedgerOnlyShort)}"), xaml);
        Assert.DoesNotMatch(new Regex(@"ToolTip=""[^""]*billings do not\.(?! Invoices open in the ledger only)"), xaml);   // every AR tip of the window
        Assert.DoesNotContain(Regex.Matches(xaml, @"ToolTip=""Supplier costs as [^""]*"""), m => !m.Value.Contains(FinancialCaveats.AssumeSupplierCostShort, StringComparison.Ordinal));
        var job = Job("1");
        var ai = new HistoricalAnalyticsViewModel();
        ai.SetRows(new List<HistoricalProjectRow> { job });
        ai.SelectedRow = job;
        var text = AnalyticsAiService.BuildContext(ai);
        Assert.Contains(FinancialCaveats.AssumeSupplierCostShort, text, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.AssumeLedgerOnlyShort, text, StringComparison.Ordinal);
    }
}

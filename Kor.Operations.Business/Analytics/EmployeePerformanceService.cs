#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools;

/// <summary>
/// Employee Summary: one row per person, graded on the REVIEW PERIOD (row 10365). Ian, 19 Dec: "as accurate as
/// possible so we can actually use it as a tool for reviews"; "We need to be VERY clear on HOW we do that".
///
/// HOW A GRADE IS CALCULATED (the evidence for each step is in HistoricalEmployeeSummaryLiveTests, live 19 Dec):
///  1. Periods: billable time, the role and the 500 hours are the last <see cref="ReviewWindowMonths"/> months of Deltek time. Value is
///     every job worked on since 2020, a job's weight halving for every <see cref="ContributionModel.HalfLifeMonths"/> months of its age
///     (Ian 23 Dec, "switch", #160720), each job's billed $/hr over its WHOLE LIFE (Ian 21 Dec, #157883). Career figures are shown
///     beside it, never mixed in.
///  2. Billable % = hours on real project numbers, plus BD / marketing hours (<see cref="BdWbs1"/>) at
///     <see cref="BdCreditWeight"/>, ÷ AVAILABLE hours (all
///     hours minus leave: <see cref="LeaveWbs1"/>, and General Overhead on the days the office was closed, <see cref="OfficeClosures"/>).
///     Leave is not performance (Jason Stuart had 241 h of holiday, vacation and time off counted against him).
///  3. Value, like with like and teammates held constant: each project's billed fee (posted + unposted) ÷ its
///     production hours, divided by the median of that for projects of the same fee size (<see cref="FeeBands"/>;
///     construction type is blank on 9,025 of 10,116 projects, fee size is never blank), capped at
///     <see cref="ProjectIndexCap"/>. Fixed-fee work is billed by project (record #157020), so the person's OWN effect
///     is estimated across the projects since 2020 and their changing teams by <see cref="ContributionModel"/> (ridge "adjusted
///     plus-minus"; the evidence for it and its limits are there), with an 80% range. The plain average of the last 24 months'
///     jobs is kept as RawValueIndex for comparison only.
///  4. Each part is compared with the TYPICAL (median) graded person in the same role (Engineering or Drafting, by
///     their production hours): 100 = typical. No ranking, no curve: 2% below typical is 2% below.
///  5. Score = 75 + 0.80 × (billable part − 100) + 1.20 × (value part − 100), held within 0..100. Typical = 75 (B).
///  6. Partners are graded by the same rule as everyone, in Engineering or Drafting by their hours (Ian 19 Dec:
///     "I WANT partners included in the grading", "Why are we grading them differently?"; record #157036). No grade
///     ("n/a", with the reason) only for anyone under <see cref="MinGradeProductionHours"/> production hours.
///  Project health is shown, not graded: it is the PM's estimate and the project's outcome.
/// </summary>
public static class EmployeePerformanceService
{
    public const int ReviewWindowMonths = 24;
    /// <summary>D35 (third review, 23 Dec): the number of the grading rule a saved quarterly grade was made by, written with each
    /// saved grade (EmployeeScoreSnapshots.RuleVersion, migration 018) and read back, so a grade saved under another rule is
    /// never shown as a quarter of this one. RAISE IT whenever the rule changes what a score means: the period, the weights, the spread,
    /// which jobs are rated, who is in a team. 1 = the rule of 22 Dec 2026 (last 24 months, each job at its whole-life rate,
    /// jobs with labour before 2019 not rated); 2 = the rule of 23 Dec 2026 (the value of work on every job
    /// since 2020, a job's weight halving for every 24 months of its age; the rest as 1); 3 = the rule of 24 Dec 2026
    /// (every score twice as far from typical, PerformanceScoring.Spread; the rest as 2); 4 = the same day's second change (the hours of an
    /// office closure are leave, <see cref="OfficeClosures"/>; the rest as 3). A row with no number was saved before versions existed.</summary>
    public const int GradeRuleVersion = 4;
    /// <summary>3-5: the day the rule numbered <see cref="GradeRuleVersion"/> last changed (Ian's "make the grade spreads larger", #161018, and
    /// office closures counted as time off, #161023, both 24 Dec 2026).
    /// GradeTrust may not quote, as measured on the current grade, a test run before this day, unless it says
    /// what changed since and why the test still holds.</summary>
    public static readonly DateTime GradeRuleDate = new(2026, 12, 24);
    /// <summary>The one text that says which period each part of a grade covers (Ian 23 Dec, #160720; the whole-life rate, 21 Dec,
    /// #157883); shown wherever a grade is explained. It names <see cref="ReviewWindowMonths"/> and <see cref="ContributionModel.HalfLifeMonths"/> in words.</summary>
    public const string PeriodRule = "A person's billable time, their role and the 500 hours a grade needs are from the last 24 months. The value of their work is from every job they worked on since 2020, and older jobs count less: a job's weight halves for every 24 months of its age. What each job bills per hour of engineering and drafting is taken over the job's whole life. " + HistoricalProjectRow.HoursIncompleteRule;
    /// <summary>3-24c (third review, 23 Dec): what the project health figure counts, said wherever it is sent.</summary>
    public const string ProjectHealthRule = "Project health counts the hours on a job with no engineering estimate as on track, reads engineering hours only (for a drafter too) and is 100 when there are no hours: assumptions, " + FinancialCaveats.NotConfirmedByPartners + ".";
    public const double MinGradeProductionHours = 500;
    /// <summary>A single project's value index never counts for more than this.</summary>
    public const double ProjectIndexCap = 3.0;
    /// <summary>Projects need this many production hours to set a fee band's typical $/hr.</summary>
    public const double BandMedianMinHours = 50;

    /// <summary>Deltek overhead codes that are leave (read 19 Dec 2026): Time Off, Sick Leave, Vacation, Statutory
    /// Holiday, Banked OT (time off taken from banked overtime).</summary>
    public static readonly IReadOnlyList<string> LeaveWbs1 = new[] { "99999-03", "99999-04", "99999-05", "99999-06", "99999-12" };

    /// <summary>The code KOR has staff book an office closure on ("Please use 99999-00 General for Dec 24, 26, 29, 30, 31, and Jan 2").</summary>
    public const string GeneralOverheadWbs1 = "99999-00";
    /// <summary>The days the office was closed over Christmas and booked on <see cref="GeneralOverheadWbs1"/>, first and last day (Ian 24 Dec 2026,
    /// #161023: closures are time off for everyone). By DAY, never by the note: the notes say it some 40 ways, and a few say only "." or "general".
    /// Read from tkDetail on 24 Dec 2026: on every working day in these spans at least half the staff booked General Overhead, and on the working
    /// day before and after each span a few did. 2 Jan 2026 was closed and 2 Jan 2025 was not. The closures of 2021 and 2022 were booked
    /// on other codes. The last span is the notice in KOR's e-mail signatures (back on Monday 4 Jan 2027). A test fails each December
    /// until that winter's span is added here.</summary>
    public static readonly IReadOnlyList<(DateTime First, DateTime Last)> OfficeClosures = new[]
    {
        (new DateTime(2019, 12, 24), new DateTime(2019, 12, 31)),
        (new DateTime(2020, 12, 24), new DateTime(2020, 12, 31)),
        (new DateTime(2023, 12, 25), new DateTime(2023, 12, 29)),
        (new DateTime(2024, 12, 24), new DateTime(2024, 12, 31)),
        (new DateTime(2025, 12, 24), new DateTime(2026, 1, 2)),
        (new DateTime(2026, 12, 24), new DateTime(2027, 1, 1)),
    };

    /// <summary>The SQL test for a time row that is leave: a leave code, or General Overhead on a day of <see cref="OfficeClosures"/>. The one
    /// place for it; <paramref name="t"/> is the alias of the rows, with WBS1 and TransDate.</summary>
    public static string IsLeaveSql(string t)
        => $"({t}.WBS1 IN ({string.Join(", ", LeaveWbs1.Select(w => $"'{w}'"))}) OR ({t}.WBS1 = '{GeneralOverheadWbs1}' AND (1 = 0" +
           string.Concat(OfficeClosures.Select(c => FormattableString.Invariant($" OR ({t}.TransDate >= '{c.First:yyyyMMdd}' AND {t}.TransDate < '{c.Last.AddDays(1):yyyyMMdd}')"))) + ")))";

    /// <summary>Deltek overhead codes for Business Development (99999-10) and Promotional &amp; Marketing (99999-01). Their
    /// hours count in billable % at <see cref="BdCreditWeight"/> (Ian 19 Dec: "yes" to counting them instead of against the
    /// person, then "not with the same weight as project work that is directly billable"; live then: 1,028 h firm-wide in
    /// 24 months, Jim 293, Conor 153, Omar 108).</summary>
    public static readonly IReadOnlyList<string> BdWbs1 = new[] { "99999-10", "99999-01" };

    public static bool IsBd(string wbs1) => BdWbs1.Contains((wbs1 ?? "").Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>What one BD or marketing hour earns in billable %, as a share of a project hour. Ian 19 Dec: BD should be
    /// "weighed but not with the same weight as project work that is directly billable". Half: it wins the work the
    /// billable hours come from, but earns no fee itself. One number to change if the partners settle on another.</summary>
    public const double BdCreditWeight = 0.5;

    /// <summary>A plain name for where non-billable time went: project numbers as "non-billable time on projects", an
    /// overhead code by its Deltek name with the code ("General Overhead (99999-00)"), or the code alone if unnamed. A
    /// project number missing from the analysed projects (no fee row) is named the same way as an overhead code, by its
    /// Deltek name and number, which is still accurate (review 5746).</summary>
    public static string OverheadKey(string wbs1, bool isProject, string? name = null)
    {
        var w = (wbs1 ?? "").Trim();
        if (isProject) return "non-billable time on projects";
        return string.IsNullOrWhiteSpace(name) ? "overhead " + w : $"{name.Trim()} ({w})";
    }

    /// <summary>Fee sizes for "like with like" (the same bands as Historical's Fee Band view).</summary>
    public static readonly (string Label, double Min, double Max)[] FeeBands =
    {
        ("$0 – $25K", 0.0, 25_000.0),
        ("$25K – $50K", 25_000.0, 50_000.0),
        ("$50K – $100K", 50_000.0, 100_000.0),
        ("$100K – $250K", 100_000.0, 250_000.0),
        ("$250K – $500K", 250_000.0, 500_000.0),
        ("$500K – $1M", 500_000.0, 1_000_000.0),
        ("$1M+", 1_000_000.0, double.MaxValue),
    };

    public static string FeeBandOf(HistoricalProjectRow p)
        // Finding 8: on the Total Fee, as the Fee Bands tab. Before overage, 60058-24 (billed 181,297, fixed fee 0) was a "$0-25K" job.
        => FeeBands.First(b => p.TotalFee < b.Max || b.Max == double.MaxValue).Label;

    /// <summary>Billed fee (posted + unposted) per production hour of a project; 0 = no rate. A job with labour before
    /// 2019 has none (A3): its billing is whole and its hours are not, so the rate would be too high.</summary>
    public static double BilledPerHour(HistoricalProjectRow p) => !p.HoursIncomplete && p.TotalEngDraft > 0 ? p.FeeBilledWithUnposted / p.TotalEngDraft : 0;

    /// <summary>Median billed $/hr per fee band, over projects with BandMedianMinHours+ production hours and a bill.</summary>
    public static Dictionary<string, double> BandMedians(IEnumerable<HistoricalProjectRow> projects)
        => projects.Where(p => p.TotalEngDraft >= BandMedianMinHours && p.FeeBilledWithUnposted > 0 && !p.HoursIncomplete)
            .GroupBy(FeeBandOf)
            .ToDictionary(g => g.Key, g => PerformanceScoring.Median(g.Select(BilledPerHour).ToList()));

    /// <summary>P9 (round 2): the test a job passes to be one of those its fee band's typical rate is the median of; the same
    /// three conditions as <see cref="BandMedians"/>. The written reasons compare a job with typical only when it passes
    /// (the typical of the 98 small jobs with 50+ hours was being compared with all 1,525 small jobs).</summary>
    public static bool InTypicalPool(HistoricalProjectRow p)
        => p.TotalEngDraft >= BandMedianMinHours && p.FeeBilledWithUnposted > 0 && !p.HoursIncomplete;

    /// <summary>A project's value index: its billed $/hr ÷ its fee band's median, capped; null when no median.</summary>
    public static double? ProjectIndex(HistoricalProjectRow p, IReadOnlyDictionary<string, double> medians)
        => !p.HoursIncomplete && medians.TryGetValue(FeeBandOf(p), out var m) && m > 0 ? Math.Min(ProjectIndexCap, BilledPerHour(p) / m) : null;

    /// <summary>Deltek ID to person, as the loader combined them (approved earlier IDs only).</summary>
    public static Dictionary<string, string> PersonOf(IEnumerable<EmployeeProjectHours> hours)
        => hours.Where(h => !string.IsNullOrWhiteSpace(h.SourceEmployeeId)).GroupBy(h => h.SourceEmployeeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().EmployeeId, StringComparer.OrdinalIgnoreCase);

    /// <param name="allProjects">Every project row (not a filtered view): the fee-band medians and the grade must not
    /// move with the screen's filters.</param>
    /// <param name="datedHours">Everyone's hours by quarter since 2020 (LoadQuarterlyEmployeeHoursSync): what the value of work is fitted on. Always asked
    /// for: <paramref name="employeeProjectHours"/> holds no dates, so a caller without them would grade on another rule. Not the billable
    /// time, the role or the 500 hours, which are the last <see cref="ReviewWindowMonths"/> months.</param>
    public static List<EmployeeSummaryRow> Build(
        IReadOnlyList<HistoricalProjectRow> allProjects,
        IReadOnlyList<EmployeeProjectHours> employeeProjectHours,
        IReadOnlyList<QuarterlyEmployeeHours> datedHours,
        IReadOnlyCollection<string> excludedEmployeeIds)
        => Build(allProjects, employeeProjectHours, datedHours, excludedEmployeeIds, out _);

    /// <param name="leftOut">3-4c: how many people the left-out list took from the rows (they are in no typical figure).</param>
    public static List<EmployeeSummaryRow> Build(
        IReadOnlyList<HistoricalProjectRow> allProjects,
        IReadOnlyList<EmployeeProjectHours> employeeProjectHours,
        IReadOnlyList<QuarterlyEmployeeHours> datedHours,
        IReadOnlyCollection<string> excludedEmployeeIds,
        out int leftOut)
    {

        var projectLookup = new Dictionary<string, HistoricalProjectRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in allProjects)
            projectLookup.TryAdd(r.Wbs1, r);
        var medians = BandMedians(projectLookup.Values);
        // Each person's own effect, teammates held constant, over the jobs worked on since 2020, older ones counting less, each at its
        // whole-life billed $/hr (ContributionModel; Ian 23 Dec, #160720). An earlier ID is counted with the current one, as in the rows.
        var contribution = ContributionModel.Fit(projectLookup, datedHours, PersonOf(employeeProjectHours), medians);

        var groups = employeeProjectHours
            .GroupBy(ep => ep.EmployeeId, StringComparer.OrdinalIgnoreCase)
            // D30 (Codex 20 Dec): former staff's hours are in the team fit above, but only current staff are graded.
            .Where(g => g.Any(e => e.IsGradable))
            .Select(g =>
            {
                var allEntries = g.ToList();
                var onProjects = allEntries.Where(e => projectLookup.ContainsKey(e.Wbs1)).ToList();

                // ── Review period ──
                // D31 (Codex 20 Dec): production hours are summed SIGNED over every project before the role and the
                // 500-hour test, so a correction on one job is netted. The project lines (working, below) keep a job left
                // net negative too, so the fee credited drops with the hours; it is not counted as a project worked on.
                var recent = onProjects.Where(e => e.RecentEngHrs + e.RecentDraftHrs > 0).ToList();
                var engHrs = onProjects.Sum(e => e.RecentEngHrs);
                var draftHrs = onProjects.Sum(e => e.RecentDraftHrs);
                // D31 (third review, 23 Dec): a role left below zero by its corrections is taken off the other role, so 510 engineering
                // and -20 drafting is 490 production hours (it was 510, over the 500 a grade needs). Never below zero in all.
                if (engHrs < 0) { draftHrs = Math.Max(0, draftHrs + engHrs); engHrs = 0; }
                else if (draftHrs < 0) { engHrs = Math.Max(0, engHrs + draftHrs); draftHrs = 0; }
                // BD and marketing time earns credit at BdCreditWeight of a project hour (Ian 19 Dec: "yes" to counting it,
                // then "should biz dev be weighed but not with the same weight as project work that is directly billable").
                // Deliberately ALL hours on those codes, whatever the labour code (project hours drop Admin / NonBillable
                // codes): BD is never a project's admin.
                var bdHrs = allEntries.Where(e => IsBd(e.Wbs1)).Sum(e => e.RecentTotalHrs);
                var projectBillable = allEntries.Sum(e => e.RecentBillableHrs);
                var ownBillable = projectBillable + BdCreditWeight * bdHrs;
                var leave = allEntries.Sum(e => e.RecentLeaveHrs);
                var available = allEntries.Sum(e => e.RecentTotalHrs) - leave;
                // Where the rest of the available time went (for the improvement points): hours that are neither project
                // billable, BD nor leave, by code; the largest is named.
                var otherTime = allEntries
                    .Where(e => !IsBd(e.Wbs1) && !LeaveWbs1.Contains(e.Wbs1, StringComparer.OrdinalIgnoreCase))
                    .GroupBy(e => OverheadKey(e.Wbs1, projectLookup.ContainsKey(e.Wbs1), e.Wbs1Name), StringComparer.OrdinalIgnoreCase)
                    .Select(og => (Code: og.Key, Hours: og.Sum(e => e.RecentTotalHrs - e.RecentBillableHrs - e.RecentLeaveHrs)))   // an office closure is leave on an overhead code
                   
                    .Where(o => o.Hours > 0.5)
                    .OrderByDescending(o => o.Hours)
                    .ToList();

                // One line per project (a person with two Deltek IDs can have a row under each, row 10364).
                var working = onProjects
                    .GroupBy(e => e.Wbs1, StringComparer.OrdinalIgnoreCase)
                    .Where(pg => Math.Abs(pg.Sum(e => e.RecentEngHrs + e.RecentDraftHrs)) > 0.004)
                    .Select(pg =>
                    {
                        var p = projectLookup[pg.Key];
                        var hrs = pg.Sum(e => e.RecentEngHrs + e.RecentDraftHrs);
                        var perHour = BilledPerHour(p);
                        var band = FeeBandOf(p);
                        return new GradeWorkingLine(p.Wbs1, p.Name, p.Status, hrs, perHour, perHour * hrs,
                            band, p.HoursIncomplete ? 0 : medians.GetValueOrDefault(band), ProjectIndex(p, medians) ?? 1.0, p.HoursIncomplete, InTypicalPool(p),
                            HasIndex: ProjectIndex(p, medians).HasValue);
                    })
                    .OrderByDescending(w => w.Hours)
                    .ToList();
                var worked = working.Where(w => w.Hours > 0).ToList();
                var indexed = worked.Where(w => w.BandMedianPerHour > 0).ToList();
                var indexedHrs = indexed.Sum(w => w.Hours);
                var weightedSum = indexed.Sum(w => w.Hours * w.ProjectIndex);

                var primaryType = recent
                    .GroupBy(e => (projectLookup[e.Wbs1].ConstructionType ?? "").Trim(), StringComparer.OrdinalIgnoreCase)
                    .Where(tg => !string.IsNullOrWhiteSpace(tg.Key))
                    .OrderByDescending(tg => tg.Sum(x => x.RecentEngHrs + x.RecentDraftHrs))
                    .Select(tg => tg.Key)
                    .FirstOrDefault() ?? "";

                // Project health (shown, not graded): % of the period's hours on projects not over budget.
                var healthyHrs = 0.0;
                var totalProjHrs = 0.0;
                foreach (var entry in recent)
                {
                    var proj = projectLookup[entry.Wbs1];
                    var entryHrs = entry.RecentEngHrs + entry.RecentDraftHrs;
                    totalProjHrs += entryHrs;
                    if (proj.EstEngBudget <= 0 || proj.EngHrs <= proj.EstEngBudget * AnalyticsThresholds.OverBudgetFactor)
                        healthyHrs += entryHrs;
                }

                // ── Career (whole history), beside the period ──
                var careerProd = onProjects.Sum(e => e.EngHrs + e.DraftHrs);
                var careerBilled = onProjects.Sum(e => BilledPerHour(projectLookup[e.Wbs1]) * (e.EngHrs + e.DraftHrs));
                // A3: the rate is over the hours of the jobs that have one.
                var careerRatedProd = onProjects.Where(e => !projectLookup[e.Wbs1].HoursIncomplete).Sum(e => e.EngHrs + e.DraftHrs);
                var unratedHrs = working.Where(w => w.HoursIncomplete).Sum(w => w.Hours);
                // D32 (Codex 20 Dec): leave is taken out of the career base too, as it is for the period ("same measure").
                var careerAll = allEntries.Sum(e => e.TotalHrs) - allEntries.Sum(e => e.LeaveHrs);
                var careerOwnBillable = allEntries.Sum(e => e.BillableHrs) + BdCreditWeight * allEntries.Where(e => IsBd(e.Wbs1)).Sum(e => e.TotalHrs);

                var id = g.Key;
                var prod = engHrs + draftHrs;
                // D33 (Codex 20 Dec): no production in the period is "No recent production", not a job title; and a
                // grade needs a measured value: without a value estimate (no billed job with a team since 2020) the
                // value part used to be an invented 1.00 with a zero-width "likely range".
                var hasEstimate = contribution.TryGetValue(id, out var est);
                var role = prod == 0 ? "No recent production" : engHrs >= draftHrs ? "Engineering" : "Drafting";
                var reason = prod == 0 ? "No engineering or drafting hours in the period"
                    : prod < MinGradeProductionHours ? $"Under {MinGradeProductionHours:N0} production hours in the last {ReviewWindowMonths} months"
                    : !hasEstimate ? $"No billed job with a team worked on since 2020 to measure the value of the work" + (unratedHrs > 0 ? " (jobs with labour before 2019 are not rated: their hours are not in Deltek)" : "")
                    : "";
                return new EmployeeSummaryRow
                {
                    EmployeeId = id,
                    // The name on the current ID; an earlier linked ID can hold an older name.
                    EmployeeName = (allEntries.FirstOrDefault(e => e.SourceEmployeeId.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? allEntries.First()).EmployeeName,
                    ProjectCount = worked.Count,
                    TotalEngHrs = engHrs,
                    TotalDraftHrs = draftHrs,
                    TotalBillableHrs = ownBillable,
                    BdHrs = bdHrs,
                    NonBillableHrs = otherTime.Sum(o => o.Hours),
                    TopNonBillable = otherTime.Take(2).Select(o => (o.Code, o.Hours)).ToList(),
                    TotalAllHrs = Math.Max(0, available),
                    LeaveHrs = leave,
                    AttributedFee = working.Sum(w => w.BilledShare),
                    UnratedProductionHrs = unratedHrs,
                    AvgProjectFee = worked.Count > 0 ? worked.Average(w => projectLookup[w.Wbs1].TotalFee) : 0,
                    PrimaryRole = role,
                    GradeRole = role,
                    HasGrade = reason.Length == 0,
                    NoGradeReason = reason,
                    RawValueIndex = indexedHrs > 0 ? weightedSum / indexedHrs : 1.0,
                    ValueIndex = hasEstimate ? est!.Effect : 1.0,
                    ValueLow = est?.Low ?? 1.0,
                    ValueHigh = est?.High ?? 1.0,
                    ValueExposure = est?.Exposure ?? 0,
                    ValueProjects = est?.Projects ?? 0,
                    PrimaryConstructionType = primaryType,
                    HireDate = allEntries.Where(e => e.HireDate.HasValue).Select(e => e.HireDate).Min(),
                    DeltekIds = allEntries
                        .Select(e => string.IsNullOrWhiteSpace(e.SourceEmployeeId) ? e.EmployeeId : e.SourceEmployeeId)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x.Equals(id, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    Working = working,
                    CareerProductionHrs = careerProd,
                    CareerFeePerHr = careerRatedProd > 0 ? careerBilled / careerRatedProd : 0,
                    CareerRatedHrs = careerRatedProd,
                    CareerAvailableHrs = careerAll,
                    CareerBillablePct = careerAll > 0 ? careerOwnBillable / careerAll : 0,
                    CareerProjectCount = onProjects.Where(e => e.EngHrs + e.DraftHrs > 0).Select(e => e.Wbs1).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    ProjectHealthScore = totalProjHrs > 0 ? (healthyHrs / totalProjHrs) * 100 : 100,
                };
            })
            .Where(r => (r.TotalAllHrs > 0 && r.ProjectCount > 0) || r.CareerProductionHrs > 0)
            .ToList();
        var everyone = groups.Count;
        groups = groups
            // Excluded when ANY of the person's Deltek IDs is on the list, folded or not (review 5701).
            .Where(r => !r.DeltekIds.Append(r.EmployeeId).Any(excludedEmployeeIds.Contains))
            .OrderByDescending(r => r.AttributedFee)
            .ToList();

        leftOut = everyone - groups.Count;
        PerformanceScoring.ScoreEmployeesSecondPass(groups);
        return groups;
    }
}

#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools;

public static class EmployeePerformanceService
{
    public static List<EmployeeSummaryRow> Build(
        IReadOnlyList<HistoricalProjectRow> visible,
        IReadOnlyList<EmployeeProjectHours> employeeProjectHours,
        IReadOnlyCollection<string> excludedEmployeeIds)
    {
        var projectLookup = new Dictionary<string, HistoricalProjectRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in visible)
            projectLookup.TryAdd(r.Wbs1, r);

        // Group ALL employee hours (including overhead/admin projects) for total hours,
        // but only count hours from visible (billable) projects for billable metrics.
        var groups = employeeProjectHours
            .GroupBy(ep => ep.EmployeeId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var allEntries = g.ToList();
                var billableEntries = allEntries.Where(e => projectLookup.ContainsKey(e.Wbs1)).ToList();

                // Primary construction type — the type where this employee spent the most hours
                var primaryType = billableEntries
                    .Where(e => projectLookup.TryGetValue(e.Wbs1, out _))
                    .GroupBy(e => (projectLookup[e.Wbs1].ConstructionType ?? "").Trim(), StringComparer.OrdinalIgnoreCase)
                    .Where(tg => !string.IsNullOrWhiteSpace(tg.Key))
                    .OrderByDescending(tg => tg.Sum(x => x.EngHrs + x.DraftHrs))
                    .Select(tg => tg.Key)
                    .FirstOrDefault() ?? "";

                // Production hours from billable projects only
                var engHrs = billableEntries.Sum(e => e.EngHrs);
                var draftHrs = billableEntries.Sum(e => e.DraftHrs);
                var billableHrs = billableEntries.Sum(e => e.TotalHrs);

                // Total hours from ALL projects (including overhead, vacation, etc.)
                var totalAllHrs = allEntries.Sum(e => e.TotalHrs);

                var attributedFee = 0.0;
                // Keyed by project: a person with two Deltek IDs (row 10364) can have a row under each for one
                // project, and the average fee counts the project once.
                var projectFees = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in billableEntries)
                {
                    if (projectLookup.TryGetValue(entry.Wbs1, out var proj) && proj.TotalEngDraft > 0)
                    {
                        var entryProd = entry.EngHrs + entry.DraftHrs;
                        var share = entryProd / proj.TotalEngDraft;
                        attributedFee += proj.TotalFee * share;
                        projectFees[entry.Wbs1] = proj.TotalFee;
                    }
                }

                // Project Health: % of hours on projects that are NOT over-budget
                var healthyHrs = 0.0;
                var totalProjHrs = 0.0;
                foreach (var entry in billableEntries)
                {
                    if (projectLookup.TryGetValue(entry.Wbs1, out var proj))
                    {
                        var entryHrs = entry.EngHrs + entry.DraftHrs;
                        totalProjHrs += entryHrs;
                        // Project is "healthy" if actual eng hours haven't exceeded estimated budget
                        // (or if there's no estimate to compare against)
                        var isHealthy = proj.EstEngBudget <= 0 || proj.EngHrs <= proj.EstEngBudget * AnalyticsThresholds.OverBudgetFactor;
                        if (isHealthy) healthyHrs += entryHrs;
                    }
                }

                return new EmployeeSummaryRow
                {
                    EmployeeId = g.Key,
                    EmployeeName = allEntries.First().EmployeeName,
                    ProjectCount = billableEntries.Select(e => e.Wbs1).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    TotalEngHrs = engHrs,
                    TotalDraftHrs = draftHrs,
                    TotalBillableHrs = billableHrs,
                    TotalAllHrs = totalAllHrs,
                    AttributedFee = attributedFee,
                    AvgProjectFee = projectFees.Count > 0 ? projectFees.Values.Average() : 0,
                    PrimaryRole = (engHrs == 0 && draftHrs == 0) ? "Inspector"
                        : engHrs >= draftHrs ? "Engineering" : "Drafting",
                    PrimaryConstructionType = primaryType,
                    // The earliest hire date over every ID of the person, so a partner re-hired as an employee
                    // keeps the years before (Jim, 18 Dec; row 10364). One ID has one date, as before.
                    HireDate = allEntries.Where(e => e.HireDate.HasValue).Select(e => e.HireDate).Min(),
                    DeltekIds = allEntries
                        .Select(e => string.IsNullOrWhiteSpace(e.SourceEmployeeId) ? e.EmployeeId : e.SourceEmployeeId)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(id => id.Equals(g.Key, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    // Raw scores — efficiency normalized in second pass
                    BillableRateScore = Math.Min(100, (totalAllHrs > 0 ? billableHrs / totalAllHrs : 0) * 100),
                    ProjectHealthScore = totalProjHrs > 0 ? (healthyHrs / totalProjHrs) * 100 : 100,
                };
            })
            .Where(r => r.TotalAllHrs > 0 && r.ProjectCount > 0
                // Excluded when ANY of the person's Deltek IDs is on the list, folded or not (review 5701).
                && !r.DeltekIds.Append(r.EmployeeId).Any(excludedEmployeeIds.Contains))
            .OrderByDescending(r => r.AttributedFee)
            .ToList();

        PerformanceScoring.ScoreEmployeesSecondPass(groups, employeeProjectHours, wbs1 => projectLookup.ContainsKey(wbs1));
        return groups;
    }
}

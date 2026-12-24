#nullable enable
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;

namespace Kor.Operations.Mcp.Tests.Analytics;

/// <summary>For tests that are not about a job's age: the rows' review-period hours as the dated hours the grade also needs, all
/// in one quarter, so every job weighs in full. Linked into the App tests too.</summary>
internal static class Dated
{
    public static List<QuarterlyEmployeeHours> From(IEnumerable<EmployeeProjectHours> hours, int year = 2026, int quarter = 4)
        => hours.Select(h => Row(string.IsNullOrWhiteSpace(h.SourceEmployeeId) ? h.EmployeeId : h.SourceEmployeeId, h.Wbs1, year, quarter, h.RecentEngHrs, h.RecentDraftHrs)).ToList();

    public static QuarterlyEmployeeHours Row(string id, string wbs1, int year, int quarter, double eng, double draft = 0)
        => new() { EmployeeId = id, Wbs1 = wbs1, Year = year, Quarter = quarter, EngHrs = eng, DraftHrs = draft, BillableHrs = eng + draft, TotalHrs = eng + draft };

    public static List<EmployeeSummaryRow> Build(IReadOnlyList<HistoricalProjectRow> projects, IReadOnlyList<EmployeeProjectHours> hours, IReadOnlyCollection<string> excluded)
        => EmployeePerformanceService.Build(projects, hours, From(hours), excluded);

    public static List<EmployeeSummaryRow> Build(IReadOnlyList<HistoricalProjectRow> projects, IReadOnlyList<EmployeeProjectHours> hours, IReadOnlyCollection<string> excluded, out int leftOut)
        => EmployeePerformanceService.Build(projects, hours, From(hours), excluded, out leftOut);

    public static Dictionary<string, ContributionEstimate> Fit(IReadOnlyDictionary<string, HistoricalProjectRow> projects, IReadOnlyList<EmployeeProjectHours> hours)
        => ContributionModel.Fit(projects, From(hours), EmployeePerformanceService.PersonOf(hours), EmployeePerformanceService.BandMedians(projects.Values));
}

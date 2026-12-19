#nullable enable
using System;
using System.Linq;
using System.Threading;
using Kor.Operations.PMTools;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Board row 10364 (X32). With KOR_FINANCIALS_RENDER_LIVE=1 this reads LIVE Deltek, read-only, through the
/// Historical screen's own loader (HistoricalAnalyticsService: the project rows and the per-employee hours) and the
/// Employee Summary's own builder (EmployeePerformanceService.Build, the app's excluded IDs), and prints the summary
/// sorted by score, as Employee Summary shows it, with each person's Deltek IDs, hire date and hours. It asserts
/// that every person holds at most one summary row, and that a folded person's row carries more than one ID.
/// Without the variable it does nothing (no Deltek on a build machine).
///
/// WHAT IT COVERS: the loader's SQL and the fold run end to end against the real catalog; the rows a person sees.
/// WHAT IT DOES NOT: the screen's filters (it uses every project row, as the "All" filters do; a filter that hides
/// projects changes the numbers), the quarterly trend (that reads the app database), the layout. A same-class
/// fault it would NOT catch: one person whose name is spelled differently on two IDs (two rows, by the rule's design).
/// </summary>
[Trait("Speed", "Slow")]
public sealed class HistoricalEmployeeSummaryLiveTests
{
    private readonly ITestOutputHelper _out;
    public HistoricalEmployeeSummaryLiveTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async System.Threading.Tasks.Task LiveEmployeeSummaryHasOneRowPerPerson()
    {
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1") return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);

        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);

        var folded = hours.Where(h => !h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase))
            .GroupBy(h => (h.SourceEmployeeId, h.EmployeeId))
            .Select(g => $"{g.Key.SourceEmployeeId} -> {g.Key.EmployeeId}: {g.Sum(h => h.TotalHrs):N1} h on {g.Count()} projects")
            .ToList();
        _out.WriteLine($"LIVE {rows.Count} project rows, {hours.Count} employee-project rows, {summary.Count} summary rows; folded IDs:");
        foreach (var f in folded) _out.WriteLine("  " + f);

        var rank = 0;
        foreach (var r in summary.OrderByDescending(r => r.ProductivityScore).ThenByDescending(r => r.AttributedFee))
            _out.WriteLine($"#{++rank,2} {r.EmployeeName,-24} {string.Join("+", r.DeltekIds),-12} score {r.ProductivityScore,3:N0} {r.ProductivityGrade,-2} " +
                           $"tenure {r.TenureDisplay,-9} hrs {r.TotalAllHrs,9:N1} prod {r.TotalEngHrs + r.TotalDraftHrs,9:N1} fee {r.AttributedFee,12:N0} projects {r.ProjectCount}");

        Assert.Equal(summary.Count, summary.Select(r => r.EmployeeName.Trim().ToUpperInvariant()).Distinct().Count());
        var foldedInto = hours.Where(h => !h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.EmployeeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(summary.Where(r => foldedInto.Contains(r.EmployeeId)),
            r => Assert.True(r.DeltekIds.Count > 1, $"{r.EmployeeName} has folded hours but one ID"));
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kor.Operations.PMTools;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Row 10464: the PM and drafting-manager scores as the PM Summary and DM Summary tabs show them on opening (every job with
/// production hours and a fee, no other filter), read from LIVE Deltek, read-only, one line per manager with the four parts.
/// It uses only fields that also exist at 8961314d (before the audit), so the same file run there gives the "before".
/// COVERS: the loader and the one PM / DM builder, end to end. DOES NOT COVER: the screen itself, or any other filter
/// choice. A same-class fault it would NOT catch: a wrong score that both versions share.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class PmDmScoresLiveTests
{
    private readonly ITestOutputHelper _out;
    public PmDmScoresLiveTests(ITestOutputHelper output) => _out = output;

    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async System.Threading.Tasks.Task LivePmAndDmScores()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (all, _, _, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var rows = all.Where(r => r.TotalEngDraft > 0 && r.TotalFee > 0).ToList();   // the screen's default Data filter
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}: {all.Count} jobs, {rows.Count} with hours and a fee");
        foreach (var (role, list) in new (string, List<PmPerformanceSummaryRow>)[] { ("PM", PmPerformanceService.Build(rows)), ("DM", DmPerformanceService.Build(rows)) })
        {
            // D97 (third review, 23 Dec): people, not the line for jobs with no manager; and scores that differ.
            var named = list.Where(r => r.IsNamed).ToList();
            LiveReport.RequireVaried($"{role} managers scored ({named.Count} named)", named.Select(r => r.PerformanceScore), named.Select(r => r.TotalFee));
            foreach (var r in list.OrderByDescending(r => r.PerformanceScore))
                _out.WriteLine($"{role}|{r.Pm}|{r.ProjectCount}|{r.PerformanceScore:N0}|{r.PerformanceGrade}|{r.DeliveryHealthScore:N1}|{r.EstimationAccuracyScore:N1}|{r.RevenueEfficiencyScore:N1}|{r.ArManagementScore:N1}");
        }
    }
}

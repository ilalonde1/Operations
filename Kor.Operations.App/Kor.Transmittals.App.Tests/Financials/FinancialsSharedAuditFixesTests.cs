#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, shared pieces (D91-D96), worker fin-w1. Compares: the schema check's cache after a
/// failed and a successful probe. Does NOT compare: the INFORMATION_SCHEMA read itself (live Deltek) or the Executive
/// Summary banner wording (not this worker's file). Same-class fault it would miss: a probe that "succeeds" on the
/// wrong catalog is cached for the hour.
/// </summary>
public sealed class FinancialsSharedAuditFixesTests
{
    [Fact]
    public async Task D91_AFailedCheck_IsUnknown_AndProbedAgain_ThenASuccessIsCached()
    {
        var key = "test-source|D91-" + Guid.NewGuid().ToString("N");
        var now = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
        var probes = 0;
        var results = new Queue<(IReadOnlyList<string>, bool)>(new[]
        {
            ((IReadOnlyList<string>)new[] { DeltekSchemaValidator.CheckFailedPrefix + ": OdbcException: timeout)" }, false),
            ((IReadOnlyList<string>)new[] { "AR.DueDate" }, true),
        });
        Task<(IReadOnlyList<string> Missing, bool Ran)> Probe() { probes++; return Task.FromResult(results.Dequeue()); }

        var first = await DeltekSchemaValidator.ValidateAsync(key, Probe, now);
        Assert.StartsWith(DeltekSchemaValidator.CheckFailedPrefix, Assert.Single(first)); // unknown, not clean

        var second = await DeltekSchemaValidator.ValidateAsync(key, Probe, now.AddMinutes(1));
        Assert.Equal(2, probes);                       // the failure was not cached
        Assert.Equal("AR.DueDate", Assert.Single(second));

        var third = await DeltekSchemaValidator.ValidateAsync(key, Probe, now.AddMinutes(2));
        Assert.Equal(2, probes);                       // the success is cached
        Assert.Equal("AR.DueDate", Assert.Single(third));

        results.Enqueue((Array.Empty<string>(), true));
        var expired = await DeltekSchemaValidator.ValidateAsync(key, Probe, now.Add(DeltekSchemaValidator.CacheLifetime).AddMinutes(2));
        Assert.Equal(3, probes);                       // and expires
        Assert.Empty(expired);
    }

    [Fact]
    public void D92_OneOfEachLevel_AndTheNamesSayTheGrouping()
    {
        var counts = PortfolioHealthCounts.FromLevels(new[]
        {
            DeliveryConfidenceLevel.HighConfidence, DeliveryConfidenceLevel.Watch,
            DeliveryConfidenceLevel.AtRisk, DeliveryConfidenceLevel.Critical,
        });
        var point = new PortfolioTrendPoint(new DateTime(2026, 12, 14), counts.Healthy, counts.Watch, counts.Critical, counts.Total);

        Assert.Equal("2 projects - High Confidence or Watch", point.HealthyTooltip);
        Assert.Equal("1 projects - At Risk", point.WatchTooltip);
        Assert.Equal("1 projects - Critical", point.CriticalTooltip);
    }

    [Fact]
    public void D93_ASkippedMonth_LeavesTheLastTwelveCalendarMonths()
    {
        // 13 months Jan 2025 .. Jan 2026, June 2025 has no ledger lines, January 2025 has a large first invoice.
        var rows = new List<ImpactLedgerRow>();
        for (var m = 0; m < 13; m++)
        {
            var d = new DateTime(2025, 1, 1).AddMonths(m);
            var period = d.Year * 100 + d.Month;
            if (period == 202506) continue;
            rows.Add(new ImpactLedgerRow(period, "CAD", period == 202501 ? 1_000_000 : 100, 0, 0));
        }

        var months = ImpactHistory.Build(rows, Kor.Operations.Financials.FxRates.FixedForTests(1.36), arNowCadEquiv: 1_000, lastClosedPeriod: 202601);

        Assert.Equal(13, months.Count);                          // June is present, as a zero month
        Assert.Contains(months, m => m.Period == 202506 && m.Invoiced == 0);
        var last = months[^1];
        Assert.True(last.DsoKnown);
        Assert.Equal(1_000 / 1_100.0 * 365.0, last.Dso, 6);      // Feb 2025 .. Jan 2026: eleven 100s and June's 0
        Assert.All(months.Take(11), m => Assert.False(m.DsoKnown)); // not enough history: unknown, not zero days
    }

    [Fact]
    public void D94_ANegativeMonth_DrawsBelowZero_AndPartialMonthsHaveTheirOwnLabel()
    {
        var up = new RevenueBarHeightConverter { MaxHeight = 110 };
        var down = new RevenueBarHeightConverter { MaxHeight = 110, Negative = true };
        Assert.Equal(0.0, up.Convert(new object[] { -50.0, 100.0 }, typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(55.0, down.Convert(new object[] { -50.0, 100.0 }, typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((100.0, 55.0), FinancialsViewModel.ChartScale(new[] { 100.0, -50.0, 20.0 }));
        Assert.Equal((100.0, 0.0), FinancialsViewModel.ChartScale(new[] { 100.0, 20.0 }));

        var label = new BoolToActualLabelConverter();
        string L(RevenueMonthRow r) => (string)label.Convert(r, typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("Actual", L(new RevenueMonthRow { IsActual = true }));
        Assert.Equal("Actual (partial, left out of the baseline)", L(new RevenueMonthRow { IsActual = true, IsPartial = true }));
        Assert.Equal("Forecast", L(new RevenueMonthRow { IsActual = false }));
    }

    [Fact]
    public void D95_EveryEntryIsReachableByItsCategory_AndADuplicatedNameResolvesToNothing()
    {
        var defs = FinancialMetricDefinitions.Definitions.Values.ToList();
        var choices = FinancialMetricDictionaryWindow.CategoryChoices(defs);
        Assert.Equal("All", choices[0]);
        Assert.All(defs, d => Assert.Contains(d.Category, choices));
        foreach (var cat in new[] { "Billed P&L", "Forecast", "Analytics & Insights", "Staff" })
            Assert.Contains(cat, choices);

        // Row 10464 (fin-r2c): the shared names are folded or renamed, so none is left and a card's name resolves to
        // its own entry: the Executive Summary's Backlog, not the project's (now "Project Backlog").
        var duplicated = defs.GroupBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(duplicated);
        Assert.Equal("Exec_Backlog", FinancialMetricDefinitions.TryResolveKeyFromDisplayName("Backlog"));
        Assert.Equal("Backlog", FinancialMetricDefinitions.TryResolveKeyFromDisplayName("Project Backlog"));
    }

    [Fact]
    public void D96_TheDefinitionsSayWhatTheCodeDoes()
    {
        string Text(string key) => FinancialMetricDefinitions.Definitions[key].Description;

        // Budgets: no Deltek-entered budget; peers within 15 / 30 percent. A peer 40% away is not used.
        Assert.DoesNotContain("Deltek budget if entered", Text("HoursBudgeted"));
        Assert.Contains("±15%", Text("HoursBudgeted"));
        Assert.DoesNotContain("±50%", Text("Hist_EstEngBgt"));
        var peers = Enumerable.Range(0, 5).Select(i => new Kor.Operations.Shared.PeerBudgetEstimator.PeerProject
            { Wbs1 = "P" + i, Fee = 140_000, EngHrs = 100, DraftHrs = 100 }).ToList();
        Assert.Equal(0, Kor.Operations.Shared.PeerBudgetEstimator.Estimate(100_000, "", "", "", peers, "X").peerCount);

        // Scope: these cards follow the scope on screen, not the firm or the hot list alone.
        Assert.DoesNotContain("firmwide", Text("Exec_Backlog"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("watchlist", Text("Exec_BillingsToDate"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("firmwide AR", Text("Exec_CollectionExposure"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("current scope", Text("Forecast_Backlog"));

        // AR trend: a running total of period changes, +100 then -20 ends at 80.
        Assert.Contains("running total", Text("Exec_ArOutstandingRecent"));
        var balance = Kor.Operations.Financials.Loaders.RevenueLoader.RunningArBalance(new[]
        {
            new KeyValuePair<string, double>("202601", 100), new KeyValuePair<string, double>("202602", -20),
        });
        Assert.Equal(80, balance["202602"]);

        // Forecast history: not "always excludes the current month".
        Assert.DoesNotContain("current in-progress month is excluded", Text("Forecast_Trailing12"));
    }
}

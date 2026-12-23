#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Core.Fx;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials;

// The code review of fin-r17-fx at 5ee4383a (22 Dec 2026), findings M3 to M7: one test per finding, each seen failing
// on the code as reviewed. (B1, M1 and M2 are one class: ClassChecks/NoHolderKeepsARateReadTests.)
//   M3 the cash caption named the balance year's rate and then today's year's note: in January two years in one sentence.
//   M4 a closed year counted as final from 29 Dec though 30 and 31 Dec can be business days.
//   M5 with no rate tables the words called the configured 1.36 "the average rate of the current year".
//   M6 the impact history walked receivables back with each month's change at its own year's rate from a balance at
//      today's year's rate, so the walk did not stay on one basis.
//   M7 Partner Financials before the rate tables exist is NOT as before the rule: a prior-year row converts at its own
//      configured year (2025 at 1.3985 on the 2026 page, was 1.378457). Accepted by the lead; the definition says so.
// WHAT THIS DOES NOT COVER: the executive tiles' Backlog and Billings captions as rendered (their words are checked
// as source text); WPF; the same findings on the proof's own side beyond the year-complete rule (Independent.Fx.cs).
// A SAME-CLASS FAULT IT WOULD MISS: another caption that mixes a balance year's rate with today's year's words.
public sealed class FxReviewFindingsTests
{
    private static readonly FinancialsOptions Configured = new() { BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457" };

    private static readonly Lazy<IReadOnlyList<FxDailyRate>> Published = new(() =>
    {
        const string relative = "Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return BankOfCanadaValet.ParseObservations(File.ReadAllText(candidate), out _).Select(d => new FxDailyRate(d.Date, d.UsdToCad)).ToList();
        }
        throw new FileNotFoundException(relative);
    });

    private static FxRates Rates(DateOnly today, params FxDailyRate[] more)
        => FxRates.Build(Published.Value.Concat(more), new[] { new FxYearFinalRate(2025, 1.3985m, "migration 017") }, FxConfiguredRates.From(Configured), today);

    private static FxRates NoTables(DateOnly today) => FxRates.NotRead(FxConfiguredRates.From(Configured), today, FxRateStore.NotSetUp);

    // ---- M3 ---------------------------------------------------------------------------------------------

    [Fact]
    public void M3_The_cash_caption_names_one_year_the_year_of_the_balance_date()
    {
        // 5 January 2027; the latest cash month is December 2026.
        var fx = Rates(new DateOnly(2027, 1, 5), new FxDailyRate(new DateOnly(2027, 1, 4), 1.5000m));
        var deltek = SyntheticDeltekData.Default(cashCad: 100, cashUsa: 100, cashBcc: 0, cashFx: fx.Rate(2026, FxConfiguredUse.Cash)) with { Fx = fx, CashPeriod = "202612" };

        var caption = T.Kpi(T.Build(deltek: deltek), "Cash Position").SubText;

        Assert.Contains("US dollars at the 2026 average rate: 1.39347.", caption, StringComparison.Ordinal);
        Assert.DoesNotContain("2027", caption, StringComparison.Ordinal);
        Assert.DoesNotContain("1.5 ", caption, StringComparison.Ordinal);
    }

    // ---- M4 ---------------------------------------------------------------------------------------------

    [Fact]
    public void M4_A_closed_year_is_final_only_when_its_last_business_day_is_stored_or_a_later_day_is()
    {
        var jan2 = new DateOnly(2027, 1, 2);
        // 2026 ends on Thursday 31 December. Stored to Tuesday 29 December: two business days are missing.
        var to29 = Rates(jan2, new FxDailyRate(new DateOnly(2026, 12, 29), 1.44m)).ForYear(2026);
        Assert.True(to29.IsProvisional);
        Assert.Contains("they stop at 29 Dec 2026", to29.Reason, StringComparison.Ordinal);

        var to30 = Rates(jan2, new FxDailyRate(new DateOnly(2026, 12, 30), 1.44m)).ForYear(2026);
        Assert.True(to30.IsProvisional);

        var to31 = Rates(jan2, new FxDailyRate(new DateOnly(2026, 12, 31), 1.44m)).ForYear(2026);
        Assert.False(to31.IsProvisional);
        Assert.Equal(FxRateBasis.YearAverage, to31.Basis);

        // A later day stored: the year is whole whatever its own last day.
        var later = Rates(new DateOnly(2027, 1, 5), new FxDailyRate(new DateOnly(2027, 1, 4), 1.44m)).ForYear(2026);
        Assert.False(later.IsProvisional);

        // 2022 ended on a Saturday: Friday 30 December is its last business day (the real data stops there).
        var y2022 = FxRates.Build(Published.Value.Where(d => d.Date.Year <= 2022), Array.Empty<FxYearFinalRate>(), FxConfiguredRates.From(Configured), new DateOnly(2023, 1, 2)).ForYear(2022);
        Assert.False(y2022.IsProvisional);
        Assert.Equal(new DateOnly(2026, 12, 31), FxRates.LastBusinessDay(2026));
        Assert.Equal(new DateOnly(2022, 12, 30), FxRates.LastBusinessDay(2022));
        Assert.Equal(new DateOnly(2023, 12, 29), FxRates.LastBusinessDay(2023));
    }

    // ---- M5 ---------------------------------------------------------------------------------------------

    [Fact]
    public void M5_With_no_rate_tables_the_words_call_the_rate_configured_never_an_average()
    {
        var none = NoTables(new DateOnly(2026, 12, 22));

        Assert.Equal("US dollars at the 2026 rate: 1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet (KorTransmittals migration 017)).", none.PositionNote());
        Assert.Equal("US dollars at each year's rate: 2025 1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet (KorTransmittals migration 017)); 2026 1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet (KorTransmittals migration 017)).",
            none.RatesNote(2025, 2026));
        Assert.DoesNotContain("average", none.PositionNote(), StringComparison.Ordinal);
        Assert.DoesNotContain("average", PmToolsExportService.Basis(true, 2, 1.36, fxNote: none.PositionNote()), StringComparison.Ordinal);
        Assert.DoesNotContain("average", PmToolsExportService.Basis(true, 2, 1.36), StringComparison.Ordinal);
        Assert.DoesNotContain("average", FinancialsViewModel.FxRateNoteFor(none).Split(" Job totals")[0], StringComparison.Ordinal);

        // With published rates the words still say average.
        Assert.Equal("US dollars at the 2026 average rate: 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", Rates(new DateOnly(2026, 12, 22)).PositionNote());

        // The two executive captions take their words from the rule, not from a fixed sentence about an average.
        var source = Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.DoesNotContain("the average US dollar rate of the current year (a position to date", source, StringComparison.Ordinal);
    }

    // ---- M6 ---------------------------------------------------------------------------------------------

    [Fact]
    public void M6_The_receivables_walk_back_stays_on_the_balance_rate_so_every_month_end_is_a_balance_at_that_rate()
    {
        var fx = Rates(new DateOnly(2026, 12, 22));
        var p = fx.PositionRate();
        var rows = new[]
        {
            new ImpactLedgerRow(202511, "USA", 100, 0, 100),
            new ImpactLedgerRow(202512, "USA", 20, 0, 20),
            new ImpactLedgerRow(202601, "USA", 30, 0, 30),
        };

        var months = ImpactHistory.Build(rows, fx, arNowCadEquiv: 150 * p, lastClosedPeriod: 202601);

        // USD 100, 120 and 150 owed at the three month ends, each as a balance at today's year's rate.
        Assert.Equal(100 * p, months.Single(m => m.Period == 202511).ArEnd, 6);
        Assert.Equal(120 * p, months.Single(m => m.Period == 202512).ArEnd, 6);
        Assert.Equal(150 * p, months.Single(m => m.Period == 202601).ArEnd, 6);
        // What was invoiced in a month is that month's activity: its own year's rate.
        Assert.Equal(20 * 1.3985, months.Single(m => m.Period == 202512).Invoiced, 6);
        Assert.Equal(30 * 1.39347, months.Single(m => m.Period == 202601).Invoiced, 6);
    }

    // ---- M7 ---------------------------------------------------------------------------------------------

    [Fact]
    public void M7_The_definition_says_a_prior_year_row_uses_its_own_year_also_before_the_rate_tables_exist()
    {
        Assert.True(FinancialMetricDefinitions.TryGet("BM_FxProvisional", out var badge));
        Assert.Contains("Before the rate tables are set up", badge.Description, StringComparison.Ordinal);
        Assert.Contains("on the 2026 page the 2025 rows use the configured 2025 rate (until 22 Dec 2026 they used the 2026 one there), so the two pages agree on 2025", badge.Description, StringComparison.Ordinal);
    }

    private static string Source(params string[] parts)
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        return File.ReadAllText(Path.Combine(new[] { repo!.FullName }.Concat(parts).ToArray()));
    }
}

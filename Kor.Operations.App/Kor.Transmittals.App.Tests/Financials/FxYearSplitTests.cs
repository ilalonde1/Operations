#nullable enable
using System;
using System.IO;
using System.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Core.Fx;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Tests.Financials;

// BOTH THE TOTAL AND THE SPLIT BY YEAR, AND THEY TIE (board row 10572, part 10; Ian 22 Dec 2026: "Why can't we have both
// total across years and the ability to split by year???"). A to-date total stays a position at the current year's
// rate; its detail shows the same US dollars by the year invoiced, each at its own year's rate, and one closing line
// that ties the years to the total shown. Rates: the saved Bank of Canada response plus 2025 = 1.3985 final, so 2024 is
// 1.369795, 2025 is 1.3985 and 2026 is 1.39347 (provisional).
//
// WHAT THIS COVERS: the split (each year's US dollars, rate, final or provisional, Canadian amount); the closing line
// and that sum of the years + closing line = the US dollar part of the total shown, to the cent; no split for no US
// dollars; the empty-table case (every year the configured rate, the closing line zero); the lines as a detail shows
// them; the on-demand SQL's shape (US-dollar jobs only, the invoice lines of billed to date, one row per period, one
// list of jobs); that a billings detail knows which jobs to read and shows nothing until read; the tooltips' pointer
// to the detail; the PM Tools export line and the MCP result carrying the days and the last date of a provisional rate.
//
// WHAT IT DOES NOT COVER: the SQL as Deltek runs it and that its years add up to the jobs' billed to date (a live run:
// the proof compares the split and the closing line of the Overview totals on both sides); the three windows drawing
// the text; the client detail's read; a split of anything but billed to date (fees, backlog, receivables have none).
//
// A SAME-CLASS FAULT IT WOULD MISS: a detail whose total includes a job the split's list leaves out (or the reverse),
// so the last line's US dollars are not the US dollars in the total on screen. The lines would still tie to each other.
public sealed class FxYearSplitTests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    private static readonly FinancialsOptions Configured = new() { BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457" };

    private static readonly Lazy<FxRates> Filled = new(() =>
    {
        const string relative = "Kor.Operations.FileSync.Service.Tests/Fixtures/boc-valet-FXUSDCAD.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (!File.Exists(candidate)) continue;
            var days = BankOfCanadaValet.ParseObservations(File.ReadAllText(candidate), out _).Select(d => new FxDailyRate(d.Date, d.UsdToCad));
            return FxRates.Build(days, new[] { new FxYearFinalRate(2025, 1.3985m, "migration 017") }, FxConfiguredRates.From(Configured), Dec22);
        }
        throw new FileNotFoundException(relative);
    });

    private static readonly (int Year, decimal Usd)[] ThreeYears = { (2024, 100_000m), (2025, 50_000m), (2026, 10_000m) };

    [Fact]
    public void Each_year_has_its_US_dollars_its_own_rate_and_its_Canadian_amount()
    {
        var split = FxYearSplit.Build(Filled.Value, ThreeYears)!;

        Assert.Equal(new[]
        {
            new FxSplitYear(2024, 100_000m, 1.369795m, false, 136_979.50m),
            new FxSplitYear(2025, 50_000m, 1.3985m, false, 69_925.00m, AwaitsConfirmation: true, Basis: FinancialCaveats.UsRateAwaitingShort),   // row 10707: the entered final rate carries its mark; the figures are unchanged
            new FxSplitYear(2026, 10_000m, 1.393470m, true, 13_934.70m, Basis: "provisional: 243 daily rates to 21 Dec 2026"),
        }, split.Years);
        Assert.Equal(160_000m, split.UsdTotal);
        Assert.Equal(220_839.20m, split.CadByYear);
    }

    [Fact]
    public void The_closing_line_ties_the_sum_of_the_years_to_the_total_shown()
    {
        var split = FxYearSplit.Build(Filled.Value, ThreeYears)!;

        Assert.Equal(2026, split.PositionYear);
        Assert.Equal(1.393470m, split.PositionRate);
        Assert.True(split.PositionIsProvisional);
        Assert.Equal(222_955.20m, split.CadAsShown);              // what the total on screen holds: the whole at this year's rate
        Assert.Equal(2_116.00m, split.Difference);
        Assert.Equal(split.CadAsShown, split.CadByYear + split.Difference);
        // The same total as the grid converts it (double arithmetic at the position rate), to the cent.
        Assert.Equal(160_000 * Filled.Value.PositionRate(), (double)split.CadAsShown, 2);
    }

    [Fact]
    public void The_lines_a_detail_shows()
    {
        Assert.Equal(new[]
        {
            "US dollars in this total, by the year invoiced:",
            "2024: USD 100,000.00 x 1.369795 (final) = CAD 136,979.50",
            "2025: USD 50,000.00 x 1.3985 (final, worked out from the accounting team's 2025 figures, not yet confirmed by accounting) = CAD 69,925.00",
            "2026: USD 10,000.00 x 1.39347 (provisional: 243 daily rates to 21 Dec 2026) = CAD 13,934.70",
            "Sum of the years: USD 160,000.00 = CAD 220,839.20",
            "Difference from converting the whole at this year's rate: CAD 2,116.00",
            "In the total shown: USD 160,000.00 x 1.39347, the 2026 rate (provisional: 243 daily rates to 21 Dec 2026) = CAD 222,955.20",
        }, FxYearSplit.Build(Filled.Value, ThreeYears)!.Lines());
    }

    [Fact]
    public void Years_given_twice_add_up_a_year_of_nothing_is_left_out_and_a_credit_year_is_kept()
    {
        var split = FxYearSplit.Build(Filled.Value, new[] { (2025, 30_000m), (2025, 20_000m), (2023, 0m), (2026, -1_000m) })!;

        Assert.Equal(new[] { 2025, 2026 }, split.Years.Select(y => y.Year));
        Assert.Equal(50_000m, split.Years[0].Usd);
        Assert.Equal(-1_393.47m, split.Years[1].Cad);
        Assert.Equal(split.CadAsShown, split.CadByYear + split.Difference);
    }

    [Fact]
    public void No_US_dollars_is_no_split()
    {
        Assert.Null(FxYearSplit.Build(Filled.Value, Array.Empty<(int, decimal)>()));
        Assert.Null(FxYearSplit.Build(Filled.Value, new[] { (2025, 0m) }));
    }

    [Fact]
    public void With_no_rate_tables_every_year_is_the_configured_rate_and_the_closing_line_is_zero()
    {
        var before = FxRates.NotRead(FxConfiguredRates.From(Configured), Dec22, FxRateStore.NotSetUp);

        var split = FxYearSplit.Build(before, ThreeYears)!;

        Assert.All(split.Years, y => { Assert.Equal(1.36m, y.Rate); Assert.True(y.IsProvisional); });
        Assert.Equal(217_600.00m, split.CadByYear);
        Assert.Equal(217_600.00m, split.CadAsShown);   // exactly the total as before the rule
        Assert.Equal(0m, split.Difference);
        Assert.Equal("Difference from converting the whole at this year's rate: CAD 0.00", split.Lines()[^3]);
        Assert.Equal(FxYearSplit.ConfiguredNote, split.Lines()[^1]);
    }

    [Fact]
    public void A_configured_rate_says_why_once_under_the_years()
    {
        var configured = new FxConfiguredRates(1.11, 1.12, new Dictionary<int, (double Rate, bool IsProvisional)> { [2023] = (1.23, true), [2024] = (1.24, true) });
        var rates = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.39m) }, Array.Empty<FxYearFinalRate>(), configured, new DateOnly(2026, 12, 22));
        var lines = FxYearSplit.Build(rates, new[] { (2023, 100m), (2024, 100m) }, FxConfiguredUse.ByYear)!.Lines();
        Assert.Equal("2023: USD 100.00 x 1.23 (the configured rate, provisional) = CAD 123.00", lines[1]);
        Assert.Equal("2024: USD 100.00 x 1.24 (the configured rate, provisional) = CAD 124.00", lines[2]);
        Assert.Equal(FxYearSplit.ConfiguredNote, lines[^1]);
        Assert.Contains("start on 21 Dec 2026, after 2023", FxRates.YearNote(rates.ForYear(2023)), StringComparison.Ordinal);   // a single year still says its own reason
        Assert.DoesNotContain(FxYearSplit.ConfiguredNote, FxYearSplit.Build(rates, new[] { (2026, 100m) })!.Lines());
    }

    [Fact]
    public void The_on_demand_read_is_the_invoice_lines_of_the_US_dollar_jobs_asked_for_one_row_per_period()
    {
        var sql = BillingSql.UsaBilledPerPeriod("CAT", "?, ?");

        Assert.StartsWith("SELECT l.Period, SUM(-l.Amount) AS UsdInvoiced", sql, StringComparison.Ordinal);
        Assert.Contains("FROM [CAT].dbo.LedgerAR l", sql, StringComparison.Ordinal);
        Assert.Contains("l.WBS1 IN (?, ?)", sql, StringComparison.Ordinal);
        Assert.Contains("UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA'", sql, StringComparison.Ordinal);
        Assert.Contains(BillingSql.IsInvoice("l"), sql, StringComparison.Ordinal);   // the lines of billed to date, so the years add up to it
        Assert.EndsWith("GROUP BY l.Period", sql, StringComparison.Ordinal);
        Assert.Equal(2, sql.Count(c => c == '?'));                                   // the list of jobs is bound once
    }

    [Fact]
    public void A_billings_detail_knows_the_jobs_to_read_and_shows_no_split_until_it_is_read()
    {
        var rows = new[]
        {
            new KpiBillingsRow("30001-00", "Job A", "PM", 100, 0, 200, 0.5, 0.5),
            new KpiBillingsRow("30002-00", "Job B", "PM", 100, 0, 200, 0.5, 0.5),
        };

        var detail = new MetricDetailVm(MetricKind.Kpi, "Billings To Date", "$200", "", "", billingsRows: rows);
        var other = new MetricDetailVm(MetricKind.Kpi, "Cash Position", "$1", "", "");

        Assert.Equal(new[] { "30001-00", "30002-00" }, detail.BilledSplitJobs);
        Assert.Empty(other.BilledSplitJobs);
        Assert.Equal(System.Windows.Visibility.Collapsed, detail.FxSplitVisibility);
        detail.FxSplitText = FxYearSplit.Build(Filled.Value, ThreeYears)!.ToText();
        Assert.Equal(System.Windows.Visibility.Visible, detail.FxSplitVisibility);
        Assert.Contains(FxYearSplit.ClosingLineName, detail.FxSplitText, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_a_tooltip_says_a_total_is_at_the_current_years_rate_it_says_the_split_is_in_the_detail()
    {
        Assert.Contains("split by the year invoiced", FxYearSplit.InTheDetail, StringComparison.Ordinal);
        Assert.Contains(FxYearSplit.InTheDetail, FinancialsViewModel.FxRateNoteFor(Filled.Value), StringComparison.Ordinal);
        var definitions = FinancialMetricDefinitions.Definitions.Values
            .Where(d => (d.Description ?? "").Contains("a job's figures to date are a position as of today", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, definitions.Count);
        Assert.All(definitions, d => Assert.Contains("split by the year invoiced, each at its own year's rate, are in the detail", d.Description, StringComparison.Ordinal));
    }

    [Fact]
    public void The_export_line_names_the_days_and_the_last_date_of_a_provisional_rate()
    {
        var withNote = PmToolsExportService.Basis(true, 2, Filled.Value.PositionRate(), fxNote: Filled.Value.PositionNote());
        Assert.EndsWith("Amounts in CAD; US dollars at the 2026 average rate: 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", withNote, StringComparison.Ordinal);

        var withoutNote = PmToolsExportService.Basis(true, 2, 1.36);
        Assert.EndsWith("US jobs converted at 1.36 CAD per USD, the current year's rate (the Financials window names it and what it rests on).", withoutNote, StringComparison.Ordinal);
    }

    [Fact]
    public void A_results_rate_note_is_empty_until_a_load_sets_it()
    {
        Assert.Equal("", ArFinancialsResult.Empty.FxNote);
        Assert.Equal("", CashFinancialsResult.Empty.FxNote);
        Assert.Equal("", RecentBilledResult.Empty.FxNote);
        var loaded = RecentBilledResult.Empty with { FxNote = Filled.Value.RatesNote(2026, 2026) };
        Assert.Equal("US dollars at the 2026 average rate: 1.39347 (provisional: 243 daily rates to 21 Dec 2026).", loaded.FxNote);
    }
}

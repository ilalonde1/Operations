#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The third Codex review of Financials, package 5 (23 Dec 2026): the row tests of the rate rule, the marks and the
/// shared rules that have no older test file of their own.
/// COMPARES: what each test's name says, on a built input. No test here reads Deltek or any database.
/// DOES NOT COMPARE: what a screen draws (the XAML is read as text where a row is about a binding or a header);
/// whether Deltek holds the input a row describes (the ledger marks those "not checked").
/// A same-class fault it would NOT catch: another assumption that a figure rests on and no words name.
/// </summary>
public sealed class ThirdReviewPackage5Tests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);

    private static readonly FxConfiguredRates Configured = FxConfiguredRates.From(new FinancialsOptions
    {
        BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457",
    });

    /// <summary>One stored day of 2026 at 1.39: the current year's rate is 1.39, provisional.</summary>
    private static FxRates OneDay2026(params FxYearFinalRate[] finals)
        => FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.39m) }, finals, Configured, Dec22);

    // ── Row 1-45 (rule question 1): the words of case g say they are an assumption not yet confirmed ──
    [Fact]
    public void NoYearWords_SayNotConfirmed()
    {
        foreach (var words in new[] { FxRates.NoYearReason, FxRates.NoYearWhy })
        {
            Assert.Contains("ssumption", words, StringComparison.Ordinal);
            Assert.Contains("not yet confirmed by the partners", words, StringComparison.Ordinal);
            Assert.Contains("this year's rate", words, StringComparison.Ordinal);
        }
        var none = OneDay2026().ForYear(FxRates.NoYear);
        Assert.Equal(FxRateBasis.CurrentYearForNoYear, none.Basis);
        Assert.True(none.IsProvisional);
        Assert.Equal(1.39m, none.Rate);   // the rate is what it was: this year's
        Assert.StartsWith("Assumption, not yet confirmed by the partners: a US dollar amount that belongs to no year", none.Reason, StringComparison.Ordinal);
    }

    // ── Row 2-36 (rule question 1): the "No year" line of a split carries the assumption, and does not call every such amount an opening balance ──
    [Fact]
    public void NoYearLine_OfASplit_CarriesTheAssumptionWords()
    {
        var lines = FxYearSplit.Build(OneDay2026(), new[] { (0, 10_000m), (2026, 5_000m) })!.Lines();
        Assert.Equal("No year: USD 10,000.00 x 1.39 (provisional: an amount of no year is converted at this year's rate: an assumption, not yet confirmed by the partners) = CAD 13,900.00", lines[1]);
        Assert.DoesNotContain(lines, l => l.Contains("opening balance", StringComparison.OrdinalIgnoreCase));
    }
}

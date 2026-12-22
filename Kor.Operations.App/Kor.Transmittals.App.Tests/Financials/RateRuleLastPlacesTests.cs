#nullable enable
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The pre-2019 labour rule (HistoricalProjectRow.RateRule; waits for Ian's yes) in the three places it had not reached
/// (row 10464, last worker, item 5): the per-phase dollars per hour of the project detail window, the firm's blended fee
/// per hour in the AI context, and a left-out count on the PM Tools export sheets.
/// COMPARES: a phase line's rate text and value with and without the flag; the sheet note's words and counts; as source
/// text, that the window flags every line and both totals, and that the blended rate divides rated fee by rated hours.
/// DOES NOT COMPARE: the rendered window or workbook, nor the blended rate's amount (it is built inside a live read).
/// A same-class fault it would NOT catch: a fourth place that divides dollars by hours on its own.
/// </summary>
public sealed class RateRuleLastPlacesTests
{
    private static string Source(params string[] path)
        => File.ReadAllText(Path.Combine(path.Prepend(XamlStaticResourceOrderTests.GetRepoRoot()).ToArray()));

    [Fact]
    public void APhaseLine_OfAJobLeftOut_ShowsADashAndTheReason()
    {
        var whole = new FeeBreakdownRow { Name = "SD", Fee = 10_000, Hours = 100 };
        Assert.Equal("$100/hr", whole.DisplayFeePerHour);
        Assert.Equal(100, whole.FeePerHour);
        Assert.Null(whole.RateReason);
        var early = new FeeBreakdownRow { Name = "SD", Fee = 10_000, Hours = 100, HoursIncomplete = true };
        Assert.Equal("—", early.DisplayFeePerHour);      // $100/hr before the rule
        Assert.Equal(0, early.FeePerHour);
        Assert.False(early.IsBelowTarget);
        Assert.Equal(HistoricalProjectRow.RateRule, early.RateReason);
        Assert.Equal("", new FeeBreakdownRow { Fee = 10_000, HoursIncomplete = true }.DisplayFeePerHour);   // no hours: blank, as before
    }

    [Fact]
    public void TheDetailWindow_FlagsEveryLine_AndBothTotals()
    {
        var window = Source("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs");
        Assert.Contains("_hoursIncomplete = project.HoursIncomplete;", window);
        Assert.Contains("classified.Initial.Concat(classified.FixedExtras).Concat(classified.Absorbed).Concat(classified.Hourly)) line.HoursIncomplete = true;", window);
        Assert.Contains("if (_hoursIncomplete) { FixedFeePerHrTotal.Text = FeeBreakdownRow.NoRate;", window);
        Assert.Contains("if (_hoursIncomplete) { GrandTotalFeePerHr.Text = FeeBreakdownRow.NoRate;", window);
        Assert.Equal(2, Source("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml").Split("Text=\"{Binding DisplayFeePerHour, Mode=OneWay}\" ToolTip=\"{Binding RateReason}\"").Length - 1);
    }

    [Fact]
    public void AnExportSheet_SaysTheRule_AndHowManyJobsItLeavesOut()
    {
        Assert.Equal("All active. " + HistoricalProjectRow.RateRule + " Left out here: 2 of 3 jobs.", PmToolsExportService.WithRateNote("All active.", new[] { true, false, true }));
        Assert.EndsWith("None of these jobs is left out.", PmToolsExportService.WithRateNote("", new[] { false }));
        Assert.Equal(3, Source("Kor.Operations.App", "PMTools", "PmToolsExportService.cs").Split(", WithRateNote(basis, ").Length - 1);   // the three sheets
    }

    [Fact]
    public void TheFirmsBlendedRate_IsOverTheJobsWithWholeHours_AndSaysHowManyAreLeftOut()
    {
        var provider = Source("Kor.Operations.App", "Services", "FirmContextProvider.cs");
        Assert.Contains("if (row.HoursIncomplete) rateLeftOut++; else { ratedFee += Convert.ToDecimal(row.TotalFeeCad); ratedHours += row.EngHrs + row.DraftHrs; }", provider);
        Assert.Contains("? ratedFee / Convert.ToDecimal(ratedHours)", provider);
        Assert.Contains("HistoricalProjectRow.RateNote(summary.RateLeftOut, summary.ActiveProjectCount)", provider);
        Assert.DoesNotContain("? totalActiveFee / Convert.ToDecimal(firmTotalHoursSpent)", provider);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Item 3 of the leftovers (row 10464, 21 Dec): the GL P&amp;L showed $0 on every line of a month that has not begun, and a
/// month-on-month percent on a prior month that was a loss.
/// COMPARES, on a fixed table: which months are blanked (after today's month, no amount on any detail line), that a
/// blanked month is blank on every row, totals included; when a month-on-month percent is given, by the kind of line and
/// the sign in force. DOES NOT COMPARE: the rendered grid or workbook (the dash for a blank month cell is the shared
/// PnlPresenterParts, held by the breaker's B9 tests), nor any figure from Deltek.
/// A same-class fault it would NOT catch: a future month in which a budget or accrual line is already posted (it is shown, by rule).
/// </summary>
public sealed class LeftoversGlMonthTests
{
    private static DataTable Table(params (string Kind, string Line, short Type, decimal Nov, decimal Dec, decimal Jan, decimal Feb)[] rows)
    {
        var dt = new DataTable();
        dt.Columns.Add("RowKind", typeof(string));
        dt.Columns.Add("LineItem", typeof(string));
        dt.Columns.Add("SectionGroupType", typeof(short));
        foreach (var c in new[] { "P1", "P2", "P3", "P4" }) dt.Columns.Add(c, typeof(decimal));
        foreach (var r in rows) dt.Rows.Add(r.Kind, r.Line, r.Type, r.Nov, r.Dec, r.Jan, r.Feb);
        return dt;
    }

    [Fact]
    public void AMonthNotBegun_WithNoAmount_IsBlankOnEveryRow_AndAMonthWithAnAmountStays()
    {
        var dt = Table(("Detail", "Fees", 4, 100m, 40m, 0m, 0m), ("Detail", "Rent", 6, -30m, -30m, 0m, -30m), ("GrandTotal", "Net Income", 0, 70m, 10m, 0m, -30m));
        var blanked = GlProfitLossService.BlankMonthsNotBegun(dt, new[] { 202611, 202612, 202701, 202702 }, new[] { "P1", "P2", "P3", "P4" }, new DateTime(2026, 12, 21));
        Assert.Equal(new[] { 202701 }, blanked);                              // January: after today, nothing on any line
        Assert.All(dt.Rows.Cast<DataRow>(), r => Assert.Equal(DBNull.Value, r["P3"]));
        Assert.Equal(40m, dt.Rows[0]["P2"]);                                   // the month in progress is a figure
        Assert.Equal(0m, dt.Rows[0]["P4"]);                                    // February holds rent already posted: shown
        Assert.Equal(-30m, dt.Rows[2]["P4"]);
    }

    [Fact]
    public void NoMonthIsBlanked_UpToToday()
    {
        var dt = Table(("Detail", "Fees", 4, 0m, 0m, 0m, 0m));
        Assert.Empty(GlProfitLossService.BlankMonthsNotBegun(dt, new[] { 202609, 202610, 202611, 202612 }, new[] { "P1", "P2", "P3", "P4" }, new DateTime(2026, 12, 21)));
        Assert.Equal(0m, dt.Rows[0]["P4"]);
    }

    [Theory]
    [InlineData(50, false, true, true)]      // revenue of 50 last month
    [InlineData(-50, false, true, false)]    // a loss, or revenue in credit: no percent (it read +100% after a loss of 50)
    [InlineData(0, false, true, false)]
    [InlineData(-50, true, true, true)]      // an expense line is shown negative when revenue is shown positive
    [InlineData(50, true, true, false)]      // a credit on an expense line
    [InlineData(-50, false, false, true)]    // Deltek's own sign: revenue is a credit
    [InlineData(50, true, false, true)]
    [InlineData(-50, true, false, false)]
    public void APercent_OnlyOnAPriorMonthOfTheLinesOwnKind(int prior, bool expenseLine, bool revenuePositive, bool expected)
        => Assert.Equal(expected, GlProfitLossService.HasMoMPct(prior, expenseLine, revenuePositive));

    [Fact]
    public void AnExpenseRow_IsAnExpenseLine_ItsSectionTotal_OrTotalExpenses()
    {
        var dt = Table(("Detail", "Rent", 6, 0m, 0m, 0m, 0m), ("SectionTotal", "Total", 6, 0m, 0m, 0m, 0m), ("GrandTotal", "Total Expenses", 0, 0m, 0m, 0m, 0m),
            ("GrandTotal", "Net Income", 0, 0m, 0m, 0m, 0m), ("Detail", "Fees", 4, 0m, 0m, 0m, 0m));
        var expense = new HashSet<short> { 5, 6, 7 };
        Assert.Equal(new[] { true, true, true, false, false }, dt.Rows.Cast<DataRow>().Select(r => GlProfitLossService.IsExpenseRow(r, expense)));
    }

    [Fact]
    public void TheService_BlanksAfterTheTotals_AndAsksTheRuleForThePercent()
    {
        var src = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Business", "GlProfitLossService.cs"));
        var totals = src.IndexOf("AddGrandTotals(", StringComparison.Ordinal);
        var blank = src.IndexOf("BlankMonthsNotBegun(dt, periods.ToArray(), periodColumnNames, DateTime.Today);", StringComparison.Ordinal);
        var executive = src.IndexOf("ComputeExecutiveColumns(dt, periods.ToArray()", StringComparison.Ordinal);
        Assert.True(totals > 0 && totals < blank && blank < executive);
        Assert.Contains("if (HasMoMPct(prior, IsExpenseRow(r, expenseTypes), flipSign))", src);
        Assert.DoesNotContain("if (prior != 0m)", src);
    }
}

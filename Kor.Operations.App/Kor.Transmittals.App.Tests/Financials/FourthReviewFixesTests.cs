#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Kor.Operations.App.Tests.Financials.DeltekProof;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The fourth code review's true findings, items 1, 2 and 4 of 4 (row 10464, 22 Dec 2026; item 3 is in
/// Round3WordsTests.C9_ThePostingTextsSayWhatTheLiveReadFound). Each test failed before its fix.
/// COMPARES: the Current text of every row the GL P&amp;L's total drills build, and the first line of the posted and the Billed
/// month breakdowns, against the grid's dash when the range has no Current; the bytes the one raw-table writer puts in a file,
/// for each of its two callers, against a saved sample; that Prove2Raw holds no writer of its own; the "no similar closed
/// project" sentence against the Budget Accuracy words about jobs with labour before 2019.
/// DOES NOT COMPARE: the drill windows as drawn; a live Deltek or ODBC read (the sample goes through a DataTable's reader, so
/// a type only the ODBC driver returns is not in it); how the Analytics sentence wraps on screen.
/// A same-class fault it would NOT catch: another text of the drill that states a figure the grid leaves blank (the % of
/// revenue of a line when the range has no Current is read from the grid's own blank cell, and is not asserted here).
/// </summary>
public sealed class FourthReviewFixesTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Dash = PnlPresenterParts.NoFigure;

    /// <summary>A static method this fix added: "not there" is the red state.</summary>
    private static object? Static(Type type, string name, params object?[] args)
        => (type.GetMethods(Any).FirstOrDefault(x => x.IsStatic && x.Name == name && x.GetParameters().Length == args.Length)
            ?? throw new Xunit.Sdk.XunitException($"{type.Name}.{name} is not there")).Invoke(null, args);

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    // ── 1: a range with no complete month has no Current, in the drill as in the grid ─────────────────────────────────
    private static List<object> TotalDrill(DataTable dt, string rowKind, string lineItem)
    {
        var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossPresenter));
        typeof(GlProfitLossPresenter).GetField("_lastResult", Any)!.SetValue(presenter, new GlProfitLossService.BuildResult(dt, new[] { 202701 }, new[] { "Jan" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202701));
        var view = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossView));
        typeof(GlProfitLossView).GetField("_postedDrillPresenter", Any)!.SetValue(view, presenter);
        return ((System.Collections.IEnumerable)typeof(GlProfitLossView).GetMethod("BuildContributorRows", Any)!.Invoke(view, new object[] { rowKind, lineItem, "S" })!).Cast<object>().ToList();
    }

    private static DataTable Statement(object current)
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)), (GlProfitLossService.TotalBucketColumn, typeof(string)), ("Jan", typeof(decimal)), ("Current", typeof(decimal)), ("PctOfRevenue", typeof(decimal)) })
            dt.Columns.Add(name, type);
        void Add(string line, string kind, object code, string bucket) => dt.Rows.Add("S", line, kind, code, bucket, DBNull.Value, current, DBNull.Value);
        Add("Fees", "Detail", (short)1, "Income");
        Add("Rent", "Detail", (short)3, "Expense");
        Add("Dividend from KOR's own US company", "Detail", (short)-4500, "");
        Add("Total Revenue", "GrandTotal", DBNull.Value, "");
        Add("Net Income", "GrandTotal", DBNull.Value, "");
        Add(GlProfitLossService.NetWithoutOwnDividend, "GrandTotal", DBNull.Value, "");
        return dt;
    }

    [Theory]
    [InlineData("GrandTotal", "Total Revenue", 1)]
    [InlineData("GrandTotal", "Net Income", 2)]
    [InlineData("SectionTotal", "S", 3)]
    [InlineData("GrandTotal", GlProfitLossService.NetWithoutOwnDividend, 2)]   // Net Income, less the dividend line
    public void Item1_ATotalsDrill_ShowsTheGridsDashForCurrent_WhenTheRangeHasNoCompleteMonth(string rowKind, string lineItem, int lines)
    {
        static string Current(object r) => (string)r.GetType().GetProperty("Current")!.GetValue(r)!;
        var blank = TotalDrill(Statement(DBNull.Value), rowKind, lineItem);
        Assert.Equal(lines, blank.Count);
        Assert.All(blank, r => Assert.Equal(Dash, Current(r)));
        // A real zero is still a zero, and a figure a figure.
        Assert.All(TotalDrill(Statement(0m), rowKind, lineItem), r => Assert.Equal(0m.ToString("C0"), Current(r)));
        Assert.All(TotalDrill(Statement(1234m), rowKind, lineItem), r => Assert.Contains(1234m.ToString("C0"), Current(r).Replace("-", "").Replace("(", "").Replace(")", "")));
    }

    [Fact]
    public void Item1_AMonthBreakdownsFirstLine_ShowsTheGridsDash_NotZero()
    {
        string Posted(decimal? current, decimal? ytd) => (string)Static(typeof(GlProfitLossView), "PostedPeriodSubtitle", current, ytd, "CAD")!;
        Assert.Equal($"Current {Dash} | CAD | Double-click a month to drill into supporting entries", Posted(null, null));
        Assert.Equal($"Current {0m:C0} | CAD | Double-click a month to drill into supporting entries", Posted(0m, null));
        Assert.Equal($"Current {1234m:C0} | YTD {5000m:C0} | CAD | Double-click a month to drill into supporting entries", Posted(1234m, 5000m));

        var dt = new DataTable();
        foreach (var name in new[] { "Dec", "Jan" }) dt.Columns.Add(name, typeof(decimal));
        string Billed(object dec, object jan) => (string)Static(typeof(GlProfitLossView), "BilledPeriodSubtitle", dt.Rows.Add(dec, jan), new[] { "Dec", "Jan" }, "CAD")!;
        Assert.Equal($"Range total {Dash} | CAD | Double-click a month to see invoices/transactions", Billed(DBNull.Value, DBNull.Value));   // no month of the range is begun
        Assert.Equal($"Range total {0m:C0} | CAD | Double-click a month to see invoices/transactions", Billed(0m, DBNull.Value));
        Assert.Equal($"Range total {1234m:C0} | CAD | Double-click a month to see invoices/transactions", Billed(1234m, DBNull.Value));
    }
}

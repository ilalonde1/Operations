#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Threading;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464, round 3 (fin-r3i): what the Billed and Posted P&amp;L say about their own numbers. Compares: the posted drill's
/// blank comparisons; the filters, whole months, org, currency, rate and sign named on the workbook and in the Ask-AI text
/// (the ones the numbers were built with, not the edited pickers); Other Income named beside Net; "billed through" with
/// later or missing months; what a failed load leaves behind; the table lookup's retry. Private members are reached by reflection.
/// Does NOT compare: the view's mode switching, the expander headers as drawn, the save dialogs and message boxes, or
/// anything read from Deltek (read in code). A same-class fault it would miss: a caption added to one screen in the XAML
/// alone, or a drill window opened by a path that does not go through these helpers.
/// </summary>
public sealed class PnlLabelsAndDrillsTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FinancialsOptions Rate140 = new() { BilledUsdToCadRate = "1.40" };

    // ── the posted drill ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ThePostedBreakdown_LeavesBlank_WhatTheGridLeavesBlank()
    {
        var dt = GlTable("Current");
        var r = dt.NewRow();
        r["Section"] = "Revenue"; r["LineItem"] = "Fees"; r["RowKind"] = "Detail"; r["Current"] = 100m;
        dt.Rows.Add(r);

        var presenter = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossPresenter));
        typeof(GlProfitLossPresenter).GetField("_lastResult", Any)!.SetValue(presenter, GlResult(dt, "Current"));
        var view = RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossView));
        typeof(GlProfitLossView).GetField("_postedDrillPresenter", Any)!.SetValue(view, presenter);
        var row = ((IEnumerable)typeof(GlProfitLossView).GetMethod("ContributorRows", Any)!
            .Invoke(view, new object?[] { "SectionTotal", "Total", "Revenue", null })!).Cast<object>().Single();
        string Text(string name) => (string)row.GetType().GetProperty(name)!.GetValue(row)!;

        Assert.Equal(100m.ToString("C0", CultureInfo.CurrentCulture), Text("Current"));
        Assert.Equal("[] [] [] []", $"[{Text("Prior")}] [{Text("YTD")}] [{Text("TTM")}] [{Text("PercentOfRevenue")}]");
    }

    // ── the workbook's filter row ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheBilledWorkbook_NamesWholeMonths_OrgCurrencyAndRate()
    {
        var usa = OnSta(() => FilterRow(NewBilled(Rate140), Billed(), new DateTime(2026, 3, 15), new DateTime(2026, 3, 15), "USA"));
        Assert.Equal("From=2026-03-01; To=2026-03-31; Org=USA; Currency=USD", usa);
        var all = OnSta(() => FilterRow(NewBilled(Rate140), Billed(), new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), null));
        Assert.Equal("From=2026-03-01; To=2026-03-31; Org=All (CAD, USA, BCC); Currency=CAD (US dollars at the 2026 rate: 1.4 (the configured rate, provisional: no rate was read with these figures))", all);
    }

    [Fact]
    public void ThePostedWorkbook_NamesWholeMonths_OrgCurrencyRateAndFlipSign()
    {
        string Row(string? org, bool flip) => OnSta(() => FilterRow(NewGl(Rate140), GlResult(GlTable("Mar-26 (202603)"), "Mar-26 (202603)"),
            (short)7, "Income Statement", new DateTime(2026, 3, 15), new DateTime(2026, 3, 15), org, flip));
        Assert.Equal("Statement=Income Statement, as laid out in Deltek; From=2026-03-01; To=2026-03-31; Org=CAD; Signs=Revenue positive, expenses negative; Currency=CAD", Row("CAD", true));
        Assert.Equal("Statement=Income Statement, as laid out in Deltek; From=2026-03-01; To=2026-03-31; Org=All (CAD, USA, BCC); Signs=As Deltek stores them; Currency=CAD (US dollars at the 2026 rate: 1.4 (the configured rate, provisional: no rate was read with these figures))", Row("", false));
    }

    // ── the labels and the Ask-AI text ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheBilledAskText_NamesTheFiltersTheNumbersWereBuiltWith_AfterThePickersAreEdited()
    {
        var vm = new BilledFinancialsViewModel(Rate140);
        Apply(vm, Billed(), "USA");
        vm.OrgFilter = "CAD"; vm.FromDate = new DateTime(2020, 1, 1); vm.ToDate = new DateTime(2020, 2, 1);
        var text = ((IAiContextProvider)vm).BuildContext();
        Assert.Contains("Org filter: USA", text);
        Assert.Contains("USD", text);
        Assert.Contains("2026-03-01 to 2026-03-31", text);
        Assert.DoesNotContain("2020", text);
        Assert.Contains("USA", vm.AsOfLabel);
        Assert.Contains("USD", vm.AsOfLabel);
    }

    [Fact]
    public void ThePostedAskText_NamesTheFiltersTheNumbersWereBuiltWith_AfterThePickersAreEdited()
    {
        var vm = new GlProfitLossViewModel(Rate140);
        Apply(vm, GlResult(GlTable("Mar-26 (202603)"), "Mar-26 (202603)"), "USA");
        vm.OrgFilter = "CAD"; vm.FromDate = new DateTime(2020, 1, 1); vm.ToDate = new DateTime(2020, 2, 1);
        var text = ((IAiContextProvider)vm).BuildContext();
        Assert.Contains("Org filter: USA", text);
        Assert.Contains("USD", text);
        Assert.Contains("2026-03-01 to 2026-03-31", text);
        Assert.DoesNotContain("2020", text);
        var label = vm.GetType().GetProperty("AsOfLabel")?.GetValue(vm) as string ?? "(no label)";
        Assert.Contains("Mar 2026", label);
        Assert.Contains("USD", label);
    }

    [Fact]
    public void OtherIncome_IsNamed_WhereNetIncludesIt()
    {
        var vm = new BilledFinancialsViewModel(Rate140);
        Apply(vm, Billed(revenue: 100m, expenses: 40m, otherIncome: 10m), "CAD");
        var ten = 10m.ToString("C0", CultureInfo.CurrentCulture);
        Assert.Contains("Other Income (range): " + ten, ((IAiContextProvider)vm).BuildContext());
        // Ask's instructions pass no org to the P&L tools only when this line says "all orgs".
        Apply(vm, Billed(), null);
        Assert.Contains("Org filter: all orgs", ((IAiContextProvider)vm).BuildContext());
        Apply(vm, Billed(revenue: 100m, expenses: 40m, otherIncome: 10m), "CAD");
        Assert.Equal($"includes Other Income {ten}", vm.GetType().GetProperty("SummaryOtherIncome")?.GetValue(vm) as string);
    }

    [Fact]
    public void BilledThrough_IsTheLastMonthInTheRangeWithBilling_WhenLaterMonthsAreBilled()
    {
        // Billed in March and in June; the range is March to May.
        var months = new[] { 202603, 202604, 202605 };
        var vm = new BilledFinancialsViewModel(Rate140);
        Apply(vm, Billed(periods: months, maxBilled: 202606), "CAD");
        Assert.Contains("Billed through Mar 2026", vm.AsOfLabel);
    }

    // ── a failed load ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AClear_LeavesNothingForAsk_AndNoPostedThroughNotice()
    {
        var billed = new BilledFinancialsViewModel(Rate140);
        Apply(billed, Billed(), "CAD");
        billed.ClearSummary();
        Assert.False(((IAiContextProvider)billed).HasData);

        var gl = new GlProfitLossViewModel(Rate140);
        Apply(gl, GlResult(GlTable("Mar-26 (202603)"), "Mar-26 (202603)") with { MaxPostedPeriod = 202603 }, "CAD");
        Assert.Contains("GL posted through", gl.PostingLagBanner);
        gl.ClearSummary();
        Assert.False(((IAiContextProvider)gl).HasData);
        Assert.Equal("", gl.PostingLagBanner);
    }

    [Fact]
    public void APostedRefresh_AfterAFailedTableLookup_LooksAgain_AndKeepsItsError()
    {
        var error = OnSta(() =>
        {
            var p = NewGl(new FinancialsOptions());
            Pump(p.RefreshAsync(forceRefresh: true));
            return p.ViewModel.ErrorMessage + (p.ViewModel.CanRefresh ? "" : " (Refresh left disabled)");
        });
        Assert.StartsWith("Unable to load GL table definitions.", error);
        Assert.DoesNotContain("Refresh left disabled", error);
    }

    // ── the charts ──────────────────────────────────────────────────────────────────────────────────────────────

    // ── inputs and helpers ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Revenue, expenses and other income all fall in the first month.</summary>
    private static BilledFinancialsResult Billed(decimal revenue = 100m, decimal expenses = 40m, decimal otherIncome = 0m, int[]? periods = null, int maxBilled = 202603)
    {
        var months = periods ?? new[] { 202603 };
        IReadOnlyDictionary<int, decimal> First(decimal v) => months.ToDictionary(m => m, m => m == months[0] ? v : 0m);
        return new BilledFinancialsResult(
            months, months.Select(m => m.ToString(CultureInfo.InvariantCulture)).ToArray(),
            new[]
            {
                new BilledLine("Summary", "Total Revenue", "GrandTotal", -1, 10, First(revenue)),
                new BilledLine("Summary", "Total Expenses", "GrandTotal", -1, 20, First(expenses)),
                new BilledLine("Summary", "Total Other Income", "GrandTotal", -1, 25, First(otherIncome)),
                new BilledLine("Summary", "Net Income", "GrandTotal", -1, 30, First(revenue + otherIncome - expenses)),
                new BilledLine("Revenue", "Fees", "Detail", 0, 0, First(revenue), "4001"),
            },
            Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), maxBilled,
            new BilledPostedReconciliation(revenue, revenue, 0m, maxBilled));
    }

    private static DataTable GlTable(string month)
    {
        var dt = new DataTable("GlPnL");
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("IsAllZero", typeof(bool));
        foreach (var c in new[] { month, "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })
            if (!dt.Columns.Contains(c)) dt.Columns.Add(c, typeof(decimal));
        return dt;
    }

    private static GlProfitLossService.BuildResult GlResult(DataTable dt, string month)
        => new(dt, new[] { 202603 }, new[] { month }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202603);

    /// <summary>ApplySummary with the org the result was built with (before the fix it read the picker, so that is set too).</summary>
    private static void Apply(object vm, object result, string? org)
    {
        vm.GetType().GetProperty("OrgFilter")!.SetValue(vm, org ?? "");
        var m = vm.GetType().GetMethod("ApplySummary", Any)!;
        m.Invoke(vm, m.GetParameters().Length == 1 ? new[] { result } : new[] { result, org });
    }

    private static BilledFinancialsPresenter NewBilled(FinancialsOptions o) => new(new BilledFinancialsService(new DeltekOdbcOptions(), o), o,
        new DataGrid(), new Canvas(), new Polyline(), new Canvas(), new UniformGrid(), new UniformGrid());

    private static GlProfitLossPresenter NewGl(FinancialsOptions o) => new(new Border(),
        new GlProfitLossService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, o), o,
        new DataGrid(), new Canvas(), new Polyline(), new Canvas(), new UniformGrid(), new UniformGrid());

    /// <summary>The workbook's second row (label, value, label, value ...), read back from the file.</summary>
    private static string FilterRow(object presenter, object result, params object?[] applied)
    {
        var m = presenter.GetType().GetMethod("PrepareWorkbook", Any)!;
        var filters = Activator.CreateInstance(m.GetParameters()[1].ParameterType, applied)!;
        var write = (Action<string>)m.Invoke(m.IsStatic ? null : presenter, new[] { result, filters, false })!;
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"kor-pnl-labels-{Guid.NewGuid():N}.xlsx");
        try
        {
            write(path);
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheets.First();
            var parts = new List<string>();
            for (var c = 1; !ws.Cell(2, c).IsEmpty(); c += 2)
                parts.Add($"{ws.Cell(2, c).GetString()}={ws.Cell(2, c + 1).GetString()}");
            return string.Join("; ", parts);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Runs the STA thread's dispatcher until the task ends, as the app's UI thread does.</summary>
    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static string OnSta(Func<string> body)
    {
        string? result = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { result = body(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("the test's STA thread did not finish in 60 s");
        failure?.Throw();
        return result!;
    }
}

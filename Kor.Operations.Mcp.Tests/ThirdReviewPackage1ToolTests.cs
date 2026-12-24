using System;
using System.Collections.Generic;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tools;
using Xunit;

namespace Kor.Operations.Mcp.Tests;

/// <summary>
/// The third Codex review, package 1 (23 Dec 2026): the tools' answers, each test naming its row.
/// COMPARES: the JSON each tool sends for a built result. DOES NOT COMPARE: the reads behind it.
/// A same-class fault it would NOT catch: a tool not named here that sends a zero for a figure it did not read.
/// </summary>
public sealed class ThirdReviewPackage1ToolTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();
    private static bool IsNull(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Null;

    [Fact]
    public void Cash_SaysWhatCancelsOut_WhatHasNoLedgerLine_AndTheRatesAssumption()   // 1-8a, 1-9d, 1-9f
    {
        var plain = Json(CashTool.Answer(CashFinancialsResult.Empty with { DataLoaded = true }, 1));
        Assert.True(IsNull(plain, "ledgerLinesNotMatchedToABankAccount") && IsNull(plain, "postedWithNoLedgerLine"));
        Assert.Contains(FinancialCaveats.CashBalanceDateAssumed, plain.GetProperty("usdToCadRateNote").GetString(), StringComparison.Ordinal);

        var said = Json(CashTool.Answer(CashFinancialsResult.Empty with { DataLoaded = true, Unmatched = new CashUnmatched(0, 0, 200, 0, 2), PostedNoLedgerLineCad = 100 }, 1));
        var lines = said.GetProperty("ledgerLinesNotMatchedToABankAccount");
        Assert.Equal((0.0, 200.0, 2), (lines.GetProperty("cad").GetDouble(), lines.GetProperty("sizeCad").GetDouble(), lines.GetProperty("lines").GetInt32()));
        Assert.Equal(100.0, said.GetProperty("postedWithNoLedgerLine").GetProperty("cad").GetDouble());
    }

    [Fact]
    public void Ar_AnInvoiceWithNoDate_HasNoAge()   // 1-10c
    {
        static ArInvoiceOutstandingRow Invoice(DateTime? date) => new("(no job)", "", "", "1", "", "", date, null, 0, 5);
        var top = Json(ArTool.Answer(ArFinancialsResult.Empty with { InvoiceRows = new[] { Invoice(null), Invoice(DateTime.Today) } }, 1)).GetProperty("topInvoices");
        Assert.Equal(JsonValueKind.Null, top[0].GetProperty("daysPastDue").ValueKind);
        Assert.Equal(0, top[1].GetProperty("daysPastDue").GetInt32());
    }

    [Fact]
    public void Backlog_LeavesOutOverheadJobs_AndSaysSo()   // 1-12d
    {
        static ActiveProjectRow Job(string wbs1) => new(wbs1, "CAD", 100, "", "", "", "");
        var billed = new Dictionary<string, (double Posted, double Unposted)>();
        var result = BacklogService.Compose(new[] { Job("30001-01"), Job("99999-00"), Job("STAFF-01"), Job("9OHVA-00") }, billed, new Dictionary<string, double>(), 1.39);
        Assert.Equal((1, 100.0, 3, 300.0), (result.ActiveProjectCount, result.FirmwideBacklog, result.OtherJobsLeftOut, result.OtherJobsBacklog));
        var json = Json(BacklogTool.Answer(result, 1));
        Assert.Equal(3, json.GetProperty("otherJobsLeftOut").GetProperty("count").GetInt32());
        Assert.Equal(FinancialCaveats.BacklogClientJobsOnly, json.GetProperty("assumptionsNotConfirmed")[0].GetString());
        Assert.True(IsNull(Json(BacklogTool.Answer(BacklogResult.Empty, 1)), "otherJobsLeftOut"));
    }

    [Fact]
    public void GetUtilization_FailedRead_SaysNotLoaded_NoZero()   // 1-13a, 1-13b, 1-13d, 1-13e, D58's tool half
    {
        var failed = Json(UtilizationTool.Answer(UtilizationResult.Empty, 1));
        Assert.False(failed.GetProperty("dataLoaded").GetBoolean());
        Assert.True(IsNull(failed, "pct") && IsNull(failed, "billableHours") && IsNull(failed, "totalHours") && IsNull(failed, "topProjects"));
        var rowsOnly = Json(UtilizationTool.Answer(new UtilizationResult(80, 100, Array.Empty<UtilizationProjectRow>(), ProjectRowsLoaded: false), 1));
        Assert.True(IsNull(rowsOnly, "topProjects"));
        Assert.Contains("not \"no projects\"", rowsOnly.GetProperty("notLoaded").GetString(), StringComparison.Ordinal);
        var corrections = Json(UtilizationTool.Answer(new UtilizationResult(-5, -5, Array.Empty<UtilizationProjectRow>()), 1));
        Assert.True(IsNull(corrections, "pct"));
        Assert.Contains("corrections only", corrections.GetProperty("pctNote").GetString(), StringComparison.Ordinal);
        var words = corrections.GetProperty("methodology").GetString()!;
        Assert.DoesNotContain("capped", words, StringComparison.Ordinal);
        Assert.Contains("with status A, or with no status recorded", words, StringComparison.Ordinal);
    }
}

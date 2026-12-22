#nullable enable
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Tools;

/// <summary>
/// Row 10464: what get_cash_position and get_ar say about money their buckets do not hold. COVERS the JSON for a fixed
/// result: ledger lines not matched to a bank account (CAD and USD apart) and open AR with no date. Does NOT cover the
/// Deltek reads. A same-class fault it would miss: another tool answering from the same services.
/// </summary>
public sealed class CashAndArAnswerTests
{
    [Theory]
    [InlineData(1_000, 500)]
    [InlineData(0, 0)]
    public void Cash_StatesUnmatchedLedgerLines_WhenThereAreAny(double cad, double usd)
    {
        using var json = JsonDocument.Parse(CashTool.Answer(CashFinancialsResult.Empty with { UnmatchedCad = cad, UnmatchedUsd = usd }, 1));
        Assert.True(json.RootElement.TryGetProperty("ledgerLinesNotMatchedToABankAccount", out var lines));
        if (cad == 0 && usd == 0) { Assert.Equal(JsonValueKind.Null, lines.ValueKind); return; }
        Assert.Equal((cad, usd), (lines.GetProperty("cad").GetDouble(), lines.GetProperty("usd").GetDouble()));
        Assert.Equal(1, json.RootElement.GetProperty("durationMs").GetInt32());
    }

    [Fact]
    public void Ar_StatesTheUndatedAmount_SoTheBucketsAddUp()
    {
        var row = new ArProjectOutstandingRow("P1", "Job", "PM", 10_000, 5_000, 0, 2_500, 0, null, 2_500);
        using var json = JsonDocument.Parse(ArTool.Answer(ArFinancialsResult.Empty with { ProjectRows = new[] { row } }, 1));
        Assert.True(json.RootElement.TryGetProperty("firmwideUndatedCadEquiv", out var undated));
        Assert.Equal(2_500, undated.GetDouble());
        var p = json.RootElement.GetProperty("topProjects")[0];
        double N(string name) => p.GetProperty(name).GetDouble();
        Assert.Equal(N("total"), N("current") + N("aged31To60") + N("aged61To90") + N("aged90Plus") + N("undated"));
    }
}

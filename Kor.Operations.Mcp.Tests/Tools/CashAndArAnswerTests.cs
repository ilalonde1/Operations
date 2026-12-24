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
        using var json = JsonDocument.Parse(CashTool.Answer(CashFinancialsResult.Empty with { DataLoaded = true, UnmatchedCad = cad, UnmatchedUsd = usd }, 1));
        Assert.True(json.RootElement.TryGetProperty("ledgerLinesNotMatchedToABankAccount", out var lines));
        if (cad == 0 && usd == 0) { Assert.Equal(JsonValueKind.Null, lines.ValueKind); return; }
        Assert.Equal((cad, usd), (lines.GetProperty("cad").GetDouble(), lines.GetProperty("usd").GetDouble()));
        Assert.Equal(1, json.RootElement.GetProperty("durationMs").GetInt32());
    }

    /// <summary>Code review 21 Dec: when the ledger read failed, the zero overlay and "no unmatched lines" were given as facts.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cash_SaysWhenTheLedgersCouldNotBeRead(bool read)
    {
        using var json = JsonDocument.Parse(CashTool.Answer(CashFinancialsResult.Empty with { DataLoaded = true, OverlayLoaded = read }, 1));
        var root = json.RootElement;
        Assert.True(root.TryGetProperty("ledgersRead", out var said));
        Assert.Equal(read, said.GetBoolean());
        Assert.Equal(read ? JsonValueKind.Object : JsonValueKind.Null, root.GetProperty("unpostedOverlay").ValueKind);
        var lines = root.GetProperty("ledgerLinesNotMatchedToABankAccount");
        if (read) { Assert.Equal(JsonValueKind.Null, lines.ValueKind); return; }
        Assert.Contains("not known", lines.GetString(), StringComparison.Ordinal);
        Assert.StartsWith("The ledgers could not be read", root.GetProperty("methodology").GetString(), StringComparison.Ordinal);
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

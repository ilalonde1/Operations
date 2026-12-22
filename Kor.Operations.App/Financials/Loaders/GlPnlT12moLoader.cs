#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Threading;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials.Loaders;

/// <summary>
/// Bottom-line P&amp;L of the last 12 complete months from Deltek's GLSummary,
/// the same source the GL P&amp;L tab uses. Unlike the Net Multiplier /
/// Labor Margin tile (NSR - DLC), this number includes all chart-of-
/// accounts overhead, so it answers "did the firm actually make money
/// this past year?".
/// </summary>
internal sealed record GlPnlT12moLoadResult(
    double Revenue12Mo,
    double Expenses12Mo,
    double NetIncome12Mo,
    int FromPeriod,
    int ToPeriod,
    int? MaxPostedPeriod,
    bool DataLoaded,
    // Finding 1: the dividend from KOR's own US company in the same months, left out of the three figures above.
    double OwnDividend12Mo = 0.0)
{
    internal static readonly GlPnlT12moLoadResult Empty =
        new(0.0, 0.0, 0.0, 0, 0, null, false);
}

internal static class GlPnlT12moLoader
{
    private static readonly HashSet<short> DefaultIncomeGroupTypes = new() { 4, 8 };
    private static readonly HashSet<short> DefaultExpenseGroupTypes = new() { 5, 6, 7 };

    public static GlPnlT12moLoadResult Load(
        OdbcConnection cn,
        FinancialsOptions financialsOptions,
        double usdToCadRate,
        CancellationToken ct,
        // D69 (Codex 20 Dec): the calling loader's own catalog, not a process-wide static.
        string? catalog = null)
    {
        catalog = DeltekCatalogValidator.ResolveCatalog(catalog);
        try
        {
            // Anchor to the latest posted GL period that is also complete (finding 5): Deltek can lag the calendar
            // close, and the current month is posted before it is finished (21 Dec 2026 held a loss of 196,008).
            var maxPosted = LoadMaxGlPeriod(cn, catalog, ct);
            if (!maxPosted.HasValue)
                return GlPnlT12moLoadResult.Empty;

            var toPeriod = PrSummaryPeriod.LastComplete(maxPosted, DateTime.Today);
            var toY = toPeriod / 100;
            var toM = toPeriod % 100;
            if (toM < 1 || toM > 12)
                return GlPnlT12moLoadResult.Empty;

            var toDate = new DateTime(toY, toM, 1);
            var fromDate = toDate.AddMonths(-11);
            var fromPeriod = fromDate.Year * 100 + fromDate.Month;

            var tableNo = ResolveTableNo(cn, catalog, financialsOptions, ct);
            if (tableNo == 0)
                return GlPnlT12moLoadResult.Empty;

            var income = ParseGroupTypeSet(financialsOptions.PnLIncomeGroupTypes, DefaultIncomeGroupTypes);
            var expense = ParseGroupTypeSet(financialsOptions.PnLExpenseGroupTypes, DefaultExpenseGroupTypes);
            var flipSign = ReadFlipSign(financialsOptions);

            // D82 (Codex 20 Dec): signed so the Executive caption "Revenue X - Expenses Y" reproduces Net: X = income, Y = -expense.
            var (rev, expense12, net, dividend) = GlProfitLossService.LoadTotals(
                cn, catalog, tableNo, fromPeriod, toPeriod, income, expense, flipSign, usdToCadRate, ct);
            var exp = -expense12;

            return new GlPnlT12moLoadResult(
                Revenue12Mo: rev,
                Expenses12Mo: exp,
                NetIncome12Mo: net,
                FromPeriod: fromPeriod,
                ToPeriod: toPeriod,
                MaxPostedPeriod: maxPosted,
                DataLoaded: true,
                OwnDividend12Mo: dividend);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load GL P&L T12mo summary in {Loader}.", nameof(GlPnlT12moLoader));
            return GlPnlT12moLoadResult.Empty;
        }
    }

    private static int? LoadMaxGlPeriod(OdbcConnection cn, string catalog, CancellationToken ct)
    {
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $"SELECT MAX(Period) FROM [{catalog}].dbo.GLSummary;";
        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
        var v = cmd.ExecuteScalar();
        if (v == null || v == DBNull.Value)
            return null;

        var raw = Convert.ToInt32(v, CultureInfo.InvariantCulture);
        return raw > 0 ? raw : null;
    }

    /// <summary>The table the GL P&amp;L tab opens on (GlProfitLossService.DefaultTable); 0 when Deltek has none.</summary>
    private static short ResolveTableNo(OdbcConnection cn, string catalog, FinancialsOptions opts, CancellationToken ct)
        => GlProfitLossService.DefaultTable(GlProfitLossService.LoadTables(cn, catalog, opts.PnLGlTableNameLike, ct))?.TableNo ?? 0;

    private static HashSet<short> ParseGroupTypeSet(string raw, HashSet<short> fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new HashSet<short>(fallback);

        var set = new HashSet<short>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (short.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                set.Add(v);
        }

        return set.Count == 0 ? new HashSet<short>(fallback) : set;
    }

    private static bool ReadFlipSign(FinancialsOptions opts)
    {
        var raw = opts.PnLGlFlipSign;
        return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase);
    }
}

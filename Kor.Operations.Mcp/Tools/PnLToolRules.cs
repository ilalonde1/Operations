#nullable enable
using System.Globalization;
using Kor.Operations.Financials;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// What get_billed_pnl and get_gl_pnl share around their totals: the org they accept, the currency, the margin and the
/// period they return. One copy, so the two tools cannot answer the same question differently.
/// </summary>
internal static class PnLToolRules
{
    /// <summary>Added to each period parameter's description.</summary>
    internal const string WholeMonths = " Every month the range touches is read, from its first day: any day means that month. A month that has not ended is read as it stands today, and the result's periodNote says so.";

    /// <summary>Item 5 (row 10464): the app's own words for the months returned (PnlMonths): "Whole months ..." only when every
    /// month has ended; otherwise the month in progress, the date its figures run to, and any month not begun.</summary>
    internal static string PeriodNote(int[] periods, DateTime? today = null) => PnlMonths.Label(periods, today);

    /// <summary>
    /// The org to read, in Deltek's spelling ("usa" is USA); null is the explicit firm-wide rollup. False with the reason
    /// for an empty string (the model forgot the on-screen org filter: Apr-2024 incident, 2026-05-13, a 2x firm-wide answer
    /// narrated as CAD-only) or an org that is not a Deltek code.
    /// </summary>
    internal static bool TryOrg(string? asked, out string? org, out string? error)
    {
        org = null;
        error = null;
        if (asked is null)
            return true;
        if (string.IsNullOrWhiteSpace(asked))
        {
            error = "org parameter is empty string. Pass the EXACT on-screen org filter ('CAD' / 'USA' / 'BCC') or explicit null for combined firm-wide rollup. Empty string is invalid.";
            return false;
        }

        var code = asked.Trim().ToUpperInvariant();
        if (code is not ("CAD" or "USA" or "BCC"))
        {
            error = $"org value '{asked.Trim()}' is not a valid Deltek Org code. Use 'CAD', 'USA', 'BCC', or null. Values 'KOR'/'KORUSA' are informal labels and return zero rows.";
            return false;
        }

        org = code;
        return true;
    }

    /// <summary>One org is in its own currency; the firm-wide rollup is in CAD.</summary>
    internal static string Currency(string? org) => OrgFx.IsUsaOrg(org) ? "USD" : "CAD";

    /// <summary>Net / revenue, null without revenue (the screens leave it blank there), not 0%.</summary>
    internal static decimal? Margin(decimal net, decimal revenue) => GlProfitLossService.ShareOfRevenue(net, revenue);

    /// <summary>The months the service read, not the days asked for: 15 March alone reads March from its first to its last day (to today, if March is not over: see PeriodNote).</summary>
    internal static object Period(int[] periods) => new
    {
        start = MonthStart(periods[0]).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        end = MonthStart(periods[^1]).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static DateTime MonthStart(int yyyymm) => new(yyyymm / 100, yyyymm % 100, 1);
}

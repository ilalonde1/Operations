#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.Financials;

/// <summary>
/// The one rule for reading P&amp;L money from Deltek's ledgers (row 10464, P2 of the Deltek proof, 21 Dec 2026): all four of
/// them, leaving out the lines Deltek marks "do not post to the general ledger" (SkipGL = 'Y'). Those are second copies, among
/// them every payroll line with no org (16,744 of 16,744 lines, 2019 to 2026), so no separate org rule is needed. Used by the
/// Billed P&amp;L's expense and other-income lines, their month drill and the GL P&amp;L's month drill, so a line equals its drill.
/// Not used by revenue, which is every LedgerAR invoice line (<see cref="BillingSql"/>).
/// </summary>
public static class LedgerSql
{
    /// <summary>The four ledgers, with the short name a drill row shows.</summary>
    public static readonly IReadOnlyList<(string Source, string Table)> SubLedgers = new[]
    {
        ("AR", "LedgerAR"), ("AP", "LedgerAP"), ("EX", "LedgerEX"), ("Misc", "LedgerMisc"),
    };

    /// <summary>True for a line Deltek posts to the general ledger.</summary>
    public static string PostsToGl(string alias = "")
        => $"COALESCE({(string.IsNullOrEmpty(alias) ? "" : alias + ".")}SkipGL, '') <> 'Y'";

    /// <summary>
    /// <paramref name="columns"/> of every posting line of the four ledgers (alias l) that meets <paramref name="where"/>, as
    /// one UNION ALL; "{Source}" in the columns becomes the ledger's short name. The parameters of <paramref name="where"/>
    /// are bound once per ledger.
    /// </summary>
    public static string AllPostingLines(string catalog, string columns, string where)
        => string.Join("\n    UNION ALL\n", SubLedgers.Select(s =>
            $"    SELECT {columns.Replace("{Source}", s.Source, StringComparison.Ordinal)}\n    FROM [{catalog}].dbo.{s.Table} l\n    WHERE {where}\n      AND {PostsToGl("l")}"));
}

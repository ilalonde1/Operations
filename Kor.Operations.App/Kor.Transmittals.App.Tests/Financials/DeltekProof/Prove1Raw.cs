#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The rows KOR keeps itself for the figures Deltek does not hold (board row 10574): the grades saved each quarter in
/// KorTransmittals. One plain SELECT of one table, kept beside the raw Deltek tables so that a replay has them. Read-only.
/// The table is read a second time after the app side's capture (row 10707, 23 Dec: an installed copy of the app saved the quarter
/// again between the two sides' reads); a difference is said in the result's stability line and the release gate refuses on it.
/// DOES NOT COVER: whether a saved grade was right when it was saved, or a change put back between the two reads.
/// </summary>
internal static class Prove1Raw
{
    /// <summary>What the stability line says when nothing changed; the release gate knows these words (ReleaseGate.Unchanged).</summary>
    internal const string Unchanged = "Deltek did not change during the read";

    /// <summary>The saved grades as they stand now, one line a row: the person, the quarter, and the values a re-save changes
    /// (a re-save updates the row in place and leaves its CreatedUtc alone, so the values are what is compared).</summary>
    internal static List<string> Rows()
    {
        using var cn = new SqlConnection(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb);
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT EmployeeId, SnapshotDate, ProductivityScore, ProductivityGrade, BillableRateScore, EfficiencyScore FROM dbo.EmployeeScoreSnapshots";
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read())
        {
            string N(int i) => Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
            rows.Add(string.Join(RawDeltek.Tab, r.GetString(0).Trim(), r.GetDateTime(1).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), N(2), r.GetString(3).Trim(), N(4), N(5)));
        }
        return rows;
    }

    internal static void Read(string dir, Action<string> log)
    {
        var rows = Rows();
        using (var w = new StreamWriter(Path.Combine(dir, "KorScores.tsv"), false, new UTF8Encoding(false)))
            foreach (var row in rows) w.WriteLine(row);
        log($"    raw KOR saved grades: {rows.Count:N0} rows");
    }

    /// <summary>Null when the second read holds the rows of the first, in any order; otherwise what changed, in plain words.</summary>
    internal static string? ChangedDuringTheRun(IEnumerable<string> first, IEnumerable<string> second)
    {
        var a = first.Where(l => l.Length > 0).OrderBy(l => l, StringComparer.Ordinal).ToList();
        var b = second.Where(l => l.Length > 0).OrderBy(l => l, StringComparer.Ordinal).ToList();
        if (a.SequenceEqual(b, StringComparer.Ordinal)) return null;
        var gone = a.Except(b, StringComparer.Ordinal).Count();
        var came = b.Except(a, StringComparer.Ordinal).Count();
        return $"the saved grades changed during the run: run it again ({a.Count} rows at the first read, {b.Count} at the second; {gone} of the first are not in the second as they were, {came} of the second were not in the first)";
    }

    /// <summary>The result's stability line: the gate passes only <see cref="Unchanged"/>, word for word.</summary>
    internal static string Stability(string deltekBefore, string deltekAfter, string? savedGradesChanged)
    {
        var deltek = deltekBefore == deltekAfter ? null : $"DELTEK CHANGED during the read: before {deltekBefore} | after {deltekAfter}";
        return deltek is null && savedGradesChanged is null ? Unchanged : string.Join(" | ", new[] { deltek, savedGradesChanged }.Where(s => s is not null));
    }
}

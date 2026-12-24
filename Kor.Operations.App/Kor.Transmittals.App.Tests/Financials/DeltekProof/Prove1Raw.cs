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
/// It is part of the raw side, so it is read before and after the app's side (row 10707, 23 Dec: an installed copy of the app saved
/// the quarter again between the two sides' reads), and a save in between is settled by reading again (<see cref="Settlement"/>).
/// DOES NOT COVER: whether a saved grade was right when it was saved, or a change put back between the two reads.
/// </summary>
internal static class Prove1Raw
{
    /// <summary>The saved grades as they stand now, one line a row: the person, the quarter, and the values a re-save changes
    /// (a re-save updates the row in place and leaves its CreatedUtc alone, so the values are what is compared).</summary>
    internal static List<string> Rows()
    {
        using var cn = new SqlConnection(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb);
        cn.Open();
        using var cmd = cn.CreateCommand();
        // The number of the rule that made the row, once migration 018 has added its column; blank before.
        cmd.CommandText = "SELECT COL_LENGTH('dbo.EmployeeScoreSnapshots', 'RuleVersion')";
        var version = cmd.ExecuteScalar() is null or DBNull ? "CAST(NULL AS INT)" : "RuleVersion";
        cmd.CommandText = $"SELECT EmployeeId, SnapshotDate, ProductivityScore, ProductivityGrade, BillableRateScore, EfficiencyScore, {version} FROM dbo.EmployeeScoreSnapshots";
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read())
        {
            string N(int i) => Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
            rows.Add(string.Join(RawDeltek.Tab, r.GetString(0).Trim(), r.GetDateTime(1).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), N(2), r.GetString(3).Trim(), N(4), N(5), r.IsDBNull(6) ? "" : r.GetInt32(6).ToString(CultureInfo.InvariantCulture)));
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
}

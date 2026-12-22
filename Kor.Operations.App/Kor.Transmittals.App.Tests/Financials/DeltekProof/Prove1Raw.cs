#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The rows KOR keeps itself for the figures Deltek does not hold (board row 10574): the grades saved each quarter in
/// KorTransmittals. One plain SELECT of one table, kept beside the raw Deltek tables so that a replay has them. Read-only.
/// DOES NOT COVER: whether a saved grade was right when it was saved.
/// </summary>
internal static class Prove1Raw
{
    internal static void Read(string dir, Action<string> log)
    {
        using var cn = new SqlConnection(CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb);
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT EmployeeId, SnapshotDate, ProductivityScore, ProductivityGrade, BillableRateScore, EfficiencyScore FROM dbo.EmployeeScoreSnapshots";
        using var r = cmd.ExecuteReader();
        using var w = new StreamWriter(Path.Combine(dir, "KorScores.tsv"), false, new UTF8Encoding(false));
        var n = 0;
        while (r.Read())
        {
            string N(int i) => Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
            w.WriteLine(string.Join(RawDeltek.Tab, r.GetString(0).Trim(), r.GetDateTime(1).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), N(2), r.GetString(3).Trim(), N(4), N(5)));
            n++;
        }
        log($"    raw KOR saved grades: {n:N0} rows");
    }
}

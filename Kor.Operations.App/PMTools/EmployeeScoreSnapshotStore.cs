#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// The saved quarterly grades (KorTransmittals dbo.EmployeeScoreSnapshots): one row per person and quarter.
    /// D35 (third review, 23 Dec): each saved grade carries the number of the rule that made it
    /// (EmployeePerformanceService.GradeRuleVersion, column RuleVersion, migration 018) and the reader shows only rows of
    /// the current number. Until the column is there nothing is written to it and every row reads as "no version", so no
    /// saved-quarter trend is shown. It used to guess the rule from whether the score "fits" today's formula.
    /// </summary>
    internal sealed class EmployeeScoreSnapshotStore
    {
        private readonly string _cs;

        internal EmployeeScoreSnapshotStore(string connectionString)
        {
            _cs = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
        }

        /// <summary>1 when migration 018 has been run on this database, else 0. Asked by each read and each save, so the app works
        /// before the script and picks the column up after it with no restart.</summary>
        private const string HasRuleVersionSql = "SELECT CASE WHEN COL_LENGTH('dbo.EmployeeScoreSnapshots', 'RuleVersion') IS NULL THEN 0 ELSE 1 END;";

        /// <param name="snapshotDate">The first day of the quarter the DATA was loaded in (HistoricalAnalyticsViewModel.QuarterStartOf
        /// of the load time), never the clock at save time.</param>
        internal async Task SaveSnapshotsAsync(DateTime snapshotDate, IReadOnlyList<EmployeeSummaryRow> rows, CancellationToken ct = default)
        {
            if (rows.Count == 0) return;

            await using var cn = new SqlConnection(_cs);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var column = new SqlCommand(HasRuleVersionSql, cn) { CommandTimeout = 15 };
            var versioned = await column.ExecuteScalarAsync(ct).ConfigureAwait(false) is 1;

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.EmployeeId)) continue;
                // A row without a grade (too few production hours, row 10365) is not stored, and any row saved for
                // them earlier on this date is removed (review 5717): Compensation reads this date's current-rule
                // scores as pay multipliers, so neither a 0 for "n/a" nor a stale earlier score may stay.
                if (!row.HasGrade)
                {
                    await using var del = new SqlCommand(
                        "DELETE FROM dbo.EmployeeScoreSnapshots WHERE SnapshotDate = @Date AND EmployeeId = @EmpId;", cn) { CommandTimeout = 30 };
                    del.Parameters.Add("@Date", SqlDbType.Date).Value = snapshotDate.Date;
                    del.Parameters.Add("@EmpId", SqlDbType.NVarChar, 50).Value = row.EmployeeId;
                    await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    continue;
                }

                await using var cmd = new SqlCommand(SaveSql(versioned), cn) { CommandTimeout = 30 };
                cmd.Parameters.Add("@Date", SqlDbType.Date).Value = snapshotDate.Date;
                cmd.Parameters.Add("@EmpId", SqlDbType.NVarChar, 50).Value = row.EmployeeId;
                cmd.Parameters.Add("@EmpName", SqlDbType.NVarChar, 200).Value = row.EmployeeName;
                cmd.Parameters.Add("@Role", SqlDbType.NVarChar, 50).Value = row.PrimaryRole;
                cmd.Parameters.Add("@Billable", SqlDbType.Float).Value = row.BillableRateScore;
                cmd.Parameters.Add("@Efficiency", SqlDbType.Float).Value = row.EfficiencyScore;
                cmd.Parameters.Add("@Health", SqlDbType.Float).Value = row.ProjectHealthScore;
                cmd.Parameters.Add("@Score", SqlDbType.Float).Value = row.ProductivityScore;
                cmd.Parameters.Add("@Grade", SqlDbType.NVarChar, 5).Value = row.ProductivityGrade;
                cmd.Parameters.Add("@FeePerHr", SqlDbType.Float).Value = row.FeePerHr;
                cmd.Parameters.Add("@Projects", SqlDbType.Int).Value = row.ProjectCount;
                cmd.Parameters.Add("@ConstType", SqlDbType.NVarChar, 100).Value = row.PrimaryConstructionType;
                if (versioned) cmd.Parameters.Add("@Rule", SqlDbType.Int).Value = EmployeePerformanceService.GradeRuleVersion;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        /// <summary>The save's SQL: with the rule's number when the column is there (<paramref name="versioned"/>), and without it
        /// on a database migration 018 has not reached, where the row then reads as "no version".</summary>
        internal static string SaveSql(bool versioned)
        {
            var (col, val, set, src) = versioned
                ? (", RuleVersion", ", s.RuleVersion", ", RuleVersion = s.RuleVersion", ", @Rule")
                : ("", "", "", "");
            return $@"
MERGE dbo.EmployeeScoreSnapshots AS t
USING (VALUES(@Date, @EmpId, @EmpName, @Role, @Billable, @Efficiency, @Health, @Score, @Grade, @FeePerHr, @Projects, @ConstType{src}))
       AS s(SnapshotDate, EmployeeId, EmployeeName, PrimaryRole, BillableRateScore, EfficiencyScore, ProjectHealthScore, ProductivityScore, ProductivityGrade, FeePerHr, ProjectCount, PrimaryConstructionType{col})
ON t.SnapshotDate = s.SnapshotDate AND t.EmployeeId = s.EmployeeId
WHEN MATCHED THEN
    UPDATE SET EmployeeName = s.EmployeeName, PrimaryRole = s.PrimaryRole,
               BillableRateScore = s.BillableRateScore, EfficiencyScore = s.EfficiencyScore,
               ProjectHealthScore = s.ProjectHealthScore, ProductivityScore = s.ProductivityScore,
               ProductivityGrade = s.ProductivityGrade, FeePerHr = s.FeePerHr,
               ProjectCount = s.ProjectCount, PrimaryConstructionType = s.PrimaryConstructionType{set}
WHEN NOT MATCHED THEN
    INSERT (SnapshotDate, EmployeeId, EmployeeName, PrimaryRole, BillableRateScore, EfficiencyScore, ProjectHealthScore, ProductivityScore, ProductivityGrade, FeePerHr, ProjectCount, PrimaryConstructionType{col})
    VALUES (s.SnapshotDate, s.EmployeeId, s.EmployeeName, s.PrimaryRole, s.BillableRateScore, s.EfficiencyScore, s.ProjectHealthScore, s.ProductivityScore, s.ProductivityGrade, s.FeePerHr, s.ProjectCount, s.PrimaryConstructionType{val});";
        }

        internal Task<IReadOnlyList<EmployeeScoreSnapshot>> LoadTrendAsync(string employeeId, CancellationToken ct = default)
            => LoadTrendAsync(employeeId, new[] { employeeId }, ct);

        /// <summary>The person's saved quarterly grades of the CURRENT rule, over every Deltek ID they have held (row 10364: a
        /// partner re-hired as an employee has older snapshots under the old ID). See <see cref="ChooseTrend"/>.</summary>
        internal async Task<IReadOnlyList<EmployeeScoreSnapshot>> LoadTrendAsync(string primaryId, IReadOnlyList<string> allIds, CancellationToken ct = default)
        {
            var ids = allIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (ids.Count == 0) ids.Add(primaryId);
            var raw = new List<(string EmpId, EmployeeScoreSnapshot Snap)>();
            await using var cn = new SqlConnection(_cs);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var column = new SqlCommand(HasRuleVersionSql, cn) { CommandTimeout = 15 };
            var versioned = await column.ExecuteScalarAsync(ct).ConfigureAwait(false) is 1;

            var names = ids.Select((_, i) => "@Id" + i).ToList();
            var sql = $@"
SELECT SnapshotDate, ProductivityScore, ProductivityGrade, BillableRateScore, EfficiencyScore, ProjectHealthScore, FeePerHr, ProjectCount, EmployeeId,
       {(versioned ? "RuleVersion" : "CAST(NULL AS INT)")} AS RuleVersion
FROM dbo.EmployeeScoreSnapshots
WHERE EmployeeId IN ({string.Join(", ", names)})
ORDER BY SnapshotDate ASC;";

            await using var cmd = new SqlCommand(sql, cn) { CommandTimeout = 15 };
            for (var i = 0; i < ids.Count; i++)
                cmd.Parameters.Add(names[i], SqlDbType.NVarChar, 50).Value = ids[i];
            await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var snap = new EmployeeScoreSnapshot
                {
                    SnapshotDate = r.GetDateTime(0),
                    ProductivityScore = r.GetDouble(1),
                    ProductivityGrade = r.GetString(2),
                    BillableRateScore = r.GetDouble(3),
                    EfficiencyScore = r.GetDouble(4),
                    ProjectHealthScore = r.GetDouble(5),
                    FeePerHr = r.GetDouble(6),
                    ProjectCount = r.GetInt32(7),
                };
                var id = r.GetString(8);
                raw.Add((id, snap.WithRule(r.IsDBNull(9) ? null : r.GetInt32(9))));
            }
            return ChooseTrend(raw, primaryId);
        }

        /// <summary>
        /// The quarters to show from every row read for a person's IDs. FIRST only the rows of the current rule, THEN one row a
        /// date, the one under <paramref name="primaryId"/> (the current ID) where two IDs hold one. D35 (third review): the
        /// row for a date was chosen before the rule test, so a row of another rule under the current ID hid a row of this
        /// rule under an earlier ID.
        /// </summary>
        internal static IReadOnlyList<EmployeeScoreSnapshot> ChooseTrend(IEnumerable<(string EmpId, EmployeeScoreSnapshot Snap)> raw, string primaryId)
            => raw
                .Where(x => x.Snap.IsCurrentRule)
                .GroupBy(x => x.Snap.SnapshotDate.Date)
                .Select(g => g.OrderBy(x => x.EmpId.Equals(primaryId, StringComparison.OrdinalIgnoreCase) ? 0 : 1).First().Snap)
                .OrderBy(s => s.SnapshotDate)
                .ToList();
    }

    internal sealed class EmployeeScoreSnapshot
    {
        public DateTime SnapshotDate { get; init; }
        public double ProductivityScore { get; init; }
        public string ProductivityGrade { get; init; } = "";
        public double BillableRateScore { get; init; }
        public double EfficiencyScore { get; init; }
        public double ProjectHealthScore { get; init; }
        public double FeePerHr { get; init; }
        public int ProjectCount { get; init; }
        /// <summary>The number of the grading rule that made this row; null = saved before versions existed (or the column is
        /// not there yet). Only a row of EmployeePerformanceService.GradeRuleVersion is a quarter of today's rule.</summary>
        public int? RuleVersion { get; init; }
        public bool IsCurrentRule => RuleVersion == EmployeePerformanceService.GradeRuleVersion;

        internal EmployeeScoreSnapshot WithRule(int? rule) => new()
        {
            SnapshotDate = SnapshotDate, ProductivityScore = ProductivityScore, ProductivityGrade = ProductivityGrade,
            BillableRateScore = BillableRateScore, EfficiencyScore = EfficiencyScore, ProjectHealthScore = ProjectHealthScore,
            FeePerHr = FeePerHr, ProjectCount = ProjectCount, RuleVersion = rule,
        };
    }
}

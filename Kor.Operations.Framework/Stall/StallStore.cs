using System.Data;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Recall;

namespace Kor.Operations.Framework.Stall;

/// <summary>
/// G1's two database touches. The DIAGNOSIS read (brain login): a brain.Memory row of a diagnosis kind
/// (<see cref="StallGuard.DiagnosisKinds"/>), in any lane and any status, created after the FIRST of the two failures
/// (a diagnosis resets the count - <see cref="StallGuard"/>'s header), whose Name, Description or Body holds the target's
/// name as a WHOLE WORD (LIKE finds the candidates, <see cref="StallGuard.Contains"/> decides) - read only when a refusal
/// is pending, never on an ordinary call. The REFUSAL row (Board login): oversight.GuardRefusal, Guard 'kor-stall', Rule
/// 'G1 &lt;class&gt; &lt;name&gt;', Matched through SecretGuard - as kor enforce logs its own, so every refusal is counted
/// and can be judged.
/// </summary>
public static class StallStore
{
    public const string Guard = "kor-stall";

    /// <summary>"brain.Memory #id (kind)" of the newest diagnosis naming <paramref name="name"/> as a word, made after
    /// <paramref name="after"/>, or null.</summary>
    public static string? Diagnosis(BrainDb db, string name, DateTimeOffset after)
    {
        using var c = db.Command(
            "SELECT TOP (50) Id, Kind, Name, Description, Body FROM brain.Memory WHERE CreatedAtUtc > @after " +
            // the kinds come from StallGuard.DiagnosisKinds, one parameter each (review row 412: not a second copy)
            $"AND Kind IN ({string.Join(", ", StallGuard.DiagnosisKinds.Select((_, i) => $"@k{i}"))}) " +
            "AND (Name LIKE @p ESCAPE N'\\' OR Description LIKE @p ESCAPE N'\\' OR Body LIKE @p ESCAPE N'\\') ORDER BY Id DESC", 5);
        c.Parameters.Add("@after", SqlDbType.DateTimeOffset).Value = after;
        for (var i = 0; i < StallGuard.DiagnosisKinds.Length; i++)
            c.Parameters.Add($"@k{i}", SqlDbType.NVarChar, 10).Value = StallGuard.DiagnosisKinds[i];
        c.Parameters.Add("@p", SqlDbType.NVarChar, 400).Value = "%" + Like(name) + "%";
        using var r = c.ExecuteReader();
        var key = name.ToLowerInvariant();
        while (r.Read())
        {
            var text = string.Join("\n", Enumerable.Range(2, 3).Select(i => r.IsDBNull(i) ? "" : r.GetString(i))).ToLowerInvariant();
            if (StallGuard.Contains(text, key)) return $"brain.Memory #{r.GetInt32(0)} ({r.GetString(1)})";
        }
        return null;
    }

    /// <summary>HARD's live read (board row 2251), only when a call records a dead end: the module's CURRENT dead-end records
    /// (RetiredAtUtc NULL, Status not superseded - the filter BrainRecall.Build uses), Description + Body up to
    /// <see cref="BrainRecall.DecisionTextChars"/> as Build keeps a dead end's text. Now, not as of a moment: the replay
    /// reads them as of each call through BrainRecall.Build.</summary>
    public static IReadOnlyList<DeadEnd> DeadEnds(BrainDb db, string module)
    {
        using var c = db.Command(
            "SELECT Id, Lane, Name, Description, LEFT(Body, @chars) FROM brain.Memory WHERE Kind = N'dead-end' AND Lane = @m " +
            "AND RetiredAtUtc IS NULL AND Status <> N'superseded' ORDER BY Id", 5);
        c.Parameters.Add("@m", SqlDbType.NVarChar, 80).Value = module;
        c.Parameters.Add("@chars", SqlDbType.Int).Value = BrainRecall.DecisionTextChars;
        using var r = c.ExecuteReader();
        var list = new List<DeadEnd>();
        string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        while (r.Read())
        {
            var whole = $"{S(3)}\n{S(4)}";
            list.Add(new DeadEnd(r.GetInt32(0), S(1), S(2), whole[..Math.Min(whole.Length, BrainRecall.DecisionTextChars)]));
        }
        return list;
    }

    /// <summary>The dead ends of an index built as of a moment (<see cref="BrainRecall.Build"/>: retired and superseded already
    /// left out), for the replay - no second as-of reader.
    /// REPLAY vs LIVE differ on CROSS-LANE COPIES (B5 review): Build keeps one record per Name + Description across every lane
    /// (the newest id), so a dead end copied into another lane after it was written in this module is not in this module's
    /// replay ledger, while the live read above (per lane, every copy) has it: for one moment the replay's ledger is a subset of
    /// live's, so the replay can miss a HARD notice live would give. The text is the same: Description + LEFT(Body,
    /// BrainRecall.BodyChars 20,000) cut to DecisionTextChars 3,000 here, LEFT(Body, 3,000) cut to 3,000 live.</summary>
    public static IReadOnlyList<DeadEnd> DeadEnds(BrainRecall.Index ix, string module) =>
        ix.Docs.Where(d => !d.Board && d.Kind == "dead-end" && d.Where.Equals(module, StringComparison.OrdinalIgnoreCase))
               .Select(d => new DeadEnd(d.Id, d.Where, d.Name, d.Text)).ToList();

    /// <summary>A LIKE pattern's text with its wildcards escaped (\ is the escape).</summary>
    public static string Like(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    public static int LogRefusal(BrainDb board, StallDecision d, string? session, string? repo, string matched) =>
        LogGuardRefusal(board, Guard, BrainStore.Clip($"G1 {d.Second?.Class} {d.Target?.Name}", 200) ?? "G1", session, repo, matched);

    /// <summary>One oversight.GuardRefusal row for any kor guard (G1 here, G5 kor-context): Matched through SecretGuard.</summary>
    public static int LogGuardRefusal(BrainDb board, string guard, string rule, string? session, string? repo, string matched)
    {
        using var c = board.Command(
            "DECLARE @id TABLE (Id int); INSERT oversight.GuardRefusal (Guard, [Rule], [Session], Repo, Matched) OUTPUT INSERTED.Id INTO @id " +
            "VALUES (@g, @r, @s, @repo, @m); SELECT Id FROM @id;", 3);
        c.Parameters.Add("@g", SqlDbType.NVarChar, 60).Value = guard;
        c.Parameters.Add("@r", SqlDbType.NVarChar, 200).Value = BrainStore.Clip(rule, 200) ?? guard;
        c.Parameters.Add("@s", SqlDbType.NVarChar, 80).Value = (object?)BrainStore.Clip(session, 80) ?? DBNull.Value;
        c.Parameters.Add("@repo", SqlDbType.NVarChar, 80).Value = (object?)BrainStore.Clip(repo, 80) ?? DBNull.Value;
        c.Parameters.Add("@m", SqlDbType.NVarChar, 400).Value = SecretGuard.ForGuardLog(matched);
        return Convert.ToInt32(c.ExecuteScalar());
    }
}

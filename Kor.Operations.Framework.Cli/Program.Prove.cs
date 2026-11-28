using System.Text.Json;
using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    private static int ProofWiring(Options o, TextWriter output)
    {
        try
        {
            var wired = HookReplay.Wired(File.ReadAllText(o.Get("--settings") ?? ""), o.Get("--setting") ?? "");
            if (CloseProof.Hash(System.Text.Encoding.UTF8.GetBytes(wired.Command)) != o.Get("--command-sha"))
                throw new Records.RecordRefusedException("wiring command changed or missing");
            output.WriteLine("wiring pass"); return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { output.WriteLine("wiring fail: " + e.Message); return 1; }
    }

    private static int Prove(Options o, TextWriter output, BrainDb? db, BrainDb? board)
    {
        if (o.Positional.ElementAtOrDefault(1) == "replay-lessons")
            return ReplayProofLessons(o, output, board);
        var row = o.Int("--row") ?? throw new ArgumentException("prove needs --row N");
        var session = o.Get("--session");
        if (o.Positional.ElementAtOrDefault(1) == "approve")
        {
            if (o.Get("--dry-run") is not null) throw new ArgumentException("approve does not accept --dry-run; no approval recorded");
            // This credential belongs to Ian's separate approval identity, never the normal board/brain login.
            using var approvalDb = db is null ? BrainDb.Open(KorStandardsConnection.Login.ProofApproval) : null;
            var id = ProofStore.Approve(db ?? approvalDb!, row, o.Get("--action") ?? "", o.Get("--approval") ?? "", Who(session), session,
                o.Get("--to-kind"), o.Get("--to-mechanism"));
            approvalDb?.Commit();
            output.WriteLine($"approval event {id}");
            return 0;
        }
        var subject = board is not null ? ProofStore.RowSubject(board, row)
            : BrainDb.Read(KorStandardsConnection.Login.Board, b => ProofStore.RowSubject(b, row));
        var receipt = o.Get("--setting") is { } setting
            ? CloseProof.RunHook(row, subject, o.Get("--settings") ?? Path.Combine(Environment.CurrentDirectory, ".claude", "settings.json"),
                setting, o.Get("--guard") ?? "", File.ReadAllText(o.Get("--fixture") ?? throw new ArgumentException("hook replay needs --fixture")),
                o.All("--bad"), o.All("--good"), o.Get("--wiring"), TimeSpan.FromSeconds(o.Int("--timeout") ?? 120))
            : CloseProof.Run(row, subject, o.Get("--entry") ?? "", o.Get("--settings") ?? Path.Combine(Environment.CurrentDirectory, ".claude", "settings.json"),
            o.Get("--replay") ?? "role", o.All("--bad"), o.All("--good"), o.Get("--wiring"), TimeSpan.FromSeconds(o.Int("--timeout") ?? 120));
        var json = JsonSerializer.Serialize(receipt, CloseProof.Json);
        if (receipt.Schema == "kor-proof/v2")
        {
            if (board is not null) ProofStore.RequireMechanism(board, receipt.Row, receipt.Mechanism);
            else BrainDb.Read(KorStandardsConnection.Login.Board, b => { ProofStore.RequireMechanism(b, receipt.Row, receipt.Mechanism); return 0; });
        }
        if (o.Get("--dry-run") is not null)
        {
            output.WriteLine(json);
            output.WriteLine("NOT RECORDED (dry run; cannot close a row)");
            return 0;
        }
        // A separate login is essential: a session already knows the ordinary SQL credentials.
        using var proofDb = db is null ? BrainDb.Open(KorStandardsConnection.Login.Proof) : null;
        var eventId = ProofStore.Insert(db ?? proofDb!, receipt, Who(session), session);
        proofDb?.Commit();
        output.WriteLine(json);
        output.WriteLine($"proof:{eventId} row {row}");
        return 0;
    }

    // Read-only audit through the very predicate used by kor record. Existing lessons are never rewritten.
    private static int ReplayProofLessons(Options o, TextWriter output, BrainDb? board)
    {
        var since = DateTimeOffset.Parse(o.Get("--since") ?? "2026-11-20T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        void Replay(BrainDb b)
        {
            var lessons = new List<(int Id, string Body, bool Live, DateTimeOffset At)>();
            using (var c = b.Command("SELECT Id,Body,CASE WHEN RetiredAtUtc IS NULL AND Status IN(N'current',N'stale') THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END,CreatedAtUtc FROM brain.Memory WHERE Kind=N'lesson' ORDER BY Id"))
            using (var r = c.ExecuteReader())
                while (r.Read()) lessons.Add((r.GetInt32(0), r.GetString(1), r.GetBoolean(2), r.GetDateTimeOffset(3)));
            var pass = 0; var recent = 0; var recentPass = 0;
            foreach (var lesson in lessons.Where(l => l.Live || l.At >= since))
            {
                var match = System.Text.RegularExpressions.Regex.Matches(lesson.Body, @"(?m)^CHECK:\s*([^\r\n]+)");
                var citation = match.Count == 0 ? "" : match[^1].Groups[1].Value.Trim();
                var allowed = false;
                string result;
                try { result = ProofStore.Lesson(b, citation); allowed = true; }
                catch (Records.RecordRefusedException e) { result = e.Message; }
                if (lesson.Live && allowed) pass++;
                if (lesson.At < since) continue;
                recent++; if (allowed) recentPass++;
                output.WriteLine($"{lesson.Id}\t{(allowed ? "ALLOW" : "REFUSE")}\t{citation}\t{result}");
            }
            output.WriteLine($"lesson replay: {recent - recentPass} refused / {recent} since {since:O}; live passing {pass} / {lessons.Count(l => l.Live)}; no writes");
        }
        if (board is not null) Replay(board);
        else BrainDb.Read(KorStandardsConnection.Login.Board, b => { Replay(b); return 0; });
        return 0;
    }
}

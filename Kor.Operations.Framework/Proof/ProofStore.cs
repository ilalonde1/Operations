using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Proof;

/// <summary>Protected gate receipts use the existing Event store; migration 192 enforces every close route.</summary>
public static class ProofStore
{
    public static string RowSubject(BrainDb db, int row)
    {
        using var c = db.Command("SELECT Owner,What,DoneWhen FROM oversight.Commitment WHERE Id=@row");
        c.Parameters.AddWithValue("@row", row);
        using var r = c.ExecuteReader();
        if (!r.Read()) throw new RecordRefusedException($"no board row {row}");
        if (r.IsDBNull(2)) throw new RecordRefusedException($"row:{row} has no DoneWhen; define its finish line before proving it");
        return CloseProof.Subject(r.GetString(0), r.GetString(1), r.GetString(2));
    }

    public static int Insert(BrainDb db, CloseProof.Receipt receipt, string actor, string? session)
    {
        RequireMechanism(db, receipt.Row, receipt.Mechanism);
        if (receipt.Schema != "kor-proof/v2" || receipt.FileHashes is null)
            throw new RecordRefusedException("legacy replay is diagnostic only; a close needs a generic hook receipt");
        HookReplay.VerifyFiles(JsonSerializer.Serialize(receipt.FileHashes));
        if (RowSubject(db, receipt.Row) != receipt.Subject) throw new RecordRefusedException("row changed during proof; rerun");
        return BrainStore.Insert(new BrainEvent("Framework", "gate", null, null, $"proof:{receipt.Row}", "proof-pass",
            JsonSerializer.Serialize(receipt, CloseProof.Json), actor, session), db);
    }

    public static void RequireMechanism(BrainDb db, int row, string mechanism)
    {
        RequireSchema(db);
        using var c = db.Command("SELECT RowKind,Mechanism FROM oversight.Commitment WHERE Id=@id");
        c.Parameters.AddWithValue("@id", row);
        using var r = c.ExecuteReader();
        if (!r.Read() || r.GetString(0) != "check" || r.IsDBNull(1) || r.GetString(1) != mechanism)
            throw new RecordRefusedException($"row:{row} does not name this command, settings entry and guard; unrelated proof refused");
    }

    public static string Lesson(BrainDb db, string check)
    {
        var rowMatch = System.Text.RegularExpressions.Regex.Match(check, @"^(?:board\s+)?row\s*[:#]?\s*(\d+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (rowMatch.Success)
        {
            if (!int.TryParse(rowMatch.Groups[1].Value, out var row) || row < 1)
                throw new RecordRefusedException("row citation needs a positive 32-bit row id");
            using (var state = db.Command("SELECT State FROM oversight.Commitment WHERE Id=@id"))
            {
                state.Parameters.AddWithValue("@id", row);
                if (state.ExecuteScalar() as string != "done") throw new RecordRefusedException($"row:{row} is not closed with a passing proof");
            }
            RequireSchema(db);
            using var c = db.Command("SELECT ProofEventId FROM oversight.Commitment WHERE Id=@id AND State=N'done' AND RowKind=N'check' AND brain.fn_CloseProofOk(ProofEventId,Id)=1");
            c.Parameters.AddWithValue("@id", row);
            if (c.ExecuteScalar() is not int ev) throw new RecordRefusedException($"row:{row} is not closed with a passing proof");
            return $"proof:{ev}"; // canonical citation: the receipt itself carries the bound row
        }
        if (!check.StartsWith("proof:", StringComparison.OrdinalIgnoreCase) || !int.TryParse(check[6..], out var id) || id < 1)
            throw new RecordRefusedException("a lesson needs --check proof:<event id> or row:<closed row with proof>; an open row, check id or bare file is not proof");
        RequireSchema(db);
        using var proof = db.Command("SELECT COUNT(*) FROM brain.Event WHERE Id=@id AND brain.fn_CloseProofOk(Id,TRY_CONVERT(int,JSON_VALUE(Detail,'$.row')))=1");
        proof.Parameters.AddWithValue("@id", id);
        if (Convert.ToInt32(proof.ExecuteScalar()) != 1) throw new RecordRefusedException($"proof:{id} is not a passing proof for its current row");
        return $"proof:{id}";
    }

    private static void RequireSchema(BrainDb db)
    {
        using var c = db.Command("SELECT CASE WHEN COL_LENGTH('oversight.Commitment','ProofEventId') IS NOT NULL THEN 1 ELSE 0 END");
        if (Convert.ToInt32(c.ExecuteScalar()) != 1) throw new RecordRefusedException("proof-to-close migration is not installed; no proof can be accepted");
    }

    public static int Approve(BrainDb db, int row, string action, string moment, string actor, string? session,
        string? toKind = null, string? toMechanism = null)
    {
        var prefix = action switch { "drop" => "IAN-APPROVED-DROP", "scope" => "IAN-APPROVED-PROOF-EXEMPT", _ => throw new RecordRefusedException("approval action is drop or scope") };
        var (path, line) = CloseProof.ParseMoment(moment);
        var bytes = File.ReadAllBytes(path);
        var lines = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\ufeff').Split('\n');
        if (line > lines.Length) throw new RecordRefusedException("approval line not found");
        using var doc = JsonDocument.Parse(lines[line - 1]);
        var r = doc.RootElement;
        if (!r.TryGetProperty("type", out var type) || type.GetString() != "user" || !r.TryGetProperty("message", out var message))
            throw new RecordRefusedException("approval must be Ian's typed user message, not tool/file/assistant text");
        if (r.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True ||
            r.TryGetProperty("agentId", out var agent) && !string.IsNullOrWhiteSpace(agent.GetString()) ||
            message.TryGetProperty("role", out var role) && role.GetString() != "user")
            throw new RecordRefusedException("approval must be a main-thread user message");
        var content = message.GetProperty("content");
        if (content.ValueKind == JsonValueKind.Array && content.EnumerateArray().Any(x => !x.TryGetProperty("type", out var t) || t.GetString() != "text"))
            throw new RecordRefusedException("tool results cannot carry approval");
        var text = content.ValueKind == JsonValueKind.String ? content.GetString() : content.ValueKind == JsonValueKind.Array
            ? string.Join("\n", content.EnumerateArray().Where(x => x.TryGetProperty("type", out var t) && t.GetString() == "text").Select(x => x.GetProperty("text").GetString())) : null;
        var token = $"{prefix} {row}";
        if (text?.Trim() != token) throw new RecordRefusedException($"approval message must be exactly {token}");
        string? fromMechanism = null;
        if (action == "scope")
        {
            RequireSchema(db);
            if (toKind is not ("work" or "check") || toKind == "check" && string.IsNullOrWhiteSpace(toMechanism))
                throw new RecordRefusedException("scope approval needs --to-kind work|check and the exact --to-mechanism for check");
            using var current = db.Command("SELECT Mechanism FROM oversight.Commitment WHERE Id=@id");
            current.Parameters.AddWithValue("@id", row);
            fromMechanism = current.ExecuteScalar() as string;
        }
        var detail = JsonSerializer.Serialize(new { schema = "kor-proof-approval/v1", row, subject = RowSubject(db, row), action, token,
            fromMechanism, toKind, toMechanism,
            transcript = path, line, sha256 = CloseProof.Hash(bytes) });
        return BrainStore.Insert(new BrainEvent("Framework", "gate", null, null, $"proof:{row}", "proof-" + action + "-approved", detail, actor, session), db);
    }
}

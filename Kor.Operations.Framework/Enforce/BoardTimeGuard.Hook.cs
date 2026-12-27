using System.Globalization;
using System.Text.Json;
using Kor.Operations.Framework.PlanReview;

namespace Kor.Operations.Framework.Enforce;

/// <summary>The hook's dispatch (the Python's hook()) and the audit (its --audit, now <c>kor board-time audit</c>).</summary>
public static partial class BoardTimeGuard
{
    /// <summary>A refusal: the deny reason, and what is logged as Matched (the command, the message, or the handover file and
    /// the text it adds).</summary>
    public sealed record Refusal(string Reason, string Matched)
    {
        /// <summary>oversight.GuardRefusal.Rule: the reason's first line, up to 200 characters (the Python's guard_log call).</summary>
        public string Rule => Py.Head(Reason.Split('\n')[0], 200);
    }

    /// <summary>What a decision reads besides the call: the clock (local, naive), the payload's cwd, transcript and agent_id,
    /// <paramref name="Until"/> (replay: transcript lines after it are not read), the board reader for W7 (null = the live board;
    /// <see cref="NoBoard"/> switches W7 off, as the Python's replay did), the oq.py -i reader (null = <see cref="OqSqlTexts"/>)
    /// and where a fault in deciding is logged.</summary>
    public sealed record Context(DateTime Now, string? Cwd = null, string? TranscriptPath = null, string? AgentId = null, string? Until = null,
                                 BoardReader? Board = null, Func<string, string?, List<string>>? Oq = null, Action<Exception>? Log = null,
                                 Kor.Operations.Framework.Board.BoardClose.IResolver? Close = null, Action<string>? Warn = null);

    /// <summary>A board reader that answers nothing: W7 then never finds a control row (replay only).</summary>
    public static readonly BoardReader NoBoard = _ => Array.Empty<IReadOnlyDictionary<string, object?>>();

    /// <summary>The tools this guard reads.</summary>
    public static bool Judges(string? tool) => tool is "SendMessage" or "Bash" or "PowerShell" or "Write" or "Edit" or "MultiEdit";

    /// <summary>The refusal for one tool call, or null. Every part fails OPEN on a fault (logged), as the Python's hook did,
    /// except the --evidence-file read (refused), W7's board read (refused) and D9 rule 3's pointer lookups (refused as "could
    /// not check"; <see cref="Kor.Operations.Framework.Board.BoardClose"/>, its own file, logged as board_time beside W7).</summary>
    public static Refusal? Decide(string tool, JsonElement toolInput, Context ctx)
    {
        void Log(Exception e) => ctx.Log?.Invoke(e);
        string? reason = null;
        switch (tool)
        {
            case "SendMessage":
            {
                string? message;
                try
                {
                    message = JsonString(toolInput, "message") ?? "";
                    reason = JudgeMessage(message, ctx.Now, ctx.TranscriptPath, ctx.AgentId, ctx.Until);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Log(e); return null; }
                return reason is null ? null : new Refusal(reason, message);
            }
            case "Bash" or "PowerShell":
            {
                string command;
                try { command = JsonString(toolInput, "command") ?? ""; }
                catch (FormatException) { return null; }
                try { reason = JudgeCommand(command, ctx.Now, ctx.Cwd, ctx.Oq); }
                catch (Exception e) when (e is not OutOfMemoryException) { Log(e); }
                if (reason is null)
                {
                    try { reason = JudgeCommit(command, ctx.Now, ctx.Cwd, tool); }
                    catch (Exception e) when (e is not OutOfMemoryException) { if (e is not ShellParseError) Log(e); }   // unparsed shell text fails open
                }
                if (reason is null)
                {
                    try { reason = JudgeHandover(HandoverCommandText(command, tool), ctx.Now, "command"); }
                    catch (Exception e) when (e is not OutOfMemoryException) { if (e is not ShellParseError) Log(e); }   // row 9673: fails open too
                }
                if (reason is null)
                {
                    try { reason = JudgeClose(command, ctx.Board ?? ReadBoard, ctx.Cwd); }   // W7: refuses by itself on a board it cannot read
                    catch (Exception e) when (e is not OutOfMemoryException) { Log(e); }
                }
                // D9 rule 3 (Board/BoardClose.cs): a close to done names a pointer that resolves, and only pointers that exist. Off
                // with W7 under NoBoard (the replay); a fault in deciding is logged and allows, a lookup that fails refuses itself.
                if (reason is null && !ReferenceEquals(ctx.Board, NoBoard))
                {
                    try { reason = Kor.Operations.Framework.Board.BoardClose.JudgeCommand(command, ctx.Close ?? new Kor.Operations.Framework.Board.BoardCloseResolver(), ctx.Cwd, ctx.Oq, ctx.Warn); }
                    catch (Exception e) when (e is not OutOfMemoryException) { Log(e); }
                }
                return reason is null ? null : new Refusal(reason, command);
            }
            case "Write" or "Edit" or "MultiEdit":
            {
                string added;
                try
                {
                    added = HandoverEditText(tool, toolInput);
                    reason = JudgeHandover(added, ctx.Now, tool);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Log(e); return null; }
                // review 4959: the log names the handover file and the text that was refused
                return reason is null ? null : new Refusal(reason, (JsonString(toolInput, "file_path") ?? "") + "\n" + added);
            }
            default:
                return null;
        }
    }

    // ---- the audit ------------------------------------------------------------------------------------------------------------

    /// <summary>One closed row for the audit: its id, Evidence and close (naive local).</summary>
    public sealed record ClosedRow(int Id, string? Evidence, DateTime? ClosedLocal);

    /// <summary>The rows whose Evidence holds a DATED time after their close (bare times skipped: in old evidence a bare 21:40
    /// may be any day), and how many were judged (those with a close).</summary>
    public static (List<(int Id, DateTime Closed, List<Found> Late)> Bad, int Judged) AuditRows(IEnumerable<ClosedRow> rows)
    {
        var bad = new List<(int, DateTime, List<Found>)>();
        var judged = 0;
        foreach (var r in rows)
        {
            if (r.ClosedLocal is not { } closed) continue;
            judged++;
            var late = LaterThan(r.Evidence ?? "", closed, bare: false);
            if (late.Count > 0) bad.Add((r.Id, closed, late));
        }
        return (bad, judged);
    }

    /// <summary>A datetimeoffset as the Python read it: local wall time, microseconds kept.</summary>
    public static DateTime LocalOf(DateTimeOffset at)
    {
        var local = at.ToLocalTime().DateTime;
        return DateTime.SpecifyKind(new DateTime(local.Ticks - local.Ticks % 10), DateTimeKind.Unspecified);
    }

    /// <summary><c>kor board-time audit [--owner NAME]</c>: every done or dropped row with a ClosedAtUtc, the DATED times in its
    /// Evidence judged against its close in local time. Prints each offending row and "N of M closed rows carry a dated time
    /// after their close". Exit 1 when N &gt; 0. Read-only (a rolled-back unit of work as the Board login).</summary>
    public static int Audit(string? owner, TextWriter output, BoardReader? board = null)
    {
        var where = "State IN (N'done', N'dropped') AND ClosedAtUtc IS NOT NULL";
        if (owner is not null) where += " AND Owner = N'" + owner.Replace("'", "''") + "'";
        var rows = (board ?? (s => ReadBoard(s, 120)))($"SELECT Id, Owner, Evidence, ClosedAtUtc FROM oversight.Commitment WHERE {where} ORDER BY Id");
        var closed = rows.Select(r => new ClosedRow(Convert.ToInt32(r["Id"], CultureInfo.InvariantCulture), Text(r, "Evidence"),
            r.TryGetValue("ClosedAtUtc", out var c) ? c switch
            {
                DateTimeOffset o => LocalOf(o),
                DateTime d => d,
                _ => null,
            } : null));
        var (bad, judged) = AuditRows(closed);
        static string F(DateTime d) => d.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        foreach (var (id, at, late) in bad)
            output.WriteLine($"row {id}: closed {F(at)}; evidence carries " + string.Join("; ", late.Select(l => $"'{l.Token}' = {F(l.At)}")));
        output.WriteLine($"{bad.Count} of {judged} closed rows carry a dated time after their close");
        return bad.Count > 0 ? 1 : 0;
    }
}

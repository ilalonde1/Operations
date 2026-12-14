using System.Text.Json;
using Kor.Operations.Framework.Plan;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// <c>kor plan-review replay &lt;transcript.jsonl ...|list.txt&gt; [--role R] [--full]</c>: plan_review_guard.py's replay(),
/// same table and same summary lines. Each Agent/SendMessage tool_use id once (a transcript logs a call twice under one
/// id), the rule before 3 Dec (old) beside today's (new), the cost, run-lines, Rule A/B/C columns and row 9648's
/// boundaries. Reads only: no reviewer, no ledger, no stored verdict; the sender's role is --role, else one role read per
/// transcript by its file name. Rule B is judged against the transcript's own job ledger, which records every brief (also
/// one the hook would refuse), so 'rule B refuses' can be higher than live.
/// </summary>
public static class ReviewReplay
{
    public static List<string> Files(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1 && paths[0].EndsWith(".txt", StringComparison.Ordinal))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(paths[0]))!;
            return Py.ReadText(paths[0]).Split('\n').Select(l => Py.Strip(l)).Where(l => l.Length > 0)
                .Select(p => Path.IsPathRooted(p) && Oq.PyIsAbs(p) || File.Exists(p) ? p : Path.Combine(dir, p)).ToList();
        }
        return paths.ToList();
    }

    /// <summary>Every tool_use content block of an assistant line, in file order: (the line's JSON root, the block).</summary>
    public static IEnumerable<(JsonElement Line, JsonElement Use)> ToolUses(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs, new System.Text.UTF8Encoding(false, false));
        for (string? line; (line = rd.ReadLine()) is not null;)
        {
            if (!line.Contains("\"tool_use\"", StringComparison.Ordinal)) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); } catch (JsonException) { continue; }
            var root = doc.RootElement.Clone();
            doc.Dispose();
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object
                || !m.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
            foreach (var c in content.EnumerateArray())
                if (c.ValueKind == JsonValueKind.Object && c.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "tool_use")
                    yield return (root, c);
        }
    }

    private static string Str(JsonElement o, string n) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(n, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Null or JsonValueKind.False => "", _ => v.ToString() } : "";

    private sealed record Row(int N, string Tool, string To, int Chars, string Old, string New, string Trigger, string Opening, string Cost,
                              string Run, string RuleA, string RuleB, string RuleC, string Transcript, string Bounds);

    public static int Replay(IReadOnlyList<string> paths, string? role, bool full, TextWriter output, Func<string, string?> roleShow)
    {
        var files = Files(paths);
        var rows = new List<Row>();
        foreach (var p in files)
        {
            var leaf = Path.GetFileName(p);
            var stem = leaf.Contains('.') ? leaf[..leaf.LastIndexOf('.')] : leaf;
            var sender = role ?? roleShow(stem);
            output.WriteLine($"{leaf}: sender role {sender ?? "unread (peers judged as not a coordinator)"}");
            var seen = new HashSet<string?>();
            var jobsSeen = new Dictionary<string, ReviewRules.JobEntry?>(StringComparer.Ordinal);
            foreach (var (o, c) in ToolUses(p))
            {
                var name = Str(c, "name");
                if (name is not ("Agent" or "SendMessage")) continue;
                var id = c.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.String ? iv.GetString() : null;
                if (!seen.Add(id)) continue;
                var inp = c.TryGetProperty("input", out var ie) && ie.ValueKind == JsonValueKind.Object ? ie : default;
                string cost = "-", run = "-", ruleA = "-", ruleB = "-", ruleC = "-", bounds = "-";
                string text, to;
                string? old, @new;
                if (name == "Agent")
                {
                    var kind = Str(inp, "subagent_type");
                    text = Str(inp, "prompt"); to = "agent:" + kind;
                    old = @new = OrderText.ReadOnlyBrief(kind) ? null : "review";
                    if (@new is not null)
                    {
                        cost = ReviewRules.HasCostLine(text) ? "-" : "NO-COST";
                        var bm = ReviewRules.BoundariesMissing(text);
                        bounds = bm.Count > 0 ? "no " + string.Join("/", bm) : "-";
                        run = ReviewRules.ProductRunMissing(text) ?? "-";
                        var chain = ReviewRules.ChainRunMissing(text);
                        ruleA = chain is { } ch ? $"A {ch.Job} '{ch.Phrase}'" : "-";
                        var jobs = ReviewRules.JobNumbers(text);
                        var fresh = ReviewRules.FreshHelperMissing(text, jobsSeen);
                        ruleB = fresh is { } f ? $"B {f.Job} after #{f.Entry.Sha}" : "-";
                        foreach (var job in jobs)
                            if (!jobsSeen.ContainsKey(job)) jobsSeen[job] = new ReviewRules.JobEntry(null, (rows.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                        var whole = WholeCheck.Missing(text);
                        ruleC = whole is { } w ? $"C {w.Job} '{w.Phrase}': {w.Missing}" : "-";
                    }
                }
                else
                {
                    text = Str(inp, "message"); to = Str(inp, "to");
                    old = ReviewRules.SendDecision(text, to, sender, trim: false)?.Kind;
                    @new = ReviewRules.SendDecision(text, to, sender, trim: true)?.Kind;
                    run = (@new is "run-lines" or "review") && ReviewRules.ProductRunMissing(text) is { } r ? r : "-";
                    var whole = OrderText.OrderTarget(text, to, () => sender) is not null && Py.Len(Py.Collapse(text)) > ReviewRules.OrderChars
                        ? WholeCheck.Missing(text) : null;
                    ruleC = whole is { } w ? $"C {w.Job} '{w.Phrase}': {w.Missing}" : "-";
                }
                var trigger = name == "SendMessage" ? OrderText.StartsWork(text) ?? "-" : "-";
                rows.Add(new Row(rows.Count + 1, name, to, Py.Len(Py.Collapse(text)), old ?? "passes", @new ?? "passes", Py.Head(trigger, 30),
                    Py.Head(Py.Collapse(text), 60), cost, Py.Head(run, 30), Py.Head(ruleA, 50), ruleB, Py.Head(ruleC, 160), Py.Head(leaf, 8), bounds));
                if (full)
                    output.WriteLine($"===== {rows.Count} {name} {(o.TryGetProperty("timestamp", out var ts) ? ts.ToString() : "None")} {id ?? "None"} " +
                                     $"'{(Str(inp, "description") is { Length: > 0 } d ? d : to)}'\n{text}\n");
            }
        }
        output.WriteLine("n | tool | to | chars | old | new | trigger | opening | cost | run-lines | rule A | rule B | rule C | transcript | row 9648 boundaries");
        foreach (var r in rows)
            output.WriteLine(string.Join(" | ", r.N, r.Tool, r.To, r.Chars, r.Old, r.New, r.Trigger, r.Opening, r.Cost, r.Run, r.RuleA, r.RuleB, r.RuleC, r.Transcript, r.Bounds));
        var y = rows.Count;
        var oldN = rows.Count(r => r.Old == "review");
        var newN = rows.Count(r => r.New == "review");
        var flipped = rows.Count(r => r.Old == "review" && r.New != "review");
        var added = rows.Count(r => r.Old != "review" && r.New == "review");
        output.WriteLine($"replay: {files.Count} transcript(s), {y} SendMessage/Agent call(s); review owed: old {oldN} of {y}, new {newN} " +
                         $"of {y}; {flipped} of {y} no longer reviewed, {added} of {y} newly reviewed");
        var briefs = rows.Where(r => r.Tool == "Agent" && r.New == "review").ToList();
        var b = briefs.Count;
        output.WriteLine($"row 9679: {b} non-read-only brief(s); no cost line {briefs.Count(r => r.Cost != "-")} of {b}; run lines owed " +
                         $"{rows.Count(r => r.Run != "-")} of {y} calls; rule A refuses {briefs.Count(r => r.RuleA != "-")} of {b}; " +
                         $"rule B refuses {briefs.Count(r => r.RuleB != "-")} of {b}; rule C refuses {briefs.Count(r => r.RuleC != "-")} " +
                         $"of {b}, and {rows.Count(r => r.RuleC != "-" && r.Tool == "SendMessage")} long SendMessage order(s)");
        output.WriteLine($"row 9648: boundaries missing in {briefs.Count(r => r.Bounds != "-")} of {b} non-read-only brief(s); " +
                         string.Join(", ", new[] { "time", "scope", "progress" }.Select(k => $"{k} {briefs.Count(r => r.Bounds.Contains(k, StringComparison.Ordinal))}")));
        return 0;
    }
}

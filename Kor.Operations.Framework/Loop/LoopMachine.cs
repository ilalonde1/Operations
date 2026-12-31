using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kor.Operations.Framework.Loop;

/// <summary>What the score's command printed: "SCORE X of Y". Never typed in by hand (<see cref="LoopScore"/>).</summary>
public sealed record Score(int Right, int Of)
{
    public override string ToString() => $"{Right} of {Of}";
}

/// <summary>What one step of a loop says: brain.Event's Detail as JSON, only the fields the step uses.</summary>
public sealed record LoopStep
{
    public string? Kind { get; init; }
    public string? Command { get; init; }
    public string? ScoreFile { get; init; }
    public string? ScoreHash { get; init; }
    /// <summary>Why the score's file is not the one it was.</summary>
    public string? ScoreWhy { get; init; }
    public Score? Score { get; init; }
    /// <summary>Names (jobs, or Codex's cases) the score's output should have carried and did not.</summary>
    public string[]? Missing { get; init; }
    public string? Dir { get; init; }
    public string[]? Jobs { get; init; }
    public string? Pass { get; init; }
    public string? SetAside { get; init; }
    public string? Changed { get; init; }
    public string? Answer { get; init; }
    public string? Says { get; init; }
    public string[]? Cases { get; init; }
    public string? TestName { get; init; }
    /// <summary>What is still in doubt, each "what | where its reader sees it marked"; empty = said to be none; null = not said.</summary>
    public string[]? Doubts { get; init; }
    public string? Because { get; init; }
    public string? Role { get; init; }
    public string? Commit { get; init; }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static LoopStep Parse(string? json) => JsonSerializer.Deserialize<LoopStep>(json ?? "", Json) ?? throw new JsonException("empty step");
}

/// <summary>One step as it happened. <see cref="Verb"/> is brain.Event's Outcome.</summary>
public sealed record LoopEvent(DateTimeOffset At, string Verb, LoopStep Step);

/// <summary>Where a loop stands, worked out from its events alone (<see cref="LoopMachine.Read"/>). Nothing here is stored.</summary>
public sealed record LoopState(string Id, string Module)
{
    /// <summary>The opening step; its command, folder, jobs and pass mark never change.</summary>
    public LoopStep Opened { get; init; } = new();
    public string? ScoreHash { get; init; }
    /// <summary>The score of the code as it is kept.</summary>
    public Score Score { get; init; } = new(0, 0);
    public DateTimeOffset OpenedAt { get; init; }
    public bool Attacked { get; init; }
    /// <summary>Codex's cases the score has not printed yet.</summary>
    public string[] Owed { get; init; } = Array.Empty<string>();
    public int Tries { get; init; }
    public int Kept { get; init; }
    /// <summary>GO or HOLD, Codex's last answer: advice. Its cases join the score; it never holds a loop back from going in.</summary>
    public string? Codex { get; init; }
    public int Holds { get; init; }
    public string? EveryPlaceTest { get; init; }
    public int WholeRuns { get; init; }
    /// <summary>The hash of the job set aside now, and of each one opened: none is opened twice.</summary>
    public string? SetAside { get; init; }
    public string[] JobsOpened { get; init; } = Array.Empty<string>();
    /// <summary>What the job set aside scored, null while it is unopened; <see cref="ProofStale"/> = a try was kept after it.</summary>
    public Score? Proof { get; init; }
    public bool ProofStale { get; init; }
    public bool RuledIn { get; init; }
    /// <summary>"in" or "rule-stop" once the loop is over.</summary>
    public string? Closed { get; init; }

    public string Pass => Opened.Pass ?? "";
    public bool PassMet => LoopMachine.Meets(Score, Pass);
}

/// <summary>
/// THE LOOP, one pure state machine over a loop's events: <see cref="Refuses"/> says why a step may not be taken now, <see cref="After"/>
/// gives the state it leads to, <see cref="Next"/> says what comes next. The verbs, the start page's block and the tests' replays all go
/// through it. It names no app: a loop is a kind of mistake, a score over jobs, and tries, whatever the app reads or writes.
///
/// WHAT IT REFUSES, each because it would have stopped a real waste or fault in one of two loops of 29 Dec 2026 (LoopReplayTests names
/// it), besides the parts of open and in: a try before Codex attacked the score; a try with a case of Codex's not in the score; keeping
/// a lower score; a try after a second HOLD with no test over every place; a second round of whole runs with no reason; opening the
/// job set aside before the pass mark or twice, or standing on its result after a later try was kept; everything but a ruling at the clock's limit.
/// Codex's word is advice: a HOLD does not refuse in.
///
/// DOES NOT SEE: whether the kind is really one kind; whether the cases named are all of Codex's; whether a case the score prints is
/// truly tested; cases that leave the score, or a changed score made easier (its reason is kept, not judged); tries with no gain; whether
/// every doubt was said, or is marked where it is said to be; work done with no verb called.
/// SAME-CLASS FAULT IT WOULD MISS: a kept try that mends two cases and breaks one scores higher and passes.
/// </summary>
public static class LoopMachine
{
    /// <summary>From open: preparation counts too.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromHours(1);
    public const string LimitSaid = "1 hour from now, preparation included; start with the cases you have; if it doesn't fit, make it smaller";
    public const string Open = "open", Attack = "attack", Kept = "kept", Undone = "undone", Codex = "codex", Places = "places", Whole = "whole",
        Prove = "prove", SetAside = "set-aside", RuleIn = "rule-in", RuleStop = "rule-stop", In = "in";

    /// <summary>"95%" or "34 of 34" as a share, or null when it is neither.</summary>
    private static (decimal Right, decimal Of)? Mark(string? pass)
    {
        var p = (pass ?? "").Trim();
        static bool N(string s, out decimal n) => decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n);
        if (p.EndsWith('%') && N(p[..^1].Trim(), out var percent)) return percent is > 0 and <= 100 ? (percent, 100) : null;
        var parts = p.Split(" of ");
        return parts.Length == 2 && N(parts[0], out var right) && N(parts[1], out var of) && right > 0 && right <= of ? (right, of) : null;
    }

    public static bool Meets(Score s, string pass) => Mark(pass) is { } m && s.Of > 0 && s.Right * m.Of >= m.Right * s.Of;

    /// <summary>How many must be right, of the cases the score has now.</summary>
    public static int Needs(int of, string pass) => Mark(pass) is { } m ? (int)Math.Ceiling(m.Right * of / m.Of) : of;

    /// <summary>Why this step may not be taken now, in plain words with the way on; null = it may. A step whose score has not been run
    /// yet is judged without it, so nothing slow runs for a step that is refused anyway; it is judged again with it.</summary>
    public static string? Refuses(LoopState? s, string verb, LoopStep step, DateTimeOffset now)
    {
        if (verb == Open) return s is not null ? $"loop {s.Id} is there already; give the new one its own --id" : RefusesOpen(step);
        if (s is null) return "there is no such loop; kor loop show lists the open ones, kor loop open starts one";
        if (s.Closed is not null) return $"loop {s.Id} is over ({(s.Closed == In ? "it went in" : "the lead stopped it")}); another kind of mistake is a loop of its own";
        if (verb is RuleIn or RuleStop)
            return step.Role != "coordinator" ? $"only the Framework lead rules; this session's role is {step.Role ?? "not recorded"}" : None(step.Because) ? "a ruling says why: --because \"...\"" : null;
        if (PastLimit(s, now))
            return $"no time is left: the clock ran out at {Clock(s.OpenedAt + Limit)}, {Span(Limit)} after the loop was opened. The Framework lead rules first: kor loop rule --id {s.Id} --in|--stop --because \"...\"";
        return verb switch
        {
            Kept or Undone => !s.Attacked ? $"Codex attacks the score before the first try: kor loop attack --id {s.Id} --answer FILE"
                : s.Holds >= 2 && s.EveryPlaceTest is null ? $"Codex held it {s.Holds} times: no more case by case. First one test over every place this kind can happen: kor loop places --id {s.Id} --test-name NAME"
                : None(step.Changed) ? "say what changed, one thing: --changed \"...\""
                : ScoreChanged(s, step) ?? (step.Missing is { Length: > 0 } m ? $"Codex's case(s) {Quoted(m)} are not in the score: it does not print them. Put each in, under that name, then try"
                : verb == Kept && step.Score is { } got && got.Right < s.Score.Right ? Lower(got, s.Score) : null),
            Codex => step.Says is not ("GO" or "HOLD") ? $"Codex's answer begins GO or HOLD; this one begins \"{step.Says}\""
                : step.Says == "HOLD" && step.Cases is null ? "a HOLD's cases join the score: name each as the score will print it, --case \"...\"" : null,
            Places => None(step.TestName) ? "name the test over every place this kind can happen: --test-name NAME" : null,
            Whole => None(step.Because) ? s.WholeRuns > 0 ? $"whole runs are made once, at the end, and this loop has had {s.WholeRuns}; another round needs its reason: --because \"...\""
                : "only the jobs the change touches are run whole: name them and why it touches those: --because \"...\"" : null,
            SetAside => !IsHash(step.SetAside) ? "give the job's SHA-256, never its name: --hash HASH"
                : s.JobsOpened.Contains(step.SetAside) ? "this job was opened before; set aside one that never was"
                : s.Proof is null || !s.ProofStale ? "the job set aside still stands: another is set aside only when a try was kept after it was opened" : null,
            Prove => s.JobsOpened.Contains(step.SetAside) ? "this job was opened already; a job is opened once"
                : step.SetAside != s.SetAside ? "this is not the job that was set aside: its hash is another"
                : !s.PassMet && !s.RuledIn ? $"the score is {s.Score} and the pass mark {s.Pass}; the job set aside stays unopened until the mark is met" : null,
            In => RefusesIn(s, step),
            _ => null,
        };
    }

    /// <summary>What is kept, counted over the cases a later run had: a case that joined since counts as not right yet.</summary>
    public static Score Over(Score kept, Score? run) => run is not null && run.Of >= kept.Right ? kept with { Of = run.Of } : kept;

    public static string Lower(Score got, Score best) => $"it scored {got} and what is kept scored {Over(best, got)}";

    private static bool IsHash(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigit);

    private static string? ScoreChanged(LoopState s, LoopStep step) => step.ScoreHash == s.ScoreHash || !None(step.ScoreWhy) ? null
        : "the score's file is not the one it was; say why it changed: --score-changed \"...\"";

    private static string? RefusesOpen(LoopStep o) =>
        None(o.Kind) ? "name the ONE kind of mistake: --kind \"...\""
        : (o.Jobs ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2 ? "a score is over at least 2 jobs: --jobs A,B"
        : Mark(o.Pass) is null ? "fix the pass mark before the first try: --pass 95% or --pass \"34 of 34\""
        : !IsHash(o.SetAside) ? "set one job aside unopened and give its SHA-256, never its name: --set-aside HASH"
        : o.Missing is { Length: > 0 } m ? $"the score's output does not name the job(s) {Quoted(m)}, so it is not shown to be over them" : null;

    /// <summary>The pass mark, the drop and --no-doubt go by the score that was just run; what goes by it waits for that run.</summary>
    private static string? RefusesIn(LoopState s, LoopStep step)
    {
        var score = step.Score;
        if (!s.RuledIn)
        {
            if (score is not null && !Meets(score, s.Pass)) return $"the score is {score} and the pass mark {s.Pass}; it goes in at the mark or on the lead's ruling";
            if (s.Proof is null) return $"the job set aside has no result yet: kor loop prove --id {s.Id} --file PATH --command \"...\"";
            if (s.ProofStale) return $"the job set aside was opened before the last kept try, so its result is of other code: set another aside, kor loop set-aside --id {s.Id} --hash SHA256";
            if (!Meets(s.Proof, s.Pass)) return $"the job set aside scored {s.Proof}, under the pass mark {s.Pass}; only the lead's ruling takes it in";
        }
        if (ScoreChanged(s, step) is { } changed) return changed;
        if (score is not null && score.Right < s.Score.Right) return $"the score dropped: {Lower(score, s.Score)}";
        if (step.Doubts is null) return "say every doubt that is left and where its reader sees it marked: --doubt \"what | where\", or --no-doubt";
        if (step.Doubts.FirstOrDefault(d => d.Split('|') is not [var what, var where] || None(what) || None(where)) is { } bad) return $"a doubt says what and where it is marked, \"what | where\"; this one does not: \"{bad}\"";
        if (score is not null && step.Doubts.Length == 0 && (score.Right < score.Of || s.Proof is { } p && p.Right < p.Of || s.Owed.Length > 0))
            return $"there is doubt left: the score is {score}{(s.Proof is null ? "" : $", the job set aside {s.Proof}")}{(s.Owed.Length == 0 ? "" : $", and the score does not carry {Quoted(s.Owed)}")}; say it: --doubt \"what | where\"";
        return null;
    }

    public static LoopState? Read(string id, string module, IEnumerable<LoopEvent> events) => events.Aggregate((LoopState?)null, (s, e) => After(s, id, module, e));

    /// <summary>The state after a step that was taken. It never judges: a step on record happened.</summary>
    public static LoopState After(LoopState? before, string id, string module, LoopEvent e)
    {
        var (s, d) = (before ?? new LoopState(id, module), e.Step);
        return e.Verb switch
        {
            Open => s with { Opened = d, ScoreHash = d.ScoreHash, Score = d.Score ?? s.Score, SetAside = d.SetAside, OpenedAt = e.At },
            Attack => s with { Attacked = true, Owed = Join(s.Owed, d.Cases) },
            Kept => s with { Tries = s.Tries + 1, Kept = s.Kept + 1, Score = d.Score ?? s.Score, ScoreHash = d.ScoreHash, Owed = Array.Empty<string>(), ProofStale = s.Proof is not null },
            Undone => s with { Score = Over(s.Score, d.Score), Tries = s.Tries + 1, ScoreHash = d.ScoreHash, Owed = Array.Empty<string>() },
            Codex => s with { Codex = d.Says, Holds = s.Holds + (d.Says == "HOLD" ? 1 : 0), Owed = Join(s.Owed, d.Cases) },
            Places => s with { EveryPlaceTest = d.TestName },
            Whole => s with { WholeRuns = s.WholeRuns + 1 },
            Prove => s with { Proof = d.Score, ProofStale = false, JobsOpened = Join(s.JobsOpened, d.SetAside is null ? null : new[] { d.SetAside }) },
            SetAside => s with { SetAside = d.SetAside, Proof = null, ProofStale = false },
            RuleIn => s with { RuledIn = true },
            RuleStop or In => s with { Closed = e.Verb },
            _ => s,
        };
    }

    public static bool PastLimit(LoopState s, DateTimeOffset now) => !s.RuledIn && now - s.OpenedAt >= Limit;

    /// <summary>The step it is on, in words, and the command that comes next.</summary>
    public static (string Step, string Next) Next(LoopState s, DateTimeOffset now)
    {
        string Do(string verb, string rest = "") => $"kor loop {verb} --id {s.Id} {rest}".TrimEnd();
        var owed = s.Owed.Length == 0 ? "" : $"put {Quoted(s.Owed)} in the score, ";
        return s.Closed is not null ? ("over", "nothing")
            : PastLimit(s, now) ? ("the clock ran out", "the Framework lead rules: " + Do("rule", "--in|--stop --because \"...\""))
            : s.RuledIn ? ("ruled in by the lead", Do("in", "--doubt \"what | where it is marked\"|--no-doubt"))
            : !s.Attacked ? ("the score", "Codex attacks the score (what could a wrong fix do that it would miss?), then " + Do("attack", "--answer FILE --case \"...\""))
            : s.Holds >= 2 && s.EveryPlaceTest is null ? ("held twice", "one test over every place it can happen, then " + Do("places", "--test-name NAME"))
            : !s.PassMet || s.Owed.Length > 0 ? ("quick tries", owed + "change one thing, then " + Do("try", "--changed \"...\""))
            : s.Proof is null ? ("the proof", "open the job set aside, once: " + Do("prove", "--file PATH --command \"...\""))
            : s.ProofStale ? ("the proof is stale", "set another job aside, unopened: " + Do("set-aside", "--hash SHA256"))
            : !Meets(s.Proof, s.Pass) ? ("the proof failed", "the Framework lead rules: " + Do("rule", "--in|--stop --because \"...\""))
            : ("ready", (s.WholeRuns == 0 ? "whole runs, once, of the jobs the change touches (" + Do("whole", "--because \"which jobs, why those\"") + "), then " : "") + Do("in", "--doubt \"what | where it is marked\"|--no-doubt"));
    }

    /// <summary>A loop in five lines: its kind, the score and the pass mark, the step it is on, the time left, what comes next.</summary>
    public static string Block(LoopState s, DateTimeOffset now)
    {
        var (step, next) = Next(s, now);
        var time = s.RuledIn ? "the lead ruled" : PastLimit(s, now) ? $"none, it ran out at {Clock(s.OpenedAt + Limit)}"
            : $"{Span(s.OpenedAt + Limit - now)} of {Span(Limit)} (opened {Clock(s.OpenedAt)})";
        return $"LOOP {s.Id} ({s.Module}): {s.Opened.Kind?.ReplaceLineEndings(" ")}\n"
            + $"  score: {s.Score}; pass mark {s.Pass}, that is {Needs(s.Score.Of, s.Pass)}{(s.PassMet ? ", met" : "")}\n"
            + $"  step: {step}; {s.Tries} tries, {s.Kept} kept, {s.WholeRuns} whole runs, Codex {(s.Codex is null ? "not asked" : $"{s.Codex}, {s.Holds} HOLDs")}; job set aside {(s.Proof is null ? "unopened" + (s.JobsOpened.Length == 0 ? "" : $" (job {s.JobsOpened.Length + 1})") : $"scored {s.Proof}{(s.ProofStale ? ", STALE: a try was kept after it" : "")}")}\n"
            + $"  time left: {time}\n"
            + $"  next: {next}";
    }

    private static string[] Join(string[] a, string[]? b) => b is null ? a : a.Concat(b).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static string Quoted(string[] a) => string.Join(", ", a.Select(x => $"\"{x}\""));
    private static bool None(string? s) => string.IsNullOrWhiteSpace(s);
    private static string Clock(DateTimeOffset t) => t.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    private static string Span(TimeSpan t) => $"{(int)t.TotalHours} h {t.Minutes:00} min";
}

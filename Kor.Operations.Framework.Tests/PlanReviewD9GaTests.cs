using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Plan;
using Kor.Operations.Framework.PlanReview;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 E worker GA, item 1 (Framework lanes/2026-12-27/BRIEF-D9E-GA.md): the plan-review follow-ups of review 7143's six
/// MINORs (FA's gaps 1-6) and the install probe (d) (lanes/2026-12-27/PROGRESS-D9-INSTALL.md).
/// COMPARES: allow/deny of PlanReviewGate.Decide with a temporary review store (no ledger) and plan-step judged against the
/// 14 Dec plan fixture; ReviewRules.WrapperAddsWork on count shapes; ReviewStore.DesignatedBrief.
/// DOES NOT COMPARE: the hook's logging; the `--only plan-step` replay path (it reads the prompt alone, as before).
/// SAME-CLASS FAULT IT WOULD MISS: a brief pointer whose file is on the next line designates none (refused, not wrongly
/// allowed); a count of a noun outside CountValue's list ('5 Revit opens') added by a wrapper passes.
/// Runs in the LiveDb collection because it sets PLAN_REVIEW_DIR (process-wide).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewD9GaTests : IDisposable
{
    private readonly string _store;
    private readonly string _dir;
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");

    public PlanReviewD9GaTests()
    {
        _store = Path.Combine(Path.GetTempPath(), "plan-review-d9ga-" + Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(_store, "lane");
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private void Verdict(string text, string v) => File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), $"(1) ...\nVERDICT: {v}\n", new UTF8Encoding(false));
    private void Go(string text) => Verdict(text, "GO");

    private string Brief(string name, string text, string? verdict = "GO")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        if (verdict is not null) Verdict(Py.ReadText(path), verdict);
        return path;
    }

    private static readonly PlanStepGate.PlanText Plan =
        PlanStepGate.ReadPlan(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "plan-step", "handover-14dec.md")))!;

    /// <summary>plan-review's decision with plan-step on (as a Framework session's hook runs it), against the fixture plan.</summary>
    private string? Why(string prompt) =>
        PlanReviewGate.Decide(J(new { tool_name = "Agent", tool_input = new { description = "ga", prompt, subagent_type = "general-purpose" }, cwd = _dir }),
            new PlanReviewGate.Lookups
            {
                Ledger = false,
                PlanStep = (tool, input) => PlanStepGate.Judge(tool, input, () => null) is { } j ? PlanStepGate.Decide(j, Plan)?.Reason : null,
            }).Reason;

    private const string Bounds = "Cost: 1) 90 minutes at most (an estimate, not measured); 2) 0 Revit runs; 3) 1 kor_review (about $0.3-0.6).\n" +
                                  "Scope, counted: 3 items.\nProgress: one line per item (item, X of 3, minutes to done) in PROGRESS-X.md.\n";

    [Fact]
    public void Item1_TheGoIsTheOneFileThePromptCallsItsBrief()
    {
        var old = Brief("GO-OLD.md", "# BRIEF - old\nServes: IAN'S PLAN item 6 (row 9657).\n" + Bounds);
        var fresh = Brief("NEW.md", "# BRIEF - new\nServes: IAN'S PLAN item 6 (row 9657).\n" + Bounds + "Also the new part.\n", verdict: null);
        // review 7143's case: the brief named is unreviewed, another GO'd file is named as background
        Assert.NotNull(Why($"Your brief is {fresh} (not reviewed yet); background: {old}."));
        Assert.NotNull(Why($"Background: {old}. Your brief is {fresh}."));
        Assert.Equal(fresh, ReviewStore.DesignatedBrief($"Your brief is {fresh}; background: {old}.", _dir)!.Path);
        Assert.Equal(old, ReviewStore.DesignatedBrief($"Read {old} whole and carry it out. It is your full brief.", _dir)!.Path);
        // a pointer whose file does not exist designates none (another GO'd file named later lends nothing)
        Assert.Null(ReviewStore.DesignatedBrief($"Your brief is {Path.Combine(_dir, "MISSING.md")}; background: {old}.", _dir));
        Assert.NotNull(Why($"Your brief is {Path.Combine(_dir, "MISSING.md")}; background: {old}."));
        // MustAllow: once the named brief holds a GO, it passes on that GO (and the old file stays background)
        Go(Py.ReadText(fresh));
        Assert.Null(Why($"Your brief is {fresh} (plan review GO); background: {old}."));
        Assert.Null(Why($"Your brief is {old}."));
    }

    [Fact]
    public void Item1_PlanStepReadsTheNamedBriefsServesLine()
    {
        // install probe (d): a bare hand-over of a GO'd brief with a Serves: line was refused by plan-step (prompt only)
        var install = Brief("BRIEF-D9-INSTALL.md", "# BRIEF - install\nServes: IAN'S PLAN item 6 (row 9657).\n" + Bounds);
        Assert.Null(Why("Your brief is BRIEF-D9-INSTALL.md"));
        Assert.Null(Why($"Your brief is {install}. Read it whole and carry it out exactly."));
        // MustRefuse: the brief names no plan step - plan-step refuses the hand-over
        var none = Brief("BRIEF-NO-STEP.md", "# BRIEF - no step\n" + Bounds);
        var why = Why($"Your brief is {none}.") ?? "";
        Assert.StartsWith("kor plan-review plan-step", why);
        // MustRefuse: a wrapper that adds work of its own is judged on its own text (no Serves: of its own here)
        why = Why($"Your brief is {install}. Then push the branch and deploy the app.") ?? "";
        Assert.StartsWith("kor plan-review plan-step", why);
        // a GO'd brief named without the pointer lends neither its GO nor its Serves: line
        Assert.NotNull(Why($"See {install}."));
    }

    [Fact]
    public void Item1_CountsOnTheWrapperAreWholeValuesOfAnyShape()
    {
        const string brief = "# BRIEF\nBudget: 2 hours, 1 build-and-test round, up to 4 live runs, about 6 review calls, 3 confirm runs, 12 Codex runs, $1.10.\n" +
                             "Scope, counted: 4 steps.\nProgress: one line per step.\nADDED: also confirm runs 4 to 6.\n";
        string? Adds(string budget) => ReviewRules.WrapperAddsWork($"Your brief is GO-FX.txt.\nBudget: {budget}", brief);
        // review 7143 MINOR 2: a substring is not a match on a number boundary
        Assert.NotNull(Adds("2 Codex runs"));
        Assert.NotNull(Adds("1 run"));
        Assert.Null(Adds("12 Codex runs"));
        // MINOR 3: the other count shapes are read
        Assert.NotNull(Adds("7 confirm runs"));
        Assert.NotNull(Adds("10 live runs"));
        Assert.NotNull(Adds("9 review calls"));
        Assert.NotNull(Adds("$2"));
        Assert.Null(Adds("3 confirm runs"));
        Assert.Null(Adds("up to 4 live runs, about 6 review calls"));
        Assert.Null(Adds("1 build-and-test round"));
        Assert.Null(Adds("$1.10"));
        // a count the brief states in another word order, in one sentence ("confirm runs 4 to 6")
        Assert.Null(Adds("6 confirm runs"));
        Assert.NotNull(Adds("8 confirm runs"));
    }

    private static JsonElement Bash(string c, string? cwd = null) => J(new { tool_name = "Bash", tool_input = new { command = c }, cwd });

    private string? WhyBash(string command) => PlanReviewGate.Decide(Bash(command, _dir), new PlanReviewGate.Lookups { Ledger = false }).Reason;

    private const string BoardRow = "SET NOCOUNT ON;\nINSERT INTO KorStandards.oversight.Commitment (Owner, What, DoneWhen, State, Budget) VALUES (N'Operations', N'x', N'y', N'open', N'1 h');\n";

    [Fact]
    public void Item1_ACopyChangedByALaterStepIsNotTheCopiedText()
    {
        var go = Path.Combine(_dir, "go.sql");
        File.WriteAllText(go, BoardRow);
        Go(Py.ReadText(go));
        var d = _dir.Replace('\\', '/');
        Assert.Null(WhyBash($"cd \"{d}\" && cp go.sql x.sql && python oq.py -i x.sql"));                                   // MustAllow, as before
        // review 7143 MINOR 4: the copy changed after the cp is not the GO'd text
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp go.sql x.sql && sed -i s/N'x'/N'z'/ x.sql && python oq.py -i x.sql"));
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp go.sql x.sql && python gen.py > x.sql && python oq.py -i x.sql"));
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp go.sql x.sql && cat extra.sql >> x.sql && python oq.py -i x.sql"));
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp -u go.sql x.sql && python oq.py -i x.sql"));
        // reading the copy changes nothing; writing it whole again makes it known again
        Assert.Null(WhyBash($"cd \"{d}\" && cp go.sql x.sql && grep -c INSERT x.sql && cat x.sql && python oq.py -i x.sql > out.txt 2>&1"));
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp go.sql x.sql && sed -i s/a/b/ x.sql && cp go.sql x.sql && sed -i s/a/b/ x.sql && python oq.py -i x.sql"));
        Assert.Null(WhyBash($"cd \"{d}\" && cp go.sql x.sql && sed -i s/a/b/ x.sql && cp go.sql x.sql && python oq.py -i x.sql"));
        // cp -n onto a file that exists copies nothing: the file's own (unreviewed) text is what runs
        File.WriteAllText(Path.Combine(_dir, "old.sql"), BoardRow.Replace("N'x'", "N'old'"));
        Assert.NotNull(WhyBash($"cd \"{d}\" && cp -n go.sql old.sql && python oq.py -i old.sql"));
        Assert.Null(WhyBash($"cd \"{d}\" && cp -n go.sql new.sql && python oq.py -i new.sql"));
    }

    [Fact]
    public void Item1_AGroupMemberTheLexerCannotReadLeavesTheGroupUnknown()
    {
        var board = Path.Combine(_dir, "board.sql");
        File.WriteAllText(board, BoardRow);
        var d = _dir.Replace('\\', '/');
        Go("SET NOCOUNT ON;\n" + BoardRow);
        Assert.Null(WhyBash($"cd \"{d}\" && {{ echo \"SET NOCOUNT ON;\"; cat board.sql; }} > out.sql; python oq.py -i out.sql"));   // MustAllow, as before
        // review 7143 MINOR 5: a member the quote lexer cannot read ("a\\" closes for the splitter, not for the lexer)
        Assert.NotNull(WhyBash($"cd \"{d}\" && {{ echo \"SET NOCOUNT ON;\"; echo \"a\\\\\"; cat board.sql; }} > out.sql; python oq.py -i out.sql"));
    }
}

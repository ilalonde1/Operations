using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.PlanReview;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// A prompt that hands over a brief: 'your brief is &lt;file&gt;' passes on that one file's GO (<see cref="ReviewStore.DesignatedBrief"/>; D9 F1.1
/// and GA item 1, 26-27 Dec). COMPARES: allow/deny of PlanReviewGate.Decide with a temporary review store, and which file is the brief.
/// DOES NOT COMPARE: the hook's logging. ACCEPTED GAP (31 Dec, #168665): a prompt that names a passed brief may add work of its own.
/// SAME-CLASS FAULT IT WOULD MISS: a brief pointer whose file is on the next line designates none (refused, not wrongly allowed).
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

    private string? Why(string prompt) =>
        PlanReviewGate.Decide(J(new { tool_name = "Agent", tool_input = new { description = "ga", prompt, subagent_type = "general-purpose" }, cwd = _dir }), facts: WriteLockTests.NobodyThere);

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

    /// <summary>D9 F1.1's real launches (part A 22650, 22203, 22646), re-cut: the brief's file with / or \\, named before or after the pointer, or relative.</summary>
    [Fact]
    public void F1_1_ALaunchThatHandsOverAGoBriefRidesOnItsGo()
    {
        var fx = Brief("GO-FX.txt", "# BRIEF - FX\n" + Bounds).Replace('\\', '/');
        var launch = $"Your brief, accepted by plan review, is {fx}. Read it whole and carry it out exactly.\nGoal: branch fin-r17-fx holds origin/develop 9500eb41.\nBudget: 120 minutes.";
        Assert.Null(Why(launch));
        Assert.Null(Why("You are a temporary fix worker. Your whole brief, already plan-reviewed GO, is the file GO-FX.txt; its reviewer's notes, also binding, are NOTES-A.md in the same folder."));
        Assert.Null(Why($"Read {fx} whole, and carry it out exactly. It is your full brief."));
        Assert.NotNull(Why(launch.Replace("Your brief, accepted by plan review, is", "See")));   // named without 'your brief': lends no GO
        File.AppendAllText(fx, "Edited after its GO.\n");
        var why = Why(launch);
        Assert.Contains("GO-FX.txt has not been reviewed by a fresh second reader", why);
        Assert.Contains("kor plan-review review \"", why);
        var change = Brief("GO-CH.txt", "# BRIEF - CH\n" + Bounds, verdict: "CHANGE");
        why = Why($"Your brief is {change}.");
        Assert.Contains($"said CHANGE on {change}", why);
        Assert.Contains($"kor plan-review accept \"{change}\" --because", why);
    }
}

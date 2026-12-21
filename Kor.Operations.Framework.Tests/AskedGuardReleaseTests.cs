using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 10366 (lesson #157001, Ian's "this is tedious" #156996): <see cref="AskedGuard"/>'s approval lasts for its release. Covers:
/// the 18 Dec V41 replay (Ian's four approval prompts as typed, the refused AUTHORING copy as run, four neutral prompts standing in
/// for the ones he typed between - their words are not kept here, only their count), the refusal before the change and the pass
/// after it, a step of a different release still refused, the end of the lift at a ship record and at a withdrawal, a token never
/// matching its longer sibling (V41/V410, 1.0.88/1.0.880, a hash prefix vs another hash), and the reader's time bound.
/// Does not cover: the installed hook, a command run for real, or the real transcript (that replay is
/// <see cref="LocalReplayOfTheV41Transcript"/>, which runs only where KOR_ASKED_REPLAY names the file).
/// Same-class fault it would miss: two releases sharing a token (a reused build number) - stated in AskedGuard's own summary.
/// </summary>
public sealed class AskedGuardReleaseTests : IDisposable
{
    private const string Session = "zz-test-asked-release";
    private readonly string _t = Directory.CreateTempSubdirectory("asked-release-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- the 18 Dec V41 release (session faaa26e2), UTC -----------------------------------------------------------------
    private static readonly DateTimeOffset T1923 = new(2026, 12, 19, 2, 23, 13, TimeSpan.Zero);
    private static readonly DateTimeOffset T2032 = new(2026, 12, 19, 3, 32, 45, TimeSpan.Zero);
    private static readonly DateTimeOffset T2033 = new(2026, 12, 19, 3, 33, 37, TimeSpan.Zero);
    private static readonly DateTimeOffset T2210 = new(2026, 12, 19, 5, 10, 0, TimeSpan.Zero);

    private const string Approval1923 =
        "IAN-APPROVED-APP-ZIP V41\n" +
        "copy and install bridge 1.0.88 (1.0.88.0-085732ae) on KOR-302N Revit 2024 only, and restart Revit 2024 on KOR-302N\n" +
        "copy SD-LAYERS-R24 (f85cce83) from KOR-302N over AUTHORING on the share, after archiving AA7CB010";
    private const string Retype2033 = "copy SD-LAYERS-R24 (f85cce83) from KOR-302N over AUTHORING on the share, after archiving AA7CB0104";

    /// <summary>The copy the release worker ran at 20:32:45 and was refused (agent a3ef45da, judged on faaa26e2's transcript).</summary>
    private const string SwapCopy =
        "$dir='\\\\Kor-fs01\\Drafting\\KOR-Standards\\template\\AUTHORING'; $a=\"$dir\\KOR-Standard-Details-Authoring-R24.rvt\"; " +
        "$inc=\"$dir\\KOR-Standard-Details-Authoring-R24.rvt.incoming\"; Copy-Item -LiteralPath " +
        "'\\\\KOR-302N\\C$\\KOR.Drafter\\tasks\\sd-layers-18dec\\SD-LAYERS-R24.rvt' -Destination $inc; $hi=(Get-FileHash $inc).Hash; " +
        "\"incoming $hi\"; if ($hi -ne 'F85CCE833C451FE0958ED2C35AB564461168518F49147AB552FE302174227540') { 'MISMATCH - STOP, AUTHORING untouched'; return }; " +
        "Move-Item -LiteralPath $inc -Destination $a -Force";

    /// <summary>The same copy, of another release's file (a different hash): a step of a DIFFERENT release.</summary>
    private const string OtherCopy =
        "$inc='\\\\Kor-fs01\\Drafting\\KOR-Standards\\template\\AUTHORING\\KOR-Standard-Details-Authoring-R24.rvt.incoming'; " +
        "Copy-Item -LiteralPath '\\\\KOR-302N\\C$\\KOR.Drafter\\tasks\\sd-layers-19dec\\SD-LAYERS-R24.rvt' -Destination $inc; " +
        "if ((Get-FileHash $inc).Hash -ne '9C1D7E20AB44F0E1D2C3B4A5968778695A4B3C2D1E0F9A8B7C6D5E4F3A2B1C0D') { return }";

    private static Dictionary<string, object?> Typed(string text, DateTimeOffset at) => new()
    {
        ["type"] = "user", ["sessionId"] = Session, ["entrypoint"] = "cli", ["promptSource"] = "typed", ["uuid"] = Guid.NewGuid(),
        ["timestamp"] = at.ToString("o"), ["message"] = new { role = "user", content = text },
    };

    private static Dictionary<string, object?> Ran(string command, DateTimeOffset at) => new()
    {
        ["type"] = "assistant", ["sessionId"] = Session, ["uuid"] = Guid.NewGuid(), ["timestamp"] = at.ToString("o"),
        ["message"] = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_x", name = "Bash", input = new { command } } } },
    };

    private string Transcript(params Dictionary<string, object?>[] entries)
    {
        var path = Path.Combine(_t, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllLines(path, entries.Select(e => JsonSerializer.Serialize(e)));
        return path;
    }

    /// <summary>19:23 the approval, then the four prompts Ian typed before the swap (20:19, 20:20, 20:23, 20:24 - stand-ins).</summary>
    private static List<Dictionary<string, object?>> V41Until2032() => new()
    {
        Typed(Approval1923, T1923),
        Typed("question one", T1923.AddMinutes(56)),
        Typed("question two", T1923.AddMinutes(57)),
        Typed("question three", T1923.AddMinutes(60)),
        Typed("question four", T1923.AddMinutes(61)),
    };

    private string? Decide(string command, string transcript, DateTimeOffset now) =>
        AskedGuard.Decide("PowerShell", command, Session, transcript, "C:/Windows", now, null, out _);

    [Fact]
    public void V41Replay_TheSwapCopyWasRefusedByTheWindow_AndPassesWithTheChange()
    {
        var transcript = Transcript(V41Until2032().ToArray());

        // before the change: the last three prompts carry no copy verb, which is what refused it at 20:32:45
        var last3 = string.Join("\n", AskedGuard.RecentPrompts(Session, transcript, T2032)!).ToLowerInvariant();
        Assert.DoesNotContain("copy", last3);
        Assert.Equal(AskedGuard.Lookback, AskedGuard.RecentPrompts(Session, transcript, T2032)!.Count);

        // with the change: the 19:23 line names f85cce83 and the command names F85CCE83... - lifted, so the 20:33 retype is not owed
        Assert.Null(Decide(SwapCopy, transcript, T2032));
        var lift = AskedGuard.ReleaseLift(AskedGuard.ReleaseApprovals(Session, transcript, T2032), new[] { "copy" }, SwapCopy);
        Assert.Equal("copy SD-LAYERS-R24 (f85cce83) from KOR-302N over AUTHORING on the share, after archiving AA7CB010", lift);
    }

    [Fact]
    public void V41Replay_TheOneRetypeIsNoLongerOwed_TheNewBuildsLineStillIs()
    {
        // Ian's four approval prompts in faaa26e2: 19:23 (three lines), 20:33 (the retype), 21:09 (bridge 1.0.89), 21:11 (two new lines).
        // Only 20:33 repeated an approval already given (1 of 4 forced by the window: the window alone refuses the swap, as
        // the first replay test shows); 21:09 named a NEW build and 21:11 new steps, so both are still owed after the change.
        var entries = V41Until2032();
        var before = Transcript(entries.ToArray());
        Assert.False(string.Join("\n", AskedGuard.RecentPrompts(Session, before, T2032)!).Contains("copy", StringComparison.OrdinalIgnoreCase));   // 1 forced before
        var retypes = Decide(SwapCopy, before, T2032) is null ? 0 : 1;
        Assert.Equal(0, retypes);   // 0 with the change

        // a 1.0.89 install is a different build: the 1.0.88 line does not lift it, so the 21:09 line is still Ian's to type
        const string install89 = "Invoke-CimMethod -ComputerName KOR-302N -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = 'C:\\kor\\install-bridge.cmd 1.0.89.0-3d44470f' }";
        Assert.Contains("NOT ASKED", Decide(install89, before, T2032));
        const string install88 = "Invoke-CimMethod -ComputerName KOR-302N -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = 'C:\\kor\\install-bridge.cmd 1.0.88.0-085732ae' }";
        Assert.Null(Decide(install88, before, T2032));
    }

    [Fact]
    public void AStepOfADifferentRelease_IsStillRefused()
    {
        var transcript = Transcript(V41Until2032().ToArray());
        Assert.Contains("NOT ASKED", Decide(OtherCopy, transcript, T2032));
        Assert.Contains("names this release", Decide(OtherCopy, transcript, T2032));
    }

    [Fact]
    public void TheLiftEndsAtTheShipRecord()
    {
        var entries = V41Until2032();
        entries.Add(Typed(Retype2033, T2033));
        entries.Add(Typed("where are we?", T2033.AddMinutes(1)));
        entries.Add(Typed("and now?", T2033.AddMinutes(2)));
        entries.Add(Typed("ok", T2033.AddMinutes(3)));
        entries.Add(Ran("\"C:/KOR-Operations/kor/kor.exe\" record --module Framework --kind finding --name v41-shipped-4-pcs-18-dec --says \"V41 on the 4 PCs\" --source query:SELECT 1", T2210));
        var transcript = Transcript(entries.ToArray());
        Assert.Null(Decide(SwapCopy, transcript, T2210.AddSeconds(-1)));                    // the release is still running
        Assert.Contains("NOT ASKED", Decide(SwapCopy, transcript, T2210.AddSeconds(1)));   // shipped: the line no longer lifts
    }

    [Fact]
    public void ARecordThatOnlySaysDone_DoesNotEndTheRelease()
    {
        var entries = V41Until2032();
        entries.Add(Ran("kor record --module Framework --kind finding --name v41-phases-1-4-done-swap-needs-line-18-dec --says x --source query:SELECT 1", T2032.AddSeconds(-30)));
        Assert.Null(Decide(SwapCopy, Transcript(entries.ToArray()), T2032));
    }

    [Fact]
    public void TheLiftEndsAtIansWithdrawal()
    {
        var entries = V41Until2032();
        entries.Add(Typed("withdraw V41, hold everything", T2032.AddSeconds(-20)));
        var transcript = Transcript(entries.ToArray());
        Assert.Contains("NOT ASKED", Decide(SwapCopy, transcript, T2032));
        Assert.Null(Decide(SwapCopy, transcript, T2032.AddSeconds(-30)));   // before he typed it, it still held

        var unnamed = V41Until2032();
        unnamed.Add(Typed("cancel that", T2032.AddSeconds(-20)));
        Assert.Contains("NOT ASKED", Decide(SwapCopy, Transcript(unnamed.ToArray()), T2032));   // naming nothing ends them all

        var otherRelease = V41Until2032();
        otherRelease.Add(Typed("withdraw V42", T2032.AddSeconds(-20)));
        Assert.Null(Decide(SwapCopy, Transcript(otherRelease.ToArray()), T2032));   // V42's withdrawal leaves V41's line standing
    }

    [Fact]
    public void AnotherSessionsLine_OrALineTypedLater_LiftsNothing()
    {
        var other = Typed(Approval1923, T1923);
        other["sessionId"] = "another-session";
        Assert.Contains("NOT ASKED", Decide(SwapCopy, Transcript(other, Typed("a", T1923.AddMinutes(1)), Typed("b", T1923.AddMinutes(2)), Typed("c", T1923.AddMinutes(3))), T2032));
        var later = Transcript(Typed("a", T1923), Typed("b", T1923), Typed("c", T1923), Typed(Approval1923, T2032.AddMinutes(1)));
        Assert.Contains("NOT ASKED", Decide(SwapCopy, later, T2032));
    }

    [Fact]
    public void ALineWithoutTheRulesVerb_LiftsNothing()
    {
        // the IAN-APPROVED-APP-ZIP V41 line names the release but says no copy verb: a copy naming V41 stays refused
        var transcript = Transcript(Typed("IAN-APPROVED-APP-ZIP V41", T1923), Typed("a", T1923.AddMinutes(1)), Typed("b", T1923.AddMinutes(2)), Typed("c", T1923.AddMinutes(3)));
        Assert.Contains("NOT ASKED", Decide("Copy-Item C:\\x\\V41.zip \\\\KOR-204\\c$\\Newerforma\\", transcript, T2032));
    }

    [Theory]
    [InlineData("V41", "deploy V41 now", true)]
    [InlineData("V41", "deploy V410 now", false)]
    [InlineData("V41", "deploy XV41", false)]
    [InlineData("V41", "deploy V41a", false)]
    [InlineData("1.0.88", "bridge 1.0.88.0-085732ae", true)]
    [InlineData("1.0.88", "bridge 1.0.88 only", true)]
    [InlineData("1.0.88", "bridge 1.0.88.", true)]
    [InlineData("1.0.88", "bridge 1.0.88.1", false)]
    [InlineData("1.0.88.0", "bridge 1.0.88.0-085732ae", true)]
    [InlineData("1.0.88", "bridge 1.0.89.0", false)]
    [InlineData("1.0.88", "bridge 1.0.880", false)]
    [InlineData("1.0.88", "bridge 11.0.88", false)]
    [InlineData("f85cce83", "hash F85CCE833C451FE0958ED2C35AB564461168518F", true)]
    [InlineData("f85cce83", "hash 0F85CCE83", false)]
    [InlineData("f85cce83", "file f85cce83x.rvt", false)]
    public void ATokenNamesItselfNeverItsLongerSibling(string token, string text, bool names) =>
        Assert.Equal(names, AskedGuard.Names(text, token));

    [Fact]
    public void TokensReadFromTheV41Line()
    {
        Assert.Equal(new[] { "V41", "1.0.88", "1.0.88.0", "085732ae", "f85cce83", "AA7CB010" }, AskedGuard.Tokens(Approval1923));
        Assert.Empty(AskedGuard.Tokens("copy the file on 20261218 to KOR-302N, then restart"));   // a date is not a hash
    }

    /// <summary>The replay on the real 18 Dec transcript, run only where it is (KOR_ASKED_REPLAY = the faaa26e2 .jsonl). Not a CI test:
    /// without the variable it asserts nothing, and says so.</summary>
    [Fact]
    public void LocalReplayOfTheV41Transcript()
    {
        var path = Environment.GetEnvironmentVariable("KOR_ASKED_REPLAY");
        if (string.IsNullOrEmpty(path)) return;   // not this machine: nothing checked
        Assert.True(File.Exists(path), $"KOR_ASKED_REPLAY names no file: {path}");
        const string session = "faaa26e2-fdfc-4e1c-a83c-d19d66ab7aed";
        var old = AskedGuard.RecentPrompts(session, path, T2032)!;
        Assert.DoesNotContain(old, p => p.Contains("copy", StringComparison.OrdinalIgnoreCase));                 // refused before
        Assert.Null(AskedGuard.Decide("PowerShell", SwapCopy, session, path, "C:/Windows", T2032, null, out _));   // lifted now
        Assert.NotNull(AskedGuard.Decide("PowerShell", OtherCopy, session, path, "C:/Windows", T2032, null, out _));
        Assert.NotNull(AskedGuard.Decide("PowerShell", SwapCopy, session, path, "C:/Windows", DateTimeOffset.UtcNow, null, out _));   // V41 shipped
    }
}

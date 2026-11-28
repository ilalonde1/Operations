using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Records;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Cases frozen before the implementation. Real citations accepted on 27 Nov, not invented stand-ins.
// Database access here is read-only; the SQL close cases live beside this file and always roll back.
[Collection(LiveDb.Name)]
[Trait("Category", "Live")]
public sealed class ProofToCloseCasesTests
{
    private const string Framework = @"C:\VIsual Studio Projects\Framework";
    private const string Transcript = @"C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\fa93ad77-7578-4f8b-a60b-b8ad6945c7b2.jsonl";
    private const string Entry = "C:/KOR-Operations/kor/kor.exe enforce --module \"Framework\" --hook";

    [Theory]
    [InlineData("row:2138")]
    [InlineData("row:2096")]
    [InlineData("tools/lane_row.py")]
    public void CitationWithoutWorkingProofIsNotALesson(string citation)
    {
        using var brain = BrainDb.OpenRolledBack();
        using var board = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        Assert.Throws<RecordRefusedException>(() => Program.LessonCheck(citation, Framework, brain, board));
    }

    private static (int Code, string Text) Prove(params string[] additional)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var args = new[] { "prove", "--row", "2240", "--entry", Entry, "--settings", Path.Combine(Framework, ".claude/settings.json"),
            "--replay", "role", "--bad", Transcript + ":4729", "--good", Transcript + ":4639", "--dry-run" }.Concat(additional).ToArray();
        var exit = Program.Run(args, () => null, output, error, Path.Combine(Path.GetTempPath(), "proof-cases-errors.log"));
        return (exit, output + error.ToString());
    }

    [Fact]
    public void InstalledRoleRefusesRealSendAndAllowsRealHandoverWithWiringRemovedControl()
    {
        var run = Prove();
        Assert.True(run.Code == 0, run.Text);
        Assert.Contains("\"bad\":\"refused\"", run.Text);
        Assert.Contains("\"good\":\"allowed\"", run.Text);
        Assert.Contains("\"installed\":\"pass\"", run.Text);
        Assert.Contains("\"removed\":\"fail\"", run.Text);
        Assert.Contains("404f8d1a", run.Text);
        Assert.Contains("NOT RECORDED", run.Text);
    }

    [Fact]
    public void ACheckPassingWithAndWithoutMechanismCannotProveIt()
    {
        var run = Prove("--wiring", "gate:dotnet --version");
        Assert.NotEqual(0, run.Code);
        Assert.Contains("did not FAIL with the mechanism removed", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ADevelopmentBuildCannotStandInForInstalledEntry()
    {
        var run = Prove("--entry", "dotnet Kor.Operations.Framework.Cli.dll enforce --hook");
        Assert.NotEqual(0, run.Code);
        Assert.Contains("installed", run.Text, StringComparison.OrdinalIgnoreCase);
    }
}

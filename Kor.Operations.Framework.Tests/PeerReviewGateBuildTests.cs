using System.Diagnostics;
using System.Text;
using Kor.Operations.Framework.Capture;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 2136: tools/build_peer_review_package.py takes the hand-off gate from KOR.Drafter's CURRENT takeoff build, not a
/// commit written into it. The script is copied beside a made-up KOR.Drafter and asked for its help, which names the build.
/// COVERS: the CURRENT row chosen among others; no row, two rows and no list each stop it with the reason, before any work.
/// DOES NOT COVER: a package built, or the gate run; that the CURRENT build itself writes a pass row (KOR.Drafter's test).
/// Same-class fault it would miss: another tool here with a commit's build written into it.
/// </summary>
public sealed class PeerReviewGateBuildTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "peergate-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private (int Exit, string Said) Help(string? pins)
    {
        var tools = Directory.CreateDirectory(Path.Combine(_root, "Operations", "tools")).FullName;
        File.Copy(Path.Combine(Git.TopLevelFast(AppContext.BaseDirectory)!, "tools", "build_peer_review_package.py"), Path.Combine(tools, "build_peer_review_package.py"), true);
        var list = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "KOR.Drafter", "tools", "takeoff-pins")).FullName, "PINS.csv");
        if (pins is null) File.Delete(list); else File.WriteAllText(list, "pin,fs01,files,list_sha256,use\n" + pins);
        var psi = new ProcessStartInfo("python") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in new[] { "-I", "-B", "-X", "utf8", Path.Combine(tools, "build_peer_review_package.py"), "--help" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var error = p.StandardError.ReadToEndAsync();
        var said = p.StandardOutput.ReadToEnd() + error.GetAwaiter().GetResult();
        Assert.True(p.WaitForExit(60_000), "the script did not end");
        return (p.ExitCode, said);
    }

    private const string Old = "work/_tools/takeoff/45beed64,x,1,y,retired\n", Now = "work/_tools/takeoff/700e9fa5,x,1,y,CURRENT\n";

    [Fact]
    public void TheGateIsTheCurrentBuild()
    {
        var (exit, said) = Help(Old + Now);
        Assert.True(exit == 0, said);
        Assert.Contains(Path.Combine(_root, "KOR.Drafter", "work", "_tools", "takeoff", "700e9fa5", "takeoff.exe"), said);
    }

    [Theory]
    [InlineData(Old, "0 rows are CURRENT, one is needed: stopped")]
    [InlineData(Now + Now, "2 rows are CURRENT, one is needed: stopped")]
    [InlineData(null, "cannot be read from")]
    public void NoOneCurrentBuildStopsIt(string? pins, string reason)
    {
        var (exit, said) = Help(pins);
        Assert.Equal(1, exit);
        Assert.Contains(reason, said);
        Assert.DoesNotContain("usage:", said);
    }
}

using System.Diagnostics;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor mcp-deploy [--repo DIR]</c> (row 10473): the one MCP update step, in place of the hand copy that
/// docs/runbooks/Kor.Operations.Mcp.deploy.md used to list. It runs <see cref="ReleaseCheck.Gate"/> FIRST and does nothing at all
/// unless that passes; then the runbook's six steps, each stopping the rest on a failure: publish, stop the service, snapshot the
/// install for rollback, mirror the new files over (never appsettings.Production.json, never Logs), start, read /health.
/// It publishes in the same process as the gate, from the commit the gate proved (read again just before the publish).
/// COVERS: no step runs after a refusal (ReleaseGateTests.McpDeployRunsNothingAfterARefusal: a runner that fails the test if it is called). DOES NOT COVER: the six
/// steps themselves - as of 21 Dec 2026 this verb has only ever been run to its refusal, so the publish, the service calls and the
/// copies have NOT been run from here; read the first real run's output line by line. A same-class fault it would NOT catch: a
/// redeploy done by hand with robocopy, which no verb can see.
/// </summary>
public static partial class Program
{
    private static int McpDeployVerb(string[] args, TextWriter output, TextWriter error)
    {
        string? repo = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--repo" && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) repo = args[++i];
            else { error.WriteLine("usage: " + McpDeploy.Usage); return 2; }
        }
        var request = new ReleaseGate.Request(Path.GetFullPath(repo ?? Environment.CurrentDirectory), McpDeploy.Stage, App: ReleaseApps.Named("mcp"));
        var world = ReleaseCheck.World.Real;
        return McpDeploy.Run(request, output, () => ReleaseCheck.Gate(request, world, output), (program, arguments) =>
            {
                // a file left from an earlier publish would be recorded as this commit's, and mirrored to the server
                if (program == "dotnet" && Directory.Exists(McpDeploy.Stage)) Directory.Delete(McpDeploy.Stage, recursive: true);
                return McpDeploy.Execute(program, arguments);
            },
            () => ReleaseCheck.Stamp(request, world, output) == 0, () => ReleaseCheck.Check(request, world, output) == 0);
    }
}

internal static class McpDeploy
{
    internal const string Usage = "kor mcp-deploy [--repo DIR]   (the MCP server's redeploy to KOR-APP01: kor release-gate first, and nothing at all unless it passes)";
    internal const string Service = "Kor.Operations.Mcp", Host = @"\\KOR-APP01";
    internal const string Stage = @"C:\Publish\Kor.Operations.Mcp";
    internal const string Install = @"\\KOR-APP01\C$\Program Files\KorOperations\Mcp";
    internal const string Health = "http://kor-app01:5500/health";
    private static readonly string[] Keep = { "/XF", "appsettings.Production.json", "/XD", "Logs" };

    /// <summary>One external command: its exit code and what it printed.</summary>
    internal delegate (int ExitCode, string Output) Runner(string program, IReadOnlyList<string> arguments);

    internal static int Run(ReleaseGate.Request request, TextWriter output, Func<ReleaseGate.Verdict> gate, Runner run, Func<bool> stamp, Func<bool> check)
    {
        var verdict = gate();
        if (!verdict.Pass)
        {
            output.WriteLine("kor mcp-deploy: STOPPED at the gate. Nothing was published, stopped, copied or started.");
            return 1;
        }

        int Step(string what, string program, params string[] arguments)
        {
            output.WriteLine($"kor mcp-deploy: {what}");
            var (code, text) = run(program, arguments);
            if (text.Trim().Length > 0) output.WriteLine(text.TrimEnd());
            return code;
        }
        int Stopped(string what, int code, string state)
        {
            output.WriteLine($"kor mcp-deploy: STOPPED, {what} failed (exit code {code}). {state}");
            return 1;
        }

        // The commit the gate proved is the commit published: read again, here, in the same process.
        var head = run("git", new[] { "-C", request.Repo, "rev-parse", "HEAD" });
        var status = run("git", new[] { "-C", request.Repo, "status", "--porcelain" });
        if (head.ExitCode != 0 || status.ExitCode != 0 || status.Output.Trim().Length > 0 || verdict.Commit.Length == 0 || head.Output.Trim() != verdict.Commit)
            return Stopped("reading the tree again before the publish", 1, $"The tree is not the clean commit the gate proved ({verdict.Commit}). Nothing was published.");

        var exit = Step("1 of 6, publish", "dotnet", "publish", Path.Combine(request.Repo, "Kor.Operations.Mcp", "Kor.Operations.Mcp.csproj"), "-c", "Release", "-r", "win-x64", "--self-contained", "false", "-o", Stage, "--nologo");
        if (exit != 0) return Stopped("the publish", exit, "The service was not touched.");
        if (!stamp() || !check()) return Stopped("the package's record", 1, "The service was not touched.");

        Step("2 of 6, stop the service", "sc.exe", Host, "stop", Service);
        var stopped = false;
        for (var i = 0; i < 30 && !stopped; i++)
        {
            stopped = run("sc.exe", new[] { Host, "query", Service }).Output.Contains("STOPPED", StringComparison.Ordinal);
            if (!stopped) Thread.Sleep(2000);
        }
        if (!stopped) return Stopped("stopping the service", 1, "It did not report STOPPED within a minute. Nothing was copied; check the service on KOR-APP01.");

        var snapshot = Install + "_prev_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        exit = Step($"3 of 6, snapshot the install to {snapshot}", "robocopy", new[] { Install, snapshot, "/MIR" }.Concat(Keep).Concat(new[] { "/NFL", "/NDL", "/NP" }).ToArray());
        if (exit >= 8) return Stopped("the rollback snapshot", exit, "The install was not changed. THE SERVICE IS STOPPED: start it with sc.exe, or fix and run this again.");

        exit = Step("4 of 6, mirror the new files over", "robocopy", new[] { Stage, Install, "/MIR" }.Concat(Keep).Concat(new[] { "/NFL", "/NDL", "/NP" }).ToArray());
        if (exit >= 8) return Stopped("the copy", exit, $"THE SERVICE IS STOPPED and the install may be part old, part new: roll back from {snapshot} (the runbook's Rollback).");

        exit = Step("5 of 6, start the service", "sc.exe", Host, "start", Service);
        if (exit != 0) return Stopped("starting the service", exit, $"The new files are in place and the service is not running; the rollback snapshot is {snapshot}.");

        exit = Step("6 of 6, read /health", "curl.exe", "--silent", "--show-error", "--fail", "--retry", "5", "--retry-connrefused", "--retry-delay", "2", Health);
        if (exit != 0) return Stopped("the health read", exit, $"The service was started and does not answer; the rollback snapshot is {snapshot}.");
        output.WriteLine($"kor mcp-deploy: DONE. Rollback snapshot: {snapshot}. Run the runbook's smoke test.");
        return 0;
    }

    internal static (int ExitCode, string Output) Execute(string program, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var errors = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd();
        text += errors.GetAwaiter().GetResult();
        p.WaitForExit();
        return (p.ExitCode, text);
    }
}

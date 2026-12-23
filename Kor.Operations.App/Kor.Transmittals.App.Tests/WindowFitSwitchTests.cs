#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// WindowFit.OffInTests stands WindowFit down so test windows stay off the desk of whoever is working at the PC (22 Dec 2026).
/// It must never be on in the app: a window larger than the screen would open with its title bar out of reach again.
/// A source scan of every .cs file in the repo (bin and obj left out).
/// Covers: the name is used in WindowFit.cs exactly twice (its declaration, with no value given so it starts false, and the one
/// read in Fit); every other file that names it at all - a write, a read, a nameof, a ref - is inside one of the two test
/// projects; WindowFit.cs calls nothing that could set it from a setting or the environment; the App's internals are open to
/// those two test assemblies and no other; no test file calls WindowFit's Register (once it has run, every later window of the
/// process is handed to Fit).
/// Does not cover: a write through reflection that builds the name from pieces; an assembly that is given the test
/// assemblies' names; a second switch with another name.
/// A same-class fault it would NOT catch: Fit(Window) made to return early on some other condition that is true in the app.
/// </summary>
public sealed class WindowFitSwitchTests
{
    private const string Switch = "OffInTests";
    private static readonly string[] TestProjects = { "EngineeringTools.Tests", "Kor.Transmittals.App.Tests" };

    [Fact]
    public void Only_test_projects_name_the_switch_and_WindowFit_declares_it_false_and_reads_it_once()
    {
        var repoRoot = XamlStaticResourceOrderTests.GetRepoRoot();
        var windowFit = Path.Combine(repoRoot, "Kor.Operations.App", "WindowFit.cs");
        var naming = Directory.EnumerateFiles(repoRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !InBuildOutput(path))
            .Where(path => Regex.IsMatch(File.ReadAllText(path), $@"\b{Switch}\b"))
            .ToList();

        Assert.Contains(naming, path => SamePath(path, windowFit));
        var elsewhere = naming.Where(path => !SamePath(path, windowFit) && !InTestProject(repoRoot, path)).ToList();
        Assert.True(elsewhere.Count == 0, $"WindowFit.{Switch} is named outside the test projects:{Environment.NewLine}{string.Join(Environment.NewLine, elsewhere)}");
        Assert.Contains(naming, path => InTestProject(repoRoot, path)); // the scan does find the writers it is about

        var code = string.Join("\n", File.ReadAllLines(windowFit).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        var uses = Regex.Matches(code, $@"\b{Switch}\b").Count;
        Assert.True(uses == 2, $"WindowFit.cs names {Switch} {uses} times in code; expected its declaration and one read.");
        Assert.Contains($"internal static bool {Switch};", code, StringComparison.Ordinal);
        Assert.Contains($"if ({Switch} || w.WindowState != WindowState.Normal) return;", code, StringComparison.Ordinal);
        foreach (var source in new[] { "Environment.", "ConfigurationManager", "AppSettings", "Registry", "AppContext" })
            Assert.DoesNotContain(source, code, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Apps_internals_are_open_to_the_two_test_assemblies_and_no_other()
    {
        var repoRoot = XamlStaticResourceOrderTests.GetRepoRoot();
        var appRoot = Path.Combine(repoRoot, "Kor.Operations.App");
        var friends = new List<string>();
        foreach (var path in Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories).Where(path => !InBuildOutput(path) && !InTestProject(repoRoot, path)))
            friends.AddRange(Regex.Matches(File.ReadAllText(path), @"InternalsVisibleTo\(\s*""([^""]+)""").Select(m => m.Groups[1].Value));
        var project = File.ReadAllText(Path.Combine(appRoot, "Kor.Operations.App.csproj"));
        friends.AddRange(Regex.Matches(project, @"<InternalsVisibleTo\s+Include=""([^""]+)""").Select(m => m.Groups[1].Value));

        Assert.Equal(new[] { "Kor.Operations.App.Tests", "Kor.Operations.EngineeringTools.Tests" }, friends.OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void No_test_calls_WindowFit_Register()
    {
        var repoRoot = XamlStaticResourceOrderTests.GetRepoRoot();
        var callers = Directory.EnumerateFiles(repoRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !InBuildOutput(path) && InTestProject(repoRoot, path))
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"\bWindowFit\s*\.\s*Register\s*\("))
            .ToList();
        Assert.True(callers.Count == 0, $"A test calls WindowFit.Register, which hands every later window of the test process to Fit:{Environment.NewLine}{string.Join(Environment.NewLine, callers)}");
    }

    private static bool InBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        var normalized = Path.GetFullPath(path).Replace(Path.AltDirectorySeparatorChar, separator);
        return normalized.Contains($"{separator}bin{separator}", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains($"{separator}obj{separator}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool InTestProject(string repoRoot, string path)
        => TestProjects.Any(project => Path.GetFullPath(path).StartsWith(
            Path.Combine(repoRoot, "Kor.Operations.App", project) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}

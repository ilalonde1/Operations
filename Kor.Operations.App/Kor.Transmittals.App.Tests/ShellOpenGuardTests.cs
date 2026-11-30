#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.Shared;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// Row 8528 item 3: Process.Start with UseShellExecute=true lives in Shared\ShellOpen.cs only.
/// Compares: every *.cs under Kor.Operations.App (App source; bin, obj, generated files and this test
/// project excluded, per <see cref="UnusedPrivateMethodTests.IsAppCsPath"/>) for the text
/// <c>UseShellExecute = true</c>, against an allow-list of files. Does not compare: other ways to shell
/// out (a ProcessStartInfo whose UseShellExecute is set from a variable, Process.Start(string) which
/// defaults to false on .NET Core, cmd /c start). A same-class fault it would miss:
/// <c>var shell = true; new ProcessStartInfo(x) { UseShellExecute = shell }</c>.
/// </summary>
public sealed class ShellOpenGuardTests
{
    private static readonly Regex ShellExecuteTrue = new(@"UseShellExecute\s*=\s*true", RegexOptions.CultureInvariant);

    // Relative to Kor.Operations.App, forward slashes. Each entry says why it may build its own start info.
    private static readonly string[] AllowList =
    {
        "Shared/ShellOpen.cs",            // the helper itself
        "NetworkOps/KorRemoteWindow.cs",  // NetworkOps lead's area: Edge-in-app-mode or the URL, one StartInfo it tests
    };

    [Fact]
    public void No_inline_UseShellExecute_true_outside_ShellOpen()
    {
        var appRoot = Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App");
        var scanned = 0;
        var offences = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(UnusedPrivateMethodTests.IsAppCsPath)
            .Select(path => (Rel: Path.GetRelativePath(appRoot, path).Replace('\\', '/'), Path: path))
            .Where(f => { scanned++; return !AllowList.Contains(f.Rel, StringComparer.OrdinalIgnoreCase); })
            .SelectMany(f => FindHits(File.ReadAllText(f.Path)).Select(line => $"{f.Rel}({line})"))
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.True(scanned > 100, $"Scanned only {scanned} App .cs files; the scan root is wrong.");
        if (offences.Count > 0)
        {
            Assert.Fail(
                $"Found {offences.Count} inline Process.Start with UseShellExecute = true. Use "
                + "Kor.Operations.Shared.ShellOpen.Path(path) or ShellOpen.Explorer(arguments) instead:\n"
                + string.Join(Environment.NewLine, offences));
        }
    }

    [Fact]
    public void Every_allow_listed_file_exists_and_still_shell_executes()
    {
        var appRoot = Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App");
        foreach (var rel in AllowList)
        {
            var path = Path.Combine(appRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"Allow-listed file is gone: {rel}. Remove it from the list.");
            Assert.True(FindHits(File.ReadAllText(path)).Count > 0, $"{rel} no longer sets UseShellExecute = true. Remove it from the list.");
        }
    }

    [Fact]
    public void Detector_finds_single_and_multi_line_forms()
    {
        const string source = "a\nProcess.Start(new ProcessStartInfo(p) { UseShellExecute = true });\nb\n"
            + "Process.Start(new ProcessStartInfo\n{\n    FileName = url,\n    UseShellExecute=true,\n});\n"
            + "new ProcessStartInfo(x) { UseShellExecute = false };\n";
        Assert.Equal(new[] { 2, 7 }, FindHits(source));
    }

    [Fact]
    public void Path_start_info_shell_opens_the_path_with_nothing_else_set()
    {
        var psi = ShellOpen.PathStartInfo(@"C:\x\report.xlsx");
        Assert.Equal(@"C:\x\report.xlsx", psi.FileName);
        Assert.True(psi.UseShellExecute);
        Assert.Equal("", psi.Arguments);
        Assert.Equal("", psi.Verb);
        Assert.Equal("", psi.WorkingDirectory);
    }

    [Fact]
    public void Explorer_start_info_runs_explorer_with_the_arguments_as_written()
    {
        var psi = ShellOpen.ExplorerStartInfo("/select,\"C:\\x\\a b.pdf\"");
        Assert.Equal("explorer.exe", psi.FileName);
        Assert.Equal("/select,\"C:\\x\\a b.pdf\"", psi.Arguments);
        Assert.True(psi.UseShellExecute);
        Assert.Equal("", psi.Verb);
    }

    private static System.Collections.Generic.List<int> FindHits(string source)
    {
        var text = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        return ShellExecuteTrue.Matches(text)
            .Select(m => 1 + text.AsSpan(0, m.Index).Count('\n'))
            .ToList();
    }
}

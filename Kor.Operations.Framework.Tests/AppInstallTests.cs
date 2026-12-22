using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 10473: kor app-install (<see cref="AppInstall"/>), the copy step of tools/release-kor-ops-app-local.ps1, on made-up packages
/// and a made-up target laid out like the install folder. COVERS: what the release did not install survives, file and folder; a file
/// of the last release that the new one lacks goes, with its folder only when that is empty; no list deletes nothing; a bad list, a
/// bad path in it, a junction, and a package holding kor\ or cli\ refuse before anything is copied or deleted; the app's own files
/// are replaced; runtime leavings are neither copied nor listed; a run stopped part-way leaves a list from which the next one
/// finishes. DOES NOT COVER: the script around the verb, the real install folder, or an app that is running. A same-class fault it
/// would NOT catch: a package that carries a file of the same name as somebody else's file in the target (it is replaced).
/// </summary>
public sealed class AppInstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kor-app-install-test").FullName;
    private string Stage => Path.Combine(_root, "stage");
    private string Target => Path.Combine(_root, "target");
    private string ListPath => Path.Combine(Target, AppInstall.ListName);

    public AppInstallTests()
    {
        Package(("Kor.Operations.App.exe", "exe 1"), ("Kor.Operations.App.dll", "dll 1"), (@"Assets\logo.png", "logo"));
        foreach (var (path, text) in Others) Put(Target, path, text);
    }

    public void Dispose()
    {
        // a junction is removed as a link first, so the recursive delete never goes through it
        foreach (var d in Directory.EnumerateDirectories(Target)) if (File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(d);
        foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private static readonly (string Path, string Text)[] Others =
    {
        (@"kor\kor.exe", "every hook runs from here"), (@"cli\netops.exe", "netops"), ("push-exceptions.txt", "exceptions"), ("archmap.exe", "archmap"),
        ("Kor.Operations.App.dll.config.bak_20261208_1238", "backup"), (@"Brochures\one.pdf", "brochure"), (@"Kor.Operations.App.exe.WebView2\EBWebView\Local State", "state"),
    };

    private static void Put(string folder, string path, string text)
    {
        var full = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Package(params (string Path, string Text)[] files)
    {
        if (Directory.Exists(Stage)) Directory.Delete(Stage, recursive: true);
        foreach (var (path, text) in files) Put(Stage, path, text);
    }

    private (int Exit, string Text) Install()
    {
        var text = new StringWriter();
        return (AppInstall.Run(Stage, Target, text), text.ToString());
    }

    private void Installed()
    {
        var (exit, text) = Install();
        Assert.True(exit == 0, text);
    }

    private string? Read(string path) => File.Exists(Path.Combine(Target, path)) ? File.ReadAllText(Path.Combine(Target, path)) : null;
    private void OthersAreThere() { foreach (var (path, text) in Others) Assert.True(Read(path) == text, $"{path} was deleted or changed"); }
    private void WriteList(params string[] files) => File.WriteAllText(ListPath, JsonSerializer.Serialize(new { schema = 1, files }));
    private string[] Listed() => JsonDocument.Parse(File.ReadAllText(ListPath)).RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToArray();

    /// <summary>Every path under the target with its text: equal before and after means nothing was copied, changed or deleted.</summary>
    private string Snapshot() => string.Join("\n", Directory.EnumerateFiles(Target, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + " = " + File.ReadAllText(f)));

    private void RefusesUntouched(string reason)
    {
        var before = Snapshot();
        var (exit, text) = Install();
        Assert.True(before == Snapshot(), "the target was changed: " + text);
        Assert.Equal(1, exit);
        Assert.Contains("REFUSED", text);
        Assert.Contains(reason, text);
    }

    [Fact]
    public void WhatTheReleaseDidNotInstallSurvives_OnTheFirstRunAndTheNext()
    {
        Installed();
        OthersAreThere();
        Package(("Kor.Operations.App.exe", "exe 2"));
        Installed();
        OthersAreThere();
    }

    [Fact]
    public void AFileOfTheLastReleaseGoneFromTheNewOneIsRemoved_ItsFolderOnlyWhenEmpty()
    {
        Package(("Kor.Operations.App.exe", "exe 1"), ("Old.dll", "old"), (@"OldFolder\Deep\a.dll", "a"), (@"Shared\b.dll", "b"));
        Installed();
        Put(Target, @"Shared\somebody.txt", "not ours");
        File.SetAttributes(Path.Combine(Target, "Old.dll"), FileAttributes.ReadOnly);
        Package(("Kor.Operations.App.exe", "exe 2"));
        Installed();
        Assert.Null(Read("Old.dll"));
        Assert.False(Directory.Exists(Path.Combine(Target, "OldFolder")));
        Assert.Null(Read(@"Shared\b.dll"));
        Assert.Equal("not ours", Read(@"Shared\somebody.txt"));
        Assert.Equal(new[] { "Kor.Operations.App.exe" }, Listed());
        OthersAreThere();
    }

    [Fact]
    public void NoListMeansNothingIsDeleted()
    {
        Put(Target, "Stale.dll", "from a release before the list");
        Installed();
        Assert.Equal("from a release before the list", Read("Stale.dll"));
        Assert.Equal("exe 1", Read("Kor.Operations.App.exe"));
        Assert.DoesNotContain("Stale.dll", Listed());
    }

    [Fact]
    public void TheAppsOwnFilesAreReplaced_AndNoOldCopyStays()
    {
        Put(Target, "Kor.Operations.App.dll", "from a release before the list");
        Installed();
        Assert.Equal("dll 1", Read("Kor.Operations.App.dll"));
        File.SetAttributes(Path.Combine(Target, "Kor.Operations.App.dll"), FileAttributes.ReadOnly);
        Package(("Kor.Operations.App.exe", "exe 2"), ("Kor.Operations.App.dll", "dll 2"), (@"Assets\logo.png", "logo"));
        Installed();
        Assert.Equal(("exe 2", "dll 2", "logo"), (Read("Kor.Operations.App.exe"), Read("Kor.Operations.App.dll"), Read(@"Assets\logo.png")));
        Assert.Empty(Directory.EnumerateFiles(Target, "*.old-*", SearchOption.AllDirectories));
        Assert.Equal(3, Listed().Length);
    }

    [Theory]
    [InlineData(@"..\outside.txt")] [InlineData(@"Assets\..\..\outside.txt")] [InlineData(@"..\target-beside\x.txt")] [InlineData(@"C:\Windows\x.txt")]
    [InlineData(@"C:x.txt")] [InlineData(@"\x.txt")] [InlineData(@"\\server\share\x.txt")] [InlineData("")] [InlineData(".")] [InlineData(@"Assets\..\push-exceptions.txt")]
    [InlineData("push-exceptions.txt.")] [InlineData("push-exceptions.txt:stream")] [InlineData(@"kor\kor.exe")] [InlineData("CLI/netops.exe")] [InlineData(@"Kor.Operations.App.exe.WebView2\EBWebView\Local State")]
    public void ABadPathInTheListRefusesTheWholeRun(string bad)
    {
        Put(_root, "outside.txt", "outside");
        Put(_root, @"target-beside\x.txt", "beside");
        Put(Target, "Stale.dll", "stale");
        WriteList("Stale.dll", bad);
        RefusesUntouched("in the list");
        Assert.True(File.Exists(Path.Combine(_root, "outside.txt")));
        Assert.True(File.Exists(Path.Combine(_root, "target-beside", "x.txt")));
    }

    [Theory]
    [InlineData("not json")] [InlineData("{}")] [InlineData("null")] [InlineData("{\"schema\":1,\"files\":[7]}")] [InlineData("{\"schema\":2,\"files\":[]}")]
    public void AListThatCannotBeReadRefuses_NotReadAsNoList(string text)
    {
        File.WriteAllText(ListPath, text);
        RefusesUntouched("list");
    }

    [Theory]
    [InlineData(@"kor\kor.exe")] [InlineData(@"CLI\netops.exe")] [InlineData(AppInstall.ListName)]
    public void APackageHoldingAnotherProductsFolderOrTheListRefuses(string path)
    {
        Put(Stage, path, "x");
        RefusesUntouched("the package holds");
    }

    [Fact]
    public void APackageWithoutTheAppRefuses()
    {
        Package(("readme.txt", "x"));
        RefusesUntouched("no Kor.Operations.App.exe");
    }

    [Fact]
    public void AJunctionInTheTargetIsNotFollowed()
    {
        var elsewhere = Path.Combine(_root, "elsewhere");
        Put(elsewhere, "logo.png", "somebody's");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(Target, "Assets")}\" \"{elsewhere}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        RefusesUntouched("link");                                    // the package would write through it
        Package(("Kor.Operations.App.exe", "exe 1"));
        WriteList(@"Assets\logo.png");
        RefusesUntouched("link");                                    // the list would delete through it
        Assert.Equal("somebody's", File.ReadAllText(Path.Combine(elsewhere, "logo.png")));
    }

    [Fact]
    public void WhatAnExeWroteInTheStageIsNeitherCopiedNorListed()
    {
        Put(Stage, @"Kor.Operations.App.exe.WebView2\EBWebView\Local State", "the stage's");
        Put(Stage, @"logs\app.txt", "log");
        Put(Stage, @"Assets\run.log", "log");
        Installed();
        OthersAreThere();
        Assert.Null(Read(@"logs\app.txt"));
        Assert.Null(Read(@"Assets\run.log"));
        Assert.Equal(new[] { @"Assets\logo.png", "Kor.Operations.App.dll", "Kor.Operations.App.exe" }, Listed().OrderBy(f => f, StringComparer.Ordinal));
    }

    [Fact]
    public void ARunStoppedPartWayDeletesNothing_AndTheNextOneFinishes()
    {
        Put(Stage, "Old.dll", "old");
        Installed();
        Package(("Kor.Operations.App.exe", "exe 2"), ("Kor.Operations.App.dll", "dll 2"), ("New.dll", "new"));
        using (File.Open(Path.Combine(Target, "Kor.Operations.App.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (exit, text) = Install();
            Assert.Equal(1, exit);
            Assert.Contains("STOPPED", text);
        }
        Assert.Equal("old", Read("Old.dll"));
        Assert.Contains("Old.dll", Listed());
        Assert.Contains("New.dll", Listed());
        Installed();
        Assert.Null(Read("Old.dll"));
        Assert.Null(Read(@"Assets\logo.png"));
        Assert.Equal(("exe 2", "dll 2", "new"), (Read("Kor.Operations.App.exe"), Read("Kor.Operations.App.dll"), Read("New.dll")));
        Assert.Empty(Directory.EnumerateFiles(Target, "*.old-*", SearchOption.AllDirectories));
        OthersAreThere();
    }

    [Fact]
    public void AnOldFileStillInUseStaysOnTheList_AndGoesNextTime()
    {
        Put(Stage, "Old.dll", "old");
        Installed();
        Package(("Kor.Operations.App.exe", "exe 2"));
        using (File.Open(Path.Combine(Target, "Old.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Installed();
            Assert.Contains("Old.dll", Listed());
        }
        Installed();
        Assert.Null(Read("Old.dll"));
        Assert.Equal(new[] { "Kor.Operations.App.exe" }, Listed());
    }
}

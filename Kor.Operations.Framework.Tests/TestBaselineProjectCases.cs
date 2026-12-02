using System.Xml.Linq;
using Kor.Operations.Framework.Proof;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Covers per-test assembly inference, case-insensitive baseline scope and ordinal test names using vstest-shaped XML.
/// Does not exercise SQL or establish coverage of tests absent from a run. Same-class miss: an assembly filename that
/// differs from its csproj or baseline Project beyond case still needs an explicit project override.
/// </summary>
public sealed class TestBaselineProjectCases : IDisposable
{
    private const string Project = "Kor.Operations.EngineeringTools.Core.Tests";
    private const string CodeBase = @"C:\VIsual Studio Projects\KOR.Drafter\Kor.Operations.EngineeringTools.Core.Tests\bin\Release\net8.0\Kor.Operations.EngineeringTools.Core.Tests.dll";
    private static readonly string Storage = CodeBase.ToLowerInvariant();
    private readonly BaselineFixture f = new();
    public void Dispose() => f.Dispose();

    private string Trx(params (string? Storage, string? CodeBase)[] assemblies)
    {
        var path = f.Trx(assemblies.Select((_, i) => ($"Known{i}", "Failed")).ToArray());
        var doc = XDocument.Load(path);
        XNamespace ns = doc.Root!.Name.Namespace;
        var tests = doc.Descendants(ns + "UnitTest").ToArray();
        for (var i = 0; i < tests.Length; i++)
        {
            tests[i].SetAttributeValue("storage", assemblies[i].Storage);
            if (assemblies[i].CodeBase is { } codeBase)
                tests[i].Add(new XElement(ns + "TestMethod", new XAttribute("codeBase", codeBase)));
        }
        doc.Save(path);
        return path;
    }

    [Fact]
    public void ReadTrxPrefersMixedCaseCodeBaseOverLowercaseStorage()
    {
        Assert.Equal(Project, TestDiff.ReadTrx(Trx((Storage, CodeBase))).Project);
    }

    [Fact]
    public void CompareFileWithoutProjectCountsReviewedFailuresFromVstestMetadata()
    {
        f.Seed("Known0", project: Project);
        f.Seed("Known1", project: Project);
        var r = f.Call<TestDiff.Result>("CompareFile", "R", "main",
            Trx((Storage, CodeBase), (Storage, CodeBase)), null, null);
        Assert.Equal(0, r.Exit);
        Assert.StartsWith("NO NEW FAILURES", r.Verdict);
        Assert.Equal($"reviewed baseline: R:main / {Project}", r.Lines[0]);
        Assert.Contains("  2 distinct test names; 2 failing; 2 reviewed allowances", r.Lines);
        Assert.DoesNotContain(r.Lines, l => l.StartsWith("  NEW FAILURE:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("r", "main", "P")]
    [InlineData("R", "MAIN", "P")]
    [InlineData("R", "main", "p")]
    public void CompareBaselineCountsScopeThatDiffersOnlyInCase(string repo, string line, string project)
    {
        f.Seed("Known");
        var run = TestDiff.ReadTrx(f.Trx(("Known", "Failed")));
        var r = TestDiff.CompareBaseline(run, repo, line, project,
            f.Memory.Baselines.Cast<TestBaselineRow>().ToArray(), Array.Empty<TestBaselineRow>());
        Assert.Equal(0, r.Exit);
        Assert.StartsWith("NO NEW FAILURES", r.Verdict);
        Assert.Contains("  1 distinct test names; 1 failing; 1 reviewed allowances", r.Lines);
    }

    [Theory]
    [InlineData("Other", "main", "P")]
    [InlineData("R", "other", "P")]
    [InlineData("R", "main", "Other")]
    public void CompareBaselineDoesNotBorrowFromAnotherScope(string repo, string line, string project)
    {
        f.Seed("Known");
        var run = TestDiff.ReadTrx(f.Trx(("Known", "Failed")));
        var r = TestDiff.CompareBaseline(run, repo, line, project,
            f.Memory.Baselines.Cast<TestBaselineRow>().ToArray(), Array.Empty<TestBaselineRow>());
        Assert.Equal(1, r.Exit);
        Assert.StartsWith("NEW FAILURES", r.Verdict);
        Assert.Contains("  NEW FAILURE: Known", r.Lines);
    }

    [Fact]
    public void FailingTestNameThatDiffersOnlyInCaseIsStillNew()
    {
        f.Seed("Known");
        var r = f.Compare(f.Trx(("known", "Failed")));
        Assert.Equal(1, r.Exit);
        Assert.StartsWith("NEW FAILURES", r.Verdict);
        Assert.Contains("  NEW FAILURE: known", r.Lines);
        Assert.Contains("  1 distinct test names; 1 failing; 1 reviewed allowances", r.Lines);
    }

    [Fact]
    public void ExplicitProjectInAnotherCaseCountsRowsAndKeepsItsSpelling()
    {
        f.Seed("Known0", project: Project);
        var explicitProject = Project.ToUpperInvariant();
        var r = f.Call<TestDiff.Result>("CompareFile", "R", "main",
            Trx((Storage, CodeBase)), explicitProject, null);
        Assert.Equal(0, r.Exit);
        Assert.StartsWith("NO NEW FAILURES", r.Verdict);
        Assert.Equal($"reviewed baseline: R:main / {explicitProject}", r.Lines[0]);
        Assert.Contains("  1 distinct test names; 1 failing; 1 reviewed allowances", r.Lines);
    }

    [Fact]
    public void MixedCodeBaseAndStorageOnlyTestsInferOneProjectIgnoringCase()
    {
        Assert.Equal(Project, TestDiff.ReadTrx(Trx((Storage, CodeBase), (Storage, null))).Project);
    }

    [Fact]
    public void StorageOnlyTestInAnotherAssemblyMakesMixedMetadataAmbiguous()
    {
        Assert.Null(TestDiff.ReadTrx(Trx((Storage, CodeBase), ("Other.Tests.dll", null))).Project);
    }

    [Fact]
    public void CodeBaseTakesPrecedenceEvenWhenStorageNamesAnotherAssembly()
    {
        Assert.Equal(Project, TestDiff.ReadTrx(Trx(("Other.Tests.dll", CodeBase))).Project);
    }

    [Fact]
    public void AbsentAssemblyMetadataLeavesProjectNull()
    {
        Assert.Null(TestDiff.ReadTrx(Trx((null, null))).Project);
    }

    [Fact]
    public void StorageOnlyMetadataStillInfersProject()
    {
        Assert.Equal(Project, TestDiff.ReadTrx(Trx((CodeBase, null))).Project);
    }
}

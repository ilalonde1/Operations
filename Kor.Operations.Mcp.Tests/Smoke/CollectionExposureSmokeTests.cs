#nullable enable
using Kor.Operations.Mcp.Smoke;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Smoke;

/// <summary>
/// Item 8 of the leftovers (row 10464, 21 Dec): get_collection_exposure no longer claims to match the Executive Summary tile
/// (A8, 17b3c141): its figure is firm-wide and its description says the answer must always say so. The smoke case expected
/// only the number, under the old name. COMPARES: that an expectation with required words finds them missing or present,
/// case ignored, and that one without asks for none; as source text, that the collection exposure case requires
/// "firm-wide", that the runner reports missing words, and that the tool still tells the model to say them.
/// DOES NOT COMPARE: the smoke run itself (it asks the model and is not run here), nor the ratio (read live by the calibrator).
/// A same-class fault it would NOT catch: another tool whose description requires words and whose smoke case does not.
/// </summary>
public sealed class CollectionExposureSmokeTests
{
    private static string Source(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Kor.Operations.Mcp.Smoke"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(path.Prepend(dir!.FullName).ToArray()));
    }

    [Fact]
    public void RequiredWords_AreMissed_OrFound_CaseIgnored()
    {
        string[] required = ["firm-wide"];
        Assert.Equal(new[] { "firm-wide" }, SmokeWords.Missing(required, "Our collection exposure ratio is 1.85."));
        Assert.Equal(new[] { "firm-wide" }, SmokeWords.Missing(required, null));
        Assert.Empty(SmokeWords.Missing(required, "Firm-wide, closed jobs included, collection exposure is 1.85."));
        Assert.Empty(SmokeWords.Missing([], "anything"));
        Assert.Contains("=> SmokeWords.Missing(RequiredWords, answer);", Source("Kor.Operations.Mcp.Smoke", "Calibrators", "ICalibrator.cs"));
    }

    [Fact]
    public void TheCollectionExposureCase_RequiresTheScope_TheToolSaysMustBeNamed()
    {
        var calibrator = Source("Kor.Operations.Mcp.Smoke", "Calibrators", "CollectionExposureCalibrator.cs");
        Assert.Contains("RequiredWords = ratio is null ? [\"firm-wide\", \"not\"] : [\"firm-wide\"],", calibrator);   // no ratio: the answer says why, never 0
        Assert.Contains("\"Collection exposure, firm-wide (closed jobs included)\"", calibrator);
        Assert.Contains("arTask.Result.FirmwideOutstandingCadEquiv / billedTask.Result.Billed90", calibrator);
        Assert.Contains("foreach (var words in expectation.WordsMissingFrom(call.Answer))", Source("Kor.Operations.Mcp.Smoke", "Program.cs"));
        var tool = Source("Kor.Operations.Mcp", "Tools", "CollectionExposureTool.cs");
        Assert.Contains("Always say 'firm-wide, closed jobs included' when quoting this ratio.", tool);
        Assert.DoesNotContain("by construction", tool.Split("public", 2)[1]);   // the claim of a match is only in the history comment
    }
}

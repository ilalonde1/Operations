using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

public sealed class MasterPublisherCatalogueTests
{
    [Theory]
    [InlineData("2026", "2024", "2024")]
    [InlineData("2026", "2026", "2024")]
    [InlineData("2024", null, "2024")]
    public void Publishing_cannot_silently_upgrade_or_guess_the_master_format(string running, string? source, string master)
        => Assert.Throws<InvalidOperationException>(() => MasterPublisher.RequireCompatibleRevitVersion(running, source, master));

    [Fact]
    public void Matching_file_and_running_Revit_versions_can_publish()
        => MasterPublisher.RequireCompatibleRevitVersion("2024", "2024", "2024");

    [Fact]
    public void GeneratedDetailsUseExistingCatalogueBindingsWithoutLegacyPrefixes()
    {
        var views = new Dictionary<long, string> { [12] = "TYPICAL FOUNDATION", [13] = "UNREVIEWED DETAIL" };
        var bindings = new[] {
            new CatalogueBindingRow("KOR-D-01004", "Foundation", "KOR-Standard-Details-R24.rvt", 12, "TYPICAL FOUNDATION"),
            new CatalogueBindingRow("KOR-D-01005", "Pending", "KOR-Standard-Details-R24.rvt", 13, "UNREVIEWED DETAIL") };
        var actual = MasterPublisher.ResolveDetailViews(views, new Dictionary<long, string>(), bindings);
        Assert.Equal(2, actual.Count);
        MasterPublisher.RequireApprovedDetails(new HashSet<string> { "KOR-D-01004" }, actual, "AUTHORING");
        Assert.Equal(13, Assert.Single(actual, x => x.DetailNumber != "KOR-D-01004").ViewId);
    }

    [Fact]
    public void MatchingElementIdInDifferentDrawingDoesNotCountAsTheApprovedDetail()
    {
        var actual = MasterPublisher.ResolveDetailViews(new Dictionary<long, string> { [12] = "OTHER DRAWING" },
            new Dictionary<long, string>(), new[] { new CatalogueBindingRow("KOR-D-01004", "Foundation", "R24.rvt", 12, "TYPICAL FOUNDATION") });
        var error = Assert.Throws<InvalidOperationException>(() => MasterPublisher.RequireApprovedDetails(
            new HashSet<string> { "KOR-D-01004" }, actual, "AUTHORING"));
        Assert.Contains("KOR-D-01004", error.Message);
        Assert.Contains("MASTER was not replaced", error.Message);
    }

    [Fact]
    public void ExistingPrefixBasedDetailsRemainSupported()
    {
        var actual = MasterPublisher.ResolveDetailViews(new Dictionary<long, string> { [12] = "Foundation" },
            new Dictionary<long, string> { [12] = "KOR-D-00012" }, Array.Empty<CatalogueBindingRow>());
        Assert.Equal("KOR-D-00012", Assert.Single(actual).DetailNumber);
    }

    [LivePublishCheck]
    public async Task ExistingPublisherBuildsApprovedModelInAnExplicitTestDestination()
    {
        var source = Environment.GetEnvironmentVariable("KOR_PUBLISH_CHECK_SOURCE")!;
        var output = Environment.GetEnvironmentVariable("KOR_PUBLISH_CHECK_OUTPUT")!;
        var bridgeRoot = Environment.GetEnvironmentVariable("KOR_PUBLISH_CHECK_BRIDGE")!;
        Assert.Contains("standard-details-check-", output, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(source, output);
        var repository = new KorStandardsReadRepository(Environment.GetEnvironmentVariable("KOR_ENGINEERINGTOOLS_STANDARDSDB")!);
        // Read the real catalogue and exercise the existing publisher against a disposable RVT destination.
        // No promoter is supplied: this check cannot write artwork or approvals to the office database.
        var publisher = new MasterPublisher(new DrafterBridgeClient(bridgeRoot), repository,
            new StandardDetailsMasterPublishOptions(source, output, bridgeRoot));
        var result = await publisher.PublishAsync(TimeSpan.FromMinutes(2), "read-only catalogue verification", allowPdfCaptureFailures: true);
        Assert.True(result.Verified);
        Assert.Empty(result.ApprovedMissingFromAuthoring);
        Assert.NotEmpty(result.RemovedViews);
        Assert.False(result.PdfCaptureComplete);
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "kor-standard-details-live", "publish-model-check.txt"), summary);
    }
}

internal sealed class LivePublishCheckAttribute : FactAttribute
{
    public LivePublishCheckAttribute()
    {
        if (new[] { "KOR_PUBLISH_CHECK_SOURCE", "KOR_PUBLISH_CHECK_OUTPUT", "KOR_PUBLISH_CHECK_BRIDGE" }
            .Any(name => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))))
            Skip = "Requires explicit source, disposable output and live Revit bridge; never targets the office master.";
    }
}

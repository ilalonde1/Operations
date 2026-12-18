#nullable enable
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// F16 (audit 18 Dec), Reconcile's half: DetailReconciler.Compare on a snapshot built by hand (no Revit).
/// COVERS: a detail drawn as a legend is found and reported apart, never as missing or as a difference; a case-only or
/// trailing-space rename is a rename (the publish's exact rule); a bound view whose View Prefix is another detail's number is a
/// finding; a clean drafting view still agrees.
/// DOES NOT COVER: the bridge read of the views (AddDetailAuthoringFileTests), the palette's own legend rule (KOR.RevitTools).
/// A same-class fault it would NOT catch: a legend whose Kind the connector reports under another word than "Legend".
/// </summary>
public sealed class DetailReconcilerRulesTests
{
    private const string Master = "KOR-Standard-Details-R24.rvt";

    private static ModelViewSnapshot Snapshot(params ViewInModel[] views) => new("KOR-Standard-Details-Authoring-R24.rvt", Master, views);

    [Fact]
    public void A_legend_detail_is_reported_apart_and_is_not_a_difference()
    {
        var report = DetailReconciler.Compare(
            Snapshot(new ViewInModel(10, "TYPICAL", "DraftingView", "", false), new ViewInModel(20, "NELSON LEGEND", "Legend", "", false)),
            new[]
            {
                new CatalogueBindingRow("KOR-D-00001", "Typical", Master, 10, "TYPICAL"),
                new CatalogueBindingRow("KOR-D-00002", "Nelson studs", Master, 20, "NELSON LEGEND"),
            });

        Assert.True(report.IsClean);
        Assert.Empty(report.ViewMissingFromModel);
        Assert.Contains("Legend: found in the model and not a difference, but drafters cannot place a legend from KOR Details (it is used on sheets) (1):", report.ToText());
        Assert.Contains("  - KOR-D-00002 — Nelson studs (legend \"NELSON LEGEND\")", report.ToText());
    }

    [Theory]
    [InlineData("Typical")]
    [InlineData("TYPICAL ")]
    public void A_case_or_space_only_rename_is_a_rename(string inModel)
    {
        var report = DetailReconciler.Compare(Snapshot(new ViewInModel(10, inModel, "DraftingView", "", false)),
            new[] { new CatalogueBindingRow("KOR-D-00001", "Typical", Master, 10, "TYPICAL") });

        Assert.False(report.IsClean);
        Assert.Equal($"KOR-D-00001: catalogue says \"TYPICAL\", model says \"{inModel}\"", Assert.Single(report.ViewRenamed));
    }

    [Fact]
    public void A_bound_view_carrying_another_details_number_is_a_finding()
    {
        var report = DetailReconciler.Compare(Snapshot(new ViewInModel(10, "TYPICAL", "DraftingView", "KOR-D-00009", false)),
            new[] { new CatalogueBindingRow("KOR-D-00001", "Typical", Master, 10, "TYPICAL") });

        Assert.Equal(1, report.FindingCount);
        Assert.Contains("View carrying another detail's number, which stops a publish (1):", report.ToText());
        Assert.Contains("KOR-D-00001: its view \"TYPICAL\" (10) carries KOR-D-00009", report.ToText());
    }

    [Fact]
    public void A_drafting_view_bound_as_recorded_still_agrees()
    {
        var report = DetailReconciler.Compare(Snapshot(new ViewInModel(10, "TYPICAL", "DraftingView", "KOR-D-00001", false)),
            new[] { new CatalogueBindingRow("KOR-D-00001", "Typical", Master, 10, "TYPICAL") });

        Assert.True(report.IsClean);
        Assert.DoesNotContain("Legend", report.ToText());
    }
}

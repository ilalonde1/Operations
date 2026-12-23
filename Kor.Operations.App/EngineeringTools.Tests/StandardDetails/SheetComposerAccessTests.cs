using System;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Covers the composer's one output (Create PDF sheet) and its hint, the count of details on the sheet, a PDF with no
/// sheet number, and that the composer can no longer write a Revit file: no "Save to master" / "Open saved sheet" in the
/// window, and no newsheet / placeview / setscale / savedoc / delete verb anywhere in the composer's bridge code (removed 8 Dec 2026;
/// the MASTER is built only by Publish to Master from the office sets).
/// Does not cover: role lookup, WPF events, AUTHORING occupancy.
/// A same-class fault this would not catch: a Revit write reached through another class the window calls (the check reads
/// SheetComposer.cs and the composer window only), or a verb built at run time rather than written as a literal.
/// </summary>
public sealed class SheetComposerAccessTests
{
    [Theory]
    //          busy   hasName  details  pdf
    [InlineData(false, true,    1,       true)]
    [InlineData(true,  true,    1,       false)]
    [InlineData(false, false,   1,       false)]
    [InlineData(true,  false,   1,       false)]
    // Row 10472: and a detail on the sheet. The count is always given (ledger row 37: a default of 1 let this rule go untested).
    [InlineData(false, true,    0,       false)]
    [InlineData(false, true,    12,      true)]
    public void Create_pdf_sheet_needs_a_name_a_detail_and_an_idle_window(bool busy, bool hasSheetName, int placements, bool enabled)
        => Assert.Equal(enabled, SheetComposerWindow.CanCreatePdfSheet(busy, hasSheetName, placements));

    [Theory]
    // A disabled button must always be accompanied by the reason. Jim hit exactly the second row on
    // 2026-09-09: three details placed, no name, every button greyed and nothing saying why.
    [InlineData(false, false, 0, "Create PDF sheet needs a sheet name and a detail.")]
    [InlineData(false, false, 3, "Create PDF sheet needs a sheet name.")]
    [InlineData(false, true, 0, "Create PDF sheet needs a detail on the sheet.")]
    [InlineData(false, true, 2, "Create PDF sheet: this page only, no set needed.")]
    [InlineData(true, true, 2, "Working…")]
    public void A_blocked_action_says_what_is_missing(bool busy, bool hasName, int placements, string expected)
        => Assert.Equal(expected, SheetComposerWindow.DescribeActionState(busy, hasName, placements));

    [Fact]
    public void Fit_layout_says_why_it_is_greyed_by_one_rule()
    {
        // Ledger row 30: the rule is written once (SetFrame had its own copy, without the empty sheet's reason).
        Assert.Equal("No detail on this sheet to arrange.", SheetComposerWindow.FitLayoutTip(office: false, placements: 0));
        Assert.Equal("Arrange the sheet's details evenly in the drawing area.", SheetComposerWindow.FitLayoutTip(office: false, placements: 2));
        Assert.Equal(SheetComposerWindow.OfficeKeepsItsLayout, SheetComposerWindow.FitLayoutTip(office: true, placements: 0));
        Assert.Equal(SheetComposerWindow.OfficeKeepsItsLayout, SheetComposerWindow.FitLayoutTip(office: true, placements: 5));
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.App", "StandardDetails", "SheetComposerWindow.xaml.cs"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, "FitLayoutButton\\.ToolTip\\s*="));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, "FitLayoutButton\\.IsEnabled\\s*="));
    }

    [Fact]
    public void Create_pdf_sheet_says_when_the_project_number_is_what_it_still_needs()
    {
        // Ian 22 Dec (Griffin 3.1): a PDF needs the Project # too; a missing name or detail is said first, as before.
        Assert.Equal("Create PDF sheet needs the Project #.", SheetComposerWindow.DescribeActionState(false, true, 2, needsProjectNumber: true));
        Assert.Equal("Create PDF sheet needs a sheet name.", SheetComposerWindow.DescribeActionState(false, false, 2, needsProjectNumber: true));
        Assert.Equal("Enter the Project # first.", CustomPdfSheetComposer.ProjectNumberFirst);
    }

    [Fact]
    public void The_count_beside_the_heading_counts_the_details_on_the_sheet()
        => Assert.Equal("12 details", SheetComposerWindow.PlacementSummary(12));

    // Polish items 15 and 18: "1 detail", never "detail(s)"; a search's matches are counted as matches, of what was loaded when that is known.
    [Theory]
    [InlineData(1, null, false, "1 detail", "1 approved detail loaded.")]
    [InlineData(572, null, false, "572 details", "572 approved details loaded.")]
    [InlineData(1, 572, true, "1 detail", "Matches: 1 of 572 approved details.")]
    [InlineData(3, 572, true, "3 details", "Matches: 3 of 572 approved details.")]
    [InlineData(1, null, true, "1 detail", "Matches: 1 approved detail.")]
    public void Counts_say_one_detail_or_n_details_and_a_search_says_how_many_match(int n, int? loaded, bool filtered, string onSheet, string listed)
    {
        Assert.Equal(onSheet, SheetComposerWindow.PlacementSummary(n));
        Assert.Equal(listed, SheetComposerWindow.ListedSummary(n, loaded, filtered));
    }

    [Fact]
    public void The_composer_writes_no_revit_file()
    {
        var folder = Path.Combine(RepoRoot(), "Kor.Operations.App", "StandardDetails");
        var composer = File.ReadAllText(Path.Combine(folder, "SheetComposer.cs"));
        var window = File.ReadAllText(Path.Combine(folder, "SheetComposerWindow.xaml.cs"));
        var xaml = File.ReadAllText(Path.Combine(folder, "SheetComposerWindow.xaml"));

        // Any spelling of the verb as a string literal, not only "verb = ...": the bridge takes the verb as a string.
        foreach (var verb in new[] { "newsheet", "placeview", "setscale", "savedoc", "delete" })
        {
            Assert.DoesNotContain("\"" + verb + "\"", composer + window, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("ComposeAsync(", composer + window, StringComparison.Ordinal);
        Assert.DoesNotContain("Save_Click", window + xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Content=\"Save to master\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Content=\"Open saved sheet\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sheets_pdf_accepts_an_empty_sheet_number()
    {
        var spec = new CustomSheetSpec(914.4, 609.6, "", "Typical details", "member",
            new DateTime(2026, 9, 7, 0, 0, 0, DateTimeKind.Utc),
            new[] { new CustomSheetPlacementSpec("KOR-D-00001", null, 20, 20, 155, 100) });

        Assert.NotEmpty(CustomPdfSheetComposer.Build(spec));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Kor.Operations.App", "StandardDetails"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("The Operations repository root was not found above " + AppContext.BaseDirectory);
    }
}

using System;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Covers the composer's one output (Create PDF sheet) and its hint, the count under the canvas, a personal PDF with no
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
    //          busy   hasName  pdf
    [InlineData(false, true,    true)]
    [InlineData(true,  true,    false)]
    [InlineData(false, false,   false)]
    [InlineData(true,  false,   false)]
    public void Create_pdf_sheet_needs_a_name_and_an_idle_window(bool busy, bool hasSheetName, bool enabled)
        => Assert.Equal(enabled, SheetComposerWindow.CanCreatePdfSheet(busy, hasSheetName));

    [Theory]
    // A disabled button must always be accompanied by the reason. Jim hit exactly the second row on
    // 2026-09-09: three details placed, no name, every button greyed and nothing saying why.
    [InlineData(false, false, 0, "Add details to the sheet, then give it a name.")]
    [InlineData(false, false, 3, "Give the sheet a name to create a PDF.")]
    [InlineData(false, true, 0, "Add at least one detail to the sheet.")]
    [InlineData(false, true, 2, "Ready. Create PDF sheet makes the PDF for the drafter.")]
    [InlineData(true, true, 2, "Working…")]
    public void A_blocked_action_says_what_is_missing(bool busy, bool hasName, int placements, string expected)
        => Assert.Equal(expected, SheetComposerWindow.DescribeActionState(busy, hasName, placements));

    [Fact]
    public void The_count_under_the_canvas_says_the_details_are_on_the_sheet()
        => Assert.Equal("12 detail(s) on this sheet", SheetComposerWindow.PlacementSummary(12));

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
    public void Personal_pdf_accepts_an_empty_sheet_number()
    {
        var spec = new CustomSheetSpec(914.4, 609.6, "", "Personal details", "member",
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

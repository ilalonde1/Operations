#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Tick and go (Jim, 16 Dec: 5-058). Covers: ticks keep their order, whatever is read again; the words on the bar; the PDF of
/// ticked items is the drawings only, in the order ticked, each at its own size, a sheet exactly as it is stored, and a missing or
/// unreadable one is a page that says so. Does not cover: the window (StandardDetailsEngineerWalkTests.Tick_and_go clicks it on the
/// real catalogue). A same-class fault it would NOT catch: a stored sheet that is rotated, or has notes on it, losing that.
/// </summary>
public sealed class StandardDetailsPicksTests
{
    /// <summary>F11 (audit 18 Dec): Make PDF reads both tabs again; a pick retired since it was ticked (or moved to the other tab) is
    /// left out, the rest keep their order.</summary>
    [Fact]
    public void Make_PDF_keeps_only_the_picks_the_catalogue_still_lists_on_their_tab()
    {
        var picked = new[] { ("KOR-D-3", false), ("KOR-D-9", false), ("KOR-D-S1", true), ("KOR-D-1", false), ("KOR-D-S2", true) };

        var (keep, gone) = StandardDetailsWindow.StillListed(picked,
            details: new[] { "kor-d-1", "KOR-D-3", "KOR-D-S2" }, // KOR-D-9 retired; KOR-D-S2 is a detail now, not a sheet
            sheets: new[] { "KOR-D-S1" });

        Assert.Equal(new[] { "KOR-D-3", "KOR-D-S1", "KOR-D-1" }, keep);
        Assert.Equal(new[] { "KOR-D-9", "KOR-D-S2" }, gone);
    }

    private static PaletteDetailRow Sheet(string number, string title, DateTime? captured, string? status = null)
        => new(number, title, "General", "sheet", true, "D1", "human-confirmed", true, false, 1, captured, status);

    /// <summary>Build 1 (#156970): a named sheet group keeps the picked sheets in pick order as they were; picked again, a sheet that left
    /// the Sheets list is named and not picked, and one whose title, drawing or review status changed says what changed. Kept in the
    /// person's view file: the group survives that file's JSON round trip.</summary>
    [Fact]
    public void A_sheet_group_picks_its_sheets_again_and_names_the_ones_that_left_or_changed()
    {
        var at = new DateTime(2026, 12, 10, 21, 0, 0, DateTimeKind.Utc);
        var saved = SheetGroups.Snapshot(new[] { "KOR-D-S3", "KOR-D-S9", "KOR-D-S1", "KOR-D-S2" },
            new[] { Sheet("KOR-D-S1", "TYPICAL", at), Sheet("KOR-D-S2", "WALLS", at, "Approved"), Sheet("KOR-D-S3", "SLABS", at), Sheet("KOR-D-S4", "OTHER", at) });
        Assert.Equal(new[] { "KOR-D-S3", "KOR-D-S1", "KOR-D-S2" }, saved.Select(s => s.Number)); // KOR-D-S9 was not listed: not saved

        var file = new StandardDetailsView { SheetGroups = { ["Tower D"] = saved } };
        var back = System.Text.Json.JsonSerializer.Deserialize<StandardDetailsView>(System.Text.Json.JsonSerializer.Serialize(file))!;
        Assert.Equal(saved, back.SheetGroups["Tower D"]);

        var (keep, gone, changed) = SheetGroups.Compare(back.SheetGroups["Tower D"],
            new[] { Sheet("kor-d-s1", "TYPICAL DETAILS", at.AddDays(5)), Sheet("KOR-D-S2", "WALLS", at, "Rejected") });
        Assert.Equal(new[] { "kor-d-s1", "KOR-D-S2" }, keep);
        Assert.Equal(new[] { "KOR-D-S3 — SLABS" }, gone);
        Assert.Equal(new[]
        {
            "kor-d-s1: its title is now \"TYPICAL DETAILS\" (was \"TYPICAL\"); its drawing was captured again on 2026-12-15",
            "KOR-D-S2: it is now Rejected (was Approved)",
        }, changed);
        Assert.Equal("Sheet group \"Tower D\":\n\nNo longer in the Sheets list, so not picked (1):\n- KOR-D-S3 — SLABS\n\n"
            + "Changed since the group was saved (2), picked as they are now:\n- " + changed[0] + "\n- " + changed[1],
            SheetGroups.LoadNote("Tower D", gone, changed));

        var (same, none, unchanged) = SheetGroups.Compare(saved, new[] { Sheet("KOR-D-S1", "TYPICAL", at), Sheet("KOR-D-S2", "WALLS", at, "Approved"), Sheet("KOR-D-S3", "SLABS", at) });
        Assert.Equal(3, same.Count);
        Assert.Null(SheetGroups.LoadNote("Tower D", none, unchanged));
    }

    [Fact]
    public void Ticks_keep_their_order_and_take_what_is_read_again()
    {
        var picks = new PickList<string>();
        foreach (var number in new[] { "KOR-D-3", "KOR-D-1", "KOR-D-2" }) picks.Set(number, number, true);
        picks.Set("KOR-D-3", "again", true); // already ticked
        Assert.Equal(new[] { "KOR-D-3", "KOR-D-1", "KOR-D-2" }, picks.InOrder);

        picks.Refresh("kor-d-1", "new title");
        picks.Refresh("KOR-D-9", "not ticked");
        Assert.Equal(new[] { "KOR-D-3", "new title", "KOR-D-2" }, picks.InOrder);

        picks.Set("kor-d-3", "", false);
        Assert.False(picks.Contains("KOR-D-3"));
        picks.Set("KOR-D-3", "last now", true);
        Assert.Equal(new[] { "new title", "KOR-D-2", "last now" }, picks.InOrder);

        picks.Clear();
        Assert.Equal(0, picks.Count);
        Assert.Empty(picks.InOrder);
    }

    /// <summary>Row 10472 (W2 item 0): two browsers of one session (the window's list and the composer's Find details) hold their own
    /// rows of the same detail. A tick on either is a tick on both, the window hears of a person's tick (Ticked) but not of its own
    /// bookkeeping (Set, Clear), and every change says which number changed (Changed) so a browser re-reads that box. Covers the
    /// shared store only: no DetailsBrowser is built, so the boxes re-read on Changed (DetailsBrowser.Watch) are not covered here -
    /// StandardDetailsEngineerWalkTests.Tick_and_go clears the ticks on the real window and finds no box still ticked. A same-class
    /// fault it would NOT catch: a browser that is never shown (no Loaded) and so never watches the session.</summary>
    [Fact]
    public void Two_browsers_of_one_session_share_their_ticks()
    {
        var session = new DetailsBrowserSession();
        var inWindow = new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "KOR-D-00001" };
        var inComposer = new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "kor-d-00001" };
        var ticked = new System.Collections.Generic.List<string>();
        var changed = new System.Collections.Generic.List<string?>();
        session.Picks.Ticked += (row, on) => ticked.Add($"{row.DetailNumber} {on}");
        session.Picks.Changed += number => changed.Add(number);

        inComposer.IsPicked = true;
        Assert.True(inWindow.IsPicked);
        inWindow.IsPicked = false;
        Assert.False(inComposer.IsPicked);
        Assert.Equal(new[] { "kor-d-00001 True", "KOR-D-00001 False" }, ticked);

        session.Picks.Set("KOR-D-00002", new DocumentRow { DetailNumber = "KOR-D-00002" }, true);
        session.Picks.Clear();
        Assert.Equal(2, ticked.Count); // the window's own changes are not a person's ticks
        Assert.Equal(new[] { "kor-d-00001", "KOR-D-00001", "KOR-D-00002", null }, changed);
        Assert.False(new DocumentRow { DetailNumber = "KOR-D-00001" }.IsPicked); // a part or an old record joins no picks
    }

    /// <summary>Row 10472 W2 item 1: a collection's box shows all, some or none of it ticked; its Open PDF takes the whole collection from
    /// the catalogue in the list's order, whatever is filtered, and says that no whole-set PDF is kept.</summary>
    [Fact]
    public void A_collection_ticks_whole_and_opens_whole()
    {
        Assert.Equal(false, DetailsBrowser.GroupTickState(Array.Empty<bool>()));
        Assert.Equal(false, DetailsBrowser.GroupTickState(new[] { false, false }));
        Assert.Null(DetailsBrowser.GroupTickState(new[] { true, false }));
        Assert.Equal(true, DetailsBrowser.GroupTickState(new[] { true, true }));

        PaletteDetailRow Sheet(string number, string group, bool isSheet = true) => new(number, number + " T", "Concrete", "sheet", isSheet, group, "", false, false, 1);
        var catalogue = new[] { Sheet("D-1", "Concrete tower - D"), Sheet("E-1", "Concrete tower - E"), Sheet("D-2", "Concrete tower - D"), Sheet("X", "Concrete tower - D", isSheet: false), Sheet("U-1", "") };
        Assert.Equal(new[] { "D-1", "D-2" }, StandardDetailsWindow.CollectionSheets(catalogue, "concrete tower - d").Select(x => x.DetailNumber));
        Assert.Equal(new[] { "U-1" }, StandardDetailsWindow.CollectionSheets(catalogue, "Uncollected").Select(x => x.DetailNumber));
        Assert.Equal("Wood Frame: no PDF of the whole set is kept, so it was made from its 9 sheets, in order.", StandardDetailsWindow.CollectionPdfNote("Wood Frame", 9));
    }

    /// <summary>Polish item 6: clearing a search puts back the collections open before it, and keeps what the person opened or closed
    /// during it (the latest choice wins). Item 13: "..." holds Export to CAD only, and only where the row cannot hold it; Open PDF never
    /// folds. Item 1: the discipline column needs a list wider than the least one (470) at 1060.
    /// Not covered here: the live window's own wiring of these (the walks render it).</summary>
    [Fact]
    public void A_cleared_search_keeps_the_persons_groups_and_the_row_folds_only_export_to_cad()
    {
        var before = new[] { "Concrete tower - D", "Wood frame - E1" };
        var during = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) { ["Concrete tower - E"] = true, ["wood frame - e1"] = false };
        Assert.Equal(new[] { "Concrete tower - D", "Concrete tower - E" }, DetailsBrowser.AfterSearch(before, during).OrderBy(x => x));
        Assert.Equal(before, DetailsBrowser.AfterSearch(before, new Dictionary<string, bool>()).OrderBy(x => x));

        Assert.False(StandardDetailsWindow.FoldsExportCad(exportCadShown: false, room: 200, openPdf: 108, decide: 224)); // nothing to fold: no lone "..."
        Assert.False(StandardDetailsWindow.FoldsExportCad(true, room: 0, openPdf: 108, decide: 224)); // a row not measured yet
        Assert.False(StandardDetailsWindow.FoldsExportCad(true, room: 487, openPdf: 108, decide: 224));
        Assert.True(StandardDetailsWindow.FoldsExportCad(true, room: 400, openPdf: 108, decide: 224));

        Assert.True(StandardDetailsWindow.WidthWithDiscipline(142) > 470); // at the least width the number keeps its line, the discipline goes
    }

    /// <summary>Cold look 21 Dec: the count over the list breaks only between its parts, never inside one, and no line starts with a dot.</summary>
    [Fact]
    public void The_count_breaks_only_between_its_parts()
    {
        var shown = StandardDetailsWindow.BreaksOnlyBetween("57 sheets  ·  5 collections  ·  0 approved");
        Assert.Equal("57\u00A0sheets\u00A0\u00A0·  5\u00A0collections\u00A0\u00A0·\u00A0\u00A00\u00A0approved", shown);
        Assert.Equal("No details", StandardDetailsWindow.BreaksOnlyBetween("No details").Replace('\u00A0', ' '));
        Assert.Equal(new[] { 64.0, 64.0, 96.0, 96.0 }, new[] { 100.0, 300.0, 410.0, 900.0 }.Select(StandardDetailsWindow.ChipStripHeight));
    }

    /// <summary>Row 10472 W2 item 4: the first mark is where it starts; the list is read again only when the mark moves, once a move.</summary>
    [Fact]
    public void The_list_is_read_again_only_when_the_catalogue_moves()
    {
        var watch = new CatalogueWatch();
        Assert.False(watch.Moved(null));            // not read: nothing known, nothing due
        Assert.False(watch.Moved("100480|31|-18")); // where it starts
        Assert.False(watch.Moved("100480|31|-18"));
        Assert.False(watch.Moved(null));            // a failed read changes nothing
        Assert.True(watch.Moved("100493|31|-18"));  // a publish wrote the catalogue history
        Assert.False(watch.Moved("100493|31|-18"));
        Assert.True(watch.Moved("100493|77|-18"));  // a decision
        watch.Unsee();                              // its re-read failed
        Assert.True(watch.Moved("100493|77|-18"));  // so the next read sees the move again
        Assert.False(watch.Moved("100493|77|-18"));
    }

    [Theory]
    [InlineData(4, 0, "4 details picked")]
    [InlineData(3, 1, "3 details, 1 sheet picked")]
    [InlineData(0, 2, "2 sheets picked")]
    public void The_bar_counts_details_and_sheets(int details, int sheets, string says) => Assert.Equal(says, StandardDetailsWindow.PickedText(details, sheets));

    [Theory]
    [InlineData(3, 1, false, "1 sheet is on the Sheets tab.")]
    [InlineData(3, 1, true, "3 details are on the Details tab.")]
    [InlineData(3, 0, false, "")]
    public void Show_picked_says_what_is_on_the_other_tab(int details, int sheets, bool onSheets, string says)
        => Assert.Equal(says, StandardDetailsWindow.PickedElsewhere(details, sheets, onSheets));

    [Fact]
    public void The_pdf_is_the_drawings_only_in_order_each_at_its_own_size()
    {
        var sheet = Pdf(2592, 1728, "SHEET WORDS");
        var result = ReviewSetComposer.BuildWithReport(Spec(
            Item("KOR-D-00009", Pdf(400, 300, "NINE")),
            Item("KOR-D-01632", sheet, "sheet"),
            Item("KOR-D-00001", Pdf(600, 200, "ONE"))));

        Assert.Empty(result.ArtIssues);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        var pages = pdf.GetPages().ToList();
        Assert.Equal(3, pages.Count);
        Assert.Equal(new[] { 400.0, 2592, 600 }, pages.Select(x => Math.Round(x.Width, 1)));
        Assert.Equal(1728, pages[1].Height, 1);
        var words = pages.Select(x => string.Join(" ", x.GetWords())).ToList();
        Assert.Contains("KOR-D-00009", words[0]);
        Assert.Equal("SHEET WORDS", words[1]);
        Assert.Contains("KOR-D-00001", words[2]);
        Assert.All(words, x =>
        {
            Assert.DoesNotContain("REVIEW", x);
            Assert.DoesNotContain("Reviewer", x);
            Assert.DoesNotContain(" of 3", x);
        });

        // The same page Open PDF gives that detail.
        using var alone = UglyToad.PdfPig.PdfDocument.Open(ReviewSetComposer.BuildSingle(Item("KOR-D-00009", Pdf(400, 300, "NINE"))));
        Assert.Equal(alone.GetPage(1).Height, pages[0].Height, 1);
        Assert.Equal(string.Join(" ", alone.GetPage(1).GetWords()), words[0]);
    }

    [Fact]
    public void A_missing_or_unreadable_drawing_is_a_page_that_says_so()
    {
        var result = ReviewSetComposer.BuildWithReport(Spec(
            Item("KOR-D-00001", null), Item("KOR-D-00002", new byte[] { 1, 2, 3 }), Item("KOR-D-01632", new byte[] { 1, 2, 3 }, "sheet"), Item("KOR-D-00004", Pdf(300, 300, "FOUR"))));
        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00002", "KOR-D-01632" }, result.ArtIssues.Select(x => x.DetailNumber));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.Equal(4, pdf.NumberOfPages);
        for (var i = 1; i <= 3; i++) Assert.Contains("no PDF captured", string.Join(" ", pdf.GetPage(i).GetWords()));
        Assert.Contains("FOUR", string.Join(" ", pdf.GetPage(4).GetWords()));
    }

    private static ReviewSetSpec Spec(params ReviewSetItem[] items)
        => new("KOR Standard Details — picked", "", "tester", new DateTime(2026, 12, 16, 20, 0, 0, DateTimeKind.Utc), items, Cover: false);

    private static ReviewSetItem Item(string number, byte[]? pdf, string kind = "typical")
        => new(number, "A DETAIL", "Concrete", kind, "", pdf, new DateTime(2026, 12, 9, 18, 0, 0, DateTimeKind.Utc));

    private static byte[] Pdf(double width, double height, string words)
    {
        using var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(width);
        page.Height = XUnit.FromPoint(height);
        using (var gfx = XGraphics.FromPdfPage(page)) gfx.DrawString(words, new XFont("Arial", 12), XBrushes.Black, new XPoint(40, 60));
        using var ms = new MemoryStream();
        document.Save(ms, closeStream: false);
        return ms.ToArray();
    }
}

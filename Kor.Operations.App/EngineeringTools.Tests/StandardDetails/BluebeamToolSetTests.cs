#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The Bluebeam tool sets the app writes from the master's own list (Ian, 16 Dec: "sync the Bluebeam toolset to the same restriction
/// that builds the master"): one .btx per discipline, one snapshot tool per approved detail with a stored drawing.
///
/// COVERS: the file is laid out as Bluebeam's own snapshot tool sets are (BOM, root, packed Title, Resources/Name/Type/Raw/X/Y/Index/Mode
/// in that order, every packed value zlib then hex, every BBObjPtr resolving inside its own tool); the Subject is "number title" and the
/// tools are in number order; the tool is the page's printed size (scale 1, Rect = the page); the plan takes membership from the approved
/// set only and titles/disciplines from the palette rows, and the tools in the four files plus the details reported without a drawing
/// equal the approved count; no drawing, no discipline and two disciplines are reported, never dropped silently; the folder swap keeps the
/// last set in _archive and leaves no staging folder.
/// DOES NOT COVER: that Bluebeam opens the file or places the tool at that size (proved by hand on KOR-302N, step 4); the drawing's look.
/// A same-class fault it would NOT catch: a PDF object Bluebeam reads differently from the PDF reference (for example a string encoding),
/// which the read-back here, being our own reader, accepts.
/// </summary>
public sealed class BluebeamToolSetTests
{
    private static byte[] SyntheticPdf(double widthPt, double heightPt, string text)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(widthPt);
        page.Height = XUnit.FromPoint(heightPt);
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawLine(new XPen(XColors.Black, 1), 10, 10, widthPt - 10, heightPt - 10);
            gfx.DrawString(text, new XFont("Arial", 10), XBrushes.Black, new XPoint(20, 30));
        }

        using var ms = new MemoryStream();
        doc.Save(ms, closeStream: false);
        return ms.ToArray();
    }

    private static BluebeamTool Tool(string number, string title, double w = 300, double h = 200)
        => new(number, title, SyntheticPdf(w, h, number));

    private static BluebeamToolSetReadBack WriteAndRead(string title, params BluebeamTool[] tools)
    {
        using var ms = new MemoryStream();
        BluebeamToolSetFile.Write(ms, title, tools);
        ms.Position = 0;
        return BluebeamToolSetFile.Read(ms);
    }

    [Fact]
    public void The_file_is_laid_out_as_Bluebeams_own_snapshot_tool_sets()
    {
        using var ms = new MemoryStream();
        BluebeamToolSetFile.Write(ms, "KOR Standard Details - Steel", new[] { Tool("KOR-D-00002", "BEAM SEAT") });
        var bytes = ms.ToArray();

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<BluebeamRevuToolSet Version=\"1\">\r\n  <Title>789c", text);
        var root = XDocument.Parse(text).Root!;
        Assert.Equal(new[] { "Title", "ToolChestItem" }, root.Elements().Select(e => e.Name.LocalName).ToArray());
        var item = root.Element("ToolChestItem")!;
        Assert.Equal("1", item.Attribute("Version")!.Value);
        var order = item.Elements().Select(e => e.Name.LocalName).Where(n => n != "Resources").ToArray();
        Assert.Equal(new[] { "Name", "Type", "Raw", "X", "Y", "Index", "Mode" }, order);
        Assert.All(item.Elements().TakeWhile(e => e.Name.LocalName == "Resources"), r => Assert.Equal(new[] { "ID", "Data" }, r.Elements().Select(e => e.Name.LocalName).ToArray()));
        Assert.Equal("Bluebeam.PDF.Annotations.AnnotationBRXStamp", item.Element("Type")!.Value);
        Assert.Equal("drawing", item.Element("Mode")!.Value);
        Assert.Matches("^[A-Z]{16}$", item.Element("Name")!.Value);

        var set = BluebeamToolSetFile.Read(new MemoryStream(bytes));
        Assert.Equal("KOR Standard Details - Steel", set.Title);
        var tool = Assert.Single(set.Tools);
        Assert.Empty(tool.UnresolvedPointers);
        Assert.StartsWith("<</TmpScaleX 1/TmpScaleY 1/TmpBorderIndicator true/IT/StampSnapshot/AP<</N/BBObjPtr_", tool.Raw);
        Assert.Contains("/Subtype/Stamp/Rect[0 0 300 200]/F 4/C[1 0 0]/BS<</W 0/S/S/Type/Border>>>>", tool.Raw);
        Assert.True(tool.ResourceCount >= 3, $"the stamp form, the page form and its font: {tool.ResourceCount}");
        Assert.Contains("/BBA1 Do", tool.AppearanceContent);
    }

    [Fact]
    public void Each_tool_is_named_number_and_title_in_number_order_at_its_printed_size()
    {
        var set = WriteAndRead("KOR Standard Details - Concrete",
            Tool("KOR-D-00300", "WALL (TYP.)", 400, 250), Tool("KOR-D-00007", "FOOTING ÉDGE", 200, 100), Tool("KOR-D-00120", "SLAB EDGE"));

        Assert.Equal(new[] { "KOR-D-00007 FOOTING ÉDGE", "KOR-D-00120 SLAB EDGE", "KOR-D-00300 WALL (TYP.)" }, set.Tools.Select(t => t.Subject).ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, set.Tools.Select(t => t.Index).ToArray());
        Assert.Equal((200d, 100d), (set.Tools[0].Width, set.Tools[0].Height));
        Assert.Equal((400d, 250d), (set.Tools[2].Width, set.Tools[2].Height));
        Assert.Equal(3, set.Tools.Select(t => t.Name).Distinct().Count());
        Assert.All(set.Tools, t => Assert.Empty(t.UnresolvedPointers));
    }

    [Fact]
    public void The_same_details_write_the_same_bytes()
    {
        using var a = new MemoryStream();
        using var b = new MemoryStream();
        var tools = new[] { Tool("KOR-D-00001", "ONE"), Tool("KOR-D-00002", "TWO") };
        BluebeamToolSetFile.Write(a, "T", tools);
        BluebeamToolSetFile.Write(b, "T", tools);
        Assert.Equal(a.ToArray(), b.ToArray());
    }

    private static PaletteDetailRow Row(string number, string title, string discipline, bool placeable = true)
        => new(number, title, discipline, "typical", false, "", "Approved", placeable, false, 1);

    private sealed class FakeSource
    {
        internal HashSet<string> Approved { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<(string Number, string Title, string Discipline)> ViewRows { get; } = new();
        internal Dictionary<string, byte[]> Pdfs { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal int ApprovedReads { get; private set; }

        internal BluebeamToolSetSource Source => new(
            () => { ApprovedReads++; return Task.FromResult<IReadOnlySet<string>>(Approved); },
            discipline => Task.FromResult<IReadOnlyList<PaletteDetailRow>>(ViewRows
                .Where(r => discipline is null || r.Discipline == discipline)
                .GroupBy(r => r.Number)
                .Select(g => Row(g.Key, g.Min(x => x.Title)!, g.Select(x => x.Discipline).OrderBy(x => x, StringComparer.Ordinal).First()))
                .OrderBy(r => r.DetailNumber, StringComparer.Ordinal).ToList()),
            number => Task.FromResult<(byte[]?, DateTime?)>(Pdfs.TryGetValue(number, out var pdf) ? (pdf, new DateTime(2026, 12, 16, 20, 0, 0, DateTimeKind.Utc)) : (null, null)));
    }

    [Fact]
    public async Task The_plan_takes_its_members_from_the_approved_set_and_accounts_for_every_one()
    {
        var f = new FakeSource();
        foreach (var n in new[] { "KOR-D-00001", "KOR-D-00002", "KOR-D-00003", "KOR-D-00004", "KOR-D-00005", "KOR-D-00006" })
        {
            f.Approved.Add(n);
        }

        f.ViewRows.Add(("KOR-D-00001", "SLAB", "Concrete"));
        f.ViewRows.Add(("KOR-D-00002", "BEAM", "Steel"));
        f.ViewRows.Add(("KOR-D-00003", "STUD", "Wood Frame"));
        f.ViewRows.Add(("KOR-D-00004", "NOTE", ""));                 // no discipline
        f.ViewRows.Add(("KOR-D-00005", "ANCHOR", "Steel"));          // two disciplines
        f.ViewRows.Add(("KOR-D-00005", "ANCHOR", "Concrete"));
        f.ViewRows.Add(("KOR-D-00006", "NO DRAWING", "General"));
        f.ViewRows.Add(("KOR-D-00099", "NOT APPROVED", "Concrete")); // in the view, not in the master's set
        foreach (var n in new[] { "KOR-D-00001", "KOR-D-00002", "KOR-D-00003", "KOR-D-00004", "KOR-D-00005", "KOR-D-00099" })
        {
            f.Pdfs[n] = SyntheticPdf(200, 150, n);
        }

        var plan = await BluebeamToolSets.PlanAsync(f.Source);

        Assert.Equal(1, f.ApprovedReads);
        Assert.Equal(6, plan.ApprovedCount);
        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00005" }, plan.Tools["Concrete"].Select(t => t.DetailNumber).ToArray());
        Assert.Equal(new[] { "KOR-D-00002" }, plan.Tools["Steel"].Select(t => t.DetailNumber).ToArray());
        Assert.Equal(new[] { "KOR-D-00004" }, plan.Tools["General"].Select(t => t.DetailNumber).ToArray());
        Assert.Equal(new[] { "KOR-D-00003" }, plan.Tools["Wood Frame"].Select(t => t.DetailNumber).ToArray());
        Assert.Equal(new[] { "KOR-D-00006" }, plan.NoDrawing.Select(x => x.Split(' ')[0]).ToArray());
        Assert.Equal(new[] { "KOR-D-00004" }, plan.NoDiscipline.Select(x => x.Split(' ')[0]).ToArray());
        Assert.Equal(new[] { "KOR-D-00005" }, plan.SeveralDisciplines.Select(x => x.Split(' ')[0]).ToArray());
        Assert.DoesNotContain(plan.Tools.Values.SelectMany(x => x), t => t.DetailNumber == "KOR-D-00099");
        Assert.Equal(plan.ApprovedCount, plan.Tools.Values.Sum(x => x.Count) + plan.NoDrawing.Count + plan.Unreadable.Count);
        Assert.Equal("KOR-D-00001 SLAB", plan.Tools["Concrete"][0].Name);
    }

    [Fact]
    public async Task The_folder_gets_four_whole_files_and_the_last_set_goes_to_archive()
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-bb-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new FakeSource();
            f.Approved.Add("KOR-D-00001");
            f.Approved.Add("KOR-D-00002");
            f.ViewRows.Add(("KOR-D-00001", "SLAB", "Concrete"));
            f.ViewRows.Add(("KOR-D-00002", "BEAM", "Steel"));
            f.Pdfs["KOR-D-00001"] = SyntheticPdf(200, 150, "1");
            f.Pdfs["KOR-D-00002"] = SyntheticPdf(200, 150, "2");

            var first = await BluebeamToolSets.WriteFolderAsync(f.Source, folder);
            Assert.Null(first.Failure);
            Assert.Equal(4, first.Files.Count);
            Assert.Equal(2, first.Files.Sum(x => x.Tools));
            Assert.All(BluebeamToolSets.Disciplines, d => Assert.True(File.Exists(Path.Combine(folder, BluebeamToolSets.FileName(d)))));
            Assert.Empty(BluebeamToolSetFile.Read(Path.Combine(folder, BluebeamToolSets.FileName("General"))).Tools);

            f.Approved.Add("KOR-D-00003");
            f.ViewRows.Add(("KOR-D-00003", "WALL", "Concrete"));
            f.Pdfs["KOR-D-00003"] = SyntheticPdf(200, 150, "3");
            var second = await BluebeamToolSets.WriteFolderAsync(f.Source, folder);

            Assert.Null(second.Failure);
            Assert.Equal(2, BluebeamToolSetFile.Read(Path.Combine(folder, BluebeamToolSets.FileName("Concrete"))).Tools.Count);
            Assert.Single(BluebeamToolSetFile.Read(Path.Combine(folder, "_archive", BluebeamToolSets.FileName("Concrete"))).Tools);
            Assert.Equal(4, Directory.GetFiles(Path.Combine(folder, "_archive")).Length);
            Assert.DoesNotContain(Directory.GetDirectories(folder), d => Path.GetFileName(d) != "_archive");
            Assert.Equal(4, Directory.GetFiles(folder).Length);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_swap_that_fails_partway_leaves_the_folder_and_archive_as_they_were()
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-bb-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new FakeSource();
            f.Approved.Add("KOR-D-00001");
            f.ViewRows.Add(("KOR-D-00001", "SLAB", "Concrete"));
            f.Pdfs["KOR-D-00001"] = SyntheticPdf(200, 150, "1");
            Assert.Null((await BluebeamToolSets.WriteFolderAsync(f.Source, folder)).Failure);
            Assert.Null((await BluebeamToolSets.WriteFolderAsync(f.Source, folder)).Failure);   // now _archive holds a set too
            string Hashes() => string.Join("|", Directory.GetFiles(folder, "*.btx", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal)
                .Select(p => p.Substring(folder.Length) + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))));
            var before = Hashes();

            f.Approved.Add("KOR-D-00002");
            f.ViewRows.Add(("KOR-D-00002", "BEAM", "Wood Frame"));
            f.Pdfs["KOR-D-00002"] = SyntheticPdf(200, 150, "2");
            BluebeamToolSetsResult failed;
            // Wood Frame is the last live file moved to _archive: the archive was set aside and three were moved before it fails.
            using (new FileStream(Path.Combine(folder, BluebeamToolSets.FileName("Wood Frame")), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                failed = await BluebeamToolSets.WriteFolderAsync(f.Source, folder);
            }

            Assert.NotNull(failed.Failure);
            Assert.Contains("NOT updated", failed.Summary());
            Assert.Equal(before, Hashes());
            Assert.Single(Directory.GetDirectories(folder));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // ---------------------------------------------------------------- audit 18 Dec F13, F14

    /// <summary>F13: after a publish that could not capture a detail's drawing (published anyway), its old stored drawing is not made
    /// into an "Approved" tool: it is left out and named, and the sets are still written.</summary>
    [Fact]
    public async Task A_detail_the_publish_could_not_capture_is_left_out_and_named()
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-bb-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new FakeSource();
            f.Approved.Add("KOR-D-00001");
            f.Approved.Add("KOR-D-00002");
            f.ViewRows.Add(("KOR-D-00001", "SLAB", "Concrete"));
            f.ViewRows.Add(("KOR-D-00002", "BEAM", "Steel"));
            f.Pdfs["KOR-D-00001"] = SyntheticPdf(200, 150, "1");
            f.Pdfs["KOR-D-00002"] = SyntheticPdf(200, 150, "an old drawing of 2");

            var result = await BluebeamToolSets.WriteFolderAsync(f.Source, folder, stale: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "kor-d-00002" });

            Assert.Null(result.Failure);
            Assert.Equal(1, result.Files.Sum(x => x.Tools));
            Assert.Empty(BluebeamToolSetFile.Read(Path.Combine(folder, BluebeamToolSets.FileName("Steel"))).Tools);
            Assert.Equal(new[] { "KOR-D-00002 BEAM" }, result.Plan!.Stale);
            Assert.Contains("Left out: the publish could not capture its drawing, so the stored one may be old (1):\n  KOR-D-00002 BEAM", result.Summary());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>F14: a swap that fails, with one of its undo moves failing too: every other move is still undone, the failure names the
    /// file left out of place, and the staging folder - holding the old archive's file - is kept, not deleted.</summary>
    [Fact]
    public async Task A_swap_whose_undo_also_fails_keeps_the_old_archive_and_says_where()
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-bb-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new FakeSource();
            f.Approved.Add("KOR-D-00001");
            f.ViewRows.Add(("KOR-D-00001", "SLAB", "Concrete"));
            f.Pdfs["KOR-D-00001"] = SyntheticPdf(200, 150, "1");
            Assert.Null((await BluebeamToolSets.WriteFolderAsync(f.Source, folder)).Failure);
            Assert.Null((await BluebeamToolSets.WriteFolderAsync(f.Source, folder)).Failure); // _archive holds a set too
            var archivedConcrete = File.ReadAllBytes(Path.Combine(folder, "_archive", BluebeamToolSets.FileName("Concrete")));
            var liveBefore = BluebeamToolSets.Disciplines.ToDictionary(d => d, d => File.ReadAllBytes(Path.Combine(folder, BluebeamToolSets.FileName(d))));

            var woodFrame = Path.Combine(folder, BluebeamToolSets.FileName("Wood Frame"));
            void Move(string from, string to)
            {
                if (from == woodFrame) throw new IOException("Wood Frame is open in Bluebeam");                    // the swap fails here
                if (to == Path.Combine(folder, "_archive", BluebeamToolSets.FileName("Concrete")) && from.Contains(".writing-"))
                    throw new IOException("the archive's Concrete could not be put back");                             // and one undo fails
                File.Move(from, to);
            }

            f.Approved.Add("KOR-D-00002");
            f.ViewRows.Add(("KOR-D-00002", "BEAM", "Steel"));
            f.Pdfs["KOR-D-00002"] = SyntheticPdf(200, 150, "2");
            var failed = await BluebeamToolSets.WriteFolderAsync(f.Source, folder, moveFile: Move);

            Assert.Contains("1 move(s) could not be undone", failed.Failure);
            Assert.Contains("the archive's Concrete could not be put back", failed.Failure);
            var staging = Assert.Single(Directory.GetDirectories(folder, ".writing-*"));               // kept
            Assert.Contains(staging, failed.Failure);
            Assert.DoesNotContain("are as they were", failed.Summary());                            // they are not (review 5600)
            Assert.Equal(archivedConcrete, File.ReadAllBytes(Path.Combine(staging, "_archive", BluebeamToolSets.FileName("Concrete"))));
            foreach (var d in BluebeamToolSets.Disciplines)                                            // every other move was undone
                Assert.Equal(liveBefore[d], File.ReadAllBytes(Path.Combine(folder, BluebeamToolSets.FileName(d))));
            Assert.Equal(3, Directory.GetFiles(Path.Combine(folder, "_archive"), "*.btx").Length);     // the fourth is in staging
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_folder_is_a_sibling_of_the_masters_folder_named_Bluebeam()
        => Assert.Equal(@"\\Kor-fs01\Drafting\KOR-Standards\template\Bluebeam",
            BluebeamToolSets.FolderBesideMaster(@"\\Kor-fs01\Drafting\KOR-Standards\template\MASTER\KOR-Standard-Details-R24.rvt"));

    /// <summary>The proof files for KOR-302N, from the real catalogue: one tool (KOR-D-01287) alone, then the four sets. Read only on
    /// KorStandards; writes only under %TEMP%\kor-bluebeam-live. Passes doing nothing without the installed app's config.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Live_the_proof_sets_from_the_real_catalogue()
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        var repository = new KorStandardsReadRepository(XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);
        var output = Path.Combine(Path.GetTempPath(), "kor-bluebeam-live");
        Directory.CreateDirectory(output);
        var source = BluebeamToolSetSource.From(repository);

        const string One = "KOR-D-01287";
        var row = (await repository.LoadPaletteDetailsAsync(One)).Single(r => r.DetailNumber == One);
        var (pdf, captured) = await repository.LoadRenderedPdfAndDateAsync("detail", One);
        var page = ReviewSetComposer.BuildSingle(new ReviewSetItem(One, row.Title, row.Discipline, row.Kind, "Approved", pdf, captured));
        await File.WriteAllBytesAsync(Path.Combine(output, $"{One}-page.pdf"), page);
        var onePath = Path.Combine(output, "KOR Standard Details - ONE TOOL.btx");
        await using (var fs = File.Create(onePath))
        {
            BluebeamToolSetFile.Write(fs, "KOR Standard Details - ONE TOOL", new[] { new BluebeamTool(One, row.Title, page) });
        }

        var one = Assert.Single(BluebeamToolSetFile.Read(onePath).Tools);
        Assert.Empty(one.UnresolvedPointers);
        Assert.StartsWith(One + " ", one.Subject);

        var result = await BluebeamToolSets.WriteFolderAsync(source, Path.Combine(output, "sets"));
        var approved = await repository.LoadApprovedDetailNumbersAsync();
        await File.WriteAllTextAsync(Path.Combine(output, "summary.txt"),
            $"one tool: {one.Subject}, {one.Width} x {one.Height} pt, {one.ResourceCount} resources, {new FileInfo(onePath).Length} bytes, page {page.Length} bytes\n"
            + result.Summary() + "\n" + string.Join("\n", result.Files.Select(f => $"{f.Discipline}\t{f.Tools}\t{f.Bytes}")));
        Assert.True(result.Failure is null, result.Failure);
        Assert.Equal(approved.Count, result.Files.Sum(f => f.Tools) + result.Plan!.NoDrawing.Count + result.Plan.Unreadable.Count);
    }

    [Fact]
    public void Set_titles_are_the_apps_four_disciplines_under_one_heading()
        => Assert.Equal(
            new[] { "KOR Standard Details - Concrete", "KOR Standard Details - Steel", "KOR Standard Details - General", "KOR Standard Details - Wood Frame" },
            BluebeamToolSets.Disciplines.Select(BluebeamToolSets.SetTitle).ToArray());
}

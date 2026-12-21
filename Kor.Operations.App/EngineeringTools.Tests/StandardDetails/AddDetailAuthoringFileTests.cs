#nullable enable
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.StandardDetails;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Add detail, Reconcile and Open PDF read the CURRENT authoring file and nothing else (row 9677), through the real DetailIntake,
/// AuthoringFile, composer and DrafterBridgeClient against a fake Revit that keeps its own in-memory copy of each file it opens,
/// as Revit does: opening an open file only activates it, closedoc discards, and the active document cannot be closed.
///
/// COVERS: every read names the authoring file while another file is active; a copy left open from before is closed and opened
/// again, and not when nothing changed; unsaved edits (found first, or made while the MASTER opens) and an active file are never
/// closed; each unsafe case stops with its exact words, the publish lock as it was and no number minted; the number is minted once,
/// last, under the lock; no verb that writes a model is sent; the name a new detail is recorded under, against the connector's and
/// the cover sheets' own rules, run from KOR.Drafter's code (skipped when it is not built beside this repository).
/// DOES NOT COVER: Revit itself (whether it locks a file it holds open, how it words a refusal), the WPF windows, detail.AddDetail
/// (office rule #115289: no stand-in database).
/// A same-class fault it would NOT catch: an edit made on the Revit computer between the last "modified" answer and closedoc, or a
/// connector whose "modified" is wrong - the real closedoc would then discard an edit.
/// </summary>
public sealed class AddDetailAuthoringFileTests : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly IReadOnlySet<long> NoneKnown = new HashSet<long>();

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kor-add-detail-" + Guid.NewGuid().ToString("N"));
    private readonly string _authoring;
    private readonly string _master;
    private readonly byte[] _lockBefore = "{\"phase\":\"complete\",\"candidate\":null,\"backup\":null}"u8.ToArray();
    private readonly FakeRevit _revit;
    private readonly StandardDetailsMasterPublishOptions _options;
    private int _minted;

    public AddDetailAuthoringFileTests()
    {
        _authoring = Path.Combine(_folder, "AUTHORING", "KOR-Standard-Details-Authoring-R24.rvt");
        _master = Path.Combine(_folder, "MASTER", "KOR-Standard-Details-R24.rvt");
        Directory.CreateDirectory(Path.GetDirectoryName(_authoring)!);
        Directory.CreateDirectory(Path.GetDirectoryName(_master)!);
        Save(_authoring, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"));
        Save(_master, new View(101, "OLD DETAIL"));
        File.WriteAllBytes(LockPath, _lockBefore);
        _revit = new FakeRevit(Path.Combine(_folder, "bridge"));
        _options = new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge"));
    }

    private string LockPath => _master + ".publish.lock";

    private DetailIntake Intake() => new(new DrafterBridgeClient(_options.BridgeRoot), _options);

    private static ViewInModel Picked(string name = "NEW DETAIL", long id = 500) => new(id, name, "DraftingView", "", false);

    private Task<string> AddAsync(DetailIntake? intake = null, ViewInModel? picked = null, IReadOnlySet<long>? known = null, TimeSpan? timeout = null)
        => (intake ?? Intake()).AddCheckedAsync(picked ?? Picked(), () => Task.FromResult(known ?? NoneKnown),
            () => { _minted++; return Task.FromResult("KOR-D-01689"); }, timeout ?? Timeout);

    private async Task StopsAsync(string words, Func<Task>? act = null)
    {
        var stop = await Assert.ThrowsAsync<AuthoringFileException>(act ?? (() => AddAsync()));
        Assert.Equal(words, stop.Message);
        Assert.Equal(0, _minted);
    }

    private static int _saves;

    /// <summary>A save on the share: new content and, always, a new write time.</summary>
    private static void Save(string path, params View[] views)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(views));
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc).AddMinutes(Interlocked.Increment(ref _saves)));
    }

    // ---------------------------------------------------------------- the right file, and the current one

    [Fact]
    public async Task With_another_file_active_every_read_still_names_the_authoring_file()
    {
        var other = Path.Combine(_folder, "Someone-Elses-Job.rvt");
        Save(other, new View(500, "A VIEW OF ANOTHER JOB"));
        _revit.Open(other);
        _revit.OpenWithoutActivating = true;

        var snapshot = await Intake().ListDetailViewsAsync(NoneKnown, Timeout);

        Assert.Equal(new[] { "NEW DETAIL", "OLD DETAIL" }, snapshot.Views.Select(x => x.Name));
        Assert.Equal("Someone-Elses-Job", _revit.Active);
        var reads = _revit.Requests().Where(r => Verb(r) == "getparams" || (Verb(r) == "query" && (string?)r["kind"] == "views")).ToList();
        Assert.Equal(2, reads.Count);
        Assert.All(reads, r => Assert.Equal(_authoring, (string?)r["docPath"]));
    }

    [Fact]
    public async Task A_copy_left_open_from_before_is_closed_and_the_saved_file_opened()
    {
        Save(_authoring, new View(101, "OLD DETAIL"));
        _revit.Open(_authoring); // as a publish leaves it
        Save(_authoring, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"));

        var snapshot = await Intake().ListDetailViewsAsync(NoneKnown, Timeout);

        Assert.Contains(snapshot.Views, x => x.Id == 500);
        Assert.Equal(new[] { "opendoc MASTER", "closedoc AUTHORING", "opendoc AUTHORING", "closedoc MASTER" }, _revit.OpensAndCloses(_authoring));
        Assert.Equal(new[] { _authoring }, _revit.OpenPaths());
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
    }

    [Fact]
    public async Task A_master_somebody_already_had_open_is_left_open()
    {
        _revit.Open(_master);
        _revit.Open(_authoring);

        await Intake().ListDetailViewsAsync(NoneKnown, Timeout);

        Assert.Equal(new[] { "opendoc MASTER", "closedoc AUTHORING", "opendoc AUTHORING" }, _revit.OpensAndCloses(_authoring));
        Assert.Contains(_master, _revit.OpenPaths());
    }

    [Fact]
    public async Task The_file_is_opened_again_only_when_it_was_saved_since()
    {
        var intake = Intake();
        await intake.ListDetailViewsAsync(NoneKnown, Timeout);
        Assert.Equal("KOR-D-01689", await AddAsync(intake));
        Assert.Equal(new[] { "opendoc AUTHORING" }, _revit.OpensAndCloses(_authoring));

        Save(_authoring, new View(500, "NEW DETAIL"), new View(501, "NEWER DETAIL"));
        var again = await intake.ListDetailViewsAsync(NoneKnown, Timeout);
        Assert.Contains(again.Views, x => x.Id == 501);
    }

    [Fact]
    public async Task The_number_is_minted_once_under_the_publish_lock_and_nothing_is_written_in_Revit()
    {
        var lockedWhileMinting = false;
        await Intake().AddCheckedAsync(Picked(), () => Task.FromResult(NoneKnown), () =>
        {
            _minted++;
            lockedWhileMinting = Record.Exception(() => MasterPublisher.AcquirePublishLock(_master, out _).Dispose()) is InvalidOperationException;
            return Task.FromResult(true);
        }, Timeout);

        Assert.Equal(1, _minted);
        Assert.True(lockedWhileMinting);
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
        Assert.All(_revit.Requests(), r => Assert.Contains(Verb(r), new[] { "ping", "query", "opendoc", "closedoc", "getparams" }));
    }

    // ---------------------------------------------------------------- closedoc discards, and cannot close the active document

    [Fact]
    public async Task Unsaved_edits_on_the_Revit_computer_are_never_closed()
    {
        _revit.Open(_authoring);
        _revit.Edit(_authoring);

        await StopsAsync("The authoring file is open on the Revit computer with unsaved changes. Save it or close it there, then try again. No number was used.");

        Assert.Empty(_revit.OpensAndCloses(_authoring));
        Assert.True(_revit.IsModified(_authoring));
    }

    [Fact]
    public async Task An_edit_made_while_the_master_opens_is_seen_before_closing_and_kept()
    {
        _revit.Open(_authoring);
        _revit.OnOpen = path => { if (path == _master) _revit.Edit(_authoring); };

        await StopsAsync("The authoring file is open on the Revit computer with unsaved changes. Save it or close it there, then try again. No number was used.");

        Assert.True(_revit.IsModified(_authoring));
        Assert.Equal(new[] { _authoring }, _revit.OpenPaths()); // the MASTER it opened is closed again
    }

    [Fact]
    public async Task A_Revit_that_does_not_say_whether_there_are_unsaved_edits_is_not_trusted()
    {
        _revit.Open(_authoring);
        _revit.SaysModified = false;

        await StopsAsync("The Revit computer did not say whether the authoring file has unsaved changes. Close it there, then try again. No number was used.");
        Assert.Empty(_revit.OpensAndCloses(_authoring));
    }

    [Fact]
    public async Task The_active_file_is_never_asked_to_close()
    {
        _revit.Open(_authoring);
        _revit.OpenWithoutActivating = true; // the MASTER opens, but Revit keeps showing the authoring file

        await StopsAsync("Revit is still showing the authoring file, so it could not be closed and opened again. Close it on the Revit computer, then try again. No number was used.");

        Assert.DoesNotContain("closedoc AUTHORING", _revit.OpensAndCloses(_authoring));
        Assert.Equal(new[] { _authoring }, _revit.OpenPaths());
    }

    [Fact]
    public async Task Two_open_files_with_the_same_name_stop_it_because_files_are_closed_by_name()
    {
        var copy = Path.Combine(_folder, "COPY", Path.GetFileName(_authoring));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        Save(copy, new View(1, "X"));
        _revit.Open(copy);
        _revit.Open(_authoring);

        await StopsAsync("Two files with the same name as the authoring file are open on the Revit computer. Close the other one there, then try again. No number was used.");
        Assert.Contains(copy, _revit.OpenPaths());
    }

    // ---------------------------------------------------------------- every unsafe case stops before a number is minted

    [Fact]
    public Task The_authoring_file_is_not_reachable()
    {
        File.Delete(_authoring);
        return StopsAsync("The authoring file cannot be reached. Check that you are on the office network. No number was used.");
    }

    [Fact]
    public async Task The_authoring_file_is_open_on_another_computer()
    {
        using var held = new FileStream(_authoring, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        await StopsAsync("The authoring file is open on another computer. Save it and close it there, then try again. No number was used.");
        Assert.DoesNotContain("opendoc", _revit.Requests().Select(Verb));
    }

    [Fact]
    public async Task The_authoring_file_is_saved_while_it_opens()
    {
        _revit.OnOpen = path => { if (path == _authoring) Save(_authoring, new View(500, "NEW DETAIL")); };
        await StopsAsync("The authoring file was being saved while it was opened. Wait a minute, then try again. No number was used.");
    }

    [Fact]
    public async Task Somebody_is_publishing()
    {
        using var publishing = new FileStream(LockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await StopsAsync("Someone is publishing, or using the authoring file, right now. Wait until they finish, then try again. No number was used.");
        Assert.Empty(_revit.Requests());
    }

    [Fact]
    public async Task A_publish_stopped_part_way()
    {
        File.WriteAllText(LockPath, "{\"phase\":\"committing\"}");
        await StopsAsync("The last publish stopped part way and has to be checked first. Tell Ian. No number was used.");
        Assert.Contains("committing", File.ReadAllText(LockPath));
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("{\"state\":\"x\"}")]
    public Task The_publish_record_is_damaged(string record)
    {
        File.WriteAllText(LockPath, record);
        return StopsAsync("The record the last publish left beside the master cannot be read. Tell Ian. No number was used.");
    }

    [Fact]
    public Task The_settings_are_wrong()
    {
        var wrong = new StandardDetailsMasterPublishOptions(_authoring, @"C:\MASTER\x.rvt", @"\\host\NotAnAdminShare");
        return StopsAsync("The Standard Details settings on this PC are not right. Tell Ian. No number was used.",
            () => AddAsync(new DetailIntake(new DrafterBridgeClient(_options.BridgeRoot), wrong)));
    }

    [Fact]
    public async Task Revit_is_closed_on_the_Revit_computer()
    {
        await _revit.DisposeAsync();
        await StopsAsync("The Revit computer did not answer. Check that Revit is open there with no message box waiting, then try again. No number was used.",
            () => AddAsync(timeout: TimeSpan.FromMilliseconds(600)));
    }

    [Fact]
    public async Task The_wrong_year_of_Revit_is_open()
    {
        _revit.Year = "2026";
        await StopsAsync("The Revit computer is running Revit 2026, but the authoring file is Revit 2024. Open Revit 2024 there, then try again. No number was used.");
        Assert.DoesNotContain("opendoc", _revit.Requests().Select(Verb)); // opening it would upgrade it
    }

    [Fact]
    public async Task Revit_cannot_open_the_file()
    {
        _revit.OnOpen = _ => throw new InvalidOperationException("corrupt");
        await StopsAsync("Revit could not open the authoring file. The app's log says why. No number was used.");
    }

    [Fact]
    public Task The_new_drawing_is_not_saved()
        => StopsAsync("That drawing is no longer in the authoring file. Press Reload and pick it again. No number was used.", () => AddAsync(picked: Picked(id: 777)));

    [Fact]
    public Task The_drawing_was_renamed()
        => StopsAsync("That drawing has been renamed since the list was loaded. Press Reload and pick it again. No number was used.", () => AddAsync(picked: Picked("ANOTHER NAME")));

    [Fact]
    public Task The_drawings_name_ends_with_a_space()
    {
        Save(_authoring, new View(500, "NEW DETAIL "));
        return StopsAsync("That drawing's name starts or ends with a space. Rename it in the authoring file, save and close the file, then press Reload. No number was used.",
            () => AddAsync(picked: Picked("NEW DETAIL ")));
    }

    [Fact]
    public Task The_drawing_carries_a_number_already()
    {
        Save(_authoring, new View(500, "NEW DETAIL", "KOR-D-00042"));
        return StopsAsync("That drawing already carries a standard detail number in Revit. No number was used.");
    }

    [Fact]
    public Task The_drawing_is_in_the_catalogue_already()
        => StopsAsync("That drawing is already in the catalogue. Press Reload. No number was used.", () => AddAsync(known: new HashSet<long> { 500 }));

    [Fact]
    public Task The_catalogue_cannot_be_read()
        => StopsAsync("The catalogue could not be read. Check that you are on the office network, then try again. No number was used.",
            () => Intake().AddCheckedAsync(Picked(), () => throw new InvalidOperationException("no database"), () => { _minted++; return Task.FromResult(1); }, Timeout));

    [Fact]
    public Task Revit_leaves_a_drawing_out_of_its_answer()
    {
        _revit.LeavesOut = 500;
        return StopsAsync("Revit did not read every drawing. Press Reload to try again. No number was used.");
    }

    [Theory]
    [InlineData("typical", "typical")]
    [InlineData("custom", "custom")]
    [InlineData("note-schedule", "general-note")]
    [InlineData(null, "typical")]
    public void No_type_is_added_as_a_sheet(string? type, string kind)
        => Assert.Equal((kind, false), AddDetailWindow.TypeFields(type)); // detail.AddDetail (182) refuses a drawing as a sheet

    // ---------------------------------------------------------------- Open PDF

    private Task<string> PdfAsync(string name = "NEW DETAIL")
        => new StandardDetailsSheetComposer(new DrafterBridgeClient(_options.BridgeRoot), _options).ExportDetailPdfAsync("KOR-D-01689", 500, name, Timeout);

    [Fact]
    public async Task Open_PDF_draws_from_the_authoring_file_while_another_file_is_active()
    {
        var other = Path.Combine(_folder, "Someone-Elses-Job.rvt");
        Save(other, new View(500, "A VIEW OF ANOTHER JOB"));
        _revit.Open(other);
        _revit.OpenWithoutActivating = true;

        Assert.Equal("NEW DETAIL", File.ReadAllText(await PdfAsync()));
        Assert.Equal(_authoring, (string?)_revit.Requests().Single(r => Verb(r) == "exportviews")["docPath"]);
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
    }

    [Fact]
    public async Task Open_PDF_stops_when_the_drawing_is_not_the_one_the_catalogue_names()
    {
        await StopsAsync("The drawing for KOR-D-01689 is named \"NEW DETAIL\" in the authoring file, but the catalogue has \"ANOTHER\". Rename it back, save and close the file, then try again. No PDF was made.", () => PdfAsync("ANOTHER"));
        Save(_authoring, new View(101, "OLD DETAIL"));
        await StopsAsync("The drawing for KOR-D-01689 is not in the authoring file. No PDF was made.", () => PdfAsync());
        Assert.DoesNotContain("exportviews", _revit.Requests().Select(Verb));
    }

    [Fact]
    public Task Open_PDF_never_takes_another_drawings_export()
    {
        _revit.ExportsAsId = 101;
        return StopsAsync("Revit could not make the PDF of KOR-D-01689. The app's log says why. No PDF was made.", () => PdfAsync());
    }

    // ---------------------------------------------------------------- Export to CAD (#156958)
    // COVERS: the one exportcad goes to the authoring file with the office setup and the KOR finish, after the file was asked for its
    // setups; the finished DWG is what is saved; the folder on the share is removed; a file without the setup, a drawing renamed or
    // missing, and a reply for another setup, view or folder each stop with their words and save nothing. DOES NOT COVER: Revit or
    // AutoCAD (the 302N proof does), the WPF save dialog, the DWG's layers, and the plain refusal for someone with no access to the
    // share (a deny ACE on a temp folder did not stop this PC's user making a folder in it, 18 Dec, so it is not tested here).
    // Same-class fault it would NOT catch: a bridge that names the office setup in its reply but exported with another - only the
    // DWG's layer table shows that.

    private string SaveTo => Path.Combine(_folder, "mine", "KOR-D-01689 NEW.dwg");

    private bool _masterHoldsTheDrawing;

    /// <summary>F08: Export to CAD reads the published MASTER, so the MASTER holds the drawing (as it does once a publish built it).</summary>
    private Task<string> CadAsync(string name = "NEW DETAIL")
    {
        if (!_masterHoldsTheDrawing)
        {
            Save(_master, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"));
            _masterHoldsTheDrawing = true;
        }

        return new StandardDetailsSheetComposer(new DrafterBridgeClient(_options.BridgeRoot), _options).ExportDetailCadAsync("KOR-D-01689", 500, name, SaveTo, Timeout);
    }

    private string CadExports => Path.Combine(_options.BridgeRoot, "exports", "standard-details-cad");

    private async Task CadStopsAsync(string words, Func<Task>? act = null)
    {
        await StopsAsync(words, act ?? (() => CadAsync()));
        Assert.False(File.Exists(SaveTo));
        Assert.Empty(Directory.Exists(CadExports) ? Directory.GetFileSystemEntries(CadExports) : []);
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
    }

    [Fact]
    public async Task Export_to_CAD_asks_the_authoring_file_for_the_office_setup_and_saves_the_finished_DWG()
    {
        var other = Path.Combine(_folder, "Someone-Elses-Job.rvt");
        Save(other, new View(500, "A VIEW OF ANOTHER JOB"));
        _revit.Open(other);
        _revit.OpenWithoutActivating = true;

        Assert.Equal(SaveTo, await CadAsync());

        Assert.Equal("DWG NEW DETAIL KOR_STANDARD CAD EXPORT", File.ReadAllText(SaveTo));
        var cad = _revit.Requests().Single(r => Verb(r) == "exportcad");
        Assert.Equal(_master, (string?)cad["docPath"]); // F08: from the published MASTER
        Assert.Equal("NEW DETAIL", (string?)Assert.Single(cad["views"]!.AsArray()));
        Assert.Equal("KOR_STANDARD CAD EXPORT", (string?)cad["setup"]);
        Assert.True((bool)cad["kor"]!);
        Assert.StartsWith(CadExports + Path.DirectorySeparatorChar, (string)cad["folder"]!);
        var verbs = _revit.Requests().Select(r => Verb(r) == "query" ? "query " + (string)r["kind"]! : Verb(r)).ToList();
        Assert.True(verbs.IndexOf("query exportsetups") is var asked and >= 0 && asked < verbs.IndexOf("exportcad"));
        Assert.Equal(_master, (string?)_revit.Requests().Single(r => Verb(r) == "query" && (string)r["kind"]! == "exportsetups")["docPath"]);
        Assert.DoesNotContain(_master, _revit.OpenPaths()); // opened for the export, closed again (it was not open before)
        Assert.Empty(Directory.GetFileSystemEntries(CadExports)); // nothing left on the share
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
        Assert.DoesNotContain(verbs, v => v is "savedoc" or "exportviews");
    }

    [Fact]
    public async Task Export_to_CAD_stops_when_the_authoring_file_has_no_office_setup()
    {
        _revit.Setups = ["KOR_DXF_SAFE_EXPORT"];
        await CadStopsAsync("The CAD export setup \"KOR_STANDARD CAD EXPORT\" of the published master could not be read ('KOR-Standard-Details-R24' has no DWG "
            + "export setup named 'KOR_STANDARD CAD EXPORT' (query kind=exportsetups lists them).), so its layer names cannot be checked. Tell Ian. No CAD file was made.");
        Assert.DoesNotContain("exportcad", _revit.Requests().Select(Verb));
    }

    /// <summary>F36 (audit 18 Dec, lead ruling): the export reads the office setup's DWG layer rows of the three governed categories and
    /// needs the six rules Ian approved (#156965) exactly; a DWG table that cannot be read, or a governed row missing or on another layer,
    /// stops it, every row named. Rows outside the six (an empty Lines row, Walls) are not checked.</summary>
    [Fact]
    public async Task Export_to_CAD_needs_the_six_governed_layer_rules_and_a_readable_dwg_table()
    {
        Assert.Equal(SaveTo, await CadAsync()); // the six as played: exported
        var asked = _revit.Requests().Single(r => Verb(r) == "query" && (string)r["kind"]! == "exportsetups");
        Assert.Equal("KOR_STANDARD CAD EXPORT", (string?)asked["setup"]);
        Assert.Equal(new[] { "Lines", "Title Blocks", "Detail Items" }, asked["categories"]!.AsArray().Select(c => (string)c!));
        File.Delete(SaveTo);

        _revit.LayerRows.Remove("Detail Items");
        _revit.LayerRows["Lines"] = "Lines";
        _revit.LayerRows["Lines > <Thin Lines>"] = "jbp_g_notes";
        await CadStopsAsync("The CAD export setup \"KOR_STANDARD CAD EXPORT\" of the published master does not have the office's layer rules, so the DWG would not be on the JBP_ layers:\n"
            + "- Lines > <Thin Lines>: on \"jbp_g_notes\", not JBP_G_NOTES\n- Detail Items: no layer row (it should be on JBP_C_HATCH)\n- Lines: on \"Lines\", not JBP_G_GRAPH2\nTell Ian. No CAD file was made.");
        Assert.Single(_revit.Requests(), r => Verb(r) == "exportcad"); // the first export only

        _revit.DwgError = "InvalidOperationException: The export layer table is damaged.";
        await CadStopsAsync("The CAD export setup \"KOR_STANDARD CAD EXPORT\" of the published master could not be read (InvalidOperationException: The export layer "
            + "table is damaged.), so its layer names cannot be checked. Tell Ian. No CAD file was made.");
        Assert.Single(_revit.Requests(), r => Verb(r) == "exportcad");
    }

    /// <summary>F36: a reply that lists the setup as unreadable, or carries no rows (an older connector), is refused with the bridge's words.</summary>
    [Fact]
    public void A_setup_reply_that_is_unreadable_or_has_no_rows_is_refused()
    {
        static System.Text.Json.JsonElement Reply(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        Assert.Equal(new[] { "its DWG layer table could not be read: ArgumentException: bad table" }, StandardDetailsSheetComposer.CadLayerRuleFaults(Reply(
            "{\"setups\":[{\"name\":\"KOR_STANDARD CAD EXPORT\",\"dwgReadable\":false,\"dwgError\":\"ArgumentException: bad table\"}]}")));
        Assert.Equal(new[] { "its DWG layer table could not be read: the Revit computer did not say whether it could (it needs KOR.Drafter bridge 1.0.86 or later)" },
            StandardDetailsSheetComposer.CadLayerRuleFaults(Reply("{\"setups\":[{\"name\":\"KOR_STANDARD CAD EXPORT\",\"layerRules\":2340}]}")));
        Assert.Equal(new[] { "the Revit computer gave no layer rows for it (it needs KOR.Drafter bridge 1.0.85 or later)" },
            StandardDetailsSheetComposer.CadLayerRuleFaults(Reply("{\"setups\":[{\"name\":\"KOR_STANDARD CAD EXPORT\",\"dwgReadable\":true}]}")));
        var doubled = Reply("{\"setups\":[{\"name\":\"KOR_STANDARD CAD EXPORT\",\"dwgReadable\":true}],\"rules\":{\"rows\":["
            + string.Join(",", StandardDetailsSheetComposer.CadLayerRules.Select(r => $"{{\"label\":\"{r.Label}\",\"layer\":\"{r.Layer}\"}}"))
            + ",{\"label\":\"Detail Items\",\"layer\":\"JBP_C_HATCH\"}]}}");
        Assert.Equal(new[] { "Detail Items: 2 layer rows, so which one Revit uses cannot be told (it should be one, on JBP_C_HATCH)" }, StandardDetailsSheetComposer.CadLayerRuleFaults(doubled));
    }

    [Fact]
    public async Task Export_to_CAD_stops_when_the_drawing_is_not_the_one_the_catalogue_names()
    {
        await CadStopsAsync("The drawing for KOR-D-01689 is named \"NEW DETAIL\" in the published master, but the catalogue has \"ANOTHER\". Tell Ian: the master needs publishing again. No CAD file was made.", () => CadAsync("ANOTHER"));
        Save(_master, new View(101, "OLD DETAIL")); // approved since the last publish: not in the MASTER yet
        await CadStopsAsync("The drawing for KOR-D-01689 is not in the published master. It is there after the next Publish to Master. No CAD file was made.");
        Assert.DoesNotContain("exportcad", _revit.Requests().Select(Verb));
        Assert.DoesNotContain(_master, _revit.OpenPaths());
    }

    /// <summary>F33 (audit 18 Dec, db 210): Approve reads the signature of the drawing being approved in the CURRENT authoring file, lower case;
    /// a renamed view or a connector that gives no signature stops it ("It was not approved.").</summary>
    [Fact]
    public async Task Approve_reads_the_signature_of_the_drawing_it_approves()
    {
        var composer = new StandardDetailsSheetComposer(new DrafterBridgeClient(_options.BridgeRoot), _options);

        var signature = await composer.ApprovalSignatureAsync("KOR-D-01689", Bound(500, "NEW DETAIL"), Timeout);

        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("NEW DETAIL"))).ToLowerInvariant(), signature);
        var asked = _revit.Requests().Single(r => Verb(r) == "query" && (string)r["kind"]! == "viewsignature");
        Assert.Equal(_authoring, (string?)asked["docPath"]);
        Assert.Equal(500L, (long)asked["viewId"]!);
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));

        var renamed = await Assert.ThrowsAsync<AuthoringFileException>(() => composer.ApprovalSignatureAsync("KOR-D-01689", Bound(500, "ANOTHER"), Timeout));
        Assert.Equal("The drawing for KOR-D-01689 is named \"NEW DETAIL\" in the authoring file, but the catalogue has \"ANOTHER\". Rename it back, save and close the file, then try again. It was not approved.", renamed.Message);

        _revit.Signs = false;
        var old = await Assert.ThrowsAsync<AuthoringFileException>(() => composer.ApprovalSignatureAsync("KOR-D-01689", Bound(500, "NEW DETAIL"), Timeout));
        Assert.Equal("The Revit computer gave no signature for the drawing of KOR-D-01689 (it needs KOR.Drafter bridge 1.0.86 or later). Tell Ian. It was not approved.", old.Message);
    }

    private static IReadOnlyList<CatalogueBindingRow> Bound(long id, string name) => [new("KOR-D-01689", "", "AUTHORING", id, name)];

    /// <summary>N02 (audit 18 Dec): Approve and the publish's capture sign the SAME view of a number. Here they differed before: a legend with
    /// a lower id carries the number by its View Prefix only, the drafting view is the catalogue's. Approve signed the drafting view (catalogue
    /// rule) and the publish the lowest id of every resolved view (the legend), so every publish sent the detail back to pending. Now both go
    /// through MasterPublisher.SignedViews over ResolveDetailViews of the file's views: the drafting view, in both. Does not cover: the full
    /// publish run (MasterPublisherSheetBuildTests drives it; its capture targets are SignedViews' answer); views bound in another
    /// document (bindings carry no document filter in either place - the same set, not a narrower one). A same-class fault it would miss: two
    /// drafting views of one number where the catalogue means the higher id (both sides pick the lower; they agree, but on its choice).</summary>
    [Fact]
    public async Task Approve_and_publish_sign_the_same_view_of_a_number()
    {
        Save(_authoring, new View(10, "NELSON LEGEND", "KOR-D-01689", "Legend"), new View(500, "NEW DETAIL"));
        var composer = new StandardDetailsSheetComposer(new DrafterBridgeClient(_options.BridgeRoot), _options);

        await composer.ApprovalSignatureAsync("KOR-D-01689", Bound(500, "NEW DETAIL"), Timeout);
        var approvedId = (long)_revit.Requests().Single(r => Verb(r) == "query" && (string)r["kind"]! == "viewsignature")["viewId"]!;

        var views = new[] { new MasterPublisher.BridgeView(10, "NELSON LEGEND", "Legend"), new MasterPublisher.BridgeView(500, "NEW DETAIL", "DraftingView") };
        var resolved = MasterPublisher.ResolveDetailViews(views.ToDictionary(v => v.Id, v => v.Name), new Dictionary<long, string> { [10] = "KOR-D-01689" },
            Bound(500, "NEW DETAIL"));
        var published = MasterPublisher.SignedViews(resolved, views).Single();

        Assert.Equal(10L, resolved.Min(x => x.ViewId)); // the old capture rule would have signed the legend
        Assert.Equal(500L, approvedId);
        Assert.Equal(new PublishedDetailViewRow("KOR-D-01689", 500), published);

        // The bound drawing deleted: Approve stops, as the publish would; it never signs the legend in its place (review 5656 minor).
        var gone = await Assert.ThrowsAsync<AuthoringFileException>(() => composer.ApprovalSignatureAsync("KOR-D-01689", Bound(600, "DELETED DETAIL"), Timeout));
        Assert.Equal("The drawing for KOR-D-01689 is not in the authoring file. It was not approved.", gone.Message);
    }

    /// <summary>N01 (audit 18 Dec): every approval of a detail - Standard Details' Approve, the Registers' Approve, the promotion outbox -
    /// signs through ONE signer (SignApprovalAsync): a PC that cannot reach the Revit computer gets the refusal and asks Revit nothing;
    /// a sheet or a reject needs no signature; and every PromoteAsync call in the app passes the signature that signer gave (Roslyn read
    /// of StandardDetails/*.cs). Does not cover: a signed approval end to end against a database (needs KorStandards with db 210); the
    /// approvals made before 210 (all unsigned - Ian's call). A same-class fault it would miss: a caller that passes some other
    /// string as the fifth argument (the check asks for a variable named signature, not where it came from beyond the file).</summary>
    [Fact]
    public async Task Every_approval_signs_through_the_one_signer()
    {
        Assert.True(StandardDetailsSheetComposer.ApprovalNeedsSignature("human-confirmed", isSheet: false));
        Assert.False(StandardDetailsSheetComposer.ApprovalNeedsSignature("human-confirmed", isSheet: true));
        Assert.False(StandardDetailsSheetComposer.ApprovalNeedsSignature("rejected", isSheet: false));

        var asked = _revit.Requests().Count();
        Assert.Equal((null, StandardDetailsWindow.ApprovalNeedsRevit),
            await StandardDetailsSheetComposer.SignApprovalAsync("KOR-D-01689", "human-confirmed", false, null, null, Timeout));
        Assert.Equal((null, StandardDetailsWindow.ApprovalNeedsRevit),
            await StandardDetailsSheetComposer.SignApprovalAsync("KOR-D-01689", "human-confirmed", false, new StandardDetailsMasterPublishOptions("", "", ""), null, Timeout));
        Assert.Equal(((string?)null, (string?)null),
            await StandardDetailsSheetComposer.SignApprovalAsync("KOR-D-01689", "rejected", false, null, null, Timeout));
        Assert.Equal(asked, _revit.Requests().Count());

        var folder = Path.Combine(OperationsRoot(), "Kor.Operations.App", "StandardDetails");
        var calls = Directory.EnumerateFiles(folder, "*.cs")
            .SelectMany(path =>
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
                var signs = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
                    .Any(i => i.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax { Name.Identifier.Text: "SignApprovalAsync" });
                return root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
                    .Where(i => i.Expression is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax { Name.Identifier.Text: "PromoteAsync" })
                    .Select(i => $"{Path.GetFileName(path)}:{i.ArgumentList.Arguments.Count}:{i.ArgumentList.Arguments.LastOrDefault()?.ToString()}:{signs}");
            })
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(new[]
        {
            "RegistersWindow.xaml.cs:5:signature:True",
            "StandardDetailsWindow.Logic.cs:5:signature:True",
            "StandardDetailsWindow.Logic.cs:5:signature:True",
        }, calls);
    }

    private static string OperationsRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "Kor.Operations.App", "StandardDetails"))) return dir.FullName;
        throw new DirectoryNotFoundException("The Operations repository root was not found above " + AppContext.BaseDirectory);
    }

    /// <summary>F08 (audit 18 Dec): the DWG is the PUBLISHED drawing. An edit made in AUTHORING since the last publish is not exported;
    /// a MASTER already open and clean is used where it stands and left open; one open with unsaved changes stops it.</summary>
    [Fact]
    public async Task Export_to_CAD_exports_the_published_master_not_an_unpublished_authoring_edit()
    {
        Save(_master, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"));
        _masterHoldsTheDrawing = true;
        Save(_authoring, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"), new View(600, "EDITED SINCE THE PUBLISH"));
        _revit.ExportsAsName = null;

        Assert.Equal(SaveTo, await CadAsync());
        Assert.Equal(_master, (string?)_revit.Requests().Single(r => Verb(r) == "exportcad")["docPath"]);
        Assert.Equal(_master, (string?)_revit.Requests().Last(r => Verb(r) == "query" && (string)r["kind"]! == "views")["docPath"]);
        Assert.DoesNotContain(_revit.Requests(), r => Verb(r) == "savedoc");
    }

    [Fact]
    public async Task Export_to_CAD_uses_a_clean_open_master_where_it_stands_and_stops_on_unsaved_changes()
    {
        Save(_master, new View(101, "OLD DETAIL"), new View(500, "NEW DETAIL"));
        _masterHoldsTheDrawing = true;
        _revit.Open(_master);

        Assert.Equal(SaveTo, await CadAsync());
        Assert.Contains(_master, _revit.OpenPaths()); // left open, as found
        Assert.DoesNotContain("closedoc MASTER", _revit.OpensAndCloses(_authoring));

        File.Delete(SaveTo);
        _revit.Edit(_master);
        await CadStopsAsync("The published master is open on the Revit computer with unsaved changes. Save it or close it there, then try again. No CAD file was made.");
        Assert.True(_revit.IsModified(_master)); // nothing discarded
    }

    [Theory]
    [InlineData("setup")]
    [InlineData("view")]
    [InlineData("folder")]
    public async Task Export_to_CAD_never_saves_a_DWG_the_reply_does_not_vouch_for(string wrong)
    {
        switch (wrong)
        {
            case "setup": _revit.ReportsSetup = "(Revit defaults)"; break;
            case "view": _revit.ExportsAsName = "OLD DETAIL"; break;
            default:
                var elsewhere = Path.Combine(_folder, "elsewhere.dwg");
                File.WriteAllText(elsewhere, "not this export");
                _revit.ExportsElsewhere = elsewhere;
                break;
        }

        await CadStopsAsync("Revit could not make the CAD file of KOR-D-01689. The app's log says why. No CAD file was made.");
    }

    [Theory]
    [InlineData(true, true, @"\\KOR-302N\KorStandardDetails", true)]
    [InlineData(true, false, @"\\KOR-302N\KorStandardDetails", false)] // a sheet: the office sheets are in the MASTER
    [InlineData(true, true, "", false)]                                // no Revit computer configured on this PC
    [InlineData(false, true, @"\\KOR-302N\KorStandardDetails", false)] // a part or nothing selected
    public void Export_to_CAD_is_shown_beside_Open_PDF_for_a_detail_where_the_Revit_computer_is_set_up(bool openPdfShown, bool detailNotSheet, string bridgeRoot, bool shown)
    {
        Assert.Equal(shown, StandardDetailsWindow.ShowsExportCad(openPdfShown, detailNotSheet, bridgeRoot, cadFolderWritable: true));
        Assert.False(StandardDetailsWindow.ShowsExportCad(openPdfShown, detailNotSheet, bridgeRoot, cadFolderWritable: false)); // #156977
    }

    [Fact]
    public void The_DWG_is_offered_under_its_number_and_title()
        => Assert.Equal("KOR-D-01287 TYPICAL BASE PLATE - DETAIL UNO.dwg", StandardDetailsSheetComposer.CadFileName(" KOR-D-01287 ", "TYPICAL BASE PLATE / DETAIL  UNO"));

    // ---------------------------------------------------------------- audit 18 Dec (BRIEF-SD-FIX-O-A): F08, F09, F10, F11

    /// <summary>F10: a DWG whose finish lost a linked picture, or whose row does not say, is never saved.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task Export_to_CAD_refuses_a_DWG_that_lost_a_linked_picture_or_does_not_say(int? lost)
    {
        _revit.Pictures = ["logo.png"];
        _revit.PicturesLost = lost;
        await CadStopsAsync("Revit could not make the CAD file of KOR-D-01689. The app's log says why. No CAD file was made.");
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(SaveTo)!, "logo.png")));
    }

    /// <summary>F09: a same-named picture with other bytes in the chosen folder refuses the save, and is left as it was.</summary>
    [Fact]
    public async Task Export_to_CAD_never_writes_over_another_picture_of_the_same_name()
    {
        _revit.Pictures = ["logo.png"];
        var mine = Path.GetDirectoryName(SaveTo)!;
        Directory.CreateDirectory(mine);
        var theirs = Path.Combine(mine, "logo.png");
        File.WriteAllText(theirs, "another drawing's logo");

        var stop = await Assert.ThrowsAsync<AuthoringFileException>(() => CadAsync());

        Assert.Equal("The folder you chose already has logo.png, which is not the picture the CAD file of KOR-D-01689 links. Nothing was saved there: choose another folder, then try again.", stop.Message);
        Assert.Equal("another drawing's logo", File.ReadAllText(theirs));
        Assert.False(File.Exists(SaveTo));
        Assert.Equal(_lockBefore, File.ReadAllBytes(LockPath));
    }

    /// <summary>F09: the same picture already there (same bytes) is kept, and the DWG and any new picture are saved.</summary>
    [Fact]
    public async Task Export_to_CAD_keeps_an_identical_picture_and_saves_the_rest()
    {
        _revit.Pictures = ["logo.png", "seal.png"];
        var mine = Path.GetDirectoryName(SaveTo)!;
        Directory.CreateDirectory(mine);
        File.WriteAllText(Path.Combine(mine, "logo.png"), "picture logo.png of NEW DETAIL");

        Assert.Equal(SaveTo, await CadAsync());

        Assert.Equal("DWG NEW DETAIL KOR_STANDARD CAD EXPORT", File.ReadAllText(SaveTo));
        Assert.Equal("picture seal.png of NEW DETAIL", File.ReadAllText(Path.Combine(mine, "seal.png")));
    }

    /// <summary>F09: a picture copy that fails part way takes back what this save copied (the DWG it made) and names the place.</summary>
    [Fact]
    public void A_cad_save_that_fails_part_way_removes_what_it_copied()
    {
        var made = Path.Combine(_folder, "made");
        Directory.CreateDirectory(made);
        var dwg = Path.Combine(made, "d.dwg");
        File.WriteAllText(dwg, "DWG");
        var missing = Path.Combine(made, "gone.png"); // listed but not there: its copy fails after the DWG's
        var into = Path.Combine(_folder, "chosen", "d.dwg");

        var stop = Assert.Throws<AuthoringFileException>(() => StandardDetailsSheetComposer.CopyCadBack(dwg, [missing], into, "KOR-D-01689", Serilog.Core.Logger.None));

        Assert.StartsWith("Revit made the CAD file of KOR-D-01689, but it could not be saved", stop.Message);
        Assert.False(File.Exists(into));
    }

    private sealed class Approvals(params string[] approved) : IMasterPublishCatalogue
    {
        public Task<IReadOnlySet<string>> LoadApprovedDetailNumbersAsync() => Task.FromResult<IReadOnlySet<string>>(approved.ToHashSet(StringComparer.OrdinalIgnoreCase));
        public Task<IReadOnlyList<CatalogueBindingRow>> LoadCatalogueBindingAsync(bool includeSheets = true, bool includeRetired = false) => throw new NotSupportedException();
        public Task<OfficeBuild?> LoadLastOfficeBuildAsync(string document) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfficeLayoutRow>> LoadOfficeLayoutAsync() => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, string>> LoadSheetDetailNumbersAsync() => throw new NotSupportedException();
    }

    /// <summary>F08 (first half): only a detail the catalogue approves at the click is exported for a job.</summary>
    [Fact]
    public async Task Export_to_CAD_refuses_a_detail_the_catalogue_does_not_approve_now()
    {
        var stop = await Assert.ThrowsAsync<AuthoringFileException>(() => StandardDetailsSheetComposer.RequireApprovedForCadAsync(new Approvals("KOR-D-00001"), "KOR-D-01689"));
        Assert.Equal("KOR-D-01689 is not an approved detail, so it is not exported for a job. Only approved details are. No CAD file was made.", stop.Message);
        await StandardDetailsSheetComposer.RequireApprovedForCadAsync(new Approvals("kor-d-01689"), " KOR-D-01689 ");
    }

    /// <summary>F11: Open PDF's fallback asks for black and white, as the publish's capture does.</summary>
    [Fact]
    public async Task Open_PDF_asks_for_black_and_white_when_it_makes_the_PDF()
    {
        await PdfAsync();
        Assert.Equal("bw", (string?)_revit.Requests().Single(r => Verb(r) == "exportviews")["colors"]);
    }

    /// <summary>F11: no stored PDF and no Revit computer: a sheet is not promised a PDF by publishing; a detail is, once approved.</summary>
    [Fact]
    public void A_missing_PDF_says_what_publishing_does_for_a_sheet_and_for_a_detail()
    {
        Assert.Equal("There is no stored PDF of the sheet KOR-D-02000. Publishing to the master does not make a sheet's PDF. Tell Ian.",
            StandardDetailsSheetComposer.NoCapturedPdf("KOR-D-02000", isSheet: true).Message);
        Assert.Equal("There is no PDF of KOR-D-01689 yet. Publishing to the master makes it once the detail is approved.",
            StandardDetailsSheetComposer.NoCapturedPdf("KOR-D-01689", isSheet: false).Message);
    }

    // ---------------------------------------------------------------- the recorded name, apart from the file that is read

    [Fact]
    public async Task Reconcile_reads_the_authoring_file_and_compares_the_rows_recorded_under_the_masters_name()
    {
        var snapshot = await Intake().ListDetailViewsAsync(NoneKnown, Timeout, "Nothing was changed.");
        var report = DetailReconciler.Compare(snapshot, new[]
        {
            new CatalogueBindingRow("KOR-D-00001", "Old", "KOR-Standard-Details-R24.rvt", 101, "OLD DETAIL"),
            new CatalogueBindingRow("KOR-D-00002", "Renamed", "KOR-Standard-Details-R24.rvt", 500, "ITS OLD NAME"),
            new CatalogueBindingRow("KOR-D-00003", "Misfiled", "KOR-Standard-Details-Authoring-R24.rvt", 500, "NEW DETAIL"),
        });

        Assert.Equal("KOR-Standard-Details-Authoring-R24.rvt", report.DocumentName);
        Assert.Empty(report.ViewMissingFromModel);
        Assert.Equal("KOR-D-00002: catalogue says \"ITS OLD NAME\", model says \"NEW DETAIL\"", Assert.Single(report.ViewRenamed));
        Assert.StartsWith("KOR-D-00003", Assert.Single(report.RecordedAgainstAnotherDocument));
        Assert.Equal(2, report.FindingCount);
        Assert.DoesNotContain("View Prefix", report.ToText());
    }

    /// <summary>The refusal of the connector's own OfficeLayout (what publish asks before it builds the sheets) for one office placement
    /// of a new detail, or null when it accepts. The method is taken from the connector's own source file and compiled as it stands:
    /// its assembly cannot be loaded without Revit, and the method itself uses nothing of Revit. The connector's JSON, layout and permit
    /// files it calls are compiled with it from the same checkout - every file KOR.Drafter.BridgeClient.csproj links - never taken from a
    /// built BridgeClient.dll: a build older than the source (15 Dec, before SheetLayout.OfficePlans of 1.0.86) failed this test with
    /// CS0117 (row 10411). Does not cover: kor-drafter's cover rule (<see cref="CoversRefuse"/>) still runs from the newest build.</summary>
    private static string? ConnectorRefuses(string recordedName, string masterFile)
    {
        var method = CSharpSyntaxTree.ParseText(File.ReadAllText(ConnectorSource()!)).GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "OfficeLayout");
        var linked = BridgeClientLinkedSources();
        Assert.Contains(linked, x => Path.GetFileName(x) == "SheetLayout.cs");
        var runtime = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(x => Path.GetFileName(x).StartsWith("System.", StringComparison.Ordinal));
        var compiled = CSharpCompilation.Create("OfficeLayoutRule " + Guid.NewGuid(),
            linked.Select(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x), path: x))
                .Append(CSharpSyntaxTree.ParseText("#nullable enable\nusing System; using System.Collections.Generic; using System.Linq; using KOR.Drafter.Bridge.Json;\n"
                    + "namespace KOR.Drafter.Bridge { public static class Rule {\n" + method.ToFullString() + "\n} }")),
            runtime.Select(x => MetadataReference.CreateFromFile(x)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compiled.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        image.Position = 0;
        var bridge = new AssemblyLoadContext("office layout rule " + Guid.NewGuid()).LoadFromStream(image);
        var parse = bridge.GetType("KOR.Drafter.Bridge.Json.JsonValue", true)!.GetMethod("Parse", [typeof(string)])!;
        var catalogue = parse.Invoke(null, [JsonSerializer.Serialize(new
        {
            // N25 (audit 18 Dec): "set" and "sheetId", which the connector's rows carry since bridge 1.0.86 (a row without them is refused whole).
            layout = new[] { new { sheet = "D1.01", number = "KOR-D-01689", viewId = 500, document = recordedName, left = 10.0, top = 20.0, width = 100.0, height = 80.0, set = 1, sheetId = 1 } },
        })]);
        var officeLayout = bridge.GetType("KOR.Drafter.Bridge.Rule", true)!.GetMethod("OfficeLayout", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] approved = [catalogue, masterFile, new HashSet<string> { "KOR-D-01689" }, new HashSet<long> { 500 }];
        // N25: since bridge 1.0.86 OfficeLayout takes six (skipRefused, out refused): called as the publish calls it, refusing any bad row. The
        // connector beside this repository is compiled as it stands, so an older checkout (four) is still called by its own contract.
        object?[] arguments = officeLayout.GetParameters().Length switch
        {
            6 => [.. approved, false, null],
            4 => approved,
            var n => throw new InvalidOperationException($"The connector's OfficeLayout takes {n} arguments; this test knows 4 (before 1.0.86) and 6."),
        };
        return Refusal(() => officeLayout.Invoke(null, arguments));
    }

    /// <summary>Every file KOR.Drafter.BridgeClient.csproj compiles from the bridge (its &lt;Compile Include&gt; links), read from the
    /// project file itself so a newly linked file is compiled here too.</summary>
    private static IReadOnlyList<string> BridgeClientLinkedSources()
    {
        var project = Path.Combine(DrafterSource()!, "KOR.Drafter.BridgeClient", "KOR.Drafter.BridgeClient.csproj");
        var folder = Path.GetDirectoryName(project)!;
        return System.Xml.Linq.XDocument.Load(project).Descendants("Compile")
            .Select(x => (string?)x.Attribute("Include"))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFullPath(Path.Combine(folder, x!)))
            .ToList();
    }

    /// <summary>The same for a cover sheet: kor-drafter's ProjectSet.Parse on the row detail.vw_ProjectSetDetails gives.</summary>
    private static string? CoversRefuse(string recordedName, string masterFile)
    {
        var rows = JsonSerializer.Serialize(new[]
        {
            new
            {
                ProjectSetId = 1, SetName = "Covers", Owner = "job", JobNumber = "30000-01", ProjectPlacementId = 1, SheetOrder = 1, SheetNumber = "S0.01",
                SheetName = "NOTES", SheetWidthMm = 914.4, SheetHeightMm = 609.6, PlacementOrder = 1, DetailNumber = "KOR-D-01689", DetailId = "x", Title = "NEW DETAIL",
                DetailRetiredAtUtc = (string?)null, OccurrenceViewElementId = 500, OccurrenceViewName = "NEW DETAIL", OccurrenceDocument = recordedName,
                LeftMm = 10.0, TopMm = 20.0, WidthMm = 100.0, HeightMm = 80.0,
            },
        });
        var parse = DrafterContext().LoadFromAssemblyName(new AssemblyName("kor-drafter")).GetType("KOR.Drafter.Pipeline.Covers.ProjectSet", true)!.GetMethod("Parse")!;
        return Refusal(() => parse.Invoke(null, [rows, "30000-01", Path.GetFileNameWithoutExtension(masterFile)]));
    }

    private static string? Refusal(Action rule)
    {
        try
        {
            rule();
            return null;
        }
        catch (TargetInvocationException ex) when (ex.InnerException?.GetType().Name is "InvalidOperationException" or "CoverStop")
        {
            return ex.InnerException!.Message;
        }
    }

    [DrafterBuiltFact]
    public async Task A_new_detail_on_an_office_sheet_is_recorded_under_the_name_publish_and_the_cover_sheets_accept()
    {
        var intake = Intake();
        var view = Assert.Single((await intake.ListDetailViewsAsync(new HashSet<long> { 101 }, Timeout)).Uncatalogued);
        Assert.Equal((500L, ""), (view.Id, view.Prefix)); // a drawing with an empty View Prefix

        var master = Path.GetFileName(_options.MasterPath);
        Assert.Null(ConnectorRefuses(intake.RecordedDocumentName, master));
        Assert.Null(CoversRefuse(intake.RecordedDocumentName, master));

        // and the name it was recorded under until 16 Dec, the file it is READ from, stops both
        Assert.Contains("its view belongs to 'KOR-Standard-Details-Authoring-R24.rvt', not KOR-Standard-Details-R24.rvt", ConnectorRefuses(intake.FileRead, master));
        Assert.Contains("occurrence is in 'KOR-Standard-Details-Authoring-R24.rvt'", CoversRefuse(intake.FileRead, master));

        // Publish itself recognises it with no number typed on the view: by its id and name.
        var found = Assert.Single(MasterPublisher.ResolveDetailViews(new Dictionary<long, string> { [view.Id] = view.Name }, new Dictionary<long, string>(),
            [new CatalogueBindingRow("KOR-D-01689", "New", intake.RecordedDocumentName, view.Id, view.Name)]));
        Assert.Equal("KOR-D-01689", found.DetailNumber);
    }

    private sealed class DrafterBuiltFactAttribute : FactAttribute
    {
        public DrafterBuiltFactAttribute()
        {
            if (ConnectorSource() is null || KorDrafterDll() is null)
            {
                Skip = "KOR.Drafter is not built beside this repository, so its own rules cannot be run here.";
            }
        }
    }

    private static string? DrafterSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "KOR.Drafter", "src"))) dir = dir.Parent;
        return dir is null ? null : Path.Combine(dir.FullName, "KOR.Drafter", "src");
    }

    private static string? ConnectorSource()
        => DrafterSource() is { } src && Path.Combine(src, "KOR.Drafter.Bridge", "BridgeExec.CataloguePublish.cs") is var file && File.Exists(file) ? file : null;

    /// <summary>The newest build of kor-drafter in its own bin folder.</summary>
    private static string? KorDrafterDll()
        => DrafterSource() is { } src && Path.Combine(src, "KOR.Drafter.Pipeline", "bin") is var bin && Directory.Exists(bin)
            ? Directory.EnumerateFiles(bin, "kor-drafter.dll", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    /// <summary>A load context of its own that finds kor-drafter and what is built beside it.</summary>
    private static AssemblyLoadContext DrafterContext()
    {
        var folder = Path.GetDirectoryName(KorDrafterDll()!)!;
        var context = new AssemblyLoadContext("kor-drafter " + Guid.NewGuid());
        context.Resolving += (c, name) => Path.Combine(folder, name.Name + ".dll") is var beside && File.Exists(beside) ? c.LoadFromAssemblyPath(beside) : null;
        return context;
    }
    // ---------------------------------------------------------------- the fake Revit

    private static string Verb(JsonObject r) => (string)r["verb"]!;

    private sealed record View(long Id, string Name, string Number = "", string Kind = "DraftingView");

    private sealed class FakeRevit : IAsyncDisposable
    {
        private sealed class Document
        {
            internal View[] Views = [];
            internal bool Modified;
        }

        private readonly string _root;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<JsonObject> _requests = new();
        private readonly Dictionary<string, Document> _open = new(StringComparer.OrdinalIgnoreCase);
        private readonly Task _loop;
        private string _active = "";

        internal FakeRevit(string root)
        {
            _root = root;
            Directory.CreateDirectory(Path.Combine(root, "inbox", "done"));
            Directory.CreateDirectory(Path.Combine(root, "outbox"));
            _loop = Task.Run(LoopAsync);
        }

        internal string Year { get; set; } = "2024";
        internal bool SaysModified { get; set; } = true;
        internal bool OpenWithoutActivating { get; set; }
        internal long? LeavesOut { get; set; }
        internal long? ExportsAsId { get; set; }
        internal string[] Setups { get; set; } = ["KOR_STANDARD CAD EXPORT", "KOR_DXF_SAFE_EXPORT"];
        /// <summary>F36: the office setup's DWG layer rows by label - the six governed rules as played 18 Dec, and rows of other categories.</summary>
        internal Dictionary<string, string> LayerRows { get; } = new(StringComparer.Ordinal)
        {
            ["Lines > <Thin Lines>"] = "JBP_G_NOTES", ["Title Blocks > <Medium Lines>"] = "JBP_G_TB", ["Detail Items"] = "JBP_C_HATCH",
            ["Lines > 3- STEEL - THIN - HIDDEN 3"] = "JBP_S_HIDDEN", ["Lines > 3- STEEL - PLATE - SOLID"] = "JBP_S_STEEL", ["Lines"] = "JBP_G_GRAPH2",
            ["Lines > Lines-2"] = "", ["Walls"] = "A-WALL",
        };
        /// <summary>F36: the setup's DWG table cannot be read (bridge 1.0.86 dwgError); null = it can.</summary>
        internal string? DwgError { get; set; }
        internal string? ReportsSetup { get; set; }
        internal string? ExportsAsName { get; set; }
        internal string? ExportsElsewhere { get; set; }
        /// <summary>The finish's picturesLost; null leaves it out of the row (a connector that does not say).</summary>
        internal int? PicturesLost { get; set; } = 0;
        /// <summary>Pictures the finished DWG links, written beside it and listed in the row.</summary>
        internal string[] Pictures { get; set; } = [];
        internal Action<string>? OnOpen { get; set; }
        /// <summary>F33: viewsignature answers a signature (bridge 1.0.86); false answers as an older connector.</summary>
        internal bool Signs { get; set; } = true;
        internal string Active => Path.GetFileNameWithoutExtension(_active);

        internal void Open(string path)
        {
            if (!_open.ContainsKey(path)) _open[path] = new Document { Views = JsonSerializer.Deserialize<View[]>(File.ReadAllText(path))! };
            if (!OpenWithoutActivating || _active.Length == 0) _active = path;
        }

        internal void Edit(string path) => _open[path].Modified = true;

        internal bool IsModified(string path) => _open[path].Modified;

        internal string[] OpenPaths() => _open.Keys.ToArray();

        internal JsonObject[] Requests() { lock (_requests) return _requests.ToArray(); }

        internal string[] OpensAndCloses(string authoring) => Requests().Where(r => Verb(r) is "opendoc" or "closedoc")
            .Select(r => Verb(r) + (Title((string?)r["path"] ?? (string)r["doc"]! + ".rvt") == Title(authoring) ? " AUTHORING" : " MASTER")).ToArray();

        private async Task LoopAsync()
        {
            var inbox = Path.Combine(_root, "inbox");
            while (!_stop.IsCancellationRequested)
            {
                foreach (var file in Directory.GetFiles(inbox, "*.json"))
                {
                    JsonObject request;
                    try { request = JsonNode.Parse(File.ReadAllText(file))!.AsObject(); }
                    catch (IOException) { continue; }
                    File.Move(file, Path.Combine(inbox, "done", Path.GetFileName(file)), overwrite: true);
                    lock (_requests) _requests.Add(request);
                    object? result = null;
                    string? error = null;
                    try { result = Answer(request); }
                    catch (Exception ex) { error = ex.Message; }
                    var id = (string)request["id"]!;
                    var reply = new JsonObject
                    {
                        ["id"] = id, ["verb"] = Verb(request), ["ok"] = error is null,
                        ["result"] = JsonSerializer.SerializeToNode(result), ["error"] = error, ["activeDoc"] = Active,
                    };
                    var staged = Path.Combine(_root, "outbox", id + ".tmp");
                    File.WriteAllText(staged, reply.ToJsonString(), new UTF8Encoding(false));
                    File.Move(staged, Path.Combine(_root, "outbox", id + ".json"));
                }

                try { await Task.Delay(5, _stop.Token); } catch (TaskCanceledException) { }
            }
        }

        private static string Title(string path) => Path.GetFileNameWithoutExtension(path);

        private Document Asked(JsonObject r) => _open[(string?)r["docPath"] ?? _active]; // no docPath: whatever is active, as the bridge does

        private object Answer(JsonObject r)
        {
            switch (Verb(r))
            {
                case "ping":
                    return new
                    {
                        revit = Year, activeDoc = Active,
                        openDocs = _open.Select(d => SaysModified
                            ? (object)new { title = Title(d.Key), path = d.Key, modified = d.Value.Modified }
                            : new { title = Title(d.Key), path = d.Key }).ToArray(),
                    };
                case "query" when (string)r["kind"]! == "fileinfo":
                    return new { format = "2024" };
                case "query" when (string)r["kind"]! == "exportsetups":
                {
                    Asked(r); // the bridge reads the setups of the file named, as it does the views
                    var list = Setups.Select(s => new
                    {
                        name = s, layerMapping = @"I:\009_REVIT CUSTOMED\MLI - Revit Export To CAD.txt", layerRules = 2340,
                        dwgLayerRules = DwgError is null ? 2340 : (int?)null, dwgReadable = DwgError is null, dwgError = DwgError,
                    }).ToArray();
                    var askedSetup = (string?)r["setup"] ?? "";
                    if (askedSetup.Length == 0) return new { count = Setups.Length, setups = list };
                    // As bridge 1.0.86 does it (BridgeExec.SetupRules): an unknown setup or an unreadable DWG table throws; else the rows of
                    // the categories asked for, labelled "Category" or "Category > Sub".
                    if (!Setups.Contains(askedSetup, StringComparer.OrdinalIgnoreCase))
                        throw new ArgumentException($"'{Active}' has no DWG export setup named '{askedSetup}' (query kind=exportsetups lists them).");
                    if (DwgError is not null) throw new InvalidOperationException(DwgError);
                    var categories = r["categories"]?.AsArray().Select(c => (string)c!).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
                    var rows = LayerRows.Where(x => categories.Count == 0 || categories.Contains(x.Key.Split(" > ")[0]))
                        .Select(x => new { label = x.Key, layer = x.Value, color = -1, cutLayer = "", cutColor = -1, modifiers = 0 }).ToArray();
                    return new { count = Setups.Length, setups = list, rules = new { setup = askedSetup, layerRules = 2340, rowsShown = rows.Length, rows } };
                }
                case "exportcad":
                    // As bridge 1.0.84 does it (BridgeExec.ExportCad): a view by name, a setup that is not saved is an error, the finished
                    // DWG and Revit's own export beside it in the folder asked for.
                    var setup = (string?)r["setup"] ?? "";
                    if (setup.Length > 0 && !Setups.Contains(setup, StringComparer.OrdinalIgnoreCase))
                        throw new ArgumentException($"No export setup named '{setup}' in this model.");
                    var named = (string)r["views"]![0]!;
                    var drawn = Asked(r).Views.Single(v => v.Name == named);
                    var into = (string)r["folder"]!;
                    var finished = Path.Combine(into, named + ".dwg");
                    File.WriteAllText(finished, "DWG " + drawn.Name + " " + setup);
                    File.WriteAllText(Path.Combine(into, named + " (Revit export).dwg"), "raw");
                    var pictures = Pictures.Select(p => { var at = Path.Combine(into, p); File.WriteAllText(at, "picture " + p + " of " + drawn.Name); return at; }).ToArray();
                    // The KOR finish's own counts are copied into the row (bridge 1.0.82+, KorCadFinish): picturesLost among them.
                    var row = new JsonObject
                    {
                        ["view"] = ExportsAsName ?? drawn.Name, ["dwg"] = finished, ["file"] = ExportsElsewhere ?? finished, ["recoloured"] = 153,
                        ["picturesLinked"] = pictures.Length,
                    };
                    if (PicturesLost is { } lost) row["picturesLost"] = lost;
                    if (pictures.Length > 0) row["pictures"] = new JsonArray(pictures.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray());
                    return new
                    {
                        format = "dwg", setup = ReportsSetup ?? (setup.Length > 0 ? setup : "(Revit defaults)"), colors = "true",
                        exported = new JsonArray(row),
                    };
                case "query" when (string)r["kind"]! == "viewsignature":
                    // Bridge 1.0.86 (F33): the view's content signature; here a stand-in made from its name, 64 hex characters (upper case: the
                    // app lower-cases it, db 210's form). Signs is null: a connector before 1.0.86, no signature.
                    var signedView = Asked(r).Views.Single(v => v.Id == (long)r["viewId"]!);
                    return Signs ? new { view = signedView.Name, id = signedView.Id, signature = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(signedView.Name))) }
                        : (object)new { view = signedView.Name, id = signedView.Id };
                case "query":
                    return new { views = Asked(r).Views.Select(v => new { id = v.Id, name = v.Name, type = v.Kind, isTemplate = false }).ToArray() };
                case "getparams":
                    return new
                    {
                        elements = r["ids"]!.AsArray().Select(x => (long)x!).Where(x => x != LeavesOut).Select(x => new
                        {
                            id = x, parameters = new[] { new { name = "View Prefix", storage = "String", value = Asked(r).Views.Single(v => v.Id == x).Number } },
                        }).ToArray(),
                    };
                case "opendoc":
                    OnOpen?.Invoke((string)r["path"]!);
                    Open((string)r["path"]!);
                    return new { title = Title((string)r["path"]!) };
                case "closedoc":
                    var path = _open.Keys.First(k => Title(k) == (string)r["doc"]!);
                    if (path == _active) throw new InvalidOperationException("the ACTIVE document - the Revit API cannot close it");
                    _open.Remove(path); // discards, as Revit does
                    return new { closed = Title(path) };
                case "exportviews":
                    var asked = (long)r["views"]![0]!["id"]!;
                    var pdf = Path.Combine((string)r["folder"]!, "export.pdf");
                    Directory.CreateDirectory((string)r["folder"]!);
                    File.WriteAllText(pdf, Asked(r).Views.Single(v => v.Id == asked).Name);
                    return new
                    {
                        views = new[] { new { elementId = ExportsAsId ?? asked, key = ExportsAsId is null ? (string)r["views"]![0]!["key"]! : "KOR-D-00001", pdf, exists = true } },
                    };
                default:
                    throw new InvalidOperationException("a verb this test does not expect: " + Verb(r));
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_stop.IsCancellationRequested) return;
            _stop.Cancel();
            await _loop;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _revit.DisposeAsync();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { /* best-effort test cleanup; a temp folder left behind fails nothing */ }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Publish to Master's sheet build and drift check (board row 9670, bridge 1.0.74 sheetlayout, KorStandards db 201), driven
/// through the REAL MasterPublisher.PublishAsync and the REAL DrafterBridgeClient against a fake bridge that answers the
/// file inbox/outbox protocol (so every request is the JSON the connector would receive, including the "id" the client adds),
/// with an in-memory catalogue and recorder in place of KorStandards.
///
/// COVERS: a drift finding stops the publish before it is prepared (no prepare, no savedoc) and closes the MASTER it opened,
/// naming the finding's detail number; no recorded build stops it before the MASTER is even opened; a refused sheet build stops
/// it after the delete and before the final save, the MASTER untouched and nothing recorded; a clean publish sends check ->
/// prepare(layout:true) -> saveas -> delete -> apply -> save -> read in that order, the apply carries ONLY the keys the
/// publish permit accepts, and the build is recorded after the MASTER file is replaced with exactly what the read returned;
/// a refused record is reported in the result and leads the summary, the MASTER still replaced; the JSON shapes to the bridge
/// ("sheets") and to detail.RecordOfficeBuild (@Placements, the nine OPENJSON names); review 4887: a MASTER already open and
/// clean is checked where it stands and neither opened nor closed, one open with unsaved changes - or whose ping does not
/// say - stops before the check and is left open, and an opendoc that fails after Revit opened the MASTER still closes it;
/// the summary prints the check's stored count; every stop leaves the publish lock byte-for-byte as it was, a success marks
/// it complete; Revit's backup of THIS publish's temp (from its second save) is removed on success - and reported - and on a
/// stop after that save, while the MASTER's own backup and another publish's files beside it are never touched.
/// Row 9677: publish and Save layout open the saved authoring file, not a copy left open; unsaved edits stop both; a save while a
/// publish runs stops it before the MASTER is replaced.
/// DOES NOT COVER: Revit (the fake answers what bridge 1.0.74's code says it answers; the real verb is proven in Revit
/// separately), the permit's own refusals (CataloguePublishPermit, tested in KOR.Drafter), PDF capture (every export fails
/// and the publish is told to allow it), the WPF message boxes, the live procedure (see the gated live test below).
/// A same-class fault it would NOT catch: the fake and the real connector disagreeing on a reply shape (e.g. a renamed
/// "viewports" key) - every assertion here would stay green while the real publish stops; only a run in Revit finds that.
/// </summary>
public sealed class MasterPublisherSheetBuildTests : IAsyncDisposable
{
    private const string Sheet = "D1.01";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kor-sheet-build-" + Guid.NewGuid().ToString("N"));
    private readonly string _master;
    private readonly string _authoring;
    private readonly FakeBridge _bridge;
    private readonly FakeCatalogue _catalogue = new();
    private readonly FakeRecorder _recorder = new();
    private readonly BridgeReplyDetectionTests.ListSink _sink = new();
    private readonly Serilog.ILogger _log;

    public MasterPublisherSheetBuildTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "MASTER"));
        _master = Path.Combine(_folder, "MASTER", "KOR-Standard-Details-R24.rvt");
        _authoring = Path.Combine(_folder, "AUTHORING", "KOR-Standard-Details-Authoring-R24.rvt");
        File.WriteAllText(_master, "last good master");
        // A publish and Save layout open the authoring file current, so it has to be there (row 9677).
        Directory.CreateDirectory(Path.GetDirectoryName(_authoring)!);
        File.WriteAllText(_authoring, "authoring as saved");
        // What a real MASTER folder holds besides the MASTER: none of it is this publish's, so none of it may be removed.
        foreach (var decoy in Decoys) File.WriteAllText(Path.Combine(MasterDir, decoy), "not this publish's");
        File.WriteAllText(LockPath, "{\"phase\":\"complete\",\"candidate\":null,\"backup\":null}");
        _bridge = new FakeBridge(Path.Combine(_folder, "bridge"));
        _recorder.Master = _master;
        _log = new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(_sink).CreateLogger();
    }

    private static readonly string[] Decoys =
    {
        "KOR-Standard-Details-R24.0001.rvt",                                                            // the MASTER's own backup
        "KOR-Standard-Details-R24.publishing.20200101000000.0123456789abcdef0123456789abcdef.0001.rvt", // another publish's backup
        "KOR-Standard-Details-R24.publishing.20200101000000.0123456789abcdef0123456789abcdef.rvt",      // another publish's temp
    };

    private string MasterDir => Path.GetDirectoryName(_master)!;

    private string LockPath => _master + ".publish.lock";

    private Task<MasterPublishResult> PublishAsync()
        => new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge"), log: _log), _catalogue,
                new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), _recorder, null)
            .PublishAsync(TimeSpan.FromSeconds(15), "row-9670-test", allowPdfCaptureFailures: true);

    [Fact]
    public async Task A_drift_finding_stops_the_publish_before_it_is_prepared_and_closes_the_master()
    {
        _bridge.CheckFindings.Add(new { kind = "moved", sheet = Sheet, viewId = 101, viewportId = 9001, detail = "top-left at (12, 20) mm, stored (10, 20)" });
        _bridge.CheckFindings.Add(new { kind = "unlisted", sheet = "D1.02", viewId = 102, viewportId = 9002, detail = "a catalogue viewport on a sheet that has no layout entry" });
        var lastPublish = "{\"phase\":\"complete\",\"candidate\":\"x.publishing.1.rvt\",\"backup\":\"_archive\\\\x.rvt\"}"u8.ToArray();
        File.WriteAllBytes(LockPath, lastPublish);

        var drift = await Assert.ThrowsAsync<MasterPublishDriftException>(PublishAsync);

        Assert.Equal(lastPublish, File.ReadAllBytes(LockPath)); // the stop leaves the lock as the last publish left it, not "preparing"
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys);   // closed again

        Assert.Equal(2, drift.Findings.Count);
        Assert.Equal("KOR-D-00001", drift.Findings[0].DetailNumber);
        Assert.Contains("Save layout first, or undo the edit", drift.Message);
        Assert.Contains("D1.02 KOR-D-00002 [unlisted]", drift.Message);
        var verbs = _bridge.Verbs();
        Assert.DoesNotContain("preparestandarddetailspublish", verbs);
        Assert.DoesNotContain("savedoc", verbs);
        Assert.DoesNotContain("delete", verbs);
        // The MASTER was opened for the check, and closed again (AUTHORING re-activated first: the API cannot close the active doc).
        var check = _bridge.Single("sheetlayout");
        Assert.Equal(_master, check["docPath"]!.GetValue<string>());
        Assert.Equal(new long[] { 101, 102, 103 }, check["catalogueViewIds"]!.AsArray().Select(x => x!.GetValue<long>()).ToArray());
        Assert.Equal("KOR-Standard-Details-R24", _bridge.Single("closedoc")["doc"]!.GetValue<string>());
        Assert.Equal(new[] { "opendoc", "sheetlayout", "opendoc", "closedoc" },
            verbs.SkipWhile(v => v != "opendoc").Skip(1).ToArray()); // the first opendoc is AUTHORING
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
    }

    /// <summary>F05 (audit 18 Dec): a view renamed in AUTHORING - approved (101) or pending (103) - and an approved detail's deleted view stop
    /// the publish before prepare, each named; the publish used to skip a renamed binding, so a pending view renamed was published.</summary>
    [Theory]
    [InlineData("approved renamed")]
    [InlineData("pending renamed")]
    [InlineData("approved deleted")]
    public async Task A_renamed_or_deleted_drawing_stops_the_publish_before_prepare_named(string how)
    {
        switch (how)
        {
            case "approved renamed": _bridge.Renamed[101] = "A (new name)"; break;
            case "pending renamed": _bridge.Renamed[103] = "c"; break; // a case-only rename is a rename
            default: _bridge.DeleteFromAuthoring(102); break;
        }

        var stop = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains(how switch
        {
            "approved renamed" => "KOR-D-00001: view 101 is bound as \"A\" but is named \"A (new name)\" in the authoring file (renamed)",
            "pending renamed" => "KOR-D-00003: view 103 is bound as \"C\" but is named \"c\" in the authoring file (renamed)",
            _ => "KOR-D-00002: view 102 (\"B\") is not in the authoring file (deleted)",
        }, stop.Message);
        Assert.Contains("Nothing was published.", stop.Message);
        Assert.DoesNotContain("preparestandarddetailspublish", _bridge.Verbs());
        Assert.DoesNotContain("savedoc", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
    }

    /// <summary>F33 (audit 18 Dec, DECIDE 6, db 210): every approved drawing is signed in the built temp and checked against its approval
    /// before any PDF is captured; one that changed since it was approved stops the publish, named, before the capture and the replace.</summary>
    [Fact]
    public async Task Each_approved_drawing_is_checked_against_its_approval_before_capture()
    {
        await PublishAsync();

        Assert.Equal(new[] { "KOR-D-00001 ffffffff", "KOR-D-00002 aaaaaaaa" }, _recorder.SignaturesChecked.OrderBy(x => x));
        var verbs = _bridge.Requests().Select(r => r["verb"]!.GetValue<string>() == "query" ? "query " + r["kind"]!.GetValue<string>() : r["verb"]!.GetValue<string>()).ToList();
        Assert.True(verbs.LastIndexOf("query viewsignature") < verbs.IndexOf("exportviews"));
        Assert.All(_bridge.All("query").Where(r => r["kind"]!.GetValue<string>() == "viewsignature"),
            r => Assert.Contains(".publishing.", r["docPath"]!.GetValue<string>())); // the built temp, the file that is captured
    }

    [Theory]
    [InlineData("back-to-pending", "- KOR-D-00002: its drawing differs from the one approved")]
    [InlineData("not-approved", "- KOR-D-00002: it is no longer approved")]
    public async Task A_drawing_changed_since_its_approval_stops_the_publish_before_capture_named(string outcome, string line)
    {
        _recorder.SignatureOutcomes["KOR-D-00002"] = outcome;

        var stop = await Assert.ThrowsAsync<MasterPublishSignatureChangedException>(PublishAsync);

        Assert.Contains("1 detail(s) changed in the authoring file after they were approved", stop.Message);
        Assert.Contains(line, stop.Message);
        Assert.DoesNotContain("exportviews", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
    }

    [Fact]
    public async Task A_connector_that_gives_no_signature_stops_the_publish()
    {
        _bridge.NoSignature = true;

        var stop = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.StartsWith("The Revit connector gave no drawing signature for KOR-D-0000", stop.Message);
        Assert.DoesNotContain("exportviews", _bridge.Verbs());
        Assert.Empty(_recorder.SignaturesChecked);
        Assert.Equal("last good master", File.ReadAllText(_master));
    }

    /// <summary>F06 (audit 18 Dec): each built catalogue sheet is exported on its own from the built temp, black and white, and stored with
    /// the details in the one commit; a built sheet with no catalogue sheet is named, not stored.</summary>
    [Fact]
    public async Task Each_built_sheet_is_captured_from_the_built_file_and_stored_with_the_details()
    {
        _bridge.ExportPdfs = true;

        var result = await PublishAsync();

        var exported = Assert.Single(_bridge.SheetsExported);
        Assert.Matches(@"^D1\.01 bw KOR-Standard-Details-R24\.publishing\.\d{14}\.[0-9a-f]{32}\.rvt$", exported);
        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00002", "KOR-D-02001" }, _recorder.DrawingKeys!.OrderBy(x => x));
        Assert.Equal(new[] { Sheet }, result.SheetCapture!.Captured);
        Assert.Contains("Sheet PDFs captured: 1", StandardDetailsWindow.BuildMasterPublishSummary(result));

        _catalogue.SheetKeys.Clear();
        _bridge.ForgetDeletes();
        await Task.Delay(1100); // MASTER backups are named to the second
        var second = await PublishAsync();
        Assert.Single(_bridge.SheetsExported); // no catalogue sheet: not exported again
        Assert.Contains("Built sheets that are not catalogue sheets, so their PDF was not stored: D1.01", StandardDetailsWindow.BuildMasterPublishSummary(second));
    }

    /// <summary>Ian 22 Dec (#159928): the publish captures every catalogue sheet the built MASTER holds, not only the sheets it built - D1.03
    /// is in the file and in no office set, so it was never captured again and the Sheets tab showed 30 Oct's picture. A catalogue sheet
    /// the file does NOT hold is not asked for, is named in the summary, and stops nothing.
    /// Covers: the sheets request goes to the built temp; which sheets are exported, in order; what is stored; the summary's lines; the
    /// MASTER is replaced. Does not cover: Revit's own export of a sheet that holds no catalogue viewport (the fake bridge draws a box for
    /// any sheet asked), or the live catalogue's sheet list. A same-class fault it would NOT catch: a catalogue entry whose sheet NUMBER
    /// is out of date - it reads as "not in the MASTER file" and the summary line is the only sign.</summary>
    [Fact]
    public async Task Every_catalogue_sheet_in_the_built_file_is_captured_and_one_not_in_it_is_named_and_stops_nothing()
    {
        _bridge.ExportPdfs = true;
        _bridge.SheetsInFile.AddRange(new[] { "D1.03", "Z0.00" }); // D1.03: a catalogue sheet in no office set; Z0.00: not a catalogue sheet
        _catalogue.SheetKeys["D1.03"] = "KOR-D-02003";
        _catalogue.SheetKeys["D1.09"] = "KOR-D-02009"; // in the catalogue, not in the file

        var result = await PublishAsync();

        Assert.Contains(".publishing.", _bridge.All("query").Single(r => r["kind"]!.GetValue<string>() == "sheets")["docPath"]!.GetValue<string>());
        Assert.Equal(new[] { "D1.01", "D1.03" }, _bridge.SheetsExported.Select(x => x.Split(' ')[0]));
        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00002", "KOR-D-02001", "KOR-D-02003" }, _recorder.DrawingKeys!.OrderBy(x => x));
        Assert.Equal(new[] { "D1.01", "D1.03" }, result.SheetCapture!.Captured);
        Assert.Empty(result.SheetCapture.NotInCatalogue);
        Assert.Equal(new[] { "D1.09" }, result.SheetCapture.NotInFile);
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        Assert.Contains("Sheet PDFs captured: 2", summary);
        Assert.Contains("Catalogue sheets that are not in the MASTER file, so no PDF was captured for them: D1.09", summary);
        Assert.Equal("built master", File.ReadAllText(_master));
    }

    /// <summary>The rule alone: built or in the file, and in the catalogue, is captured under the FILE's spelling of the number; built and
    /// not in the catalogue is named; in the catalogue and in neither is named.</summary>
    [Fact]
    public void The_sheets_to_capture_are_the_catalogue_sheets_built_or_in_the_file()
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["D1.01"] = "KOR-D-02001", ["d1.03"] = "KOR-D-02003", ["D1.09"] = "KOR-D-02009" };

        var (wanted, notInCatalogue, notInFile) = MasterPublisher.SheetsToCapture(new[] { "D1.01", "D9.99" }, keys, new[] { "D1.01", "D1.03", "Z0.00" });

        Assert.Equal(new[] { "D1.01", "D1.03" }, wanted);
        Assert.Equal(new[] { "D9.99" }, notInCatalogue);
        Assert.Equal(new[] { "D1.09" }, notInFile);

        var none = MasterPublisher.SheetsToCapture(Array.Empty<string>(), keys, Array.Empty<string>());
        Assert.Empty(none.Wanted);
        Assert.Equal(new[] { "D1.01", "d1.03", "D1.09" }, none.NotInFile);
    }

    [Theory]
    [InlineData("fails")]
    [InlineData("another sheet")]
    [InlineData("two sheets")]
    public async Task A_sheet_that_cannot_be_captured_exactly_stops_the_publish(string how)
    {
        _bridge.ExportPdfs = true;
        switch (how)
        {
            case "fails": _bridge.SheetExportFails = true; break;
            case "another sheet": _bridge.SheetExportNames = new[] { "D1.011 - ANOTHER" }; break;
            default: _bridge.SheetExportNames = new[] { "D1.01 - TYPICAL DETAILS", "D1.02 - MORE" }; break;
        }

        var stop = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.StartsWith("Sheet D1.01 could not be captured", stop.Message);
        Assert.EndsWith("Nothing was published; the MASTER was not replaced.", stop.Message);
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
    }

    private static readonly string[] TwoRefused =
    {
        "D1.01 KOR-D-00009: has no view (no occurrence was saved for it)",
        "D1.01 KOR-D-00008: its view belongs to 'Other.rvt', not KOR-Standard-Details-R24.rvt",
    };

    private Task<MasterPublishResult> PublishLeavingOutAsync(MasterPublishLayoutRefusal agreed)
        => new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge"), log: _log), _catalogue,
                new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), _recorder, null)
            .PublishAsync(TimeSpan.FromSeconds(15), "row-9670-test", allowPdfCaptureFailures: true, skipRefusedLayoutRows: agreed);

    /// <summary>F01 (audit 18 Dec, bridge 1.0.86): office rows the connector cannot build stop the publish at prepare, each named, with nothing
    /// written; "layoutSkipRefused" is sent only when the person agreed, and the summary names every row left out.</summary>
    [Fact]
    public async Task Office_rows_that_cannot_be_built_are_named_and_left_out_only_on_the_persons_yes()
    {
        _bridge.LayoutRefused = TwoRefused;

        var stop = await Assert.ThrowsAsync<MasterPublishLayoutRefusedException>(PublishAsync);

        Assert.Equal(2, stop.Refusal.Count);
        Assert.Equal(TwoRefused, stop.Refusal.Named);
        Assert.StartsWith("2 office sheet placement(s) cannot be built, so nothing was published:", stop.Message);
        Assert.Null(_bridge.Single("preparestandarddetailspublish")["layoutSkipRefused"]); // never sent without a yes
        Assert.DoesNotContain("savedoc", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));

        var result = await PublishLeavingOutAsync(stop.Refusal);

        Assert.True(_bridge.All("preparestandarddetailspublish").Last()["layoutSkipRefused"]!.GetValue<bool>());
        Assert.Equal(TwoRefused, result.LayoutLeftOut);
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        Assert.Contains("OFFICE PLACEMENTS LEFT OFF THE SHEETS (you agreed): 2", summary);
        Assert.Contains("- " + TwoRefused[1], summary);
        Assert.Equal("built master", File.ReadAllText(_master));
    }

    [Fact]
    public async Task Rows_left_out_that_are_not_the_ones_agreed_stop_the_publish()
    {
        _bridge.LayoutRefused = TwoRefused;
        _bridge.LeftOutWhenSkipping = new[] { TwoRefused[0], TwoRefused[1], "D1.01 KOR-D-00007: no longer approved" };

        var stop = await Assert.ThrowsAsync<InvalidOperationException>(() => PublishLeavingOutAsync(new MasterPublishLayoutRefusal(2, TwoRefused)));

        Assert.StartsWith("The office placements the connector leaves out are not the ones you agreed to leave out (3 now:", stop.Message);
        Assert.DoesNotContain("savedoc", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));
    }

    [Fact]
    public void The_connectors_refusal_is_read_with_its_count_and_first_twenty_names()
    {
        var read = MasterPublishLayoutRefusal.TryRead("The office layout cannot be built (25 placement(s) refused): D1.01 A: x; D1.02 B: y; ...")!;
        Assert.Equal(25, read.Count);
        Assert.Equal(new[] { "D1.01 A: x", "D1.02 B: y" }, read.Named);
        Assert.Null(MasterPublishLayoutRefusal.TryRead("The office layout cannot be built: every placement on D1.01 is refused, so apply would take every detail off it: x"));
    }

    /// <summary>N06 (audit 18 Dec): a stopped publish offers no re-bind (accepting it blanked OnSheet and three other catalogue fields). The
    /// message names each refused drawing - detail, view id, the catalogue's name and the file's - and ends with how to fix it, advice only.
    /// Also a source read: nothing in the app calls RecordOccurrenceAsync, and the window has no re-bind question. Does not cover the WPF
    /// dialog itself (BindingRefusalText is what it shows). A same-class fault it would miss: a re-bind reached through another repository method.</summary>
    [Fact]
    public void A_renamed_or_deleted_drawing_is_named_with_advice_and_never_re_bound()
    {
        var views = new[] { new MasterPublisher.BridgeView(101, "A2", "DraftingView"), new MasterPublisher.BridgeView(103, "C2", "Legend"), new MasterPublisher.BridgeView(104, "D2", "FloorPlan") };
        var bindings = new[]
        {
            new CatalogueBindingRow("KOR-D-00001", "One", "KOR-Standard-Details-R24.rvt", 101, "A"),
            new CatalogueBindingRow("KOR-D-00002", "Two", "KOR-Standard-Details-R24.rvt", 102, "B"),
            new CatalogueBindingRow("KOR-D-00003", "Three", "KOR-Standard-Details-R24.rvt", 103, "C"),
            new CatalogueBindingRow("KOR-D-00004", "Four", "KOR-Standard-Details-R24.rvt", 104, "D"),
            new CatalogueBindingRow("KOR-D-00005", "Five (pending, view gone)", "KOR-Standard-Details-R24.rvt", 105, "E"),
        };

        var refusals = MasterPublisher.BindingRefusals(views, bindings, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KOR-D-00001", "KOR-D-00002" });

        Assert.Equal(new[] { "KOR-D-00001 True", "KOR-D-00002 False", "KOR-D-00003 True", "KOR-D-00004 True" }, refusals.Select(r => $"{r.DetailNumber} {r.Renamed}"));
        var text = StandardDetailsWindow.BindingRefusalText(new MasterPublishBindingRefusedException(refusals));
        Assert.Contains("- KOR-D-00001: view 101 is bound as \"A\" but is named \"A2\" in the authoring file (renamed)", text);
        Assert.Contains("- KOR-D-00002: view 102 (\"B\") is not in the authoring file (deleted)", text);
        Assert.EndsWith("\n\n" + StandardDetailsWindow.BindingRefusalAdvice, text);
        Assert.DoesNotContain("Re-bind", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Add detail", text, StringComparison.Ordinal);

        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "Kor.Operations.App", "StandardDetails")))
            root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("The Operations repository root was not found above " + AppContext.BaseDirectory);
        var app = Directory.EnumerateFiles(Path.Combine(root, "Kor.Operations.App", "StandardDetails"), "*.cs")
            .Where(p => !p.EndsWith("KorStandardsPromoterRepository.cs", StringComparison.Ordinal))
            .Select(File.ReadAllText).ToList();
        Assert.Equal(0, app.Count(s => s.Contains("RecordOccurrenceAsync(", StringComparison.Ordinal)));
        Assert.Equal(0, app.Count(s => s.Contains("ReBindQuestion", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task No_recorded_build_stops_the_publish_and_the_check_is_never_skipped()
    {
        _catalogue.LastBuild = null;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("No build of KOR-Standard-Details-R24.rvt is recorded", error.Message);
        var verbs = _bridge.Verbs();
        Assert.DoesNotContain("sheetlayout", verbs);
        Assert.DoesNotContain("preparestandarddetailspublish", verbs);
        Assert.DoesNotContain("opendoc", verbs); // row 9674: the last build is read before any model is opened - neither was
        Assert.Equal("KOR-Standard-Details-R24.rvt", _catalogue.AskedFor);
    }

    [Fact]
    public async Task A_refused_sheet_build_stops_before_the_final_save_and_leaves_the_master()
    {
        _bridge.ApplyReply = new
        {
            mode = "apply", applied = false, canApply = false, refused = "nothing changed: the layout cannot be built (missing)",
            findings = new[] { new { kind = "missing", sheet = Sheet, viewId = 102, viewportId = 0, detail = "the view does not exist in this file" } },
            moves = Array.Empty<object>(),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("nothing changed: the layout cannot be built (missing)", error.Message);
        Assert.Contains("D1.01 KOR-D-00002 [missing]", error.Message);
        Assert.Contains("MASTER was not replaced", error.Message);
        var saves = _bridge.All("savedoc");
        Assert.Single(saves); // the save-as only; never the post-build save
        Assert.NotEqual(saves[0]["docPath"]!.GetValue<string>(), saves[0]["path"]!.GetValue<string>());
        Assert.DoesNotContain(_bridge.All("sheetlayout"), r => r["mode"]!.GetValue<string>() == "read");
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
        // The temp file was cleaned up; the decoys (another publish's files, the MASTER's own backup) were not touched.
        Assert.Equal(Decoys.OrderBy(x => x), Directory.GetFiles(MasterDir, "*.rvt").Select(Path.GetFileName).Where(n => n != Path.GetFileName(_master)).OrderBy(x => x));
    }

    [Fact]
    public async Task A_clean_publish_checks_prepares_builds_saves_then_records_what_it_built_after_the_replace()
    {
        var result = await PublishAsync();

        var steps = _bridge.Requests()
            .Where(r => r["verb"]!.GetValue<string>() is "sheetlayout" or "preparestandarddetailspublish" or "savedoc" or "delete")
            .Select(r => r["verb"]!.GetValue<string>() switch
            {
                "sheetlayout" => "sheetlayout " + r["mode"]!.GetValue<string>(),
                "preparestandarddetailspublish" => "prepare layout=" + r["layout"]!.GetValue<bool>(),
                "savedoc" => r["docPath"]!.GetValue<string>() == _authoring ? "saveas" : "save",
                var verb => verb,
            }).ToArray();
        Assert.Equal(new[] { "sheetlayout check", "prepare layout=True", "saveas", "delete", "sheetlayout apply", "save", "sheetlayout read" }, steps);

        // The apply under the permit names nothing but what CataloguePublishPermit accepts for the layout step.
        var apply = _bridge.All("sheetlayout").Single(r => r["mode"]!.GetValue<string>() == "apply");
        Assert.Equal(new[] { "docPath", "id", "mode", "publishPermit", "verb" }, apply.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal("permit-1", apply["publishPermit"]!.GetValue<string>());

        // Recorded after the MASTER became the built file, with exactly the viewports the read returned.
        Assert.Equal(new[] { "replace", "record" }, _recorder.Events);
        Assert.Equal("built master", _recorder.MasterAtRecord);
        Assert.Equal("publish", _recorder.Kind);
        Assert.Equal("KOR-Standard-Details-R24.rvt", _recorder.Document);
        Assert.Equal(2, _recorder.Placements!.Count);
        Assert.Equal(new OfficeBuildPlacement(Sheet, 101, 10, 20, 100, 80, 1, -2, 50), _recorder.Placements[0]);
        Assert.Equal(new OfficeBuildPlacement(Sheet, 102, 120, 20, 90, 60, null, null, null), _recorder.Placements[1]);

        var build = Assert.IsType<MasterPublishSheetBuild>(result.SheetBuild);
        Assert.Equal(1, build.CheckedAgainstBuildId);
        Assert.Equal(77, build.RecordedBuildId);
        Assert.Null(result.BuildRecordFailure);
        Assert.Equal(new[] { ("move", 1), ("place", 1) }, build.ActionCounts.ToArray());
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        Assert.Equal((2, 0), (build.CheckedPlacements, build.CheckFindings)); // what the check's reply said, stored
        Assert.Contains("MASTER checked against build 1 (baseline): 2 placement(s) compared, 0 difference(s).", summary);
        Assert.Contains("Changes to the sheets: move 1, place 1.", summary);
        Assert.Contains("Recorded as build 77.", summary);
        Assert.DoesNotContain("NOT RECORDED", summary);
        Assert.Equal("built master", File.ReadAllText(_master));

        // Revit's backup of THIS publish's temp (from its second save) is removed and reported; nothing else beside the MASTER is.
        var removed = Assert.Single(result.TempBackups!.Deleted);
        Assert.Matches(@"^KOR-Standard-Details-R24\.publishing\.\d{14}\.[0-9a-f]{32}\.0001\.rvt$", removed);
        Assert.Empty(result.TempBackups.Failures);
        Assert.Contains("Revit backups of the temporary file removed beside the MASTER: 1 (" + removed + ")", summary);
        Assert.Equal(Decoys.OrderBy(x => x), Directory.GetFiles(MasterDir, "*.rvt").Select(Path.GetFileName).Where(n => n != Path.GetFileName(_master)).OrderBy(x => x));
        Assert.Contains("\"phase\":\"complete\"", File.ReadAllText(LockPath));
    }

    // Row 9674: the apply's "built" block (bridge 1.0.79) stands for the second full read - 275,376 ms on 302N after a 1-move apply.
    private static object Built(long[] catalogueViewIds, params object[] viewports) => new
    {
        mode = "read", count = viewports.Length, viewports, noTitleBlock = Array.Empty<string>(), catalogueViewIds,
        sheetsReadAfterCommit = new[] { Sheet }, readAfterCommitMs = 12,
    };

    private static object Row(long viewportId, long viewId, double left) =>
        new { sheet = Sheet, viewportId, viewId, left_mm = left, top_mm = 20.0, width_mm = 100.0, height_mm = 80.0, label_offset_mm = (double[]?)null, label_line_mm = (double?)null };

    [Fact]
    public async Task An_apply_that_answers_what_it_built_is_not_followed_by_a_second_read_and_its_rows_are_recorded()
    {
        // The verified details are 101 and 102 (103 is deleted as not approved): the apply filtered by exactly those.
        _bridge.ApplyBuilt = Built(new long[] { 102, 101 }, Row(9001, 101, 11.0), Row(9003, 102, 130.0));

        await PublishAsync();

        Assert.DoesNotContain(_bridge.All("sheetlayout"), r => r["mode"]!.GetValue<string>() == "read");
        Assert.Equal(new[] { "check", "apply" }, _bridge.All("sheetlayout").Select(r => r["mode"]!.GetValue<string>()));
        Assert.Equal(new[] { "replace", "record" }, _recorder.Events);
        Assert.Equal(new[] { new OfficeBuildPlacement(Sheet, 101, 11, 20, 100, 80, null, null, null), new OfficeBuildPlacement(Sheet, 102, 130, 20, 100, 80, null, null, null) },
            _recorder.Placements);
        Assert.Contains(_sink.Messages, m => m.Contains("the built sheets are the apply's reply (2 viewports; read after its commit: ")
                                             && m.Contains("D1.01") && m.Contains(", 12 ms) - no second full read"));
    }

    [Fact]
    public async Task An_apply_that_filtered_by_other_view_ids_or_answered_no_build_is_followed_by_one_full_read()
    {
        // Filtered by 101 and 103, not 101 and 102: its rows are not what a read of the verified details returns.
        _bridge.ApplyBuilt = Built(new long[] { 101, 103 }, Row(9001, 101, 11.0));

        await PublishAsync();

        var read = Assert.Single(_bridge.All("sheetlayout"), r => r["mode"]!.GetValue<string>() == "read");
        Assert.Equal(new long[] { 101, 102 }, read["catalogueViewIds"]!.AsArray().Select(x => x!.GetValue<long>()).ToArray());
        Assert.Null(read["sheetNumbers"]); // a full read: every sheet
        Assert.Equal(new[] { 101L, 102L }, _recorder.Placements!.Select(p => p.ViewId)); // the read's rows, not the apply's
        Assert.Equal(10, _recorder.Placements![0].LeftMm);
    }

    [Fact]
    public void A_built_block_stands_for_a_read_only_with_the_same_view_ids_and_moves_or_titles_alone()
    {
        static JsonElement Reply(object o) => JsonSerializer.SerializeToElement(o);
        var built = Built(new long[] { 101, 102 }, Row(9001, 101, 11.0));
        Assert.NotNull(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, built }), new long[] { 102, 101 }));
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, built }), new long[] { 101 }));          // fewer
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, built }), new long[] { 101, 102, 104 })); // more
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, built = (object?)null }), new long[] { 101, 102 })); // place/resheet/remove
        // A block sent with a place anyway (a connector regression) is refused here too; a move and a title are not.
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, moves = new[] { new { action = "move" }, new { action = "place" } }, built }), new long[] { 101, 102 }));
        Assert.NotNull(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, moves = new[] { new { action = "move" }, new { action = "title" } }, built }), new long[] { 101, 102 }));
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true }), new long[] { 101, 102 }));                         // bridge 1.0.78
        Assert.Null(OfficeBuildPayload.BuiltByApply(Reply(new { applied = true, built = new { mode = "read", viewports = Array.Empty<object>() } }), new long[] { 101, 102 })); // no filter named
    }

    [Fact]
    public async Task A_stop_after_the_final_save_removes_this_publishs_backup_and_restores_the_lock()
    {
        _bridge.NoTitleBlock = new[] { "D9.99" };
        var before = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("no title block", error.Message);
        Assert.Equal(2, _bridge.All("savedoc").Length); // the stop came after the second save, which wrote the backup
        Assert.Equal(Decoys.OrderBy(x => x), Directory.GetFiles(MasterDir, "*.rvt").Select(Path.GetFileName).Where(n => n != Path.GetFileName(_master)).OrderBy(x => x));
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Equal(before, File.ReadAllBytes(LockPath));
    }

    [Fact]
    public async Task An_already_open_clean_master_is_checked_where_it_stands_and_left_open()
    {
        _bridge.OpenDocs[_master] = false;

        await PublishAsync();

        Assert.DoesNotContain(_bridge.All("opendoc"), r => r["path"]!.GetValue<string>() == _master);
        Assert.DoesNotContain(_bridge.All("closedoc"), r => r["doc"]!.GetValue<string>() == "KOR-Standard-Details-R24");
        Assert.Equal("check", _bridge.All("sheetlayout")[0]["mode"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(true, "with unsaved changes")]
    [InlineData(null, "did not say whether it has unsaved changes")]
    public async Task An_open_master_with_unsaved_or_unknown_changes_stops_before_the_check(bool? modified, string expected)
    {
        _bridge.OpenDocs[_master] = modified;
        var before = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains(expected, error.Message);
        Assert.Empty(_bridge.All("sheetlayout"));
        Assert.DoesNotContain("preparestandarddetailspublish", _bridge.Verbs());
        Assert.Contains(_master, _bridge.OpenDocs.Keys); // the gatekeeper's open MASTER is not closed under her
        Assert.Equal(before, File.ReadAllBytes(LockPath));
    }

    [Fact]
    public async Task A_master_open_that_fails_after_revit_opened_it_still_closes_the_master()
    {
        _bridge.FailOpenOf = _master;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("could not be checked", error.Message);
        Assert.Contains("reply was lost", error.Message);
        Assert.Empty(_bridge.All("sheetlayout"));
        Assert.Equal("KOR-Standard-Details-R24", _bridge.Single("closedoc")["doc"]!.GetValue<string>());
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys);
    }

    [Fact]
    public async Task A_refused_record_is_reported_loudly_and_the_replaced_master_stays()
    {
        _recorder.Reply = new OfficeBuildRecordResult(false, "RecordOfficeBuild: a view is listed twice on one sheet.", null);

        var result = await PublishAsync();

        Assert.Equal("built master", File.ReadAllText(_master));
        Assert.Contains("NOT recorded", result.BuildRecordFailure);
        Assert.Contains("a view is listed twice on one sheet", result.BuildRecordFailure);
        Assert.Contains("The next publish is held (the MASTER no longer matches build 1)", result.BuildRecordFailure);
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        Assert.StartsWith("MASTER publish completed." + Environment.NewLine + Environment.NewLine + "WARNING - THE BUILD WAS NOT RECORDED:", summary);
    }

    [Fact]
    public async Task A_commit_that_fails_before_the_replace_leaves_the_lock_failed_not_restored()
    {
        _recorder.FailBeforeReplace = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("MASTER replacement failed after verification", error.Message);
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Contains("\"phase\":\"failed\"", File.ReadAllText(LockPath)); // the catch's record stands; the finally does not overwrite it
        Assert.Empty(_recorder.Events);
    }

    // ------------------------------------------------------------------ Audit 18 Dec (BRIEF-SD-FIX-O-A): F03, F24, F25, F26, row 10361

    private string ArchiveDir => Path.Combine(MasterDir, "_archive");

    /// <summary>F03: a MASTER saved in Revit while the publish runs (here: during the sheet build) is not replaced.</summary>
    [Fact]
    public async Task A_master_saved_while_the_publish_runs_is_not_replaced()
    {
        _bridge.OnApply = () => File.WriteAllText(_master, "a note edited in Revit and saved");
        var lockBefore = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);
        Assert.Equal("MasterChangedDuringPublishException", error.GetType().Name);

        Assert.Contains("The MASTER file changed while the publish was running", error.Message);
        Assert.Equal("a note edited in Revit and saved", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);                       // refused before the commit was even started
        Assert.False(Directory.Exists(ArchiveDir));          // no backup: nothing was replaced
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath)); // the lock as the last publish left it
    }

    /// <summary>F03: a save in the last moment - after the full read again, inside the commit - is caught by the size and write time.</summary>
    [Fact]
    public async Task A_master_saved_inside_the_commit_just_before_the_replace_is_not_replaced()
    {
        _recorder.BeforeReplace = () => File.WriteAllText(_master, "saved at the very last moment");
        var lockBefore = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);
        Assert.Equal("MasterChangedDuringPublishException", error.GetType().Name);

        Assert.Contains("Nothing was published", error.Message);
        Assert.Equal("saved at the very last moment", File.ReadAllText(_master));
        Assert.Null(_recorder.Kind); // no build recorded
        Assert.False(Directory.Exists(ArchiveDir));
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
    }

    /// <summary>F03: the confirm box says what is checked, and that every other MASTER edit is replaced.</summary>
    [Fact]
    public void The_publish_box_says_only_sheet_positions_are_checked_and_other_master_edits_are_replaced()
    {
        Assert.DoesNotContain("any edit made to it in Revit stops the publish", StandardDetailsWindow.PublishConfirmChecks);
        Assert.Contains("positions of the details and their titles on the standard sheets", StandardDetailsWindow.PublishConfirmChecks);
        Assert.Contains("ANY OTHER EDIT saved into the MASTER", StandardDetailsWindow.PublishConfirmChecks);
        Assert.Contains("is NOT checked and is replaced", StandardDetailsWindow.PublishConfirmChecks);
    }

    /// <summary>F24: no promoter, no publish - not even a ping; the MASTER and the lock untouched.</summary>
    [Fact]
    public async Task A_publish_with_no_promoter_connection_does_not_start()
    {
        var lockBefore = File.ReadAllBytes(LockPath);
        var publisher = new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge"), log: _log), _catalogue,
            new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), null, null);

        foreach (var allow in new[] { false, true })
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(TimeSpan.FromSeconds(15), "f24-test", allowPdfCaptureFailures: allow));
            Assert.StartsWith("No KorStandards promoter connection is configured on this PC", error.Message);
        }

        Assert.Empty(_bridge.Requests());
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
    }

    /// <summary>F25: a build that was not recorded leaves the lock "unrecorded" and the next publish holds until a later build
    /// (a Save layout) is recorded; then it runs.</summary>
    [Fact]
    public async Task After_a_build_that_was_not_recorded_the_next_publish_holds_until_save_layout_records_one()
    {
        _recorder.Reply = new OfficeBuildRecordResult(false, "RecordOfficeBuild failed.", null);
        var first = await PublishAsync();
        Assert.NotNull(first.BuildRecordFailure);
        Assert.Contains("\"phase\":\"unrecorded\"", File.ReadAllText(LockPath));
        Assert.Contains("\"unrecordedAfterBuild\":1", File.ReadAllText(LockPath));
        File.WriteAllText(_master, "the master the first publish built");
        var requestsBefore = _bridge.Requests().Length;

        var held = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync); // the catalogue's last build is still build 1

        Assert.Contains("Use Save layout to record the MASTER's sheets, then publish again. Nothing was published.", held.Message);
        Assert.DoesNotContain(_bridge.Requests().Skip(requestsBefore), r => r["verb"]!.GetValue<string>() is "opendoc" or "savedoc" or "sheetlayout");
        Assert.Equal("the master the first publish built", File.ReadAllText(_master));
        Assert.Contains("\"phase\":\"unrecorded\"", File.ReadAllText(LockPath)); // still held

        _catalogue.LastBuild = _catalogue.LastBuild! with { Id = 2, Kind = "save-layout" }; // Save layout recorded build 2
        _recorder.Reply = new OfficeBuildRecordResult(true, "Recorded build 78.", 78);
        _bridge.ForgetDeletes(); // the fake's temp copy deleted view 103 in the first publish; the authoring file still has it
        await Task.Delay(1100);  // the MASTER backup is named to the second; the first publish's is there

        var third = await PublishAsync();

        Assert.Null(third.BuildRecordFailure);
        Assert.Contains("\"phase\":\"complete\"", File.ReadAllText(LockPath));
    }

    /// <summary>F26: five later-named backups beside the MASTER (a clock put right) do not get this publish's backup deleted; the
    /// prune runs after the record, and keeps it.</summary>
    [Fact]
    public async Task The_backup_this_publish_made_survives_the_prune_even_with_five_later_named_ones()
    {
        Directory.CreateDirectory(ArchiveDir);
        var future = Enumerable.Range(1, 5).Select(i => Path.Combine(ArchiveDir, $"KOR-Standard-Details-R24.2099010{i}-000000.rvt")).ToArray();
        foreach (var f in future) File.WriteAllText(f, "a later-named backup");

        var result = await PublishAsync();

        Assert.NotNull(result.BackupPath);
        Assert.Equal("last good master", File.ReadAllText(result.BackupPath!));
        Assert.Equal(5, Directory.GetFiles(ArchiveDir, "KOR-Standard-Details-R24.*.rvt").Length); // its own + the 4 newest others
    }

    /// <summary>F26: a commit that fails after the replace restores from the backup this publish made: nothing is pruned first.</summary>
    [Fact]
    public async Task A_commit_failing_after_the_replace_restores_the_master_from_a_backup_nothing_pruned()
    {
        Directory.CreateDirectory(ArchiveDir);
        foreach (var i in Enumerable.Range(1, 5)) File.WriteAllText(Path.Combine(ArchiveDir, $"KOR-Standard-Details-R24.2099010{i}-000000.rvt"), "a later-named backup");
        _recorder.AfterReplace = () => throw new InvalidOperationException("the commit failed after the replace");
        _recorder.RestoreOnFailure = true;

        await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Equal(6, Directory.GetFiles(ArchiveDir, "KOR-Standard-Details-R24.*.rvt").Length); // nothing deleted
    }

    /// <summary>Row 10361: a bridge nobody answers fails the publish on its first ping within AuthoringFile.FirstAnswerTimeout (60 s),
    /// not the 15 minutes the publish gives the rest; nothing else is asked, the lock is put back. Takes about a minute.</summary>
    [Fact]
    [Trait("Speed", "Slow")] // waits the 60 s first-answer timeout
    public async Task A_publish_with_no_revit_answering_fails_on_its_first_ping_within_the_first_answer_timeout()
    {
        var silent = Path.Combine(_folder, "silent-bridge");
        Directory.CreateDirectory(Path.Combine(silent, "inbox"));
        var lockBefore = File.ReadAllBytes(LockPath);
        var publisher = new MasterPublisher(new DrafterBridgeClient(silent, log: _log), _catalogue,
            new StandardDetailsMasterPublishOptions(_authoring, _master, silent), _recorder, null);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(TimeSpan.FromMinutes(15), "row-10361-test"));

        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(59), TimeSpan.FromSeconds(90)); // AuthoringFile.FirstAnswerTimeout, 60 s
        Assert.StartsWith("No Revit answering on the Revit computer: it did not answer within 60 seconds.", error.Message);
        Assert.IsType<TimeoutException>(error.InnerException);
        Assert.Empty(Directory.GetFiles(Path.Combine(silent, "inbox"), "*.json")); // the ping was withdrawn; nothing else was sent
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
        Assert.Equal("last good master", File.ReadAllText(_master));
    }

    [Fact]
    public void The_no_revit_message_names_the_computer_from_the_bridge_share()
    {
        var options = new StandardDetailsMasterPublishOptions(@"C:\a.rvt", @"C:\m.rvt", @"\\KOR-302N\standard-details-r24");
        Assert.Equal("No Revit answering on KOR-302N: it did not answer within 60 seconds. Open Revit there (with no message box waiting), then publish again. Nothing was published.",
            MasterPublisher.NoRevitAnswering(options, AuthoringFile.FirstAnswerTimeout));
    }

    [Fact]
    public void The_build_goes_to_the_bridge_as_sheets_and_to_the_procedure_as_its_nine_names()
    {
        var placements = new[]
        {
            new OfficeBuildPlacement(Sheet, 101, 10.004, 20.005, 100, 80, 1, -2, 50),
            new OfficeBuildPlacement(Sheet, 102, 120, 20, 90, 60, null, null, null),
            new OfficeBuildPlacement("D1.02", 103, 5, 5, 50, 50, 1, null, 3),
        };

        var sheets = JsonSerializer.SerializeToNode(OfficeBuildPayload.ToSheets(placements))!.AsArray();
        Assert.Equal(new[] { "D1.01", "D1.02" }, sheets.Select(s => s!["sheet"]!.GetValue<string>()).ToArray());
        var first = sheets[0]!["placements"]!.AsArray();
        Assert.Equal(new[] { "height_mm", "label_line_mm", "label_offset_mm", "left_mm", "top_mm", "viewId", "width_mm" },
            first[0]!.AsObject().Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "height_mm", "left_mm", "top_mm", "viewId", "width_mm" }, // nothing stated, nothing sent
            first[1]!.AsObject().Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        var half = sheets[1]!["placements"]![0]!.AsObject(); // an offset needs both axes; the line stands alone
        Assert.False(half.ContainsKey("label_offset_mm"));
        Assert.Equal(3, half["label_line_mm"]!.GetValue<double>());

        var record = JsonNode.Parse(OfficeBuildPayload.ToRecordJson(placements))!.AsArray();
        Assert.Equal(new[] { "heightMm", "labelLineMm", "labelOffsetXmm", "labelOffsetYmm", "leftMm", "sheet", "topMm", "viewId", "widthMm" },
            record[0]!.AsObject().Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(10.00m, record[0]!["leftMm"]!.GetValue<decimal>());
        Assert.Equal(20.01m, record[0]!["topMm"]!.GetValue<decimal>()); // the column's 2 places, away from zero
        Assert.Null(record[1]!["labelOffsetXmm"]);

        // Slowest sheetlayout measured on KOR-302N: apply with 1 move, 494,077 ms (8 Dec, bridge 1.0.75). Never a short default.
        Assert.True(MasterPublisher.MinimumSheetLayoutTimeout >= TimeSpan.FromMinutes(20));
    }

    [Fact]
    public void The_drift_summary_names_counts_by_kind_and_says_where_the_rest_are()
    {
        var build = new OfficeBuild(4, "publish", "KOR-Standard-Details-R24.rvt", "tester", new DateTimeOffset(2026, 12, 7, 20, 0, 0, TimeSpan.Zero),
            new[] { new OfficeBuildPlacement(Sheet, 101, 1, 1, 1, 1, null, null, null) });
        var findings = Enumerable.Range(1, 45).Select(i => new SheetLayoutFinding(i % 3 == 0 ? "label-changed" : "moved", Sheet, i, i, "detail", $"KOR-D-{i:00000}")).ToList();

        var text = StandardDetailsWindow.BuildMasterDriftSummary(new MasterPublishDriftException(build, findings));

        Assert.StartsWith(MasterPublishDriftException.Instruction, text);
        Assert.Contains("45 difference(s) - label-changed 15, moved 30.", text);
        Assert.Contains("D1.01 KOR-D-00040 [moved] detail", text);
        Assert.DoesNotContain("KOR-D-00041", text);
        Assert.Contains("... 5 more; every difference is listed in the Operations log.", text);
        Assert.Contains("KOR-D-00045", new MasterPublishDriftException(build, findings).Message); // the exception carries every one
    }

    // ------------------------------------------------------------------ Publish speed (board row 9674): the stored hashes, the step log

    // sync-over-async OK: test helper on an xUnit worker thread with no synchronization context; the hash is a file read
    private static string Sha(string path) => StandardDetailsFileStore.Sha256OfFileAsync(path).GetAwaiter().GetResult();

    private static string Sha(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>An AUTHORING file on disk, and the office layout equal to the last build's placements (view 101 as built; view 102's
    /// title values are ones the build did not state, which never count as a difference).</summary>
    private void AuthoringOnDiskAndLayoutAsBuilt()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_authoring)!);
        File.WriteAllText(_authoring, "authoring as saved");
        _catalogue.OfficeLayout[0] = _catalogue.OfficeLayout[0] with { Payload = _catalogue.OfficeLayout[0].Payload with { LeftMm = 10, LabelLineMm = 50 } };
    }

    private async Task<string> CatalogueShaAsync()
        => PublishSkip.CatalogueSha256(await _catalogue.LoadApprovedDetailNumbersAsync(),
            await _catalogue.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true), await _catalogue.LoadOfficeLayoutAsync());

    [Fact]
    public async Task Nothing_to_publish_when_the_master_authoring_catalogue_and_layout_equal_the_last_publish()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        _catalogue.LastBuild = _catalogue.LastBuild! with { Kind = "publish", Hashes = new OfficeBuildHashes(Sha(_master), Sha(_authoring), await CatalogueShaAsync()) };
        var lockBefore = File.ReadAllBytes(LockPath);

        var result = await PublishAsync();

        Assert.NotNull(result.NothingToPublish);
        Assert.StartsWith("Nothing to publish", result.NothingToPublish);
        Assert.Equal(result.NothingToPublish, StandardDetailsWindow.BuildMasterPublishSummary(result));
        Assert.Equal(new[] { "ping", "query", "query" }, _bridge.Verbs()); // the ping and the two file formats: no model opened
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
    }

    [Theory]
    [InlineData("authoring")]
    [InlineData("catalogue")]
    [InlineData("layout")]
    [InlineData("save-layout")]
    public async Task Any_one_input_changed_publishes_in_full(string changed)
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        var hashes = new OfficeBuildHashes(Sha(_master), Sha(_authoring), await CatalogueShaAsync());
        _catalogue.LastBuild = _catalogue.LastBuild! with { Kind = changed == "save-layout" ? "save-layout" : "publish", Hashes = hashes };
        switch (changed)
        {
            case "authoring": File.WriteAllText(_authoring, "authoring saved again"); break;
            case "catalogue": _catalogue.OfficeLayout[1] = _catalogue.OfficeLayout[1] with { Payload = _catalogue.OfficeLayout[1].Payload with { Instructions = "new words" } }; break;
            case "layout": _catalogue.LastBuild = _catalogue.LastBuild with { Placements = new[] { _catalogue.LastBuild.Placements[0] with { LeftMm = 11 }, _catalogue.LastBuild.Placements[1] } }; break;
        }

        var result = await PublishAsync();

        Assert.Null(result.NothingToPublish);
        Assert.Contains("savedoc", _bridge.Verbs());
        Assert.Equal("built master", File.ReadAllText(_master));
        // The MASTER's hash still equals the last build's in every case, so the drift check is never sent to Revit.
        Assert.DoesNotContain(_bridge.All("sheetlayout"), r => r["mode"]!.GetValue<string>() == "check");
    }

    // ------------------------------------------------------------------ The file publish and Save layout build from (row 9677)

    /// <summary>Saves the authoring file with a write time no other save has.</summary>
    private void SaveAuthoring(string content)
    {
        File.WriteAllText(_authoring, content);
        File.SetLastWriteTimeUtc(_authoring, new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc).AddMinutes(++_authoringSaves));
    }

    private int _authoringSaves;

    /// <summary>The authoring file open in Revit as it was before the last save, as the previous publish leaves it.</summary>
    private void AuthoringLeftOpenFromBefore()
    {
        _bridge.OpenDocs[_authoring] = false;
        _bridge.LoadedAs[_authoring] = "authoring of the last publish";
        SaveAuthoring("authoring as saved");
    }

    [Fact]
    public async Task A_publish_builds_from_the_saved_authoring_file_not_a_copy_left_open()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        AuthoringLeftOpenFromBefore();
        _bridge.ExportPdfs = true;

        var result = await PublishAsync();

        Assert.Null(result.NothingToPublish);
        Assert.Equal("authoring as saved", _bridge.BuiltFrom);
        Assert.Equal(Sha(_authoring), _recorder.Hashes!.AuthoringSha256); // the hash recorded is of the file that was built from
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys);
    }

    /// <summary>The stored drawings are captured with Revit's black lines (Jim, 16 Dec: yellow cannot be read on white). "bw" is
    /// the word the bridge's exportviews takes for it. Does not cover what Revit then draws, or the drawings already stored.</summary>
    [Fact]
    public async Task A_publish_captures_the_drawings_in_black_and_white()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        SaveAuthoring("authoring as saved");
        _bridge.ExportPdfs = true;

        await PublishAsync();

        var exports = _bridge.All("exportviews");
        Assert.NotEmpty(exports);
        Assert.All(exports, r => Assert.Equal("bw", r["colors"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Unsaved_authoring_edits_on_the_Revit_computer_stop_the_publish_before_anything_is_built()
    {
        _bridge.OpenDocs[_authoring] = true;
        var lockBefore = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Equal("The authoring file is open on the Revit computer with unsaved changes. Save it or close it there, then try again. Nothing was published.", error.Message);
        Assert.DoesNotContain(_bridge.Verbs(), v => v is "opendoc" or "closedoc" or "preparestandarddetailspublish" or "savedoc");
        Assert.True(_bridge.OpenDocs[_authoring]); // the edits are still there
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
        Assert.Empty(_recorder.Events);
    }

    [Fact]
    public async Task An_authoring_file_saved_while_the_publish_runs_stops_it_before_the_master_is_replaced()
    {
        _bridge.OnApply = () => SaveAuthoring("saved by a gatekeeper meanwhile");
        var lockBefore = File.ReadAllBytes(LockPath);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Equal("The authoring file was saved while the publish was running, so the master was not replaced. Publish again to use the saved file. Nothing was published.", error.Message);
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
        Assert.Equal(Decoys.OrderBy(x => x), Directory.GetFiles(MasterDir, "*.rvt").Select(Path.GetFileName).Where(n => n != Path.GetFileName(_master)).OrderBy(x => x)); // no temp left
    }

    [Fact]
    public async Task An_authoring_file_out_of_reach_at_the_end_stops_the_publish_before_the_master_is_replaced()
    {
        _bridge.OnApply = () => File.Delete(_authoring);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Equal("The authoring file cannot be reached any more, so it is not known whether it was saved while the publish was running. The master was not replaced. Nothing was published.", error.Message);
        Assert.Equal("last good master", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
    }

    [Fact]
    public async Task An_authoring_file_saved_between_its_hash_and_its_opening_stops_the_publish()
    {
        var saveAfterTheHash = new OnStep("MASTER and AUTHORING hashes", () => SaveAuthoring("saved just after it was hashed"));
        var log = new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(saveAfterTheHash).CreateLogger();
        var publisher = new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge"), log: log), _catalogue,
            new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), _recorder, null);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => publisher.PublishAsync(TimeSpan.FromSeconds(15), "row-9677-test", allowPdfCaptureFailures: true));

        Assert.Equal("The authoring file was saved while the publish was starting. Publish again to use the saved file. Nothing was published.", error.Message);
        Assert.DoesNotContain("preparestandarddetailspublish", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));
    }

    private sealed class OnStep(string step, Action act) : Serilog.Core.ILogEventSink
    {
        public void Emit(Serilog.Events.LogEvent logEvent)
        {
            if (logEvent.Properties.TryGetValue("Step", out var name) && name.ToString().Contains(step, StringComparison.Ordinal)) act();
        }
    }

    [Fact]
    public async Task Save_layout_opens_the_saved_authoring_file_again_and_holds_the_publish_lock()
    {
        AuthoringLeftOpenFromBefore();
        var lockBefore = File.ReadAllBytes(LockPath);
        var held = false;
        _bridge.OnRead = () => held = Record.Exception(() => File.ReadAllBytes(LockPath)) is IOException;

        await SaveLayoutAsync();

        Assert.Equal("authoring as saved", _bridge.LoadedAs[_authoring]);
        Assert.True(held);
        Assert.Equal(lockBefore, File.ReadAllBytes(LockPath));
        Assert.Equal(new[] { "save-layout" }, _recorder.Events);
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys);
    }

    [Fact]
    public async Task Unsaved_authoring_edits_on_the_Revit_computer_stop_Save_layout()
    {
        _bridge.OpenDocs[_authoring] = true;

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(SaveLayoutAsync);

        Assert.Equal("The authoring file is open on the Revit computer with unsaved changes. Save it or close it there, then try again. Nothing was saved.", error.Message);
        Assert.DoesNotContain(_bridge.Verbs(), v => v is "opendoc" or "closedoc" or "sheetlayout");
        Assert.True(_bridge.OpenDocs[_authoring]);
        Assert.Empty(_recorder.Events);
    }

    [Fact]
    public async Task A_master_whose_hash_equals_the_last_builds_is_not_opened_for_the_check()
    {
        _catalogue.LastBuild = _catalogue.LastBuild! with { Kind = "publish", Hashes = new OfficeBuildHashes(Sha(_master), null, null) };

        var result = await PublishAsync();

        Assert.DoesNotContain(_bridge.All("sheetlayout"), r => r["mode"]!.GetValue<string>() == "check");
        Assert.DoesNotContain(_bridge.All("opendoc"), r => r["path"]!.GetValue<string>() == _master);
        var build = Assert.IsType<MasterPublishSheetBuild>(result.SheetBuild);
        Assert.True(build.CheckSkippedByHash);
        Assert.Contains("MASTER unchanged since build 1 (publish): its file hash equals the one recorded", StandardDetailsWindow.BuildMasterPublishSummary(result));
        Assert.Equal("built master", File.ReadAllText(_master));
    }

    [Fact]
    public async Task A_master_whose_hash_differs_is_still_checked_in_revit_and_refused()
    {
        _catalogue.LastBuild = _catalogue.LastBuild! with { Kind = "publish", Hashes = new OfficeBuildHashes(new string('0', 64), null, null) };
        _bridge.CheckFindings.Add(new { kind = "moved", sheet = Sheet, viewId = 101, viewportId = 9001, detail = "top-left at (12, 20) mm, stored (10, 20)" });

        var drift = await Assert.ThrowsAsync<MasterPublishDriftException>(PublishAsync);

        Assert.Equal("KOR-D-00001", Assert.Single(drift.Findings).DetailNumber);
        Assert.Equal("check", _bridge.Single("sheetlayout")["mode"]!.GetValue<string>());
        Assert.DoesNotContain("preparestandarddetailspublish", _bridge.Verbs());
        Assert.Equal("last good master", File.ReadAllText(_master));
    }

    [Fact]
    public async Task A_master_open_with_unsaved_changes_stops_the_publish_even_when_its_file_hash_matches()
    {
        _catalogue.LastBuild = _catalogue.LastBuild! with { Kind = "publish", Hashes = new OfficeBuildHashes(Sha(_master), null, null) };
        _bridge.OpenDocs[_master] = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("with unsaved changes", error.Message);
        Assert.DoesNotContain("preparestandarddetailspublish", _bridge.Verbs());
        Assert.Contains(_master, _bridge.OpenDocs.Keys);
    }

    [Fact]
    public async Task The_build_records_the_hash_of_the_master_read_back_from_the_share_not_the_temps()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        _bridge.ExportPdfs = true; // a complete capture: every hash is recorded
        // The share holds other bytes than the temp the publish wrote: what is recorded must be what the next publish will read.
        _recorder.AfterReplace = () => File.AppendAllText(_master, " as the share holds it");

        var result = await PublishAsync();

        Assert.True(result.PdfCaptureComplete, string.Join("; ", result.PdfCapture.Failures));

        var hashes = Assert.IsType<OfficeBuildHashes>(_recorder.Hashes);
        Assert.Equal(Sha(System.Text.Encoding.UTF8.GetBytes("built master as the share holds it")), hashes.MasterSha256);
        Assert.NotEqual(Sha(System.Text.Encoding.UTF8.GetBytes("built master")), hashes.MasterSha256);
        Assert.Equal(Sha(_authoring), hashes.AuthoringSha256);
        Assert.Equal(await CatalogueShaAsync(), hashes.CatalogueSha256);
    }

    private static FileStamp StampOf(string path) => StandardDetailsShareFiles.Instance.Stamp(path) ?? throw new FileNotFoundException(path); // one stat, as the app's

    // ------------------------------------------------------------------ F04 (audit 18 Dec): the models are hashed on the Revit computer

    /// <summary>F04: AUTHORING and the MASTER are hashed by the bridge (fileinfo "hash": true, 1.0.87) at the start, the MASTER again just
    /// before the replace (F03) and once more after it - four hashes, and the hashes the build records are the bridge's (a hash only the
    /// bridge gives is the one recorded), so this PC did not hash the files itself.</summary>
    [Fact]
    public async Task Both_models_are_hashed_on_the_revit_computer_and_the_build_records_the_bridges_hashes()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        _bridge.ExportPdfs = true;
        var bridgeOnly = new string('c', 64);
        _bridge.SaysHash = path => string.Equals(path, _authoring, StringComparison.OrdinalIgnoreCase) ? bridgeOnly : null;

        await PublishAsync();

        Assert.Equal(new[] { _authoring, _master, _master, _master }, _bridge.Hashed);
        Assert.Equal(4, _bridge.All("query").Count(r => r["kind"]!.GetValue<string>() == "fileinfo" && r["hash"]?.GetValue<bool>() == true)); // the format reads send no hash
        var hashes = Assert.IsType<OfficeBuildHashes>(_recorder.Hashes);
        Assert.Equal(bridgeOnly.ToUpperInvariant(), hashes.AuthoringSha256);
        Assert.Equal(Sha(_master), hashes.MasterSha256);
    }

    /// <summary>F04: a bridge that gives no hash (before 1.0.87) stops the publish before any model is opened; nothing is read here instead.</summary>
    [Fact]
    public async Task A_bridge_that_gives_no_hash_stops_the_publish_before_any_model_opens()
    {
        _bridge.HashesFiles = false;
        var before = File.ReadAllBytes(_master);

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("The Revit computer gave no hash of the authoring file (it needs KOR.Drafter bridge 1.0.87 or later), and this PC never reads the models itself. Nothing was published. Tell Ian.",
            error.Message + " " + error.InnerException?.Message);
        Assert.Empty(_bridge.All("opendoc"));
        Assert.Equal(before, File.ReadAllBytes(_master));
        Assert.Empty(_recorder.Events);
    }

    /// <summary>F04 + F03: the MASTER saved while the bridge hashes it again before the replace ("stable": false) is not replaced.</summary>
    [Fact]
    public async Task A_master_saved_while_the_bridge_hashes_it_again_is_not_replaced()
    {
        var masterHashes = 0;
        _bridge.WhileHashing = path =>
        {
            if (string.Equals(path, _master, StringComparison.OrdinalIgnoreCase) && ++masterHashes == 2) File.WriteAllText(_master, "saved while it was hashed again");
        };

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(PublishAsync);

        Assert.Equal("MasterChangedDuringPublishException", error.GetType().Name);
        Assert.Equal("saved while it was hashed again", File.ReadAllText(_master));
        Assert.Empty(_recorder.Events);
        Assert.False(Directory.Exists(ArchiveDir));
    }

    [Fact]
    public async Task The_build_records_each_files_size_and_write_time_beside_its_hash()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        _bridge.ExportPdfs = true;

        await PublishAsync();

        var hashes = Assert.IsType<OfficeBuildHashes>(_recorder.Hashes);
        Assert.Equal(StampOf(_master), hashes.MasterStamp);       // the MASTER as replaced, read back
        Assert.Equal(StampOf(_authoring), hashes.AuthoringStamp);
    }

    /// <summary>F04 (audit 18 Dec), turned round: until 18 Dec this test asserted that recorded hashes were REUSED when the size and
    /// write time matched, and so answered "nothing to publish" for files whose bytes were not the recorded ones.</summary>
    [Fact]
    public async Task Files_whose_size_and_write_time_equal_the_last_builds_are_still_read_in_full_before_anything_is_skipped()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        // Recorded hashes that are NOT the files' own, beside the files' own stamps: only a reuse could make them match.
        var recordedMaster = new string('A', 64);
        var recordedAuthoring = new string('B', 64);
        _catalogue.LastBuild = _catalogue.LastBuild! with
        {
            Kind = "publish",
            Hashes = new OfficeBuildHashes(recordedMaster, recordedAuthoring, await CatalogueShaAsync(), StampOf(_master), StampOf(_authoring)),
        };

        var result = await PublishAsync();

        Assert.Null(result.NothingToPublish);
        Assert.Equal("check", _bridge.All("sheetlayout").First()["mode"]!.GetValue<string>()); // the drift check was not skipped either
        Assert.Equal("built master", File.ReadAllText(_master));
    }

    /// <summary>F04: the case itself - a MASTER rewritten with other bytes of the same length, its old write time put back. Its recorded
    /// hash and stamp are of the bytes before; the publish must see the change (the drift check runs, nothing is skipped).</summary>
    [Fact]
    public async Task A_master_rewritten_with_other_bytes_but_the_same_size_and_write_time_is_not_judged_unchanged()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        var stamp = StampOf(_master);
        _catalogue.LastBuild = _catalogue.LastBuild! with
        {
            Kind = "publish",
            Hashes = new OfficeBuildHashes(Sha(_master), Sha(_authoring), await CatalogueShaAsync(), stamp, StampOf(_authoring)),
        };
        File.WriteAllText(_master, "LAST GOOD MASTER"); // same length as "last good master"
        File.SetLastWriteTimeUtc(_master, stamp.WrittenUtc);
        Assert.Equal(stamp, StampOf(_master));

        var result = await PublishAsync();

        Assert.Null(result.NothingToPublish);
        Assert.False(Assert.IsType<MasterPublishSheetBuild>(result.SheetBuild).CheckSkippedByHash);
        Assert.Equal("check", _bridge.All("sheetlayout").First()["mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_file_whose_write_time_moved_is_read_in_full_even_with_a_recorded_stamp()
    {
        AuthoringOnDiskAndLayoutAsBuilt();
        var stamp = StampOf(_master);
        _catalogue.LastBuild = _catalogue.LastBuild! with
        {
            Kind = "publish",
            Hashes = new OfficeBuildHashes(new string('A', 64), Sha(_authoring), await CatalogueShaAsync(), stamp, StampOf(_authoring)),
        };
        File.SetLastWriteTimeUtc(_master, stamp.WrittenUtc.AddSeconds(2)); // saved again, same bytes, same size

        var result = await PublishAsync();

        Assert.Null(result.NothingToPublish); // the real hash was read and differs from the recorded 'A...A'
        Assert.Equal("check", _bridge.All("sheetlayout").First()["mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_publish_with_incomplete_pdf_capture_records_no_authoring_or_catalogue_hash_so_the_next_one_runs_in_full()
    {
        AuthoringOnDiskAndLayoutAsBuilt(); // the fake's exports all fail; the publish is told to allow it (the "publish anyway" path)

        var result = await PublishAsync();

        Assert.False(result.PdfCaptureComplete);
        var hashes = Assert.IsType<OfficeBuildHashes>(_recorder.Hashes);
        Assert.Equal(Sha(_master), hashes.MasterSha256); // the MASTER read back: the drift check's skip stays sound
        Assert.Null(hashes.AuthoringSha256);
        Assert.Null(hashes.CatalogueSha256);
        // And so the next publish, nothing else changed, is not "nothing to publish".
        var next = _catalogue.LastBuild! with { Kind = "publish", Hashes = hashes };
        Assert.False(PublishSkip.Decide(next, new OfficeBuildHashes(Sha(_master), Sha(_authoring), await CatalogueShaAsync()), false,
            OfficeLayoutSave.Plan(await _catalogue.LoadOfficeLayoutAsync(), next.Placements, new Dictionary<long, string>())).NothingToPublish);
    }

    [Fact]
    public void The_skip_decisions_need_every_hash_known_and_equal()
    {
        var at = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        var placements = new[] { new OfficeBuildPlacement(Sheet, 101, 1, 1, 1, 1, null, null, null) };
        var same = new OfficeBuildHashes("AA", "BB", "CC");
        var build = new OfficeBuild(9, "publish", "m.rvt", "t", at, placements, same);
        var noChange = new OfficeLayoutPlan(Array.Empty<OfficeLayoutSheetSave>(), Array.Empty<string>(), Array.Empty<string>(), 1, 1);

        Assert.True(PublishSkip.Decide(build, same with { MasterSha256 = "aa" }, false, noChange).NothingToPublish); // hex case does not matter
        Assert.False(PublishSkip.Decide(build, same with { AuthoringSha256 = null }, false, noChange).NothingToPublish);
        Assert.False(PublishSkip.Decide(build with { Hashes = null }, same, false, noChange).NothingToPublish);
        Assert.False(PublishSkip.Decide(build, same, true, noChange).NothingToPublish);
        Assert.False(PublishSkip.Decide(build, same, false, null).NothingToPublish);
        Assert.False(PublishSkip.Decide(build with { Kind = "baseline" }, same, false, noChange).NothingToPublish);
        Assert.Contains("AUTHORING's hash differs", PublishSkip.Decide(build, same with { AuthoringSha256 = "BC" }, false, noChange).Why);

        Assert.False(PublishSkip.DriftCheckNeeded(build, "aa"));
        Assert.True(PublishSkip.DriftCheckNeeded(build, null));                       // a MASTER that could not be hashed is checked
        Assert.True(PublishSkip.DriftCheckNeeded(build with { Hashes = null }, "AA")); // a build recorded without a hash: checked
        Assert.True(PublishSkip.DriftCheckNeeded(build, "AB"));
    }

    [Fact]
    public async Task A_publish_logs_every_step_and_every_bridge_call()
    {
        await PublishAsync();

        var messages = _sink.Messages;
        foreach (var step in new[] { "ping and file formats", "catalogue reads", "MASTER and AUTHORING hashes", "open AUTHORING", "drift check in Revit",
                     "AUTHORING views and prefixes", "prepare (permit)", "save-as temp", "delete 1 non-approved view(s)", "sheet build (apply", "save temp", "verify temp views and prefixes",
                     "read the built sheets", "PDF capture", "release the temp document", "commit:", "hash the MASTER read back", "record the build",
                     "remove the temp's Revit backups; published" })
            Assert.Contains(messages, m => m.StartsWith("\"Publish to Master\" step: \"" + step, StringComparison.Ordinal) && m.Contains("ms since the start"));
        var requests = _bridge.Requests().Length;
        Assert.Equal(requests, messages.Count(m => m.Contains(": queued (share clock minus PC clock", StringComparison.Ordinal)));
        Assert.Equal(requests, messages.Count(m => m.Contains("reply detected at")));
        Assert.Equal(requests, messages.Count(m => m.Contains("reply read")));
    }

    // ------------------------------------------------------------------ Save layout (board row 9671)

    private Task<MasterLayoutSaveResult> SaveLayoutAsync()
        => new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge"), log: _log), _catalogue,
                new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), _recorder, null)
            .SaveLayoutAsync(TimeSpan.FromSeconds(15), "row-9671-test");

    [Fact]
    public async Task Save_layout_reads_the_master_writes_only_the_moved_placement_and_records_what_it_read()
    {
        var result = await SaveLayoutAsync();

        // Read-only on the MASTER: opened, read, closed again (AUTHORING re-activated first); no write verb reaches Revit.
        var verbs = _bridge.Verbs();
        Assert.Equal(new[] { "opendoc", "sheetlayout", "opendoc", "closedoc" }, verbs.SkipWhile(v => v != "opendoc").Skip(1).ToArray());
        var read = _bridge.Single("sheetlayout");
        Assert.Equal("read", read["mode"]!.GetValue<string>());
        Assert.Equal(_master, read["docPath"]!.GetValue<string>());
        Assert.Equal(new long[] { 101, 102, 103 }, read["catalogueViewIds"]!.AsArray().Select(x => x!.GetValue<long>()).ToArray());
        Assert.DoesNotContain("savedoc", verbs);
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys);

        // One sheet, written whole in its order; only view 101 changed (left 5 -> 10, the title line Revit now states); the
        // fields Save layout does not own (instructions, scale, viewport type) and view 102 (no title stated) are kept as stored.
        var sheet = Assert.Single(_recorder.SavedSheets!);
        Assert.Equal((7, 70, 1), (sheet.SetId, sheet.Sheet.ProjectSheetId!.Value, sheet.Changed));
        Assert.Equal(new[] { "KOR-D-00001", "KOR-D-00002" }, sheet.Sheet.Placements.Select(p => p.DetailNumber).ToArray());
        Assert.Equal(new ProjectPlacementPayload("KOR-D-00001", 10, 20, 100, 80, "keep me", null, 10, 1, -2, 50, "No Title"), sheet.Sheet.Placements[0]);
        Assert.Equal(_catalogue.OfficeLayout[1].Payload, sheet.Sheet.Placements[1]);
        Assert.Equal(("save-layout", "KOR-Standard-Details-R24.rvt", 2), (_recorder.Kind, _recorder.Document, _recorder.Placements!.Count));
        Assert.Equal(new[] { "save-layout" }, _recorder.Events);
        Assert.Equal(77, result.BuildId);
        Assert.Equal("D1.01 KOR-D-00001: left 5 -> 10, title line - -> 50 mm", Assert.Single(result.Plan.Changes));
    }

    [Fact]
    public async Task Save_layout_refuses_an_edit_that_is_not_a_move_and_writes_nothing()
    {
        // View 102 left the sheet in Revit, and view 103 (pending) was placed on D1.02: neither is a move.
        _bridge.ReadViewports = new object[]
        {
            new { sheet = Sheet, viewportId = 9001, viewId = 101, left_mm = 10.0, top_mm = 20.0, width_mm = 100.0, height_mm = 80.0 },
            new { sheet = "D1.02", viewportId = 9004, viewId = 103, left_mm = 1.0, top_mm = 2.0, width_mm = 3.0, height_mm = 4.0 },
        };

        var refused = await Assert.ThrowsAsync<MasterLayoutSaveRefusedException>(SaveLayoutAsync);

        Assert.Equal(2, refused.Refusals.Count);
        Assert.Contains("D1.02 KOR-D-00003: on the MASTER sheet but in no office set", refused.Message);
        Assert.Contains("D1.01 KOR-D-00002: in the office set but not on the MASTER sheet", refused.Message);
        Assert.Contains("Nothing was saved", refused.Message);
        Assert.Empty(_recorder.Events);
        Assert.DoesNotContain(_master, _bridge.OpenDocs.Keys); // still closed again
    }

    [Fact]
    public async Task Save_layout_refuses_a_master_open_with_unsaved_changes_and_leaves_it_open()
    {
        _bridge.OpenDocs[_master] = true;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(SaveLayoutAsync);

        Assert.Contains("unsaved changes. Save it in Revit (Save layout reads the saved file)", error.Message);
        Assert.Contains("Nothing was saved.", error.Message);
        Assert.DoesNotContain("sheetlayout", _bridge.Verbs());
        Assert.DoesNotContain("closedoc", _bridge.Verbs());
        Assert.Empty(_recorder.Events);
    }

    [Fact]
    public async Task Save_layout_with_nothing_moved_saves_no_sheet_and_still_records_the_build()
    {
        _catalogue.OfficeLayout[0] = _catalogue.OfficeLayout[0] with { Payload = _catalogue.OfficeLayout[0].Payload with { LeftMm = 10, LabelLineMm = 50 } };

        var result = await SaveLayoutAsync();

        Assert.Empty(_recorder.SavedSheets!);
        Assert.Equal(0, result.Plan.Changed);
        Assert.Equal(new[] { "save-layout" }, _recorder.Events); // the db and Revit agree as of now: recorded, so the drift check reads 0
    }

    public async ValueTask DisposeAsync()
    {
        await _bridge.DisposeAsync();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort test cleanup; a temp folder left behind fails nothing */ }
        catch (UnauthorizedAccessException) { /* the same: best-effort test cleanup */ }
    }

    private sealed class FakeCatalogue : IMasterPublishCatalogue
    {
        internal OfficeBuild? LastBuild { get; set; } = new(1, "baseline", "KOR-Standard-Details-R24.rvt", "migration 201",
            new DateTimeOffset(2026, 12, 7, 19, 0, 0, TimeSpan.Zero), new[]
            {
                new OfficeBuildPlacement(Sheet, 101, 10, 20, 100, 80, 1, -2, 50),
                new OfficeBuildPlacement(Sheet, 102, 120, 20, 90, 60, null, null, null),
            });

        internal string? AskedFor { get; private set; }

        public Task<IReadOnlySet<string>> LoadApprovedDetailNumbersAsync()
            => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KOR-D-00001", "KOR-D-00002" });

        public Task<IReadOnlyList<CatalogueBindingRow>> LoadCatalogueBindingAsync(bool includeSheets = true, bool includeRetired = false)
            => Task.FromResult<IReadOnlyList<CatalogueBindingRow>>(new[]
            {
                new CatalogueBindingRow("KOR-D-00001", "One", "KOR-Standard-Details-Authoring-R24.rvt", 101, "A"),
                new CatalogueBindingRow("KOR-D-00002", "Two", "KOR-Standard-Details-Authoring-R24.rvt", 102, "B"),
                new CatalogueBindingRow("KOR-D-00003", "Three (pending)", "KOR-Standard-Details-Authoring-R24.rvt", 103, "C"),
            });

        public Task<OfficeBuild?> LoadLastOfficeBuildAsync(string document)
        {
            AskedFor = document;
            return Task.FromResult(LastBuild is not null && document == LastBuild.Document ? LastBuild : null);
        }

        /// <summary>The office set the fake bridge's read answers, except view 101 stored 5 mm further left and with no title line.</summary>
        internal List<OfficeLayoutRow> OfficeLayout { get; } = new()
        {
            new OfficeLayoutRow(7, 70, "Typical", Sheet, 1066.8, 762, 1, 101,
                new ProjectPlacementPayload("KOR-D-00001", 5, 20, 100, 80, "keep me", null, 10, 1, -2, null, "No Title")),
            new OfficeLayoutRow(7, 70, "Typical", Sheet, 1066.8, 762, 2, 102,
                new ProjectPlacementPayload("KOR-D-00002", 120, 20, 90, 60, null, null, null, 3, 4, 25, null)),
        };

        public Task<IReadOnlyList<OfficeLayoutRow>> LoadOfficeLayoutAsync() => Task.FromResult<IReadOnlyList<OfficeLayoutRow>>(OfficeLayout);

        /// <summary>F06: the catalogue sheets by sheet number (D1.01 is KOR-D-02001).</summary>
        internal Dictionary<string, string> SheetKeys { get; } = new(StringComparer.OrdinalIgnoreCase) { [Sheet] = "KOR-D-02001" };

        public Task<IReadOnlyDictionary<string, string>> LoadSheetDetailNumbersAsync() => Task.FromResult<IReadOnlyDictionary<string, string>>(SheetKeys);
    }

    private sealed class FakeRecorder : IMasterPublishRecorder
    {
        internal string Master { get; set; } = "";
        internal List<string> Events { get; } = new();
        internal OfficeBuildRecordResult Reply { get; set; } = new(true, "Recorded build 77 (2 placements).", 77);

        /// <summary>The drawings write fails inside the commit, before the MASTER replacement is called.</summary>
        internal bool FailBeforeReplace { get; set; }
        internal string? MasterAtRecord { get; private set; }
        internal string? Kind { get; private set; }
        internal string? Document { get; private set; }
        internal IReadOnlyList<OfficeBuildPlacement>? Placements { get; private set; }
        internal OfficeBuildHashes? Hashes { get; private set; }

        /// <summary>Runs once the MASTER is replaced, before the commit returns (a share that holds other bytes than the temp did).</summary>
        internal Action? AfterReplace { get; set; }

        /// <summary>Runs inside the commit, after the drawings are written and just before the MASTER replacement is called.</summary>
        internal Action? BeforeReplace { get; set; }

        /// <summary>An <see cref="AfterReplace"/> that throws restores the MASTER from the backup first, as the real commit does.</summary>
        internal bool RestoreOnFailure { get; set; }

        public Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings, string source, string changedBy, string basis,
            Func<string?> replaceMaster, Action<string?> restoreMaster, SqlConnection? connection = null, SqlTransaction? transaction = null)
        {
            if (FailBeforeReplace) throw new InvalidOperationException("detail.SetRenderedPdf refused the drawing."); // before Replace() runs
            DrawingKeys = drawings.Select(d => d.DetailNumber).ToList();
            BeforeReplace?.Invoke();
            Events.Add("replace");
            var backup = replaceMaster();
            try { AfterReplace?.Invoke(); }
            catch when (RestoreOnFailure)
            {
                restoreMaster(backup); // as KorStandardsPromoterRepository does when the commit fails after the replace
                throw;
            }

            return Task.FromResult(backup);
        }

        public Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
            string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null, OfficeBuildHashes? hashes = null)
        {
            Events.Add("record");
            MasterAtRecord = File.ReadAllText(Master);
            (Kind, Document, Placements, Hashes) = (kind, document, placements, hashes);
            return Task.FromResult(Reply);
        }

        /// <summary>F06: the keys of the drawings the commit stored (details and sheets).</summary>
        internal List<string>? DrawingKeys { get; private set; }

        /// <summary>F33: what detail.CheckCapturedSignature answers per detail ('same' unless set), and every (detail, signature) asked.</summary>
        internal Dictionary<string, string> SignatureOutcomes { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<string> SignaturesChecked { get; } = new();

        public Task<CapturedSignatureCheck> CheckCapturedSignatureAsync(string detailNumber, string signature, string changedBy)
        {
            lock (SignaturesChecked) SignaturesChecked.Add($"{detailNumber} {signature[..8]}");
            return Task.FromResult(new CapturedSignatureCheck(detailNumber, SignatureOutcomes.GetValueOrDefault(detailNumber, "same")));
        }

        internal IReadOnlyList<OfficeLayoutSheetSave>? SavedSheets { get; private set; }

        public Task<OfficeBuildRecordResult> SaveOfficeLayoutAsync(IReadOnlyList<OfficeLayoutSheetSave> sheets, string document,
            IReadOnlyList<OfficeBuildPlacement> read, string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null)
        {
            Events.Add("save-layout");
            (SavedSheets, Kind, Document, Placements) = (sheets, "save-layout", document, read);
            return Task.FromResult(Reply);
        }
    }

    /// <summary>Answers the bridge's file protocol (inbox/*.json -> outbox/*.json) the way bridge 1.0.74's verbs answer.</summary>
    private sealed class FakeBridge : IAsyncDisposable
    {
        private readonly string _root;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<JsonObject> _requests = new();
        private readonly Task _loop;
        private readonly HashSet<long> _deleted = new();
        private string _active = "";

        internal FakeBridge(string root)
        {
            _root = root;
            Directory.CreateDirectory(Path.Combine(root, "inbox", "done"));
            Directory.CreateDirectory(Path.Combine(root, "outbox"));
            _loop = Task.Run(LoopAsync);
        }

        internal List<object> CheckFindings { get; } = new();

        internal object? ApplyReply { get; set; }

        /// <summary>The default apply reply's "built" block (bridge 1.0.79, row 9674); null answers as bridge 1.0.78 and older did, or
        /// as 1.0.79 does after a place, resheet or remove.</summary>
        internal object? ApplyBuilt { get; set; }

        internal string[] NoTitleBlock { get; set; } = Array.Empty<string>();

        /// <summary>F04: fileinfo "hash": true is answered with a hash (bridge 1.0.87); false answers as an older bridge (no sha256).</summary>
        internal bool HashesFiles { get; set; } = true;

        /// <summary>F04: every path the bridge hashed, in order; and a step run between the hash and the after-read (a save meanwhile).</summary>
        internal List<string> Hashed { get; } = new();
        internal Action<string>? WhileHashing { get; set; }

        /// <summary>F04: a hash this bridge gives instead of the file's own (null = the file's): one only the bridge could give.</summary>
        internal Func<string, string?>? SaysHash { get; set; }

        /// <summary>The views a publish deleted come back, as in a fresh copy of the authoring file: for a second publish in one test.</summary>
        internal void ForgetDeletes() => _deleted.Clear();

        /// <summary>F01: the office rows prepare refuses (named as the connector names them), and what it leaves out when told to skip.</summary>
        internal string[] LayoutRefused { get; set; } = Array.Empty<string>();
        internal string[]? LeftOutWhenSkipping { get; set; }

        /// <summary>F06: each exportsheets request, as "&lt;sheet&gt; &lt;colors&gt; &lt;file&gt;"; what the reply names instead of the sheet asked for; a
        /// failing export.</summary>
        internal List<string> SheetsExported { get; } = new();
        internal string[]? SheetExportNames { get; set; }
        internal bool SheetExportFails { get; set; }

        /// <summary>22 Dec: the sheet numbers the built file answers query kind=sheets with (the built sheet, unless a test adds more).</summary>
        internal List<string> SheetsInFile { get; } = new() { Sheet };

        /// <summary>F33: the connector answers viewsignature with no signature (as before bridge 1.0.86).</summary>
        internal bool NoSignature { get; set; }

        /// <summary>F05: a view renamed in the authoring file (the query views answers this name).</summary>
        internal Dictionary<long, string> Renamed { get; } = new();

        /// <summary>F05: a view deleted from the authoring file before the publish.</summary>
        internal void DeleteFromAuthoring(long id) => _deleted.Add(id);

        /// <summary>What a sheetlayout read answers instead of the two default viewports.</summary>
        internal object[]? ReadViewports { get; set; }

        /// <summary>Open documents by path, with "modified" (null: the ping leaves it out).</summary>
        internal Dictionary<string, bool?> OpenDocs { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What each open document held when it was opened: opening an open one again changes nothing, as in Revit.</summary>
        internal Dictionary<string, string> LoadedAs { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What the document the temp was saved from held.</summary>
        internal string? BuiltFrom { get; private set; }

        internal Action? OnApply { get; set; }

        internal Action? OnRead { get; set; }

        /// <summary>A path whose opendoc opens the document and then fails (a lost reply).</summary>
        internal string? FailOpenOf { get; set; }

        /// <summary>exportviews writes a real one-page PDF per view (&lt;folder&gt;\&lt;key&gt;.pdf) and names it, so PDF capture completes.</summary>
        internal bool ExportPdfs { get; set; }

        private static object ExportRealPdfs(JsonObject r)
        {
            var folder = r["folder"]!.GetValue<string>();
            Directory.CreateDirectory(folder);
            return new
            {
                views = r["views"]!.AsArray().Select(v =>
                {
                    var key = v!["key"]!.GetValue<string>();
                    var pdf = Path.Combine(folder, key + ".pdf");
                    using (var doc = new PdfSharp.Pdf.PdfDocument())
                    {
                        var page = doc.AddPage();
                        page.Width = PdfSharp.Drawing.XUnit.FromPoint(200);
                        page.Height = PdfSharp.Drawing.XUnit.FromPoint(100);
                        using (var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
                            gfx.DrawRectangle(PdfSharp.Drawing.XBrushes.Black, 10, 10, 50, 20);
                        doc.Save(pdf);
                    }

                    return new { elementId = v["id"]!.GetValue<long>(), key, pdf, exists = true };
                }).ToArray(),
                failures = Array.Empty<object>(),
            };
        }

        internal JsonObject[] Requests()
        {
            lock (_requests) return _requests.ToArray();
        }

        internal string[] Verbs() => Requests().Select(r => r["verb"]!.GetValue<string>()).ToArray();

        internal JsonObject[] All(string verb) => Requests().Where(r => r["verb"]!.GetValue<string>() == verb).ToArray();

        internal JsonObject Single(string verb) => Assert.Single(All(verb));

        private async Task LoopAsync()
        {
            var inbox = Path.Combine(_root, "inbox");
            while (!_stop.IsCancellationRequested)
            {
                foreach (var file in Directory.GetFiles(inbox, "*.json").OrderBy(File.GetCreationTimeUtc))
                {
                    JsonObject request;
                    try { request = JsonNode.Parse(File.ReadAllText(file))!.AsObject(); }
                    catch (IOException) { continue; }
                    File.Move(file, Path.Combine(inbox, "done", Path.GetFileName(file)), overwrite: true);
                    lock (_requests) _requests.Add(request);
                    object? result;
                    string? error = null;
                    try { result = Answer(request); }
                    catch (Exception ex) { result = null; error = ex.Message; }
                    var id = request["id"]!.GetValue<string>();
                    var reply = new JsonObject
                    {
                        ["id"] = id, ["verb"] = request["verb"]!.GetValue<string>(), ["ok"] = error is null,
                        ["result"] = JsonSerializer.SerializeToNode(result), ["error"] = error, ["activeDoc"] = _active,
                    };
                    var staged = Path.Combine(_root, "outbox", id + ".tmp");
                    File.WriteAllText(staged, reply.ToJsonString());
                    File.Move(staged, Path.Combine(_root, "outbox", id + ".json"));
                }

                try { await Task.Delay(10, _stop.Token); } catch (TaskCanceledException) { }
            }
        }

        private object? Answer(JsonObject r)
        {
            string S(string key) => r[key]?.GetValue<string>() ?? "";
            switch (S("verb"))
            {
                case "ping":
                    // BridgeExec.Ping: title, path, workshared, modified per open document. A null "modified" is left OUT.
                    return new
                    {
                        bridge = "1.0.75", revit = "2024", activeDoc = _active,
                        openDocs = OpenDocs.Select(d => d.Value is { } modified
                            ? (object)new { title = Path.GetFileNameWithoutExtension(d.Key), path = d.Key, workshared = false, modified }
                            : new { title = Path.GetFileNameWithoutExtension(d.Key), path = d.Key, workshared = false }).ToArray(),
                    };
                case "query" when S("kind") == "fileinfo":
                {
                    // Bridge 1.0.87 (F04): "hash": true hashes the file HERE, on the bridge machine (FileStamp.Read): sha256 lower-case hex,
                    // length and last write read before the hash, stable when neither moved. HashesFiles false answers as a bridge before 1.0.87.
                    var path = S("path");
                    if (r["hash"]?.GetValue<bool>() != true || !HashesFiles) return new { path, exists = File.Exists(path), format = "2024" };
                    if (!File.Exists(path)) return new { path, exists = false };
                    lock (_requests) Hashed.Add(path);
                    var info = new FileInfo(path);
                    var (length, written) = (info.Length, info.LastWriteTimeUtc);
                    var sha = SaysHash?.Invoke(path) ?? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
                    WhileHashing?.Invoke(path);
                    var after = new FileInfo(path);
                    return new
                    {
                        path, exists = true, format = "2024", sha256 = sha, length,
                        lastWriteUtc = written.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
                        stable = after.Exists && after.Length == length && after.LastWriteTimeUtc == written, hashMs = 1,
                    };
                }
                case "query" when S("kind") == "viewsignature":
                    // Bridge 1.0.86: the view's content signature, 64 lower-case hex; null answers as a connector before 1.0.86 (no signature).
                    var signed = r["viewId"]!.GetValue<long>();
                    return NoSignature ? (object)new { view = "x", id = signed } : new { view = "x", id = signed, signature = new string((char)('a' + signed % 6), 64) };
                case "query" when S("kind") == "sheets":
                    // As BridgeExec.QuerySheets answers: "count" and each sheet's id, number, name and placed views.
                    return new { count = SheetsInFile.Count, sheets = SheetsInFile.Select((n, i) => new { id = 5000L + i, number = n, name = "TYPICAL DETAILS", views = Array.Empty<object>() }).ToArray() };
                case "query" when S("kind") == "views":
                    return new
                    {
                        views = new[] { new { id = 101L, name = "A" }, new { id = 102L, name = "B" }, new { id = 103L, name = "C" }, new { id = 200L, name = "Schedule" } }
                            .Where(v => !_deleted.Contains(v.id))
                            .Select(v => new { v.id, name = Renamed.GetValueOrDefault(v.id, v.name), type = v.id == 200L ? "Schedule" : "DraftingView" }).ToArray(),
                    };
                case "getparams": return new { elements = r["ids"]!.AsArray().Select(x => new { id = x!.GetValue<long>() }).ToArray() };
                case "opendoc":
                    _active = Path.GetFileNameWithoutExtension(S("path"));
                    if (!OpenDocs.ContainsKey(S("path")))
                    {
                        OpenDocs[S("path")] = false;
                        LoadedAs[S("path")] = File.ReadAllText(S("path"));
                    }

                    if (FailOpenOf is { } failing && string.Equals(S("path"), failing, StringComparison.OrdinalIgnoreCase))
                        throw new TimeoutException("Revit opened the document but the reply was lost."); // opened, then failed
                    return new { title = _active };
                case "closedoc":
                    var closing = OpenDocs.Keys.FirstOrDefault(k => Path.GetFileNameWithoutExtension(k) == S("doc"))
                        ?? throw new InvalidOperationException($"No open document title contains '{S("doc")}'.");
                    OpenDocs.Remove(closing);
                    return new { closed = S("doc") };
                case "preparestandarddetailspublish":
                    // Bridge 1.0.86 (F01): refused office rows refuse the layout, named, unless the request says "layoutSkipRefused": true.
                    var skip = r["layoutSkipRefused"]?.GetValue<bool>() == true;
                    if (LayoutRefused.Length > 0 && !skip)
                        throw new InvalidOperationException($"The office layout cannot be built ({LayoutRefused.Length} placement(s) refused): " + string.Join("; ", LayoutRefused));
                    var leftOut = skip ? LeftOutWhenSkipping ?? LayoutRefused : Array.Empty<string>();
                    return new { permit = "permit-1", approved = new[] { "KOR-D-00001", "KOR-D-00002" }, remove = new[] { 103L }, layoutSheets = 1, layoutPlacements = 2,
                        layoutRefused = leftOut, layoutRefusedCount = leftOut.Length };
                case "savedoc":
                    if (!string.Equals(S("path"), S("docPath"), StringComparison.OrdinalIgnoreCase))
                    {
                        BuiltFrom = LoadedAs.GetValueOrDefault(S("docPath"));
                        File.WriteAllText(S("path"), "built master"); // save-as: Revit renames the open document to the new file
                        _active = Path.GetFileNameWithoutExtension(S("path"));
                        OpenDocs[S("path")] = false;
                    }
                    else
                    {
                        // A second save of a saved file: Revit keeps the previous version as <name>.0001.rvt beside it.
                        File.WriteAllText(Path.Combine(Path.GetDirectoryName(S("path"))!, Path.GetFileNameWithoutExtension(S("path")) + ".0001.rvt"), "revit backup");
                    }

                    return new { saved = S("path") };
                case "delete":
                    foreach (var id in r["ids"]!.AsArray()) _deleted.Add(id!.GetValue<long>());
                    return new { deleted = r["ids"]!.AsArray().Count };
                case "sheetlayout" when S("mode") == "check":
                    return new { mode = "check", placements = r["sheets"]!.AsArray().Sum(s => s!["placements"]!.AsArray().Count), canApply = true, applied = false,
                        findings = CheckFindings, moves = Array.Empty<object>() };
                case "sheetlayout" when S("mode") == "apply":
                    OnApply?.Invoke();
                    return ApplyReply ?? new
                    {
                        mode = "apply", applied = true, canApply = true, placements = 2,
                        // Bridge 1.0.79 sends "built" only when every change is a move or a title: with one, the place is left out.
                        findings = new object[]
                        {
                            new { kind = "moved", sheet = Sheet, viewId = 101, viewportId = 9001, detail = "top-left at (11, 20) mm, stored (10, 20)" },
                            new { kind = "unplaced", sheet = Sheet, viewId = 102, viewportId = 0, detail = "the view is not on this sheet; apply places it" },
                        }.Take(ApplyBuilt is null ? 2 : 1).ToArray(),
                        moves = new object[]
                        {
                            new { action = "move", sheet = Sheet, viewId = 101, viewportId = 9001, center_mm = new[] { 1.0, 2.0 } },
                            new { action = "place", sheet = Sheet, viewId = 102, viewportId = 0, center_mm = new[] { 3.0, 4.0 } },
                        }.Take(ApplyBuilt is null ? 2 : 1).ToArray(),
                        built = ApplyBuilt,
                    };
                case "sheetlayout" when S("mode") == "read":
                    OnRead?.Invoke();
                    return new
                    {
                        mode = "read", count = 2, noTitleBlock = NoTitleBlock,
                        viewports = ReadViewports ?? new object[]
                        {
                            new { sheet = Sheet, viewportId = 9001, viewId = 101, left_mm = 10.0, top_mm = 20.0, width_mm = 100.0, height_mm = 80.0, label_offset_mm = new[] { 1.0, -2.0 }, label_line_mm = 50.0 },
                            new { sheet = Sheet, viewportId = 9003, viewId = 102, left_mm = 120.0, top_mm = 20.0, width_mm = 90.0, height_mm = 60.0, label_offset_mm = (double[]?)null, label_line_mm = (double?)null },
                        },
                    };
                case "exportsheets":
                {
                    // As BridgeExec.ExportSheets answers: one combined PDF, "exists", and each sheet as "<number> - <name>".
                    if (SheetExportFails) throw new InvalidOperationException("Sheet PDF export failed in this test.");
                    var folder = r["folder"]!.GetValue<string>();
                    Directory.CreateDirectory(folder);
                    var pdf = Path.Combine(folder, r["filename"]!.GetValue<string>() + ".pdf");
                    using (var doc = new PdfSharp.Pdf.PdfDocument())
                    {
                        var page = doc.AddPage();
                        using (var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
                            gfx.DrawRectangle(PdfSharp.Drawing.XBrushes.Black, 10, 10, 50, 20);
                        doc.Save(pdf);
                    }

                    var asked = r["sheets"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray();
                    lock (SheetsExported) SheetsExported.Add($"{asked.Single()} {r["colors"]!.GetValue<string>()} {Path.GetFileName(r["docPath"]!.GetValue<string>())}");
                    return new { pdf, exists = true, colors = r["colors"]!.GetValue<string>(), sheets = SheetExportNames ?? asked.Select(n => $"{n} - TYPICAL DETAILS").ToArray() };
                }
                case "exportviews" when ExportPdfs:
                    return ExportRealPdfs(r);
                case "exportviews":
                    return new { views = Array.Empty<object>(), failures = r["views"]!.AsArray().Select(v => new { elementId = v!["id"]!.GetValue<long>(), key = v["key"]!.GetValue<string>(), reason = "not exported in this test" }).ToArray() };
                default: throw new InvalidOperationException($"The fake bridge does not answer '{S("verb")}'.");
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            await _loop;
            _stop.Dispose();
        }
    }
}

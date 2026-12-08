#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// ("sheets") and to detail.RecordOfficeBuild (@Placements, the nine OPENJSON names).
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

    public MasterPublisherSheetBuildTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "MASTER"));
        _master = Path.Combine(_folder, "MASTER", "KOR-Standard-Details-R24.rvt");
        _authoring = Path.Combine(_folder, "AUTHORING", "KOR-Standard-Details-Authoring-R24.rvt");
        File.WriteAllText(_master, "last good master");
        _bridge = new FakeBridge(Path.Combine(_folder, "bridge"));
        _recorder.Master = _master;
    }

    private Task<MasterPublishResult> PublishAsync()
        => new MasterPublisher(new DrafterBridgeClient(Path.Combine(_folder, "bridge")), _catalogue,
                new StandardDetailsMasterPublishOptions(_authoring, _master, Path.Combine(_folder, "bridge")), _recorder, null)
            .PublishAsync(TimeSpan.FromSeconds(15), "row-9670-test", allowPdfCaptureFailures: true);

    [Fact]
    public async Task A_drift_finding_stops_the_publish_before_it_is_prepared_and_closes_the_master()
    {
        _bridge.CheckFindings.Add(new { kind = "moved", sheet = Sheet, viewId = 101, viewportId = 9001, detail = "top-left at (12, 20) mm, stored (10, 20)" });
        _bridge.CheckFindings.Add(new { kind = "unlisted", sheet = "D1.02", viewId = 102, viewportId = 9002, detail = "a catalogue viewport on a sheet that has no layout entry" });

        var drift = await Assert.ThrowsAsync<MasterPublishDriftException>(PublishAsync);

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

    [Fact]
    public async Task No_recorded_build_stops_the_publish_and_the_check_is_never_skipped()
    {
        _catalogue.LastBuild = null;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(PublishAsync);

        Assert.Contains("No build of KOR-Standard-Details-R24.rvt is recorded", error.Message);
        var verbs = _bridge.Verbs();
        Assert.DoesNotContain("sheetlayout", verbs);
        Assert.DoesNotContain("preparestandarddetailspublish", verbs);
        Assert.Equal(1, verbs.Count(v => v == "opendoc")); // AUTHORING only; the MASTER was not opened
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
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_master)!, "*.publishing.*.rvt")); // the temp file was cleaned up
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
        Assert.Contains("MASTER checked against build 1 (baseline): no differences.", summary);
        Assert.Contains("Changes to the sheets: move 1, place 1.", summary);
        Assert.Contains("Recorded as build 77.", summary);
        Assert.DoesNotContain("NOT RECORDED", summary);
        Assert.Equal("built master", File.ReadAllText(_master));
    }

    [Fact]
    public async Task A_refused_record_is_reported_loudly_and_the_replaced_master_stays()
    {
        _recorder.Reply = new OfficeBuildRecordResult(false, "RecordOfficeBuild: a view is listed twice on one sheet.", null);

        var result = await PublishAsync();

        Assert.Equal("built master", File.ReadAllText(_master));
        Assert.Contains("NOT recorded", result.BuildRecordFailure);
        Assert.Contains("a view is listed twice on one sheet", result.BuildRecordFailure);
        Assert.Contains("compare the MASTER with build 1", result.BuildRecordFailure);
        var summary = StandardDetailsWindow.BuildMasterPublishSummary(result);
        Assert.StartsWith("MASTER publish completed." + Environment.NewLine + Environment.NewLine + "WARNING - THE BUILD WAS NOT RECORDED:", summary);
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

        // The first sheetlayout request on a freshly opened MASTER took 243,358 ms on KOR-302N (7 Dec): never a short default.
        Assert.True(MasterPublisher.MinimumSheetLayoutTimeout >= TimeSpan.FromMinutes(10));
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

    public async ValueTask DisposeAsync()
    {
        await _bridge.DisposeAsync();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
    }

    private sealed class FakeRecorder : IMasterPublishRecorder
    {
        internal string Master { get; set; } = "";
        internal List<string> Events { get; } = new();
        internal OfficeBuildRecordResult Reply { get; set; } = new(true, "Recorded build 77 (2 placements).", 77);
        internal string? MasterAtRecord { get; private set; }
        internal string? Kind { get; private set; }
        internal string? Document { get; private set; }
        internal IReadOnlyList<OfficeBuildPlacement>? Placements { get; private set; }

        public Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings, string source, string changedBy, string basis,
            Func<string?> replaceMaster, Action<string?> restoreMaster, SqlConnection? connection = null, SqlTransaction? transaction = null)
        {
            Events.Add("replace");
            return Task.FromResult(replaceMaster());
        }

        public Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
            string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null)
        {
            Events.Add("record");
            MasterAtRecord = File.ReadAllText(Master);
            (Kind, Document, Placements) = (kind, document, placements);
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
                case "ping": return new { bridge = "1.0.74", revit = "2024", openDocs = Array.Empty<object>() };
                case "query" when S("kind") == "fileinfo": return new { format = "2024" };
                case "query" when S("kind") == "views":
                    return new
                    {
                        views = new[] { new { id = 101L, name = "A" }, new { id = 102L, name = "B" }, new { id = 103L, name = "C" }, new { id = 200L, name = "Schedule" } }
                            .Where(v => !_deleted.Contains(v.id)).ToArray(),
                    };
                case "getparams": return new { elements = r["ids"]!.AsArray().Select(x => new { id = x!.GetValue<long>() }).ToArray() };
                case "opendoc":
                    _active = Path.GetFileNameWithoutExtension(S("path"));
                    return new { title = _active };
                case "closedoc": return new { closed = S("doc") };
                case "preparestandarddetailspublish":
                    return new { permit = "permit-1", approved = new[] { "KOR-D-00001", "KOR-D-00002" }, remove = new[] { 103L }, layoutSheets = 1, layoutPlacements = 2 };
                case "savedoc":
                    if (!string.Equals(S("path"), S("docPath"), StringComparison.OrdinalIgnoreCase))
                    {
                        File.WriteAllText(S("path"), "built master"); // save-as: Revit renames the open document to the new file
                        _active = Path.GetFileNameWithoutExtension(S("path"));
                    }

                    return new { saved = S("path") };
                case "delete":
                    foreach (var id in r["ids"]!.AsArray()) _deleted.Add(id!.GetValue<long>());
                    return new { deleted = r["ids"]!.AsArray().Count };
                case "sheetlayout" when S("mode") == "check":
                    return new { mode = "check", canApply = true, applied = false, findings = CheckFindings, moves = Array.Empty<object>() };
                case "sheetlayout" when S("mode") == "apply":
                    return ApplyReply ?? new
                    {
                        mode = "apply", applied = true, canApply = true, placements = 2,
                        findings = new object[]
                        {
                            new { kind = "moved", sheet = Sheet, viewId = 101, viewportId = 9001, detail = "top-left at (11, 20) mm, stored (10, 20)" },
                            new { kind = "unplaced", sheet = Sheet, viewId = 102, viewportId = 0, detail = "the view is not on this sheet; apply places it" },
                        },
                        moves = new object[]
                        {
                            new { action = "move", sheet = Sheet, viewId = 101, viewportId = 9001, center_mm = new[] { 1.0, 2.0 } },
                            new { action = "place", sheet = Sheet, viewId = 102, viewportId = 0, center_mm = new[] { 3.0, 4.0 } },
                        },
                    };
                case "sheetlayout" when S("mode") == "read":
                    return new
                    {
                        mode = "read", count = 2, noTitleBlock = Array.Empty<string>(),
                        viewports = new object[]
                        {
                            new { sheet = Sheet, viewportId = 9001, viewId = 101, left_mm = 10.0, top_mm = 20.0, width_mm = 100.0, height_mm = 80.0, label_offset_mm = new[] { 1.0, -2.0 }, label_line_mm = 50.0 },
                            new { sheet = Sheet, viewportId = 9003, viewId = 102, left_mm = 120.0, top_mm = 20.0, width_mm = 90.0, height_mm = 60.0, label_offset_mm = (double[]?)null, label_line_mm = (double?)null },
                        },
                    };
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

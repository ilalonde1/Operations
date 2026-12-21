#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// THE PROOF of Publish to Master's drift check and sheet build in Revit (board row 9670, Ian's overnight go #151104): the REAL
/// MasterPublisher.PublishAsync against the REAL bridge (1.0.75) on KOR-302N, on hash-checked COPIES of AUTHORING and MASTER
/// in \\KOR-302N\C$\KOR.Drafter\tasks\sd-layout\proof, never the office files. Skipped unless KOR_SD_PROOF_302N=1.
///
/// It changes three things and puts each back in a finally: the connector's policy file (pointed at the proof copies; restored
/// and read back byte-equal), ONE office placement (shifted 20 mm right through detail.SaveProjectSheet, the composer's own
/// call; restored from the payload saved before the shift and proven equal to the last recorded build, every field, 602 of 602),
/// and the proof MASTER (replaced by runs 1 and 2 - it is a copy). Nothing is recorded in the database: the recorder captures.
///
/// COVERS: run 1 (nothing changed) - drift 0, layout 602, apply 0 moves, MASTER replaced, read 602 equal to the last build
/// within 0.01 mm; run 2 (one placement shifted in the db) - drift 0, apply exactly 1 move of that view, the read shows it at
/// the new LeftMm within 0.5 mm and the other 601 unchanged; run 3 (MASTER now differs from the last build) - exactly 1 drift
/// finding, kind moved, that view, and the publish stops before prepare (no NEW temp file - the set beside the MASTER before
/// run 3 equals the set after - and the MASTER hash unchanged).
/// DOES NOT COVER: the office MASTER on fs01, the RecordOfficeBuild write (the live rolled-back test covers it), the WPF
/// window, PDF content (captured and discarded), a MASTER that is workshared or already open.
/// A same-class fault it would NOT catch: a shift that Revit snaps back by less than the 0.5 mm tolerance on every build - both
/// the apply's own read-back and this proof's read accept it, so drift could accumulate below the tolerance.
/// </summary>
public sealed class StandardDetailsPublishProof302NTests
{
    private const string Root = @"\\KOR-302N\C$\KOR.Drafter";
    // The connector's root holds the policy file; the request queue is its "bridge" folder (root\bridge\inbox), and that
    // folder is what Operations calls BridgeRoot. App.config's BridgeRoot (8 Dec) is the same folder through its share,
    // \\KOR-302N\KorStandardDetails; this proof reaches it, and the policy file above it, through C$ instead.
    private static readonly string ConnectorRoot = Path.Combine(Root, "standard-details-r24");
    private static readonly string BridgeRoot = Path.Combine(ConnectorRoot, "bridge");
    private static readonly string Policy = Path.Combine(ConnectorRoot, "standard-details-publish.json");
    private static readonly string PolicyBackup = Policy + ".real-before-proof";
    private static readonly string ProofDir = Path.Combine(Root, "tasks", "sd-layout", "proof");
    private static readonly string ProofAuthoring = Path.Combine(ProofDir, "AUTHORING", "KOR-Standard-Details-Authoring-R24.rvt");
    /// <summary>The 302N proof MASTER; the CAD export proof uses this same path (review 5608: one constant, not two that can drift).</summary>
    internal static readonly string ProofMaster = Path.Combine(ProofDir, "MASTER", "KOR-Standard-Details-R24.rvt");
    private const double ShiftMm = 20;

    private readonly List<string> _report = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private void Note(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss} +{_clock.Elapsed:hh\\:mm\\:ss} {line}";
        _report.Add(text);
        var dir = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "sd-proof-302n.txt"), text + Environment.NewLine);
    }

    [ProofFact]
    public async Task Publish_builds_the_sheets_and_the_drift_check_stops_an_unrecorded_move_on_302N()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        var lastBuild = await reader.LoadLastOfficeBuildAsync(Path.GetFileName(ProofMaster))
            ?? throw new InvalidOperationException("No last build recorded for the master's file name.");
        Note($"START last build {lastBuild.Id} ({lastBuild.Kind}) {lastBuild.Placements.Count} placements");
        var office = await LoadOfficeAsync();
        Note($"office layout {office.Count} placements on {office.Select(o => o.SheetId).Distinct().Count()} sheets");
        Assert.Equal(0, CompareOfficeWithBuild(office, lastBuild, out var before));
        Note($"before: office equals last build, {before} of {lastBuild.Placements.Count}");

        // Step 0: point the connector at the proof copies, keeping the real policy byte-for-byte.
        var realPolicy = File.ReadAllBytes(Policy);
        if (File.Exists(PolicyBackup) && !File.ReadAllBytes(PolicyBackup).SequenceEqual(realPolicy))
            throw new InvalidOperationException("A different policy backup already exists; refusing to overwrite it.");
        File.WriteAllBytes(PolicyBackup, realPolicy);
        OfficeRow? shifted = null;
        IReadOnlyList<OfficeRow>? savedSheet = null;
        SheetToken? token = null; // N25: the version the next save of that sheet names (db 208), as the app sends it
        try
        {
            File.WriteAllText(Policy, JsonSerializer.Serialize(new { masterPath = ProofMaster, authoringPath = ProofAuthoring },
                new JsonSerializerOptions { WriteIndented = true }));
            Note("step 0: policy points at the proof copies");

            // Run 1: nothing changed.
            var run1 = await PublishAsync("run 1");
            Assert.True(run1.Error is null, run1.Error?.ToString());
            var r1 = run1.Result!;
            Assert.Equal(lastBuild.Placements.Count, r1.SheetBuild!.LayoutPlacements);
            Assert.Empty(r1.SheetBuild.Moves);
            Assert.Equal(lastBuild.Placements.Count, run1.Captured!.Count);
            var equal1 = CountEqual(run1.Captured, lastBuild.Placements, 0.01, out var diffs1, out var exact1, out var max1);
            Note($"run 1: drift 0; layout {r1.SheetBuild.LayoutPlacements} on {r1.SheetBuild.LayoutSheets} sheets; apply moves {r1.SheetBuild.Moves.Count}; "
                 + $"findings {r1.SheetBuild.Findings.Count} ({Kinds(r1.SheetBuild.Findings)}); read {r1.SheetBuild.BuiltPlacements}; "
                 + $"captured equal to build {lastBuild.Id} within 0.01: {equal1} of {lastBuild.Placements.Count} "
                 + $"(identical on every field: {exact1}; largest field difference {max1:0.######} mm); backup {r1.BackupPath}");
            foreach (var d in diffs1.Take(10)) Note("  run 1 diff: " + d);
            Assert.Equal(lastBuild.Placements.Count, equal1);

            // Step 2: shift one office placement 20 mm right through the governed procedure.
            shifted = PickShiftable(office);
            savedSheet = office.Where(o => o.SheetId == shifted.SheetId).OrderBy(o => o.Order).ToList();
            token = new SheetToken(shifted.SheetRowVersion);
            var payloadFile = Path.Combine(ProofDir, $"office-sheet-{shifted.SheetNumber}-before-shift-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(payloadFile, ProjectSetPayload.BuildPlacementsJson(savedSheet.Select(o => o.Payload())));
            Note($"step 2: shifting {shifted.SheetNumber} {shifted.DetailNumber} view {shifted.ViewId} LeftMm {shifted.LeftMm} -> {shifted.LeftMm + (decimal)ShiftMm} "
                 + $"(sheet {shifted.SheetWidthMm} x {shifted.SheetHeightMm}, {savedSheet.Count} placements); payload saved to {payloadFile}");
            var save = await SaveSheetAsync(promoter, shifted, token!, savedSheet.Select(o => o.ViewId == shifted.ViewId && o.Order == shifted.Order
                ? o.Payload() with { LeftMm = o.LeftMm + (decimal)ShiftMm } : o.Payload()));
            Assert.True(save.Ok, save.Message);
            Note("step 2: " + save.Message);

            var run2 = await PublishAsync("run 2");
            Assert.True(run2.Error is null, run2.Error?.ToString());
            var r2 = run2.Result!;
            var move = Assert.Single(r2.SheetBuild!.Moves);
            Note($"run 2: drift 0; apply moves {r2.SheetBuild.Moves.Count} ({move.Describe()}, view {move.ViewId}); findings {Kinds(r2.SheetBuild.Findings)}; read {r2.SheetBuild.BuiltPlacements}");
            Assert.Equal(shifted.ViewId, move.ViewId);
            Assert.Equal("move", move.Action);
            var moved = Assert.Single(run2.Captured!, p => p.ViewId == shifted.ViewId && p.Sheet == shifted.SheetNumber);
            Note($"run 2: view {shifted.ViewId} read at LeftMm {moved.LeftMm:0.###} (wanted {shifted.LeftMm + (decimal)ShiftMm})");
            Assert.InRange(moved.LeftMm, (double)shifted.LeftMm + ShiftMm - 0.5, (double)shifted.LeftMm + ShiftMm + 0.5);
            var others = run2.Captured!.Where(p => !(p.ViewId == shifted.ViewId && p.Sheet == shifted.SheetNumber)).ToList();
            var equal2 = CountEqual(others, run1.Captured!.Where(p => !(p.ViewId == shifted.ViewId && p.Sheet == shifted.SheetNumber)).ToList(), 0.01,
                out var diffs2, out var exact2, out var max2);
            Note($"run 2: the other placements unchanged from run 1 within 0.01: {equal2} of {others.Count} (identical: {exact2}; largest difference {max2:0.######} mm)");
            foreach (var d in diffs2.Take(10)) Note("  run 2 diff: " + d);
            Assert.Equal(lastBuild.Placements.Count - 1, equal2);

            // Run 3: the proof MASTER holds the move; the last build does not.
            var hash2 = Sha256(ProofMaster);
            // Since 9d79a0f6 each published run deletes Revit's backup of its own temp (<temp>.0001.rvt): after runs 1 and 2 none
            // is left beside the MASTER (attempt 3, before that fix, left 3 after 3 runs).
            var temps2 = Directory.GetFiles(Path.GetDirectoryName(ProofMaster)!, "*.publishing.*.rvt").Select(Path.GetFileName).OrderBy(x => x).ToArray();
            Note($"after run 2: *.publishing.*.rvt beside the proof MASTER: {temps2.Length} {string.Join(", ", temps2)}");
            Assert.Empty(temps2);
            var lockPath = ProofMaster + ".publish.lock";
            var lock2 = File.ReadAllBytes(lockPath);
            Note($"before run 3: lock {lock2.Length} bytes: {Encoding.UTF8.GetString(lock2)}");
            var run3 = await PublishAsync("run 3");
            var lock3 = File.ReadAllBytes(lockPath);
            Note($"after run 3: lock byte-equal to before run 3: {lock3.SequenceEqual(lock2)} ({lock3.Length} bytes: {Encoding.UTF8.GetString(lock3)})");
            Assert.Equal(lock2, lock3);
            var drift = Assert.IsType<MasterPublishDriftException>(run3.Error);
            Note($"run 3: stopped by the drift check, {drift.Findings.Count} finding(s): {string.Join(" | ", drift.Findings.Select(f => f.Describe()))}");
            var finding = Assert.Single(drift.Findings);
            Assert.Equal("moved", finding.Kind);
            Assert.Equal(shifted.ViewId, finding.ViewId);
            var hash3 = Sha256(ProofMaster);
            var temps3 = Directory.GetFiles(Path.GetDirectoryName(ProofMaster)!, "*.publishing.*.rvt").Select(Path.GetFileName).OrderBy(x => x).ToArray();
            Note($"run 3: proof MASTER sha256 {hash3[..12]} (after run 2 {hash2[..12]}); temp files beside it {temps3.Length} (after run 2 {temps2.Length}), "
                 + $"new: {temps3.Except(temps2).Count()}");
            Assert.Equal(hash2, hash3);
            Assert.Equal(temps2, temps3);
            Assert.True(run3.Requests.All(v => v != "preparestandarddetailspublish"));
        }
        finally
        {
            // Step 4: the office sheet back from the saved payload, then proven equal to the last build.
            if (shifted is not null && savedSheet is not null)
            {
                var restore = await SaveSheetAsync(promoter, shifted, token!, savedSheet.Select(o => o.Payload()));
                Note($"step 4: restore {shifted.SheetNumber}: {restore.Ok} {restore.Message}");
            }

            var after = await LoadOfficeAsync();
            var mismatches = CompareOfficeWithBuild(after, lastBuild, out var equalAfter);
            var sameAsBefore = after.Count == office.Count && after.Zip(office).All(x => x.First.SameValues(x.Second));
            Note($"step 4: office equals last build {equalAfter} of {lastBuild.Placements.Count} ({mismatches} mismatches); "
                 + $"office equals its pre-proof snapshot in every payload field: {sameAsBefore} ({after.Count} of {office.Count} rows)");

            // Step 5: the real policy back, read back byte-equal.
            File.WriteAllBytes(Policy, realPolicy);
            var restored = File.ReadAllBytes(Policy).SequenceEqual(realPolicy);
            Note($"step 5: policy restored byte-equal: {restored} ({realPolicy.Length} bytes)");
            if (restored)
            {
                // The backup has served: the live policy is the real one again. Kept only when the restore is not confirmed.
                File.Delete(PolicyBackup);
                Note($"step 5: policy backup deleted: {!File.Exists(PolicyBackup)}");
            }

            var ping = await new DrafterBridgeClient(BridgeRoot).SendAsync(new { verb = "ping" }, TimeSpan.FromMinutes(2));
            Note($"step 5: open documents after: {(ping.Result.TryGetProperty("openDocs", out var docs) ? docs.GetRawText() : "?")}");
            Assert.True(restored, "The policy file was not restored byte-equal.");
            Assert.Equal(0, mismatches);
            Assert.True(sameAsBefore, "The office layout differs from its pre-proof snapshot.");
        }
    }

    /// <summary>
    /// THE PROOF of Save layout (board row 9671) in Revit, on the same proof copies and under the same skip (KOR_SD_PROOF_302N=1).
    /// It makes a "move by the gatekeeper" the only permitted way a model is written: one office placement is shifted 20 mm in the
    /// db and the proof copies are published (the publish permit's apply moves that viewport on the proof MASTER - the rebuild from
    /// the db placing it there), then the office placement is put back. Now the proof MASTER holds a move the db does not: exactly
    /// what the gatekeeper leaves. Save layout then runs for real (REAL MasterPublisher.SaveLayoutAsync, REAL read repository and
    /// promoter, REAL procedures) inside ONE transaction that is ALWAYS rolled back - the office sets and detail.OfficeBuild end as
    /// they began, proven 602 of 602 against the last build.
    ///
    /// COVERS: Save layout reads 602, plans exactly 1 changed placement on exactly 1 sheet - that view - at the moved LeftMm within
    /// 1 mm (inside the transaction the save-layout build reads it back from vw_LastOfficeBuild - Revit's read value; the office row itself is not readable by the promoter login, so its write is proven by SaveProjectSheet's confirmation row and the asserted plan payload); the
    /// MASTER is closed again; and the drift check of that MASTER against what Save layout recorded reads 0 findings.
    /// DOES NOT COVER: the office MASTER on fs01, the WPF menu item (unit-tested: hidden without the publisher role), a move of a
    /// title only (the read states titles; the pure tests cover them), a committed save.
    /// A same-class fault it would NOT catch: a read that drifts by under 1 mm on every save would pass each save and accumulate.
    /// </summary>
    [ProofFact]
    public async Task Save_layout_brings_a_move_made_on_the_master_back_into_the_office_sets_on_302N()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        var document = Path.GetFileName(ProofMaster);
        var lastBuild = await reader.LoadLastOfficeBuildAsync(document)
            ?? throw new InvalidOperationException("No last build recorded for the master's file name.");
        var office = await LoadOfficeAsync();
        Note($"SAVE LAYOUT START last build {lastBuild.Id} ({lastBuild.Kind}) {lastBuild.Placements.Count}; office {office.Count}; "
             + $"proof MASTER sha256 {Sha256(ProofMaster)[..12]}");
        Assert.Equal(0, CompareOfficeWithBuild(office, lastBuild, out _));

        var realPolicy = File.ReadAllBytes(Policy);
        if (File.Exists(PolicyBackup) && !File.ReadAllBytes(PolicyBackup).SequenceEqual(realPolicy))
            throw new InvalidOperationException("A different policy backup already exists; refusing to overwrite it.");
        File.WriteAllBytes(PolicyBackup, realPolicy);
        OfficeRow? shifted = null;
        IReadOnlyList<OfficeRow>? savedSheet = null;
        SheetToken? token = null; // N25: the version the next save of that sheet names (db 208), as the app sends it
        var restored = false;
        try
        {
            File.WriteAllText(Policy, JsonSerializer.Serialize(new { masterPath = ProofMaster, authoringPath = ProofAuthoring },
                new JsonSerializerOptions { WriteIndented = true }));

            // Step 1: the move, made the only way a model may be written - shift in the db, publish the proof copies.
            // KOR_SD_PROOF_MOVE_HELD=1: a previous run's steps 1-2 already left the proof MASTER holding this +20 mm move (8 Dec
            // 11:32, view 15036670) and the office restored; PickShiftable is deterministic on an unchanged office, so the same
            // placement is named and steps 1-2 are not repeated (a publish is ~23 min).
            shifted = PickShiftable(office);
            savedSheet = office.Where(o => o.SheetId == shifted.SheetId).OrderBy(o => o.Order).ToList();
            token = new SheetToken(shifted.SheetRowVersion);
            if (Environment.GetEnvironmentVariable("KOR_SD_PROOF_MOVE_HELD") == "1")
            {
                // A NECESSARY condition only, not proof the move is held (review 4915): the office already equals the last build
                // (asserted at START above), and a proof MASTER byte-identical to the real one cannot hold the move, so the skip is
                // refused then. A different hash does not show the +20 mm move is there (a re-saved copy without it, or a real
                // MASTER changed since the copy, would pass); step 3's Changed == 1 assert is what fails in that case.
                // Nothing was shifted on this path, so the finally must not write the office sheet back - set before the check,
                // so a refusal (or a hash read that throws) makes no needless database write.
                restored = true;
                var realMaster = @"\\Kor-fs01\Drafting\KOR-Standards\template\MASTER\KOR-Standard-Details-R24.rvt";
                Assert.NotEqual(Sha256(realMaster), Sha256(ProofMaster));
                Note($"save-layout steps 1-2 skipped: the proof MASTER already holds {shifted.SheetNumber} {shifted.DetailNumber} view {shifted.ViewId} at +{ShiftMm} mm; "
                     + $"proof MASTER sha256 {Sha256(ProofMaster)[..12]}");
            }
            else
            {
            File.WriteAllText(Path.Combine(ProofDir, $"office-sheet-{shifted.SheetNumber}-before-save-layout-proof-{DateTime.Now:yyyyMMdd-HHmmss}.json"),
                ProjectSetPayload.BuildPlacementsJson(savedSheet.Select(o => o.Payload())));
            var shift = await SaveSheetAsync(promoter, shifted, token!, savedSheet.Select(o => o.ViewId == shifted.ViewId && o.Order == shifted.Order
                ? o.Payload() with { LeftMm = o.LeftMm + (decimal)ShiftMm } : o.Payload()));
            Assert.True(shift.Ok, shift.Message);
            Note($"save-layout step 1: shifted {shifted.SheetNumber} {shifted.DetailNumber} view {shifted.ViewId} LeftMm {shifted.LeftMm} -> {shifted.LeftMm + (decimal)ShiftMm}");
            var run = await PublishAsync("save-layout step 1 publish");
            Assert.True(run.Error is null, run.Error?.ToString());
            var placed = Assert.Single(run.Captured!, p => p.ViewId == shifted.ViewId && p.Sheet == shifted.SheetNumber);
            Note($"save-layout step 1: the rebuild placed view {shifted.ViewId} at LeftMm {placed.LeftMm:0.###}; moves {run.Result!.SheetBuild!.Moves.Count}");
            Assert.Single(run.Result.SheetBuild.Moves);

            // Step 2: the db back as it was; the proof MASTER keeps the move (what a gatekeeper's edit in Revit leaves).
            var back = await SaveSheetAsync(promoter, shifted, token!, savedSheet.Select(o => o.Payload()));
            restored = back.Ok;
            Assert.True(back.Ok, back.Message);
            Assert.Equal(0, CompareOfficeWithBuild(await LoadOfficeAsync(), lastBuild, out _));
            Note("save-layout step 2: office restored, equal to the last build; the proof MASTER holds the move");
            }

            // Step 3: Save layout for real, inside a transaction that is always rolled back.
            await using var cn = new SqlConnection(Conn("KorStandardsPromoterDb"));
            await cn.OpenAsync();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
            try
            {
                var bridge = new DrafterBridgeClient(BridgeRoot);
                var result = await new MasterPublisher(bridge, reader, new StandardDetailsMasterPublishOptions(ProofAuthoring, ProofMaster, BridgeRoot), promoter, Note)
                    .SaveLayoutAsync(TimeSpan.FromMinutes(20), "row-9671 proof 302N", cn, tx);
                Note($"save-layout step 3: read {result.Read.Count}; changed {result.Plan.Changed} on {result.Plan.Sheets.Count} sheet(s); build {result.BuildId} (rolled back); "
                     + string.Join(" | ", result.Plan.Changes));
                Assert.Equal(lastBuild.Placements.Count, result.Read.Count);
                Assert.Equal(1, result.Plan.Changed);
                var sheet = Assert.Single(result.Plan.Sheets);
                Assert.Equal(shifted.SheetId, sheet.Sheet.ProjectSheetId);
                var saved = sheet.Sheet.Placements.Single(p => p.DetailNumber == shifted.DetailNumber && p.LeftMm != shifted.LeftMm);
                Assert.InRange(saved.LeftMm, shifted.LeftMm + (decimal)ShiftMm - 1, shifted.LeftMm + (decimal)ShiftMm + 1);

                // Read inside the transaction as the promoter login, which can read the build views but not vw_ProjectSetDetails
                // (8 Dec 11:37: SELECT denied); the office sheet's own write is proven by SaveProjectSheet's confirmation row
                // (SaveOfficeLayoutAsync returns not-ok without it) and by the plan's payload asserted above.
                await using (var q = new SqlCommand(@"SELECT TOP 1 Kind, LeftMm FROM detail.vw_LastOfficeBuild
WHERE Document = @d AND SheetNumber = @s AND ViewElementId = @v;", cn, tx))
                {
                    q.Parameters.AddWithValue("@d", document);
                    q.Parameters.AddWithValue("@s", shifted.SheetNumber);
                    q.Parameters.AddWithValue("@v", shifted.ViewId);
                    await using var r = await q.ExecuteReaderAsync();
                    Assert.True(await r.ReadAsync());
                    var kind = r.GetString(0);
                    var left = r.GetDecimal(1);
                    Note($"save-layout step 3: inside the transaction, last build kind {kind}; its LeftMm of view {shifted.ViewId} {left}");
                    Assert.Equal("save-layout", kind);
                    Assert.InRange(left, shifted.LeftMm + (decimal)ShiftMm - 1, shifted.LeftMm + (decimal)ShiftMm + 1);
                }

                // Step 4: the drift check of that MASTER against what Save layout recorded.
                var ping = await bridge.SendAsync(new { verb = "ping" }, TimeSpan.FromMinutes(2));
                Assert.DoesNotContain(ProofMaster, ping.Result.GetProperty("openDocs").EnumerateArray().Select(d => d.TryGetProperty("path", out var p) ? p.GetString() : null));
                var bindings = await reader.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true);
                await bridge.SendAsync(new { verb = "opendoc", path = ProofMaster, detach = false, worksets = "preserve" }, TimeSpan.FromMinutes(20));
                try
                {
                    var check = await bridge.SendAsync(new
                    {
                        verb = "sheetlayout", mode = "check", docPath = ProofMaster,
                        catalogueViewIds = bindings.Where(b => b.ViewElementId is not null).Select(b => b.ViewElementId!.Value).Distinct().OrderBy(x => x).ToArray(),
                        sheets = OfficeBuildPayload.ToSheets(result.Read),
                    }, TimeSpan.FromMinutes(20));
                    var findings = OfficeBuildPayload.Findings(check.Result, new Dictionary<long, string>());
                    Note($"save-layout step 4: drift check against the save-layout build: {findings.Count} finding(s) ({Kinds(findings)})");
                    Assert.Empty(findings);
                }
                finally
                {
                    await bridge.SendAsync(new { verb = "opendoc", path = ProofAuthoring, detach = false, worksets = "preserve" }, TimeSpan.FromMinutes(20));
                    await bridge.SendAsync(new { verb = "closedoc", doc = Path.GetFileNameWithoutExtension(ProofMaster) }, TimeSpan.FromMinutes(5));
                }
            }
            finally
            {
                await tx.RollbackAsync();
                Note("save-layout step 3: transaction rolled back");
            }
        }
        finally
        {
            if (!restored && shifted is not null && savedSheet is not null)
            {
                var restore = await SaveSheetAsync(promoter, shifted, token!, savedSheet.Select(o => o.Payload()));
                Note($"save-layout finally: restore {shifted.SheetNumber}: {restore.Ok} {restore.Message}");
            }

            var after = await LoadOfficeAsync();
            var mismatches = CompareOfficeWithBuild(after, lastBuild, out var equalAfter);
            var sameAsBefore = after.Count == office.Count && after.Zip(office).All(x => x.First.SameValues(x.Second));
            var buildNow = await reader.LoadLastOfficeBuildAsync(document);
            Note($"save-layout end: office equals last build {equalAfter} of {lastBuild.Placements.Count} ({mismatches} mismatches); same as before {sameAsBefore}; "
                 + $"last build still {buildNow?.Id} ({buildNow?.Kind})");
            File.WriteAllBytes(Policy, realPolicy);
            var policyBack = File.ReadAllBytes(Policy).SequenceEqual(realPolicy);
            if (policyBack) File.Delete(PolicyBackup);
            Note($"save-layout end: policy restored byte-equal: {policyBack}; proof MASTER sha256 {Sha256(ProofMaster)[..12]} (holds the move; reset it from the real MASTER before the next proof)");
            Assert.True(policyBack, "The policy file was not restored byte-equal.");
            Assert.Equal(0, mismatches);
            Assert.True(sameAsBefore, "The office layout differs from its pre-proof snapshot.");
            Assert.Equal(lastBuild.Id, buildNow?.Id);
        }
    }

    private sealed record Run(MasterPublishResult? Result, Exception? Error, IReadOnlyList<OfficeBuildPlacement>? Captured, IReadOnlyList<string> Requests);

    private async Task<Run> PublishAsync(string name)
    {
        var recorder = new CapturingRecorder();
        // The requests THIS run's client queued, by id - not whatever else sits in the bridge's shared done folder.
        var sent = new List<(string Id, string Verb)>();
        var bridge = new DrafterBridgeClient(BridgeRoot, (id, verb) => { lock (sent) sent.Add((id, verb)); });
        IReadOnlyList<string> Sent()
        {
            lock (sent) return sent.Select(x => x.Verb).ToList();
        }

        Note($"{name}: start");
        try
        {
            var result = await new MasterPublisher(bridge, new KorStandardsReadRepository(Conn("KorStandardsDb")),
                    new StandardDetailsMasterPublishOptions(ProofAuthoring, ProofMaster, BridgeRoot), recorder, null)
                .PublishAsync(TimeSpan.FromMinutes(20), "row-9670 proof 302N", allowPdfCaptureFailures: true);
            Note($"{name}: published; PDFs {result.PdfCapture.CapturedCount} of {result.PdfCapture.TargetCount}; record {(result.BuildRecordFailure ?? "captured")}; "
                 + $"temp backups deleted {result.TempBackups?.Deleted.Count} ({string.Join(", ", result.TempBackups?.Deleted ?? Array.Empty<string>())}), "
                 + $"not deleted {result.TempBackups?.Failures.Count} ({string.Join("; ", result.TempBackups?.Failures ?? Array.Empty<string>())})");
            Assert.NotNull(result.TempBackups);
            Assert.Empty(result.TempBackups!.Failures);
            return new Run(result, null, recorder.Placements, Sent());
        }
        catch (Exception ex)
        {
            Note($"{name}: stopped - {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
            return new Run(null, ex, recorder.Placements, Sent());
        }
    }

    /// <summary>X of the wanted placements read within <paramref name="tol"/> on every field. Both sides are 2-place values, so a
    /// difference of one rounding step is exactly 0.01 - compared with a 1e-9 allowance for double arithmetic (attempt 2 counted
    /// 0.010000000000005 as outside 0.01). <paramref name="exact"/>: how many match on every field to that allowance alone;
    /// <paramref name="max"/>: the largest field difference seen.</summary>
    private static int CountEqual(IReadOnlyList<OfficeBuildPlacement> got, IReadOnlyList<OfficeBuildPlacement> want, double tol,
        out List<string> diffs, out int exact, out double max)
    {
        diffs = new List<string>();
        var byKey = got.GroupBy(p => (p.Sheet, p.ViewId)).ToDictionary(g => g.Key, g => g.First());
        var equal = 0;
        var exactCount = 0;
        var largest = 0.0;
        foreach (var w in want)
        {
            if (!byKey.TryGetValue((w.Sheet, w.ViewId), out var g)) { diffs.Add($"{w.Sheet} view {w.ViewId}: not read"); continue; }
            var fields = new[] { (g.LeftMm, (double?)w.LeftMm), (g.TopMm, w.TopMm), (g.WidthMm, w.WidthMm), (g.HeightMm, w.HeightMm),
                ((double?)g.LabelOffsetXmm ?? double.NaN, w.LabelOffsetXmm), ((double?)g.LabelOffsetYmm ?? double.NaN, w.LabelOffsetYmm), ((double?)g.LabelLineMm ?? double.NaN, w.LabelLineMm) };
            var worst = fields.Where(f => !double.IsNaN(f.Item1) && f.Item2 is not null).Select(f => Math.Abs(f.Item1 - f.Item2!.Value)).DefaultIfEmpty(0).Max();
            largest = Math.Max(largest, worst);
            if (worst <= 1e-9) exactCount++;
            bool Near(double? a, double? b) => a is null || b is null ? a is null && b is null : Math.Abs(a.Value - b.Value) <= tol + 1e-9;
            if (Near(g.LeftMm, w.LeftMm) && Near(g.TopMm, w.TopMm) && Near(g.WidthMm, w.WidthMm) && Near(g.HeightMm, w.HeightMm)
                && Near(g.LabelOffsetXmm, w.LabelOffsetXmm) && Near(g.LabelOffsetYmm, w.LabelOffsetYmm) && Near(g.LabelLineMm, w.LabelLineMm))
                equal++;
            else
                diffs.Add($"{w.Sheet} view {w.ViewId}: read {g}, want {w}");
        }

        exact = exactCount;
        max = largest;
        return equal;
    }

    private static string Kinds(IEnumerable<SheetLayoutFinding> findings)
    {
        var text = string.Join(", ", findings.GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
        return text.Length == 0 ? "none" : text;
    }

    private static string Sha256(string path)
    {
        // The app's one file hasher (row 9674), so the proof compares what the publish records.
        // sync-over-async OK: test helper on an xUnit worker thread with no synchronization context; the hash is a file read
        return StandardDetailsFileStore.Sha256OfFileAsync(path).GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------------ the office layout (vw_ProjectSetDetails, Owner 'office')

    private sealed record OfficeRow(int SetId, int SheetId, string SheetName, string SheetNumber, decimal SheetWidthMm, decimal SheetHeightMm,
        int Order, string DetailNumber, string? Instructions, decimal LeftMm, decimal TopMm, decimal WidthMm, decimal HeightMm,
        Guid? OccurrenceId, int? Scale, decimal? LabelOffsetXmm, decimal? LabelOffsetYmm, decimal? LabelLineMm, string? ViewportType, long ViewId,
        byte[]? SheetRowVersion = null)
    {
        internal ProjectPlacementPayload Payload()
            => new(DetailNumber, LeftMm, TopMm, WidthMm, HeightMm, Instructions, OccurrenceId, Scale, LabelOffsetXmm, LabelOffsetYmm, LabelLineMm, ViewportType);

        internal bool SameValues(OfficeRow o)
            => SetId == o.SetId && SheetId == o.SheetId && SheetName == o.SheetName && SheetNumber == o.SheetNumber && SheetWidthMm == o.SheetWidthMm
               && SheetHeightMm == o.SheetHeightMm && Order == o.Order && Payload() == o.Payload() && ViewId == o.ViewId;
    }

    private static async Task<List<OfficeRow>> LoadOfficeAsync()
    {
        const string sql = @"
SELECT ProjectSetId, ProjectSheetId, SheetName, SheetNumber, SheetWidthMm, SheetHeightMm, PlacementOrder, DetailNumber, Instructions,
       LeftMm, TopMm, WidthMm, HeightMm, OccurrenceId, Scale, LabelOffsetXmm, LabelOffsetYmm, LabelLineMm, ViewportType, OccurrenceViewElementId,
       SheetRowVersion
FROM detail.vw_ProjectSetDetails WHERE Owner = N'office' ORDER BY ProjectSetId, ProjectSheetId, PlacementOrder;";
        var rows = new List<OfficeRow>();
        await using var cn = new SqlConnection(Conn("KorStandardsDb"));
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            decimal? D(int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);
            rows.Add(new OfficeRow(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetInt32(6),
                r.GetString(7).Trim(), r.IsDBNull(8) ? null : r.GetString(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12),
                r.IsDBNull(13) ? null : r.GetGuid(13), r.IsDBNull(14) ? null : r.GetInt32(14), D(15), D(16), D(17),
                r.IsDBNull(18) ? null : r.GetString(18), r.IsDBNull(19) ? -1 : r.GetInt64(19), (byte[])r.GetValue(20)));
        }

        return rows;
    }

    /// <summary>Mismatches between the office layout and the build, every field the build holds; <paramref name="equal"/> = X of the build's Y.
    /// A publish records REVIT'S read-back, which differs from the stored layout by Revit's rounding (8 Dec build 7: up to 0.01 mm on
    /// 290 of 602), so the compare allows one rounding step (0.01 mm, with a 1e-9 allowance for double arithmetic).</summary>
    private static int CompareOfficeWithBuild(IReadOnlyList<OfficeRow> office, OfficeBuild build, out int equal)
    {
        static bool Near(decimal? a, double? b) => a is null || b is null ? a is null && b is null : Math.Abs((double)a.Value - b.Value) <= 0.01 + 1e-9;
        var byKey = office.GroupBy(o => (o.SheetNumber, o.ViewId)).ToDictionary(g => g.Key, g => g.ToList());
        equal = 0;
        foreach (var p in build.Placements)
        {
            if (byKey.TryGetValue((p.Sheet, p.ViewId), out var rows) && rows.Count == 1
                && Near(rows[0].LeftMm, p.LeftMm) && Near(rows[0].TopMm, p.TopMm) && Near(rows[0].WidthMm, p.WidthMm)
                && Near(rows[0].HeightMm, p.HeightMm) && Near(rows[0].LabelOffsetXmm, p.LabelOffsetXmm)
                && Near(rows[0].LabelOffsetYmm, p.LabelOffsetYmm) && Near(rows[0].LabelLineMm, p.LabelLineMm))
                equal++;
        }

        return build.Placements.Count - equal + Math.Max(0, office.Count - build.Placements.Count);
    }

    /// <summary>The first office placement (sheet, then order) whose box moved +20 mm stays inside its sheet and overlaps no other
    /// catalogue box on that sheet by more than SheetLayout's 0.5 mm both ways, and whose view sits on one sheet only.</summary>
    private static OfficeRow PickShiftable(IReadOnlyList<OfficeRow> office)
    {
        const decimal tol = 0.5m;
        var once = office.GroupBy(o => o.ViewId).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        foreach (var o in office.OrderBy(o => o.SheetNumber, StringComparer.Ordinal).ThenBy(o => o.Order))
        {
            if (!once.Contains(o.ViewId) || o.ViewId <= 0) continue;
            var left = o.LeftMm + (decimal)ShiftMm;
            if (left < 0 || left + o.WidthMm > o.SheetWidthMm || o.TopMm < 0 || o.TopMm + o.HeightMm > o.SheetHeightMm) continue;
            var clear = office.Where(x => x.SheetId == o.SheetId && x != o).All(x =>
                !(Math.Min(left + o.WidthMm, x.LeftMm + x.WidthMm) - Math.Max(left, x.LeftMm) > tol
                  && Math.Min(o.TopMm + o.HeightMm, x.TopMm + x.HeightMm) - Math.Max(o.TopMm, x.TopMm) > tol));
            if (clear) return o;
        }

        throw new InvalidOperationException("No office placement can move 20 mm right without leaving its sheet or overlapping another.");
    }

    /// <summary>N25 (audit 18 Dec): the save names the version the sheet was loaded at (vw_ProjectSetDetails.SheetRowVersion), then the version
    /// each successful save returns - as the app's Update in set does (db 208 refuses a save of an existing sheet without it, 52046).</summary>
    private static async Task<ProjectSheetSaveResult> SaveSheetAsync(KorStandardsPromoterRepository promoter, OfficeRow sheet, SheetToken token,
        IEnumerable<ProjectPlacementPayload> placements)
    {
        var result = await promoter.SaveSetAndSheetAsync(null, sheet.SetId,
            new ProjectSheetSave(sheet.SheetId, sheet.SheetName, sheet.SheetNumber, (double)sheet.SheetWidthMm, (double)sheet.SheetHeightMm, placements.ToList(),
                token.Value),
            "row-9670 proof 302N");
        if (result.Ok) token.Value = result.RowVersion;
        return result;
    }

    /// <summary>N25: one office sheet's current version, carried from save to save.</summary>
    private sealed class SheetToken(byte[]? value)
    {
        internal byte[]? Value { get; set; } = value;
    }

    private sealed class CapturingRecorder : IMasterPublishRecorder
    {
        internal IReadOnlyList<OfficeBuildPlacement>? Placements { get; private set; }

        public Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings, string source, string changedBy, string basis,
            Func<string?> replaceMaster, Action<string?> restoreMaster, SqlConnection? connection = null, SqlTransaction? transaction = null)
            => Task.FromResult(replaceMaster()); // the proof MASTER only; no drawing goes to the database

        public Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
            string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null, OfficeBuildHashes? hashes = null)
        {
            Placements = placements;
            return Task.FromResult(new OfficeBuildRecordResult(true, "captured by the proof, not recorded", 0));
        }

        public Task<OfficeBuildRecordResult> SaveOfficeLayoutAsync(IReadOnlyList<OfficeLayoutSheetSave> sheets, string document,
            IReadOnlyList<OfficeBuildPlacement> read, string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null)
            => throw new System.InvalidOperationException("The publish proof never saves a layout.");

        /// <summary>F33: the proof writes nothing to KorStandards, so the drawings are taken as the ones approved.</summary>
        public Task<CapturedSignatureCheck> CheckCapturedSignatureAsync(string detailNumber, string signature, string changedBy)
            => Task.FromResult(new CapturedSignatureCheck(detailNumber, "same"));
    }

    private static string Conn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class ProofFactAttribute : FactAttribute
    {
        public ProofFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_SD_PROOF_302N") != "1")
                Skip = "Runs Revit on KOR-302N against the proof copies and shifts one office placement (restored); set KOR_SD_PROOF_302N=1 to run.";
        }
    }
}

#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

// What a publish builds on the office sheets and what it records (board row 9670, Ian 7 Dec "OK - go" #151098; KorStandards
// db 201). The FRAME is the one db 197-199 store and the bridge's sheetlayout verb (1.0.74) reads and builds in: millimetres
// on the sheet from the title block's lower-left; TopMm from the title block's TOP edge; the viewport box's size; the title's
// offset and line where Revit states them.

/// <summary>One catalogue viewport a build left on a sheet, in the db frame.</summary>
internal sealed record OfficeBuildPlacement(
    string Sheet,
    long ViewId,
    double LeftMm,
    double TopMm,
    double WidthMm,
    double HeightMm,
    double? LabelOffsetXmm,
    double? LabelOffsetYmm,
    double? LabelLineMm);

/// <summary>The newest recorded build of one document (detail.vw_LastOfficeBuild): what the drift check compares the MASTER with.
/// <see cref="Hashes"/>: what the build was made from (db 203); null for a build recorded without them (before 203, a baseline,
/// a Save layout).</summary>
internal sealed record OfficeBuild(
    int Id,
    string Kind,
    string Document,
    string BuiltBy,
    DateTimeOffset BuiltAtUtc,
    IReadOnlyList<OfficeBuildPlacement> Placements,
    OfficeBuildHashes? Hashes = null);

/// <summary>
/// What a publish was built from and what it left (board row 9674, KorStandards db 203), each the SHA-256 as upper-case hex:
/// MasterSha256 - the MASTER file READ BACK from the share after it was replaced (never the temp's); AuthoringSha256 - the
/// AUTHORING file the publish opened, recorded only when Revit held no unsaved edits of it and the file did not change while the
/// publish ran; CatalogueSha256 - the approvals, the view bindings and the office layout the publish read
/// (<see cref="PublishSkip.CatalogueSha256"/>). A value not known is null, and a null never matches anything.
/// MasterStamp / AuthoringStamp (db 205): the file's size and write time read for the bytes its hash was taken from. Recorded, but since
/// 18 Dec (audit F04) no longer used to skip reading the file: the publish hashes both files in full every time. A stamp is recorded only
/// beside its hash.
/// </summary>
internal sealed record OfficeBuildHashes(string? MasterSha256, string? AuthoringSha256, string? CatalogueSha256,
    FileStamp? MasterStamp = null, FileStamp? AuthoringStamp = null);

/// <summary>Whether a publish has anything to do, and why (logged every time; shown to the user when there is nothing).</summary>
internal sealed record PublishSkipDecision(bool NothingToPublish, string Why);

/// <summary>
/// THE HASH DECISIONS of Publish to Master (board row 9674). Two, both made from the stored hashes of the last build
/// (<see cref="OfficeBuildHashes"/>) and never from a guess:
/// (1) the drift check runs in Revit only when the MASTER file's hash differs from the one the last build recorded - a MASTER
///     byte-identical to what the last publish left cannot hold an edit made since (a missing build still stops the publish);
/// (2) the publish has NOTHING TO DO when the MASTER, AUTHORING and catalogue hashes all equal the last publish's, Revit holds no
///     unsaved AUTHORING edits, and the office layout equals the last build's placements (<see cref="OfficeLayoutSave.Plan"/>: no
///     refusal, no field past the bridge's 0.5 mm) - then it says so in seconds without opening a model.
/// DOES NOT COVER: a change to the Revit connector, the PDF export settings or anything else outside the three hashes - a publish
/// made only to pick those up must change one of the inputs (or the MASTER) first. AUTHORING already open in Revit with no unsaved
/// edits: the publish builds from Revit's copy in memory (opendoc does not reload an open document), so a file saved over it by
/// someone else meanwhile makes the recorded AUTHORING hash name bytes Revit did not publish (review 4942); not detected here.
/// </summary>
internal static class PublishSkip
{
    /// <summary>Equal only when both are known.</summary>
    internal static bool Same(string? a, string? b)
        => a is { Length: > 0 } && b is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Decision (1): false only when the MASTER's hash now equals the one the last build recorded.</summary>
    internal static bool DriftCheckNeeded(OfficeBuild lastBuild, string? masterSha256Now)
        => !Same(lastBuild.Hashes?.MasterSha256, masterSha256Now);

    /// <summary>Decision (2). <paramref name="layoutAgainstBuild"/> is <see cref="OfficeLayoutSave.Plan"/> of the office layout
    /// against the last build's placements.</summary>
    internal static PublishSkipDecision Decide(OfficeBuild lastBuild, OfficeBuildHashes now, bool authoringHasUnsavedEdits, OfficeLayoutPlan? layoutAgainstBuild)
    {
        var was = lastBuild.Hashes;
        var reasons = new List<string>();
        if (!string.Equals(lastBuild.Kind, "publish", StringComparison.OrdinalIgnoreCase))
            reasons.Add($"the last build ({lastBuild.Id}) is a {lastBuild.Kind}, not a publish");
        if (!Same(was?.MasterSha256, now.MasterSha256)) reasons.Add("the MASTER's hash differs from the last build's (or one is not known)");
        if (!Same(was?.AuthoringSha256, now.AuthoringSha256)) reasons.Add("AUTHORING's hash differs from the last publish's (or one is not known)");
        if (!Same(was?.CatalogueSha256, now.CatalogueSha256)) reasons.Add("the approvals, bindings or office layout differ from the last publish's (or one is not known)");
        if (authoringHasUnsavedEdits) reasons.Add("AUTHORING is open in Revit with unsaved edits (or Revit did not say)");
        if (layoutAgainstBuild is null) reasons.Add("the office layout could not be compared with the last build");
        else if (layoutAgainstBuild.Refusals.Count > 0 || layoutAgainstBuild.Changed > 0)
            reasons.Add($"the office layout differs from the last build ({layoutAgainstBuild.Changed} placement(s) moved, {layoutAgainstBuild.Refusals.Count} not matched)");
        return reasons.Count > 0
            ? new PublishSkipDecision(false, "publish needed: " + string.Join("; ", reasons) + ".")
            : new PublishSkipDecision(true, $"Nothing to publish: the MASTER is byte-identical to what publish build {lastBuild.Id} "
                + $"({lastBuild.BuiltAtUtc:yyyy-MM-dd HH:mm} UTC) left, and AUTHORING, the approvals and the office layout are unchanged since. "
                + "No model was opened and nothing was written.");
    }

    /// <summary>The approvals, the view bindings (retired included) and the office layout as the publish read them, in one fixed
    /// order, hashed: any change to any of them changes this.</summary>
    internal static string CatalogueSha256(IReadOnlySet<string> approved, IReadOnlyList<CatalogueBindingRow> bindings, IReadOnlyList<OfficeLayoutRow> office)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            approved = approved.Select(a => a.Trim().ToUpperInvariant()).Distinct().OrderBy(a => a, StringComparer.Ordinal).ToArray(),
            bindings = bindings.OrderBy(b => b.DetailNumber, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.ViewElementId)
                .ThenBy(b => b.ViewName, StringComparer.Ordinal).ThenBy(b => b.DocumentName, StringComparer.Ordinal).ThenBy(b => b.Title, StringComparer.Ordinal).ToArray(),
            office = office.OrderBy(o => o.SetId).ThenBy(o => o.SheetId).ThenBy(o => o.Order).ThenBy(o => o.ViewId).ToArray(),
        });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)));
    }
}

/// <summary>What detail.RecordOfficeBuild answered: the new build's id, or the database's own refusal.</summary>
internal sealed record OfficeBuildRecordResult(bool Ok, string Message, int? BuildId);

/// <summary>One sheetlayout finding (bridge SheetLayout.Describe), with the catalogue detail number of its view where known.</summary>
internal sealed record SheetLayoutFinding(string Kind, string Sheet, long ViewId, long ViewportId, string Detail, string? DetailNumber)
{
    internal string Describe()
        => $"{(Sheet.Length == 0 ? "(no sheet)" : Sheet)} {DetailNumber ?? (ViewId > 0 ? $"view {ViewId}" : "")} [{Kind}] {Detail}".Replace("  ", " ");
}

/// <summary>One change sheetlayout apply made (or would make): move, title, place, resheet or remove.</summary>
internal sealed record SheetLayoutMove(string Action, string Sheet, long ViewId, long ViewportId, string? DetailNumber)
{
    internal string Describe() => $"{Action} {Sheet} {DetailNumber ?? $"view {ViewId}"}";
}

/// <summary>
/// The MASTER differs from what the last publish (or Save layout) built: a move made in Revit and never saved back would be
/// overwritten by this publish. Thrown BEFORE the publish is prepared, so nothing was written. Carries every finding.
/// </summary>
internal sealed class MasterPublishDriftException : InvalidOperationException
{
    internal const string Instruction = "The MASTER differs from what the last publish built - Save layout first, or undo the edit. Nothing was published.";

    internal MasterPublishDriftException(OfficeBuild lastBuild, IReadOnlyList<SheetLayoutFinding> findings)
        : base(Instruction + Environment.NewLine
            + $"Compared with build {lastBuild.Id} ({lastBuild.Kind}, {lastBuild.BuiltAtUtc:yyyy-MM-dd HH:mm} UTC, {lastBuild.Placements.Count} placements): {findings.Count} difference(s)."
            + Environment.NewLine + string.Join(Environment.NewLine, findings.Select(f => "- " + f.Describe())))
    {
        LastBuild = lastBuild;
        Findings = findings;
    }

    internal OfficeBuild LastBuild { get; }

    internal IReadOnlyList<SheetLayoutFinding> Findings { get; }
}

/// <summary>Save layout refused (row 9671): an edit on the MASTER that is not a move. Nothing was written; every item is named.</summary>
internal sealed class MasterLayoutSaveRefusedException : InvalidOperationException
{
    internal const string Instruction = "The MASTER holds edits Save layout does not bring back (it saves moves only). Nothing was saved.";

    internal MasterLayoutSaveRefusedException(IReadOnlyList<string> refusals)
        : base(Instruction + Environment.NewLine + string.Join(Environment.NewLine, refusals))
    {
        Refusals = refusals;
    }

    internal IReadOnlyList<string> Refusals { get; }
}

/// <summary>What Save layout read from the MASTER, what it wrote back, and the 'save-layout' build it recorded.</summary>
internal sealed record MasterLayoutSaveResult(IReadOnlyList<OfficeBuildPlacement> Read, OfficeLayoutPlan Plan, int BuildId);

/// <summary>What the drift check answered when it let the publish go on: the build it compared with, how many placements
/// the connector compared (its reply's "placements") and how many findings it returned. <paramref name="SkippedByHash"/>: the
/// check was not sent to Revit because the MASTER's hash equals the one the build recorded (Compared and Findings are then 0).</summary>
internal sealed record MasterDriftCheck(OfficeBuild Build, int Compared, int Findings, bool SkippedByHash = false);

/// <summary>Revit's backups of this publish's temp file that were removed beside the MASTER, and any that could not be.</summary>
internal sealed record MasterPublishTempBackups(IReadOnlyList<string> Deleted, IReadOnlyList<string> Failures);

/// <summary>What the publish did to the sheets and whether it recorded it - shown in the publish summary. The Checked* values
/// are what the drift check's reply said, stored as they came back.</summary>
internal sealed record MasterPublishSheetBuild(
    int CheckedAgainstBuildId,
    string CheckedAgainstKind,
    int CheckedPlacements,
    int CheckFindings,
    int LayoutSheets,
    int LayoutPlacements,
    IReadOnlyList<SheetLayoutMove> Moves,
    IReadOnlyList<SheetLayoutFinding> Findings,
    int BuiltPlacements,
    int? RecordedBuildId,
    string? RecordFailure,
    bool CheckSkippedByHash = false)
{
    /// <summary>Counts by action (move, title, place, resheet, remove), in that order.</summary>
    internal IReadOnlyList<(string Action, int Count)> ActionCounts
        => Moves.GroupBy(m => m.Action, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g =>
            {
                var i = Array.IndexOf(ActionOrder, g.Key.ToLowerInvariant());
                return i < 0 ? int.MaxValue : i;
            })
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count())).ToList();

    private static readonly string[] ActionOrder = { "move", "title", "place", "resheet", "remove" };
}

/// <summary>The shapes between the database, the bridge's sheetlayout verb and detail.RecordOfficeBuild.</summary>
internal static class OfficeBuildPayload
{
    /// <summary>The bridge's "sheets" (SheetLayout.ParsePlans): [{ sheet, placements: [{ viewId, left_mm, top_mm, width_mm, height_mm,
    /// label_offset_mm?: [x, y], label_line_mm? }] }]. A title value the build did not state is left out, never sent as a number.</summary>
    internal static IReadOnlyList<Dictionary<string, object?>> ToSheets(IEnumerable<OfficeBuildPlacement> placements)
        => placements
            .GroupBy(p => p.Sheet, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Dictionary<string, object?>
            {
                ["sheet"] = g.Key,
                ["placements"] = g.Select(p =>
                {
                    var row = new Dictionary<string, object?>
                    {
                        ["viewId"] = p.ViewId, ["left_mm"] = p.LeftMm, ["top_mm"] = p.TopMm, ["width_mm"] = p.WidthMm, ["height_mm"] = p.HeightMm,
                    };
                    if (p.LabelOffsetXmm is { } x && p.LabelOffsetYmm is { } y) row["label_offset_mm"] = new[] { x, y };
                    if (p.LabelLineMm is { } line) row["label_line_mm"] = line;
                    return row;
                }).ToList(),
            })
            .ToList();

    /// <summary>detail.RecordOfficeBuild's @Placements: exactly the nine names its OPENJSON reads, mm rounded to the column's 2 places.</summary>
    internal static string ToRecordJson(IEnumerable<OfficeBuildPlacement> placements)
        => JsonSerializer.Serialize(placements.Select(p => new
        {
            sheet = p.Sheet,
            viewId = p.ViewId,
            leftMm = ProjectSetPayload.Mm(p.LeftMm),
            topMm = ProjectSetPayload.Mm(p.TopMm),
            widthMm = ProjectSetPayload.Mm(p.WidthMm),
            heightMm = ProjectSetPayload.Mm(p.HeightMm),
            labelOffsetXmm = ProjectSetPayload.Mm(p.LabelOffsetXmm),
            labelOffsetYmm = ProjectSetPayload.Mm(p.LabelOffsetYmm),
            labelLineMm = ProjectSetPayload.Mm(p.LabelLineMm),
        }).ToArray());

    /// <summary>The viewports of a sheetlayout "read" reply. Throws when the reply is not that shape (never an empty build by accident).</summary>
    internal static IReadOnlyList<OfficeBuildPlacement> FromRead(JsonElement result)
    {
        if (!TryGetProperty(result, "viewports", out var viewports) || viewports.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("The connector's sheetlayout read returned no viewports list; update the KOR.Drafter connector (bridge 1.0.74 or later).");
        var rows = new List<OfficeBuildPlacement>();
        foreach (var v in viewports.EnumerateArray())
        {
            double Need(string key) => TryGetDouble(v, key, out var d) ? d
                : throw new InvalidOperationException($"The connector's sheetlayout read returned a viewport without \"{key}\".");
            double? labelX = null, labelY = null, line = null;
            if (TryGetProperty(v, "label_offset_mm", out var offset) && offset.ValueKind == JsonValueKind.Array && offset.GetArrayLength() == 2)
            {
                labelX = offset[0].GetDouble();
                labelY = offset[1].GetDouble();
            }

            if (TryGetDouble(v, "label_line_mm", out var l)) line = l;
            rows.Add(new OfficeBuildPlacement(
                TryGetString(v, "sheet") ?? throw new InvalidOperationException("The connector's sheetlayout read returned a viewport without a sheet."),
                TryGetInt64(v, "viewId", out var viewId) ? viewId : throw new InvalidOperationException("The connector's sheetlayout read returned a viewport without a view id."),
                Need("left_mm"), Need("top_mm"), Need("width_mm"), Need("height_mm"), labelX, labelY, line));
        }

        return rows;
    }

    /// <summary>
    /// The apply's "built" block (KOR.Drafter bridge 1.0.79, row 9674): what a full sheetlayout read of the built file returns - the
    /// apply's own pre-commit rows for the sheets it did not change and its post-commit read-back of the sheets it did - in the read's
    /// shape, so <see cref="FromRead"/> and <see cref="NoTitleBlock"/> take it as they are. Null - and the caller reads in full, as
    /// before - when the connector is older (no block), when the apply placed, re-sheeted or removed a viewport (the block is null,
    /// and any such move in the reply refuses it here as well: that can change boxes on sheets it never touched), or when the
    /// apply filtered by other view ids than <paramref name="catalogueViewIds"/> (its catalogue is the permit's, from AUTHORING's
    /// bindings; the read's is the details verified in the temp file).
    /// </summary>
    internal static JsonElement? BuiltByApply(JsonElement applyResult, IEnumerable<long> catalogueViewIds)
    {
        if (!TryGetProperty(applyResult, "built", out var built) || built.ValueKind != JsonValueKind.Object
            || !TryGetProperty(built, "catalogueViewIds", out var ids) || ids.ValueKind != JsonValueKind.Array)
            return null;
        // The bridge sends no block after a place, resheet or remove; checked here too, so a connector that did would not have its
        // pre-commit rows recorded for sheets whose boxes such a change can alter.
        if (EnumerateResultItems(applyResult, "moves").Any(m => TryGetString(m, "action") is not ("move" or "title")))
            return null;
        var filtered = ids.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt64()).ToHashSet();
        return filtered.SetEquals(catalogueViewIds) ? built : null;
    }

    /// <summary>The sheets a read reply could not frame (a catalogue viewport on a sheet with no title block).</summary>
    internal static IReadOnlyList<string> NoTitleBlock(JsonElement result)
        => EnumerateResultItems(result, "noTitleBlock").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList();

    /// <summary>The "findings" of a sheetlayout check or apply reply, each named with its detail number where the view is a bound detail.</summary>
    internal static IReadOnlyList<SheetLayoutFinding> Findings(JsonElement result, IReadOnlyDictionary<long, string> detailNumbers)
        => EnumerateResultItems(result, "findings").Select(f =>
        {
            TryGetInt64(f, "viewId", out var viewId);
            TryGetInt64(f, "viewportId", out var viewportId);
            return new SheetLayoutFinding(TryGetString(f, "kind") ?? "", TryGetString(f, "sheet") ?? "", viewId, viewportId,
                TryGetString(f, "detail") ?? "", detailNumbers.TryGetValue(viewId, out var number) ? number : null);
        }).ToList();

    /// <summary>The "moves" of a sheetlayout check or apply reply.</summary>
    internal static IReadOnlyList<SheetLayoutMove> Moves(JsonElement result, IReadOnlyDictionary<long, string> detailNumbers)
        => EnumerateResultItems(result, "moves").Select(m =>
        {
            TryGetInt64(m, "viewId", out var viewId);
            TryGetInt64(m, "viewportId", out var viewportId);
            return new SheetLayoutMove(TryGetString(m, "action") ?? "", TryGetString(m, "sheet") ?? "", viewId, viewportId,
                detailNumbers.TryGetValue(viewId, out var number) ? number : null);
        }).ToList();

}

/// <summary>One office placement as the database holds it (detail.vw_ProjectSetDetails, Owner 'office'), with the MASTER view it
/// binds (OccurrenceViewElementId): the row Save layout (row 9671) updates.</summary>
internal sealed record OfficeLayoutRow(
    int SetId,
    int SheetId,
    string SheetName,
    string SheetNumber,
    double SheetWidthMm,
    double SheetHeightMm,
    int Order,
    long ViewId,
    ProjectPlacementPayload Payload,
    byte[]? SheetRowVersion = null);

/// <summary>One office sheet Save layout writes back (every placement of the sheet, in its order, the moved ones updated).</summary>
internal sealed record OfficeLayoutSheetSave(int SetId, ProjectSheetSave Sheet, int Changed);

/// <summary>What Save layout will write: the sheets to save, each change in words, and why it must refuse (nothing is written then).</summary>
internal sealed record OfficeLayoutPlan(
    IReadOnlyList<OfficeLayoutSheetSave> Sheets,
    IReadOnlyList<string> Changes,
    IReadOnlyList<string> Refusals,
    int Read,
    int Office)
{
    internal int Changed => Sheets.Sum(s => s.Changed);
}

/// <summary>
/// SAVE LAYOUT (board row 9671, Ian 7 Dec #151079, #124982's guarded Save): the gatekeeper moves catalogue viewports or their titles
/// on the MASTER in Revit; the app reads the MASTER's sheets back (sheetlayout read, the db frame) and this decides what goes into the
/// office sets. It brings back POSITIONS ONLY - box left, top, width, height, title offset and line - matched by (sheet number, view
/// id), which is unique on every office sheet (live 8 Dec: 602 of 602 placements carry a view id, 602 distinct pairs). Anything else
/// Revit shows is a different edit and REFUSES the whole save, each named: a catalogue viewport on a MASTER sheet that no office set
/// holds (add it with Compose Sheet), an office placement the MASTER sheet no longer shows (removed or moved to another sheet in
/// Revit), a view read twice on one sheet. A title value Revit does not state (R20/21) keeps the stored one, as the drift check
/// never counts it as a difference. A field moves only past the bridge's 0.5 mm (MoveToleranceMm); within it the stored value stays.
/// DOES NOT COVER: instructions, scale, viewport type, sheet names or sizes (the composer's), and the order of placements.
/// </summary>
internal static class OfficeLayoutSave
{
    internal static OfficeLayoutPlan Plan(IReadOnlyList<OfficeLayoutRow> office, IReadOnlyList<OfficeBuildPlacement> read,
        IReadOnlyDictionary<long, string> detailNumbers)
    {
        var refusals = new List<string>();
        var changes = new List<string>();
        string Name(long viewId) => detailNumbers.TryGetValue(viewId, out var n) ? n : $"view {viewId}";
        static (string, long) Key(string sheet, long viewId) => (sheet.Trim().ToUpperInvariant(), viewId);

        var readByKey = new Dictionary<(string, long), OfficeBuildPlacement>();
        foreach (var r in read)
        {
            if (!readByKey.TryAdd(Key(r.Sheet, r.ViewId), r))
                refusals.Add($"{r.Sheet} {Name(r.ViewId)}: the MASTER shows this view twice on the sheet; remove one in Revit.");
        }

        var officeByKey = new Dictionary<(string, long), OfficeLayoutRow>();
        foreach (var o in office)
        {
            if (officeByKey.TryGetValue(Key(o.SheetNumber, o.ViewId), out var first))
                refusals.Add(first.SetId == o.SetId
                    ? $"{o.SheetNumber} {o.Payload.DetailNumber}: the office set holds this view twice on the sheet."
                    : $"{o.SheetNumber} {o.Payload.DetailNumber}: two office sets (ids {first.SetId} and {o.SetId}) both hold sheet {o.SheetNumber} with this view, so the MASTER's sheet cannot be matched to one of them.");
            else
                officeByKey.Add(Key(o.SheetNumber, o.ViewId), o);
        }

        foreach (var (key, r) in readByKey.OrderBy(k => k.Key.Item1, StringComparer.Ordinal).ThenBy(k => k.Key.Item2))
        {
            if (!officeByKey.ContainsKey(key))
                refusals.Add($"{r.Sheet} {Name(r.ViewId)}: on the MASTER sheet but in no office set; add it with Compose Sheet, or remove it in Revit.");
        }

        foreach (var (key, o) in officeByKey.OrderBy(k => k.Key.Item1, StringComparer.Ordinal).ThenBy(k => k.Value.Order))
        {
            if (!readByKey.ContainsKey(key))
                refusals.Add($"{o.SheetNumber} {o.Payload.DetailNumber}: in the office set but not on the MASTER sheet (removed, or moved to another sheet, in Revit).");
        }

        var sheets = new List<OfficeLayoutSheetSave>();
        if (refusals.Count == 0)
        {
            foreach (var sheet in office.GroupBy(o => o.SheetId).OrderBy(g => g.First().SheetNumber, StringComparer.Ordinal))
            {
                var changed = 0;
                var payloads = new List<ProjectPlacementPayload>();
                foreach (var o in sheet.OrderBy(o => o.Order))
                {
                    var r = readByKey[Key(o.SheetNumber, o.ViewId)];
                    var p = o.Payload;
                    var titleStated = r.LabelOffsetXmm is { } && r.LabelOffsetYmm is { };
                    var updated = p with
                    {
                        LeftMm = Take(p.LeftMm, r.LeftMm)!.Value,
                        TopMm = Take(p.TopMm, r.TopMm)!.Value,
                        WidthMm = Take(p.WidthMm, r.WidthMm)!.Value,
                        HeightMm = Take(p.HeightMm, r.HeightMm)!.Value,
                        LabelOffsetXmm = titleStated ? Take(p.LabelOffsetXmm, r.LabelOffsetXmm) : p.LabelOffsetXmm,
                        LabelOffsetYmm = titleStated ? Take(p.LabelOffsetYmm, r.LabelOffsetYmm) : p.LabelOffsetYmm,
                        LabelLineMm = r.LabelLineMm is { } ? Take(p.LabelLineMm, r.LabelLineMm) : p.LabelLineMm,
                    };
                    if (updated != p)
                    {
                        changed++;
                        changes.Add(Describe(o, p, updated));
                    }

                    payloads.Add(updated);
                }

                if (changed > 0)
                {
                    var first = sheet.First();
                    sheets.Add(new OfficeLayoutSheetSave(first.SetId,
                        new ProjectSheetSave(first.SheetId, first.SheetName, first.SheetNumber, first.SheetWidthMm, first.SheetHeightMm, payloads,
                            ExpectedRowVersion: first.SheetRowVersion), changed)); // F23: saved only over the version read
                }
            }
        }

        return new OfficeLayoutPlan(sheets, changes, refusals, read.Count, office.Count);
    }

    /// <summary>
    /// What counts as a move: the bridge's own rule (KOR.Drafter SheetLayout.ToleranceMm = 0.5 mm - the drift check and the apply
    /// call nothing within it a move). Measured 8 Dec: a publish's read-back differs from the stored layout by up to 0.01 mm on 290
    /// of 602 placements (Revit's rounding); with a 2-place compare Save layout would have rewritten all 290 as moves.
    /// </summary>
    internal const double MoveToleranceMm = 0.5;

    /// <summary>The read value when it differs from the stored one by more than <see cref="MoveToleranceMm"/> (or nothing was stored), else the stored value.</summary>
    private static decimal? Take(decimal? stored, double? read)
    {
        if (read is not { } r) return stored;
        if (stored is { } s && Math.Abs((double)s - r) <= MoveToleranceMm) return stored;
        return ProjectSetPayload.Mm(r);
    }

    private static string Describe(OfficeLayoutRow o, ProjectPlacementPayload before, ProjectPlacementPayload after)
    {
        var parts = new List<string>();
        void Field(string name, decimal? a, decimal? b)
        {
            if (a != b) parts.Add($"{name} {a?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "-"} -> {b?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "-"}");
        }

        Field("left", before.LeftMm, after.LeftMm);
        Field("top", before.TopMm, after.TopMm);
        Field("width", before.WidthMm, after.WidthMm);
        Field("height", before.HeightMm, after.HeightMm);
        Field("title x", before.LabelOffsetXmm, after.LabelOffsetXmm);
        Field("title y", before.LabelOffsetYmm, after.LabelOffsetYmm);
        Field("title line", before.LabelLineMm, after.LabelLineMm);
        return $"{o.SheetNumber} {o.Payload.DetailNumber}: {string.Join(", ", parts)} mm";
    }
}

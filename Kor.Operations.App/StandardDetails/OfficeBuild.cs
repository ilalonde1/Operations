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

/// <summary>The newest recorded build of one document (detail.vw_LastOfficeBuild): what the drift check compares the MASTER with.</summary>
internal sealed record OfficeBuild(
    int Id,
    string Kind,
    string Document,
    string BuiltBy,
    DateTimeOffset BuiltAtUtc,
    IReadOnlyList<OfficeBuildPlacement> Placements);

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

/// <summary>What the drift check answered when it let the publish go on: the build it compared with, how many placements
/// the connector compared (its reply's "placements") and how many findings it returned.</summary>
internal sealed record MasterDriftCheck(OfficeBuild Build, int Compared, int Findings);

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
    string? RecordFailure)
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

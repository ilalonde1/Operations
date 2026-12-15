#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kor.Operations.StandardDetails;

// Project detail sets (board rows 9665/9666/9669; Ian #151076/#151077/#151079/#151084). A set is a job's own choice of
// approved standard details laid out on one or more sheets, each detail with the engineer's instruction. The OFFICE sets
// (JobNumber 'office', Owner 'office') are the standard sheets themselves. The database is KorStandards, schema detail
// (db 197/198/200): the app writes only through detail.SaveProjectSet / RetireProjectSet / SaveProjectSheet /
// RemoveProjectSheet / ReorderProjectSheets and reads detail.ProjectSet / ProjectSheet / vw_ProjectSetDetails.

internal sealed record ProjectSetRow(int Id, string Owner, string JobNumber, string Name, string Instructions, int SheetCount)
{
    internal bool IsOffice => string.Equals(Owner, ProjectSetAccess.OfficeOwner, StringComparison.OrdinalIgnoreCase);
    public string SheetCountText => $"{SheetCount} sheet{(SheetCount == 1 ? "" : "s")}";
    public override string ToString() => $"{Name}  ({SheetCount} sheet{(SheetCount == 1 ? "" : "s")})";
}

internal sealed record ProjectSheetRow(int Id, int SortOrder, string SheetName, string? SheetNumber, double WidthMm, double HeightMm, int PlacementCount,
    bool OnCanvas = false)
{
    // Selecting a row does not load it (Edit sheet does), so the row that IS on the canvas says so.
    public override string ToString()
        => $"{SortOrder}.  {(string.IsNullOrWhiteSpace(SheetNumber) ? "" : SheetNumber + "  ")}{SheetName}  ({PlacementCount} detail{(PlacementCount == 1 ? "" : "s")})"
           + (OnCanvas ? "  - on the canvas" : "");
}

internal sealed record ProjectPlacementRow(
    int ProjectSheetId,
    int PlacementOrder,
    string DetailNumber,
    string Title,
    string Instructions,
    double LeftMm,
    double TopMm,
    double WidthMm,
    double HeightMm,
    Guid? OccurrenceId,
    int? Scale,
    double? LabelOffsetXmm,
    double? LabelOffsetYmm,
    double? LabelLineMm,
    string? ViewportType,
    string? OccurrenceViewName);

internal sealed record ProjectSetContent(IReadOnlyList<ProjectSheetRow> Sheets, IReadOnlyList<ProjectPlacementRow> Placements)
{
    internal IReadOnlyList<ProjectPlacementRow> PlacementsOf(int sheetId)
        => Placements.Where(p => p.ProjectSheetId == sheetId).OrderBy(p => p.PlacementOrder).ToList();
}

/// <summary>One element of detail.SaveProjectSheet's @Placements array. The JSON names are the procedure's OPENJSON paths
/// (db 198): detailNumber, leftMm, topMm, widthMm, heightMm, instructions, occurrenceId, scale, labelOffsetXmm,
/// labelOffsetYmm, labelLineMm, viewportType. Every field is always written (null when absent).</summary>
internal sealed record ProjectPlacementPayload(
    [property: JsonPropertyName("detailNumber")] string DetailNumber,
    [property: JsonPropertyName("leftMm")] decimal LeftMm,
    [property: JsonPropertyName("topMm")] decimal TopMm,
    [property: JsonPropertyName("widthMm")] decimal WidthMm,
    [property: JsonPropertyName("heightMm")] decimal HeightMm,
    [property: JsonPropertyName("instructions")] string? Instructions,
    [property: JsonPropertyName("occurrenceId")] Guid? OccurrenceId,
    [property: JsonPropertyName("scale")] int? Scale,
    [property: JsonPropertyName("labelOffsetXmm")] decimal? LabelOffsetXmm,
    [property: JsonPropertyName("labelOffsetYmm")] decimal? LabelOffsetYmm,
    [property: JsonPropertyName("labelLineMm")] decimal? LabelLineMm,
    [property: JsonPropertyName("viewportType")] string? ViewportType);

internal static class ProjectSetPayload
{
    /// <summary>detail.ProjectPlacement.Instructions is nvarchar(2000) and the procedure reads the field as nvarchar(2000).</summary>
    internal const int MaxPlacementInstructions = 2000;
    internal const int MaxSetInstructions = 4000;
    internal const int MaxJobNumber = 32;
    internal const int MaxName = 200;
    internal const int MaxSheetNumber = 64;
    /// <summary>detail.RetireProjectSet refuses a reason shorter than this, counted after trimming (db 197/200: LEN of the
    /// trimmed @Reason &lt; 20 throws 51972). @Reason is nvarchar(800).</summary>
    internal const int MinRetireReason = 20;
    internal const int MaxRetireReason = 800;

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    internal static string BuildPlacementsJson(IEnumerable<ProjectPlacementPayload> placements)
        => JsonSerializer.Serialize(placements.ToArray(), Options);

    internal static string BuildSheetOrderJson(IEnumerable<int> sheetIds)
        => JsonSerializer.Serialize(sheetIds.ToArray(), Options);

    internal static decimal Mm(double value) => Math.Round((decimal)value, 2, MidpointRounding.AwayFromZero);

    internal static decimal? Mm(double? value) => value is { } v ? Mm(v) : null;
}

/// <summary>
/// The stored frame and the composer's frame. Stored (db 197/198/199): millimetres from the title block's corner, LeftMm =
/// box minX - title block minX, TopMm = title block maxY - box maxY, and a sheet's size IS its title block's size. The
/// composer: millimetres from the sheet's top-left with Y growing down, each placement held by its CENTRE. Same origin, same
/// axis directions, so the conversion is only centre to corner: LeftMm = centreX - width/2, TopMm = centreY - height/2.
///
/// An office sheet is a shell whose title block, notes and schedules stay in Revit; its catalogue viewports may sit
/// anywhere on it (live 7 Dec: 138 of 602 cross the composer's 185 mm panel strip, one starts 13 mm above the top edge,
/// 510 pairs overlap on 44 sheets). So an office sheet keeps its whole width as drawing area, the composer's 185 mm
/// project panel is drawn OUTSIDE it to the right, and nothing is clamped or refused for overlap: the composer must not
/// move a viewport the gatekeeper did not move.
/// </summary>
internal sealed record ProjectSheetFrame(double ShellWidthMm, double ShellHeightMm, bool Office)
{
    internal const double PanelMm = 185;
    internal const double DefaultWidthMm = 914.4;
    internal const double DefaultHeightMm = 609.6;

    internal static ProjectSheetFrame DefaultJob { get; } = new(DefaultWidthMm, DefaultHeightMm, false);

    /// <summary>The composer's paper: a job sheet's panel is inside the sheet, an office sheet's panel is beside it.</summary>
    internal double PaperWidthMm => Office ? ShellWidthMm + PanelMm : ShellWidthMm;
    internal double PaperHeightMm => ShellHeightMm;

    /// <summary>Where details may go: everything left of the panel.</summary>
    internal double DrawingWidthMm => PaperWidthMm - PanelMm;

    /// <summary>Office viewports keep exactly where they are; job sheets keep the composer's rules.</summary>
    internal bool Clamps => !Office;

    internal static (double LeftMm, double TopMm) ToStored(double centreXmm, double centreYmm, double widthMm, double heightMm)
        => (centreXmm - (widthMm / 2), centreYmm - (heightMm / 2));

    internal static (double CentreXmm, double CentreYmm) FromStored(double leftMm, double topMm, double widthMm, double heightMm)
        => (leftMm + (widthMm / 2), topMm + (heightMm / 2));
}

/// <summary>Who may use which set (Ian #151076: Contributors and up build job sets; the gatekeeper edits the office sets).</summary>
internal static class ProjectSetAccess
{
    internal const string JobOwner = "job";
    internal const string OfficeOwner = "office";
    internal const string OfficeJobNumber = "office";

    /// <summary>Null when allowed; otherwise the reason, in words a user can act on.</summary>
    internal static string? Refusal(string owner, bool canContribute, bool canPublish)
    {
        if (string.Equals(owner, OfficeOwner, StringComparison.OrdinalIgnoreCase))
        {
            return canPublish ? null : "The office standard sheets are edited by the gatekeeper (Standard Details publishers) only.";
        }

        return canContribute || canPublish ? null : "Project detail sets need the Standard Details contributor role or higher.";
    }

    /// <summary>Retiring a set is gated by the SET's owner, not by which sets are open: a job set needs the contributor role or
    /// higher, an office set the gatekeeper (publisher) - the same rule as every other write to that set (row 9672).</summary>
    internal static string? RetireRefusal(ProjectSetRow set, bool canContribute, bool canPublish)
        => Refusal(set.Owner, canContribute, canPublish);

    internal static bool CanSeeProjectSets(bool canContribute, bool canPublish) => canContribute || canPublish;

    internal static bool CanSeeOfficeSets(bool canPublish) => canPublish;
}

/// <summary>What the project-set controls can do right now, and why not when they cannot.</summary>
internal sealed record ProjectSetUiState(
    bool Busy,
    bool Office,
    bool HasJobNumber,
    bool HasChosenSet,
    bool HasNewSetName,
    bool HasSheetName,
    int PlacementCount,
    bool HasShellNumber,
    int SheetCount,
    int SelectedSheetIndex,
    bool IsUpdate = false)
{
    /// <summary>The save button's label, and the words every status text uses for it (one source for both).</summary>
    internal string SaveLabel => IsUpdate ? "Update in set" : "Add to set";

    /// <summary>The composer's bottom note while the OFFICE sets are open: the next thing to do for an office sheet.</summary>
    internal string OfficeNextStep()
    {
        if (Busy) return "Working…";
        if (!HasChosenSet && !HasNewSetName) return "Office sheet: pick an office set (Find sets), or name a new one.";
        if (PlacementCount == 0) return "Office sheet: add the catalogue details it carries.";
        if (!HasSheetName) return "Office sheet: name it as its shell is named.";
        if (!HasShellNumber) return "Office sheet: enter its shell sheet #.";
        return $"Office sheet ready: {SaveLabel} stores it in the office set.";
    }

    internal bool CanSave => !Busy && HasJobNumber && (HasChosenSet || HasNewSetName) && HasSheetName && PlacementCount > 0 && (!Office || HasShellNumber);
    internal bool CanCombine => !Busy && HasChosenSet && SheetCount > 0;
    internal bool CanOpen => !Busy && SelectedSheetIndex >= 0;
    internal bool CanRemove => !Busy && SelectedSheetIndex >= 0;
    /// <summary>Retire set needs a saved set chosen (not "New set…"); who may retire it is ProjectSetAccess.RetireRefusal.</summary>
    internal bool CanRetire => !Busy && HasChosenSet;
    internal bool CanMoveUp => !Busy && SelectedSheetIndex > 0;
    internal bool CanMoveDown => !Busy && SelectedSheetIndex >= 0 && SelectedSheetIndex < SheetCount - 1;

    /// <summary>Why Add to set is unavailable; null when it is available. A missing detail or sheet name is said once, by the
    /// composer's own note at the bottom of the window, so here it only points there.</summary>
    internal string? SaveReason()
    {
        if (Busy || CanSave) return null;
        var to = IsUpdate ? "To update in the set" : "To add to a set";
        if (!HasJobNumber) return $"{to}: enter the Project #, then Find sets.";
        if (!HasChosenSet && !HasNewSetName) return $"{to}: pick a set, or name a new one.";
        if (PlacementCount == 0 || !HasSheetName) return $"{to}: finish the sheet (see the note at the bottom).";
        if (Office && !HasShellNumber) return $"{to}: enter the shell sheet #.";
        return null;
    }

    /// <summary>Why Combine PDF is unavailable; null when it is available.</summary>
    internal string? CombineReason()
    {
        if (Busy || CanCombine) return null;
        if (!HasChosenSet) return "To combine: pick a set that has saved sheets.";
        return "To combine: add a sheet to this set first.";
    }

    /// <summary>One line per blocked action, so a greyed button is never left unexplained.</summary>
    internal string Describe()
    {
        if (Busy) return "Working…";
        var lines = new[] { SaveReason(), CombineReason() }.Where(x => x is not null).ToArray();
        if (lines.Length > 0) return string.Join(Environment.NewLine, lines);
        return IsUpdate
            ? $"Ready: {SaveLabel} replaces this sheet; Combine PDF prints the set."
            : $"Ready: {SaveLabel} stores this sheet; Combine PDF prints the set.";
    }
}

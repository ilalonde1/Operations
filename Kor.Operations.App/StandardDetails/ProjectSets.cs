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

/// <param name="RowVersion">F23 (db 208): the sheet's version as loaded (ProjectSheet.RowVer); a save of it sends this back as
/// @ExpectedRowVersion and is refused (52046) when someone saved the sheet since.</param>
internal sealed record ProjectSheetRow(int Id, int SortOrder, string SheetName, string? SheetNumber, double WidthMm, double HeightMm, int PlacementCount,
    bool OnCanvas = false, byte[]? RowVersion = null)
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
    string? OccurrenceViewName,
    // Row 10472 (Ian 22 Dec #159021; db 213 ProjectPlacement.JobTitle): this detail's title on THIS job sheet; null = the master's Title.
    // PlacementOrder (db 197 SortOrder) is the detail's number on its job sheet, 1..N in the list's order.
    string? JobTitle = null)
{
    /// <summary>The title a job sheet shows and prints for this detail: the job's own when it has one, else the master's.</summary>
    internal string ShownTitle => JobSheetTitle.Shown(Title, JobTitle);
}

/// <param name="JobTitlesStored">False when this database has no ProjectPlacement.JobTitle yet (before db 213): no job title was
/// read, and a save does not keep one. Compose Sheet says so when it opens a job sheet (<see cref="JobTitlesNote"/>).</param>
internal sealed record ProjectSetContent(IReadOnlyList<ProjectSheetRow> Sheets, IReadOnlyList<ProjectPlacementRow> Placements, bool JobTitlesStored = true)
{
    /// <summary>Cleanup row 36 (22 Dec): what Compose Sheet adds to its status line when a sheet of this set is opened and the database
    /// read no job titles (<see cref="JobTitlesStored"/> false); null when they are held, and for an office set, whose sheets carry none.</summary>
    internal string? JobTitlesNote(bool office) => JobTitlesStored || office ? null : JobTitlesNotHeld;

    internal const string JobTitlesNotHeld = "This database does not hold job titles yet: none was read with this sheet, and a save will not "
        + "keep one you type (Create PDF sheet still prints it). Tell the Standard Details gatekeeper.";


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
    [property: JsonPropertyName("viewportType")] string? ViewportType,
    // db 213: always written (null = no job title, the master's stands). A database without 213 ignores the field (OPENJSON reads the
    // twelve it names), which SaveProjectSheet's result row shows: it has a JobTitles count only from 213 on.
    [property: JsonPropertyName("jobTitle")] string? JobTitle = null);

/// <summary>A detail's title on a job sheet (row 10472, Griffin 3.3): the engineer may give a detail a title for this job; the master
/// detail and its title are never changed. One rule for the list, the PDF and the save.</summary>
internal static class JobSheetTitle
{
    /// <summary>What is stored for what was typed: nothing (null) when it is empty or is the master's title, else the typed words trimmed.</summary>
    internal static string? Stored(string? typed, string? masterTitle)
    {
        var t = (typed ?? string.Empty).Trim();
        return t.Length == 0 || string.Equals(t, (masterTitle ?? string.Empty).Trim(), StringComparison.Ordinal) ? null : t;
    }

    internal static string Shown(string? masterTitle, string? jobTitle)
        => string.IsNullOrWhiteSpace(jobTitle) ? masterTitle ?? string.Empty : jobTitle.Trim();
}

internal static class ProjectSetPayload
{
    /// <summary>detail.ProjectPlacement.Instructions is nvarchar(2000) and the procedure reads the field as nvarchar(2000).</summary>
    internal const int MaxPlacementInstructions = 2000;
    internal const int MaxSetInstructions = 4000;
    /// <summary>detail.ProjectPlacement.JobTitle is nvarchar(400), the width of detail.Detail.Title (db 213 refuses a longer one, 51973).</summary>
    internal const int MaxJobTitle = 400;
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

/// <summary>The steps of composing a sheet, in order. An office sheet uses Set, Name ("Sheet"), Details ("Change it") and Save
/// ("Update in set"); someone who may not save sets uses Job, Name, Details, Notes and Pdf (ProjectSetUiState.Steps).</summary>
internal enum ComposeStep { Job, Set, Name, Details, Notes, Save, Pdf }

/// <summary>The one field or button the guide lights up (SheetComposerWindow maps each to its control).</summary>
internal enum GuideTarget
{
    JobNumber, FindSets, SetChoice, NewSetName, SavedSheets, EditSheet, SheetName, ShellNumber, Search, AddDetail, Canvas, Notes, Save, Combine, CreatePdf,
}

internal enum StepLook { Done, Skipped, Current, Later }

/// <summary>One step as the bar draws it: never by colour alone (a check mark, a filled number, an outlined number).</summary>
internal sealed record GuideStep(ComposeStep Step, int Number, string Label, StepLook Look, bool IsLast)
{
    public string Mark => Look switch { StepLook.Done => "✓", StepLook.Skipped => "–", _ => Number.ToString(System.Globalization.CultureInfo.InvariantCulture) };
    public string LookName => Look.ToString();
    public bool IsFirst => Number == 1;

    /// <summary>What a screen reader (and UI Automation) calls the step; never the same as a button's own words.</summary>
    public string SpokenName => $"Step {Number}: {Label} ({Look switch { StepLook.Done => "done", StepLook.Skipped => "skipped", StepLook.Current => "do this now", _ => "later" }})";
}

/// <summary>What the project-set controls can do right now, and why not when they cannot; and which step comes next. The step is
/// worked out from these facts each time, so reopening saved work lands where that work is, not at the start.</summary>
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
    bool IsUpdate = false,
    bool SetsFound = false,
    bool HasNotes = false,
    bool NotesSkipped = false,
    bool ChangedSinceSave = false,
    bool NewSheetStarted = false,
    bool DetailPicked = false,
    bool CanSaveSets = true)
{
    /// <summary>Griffin's review 3.1 (row 10472): a job's new set needs no typed name. Left empty it is called this, and Add to set
    /// reuses the job's live set of this name when there is one (UX_ProjectSet_LiveName is unique on job + name, db 197).</summary>
    internal const string DefaultJobSetName = "Details";

    /// <summary>A job has its set once its sets were looked for (a new one needs no name: DefaultJobSetName); an office set is
    /// still picked or named, as the gatekeeper's collections are.</summary>
    private bool HasSet => HasChosenSet || HasNewSetName || (!Office && SetsFound);

    /// <summary>A set with saved sheets is chosen and no sheet is being made: what is there is finished work.</summary>
    private bool OnlySavedWork => HasChosenSet && SheetCount > 0 && !NewSheetStarted && !HasSheetName && PlacementCount == 0;

    /// <summary>The step to do now: the first one still missing. Busy does not move it (the window keeps what it drew).</summary>
    internal ComposeStep CurrentStep()
    {
        // Every sheet an engineer makes names its job (Ian 22 Dec, Griffin 3.1): also for someone who may only make a PDF.
        if (!Office && !HasJobNumber) return ComposeStep.Job;
        if (CanSaveSets && !HasSet) return ComposeStep.Set;
        if (CanSaveSets && !Office && OnlySavedWork) return ComposeStep.Pdf;
        if (!HasSheetName || (Office && !HasShellNumber)) return ComposeStep.Name;
        if (PlacementCount == 0) return ComposeStep.Details;
        // A saved sheet: nothing left to save until it is changed, and then straight to Save (its notes were dealt with before).
        if (IsUpdate && CanSaveSets) return ChangedSinceSave ? ComposeStep.Save : Office ? ComposeStep.Details : ComposeStep.Pdf;
        if (!Office && !HasNotes && !NotesSkipped) return ComposeStep.Notes;
        return CanSaveSets ? ComposeStep.Save : ComposeStep.Pdf;
    }

    /// <summary>The steps this person has, in order, as the bar shows them.</summary>
    internal IReadOnlyList<GuideStep> Steps()
    {
        (ComposeStep Step, string Label)[] steps = Office
            ? new[] { (ComposeStep.Set, "Set"), (ComposeStep.Name, "Sheet"), (ComposeStep.Details, "Change it"), (ComposeStep.Save, "Update in set") }
            : CanSaveSets
                ? new[]
                {
                    (ComposeStep.Job, "Job"), (ComposeStep.Set, "Set"), (ComposeStep.Name, "Name the sheet"), (ComposeStep.Details, "Add details"),
                    (ComposeStep.Notes, "Notes"), (ComposeStep.Save, "Save"), (ComposeStep.Pdf, "PDF"),
                }
                : new[]
                {
                    (ComposeStep.Job, "Job"), (ComposeStep.Name, "Name the sheet"), (ComposeStep.Details, "Add details"), (ComposeStep.Notes, "Notes"),
                    (ComposeStep.Pdf, "PDF"),
                };
        var current = CurrentStep();
        // Only a sheet on the canvas without a note has skipped Notes; with just saved work listed, nothing is known of its notes.
        return steps.Select((s, i) => new GuideStep(s.Step, i + 1, s.Label,
            s.Step == current ? StepLook.Current
            : s.Step > current ? AheadLook(s.Step)
            : s.Step == ComposeStep.Notes && !HasNotes && !OnlySavedWork ? StepLook.Skipped
            : StepLook.Done, IsLast: i == steps.Length - 1)).ToList();
    }

    /// <summary>A step AFTER the lit one (ledger row 21): done when what it asks for is already there - the lit step is the first one
    /// still missing, and a person may do things out of order (name the sheet and add a detail before typing the Project #). Drawn as
    /// "later" it said that work was still to do. Save and PDF are never done ahead: a sheet is saved, and printed, as it then is.</summary>
    private StepLook AheadLook(ComposeStep step) => step switch
    {
        ComposeStep.Set => HasSet ? StepLook.Done : StepLook.Later,
        ComposeStep.Name => HasSheetName && (!Office || HasShellNumber) ? StepLook.Done : StepLook.Later,
        ComposeStep.Details => PlacementCount > 0 ? StepLook.Done : StepLook.Later,
        ComposeStep.Notes when PlacementCount > 0 => HasNotes ? StepLook.Done : NotesSkipped ? StepLook.Skipped : StepLook.Later,
        _ => StepLook.Later,
    };

    /// <summary>The field or button of a step: lit while it is the current step, and where the cursor goes when it is clicked.</summary>
    internal GuideTarget TargetOf(ComposeStep step) => step switch
    {
        ComposeStep.Job => GuideTarget.JobNumber,
        ComposeStep.Set => HasChosenSet ? GuideTarget.SetChoice : SetsFound || HasNewSetName ? GuideTarget.NewSetName : GuideTarget.FindSets,
        ComposeStep.Name when Office && OnlySavedWork => SelectedSheetIndex >= 0 ? GuideTarget.EditSheet : GuideTarget.SavedSheets,
        ComposeStep.Name => Office && HasSheetName && !HasShellNumber ? GuideTarget.ShellNumber : GuideTarget.SheetName,
        ComposeStep.Details when Office && PlacementCount > 0 => GuideTarget.Canvas,
        ComposeStep.Details => DetailPicked ? GuideTarget.AddDetail : GuideTarget.Search,
        ComposeStep.Notes => GuideTarget.Notes,
        ComposeStep.Save => GuideTarget.Save,
        _ => CanSaveSets ? GuideTarget.Combine : GuideTarget.CreatePdf,
    };

    internal GuideTarget CurrentTarget => TargetOf(CurrentStep());

    /// <summary>The one sentence under the step bar.</summary>
    internal string Sentence()
    {
        if (Office) return OfficeNextStep();
        return CurrentStep() switch
        {
            ComposeStep.Job => "Type the Project #.",
            ComposeStep.Set => "Click Find sets to see the job's sets.",
            ComposeStep.Name => "Name this sheet, for example \"Foundations\".",
            ComposeStep.Details => "Find a detail, then click Add.",
            ComposeStep.Notes => "Add a note beside any detail, or skip this.",
            ComposeStep.Save => $"Click {SaveLabel}.",
            _ => CanSaveSets ? "Click Combine PDF, or New sheet for another page." : "Click Create PDF sheet.",
        };
    }

    /// <summary>The quiet words after the sentence; empty when there is nothing worth adding.</summary>
    internal string Aside()
    {
        if (Office) return string.Empty;
        return CurrentStep() switch
        {
            ComposeStep.Job => "Every sheet needs it: it is printed on the PDF.",
            ComposeStep.Notes => "Type it under Project changes. More details to add? Keep adding them.",
            ComposeStep.Pdf when OnlySavedWork => "To change a saved sheet, pick it in the list and click Edit sheet.",
            _ => string.Empty,
        };
    }

    /// <summary>The save button's label, and the words every status text uses for it (one source for both).</summary>
    internal string SaveLabel => IsUpdate ? "Update in set" : "Add to set";

    /// <summary>The guide's sentence while the OFFICE sets are open: the next thing to do for an office sheet.</summary>
    internal string OfficeNextStep()
    {
        if (Busy) return "Working…";
        return CurrentStep() switch
        {
            ComposeStep.Set => "Office sheet: pick an office set (Find sets), or name a new one.",
            ComposeStep.Name when OnlySavedWork => SelectedSheetIndex >= 0
                ? "Office sheet: click Edit sheet to open it."
                : "Office sheet: pick a sheet in the list, or click New sheet.",
            ComposeStep.Name => HasSheetName ? "Office sheet: enter its shell sheet #." : "Office sheet: name it as its shell is named.",
            ComposeStep.Details => PlacementCount == 0
                ? "Office sheet: add the catalogue details it carries."
                : "Office sheet: drag to move a detail, or add and remove details.",
            _ => $"Office sheet ready: {SaveLabel} stores it in the office set.",
        };
    }

    internal bool CanSave => !Busy && HasJobNumber && (!Office || HasChosenSet || HasNewSetName) && HasSheetName && PlacementCount > 0 && (!Office || HasShellNumber);
    internal bool CanCombine => !Busy && HasChosenSet && SheetCount > 0;
    internal bool CanOpen => !Busy && SelectedSheetIndex >= 0;
    internal bool CanRemove => !Busy && SelectedSheetIndex >= 0;
    /// <summary>Retire set needs a saved set chosen (not "New set…"); who may retire it is ProjectSetAccess.RetireRefusal.</summary>
    internal bool CanRetire => !Busy && HasChosenSet;
    internal bool CanMoveUp => !Busy && SelectedSheetIndex > 0;
    internal bool CanMoveDown => !Busy && SelectedSheetIndex >= 0 && SelectedSheetIndex < SheetCount - 1;

    /// <summary>Why Add to set is unavailable; null when it is available. A missing detail or sheet name is said once, by the
    /// guide at the top of the window, so here it only points there.</summary>
    internal string? SaveReason()
    {
        if (Busy || CanSave) return null;
        var to = IsUpdate ? "To update in the set" : "To add to a set";
        if (!HasJobNumber) return $"{to}: enter the Project #, then Find sets.";
        if (Office && !HasChosenSet && !HasNewSetName) return $"{to}: pick a set, or name a new one.";
        if (PlacementCount == 0 || !HasSheetName) return $"{to}: finish the sheet (see the step at the top).";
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

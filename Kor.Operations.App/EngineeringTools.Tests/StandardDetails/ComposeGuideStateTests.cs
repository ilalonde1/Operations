using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Which step the Compose Sheet guide says is next, for job sets, office sheets and people who may not save sets, from the
/// facts alone (no window). Covers: the step, the one field or button it lights, its sentence, the bar's marks (also of steps done
/// out of order, after the lit one), and for
/// all combinations of the 17 facts that the bar has exactly one current step and that step is one this person has.
/// Does not cover: that the window feeds the facts in truthfully or lights the control (ComposeGuideWindowTests).
/// A same-class fault it would NOT catch: a step that is right by these rules but whose button is greyed for a reason the
/// record does not hold (a name that is too long, say).
/// </summary>
public sealed class ComposeGuideStateTests
{
    private static readonly ProjectSetUiState Empty = new(false, false, false, false, false, false, 0, false, 0, -1);
    private static readonly ProjectSetUiState NoRight = Empty with { CanSaveSets = false };
    private static readonly ProjectSetUiState NoRightJob = NoRight with { HasJobNumber = true };
    private static readonly ProjectSetUiState Office = Empty with { Office = true, HasJobNumber = true };

    private static IEnumerable<(string Name, ProjectSetUiState State, string Expected)> Table()
    {
        var job = Empty with { HasJobNumber = true };
        var found = job with { SetsFound = true };
        var chosen = found with { HasChosenSet = true };
        var named = chosen with { HasSheetName = true };
        var added = named with { PlacementCount = 3 };
        var saved = added with { IsUpdate = true, SheetCount = 1 };
        yield return Case("empty", Empty, "Job", "JobNumber", "Type the Project #.");
        yield return Case("job only", job, "Set", "FindSets", "Click Find sets to see the job's sets.");
        // Griffin 3.1 (row 10472): sets looked for and none picked is a new set needing no name ("Details"), so naming the sheet is next.
        yield return Case("job with no sets found", found, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("set chosen", chosen, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("new set named", found with { HasNewSetName = true }, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("new set named without Find sets", job with { HasNewSetName = true }, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("sheet named", named, "Details", "Search", "Find a detail, then click Add.");
        yield return Case("sheet named, a detail picked", named with { DetailPicked = true }, "Details", "AddDetail", "Find a detail, then click Add.");
        yield return Case("details added", added, "Notes", "Notes", "Add a note beside any detail, or skip this.");
        yield return Case("note added", added with { HasNotes = true }, "Save", "Save", "Click Add to set.");
        yield return Case("notes skipped", added with { NotesSkipped = true }, "Save", "Save", "Click Add to set.");
        yield return Case("saved", saved, "Pdf", "Combine", "Click Combine PDF, or New sheet for another page.");
        yield return Case("edited after save, no note", saved with { ChangedSinceSave = true }, "Save", "Save", "Click Update in set.");
        yield return Case("saved set reopened", chosen with { SheetCount = 2 }, "Pdf", "Combine", "Click Combine PDF, or New sheet for another page.");
        yield return Case("new sheet after a save", chosen with { SheetCount = 2, NewSheetStarted = true }, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("last detail removed from a saved sheet", saved with { PlacementCount = 0, ChangedSinceSave = true }, "Details", "Search", "Find a detail, then click Add.");
        yield return Case("details first, no job", Empty with { PlacementCount = 2, HasSheetName = true }, "Job", "JobNumber", "Type the Project #.");

        // Ian 22 Dec (Griffin 3.1): every sheet names its job, so the job is the first step also for someone who may only make a PDF.
        yield return Case("no right: empty", NoRight, "Job", "JobNumber", "Type the Project #.");
        yield return Case("no right: details first, no job", NoRight with { HasSheetName = true, PlacementCount = 1, NotesSkipped = true }, "Job", "JobNumber", "Type the Project #.");
        yield return Case("no right: job typed", NoRightJob, "Name", "SheetName", "Name this sheet, for example \"Foundations\".");
        yield return Case("no right: named", NoRightJob with { HasSheetName = true }, "Details", "Search", "Find a detail, then click Add.");
        yield return Case("no right: added", NoRightJob with { HasSheetName = true, PlacementCount = 1 }, "Notes", "Notes", "Add a note beside any detail, or skip this.");
        yield return Case("no right: skipped", NoRightJob with { HasSheetName = true, PlacementCount = 1, NotesSkipped = true }, "Pdf", "CreatePdf", "Click Create PDF sheet.");

        var officeSet = Office with { HasChosenSet = true, SetsFound = true, SheetCount = 11 };
        var officeOpen = officeSet with { HasSheetName = true, HasShellNumber = true, PlacementCount = 12, IsUpdate = true };
        yield return Case("office: empty", Office, "Set", "FindSets", "Office sheet: pick an office set (Find sets), or name a new one.");
        yield return Case("office: set chosen", officeSet, "Name", "SavedSheets", "Office sheet: pick a sheet in the list, or click New sheet.");
        yield return Case("office: sheet selected", officeSet with { SelectedSheetIndex = 4 }, "Name", "EditSheet", "Office sheet: click Edit sheet to open it.");
        yield return Case("office: new sheet", officeSet with { NewSheetStarted = true }, "Name", "SheetName", "Office sheet: name it as its shell is named.");
        yield return Case("office: named", officeSet with { HasSheetName = true }, "Name", "ShellNumber", "Office sheet: enter its shell sheet #.");
        yield return Case("office: shell given", officeSet with { HasSheetName = true, HasShellNumber = true }, "Details", "Search", "Office sheet: add the catalogue details it carries.");
        yield return Case("office: opened", officeOpen, "Details", "Canvas", "Office sheet: drag to move a detail, or add and remove details.");
        yield return Case("office: changed", officeOpen with { ChangedSinceSave = true }, "Save", "Save", "Office sheet ready: Update in set stores it in the office set.");
    }

    private static (string, ProjectSetUiState, string) Case(string name, ProjectSetUiState state, string step, string target, string sentence)
        => (name, state, $"{step}|{target}|{sentence}");

    [Fact]
    public void Every_state_gives_its_step_its_one_target_and_its_sentence()
    {
        var wrong = new List<string>();
        foreach (var (name, state, expected) in Table())
        {
            var got = $"{state.CurrentStep()}|{state.CurrentTarget}|{state.Sentence()}";
            if (got != expected) wrong.Add($"{name}: {got}, expected {expected}");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public void Every_combination_has_one_current_step_that_this_person_has()
    {
        // Every fact on its own bit. Left out as impossible: the office sets open to someone who may not save sets.
        var checkedStates = 0;
        foreach (var bits in Enumerable.Range(0, 1 << 17))
        {
            bool On(int i) => (bits & (1 << i)) != 0;
            var (office, canSave) = (On(0), On(16));
            if (office && !canSave) continue;
            var state = new ProjectSetUiState(false, office, office || On(1), On(2), On(3), On(4), On(5) ? 2 : 0, On(6), On(7) ? 2 : 0, On(8) ? 0 : -1,
                IsUpdate: On(9), SetsFound: On(10), HasNotes: On(11), NotesSkipped: On(12), ChangedSinceSave: On(13), NewSheetStarted: On(14),
                DetailPicked: On(15), CanSaveSets: canSave);
            var steps = state.Steps();
            var current = steps.Where(s => s.Look == StepLook.Current).ToList();
            Assert.True(current.Count == 1 && current[0].Step == state.CurrentStep(), state.ToString());
            Assert.Equal(Enumerable.Range(1, steps.Count), steps.Select(s => s.Number));
            // A step that says "press Save" or "Combine" must point at a button that can be pressed.
            if (state.CurrentTarget == GuideTarget.Save) Assert.True(state.CanSave, state.ToString());
            if (state.CurrentTarget == GuideTarget.Combine && !state.IsUpdate) Assert.True(state.CanCombine, state.ToString());
            // Ledger row 21: a step after the current one is drawn done exactly when what it asks for is already there; Save and PDF never.
            foreach (var ahead in steps.Where(s => s.Step > state.CurrentStep()))
            {
                if (ahead.Step == ComposeStep.Details) Assert.True(ahead.Look == (state.PlacementCount > 0 ? StepLook.Done : StepLook.Later), state.ToString());
                if (ahead.Step == ComposeStep.Name) Assert.True((ahead.Look == StepLook.Done) == (state.HasSheetName && (!state.Office || state.HasShellNumber)), state.ToString());
                if (ahead.Step is ComposeStep.Save or ComposeStep.Pdf) Assert.True(ahead.Look == StepLook.Later, state.ToString());
                if (ahead.Step == ComposeStep.Notes && state.PlacementCount == 0) Assert.True(ahead.Look == StepLook.Later, state.ToString());
            }
            checkedStates++;
        }

        Assert.Equal((1 << 17) * 3 / 4, checkedStates);
    }

    [Fact]
    public void The_bar_marks_steps_by_more_than_colour_and_says_when_notes_were_skipped()
    {
        string Marks(ProjectSetUiState s) => string.Join(" ", s.Steps().Select(x => $"{x.Mark}{(x.Look == StepLook.Current ? "*" : "")}"));
        var added = Empty with { HasJobNumber = true, HasChosenSet = true, HasSheetName = true, PlacementCount = 2 };
        Assert.Equal("1* 2 3 4 5 6 7", Marks(Empty));
        Assert.Equal("✓ ✓ ✓ ✓ 5* 6 7", Marks(added));
        Assert.Equal("✓ ✓ ✓ ✓ – 6* 7", Marks(added with { NotesSkipped = true }));
        Assert.Equal("✓ ✓ ✓ ✓ ✓ 6* 7", Marks(added with { HasNotes = true }));
        Assert.Equal("Job,Set,Name the sheet,Add details,Notes,Save,PDF", string.Join(",", Empty.Steps().Select(s => s.Label)));
        Assert.Equal("Set,Sheet,Change it,Update in set", string.Join(",", Office.Steps().Select(s => s.Label)));
        Assert.Equal("Job,Name the sheet,Add details,Notes,PDF", string.Join(",", NoRight.Steps().Select(s => s.Label)));
        Assert.Equal("1* 2 3 4 5", Marks(NoRight));
        Assert.Equal("✓ 2* 3 4 5", Marks(NoRightJob));
        // The first step says the job number is needed for every sheet; the "No job? Leave it empty" words are gone (Ian 22 Dec).
        Assert.Equal("Every sheet needs it: it is printed on the PDF.", Empty.Aside());
        Assert.Equal(Empty.Aside(), NoRight.Aside());
        Assert.Equal("", NoRightJob.Aside());

        // Ledger row 21 (cold look B5): work done out of order - a sheet named and a detail on it before the Project # - is drawn done,
        // not "later", after the lit step. Save and PDF are never done ahead.
        var early = Empty with { HasSheetName = true, PlacementCount = 1 };
        Assert.Equal("1* 2 ✓ ✓ 5 6 7", Marks(early));
        Assert.Equal("1* 2 ✓ ✓ ✓ 6 7", Marks(early with { HasNotes = true }));
        Assert.Equal("1* 2 ✓ ✓ – 6 7", Marks(early with { NotesSkipped = true }));
        Assert.Equal("1* ✓ ✓ ✓ 5 6 7", Marks(early with { HasChosenSet = true, IsUpdate = true, SheetCount = 1 }));
        Assert.Equal("✓ 2* ✓ 4 5 6 7", Marks(Empty with { HasJobNumber = true, HasSheetName = true }));
        Assert.Equal("1* ✓ ✓ 4 5", Marks(NoRight with { HasSheetName = true, PlacementCount = 1 }));
        Assert.Equal("1* 2 3 4 5", Marks(NoRight with { HasNotes = true })); // a note with no detail on the sheet is not the Notes step done
        Assert.Equal("✓ 2* ✓ 4", Marks(Office with { HasChosenSet = true, SetsFound = true, HasSheetName = true, PlacementCount = 2 })); // no shell # yet
        Assert.Equal("Step 3: Name the sheet (done)", early.Steps()[2].SpokenName);
    }
}

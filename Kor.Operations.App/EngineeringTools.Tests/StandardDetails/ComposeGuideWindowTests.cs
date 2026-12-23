using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Kor.Operations.TestSupport;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The Compose Sheet guide on the real window, walked the way a person does it, through the window's own button and key handlers.
/// The set reads and the save are stood in for by a list in memory; nothing reaches a database except, in the pictures test, the
/// live catalogue's approved details and their drawings (read only).
///
/// Covers: the window feeds the guide the truth at each step; exactly one highlight, on the control the step names; no
/// step change while a field is being typed in; every control name and button word the walk and the quick start use; every
/// visible button, box and list whole, inside the window and not covered, at 1366 x 768 and at 1920 x 1080 with 125 % scaling; More.
/// Does not cover: real keyboard focus (the focus events are raised, the window is not shown), the save itself, dialogs, or how it
/// looks: the pictures are written to %TEMP%\kor-compose-guide to be looked at.
/// A same-class fault it would NOT catch: a button whose words are cut by its own width (the layout and the hit-test both pass).
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]
public sealed class ComposeGuideWindowTests
{
    // The work area of the two screens (a 40 px taskbar). WindowFit.Fit cuts the window to it, here as in the app.
    private static readonly Rect Laptop = new(0, 0, 1366, 728);
    private static readonly Rect Scaled125 = new(0, 0, 1536, 824);
    /// <summary>A screen the size of the composer's own minimum (1200 x 728 since row 10472: what holds 8 rows of each list, inside the 1366 x 768 laptop): WindowFit gives the window that size.</summary>
    private static readonly Rect Smallest = new(0, 0, 1200, 728);
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string Pictures = Path.Combine(Path.GetTempPath(), "kor-compose-guide");

    [Fact]
    public void A_job_sheet_is_walked_from_the_job_number_to_the_PDF()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            var log = new List<string> { world.Guide() };

            world.Type(w.ProjectNumberBox, "31180-01");
            log.Add("typing " + world.Guide());
            world.Leave(w.ProjectNumberBox);
            log.Add(world.Guide());
            world.Click(w.FindSetsButton);
            log.Add(world.Guide() + " " + w.SummaryText.Text);
            // Griffin 3.1 (row 10472): no set name is typed; the set is "Details".
            world.Type(w.SheetNameBox, "Foundations");
            log.Add("typing " + world.Guide());
            world.Enter(w.SheetNameBox);
            log.Add(world.Guide());
            w.DetailsGrid.SelectedIndex = 0;
            log.Add("picked " + world.Guide());
            world.Click(w.AddButton);
            log.Add(world.Guide());
            world.Add(1);
            world.StartNote();
            world.Note(0, "B");
            log.Add("typing " + world.Guide());
            world.Note(0, "Bar size to suit schedule");
            world.EndNote();
            log.Add(world.Guide());
            world.Click(w.SaveToProjectButton);
            log.Add(world.Guide());

            // An edit makes it Save again; putting it back as saved makes it PDF again.
            world.Note(0, "Bar size to suit schedule, 20M");
            log.Add("edited " + world.Guide());
            world.Note(0, "Bar size to suit schedule");
            log.Add("put back " + world.Guide());
            world.Type(w.SheetNameBox, "Footings");
            log.Add("typing " + world.Guide());
            world.Leave(w.SheetNameBox);
            log.Add("renamed " + world.Guide());
            world.Click(w.SaveToProjectButton);
            log.Add(world.Guide());

            // Another page: naming it is next, and its notes have not been skipped.
            world.Click(w.NewSetSheetButton);
            log.Add("new sheet " + world.Guide());
            world.Type(w.SheetNameBox, "Walls");
            world.Leave(w.SheetNameBox);
            world.Add(2);
            log.Add(world.Guide());
            world.Click(w.SkipNotesButton);
            log.Add("skipped " + world.Guide());
            world.Click(w.NewSetSheetButton);
            world.Type(w.SheetNameBox, "Roof");
            world.Leave(w.SheetNameBox);
            world.Add(3);
            log.Add("not carried over " + world.Guide());
            w.GoToStep(ComposeStep.Save); // the bar's Save step: going on is also a way to skip
            log.Add("went on " + world.Guide());
            world.Click(w.SaveToProjectButton);
            log.Add(world.Guide());
            return log;
        });

        Assert.Equal(new[]
        {
            "Job>ProjectNumberBox",
            "typing Job>ProjectNumberBox",
            "Set>FindSetsButton",
            "Name>SheetNameBox No sets saved for 31180-01 yet. Add to set starts a new set (named on the Job set line).",
            "typing Name>SheetNameBox",
            "Details>FindBrowser",
            "picked Details>AddButton",
            "Notes>PlacementsGrid",
            "typing Notes>PlacementsGrid",
            "Save>SaveToProjectButton",
            "Pdf>CombinePdfButton",
            "edited Save>SaveToProjectButton",
            "put back Pdf>CombinePdfButton",
            "typing Pdf>CombinePdfButton",
            "renamed Save>SaveToProjectButton",
            "Pdf>CombinePdfButton",
            "new sheet Name>SheetNameBox",
            "Notes>PlacementsGrid",
            "skipped Save>SaveToProjectButton",
            "not carried over Notes>PlacementsGrid",
            "went on Save>SaveToProjectButton",
            "Pdf>CombinePdfButton",
        }, seen);
    }

    [Fact]
    public void Reopened_work_lands_on_its_own_step_and_the_picked_set_is_named()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            var log = new List<string>();
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox); // Enter finds the sets
            log.Add(world.Guide() + " " + w.SummaryText.Text);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            log.Add("opened " + world.Guide());
            world.Click(w.Descendants<Button>().Single(b => (b.Content as string) == "Fit layout"));
            log.Add("fitted " + world.Guide());

            // The office sets and back: the job's sheet, and where the guide was with it, are put aside and returned.
            w.OfficeSetsCheckBox.IsChecked = true;
            log.Add("office " + world.Guide());
            world.Click(w.FindSetsButton);
            log.Add(world.Guide());
            w.SetSheetsList.SelectedIndex = 0;
            log.Add(world.Guide());
            world.Click(w.OpenSetSheetButton);
            log.Add(world.Guide());
            world.MoveFirst();
            log.Add("moved " + world.Guide());
            world.Click(w.SaveToProjectButton);
            log.Add("updated " + world.Guide());
            w.OfficeSetsCheckBox.IsChecked = false;
            log.Add("back " + world.Guide());
            world.Click(w.FindSetsButton);
            log.Add(world.Guide() + " " + w.SaveToProjectButton.Content);
            return log;
        });

        Assert.Equal(new[]
        {
            "Pdf>CombinePdfButton 1 set saved for 31180-01. Picked \"Typical details\": choose another in the Set list, or New set to name one.",
            "opened Pdf>CombinePdfButton",
            "fitted Save>SaveToProjectButton",
            "office Set>FindSetsButton",
            "Name>SetSheetsList",
            "Name>OpenSetSheetButton",
            "Details>SheetHost",
            "moved Save>SaveToProjectButton",
            "updated Details>SheetHost",
            "back Set>FindSetsButton",
            "Save>SaveToProjectButton Update in set",
        }, seen);
    }

    /// <summary>Review 5513: an office shell number left in its hidden box made an unchanged job sheet read as changed, and a job number
    /// altered and typed back counted as "sets found" over an emptied list. Also: the guide stays as drawn while the window works.</summary>
    [Fact]
    public void Nothing_changed_stays_nothing_changed_and_an_emptied_set_list_is_looked_up_again()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            var log = new List<string>();
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            w.OfficeSetsCheckBox.IsChecked = false;
            world.Click(w.FindSetsButton);
            log.Add("office and back, unchanged " + world.Guide());

            world.Busy(true);
            w.SheetNameBox.Text = "Renamed while it works";
            log.Add("working " + world.Guide());
            world.Busy(false);
            log.Add("done " + world.Guide());

            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            log.Add($"number retyped {world.Guide()} {w.SetCombo.Items.Count} choice");
            return log;
        });

        Assert.Equal(new[]
        {
            "office and back, unchanged Pdf>CombinePdfButton",
            "working Pdf>CombinePdfButton",
            "done Save>SaveToProjectButton",
            "number retyped Set>FindSetsButton 1 choice",
        }, seen);
    }

    [Fact]
    public void Someone_who_may_not_save_sets_gets_the_steps_they_can_use_and_the_reason()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: false);
            var w = world.Window;
            var log = new List<string>
            {
                world.Guide(), w.ProjectSetJobText.Text,
                $"{w.ProjectSetPanel.Visibility}|{w.FindSetsButton.Visibility}|{w.ProjectNumberBox.IsEnabled}",
                string.Join(",", w.GuideBar.Items.Cast<GuideStep>().Select(s => s.Label)),
            };
            log.Add($"{w.GuideText.Text} {w.GuideAsideText.Text} | job line: {w.JobSetLine()} | box shown {w.JobSetOverlay.Visibility}");
            world.Type(w.SheetNameBox, "My page");
            world.Leave(w.SheetNameBox);
            world.Add(0);
            // Ian 22 Dec (Griffin 3.1): a PDF needs the Project # too. The guide stays on the job, the line beside the button says what it
            // needs, and the button refuses with the save's own words and makes nothing.
            log.Add($"{world.Guide()} | {w.ActionHintText.Text}");
            world.Click(w.CreatePdfSheetButton);
            log.Add($"told: {string.Join(" / ", world.Told)} | {world.Guide()}");
            var refused = w.BuildCanvasPdfSpecAsync(DateTime.UtcNow);
            world.Pump(refused);
            log.Add($"no spec without a job: {(refused.Exception?.InnerException as InvalidOperationException)?.Message}");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            log.Add($"{world.Guide()} | {w.ActionHintText.Text} | job line: {w.JobSetLine()} | {w.JobSetFoldButton.Content}"); // ledger row 22: both say of what
            w.GoToStep(ComposeStep.Pdf);
            log.Add(world.Guide());
            // What they then make is the job's PDF: the Project # in the right-side panel, the instruction pages after the sheet.
            var build = w.BuildCanvasPdfSpecAsync(DateTime.UtcNow);
            world.Pump(build);
            using (var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(build.Result)))
                log.Add($"pdf: {pdf.NumberOfPages} pages, panel {string.Join(" ", pdf.GetPage(1).GetWords().Select(x => x.Text)).Contains("PROJECT 31180-01")}, told {world.Told.Count}");

            // More shows the sizes to everyone and the master check to the gatekeeper only.
            log.Add(More(w));
            w.MoreCheckBox.IsChecked = true;
            log.Add(More(w));
            var gatekeeper = new World(canPublish: true, canContribute: true).Window;
            log.Add(More(gatekeeper));
            gatekeeper.MoreCheckBox.IsChecked = true;
            log.Add(More(gatekeeper));
            return log;
        });

        Assert.Equal(new[]
        {
            "Job>ProjectNumberBox",
            "Printed on the PDF. Project detail sets need the Standard Details contributor role or higher.",
            "Collapsed|Collapsed|True",
            "Job,Name the sheet,Add details,Notes,PDF",
            "Type the Project #. Every sheet needs it: it is printed on the PDF. | job line: no job yet | box shown Visible",
            "Job>ProjectNumberBox | Create PDF sheet needs the Project #.",
            "told: Enter the Project # first. | Job>ProjectNumberBox",
            "no spec without a job: Enter the Project # first.",
            "Notes>PlacementsGrid | Create PDF sheet: this page only, no set needed. | job line: job 31180-01  ·  this sheet is made as a PDF, not saved to a set | Show Project #",
            "Pdf>CreatePdfSheetButton",
            "pdf: 2 pages, panel True, told 1",
            "panel Collapsed, master Collapsed, snap True, X mm Collapsed, Y mm Collapsed, Size Collapsed",
            "panel Visible, master Collapsed, snap True, X mm Visible, Y mm Visible, Size Visible",
            "panel Collapsed, master Visible, snap True, X mm Collapsed, Y mm Collapsed, Size Collapsed",
            "panel Visible, master Visible, snap True, X mm Visible, Y mm Visible, Size Visible",
        }, seen);

        static string More(SheetComposerWindow w) => $"panel {w.MorePanel.Visibility}, master {w.MasterAssignmentsCheckBox.Visibility}, snap {w.SnapCheckBox.IsChecked}, "
            + string.Join(", ", new[] { w.XmmColumn, w.YmmColumn, w.SizeColumn }.Select(c => $"{c.Header} {c.Visibility}"));
    }

    /// <summary>The automatic test finds controls by these names and the printed quick start says these words. The names are every
    /// x:Name the window had at 7d9a41f2, before the guide, less three that went with Find details' own list on 21 Dec (row 10472: Find
    /// details is the shared DetailsBrowser, FindBrowser): SearchBox and DetailsGrid are now the browser's (the window still hands them out
    /// under those names, checked below), CurrentSheetColumn its last column; and less its Search button (it searches as it is typed in).</summary>
    [Fact]
    public void Every_control_name_and_button_word_is_still_there()
    {
        var result = Run(() =>
        {
            var w = new World(canPublish: true, canContribute: true).Window;
            Assert.Same(w.FindBrowser.SearchBox, w.SearchBox);
            Assert.Same(w.FindBrowser.DocumentsGrid, w.DetailsGrid);
            var names = ("ActionHintText AddButton CombinePdfButton CreatePdfSheetButton FindBrowser FindSetsButton MasterAssignmentsCheckBox "
                + "NewSetNameBox NewSetNameLabel NewSetSheetButton OfficeSetsCheckBox OpenSetSheetButton PlacementArt PlacementItems PlacementLabels PlacementsGrid "
                + "PlacementSummaryText ProjectHandoffRow ProjectInstructionsBox ProjectInstructionsLabel ProjectNumberBox ProjectSetHintText ProjectSetJobText "
                + "ProjectSetPanel ProjectSetTitleText RemoveSetSheetButton RetireSetButton SaveToProjectButton SetCombo SetSheetsList SheetCanvas "
                + "SheetDownButton SheetHost SheetNameBox SheetPaper SheetUpButton ShellNumberLabel ShellSheetNumberBox SnapCheckBox SummaryText "
                + "TitleBlockBottomLine TitleBlockMiddleLine TitleBlockRegion TitleBlockTopLine").Split(' ');
            var words = w.Descendants<Button>().Select(b => b.Content as string).ToHashSet();
            Assert.DoesNotContain("Remove detail", words); // Ian 22 Dec (#159928): gone - each row has its own x
            var wanted = new[]
            {
                "Find sets", "Add", "Add to set", "Combine PDF", "New sheet", "Edit sheet", "Retire set", "Fit layout",
                "Create PDF sheet", "Remove sheet", "Up", "Down", "Refresh", "Cancel",
            };
            return new List<string>
            {
                string.Join(",", names.Where(n => w.FindName(n) is null)),
                string.Join(",", wanted.Where(x => !words.Contains(x))),
                string.Join(",", w.PlacementsGrid.Columns.Select(c => c.Header)),
                // A step that took the focus would lose its own click (the bar is redrawn when the field left behind is judged).
                $"{((Button)((DataTemplate)w.Resources["GuideStepTemplate"]).LoadContent()).Focusable}",
            };
        });
        Assert.Equal(new[] { "", "", "No.,KOR #,Title,Project changes,X mm,Y mm,Size,", "False" }, result); // the last, headless: each row's x (row 10472)
    }

    /// <summary>Every step at both screen sizes: one highlight, nothing cut off, nothing covered; and a picture of each. With the
    /// installed app's config the details and drawings are the live catalogue's; without it, placeholders.</summary>
    [Fact]
    public void Every_step_fits_both_screens_whole_and_is_pictured()
    {
        Directory.CreateDirectory(Pictures);
        var faults = Run(() =>
        {
            var found = new List<string>();
            var live = File.Exists(StandardDetailsLiveRenderTests.InstalledConfig);
            var world = new World(canPublish: true, canContribute: true, live);
            var w = world.Window;
            void Look(string name)
            {
                foreach (var (screen, label) in new[] { (Laptop, "1366"), (Scaled125, "1920at125"), (Smallest, "min") })
                    found.AddRange(world.Arrange(screen, Path.Combine(Pictures, $"{name}-{label}.png")).Select(f => $"{name} {label}: {f}"));
            }

            world.Search("");
            Look("1-job");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            Look("2a-find-sets");
            world.Click(w.FindSetsButton);
            Look("2b-set");
            world.Type(w.NewSetNameBox, "Base plates and stairs");
            world.Leave(w.NewSetNameBox);
            Look("3-name");
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            Look("4a-find");
            world.Search(live ? "zzqqzz" : ""); // ledger row 33: a search that finds nothing (the live catalogue only; the stand-in list ignores the search)
            Look("4c-nothing-found");
            world.Search("");
            var numbers = new[] { "01287", "01300", "01407" };
            for (var i = 0; i < numbers.Length; i++)
            {
                world.Search(live ? numbers[i] : "");
                w.DetailsGrid.SelectedIndex = live ? 0 : i;
                if (i == 0) Look("4b-add");
                world.Add(live ? 0 : i);
            }

            world.Search(live ? "stair" : "");
            Look("5-notes");
            world.Note(2, "Bar size to suit schedule");
            Look("6-save");
            world.Click(w.SaveToProjectButton);
            Look("7-pdf");
            w.MoreCheckBox.IsChecked = true;
            Look("8-more");
            w.MoreCheckBox.IsChecked = false;
            w.OfficeSetsCheckBox.IsChecked = true;
            Look("office-1-set");
            world.Click(w.FindSetsButton);
            Look("office-2-sheet");
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            Look("office-3-change");
            world.MoveFirst();
            Look("office-4-update");

            world = new World(canPublish: false, canContribute: false, live);
            w = world.Window;
            world.Search("");
            Look("no-right"); // the job is their first step too (Ian 22 Dec): the job line is open on the Project # box
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            world.Search(live ? "01287" : "");
            world.Add(0);
            Look("no-right-2-no-job"); // a sheet ready but for its job: the guide is still on the job, the line by the button says what it needs
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            w.GoToStep(ComposeStep.Pdf);
            Look("no-right-3-pdf");
            return found;
        });
        Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
    }

    // ------------------------------------------------------------------ the automatic fit (Ian, 16 Dec)
    // Covers: after Add the sheet is what Fit layout makes of it, 1 to 12 details, checked by the PDF's own layout check; what turns
    // that off and on; office, reopened and new sheets; a full sheet. Does not cover: a real mouse drag (the thumb's event is raised).
    // A same-class fault it would NOT catch: a detail whose drawing is so narrow that Fit layout gives it a poor size.

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Adding_fits_the_layout_by_itself_for_one_to_twelve_details(bool mayMakeSets)
    {
        var faults = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: mayMakeSets);
            var found = new List<string>();
            for (var count = 1; count <= 12; count++)
            {
                world.Add(count - 1);
                var added = world.Layout();
                if (world.PdfRefusal() is { } refusal) found.Add($"{count}: {refusal}");
                world.Click(world.FitButton);
                if (world.Layout() != added) found.Add($"{count}: Fit layout would change it");
            }

            if (world.Told.Count > 0) found.Add("told: " + world.Told[0]);
            return found;
        });
        Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
    }

    [Theory]
    [InlineData("drag")]
    [InlineData("resize")]
    [InlineData("XmmText")]
    [InlineData("YmmText")]
    [InlineData("ScaleText")]
    public void Placing_by_hand_stops_the_automatic_fit_until_Fit_layout_is_clicked(string hand)
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            world.Add(0);
            world.Add(1);
            world.ByHand(hand);
            var placed = world.Layout();
            world.Add(2);
            var log = new List<string> { $"others stay {world.Layout().StartsWith(placed, StringComparison.Ordinal)}", $"new one is 155 wide {world.Widths().Last()}", $"refused {world.PdfRefusal()}" };
            world.Click(world.FitButton);
            world.Add(3);
            var added = world.Layout();
            world.Click(world.FitButton);
            log.Add($"fitted again {world.Layout() == added}");
            return log;
        });
        Assert.Equal(new[] { "others stay True", "new one is 155 wide 155", "refused ", "fitted again True" }, seen);
    }

    [Fact]
    public void A_reopened_sheet_is_never_rearranged_and_a_new_sheet_is()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var stored = world.Layout();
            world.Add(4);
            var log = new List<string> { $"reopened stays {world.Layout().StartsWith(stored, StringComparison.Ordinal)}" };

            // The office sets and back: still placed by hand.
            stored = world.Layout();
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Add(0);
            w.OfficeSetsCheckBox.IsChecked = false;
            world.Add(5);
            log.Add($"after the office sets stays {world.Layout().StartsWith(stored, StringComparison.Ordinal)}");

            world.Click(w.NewSetSheetButton);
            world.Add(0);
            world.Add(1);
            log.Add($"new sheet fitted {world.Widths().All(x => x > 300)}");

            // And the other way: a sheet that fits itself still does after an office sheet was opened in between.
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            w.OfficeSetsCheckBox.IsChecked = false;
            world.Add(2);
            var added = world.Layout();
            world.Click(world.FitButton);
            log.Add($"still fits itself {world.Layout() == added}");
            return log;
        });
        Assert.Equal(new[] { "reopened stays True", "after the office sets stays True", "new sheet fitted True", "still fits itself True" }, seen);
    }

    [Fact]
    public void An_office_sheet_is_never_rearranged_by_adding()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Add(0); // a new office sheet
            var first = world.Layout();
            world.Add(1);
            var log = new List<string> { $"new office sheet stays {world.Layout().StartsWith(first, StringComparison.Ordinal)} {world.Widths()[0]}" };
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var stored = world.Layout();
            world.Add(2);
            log.Add($"opened stays {world.Layout().StartsWith(stored, StringComparison.Ordinal)}");
            log.Add($"Fit layout greyed {!world.FitButton.IsEnabled}"); // O-A leftover: an office sheet is never fitted
            var kept = world.Layout();
            world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[w.PlacementsGrid.Items.Count - 1]!); // the x on the last row
            world.Add(3);
            log.Add($"after a remove stays {world.Layout().StartsWith(string.Join(";", kept.Split(';').SkipLast(1)), StringComparison.Ordinal)}");
            return log;
        });
        Assert.Equal(new[] { "new office sheet stays True 155", "opened stays True", "Fit layout greyed True", "after a remove stays True" }, seen);
    }

    /// <summary>O-A leftover (18 Dec): an office sheet's viewports keep the MASTER's sizes - Fit layout greyed (and refused if clicked
    /// anyway), no resize corner, a resize drag changes nothing, Size not typed; a job sheet keeps all of them.</summary>
    [Fact]
    public void An_office_sheet_cannot_be_fitted_or_resized()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var opened = world.Layout();
            world.ByHand("resize");
            var log = new List<string> { $"office: resized {world.Layout() != opened} fit {world.FitButton.IsEnabled} corner {w.PlacementItems.Tag} size typed {!w.SizeColumn.IsReadOnly}" };
            world.FitButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            log.Add($"office Fit clicked anyway: moved {world.Layout() != opened}: {w.SummaryText.Text}");

            w.OfficeSetsCheckBox.IsChecked = false;
            world.Add(0);
            var job = world.Layout();
            world.ByHand("resize");
            log.Add($"job: resized {world.Layout() != job} fit {world.FitButton.IsEnabled} corner {w.PlacementItems.Tag} size typed {!w.SizeColumn.IsReadOnly}");
            return log;
        });
        Assert.Equal(new[]
        {
            "office: resized False fit False corner Collapsed size typed False",
            "office Fit clicked anyway: moved False: An office sheet keeps each detail at the size the MASTER has it: Fit layout and resizing are off. Drag a detail to move it.",
            "job: resized True fit True corner Visible size typed True",
        }, seen);
    }

    /// <summary>F22 (O-A leftover, 18 Dec): switching the office sheets off asks when the office sheet on the canvas has unsaved changes,
    /// and on "no" stays on the office sheet with the change kept; unchanged, it switches without asking.</summary>
    [Fact]
    public void Switching_the_office_sheets_off_asks_before_it_drops_an_unsaved_office_sheet()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            w.OfficeSetsCheckBox.IsChecked = false; // nothing changed: no question
            var log = new List<string> { $"unchanged: asked {world.Asked.Count} office {w.OfficeSetsCheckBox.IsChecked}" };

            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            world.MoveFirst();
            var moved = world.Layout();
            world.AskAnswer = false;
            w.OfficeSetsCheckBox.IsChecked = false;
            log.Add($"moved, no: asked {world.Asked.Count} office {w.OfficeSetsCheckBox.IsChecked} kept {world.Layout() == moved}");
            world.AskAnswer = true;
            w.OfficeSetsCheckBox.IsChecked = false;
            log.Add($"moved, yes: asked {world.Asked.Count} office {w.OfficeSetsCheckBox.IsChecked} canvas {w.PlacementsGrid.Items.Count}");
            log.Add(world.Asked[0]);
            return log;
        });
        Assert.Equal(new[]
        {
            "unchanged: asked 0 office False",
            "moved, no: asked 1 office True kept True",
            "moved, yes: asked 2 office False canvas 0",
            "Leave the office standard sheets? The office sheet on the canvas has changes that are not saved, and they are lost.",
        }, seen);
    }

    /// <summary>Review 5606: a reopened sheet with every detail removed is a change - Edit sheet asks before it puts them back.</summary>
    [Fact]
    public void Edit_sheet_asks_after_the_last_detail_is_removed_from_a_reopened_sheet()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            while (w.PlacementsGrid.Items.Count > 0) world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[0]!); // each row's x

            world.AskAnswer = false;
            world.Click(w.OpenSetSheetButton);
            var log = new List<string> { $"no: asked {world.Asked.Count} canvas {w.PlacementsGrid.Items.Count}" };
            world.AskAnswer = true;
            world.Click(w.OpenSetSheetButton);
            log.Add($"yes: asked {world.Asked.Count} canvas {w.PlacementsGrid.Items.Count}");
            log.Add(world.Asked[0]);
            return log;
        });
        Assert.Equal(new[] { "no: asked 1 canvas 0", "yes: asked 2 canvas 2",
            "Open \"Foundations\" again as it was saved? The changes made on the canvas since are lost." }, seen);
    }

    /// <summary>Review 5606: after Update in set, a detail's saved box is the one just saved - moving it back to where it was first opened
    /// (past the edge) is a move off the sheet now, and is refused.</summary>
    [Fact]
    public void After_update_in_set_a_move_is_checked_against_the_box_just_saved()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedOfficeEdgeSheet();
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 1; // EDGE CASES: KOR-D-01422 saved 13 mm above the top (centre 58.855)
            world.Click(w.OpenSetSheetButton);
            world.MoveFirstTo("80");           // onto the sheet: top 8.1 mm
            world.Click(w.SaveToProjectButton);
            var log = new List<string> { $"saved, told {world.Told.Count}" };
            world.MoveFirstTo("58.855");       // back to where it was opened: 13 mm above the top
            log.Add($"moved back off: {world.SaveRefusal() ?? "sends"}");
            return log;
        });
        Assert.Equal(new[]
        {
            "saved, told 0",
            "moved back off: KOR-D-01422 was moved or resized off the sheet (past its top edge by 13 mm). Move it back onto the sheet, then save. A detail left where it was saved is not checked.",
        }, seen);
    }

    /// <summary>F22 (audit 18 Dec): Edit sheet on the sheet already open asks when the canvas changed, and keeps the change on "no";
    /// with nothing changed it opens again without asking.</summary>
    [Fact]
    public void Edit_sheet_on_the_same_sheet_asks_before_it_drops_unsaved_moves()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var opened = world.Layout();
            world.MoveFirst();
            var moved = world.Layout();
            var log = new List<string> { $"moved {moved != opened}" };

            world.AskAnswer = false;
            world.Click(w.OpenSetSheetButton);
            log.Add($"asked {world.Asked.Count} kept {world.Layout() == moved}");

            world.AskAnswer = true;
            world.Click(w.OpenSetSheetButton);
            log.Add($"asked {world.Asked.Count} reopened {world.Layout() == opened}");

            world.Click(w.OpenSetSheetButton); // nothing changed since: no question
            log.Add($"asked {world.Asked.Count}");
            log.Add(world.Asked[0]);
            return log;
        });
        Assert.Equal(new[] { "moved True", "asked 1 kept True", "asked 2 reopened True", "asked 2",
            "Open \"Foundations\" again as it was saved? The changes made on the canvas since are lost." }, seen);
    }

    /// <summary>F01 (audit 18 Dec, db 208 52045): a detail added to an office sheet names its MASTER view - the one view, or the one the person
    /// picks when there are several (never a guess); no view, or no pick, adds nothing; a save refuses an office placement with no view.</summary>
    [Fact]
    public void An_office_placement_names_its_master_view_and_the_person_picks_when_there_are_several()
    {
        var two = new[]
        {
            new DetailOccurrenceChoice(Guid.Parse("11111111-1111-1111-1111-111111111111"), 501, "BASE PLATE", "DraftingView"),
            new DetailOccurrenceChoice(Guid.Parse("22222222-2222-2222-2222-222222222222"), 502, "BASE PLATE (ALT)", "DraftingView"),
        };
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            world.Views["KOR-D-01001"] = two;
            world.Views["KOR-D-01002"] = Array.Empty<DetailOccurrenceChoice>();
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var log = new List<string>();

            world.ChooseAnswer = null;            // the person cancels: nothing added
            world.TryAdd(0);
            log.Add($"cancelled: {w.PlacementsGrid.Items.Count} on the sheet, asked: {world.Chosen.Single()}");
            world.ChooseAnswer = 1;
            world.Add(0);                          // picks the second view
            world.TryAdd(1);                       // no view in the MASTER
            log.Add($"no view: {world.Told.Last()}");
            world.Click(w.SaveToProjectButton);
            var saved = world.Saves[^1].Placements.Single(p => p.DetailNumber == "KOR-D-01001");
            log.Add($"saved with {saved.OccurrenceId}");
            log.Add($"every office placement named a view: {world.Saves[^1].Placements.All(p => p.OccurrenceId is not null)}");

            world.SeedOfficeSheetWithNoView();
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 1;
            world.Click(w.OpenSetSheetButton);
            log.Add($"no-view sheet: {world.SaveRefusal()}");
            return log;
        });
        Assert.Equal(new[]
        {
            "cancelled: 3 on the sheet, asked: KOR-D-01001 is drawn in 2 views of the MASTER. Which one does this office sheet show? | BASE PLATE  (view 501, DraftingView) | BASE PLATE (ALT)  (view 502, DraftingView)",
            "no view: KOR-D-01002 has no view recorded in the MASTER (KOR-Standard-Details-R24.rvt), so it cannot go on an office sheet. Nothing was added.",
            "saved with 22222222-2222-2222-2222-222222222222",
            "every office placement named a view: True",
            "no-view sheet: An office sheet names the MASTER view of every detail on it, and KOR-D-01315 has none. Remove it and add it again, then save.",
        }, seen);
    }

    /// <summary>F23 (audit 18 Dec, db 208): Update in set names the version the sheet was opened at, then the version its own save
    /// returned; a sheet someone else saved since is refused in words, nothing written, and the canvas kept.</summary>
    [Fact]
    public void Update_in_set_names_the_version_it_opened_and_a_sheet_saved_by_someone_else_is_refused()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            world.MoveFirstTo("120");
            world.Click(w.SaveToProjectButton);
            var log = new List<string> { $"first save named version {BitConverter.ToInt64(world.Saves[^1].ExpectedRowVersion!)} told {world.Told.Count}" };
            world.MoveFirstTo("125");
            world.Click(w.SaveToProjectButton);
            log.Add($"second save named version {BitConverter.ToInt64(world.Saves[^1].ExpectedRowVersion!)} told {world.Told.Count}");
            world.SomeoneElseSaves(0);
            world.MoveFirstTo("130");
            var canvas = world.Layout();
            world.Click(w.SaveToProjectButton);
            log.Add($"stale told {world.Told.Count}: {world.Told.LastOrDefault()}");
            log.Add($"canvas kept {world.Layout() == canvas}");
            return log;
        });
        Assert.Equal(new[]
        {
            "first save named version 1 told 0",
            "second save named version 2 told 0",
            "stale told 1: This sheet was saved by someone else after you opened it, so nothing was saved. Pick it in the list and click Edit sheet to load it as it is now, then make your change again.",
            "canvas kept True",
        }, seen);
    }

    /// <summary>N08 (audit 18 Dec): Up/Down rewrites every sheet's order (db 197), which moves every sheet's version, so with an edit on the canvas
    /// the next Update in set was refused as stale and the edit lost. Up and Down are refused while the canvas has unsaved changes, in words,
    /// and nothing is reordered (the set's writer is never called: it has no database here). Does not cover a clean canvas (allowed; the reorder
    /// itself needs the database - ReorderRefusal's rows below say when it is allowed). A same-class fault it would miss: another action that
    /// rewrites every sheet of the set (Retire set, Remove sheet) while an edit is on the canvas.</summary>
    [Fact]
    public void Up_and_Down_are_refused_while_the_canvas_has_unsaved_changes()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedOfficeEdgeSheet();
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            string Order() => string.Join(",", w.SetSheetsList.Items.Cast<ProjectSheetRow>().Select(s => s.SheetName));
            var before = Order();
            world.MoveFirstTo("120");
            world.Click(w.SheetDownButton);
            var log = new List<string> { $"down told {world.Told.Count}: {world.Told.LastOrDefault()}" };
            w.SetSheetsList.SelectedIndex = 1;
            world.Click(w.SheetUpButton);
            log.Add($"up told {world.Told.Count}, order kept {Order() == before}");
            return log;
        });
        Assert.Equal(new[]
        {
            "down told 1: " + SheetComposerWindow.ReorderNeedsSavedCanvas,
            "up told 2, order kept True",
        }, seen);
    }

    [Theory]
    [InlineData(0, null, "s", false)]    // nothing on the canvas, never saved
    [InlineData(2, null, "s", true)]     // placed, never saved
    [InlineData(2, "s", "s", false)]     // opened or saved, unchanged
    [InlineData(2, "s", "t", true)]      // changed since
    public void Up_and_Down_are_allowed_only_with_nothing_unsaved_on_the_canvas(int placements, string? saved, string now, bool refused)
        => Assert.Equal(refused ? SheetComposerWindow.ReorderNeedsSavedCanvas : null, SheetComposerWindow.ReorderRefusal(placements, saved, now));

    /// <summary>F21 (audit 18 Dec): an office sheet refuses a detail MOVED off the sheet, keeps a detail saved past the edge (the live
    /// 13 mm above the top), and still refuses no overlap.</summary>
    [Fact]
    public void An_office_sheet_refuses_a_detail_moved_off_it_and_keeps_one_saved_past_the_edge()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            world.SeedOfficeEdgeSheet();
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Click(w.FindSetsButton);

            w.SetSheetsList.SelectedIndex = 1; // EDGE CASES: KOR-D-01422 saved with its top 13 mm above the sheet
            world.Click(w.OpenSetSheetButton);
            var log = new List<string> { $"saved edge case kept: {world.SaveRefusal() ?? "sends"}" };

            w.SetSheetsList.SelectedIndex = 0; // D1.05: KOR-D-01315 top 8.41, 218.99 high, centre 117.9 mm
            world.Click(w.OpenSetSheetButton);
            world.MoveFirstTo("100");        // top now 100 - 109.5 = -9.5 mm
            log.Add($"moved off: {world.SaveRefusal()}");
            world.MoveFirstTo("110");        // top 0.5 mm: on the sheet
            log.Add($"moved back: {world.SaveRefusal() ?? "sends"}");
            return log;
        });
        Assert.Equal(new[]
        {
            "saved edge case kept: sends",
            "moved off: KOR-D-01315 was moved or resized off the sheet (past its top edge by 9.5 mm). Move it back onto the sheet, then save. A detail left where it was saved is not checked.",
            "moved back: sends",
        }, seen);
    }

    [Fact]
    public void Remove_detail_moves_nothing()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            for (var i = 0; i < 4; i++) world.Add(i);
            var before = world.Layout().Split(';');
            world.Window.PlacementsGrid.SelectedIndex = 1;
            world.ClickRowButton("RemovePlacementRow_Click", world.Window.PlacementsGrid.Items[1]!); // the x on the second row
            return new List<string> { $"{world.Layout() == string.Join(";", before.Where((_, i) => i != 1))}" };
        });
        Assert.Equal(new[] { "True" }, seen);
    }

    [Fact]
    public void A_full_sheet_says_what_to_do_and_never_stacks_details()
    {
        var seen = Run(() =>
        {
            // Placed by hand and full: the message names Fit layout, nothing is added, and Fit layout then makes the room.
            var world = new World(canPublish: false, canContribute: true);
            world.Add(0);
            world.ByHand("drag");
            world.TryAdd(1);
            var log = new List<string> { $"{world.Widths().Count} {string.Join("|", world.Told)}" };
            world.Click(world.FitButton);
            world.Add(1);
            log.Add($"{world.Widths().Count} {world.PdfRefusal()}");

            // More than Fit layout can keep readable: the new one goes into free space if there is any, and the window says so.
            var many = new World(canPublish: false, canContribute: true);
            for (var i = 0; i < 30; i++) many.Add(i);
            var fitted = many.Layout();
            many.TryAdd(30);
            log.Add($"{many.Widths().Count} others stay {many.Layout().StartsWith(fitted, StringComparison.Ordinal)} {many.PdfRefusal()}{string.Join("|", many.Told)}{many.Window.SummaryText.Text}");
            return log;
        });
        Assert.Equal(new[]
        {
            "1 This sheet has no free space for that drawing. Click Fit layout to make room, then add it again, or start a new sheet.",
            "2 ",
            "31 others stay True Fit layout cannot keep more drawings readable on this sheet, so KOR-D-01031 went into free space. Start a new sheet for more.",
        }, seen);
    }

    /// <summary>Review 5517: an emptied sheet has nothing placed by hand left on it, and the line under the sentence is never an old
    /// sheet's warning.</summary>
    [Fact]
    public void An_emptied_sheet_fits_itself_again_and_the_line_says_what_just_happened()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var log = new List<string>();
            world.Add(0);
            log.Add(world.Window.SummaryText.Text);
            world.ByHand("drag");
            world.Window.PlacementsGrid.SelectedIndex = 0;
            world.ClickRowButton("RemovePlacementRow_Click", world.Window.PlacementsGrid.Items[0]!); // the row's x
            log.Add(world.Window.SummaryText.Text);
            world.Add(1);
            log.Add($"large {world.Widths()[0] > 300}");
            world.Click(world.Window.NewSetSheetButton);
            log.Add(world.Window.SummaryText.Text);
            return log;
        });
        Assert.Equal(new[] { "Added KOR-D-01001.", "Took KOR-D-01001 off this sheet.", "large True", "A new, empty sheet." }, seen);
    }

    /// <summary>The automatic fit on the live catalogue's drawings (placeholders without the installed app's config): 12 details added one
    /// by one pass the PDF's check each time; 1, 3, 6 and 12 are pictured; the slowest Add is written to fit-add-times.txt.</summary>
    [Fact]
    public void Adding_real_drawings_fits_them_and_is_pictured()
    {
        Directory.CreateDirectory(Pictures);
        var faults = Run(() =>
        {
            var live = File.Exists(StandardDetailsLiveRenderTests.InstalledConfig);
            var world = new World(canPublish: true, canContribute: true, live);
            world.Type(world.Window.SheetNameBox, "Typical details");
            world.Leave(world.Window.SheetNameBox);
            var found = new List<string>();
            var times = new List<string>();
            var numbers = new[] { "01287", "01300", "01407", "01233", "01004", "01014", "01003", "01005", "01409", "01410", "01362", "01315" };
            for (var count = 1; count <= numbers.Length; count++)
            {
                if (live) world.Search(numbers[count - 1]);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                world.Add(live ? 0 : count - 1);
                times.Add($"{count} {numbers[count - 1]} {clock.ElapsedMilliseconds} ms");
                if (world.PdfRefusal() is { } refusal) found.Add($"{count}: {refusal}");
                if (count is 1 or 3 or 6 or 12) found.AddRange(world.Arrange(Laptop, Path.Combine(Pictures, $"fit-{count:00}-1366.png")));
            }

            File.WriteAllLines(Path.Combine(Pictures, "fit-add-times.txt"), times);
            return found;
        });
        Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
    }

    /// <summary>Griffin 3.1 (row 10472): a job's first sheet needs no set name - the set is "Details"; a later "New set…" with no name puts
    /// the sheet into the job's live "Details" set rather than make a second (the database allows one live name per job); a typed name
    /// still makes that set; Rename set renames it, with the set's instructions sent unchanged.</summary>
    [Fact]
    public void A_jobs_new_set_needs_no_name_reuses_Details_and_can_be_renamed()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            void Sheet(string name, int row)
            {
                world.Type(w.SheetNameBox, name);
                world.Leave(w.SheetNameBox);
                world.Add(row);
                world.Click(w.SkipNotesButton);
                world.Click(w.SaveToProjectButton);
            }

            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            var log = new List<string> { $"hint {w.NewSetDefaultText.Visibility}: {w.NewSetDefaultText.Text}" };
            Sheet("Foundations", 0);
            log.Add(world.SetsOf("31180-01"));

            world.Click(w.NewSetSheetButton);
            w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last(); // "New set…", no name typed
            Sheet("Walls", 1);
            log.Add(world.SetsOf("31180-01"));

            world.Click(w.NewSetSheetButton);
            w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last();
            world.Type(w.NewSetNameBox, "Tower B");
            world.Leave(w.NewSetNameBox);
            Sheet("Roof", 2);
            log.Add(world.SetsOf("31180-01"));

            w.SetCombo.SelectedItem = w.SetCombo.Items.OfType<ProjectSetRow>().Single(s => s.Name == "Details");
            world.Settle();
            world.TextAnswer = "Podium";
            world.Click(w.RenameSetButton);
            log.Add($"{string.Join("|", world.Renames)} -> {world.SetsOf("31180-01")} chosen {w.SetCombo.SelectedItem}");
            world.TextAnswer = "Tower B";
            world.Click(w.RenameSetButton);
            log.Add(string.Join("|", world.Told));
            return log;
        });
        Assert.Equal(new[]
        {
            "hint Visible: Optional: empty saves as \"Details\"",
            "Details: Foundations (KOR-D-01001)",
            "Details: Foundations (KOR-D-01001), Walls (KOR-D-01002)",
            "Details: Foundations (KOR-D-01001), Walls (KOR-D-01002) | Tower B: Roof (KOR-D-01003)",
            "102 Podium [] job -> Podium: Foundations (KOR-D-01001), Walls (KOR-D-01002) | Tower B: Roof (KOR-D-01003) chosen Podium  (2 sheets)",
            "SaveProjectSet: this job already has a live set with that name.",
        }, seen);
    }

    /// <summary>Griffin 3.2 (row 10472, W3 items 2-3): Find details is the main window's browser with the main window's session, and the
    /// sheet's details and the ticks are one: a tick in Find details or in the main window (a person's tick in the session) adds, an untick
    /// takes off; Add, the x and Edit sheet tick and untick. A ticked sheet is not this window's; a ticked number that is no approved detail
    /// stays ticked and is not added. Ticks made before the window opened go on the sheet once the list is read. The chip filters the list.
    /// Not covered: the main window's own boxes redrawn (DetailsBrowser's Changed, StandardDetailsWindowUiTests' shared-ticks test).</summary>
    [Fact]
    public void Ticks_and_the_sheets_details_are_one_both_ways()
    {
        var seen = Run(() =>
        {
            var session = new DetailsBrowserSession();
            var main = new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "KOR-D-01004", Title = "Detail 4" };
            session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsSheet = true, DetailNumber = "KOR-D-01651", Title = "S1.03 TYPICAL" }, true);
            session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "KOR-D-01009", Title = "Detail 9" }, true);
            var world = new World(canPublish: false, canContribute: true, session: session);
            var w = world.Window;
            string Sheet() => string.Join(" ", w.CanvasPlacements().Select(p => p.DetailNumber));
            string Ticked() => string.Join(" ", session.Picks.InOrder.Select(r => r.DetailNumber));
            var log = new List<string>();

            var before = typeof(SheetComposerWindow).GetMethod("AddTickedAsync", Private)!.Invoke(w, null) as Task;
            world.Pump(before!);
            world.Settle();
            log.Add($"opened: sheet [{Sheet()}] ticked [{Ticked()}]");

            ((DocumentRow)w.DetailsGrid.Items[0]!).IsPicked = true; // a tick in Find details
            world.Settle();
            log.Add($"ticked here: sheet [{Sheet()}] ticked [{Ticked()}]");

            session.Picks.Tick(main, true); // a tick in the main window
            world.Settle();
            log.Add($"ticked there: sheet [{Sheet()}]");
            session.Picks.Tick(main, false);
            world.Settle();
            log.Add($"unticked there: sheet [{Sheet()}]");

            world.Add(1); // Add
            log.Add($"added: ticked [{Ticked()}]");
            world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[0]!); // the x
            log.Add($"x: sheet [{Sheet()}] ticked [{Ticked()}]");

            session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "KOR-D-09999", Title = "Not approved" }, true);
            world.Settle();
            log.Add($"not approved: sheet [{Sheet()}] ticked [{Ticked()}] {w.SummaryText.Text}");

            session.Picks.Clear(); // the main window's Clear: bookkeeping, not a person's untick - the sheet keeps its details, ticked again
            world.Settle();
            log.Add($"cleared there: sheet [{Sheet()}] ticked [{Ticked()}]");

            w.FindBrowser.Discipline = "Steel";
            var reload = w.LoadDetailsAsync();
            world.Pump(reload);
            log.Add($"Steel chip: {w.DetailsGrid.Items.Count} listed");
            return log;
        });
        Assert.Equal(new[]
        {
            "opened: sheet [KOR-D-01009] ticked [KOR-D-01651 KOR-D-01009]",
            "ticked here: sheet [KOR-D-01009 KOR-D-01001] ticked [KOR-D-01651 KOR-D-01009 KOR-D-01001]",
            "ticked there: sheet [KOR-D-01009 KOR-D-01001 KOR-D-01004]",
            "unticked there: sheet [KOR-D-01009 KOR-D-01001]",
            "added: ticked [KOR-D-01651 KOR-D-01009 KOR-D-01001 KOR-D-01002]",
            "x: sheet [KOR-D-01001 KOR-D-01002] ticked [KOR-D-01651 KOR-D-01001 KOR-D-01002]",
            "not approved: sheet [KOR-D-01001 KOR-D-01002] ticked [KOR-D-01651 KOR-D-01001 KOR-D-01002 KOR-D-09999] KOR-D-09999 is ticked but not on this sheet: only approved details with a view to place go on a sheet.",
            "cleared there: sheet [KOR-D-01001 KOR-D-01002] ticked [KOR-D-01001 KOR-D-01002]",
            "Steel chip: 0 listed",
        }, seen);
    }

    /// <summary>Lead's look at the renders (row 10472, item 3): Use on this job on the LIVE office sheet D1.05, as a contributor with a job
    /// number - the office sets, their placements and the details' drawings read from KorStandards (read only; nothing is saved). Pictured at
    /// 1366 x 768 and 1920 x 1080 at 125 %, under the shared layout check. On a machine without the installed app's config it does nothing.</summary>
    [Fact]
    public void Use_on_this_job_on_the_live_D105_is_pictured_with_its_drawings()
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        Directory.CreateDirectory(Pictures);
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true, live: true);
            var read = new KorStandardsReadRepository(XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig).Descendants("connectionStrings").Elements("add")
                .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);
            world.Replace("_loadSets", (Func<string, string, Task<IReadOnlyList<ProjectSetRow>>>)read.LoadProjectSetsAsync);
            world.Replace("_loadSetContent", (Func<int, Task<ProjectSetContent>>)read.LoadProjectSetContentAsync);
            var w = world.Window;
            world.Search("");
            world.Type(w.ProjectNumberBox, "W3-RENDER");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            var copy = w.UseOfficeSheetAsync("Concrete tower - D", "D1.05");
            world.Pump(copy);
            var rows = w.PlacementsGrid.Items.Cast<object>().ToList();
            var drawn = rows.Count(x => x.GetType().GetProperty("Thumbnail")!.GetValue(x) is not null);
            var log = new List<string> { $"copied {copy.Result}: {rows.Count} details, {drawn} with a drawing, {w.SheetNameBox.Text}, job line \"{w.JobSetSummaryText.Text}\"" };
            log.AddRange(world.Arrange(Laptop, Path.Combine(Pictures, "use-on-job-live-D1.05-1366.png")));
            log.AddRange(world.Arrange(Scaled125, Path.Combine(Pictures, "use-on-job-live-D1.05-1920at125.png")));
            return log;
        });
        var expected = "copied True: 12 details, 12 with a drawing, TYPICAL DETAILS, job line \"new set \"Details\"  ·  job W3-RENDER\"";
        Assert.True(seen.Count == 1 && seen[0] == expected, string.Join(Environment.NewLine, seen));
    }

    /// <summary>Review 6090: an office box past the shell's top edge, copied for a job, is moved inside, and the centre written to 0.1 mm does
    /// not put it back past the edge (a box 143.68 mm high has its centre at 71.84 mm, written 71.8: top -0.04 mm, refused before).</summary>
    [Fact]
    public void A_copied_box_past_the_edge_lands_inside_and_saves()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            world.SeedOfficeSheet("EDGE", "D1.09", ("KOR-D-01422", 70.76, -10, 177.78, 143.68), ("KOR-D-01405", 400, 300, 204.79, 151.33));
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            var copy = w.UseOfficeSheetAsync("Concrete tower - D", "D1.09");
            world.Pump(copy);
            return new List<string> { $"{copy.Result} {world.Layout()}: {world.SaveRefusal() ?? "sends"}" };
        });
        Assert.Equal(new[] { "True KOR-D-01422 70.7,0.1 177.8x143.7;KOR-D-01405 400.0,300.0 204.8x151.3: sends" }, seen);
    }

    /// <summary>Review 6085: a tick made in the main window while Add to set is reading and saving waits for it: the sheet saved is the one
    /// sent, the detail goes on after, and the sheet then reads as changed since the save.</summary>
    [Fact]
    public void A_tick_during_Add_to_set_waits_for_the_save()
    {
        var seen = Run(() =>
        {
            var session = new DetailsBrowserSession();
            var world = new World(canPublish: false, canContribute: true, session: session);
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            world.Add(0);
            world.Click(w.SkipNotesButton);
            world.SetReadGate = new TaskCompletionSource();
            world.RaiseClick(w.SaveToProjectButton);
            session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = "KOR-D-01004", Title = "Detail 4" }, true);
            var during = string.Join(" ", w.CanvasPlacements().Select(p => p.DetailNumber));
            world.SetReadGate.SetResult();
            world.Settle();
            return new List<string>
            {
                $"during the save: [{during}]",
                $"saved [{string.Join(" ", world.Saves.Last().Placements.Select(p => p.DetailNumber))}], sheet now [{string.Join(" ", w.CanvasPlacements().Select(p => p.DetailNumber))}], {world.Guide()}",
            };
        });
        Assert.Equal(new[]
        {
            "during the save: [KOR-D-01001]",
            "saved [KOR-D-01001], sheet now [KOR-D-01001 KOR-D-01004], Save>SaveToProjectButton",
        }, seen);
    }

    /// <summary>Cleanup row 36 (22 Dec): Edit sheet on a JOB sheet read from a database that holds no job titles (before db 213) says so
    /// at the end of the status line, once; from a database that holds them the line is as it was. Pictured at 1366 and at the smallest
    /// window (%TEMP%\kor-compose-guide\edit-sheet-no-job-titles-*.png). Covers: the Edit sheet path and the note's exact words.
    /// Does not cover: an office sheet (ProjectSetTests: the note is null for it), nor the note on Use on this job or Add to set.
    /// A same-class fault it would NOT catch: another path that opens a job sheet and does not say it.</summary>
    [Fact]
    public void Edit_sheet_says_when_this_database_holds_no_job_titles()
    {
        Directory.CreateDirectory(Pictures);
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            world.SeedJobSet();
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Enter(w.ProjectNumberBox);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            var log = new List<string> { "held: " + w.SummaryText.Text };
            world.JobTitlesStored = false;
            world.Click(w.OpenSetSheetButton);
            log.Add("not held: " + w.SummaryText.Text);
            log.AddRange(world.Arrange(Laptop, Path.Combine(Pictures, "edit-sheet-no-job-titles-1366.png")).Select(f => "1366: " + f));
            log.AddRange(world.Arrange(Smallest, Path.Combine(Pictures, "edit-sheet-no-job-titles-min.png")).Select(f => "min: " + f));
            return log;
        });
        Assert.Equal(new[]
        {
            "held: Opened \"Foundations\" of Typical details: 2 details. Update in set replaces this sheet.",
            "not held: Opened \"Foundations\" of Typical details: 2 details. Update in set replaces this sheet. " + ProjectSetContent.JobTitlesNotHeld,
        }, seen);
    }

    /// <summary>Review 6106 (row 10472): the step bar and the folded job set. Job clicked while Find details is shown opens the job set and
    /// puts the cursor's target in it; Add details clicked while the set is open shows Find details again; with nothing on the sheet the
    /// sheet's tools (Fit layout, Create PDF sheet) are greyed and say why.</summary>
    [Fact]
    public void The_step_bar_opens_and_closes_the_job_set_and_empty_sheet_tools_say_why()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            string Shown() => $"set {w.JobSetOverlay.Visibility}, find {w.FindGroup.Visibility}";
            var log = new List<string> { $"details step: {Shown()}" };
            w.GoToStep(ComposeStep.Job);
            log.Add($"Job clicked: {Shown()}");
            w.GoToStep(ComposeStep.Details);
            log.Add($"Add details clicked: {Shown()}");
            log.Add($"empty: fit {w.FitLayoutButton.IsEnabled} [{w.FitLayoutButton.ToolTip}], "
                + $"pdf {w.CreatePdfSheetButton.IsEnabled} [{w.CreatePdfSheetButton.ToolTip}]");
            world.Add(0);
            log.Add($"one detail: fit {w.FitLayoutButton.IsEnabled}, pdf {w.CreatePdfSheetButton.IsEnabled}");
            return log;
        });
        Assert.Equal(new[]
        {
            "details step: set Collapsed, find Visible",
            "Job clicked: set Visible, find Collapsed",
            "Add details clicked: set Collapsed, find Visible",
            "empty: fit False [No detail on this sheet to arrange.], pdf False [Create PDF sheet needs a detail on the sheet.]",
            "one detail: fit True, pdf True",
        }, seen);
    }


    /// <summary>Review 6078: a second Add to set click while the job's sets are still being read saves nothing more; the job's own "Details"
    /// set, reused, keeps its instructions unless the person says yes to replacing them with the ones typed.</summary>
    [Fact]
    public void A_second_click_saves_once_and_a_reused_sets_instructions_are_replaced_only_on_a_yes()
    {
        var seen = Run(() =>
        {
            var log = new List<string>();
            foreach (var answer in new[] { false, true })
            {
                var world = new World(canPublish: false, canContribute: true);
                var w = world.Window;
                world.Type(w.ProjectNumberBox, "31180-01");
                world.Leave(w.ProjectNumberBox);
                world.Type(w.SheetNameBox, "Foundations");
                world.Leave(w.SheetNameBox);
                world.Add(0);
                world.Click(w.SkipNotesButton);
                world.Click(w.SaveToProjectButton); // makes "Details", with no instructions
                world.Click(w.NewSetSheetButton);
                w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last(); // "New set…": the next save reuses Details
                w.ProjectInstructionsBox.Text = "Use 25 MPa";
                world.Type(w.SheetNameBox, "Walls");
                world.Leave(w.SheetNameBox);
                world.Add(1);
                world.Click(w.SkipNotesButton);
                world.AskAnswer = answer;
                var saves = world.Saves.Count;
                world.SetReadGate = new TaskCompletionSource();
                world.RaiseClick(w.SaveToProjectButton);
                world.RaiseClick(w.SaveToProjectButton); // the second click, while the first is reading the sets
                world.SetReadGate.SetResult();
                world.Settle();
                log.Add($"answer {answer}: saves {world.Saves.Count - saves}, {world.SetsOf("31180-01")}, asked {world.Asked.Count(q => q.Contains("Save your general project instructions"))}, "
                    + $"instructions [{w.SetCombo.Items.OfType<ProjectSetRow>().Single().Instructions}], then {world.Guide()}");
            }

            return log;
        });
        Assert.Equal(new[]
        {
            "answer False: saves 1, Details: Foundations (KOR-D-01001), Walls (KOR-D-01002), asked 1, instructions [], then Pdf>CombinePdfButton",
            "answer True: saves 1, Details: Foundations (KOR-D-01001), Walls (KOR-D-01002), asked 1, instructions [Use 25 MPa], then Pdf>CombinePdfButton",
        }, seen);
    }

    /// <summary>Row 10472 (Ian 22 Dec #159021, Griffin 3.3): every detail on a JOB sheet has the number of its place in the list - adding,
    /// removing and moving renumber; the tag on the sheet shows that number and the list keeps the KOR number beside it; a title typed
    /// for the job is sent with the placement (empty or the master's own = none), makes the saved sheet "changed", and is read back on
    /// reopening with the numbers in the saved order; an office sheet is not numbered and takes no title; and a database that kept no
    /// title says so.
    /// COMPARES: SheetNumberText, TagText and ShownTitle of every row; the jobTitle of every placement sent; the guide's step.
    /// DOES NOT: read the database (ProjectSetTests' live test does), draw the tag (the render test), or run a real double-click.
    /// Same-class fault it would miss: a second list of the same placements that numbered them by something other than list order.</summary>
    [Fact]
    public void A_job_sheets_details_are_numbered_in_list_order_and_take_a_title_for_the_job()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            var log = new List<string>();
            string Rows() => string.Join(" | ", w.PlacementsGrid.Items.Cast<object>().Select(r =>
                $"{World.Of(r, "SheetNumberText")} {World.Of(r, "DetailNumber")} tag {World.Of(r, "TagText")} [{World.Of(r, "ShownTitle")}]"));
            for (var i = 0; i < 3; i++) world.Add(i);
            log.Add("added: " + Rows());
            w.MovePlacement(0, 2);
            log.Add("moved: " + Rows());
            world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[0]!);
            log.Add("removed: " + Rows());
            log.Add($"columns: No. {w.SheetNumberColumn.Visibility}, title read-only {w.TitleColumn.IsReadOnly}");

            world.Title(1, "  FOOTING AT GRID A  ");
            world.Title(0, "Detail 3"); // the master's own words: no job title
            log.Add("titled: " + Rows());
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Type(w.SheetNameBox, "Numbers");
            world.Leave(w.SheetNameBox);
            world.Click(w.SkipNotesButton);
            world.Click(w.SaveToProjectButton);
            log.Add("sent: " + string.Join(" | ", world.Saves.Last().Placements.Select(p => $"{p.DetailNumber} [{p.JobTitle ?? "null"}]")) + $"; told {world.Told.Count}; {world.Guide()}");
            world.Title(0, "SLAB EDGE");
            log.Add("retitled after the save: " + world.Guide());
            world.Click(w.SaveToProjectButton);
            world.Title(0, "");
            log.Add("cleared: " + Rows() + "; " + world.Guide());
            world.Click(w.SaveToProjectButton);
            log.Add("sent: " + string.Join(" | ", world.Saves.Last().Placements.Select(p => $"{p.DetailNumber} [{p.JobTitle ?? "null"}]")));

            // Reopened: the numbers in the stored order, the title on its own detail.
            world.Click(w.NewSetSheetButton);
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.OpenSetSheetButton);
            log.Add("reopened: " + Rows());

            // A title too long to keep is refused here, before the database.
            world.Title(0, new string('x', 401));
            log.Add("401 characters: " + world.SaveRefusal());
            world.Title(0, "");

            // A database from before db 213 keeps no title and its result says nothing of them: the person is told.
            world.KeepsJobTitles = false;
            world.Title(0, "KEPT NOWHERE");
            world.Click(w.SaveToProjectButton);
            log.Add("before 213: " + world.Told.Last());

            // An office standard sheet: not numbered, no title of its own, the KOR number in the tag.
            var office = new World(canPublish: true, canContribute: true);
            office.Window.OfficeSetsCheckBox.IsChecked = true;
            office.Click(office.Window.FindSetsButton);
            office.Window.SetSheetsList.SelectedIndex = 0;
            office.Click(office.Window.OpenSetSheetButton);
            var first = office.Window.PlacementsGrid.Items[0]!;
            log.Add($"office: No. {office.Window.SheetNumberColumn.Visibility}, title read-only {office.Window.TitleColumn.IsReadOnly}, "
                + $"number [{World.Of(first, "SheetNumberText")}] tag {World.Of(first, "TagText")}");
            // Review 6416: the office set's own Instructions are in the hidden box while its sheet is open; the sheet's own PDF is still one
            // page with no job note - built by the window's Create PDF code.
            office.Window.ProjectInstructionsBox.Text = "The office standard sheets of this collection.";
            var officeSpec = office.Window.BuildCanvasPdfSpecAsync(DateTime.UtcNow);
            office.Pump(officeSpec);
            using (var officePdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.Build(officeSpec.Result)))
                log.Add($"office pdf: {officePdf.NumberOfPages} page, instruction pages {CustomPdfSheetComposer.PrintsInstructionPages(officeSpec.Result)}, "
                    + $"numbered {officeSpec.Result.Placements.Count(p => p.SheetDetailNumber is not null)} of {officeSpec.Result.Placements.Count}");
            return log;
        });
        Assert.Equal(new[]
        {
            "added: 1 KOR-D-01001 tag 1 [Detail 1] | 2 KOR-D-01002 tag 2 [Detail 2] | 3 KOR-D-01003 tag 3 [Detail 3]",
            "moved: 1 KOR-D-01002 tag 1 [Detail 2] | 2 KOR-D-01003 tag 2 [Detail 3] | 3 KOR-D-01001 tag 3 [Detail 1]",
            "removed: 1 KOR-D-01003 tag 1 [Detail 3] | 2 KOR-D-01001 tag 2 [Detail 1]",
            "columns: No. Visible, title read-only False",
            "titled: 1 KOR-D-01003 tag 1 [Detail 3] | 2 KOR-D-01001 tag 2 [FOOTING AT GRID A]",
            "sent: KOR-D-01003 [null] | KOR-D-01001 [FOOTING AT GRID A]; told 0; Pdf>CombinePdfButton",
            "retitled after the save: Save>SaveToProjectButton",
            "cleared: 1 KOR-D-01003 tag 1 [Detail 3] | 2 KOR-D-01001 tag 2 [FOOTING AT GRID A]; Save>SaveToProjectButton",
            "sent: KOR-D-01003 [null] | KOR-D-01001 [FOOTING AT GRID A]",
            "reopened: 1 KOR-D-01003 tag 1 [KOR-D-01003] | 2 KOR-D-01001 tag 2 [FOOTING AT GRID A]",
            "401 characters: KOR-D-01003: the title for this job is longer than 400 characters, the most a project sheet keeps.",
            "before 213: The sheet is saved, but its 2 job titles were not: this database does not hold job titles yet. They are still on the canvas, and Create PDF sheet prints them. Tell the Standard Details gatekeeper.",
            "office: No. Collapsed, title read-only True, number [] tag KOR-D-01315",
            "office pdf: 1 page, instruction pages False, numbered 0 of 3",
        }, seen);
    }

    /// <summary>Row 10472's rulings, pictured to be LOOKED at (lanes/2026-12-22): four real details on a job sheet, numbered, one titled for
    /// the job, at three screen sizes with the shared layout check (nothing cut or covered); then the PDF of that canvas, built by the
    /// window's own Create PDF code - refused with no Project #, then as a job sheet with a typed note - and read back as text: every number the
    /// list shows is under its detail's KOR number in the PDF, in the same order. Passes doing nothing where the app is not installed.</summary>
    [Fact]
    public void The_numbers_the_job_title_and_the_pdf_are_pictured_and_the_pdf_matches_the_list()
    {
        if (!File.Exists(StandardDetailsLiveRenderTests.InstalledConfig)) return;
        Directory.CreateDirectory(Pictures);
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true, live: true);
            var w = world.Window;
            var found = new List<string>();
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            foreach (var number in new[] { "01287", "01300", "01004", "01014" })
            {
                world.Search(number);
                world.Add(0);
            }

            w.MovePlacement(3, 0);
            world.Title(1, "FOOTING AT GRID A - JOB TITLE");
            world.Note(1, "Bars to suit the schedule.");
            foreach (var (screen, label) in new[] { (Laptop, "1366"), (Scaled125, "1920at125"), (Smallest, "min") })
                found.AddRange(world.Arrange(screen, Path.Combine(Pictures, $"rulings-numbers-{label}.png")).Select(f => $"{label}: {f}"));

            var list = w.PlacementsGrid.Items.Cast<object>().Select(r => $"{World.Of(r, "SheetNumberText")} {World.Of(r, "DetailNumber")}").ToList();
            // No Project #: no PDF (Ian 22 Dec, Griffin 3.1 - the one-off sheet is gone); with it, the job's PDF.
            w.ProjectNumberBox.Text = "";
            var refused = w.BuildCanvasPdfSpecAsync(DateTime.UtcNow);
            world.Pump(refused);
            if ((refused.Exception?.InnerException as InvalidOperationException)?.Message != CustomPdfSheetComposer.ProjectNumberFirst) found.Add("a sheet with no Project # was not refused");
            {
                var (job, name) = ("31180-01", "rulings-job.pdf");
                w.ProjectNumberBox.Text = job;
                var build = w.BuildCanvasPdfSpecAsync(new DateTime(2026, 12, 22, 18, 0, 0, DateTimeKind.Utc));
                world.Pump(build);
                var result = CustomPdfSheetComposer.BuildWithReport(build.Result);
                found.AddRange(result.ArtIssues.Select(i => $"{name}: {i.DetailNumber} {i.Reason}"));
                File.WriteAllBytes(Path.Combine(Pictures, name), result.Pdf);
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
                var pages = string.Join(" ", Enumerable.Range(2, pdf.NumberOfPages - 1).SelectMany(n => pdf.GetPage(n).GetWords()).Select(x => x.Text));
                var printed = list.Select(x => pages.IndexOf(x.Replace(" ", ". "), StringComparison.Ordinal)).ToList();
                if (printed.Any(i => i < 0) || !printed.SequenceEqual(printed.OrderBy(i => i))) found.Add($"{name}: the instruction pages do not list {string.Join(", ", list)} in that order");
                var sheet = string.Join(" ", pdf.GetPage(1).GetWords().Select(x => x.Text));
                foreach (var kor in list.Select(x => x.Split(' ')[1])) if (!sheet.Contains(kor)) found.Add($"{name}: {kor} is not on the sheet");
                if (!sheet.Contains("FOOTING AT GRID A - JOB TITLE")) found.Add($"{name}: the job title is not on the sheet");
                if (!pages.Contains("Bars to suit the schedule.")) found.Add($"{name}: the typed note is not printed");
            }

            found.Add("list: " + string.Join(", ", list));
            return found;
        });
        Assert.True(seen.Count == 1 && seen[0] == "list: 1 KOR-D-01014, 2 KOR-D-01287, 3 KOR-D-01300, 4 KOR-D-01004", string.Join(Environment.NewLine, seen));
    }

    /// <summary>Cold look 22 Dec: a title is edited for the job only when asked for - a double-click or F2 - not by a second single click
    /// on the cell a row is dragged by, nor by a key typed on it. No event at all is F2 (DataGrid.BeginEditCommand) or a BeginEdit call.
    /// DOES NOT raise a real F2 or double-click on the grid: it holds the rule the handler applies, not WPF's routing to it.</summary>
    [Fact]
    public void A_title_is_edited_only_on_a_double_click_or_F2()
    {
        var seen = Run(() =>
        {
            using var source = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "", IntPtr.Zero);
            MouseButtonEventArgs Click(int count)
            {
                var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
                typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(e, count);
                return e;
            }

            return new List<string>
            {
                $"single {SheetComposerWindow.TitleEditAsked(Click(1))}", $"double {SheetComposerWindow.TitleEditAsked(Click(2))}",
                $"F2 {SheetComposerWindow.TitleEditAsked(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F2) { RoutedEvent = Keyboard.KeyDownEvent })}",
                $"a letter {SheetComposerWindow.TitleEditAsked(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.A) { RoutedEvent = Keyboard.KeyDownEvent })}",
                $"typed text {SheetComposerWindow.TitleEditAsked(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, null, "x")) { RoutedEvent = TextCompositionManager.TextInputEvent })}",
                $"none {SheetComposerWindow.TitleEditAsked(null)}",
            };
        });
        Assert.Equal(new[] { "single False", "double True", "F2 True", "a letter False", "typed text False", "none True" }, seen);
    }

    /// <summary>Ledger row 37 (reviews 6107, 6416): the same rule through the grid's OWN routing, on a window that is shown - a real F2 key
    /// event and a real typed letter raised on the Title cell, which DataGrid turns into BeginningEdit itself, and a mouse-down handed to
    /// the grid's BeginEdit as DataGridCell hands it for the cell in focus. F2 opens the title; a typed letter does not; a single click
    /// does not; a double-click does.
    /// Does not cover: the pointer and the keyboard themselves (the events are raised on the cell, not sent by Windows), nor a row
    /// dragged by the mouse (DragDrop.DoDragDrop runs its own loop: a hand check at the re-walk). Since 22 Dec no test window may take
    /// the keyboard (TestWindows), so it no longer covers WPF's own step from a mouse-down on the cell that HOLDS the keyboard focus to
    /// BeginEdit (DataGridCell's, not ours): the mouse-down goes to PlacementsGrid.BeginEdit directly, and the window is off the screen.
    /// A same-class fault it would NOT catch: another column given the same rule by mistake (only Title and Project changes are tried).</summary>
    [Fact]
    public void F2_and_a_double_click_open_a_title_on_the_grid_itself_and_a_letter_or_one_click_do_not()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            var log = new List<string>();
            (w.Left, w.Top, w.WindowStartupLocation, w.ShowInTaskbar) = (TestWindows.OffScreen, TestWindows.OffScreen, WindowStartupLocation.Manual, false);
            using var source = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "", IntPtr.Zero);
            try
            {
                w.Show();
                World.Pump(() => w.IsLoaded);
                world.Settle();
                world.Add(0);
                world.Add(1);
                w.UpdateLayout();
                var item = w.PlacementsGrid.Items[0]!;
                DataGridCell Cell(DataGridColumn column)
                {
                    w.PlacementsGrid.ScrollIntoView(item, column);
                    w.UpdateLayout();
                    return (DataGridCell)column.GetCellContent(item).Parent;
                }

                void On(DataGridColumn column)
                {
                    w.PlacementsGrid.CancelEdit(DataGridEditingUnit.Row);
                    w.PlacementsGrid.SelectedItem = item;
                    w.PlacementsGrid.CurrentCell = new DataGridCellInfo(item, column);
                }

                MouseButtonEventArgs Down(int clicks)
                {
                    var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
                    typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(e, clicks);
                    return e;
                }

                On(w.TitleColumn);
                Cell(w.TitleColumn).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F2) { RoutedEvent = Keyboard.KeyDownEvent });
                log.Add($"F2 on a title: editing {Cell(w.TitleColumn).IsEditing}");

                On(w.TitleColumn);
                Cell(w.TitleColumn).RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, Cell(w.TitleColumn), "x")) { RoutedEvent = TextCompositionManager.TextInputEvent });
                log.Add($"a letter on a title: editing {Cell(w.TitleColumn).IsEditing}, title {World.Of(item, "ShownTitle")}");

                On(w.ProjectChangesColumn);
                Cell(w.ProjectChangesColumn).RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, Cell(w.ProjectChangesColumn), "x")) { RoutedEvent = TextCompositionManager.TextInputEvent });
                log.Add($"a letter on Project changes: editing {Cell(w.ProjectChangesColumn).IsEditing}"); // the rule is the Title column's only

                // The mouse: DataGrid begins an edit from a mouse-down on the cell that holds the keyboard focus by handing the event to
                // its BeginEdit. No test window takes the keyboard, so the event is handed over here.
                On(w.TitleColumn);
                w.PlacementsGrid.BeginEdit(Down(1));
                log.Add($"one click on it: editing {Cell(w.TitleColumn).IsEditing}");
                On(w.TitleColumn);
                w.PlacementsGrid.BeginEdit(Down(2));
                log.Add($"a double-click on it: editing {Cell(w.TitleColumn).IsEditing}");
            }
            finally
            {
                world.AskAnswer = true;
                w.Close();
            }

            return log;
        });
        Assert.Equal(new[]
        {
            "F2 on a title: editing True",
            "a letter on a title: editing False, title Detail 1",
            "a letter on Project changes: editing True",
            "one click on it: editing False",
            "a double-click on it: editing True",
        }, seen);
    }

    /// <summary>Griffin 1.2 / 3.3 (row 10472): the x on a row takes THAT detail off (not the selected one) and moves nothing else; dragging a row
    /// changes the order, which is the order Add to set stores; the room sign says whether Add will find room, before Add is clicked.</summary>
    [Fact]
    public void A_rows_x_removes_it_the_order_is_stored_and_the_room_sign_tells_the_truth()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            var log = new List<string> { $"empty [{w.RoomText.Text}]" };
            for (var i = 0; i < 4; i++) world.Add(i);
            log.Add($"four [{w.RoomText.Text}]");
            var before = world.Layout().Split(';');
            w.PlacementsGrid.SelectedIndex = 0;
            world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[2]!);
            log.Add($"x on the third: others unmoved {world.Layout() == string.Join(";", before.Where((_, i) => i != 2))}, {w.SummaryText.Text}");

            w.MovePlacement(0, 2);
            log.Add($"moved: {string.Join(" ", w.CanvasPlacements().Select(p => p.DetailNumber))} {w.SummaryText.Text} layout kept {world.Layout().Split(';').OrderBy(x => x).SequenceEqual(before.Where((_, i) => i != 2).OrderBy(x => x))}");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Type(w.SheetNameBox, "Order");
            world.Leave(w.SheetNameBox);
            world.Click(w.SkipNotesButton);
            world.Click(w.SaveToProjectButton);
            log.Add($"stored {string.Join(" ", world.Saves.Last().Placements.Select(p => p.DetailNumber))}");
            w.MovePlacement(2, 0);
            log.Add($"moved after save: {world.Guide()}");

            // One detail placed by hand fills the sheet: the sign says there is no room, and Add agrees.
            var full = new World(canPublish: false, canContribute: true);
            full.Add(0);
            log.Add($"one [{full.Window.RoomText.Text}]");
            full.ByHand("drag");
            full.DragEnds();
            log.Add($"by hand [{full.Window.RoomText.Text}]");
            full.TryAdd(1);
            log.Add($"Add says: {string.Join("|", full.Told)}");
            return log;
        });
        Assert.Equal(new[]
        {
            "empty []",
            "four [✓ Room for another]",
            "x on the third: others unmoved True, Took KOR-D-01003 off this sheet.",
            "moved: KOR-D-01002 KOR-D-01004 KOR-D-01001 Moved KOR-D-01001 to place 3 of 3. layout kept True",
            "stored KOR-D-01002 KOR-D-01004 KOR-D-01001",
            "moved after save: Save>SaveToProjectButton",
            "one [✓ Room for another]",
            "by hand [✕ Sheet full]",
            "Add says: This sheet has no free space for that drawing. Click Fit layout to make room, then add it again, or start a new sheet.",
        }, seen);
    }

    /// <summary>Griffin 1.2 (row 10472), his key workflow: an office standard sheet copied for a job. The copy keeps the office layout (overlaps
    /// included: they are the master's), a detail can be taken off and another added, and Add to set adds a NEW sheet to the job's set. The
    /// office set's rows - every sheet, box and version - are byte for byte as before, and no save names an office set or sheet. The x on a
    /// sheet's row then takes it out of the job's set. Not covered: the real database's procedures (the saves are stood in for here).</summary>
    [Fact]
    public void Use_on_this_job_copies_an_office_sheet_into_the_jobs_set_and_leaves_the_office_sheet_alone()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            world.SeedOfficeOverlapSheet();
            var w = world.Window;
            var office = world.OfficeRecord();
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);

            var copy = w.UseOfficeSheetAsync("Concrete tower - D", "D1.08");
            world.Pump(copy);
            var log = new List<string>
            {
                $"copied {copy.Result}: {w.SheetNameBox.Text}, {world.Layout()}, room [{w.RoomText.Text}]",
                $"overlaps kept: {world.SaveRefusal() ?? "sends"}",
            };
            Directory.CreateDirectory(Pictures);
            log.AddRange(world.Arrange(Laptop, Path.Combine(Pictures, "use-on-job-copy-1366.png")));
            world.MoveFirstTo("260"); // KOR-D-01315 moved, still over KOR-D-01422: a move is checked
            log.Add($"moved onto the other: {world.SaveRefusal()}");
            world.MoveFirstTo("200"); // back where it was copied
            log.Add($"back: {world.SaveRefusal() ?? "sends"}");

            world.ClickRowButton("RemovePlacementRow_Click", w.PlacementsGrid.Items[1]!); // x on KOR-D-01422
            world.Add(4);
            world.Click(w.SkipNotesButton);
            world.Click(w.SaveToProjectButton);
            var saved = world.Saves.Last();
            log.Add($"saved new sheet {saved.ProjectSheetId is null}, {saved.SheetName} {saved.WidthMm}x{saved.HeightMm}: {string.Join(" ", saved.Placements.Select(p => p.DetailNumber))}");
            log.Add(world.SetsOf("31180-01"));
            log.Add($"office unchanged {world.OfficeRecord() == office}");
            log.AddRange(world.Arrange(Laptop, Path.Combine(Pictures, "use-on-job-saved-1366.png")));

            // The x on the job's sheet row: out of the job's set (Remove sheet's path), after a yes.
            world.ClickRowButton("RemoveSheetRow_Click", w.SetSheetsList.Items[0]!);
            log.Add($"{string.Join("|", world.Asked.Where(q => q.StartsWith("Take", StringComparison.Ordinal)))} -> removed {world.Removed.Count}, {world.SetsOf("31180-01")}, office unchanged {world.OfficeRecord() == office}");

            // A number the office sets do not hold: said, and nothing on the canvas changes.
            var before = world.Layout();
            var missing = w.UseOfficeSheetAsync("Concrete tower - D", "D9.99");
            world.Pump(missing);
            log.Add($"missing {missing.Result}: {world.Told.Last()} canvas kept {world.Layout() == before}");
            return log;
        });
        Assert.Equal(new[]
        {
            "copied True: OVERLAPS, KOR-D-01315 100.0,100.0 300.0x200.0;KOR-D-01422 350.0,150.0 200.0x150.0, room [✓ Room for another]",
            "overlaps kept: sends",
            "moved onto the other: KOR-D-01422 overlaps KOR-D-01315. Separate the drawings before creating the project PDF.",
            "back: sends",
            "saved new sheet True, OVERLAPS 1099.4x609.6: KOR-D-01315 KOR-D-01005",
            "Details: OVERLAPS (KOR-D-01315 KOR-D-01005)",
            "office unchanged True",
            "Take \"OVERLAPS\" out of Details? It stays in the record but is no longer printed. -> removed 1, Details: , office unchanged True",
            "missing False: D9.99 (Concrete tower - D) is not among the office standard sheets kept in KorStandards, so there is no layout to copy. Compose the job's sheet with Add instead. canvas kept True",
        }, seen);
    }

    /// <summary>Griffin 3.2-2 (row 10472, the final walk's one FAIL: "do not force the composition window to remain the topmost window"):
    /// opened beside a main window, the composer is a window of its own - no owner in WPF or in Windows (an owned window is always drawn
    /// over its owner), not topmost, on the taskbar - placed over the main window; closing the main window asks about unsaved work first
    /// (a no keeps both open) and then closes the composer with it. Covers: the owner (both kinds), topmost, the taskbar flag, the place,
    /// the question and both answers; that Windows lets the main window over the composer (its order of windows, read with GetWindow).
    /// Does not cover: the two windows as a person sees them (which is in front is Windows' doing, not drawn by a render), or a main
    /// window on a second screen. Since 22 Dec both windows are on a pretend screen far off the desktop (PretendWorkArea) and neither
    /// takes the keyboard, so it no longer covers: WPF's own CenterOwner placing on a real screen (the place checked is CentredOver's
    /// arithmetic), or the main window being ACTIVATED over the composer (it is put on top without the keyboard).
    /// A same-class fault it would NOT catch: a later change that makes the composer Topmost only while it is active.</summary>
    [Fact]
    public void Compose_Sheet_is_a_window_of_its_own_that_can_go_behind_the_main_window_and_closes_with_it()
    {
        var seen = Run(() =>
        {
            var host = new Window { Left = FarScreen.Left + 80, Top = FarScreen.Top + 60, Width = 700, Height = 500, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Title = "main" };
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            bool hostClosed = false, composerClosed = false;
            host.Closed += (_, _) => hostClosed = true;
            w.Closed += (_, _) => composerClosed = true;
            var log = new List<string>();
            try
            {
                host.Show();
                w.PretendWorkArea = FarScreen;
                w.ShowBeside(host);
                World.Pump(() => w.IsLoaded);
                var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                log.Add($"owner {(w.Owner is null ? "none" : "main")}, in Windows {(GetWindow(handle, 4 /* GW_OWNER */) == IntPtr.Zero ? "none" : "owned")}, main owns {host.OwnedWindows.Count}, topmost {w.Topmost}, taskbar {w.ShowInTaskbar}");
                // Over the main window: the main window's middle is inside it (it is the larger, and is kept within the screen).
                var middle = new Point(host.Left + host.Width / 2, host.Top + host.Height / 2);
                log.Add($"over the main window {new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight).Contains(middle)}");
                // The main window is put in front, without the keyboard (no test window takes it): Windows lets it over the composer,
                // which it never does for a window the main window owns; the composer stays open, neither closed nor minimised.
                var hostHandle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                SetWindowPos(hostHandle, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, 0x0013 /* SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE */);
                var under = hostHandle;
                for (var n = 0; n < 10000 && under != IntPtr.Zero && under != handle; n++) under = GetWindow(under, 2 /* GW_HWNDNEXT */);
                log.Add($"main in front: over the composer {under == handle}, composer open {w.IsVisible}, {w.WindowState}");

                world.Add(0); // unsaved work on the canvas
                world.AskAnswer = false;
                host.Close();
                log.Add($"no: asked {world.Asked.Count(q => q == SheetComposerWindow.CloseWithUnsavedWork)}, main open {!hostClosed}, composer open {!composerClosed}");
                world.AskAnswer = true;
                host.Close();
                log.Add($"yes: asked {world.Asked.Count(q => q == SheetComposerWindow.CloseWithUnsavedWork)}, main open {!hostClosed}, composer open {!composerClosed}");
            }
            finally
            {
                world.AskAnswer = true;
                if (!composerClosed) w.Close();
                if (!hostClosed) host.Close();
            }

            return log;
        });
        Assert.Equal(new[]
        {
            "owner none, in Windows none, main owns 0, topmost False, taskbar True",
            "over the main window True",
            "main in front: over the composer True, composer open True, Normal",
            "no: asked 1, main open True, composer open True",
            "yes: asked 2, main open False, composer open False",
        }, seen);
    }

    /// <summary>Ledger row 32 (reviews 6208-6209, found by reading): in the app the Standard Details window is OWNED by the Home window
    /// (HomeWindow.OpenStandardDetails_Click), and WPF closes an owned window without heeding its Closing's Cancel. So closing Home asked
    /// about the unsaved sheet, ignored a "no", and the sheet was lost. Now the question is asked as HOME starts to close, where a no is
    /// heeded: all three windows stay open and the sheet is still on the canvas; a yes closes them all, asked once.
    /// Covers: one window owning the main window, closed by its own Close (the x, Alt+F4). Does not cover: Application.Shutdown or the
    /// end of the Windows session (WPF heeds no Cancel there). A same-class fault it would NOT catch: a main window given its owner only
    /// AFTER Compose Sheet was opened (the owners are read when it opens).</summary>
    [Fact]
    public void Closing_the_window_that_owns_the_main_window_keeps_an_unsaved_sheet_on_a_no()
    {
        var seen = Run(() =>
        {
            var home = new Window { Left = FarScreen.Left + 60, Top = FarScreen.Top + 40, Width = 500, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Title = "home" };
            var host = new Window { Left = FarScreen.Left + 80, Top = FarScreen.Top + 60, Width = 700, Height = 500, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Title = "main" };
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            bool homeClosed = false, hostClosed = false, composerClosed = false;
            home.Closed += (_, _) => homeClosed = true;
            host.Closed += (_, _) => hostClosed = true;
            w.Closed += (_, _) => composerClosed = true;
            var log = new List<string>();
            string Open() => $"home open {!homeClosed}, main open {!hostClosed}, composer open {!composerClosed}, on the sheet {w.PlacementsGrid.Items.Count}";
            int Asked() => world.Asked.Count(q => q == SheetComposerWindow.CloseWithUnsavedWork);
            try
            {
                home.Show();
                host.Owner = home; // as HomeWindow opens the Standard Details window
                host.Show();
                w.PretendWorkArea = FarScreen;
                w.ShowBeside(host);
                World.Pump(() => w.IsLoaded);
                world.Add(0); // unsaved work on the canvas
                world.AskAnswer = false;
                home.Close();
                log.Add($"no: asked {Asked()}, {Open()}");
                home.Close(); // a no is not remembered: asked again
                log.Add($"no again: asked {Asked()}, {Open()}");
                world.AskAnswer = true;
                home.Close();
                log.Add($"yes: asked {Asked()}, {Open()}");
            }
            finally
            {
                world.AskAnswer = true;
                if (!composerClosed) w.Close();
                if (!hostClosed) host.Close();
                if (!homeClosed) home.Close();
            }

            return log;
        });
        Assert.Equal(new[]
        {
            "no: asked 1, home open True, main open True, composer open True, on the sheet 1",
            "no again: asked 2, home open True, main open True, composer open True, on the sheet 1",
            "yes: asked 3, home open False, main open False, composer open False, on the sheet 1",
        }, seen);
    }

    // ------------------------------------------------------------------ the cleanup before V42 (ledger rows 23-31, 37; 22 Dec)

    /// <summary>Ledger rows 25, 26, 27 (reviews 6103-6106): the job set stays open or shut as the person put it, until the step moves on.
    /// 26: Add details clicked while the job set is open and a row is already picked (the step's control is then Add, not the list) left
    /// Find details hidden. 27: with the remembered step gone stale (a field emptied and not yet left) the first click on a job-set step
    /// did nothing. 25: "New set…" picked in the open job set shut it before a name could be typed.
    /// Does not cover: where the cursor lands (the window is not shown). A same-class fault it would NOT catch: another control inside
    /// the job set whose use moves the step on (the office switch, say).</summary>
    [Fact]
    public void The_job_set_stays_as_the_person_put_it_until_the_step_moves_on()
    {
        var seen = Run(() =>
        {
            static string Shown(SheetComposerWindow x) => $"set {x.JobSetOverlay.Visibility}, find {x.FindGroup.Visibility}";
            var log = new List<string>();
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            world.Type(w.SheetNameBox, "Foundations");
            world.Leave(w.SheetNameBox);
            w.DetailsGrid.SelectedIndex = 0; // a row picked: the Details step's control is Add
            w.GoToStep(ComposeStep.Job);
            log.Add($"26 a row picked, Job clicked: {Shown(w)}");
            w.GoToStep(ComposeStep.Details);
            log.Add($"26 Add details clicked: {world.Guide()}, {Shown(w)}");

            world.TypeOver(w.SheetNameBox, ""); // emptied and not left: the step is Name now, the guide still drawn for Details
            w.GoToStep(ComposeStep.Job);
            log.Add($"27 a stale step, Job clicked once: {Shown(w)}");
            world.Leave(w.SheetNameBox);
            log.Add($"27 the field left: {world.Guide()}, {Shown(w)}");

            var saved = new World(canPublish: false, canContribute: true);
            var s = saved.Window;
            saved.SeedJobSet();
            saved.Type(s.ProjectNumberBox, "31180-01");
            saved.Enter(s.ProjectNumberBox);
            log.Add($"25 a saved set listed: {saved.Guide()}, {Shown(s)}, {s.JobSetFoldButton.Content}");
            s.SetCombo.SelectedItem = s.SetCombo.Items.Cast<object>().Last(); // "New set…"
            saved.Settle();
            log.Add($"25 New set picked: {saved.Guide()}, {Shown(s)}, name box {s.NewSetNameBox.Visibility}");
            saved.Type(s.NewSetNameBox, "Stairs");
            saved.Leave(s.NewSetNameBox);
            log.Add($"25 named: {Shown(s)}, {s.JobSetLine()}");
            saved.Type(s.SheetNameBox, "Stair details");
            saved.Leave(s.SheetNameBox);
            log.Add($"25 the sheet named: {saved.Guide()}, {Shown(s)}, {s.JobSetFoldButton.Content}");
            return log;
        });
        Assert.Equal(new[]
        {
            "26 a row picked, Job clicked: set Visible, find Collapsed",
            "26 Add details clicked: Details>AddButton, set Collapsed, find Visible",
            "27 a stale step, Job clicked once: set Visible, find Collapsed",
            "27 the field left: Name>SheetNameBox, set Visible, find Collapsed",
            "25 a saved set listed: Pdf>CombinePdfButton, set Visible, find Collapsed, Hide job set",
            "25 New set picked: Name>SheetNameBox, set Visible, find Collapsed, name box Visible",
            "25 named: set Visible, find Collapsed, new set \"Stairs\"  ·  job 31180-01",
            "25 the sheet named: Details>FindBrowser, set Collapsed, find Visible, Show job set",
        }, seen);
        // Ledger row 22: the button at the end of the line names what it shows or hides, in the line's own words.
        Assert.Equal("Hide office sheets", SheetComposerWindow.FoldWords(open: true, canSaveSets: true, office: true));
        Assert.Equal("Show job set", SheetComposerWindow.FoldWords(open: false, canSaveSets: true, office: false));
        Assert.Equal("Hide Project #", SheetComposerWindow.FoldWords(open: true, canSaveSets: false, office: false));
    }

    /// <summary>Ledger row 23 (review 6527): after "Keep what I typed", listing the same set again (Find sets) asked the same question again.
    /// It is asked once while that set stays chosen with the instructions it had; a set whose instructions someone has since changed is
    /// asked about again, and so is the set after "Use the set's" was once the answer and the box was typed in again.
    /// Does not cover: the set picked again after "New set…" (asked again on purpose:
    /// Instructions_typed_before_the_sets_load_are_kept_when_the_person_says_so).</summary>
    [Fact]
    public void Keep_what_I_typed_is_asked_once_while_the_set_and_its_instructions_stay_the_same()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            w.ProjectInstructionsBox.Text = "Use 25 MPa";
            var log = new List<string>();
            void Find(string what)
            {
                world.Click(w.FindSetsButton);
                log.Add($"{what}: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            }

            Find("found, kept");
            Find("found again");
            w.ProjectInstructionsBox.Text = "Use 25 MPa, 20M bars";
            Find("typed more, found again");
            world.SomeoneEdits("Typical details", "Grid lines as the architect's.");
            Find("the set's own changed by someone else");
            Find("found again");
            world.SomeoneEdits("Typical details", "Grid lines as the architect's, rev B.");
            world.KeepTyped = false;
            Find("changed again, the set's taken");
            w.ProjectInstructionsBox.Text = "Use 30 MPa";
            Find("typed again after taking the set's");
            return log;
        });
        Assert.Equal(new[]
        {
            "found, kept: asked 1, box [Use 25 MPa]",
            "found again: asked 1, box [Use 25 MPa]",
            "typed more, found again: asked 1, box [Use 25 MPa, 20M bars]",
            "the set's own changed by someone else: asked 2, box [Use 25 MPa, 20M bars]",
            "found again: asked 2, box [Use 25 MPa, 20M bars]",
            "changed again, the set's taken: asked 3, box [Grid lines as the architect's, rev B.]",
            "typed again after taking the set's: asked 4, box [Grid lines as the architect's, rev B.]",
        }, seen);
    }

    /// <summary>Ledger row 24 (review 6527): Rename set and Remove sheet keep typed instructions without a question - but only over the
    /// set they belong to. When that set has been retired by someone else meanwhile, the reload chooses another set, and the edited text
    /// was kept against it unasked: the next save would have written it there. Now that set's question is asked. Row 29: Rename set on a
    /// set that is gone says it was retired (a set renamed by someone else is still found, by its id).
    /// A same-class fault it would NOT catch: the same set still listed but with its instructions changed by someone else meanwhile.</summary>
    [Fact]
    public void Typed_instructions_are_kept_unasked_only_over_the_set_they_were_typed_for()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.SeedJobSet("Stairs", "Stair notes.");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            w.ProjectInstructionsBox.Text = "Use the project's own grid lines. Concrete 25 MPa.";
            var log = new List<string> { $"listed: set {(w.SetCombo.SelectedItem as ProjectSetRow)?.Name}, asked {world.Either.Count}" };
            world.SomeoneRetires("Typical details");
            world.TextAnswer = "Typical details 2";
            world.Click(w.RenameSetButton);
            log.Add($"rename: {world.Told.LastOrDefault()} | renames {world.Renames.Count}, asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            w.SetSheetsList.SelectedIndex = 0;
            world.KeepTyped = false;
            world.Click(w.RemoveSetSheetButton);
            log.Add($"sheet removed: set {(w.SetCombo.SelectedItem as ProjectSetRow)?.Name}, asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            log.Add(world.Either.LastOrDefault() ?? "no question");
            return log;
        });
        Assert.Equal(new[]
        {
            "listed: set Typical details, asked 0",
            "rename: The set \"Typical details\" is no longer listed: it was retired while this window was open. Find sets again. | renames 0, asked 0, "
                + "box [Use the project's own grid lines. Concrete 25 MPa.]",
            "sheet removed: set Stairs, asked 1, box [Stair notes.]",
            "You typed general project instructions, and the set \"Stairs\" has its own. Keep what you typed, or use the set's? "
                + "What you keep is saved as the set's instructions the next time you save a sheet to it. [Keep what I typed] [Use the set's instructions]",
        }, seen);
    }

    /// <summary>Ledger row 28 (review 6091): with the office standard sheets open, each ticked detail the sheet could not take (no view
    /// recorded in the MASTER) showed its own message box - a group ticked at its heading in the main window is many ticks at once. The
    /// refused ticks are now said in one line and unticked; Add on such a detail, the person's own act on it, still gets the box.
    /// The views are read with a wait, as from the database, so the ticks queue as they do in the app.
    /// Does not cover: ticks made BEFORE the window opens (AddTickedAsync's list): the office sheets cannot be open then. A same-class
    /// fault it would NOT catch: a tick refused for another reason (a full job sheet) still shows a box each.</summary>
    [Fact]
    public void Ticks_an_office_sheet_cannot_take_are_said_in_one_line_not_a_box_each()
    {
        var seen = Run(() =>
        {
            var session = new DetailsBrowserSession();
            var world = new World(canPublish: true, canContribute: true, session: session);
            var w = world.Window;
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Settle();
            foreach (var none in new[] { "KOR-D-01002", "KOR-D-01003", "KOR-D-01005", "KOR-D-01006" }) world.Views[none] = Array.Empty<DetailOccurrenceChoice>();
            world.Replace("_loadOccurrences", (Func<string, Task<IReadOnlyList<DetailOccurrenceChoice>>>)(async number =>
            {
                await Task.Yield();
                return world.Views.TryGetValue(number, out var views) ? views : new[] { new DetailOccurrenceChoice(World.OccurrenceOf(number), 7000, number + " VIEW", "DraftingView") };
            }));
            string Sheet() => string.Join(" ", w.CanvasPlacements().Select(p => p.DetailNumber[^2..]));
            string Ticked() => string.Join(" ", session.Picks.InOrder.Select(r => r.DetailNumber[^2..]));
            var log = new List<string>();

            foreach (var i in Enumerable.Range(1, 4)) // four ticks at once, as a heading's tick makes them
                session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = $"KOR-D-0100{i}", Title = $"Detail {i}" }, true);
            world.AddsDone();
            log.Add($"four ticked: boxes {world.Told.Count}, sheet [{Sheet()}], ticked [{Ticked()}]");
            log.Add(w.SummaryText.Text);

            foreach (var i in new[] { 5, 6 })
                session.Picks.Tick(new DocumentRow { Picks = session.Picks, IsDetail = true, DetailNumber = $"KOR-D-0100{i}", Title = $"Detail {i}" }, true);
            world.AddsDone();
            log.Add($"two more: boxes {world.Told.Count}, ticked [{Ticked()}]");
            log.Add(w.SummaryText.Text);

            w.DetailsGrid.SelectedItem = w.DetailsGrid.Items.OfType<DocumentRow>().First(r => r.DetailNumber == "KOR-D-01002");
            world.Click(w.AddButton);
            log.Add($"Add: boxes {world.Told.Count}, {world.Told.LastOrDefault()}");
            return log;
        });
        const string noView = "no view recorded in the MASTER (KOR-Standard-Details-R24.rvt)";
        Assert.Equal(new[]
        {
            "four ticked: boxes 0, sheet [01 04], ticked [01 04]",
            $"Added KOR-D-01004. 2 ticked details were not added and are unticked: KOR-D-01002: {noView}; KOR-D-01003: {noView}",
            "two more: boxes 0, ticked [01 04]",
            $"2 ticked details were not added and are unticked: KOR-D-01005: {noView}; KOR-D-01006: {noView}",
            "Add: boxes 1, KOR-D-01002 has no view recorded in the MASTER (KOR-Standard-Details-R24.rvt), so it cannot go on an office sheet. Nothing was added.",
        }, seen);
        Assert.Equal("1 ticked detail was not added and is unticked: a", SheetComposerWindow.TickRefusalLine(new[] { "a" }));
        Assert.Equal("5 ticked details were not added and are unticked: a; b; c; …", SheetComposerWindow.TickRefusalLine(new[] { "a", "b", "c", "d", "e" }));
    }

    /// <summary>Ledger row 31 (reviews 6205-6206): the composer's Refresh read the approved list and the drawings again but not the subject
    /// groups the list is laid out in (they are read once for the session). Refresh reads them again; a search does not.</summary>
    [Fact]
    public void Refresh_reads_the_subject_groups_again_and_a_search_does_not()
    {
        var seen = Run(() =>
        {
            var reads = 0;
            var session = new DetailsBrowserSession();
            session.LoadGroups = () =>
            {
                reads++;
                return Task.FromResult<IReadOnlyList<DetailGroupMembership>>(new[] { new DetailGroupMembership("KOR-D-01001", reads == 1 ? "Footings" : "Walls", 1) });
            };
            var world = new World(canPublish: false, canContribute: true, session: session);
            var w = world.Window;
            var log = new List<string> { $"opened: read {reads}, {session.Groups?[0].GroupName}" };
            world.Search("stair");
            log.Add($"a search: read {reads}, {session.Groups?[0].GroupName}");
            world.Click(w.Descendants<Button>().Single(b => (b.Content as string) == "Refresh"));
            log.Add($"Refresh: read {reads}, {session.Groups?[0].GroupName}");
            return log;
        });
        Assert.Equal(new[] { "opened: read 1, Footings", "a search: read 1, Footings", "Refresh: read 2, Walls" }, seen);
    }

    /// <summary>Ledger row 33 (handover leftover): a search in Find details that finds nothing said so only in the line at the top of the
    /// window; the list was a blank box. The same words are now in the list's place, and go when something is listed again.
    /// Does not cover: how it looks (pictured as 4c-nothing-found by Every_step_fits_both_screens_whole_and_is_pictured, on the live
    /// catalogue), nor a read that fails (the list is left as it was).</summary>
    [Fact]
    public void An_empty_Find_details_says_so_where_the_list_is()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            var all = Enumerable.Range(1, 40).Select(i => new SheetComposerDetailRow($"KOR-D-{1000 + i:00000}", $"Detail {i}", "Concrete", "typical", $"View {i}")).ToArray();
            world.Replace("_loadDetails", (Func<string, Task<IReadOnlyList<SheetComposerDetailRow>>>)(search => Task.FromResult<IReadOnlyList<SheetComposerDetailRow>>(
                search.Length == 0 ? all : all.Where(r => r.Title.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray())));
            var log = new List<string>();
            void Say(string what) => log.Add($"{what}: {w.DetailsGrid.Items.Count} listed, in the list's place {w.FindEmptyText.Visibility} [{w.FindEmptyText.Text}], at the top [{w.SummaryText.Text}]");
            world.Search("");
            Say("no search");
            world.Search("zzqq");
            Say("nothing found");
            world.Search("Detail 1");
            Say("found again");
            w.FindBrowser.Discipline = "Steel";
            world.Search("");
            Say("a chip with nothing under it");
            return log;
        });
        Assert.Equal(new[]
        {
            "no search: 40 listed, in the list's place Collapsed [], at the top [40 approved details loaded.]",
            "nothing found: 0 listed, in the list's place Visible [No approved detail matches \"zzqq\".], at the top [No approved detail matches \"zzqq\".]",
            "found again: 11 listed, in the list's place Collapsed [], at the top [Matches: 11 of 40 approved details.]",
            "a chip with nothing under it: 0 listed, in the list's place Visible [No approved detail of that discipline or type.], at the top [No approved detail of that discipline or type.]",
        }, seen);
        Assert.Equal("No approved detail to list.", SheetComposerWindow.NothingListed(0, "", filtered: false));
        Assert.Null(SheetComposerWindow.NothingListed(3, "x", filtered: true));
    }

    /// <summary>Ledger row 37 (review 6527): general project instructions of a job's set, edited and not saved, across the office switch.
    /// They are put aside with the job's sheet and come back with it; back on the job no set is chosen until Find sets, so the question
    /// about an edited set's text is asked then, and Find sets asks the set's own question - nothing typed is dropped without one.</summary>
    [Fact]
    public void Edited_instructions_come_back_from_the_office_sheets_and_are_asked_about_not_dropped()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: true, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            w.ProjectInstructionsBox.Text = "Use the project's own grid lines. Concrete 25 MPa.";
            var log = new List<string>();
            void Say(string what) => log.Add($"{what}: asked {world.Either.Count}, box {w.ProjectInstructionsBox.Visibility} [{w.ProjectInstructionsBox.Text}]");
            w.OfficeSetsCheckBox.IsChecked = true;
            world.Settle();
            Say("office sheets on");
            w.OfficeSetsCheckBox.IsChecked = false;
            world.Settle();
            Say("back on the job");
            log.Add(world.Either.LastOrDefault() ?? "no question");
            world.Click(w.FindSetsButton);
            Say("Find sets");
            return log;
        });
        Assert.Equal(new[]
        {
            "office sheets on: asked 0, box Collapsed []",
            "back on the job: asked 1, box Visible [Use the project's own grid lines. Concrete 25 MPa.]",
            "You changed the general project instructions of the set \"Typical details\", and that set is no longer the one chosen. "
                + "Keep what you typed for a new set, or clear the box? [Keep what I typed] [Clear the box]",
            "Find sets: asked 2, box Visible [Use the project's own grid lines. Concrete 25 MPa.]",
        }, seen);
    }

    private const string SetHasItsOwn = "You typed general project instructions, and the set \"Typical details\" has its own. Keep what you typed, or use the set's? "
        + "What you keep is saved as the set's instructions the next time you save a sheet to it. [Keep what I typed] [Use the set's instructions]";

    /// <summary>Board row 10595 (Ian: nothing a person typed is dropped silently). General project instructions typed before the job's sets
    /// are listed were replaced, with no question, by the first set's when the sets loaded. Now the window asks, with two named answers.
    /// Kept: they are the person's own, so "New set…" afterwards leaves them, picking the set again asks again, and the next save stores them
    /// as the set's - after which the reload asks nothing and they are the set's (New set… then clears them, the 8 Dec walk-2 rule).
    /// Covers: Enter in the Project # box, Find sets, the Set list, Add to set's reload. Does not cover: the box itself on screen (pictured
    /// below, never opened here), a set changed by someone else between the list and the save.</summary>
    [Fact]
    public void Instructions_typed_before_the_sets_load_are_kept_when_the_person_says_so()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            w.ProjectInstructionsBox.Text = "Use 25 MPa";
            world.Enter(w.ProjectNumberBox); // Enter finds the job's sets
            var log = new List<string>
            {
                $"sets loaded: asked {world.Either.Count}, set {(w.SetCombo.SelectedItem as ProjectSetRow)?.Name}, box [{w.ProjectInstructionsBox.Text}]",
                world.Either.LastOrDefault() ?? "no question",
            };
            w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last(); // "New set…"
            world.Settle();
            log.Add($"new set: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            w.SetCombo.SelectedItem = w.SetCombo.Items[0]; // the set again: its instructions would replace what was typed
            world.Settle();
            log.Add($"the set again: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            world.Type(w.SheetNameBox, "Walls");
            world.Leave(w.SheetNameBox);
            world.Add(1);
            world.Click(w.SaveToProjectButton);
            log.Add($"saved: asked {world.Either.Count}, {world.InstructionsOf("31180-01")}, box [{w.ProjectInstructionsBox.Text}]");
            w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last();
            world.Settle();
            log.Add($"new set after the save: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            return log;
        });
        Assert.Equal(new[]
        {
            "sets loaded: asked 1, set Typical details, box [Use 25 MPa]",
            SetHasItsOwn,
            "new set: asked 1, box [Use 25 MPa]",
            "the set again: asked 2, box [Use 25 MPa]",
            "saved: asked 2, Typical details [Use 25 MPa], box [Use 25 MPa]",
            "new set after the save: asked 2, box []",
        }, seen);
    }

    /// <summary>Board row 10595, the other answer and the cases that must not ask (the sets are loaded again after every save: it must not nag).
    /// Taking the set's instructions shows them, and they are then the set's: "New set…" clears them (walk 2, 8 Dec).</summary>
    [Fact]
    public void Taking_the_sets_instructions_replaces_what_was_typed_and_an_empty_or_equal_box_is_never_asked_about()
    {
        var seen = Run(() =>
        {
            var log = new List<string>();
            World Start(string typed)
            {
                var world = new World(canPublish: false, canContribute: true);
                world.SeedJobSet("Typical details", "Use the project's own grid lines.");
                world.Type(world.Window.ProjectNumberBox, "31180-01");
                world.Leave(world.Window.ProjectNumberBox);
                world.Window.ProjectInstructionsBox.Text = typed;
                return world;
            }

            var taken = Start("Use 25 MPa");
            taken.KeepTyped = false;
            taken.Click(taken.Window.FindSetsButton);
            log.Add($"take the set's: asked {taken.Either.Count}, box [{taken.Window.ProjectInstructionsBox.Text}]");
            taken.Window.SetCombo.SelectedItem = taken.Window.SetCombo.Items.Cast<object>().Last();
            taken.Settle();
            log.Add($"then new set: asked {taken.Either.Count}, box [{taken.Window.ProjectInstructionsBox.Text}]");

            var empty = Start("");
            empty.Click(empty.Window.FindSetsButton);
            log.Add($"empty box: asked {empty.Either.Count}, box [{empty.Window.ProjectInstructionsBox.Text}]");
            empty.Click(empty.Window.FindSetsButton); // the same set listed again, its text untouched
            log.Add($"listed again: asked {empty.Either.Count}, box [{empty.Window.ProjectInstructionsBox.Text}]");
            empty.Type(empty.Window.SheetNameBox, "Walls");
            empty.Leave(empty.Window.SheetNameBox);
            empty.Add(1);
            empty.Click(empty.Window.SaveToProjectButton); // the save lists the sets again
            log.Add($"after a save: asked {empty.Either.Count}, box [{empty.Window.ProjectInstructionsBox.Text}]");

            var equal = Start("  Use the project's own grid lines.  ");
            equal.Click(equal.Window.FindSetsButton);
            log.Add($"the same words: asked {equal.Either.Count}, box [{equal.Window.ProjectInstructionsBox.Text}]");
            return log;
        });
        Assert.Equal(new[]
        {
            "take the set's: asked 1, box [Use the project's own grid lines.]",
            "then new set: asked 1, box []",
            "empty box: asked 0, box [Use the project's own grid lines.]",
            "listed again: asked 0, box [Use the project's own grid lines.]",
            "after a save: asked 0, box [Use the project's own grid lines.]",
            "the same words: asked 0, box [Use the project's own grid lines.]",
        }, seen);
    }

    /// <summary>Board row 10595: a loaded set's instructions, edited in the box and not saved, were dropped with no question by picking another
    /// set, "New set…" or another Project #. Each asks now. The 8 Dec rule holds: the set's text UNEDITED never goes to a new set, and is
    /// not asked about (A_new_set_does_not_inherit_the_previous_sets_instructions).</summary>
    [Fact]
    public void Edits_to_a_sets_instructions_are_asked_about_before_another_set_a_new_set_or_another_project_drops_them()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.SeedJobSet("Stairs", "");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            var log = new List<string> { $"listed: asked {world.Either.Count}, set {(w.SetCombo.SelectedItem as ProjectSetRow)?.Name}, box [{w.ProjectInstructionsBox.Text}]" };
            void Pick(object choice, string what)
            {
                w.SetCombo.SelectedItem = choice;
                world.Settle();
                log.Add($"{what}: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            }

            w.ProjectInstructionsBox.Text = "Use the project's own grid lines. Concrete 25 MPa.";
            world.KeepTyped = false;
            Pick(w.SetCombo.Items[1], "edited, then Stairs, not kept");
            log.Add(world.Either.Last());
            Pick(w.SetCombo.Items[0], "back to Typical details");
            Pick(w.SetCombo.Items.Cast<object>().Last(), "unedited, then new set");

            Pick(w.SetCombo.Items[0], "Typical details again");
            w.ProjectInstructionsBox.Text = "Use the project's own grid lines. Concrete 25 MPa.";
            world.KeepTyped = true;
            Pick(w.SetCombo.Items.Cast<object>().Last(), "edited, then new set, kept");
            log.Add(world.Either.Last());

            world.KeepTyped = false;
            Pick(w.SetCombo.Items[0], "kept text, then Typical details, not kept");
            w.ProjectInstructionsBox.Text = "Grid lines as the architect's.";
            world.Type(w.ProjectNumberBox, "31180-02"); // another job: the set is no longer chosen
            world.Leave(w.ProjectNumberBox);
            log.Add($"edited, then another Project #: asked {world.Either.Count}, set {w.SetCombo.SelectedItem}, box [{w.ProjectInstructionsBox.Text}]");
            return log;
        });
        Assert.Equal(new[]
        {
            "listed: asked 0, set Typical details, box [Use the project's own grid lines.]",
            "edited, then Stairs, not kept: asked 1, box []",
            "You typed general project instructions, and the set \"Stairs\" has none. Keep what you typed, or clear the box? "
                + "What you keep is saved as the set's instructions the next time you save a sheet to it. [Keep what I typed] [Clear the box]",
            "back to Typical details: asked 1, box [Use the project's own grid lines.]",
            "unedited, then new set: asked 1, box []",
            "Typical details again: asked 1, box [Use the project's own grid lines.]",
            "edited, then new set, kept: asked 2, box [Use the project's own grid lines. Concrete 25 MPa.]",
            "You changed the general project instructions of the set \"Typical details\", and that set is no longer the one chosen. "
                + "Keep what you typed for a new set, or clear the box? [Keep what I typed] [Clear the box]",
            "kept text, then Typical details, not kept: asked 3, box [Use the project's own grid lines.]",
            "edited, then another Project #: asked 4, set New set…, box []",
        }, seen);
    }

    /// <summary>Board row 10595: Rename set and Remove sheet list the sets again and change no instructions, so an edit not yet saved stays
    /// in the box and nothing is asked (review 6078 for the rename; Remove sheet dropped it silently before). It is still the set's text
    /// edited: leaving the set afterwards asks.</summary>
    [Fact]
    public void Renaming_a_set_or_removing_a_sheet_keeps_edited_instructions_without_a_question()
    {
        var seen = Run(() =>
        {
            var world = new World(canPublish: false, canContribute: true);
            var w = world.Window;
            world.SeedJobSet("Typical details", "Use the project's own grid lines.");
            world.Type(w.ProjectNumberBox, "31180-01");
            world.Leave(w.ProjectNumberBox);
            world.Click(w.FindSetsButton);
            w.ProjectInstructionsBox.Text = "Use the project's own grid lines. Concrete 25 MPa.";
            world.TextAnswer = "Typical details 2";
            world.Click(w.RenameSetButton);
            var log = new List<string> { $"renamed to {(w.SetCombo.SelectedItem as ProjectSetRow)?.Name}: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]" };
            w.SetSheetsList.SelectedIndex = 0;
            world.Click(w.RemoveSetSheetButton);
            log.Add($"sheet removed {world.Removed.Count}: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            world.KeepTyped = false;
            w.SetCombo.SelectedItem = w.SetCombo.Items.Cast<object>().Last(); // "New set…"
            world.Settle();
            log.Add($"then new set, not kept: asked {world.Either.Count}, box [{w.ProjectInstructionsBox.Text}]");
            return log;
        });
        Assert.Equal(new[]
        {
            "renamed to Typical details 2: asked 0, box [Use the project's own grid lines. Concrete 25 MPa.]",
            "sheet removed 1: asked 0, box [Use the project's own grid lines. Concrete 25 MPa.]",
            "then new set, not kept: asked 1, box []",
        }, seen);
    }

    /// <summary>The question's own box (EitherPrompt), with each of the three questions the composer asks, pictured at the width it opens at
    /// and checked by the shared layout check: the words whole, the two buttons whole and apart. Does not cover: the window's frame and title.</summary>
    [Fact]
    public void The_question_about_typed_instructions_is_pictured_with_its_two_answers()
    {
        Directory.CreateDirectory(Pictures);
        var seen = Run(() =>
        {
            var log = new List<string>();
            var questions = new[]
            {
                ("own", SheetComposerWindow.KeepTypedQuestion("Typical details", setHasInstructions: true), SheetComposerWindow.UseTheSets),
                ("none", SheetComposerWindow.KeepTypedQuestion("Stairs", setHasInstructions: false), SheetComposerWindow.ClearTheBox),
                ("left", SheetComposerWindow.KeepEditedQuestion("Typical details"), SheetComposerWindow.ClearTheBox),
            };
            foreach (var (name, question, second) in questions)
            {
                var (content, first, other) = EitherPrompt.Build(question, SheetComposerWindow.KeepWhatITyped, second);
                var root = new Border { Background = Brushes.White, Child = content };
                root.Measure(new Size(464, double.PositiveInfinity)); // a 480 px box less its frame
                root.Arrange(new Rect(new Size(464, root.DesiredSize.Height)));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var bitmap = new RenderTargetBitmap(464, (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(Pictures, $"instructions-question-{name}.png"))) encoder.Save(stream);
                log.Add($"{name}: [{first.Content}] [{other.Content}] default {first.IsDefault} esc {first.IsCancel}, faults {string.Join("; ", LayoutFaults.Of(root, new LayoutRules()))}");
            }

            return log;
        });
        Assert.Equal(new[]
        {
            "own: [Keep what I typed] [Use the set's instructions] default True esc True, faults ",
            "none: [Keep what I typed] [Clear the box] default True esc True, faults ",
            "left: [Keep what I typed] [Clear the box] default True esc True, faults ",
        }, seen);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint relation);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>A screen far off the real desktop (1536 x 824), for the tests that show a main window and the composer beside it.</summary>
    private static readonly Rect FarScreen = new(TestWindows.OffScreen, TestWindows.OffScreen, 1536, 824);

    private static List<string> Run(Func<List<string>> body)
    {
        List<string>? result = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                result = body();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(3)), "The composer did not finish within three minutes.");
        Assert.True(failure is null, $"The composer failed: {failure}");
        return result!;
    }

    /// <summary>The window, with sets kept in memory and the hands of a person.</summary>
    private sealed class World
    {
        private const string NoDatabase = "Server=.;Database=x;Integrated Security=true;";
        private readonly Dictionary<int, (ProjectSetRow Set, List<(ProjectSheetRow Sheet, List<ProjectPlacementRow> Rows)> Sheets)> _sets = new();
        private int _nextId = 100;

        internal World(bool canPublish, bool canContribute, bool live = false, DetailsBrowserSession? session = null)
        {
            var read = !live
                ? NoDatabase
                : XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig).Descendants("connectionStrings").Elements("add")
                    .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value;

            // The promoter is never opened: every call the set buttons make is replaced below.
            Window = new SheetComposerWindow(new KorStandardsReadRepository(read), null, canPublish, new KorStandardsPromoterRepository(NoDatabase), canContribute, "test", session: session);
            if (!live)
            {
                Replace("_loadDetails", (Func<string, Task<IReadOnlyList<SheetComposerDetailRow>>>)(_ => Task.FromResult<IReadOnlyList<SheetComposerDetailRow>>(
                    Enumerable.Range(1, 40).Select(i => new SheetComposerDetailRow($"KOR-D-{1000 + i:00000}", $"Detail {i}", "Concrete", "typical", $"View {i}")).ToArray())));
                Replace("_loadArt", (Func<string, Task<byte[]?>>)(_ => Task.FromResult<byte[]?>(null)));
                Replace("_loadProjectDrawing", (Func<string, Task<ProjectDrawing?>>)(number => Task.FromResult<ProjectDrawing?>(new ProjectDrawing("Title of " + number, null, null))));
            }

            Replace("_ask", (Func<string, bool>)(question => { Asked.Add(question); return AskAnswer; }));
            // Board row 10595: the two-answer question before a set's instructions replace what was typed. Also in Asked, so a test that
            // counts questions sees one it did not expect.
            Replace("_askEither", (Func<string, string, string, bool>)((question, first, second) =>
            {
                Either.Add($"{question} [{first}] [{second}]");
                Asked.Add(question);
                return KeepTyped;
            }));
            // F01: the MASTER's views of each detail - one each unless a test says otherwise - and the which-view question.
            Replace("_officeDocument", "KOR-Standard-Details-R24.rvt");
            Replace("_loadOccurrences", (Func<string, Task<IReadOnlyList<DetailOccurrenceChoice>>>)(number => Task.FromResult<IReadOnlyList<DetailOccurrenceChoice>>(
                Views.TryGetValue(number, out var views) ? views : new[] { new DetailOccurrenceChoice(OccurrenceOf(number), 7000, number + " VIEW", "DraftingView") })));
            Replace("_choose", (Func<string, IReadOnlyList<string>, int?>)((question, choices) => { Chosen.Add(question + " | " + string.Join(" | ", choices)); return ChooseAnswer; }));
            Replace("_tell", (Action<string, string, MessageBoxImage>)((message, _, _) => Told.Add(message)));
            Replace("_loadSets", (Func<string, string, Task<IReadOnlyList<ProjectSetRow>>>)(async (job, owner) =>
            {
                if (SetReadGate is { } gate) await gate.Task; // a test holds the read open, as a slow database would
                return _sets.Values.Where(s => s.Set.JobNumber == job && s.Set.Owner == owner).Select(s => s.Set with { SheetCount = s.Sheets.Count }).ToArray();
            }));
            Replace("_loadSetContent", (Func<int, Task<ProjectSetContent>>)(id => Task.FromResult(
                new ProjectSetContent(_sets[id].Sheets.Select(s => s.Sheet).ToArray(), _sets[id].Sheets.SelectMany(s => s.Rows).ToArray(), JobTitlesStored))));
            Replace("_saveSetAndSheet", (Func<ProjectSetSave?, int?, ProjectSheetSave, string, Task<ProjectSheetSaveResult>>)(
                (set, existing, sheet, _) => Task.FromResult(Save(set, existing, sheet))));
            // Row 10472: Rename set (detail.SaveProjectSet with the id), the name box, and Remove sheet, in memory.
            Replace("_renameProjectSet", (Func<ProjectSetSave, string, Task<(bool ok, string message)>>)((set, _) =>
            {
                Renames.Add($"{set.ProjectSetId} {set.Name} [{set.Instructions}] {set.Owner}");
                var id = set.ProjectSetId!.Value;
                if (_sets.Values.Any(s => s.Set.Id != id && s.Set.JobNumber == set.JobNumber && string.Equals(s.Set.Name, set.Name, StringComparison.OrdinalIgnoreCase)))
                    return Task.FromResult((false, "SaveProjectSet: this job already has a live set with that name."));
                _sets[id] = (_sets[id].Set with { Name = set.Name }, _sets[id].Sheets);
                return Task.FromResult((true, $"Saved set \"{set.Name}\"."));
            }));
            Replace("_askText", (Func<string, string, string?>)((question, start) => { Asked.Add(question); return TextAnswer; }));
            Replace("_removeProjectSheet", (Func<int, string, Task<(bool ok, string message)>>)((id, _) =>
            {
                Removed.Add(id);
                foreach (var s in _sets.Values) s.Sheets.RemoveAll(x => x.Sheet.Id == id);
                return Task.FromResult((true, "Sheet removed."));
            }));
            Save(new ProjectSetSave(null, "office", "Concrete tower - D", "", "office"), null, new ProjectSheetSave(null, "TYPICAL DETAILS", "D1.05", 914.4, 609.6, new[]
            {
                Placed("KOR-D-01315", 436.08, 8.41, 189.80, 218.99), Placed("KOR-D-01422", 70.76, 8.65, 177.78, 143.71), Placed("KOR-D-01405", 70.76, 424.51, 204.79, 151.33),
            }));
            Search("");
        }

        internal SheetComposerWindow Window { get; }

        /// <summary>While set, every read of a job's sets waits for it.</summary>
        internal TaskCompletionSource? SetReadGate { get; set; }

        /// <summary>A button's click raised as a person's second click lands: straight to the handler, whatever the button's state.</summary>
        internal void RaiseClick(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        internal List<string> Renames { get; } = new();
        internal List<int> Removed { get; } = new();
        internal string? TextAnswer { get; set; }

        /// <summary>The sets of a job (or "office"), as "name: sheet (n details), ..." in order.</summary>
        internal string SetsOf(string job) => string.Join(" | ", _sets.Values.Where(s => s.Set.JobNumber == job).Select(s =>
            $"{s.Set.Name}: {string.Join(", ", s.Sheets.Select(x => $"{x.Sheet.SheetName} ({string.Join(" ", x.Rows.Select(r => r.DetailNumber))})"))}"));

        /// <summary>Every office row as stored: what a job's copy must never change.</summary>
        internal string OfficeRecord() => string.Join(";", _sets.Values.Where(s => s.Set.Owner == "office").SelectMany(s => s.Sheets).SelectMany(x =>
            x.Rows.Select(r => FormattableString.Invariant($"{x.Sheet.Id}/{x.Sheet.SheetNumber}/{x.Sheet.RowVersion?[0]}:{r.DetailNumber} {r.LeftMm},{r.TopMm} {r.WidthMm}x{r.HeightMm}"))));

        /// <summary>Another sheet in the office set, its boxes as given (left, top, width, height in mm).</summary>
        internal void SeedOfficeSheet(string name, string number, params (string Detail, double Left, double Top, double Width, double Height)[] boxes)
            => Save(null, _sets.First(s => s.Value.Set.Owner == "office").Key, new ProjectSheetSave(null, name, number, 914.4, 609.6,
                boxes.Select(b => Placed(b.Detail, b.Left, b.Top, b.Width, b.Height)).ToArray()));

        /// <summary>Someone else retires a job set of this name (it is no longer among the job's live sets), or changes its instructions.</summary>
        internal void SomeoneRetires(string name) => _sets.Remove(_sets.First(s => s.Value.Set.Name == name).Key);

        internal void SomeoneEdits(string name, string instructions)
        {
            var id = _sets.First(s => s.Value.Set.Name == name).Key;
            _sets[id] = (_sets[id].Set with { Instructions = instructions }, _sets[id].Sheets);
        }

        /// <summary>The cursor put in a box and its text replaced at one go (emptied, say): typing, as far as the guide knows.</summary>
        internal void TypeOver(TextBox box, string text)
        {
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            box.Text = text;
        }

        /// <summary>Every add asked for has finished (a burst of ticks queues; between two of them the window is not busy).</summary>
        internal void AddsDone() => Pump(() => (int)typeof(SheetComposerWindow).GetField("_addsQueued", Private)!.GetValue(Window)! == 0);

        /// <summary>An office sheet whose two boxes overlap, as 43 of the 61 live ones have (21 Dec).</summary>
        internal void SeedOfficeOverlapSheet()
            => Save(null, _sets.First(s => s.Value.Set.Owner == "office").Key, new ProjectSheetSave(null, "OVERLAPS", "D1.08", 914.4, 609.6, new[]
            {
                Placed("KOR-D-01315", 100, 100, 300, 200), Placed("KOR-D-01422", 350, 150, 200, 150),
            }));

        internal void Pump(Task task) => Pump(() => task.IsCompleted);

        /// <summary>A row's own button (its x), as clicking it raises it: the sender is a button whose DataContext is the row.</summary>
        internal void ClickRowButton(string handler, object row)
        {
            Call(handler, new Button { DataContext = row }, new RoutedEventArgs());
            Settle();
        }

        internal List<string> Told { get; } = new();

        /// <summary>Every question the window asked, and what this world answers (yes unless a test says no).</summary>
        internal List<string> Asked { get; } = new();

        internal bool AskAnswer { get; set; } = true;

        /// <summary>Every two-answer question with its two buttons, and the answer: the first (keep what was typed) unless a test says otherwise.</summary>
        internal List<string> Either { get; } = new();

        internal bool KeepTyped { get; set; } = true;

        /// <summary>A job set with its own general project instructions and one saved sheet.</summary>
        internal void SeedJobSet(string name, string instructions)
            => Save(new ProjectSetSave(null, "31180-01", name, instructions, "job"), null, new ProjectSheetSave(null, "Sheet of " + name, null, 914.4, 609.6,
                new[] { Placed("KOR-D-01001", 20, 20, 200, 150) }));

        /// <summary>The instructions each set of the job holds, as "name [instructions]".</summary>
        internal string InstructionsOf(string job) => string.Join(" | ", _sets.Values.Where(s => s.Set.JobNumber == job).Select(s => $"{s.Set.Name} [{s.Set.Instructions}]"));

        /// <summary>F01: a detail's views in the MASTER, where a test gives more (or none); every which-view question and its choices; the answer.</summary>
        internal Dictionary<string, DetailOccurrenceChoice[]> Views { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<string> Chosen { get; } = new();
        internal int? ChooseAnswer { get; set; } = 1;

        /// <summary>The one occurrence a detail has when a test gives none: stable, so a saved sheet keeps it.</summary>
        internal static Guid OccurrenceOf(string number) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(number)));

        /// <summary>A second sheet in the office set, as the live D sheets have them: one detail saved 13 mm above the top edge (7 Dec).</summary>
        internal void SeedOfficeEdgeSheet()
            => Save(null, _sets.First(s => s.Value.Set.Owner == "office").Key, new ProjectSheetSave(null, "EDGE CASES", "D1.06", 914.4, 609.6, new[]
            {
                Placed("KOR-D-01422", 70.76, -13, 177.78, 143.71), Placed("KOR-D-01405", 400, 300, 204.79, 151.33),
            }));

        /// <summary>What Add to set / Update in set would refuse before the database (BuildProjectSave), or null when it would send.</summary>
        internal string? SaveRefusal()
        {
            try
            {
                var chosen = typeof(SheetComposerWindow).GetProperty("ChosenSet", Private)!.GetValue(Window);
                typeof(SheetComposerWindow).GetMethod("BuildProjectSave", Private)!.Invoke(Window, new[] { chosen, false });
                return null;
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is InvalidOperationException refused)
            {
                return refused.Message;
            }
        }

        /// <summary>The first detail's centre moved to this Y (mm from the top), as typing in its cell does.</summary>
        internal void MoveFirstTo(string ymm)
        {
            var item = Window.PlacementsGrid.Items[0]!;
            item.GetType().GetProperty("YmmText")!.SetValue(item, ymm);
            Call("PlacementThumb_DragCompleted", Window, new DragCompletedEventArgs(0, 0, false));
        }

        internal Button FitButton => Window.Descendants<Button>().Single(b => (b.Content as string) == "Fit layout");

        /// <summary>Every detail's box on the sheet, in order, in millimetres.</summary>
        internal string Layout() => string.Join(";", Window.CanvasPlacements().Select(p => FormattableString.Invariant(
            $"{p.DetailNumber} {p.Mm.Left:0.0},{p.Mm.Top:0.0} {p.Mm.Width:0.0}x{p.Mm.Height:0.0}")));

        internal List<double> Widths() => Window.CanvasPlacements().Select(p => Math.Round(p.Mm.Width)).ToList();

        /// <summary>What the project PDF's own check says of this layout; null when it passes.</summary>
        internal string? PdfRefusal()
        {
            try
            {
                CustomPdfSheetComposer.CheckProjectLayout(new CustomSheetSpec(914.4, 609.6, null, "x", "test", DateTime.UtcNow, Window.CanvasPlacements()
                    .Select(p => new CustomSheetPlacementSpec(p.DetailNumber, null, p.Mm.Left, p.Mm.Top, p.Mm.Width, p.Mm.Height)).ToList(), "99999"));
                return null;
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>The first detail placed by hand: the thumbs' own events, or a value typed in its cell.</summary>
        internal void ByHand(string how)
        {
            var item = Window.PlacementsGrid.Items[0]!;
            var thumb = new Thumb { DataContext = item };
            if (how == "drag") Call("PlacementThumb_DragDelta", thumb, new DragDeltaEventArgs(5, 5));
            else if (how == "resize") Call("ResizeThumb_DragDelta", thumb, new DragDeltaEventArgs(-60, 0));
            else item.GetType().GetProperty(how)!.SetValue(item, how == "ScaleText" ? "70" : "190");
        }

        /// <summary>The end of a drag, as the thumb raises it when the mouse is let go.</summary>
        internal void DragEnds() => Call("PlacementThumb_DragCompleted", Window, new DragCompletedEventArgs(0, 0, false));

        internal void TryAdd(int row)
        {
            Window.DetailsGrid.SelectedIndex = row;
            Click(Window.AddButton);
        }

        private static ProjectPlacementPayload Placed(string number, double left, double top, double width, double height, bool withView = true)
            => new(number, (decimal)left, (decimal)top, (decimal)width, (decimal)height, null, withView ? OccurrenceOf(number) : null, 96, null, null, null, null);

        /// <summary>F01: an office sheet saved before 208, with one placement that names no MASTER view.</summary>
        internal void SeedOfficeSheetWithNoView()
            => Save(null, _sets.First(s => s.Value.Set.Owner == "office").Key, new ProjectSheetSave(null, "NO VIEW", "D1.07", 914.4, 609.6, new[]
            {
                Placed("KOR-D-01315", 436.08, 8.41, 189.80, 218.99, withView: false),
            }));

        internal void SeedJobSet()
            => Save(new ProjectSetSave(null, "31180-01", "Typical details", "", "job"), null, new ProjectSheetSave(null, "Foundations", null, 914.4, 609.6,
                new[] { Placed("KOR-D-01001", 20, 20, 200, 150), Placed("KOR-D-01002", 300, 20, 200, 150) }));

        /// <summary>Each sheet's version, as db 208's ProjectSheet.RowVer: bumped by every save.</summary>
        private readonly Dictionary<int, long> _versions = new();

        /// <summary>False = this database has no ProjectPlacement.JobTitle (before db 213): the set content read says so.</summary>
        internal bool JobTitlesStored { get; set; } = true;

        internal List<ProjectSheetSave> Saves { get; } = new();

        private static byte[] Version(long v) => BitConverter.GetBytes(v);

        /// <summary>Another gatekeeper saves the office set's sheet at this index (its version moves on; its rows stay).</summary>
        internal void SomeoneElseSaves(int sheetIndex)
        {
            var office = _sets.First(s => s.Value.Set.Owner == "office").Value.Sheets;
            var (sheet, rows) = office[sheetIndex];
            _versions[sheet.Id]++;
            office[sheetIndex] = (sheet with { RowVersion = Version(_versions[sheet.Id]) }, rows);
        }

        private ProjectSheetSaveResult Save(ProjectSetSave? set, int? existing, ProjectSheetSave sheet)
        {
            Saves.Add(sheet);
            // F23 (db 208): an existing sheet is saved only over the version it was loaded at.
            if (sheet.ProjectSheetId is { } existingSheet
                && (sheet.ExpectedRowVersion is null || !sheet.ExpectedRowVersion.SequenceEqual(Version(_versions[existingSheet]))))
                return new ProjectSheetSaveResult(false, KorStandardsPromoterRepository.SaveRefusal(KorStandardsPromoterRepository.StaleSheet, "52046"), null, null);
            var id = set?.ProjectSetId ?? existing ?? _nextId++;
            if (!_sets.ContainsKey(id)) _sets[id] = (new ProjectSetRow(id, set!.Owner, set.JobNumber, set.Name, set.Instructions ?? "", 0), new());
            else if (set is not null) _sets[id] = (_sets[id].Set with { Name = set.Name, Instructions = set.Instructions ?? "" }, _sets[id].Sheets);
            var sheets = _sets[id].Sheets;
            var sheetId = sheet.ProjectSheetId ?? _nextId++;
            _versions[sheetId] = _versions.GetValueOrDefault(sheetId) + 1;
            var at = sheets.FindIndex(s => s.Sheet.Id == sheetId);
            // db 213: the title sent is kept with its placement and counted in the result; KeepsJobTitles false is a database before 213.
            var rows = sheet.Placements.Select((p, i) => new ProjectPlacementRow(sheetId, i + 1, p.DetailNumber, p.DetailNumber, p.Instructions ?? "",
                (double)p.LeftMm, (double)p.TopMm, (double)p.WidthMm, (double)p.HeightMm, p.OccurrenceId, p.Scale, null, null, null, null, null,
                JobTitle: KeepsJobTitles ? p.JobTitle : null)).ToList();
            var row = (new ProjectSheetRow(sheetId, at < 0 ? sheets.Count + 1 : at + 1, sheet.SheetName, sheet.SheetNumber, sheet.WidthMm, sheet.HeightMm, rows.Count,
                RowVersion: Version(_versions[sheetId])), rows);
            if (at < 0) sheets.Add(row);
            else sheets[at] = row;
            return new ProjectSheetSaveResult(true, $"Saved \"{sheet.SheetName}\".", id, sheetId, Version(_versions[sheetId]),
                KeepsJobTitles ? rows.Count(r => r.JobTitle is not null) : null);
        }

        /// <summary>False: the sets behave as a database without db 213 (no title kept, none counted).</summary>
        internal bool KeepsJobTitles { get; set; } = true;

        internal static string Of(object row, string property) => row.GetType().GetProperty(property)!.GetValue(row)?.ToString() ?? "";

        /// <summary>A title typed into a row's Title cell and left (the cell's binding writes ShownTitle when the edit ends).</summary>
        internal void Title(int row, string text)
        {
            var item = Window.PlacementsGrid.Items[row]!;
            item.GetType().GetProperty("ShownTitle")!.SetValue(item, text);
            Settle();
        }

        internal void Replace(string field, object value) => typeof(SheetComposerWindow).GetField(field, Private)!.SetValue(Window, value);

        /// <summary>"step>control": the bar's current step and the control lit. Two of either, or none, shows in the text.</summary>
        internal string Guide()
        {
            var current = Window.GuideBar.Items.Cast<GuideStep>().Where(s => s.Look == StepLook.Current).Select(s => s.Step.ToString());
            var lit = Window.Descendants<Border>().Where(b => Equals(b.Tag, "Current")).Select(b => ((FrameworkElement)b.Child).Name);
            return $"{string.Join("+", current)}>{string.Join("+", lit)}";
        }

        internal void Type(TextBox box, string text)
        {
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            foreach (var length in Enumerable.Range(1, text.Length)) box.Text = text[..length];
        }

        internal void Leave(TextBox box)
        {
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Settle();
        }

        internal void Enter(TextBox box)
        {
            using var source = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "", IntPtr.Zero);
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Settle();
        }

        internal void Click(Button button)
        {
            Assert.True(button.IsEnabled, $"{button.Content} is greyed. {Window.ProjectSetHintText.Text}");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
        }

        internal void Search(string text)
        {
            Window.SearchBox.Text = text;
            var load = Window.LoadDetailsAsync();
            Pump(() => load.IsCompleted);
            load.GetAwaiter().GetResult(); // sync-over-async OK: the pump above waited until the task completed; this only surfaces its exception
        }

        internal void Add(int row)
        {
            Window.DetailsGrid.SelectedIndex = row;
            var before = Window.PlacementsGrid.Items.Count;
            Click(Window.AddButton);
            Assert.Equal(before + 1, Window.PlacementsGrid.Items.Count);
        }

        internal void Note(int row, string text)
        {
            var item = Window.PlacementsGrid.Items[row]!;
            item.GetType().GetProperty("Instructions")!.SetValue(item, text);
        }

        // The grid's own edit events, as opening a cell and leaving it raise them.
        internal void StartNote() => Call("PlacementsGrid_BeginningEdit", Window.PlacementsGrid, null);

        internal void EndNote() => Call("PlacementsGrid_CellEditEnding", Window.PlacementsGrid, null);

        internal void MoveFirst()
        {
            var item = Window.PlacementsGrid.Items[0]!;
            item.GetType().GetProperty("XmmText")!.SetValue(item, "500");
            Call("PlacementThumb_DragCompleted", Window, new DragCompletedEventArgs(0, 0, false));
        }

        internal void Busy(bool on) => Call("ToggleBusy", on);

        private void Call(string handler, params object?[] args) => typeof(SheetComposerWindow).GetMethod(handler, Private)!.Invoke(Window, args);

        internal void Settle() => Pump(() => !(bool)typeof(SheetComposerWindow).GetField("_busy", Private)!.GetValue(Window)!);

        internal static void Pump(Func<bool> done)
        {
            var until = DateTime.UtcNow.AddSeconds(60);
            do Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            while (!done() && DateTime.UtcNow < until);
            TestWindows.Check(); // no window of this test on the desktop, none with the keyboard
            Assert.True(done(), "The window stayed busy for a minute.");
        }

        /// <summary>Lays the window out as WindowFit would on that screen, pictures it, and names every button, box and list that
        /// is cut off by the window or a panel, or covered by something else.</summary>
        internal List<string> Arrange(Rect screen, string picture)
        {
            Window.Width = 1480;
            Window.Height = 980;
            WindowFit.Fit(Window, screen);
            var size = new Size(Window.Width - 16, Window.Height - 39); // less the window's own frame and title bar
            var root = (FrameworkElement)Window.Content;
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            }

            var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(picture)) encoder.Save(stream);

            var faults = new List<string>();
            var lit = Window.Descendants<Border>().Count(b => Equals(b.Tag, "Current"));
            if (lit != 1) faults.Add($"{lit} highlights");
            var controls = Window.Descendants<Control>().Where(c => c is ButtonBase or TextBox or ComboBox or ListBox or DataGrid).Where(Shown).ToList();
            // Find details is the main window's own browser (row 10472): its round chips and its search box's hint fail the corner samples of
            // "covered" by their own shape, so inside it only "cut off" is checked - each control wholly inside the browser's box.
            var browser = Window.FindBrowser;
            var browserBox = browser.TransformToAncestor(root).TransformBounds(new Rect(browser.RenderSize));
            faults.AddRange(LogicalTree.CutOrCovered(root, controls.Where(c => !browser.IsAncestorOf(c))));
            foreach (var inside in controls.Where(c => browser.IsAncestorOf(c) && c.IsVisible))
            {
                var box = inside.TransformToAncestor(root).TransformBounds(new Rect(inside.RenderSize));
                if (box.Width <= 0 || box.Height <= 0 || !browserBox.Contains(box))
                    faults.Add($"Find details: {(string.IsNullOrEmpty(inside.Name) ? (inside as ContentControl)?.Content?.ToString() ?? inside.GetType().Name : inside.Name)} is cut off ({box})");
            }

            // Row 10472 (lead, office rule 11): the one shared layout check, in every step, with no step excused.
            faults.AddRange(LayoutFaults.Of(root, ComposerRules));
            return faults;
        }

        /// <summary>What the composer is allowed. SetSheetsList: a set's saved sheets, a short list by design (three rows show, it scrolls).
        /// ThumbnailList: each of its rows is a row of drawings, one row is a screenful of details.</summary>
        internal static readonly LayoutRules ComposerRules = new()
        {
            FewerRowsAllowed = new Dictionary<string, int> { ["SetSheetsList"] = 3, ["ThumbnailList"] = 1, ["PlacementsGrid"] = 5 },
            // PlacementsGrid: the sheet's own details - the picture above shows them all, and 8 rows left the picture 120 px high at 1366 x 768.
            // SheetHost: the sheet's live picture - at 360 x 200 a 36 x 24 in sheet shows its drawings and their number tags.
            MinSizes = new Dictionary<string, Size> { ["SheetHost"] = new(360, 200) },
            // PlacementArt: a detail with no drawing shows its title in its box on the sheet's picture, which shrinks with the picture; the
            // number tag over it (PlacementLabels, checked) and the list below name it whole.
            CutAllowed = new HashSet<string> { "PlacementArt" },
        };

        private static bool Shown(FrameworkElement element)
        {
            for (DependencyObject? at = element; at is not null and not System.Windows.Window; at = LogicalTreeHelper.GetParent(at))
            {
                if (at is UIElement { Visibility: not Visibility.Visible }) return false;
            }

            return true;
        }
    }
}

internal static class LogicalTree
{
    // What is seen at a point: the plain hit test also finds an element that is hidden now and was drawn before.
    private static DependencyObject? Hit(Visual root, Point at)
    {
        DependencyObject? found = null;
        VisualTreeHelper.HitTest(root, x => x is UIElement { Visibility: not Visibility.Visible } ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
            x => { found = x.VisualHit; return HitTestResultBehavior.Stop; }, new PointHitTestParameters(at));
        return found;
    }

    /// <summary>Every one of these that is cut off by the window or a panel, or covered by something else.</summary>
    internal static List<string> CutOrCovered(FrameworkElement root, IEnumerable<FrameworkElement> controls)
    {
        var faults = new List<string>();
        foreach (var control in controls)
        {
            var name = string.IsNullOrEmpty(control.Name) ? (control as ContentControl)?.Content?.ToString() ?? control.GetType().Name : control.Name;
            var box = control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
            if (box.Width < 20 || box.Height < 12)
            {
                faults.Add($"{name} is {box.Width:0} x {box.Height:0}");
                continue;
            }

            // The centre and a little way in from the four corners: each must hit the control itself.
            foreach (var (fx, fy) in new[] { (0.5, 0.5), (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0) })
            {
                var point = new Point(box.Left + 5 + ((box.Width - 10) * fx), box.Top + 5 + ((box.Height - 10) * fy));
                var hit = Hit(root, point);
                if (hit is null || (hit != control && !control.IsAncestorOf(hit))) faults.Add($"{name} is cut off or covered at {point.X:0},{point.Y:0} by {(hit as FrameworkElement)?.Name ?? ""} {hit?.GetType().Name ?? "nothing"}");
            }
        }

        return faults;
    }

    /// <summary>Everything of one kind written in the window's XAML (not what templates add).</summary>
    internal static IEnumerable<T> Descendants<T>(this DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var below in child.Descendants<T>()) yield return below;
        }
    }
}

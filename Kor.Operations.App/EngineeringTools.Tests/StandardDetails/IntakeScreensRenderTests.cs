using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Builds each intake window and renders it to a PNG a person can open and look at.
///
/// WHY THIS IS A TEST AND NOT A ONE-OFF. A window that references a StaticResource its own
/// dictionary does not define compiles fine and throws the moment it is opened — that exact fault
/// shipped here before, which is why SheetComposerWindow carries the comment "a window cannot see
/// another window's resources, so define it here too (crashed on open otherwise)". Constructing and
/// rendering the window is the cheapest thing that catches it.
///
/// WHAT IT COVERS: that each window constructs, that every StaticResource it names resolves, and
/// that it lays out to a non-blank bitmap at its design size. The PNGs it writes are the artefact
/// for actually looking at the layout.
/// WHAT IT DOES NOT COVER: whether the result looks GOOD, anything behind the Loaded event (the
/// windows are deliberately never shown, so no data loads and no bridge is contacted), interaction,
/// and any state a screen only reaches after a user acts.
/// A same-class fault it would NOT catch: a control correctly laid out but painted the same colour
/// as its background — it renders, it is non-blank, and it is invisible.
/// </summary>
[Trait("Speed", "Slow")]
// One WPF Application per process, and this class and StandardDetailsLiveRenderTests each make it behind an unlocked
// "Application.Current is null" check on their own STA thread: run in parallel, both see null and the second throws
// "Cannot create more than one System.Windows.Application instance" (3 of 3 runs, 9 Nov, after the row 1964 move took
// the PdfToSafe render test out of this project). One collection: never at the same time.
[Collection("One WPF Application per test process")]
public sealed class IntakeScreensRenderTests
{
    [Fact]
    public void Every_intake_window_builds_and_renders()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);

        Exception? failure = null;
        var written = 0;

        // WPF demands STA and xUnit runs MTA, so the whole thing goes on its own thread.
        var thread = new Thread(() =>
        {
            try
            {
                // A bare Application carrying only the theme: constructing the real one would run
                // startup, DI and config, none of which a layout render needs.
                if (Application.Current is null)
                {
                    _ = new Application();
                }

                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                // Repositories and the bridge client are constructed, never connected: none of them
                // opens anything until a method is called, and Loaded never fires on an unshown
                // window. So this touches no database and no Revit session.
                var promoter = new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;");
                var catalogue = new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;");
                var options = new StandardDetailsMasterPublishOptions(
                    @"\\example\AUTHORING\KOR-Standards-Authoring-R25.rvt",
                    @"\\example\MASTER\KOR-Standards-Master-R25.rvt",
                    @"\\example\bridge");
                var intake = new DetailIntake(new DrafterBridgeClient(options.BridgeRoot), options);

                // With the longest stop it can show (AuthoringFile), which has to wrap rather than be cut.
                var add = new AddDetailWindow(promoter, catalogue, intake, "lfinnigan@korstructural.com");
                ((System.Windows.Controls.TextBlock)add.FindName("StatusText")).Text =
                    "Revit is still showing the authoring file, so it could not be closed and opened again. Close it on the Revit computer, then try again. No number was used. "
                    + "The published master may still be open on the Revit computer; close it there without saving.";
                written += Render(add, Path.Combine(outputDirectory, "add-detail.png"));
                written += Render(new EditDetailWindow("KOR-D-00417", "BASEMENT WALL SECTION - 2 LEVELS, HOOK VERTS", "Concrete"),
                    Path.Combine(outputDirectory, "edit-detail.png"));
                written += Render(new RetireDetailWindow("KOR-D-00417", "BASEMENT WALL SECTION - 2 LEVELS, HOOK VERTS"),
                    Path.Combine(outputDirectory, "retire-detail.png"));
                // Row 9672: the same dialog asking why a project set is retired.
                written += Render(RetireDetailWindow.ForProjectSet(new ProjectSetRow(77, "job", "30816-02", "Typical details for the drafter", "", 3)),
                    Path.Combine(outputDirectory, "retire-project-set.png"));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // A hard join, not an open-ended one: if a window ever does manage to raise a modal, this
        // fails with a message instead of wedging the suite the way an earlier full run did.
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the intake windows did not finish within two minutes.");
        Assert.True(failure is null, $"An intake window failed to build or render: {failure}");
        Assert.Equal(4, written);
    }

    /// <summary>
    /// The composer's Project set area (row 9666), as a contributor-and-gatekeeper sees it: the panel, the office toggle,
    /// a set's sheets listed and the save/combine buttons. Same method as above - built, never shown, no database touched
    /// (the sheets are put in the list directly). Writes sheet-composer-project-set.png for a person to look at; what it
    /// cannot see is a clipped label, which is why the PNG is looked at, not counted.
    /// </summary>
    [Fact]
    public void The_composer_project_set_area_builds_and_renders()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        var visible = new System.Collections.Generic.List<string>();
        var minimumDetailsHeight = 0.0;
        Visibility newSetBoxWithSetChosen = Visibility.Visible, shellBoxInOffice = Visibility.Collapsed, newSetBoxInOffice = Visibility.Collapsed;
        string combineHint = "", officeJob = "", saveLabel = "", officeHidden = "", backToJob = "";
        var detailsScroll = System.Windows.Controls.ScrollBarVisibility.Disabled;
        var noRevitWrite = "";

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                var catalogue = new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;");
                var promoter = new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;");
                var window = new SheetComposerWindow(catalogue, null, canPublish: true,
                    projectSetWriter: promoter, canContribute: true, actorIdentity: "lfinnigan@korstructural.com");
                // A job with one saved set chosen, its first sheet on the canvas and selected: the Name box holds THAT
                // sheet's name (the first version of this render selected row 2 under row 1's name - a setup fault, since
                // selecting a row never loads it; the list now marks the sheet that is on the canvas).
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                window.ProjectNumberBox.Text = "30816-02";
                var set = new ProjectSetRow(41, "job", "30816-02", "Typical details for the drafter", "Use the project's own grid lines.", 3);
                typeof(SheetComposerWindow).GetMethod("ApplySetChoices", Private)!.Invoke(window, new object?[] { new[] { set }, set.Id });
                var sheets = (System.Collections.ObjectModel.ObservableCollection<ProjectSheetRow>)typeof(SheetComposerWindow)
                    .GetField("_setSheets", Private)!.GetValue(window)!;
                var first = new ProjectSheetRow(1, 1, "Foundations and slab edges", null, 914.4, 609.6, 3);
                sheets.Add(first);
                sheets.Add(new ProjectSheetRow(2, 2, "Retaining wall at the lane", null, 914.4, 609.6, 3));
                sheets.Add(new ProjectSheetRow(3, 3, "Roof framing", null, 914.4, 609.6, 4));
                window.SetSheetsList.SelectedIndex = 0;
                // Sheet 1 put on the canvas by the same code Edit sheet runs after its database read (no art: placeholders).
                ProjectPlacementRow Stored(int order, string number, string title, double left, double top, string instruction) =>
                    new(first.Id, order, number, title, instruction, left, top, 200, 140, null, null, null, null, null, null, null);
                window.ShowSheetOnCanvas(set, first, new[]
                {
                    Stored(1, "KOR-D-01004", "Strip footing at grid C", 20, 20, "Widen the footing to 900 at grid C."),
                    Stored(2, "KOR-D-01014", "Pile cap - 3 piles", 260, 20, "Use four piles, not three."),
                    Stored(3, "KOR-D-01362", "Slab edge at lobby", 20, 200, ""),
                }, new System.Collections.Generic.Dictionary<string, System.Windows.Media.Imaging.BitmapSource?>());
                saveLabel = $"{window.SaveToProjectButton.Content}|{window.SaveToProjectButton.IsEnabled}|{window.PlacementsGrid.Items.Count}|{window.SheetNameBox.Text}|{window.SetSheetsList.Items[0]}";
                detailsScroll = window.DetailsGrid.HorizontalScrollBarVisibility;
                // Save to master and Open saved sheet are gone (8 Dec 2026): the footer holds only the PDF output.
                noRevitWrite = $"{window.FindName("SaveButton") is null}|{window.FindName("OpenPdfButton") is null}|{window.FindName("SheetNumberLabel") is null}|{window.PlacementSummaryText.Text}";

                foreach (var element in new FrameworkElement[] { window.ProjectSetPanel, window.OfficeSetsCheckBox, window.SaveToProjectButton,
                             window.CombinePdfButton, window.SetSheetsList, window.SheetUpButton, window.FindSetsButton, window.RetireSetButton })
                {
                    if (element.Visibility == Visibility.Visible) visible.Add(element.Name);
                }

                newSetBoxWithSetChosen = window.NewSetNameBox.Visibility;
                combineHint = window.ProjectSetHintText.Text;

                // At the window's design size and at its minimum, arranged at that exact size: measured to its desired
                // size the composer's star rows collapse and the picture hides how much room the details list keeps.
                Render(window, Path.Combine(outputDirectory, "sheet-composer-project-set.png"), new Size(window.Width, window.Height));
                // Row 10472: Find details is the shared browser, taller than the old list; at the minimum height the job set folds by itself on
                // steps not its own, and on its own steps (this one: Combine PDF) Hide folds it. Measured with it folded, as Hide leaves it.
                var designHeight = window.Height;
                window.Height = window.MinHeight;
                window.JobSetFoldButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Render(window, Path.Combine(outputDirectory, "sheet-composer-project-set-min.png"), new Size(window.MinWidth, window.MinHeight));
                minimumDetailsHeight = window.JobSetBody.Visibility == Visibility.Collapsed ? window.DetailsGrid.ActualHeight : -1;
                window.Height = designHeight;
                window.JobSetFoldButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                // The gatekeeper's office sets: ticking the box loads nothing before the window is shown (IsLoaded), and the
                // shell sheet-number box must appear, with the new-set name box, since no office set is chosen yet.
                window.OfficeSetsCheckBox.IsChecked = true;
                shellBoxInOffice = window.ShellSheetNumberBox.Visibility;
                newSetBoxInOffice = window.NewSetNameBox.Visibility;
                officeJob = window.ProjectNumberBox.Text + "|" + window.ProjectInstructionsBox.Text + "|" + window.SheetNameBox.Text; // put aside
                officeHidden = $"{window.ProjectHandoffRow.Visibility}|{window.ProjectInstructionsBox.Visibility}|{window.ProjectSetTitleText.Text}|{window.PlacementsGrid.Items.Count}|{window.PlacementsGrid.Columns[2].Visibility}|{window.GuideText.Text}";
                Render(window, Path.Combine(outputDirectory, "sheet-composer-project-set-office.png"), new Size(window.Width, window.Height));
                window.OfficeSetsCheckBox.IsChecked = false;
                backToJob = window.ProjectNumberBox.Text + "|" + window.SheetNameBox.Text + "|" + window.ProjectHandoffRow.Visibility + "|" + window.PlacementsGrid.Items.Count;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the composer did not finish within two minutes.");
        Assert.True(failure is null, $"The composer failed to build or render: {failure}");
        Assert.Equal(8, visible.Count);
        // The project panel shares the left column with the approved-details list: at the window's minimum size the
        // list must still show several rows (a DataGrid row is ~22 px plus its header).
        Assert.True(minimumDetailsHeight >= 100, $"At the minimum window size the details list is {minimumDetailsHeight:0} px tall.");
        Assert.Equal(Visibility.Collapsed, newSetBoxWithSetChosen);   // a set is chosen: no new-set name box
        // The set's sheet 1 is on the canvas: its 3 details are in the grid, the button replaces it, the list says so.
        Assert.Equal("Update in set|True|3|Foundations and slab edges|1.  Foundations and slab edges  (3 details)  - on the canvas", saveLabel);
        Assert.Equal("Ready: Update in set replaces this sheet; Combine PDF prints the set.", combineHint); // the button and its status: one source
        Assert.Equal("True|True|True|3 detail(s)", noRevitWrite); // no Revit write, no master number, the count reads as the sheet's
        // Item 5 of the 7 Dec review asked for the old list's sideways scroll. Since row 10472 Find details is the main window's browser, whose
        // columns fit the width it has (the title takes what is left), as on the Details tab: nothing to scroll sideways to.
        Assert.Equal(System.Windows.Controls.ScrollBarVisibility.Disabled, detailsScroll);
        Assert.Equal(Visibility.Visible, shellBoxInOffice);
        Assert.Equal(Visibility.Visible, newSetBoxInOffice);
        Assert.Equal("office||", officeJob);
        Assert.Equal("Collapsed|Collapsed|Office standard sheets|0|Collapsed|Office sheet: pick an office set (Find sets), or name a new one.", officeHidden); // the job sheet is put aside, canvas too
        Assert.Equal("30816-02|Foundations and slab edges|Visible|3", backToJob);       // and comes back whole
    }

    /// <summary>
    /// Measure/Arrange/Render rather than Show: showing raises Loaded, and these windows load their
    /// data there — Add detail would go to the bridge and, on failure, raise a modal nothing can
    /// dismiss. Layout needs none of that.
    /// </summary>
    private static int Render(Window window, string path, Size? exact = null)
    {
        var width = double.IsNaN(window.Width) || window.Width <= 0 ? 1000 : window.Width;
        var height = double.IsNaN(window.Height) || window.Height <= 0 ? 700 : window.Height;

        // The window's CONTENT, not the window. A Window that has never been shown has no realized
        // visual of its own and renders blank — its content tree renders correctly. The chrome is
        // the operating system's anyway, so nothing about the layout under test is lost.
        var root = window.Content as FrameworkElement
                   ?? throw new InvalidOperationException($"{window.GetType().Name} has no FrameworkElement content to render.");

        // SizeToContent windows declare no Height, so measure to infinity and take what it asks for.
        // An exact size (a fixed-size window with star rows) is arranged at that size instead.
        var available = exact ?? new Size(width, double.IsNaN(window.Height) || window.Height <= 0 ? double.PositiveInfinity : height);
        root.Measure(available);
        var desired = exact ?? new Size(width, Math.Min(root.DesiredSize.Height, 4000));
        root.Arrange(new Rect(desired));
        root.UpdateLayout();

        var target = new RenderTargetBitmap((int)desired.Width, (int)Math.Max(desired.Height, 1), 96, 96, PixelFormats.Pbgra32);
        target.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        Assert.True(new FileInfo(path).Length > 4096, $"{Path.GetFileName(path)} rendered essentially empty.");
        return 1;
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Services;
using Kor.Operations.StandardDetails;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Opens the real Standard Details window against the LIVE catalogue, switches to the Sheets tab, selects
/// the first sheet, and renders each state to a PNG to look at (%TEMP%\kor-standard-details-live).
///
/// WHY: the window loads its data on Loaded, which IntakeScreensRenderTests deliberately never raises,
/// and a session that cannot read the screen (30 Oct 2026: CopyFromScreen "handle is invalid", PrintWindow
/// blank) has no other way to see the catalogue as an engineer does. Board row 103: Jim could not find
/// the cover sheets; this shows whether the Sheets tab now lists them, grouped, with their drawing.
///
/// WHAT IT COVERS: that the window opens on the installed app's own connections (C:\KOR-Operations, read
/// only - nothing is written), lists details, switches to Sheets and lists exactly the five collections
/// with their sheet counts (an empty collection is never listed: groups come from rows), shows S1.03's
/// stored drawing and its 30 recorded details, that the drawing zooms in place and Fit shows it whole (row 10472:
/// it calls the zoom's Wheel, Grab, Drag and Let itself, so the mouse events that call them are not exercised),
/// and that clicking the first of the sheet's details lands on that detail in the Details tab. WHAT IT DOES NOT COVER: whether the layout looks good (look at the PNGs), scrolling
/// (a virtualised list renders only what fits), the other 56 sheets' lists, or Approve/Reject/Open PDF.
/// A same-class fault it would NOT catch: a sheet whose OnSheet records are missing in the database shows
/// "No catalogued details" correctly here - the harness checks the window against the data, not the data
/// against Nelson's master (detail_drawings.py checksheets/order do that).
/// Skipped (passes without doing anything) on a machine without the installed app's config.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]    // never beside IntakeScreensRenderTests: see that class
public sealed class StandardDetailsLiveRenderTests
{
    internal const string InstalledConfig = @"C:\KOR-Operations\Kor.Operations.App.dll.config";

    [Fact]
    public void Sheets_tab_lists_the_cover_sheets_live()
    {
        if (!File.Exists(InstalledConfig))
        {
            return;
        }

        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        string summary = "";

        string?[]? usualRoles = null; // set when the window opens as a gatekeeper; put back below whatever the render did
        var thread = new Thread(() =>
        {
            try
            {
                // the window's loads are async: without the dispatcher's context on this thread their continuations
                // resume on the thread pool and touch the UI from there (first run, 30 Oct: the testhost crashed in
                // SetActivityMessage). The app's UI thread has this context; a bare thread does not.
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (Application.Current is null)
                {
                    _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }

                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                AppServices.Initialize(BuildServices(XDocument.Load(InstalledConfig)));

                // Row 10472 (Ian 22 Dec): the Parts tab is the gatekeeper's, so this window is a gatekeeper's.
                usualRoles = StandardDetailsEngineerWalkTests.SetRoles(new[] { "*", "nobody", "nobody" });
                var window = new StandardDetailsWindow
                {
                    Left = -20000, Top = -20000, Width = 1600, Height = 1000,
                    ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                var grid = window.DocumentsGrid;

                Pump(() => grid.Items.Count > 0, TimeSpan.FromSeconds(60));
                var details = grid.Items.Count;
                Render(window, Path.Combine(outputDirectory, "1-details.png"));

                window.SheetsTab.IsChecked = true;
                Pump(() => grid.Items.Count > 0 && grid.Items.Count != details, TimeSpan.FromSeconds(30));
                var sheets = grid.Items.Cast<object>().ToList();
                var groups = sheets.Select(x => (string?)x.GetType().GetProperty("GroupName")?.GetValue(x) ?? "")
                    .GroupBy(x => x).Select(g => $"{g.Key} {g.Count()}").ToList();
                Render(window, Path.Combine(outputDirectory, "2-sheets.png"));

                // Row 10472 W2 item 1: the collections closed at first, each with a box that ticks it whole and an Open PDF; + Create New Sheet
                var expanders = Descendants<GroupToggle>(grid).ToList();
                var firstHeader = (FrameworkElement)expanders[0].Parent; // the header, in the rows' columns
                Assert.Equal(groups.Count, expanders.Count);
                Assert.All(expanders, x => Assert.False(x.IsChecked));
                Assert.True(window.CreateSheetButton.IsVisible, "+ Create New Sheet is not over the collections");
                var firstGroup = (System.Windows.Data.CollectionViewGroup)expanders[0].DataContext;
                var firstBox = Descendants<CheckBox>(firstHeader).First(x => x.IsVisible);
                // the header's box over the rows' boxes, and every Open PDF at the same place (cold look 21 Dec)
                var openPdfs = expanders.Select(x => Descendants<Button>((FrameworkElement)x.Parent).First(b => b.IsVisible)).ToList();
                Assert.Single(openPdfs.Select(b => Math.Round(b.TranslatePoint(new Point(), grid).X)).Distinct());
                firstBox.IsChecked = !firstBox.IsChecked; // as a click: IsChecked first, then Click
                firstBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => true, TimeSpan.Zero);
                Assert.Equal($"{firstGroup.ItemCount} sheets picked", window.PickCountText.Text);
                Assert.True(firstBox.IsChecked == true);
                expanders[0].IsChecked = true;
                Pump(() => true, TimeSpan.Zero);
                var rowBox = Descendants<CheckBox>(grid).First(x => x.IsVisible && x.DataContext is not System.Windows.Data.CollectionViewGroup);
                Assert.Equal(rowBox.TranslatePoint(new Point(), grid).X, firstBox.TranslatePoint(new Point(), grid).X, 1.0);
                Render(window, Path.Combine(outputDirectory, "2b-sheets-collection-open-ticked.png"));
                Assert.All(Descendants<CheckBox>(grid).Where(x => x.IsVisible && x.DataContext is not System.Windows.Data.CollectionViewGroup), x => Assert.True(x.IsChecked));
                firstBox.IsChecked = !firstBox.IsChecked;
                firstBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => true, TimeSpan.Zero);
                Assert.Equal(Visibility.Collapsed, window.PickBar.Visibility);
                string? collectionPdf = null;
                var usualOpen = StandardDetailsSheetComposer.OpenTempPdf;
                StandardDetailsSheetComposer.OpenTempPdf = path => collectionPdf = path;
                try
                {
                    var open = Descendants<Button>(firstHeader).First(x => x.IsVisible && x.ToolTip is string tip && tip.StartsWith("Open this whole collection"));
                    open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Pump(() => collectionPdf is not null && window.ActivityMessageText.Text.Contains("no PDF of the whole set"), TimeSpan.FromSeconds(120));
                }
                finally { StandardDetailsSheetComposer.OpenTempPdf = usualOpen; }
                using (var set = UglyToad.PdfPig.PdfDocument.Open(collectionPdf!)) Assert.Equal(firstGroup.ItemCount, set.NumberOfPages);
                File.Copy(collectionPdf!, Path.Combine(outputDirectory, "2c-collection.pdf"), overwrite: true);
                File.Delete(collectionPdf!);

                // S1.03 carries 30 details on Nelson's master: its list must show them
                var s103 = sheets.First(x => ((string?)x.GetType().GetProperty("Title")?.GetValue(x) ?? "").StartsWith("S1.03 "));
                grid.SelectedItem = s103;
                grid.ScrollIntoView(s103);
                Pump(() => window.PreviewImage.Visibility == Visibility.Visible && window.PreviewImage.Source is not null
                           && window.SheetDetailsPanel.Visibility == Visibility.Visible, TimeSpan.FromSeconds(30));
                var onSheet = window.SheetDetailsWrap.Children.OfType<Button>().ToList();
                var preview = window.PreviewImage.Visibility == Visibility.Visible && window.PreviewImage.Source is not null;
                Render(window, Path.Combine(outputDirectory, "3-sheet-S1.03.png"));

                // Row 10472 W2 item 4: a moved catalogue mark reads the list again by itself, S1.03 still selected and its group open.
                window.CatalogueWatch.Moved("a mark the catalogue never has");
                var reread = window.CatalogueTickAsync();
                Pump(() => reread.IsCompleted, TimeSpan.FromSeconds(60));
                Assert.True(reread.IsCompletedSuccessfully, $"{reread.Exception}");
                Assert.StartsWith("The catalogue changed", window.ActivityMessageText.Text);
                Assert.StartsWith("S1.03 ", (string?)grid.SelectedItem?.GetType().GetProperty("Title")?.GetValue(grid.SelectedItem));
                Assert.Contains(window.Browser.OpenGroups, x => x == (string?)grid.SelectedItem!.GetType().GetProperty("GroupName")?.GetValue(grid.SelectedItem));
                Pump(() => window.PreviewImage.Source is not null && window.SheetDetailsWrap.Children.Count > 0, TimeSpan.FromSeconds(30));

                // Row 10472 W2 item 2: zoom in place, as three wheel turns at the drawing's middle would, then a drag; Fit shows it whole
                var middle = new Point(window.PreviewImage.ActualWidth / 2, window.PreviewImage.ActualHeight / 2);
                Assert.True(window.FitPreviewButton.Visibility != Visibility.Visible, "Fit is shown on a drawing already fitted.");
                for (var turn = 0; turn < 3; turn++) window.PreviewZoom.Wheel(120, middle);
                window.PreviewZoom.Grab(new Point(300, 300));
                window.PreviewZoom.Drag(new Point(380, 340));
                window.PreviewZoom.Let();
                Pump(() => true, TimeSpan.Zero);
                Assert.Equal(Visibility.Visible, window.FitPreviewButton.Visibility);
                Render(window, Path.Combine(outputDirectory, "3b-sheet-S1.03-zoomed.png"));
                // Row 10472 W2 (lead, 21 Dec): the list read again by itself keeps the zoom of a drawing that did not change.
                var zoomedView = window.PreviewZoom.Matrix;
                window.CatalogueWatch.Moved("another mark the catalogue never has");
                var again = window.CatalogueTickAsync();
                Pump(() => again.IsCompleted, TimeSpan.FromSeconds(60));
                Pump(() => window.PreviewImage.Source is not null && !window.PreviewZoom.IsFitted, TimeSpan.FromSeconds(30));
                Assert.Equal(zoomedView, window.PreviewZoom.Matrix);
                window.FitPreviewButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(window.PreviewZoom.IsFitted && window.FitPreviewButton.Visibility != Visibility.Visible, "Fit did not show the drawing whole.");

                // a click on the first detail jumps to it in Details
                var target = (string)onSheet[0].Tag;
                // These filters hid the linked detail before JumpToDetailAsync cleared them.
                window.SearchBox.Text = "deliberately unmatched filter";
                ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().First(x => (string?)x.Content == "Steel").IsChecked = true;
                onSheet[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => window.DetailsTab.IsChecked == true
                           && (string?)grid.SelectedItem?.GetType().GetProperty("DetailNumber")?.GetValue(grid.SelectedItem) == target,
                     TimeSpan.FromSeconds(30));
                var landed = (string?)grid.SelectedItem?.GetType().GetProperty("DetailNumber")?.GetValue(grid.SelectedItem);
                Render(window, Path.Combine(outputDirectory, "4-jumped-to-detail.png"));

                summary = $"details {details}; sheets {sheets.Count} in {groups.Count} collections: {string.Join("; ", groups)}; " +
                          $"preview shown {preview}; S1.03 lists {onSheet.Count} details; jump to {target} landed on {landed}; " +
                          $"details tab {window.DetailsTab.IsChecked}";

                window.PartsTab.IsChecked = true;
                window.DetailsTab.IsChecked = true;
                window.PartsTab.IsChecked = true;
                var settled = DateTime.UtcNow.AddSeconds(2);
                Pump(() => DateTime.UtcNow >= settled && grid.Items.Count == 313, TimeSpan.FromSeconds(30));
                Assert.Equal(313, grid.Items.Count);
                Assert.All(grid.Items.Cast<object>(), row => Assert.Equal(true, row.GetType().GetProperty("IsPart")?.GetValue(row)));
                Assert.Contains("288 approved", window.HeroSummaryText.Text.Replace('\u00A0', ' '));
                Render(window, Path.Combine(outputDirectory, "5-parts-after-fast-switch.png"));
                window.Close();

                var config = XDocument.Load(InstalledConfig);
                var connection = config.Descendants("connectionStrings").Elements("add")
                    .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value;
                var repository = new KorStandardsReadRepository(connection);
                var read = Task.Run(async () => new[] {
                    await repository.LoadRenderedPdfAsync("detail", "KOR-D-01004"),
                    await repository.LoadRenderedPdfAsync("detail", "KOR-D-01014") });
                Pump(() => read.IsCompleted, TimeSpan.FromSeconds(30));
                var art = read.GetAwaiter().GetResult(); // sync-over-async OK: Task.Run off the STA thread, pumped above until it completed
                Assert.All(art, bytes => Assert.NotNull(bytes));
                var previewRead = Task.Run(() => CapturedDetailPdf.RenderPreviewAsync(art[1]!));
                Pump(() => previewRead.IsCompleted, TimeSpan.FromSeconds(30));
                var renderedPreview = previewRead.GetAwaiter().GetResult(); // sync-over-async OK: Task.Run off the STA thread, pumped above until it completed
                Assert.Equal(2400, Math.Max(renderedPreview.Width, renderedPreview.Height));
                Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, renderedPreview.Png.Take(8).ToArray());
                File.WriteAllBytes(Path.Combine(outputDirectory, "publish-preview-verified.png"), renderedPreview.Png);
                var projectRead = Task.Run(async () => (
                    Drawing: await repository.LoadProjectDrawingAsync("KOR-D-01014"),
                    Bindings: await repository.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true)));
                Pump(() => projectRead.IsCompleted, TimeSpan.FromSeconds(30));
                var projectSource = projectRead.GetAwaiter().GetResult(); // sync-over-async OK: Task.Run off the STA thread, pumped above until it completed
                Assert.NotNull(projectSource.Drawing);
                Assert.NotNull(projectSource.Drawing.Pdf);
                Assert.Contains(projectSource.Bindings, x => x.DetailNumber == "KOR-D-01014");
                var handoff = CustomPdfSheetComposer.BuildWithReport(new CustomSheetSpec(914.4, 609.6, null,
                    "Engineer-to-drafter workflow verification", "test", DateTime.UtcNow,
                    new[] { new CustomSheetPlacementSpec("KOR-D-01014", projectSource.Drawing.Pdf, 20, 100, 650, 350,
                        projectSource.Drawing.Title, "Example only: coordinate the marked project locations before drafting.",
                        SheetComposerWindow.CaptureSource(projectSource.Drawing.CapturedAtUtc)) },
                    "WORKFLOW CHECK", "Demonstration only; no engineering changes are specified by this test."));
                Assert.Empty(handoff.ArtIssues);
                File.WriteAllBytes(Path.Combine(outputDirectory, "project-handoff-verified.pdf"), handoff.Pdf);
                // A print with no Project #: an office standard sheet's own (the one-off "personal" PDF went on 22 Dec).
                var officePrint = CustomPdfSheetComposer.BuildWithReport(new CustomSheetSpec(914.4, 609.6, null,
                    "Office sheet print verification", "test", DateTime.UtcNow, new[] {
                        new CustomSheetPlacementSpec("KOR-D-01004", art[0], 20, 20, 150, 75),
                        new CustomSheetPlacementSpec("KOR-D-01014", art[1], 195, 20, 300, 150) }));
                Assert.Empty(officePrint.ArtIssues);
                File.WriteAllBytes(Path.Combine(outputDirectory, "office-print-verified.pdf"), officePrint.Pdf);
                var review = ReviewSetComposer.BuildWithReport(new ReviewSetSpec("Current-content review", "Two sample drawings",
                    "test", DateTime.UtcNow, new[] {
                        new ReviewSetItem("KOR-D-01004", "Stored drawing", "Concrete", "typical", "Approved", art[0]),
                        new ReviewSetItem("KOR-D-01014", "Stored drawing", "Concrete", "typical", "Approved", art[1]) }));
                Assert.Empty(review.ArtIssues);
                File.WriteAllBytes(Path.Combine(outputDirectory, "review-verified.pdf"), review.Pdf);

                var composer = new SheetComposerWindow(repository, null, canPublish: false)
                { Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
                composer.Show();
                Pump(() => composer.DetailsGrid.Items.Count > 1 && composer.SearchBox.IsEnabled, TimeSpan.FromSeconds(30));
                composer.SearchBox.Text = "KOR-D-01014";
                composer.SearchBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(composer), 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                Pump(() => composer.DetailsGrid.Items.Count == 1, TimeSpan.FromSeconds(30));
                Assert.Single(composer.DetailsGrid.Items.Cast<object>());
                Render(composer, Path.Combine(outputDirectory, "6-composer-enter-search.png"));
                composer.Close();

                var transactions = Environment.GetEnvironmentVariable("KOR_FILESYNC_KORTRANSMITTALSDB")
                    ?? config.Descendants("connectionStrings").Elements("add")
                        .First(x => (string?)x.Attribute("name") == "KorTransmittalsDb").Attribute("connectionString")!.Value;
                // As a gatekeeper: the catalogue history is the gatekeeper's since 22 Dec (anyone else gets the Proposals tab alone).
                var registers = new RegistersWindow(repository, new StandardDetailsRepository(transactions), null, canApproveReject: true, "test")
                { Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
                registers.Show();
                Pump(() => registers.ReviewHistoryGrid.Items.Count > 0, TimeSpan.FromSeconds(30));
                Assert.NotEmpty(registers.ReviewHistoryGrid.Items.Cast<object>());
                registers.HistoryTab.IsSelected = true;
                Render(registers, Path.Combine(outputDirectory, "7-existing-review-history.png"));
                registers.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        // The usual roles go back whatever the render did, also when it did not finish: a timeout left this process a gatekeeper for the
        // tests after it (the Join's assert threw before the roles were put back).
        bool ended;
        try { ended = thread.Join(TimeSpan.FromMinutes(3)); }
        finally { if (usualRoles is not null) StandardDetailsEngineerWalkTests.SetRoles(usualRoles); }
        Assert.True(ended, "The live Standard Details render did not finish within three minutes.");
        Assert.True(failure is null, $"The live Standard Details render failed: {failure}");
        File.WriteAllText(Path.Combine(outputDirectory, "summary.txt"), summary);
        // exactly the five collections, each with sheets in it: an empty collection is never listed
        Assert.Contains("sheets 57 in 5 collections: Concrete tower - D 11; Concrete tower - E 8; Concrete tower - E1 8; " +
                        "Wood frame - D 17; Wood frame - E1 13;", summary);
        Assert.Contains("preview shown True", summary);
        Assert.Contains("S1.03 lists 30 details", summary);
        Assert.Matches(@"jump to (KOR-D-\d{5}) landed on \1; details tab True", summary);
    }

    /// <summary>
    /// The 15 Dec walk's trap, on the real windows and the live catalogue: the main window on Steel, then Compose Sheet. The
    /// composer must offer every approved detail, find a concrete number, and say so when a search finds nothing. Nothing is
    /// written. Renders compose-from-steel*.png to look at. On a machine without the installed app's config it passes doing
    /// nothing, so a green there proves nothing. Does not cover: the type list (the composer takes neither filter:
    /// StandardDetailsWindowUiTests), or the project-set area, which has no promoter connection here.
    /// </summary>
    [Fact]
    public void Compose_Sheet_opened_from_Steel_offers_every_discipline()
    {
        if (!File.Exists(InstalledConfig)) return;
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        int steelRows = 0, offered = 0, everyApproved = 0;
        string found = "", nothing = "", modeless = "", copied = "", closeAsked = "", sharedTick = "", beside = "", refused = "", together = "";
        string[] disciplines = Array.Empty<string>();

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
                var config = XDocument.Load(InstalledConfig);
                AppServices.Initialize(BuildServices(config));
                var connection = config.Descendants("connectionStrings").Elements("add")
                    .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value;
                var all = Task.Run(() => new KorStandardsReadRepository(connection).LoadSheetComposerDetailsAsync(""));
                Pump(() => all.IsCompleted, TimeSpan.FromSeconds(30));
                everyApproved = all.GetAwaiter().GetResult().Count; // sync-over-async OK: Task.Run off the STA thread, pumped above until it completed

                var window = new StandardDetailsWindow
                {
                    Left = -20000, Top = -20000, Width = 1600, Height = 1000,
                    ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                Pump(() => window.DocumentsGrid.Items.Count > 0, TimeSpan.FromSeconds(60));
                var unfiltered = window.Browser.Rows.Count;
                ((Panel)window.ChipAll.Parent).Children.OfType<RadioButton>().First(x => (string?)x.Content == "Steel").IsChecked = true;
                Pump(() => window.Browser.Rows.Count > 0 && window.Browser.Rows.Count != unfiltered, TimeSpan.FromSeconds(30));
                steelRows = window.Browser.Rows.Count;

                // Compose Sheet is not a dialog (row 10472, Ian 21 Dec): the click returns with the composer open and the main window
                // still enabled, and a second click brings the same composer forward rather than opening another.
                Exception? inside = null;
                var mainClosed = false;
                window.Closed += (_, _) => mainClosed = true;
                window.ComposeSheetButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(() => window.Composer is not null, TimeSpan.FromSeconds(10));
                var firstComposer = window.Composer; // the second click brings this same one forward (the Application here may be another test's thread's: its Windows cannot be read)
                window.ComposeSheetButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                // Griffin 3.2-2 (final walk): one composer, a window of its own - not owned by the main window, which owns nothing.
                modeless = $"{(firstComposer is not null && ReferenceEquals(firstComposer, window.Composer) && firstComposer.IsVisible ? 1 : 0)} composer, owner {(window.Composer?.Owner is null ? "none" : "main")}, main owns {window.OwnedWindows.Count}, main enabled {window.IsEnabled}";
                {
                    var composer = window.Composer!;
                    composer.Left = -20000; // off the screen, as the main window is
                    // The main window's minute goes on while the composer is open (final walk, 4-2): a moved mark reads its list again.
                    window.CatalogueWatch.Moved("a third mark the catalogue never has");
                    var minute = window.CatalogueTickAsync();
                    Pump(() => minute.IsCompleted, TimeSpan.FromSeconds(60));
                    beside = window.ActivityMessageText.Text;
                    var answer = true;
                    // Every yes/no the composer asks is answered yes here, with no box on the screen, and kept to be read (the copy replaces the
                    // ticked detail; closing with unsaved work asks, review 6078).
                    var asked = new List<string>();
                    typeof(SheetComposerWindow).GetField("_ask", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .SetValue(composer, (Func<string, bool>)(q => { asked.Add(q); return answer; }));
                    try
                    {
                        void Search(string text)
                        {
                            composer.SearchBox.Text = text;
                            var load = composer.LoadDetailsAsync();
                            Pump(() => load.IsCompleted, TimeSpan.FromSeconds(30));
                            Assert.True(load.IsCompleted, "The composer's search did not finish.");
                        }

                        Search("");
                        offered = composer.FindBrowser.Rows.Count;
                        disciplines = composer.FindBrowser.Rows.Cast<object>()
                            .Select(x => (string?)x.GetType().GetProperty("Discipline")?.GetValue(x) ?? "").Distinct().OrderBy(x => x).ToArray();
                        Render(composer, Path.Combine(outputDirectory, "compose-from-steel.png"));
                        Search("01004"); // a concrete detail
                        found = string.Join(",", composer.FindBrowser.Rows.Cast<object>().Select(x => (string?)x.GetType().GetProperty("DetailNumber")?.GetValue(x)));
                        Render(composer, Path.Combine(outputDirectory, "compose-from-steel-search-01004.png"));
                        Search("no such detail");
                        nothing = composer.SummaryText.Text;
                        Render(composer, Path.Combine(outputDirectory, "compose-from-steel-nothing.png"));

                        // Griffin 3.2 (row 10472): a tick in Find details is a tick in the main window, and the detail is on the sheet.
                        Search("01004");
                        ((DocumentRow)composer.FindBrowser.Rows[0]!).IsPicked = true;
                        Pump(() => composer.PlacementsGrid.Items.Count == 1, TimeSpan.FromSeconds(30));
                        sharedTick = $"{composer.PlacementsGrid.Items.Count} on the sheet, main window ticked {window.Browser.Session.Picks.Contains("KOR-D-01004")}";
                        Render(composer, Path.Combine(outputDirectory, "compose-ticked-01004.png"));

                        // Griffin 1.2 (row 10472): a copy of a live office sheet on the canvas for a job (read only: nothing is saved).
                        var copy = composer.UseOfficeSheetAsync("Concrete tower - D", "D1.05");
                        Pump(() => copy.IsCompleted, TimeSpan.FromSeconds(60));
                        copied = $"{copy.IsCompleted && copy.Result} {composer.PlacementsGrid.Items.Count} {composer.SheetNameBox.Text}";
                        Render(composer, Path.Combine(outputDirectory, "compose-use-on-job-D1.05.png"));
                    }
                    catch (Exception ex) { inside = ex; }
                    finally
                    {
                        // The copy is unsaved, and the main window is closed with the composer open: it asks first (review 6078). A no keeps
                        // both open; a yes closes both. Asked here with no box on the screen.
                        var composerClosed = false;
                        composer.Closed += (_, _) => composerClosed = true;
                        answer = false;
                        window.Close();
                        refused = $"asked {asked.Count(q => q == SheetComposerWindow.CloseWithUnsavedWork)}, main open {window.IsVisible}, composer open {!composerClosed}";
                        answer = true;
                        window.Close();
                        together = $"main closed {mainClosed}, composer closed {composerClosed}";
                        closeAsked = asked.LastOrDefault() ?? "";
                    }
                }

                if (!mainClosed) window.Close();
                failure = inside;
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(3)), "Compose Sheet from Steel did not finish within three minutes.");
        Assert.True(failure is null, $"Compose Sheet from Steel failed: {failure}");
        File.WriteAllText(Path.Combine(outputDirectory, "compose-from-steel.txt"),
            $"Steel list {steelRows}; composer offers {offered} of {everyApproved}; disciplines {string.Join(", ", disciplines)}; 01004 finds {found}; nothing: {nothing}");
        Assert.Equal("1 composer, owner none, main owns 0, main enabled True", modeless);
        Assert.StartsWith("The catalogue changed", beside); // the minute's check goes on while the composer is open (final walk, 4-2)
        Assert.Equal("asked 1, main open True, composer open True", refused);
        Assert.Equal("main closed True, composer closed True", together);
        Assert.Equal("1 on the sheet, main window ticked True", sharedTick);
        Assert.StartsWith("True ", copied); // the live D1.05's details are copied (their count and the sheet's name follow)
        Assert.Equal(SheetComposerWindow.CloseWithUnsavedWork, closeAsked);
        File.AppendAllText(Path.Combine(outputDirectory, "compose-from-steel.txt"), Environment.NewLine + "use on job: " + copied);
        Assert.Equal(everyApproved, offered);
        Assert.True(offered > steelRows, $"The composer offers {offered}, the Steel list has {steelRows}.");
        Assert.Contains("Steel", disciplines);
        Assert.Contains("Concrete", disciplines);
        Assert.Contains("KOR-D-01004", found);
        Assert.Equal("No approved detail matches \"no such detail\".", nothing);
    }

    /// <summary>
    /// Row 9677: the 9 Dec walk's screens again, on the real windows and the live catalogue, rendered to walk9-*.png to look at
    /// (%TEMP%\kor-standard-details-live): the Parts header (9), the registers window as an approver sees it - subtitle (3),
    /// Details (4), Components (5) and Catalogue history (6) - and the composer's View column (7). Read only: the registers are
    /// given a promoter object on the READ connection so their approver buttons show; nothing is pressed. The disabled Approve
    /// (8) is StandardDetailsWindowUiTests.Off_looks_off_and_cut_text_says_so (approve-off-on.png): showing it here would need
    /// the approver role, which a testhost has only by changing process-wide settings (StandardDetailsUiHostTests).
    /// Does not cover: (1) and (2), which are data (vw_ProjectSetDetails, ProjectSet 1010), or any width but 1250x900.
    /// A same-class fault it would NOT catch: a column cut at a narrower window, or a history row a later field adds.
    /// </summary>
    [Fact]
    public void Walk_9_Dec_screens_live()
    {
        if (!File.Exists(InstalledConfig)) return;
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        string parts = "", subtitle = "", details = "", components = "", history = "", headers = "", hidden = "", myProposals = "";
        int historyRows = 0, captureRows = 0, artRows = 0;
        var publishLines = "";
        string?[]? usualRoles = null; // set when the window opens as a gatekeeper; put back below whatever the walk did
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var theme = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute);
                if (!Application.Current!.Resources.MergedDictionaries.Any(d => d.Source == theme))
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = theme });
                var config = XDocument.Load(InstalledConfig);
                AppServices.Initialize(BuildServices(config));
                string Conn(string name) => config.Descendants("connectionStrings").Elements("add")
                    .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
                var read = Conn("KorStandardsDb");

                // Row 10472 (Ian 22 Dec): the Parts tab is the gatekeeper's, so this window is a gatekeeper's.
                usualRoles = StandardDetailsEngineerWalkTests.SetRoles(new[] { "*", "nobody", "nobody" });
                var window = new StandardDetailsWindow
                {
                    Left = -20000, Top = -20000, Width = 1600, Height = 1000,
                    ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                Pump(() => window.DocumentsGrid.Items.Count > 0, TimeSpan.FromSeconds(60));
                window.PartsTab.IsChecked = true;
                var settled = DateTime.UtcNow.AddSeconds(2);
                Pump(() => DateTime.UtcNow >= settled && window.DocumentsGrid.Items.Cast<object>().Any()
                           && window.DocumentsGrid.Items.Cast<object>().All(r => Equals(r.GetType().GetProperty("IsPart")?.GetValue(r), true)), TimeSpan.FromSeconds(30));
                parts = window.HeroSummaryText.Text.Replace("\u00A0\u00A0·  ", "  ·  ").Replace('\u00A0', ' '); // as written, without its no-break spaces
                Render(window, Path.Combine(outputDirectory, "walk9-08-parts.png"));
                window.Close();

                var transactions = Environment.GetEnvironmentVariable("KOR_FILESYNC_KORTRANSMITTALSDB") ?? Conn("KorTransmittalsDb");
                var registers = new RegistersWindow(new KorStandardsReadRepository(read), new StandardDetailsRepository(transactions),
                    new KorStandardsPromoterRepository(read), canApproveReject: true, actorIdentity: "test")
                { Left = -20000, Top = -20000, Width = 1250, Height = 900, ShowInTaskbar = false, ShowActivated = false };
                registers.Show();
                Pump(() => registers.DetailsGrid.Items.Count > 0 && registers.ComponentsGrid.Items.Count > 0
                           && registers.ReviewHistoryGrid.Items.Count > 0, TimeSpan.FromSeconds(60));
                subtitle = registers.SubtitleText.Text;
                details = registers.DetailSummary.Text;
                components = registers.ComponentSummary.Text;
                hidden = string.Join(",", registers.DetailsGrid.Columns.Concat(registers.ComponentsGrid.Columns)
                    .Where(c => c.Visibility != Visibility.Visible).Select(c => (string)c.Header));
                Render(registers, Path.Combine(outputDirectory, "walk9-12-registers-details.png"));
                var tabs = (TabControl)registers.HistoryTab.Parent;
                tabs.SelectedIndex = 1;
                Pump(() => true, TimeSpan.Zero);
                Render(registers, Path.Combine(outputDirectory, "walk9-14-registers-components.png"));
                registers.HistoryTab.IsSelected = true;
                Pump(() => true, TimeSpan.Zero);
                var rows = registers.ReviewHistoryGrid.Items.Cast<System.Data.DataRowView>().ToList();
                historyRows = rows.Count;
                history = ((System.Data.DataView)registers.ReviewHistoryGrid.ItemsSource).Table!.TableName;
                headers = string.Join("|", registers.ReviewHistoryGrid.Columns.Select(c => (string)c.Header));
                if (rows.Count > 0 && rows[0].Row.Table.Columns.Contains("Field"))
                {
                    captureRows = rows.Count(r => ((string?)r["Field"])?.StartsWith("Drawing captured", StringComparison.Ordinal) == true);
                    publishLines = string.Join(" | ", rows.Where(r => (string?)r["DetailNumber"] == "Publish").Take(3).Select(r => $"{r["Field"]}: {r["ToValue"]}"));
                    artRows = rows.Count(r => (string?)r["Field"] is "Png" or "Pdf");
                }
                Render(registers, Path.Combine(outputDirectory, "walk9-15-registers-history.png"));
                registers.Close();

                // Ian 22 Dec (Griffin 4): Tools > My proposals - the same window as its Proposals tab alone, for an engineer and for a
                // gatekeeper. The three registers are not read there: their lists stay empty.
                foreach (var (gatekeeper, who) in new[] { (false, "engineer"), (true, "gatekeeper") })
                {
                    var mine = new RegistersWindow(new KorStandardsReadRepository(read), new StandardDetailsRepository(transactions),
                        new KorStandardsPromoterRepository(read), canApproveReject: gatekeeper, actorIdentity: "test", showProposals: true, proposalsOnly: true)
                    { Left = -20000, Top = -20000, Width = 1250, Height = 900, ShowInTaskbar = false, ShowActivated = false };
                    mine.Show();
                    Pump(() => mine.ProposalsSummary.Text.Length > 0, TimeSpan.FromSeconds(30));
                    Pump(() => false, TimeSpan.FromMilliseconds(500)); // time for a register to be read, were one read by mistake
                    myProposals += $"{who}: {mine.Title}, lists {mine.ProposalsShowing}, {mine.ProposalsSummary.Text}, "
                        + $"{mine.DetailsGrid.Items.Count + mine.ComponentsGrid.Items.Count + mine.ReviewHistoryGrid.Items.Count} register rows read; ";
                    Render(mine, Path.Combine(outputDirectory, $"walk9-my-proposals-{who}.png"));
                    mine.Close();
                }

                var composer = new SheetComposerWindow(new KorStandardsReadRepository(read), null, canPublish: false)
                { Left = -20000, Top = -20000, Width = 1600, Height = 1000, ShowInTaskbar = false, ShowActivated = false };
                composer.Show();
                Pump(() => composer.DetailsGrid.Items.Count > 1 && composer.SearchBox.IsEnabled, TimeSpan.FromSeconds(30));
                Render(composer, Path.Combine(outputDirectory, "walk9-18-composer.png"));
                composer.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bool ended; // the usual roles go back also when the walk did not finish (as in Sheets_tab_lists_the_cover_sheets_live)
        try { ended = thread.Join(TimeSpan.FromMinutes(3)); }
        finally { if (usualRoles is not null) StandardDetailsEngineerWalkTests.SetRoles(usualRoles); }
        Assert.True(ended, "The walk 9 Dec screens did not finish within three minutes.");
        Assert.True(failure is null, $"The walk 9 Dec screens failed: {failure}");
        var summary = $"parts: {parts}\nsubtitle: {subtitle}\ndetails: {details}\ncomponents: {components}\nhidden columns: {hidden}\nmy proposals: {myProposals}\n" +
                      $"history: {history}, {historyRows} rows, {captureRows} capture lines, {artRows} Png/Pdf lines; headers {headers}\npublish lines: {publishLines}";
        File.WriteAllText(Path.Combine(outputDirectory, "walk9.txt"), summary);
        Assert.Matches(@"^\d+ parts  ·  \d+ approved  ·  \d+ pending", parts);
        Assert.DoesNotContain("Read-only", subtitle);
        Assert.Matches(@"^engineer: My proposals, lists mine, \d+ of yours · \d+ open, 0 register rows read; gatekeeper: My proposals, lists mine, \d+ of yours · \d+ open, 0 register rows read; $", myProposals);
        Assert.DoesNotContain("Utc", headers);
        Assert.Equal("Catalogue changes", history); // the GovernanceLog view, as on the 9 Dec walk; else artRows proves nothing
        Assert.Equal(0, artRows);
        // Polish item 20: a publish's capture is a publish line, never "628 details" under Detail #.
        // It needs a publish among the lines read: with none this check passed on nothing, so none is now a failure that says so (22 Dec the
        // latest 1,000 lines hold three). Not covered: a publish older than the lines the window reads.
        Assert.True(publishLines.Length > 0, "No Publish line among the catalogue history's latest lines: how a publish's capture is shown was not checked by this run.");
        Assert.StartsWith("Drawing captured - ", publishLines);
    }

    /// <summary>
    /// "Open list as PDF" on the real drawings: the Steel, Concrete and Sheets lists built as the window builds them, every page
    /// checked by ReviewSetLayout, and the cover plus the pages with the longest titles and the largest and narrowest drawings
    /// rendered to list-*.png to look at. Read only; no PDF is opened. Like every test here it passes doing nothing on a machine
    /// without the installed app's config.
    /// </summary>
    [Theory]
    [InlineData("Steel", false)]
    [InlineData("Concrete", false)]
    [InlineData(null, true)]
    public async Task The_list_PDF_is_clean_on_the_real_catalogue(string? discipline, bool sheets)
    {
        if (!File.Exists(InstalledConfig)) return;
        var name = sheets ? "Sheets" : discipline!;
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(outputDirectory);
        var repository = new KorStandardsReadRepository(XDocument.Load(InstalledConfig).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);
        var items = new System.Collections.Generic.List<ReviewSetItem>();
        foreach (var row in await repository.LoadPaletteDetailsAsync("", discipline, null, isSheet: sheets, orderByViewGroup: sheets))
            items.Add(new ReviewSetItem(row.DetailNumber, row.Title, row.IsSheet ? row.ViewGroup : row.Discipline, row.IsSheet ? "sheet" : row.Kind, StandardDetailsWindow.DetailStatusLabel(row),
                await repository.LoadRenderedPdfAsync("detail", row.DetailNumber), row.CapturedAtUtc));
        Assert.NotEmpty(items);
        if (!sheets)
        {
            // each detail's own PDF (Open PDF) is made from the same page: every one must build
            foreach (var item in items.Where(x => x.Pdf is { Length: > 0 })) _ = ReviewSetComposer.BuildSingle(item);
            var own = ReviewSetComposer.BuildSingle(items[0]);
            await File.WriteAllBytesAsync(Path.Combine(outputDirectory, $"own-{name}.pdf"), own);
            await File.WriteAllBytesAsync(Path.Combine(outputDirectory, $"own-{name}.png"), (await CapturedDetailPdf.RenderPreviewAsync(own)).Png);
        }

        var spec = new ReviewSetSpec($"KOR Standard Details — {(sheets ? "Sheets" : "Details")} — {discipline ?? "All"}", $"{discipline ?? "All disciplines"} · all types",
            "ilalonde@korstructural.com", DateTime.UtcNow, items);
        var pdf = ReviewSetComposer.BuildWithReport(spec).Pdf;
        await File.WriteAllBytesAsync(Path.Combine(outputDirectory, $"list-{name}.pdf"), pdf);

        var sizes = items.Select(x => ReviewSetLayout.ArtSize(x.Pdf)).ToList();
        int pageCount;
        using (var doc = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(pdf), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import)) pageCount = doc.PageCount;
        var covers = pageCount - items.Count;
        var drawn = Enumerable.Range(0, items.Count).Where(i => sizes[i] is not null).ToList();
        var look = drawn.OrderByDescending(i => items[i].Title.Length).Take(5)
            .Concat(drawn.OrderByDescending(i => sizes[i]!.Value.Width * sizes[i]!.Value.Height).Take(4))
            .Concat(drawn.OrderBy(i => sizes[i]!.Value.Width).Take(3)).Distinct().Select(i => i + covers).Prepend(0).ToList();
        foreach (var old in Directory.GetFiles(outputDirectory, $"list-{name}-page*.png")) File.Delete(old);
        foreach (var p in look)
            await File.WriteAllBytesAsync(Path.Combine(outputDirectory, $"list-{name}-page{p + 1:000}.png"),
                (await CapturedDetailPdf.RenderPreviewAsync(ReviewSetLayout.SinglePage(pdf, p))).Png);

        var faults = ReviewSetLayout.Faults(spec);
        var widths = drawn.Select(i => sizes[i]!.Value.Width).OrderBy(x => x).ToList();
        await File.WriteAllLinesAsync(Path.Combine(outputDirectory, $"list-{name}.txt"), faults.Prepend(
            $"{items.Count} items, {pageCount} pages ({covers} cover); drawing widths {widths[0]:0}..{widths[widths.Count / 2]:0}..{widths[^1]:0} pt; "
            + $"longest title {items.Max(x => x.Title.Length)}; {faults.Count} fault(s)"));
        Assert.True(faults.Count == 0, $"{faults.Count} fault(s) in the {name} list: {string.Join("; ", faults.Take(20))}");
    }

    /// <summary>The three option sets StandardDetailsWindow reads on Loaded, from the installed app's own
    /// .config (the testhost has no App.config of the app's) - the same keys CompositionHelpers reads.</summary>
    internal static IServiceProvider BuildServices(XDocument config, bool withPromoter = false)
    {
        string Conn(string name) => config.Descendants("connectionStrings").Elements("add")
            .FirstOrDefault(x => (string?)x.Attribute("name") == name)?.Attribute("connectionString")?.Value ?? "";
        string Setting(string key) => config.Descendants("appSettings").Elements("add")
            .FirstOrDefault(x => (string?)x.Attribute("key") == key)?.Attribute("value")?.Value ?? "";

        return new ServiceCollection()
            .AddSingleton(new DatabaseOptions
            {
                KorStandardsDb = Conn("KorStandardsDb"),
                KorTransmittalsDb = Conn("KorTransmittalsDb"),
                // the promoter (write) login is left out on purpose: this harness only reads. The UI host (StandardDetailsUiHostTests)
                // asks for it, so the window offers what the app offers; its walk presses no write.
                KorStandardsPromoterDb = withPromoter ? Conn("KorStandardsPromoterDb") : "",
            })
            .AddSingleton(new StorageOptions
            {
                ProjectsRoot = Setting(AppConfigKeys.ProjectsRoot),
                StandardDetailsFileStorageRootPath = Setting(AppConfigKeys.StandardDetailsFileStorageRootPath),
                StandardDetailsAuthoringPath = Setting(AppConfigKeys.StandardDetailsAuthoringPath),
                // Row 10356: NEVER the office MASTER. Every window these tests open (this class, StandardDetailsEngineerWalkTests,
                // StandardDetailsUiHostTests) gets a MASTER path under this PC's temp folder: the publish lock that Reconcile, Add
                // detail, Open PDF and Export to CAD take (AuthoringFile) is written beside the MASTER path, and the roles walk's
                // Reconcile rewrote the live lock (\\Kor-fs01\...\MASTER\*.publish.lock, 18 Dec 13:19:48 = walk-roles.txt's second).
                StandardDetailsMasterPath = TestMasterPath(Setting(AppConfigKeys.StandardDetailsMasterPath)),
                StandardDetailsBridgeRoot = Setting(AppConfigKeys.StandardDetailsBridgeRoot),
            })
            .AddSingleton(new UserOptions())
            .BuildServiceProvider();
    }

    /// <summary>Row 10472 W2 item 4: the catalogue's mark reads on the live catalogue with the reader's login, as the history's newest line
    /// and a SHA-256 of the decisions, and reads the same twice when nothing changed (no false re-read each minute). It cannot change a
    /// decision (read only), so a mark that misses one is not caught here: LoadCatalogueStampAsync's summary says what the mark reads.</summary>
    [Fact]
    public async Task The_catalogue_mark_reads_and_holds_still()
    {
        if (!File.Exists(InstalledConfig)) return;
        var catalogue = new KorStandardsReadRepository(XDocument.Load(InstalledConfig).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);
        var first = await catalogue.LoadCatalogueStampAsync();
        Assert.Matches("^[0-9]+\\|[0-9A-F]{64}$", first);
        Assert.Equal(first, await catalogue.LoadCatalogueStampAsync());
    }

    /// <summary>Row 10356: whatever MASTER the installed config names, a live-config test window is given one under this PC's temp
    /// folder, with the same file name - so no test window can write the office MASTER's publish lock again.</summary>
    [Fact]
    public void A_live_config_test_window_never_gets_the_office_master()
    {
        const string office = @"\\Kor-fs01\Drafting\KOR-Standards\template\MASTER\KOR-Standard-Details-R24.rvt";
        var config = XDocument.Parse($"<configuration><appSettings><add key=\"{AppConfigKeys.StandardDetailsMasterPath}\" value=\"{office}\" /></appSettings><connectionStrings /></configuration>");

        var given = BuildServices(config).GetRequiredService<StorageOptions>().StandardDetailsMasterPath;

        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(given), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("KOR-Standard-Details-R24.rvt", Path.GetFileName(given));
        Assert.True(Directory.Exists(Path.GetDirectoryName(given)));
        Assert.DoesNotContain("Kor-fs01", given, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Row 10356: the MASTER path a live-config test window is given - the office MASTER's file name in a folder of this test
    /// process under this PC's temp folder (made here; no file is put in it). Nothing a test window does can then write beside the
    /// office MASTER.</summary>
    internal static string TestMasterPath(string liveMasterPath)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"kor-sd-test-master-{Environment.ProcessId}");
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(liveMasterPath);
        return Path.Combine(folder, string.IsNullOrWhiteSpace(name) ? "KOR-Standard-Details-R24.rvt" : name);
    }

    /// <summary>Runs the dispatcher until the condition holds or the time is up - the window's loads are
    /// async continuations on this thread, so nothing completes unless the dispatcher runs.</summary>
    internal static void Pump(Func<bool> done, TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (!done() && DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(50);
        }
        // one more pass so a load that just finished has laid out
        var last = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => last.Continue = false));
        Dispatcher.PushFrame(last);
    }

    internal static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var below in Descendants<T>(child)) yield return below;
        }
    }

    internal static void Render(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        var target = new RenderTargetBitmap((int)Math.Max(root.ActualWidth, 1), (int)Math.Max(root.ActualHeight, 1), 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}

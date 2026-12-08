#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Kor.Operations.StandardDetails;

public partial class SheetComposerWindow : Window
{
    private const double TitleBlockWidthMm = ProjectSheetFrame.PanelMm;
    private const double DefaultPlacementWidthMm = 155;
    private const double MinPlacementWidthMm = 45;
    private const double SnapGridMm = 5;

    // The sheet being composed. A new sheet is the 914.4 x 609.6 composer sheet with the 185 mm panel inside it; an
    // opened project sheet keeps its stored size, and an office sheet keeps its whole shell as drawing area (ProjectSheetFrame).
    private ProjectSheetFrame _frame = ProjectSheetFrame.DefaultJob;
    private double SheetWidthMm => _frame.PaperWidthMm;
    private double SheetHeightMm => _frame.PaperHeightMm;
    private double MaxPlacementWidthMm => _frame.Office ? _frame.DrawingWidthMm : _frame.DrawingWidthMm - 40;
    private static readonly TimeSpan OccupancyCheckTimeout = TimeSpan.FromSeconds(8);

    private readonly KorStandardsReadRepository _catalogRepository;
    private readonly StandardDetailsRepository? _governanceRepository;
    private readonly StandardDetailsSheetComposer? _composer;
    private readonly bool _canPublish;
    private readonly bool _groupSchemaAvailable;
    private readonly long? _selectedGroupId;
    private readonly Guid _actorUserId;
    private readonly string? _selectedDiscipline;
    private readonly string? _selectedKind;
    private readonly ObservableCollection<ComposerDetailDisplayRow> _details = new();
    private readonly ObservableCollection<ComposerPlacementDisplayRow> _placements = new();
    private double _sheetPxPerMm = 1;
    private bool _syncingPlacementFields;

    internal SheetComposerWindow(
        KorStandardsReadRepository catalogRepository,
        StandardDetailsRepository? governanceRepository,
        StandardDetailsSheetComposer? composer,
        bool groupSchemaAvailable,
        long? selectedGroupId,
        Guid actorUserId,
        bool canPublish,
        string? selectedDiscipline = null,
        string? selectedKind = null,
        KorStandardsPromoterRepository? projectSetWriter = null,
        bool canContribute = false,
        string? actorIdentity = null)
    {
        _projectSetWriter = projectSetWriter;
        _canContribute = canContribute;
        _actorIdentity = string.IsNullOrWhiteSpace(actorIdentity) ? Environment.UserName : actorIdentity.Trim();
        _catalogRepository = catalogRepository ?? throw new ArgumentNullException(nameof(catalogRepository));
        _governanceRepository = governanceRepository;
        _composer = composer;
        _canPublish = canPublish;
        _groupSchemaAvailable = groupSchemaAvailable;
        _selectedGroupId = selectedGroupId;
        _actorUserId = actorUserId;
        _selectedDiscipline = string.IsNullOrWhiteSpace(selectedDiscipline) ? null : selectedDiscipline.Trim();
        _selectedKind = string.IsNullOrWhiteSpace(selectedKind) ? null : selectedKind.Trim();
        InitializeComponent();
        MasterAssignmentsCheckBox.Visibility = canPublish ? Visibility.Visible : Visibility.Collapsed;
        DetailsGrid.ItemsSource = _details;
        PlacementsGrid.ItemsSource = _placements;
        PlacementItems.ItemsSource = _placements;
        _placements.CollectionChanged += Placements_CollectionChanged;
        SetSheetsList.ItemsSource = _setSheets;
        // Hidden, not greyed: someone who cannot build a project set never sees the controls (Ian #151076: contributors
        // and up). The office standard sheets are the gatekeeper's alone (#151079).
        var projectSets = _projectSetWriter is not null && ProjectSetAccess.CanSeeProjectSets(canContribute, canPublish);
        ProjectSetPanel.Visibility = projectSets ? Visibility.Visible : Visibility.Collapsed;
        OfficeSetsCheckBox.Visibility = projectSets && ProjectSetAccess.CanSeeOfficeSets(canPublish) ? Visibility.Visible : Visibility.Collapsed;
        ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
        ToggleBusy(false);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateSheetCanvas();
        await LoadDetailsAsync();
        UpdatePlacementSummary();
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        await LoadDetailsAsync();
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy)
        {
            e.Handled = true;
            await LoadDetailsAsync();
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadDetailsAsync();
    }

    private async Task LoadDetailsAsync()
    {
        // Load the catalogue first, then annotate occupancy without delaying the usable list.
        var generation = ++_loadGeneration;

        ToggleBusy(true);
        SummaryText.Text = "Loading approved details…";
        try
        {
            var rows = await _catalogRepository.LoadSheetComposerDetailsAsync(SearchBox.Text?.Trim() ?? string.Empty, _selectedDiscipline, _selectedKind);

            if (generation != _loadGeneration) return;
            _details.Clear();
            foreach (var row in rows)
            {
                _details.Add(new ComposerDetailDisplayRow
                {
                    DetailNumber = row.DetailNumber,
                    Title = row.Title,
                    Discipline = row.Discipline,
                    Kind = row.Kind,
                    CanonicalViewName = row.CanonicalViewName
                });
            }

            SummaryText.Text = $"{_details.Count} approved detail(s) loaded."
                + (_catalogRepository.LastComposerRowsSkipped > 0
                    ? $" {_catalogRepository.LastComposerRowsSkipped} catalogue row(s) skipped: no detail number or no view to place."
                    : "");
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;
            SummaryText.Text = "Sheet composer unavailable.";
            MessageBox.Show(this, ex.Message, "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            if (generation == _loadGeneration) ToggleBusy(false);
        }

        if (MasterAssignmentsCheckBox.IsChecked == true) await AnnotateOccupancyAsync(generation);
    }

    private async void MasterAssignments_Checked(object sender, RoutedEventArgs e)
    {
        if (_details.Count > 0) await AnnotateOccupancyAsync(_loadGeneration);
    }

    /// <summary>
    /// Marks the details already committed to a governed sheet. It only matters to someone who can
    /// write one, so for everybody else it is skipped rather than waited on. The window is already
    /// usable by the time this runs; a failure leaves every row addable, which Revit's own one-sheet
    /// rule still backstops at save time.
    /// </summary>
    private async Task AnnotateOccupancyAsync(int generation)
    {
        if (!_canPublish || _composer is null) return;

        SummaryText.Text = $"{_details.Count} approved detail(s) loaded. Checking which are already on a sheet…";
        try
        {
            var occupied = await _composer.LoadOccupiedDetailsAsync(OccupancyCheckTimeout);
            if (generation != _loadGeneration) return; // a newer search replaced this list

            foreach (var detail in _details)
            {
                var occupancy = FindOccupancy(detail, occupied);
                detail.CurrentSheetText = occupancy is null ? "" : $"{occupancy.SheetNumber} - {occupancy.SheetName}";
                detail.IsAlreadyOnSheet = occupancy is not null;
            }

            DetailsGrid.Items.Refresh();
            SummaryText.Text = $"{_details.Count} approved detail(s) loaded. Any detail can be used in a project PDF; existing sheet assignments are checked when saving to master.";
        }
        catch
        {
            if (generation != _loadGeneration) return;
            SummaryText.Text = $"{_details.Count} approved detail(s) loaded. Occupancy check unavailable - open the AUTHORING model to see which details are already on a sheet.";
        }
    }

    /// <summary>
    /// Double-clicking a detail places it, which is what a list of things you are choosing from should
    /// do. Routed to the same handler as Add so there is one path, not two. Ignores double-clicks on
    /// the header and on empty space below the rows.
    /// </summary>
    private void DetailsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_busy) return;
        if (DetailsGrid.SelectedItem is not ComposerDetailDisplayRow) return;
        if (e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is null) return;

        Add_Click(sender, new RoutedEventArgs());
    }

    private static T? FindParent<T>(DependencyObject from) where T : DependencyObject
    {
        for (DependencyObject? node = from; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is T hit) return hit;
        }

        return null;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (DetailsGrid.SelectedItem is not ComposerDetailDisplayRow detail)
        {
            MessageBox.Show(this, "Select a detail first.", "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_placements.Any(x => string.Equals(x.DetailNumber, detail.DetailNumber, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"{detail.DetailNumber} is already on this composed sheet.", "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            var thumbnail = await LoadDetailThumbnailAsync(detail.DetailNumber);
            var row = new ComposerPlacementDisplayRow
            {
                DetailNumber = detail.DetailNumber,
                Title = detail.Title,
                CanonicalViewName = detail.CanonicalViewName,
                Thumbnail = thumbnail,
                ImageAspect = thumbnail is null || thumbnail.PixelHeight == 0
                    ? 4.0 / 3.0
                    : (double)thumbnail.PixelWidth / thumbnail.PixelHeight
            };

            var size = ComputePlacementSizeMm(row);
            var spot = FindFreeSpot(size.Width, size.Height);
            SetPlacementCenter(row, spot.X, spot.Y, updateText: true);
            _placements.Add(row);
            PlacementsGrid.SelectedItem = row;
            PlacementsGrid.ScrollIntoView(row);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Standard Details - Add Detail", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private void FitLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _placements.Count == 0) return;
        var columns = _placements.Count == 1 ? 1 : _placements.Count <= 6 ? 2 : 3;
        var rows = (int)Math.Ceiling((double)_placements.Count / columns);
        const double gap = 20;
        var cellWidth = (SheetWidthMm - TitleBlockWidthMm - gap * (columns + 1)) / columns;
        var cellHeight = (SheetHeightMm - gap * (rows + 1)) / rows;
        var widths = _placements.Select(row => Math.Min(cellWidth, cellHeight * row.ImageAspect)).ToArray();
        if (widths.Any(width => width < MinPlacementWidthMm))
        {
            MessageBox.Show(this, "Too many drawings to fit legibly on this sheet. Prepare another sheet for the remaining details.",
                "Standard Details — Fit Layout", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        for (var i = 0; i < _placements.Count; i++)
        {
            var row = _placements[i];
            var width = widths[i];
            row.ScaleText = ((int)Math.Ceiling(DefaultPlacementWidthMm * 100 / width)).ToString(CultureInfo.InvariantCulture);
            SetPlacementCenter(row, gap + (i % columns) * (cellWidth + gap) + cellWidth / 2,
                gap + (i / columns) * (cellHeight + gap) + cellHeight / 2, updateText: true);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (PlacementsGrid.SelectedItem is ComposerPlacementDisplayRow row)
        {
            _placements.Remove(row);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPublish) return;
        SheetComposerRequest request;
        try
        {
            if (_composer is null || _governanceRepository is null)
            {
                throw new InvalidOperationException("Saving to master requires the AUTHORING connection and governance catalog to be configured.");
            }

            request = BuildRequest();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Standard Details - Sheet Composer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ToggleBusy(true);
        try
        {
            var result = await _composer.ComposeAsync(
                request,
                _governanceRepository,
                _groupSchemaAvailable,
                _selectedGroupId,
                _actorUserId,
                TimeSpan.FromMinutes(10));

            _assignedSheetNumber = result.SheetNumber;
            SheetNumberText.Text = result.SheetNumber;
            SummaryText.Text = $"Created {result.SheetNumber} - {result.SheetName} with {result.PlacementCount} detail(s). Opening PDF...";
            try
            {
                await _composer.OpenSheetPdfAsync(result.SheetNumber, TimeSpan.FromMinutes(5));
            }
            catch (Exception openEx)
            {
                MessageBox.Show(
                    this,
                    $"Created {result.SheetNumber} - {result.SheetName}, but the PDF could not be opened.{Environment.NewLine}{openEx.Message}",
                    "Standard Details - Open PDF Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Standard Details - Sheet Composer Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private SheetComposerRequest BuildRequest()
    {
        // Neither the number nor the title-block source is typed: blank tells the composer to assign the
        // next free S1.NN and copy the newest S1 sheet's title block at save time.
        var sheetName = SheetNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(sheetName))
        {
            throw new InvalidOperationException("Give the sheet a name first.");
        }

        var placements = _placements.Select(ToPlacement).ToList();
        return new SheetComposerRequest(SheetNumber: "", sheetName, LikeSheet: "", placements);
    }

    private async void OpenPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPublish) return;
        if (_composer is null)
        {
            MessageBox.Show(this, "Opening a governed sheet PDF requires the AUTHORING connection to be configured.",
                "Standard Details - Open PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var sheetNumber = _assignedSheetNumber ?? "";
        if (string.IsNullOrWhiteSpace(sheetNumber))
        {
            MessageBox.Show(this, "Save the sheet first. Its number is assigned on save.", "Standard Details - Open PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            SummaryText.Text = $"Opening PDF for {sheetNumber}...";
            await _composer.OpenSheetPdfAsync(sheetNumber, TimeSpan.FromMinutes(5));
            SummaryText.Text = $"Opened PDF for {sheetNumber}.";
        }
        catch (Exception ex)
        {
            SummaryText.Text = "PDF export unavailable.";
            MessageBox.Show(this, ex.Message, "Standard Details - Open PDF Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private async void CreatePdfSheet_Click(object sender, RoutedEventArgs e)
    {
        if (!HasSheetName)
        {
            MessageBox.Show(this, "Give the sheet a name first.", "Standard Details - Create PDF Sheet", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_placements.Count == 0)
        {
            MessageBox.Show(this, "Add at least one detail to the sheet.", "Standard Details - Create PDF Sheet", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            PlacementsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            PlacementsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            SummaryText.Text = "Building project PDF and drafting instructions...";
            var placements = new System.Collections.Generic.List<CustomSheetPlacementSpec>();
            foreach (var row in _placements)
            {
                var center = ReadPlacementCenter(row);
                var size = ComputePlacementSizeMm(row);
                var drawing = await _catalogRepository.LoadProjectDrawingAsync(row.DetailNumber)
                    ?? throw new InvalidOperationException($"{row.DetailNumber} is no longer approved. Refresh the catalogue before preparing the project PDF.");
                var detailPdf = drawing.Pdf;
                if (detailPdf is not { Length: > 0 })
                {
                    detailPdf = null;
                }

                placements.Add(new CustomSheetPlacementSpec(
                    row.DetailNumber,
                    detailPdf,
                    center.X - (size.Width / 2),
                    center.Y - (size.Height / 2),
                    size.Width,
                    size.Height,
                    drawing.Title,
                    row.Instructions,
                    drawing.CapturedAtUtc is { } captured ? $"KOR catalogue drawing captured {captured:yyyy-MM-dd HH:mm} UTC" : "No captured drawing"));
            }

            var generatedUtc = DateTime.UtcNow;
            var spec = new CustomSheetSpec(
                SheetWidthMm,
                SheetHeightMm,
                _assignedSheetNumber ?? "",
                SheetNameBox.Text.Trim(),
                Environment.UserName,
                generatedUtc,
                placements,
                // No Project # (or an office sheet, which is no job's): the personal sheet as before Codex's change - no
                // project panel, no instruction pages, no overlap refusal (review 4873/4874).
                OfficeMode || string.IsNullOrWhiteSpace(ProjectNumberBox.Text) ? null : ProjectNumberBox.Text.Trim(),
                ProjectInstructionsBox.Text.Trim(),
                CheckLayout: _frame.Clamps);

            var result = CustomPdfSheetComposer.BuildWithReport(spec);
            if (result.ArtIssues.Count > 0 && !ConfirmMissingCustomPdfArt(result.ArtIssues.Select(x => x.DetailNumber + ": " + x.Reason).ToList()))
            { SummaryText.Text = "Personal PDF sheet cancelled."; return; }
            var bytes = result.Pdf;
            var path = PromptForCustomSheetPath(generatedUtc);
            if (string.IsNullOrWhiteSpace(path))
            {
                SummaryText.Text = "Personal PDF sheet cancelled.";
                return;
            }

            await File.WriteAllBytesAsync(path, bytes);
            try
            {
                Kor.Operations.Shared.ShellOpen.Path(path);
                SummaryText.Text = $"Created project PDF: {path}. Add drawing markups in your PDF application and send the package to the drafter.";
            }
            catch (Exception openEx)
            {
                SummaryText.Text = $"Created project PDF: {path}";
                MessageBox.Show(
                    this,
                    $"The PDF was saved at:{Environment.NewLine}{path}{Environment.NewLine}{Environment.NewLine}It could not be opened automatically:{Environment.NewLine}{openEx.Message}",
                    "Standard Details - Create PDF Sheet",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = "Personal PDF sheet could not be created.";
            MessageBox.Show(this, ex.Message, "Standard Details - Create PDF Sheet Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private static SheetComposerPlacement ToPlacement(ComposerPlacementDisplayRow row)
    {
        if (!double.TryParse(row.XmmText, NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
        {
            throw new InvalidOperationException($"{row.DetailNumber}: X mm must be a number.");
        }

        if (!double.TryParse(row.YmmText, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
        {
            throw new InvalidOperationException($"{row.DetailNumber}: Y mm must be a number.");
        }

        int? scale = null;
        var scaleText = row.ScaleText?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(scaleText))
        {
            if (!int.TryParse(scaleText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1 || parsed > 24000)
            {
                throw new InvalidOperationException($"{row.DetailNumber}: Scale must be blank or an integer from 1 to 24000.");
            }

            scale = parsed;
        }

        return new SheetComposerPlacement(row.DetailNumber, row.CanonicalViewName, x, y, scale);
    }

    private bool ConfirmMissingCustomPdfArt(System.Collections.Generic.IReadOnlyList<string> missing)
    {
        var shown = missing.Take(20).ToList();
        var message = "These details have no captured art and will appear as labelled placeholders:"
                      + Environment.NewLine
                      + string.Join(Environment.NewLine, shown.Select(x => $"- {x}"));
        if (missing.Count > shown.Count)
        {
            message += Environment.NewLine + $"- ... {missing.Count - shown.Count} more";
        }

        message += Environment.NewLine + Environment.NewLine + "Continue?";
        return MessageBox.Show(this, message, "Standard Details - Missing PDF Art", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private string? PromptForCustomSheetPath(DateTime generatedUtc)
    {
        var sheetNumber = _assignedSheetNumber ?? "";
        var fallback = $"KOR-Custom-Sheet-{generatedUtc:yyyyMMdd-HHmmss}";
        var fileName = string.IsNullOrWhiteSpace(sheetNumber)
            ? $"{fallback}.pdf"
            : $"{SanitizeFileName(sheetNumber)}.pdf";
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dialog = new SaveFileDialog
        {
            Filter = "PDF|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = fileName,
            InitialDirectory = Directory.Exists(documents) ? documents : string.Empty
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void SheetHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateSheetCanvas();
    }

    private void PlacementThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            PlacementsGrid.SelectedItem = row;
        }
    }

    private void PlacementThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            return;
        }

        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var x = center.X + PixelsToMm(e.HorizontalChange);
        var y = center.Y + PixelsToMm(e.VerticalChange);
        if (SnapCheckBox.IsChecked == true)
        {
            x = Snap(x);
            y = Snap(y);
        }

        (x, y) = ClampCentre(x, y, size);
        SetPlacementCenter(row, x, y, updateText: true);
    }

    /// <summary>Keeps a job sheet's detail inside the drawing area. An office sheet's viewports are never moved by the
    /// composer: the published master has some crossing the edge, and they must save back where they were.</summary>
    private (double X, double Y) ClampCentre(double x, double y, (double Width, double Height) size)
        => _frame.Clamps
            ? (Clamp(x, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2)),
               Clamp(y, size.Height / 2, SheetHeightMm - (size.Height / 2)))
            : (x, y);

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ComposerPlacementDisplayRow row })
        {
            return;
        }

        e.Handled = true;
        PlacementsGrid.SelectedItem = row;

        var size = ComputePlacementSizeMm(row);
        var verticalWidthDelta = PixelsToMm(e.VerticalChange) * row.ImageAspect;
        var horizontalWidthDelta = PixelsToMm(e.HorizontalChange);
        var widthDelta = Math.Abs(verticalWidthDelta) > Math.Abs(horizontalWidthDelta)
            ? verticalWidthDelta
            : horizontalWidthDelta;
        var width = Clamp(size.Width + widthDelta, MinPlacementWidthMm, MaxPlacementWidthMm);
        var scale = ClampInt((int)Math.Round(DefaultPlacementWidthMm * 100 / width), 1, 24000);
        var center = ReadPlacementCenter(row);
        row.FixedSizeMm = null; // resized by hand: from here on the composer's size rule applies

        _syncingPlacementFields = true;
        try
        {
            row.ScaleText = scale.ToString(CultureInfo.InvariantCulture);
            SetPlacementCenter(row, center.X, center.Y, updateText: true);
        }
        finally
        {
            _syncingPlacementFields = false;
        }

        UpdatePlacementFromFields(row);
    }

    private async Task<BitmapSource?> LoadDetailThumbnailAsync(string detailNumber)
    {
        byte[]? bytes;
        try
        {
            bytes = await _catalogRepository.LoadRenderedImageAsync("detail", detailNumber);
        }
        catch
        {
            return null;
        }

        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }

            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void Placements_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (ComposerPlacementDisplayRow row in e.OldItems)
            {
                row.PropertyChanged -= Placement_PropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ComposerPlacementDisplayRow row in e.NewItems)
            {
                row.PropertyChanged += Placement_PropertyChanged;
                UpdatePlacementFromFields(row);
            }
        }

        UpdatePlacementSummary();
    }

    private void Placement_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingPlacementFields || sender is not ComposerPlacementDisplayRow row)
        {
            return;
        }

        if (e.PropertyName is nameof(ComposerPlacementDisplayRow.ScaleText))
        {
            row.FixedSizeMm = null; // a size typed (or Fit layout) replaces the stored box
        }

        if (e.PropertyName is nameof(ComposerPlacementDisplayRow.XmmText)
            or nameof(ComposerPlacementDisplayRow.YmmText)
            or nameof(ComposerPlacementDisplayRow.ScaleText))
        {
            UpdatePlacementFromFields(row);
        }
    }

    private void UpdateSheetCanvas()
    {
        var availableWidth = Math.Max(1, SheetHost.ActualWidth - 4);
        var availableHeight = Math.Max(1, SheetHost.ActualHeight - 4);
        _sheetPxPerMm = Math.Min(availableWidth / SheetWidthMm, availableHeight / SheetHeightMm);

        var width = SheetWidthMm * _sheetPxPerMm;
        var height = SheetHeightMm * _sheetPxPerMm;
        SheetCanvas.Width = width;
        SheetCanvas.Height = height;
        PlacementItems.Width = width;
        PlacementItems.Height = height;

        SheetPaper.Width = width;
        SheetPaper.Height = height;
        Canvas.SetLeft(SheetPaper, 0);
        Canvas.SetTop(SheetPaper, 0);

        var titleWidth = MmToPixels(TitleBlockWidthMm);
        TitleBlockRegion.Width = titleWidth;
        TitleBlockRegion.Height = height;
        Canvas.SetLeft(TitleBlockRegion, width - titleWidth);
        Canvas.SetTop(TitleBlockRegion, 0);

        PositionTitleBlockLine(TitleBlockTopLine, width - titleWidth, height * 0.68, width, height * 0.68);
        PositionTitleBlockLine(TitleBlockMiddleLine, width - titleWidth, height * 0.78, width, height * 0.78);
        PositionTitleBlockLine(TitleBlockBottomLine, width - titleWidth, height * 0.9, width, height * 0.9);

        foreach (var row in _placements)
        {
            UpdatePlacementFromFields(row);
        }
    }

    private static void PositionTitleBlockLine(System.Windows.Shapes.Line line, double x1, double y1, double x2, double y2)
    {
        line.X1 = x1;
        line.Y1 = y1;
        line.X2 = x2;
        line.Y2 = y2;
    }

    private void UpdatePlacementFromFields(ComposerPlacementDisplayRow row)
    {
        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var (x, y) = ClampCentre(center.X, center.Y, size);
        SetPlacementCenter(row, x, y, updateText: x != center.X || y != center.Y);
    }

    private (double X, double Y) ReadPlacementCenter(ComposerPlacementDisplayRow row)
    {
        var x = TryParseDouble(row.XmmText, out var parsedX) ? parsedX : SheetWidthMm / 2;
        var y = TryParseDouble(row.YmmText, out var parsedY) ? parsedY : SheetHeightMm / 2;
        return (x, y);
    }

    private void SetPlacementCenter(ComposerPlacementDisplayRow row, double xMm, double yMm, bool updateText)
    {
        var size = ComputePlacementSizeMm(row);
        (xMm, yMm) = ClampCentre(xMm, yMm, size);

        _syncingPlacementFields = true;
        try
        {
            if (updateText)
            {
                row.XmmText = FormatMm(xMm);
                row.YmmText = FormatMm(yMm);
            }

            row.SetCanvasRect(
                MmToPixels(xMm - (size.Width / 2)),
                MmToPixels(yMm - (size.Height / 2)),
                MmToPixels(size.Width),
                MmToPixels(size.Height));
        }
        finally
        {
            _syncingPlacementFields = false;
        }
    }

    private (double Width, double Height) ComputePlacementSizeMm(ComposerPlacementDisplayRow row)
    {
        // A placement opened from a project set keeps its stored box exactly until the user resizes it: the composer's
        // size rule (155 mm at 100, aspect from the thumbnail, at most 90% of the height) would otherwise move every
        // office viewport on open and save it back changed.
        if (row.FixedSizeMm is { } fixedSize) return fixedSize;
        var scale = TryParseScale(row.ScaleText) ?? 100;
        var width = Clamp(DefaultPlacementWidthMm * 100 / scale, MinPlacementWidthMm, MaxPlacementWidthMm);
        var height = width / Math.Max(0.2, row.ImageAspect);
        if (height > SheetHeightMm * 0.9)
        {
            height = SheetHeightMm * 0.9;
            width = height * row.ImageAspect;
        }

        return (width, height);
    }

    private (double X, double Y) FindFreeSpot(double widthMm, double heightMm)
    {
        var margin = 20;
        var step = 25;
        for (var y = margin + (heightMm / 2); y <= SheetHeightMm - (heightMm / 2); y += step)
        {
            for (var x = margin + (widthMm / 2); x <= SheetWidthMm - TitleBlockWidthMm - (widthMm / 2) - margin; x += step)
            {
                if (!_placements.Any(p => Overlaps(x, y, widthMm, heightMm, p)))
                {
                    return (x, y);
                }
            }
        }

        throw new InvalidOperationException("This sheet has no free space for that drawing. Resize or remove a drawing, or prepare another sheet.");
    }

    private bool Overlaps(double xMm, double yMm, double widthMm, double heightMm, ComposerPlacementDisplayRow row)
    {
        var center = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var left = xMm - (widthMm / 2);
        var right = xMm + (widthMm / 2);
        var top = yMm - (heightMm / 2);
        var bottom = yMm + (heightMm / 2);
        var rowLeft = center.X - (size.Width / 2);
        var rowRight = center.X + (size.Width / 2);
        var rowTop = center.Y - (size.Height / 2);
        var rowBottom = center.Y + (size.Height / 2);
        return left < rowRight && right > rowLeft && top < rowBottom && bottom > rowTop;
    }

    private double MmToPixels(double mm) => mm * _sheetPxPerMm;

    private double PixelsToMm(double pixels) => pixels / Math.Max(0.0001, _sheetPxPerMm);

    private static double Snap(double value) => Math.Round(value / SnapGridMm) * SnapGridMm;

    private static double Clamp(double value, double min, double max) => Math.Min(Math.Max(value, min), max);

    private static int ClampInt(int value, int min, int max) => Math.Min(Math.Max(value, min), max);

    private static string FormatMm(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(value.Trim()
            .Select(ch => invalid.Contains(ch) ? '-' : ch)
            .ToArray());
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", "-");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "-{2,}", "-").Trim('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "KOR-Custom-Sheet" : cleaned;
    }

    private static bool TryParseDouble(string text, out double value)
        => double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static int? TryParseScale(string text)
    {
        return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 1
            ? value
            : null;
    }

    private static SheetComposerOccupiedDetail? FindOccupancy(
        ComposerDetailDisplayRow detail,
        System.Collections.Generic.IReadOnlyDictionary<string, SheetComposerOccupiedDetail> occupied)
    {
        if (occupied.TryGetValue(detail.DetailNumber, out var byNumber))
        {
            return byNumber;
        }

        return occupied.Values.FirstOrDefault(x => string.Equals(x.ViewName, detail.CanonicalViewName, StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------------------ project detail sets (row 9666)
    // A job's own sheets of approved details, saved in KorStandards through the db 197/198/200 procedures; the office
    // standard sheets are the same thing with Owner 'office', for the gatekeeper only. Nothing here touches the MASTER
    // (Ian #124982: a project set never saves to MASTER) - Save to master above is unchanged and separate.

    private const string NewSetChoice = "New set…";
    private const string ProjectSetCaption = "Standard Details - Project set";
    private readonly KorStandardsPromoterRepository? _projectSetWriter;
    private readonly bool _canContribute;
    private readonly string _actorIdentity;
    private readonly ObservableCollection<ProjectSheetRow> _setSheets = new();
    private string _loadedSetInstructions = string.Empty;
    private int? _openSheetId;
    private int? _openSheetSetId;
    private string _jobNumberBeforeOffice = string.Empty;
    private string _jobInstructionsBeforeOffice = string.Empty;
    private string _jobSheetNameBeforeOffice = string.Empty;
    private (System.Collections.Generic.List<ComposerPlacementDisplayRow> Rows, ProjectSheetFrame Frame, int? OpenSheetId, int? OpenSetId)? _jobCanvasBeforeOffice;
    private bool _applyingSets;

    private bool OfficeMode => OfficeSetsCheckBox.IsChecked == true && _canPublish;
    private string CurrentOwner => OfficeMode ? ProjectSetAccess.OfficeOwner : ProjectSetAccess.JobOwner;
    private string CurrentJobNumber => OfficeMode ? ProjectSetAccess.OfficeJobNumber : ProjectNumberBox.Text.Trim();
    private ProjectSetRow? ChosenSet => SetCombo.SelectedItem as ProjectSetRow;

    private bool RefuseProjectSetAction()
    {
        var refusal = _projectSetWriter is null
            ? "Project sets need the KorStandards promoter connection (App.config: KorStandardsPromoterDb)."
            : ProjectSetAccess.Refusal(CurrentOwner, _canContribute, _canPublish);
        if (refusal is null) return false;
        MessageBox.Show(this, refusal, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    private void ProjectNumberBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy && ProjectSetPanel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            FindSets_Click(sender, new RoutedEventArgs());
        }
    }

    private void ProjectSetInput_Changed(object sender, TextChangedEventArgs e)
    {
        // A set belongs to one job: a different Project # must not leave the old job's set chosen for Save.
        if (ReferenceEquals(sender, ProjectNumberBox) && ChosenSet is { } chosen
            && !string.Equals(chosen.JobNumber, CurrentJobNumber, StringComparison.OrdinalIgnoreCase))
        {
            ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
            return;
        }

        RefreshActionStates();
    }

    private async void FindSets_Click(object sender, RoutedEventArgs e) => await LoadSetsAsync(selectId: null);

    private async void OfficeSets_Changed(object sender, RoutedEventArgs e)
    {
        // The job's whole sheet - number, instructions, name, the details on the canvas, its frame and which saved sheet it
        // is - is put aside while the office sets are open, and comes back after. Nothing of a job's sheet can be added to
        // an office set by switching.
        var restoreOpen = ((int?)null, (int?)null);
        if (OfficeMode)
        {
            _jobNumberBeforeOffice = ProjectNumberBox.Text;
            _jobInstructionsBeforeOffice = ProjectInstructionsBox.Text;
            _jobSheetNameBeforeOffice = SheetNameBox.Text;
            _jobCanvasBeforeOffice = (_placements.ToList(), _frame, _openSheetId, _openSheetSetId);
            ProjectNumberBox.Text = ProjectSetAccess.OfficeJobNumber;
            ProjectInstructionsBox.Text = string.Empty;
            SheetNameBox.Text = string.Empty;
            _placements.Clear();
        }
        else
        {
            ProjectNumberBox.Text = _jobNumberBeforeOffice;
            ProjectInstructionsBox.Text = _jobInstructionsBeforeOffice;
            SheetNameBox.Text = _jobSheetNameBeforeOffice;
            _placements.Clear();
            if (_jobCanvasBeforeOffice is { } kept)
            {
                SetFrame(kept.Frame);
                foreach (var row in kept.Rows) _placements.Add(row);
                restoreOpen = (kept.OpenSheetId, kept.OpenSetId);
                _jobCanvasBeforeOffice = null;
            }
        }

        // An office sheet is no job's handoff: no Project # to type over, no project instructions, and no master number
        // (its number is its shell's, in the panel). The panel is titled for what is open.
        var jobOnly = OfficeMode ? Visibility.Collapsed : Visibility.Visible;
        ProjectHandoffRow.Visibility = jobOnly;
        ProjectInstructionsLabel.Visibility = jobOnly;
        ProjectInstructionsBox.Visibility = jobOnly;
        ProjectSetTitleText.Text = OfficeMode ? "Office standard sheets" : "Project set";
        ProjectNumberBox.IsReadOnly = OfficeMode;
        ShellNumberLabel.Visibility = OfficeMode ? Visibility.Visible : Visibility.Collapsed;
        ShellSheetNumberBox.Visibility = ShellNumberLabel.Visibility;
        ProjectSetJobText.Text = OfficeMode ? "" : "uses Project # as the job number";
        ForgetOpenSheet();
        if (_placements.Count == 0) SetFrame(OfficeMode ? new ProjectSheetFrame(ProjectSheetFrame.DefaultWidthMm, ProjectSheetFrame.DefaultHeightMm, true) : ProjectSheetFrame.DefaultJob);
        ApplySetChoices(Array.Empty<ProjectSetRow>(), null);
        // Back on the job: the sheet that was open stays the one Update in set replaces, once its set is found again.
        (_openSheetId, _openSheetSetId) = restoreOpen;
        SummaryText.Text = OfficeMode
            ? "Office standard sheets: pick a set (Find sets), or name a new one. The job's sheet is put aside."
            : $"Back on project {ProjectNumberBox.Text.Trim()}: its sheet is back on the canvas. Find sets to pick its set again.";
        RefreshActionStates();
        // Data loads once the window is up, as the catalogue does (Window_Loaded); a window built but not yet shown reads nothing.
        if (OfficeMode && IsLoaded) await LoadSetsAsync(selectId: null);
    }

    private async Task LoadSetsAsync(int? selectId)
    {
        if (RefuseProjectSetAction()) return;
        var job = CurrentJobNumber;
        if (string.IsNullOrWhiteSpace(job))
        {
            MessageBox.Show(this, "Enter the project number first.", ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        try
        {
            var sets = await _catalogRepository.LoadProjectSetsAsync(job, CurrentOwner);
            ApplySetChoices(sets, selectId);
            SummaryText.Text = sets.Count == 0
                ? $"No sets saved for {job} yet. Name a new set to start one."
                : $"{sets.Count} set(s) saved for {job}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }

        if (ChosenSet is { } chosen) await LoadSetSheetsAsync(chosen.Id);
    }

    private void ApplySetChoices(IReadOnlyList<ProjectSetRow> sets, int? selectId)
    {
        _applyingSets = true;
        try
        {
            var choices = new System.Collections.Generic.List<object>(sets);
            choices.Add(NewSetChoice);
            SetCombo.ItemsSource = choices;
            SetCombo.SelectedItem = sets.FirstOrDefault(s => s.Id == selectId) ?? (object?)sets.FirstOrDefault() ?? NewSetChoice;
        }
        finally
        {
            _applyingSets = false;
        }

        ApplyChosenSet();
    }

    private async void SetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSets) return;
        ApplyChosenSet();
        if (ChosenSet is { } chosen) await LoadSetSheetsAsync(chosen.Id);
    }

    private void ApplyChosenSet()
    {
        var chosen = ChosenSet;
        var isNew = chosen is null;
        NewSetNameLabel.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        NewSetNameBox.Visibility = NewSetNameLabel.Visibility;
        // A long set name is trimmed in the box (the sheet count stays); the whole name is in the tooltip.
        SetCombo.ToolTip = chosen is null ? "The sets of this project. Pick one, or New set to name another." : $"{chosen.Name} ({chosen.SheetCountText})";
        _setSheets.Clear();
        if (chosen is not null)
        {
            ProjectInstructionsBox.Text = chosen.Instructions;
            _loadedSetInstructions = chosen.Instructions;
        }

        if (chosen is null || chosen.Id != _openSheetSetId) ForgetOpenSheet();
        RefreshActionStates();
    }

    private async Task LoadSetSheetsAsync(int setId, int? selectSheetId = null)
    {
        ToggleBusy(true);
        try
        {
            var content = await _catalogRepository.LoadProjectSetContentAsync(setId);
            _setSheets.Clear();
            foreach (var sheet in content.Sheets) _setSheets.Add(sheet);
            MarkSheetOnCanvas();
            if (selectSheetId is { } id) SetSheetsList.SelectedItem = _setSheets.FirstOrDefault(s => s.Id == id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private void SetSheetsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshActionStates();

    private void SetSheetsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindParent<ListBoxItem>(source) is null) return;
        OpenSetSheet_Click(sender, new RoutedEventArgs());
    }

    private async void SaveToProject_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        PlacementsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PlacementsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        ProjectSetSave? setSave;
        ProjectSheetSave sheetSave;
        var chosen = ChosenSet;
        try
        {
            (setSave, sheetSave) = BuildProjectSave(chosen);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ToggleBusy(true);
        ProjectSheetSaveResult result;
        try
        {
            result = await _projectSetWriter!.SaveSetAndSheetAsync(setSave, chosen?.Id, sheetSave, _actorIdentity);
        }
        catch (Exception ex)
        {
            result = new ProjectSheetSaveResult(false, ex.Message, null, null);
        }
        finally
        {
            ToggleBusy(false);
        }

        if (!result.Ok)
        {
            // The database's own words (e.g. 51974: the details that are not approved), unchanged.
            MessageBox.Show(this, result.Message, ProjectSetCaption + " - not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _openSheetId = result.ProjectSheetId;
        _openSheetSetId = result.ProjectSetId;
        NewSetNameBox.Text = string.Empty;
        SummaryText.Text = result.Message;
        await LoadSetsAsync(result.ProjectSetId);
        if (result.ProjectSetId is { } setId) await LoadSetSheetsAsync(setId, result.ProjectSheetId);
        _openSheetId = result.ProjectSheetId;
        _openSheetSetId = result.ProjectSetId;
        MarkSheetOnCanvas();
        RefreshActionStates();
    }

    /// <summary>What Add to set / Update in set sends: the set (only when new or its instructions changed) and this sheet, every
    /// placement in the stored frame. Refuses here, before the database, what the database would refuse less clearly.</summary>
    private (ProjectSetSave? Set, ProjectSheetSave Sheet) BuildProjectSave(ProjectSetRow? chosen)
    {
        var job = CurrentJobNumber;
        if (string.IsNullOrWhiteSpace(job)) throw new InvalidOperationException("Enter the project number first.");
        if (job.Length > ProjectSetPayload.MaxJobNumber) throw new InvalidOperationException($"The project number is longer than {ProjectSetPayload.MaxJobNumber} characters.");
        var sheetName = SheetNameBox.Text.Trim();
        if (sheetName.Length == 0) throw new InvalidOperationException("Give the sheet a name first.");
        if (sheetName.Length > ProjectSetPayload.MaxName) throw new InvalidOperationException($"The sheet name is longer than {ProjectSetPayload.MaxName} characters.");
        if (_placements.Count == 0) throw new InvalidOperationException("Add at least one detail to the sheet.");
        var shellNumber = OfficeMode ? ShellSheetNumberBox.Text.Trim() : null;
        if (OfficeMode && string.IsNullOrWhiteSpace(shellNumber)) throw new InvalidOperationException("An office sheet needs its shell's sheet number.");
        if (shellNumber is { Length: > ProjectSetPayload.MaxSheetNumber }) throw new InvalidOperationException($"The sheet number is longer than {ProjectSetPayload.MaxSheetNumber} characters.");
        var instructions = ProjectInstructionsBox.Text.Trim();
        if (instructions.Length > ProjectSetPayload.MaxSetInstructions) throw new InvalidOperationException($"The set instructions are longer than {ProjectSetPayload.MaxSetInstructions} characters.");

        ProjectSetSave? set = null;
        if (chosen is null)
        {
            var name = NewSetNameBox.Text.Trim();
            if (name.Length == 0) throw new InvalidOperationException("Name the new set, or pick one of this project's sets.");
            if (name.Length > ProjectSetPayload.MaxName) throw new InvalidOperationException($"The set name is longer than {ProjectSetPayload.MaxName} characters.");
            set = new ProjectSetSave(null, job, name, instructions, CurrentOwner);
        }
        else if (!string.Equals(instructions, _loadedSetInstructions.Trim(), StringComparison.Ordinal))
        {
            set = new ProjectSetSave(chosen.Id, chosen.JobNumber, chosen.Name, instructions, chosen.Owner);
        }

        var payload = new System.Collections.Generic.List<ProjectPlacementPayload>();
        foreach (var row in _placements)
        {
            if (!TryParseDouble(row.XmmText, out _) || !TryParseDouble(row.YmmText, out _))
                throw new InvalidOperationException($"{row.DetailNumber}: X mm and Y mm must be numbers.");
            if ((row.Instructions?.Trim().Length ?? 0) > ProjectSetPayload.MaxPlacementInstructions)
                throw new InvalidOperationException($"{row.DetailNumber}: the instruction is longer than {ProjectSetPayload.MaxPlacementInstructions} characters, the most a project sheet keeps.");
            payload.Add(ToProjectPayload(row));
        }

        if (_frame.Clamps)
        {
            // A job sheet must be printable: the combined PDF refuses overlapping or out-of-area details, so refuse them now.
            CustomPdfSheetComposer.CheckProjectLayout(new CustomSheetSpec(_frame.PaperWidthMm, _frame.PaperHeightMm, null, sheetName,
                _actorIdentity, DateTime.UtcNow,
                payload.Select(p => new CustomSheetPlacementSpec(p.DetailNumber, null, (double)p.LeftMm, (double)p.TopMm, (double)p.WidthMm, (double)p.HeightMm)).ToList(),
                job));
        }

        var sheetId = chosen is not null && chosen.Id == _openSheetSetId ? _openSheetId : null;
        return (set, new ProjectSheetSave(sheetId, sheetName, shellNumber, _frame.ShellWidthMm, _frame.ShellHeightMm, payload));
    }

    private ProjectPlacementPayload ToProjectPayload(ComposerPlacementDisplayRow row)
    {
        var centre = ReadPlacementCenter(row);
        var size = ComputePlacementSizeMm(row);
        var (left, top) = ProjectSheetFrame.ToStored(centre.X, centre.Y, size.Width, size.Height);
        // The view's 1:N scale. Opened and not resized: as stored. Resized: the scale that shows the same view extents in
        // the new box (extent = width x scale). Placed here: the composer's own scale value, as Save to master sends it.
        int? scale = row.LoadedScale is { } loaded
            ? row.FixedSizeMm is not null || row.LoadedWidthMm <= 0 ? loaded : Math.Max(1, (int)Math.Round(loaded * row.LoadedWidthMm / size.Width))
            : TryParseScale(row.ScaleText);
        var instructions = row.Instructions?.Trim();
        return new ProjectPlacementPayload(row.DetailNumber, ProjectSetPayload.Mm(left), ProjectSetPayload.Mm(top),
            ProjectSetPayload.Mm(size.Width), ProjectSetPayload.Mm(size.Height), string.IsNullOrEmpty(instructions) ? null : instructions,
            row.OccurrenceId, scale, ProjectSetPayload.Mm(row.LabelOffsetXmm), ProjectSetPayload.Mm(row.LabelOffsetYmm),
            ProjectSetPayload.Mm(row.LabelLineMm), row.ViewportType);
    }

    private async void OpenSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        if (SetSheetsList.SelectedItem is not ProjectSheetRow sheet || ChosenSet is not { } set) return;
        if (_placements.Count > 0 && _openSheetId != sheet.Id
            && MessageBox.Show(this, $"Replace the {_placements.Count} detail(s) on the canvas with \"{sheet.SheetName}\"? Unsaved changes are lost.",
                ProjectSetCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        ToggleBusy(true);
        try
        {
            var content = await _catalogRepository.LoadProjectSetContentAsync(set.Id);
            var stored = content.PlacementsOf(sheet.Id);
            var thumbnails = new System.Collections.Generic.Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in stored)
            {
                if (!thumbnails.ContainsKey(p.DetailNumber)) thumbnails[p.DetailNumber] = await LoadDetailThumbnailAsync(p.DetailNumber);
            }

            ShowSheetOnCanvas(set, sheet, stored, thumbnails);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    /// <summary>Puts a stored sheet on the canvas exactly as stored (Edit sheet, after its rows and art are read). Internal so
    /// the render test shows the state the app shows, through the same code, without a database.</summary>
    internal void ShowSheetOnCanvas(ProjectSetRow set, ProjectSheetRow sheet, System.Collections.Generic.IReadOnlyList<ProjectPlacementRow> stored,
        System.Collections.Generic.IReadOnlyDictionary<string, BitmapSource?> thumbnails)
    {
        {
            var rows = new System.Collections.Generic.List<ComposerPlacementDisplayRow>();
            foreach (var p in stored)
            {
                var (cx, cy) = ProjectSheetFrame.FromStored(p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm);
                rows.Add(new ComposerPlacementDisplayRow
                {
                    DetailNumber = p.DetailNumber,
                    Title = p.Title,
                    CanonicalViewName = p.OccurrenceViewName ?? string.Empty,
                    Thumbnail = thumbnails.TryGetValue(p.DetailNumber, out var art) ? art : null,
                    ImageAspect = p.WidthMm / p.HeightMm,
                    FixedSizeMm = (p.WidthMm, p.HeightMm),
                    OccurrenceId = p.OccurrenceId,
                    LoadedScale = p.Scale,
                    LoadedWidthMm = p.WidthMm,
                    LabelOffsetXmm = p.LabelOffsetXmm,
                    LabelOffsetYmm = p.LabelOffsetYmm,
                    LabelLineMm = p.LabelLineMm,
                    ViewportType = p.ViewportType,
                    Instructions = p.Instructions,
                    XmmText = cx.ToString("0.###", CultureInfo.InvariantCulture),
                    YmmText = cy.ToString("0.###", CultureInfo.InvariantCulture),
                    ScaleText = ((int)Math.Max(1, Math.Round(DefaultPlacementWidthMm * 100 / p.WidthMm))).ToString(CultureInfo.InvariantCulture),
                });
            }

            _placements.Clear();
            SetFrame(new ProjectSheetFrame(sheet.WidthMm, sheet.HeightMm, set.IsOffice));
            foreach (var row in rows) _placements.Add(row);
            SheetNameBox.Text = sheet.SheetName;
            ShellSheetNumberBox.Text = sheet.SheetNumber ?? string.Empty;
            _openSheetId = sheet.Id;
            _openSheetSetId = set.Id;
            MarkSheetOnCanvas();
            SummaryText.Text = $"Opened \"{sheet.SheetName}\" of {set.Name}: {rows.Count} detail(s). Update in set replaces this sheet.";
            RefreshActionStates();
        }
    }

    private void NewSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_placements.Count > 0
            && MessageBox.Show(this, $"Clear the {_placements.Count} detail(s) on the canvas to start another sheet? Unsaved changes are lost.",
                ProjectSetCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _placements.Clear();
        ForgetOpenSheet();
        SheetNameBox.Text = string.Empty;
        ShellSheetNumberBox.Text = string.Empty;
        SetFrame(OfficeMode ? new ProjectSheetFrame(ProjectSheetFrame.DefaultWidthMm, ProjectSheetFrame.DefaultHeightMm, true) : ProjectSheetFrame.DefaultJob);
    }

    private async void RemoveSetSheet_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        if (SetSheetsList.SelectedItem is not ProjectSheetRow sheet || ChosenSet is not { } set) return;
        if (MessageBox.Show(this, $"Take \"{sheet.SheetName}\" out of {set.Name}? It stays in the record but is no longer printed.",
                ProjectSetCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        ToggleBusy(true);
        (bool ok, string message) result;
        try { result = await _projectSetWriter!.RemoveProjectSheetAsync(sheet.Id, _actorIdentity); }
        catch (Exception ex) { result = (false, ex.Message); } // async void: anything not caught here would escape to the app
        finally { ToggleBusy(false); }
        if (!result.ok)
        {
            MessageBox.Show(this, result.message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_openSheetId == sheet.Id) ForgetOpenSheet();
        SummaryText.Text = $"Removed \"{sheet.SheetName}\" from {set.Name}.";
        await LoadSetsAsync(set.Id);
    }

    private async void SheetUp_Click(object sender, RoutedEventArgs e) => await MoveSheetAsync(-1);

    private async void SheetDown_Click(object sender, RoutedEventArgs e) => await MoveSheetAsync(+1);

    private async Task MoveSheetAsync(int step)
    {
        if (RefuseProjectSetAction()) return;
        if (SetSheetsList.SelectedItem is not ProjectSheetRow sheet || ChosenSet is not { } set) return;
        var order = _setSheets.Select(s => s.Id).ToList();
        var from = order.IndexOf(sheet.Id);
        var to = from + step;
        if (from < 0 || to < 0 || to >= order.Count) return;
        (order[from], order[to]) = (order[to], order[from]);

        ToggleBusy(true);
        (bool ok, string message) result;
        try { result = await _projectSetWriter!.ReorderProjectSheetsAsync(set.Id, order, _actorIdentity); }
        catch (Exception ex) { result = (false, ex.Message); } // reached from async void Up/Down: report, never escape
        finally { ToggleBusy(false); }
        if (!result.ok)
        {
            MessageBox.Show(this, result.message, ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await LoadSetSheetsAsync(set.Id, sheet.Id);
    }

    private async void CombinePdf_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseProjectSetAction()) return;
        if (ChosenSet is not { } set) return;

        ToggleBusy(true);
        try
        {
            SummaryText.Text = $"Combining every sheet of {set.Name}…";
            var content = await _catalogRepository.LoadProjectSetContentAsync(set.Id);
            if (content.Sheets.Count == 0)
            {
                MessageBox.Show(this, "This set has no saved sheets yet. Save a sheet to it first.", ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var generatedUtc = DateTime.UtcNow;
            var drawings = new System.Collections.Generic.Dictionary<string, ProjectDrawing?>(StringComparer.OrdinalIgnoreCase);
            var specs = new System.Collections.Generic.List<CustomSheetSpec>();
            foreach (var sheet in content.Sheets)
            {
                var placements = new System.Collections.Generic.List<CustomSheetPlacementSpec>();
                foreach (var p in content.PlacementsOf(sheet.Id))
                {
                    if (!drawings.TryGetValue(p.DetailNumber, out var drawing))
                    {
                        drawing = await _catalogRepository.LoadProjectDrawingAsync(p.DetailNumber);
                        drawings[p.DetailNumber] = drawing;
                    }

                    placements.Add(new CustomSheetPlacementSpec(p.DetailNumber, drawing?.Pdf is { Length: > 0 } pdf ? pdf : null,
                        p.LeftMm, p.TopMm, p.WidthMm, p.HeightMm, drawing?.Title ?? p.Title, p.Instructions,
                        drawing is null ? "No longer an approved catalogue detail - check before drafting"
                            : drawing.CapturedAtUtc is { } captured ? $"KOR catalogue drawing captured {captured:yyyy-MM-dd HH:mm} UTC" : "No captured drawing"));
                }

                var frame = new ProjectSheetFrame(sheet.WidthMm, sheet.HeightMm, set.IsOffice);
                specs.Add(new CustomSheetSpec(frame.PaperWidthMm, frame.PaperHeightMm, sheet.SheetNumber ?? string.Empty, sheet.SheetName,
                    _actorIdentity, generatedUtc, placements, set.JobNumber, set.Instructions, CheckLayout: frame.Clamps));
            }

            var result = CustomPdfSheetComposer.BuildSetWithReport(specs);
            if (result.ArtIssues.Count > 0 && !ConfirmMissingCustomPdfArt(result.ArtIssues.Select(x => x.DetailNumber + ": " + x.Reason).ToList()))
            {
                SummaryText.Text = "Combined PDF cancelled.";
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = "PDF|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"{SanitizeFileName(set.JobNumber)}-{SanitizeFileName(set.Name)}-{generatedUtc:yyyyMMdd-HHmm}.pdf",
            };
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (Directory.Exists(documents)) dialog.InitialDirectory = documents;
            if (dialog.ShowDialog(this) != true)
            {
                SummaryText.Text = "Combined PDF cancelled.";
                return;
            }

            await File.WriteAllBytesAsync(dialog.FileName, result.Pdf);
            SummaryText.Text = $"Combined {content.Sheets.Count} sheet(s) of {set.Name}: {dialog.FileName}";
            try { Kor.Operations.Shared.ShellOpen.Path(dialog.FileName); }
            catch (Exception openEx)
            {
                MessageBox.Show(this, $"The PDF was saved at:{Environment.NewLine}{dialog.FileName}{Environment.NewLine}{Environment.NewLine}It could not be opened automatically:{Environment.NewLine}{openEx.Message}",
                    ProjectSetCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = "Combined PDF could not be created.";
            MessageBox.Show(this, ex.Message, ProjectSetCaption + " - Combine PDF failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ToggleBusy(false);
        }
    }

    private void ForgetOpenSheet()
    {
        _openSheetId = null;
        _openSheetSetId = null;
        MarkSheetOnCanvas();
        RefreshActionStates();
    }

    /// <summary>Marks the list row whose sheet is on the canvas, keeping the user's selection.</summary>
    private void MarkSheetOnCanvas()
    {
        var selectedId = (SetSheetsList.SelectedItem as ProjectSheetRow)?.Id;
        for (var i = 0; i < _setSheets.Count; i++)
        {
            var onCanvas = _setSheets[i].Id == _openSheetId && ChosenSet?.Id == _openSheetSetId;
            if (_setSheets[i].OnCanvas != onCanvas) _setSheets[i] = _setSheets[i] with { OnCanvas = onCanvas };
        }

        if (selectedId is { } id) SetSheetsList.SelectedItem = _setSheets.FirstOrDefault(s => s.Id == id);
    }

    private void SetFrame(ProjectSheetFrame frame)
    {
        _frame = frame;
        UpdateSheetCanvas();
    }

    private ProjectSetUiState CurrentProjectSetState()
        => new(_busy, OfficeMode, !string.IsNullOrWhiteSpace(CurrentJobNumber), ChosenSet is not null,
            !string.IsNullOrWhiteSpace(NewSetNameBox.Text), HasSheetName, _placements.Count,
            !string.IsNullOrWhiteSpace(ShellSheetNumberBox.Text), _setSheets.Count, SetSheetsList.SelectedIndex,
            IsUpdate: _openSheetId is not null && ChosenSet is { } chosen && chosen.Id == _openSheetSetId);

    private void RefreshProjectSetActions()
    {
        if (ProjectSetPanel.Visibility != Visibility.Visible) return;
        var state = CurrentProjectSetState();
        SaveToProjectButton.IsEnabled = state.CanSave;
        CombinePdfButton.IsEnabled = state.CanCombine;
        OpenSetSheetButton.IsEnabled = state.CanOpen;
        RemoveSetSheetButton.IsEnabled = state.CanRemove;
        SheetUpButton.IsEnabled = state.CanMoveUp;
        SheetDownButton.IsEnabled = state.CanMoveDown;
        FindSetsButton.IsEnabled = !_busy;
        NewSetSheetButton.IsEnabled = !_busy;
        SetCombo.IsEnabled = !_busy;
        SetSheetsList.IsEnabled = !_busy;
        NewSetNameBox.IsEnabled = !_busy;
        ShellSheetNumberBox.IsEnabled = !_busy;
        OfficeSetsCheckBox.IsEnabled = !_busy;
        ProjectSetHintText.Text = state.Describe();
        // The open sheet of the chosen set is replaced; anything else is added as a new sheet.
        SaveToProjectButton.Content = state.SaveLabel; // the same state the hint text is written from
    }

    private bool _busy;

    // Bumped on every list load so a slow occupancy check cannot annotate a list that has moved on.
    private int _loadGeneration;

    // The number Revit assigned on save; null until then. The label beside "Sheet #" shows a hint before
    // that, and the hint must never be read as a number, so nothing reads the label's text.
    private string? _assignedSheetNumber;

    private bool HasSheetName => !string.IsNullOrWhiteSpace(SheetNameBox.Text);

    private void ToggleBusy(bool busy)
    {
        _busy = busy;
        // A visible cue, not just dead controls: the window said nothing at all while it worked.
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        SearchBox.IsEnabled = !busy;
        AddButton.IsEnabled = !busy;
        DetailsGrid.IsEnabled = !busy;
        PlacementsGrid.IsEnabled = !busy;
        SheetCanvas.IsEnabled = !busy;
        SheetNameBox.IsEnabled = !busy;
        ProjectNumberBox.IsEnabled = !busy;
        ProjectInstructionsBox.IsEnabled = !busy;
        MasterAssignmentsCheckBox.IsEnabled = !busy;
        RefreshActionStates();
    }

    private void RefreshActionStates()
    {
        var actions = GetActionStates(_canPublish, _busy, HasSheetName);
        OpenPdfButton.IsEnabled = actions.OpenPdf;
        CreatePdfSheetButton.IsEnabled = actions.CreatePdfSheet;
        SaveButton.IsEnabled = actions.SaveToMaster;

        // Someone who cannot publish will never use these; leaving them permanently greyed makes the
        // whole window read as broken, which is exactly how it reached Jim on 2026-09-09.
        var governed = _canPublish ? Visibility.Visible : Visibility.Collapsed;
        OpenPdfButton.Visibility = governed;
        SaveButton.Visibility = governed;

        ActionHintText.Text = DescribeActionState(_canPublish, _busy, HasSheetName, _placements.Count);
        var officeOpen = ProjectSetPanel.Visibility == Visibility.Visible && OfficeMode;
        if (officeOpen) ActionHintText.Text = CurrentProjectSetState().OfficeNextStep();
        // "Sheet # assigned on save" is the MASTER's next S1.NN: it means nothing for an office sheet (its number is its
        // shell's) or for a project-set sheet already on the canvas, so it shows only for a sheet not yet in a set.
        var masterNumber = !officeOpen && _openSheetId is null ? Visibility.Visible : Visibility.Collapsed;
        SheetNumberLabel.Visibility = masterNumber;
        SheetNumberText.Visibility = masterNumber;
        // Office sheets carry no job instructions: no "Project changes" column for them.
        if (PlacementsGrid.Columns.Count > 2)
            PlacementsGrid.Columns[2].Visibility = officeOpen || _frame.Office ? Visibility.Collapsed : Visibility.Visible;
        RefreshProjectSetActions();
    }

    private void SheetNameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RefreshActionStates();

    /// <summary>
    /// Both outputs need a name: the governed sheet carries it in Revit, the personal PDF is stamped with it.
    /// Save to master and the governed Open PDF also need publisher permission; Open PDF needs no name
    /// because it opens an already-saved sheet by number.
    /// </summary>
    internal static (bool SaveToMaster, bool OpenPdf, bool CreatePdfSheet) GetActionStates(bool canPublish, bool busy, bool hasSheetName)
        => (!busy && canPublish && hasSheetName, !busy && canPublish, !busy && hasSheetName);

    /// <summary>
    /// Why the buttons are in the state they are, in the words of the thing the user still has to do.
    /// Empty once there is nothing blocking them.
    /// </summary>
    internal static string DescribeActionState(bool canPublish, bool busy, bool hasSheetName, int placementCount)
    {
        if (busy) return "Working…";
        if (placementCount == 0 && !hasSheetName) return "Add details to the sheet, then give it a name.";
        if (placementCount == 0) return "Add at least one detail to the sheet.";
        if (!hasSheetName) return "Give the sheet a name to create a PDF.";
        return canPublish ? "" : "Ready. Create PDF sheet gives you a personal copy; the governed sheet is the gatekeeper's.";
    }

    private void UpdatePlacementSummary()
    {
        PlacementSummaryText.Text = $"{_placements.Count} detail(s) selected";
        // The hint reads on the placement count too, so it has to move when details come and go.
        RefreshActionStates();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private sealed class ComposerDetailDisplayRow
    {
        public string DetailNumber { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Discipline { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public string CanonicalViewName { get; init; } = string.Empty;
        public string CurrentSheetText { get; set; } = string.Empty;
        public bool IsAlreadyOnSheet { get; set; }
    }

    private sealed class ComposerPlacementDisplayRow : INotifyPropertyChanged
    {
        private string _xmmText = string.Empty;
        private string _ymmText = string.Empty;
        private string _scaleText = string.Empty;
        private string _instructions = string.Empty;
        private double _canvasLeft;
        private double _canvasTop;
        private double _canvasWidth;
        private double _canvasHeight;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string DetailNumber { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string CanonicalViewName { get; init; } = string.Empty;
        public BitmapSource? Thumbnail { get; init; }
        public double ImageAspect { get; init; } = 4.0 / 3.0;

        // Carried from a project-set placement and written back unchanged (db 198 fields). LoadedScale is the view's
        // 1:N scale at LoadedWidthMm; a resized box writes the scale that keeps the same view extents.
        public (double Width, double Height)? FixedSizeMm { get; set; }
        public Guid? OccurrenceId { get; init; }
        public int? LoadedScale { get; init; }
        public double LoadedWidthMm { get; init; }
        public double? LabelOffsetXmm { get; init; }
        public double? LabelOffsetYmm { get; init; }
        public double? LabelLineMm { get; init; }
        public string? ViewportType { get; init; }
        public Visibility ThumbnailVisibility => Thumbnail is null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility PlaceholderVisibility => Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

        public string Instructions
        {
            get => _instructions;
            set => SetField(ref _instructions, value ?? string.Empty);
        }

        public string XmmText
        {
            get => _xmmText;
            set => SetField(ref _xmmText, value ?? string.Empty);
        }

        public string YmmText
        {
            get => _ymmText;
            set => SetField(ref _ymmText, value ?? string.Empty);
        }

        public string ScaleText
        {
            get => _scaleText;
            set => SetField(ref _scaleText, value ?? string.Empty);
        }

        public double CanvasLeft
        {
            get => _canvasLeft;
            private set => SetField(ref _canvasLeft, value);
        }

        public double CanvasTop
        {
            get => _canvasTop;
            private set => SetField(ref _canvasTop, value);
        }

        public double CanvasWidth
        {
            get => _canvasWidth;
            private set => SetField(ref _canvasWidth, value);
        }

        public double CanvasHeight
        {
            get => _canvasHeight;
            private set => SetField(ref _canvasHeight, value);
        }

        public void SetCanvasRect(double left, double top, double width, double height)
        {
            CanvasLeft = left;
            CanvasTop = top;
            CanvasWidth = width;
            CanvasHeight = height;
        }

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

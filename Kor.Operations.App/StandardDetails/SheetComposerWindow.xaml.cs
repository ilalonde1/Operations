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
    private const double SheetWidthMm = 914.4;
    private const double SheetHeightMm = 609.6;
    private const double TitleBlockWidthMm = 185;
    private const double DefaultPlacementWidthMm = 155;
    private const double MinPlacementWidthMm = 45;
    private const double MaxPlacementWidthMm = SheetWidthMm - TitleBlockWidthMm - 40;
    private const double SnapGridMm = 5;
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
        string? selectedKind = null)
    {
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

            SummaryText.Text = $"{_details.Count} approved detail(s) loaded.";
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
                ProjectNumberBox.Text.Trim(),
                ProjectInstructionsBox.Text.Trim());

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

        x = Clamp(x, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2));
        y = Clamp(y, size.Height / 2, SheetHeightMm - (size.Height / 2));
        SetPlacementCenter(row, x, y, updateText: true);
    }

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
        var x = Clamp(center.X, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2));
        var y = Clamp(center.Y, size.Height / 2, SheetHeightMm - (size.Height / 2));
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
        xMm = Clamp(xMm, size.Width / 2, SheetWidthMm - TitleBlockWidthMm - (size.Width / 2));
        yMm = Clamp(yMm, size.Height / 2, SheetHeightMm - (size.Height / 2));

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

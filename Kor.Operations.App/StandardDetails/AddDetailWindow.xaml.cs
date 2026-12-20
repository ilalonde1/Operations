#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The act the catalogue never had: "this drawing is now a KOR standard detail."
///
/// Order matters. The picked drawing is checked again in the current authoring file FIRST
/// (<see cref="DetailIntake.AddCheckedAsync"/>); minting the number and writing the catalogue row is one database
/// transaction and the last step. Nothing is written into Revit.
/// </summary>
public partial class AddDetailWindow : Window
{
    // Per request: the longest is Revit opening the file. A Revit that is not there is noticed sooner, by the first request
    // (AuthoringFile gives that one a minute).
    private static readonly TimeSpan RevitTimeout = TimeSpan.FromMinutes(5);
    private const string NotHere = "Not here? Save the drawing in the authoring file, close the file, then press Reload.";

    private readonly KorStandardsPromoterRepository _promoter;
    private readonly KorStandardsReadRepository _catalogue;
    private readonly DetailIntake _intake;
    private readonly string _actor;

    private IReadOnlyList<ViewInModel> _uncatalogued = Array.Empty<ViewInModel>();
    private bool _busy;

    /// <summary>The numbers minted in this sitting, so the caller can report and refresh.</summary>
    internal List<string> AddedDetailNumbers { get; } = [];

    internal AddDetailWindow(KorStandardsPromoterRepository promoter, KorStandardsReadRepository catalogue,
        DetailIntake intake, string actor)
    {
        InitializeComponent();
        _promoter = promoter ?? throw new ArgumentNullException(nameof(promoter));
        _catalogue = catalogue ?? throw new ArgumentNullException(nameof(catalogue));
        _intake = intake ?? throw new ArgumentNullException(nameof(intake));
        _actor = string.IsNullOrWhiteSpace(actor) ? Environment.UserName : actor;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await LoadViewsAsync();

    private async void Reload_Click(object sender, RoutedEventArgs e) => await LoadViewsAsync();

    private async System.Threading.Tasks.Task LoadViewsAsync()
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Opening the authoring file on the Revit computer. This can take a few minutes...");
        try
        {
            // The catalogue's own view ids first, because that read is milliseconds and it spares
            // the bridge from reporting 46 parameters each for a thousand views it already knows.
            var snapshot = await _intake.ListDetailViewsAsync(await KnownViewIdsAsync(), RevitTimeout);
            _uncatalogued = snapshot.Uncatalogued;

            ApplyFilter();
            SummaryText.Text = $"{snapshot.Views.Count} drawings in {snapshot.FileRead}; "
                               + $"{snapshot.Views.Count - _uncatalogued.Count} are already in the catalogue.";
            SetStatus(_uncatalogued.Count == 0
                ? "Every drawing in the authoring file is already in the catalogue. " + NotHere
                : "Pick the drawing you want to make a standard. " + NotHere);
        }
        catch (Exception ex)
        {
            _uncatalogued = Array.Empty<ViewInModel>();
            ApplyFilter();
            SetStatus("The drawings could not be listed. Press Reload to try again.");
            MessageBox.Show(this,
                ex is AuthoringFileException ? ex.Message : "The catalogue could not be read. Check that you are on the office network, then press Reload. No number was used.",
                "Add a Standard Detail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
            UpdateAddButton();
        }
    }

    /// <summary>Every view the catalogue holds, retired details included: their drawings are never offered a second number.</summary>
    private async System.Threading.Tasks.Task<IReadOnlySet<long>> KnownViewIdsAsync()
        => (await _catalogue.LoadCatalogueBindingAsync(includeRetired: true))
            .Where(x => x.ViewElementId.HasValue)
            .Select(x => x.ViewElementId!.Value)
            .ToHashSet();

    private void ApplyFilter()
    {
        var needle = SearchBox.Text?.Trim() ?? "";
        var shown = string.IsNullOrEmpty(needle)
            ? _uncatalogued
            : _uncatalogued.Where(x => x.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();

        ViewsGrid.ItemsSource = shown;
        ListCountText.Text = shown.Count == _uncatalogued.Count
            ? $"{_uncatalogued.Count} not yet standards"
            : $"{shown.Count} of {_uncatalogued.Count} not yet standards";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ViewsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewsGrid.SelectedItem is ViewInModel view && string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            // Offered, not imposed: the view name is usually the right title and occasionally is a
            // drafting note. It stays editable and is only prefilled while the box is untouched.
            TitleBox.Text = view.Name.Trim();
        }

        UpdateAddButton();
    }

    private void ViewsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewsGrid.SelectedItem is ViewInModel)
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        }
    }

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateAddButton();

    private void UpdateAddButton()
        => AddButton.IsEnabled = !_busy
                                 && ViewsGrid.SelectedItem is ViewInModel
                                 && !string.IsNullOrWhiteSpace(TitleBox.Text);

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || ViewsGrid.SelectedItem is not ViewInModel view)
        {
            return;
        }

        var title = TitleBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            SetStatus("A title is required. It is what an engineer searches on.");
            return;
        }

        var (kind, isSheet) = TypeFields(SelectedTag(TypeCombo));
        var discipline = SelectedTag(DisciplineCombo) ?? "General";
        var basis = string.IsNullOrWhiteSpace(BasisBox.Text)
            ? $"Added in Operations Standard Details from view '{view.Name}'."
            : BasisBox.Text.Trim();

        SetBusy(true, "Checking the drawing on the Revit computer. This can take a few minutes...");
        try
        {
            var request = new NewDetailRequest(title, discipline, kind, isSheet,
                _intake.RecordedDocumentName, view.Id, view.Name, view.Kind);

            var (ok, detailNumber, message) = await _intake.AddCheckedAsync(view, KnownViewIdsAsync,
                () => _promoter.AddDetailAsync(request, _actor, basis), RevitTimeout);
            if (!ok)
            {
                SetStatus(message);
                MessageBox.Show(this, message, "Add a Standard Detail", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AddedDetailNumbers.Add(detailNumber);

            SetStatus($"{detailNumber} added. It is not approved yet.");
            MessageBox.Show(this,
                $"{detailNumber} — {title}" + Environment.NewLine + Environment.NewLine
                + "It is in the catalogue, tied to the drawing you picked." + Environment.NewLine + Environment.NewLine
                + "Next: open its PDF to check the drawing, approve it, then publish to the master.",
                "Add a Standard Detail", MessageBoxButton.OK, MessageBoxImage.Information);

            // It is a standard now, so it leaves the candidate list.
            _uncatalogued = _uncatalogued.Where(x => x.Id != view.Id).ToList();
            ApplyFilter();
            TitleBox.Clear();
            BasisBox.Clear();
        }
        catch (AuthoringFileException ex)
        {
            SetStatus(ex.Message);
            MessageBox.Show(this, ex.Message, "Add a Standard Detail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            // Only the mint itself can end here: whether its number was used is not known.
            Serilog.Log.Warning(ex, "Standard Details: adding a detail ended without an answer.");
            SetStatus(KorStandardsPromoterRepository.AddNotConfirmed);
            MessageBox.Show(this, KorStandardsPromoterRepository.AddNotConfirmed, "Add a Standard Detail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
            UpdateAddButton();
        }
    }

    /// <summary>A drawing is never added as a sheet: detail.AddDetail (migration 182) keeps IsSheet = 1 for the master's own sheets,
    /// and publish leaves every sheet entry out.</summary>
    internal static (string Kind, bool IsSheet) TypeFields(string? type)
        => type switch
        {
            "custom" => ("custom", false),
            "note-schedule" => ("general-note", false),
            _ => ("typical", false),
        };

    private static string? SelectedTag(Selector combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    /// <summary>The proposal this window was opened from (Accept on a new proposal), or null.</summary>
    internal ProposalRow? FromProposal { get; private set; }

    /// <summary>
    /// Ian #157077: Accept on a new proposal opens this window with the proposal's title, discipline and why already filled in, and a link to
    /// the drawing the proposer attached (on the office share). The gatekeeper still picks the drawing in AUTHORING; the title then stays
    /// (TitleBox is only offered the view's name while empty).
    /// </summary>
    internal void FillFrom(ProposalRow proposal)
    {
        FromProposal = proposal;
        Title = $"Add a Standard Detail - accepting \"{proposal.Title}\"";
        TitleBox.Text = proposal.Title;
        var discipline = DisciplineCombo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(x => string.Equals(x.Tag?.ToString(), proposal.SetName, StringComparison.OrdinalIgnoreCase));
        if (discipline is not null) DisciplineCombo.SelectedItem = discipline;
        BasisBox.Text = $"Proposed by {proposal.ProposedBy}: {proposal.Why}";
        ProposalDrawingLink.Visibility = StandardDetailsFileStore.IsSharedPath(proposal.DrawingAt) ? Visibility.Visible : Visibility.Collapsed;
        ProposalDrawingLink.ToolTip = proposal.DrawingAt;
    }

    private void OpenProposalDrawing_Click(object sender, RoutedEventArgs e)
    {
        if (FromProposal is not { } proposal || !StandardDetailsFileStore.IsSharedPath(proposal.DrawingAt)) return;
        if (!System.IO.File.Exists(proposal.DrawingAt))
        {
            MessageBox.Show(this, $"The attached drawing is not there any more:{Environment.NewLine}{proposal.DrawingAt}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Kor.Operations.Shared.ShellOpen.Path(proposal.DrawingAt);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = AddedDetailNumbers.Count > 0;
        Close();
    }

    /// <summary>Stays open while Revit is being asked: a number added after the window is gone would be reported to nobody.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = _busy;
        base.OnClosing(e);
    }

    private void SetBusy(bool busy, string? message)
    {
        _busy = busy;
        CancelButton.IsEnabled = !busy;
        Cursor = busy ? Cursors.Wait : null;
        AddButton.IsEnabled = !busy && AddButton.IsEnabled;
        if (message is not null)
        {
            SetStatus(message);
        }
    }

    private void SetStatus(string message) => StatusText.Text = message;
}

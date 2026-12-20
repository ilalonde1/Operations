#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Changing a detail's title or discipline. Kind and is-sheet already had setters; these two did
/// not, so until migration 102 a typo in either was an sa job.
/// </summary>
public partial class EditDetailWindow : Window
{
    private readonly string _originalTitle;
    private readonly string _originalDiscipline;

    /// <summary>Null when unchanged, so the procedure leaves the stored value alone.</summary>
    internal string? NewTitle { get; private set; }

    /// <summary>Null when unchanged, "" to clear it — the procedure distinguishes the two.</summary>
    internal string? NewDiscipline { get; private set; }

    internal string Why { get; private set; } = string.Empty;

    /// <summary>Row 10369: true when this window proposes a detail instead of editing one (<see cref="ForProposal"/>).</summary>
    internal bool IsProposal { get; private set; }

    /// <summary>A proposal's answers, set by Propose: the title, the discipline/set (null = none) and where the drawing is.</summary>
    internal (string Title, string? Set, string DrawingAt)? Proposal { get; private set; }

    /// <summary>
    /// Row 10369 (Ian #157049): the same form proposes a detail. Tools > Propose a detail passes no detail number (a new detail);
    /// Suggest a change on a detail passes its number, title and discipline. It asks the title, the set, where the drawing is and why
    /// (all but the set required) and changes nothing itself: the caller sends it to detail.ProposeDetail.
    /// </summary>
    internal static EditDetailWindow ForProposal(string? detailNumber, string title, string discipline)
    {
        var window = new EditDetailWindow(detailNumber ?? string.Empty, title, discipline) { IsProposal = true };
        window.Title = detailNumber is null ? "Propose a detail" : "Suggest a change";
        window.WindowTitleText.Text = detailNumber is null ? "Propose a standard detail" : $"Suggest a change to {detailNumber}";
        window.PromptText.Text = detailNumber is null
            ? "A drawing you keep redrawing that is not in the catalogue? Say where it is and why; the gatekeeper decides, and you see the outcome under Registers > Proposals."
            : "What should change in this detail? Say where your drawing is and why; the gatekeeper decides, and you see the outcome under Registers > Proposals.";
        window.DisciplineLabel.Text = "Set (discipline)";
        window.DrawingAtPanel.Visibility = Visibility.Visible;
        window.WhyBox.ToolTip = "One line on why: it is what the gatekeeper reads first.";
        window.SaveButton.Content = "Propose";
        return window;
    }

    /// <summary>What stops a proposal being sent, in the form's words; null when it can be sent.</summary>
    internal static string? ProposalRefusal(string? title, string? drawingAt, string? why)
        => string.IsNullOrWhiteSpace(title) ? "A title is required."
            : string.IsNullOrWhiteSpace(drawingAt) ? "Say where the drawing is: the Revit job file and view, or a PDF or snip."
            : string.IsNullOrWhiteSpace(why) ? "Say why, in a line: it is what the gatekeeper reads first."
            : null;

    internal EditDetailWindow(string detailNumber, string title, string discipline)
    {
        InitializeComponent();
        _originalTitle = title ?? string.Empty;
        _originalDiscipline = discipline ?? string.Empty;

        WindowTitleText.Text = $"Edit {detailNumber}";
        TitleBox.Text = _originalTitle;
        SelectDiscipline(_originalDiscipline);

        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void SelectDiscipline(string discipline)
    {
        var match = DisciplineCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(x => string.Equals(x.Tag?.ToString() ?? "", discipline, StringComparison.OrdinalIgnoreCase));

        // An unrecognised stored value (there are 3 details with no discipline at all) lands on
        // "(none)" rather than silently picking Concrete.
        DisciplineCombo.SelectedItem = match ?? DisciplineCombo.Items.OfType<ComboBoxItem>().Last();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (IsProposal)
        {
            var refusal = ProposalRefusal(TitleBox.Text, DrawingAtBox.Text, WhyBox.Text);
            if (refusal is not null)
            {
                MessageBox.Show(this, refusal, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var set = (DisciplineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            Proposal = (TitleBox.Text.Trim(), string.IsNullOrWhiteSpace(set) ? null : set, DrawingAtBox.Text.Trim());
            Why = WhyBox.Text.Trim();
            DialogResult = true;
            return;
        }

        var title = TitleBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            MessageBox.Show(this, "A title is required.", "Standard Details — Edit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var discipline = (DisciplineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";

        // Only send what actually changed: the procedure journals a row per field it changes, and a
        // log that fills with no-ops is a log nobody reads.
        NewTitle = string.Equals(title, _originalTitle, StringComparison.Ordinal) ? null : title;
        NewDiscipline = string.Equals(discipline, _originalDiscipline, StringComparison.OrdinalIgnoreCase) ? null : discipline;

        if (NewTitle is null && NewDiscipline is null)
        {
            DialogResult = false;
            return;
        }

        Why = WhyBox.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

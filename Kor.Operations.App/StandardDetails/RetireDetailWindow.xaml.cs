#nullable enable
using System.Windows;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Retiring a detail, with the reason that detail.RetireDetail requires - and, through <see cref="ForProjectSet"/>, retiring
/// a project set with the reason detail.RetireProjectSet requires (row 9672: one retire dialog, not two).
///
/// KOR-D-00003 was retired by a hand-edit in SQL with RetiredReason NULL and no record of who did
/// it. Nobody can now say why. The reason is enforced in the procedure, not only asked for here.
/// </summary>
public partial class RetireDetailWindow : Window
{
    private readonly int _minimumReason;
    private readonly string _what;

    internal string Reason { get; private set; } = string.Empty;

    internal RetireDetailWindow(string detailNumber, string title)
        : this($"Retire {detailNumber}", title, warning: null, minimumReason: 1, maximumReason: 400, reasonExample: null, what: "A detail")
    {
    }

    private RetireDetailWindow(string heading, string prompt, string? warning, int minimumReason, int maximumReason, string? reasonExample,
        string what)
    {
        InitializeComponent();
        _minimumReason = minimumReason;
        _what = what;
        WindowTitleText.Text = heading;
        PromptText.Text = prompt;
        if (warning is not null) WarningText.Text = warning;
        ReasonBox.MaxLength = maximumReason;
        if (reasonExample is not null) ReasonBox.ToolTip = reasonExample;
        ReasonBox.Focus();
    }

    /// <summary>The same dialog for a project set: the warning says what retiring a set does, and the reason must be as long
    /// as detail.RetireProjectSet demands, so the procedure's refusal is not the first the user hears of it.</summary>
    internal static RetireDetailWindow ForProjectSet(ProjectSetRow set)
    {
        var window = new RetireDetailWindow(
            $"Retire set \"{set.Name}\"",
            set.IsOffice ? $"An office standard set, {set.SheetCountText}." : $"Project {set.JobNumber}, {set.SheetCountText}.",
            $"It leaves the set list {(set.IsOffice ? "of the office standard sheets" : "for this project")}, and nobody can add sheets to it or print it again. Nothing is deleted: "
            + "the set, its sheets and this reason stay in the record.",
            ProjectSetPayload.MinRetireReason,
            ProjectSetPayload.MaxRetireReason,
            $"Required, at least {ProjectSetPayload.MinRetireReason} characters. Example: saved by mistake under the wrong project number.",
            what: "A set");
        window.Title = "Retire set";
        return window;
    }

    /// <summary>Null when the reason will be accepted; otherwise what is wrong with it, in words a user can act on.
    /// The count is of the string this dialog SENDS (<see cref="Reason"/> is the text with Trim() applied), so it is the count the
    /// procedure makes: its LTRIM/RTRIM and LEN find no whitespace left at either end, and blank lines inside count in both.</summary>
    internal static string? ReasonRefusal(string? reason, int minimum, string what = "A detail")
    {
        var trimmed = (reason ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return $"A reason is required. {what} that vanishes with no reason cannot be defended to the engineer who used it.";
        if (trimmed.Length < minimum)
            return $"The reason needs at least {minimum} characters ({trimmed.Length} so far): say why, so the record can be understood later.";
        return null;
    }

    private void Retire_Click(object sender, RoutedEventArgs e)
    {
        var refusal = ReasonRefusal(ReasonBox.Text, _minimumReason, _what);
        if (refusal is not null)
        {
            MessageBox.Show(this, refusal, "Standard Details — Retire", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Reason = ReasonBox.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

#nullable enable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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

    /// <summary>The catalogue detail a Suggest a change is about; null for a new detail.</summary>
    internal string? ProposalDetailNumber { get; private set; }

    /// <summary>A proposal's answers, set by Propose: the title and the discipline/set (null = none). For a change these are the detail's own.</summary>
    internal (string Title, string? Set)? Proposal { get; private set; }

    /// <summary>The attached drawing: a file the person picked (this PC's path, copied to the share by the caller) or a pasted screenshot as PNG.</summary>
    internal string? AttachedFile { get; private set; }

    internal byte[]? AttachedPng { get; private set; }

    internal bool HasAttachment => AttachedFile is not null || AttachedPng is { Length: > 0 };

    /// <summary>
    /// Row 10369, simplified on Ian's word (#157077, 20 Dec: "Shouldn't the interface KNOW that???"). One form, two uses, changing nothing
    /// itself (the caller sends it to detail.ProposeDetail):
    ///  - Suggest a change (a detail's right-click, <paramref name="detailNumber"/> given): the detail shown read-only (number, title, its
    ///    picture) and ONE required question, "What should change?", with an optional markup attached. No title, set or location to type.
    ///  - Propose a new detail (Tools): title, set, why, and the drawing ATTACHED (required): a PDF, DWG or picture, or a pasted screenshot.
    /// </summary>
    internal static EditDetailWindow ForProposal(string? detailNumber, string title, string discipline, ImageSource? picture = null)
    {
        var window = new EditDetailWindow(detailNumber ?? string.Empty, title, discipline) { IsProposal = true, ProposalDetailNumber = detailNumber };
        window.AttachPanel.Visibility = Visibility.Visible;
        window.SaveButton.Content = "Propose";
        window.WhyBox.ToolTip = "It is what the gatekeeper reads first.";
        window.PreviewKeyDown += window.PasteKey;
        if (detailNumber is null)
        {
            window.Title = "Propose a detail";
            window.WindowTitleText.Text = "Propose a standard detail";
            window.PromptText.Text = "A drawing you keep redrawing that is not in the catalogue? Attach it and say why; the gatekeeper decides, and you see the outcome under Registers > Proposals.";
            window.DisciplineLabel.Text = "Set (discipline)";
            window.AttachLabel.Text = "Attach the drawing (required)";
        }
        else
        {
            window.Title = "Suggest a change";
            window.WindowTitleText.Text = $"Suggest a change to {detailNumber}";
            window.PromptText.Text = "The gatekeeper decides, and you see the outcome under Registers > Proposals.";
            window.TitlePanel.Visibility = Visibility.Collapsed;
            window.DetailPanel.Visibility = Visibility.Visible;
            window.DetailNumberText.Text = detailNumber;
            window.DetailTitleText.Text = title;
            window.DetailPicture.Source = picture;
            window.DetailPicture.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
            window.WhyLabel.Text = "What should change?";
            window.AttachLabel.Text = "Attach a markup (optional)";
            window.Loaded += (_, _) => window.WhyBox.Focus();
        }

        return window;
    }

    /// <summary>What stops a proposal being sent, in the form's words; null when it can be sent. A new detail needs a title, its drawing
    /// attached and why; a change needs only what should change.</summary>
    internal static string? ProposalRefusal(bool isChange, string? title, bool hasAttachment, string? why)
        => isChange
            ? (string.IsNullOrWhiteSpace(why) ? "Say what should change." : null)
            : string.IsNullOrWhiteSpace(title) ? "A title is required."
            : !hasAttachment ? "Attach the drawing: Browse for a PDF, DWG or picture, or paste a screenshot."
            : string.IsNullOrWhiteSpace(why) ? "Say why, in a line: it is what the gatekeeper reads first."
            : null;

    /// <summary>What detail.Proposal.DrawingAt keeps when a change has no markup: the catalogue detail itself (Ian #157077).</summary>
    internal static string CatalogueDetailLocation(string detailNumber) => $"{detailNumber} (the catalogue detail)";

    private void BrowseAttachment_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Attach the drawing",
            Filter = "Drawings (*.pdf;*.dwg;*.png;*.jpg;*.jpeg)|*.pdf;*.dwg;*.png;*.jpg;*.jpeg",
        };
        if (picker.ShowDialog(this) != true) return;
        Attach(picker.FileName, null);
    }

    private void PasteAttachment_Click(object sender, RoutedEventArgs e) => PasteFromClipboard();

    private void PasteKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Ctrl+V pastes a screenshot only when the clipboard holds a picture or a file; text still pastes into the box with the caret.
        if (e.Key != System.Windows.Input.Key.V || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        var pictureOrFile = false;
        if (!ReadClipboard(() => pictureOrFile = Clipboard.ContainsImage() || ClipboardFile() is not null))
        {
            e.Handled = true; // review 5827: the form has said the clipboard is busy; the text box does not try a second read
            return;
        }

        if (pictureOrFile) // review 5791: a copied .docx still pastes as text
        {
            PasteFromClipboard();
            e.Handled = true;
        }
    }

    /// <summary>A pasted screenshot (a picture on the clipboard, saved as PNG) or a copied file of a kind a proposal takes.</summary>
    private void PasteFromClipboard()
    {
        BitmapSource? image = null;
        string? file = null;
        if (!ReadClipboard(() =>
            {
                image = Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
                if (image is null) file = ClipboardFile();
            }))
            return;

        if (image is not null) { Attach(null, ToPng(image)); return; }
        if (file is not null) { Attach(file, null); return; }
        MessageBox.Show(this, "The clipboard holds no screenshot. Take a snip (Windows + Shift + S), then paste.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>What the form says when another program holds the clipboard open.</summary>
    internal const string ClipboardBusyText = "The clipboard is in use by another program, so nothing was pasted. Wait a moment, then paste again.";

    /// <summary>Review 5792: WPF's Clipboard calls throw a COMException (CLIPBRD_E_CANT_OPEN) while another program holds the clipboard
    /// open. Runs <paramref name="read"/>; if the clipboard throws, the form says so under the attachment (<see cref="ClipboardBusyText"/>),
    /// the failure is logged, and false comes back, so nothing leaves the Ctrl+V handler. Internal so a test throws without a real clipboard.</summary>
    internal bool ReadClipboard(Action read)
    {
        try
        {
            read();
            AttachedText.Text = AttachedDescription(AttachedFile, AttachedPng); // review 5827: a busy line from an earlier try goes away
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Serilog.Log.Warning(ex, "Standard Details: the clipboard could not be read (another program holds it).");
            // Review 5827: what is already attached stays said, with the busy line under it.
            AttachedText.Text = HasAttachment ? AttachedDescription(AttachedFile, AttachedPng) + Environment.NewLine + ClipboardBusyText : ClipboardBusyText;
            return false;
        }
    }

    /// <summary>The first copied file of a kind a proposal takes (.pdf .dwg .png .jpg), or null.</summary>
    private static string? ClipboardFile()
        => Clipboard.ContainsFileDropList()
            ? Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(f => StandardDetailsFileStore.ProposalFileExtensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
            : null;

    /// <summary>A picture as PNG bytes (what a pasted screenshot is saved as).</summary>
    internal static byte[] ToPng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new System.IO.MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Takes one attachment (the last one given wins). Internal so a UI test attaches without a dialog.</summary>
    internal void Attach(string? file, byte[]? png)
    {
        AttachedFile = file;
        AttachedPng = png;
        AttachedText.Text = AttachedDescription(file, png);
    }

    internal static string AttachedDescription(string? file, byte[]? png)
        => png is { Length: > 0 } ? $"Pasted screenshot attached ({png.Length / 1024 + 1} KB). It is copied to the office share when you propose."
            : file is not null ? $"Attached: {System.IO.Path.GetFileName(file)}. It is copied to the office share when you propose."
            : "Nothing attached yet.";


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
            var isChange = ProposalDetailNumber is not null;
            var refusal = ProposalRefusal(isChange, TitleBox.Text, HasAttachment, WhyBox.Text);
            if (refusal is not null)
            {
                MessageBox.Show(this, refusal, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var set = (DisciplineCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            // A change keeps the detail's own title and discipline (Ian #157077); a new detail takes what was typed.
            Proposal = isChange
                ? (_originalTitle, string.IsNullOrWhiteSpace(_originalDiscipline) ? null : _originalDiscipline)
                : (TitleBox.Text.Trim(), string.IsNullOrWhiteSpace(set) ? null : set);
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

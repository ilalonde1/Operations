#nullable enable
using Kor.Operations.Core;
using Kor.Operations.Services;

namespace Kor.Operations.App.Views;

internal sealed class InvoicePickerRow : ObservableObject
{
    private bool _isChecked;
    private bool _isEnabled = true;

    public InvoicePickerRow(ClientArInvoiceDto src)
    {
        Source = src;
    }

    public ClientArInvoiceDto Source { get; }

    public string WBS1 => Source.wbS1;

    public string InvoiceNumber => Source.invoiceNumber;

    public string? ProjectName => Source.projectName;

    public string Currency => Source.currency;

    public decimal OutstandingBalance => Source.outstandingBalance;

    /// <summary>Null when Deltek has no invoice date for it (D46: it used to break the whole list).</summary>
    public int? DaysOutstanding => Source.daysOutstanding;

    public string? OtherCaseNote { get; init; }

    /// <summary>D48: already on this case (kept on save even when no longer open).</summary>
    public bool IsCaseMember { get; init; }

    public DateTime? InvoiceDate => Source.invoiceDate;

    /// <summary>Null when the invoice's amount is not in the ledger (D47: shown blank, never guessed).</summary>
    public decimal? OriginalAmount => Source.originalAmount;

    /// <summary>Original less outstanding: payments, credits and write-offs together; null when the original is unknown.</summary>
    public decimal? PaidAmount => Source.originalAmount is decimal original ? original - Source.outstandingBalance : null;

    public bool IsChecked
    {
        get => _isChecked;
        set => SetField(ref _isChecked, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetField(ref _isEnabled, value);
    }
}

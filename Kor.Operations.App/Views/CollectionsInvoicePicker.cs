#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kor.Operations.Services;

namespace Kor.Operations.App.Views;

/// <summary>
/// The case editor's invoice list, worked out without the window so it can be tested (Codex audit, 20 Dec).
/// D48: an invoice already on this case stays on it even when it is no longer open (paid, or written off in
/// Deltek): it is shown ticked and locked as "no longer open", and it is saved again, so saving a note or resolving
/// never drops it. The picker used to list open AR only, so a paid invoice vanished from the case on the next save
/// and a fully paid case could not be resolved (Resolve needed a ticked invoice).
/// D49: an invoice locked to another open case is never sent, even if its box is ticked.
/// D50: the total of the ticked invoices is given per currency, never as one sum of CAD and USD.
/// </summary>
internal static class CollectionsInvoicePicker
{
    internal const string NoLongerOpenNote = "no longer open (paid or closed in Deltek); stays on this case";

    internal static List<InvoicePickerRow> Build(
        IEnumerable<ClientArInvoiceDto> openAr,
        IEnumerable<CollectionsCaseInvoiceDto> onThisCase,
        long? caseId)
    {
        var members = onThisCase
            .Select(i => (Wbs1: i.wbS1.Trim(), Inv: i.invoiceNumber.Trim()))
            .ToHashSet();
        var rows = new List<InvoicePickerRow>();
        var seen = new HashSet<(string, string)>();
        foreach (var inv in openAr)
        {
            var key = (inv.wbS1.Trim(), inv.invoiceNumber.Trim());
            if (!seen.Add(key)) continue; // one row per invoice, whatever the server sends
            var isMember = members.Contains(key);
            var lockedToOther = !isMember && inv.activeCaseId.HasValue && (!caseId.HasValue || inv.activeCaseId.Value != caseId.Value);
            rows.Add(new InvoicePickerRow(inv)
            {
                IsEnabled = !lockedToOther,
                IsCaseMember = isMember,
                OtherCaseNote = lockedToOther ? $"on case #{inv.activeCaseId}" : null,
                IsChecked = isMember,
            });
        }

        foreach (var member in members.Where(m => !seen.Contains(m)))
        {
            var src = new ClientArInvoiceDto(member.Wbs1, member.Inv, null, "", null, 0m, null, null, caseId);
            rows.Add(new InvoicePickerRow(src)
            {
                IsEnabled = false,
                IsCaseMember = true,
                OtherCaseNote = NoLongerOpenNote,
                IsChecked = true,
            });
        }

        return rows;
    }

    /// <summary>The invoices a save sends: ticked rows that are this case's own or free to take; never one locked to another
    /// case. The server deletes the case's links that are not sent, so a member the user cannot untick (paid) is always
    /// sent, and Resolve (<paramref name="keepAllMembers"/>) changes the status, never the case's invoices (second review
    /// 21 Dec, R1: Select None then Resolve used to delete them all).</summary>
    internal static List<InvoiceRefDto> ToSave(IEnumerable<InvoicePickerRow> rows, bool keepAllMembers = false)
        => rows.Where(r => (r.IsCaseMember && (keepAllMembers || !r.IsEnabled)) || (r.IsChecked && (r.IsEnabled || r.IsCaseMember)))
               .Select(r => new InvoiceRefDto(r.WBS1, r.InvoiceNumber))
               .ToList();

    /// <summary>"2 of 3 invoices selected: CAD 100 + USD 100 outstanding" (one total per currency).</summary>
    internal static string Summary(IReadOnlyCollection<InvoicePickerRow> rows)
    {
        if (rows.Count == 0) return "";
        var ticked = rows.Where(r => r.IsChecked).ToList();
        var selectable = rows.Count(r => r.IsEnabled || r.IsCaseMember);
        var byCurrency = ticked
            .Where(r => r.OutstandingBalance != 0m)
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Currency) ? "?" : r.Currency.Trim().ToUpperInvariant())
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {g.Sum(r => r.OutstandingBalance).ToString("N0", CultureInfo.InvariantCulture)}")
            .ToList();
        var money = byCurrency.Count == 0 ? "nothing outstanding" : string.Join(" + ", byCurrency) + " outstanding";
        return $"{ticked.Count} of {selectable} invoices selected: {money}";
    }
}

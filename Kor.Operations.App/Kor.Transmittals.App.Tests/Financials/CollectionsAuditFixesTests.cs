#nullable enable
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Views;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, Collections (D46, D48, D49, D50). Compares: what the client does with a failed or
/// unreadable answer, and the case editor's invoice list, save set and total, on fixed inputs.
/// Does NOT compare: the SQL against Deltek (see Kor.Operations.Mcp.Tests CollectionsSqlShapeTests, text only), the
/// window itself, or a real save. Same-class fault this would miss: a server that answers 200 with an empty list
/// when its own read failed (the repository now throws for that, which only the MCP build checks).
/// </summary>
public sealed class CollectionsAuditFixesTests
{
    private static CollectionsClient ClientAnswering(HttpStatusCode status, string body)
        => new(new McpServerOptions { ServiceUrl = "http://mcp.test", Username = "u", Password = "p" },
               new HttpClient(new FixedHandler(status, body)));

    [Fact]
    public async Task D46_AServerError_IsAnError_NotAnEmptyList()
    {
        var client = ClientAnswering(HttpStatusCode.InternalServerError, "boom");
        await Assert.ThrowsAsync<CollectionsUnavailableException>(() => client.GetActiveAsync(CancellationToken.None));
        await Assert.ThrowsAsync<CollectionsUnavailableException>(() => client.GetArByClientAsync("CL1", CancellationToken.None));
        await Assert.ThrowsAsync<CollectionsUnavailableException>(() => client.GetActiveCaseInvoicesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task D46_UnreadableJson_IsAnError()
    {
        var client = ClientAnswering(HttpStatusCode.OK, "{not json");
        await Assert.ThrowsAsync<CollectionsUnavailableException>(() => client.GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task D46_ACaseThatDoesNotExist_IsNull_AndAFailedReadOfOneIsAnError()
    {
        Assert.Null(await ClientAnswering(HttpStatusCode.NotFound, "").GetDetailAsync(7, CancellationToken.None));
        await Assert.ThrowsAsync<CollectionsUnavailableException>(
            () => ClientAnswering(HttpStatusCode.InternalServerError, "").GetDetailAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task D46_ARealEmptyAnswer_IsStillAnEmptyList()
    {
        var rows = await ClientAnswering(HttpStatusCode.OK, "[]").GetActiveAsync(CancellationToken.None);
        Assert.Empty(rows);
    }

    /// <summary>Second review 21 Dec, R2: an answer that parses but is incomplete is an error too.</summary>
    [Fact]
    public async Task R2_AnIncompleteAnswer_IsAnError()
    {
        await Assert.ThrowsAsync<CollectionsUnavailableException>(
            () => ClientAnswering(HttpStatusCode.OK, "[{}]").GetActiveCaseInvoicesAsync(CancellationToken.None));
        await Assert.ThrowsAsync<CollectionsUnavailableException>(
            () => ClientAnswering(HttpStatusCode.OK, "{\"header\":{\"id\":7,\"clientID\":\"C\",\"status\":\"Open\",\"invoiceCount\":2},\"invoices\":[]}").GetDetailAsync(7, CancellationToken.None));
    }

    private static ClientArInvoiceDto Ar(string inv, decimal outstanding, string currency = "CAD", long? activeCase = null)
        => new("31000", inv, "Job", currency, outstanding, outstanding, new DateTime(2026, 1, 1), 300, activeCase);

    private static CollectionsCaseInvoiceDto OnCase(string inv)
        => new(1, 5, "31000", inv, new DateTime(2026, 2, 1), "ian");

    [Fact]
    public void D48_AnInvoicePaidSinceItWasPutOnTheCase_StaysOnTheCase()
    {
        // Case 5 holds INV-1 (now paid, so not in open AR) and INV-2 (still open).
        var rows = CollectionsInvoicePicker.Build(new[] { Ar("INV-2", 100m, activeCase: 5) }, new[] { OnCase("INV-1"), OnCase("INV-2") }, caseId: 5);

        var paid = Assert.Single(rows, r => r.InvoiceNumber == "INV-1");
        Assert.True(paid.IsChecked);
        Assert.False(paid.IsEnabled);
        Assert.True(paid.IsCaseMember);

        var saved = CollectionsInvoicePicker.ToSave(rows).Select(r => r.invoiceNumber).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "INV-1", "INV-2" }, saved); // saving a note keeps both
    }

    [Fact]
    public void D48_AFullyPaidCase_StillHasItsInvoicesToSave()
    {
        var rows = CollectionsInvoicePicker.Build(Array.Empty<ClientArInvoiceDto>(), new[] { OnCase("INV-1") }, caseId: 5);
        Assert.Single(CollectionsInvoicePicker.ToSave(rows));
    }

    /// <summary>Codex second review 21 Dec, R1: Select None, then Resolve, sent an empty list and the server deleted every
    /// invoice link of the case. Paid invoices never leave the case, and Resolve keeps all of the case's own.</summary>
    [Fact]
    public void R1_SelectNone_NeverTakesAPaidInvoiceOffTheCase()
    {
        var vm = new CollectionsCaseViewModel(ClientAnswering(HttpStatusCode.OK, "[]"), null!);
        foreach (var r in CollectionsInvoicePicker.Build(new[] { Ar("INV-2", 100m, activeCase: 5) }, new[] { OnCase("INV-1"), OnCase("INV-2") }, caseId: 5))
            vm.Invoices.Add(r);

        vm.SelectNoneCommand.Execute(null);

        Assert.True(vm.Invoices.Single(r => r.InvoiceNumber == "INV-1").IsChecked);   // paid: shown as staying
        Assert.False(vm.Invoices.Single(r => r.InvoiceNumber == "INV-2").IsChecked);  // open: the user may take it off
        foreach (var r in vm.Invoices) r.IsChecked = false;                           // however the tick was lost
        Assert.Equal("INV-1", Assert.Single(CollectionsInvoicePicker.ToSave(vm.Invoices)).invoiceNumber);
        Assert.Equal(2, CollectionsInvoicePicker.ToSave(vm.Invoices, keepAllMembers: true).Count);                // Resolve
    }

    [Fact]
    public void D49_AnInvoiceOnAnotherOpenCase_IsNeverSent_EvenIfTicked()
    {
        var rows = CollectionsInvoicePicker.Build(new[] { Ar("INV-9", 100m, activeCase: 8) }, Array.Empty<CollectionsCaseInvoiceDto>(), caseId: 5);
        var locked = Assert.Single(rows);
        Assert.False(locked.IsEnabled);
        locked.IsChecked = true;
        Assert.Empty(CollectionsInvoicePicker.ToSave(rows));
    }

    [Fact]
    public void D49_TheSameInvoiceTwice_IsOneRow()
    {
        var rows = CollectionsInvoicePicker.Build(new[] { Ar("INV-3", 100m), Ar("INV-3", 100m, activeCase: 5) }, Array.Empty<CollectionsCaseInvoiceDto>(), caseId: null);
        Assert.Single(rows);
    }

    [Fact]
    public void D50_CadAndUsd_AreTotalledSeparately()
    {
        var rows = CollectionsInvoicePicker.Build(new[] { Ar("A", 100m, "CAD"), Ar("B", 100m, "USD") }, Array.Empty<CollectionsCaseInvoiceDto>(), caseId: null);
        foreach (var r in rows) r.IsChecked = true;
        var text = CollectionsInvoicePicker.Summary(rows);
        Assert.Contains("CAD 100", text, StringComparison.Ordinal);
        Assert.Contains("USD 100", text, StringComparison.Ordinal);
        Assert.DoesNotContain("200", text, StringComparison.Ordinal);
    }

    [Fact]
    public void D47_AnUnknownOriginalAmount_IsBlank_NotAPaidFigure()
    {
        var row = new InvoicePickerRow(new ClientArInvoiceDto("31000", "X", null, "CAD", null, 100m, null, null, null));
        Assert.Null(row.OriginalAmount);
        Assert.Null(row.PaidAmount);
    }

    private sealed class FixedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

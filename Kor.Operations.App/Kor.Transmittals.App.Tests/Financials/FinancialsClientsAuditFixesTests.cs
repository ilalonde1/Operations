#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, Clients (D11, D12, D13), worker fin-w1. Compares: which client each open invoice is
/// credited to, the In Collections split when the case lookup failed / found nothing / matched beside a credit, and
/// which clients survive the list filter. Does NOT compare: the two SQL reads themselves (Deltek; D11 was measured
/// live on 20 Dec: 4 of 204 jobs with open AR carry it under 2 clients, $86,456 open on them), or the XAML that shows
/// "unknown". Same-class fault it would miss: an invoice whose AR row carries no client at all is credited to the
/// job's current client, which may not be its debtor.
/// </summary>
public sealed class FinancialsClientsAuditFixesTests
{
    private static readonly DateTime Today = new(2026, 12, 20);

    private static (ClientProjectRow Project, string ClientId, string ClientName, double Fx) Job(
        string wbs1, string clientId, double fee = 0, double billed = 0, double unposted = 0)
        => (new ClientProjectRow { Wbs1 = wbs1, Name = "Job " + wbs1, Status = "A", IsActive = true, Fee = fee, FeeBilled = billed, UnpostedFeeBilled = unposted },
            clientId, "Client " + clientId, 1.0);

    private static ArInvoiceOutstandingRow Invoice(string wbs1, string invoice, string clientId, double balance, int daysOld = 10)
        => new(wbs1, "", "", invoice, clientId, "Client " + clientId, Today.AddDays(-daysOld), null, daysOld, balance);

    private static Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>> Known(
        params (string Wbs1, string ClientId, double Total)[] entries)
    {
        var d = new Dictionary<string, Dictionary<string, (double Total, double Aged90Plus)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (!d.TryGetValue(e.Wbs1, out var inner)) d[e.Wbs1] = inner = new(StringComparer.OrdinalIgnoreCase);
            inner[e.ClientId] = (e.Total, 0);
        }
        return d;
    }

    [Fact]
    public void D11_AJobMovedFromAToB_SplitsItsReceivablesByTheInvoiceClient()
    {
        var rollups = FinancialsService.RollUpClients(
            new[] { Job("31000", "B", fee: 5_000, billed: 1_000) },
            new[] { Invoice("31000", "1", "A", 900), Invoice("31000", "2", "B", 100) },
            Known(), Today);

        var a = rollups.Single(c => c.ClientId == "A");
        var b = rollups.Single(c => c.ClientId == "B");
        Assert.Equal(900, a.Outstanding);
        Assert.Equal(100, b.Outstanding);
        // The fee, the billing and the project count stay with the job's current client.
        Assert.Equal(0, a.ProjectCount);
        Assert.Equal(0, a.LifetimeFee);
        Assert.Equal(1, b.ProjectCount);
        Assert.Equal(5_000, b.LifetimeFee);
        Assert.True(Assert.Single(a.Projects).IsReceivableOnly);
    }

    [Fact]
    public void D11_CaseBalances_FollowTheInvoiceClient()
    {
        var rows = new (string, string, double, string, DateTime?, DateTime?, string)[]
        {
            ("31000", "1", 900, "CAD", Today.AddDays(-10), null, "A"),
            ("31000", "2", 100, "CAD", Today.AddDays(-10), null, "B"),
        };
        var cases = new HashSet<(string, string)> { ("31000", "1"), ("31000", "2") };
        var split = FinancialsService.AccumulateInCollectionsByWbs1AndClient(rows, Today, 1.36, cases);
        Assert.Equal(900, split["31000"]["A"].Total);
        Assert.Equal(100, split["31000"]["B"].Total);
    }

    [Fact]
    public void D12_AFailedLookup_IsUnknown_NotRegularAr()
    {
        var rollups = FinancialsService.RollUpClients(
            new[] { Job("31000", "B", fee: 1_000) },
            new[] { Invoice("31000", "1", "B", 100) },
            inCollections: null, Today);

        var b = Assert.Single(rollups);
        Assert.False(b.CollectionsSplitKnown);
        Assert.Equal("unknown", b.OutstandingInCollectionsDisplay);
        Assert.Equal("unknown", b.OutstandingRegularDisplay);
    }

    [Fact]
    public void D12_NoActiveCases_IsAKnownZero()
    {
        var b = Assert.Single(FinancialsService.RollUpClients(
            new[] { Job("31000", "B", fee: 1_000) },
            new[] { Invoice("31000", "1", "B", 100) },
            Known(), Today));
        Assert.True(b.CollectionsSplitKnown);
        Assert.Equal(0, b.OutstandingInCollections);
        Assert.Equal(100, b.OutstandingRegular);
    }

    [Fact]
    public void D12_AMatchedInvoiceBesideACredit_KeepsItsGross100_AndTheNetIs40()
    {
        var b = Assert.Single(FinancialsService.RollUpClients(
            new[] { Job("31000", "B", fee: 1_000) },
            new[] { Invoice("31000", "1", "B", 100), Invoice("31000", "2", "B", -60) },
            Known(("31000", "B", 100)), Today));
        Assert.Equal(40, b.Outstanding);
        Assert.Equal(100, b.OutstandingInCollections);
        Assert.Equal(-60, b.OutstandingRegular);
    }

    [Fact]
    public void D13_ACreditOnlyClient_AndAPendingOnlyClient_StayInTheList()
    {
        var rollups = FinancialsService.RollUpClients(
            new[] { Job("31000", "CREDIT"), Job("31001", "PENDING", unposted: 250) },
            new[] { Invoice("31000", "1", "CREDIT", -500) },
            Known(), Today);

        Assert.Equal(-500, rollups.Single(c => c.ClientId == "CREDIT").Outstanding);
        Assert.Equal(250, rollups.Single(c => c.ClientId == "PENDING").LifetimeUnpostedBilled);
    }
}

#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Kor.Operations.Mcp.Collections;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Alerts;

/// <summary>
/// Codex whole audit of 20 Dec, D47, D49, D106: the SHAPE of the Collections SQL. Text only: it does not run the
/// SQL or measure row counts (the live before/after read is recorded in the audit ledger). Same-class fault it
/// would miss: a new join that fans out under another alias name.
/// </summary>
public sealed class CollectionsSqlShapeTests
{
    [Fact]
    public void D47_InvoiceAmounts_IsSummedOncePerInvoice_NotPerArPhaseRow_AndLeftJoined()
    {
        var sql = CollectionsRepository.BuildOpenArSql("CL00439");
        var amounts = Regex.Match(sql, @"InvoiceAmounts AS \((?<body>.*?)\n\)", RegexOptions.Singleline).Groups["body"].Value;
        Assert.False(string.IsNullOrEmpty(amounts));
        Assert.DoesNotMatch(@"(?i)JOIN\s+\S*dbo\.AR\b", amounts);          // no join to the per-phase AR rows
        Assert.Matches(@"(?i)JOIN\s+ARDeduped\b", amounts);                // the one-row-per-invoice set
        Assert.Matches(@"(?i)LEFT JOIN InvoiceAmounts ia", sql);            // open AR with no IN line is kept
    }

    [Fact]
    public void InvoiceAges_AreCountedToTheDateGiven_NotTheDeltekServersClock()
    {
        // Last worker, item 1 (row 10464): GETDATE() on the Deltek server was a day ahead of the office at 23:49, so 366 open invoices read
        // one day older than the proof counted. A run after local midnight would hide it, so the date is passed here.
        var sql = CollectionsRepository.BuildOpenArSql("CL00439", new DateTime(2026, 12, 21));
        Assert.Contains("DATEDIFF(DAY, a.InvoiceDate, ''2026-12-21'') AS DaysOutstanding", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("GETDATE()", sql, StringComparison.Ordinal);
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"DATEDIFF(DAY, a.InvoiceDate, ''{today}'')", CollectionsRepository.BuildOpenArSql("CL00439"), StringComparison.Ordinal);
    }

    [Fact]
    public void D49_TheActiveCase_IsOneLookupPerInvoice()
    {
        var sql = CollectionsRepository.BuildOpenArSql("CL00439");
        Assert.Contains("OUTER APPLY", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT JOIN Mcp.CollectionsCaseInvoice", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void D106_TheAgingAlert_ExcludesAnInvoiceOnAnyOpenCase_WithOneNotExists()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.Mcp", "Alerts", "Rules", "Cash", "ArAgingRule.cs"));
        Assert.DoesNotContain("cci.Id IS NULL OR cc.Status = N'Resolved'", source, StringComparison.Ordinal);
        // One: the alert rows and the client totals beside them come from the same OpenAr rows (they were two reads, two checks).
        Assert.Single(Regex.Matches(source, @"NOT EXISTS \(\s*SELECT 1 FROM Mcp\.CollectionsCaseInvoice"));
        Assert.Matches(@"FROM OpenAr a\s", source);
    }

    /// <summary>R8b (second review 21 Dec): a client's CAD and USD invoices are never added into one figure. Text only: the
    /// query was run live by hand (ledger CODEX-FINANCIALS-R3-J), not here.</summary>
    [Fact]
    public void R8b_TheAgingAlertsClientTotals_ArePerCurrency()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.Mcp", "Alerts", "Rules", "Cash", "ArAgingRule.cs"));
        var totals = Regex.Matches(source, @"PARTITION BY (?<by>[^)]*\))");
        Assert.Equal(3, totals.Count);
        Assert.All(totals, m => Assert.Contains("Currency", m.Groups["by"].Value, StringComparison.Ordinal));
        Assert.DoesNotMatch(@"GROUP BY a\.ClientID\s", source);
    }

    /// <summary>R8a: an invoice the ledger does not hold says so; it read "original face value 0" with no currency.</summary>
    [Fact]
    public void R8a_AnInvoiceNotInTheLedger_SaysSo_InsteadOfZero()
    {
        var rule = new Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule(
            Microsoft.Extensions.Options.Options.Create(new Kor.Operations.Mcp.Options.McpOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule>.Instance);
        var unknown = rule.Build("0001", "31000", "Job", "CL1", "Client", "Pat", "", null, 50_000m, new DateTime(2026, 1, 1), 354, 1, 50_000m, 50_000m);
        Assert.Contains("original face value not in the ledger", unknown.Body, StringComparison.Ordinal);
        Assert.Contains("currency not in the ledger", unknown.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("face value 0", unknown.Body, StringComparison.Ordinal);
        var known = rule.Build("0002", "31000", "Job", "CL1", "Client", "Pat", "USD", 60_000m, 50_000m, new DateTime(2026, 1, 1), 354, 2, 80_000m, 50_000m);
        Assert.Contains("Outstanding balance: USD 50,000 (original face value USD 60,000)", known.Body, StringComparison.Ordinal);
        Assert.Contains("2 open USD invoices totalling USD 80,000", known.Body, StringComparison.Ordinal);
    }

    /// <summary>Row 10464: the client's other invoices are counted per currency, so for an invoice with no ledger currency the
    /// count holds only others like it. Neither sentence may speak for the whole account.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AnInvoiceWithNoCurrency_ClaimsNothingAboutTheClientsOtherInvoices(int counted)
    {
        var rule = new Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule(
            Microsoft.Extensions.Options.Options.Create(new Kor.Operations.Mcp.Options.McpOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule>.Instance);
        var body = rule.Build("0001", "31000", "Job", "CL1", "Client", "Pat", "", null, 50_000m, new DateTime(2026, 1, 1), 354, counted, 150_000m, 100_000m).Body;
        Assert.Contains("open invoices in a known currency are not counted here", body, StringComparison.Ordinal);
        foreach (var claim in new[] { "only currently-open", "whole relationship", "Mostly current" })
            Assert.DoesNotContain(claim, body, StringComparison.Ordinal);
    }

    [Fact]
    public void R2a_AnInvoiceOnAResolvedCase_IsNotOfferedAsFree()
        => Assert.DoesNotMatch(@"cc\.Id = cci\.CaseId AND cc\.Status <> N'Resolved'", CollectionsRepository.BuildOpenArSql("CL00439"));

    [Fact]
    public void R1_ASave_TouchesOnlyTheLinksThatChanged()
    {
        InvoiceRef a = new("31000", "INV-1"), b = new("31000", "INV-2"), c = new("31000", "INV-3");
        var (remove, add) = CollectionsRepository.LinkChanges(new[] { a, b }, new[] { b, c, c });
        Assert.Equal(a, Assert.Single(remove));
        Assert.Equal(c, Assert.Single(add));
        var same = CollectionsRepository.LinkChanges(new[] { a, b }, new[] { a, b });
        Assert.True(same.Remove.Count == 0 && same.Add.Count == 0);
    }

    [Fact]
    public async Task R2_AClientIdTheReadCannotUse_IsAnError_NotAnEmptyList()
    {
        var repo = new CollectionsRepository(Microsoft.Extensions.Options.Options.Create(new Kor.Operations.Mcp.Options.McpOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CollectionsRepository>.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => repo.GetOpenArByClientAsync("CL 1'", CancellationToken.None));
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Kor.Operations.Mcp", "Kor.Operations.Mcp.csproj"))) return d.FullName;
        throw new DirectoryNotFoundException("Kor.Operations.Mcp not found above the test folder.");
    }
}

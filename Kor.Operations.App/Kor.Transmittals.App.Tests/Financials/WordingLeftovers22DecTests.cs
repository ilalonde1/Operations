#nullable enable
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Two wording leftovers of the live comparison (rows 10572 / 10574, 22 Dec 2026), each a text that said less than its figure:
///  - the /ask prompt called Avg Months to First Bill "months from project open to first invoice", while the figure skips an
///    invoice dated before the job's opening month (the PM and DM tooltips were corrected in 3227188d; this is the same words);
///  - the Clients screen did not say which party it counts a job under (the party last invoiced), while the PM and DM
///    analytics say they go by Deltek's project record.
/// COMPARES: the source text of Kor.Operations.Mcp/Ai/AskService.cs and of the Clients grid's client column in
/// Kor.Operations.App/Financials/FinancialsWindow.xaml. DOES NOT COMPARE: the figures; what WPF shows; the prompt as sent.
/// A same-class fault it would NOT catch: another text elsewhere that describes either figure in the old words.
/// </summary>
public sealed class WordingLeftovers22DecTests
{
    private static string Source(params string[] parts)
    {
        // KOR_FX_CHECK_ROOT points the check at another checkout: how it was seen failing on the tree before the words changed.
        var given = Environment.GetEnvironmentVariable("KOR_FX_CHECK_ROOT");
        var repo = new DirectoryInfo(string.IsNullOrWhiteSpace(given) ? AppContext.BaseDirectory : given);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        return File.ReadAllText(Path.Combine(new[] { repo!.FullName }.Concat(parts).ToArray()));
    }

    [Fact]
    public void TheAskPrompt_SaysTheFirstInvoiceInOrAfterTheOpeningMonth()
    {
        var prompt = Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("months from project open to first invoice", prompt, StringComparison.Ordinal);
        Assert.Contains("the month of its first invoice in or after that month", prompt, StringComparison.Ordinal);
        Assert.Contains("an invoice dated before the opening month is not counted", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsScreen_SaysItsClientIsThePartyLastInvoiced()
    {
        var line = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml").Split('\n')
            .Single(l => l.Contains("Client display name from Deltek Clendor table.", StringComparison.Ordinal));
        Assert.Contains("counted under the party last invoiced for it, not the client on Deltek's project record", line, StringComparison.Ordinal);
    }
}

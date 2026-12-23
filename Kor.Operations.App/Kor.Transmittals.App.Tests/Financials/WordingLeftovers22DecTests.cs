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

    /// <summary>Row 10571, item 6: get_firm_utilization_by_year and the /ask text said "Approved time only" of hours that leave out
    /// only rejected lines. COMPARES the words with the query's own filter (source text). DOES NOT COMPARE any hours.</summary>
    [Fact]
    public void NoMcpText_CallsTheHoursApprovedTimeOnly_WhenOnlyRejectedLinesAreLeftOut()
    {
        // What the code computes: every line but a rejected one.
        Assert.Contains("AND COALESCE(LineItemApprovalStatus,'') <> 'R'", Source("Kor.Operations.Business", "Analytics", "FirmAnalyticsService.cs"), StringComparison.Ordinal);
        foreach (var file in new[] { new[] { "Kor.Operations.Mcp", "Tools", "FirmUtilizationByYearTool.cs" }, new[] { "Kor.Operations.Mcp", "Tools", "UtilizationTool.cs" }, new[] { "Kor.Operations.Mcp", "Ai", "AskService.cs" } })
            Assert.DoesNotContain("approved time only", Source(file), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("time not yet approved is included", Source("Kor.Operations.Mcp", "Tools", "FirmUtilizationByYearTool.cs"), StringComparison.Ordinal);
        Assert.Contains("time not yet approved is included", Source("Kor.Operations.Mcp", "Ai", "AskService.cs"), StringComparison.Ordinal);
    }

    /// <summary>Row 10571, item 8: the AR alerts called an invoice "overdue" though its age is days since the invoice date (no open
    /// invoice has a due date), and get_at_risk_projects called its counts the Overview's whatever budget the Overview is on.
    /// COMPARES source text, comments left out. DOES NOT COMPARE an alert as sent, or the counts.</summary>
    [Fact]
    public void TheArAlerts_DoNotSayOverdue_AndTheAtRiskTool_SaysWhichBudgetItsCountsRestOn()
    {
        static bool Comment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);
        var rule = Source("Kor.Operations.Mcp", "Alerts", "Rules", "Cash", "ArAgingRule.cs").Split('\n');
        Assert.Contains(rule, l => l.Contains("DueDate is intentionally ignored", StringComparison.Ordinal));   // what the rule computes
        Assert.DoesNotContain(rule, l => !Comment(l) && l.Contains("overdue", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rule, l => l.Contains("says nothing about invoices over 90 days old", StringComparison.Ordinal));
        // The weekly brief's prompt may only name the word to forbid it.
        var brief = Source("Kor.Operations.Mcp", "Brief", "BriefPrompts.cs").Split('\n').Where(l => l.Contains("overdue", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.All(brief, l => Assert.Contains("never say overdue", l, StringComparison.Ordinal));

        var tool = Source("Kor.Operations.Mcp", "Tools", "AtRiskProjectsTool.cs");
        Assert.Contains("budgetBasis = BudgetBasis,", tool, StringComparison.Ordinal);
        Assert.Contains("while the Overview is on its default budget (Target Rate)", tool, StringComparison.Ordinal);
        Assert.DoesNotContain("are the Overview's two counts on All active. ", tool, StringComparison.Ordinal);
        Assert.DoesNotContain("watchlist questions", tool, StringComparison.Ordinal);
        // The /ask text that sends a question to the tool says the same of it (review 6658).
        var ask = Source("Kor.Operations.Mcp", "Ai", "AskService.cs").Split('\n').Single(l => l.StartsWith("- At-Risk Projects: USE THE `get_at_risk_projects` TOOL", StringComparison.Ordinal));
        Assert.Contains("for at-risk / critical / hot list questions", ask, StringComparison.Ordinal);
        Assert.Contains("on the Overview's default hours budget (the fee formula, Target Rate; the answer's budgetBasis says so", ask, StringComparison.Ordinal);
        // The job list the app hands the assistant names the list as its scope line does.
        var context = Source("Kor.Operations.App", "Financials", "FinancialsViewModel.cs");
        Assert.Contains("sb.Append(\" [HOT LIST]\");", context, StringComparison.Ordinal);
        Assert.DoesNotContain("[HOTLIST]", context, StringComparison.Ordinal);
        // What the code computes: this server gives the project service no similar-jobs estimator, so its budgets are the formula.
        var program = string.Join(" ", Source("Kor.Operations.Mcp", "Program.cs").Split('\n').Select(l => l.Trim()));
        Assert.Contains("new Kor.Operations.PMTools.ProjectAnalyticsService( sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(), sp.GetRequiredService<Kor.Operations.App.Options.FinancialsOptions>()));", program, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClientsScreen_SaysItsClientIsThePartyLastInvoiced()
    {
        var line = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml").Split('\n')
            .Single(l => l.Contains("The client's name as Deltek's client list holds it.", StringComparison.Ordinal));
        Assert.Contains("counted under the party last invoiced for it, not the client on Deltek's project record", line, StringComparison.Ordinal);
    }
}

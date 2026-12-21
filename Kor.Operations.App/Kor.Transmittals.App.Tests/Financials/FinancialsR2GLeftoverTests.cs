#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464, worker fin-r2g (ledger docs/codex/CODEX-FINANCIALS-R2-G.md). Item 3: the Clients grid's "% Billed" is a
/// client-level figure (the client's projects summed, then divided), and its header takes that figure's dictionary
/// entry, not its own literal text. Compares: the column's header tooltip (attribute or HeaderStyle setter) against
/// the dictionary, and the entry's formula against what RollUpClients computes for a two-project client. Does NOT
/// compare: any other grid's HeaderStyle setters (OneDefinitionPerMetricTests reads only the ToolTip attribute), the
/// WPF rendering. Same-class fault it would miss: another grid whose "% Billed" header sets a literal tooltip in a
/// HeaderStyle setter.
/// </summary>
public sealed class FinancialsR2GLeftoverTests
{
    private static string Root => Kor.Operations.App.Tests.XamlStaticResourceOrderTests.GetRepoRoot();

    [Fact]
    public void TheClientGridPercentBilled_TakesTheClientEntry()
    {
        var doc = XDocument.Load(Path.Combine(Root, "Kor.Operations.App", "Financials", "FinancialsWindow.xaml"));
        var clientGrid = doc.Descendants().Single(e => e.Name.LocalName == "DataGrid"
            && e.Descendants().Any(c => (string?)c.Attribute("Header") == "Lifetime Fee"));
        var column = clientGrid.Descendants().Single(c => c.Name.LocalName == "DataGridTextColumn" && (string?)c.Attribute("Header") == "% Billed");
        var tip = column.Attributes().FirstOrDefault(a => a.Name.LocalName.EndsWith("ToolTip", StringComparison.Ordinal))?.Value
                  ?? column.Descendants().Where(s => s.Name.LocalName == "Setter" && (string?)s.Attribute("Property") == "ToolTip")
                           .Select(s => (string?)s.Attribute("Value")).FirstOrDefault();
        Assert.True(tip == "{fin:FinancialMetricTooltip Key=Client_PercentBilled}",
            $"the Clients grid's % Billed header says its own text, not the dictionary's: '{tip}'");
        Assert.True(FinancialMetricDefinitions.TryGet("Client_PercentBilled", out var def), "no Client_PercentBilled entry");
        Assert.Contains("SUM(", def.Formula, StringComparison.Ordinal);
    }

    /// <summary>Lead's item 8: every "% Billed" grid column in FinancialsWindow says what it is from the dictionary (the
    /// Clients tab's per-project grid, ~2169, had no tooltip at all).</summary>
    [Fact]
    public void EveryPercentBilledColumn_InTheOverview_TakesADictionaryTooltip()
    {
        var doc = XDocument.Load(Path.Combine(Root, "Kor.Operations.App", "Financials", "FinancialsWindow.xaml"), LoadOptions.SetLineInfo);
        var columns =doc.Descendants().Where(c => c.Name.LocalName == "DataGridTextColumn" && (string?)c.Attribute("Header") == "% Billed").ToList();
        var missing = columns.Where(c =>
        {
            var tip = c.Attributes().FirstOrDefault(a => a.Name.LocalName.EndsWith("ToolTip", StringComparison.Ordinal))?.Value
                      ?? c.Descendants().Where(s => s.Name.LocalName == "Setter" && (string?)s.Attribute("Property") == "ToolTip")
                              .Select(s => (string?)s.Attribute("Value")).FirstOrDefault();
            return tip is null || !tip.Contains("FinancialMetricTooltip", StringComparison.Ordinal);
        }).Select(c => "line " + ((System.Xml.IXmlLineInfo)c).LineNumber).ToList();
        Assert.True(columns.Count >= 4, $"only {columns.Count} % Billed columns found");
        Assert.True(missing.Count == 0, $"{missing.Count} of {columns.Count} % Billed columns take no dictionary tooltip: " + string.Join(", ", missing));
    }

    [Fact]
    public void TheClientPercentBilled_IsTheClientsSums_NotAnAverageOfItsProjects()
    {
        // 100 fee, 50 billed (50%) and 300 fee, 30 unposted (10%): the client is 80 / 400 = 20%, not the 30% average.
        var rows = FinancialsService.RollUpClients(
            new[]
            {
                (new ClientProjectRow { Wbs1 = "1", Name = "A", Status = "A", IsActive = true, Fee = 100, FeeBilled = 50 }, "C", "Client", 1.0),
                (new ClientProjectRow { Wbs1 = "2", Name = "B", Status = "A", IsActive = true, Fee = 300, UnpostedFeeBilled = 30 }, "C", "Client", 1.0),
            },
            Array.Empty<ArInvoiceOutstandingRow>(),
            new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, (double Total, double Aged90Plus)>>(),
            new DateTime(2026, 12, 21));
        Assert.Equal(0.20, rows.Single().PercentBilledWithUnposted, 6);
    }

    /// <summary>Item 4: PM Tools' "% Fee Billed" (WorkloadMeetingWindow, PmProjectRow.PercentBilledWithUnposted =
    /// (billed + unposted) / TotalFee) is PercentBilled: one entry, the PM Tools key an alias (OneDefinitionPerMetricTests
    /// .AFoldedKey_IsNotASecondEntry_AndReadsItsMetricsOneText then holds it to the one text).</summary>
    [Fact]
    public void PmToolsPercentBilled_IsFoldedIntoPercentBilled()
    {
        Assert.True(FinancialMetricDefinitions.Aliases.TryGetValue("PmTools_PercentBilled", out var canonical) && canonical == "PercentBilled",
            "PmTools_PercentBilled is its own entry ('% Fee Billed'), a second text for PercentBilled");
        Assert.Equal(FinancialMetricDefinitions.TryGetTooltipText("PercentBilled"), FinancialMetricDefinitions.TryGetTooltipText("PmTools_PercentBilled"));
    }

    /// <summary>Item 5: the project detail's "remaining hours" risk driver fires at the fraction the Watch badge and the
    /// utilization 'At risk' rule use (AnalyticsThresholds.WatchRemainingFraction), not its own 10%. 173 of 200 hours
    /// spent leaves 13.5%: below the badge's 15%, above the old 10%.</summary>
    [Fact]
    public void TheRemainingHoursDriver_FiresAtTheBadgesFraction()
    {
        var p = new FinancialsProjectRow { Wbs1 = "R5", Fee = 100, FeeBilled = 80, EngBudget = 100, EngHrs = 88, DraftBudget = 100, DraftHrs = 85 };
        var drivers = new ProjectFinancialDetailWindow.ProjectFinancialDetailVm(p).RiskDrivers;
        var expected = $"below {AnalyticsThresholds.WatchRemainingFraction * 100:0}% of budget";
        Assert.True(drivers.Any(d => d.Contains("Remaining hours are " + expected, StringComparison.Ordinal)),
            $"no 'Remaining hours are {expected}' driver at 13.5% remaining; drivers: " + string.Join(" | ", drivers));
    }
}

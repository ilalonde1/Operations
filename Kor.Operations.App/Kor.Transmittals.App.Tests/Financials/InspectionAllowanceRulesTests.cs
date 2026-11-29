#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.PMTools;
using Kor.Operations.PMTools.Inspections;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 2454: "Inspections Included" and "Inspections Left" on the Financials project detail page, per WBS1, by the
/// ONE allowance rule (Kor.Operations.Business InspectionAllowanceRules) that the Inspections page also uses per job.
///
/// Covers: one WBS1's value classified Unlimited (99999 and above) / a number / Not set (0, empty, no row); Left =
/// Included - Total Inspections, blank for Unlimited / Not set / unread, negative when over; the texts the page
/// shows; the Inspections page's per-job grouping giving the same answer as the rule over the job's values; the
/// allowance SELECT existing once (InspectionDaysSql) and both loaders using it, scanning only the top-level Kor.*
/// project folders by whole path segment; FinancialsService.AllowanceFor mapping a failed read to n/a and a missing
/// row to Not set; the two tooltips resolving and bound.
/// Does NOT cover: the SQL against Deltek (ProjectFinancialDetailWindowRenderTests' live run does), the grid rows
/// (no column shows the allowance), a second reader placed inside this test project or a MetricDefinitions folder
/// (both are skipped). A same-class fault it would miss: a third reader that classifies the raw value itself
/// without naming the column (e.g. through a view).
/// </summary>
public sealed class InspectionAllowanceRulesTests
{
    [Theory]
    [InlineData(99999.0, AllowanceKind.Unlimited, 0.0)]
    [InlineData(120000.0, AllowanceKind.Unlimited, 0.0)]
    [InlineData(288.0, AllowanceKind.Number, 288.0)]
    [InlineData(12.5, AllowanceKind.Number, 12.5)]
    [InlineData(0.0, AllowanceKind.NotSet, 0.0)]
    [InlineData(-3.0, AllowanceKind.NotSet, 0.0)]
    public void One_wbs1_value_is_classified_unlimited_a_number_or_not_set(double value, AllowanceKind kind, double included)
    {
        var a = InspectionAllowanceRules.Classify(new decimal?[] { (decimal)value });
        Assert.Equal(kind, a.Kind);
        Assert.Equal((decimal)included, a.Included);
    }

    [Fact]
    public void An_empty_value_or_no_row_is_not_set()
    {
        Assert.Equal(AllowanceKind.NotSet, InspectionAllowanceRules.Classify(new decimal?[] { null }).Kind);
        Assert.Equal(AllowanceKind.NotSet, InspectionAllowanceRules.Classify(Array.Empty<decimal?>()).Kind);
    }

    [Theory]
    [InlineData(288, 317, "-29")]
    [InlineData(40, 12, "28")]
    [InlineData(40, 40, "0")]
    public void Left_is_included_minus_inspections_done(int included, int done, string text)
    {
        var a = InspectionAllowanceRules.Classify(new decimal?[] { included });
        Assert.Equal(included - done, InspectionAllowanceRules.Left(a, done));
        Assert.Equal(text, InspectionAllowanceRules.LeftText(InspectionAllowanceRules.Left(a, done)));
    }

    [Fact]
    public void Left_is_blank_and_included_says_so_when_unlimited_not_set_or_unread()
    {
        var unlimited = InspectionAllowanceRules.Classify(new decimal?[] { 99999m });
        var notSet = InspectionAllowanceRules.Classify(new decimal?[] { 0m });
        Assert.Equal("Unlimited", InspectionAllowanceRules.IncludedText(unlimited));
        Assert.Equal("Not set", InspectionAllowanceRules.IncludedText(notSet));
        Assert.Equal("n/a", InspectionAllowanceRules.IncludedText(null));
        Assert.Equal("1,200", InspectionAllowanceRules.IncludedText(InspectionAllowanceRules.Classify(new decimal?[] { 1200m })));
        Assert.Equal(string.Empty, InspectionAllowanceRules.LeftText(InspectionAllowanceRules.Left(unlimited, 400)));
        Assert.Equal(string.Empty, InspectionAllowanceRules.LeftText(InspectionAllowanceRules.Left(notSet, 30)));
        Assert.Equal(string.Empty, InspectionAllowanceRules.LeftText(null));
    }

    [Fact]
    public void The_inspections_page_groups_per_job_and_classifies_by_the_same_rule()
    {
        var rows = new[]
        {
            new AllowanceRow("30816-01", 99999m, "N"), new AllowanceRow("30816-02", 12m, "N"),
            new AllowanceRow("31007-01", 200m, "Y"), new AllowanceRow("31007-02", 40m, "N"), new AllowanceRow("31007-03", null, null),
            new AllowanceRow("31178-01", 0m, "N"),
            new AllowanceRow("30996-01", 288m, "N"),
        };
        var page = InspectionCountRules.Allowances(rows);
        foreach (var g in rows.GroupBy(r => InspectionCountRules.ProjectKey(r.Wbs1)))
            Assert.Equal(InspectionAllowanceRules.Classify(g.Select(r => r.IncludedInFee), g.Any(r => InspectionAllowanceRules.IsVisitLimit(r.HasVisitLimit))), page[g.Key]);
        Assert.Equal(4, page.Count);
        // Per WBS1 (the Financials page) one sub-number is classified alone: 30816-02 is 12, not the job's Unlimited.
        Assert.Equal(new InspectionAllowance(AllowanceKind.Number, 12m, false), InspectionAllowanceRules.Classify(new decimal?[] { 12m }));
    }

    [Fact]
    public void A_failed_allowance_read_maps_to_na_and_a_missing_row_to_not_set()
    {
        // The row mapping FinancialsService uses (AllowanceFor): the read failed => null => the page shows "n/a".
        var failed = Kor.Operations.Financials.FinancialsService.AllowanceFor(null, "30996-01");
        Assert.Null(failed);
        Assert.Equal("n/a", InspectionAllowanceRules.IncludedText(failed));
        Assert.Equal(string.Empty, InspectionAllowanceRules.LeftText(failed is { } f ? InspectionAllowanceRules.Left(f, 10) : null));

        // Read, but this WBS1 has no project-level row => Not set, never n/a.
        var read = new Dictionary<string, InspectionAllowance>(StringComparer.OrdinalIgnoreCase)
        {
            ["30996-01"] = InspectionAllowanceRules.Classify(new decimal?[] { 288m }),
        };
        Assert.Equal("Not set", InspectionAllowanceRules.IncludedText(Kor.Operations.Financials.FinancialsService.AllowanceFor(read, "31184-01")));
        Assert.Equal("288", InspectionAllowanceRules.IncludedText(Kor.Operations.Financials.FinancialsService.AllowanceFor(read, "30996-01")));
    }

    [Fact]
    public void The_allowance_column_is_read_in_one_place_and_the_rule_is_written_once()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        // Only the repo's own projects (top-level Kor.* folders): never .claude\worktrees (other copies of these
        // files), docs or other dot-folders. Inside them, skipped by whole path segment: build output, this test
        // project (it names the column in its assertions) and the metric definitions (Formula text for people).
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "obj", "bin", "Kor.Transmittals.App.Tests", "MetricDefinitions" };
        var readers = Directory.EnumerateDirectories(root, "Kor.*", SearchOption.TopDirectoryOnly)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(skip.Contains))
            .Where(f => File.ReadAllText(f).Contains("CustInspectionsIncludedinFee", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileName(f))
            .ToList();
        Assert.Equal(new[] { "InspectionDaysSql.cs" }, readers);

        string App(params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "Kor.Operations.App" }.Concat(parts).ToArray()));
        Assert.Contains("InspectionDaysSql.AllowancePerWbs1", App("PMTools", "Inspections", "InspectionsDataService.cs"));
        Assert.Contains("InspectionDaysSql.AllowancePerWbs1", App("Financials", "FinancialsService.cs"));
        var pageRules = App("PMTools", "Inspections", "InspectionCountRules.cs");
        Assert.Contains("InspectionAllowanceRules.Classify", pageRules);
        Assert.DoesNotContain("99999m", pageRules);
        Assert.DoesNotContain("AllowanceKind.Unlimited", pageRules);
    }

    [Fact]
    public void The_two_tooltips_are_definitions_bound_on_the_detail_page()
    {
        var xaml = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml"));
        foreach (var key in new[] { "Hist_InspectionsIncluded", "Hist_InspectionsLeft" })
        {
            Assert.Contains("{fin:FinancialMetricTooltip Key=" + key + "}", xaml);
            Assert.False(string.IsNullOrWhiteSpace(Kor.Operations.Financials.FinancialMetricDefinitions.TryGetTooltipText(key)));
        }
    }
}

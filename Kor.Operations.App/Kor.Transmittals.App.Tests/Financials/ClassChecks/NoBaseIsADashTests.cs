#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Class check K6 (third Codex review, 23 Dec 2026, office rule 11): A SHARE OR A RATE OF NOTHING IS A DASH, NEVER 0% OR $0, and a true
/// zero over a real base is 0. It covers ANALYTICS ONLY (package 6), three ways: every share, rate or estimate that
/// HistoricalAnalyticsWindow.xaml binds goes through the dash converter with what it is divided by, or is nullable with a dash for
/// null; every side panel built from an empty row shows a dash for each such label (the /ask text of a job is 3-14's row test); and the two
/// manager tools' and the employee tool's payloads.
/// COMPARES: the binding's form (by name or by a P0 / P1 format), the panel's text, the payload's null.
/// DOES NOT COMPARE: a binding with no StringFormat in single quotes (the manager grids' text properties, checked by 3-22's row test and by
/// OneDefinitionPerMetricTests against the panel), whether the base named in the XAML is the right one (the row tests of 3-14 and 3-22 do that for some), the other
/// Financials windows, the three PM workbooks, get_project_detail and get_project_yoy_trend, or how WPF draws a cell.
/// A same-class fault it would NOT catch: a ratio worked out in a style, a trigger or code, or bound under a name not matched here.
/// IN OTHER PACKAGES of the same review, 15 rows, closed there with their own tests and not checked here: package 1: D57c, 1-10c, 1-14b, 1-32a, 1-32b, 1-32c;
/// package 2: 3-34; package 3: D14, 2-8, 2-9, 2-16; package 5: 3-13b, 3-26, 3-30a, 3-30c.
/// </summary>
public sealed class NoBaseIsADashTests
{
    private static readonly Regex Ratio = new(@"(Pct|Percent|PerHr|PerHour|Ratio|Share)|^(Est(Eng|Draft)Budget|(Eng|Draft)BudgetDelta)$", RegexOptions.CultureInvariant);

    /// <summary>Bindings of such a name that need no base of their own: property => why.</summary>
    private static readonly IReadOnlyDictionary<string, string> Allowed = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["BudgetAccuracyPct"] = "in the two tables a trigger shows a dash when no closed job was measured (ClosedProjectCount 0); on the card it is nullable",
        ["FeePerHrSample"] = "a count of jobs",
    };

    private static readonly Type[] RowTypes =
    {
        typeof(HistoricalAnalyticsViewModel), typeof(HistoricalProjectRow), typeof(PmPerformanceSummaryRow), typeof(EmployeeSummaryRow),
        typeof(FeeBandSummaryRow), typeof(ConstructionTypeSummaryRow), typeof(YearTrendRow),
    };

    private static string Window()
        => File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));

    /// <summary>The single bindings of <paramref name="xaml"/> that write a ratio as text with nothing to show there is no base.</summary>
    internal static List<string> Bare(string xaml, out int seen)
    {
        var bare = new List<string>();
        seen = 0;
        foreach (Match m in Regex.Matches(xaml, @"\{Binding (?:DataContext\.)?(?<name>\w+)(?<rest>[^""]*?StringFormat='(?<format>[^']*)'[^""]*)\}"""))
        {
            var (name, format) = (m.Groups["name"].Value, m.Groups["format"].Value);
            if (!Ratio.IsMatch(name) && !Regex.IsMatch(format, @":P\d")) continue;
            seen++;
            if (Allowed.ContainsKey(name)) continue;
            if (format.Contains(";—", StringComparison.Ordinal)) continue;                       // a zero is written as a dash
            var nullable = RowTypes.Select(t => t.GetProperty(name)).Where(p => p is not null).ToList();
            if (m.Value.Contains("TargetNullValue=", StringComparison.Ordinal) && nullable.Count > 0
                && nullable.All(p => Nullable.GetUnderlyingType(p!.PropertyType) is not null)) continue;
            bare.Add($"{name} as {format}");
        }
        return bare;
    }

    [Fact]
    public void EveryRatioTheAnalyticsWindowBinds_CanShowADash()
    {
        var bare = Bare(Window(), out var seen);
        var through = Regex.Matches(Window(), @"Converter=""\{StaticResource FigureOrDash\}""[^>]*>(?:<Binding Path=""\w+""/>){2,3}</MultiBinding>").Count;
        Assert.True(seen + through >= 30, $"{seen} single and {through} converted bindings read: the window's form has changed, and this check no longer reads it");
        Assert.True(bare.Count == 0, $"{bare.Count} of {seen} single bindings write a share or a rate of nothing as 0:\n  " + string.Join("\n  ", bare));
    }

    [Theory]
    [InlineData("\"{Binding SubPctOfFee, StringFormat='\\{0:P0\\}'}\"", 1)]
    [InlineData("\"{Binding FirmBillablePct, StringFormat='\\{0:P0\\}', TargetNullValue='—'}\"", 0)]
    [InlineData("\"{Binding SubPctOfFee, StringFormat='\\{0:P0\\}', TargetNullValue='—'}\"", 1)]   // never null, so the dash never shows
    [InlineData("\"{Binding TotalFee, StringFormat='\\{0:$#,##0\\}'}\"", 0)]
    public void TheCheck_TellsABareRatioFromOneThatCanBeADash(string xaml, int bare)
        => Assert.Equal(bare, Bare(xaml, out _).Count);

    private static readonly Regex RatioLabel = new(@"%|Per Hour|Fee/Hr|Rate$|vs Peers|Billable %|Average Project Fee", RegexOptions.CultureInvariant);

    [Fact]
    public async Task EverySidePanel_OfAnEmptyRow_ShowsADashForEachRatio()
    {
        var bad = new List<string>();
        var read = 0;
        void Look(string panel, HistoricalAnalyticsViewModel vm)
        {
            foreach (var m in vm.DetailMetrics.Where(m => !m.IsHeader && !m.IsExplanation && RatioLabel.IsMatch(m.Label)))
            {
                read++;
                if (!m.Value.StartsWith("—", StringComparison.Ordinal)) bad.Add($"{panel} / {m.Label}: {m.Value}");
            }
        }
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetPmSummaryDetail(new PmPerformanceSummaryRow { Pm = "A" }, "Project Manager"); Look("manager", vm);
        vm.SetFeeBandDetail(new FeeBandSummaryRow { Band = "x" }); Look("fee band", vm);
        vm.SetConstructionTypeDetail(new ConstructionTypeSummaryRow { ConstructionType = "x" }); Look("type", vm);
        vm.SetYearTrendDetail(new YearTrendRow { Year = 2025 }); Look("year", vm);
        await vm.SetEmployeeSummaryDetail(new EmployeeSummaryRow { EmployeeName = "A", HasGrade = false }); Look("person", vm);
        Assert.True(read >= 20, $"only {read} ratios read");
        Assert.True(bad.Count == 0, $"{bad.Count} of {read} ratios of an empty row are not a dash:\n  " + string.Join("\n  ", bad));
    }

    [Fact]
    public void TheManagerAndEmployeeTools_SendNull_ForARatioOfNothing()
    {
        var job = new HistoricalProjectRow { Wbs1 = "1", Pm = "A", DraftingManager = "A" };
        var bad = new List<string>();
        void Look(string tool, string answer, params string[] fields)
        {
            var row = JsonDocument.Parse(answer).RootElement.GetProperty("rows")[0];
            bad.AddRange(fields.Where(f => row.GetProperty(f).ValueKind != JsonValueKind.Null).Select(f => $"{tool}.{f} = {row.GetProperty(f)}"));
        }
        var manager = new[] { "billedPerHr", "avgFeePerHr", "pctBilledWithin6Months", "repeatRate", "avgMonthsToFirstBill" };
        Look("get_pm_performance", PmPerformanceTool.Answer(new[] { job }, 1, 1), manager);
        Look("get_dm_performance", DmPerformanceTool.Answer(new[] { job }, 1, 1), manager);
        Look("get_employee_performance", EmployeePerformanceTool.Answer(new[] { new EmployeeSummaryRow { EmployeeId = "1", HasGrade = false } }, "", null, 1, 0, 0, 1),
            "feePerHr", "careerFeePerHr", "billablePct", "productivityScore", "scoreLow", "scoreHigh", "valueIndex");
        Assert.True(bad.Count == 0, "sent as a number with nothing behind it:\n  " + string.Join("\n  ", bad));
    }
}

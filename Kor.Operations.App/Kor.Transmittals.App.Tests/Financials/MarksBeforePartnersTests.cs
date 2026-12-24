#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClosedXML.Excel;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Ai;
using Kor.Operations.PMTools;
using Kor.Operations.Services;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10707, step 6 (22 Dec 2026): the last wording and layout faults of Financials before the partners see it.
/// COMPARES: that the Ask AI text of a selected job and client says the overhead rate is an assumption; the Analytics Cost
/// heading's tooltip; the Ask AI prompt's lines; the Workload Meeting's ratio tooltips, and every on-screen text of the
/// Financials and PMTools folders (XAML attributes and C# strings) for the words that say a job makes or loses money and for a
/// staff member named in a note; the P&amp;L workbook's frozen rows and the notes under its table
/// (a real workbook, read back); how often the Net Income drill-in says each assumption, and that the Ask AI text of the
/// Executive screen still says them.
/// DOES NOT COMPARE: any figure (these are words and rows); what the assistant answers; how Excel or WPF draws any of it.
/// A same-class fault it would NOT catch: a job's profit shown on a screen, a workbook or a tooltip this file does not name,
/// a claim of profit in words not listed in <see cref="ClaimsMoney"/>, or a name not listed in <see cref="StaffNamed"/>.
/// </summary>
public sealed class MarksBeforePartnersTests
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static string App => Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App");

    // ── Items 1 and 2: Ask AI, the job and the client selected ───────────────────────────────────────────────────
    private static string LocalContext(FinancialsProjectRow? job, ClientRollupRow? client)
    {
        var vm = (FinancialsViewModel)RuntimeHelpers.GetUninitializedObject(typeof(FinancialsViewModel));
        vm.SelectedProject = job;
        typeof(FinancialsViewModel).GetField("_selectedClient", Any)!.SetValue(vm, client);   // the setter also reads the client's US dollars from Deltek
        return ((IAiContextProvider)vm).BuildLocalContext();
    }

    [Fact]
    public void Item1_TheSelectedJobsProfitAndMargin_GoToAskAi_WithTheOverheadRatesMark()
    {
        var told = LocalContext(new FinancialsProjectRow { Wbs1 = "17202", Name = "Test Tower" }, null);
        Assert.Contains("Margin:", told, StringComparison.Ordinal);
        Assert.Contains("Profit:", told, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.AssumeOverheadRateShort, told, StringComparison.Ordinal);
    }

    [Fact]
    public void Item2_TheSelectedClientsProfit_GoesToAskAi_WithTheOverheadRatesMark()
    {
        var told = LocalContext(null, new ClientRollupRow());
        Assert.Contains("Selected client", told, StringComparison.Ordinal);
        Assert.Contains("Profit:", told, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.AssumeOverheadRateShort, told, StringComparison.Ordinal);
    }

    // ── Item 3: the Analytics Cost heading ───────────────────────────────────────────────────────────────────────
    /// <summary>The tooltip setter of the column headed this, as the XAML writes it.</summary>
    private static string HeadingTip(string file, string heading)
    {
        var column = XDocument.Load(Path.Combine(App, "PMTools", file)).Descendants()
            .Single(e => e.Name.LocalName.EndsWith("Column", StringComparison.Ordinal) && (string?)e.Attribute("Header") == heading);
        return (string)column.Elements().Single(e => e.Name.LocalName.EndsWith(".HeaderStyle", StringComparison.Ordinal))
            .Descendants().First(e => e.Name.LocalName == "Setter" && (string?)e.Attribute("Property") == "ToolTip").Attribute("Value")!;
    }

    [Fact]
    public void Item3_TheAnalyticsCostHeading_SaysTheOverheadRateIsAnAssumption()
    {
        Assert.Equal("{x:Static local:HistoricalAnalyticsViewModel.CostColumnTip}", HeadingTip("HistoricalAnalyticsWindow.xaml", "Cost"));
        var tip = (string)typeof(HistoricalAnalyticsViewModel).GetField("CostColumnTip", Any)!.GetRawConstantValue()!;
        Assert.StartsWith("What the job has cost: labour at cost", tip, StringComparison.Ordinal);
        Assert.Contains("overhead at the firm's rate on that labour", tip, StringComparison.Ordinal);
        Assert.EndsWith(FinancialCaveats.AssumeOverheadRateShort, tip, StringComparison.Ordinal);
    }

    // ── Item 4: the Ask AI prompt ────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item4_TheAskAiPrompt_TellsItToSayAnAssumption_AndMarksTheOverheadRate()
    {
        var prompt = (string)typeof(AskService).GetField("SystemPrompt", Any)!.GetRawConstantValue()!;
        var lines = prompt.Split('\n').Select(l => l.Trim()).ToList();
        var rule = Assert.Single(lines, l => l.Contains("assumptionsNotConfirmed", StringComparison.Ordinal));
        Assert.Contains("say that assumption in one short sentence", rule, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.NotConfirmed, rule, StringComparison.Ordinal);
        foreach (var start in new[] { "- Delivery quality: project margin %", "- Project Detail: USE THE `get_project_detail` TOOL" })
            Assert.Contains("the overhead rate is an assumption, " + FinancialCaveats.NotConfirmed, Assert.Single(lines, l => l.StartsWith(start, StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>The three tools the brief asked about return no figure that holds the overhead rate, so they carry no mark of it:
    /// their "overhead ratio" is hours (overhead hours over all hours). If one starts to return a job's margin, profit or total cost, this fails.</summary>
    [Fact]
    public void Item4_TheManagerAndYearTools_ReturnNoFigureThatHoldsTheOverheadRate()
    {
        foreach (var tool in new[] { "PmPerformanceTool.cs", "DmPerformanceTool.cs", "ProjectYoYTrendTool.cs" })
        {
            var code = File.ReadAllText(Path.Combine(App, "..", "Kor.Operations.Mcp", "Tools", tool));
            Assert.DoesNotMatch(@"(?i)\b\w*(margin|profit|totalCost)\w* = ", code);
        }
        Assert.Contains("WeightedOverheadRatio = totalAll > 0 ? overheadHrs / totalAll : 0", File.ReadAllText(Path.Combine(App, "..", "Kor.Operations.Business", "Analytics", "YearTrendService.cs")), StringComparison.Ordinal);
    }

    // ── Item 5: a ratio is not a profit, and no note names a member of staff ─────────────────────────────────────
    private static readonly Regex ClaimsMoney = new(@"(?i)(mak(e|es|ing)|los(e|es|ing)) money|for free|\bunprofitable\b|\bprofitable\b");
    private static readonly Regex StaffNamed = new(@"\b(Jim|James|Ian|Daler|Omar|Griffin|Conor|Glotman)\b");

    /// <summary>What a XAML file can put on a screen: its attribute values and its text, comments left out.</summary>
    private static IEnumerable<(string Where, string Text)> XamlTexts() =>
        from f in new[] { "Financials", "PMTools" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(App, d), "*.xaml", SearchOption.AllDirectories))
        let x = XDocument.Load(f)
        from t in x.Descendants().Attributes().Select(a => a.Value).Concat(x.DescendantNodes().OfType<XText>().Select(n => n.Value))
        select (Path.GetFileName(f), t);

    [Fact]
    public void Item5_TheWorkloadRatios_SayWhatTheyAre_AndClaimNoProfit()
    {
        var timesheet = HeadingTip("WorkloadMeetingWindow.xaml", "Billed/Timesheet");
        Assert.Contains("unposted invoices included", timesheet, StringComparison.Ordinal);
        Assert.Contains("charge-out rate", timesheet, StringComparison.Ordinal);
        Assert.Contains("1.00 means", timesheet, StringComparison.Ordinal);
        Assert.Contains("not a profit", timesheet, StringComparison.Ordinal);
        var cost = HeadingTip("WorkloadMeetingWindow.xaml", "Billed/Cost");
        Assert.Contains("salary rate", cost, StringComparison.Ordinal);
        Assert.Contains("not a profit", cost, StringComparison.Ordinal);
    }

    [Fact]
    public void Item5_NoOnScreenText_SaysAJobMakesMoney_OrNamesAMemberOfStaff()
    {
        var code = (from f in new[] { "Financials", "PMTools" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(App, d), "*.cs", SearchOption.AllDirectories))
                   from line in File.ReadLines(f)
                   where !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                   from Match m in Regex.Matches(line, "\"(?:[^\"\\\\]|\\\\.)*\"")
                   select (Where: Path.GetFileName(f), Text: m.Value)).ToList();
        var claims = XamlTexts().Concat(code).Where(t => ClaimsMoney.IsMatch(t.Text)).ToList();
        // The one left is the partners' own question about the whole firm's Billed P&L, which holds every expense; it says nothing of a job.
        var left = Assert.Single(claims);
        Assert.Equal("Definitions.BilledPnL.cs", left.Where);
        Assert.Contains("are we making money on the work we just invoiced?", left.Text, StringComparison.Ordinal);

        // The one pair of names left is data: a partner's name in Deltek and the name he goes by (PartnerFinancialsViewModel.DisplayAliases).
        var named = XamlTexts().Concat(code.Where(t => t.Text is not ("\"James DesRoches\"" or "\"Jim DesRoches\""))).Where(t => StaffNamed.IsMatch(t.Text)).Select(t => t.Where + ": " + t.Text).ToList();
        Assert.True(named.Count == 0, $"{named.Count} on-screen texts name a member of staff:\n" + string.Join("\n", named));
    }

    // ── Item 6: the P&L workbooks' notes ─────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData("Billed", false)]
    [InlineData("GL", true)]
    public void Item6_ThePnlWorkbooksNotes_StandWholeUnderTheTable_AndTheFrozenRowsStaySmall(string basis, bool posted)
    {
        var snap = new PnlPresenterParts.ExportSnapshot
        {
            PeriodHeaders = new[] { "Oct 2026", "Nov 2026" },
            Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Indirect Expenses", LineItem = "Rent", RowKind = "Detail", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false } } },
        };
        var dir = Directory.CreateTempSubdirectory("fin-marks-").FullName;
        try
        {
            var path = Path.Combine(dir, "b.xlsx");
            PnlPresenterParts.ExportToExcel(path, snap, basis, new[] { ("From", "2026-10-01"), ("To", "2026-11-30") });
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            var table = Assert.Single(ws.Tables);
            var headings = table.HeadersRow().RowNumber();
            Assert.Equal(headings, ws.SheetView.SplitRow);   // the table's headings are the last frozen row
            var frozen = Enumerable.Range(1, headings).Sum(r => ws.Row(r).Height);
            Assert.True(frozen <= 8 * 15, $"the frozen rows are {frozen} points high, {frozen / 15:0.0} ordinary rows");
            Assert.Equal(5 * 15, frozen);   // it was 240 points on the Billed P&L and 315 on the GL P&L with the notes above the table

            var ttm = (string)typeof(PnlPresenterParts).GetField("TtmBlankNote", Any)!.GetRawConstantValue()!;
            var under = table.RangeAddress.LastAddress.RowNumber;
            var width = Enumerable.Range(1, table.ColumnCount()).Sum(c => ws.Column(c).Width);
            foreach (var words in new[] { FinancialCaveats.BadDebtNote, FinancialCaveats.PnlAssumptionsNote(posted), ttm })
            {
                var note = ws.CellsUsed().Single(c => c.GetString() == words);   // whole, in one cell, once
                Assert.True(note.Address.RowNumber > under + 1, "a note touches the table, which would take it in");
                Assert.True(note.IsMerged() && note.Style.Alignment.WrapText, "a note is not wrapped over the table's columns");
                Assert.True(ws.Row(note.Address.RowNumber).Height >= 15 * Math.Ceiling(words.Length / width), "a note's row is too low for it");
            }
            var pointer = ws.Cell(headings - 1, 1).GetString();
            Assert.Contains("under the table", pointer, StringComparison.Ordinal);
            Assert.Contains(FinancialCaveats.NotConfirmed, pointer, StringComparison.Ordinal);
        }
        finally { Directory.Delete(dir, true); }
    }

    // ── Item 7: the Net Income drill-in ──────────────────────────────────────────────────────────────────────────
    private static int Count(string text, string words) => text.Split(words).Length - 1;

    [Fact]
    public void Item7_TheNetIncomeDrillIn_SaysEachAssumptionOnce_AndAskAiStillHasThem()
    {
        var data = SyntheticDeltekData.Default() with { GlPnlDataLoaded = true, GlPnlFromPeriod = 202512, GlPnlToPeriod = 202611 };
        var kpi = T.Kpi(T.Build(deltek: data), "Net Income (T12mo)");
        Assert.StartsWith("The 12 months ", kpi.SubText, StringComparison.Ordinal);   // third review 1-26: "complete" was not checked by the code
        var drill = new MetricDetailVm(MetricKind.Kpi, kpi.Title, kpi.ValueText, kpi.SubText, kpi.StatusMessage, "").ToClipboardText();
        foreach (var a in FinancialCaveats.PostedPnlAssumptions)
            Assert.Equal(1, Count(drill, a));

        var vm = new ExecutiveSummaryViewModel((ExecutiveSummaryService)RuntimeHelpers.GetUninitializedObject(typeof(ExecutiveSummaryService)));
        vm.Kpis.Add(new KpiCardVm(kpi));
        var told = ((IAiContextProvider)vm).BuildContext();
        foreach (var a in FinancialCaveats.PostedPnlAssumptions)
            Assert.Equal(1, Count(told, a));
    }
}

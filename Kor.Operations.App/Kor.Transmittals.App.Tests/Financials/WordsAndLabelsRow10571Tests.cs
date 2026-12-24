#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.App.Tests.BusinessDevelopment;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Board row 10571 (22 Dec 2026), "words and labels": the items that were still true at 893b589d, each a label or a sentence
/// that said something other than what the code computes. No figure is changed by any of them.
/// COMPARES, by behaviour: a grade reason at 0.0 points (item 3); the label of Deltek's period 0 (5); the alert that has no
/// measure (7); the utilization workbook's hidden colour column and its wrapped basis line, and the P&amp;L workbook's line
/// over an empty TTM column (9); the grouped workbook's words when a job stands under two groups (10); the Net Service
/// Revenue caption (11); the ledger drill's headings (12); a text tooltip's wrapping (13); the second net row's drill
/// with no complete month (15); the scope's name on screen (2). By source text: the Analytics heading, the Partner
/// Financials name note, the invoices-by-month binding, and that no dictionary entry, caveat, MCP tool or /ask text
/// names a member of the accounting team (the sixteenth item).
/// DOES NOT COMPARE: any figure against Deltek; what WPF finally draws (a tooltip is not opened on a screen here: its
/// Opened event is raised by hand); the MCP tools' answers as sent (Kor.Operations.Mcp.Tests and WordingLeftovers22DecTests
/// read their text); the workbooks of windows not named here.
/// A same-class fault it would NOT catch: a label elsewhere that says "Watchlist", a text tooltip set as a ToolTip object
/// with its own template that does not wrap, or a staff name inside a string these scans do not read (an XAML literal).
/// Row 10707, the last small faults (23 Dec 2026, the Final tests): five definition texts and Ask AI's copy of two of them, compared
/// by their words with the code or screen text they describe (read as source text). They do NOT run Ask AI, read the other 32
/// texts of its copy, or check any other definition; a definition reworded later with no test of its own would not be caught.
/// </summary>
public sealed class WordsAndLabelsRow10571Tests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    private static T ReadBack<T>(Action<string> write, Func<IXLWorksheet, T> read)
    {
        var dir = Directory.CreateTempSubdirectory("fin-r10571-").FullName;
        try
        {
            var path = Path.Combine(dir, "b.xlsx");
            write(path);
            using var wb = new XLWorkbook(path);
            return read(wb.Worksheet(1));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static FinancialsProjectRow Job(string wbs1, string pm) => new()
    {
        Wbs1 = wbs1, Name = "Name " + wbs1, Pm = pm, DraftingManager = "DM " + pm, Phase = "CD", ConstructionType = "Concrete",
        ProjectCategory = "Res", DraftingType = "RV", Fee = 100_000, FeeBilled = 40_000, EngBudget = 100, EngHrs = 60,
        DraftBudget = 50, DraftHrs = 20, InspHrs = 3, FeePerHours = 150, BilledPerHours = 90, BilledPerHoursWithUnposted = 90,
    };

    // ── Item 2: one name for the hot list, the Analytics dollar column, and the partner shown by another name ──────────
    [Fact]
    public void Item2_TheScopeIsCalledHotList_WhereItWasCalledWatchlist()
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        Assert.Equal("Hot list", vm.ShownScopeLabel);   // the default scope; the line under the buttons read "Scope: Watchlist"
        vm.ExecutiveSummary.SetScope(vm.ShownScopeLabel, 3);
        Assert.Equal("Scope: Hot list  3 projects", vm.ExecutiveSummary.ScopeEcho);
        Assert.Equal("Scope: Hot list only (default)", WorkloadMeetingWindowFlow.ActiveExportFilters(true, "All", "All", false, "").Single(f => f.StartsWith("Scope:", StringComparison.Ordinal)));
        // No button, heading or message of the two windows says Watchlist or Hotlist as a word of its own.
        var word = new Regex(@"(Content|Header|Text|ToolTip|Value|FallbackValue)=['""][^'""]*\b(Watchlist|Hotlist|watchlist)\b(?! field)", RegexOptions.CultureInvariant);
        foreach (var xaml in new[] { new[] { "Kor.Operations.App", "Financials", "FinancialsWindow.xaml" }, new[] { "Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml" } })
        {
            var hits = Src(xaml).Split('\n').Where(l => word.IsMatch(l) && !l.Contains("(its watchlist)", StringComparison.Ordinal)).Select(l => l.Trim()).ToList();
            Assert.True(hits.Count == 0, $"{xaml[^1]}: {hits.Count} line(s) still say Watchlist or Hotlist: " + string.Join(" | ", hits.Select(h => h.Length > 120 ? h[..120] : h)));
        }
        var toggle = Src("Kor.Operations.App", "Financials", "HotlistToggle.cs");
        Assert.DoesNotContain("\"Watchlist Sync", toggle, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Hotlist ", toggle, StringComparison.Ordinal);
        Assert.DoesNotContain("watchlist or all-active", Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Item2_TheAnalyticsDollarColumn_IsHeadedProfit_AsTheOverviewNamesIt()
    {
        var xaml = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        // The Overview's Margin is a percent and its Profit is dollars; Analytics showed the dollars under "Margin".
        Assert.DoesNotContain("Header=\"Margin\" Binding=\"{Binding Margin,", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"Profit\" Binding=\"{Binding Margin, StringFormat='\\{0:$", xaml, StringComparison.Ordinal);
        // The tooltip's words live in the view model (HistoricalAnalyticsViewModel.MarginColumnTip, row 10572); the XAML binds to them.
        Assert.Contains("local:HistoricalAnalyticsViewModel.MarginColumnTip", xaml, StringComparison.Ordinal);
        Assert.Contains("(the Overview's Margin is this as a percent of what was billed)", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"), StringComparison.Ordinal);
        // What the code computes: the Overview's margin is the profit over what was billed.
        Assert.Contains("/ FeeBilledWithUnposted", FinancialMetricDefinitions.Definitions["ProjectMargin"].Formula, StringComparison.Ordinal);
    }

    [Fact]
    public void Item2_PartnerFinancials_SaysThatItsJimIsDelteksJames()
    {
        var note = typeof(FinancialCaveats).GetField("PartnerShownByAnotherName")?.GetRawConstantValue() as string;
        Assert.NotNull(note);
        Assert.Contains("Jim DesRoches", note, StringComparison.Ordinal);
        Assert.Contains("James DesRoches", note, StringComparison.Ordinal);
        Assert.Contains("one person", note, StringComparison.Ordinal);
        Assert.Contains("An assumption", note, StringComparison.Ordinal);
        // The screen carries the sentence, and the sentence names exactly the pair the screen swaps.
        Assert.Contains("PartnerFinancialsViewModel.NameNote", Src("Kor.Operations.App", "Financials", "PartnerFinancialsView.xaml"), StringComparison.Ordinal);
        var aliases = (IReadOnlyDictionary<string, string>)typeof(PartnerFinancialsViewModel).GetField("DisplayAliases", Any)!.GetValue(null)!;
        var pair = Assert.Single(aliases);
        Assert.Equal(("James DesRoches", "Jim DesRoches"), (pair.Key, pair.Value));
    }

    // ── Item 3 ────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item3_APartWorthNoPoints_IsAboutTypical_NotDidWell()
    {
        var r = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, BillableRateScore = 100, EfficiencyScore = 110,
            Band = "Typical", ProductivityScore = 78, ValueExposure = 40, Working = Array.Empty<GradeWorkingLine>(),
        };
        var text = GradeReasoning.Write(r, 0.9, 1.0);
        Assert.Contains("About typical on billable time", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Did well on billable time", text, StringComparison.Ordinal);
        Assert.Contains("Did well on value of their work", text, StringComparison.Ordinal);   // a part with points keeps its words
        // A hair under typical shows as 0.0 too: not "Weaker on ... (+0.0 pts)".
        r.BillableRateScore = 99.99; r.EfficiencyScore = 90;
        var under = GradeReasoning.Write(r, 0.9, 1.0);
        Assert.Contains("About typical on billable time", under, StringComparison.Ordinal);
        Assert.Contains("Weaker on value of their work", under, StringComparison.Ordinal);
    }

    /// <summary>Row 10707, the second look, fault 14: a value of work that rounds to the typical one read "−0% against the typical
    /// drafter". COVERS the value sentence and its likely range in GradeReasoning.Write, a hair under and a hair over. NOT the job and
    /// fee band sentences (named only 5% or more from typical) nor WriteActions.</summary>
    [Theory]
    [InlineData(99.6)]
    [InlineData(100.4)]
    public void Look2_Item2_AValueThatRoundsToTypical_IsTheSameAs_NeverMinusZero(double efficiencyScore)
    {
        var r = new EmployeeSummaryRow
        {
            EmployeeName = "Test Person", GradeRole = "Drafting", HasGrade = true, BillableRateScore = 100, EfficiencyScore = efficiencyScore,
            Band = "Typical", ProductivityScore = 75, ValueExposure = 40, Working = Array.Empty<GradeWorkingLine>(),
            ValueLow = 0.997, ValueHigh = 1.05,
        };
        var text = GradeReasoning.Write(r, 0.9, 1.0);
        Assert.Contains("what jobs bill per hour: the same as the typical drafter, teammates accounted for", text, StringComparison.Ordinal);
        Assert.Contains("(likely 0% to +5%;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("−0%", text, StringComparison.Ordinal);
        Assert.DoesNotContain("+0%", text, StringComparison.Ordinal);
        // A real difference keeps its sign and its words.
        r.EfficiencyScore = 93;
        Assert.Contains("per hour: −7% against the typical drafter", GradeReasoning.Write(r, 0.9, 1.0), StringComparison.Ordinal);
    }

    // ── Item 5 ────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData("0", "Opening balance")]
    [InlineData("000000", "Opening balance")]
    [InlineData("202611", "202611")]
    public void Item5_DelteksPeriod0_IsNamed_NotShownAsMonth0(string period, string shown)
    {
        var text = typeof(PeriodRevenue).GetProperty("PeriodText");
        Assert.NotNull(text);
        Assert.Equal(shown, text!.GetValue(new PeriodRevenue(period, 1)));
        var xaml = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.Contains("Header=\"Period\" Binding=\"{Binding PeriodText}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Opening balance is Deltek's period 0", xaml, StringComparison.Ordinal);
        // The two tools that return a job's or the firm's months give the same name.
        Assert.Contains("period = p.PeriodText,", Src("Kor.Operations.Mcp", "Tools", "ProjectDetailTool.cs"), StringComparison.Ordinal);
        Assert.Contains("PeriodRevenue.IsOpeningPeriod(p.Period) ? PeriodRevenue.OpeningPeriodLabel : p.Period", Src("Kor.Operations.Mcp", "Tools", "RevenueTimelineTool.cs"), StringComparison.Ordinal);
    }

    // ── Item 7 ────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item7_TheAlertWithNoMeasure_IsNotTitledBacklogDeclining()
    {
        var result = ExecutiveSummaryTestSupport.Build();
        Assert.DoesNotContain(result.Alerts, a => a.Title.Contains("Declining", StringComparison.OrdinalIgnoreCase));
        var alert = Assert.Single(result.Alerts, a => a.Title == "Backlog Trend");
        Assert.StartsWith("Not measured:", alert.Message, StringComparison.Ordinal);
        Assert.NotNull(alert.BacklogRows);   // its drill is still the jobs behind the Backlog tile
        var d = FinancialMetricDefinitions.Definitions["Alert_BacklogDeclining"];
        Assert.Equal("Alert: Backlog Trend", d.DisplayName);
        Assert.DoesNotContain("Placeholder", d.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(MetricKind.Alert, \"Backlog Trend\") => \"Alert_BacklogDeclining\"", Src("Kor.Operations.App", "Financials", "MetricDetailVm.cs"), StringComparison.Ordinal);
    }

    // ── Item 9 ────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Item9_TheUtilizationWorkbook_HidesItsColourColumn_NamesItInWords_AndWrapsItsBasisLine(bool engineering, int jobs)
    {
        var rows = Enumerable.Range(1, jobs).Select(i => Job($"3130{i}-01", "Conor")).ToList();
        var basis = PmToolsExportService.Basis(true, jobs, 1.36, fxNote: "US jobs at the 2026 average rate 1.39347 (provisional: 243 daily rates to 21 Dec 2026).");
        var (heading, hidden, wraps, height, length, width) = ReadBack(
            p => FinancialsWindow.WriteUtilizationWorkbook(p, engineering ? rows.Select(UtilizationRow.FromProject).ToList() : null,
                engineering ? null : rows.Select(DraftUtilizationRow.FromProject).ToList(), 1.36, basis),
            ws => (ws.Cell(3, 12).GetString(), ws.Column(12).IsHidden, ws.Cell(2, 1).Style.Alignment.WrapText, ws.Row(2).Height,
                ws.Cell(2, 1).GetString().Length, Enumerable.Range(1, 14).Sum(c => ws.Column(c).Width)));
        Assert.NotEqual("SeverityScore", heading);
        Assert.StartsWith("Row colour key", heading, StringComparison.Ordinal);
        // Row 10707, fault 21: the key named 0, 1 and 3 while the column also holds 2 and 4. Each value there is, with its colour or that it has none.
        foreach (var (level, said) in new[] { (DeliveryConfidenceLevel.Critical, "red"), (DeliveryConfidenceLevel.AtRisk, "amber"), (DeliveryConfidenceLevel.Watch, "no colour"),
                     (DeliveryConfidenceLevel.HighConfidence, "green"), (DeliveryConfidenceLevel.NoBudget, "no colour") })
            Assert.Matches($"[(,] ?{(int)level} [^,)]*{said}[,)]", heading);
        Assert.Equal(5, Enum.GetValues<DeliveryConfidenceLevel>().Length);   // a sixth value needs its own words above
        Assert.True(hidden, "the colour column is in view");   // with no rows it was not hidden
        Assert.True(wraps, "the basis line does not wrap");
        Assert.True(height >= 15 * Math.Ceiling(length / width), $"the basis row is {height} high for {length} characters over a width of {width}");
    }

    [Theory]
    [InlineData("Billed")]
    [InlineData("GL")]
    public void Item9_ThePnlWorkbook_SaysWhyAnEmptyTtmColumnIsEmpty(string basis)
    {
        PnlPresenterParts.ExportSnapshot Snap(decimal? ttm) => new()
        {
            PeriodHeaders = new[] { "Oct 2026", "Nov 2026" },
            Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Indirect Expenses", LineItem = "Rent", RowKind = "Detail", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false }, TTM = ttm } },
        };
        var filters = new[] { ("From", "2026-10-01"), ("To", "2026-11-30") };
        (List<string> Texts, int RowsUnder, bool Wrapped) Read(decimal? ttm) => ReadBack(
            p => PnlPresenterParts.ExportToExcel(p, Snap(ttm), basis, filters),
            ws =>
            {
                var note = ws.CellsUsed().Where(c => c.GetString().StartsWith("The TTM column is blank", StringComparison.Ordinal)).ToList();
                return (note.Select(c => c.GetString()).ToList(), (note.Count == 1 ? note[0].Address.RowNumber : 0) - ws.Tables.Single().RangeAddress.LastAddress.RowNumber,
                    note.Count == 1 && note[0].IsMerged() && note[0].Style.Alignment.WrapText);
            });
        var empty = Read(null);
        var said = Assert.Single(empty.Texts);
        Assert.Contains("the 12 months ending at Current", said, StringComparison.Ordinal);
        Assert.Contains("fewer than 12 months", said, StringComparison.Ordinal);
        Assert.Equal(4, empty.RowsUnder);   // the last of the three notes under the table, after one empty row (row 10707, item 6: they were frozen above it)
        Assert.True(empty.Wrapped, "the line is not wrapped over the table's columns");
        // The rule the line states is the one both P&Ls compute (eleven months up to Current: no TTM; twelve: the twelve) and the
        // dictionary's, and a workbook whose TTM holds a figure does not carry the line.
        var year = Enumerable.Range(1, 12).Select(m => 202600 + m).ToList();
        Assert.Null(GlProfitLossService.ExecutiveWindow(year.Take(11).ToList(), null, 1).TtmIndexes);
        Assert.Equal(12, GlProfitLossService.ExecutiveWindow(year, null, 1).TtmIndexes!.Count);
        Assert.Contains("Blank when the range holds fewer than 12 months up to Current", FinancialMetricDefinitions.Definitions["GlPnL_TTM"].Description, StringComparison.Ordinal);
        Assert.Empty(Read(36m).Texts);
    }

    // ── Item 10 ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item10_AJobUnderTwoGroups_IsSaidOnTheSheet_AndASheetWithNoneSaysNothing()
    {
        var shared = PmProjectRow.FromProject(Job("31300-01", "Conor"), 1.36);
        var own = PmProjectRow.FromProject(Job("31301-01", "Conor"), 1.36);
        var byDrafter = new[] { new PmGroupViewModel("Drafter A", new[] { shared, own }), new PmGroupViewModel("Drafter B", new[] { shared }) };
        var basis = PmToolsExportService.Basis(true, 2, 1.36);
        string Line(IReadOnlyList<PmGroupViewModel> groups, bool drafter) => ReadBack(p => PmToolsExportService.ExportPmGroups(p, groups, basis, byDrafter: drafter), ws => ws.Cell(2, 1).GetString());
        var twice = Line(byDrafter, true);
        Assert.Contains("1 of the 2 jobs here is listed under more than one group, once for each person with time on it", twice, StringComparison.Ordinal);
        Assert.Contains("add the jobs, not the group totals", twice, StringComparison.Ordinal);
        // The words are true of the sheet: the job stands on two rows, and the two group totals add up to more than the two jobs.
        var (rowsOfTheJob, groupFees) = ReadBack(p => PmToolsExportService.ExportPmGroups(p, byDrafter, basis, byDrafter: true),
            ws => (ws.RowsUsed().Count(r => r.Cell(2).GetString() == "31300-01"), ws.RowsUsed().Where(r => r.Cell(2).GetString().EndsWith(" projects", StringComparison.Ordinal)).Sum(r => r.Cell(8).GetDouble())));
        Assert.Equal(2, rowsOfTheJob);
        Assert.Equal(300_000, groupFees, 0);   // three listings of 100,000 for two jobs worth 200,000
        var once = Line(new[] { new PmGroupViewModel("Conor", new[] { shared, own }) }, false);
        Assert.DoesNotContain("more than one group", once, StringComparison.Ordinal);
    }

    // ── Item 11 ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item11_TheNetServiceRevenueCaption_GivesNoShareItDoesNotCompute()
    {
        var text = (string)typeof(ExecutiveSummaryService).GetField("NsrBasisText", Any)!.GetRawConstantValue()!;
        Assert.DoesNotContain("%", text, StringComparison.Ordinal);
        Assert.Contains("reimbursed expenses (accounts 4210 and 4220)", text, StringComparison.Ordinal);
    }

    // ── Item 12 ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item12_TheLedgerDrill_HeadsItsColumnsInWords()
    {
        // GlProfitLossView.DrilldownGrid heads a column with the property's display name and leaves out one that is not browsable.
        var shown = TypeDescriptor.GetProperties(typeof(GlProfitLossService.LedgerTransactionDrilldownRow)).Cast<PropertyDescriptor>()
            .Where(p => p.IsBrowsable).Select(p => p.DisplayName).ToList();
        Assert.Equal(11, shown.Count);
        var joined = shown.Where(h => Regex.IsMatch(h, "[a-z][A-Z]")).ToList();   // two words run together: a code name
        Assert.True(joined.Count == 0, "headings that are code names: " + string.Join(", ", joined));
        foreach (var heading in new[] { "Date", "Document", "Type", "Entries", "Period", "Amount", "Posted" }) Assert.Contains(heading, shown);
        Assert.Contains("if (property.IsBrowsable) e.Column.Header = property.DisplayName;", Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs"), StringComparison.Ordinal);

        // The class (review 6658): every row type the P&L drill windows show through that grid, the Billed ledger's among them.
        var rowTypes = typeof(GlProfitLossView).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(t => t.Name.EndsWith("Row", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "BilledLedgerDisplayRow", "BilledPeriodRow", "PnLContributorRow", "PnLPeriodAmountRow" }, rowTypes.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
        var codeNames = rowTypes.SelectMany(t => TypeDescriptor.GetProperties(t).Cast<PropertyDescriptor>().Where(p => p.IsBrowsable).Select(p => $"{t.Name}.{p.DisplayName}"))
            .Where(h => Regex.IsMatch(h[(h.IndexOf('.') + 1)..], "[a-z][A-Z]")).ToList();
        Assert.True(codeNames.Count == 0, "headings that are code names: " + string.Join(", ", codeNames));
    }

    // ── Item 13 ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item13_ATextTooltip_IsDrawnWrapped_AndAnyOtherTooltipIsLeftAsItIs() => DccOpportunityListTests.OnSta(() =>
    {
        GridHeadingTooltip.Register();
        var text = new ToolTip { Content = string.Join(" ", Enumerable.Repeat("A sentence of a long explanation.", 12)) };
        text.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));   // what WPF raises when the tooltip opens
        Assert.NotNull(text.ContentTemplate);
        var drawn = Assert.IsType<TextBlock>(text.ContentTemplate.LoadContent());
        Assert.Equal(TextWrapping.Wrap, drawn.TextWrapping);
        Assert.Equal(460, drawn.MaxWidth);
        Assert.IsType<string>(text.Content);   // the content is not replaced, so a binding on it keeps working

        // The same tooltip later holding something that is not a text is drawn by WPF again.
        text.Content = new StackPanel();
        text.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
        Assert.Null(text.ContentTemplate);

        // Content that is not a text, and a tooltip that says how to draw its text, are not touched.
        var panel = new ToolTip { Content = new StackPanel() };
        panel.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
        Assert.Null(panel.ContentTemplate);
        var own = new DataTemplate();
        var templated = new ToolTip { Content = "text", ContentTemplate = own };
        templated.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
        Assert.Same(own, templated.ContentTemplate);
        var formatted = new ToolTip { Content = "text", ContentStringFormat = "{0}!" };
        formatted.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
        Assert.Null(formatted.ContentTemplate);
    });

    // ── Item 15 ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void Item15_WithNoCompleteMonth_TheSecondNetRowsDrill_DoesNotSayItsPercentIsOfZero()
    {
        GlProfitLossService.BuildResult Result(object revenue, object otherNet, object net)
        {
            var t = new DataTable();
            t.Columns.Add("RowKind", typeof(string)); t.Columns.Add("LineItem", typeof(string)); t.Columns.Add("Current", typeof(decimal));
            t.Rows.Add("GrandTotal", "Total Revenue", revenue);
            t.Rows.Add("GrandTotal", GlProfitLossService.NetWithOwnDividend, otherNet);
            t.Rows.Add("GrandTotal", "Net Income", net);
            return new GlProfitLossService.BuildResult(t, Array.Empty<int>(), Array.Empty<string>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), null);
        }
        var revenueOf = typeof(GlProfitLossView).GetMethod("OtherNetsRevenue", Any)!;
        decimal? Revenue(GlProfitLossService.BuildResult r, string line) => (decimal?)revenueOf.Invoke(null, new object[] { r, line });

        // A range with a complete month: the row's own revenue, as before (item 9 of row 10464).
        Assert.Equal(1_100m, Revenue(Result(1_000m, 400m, 300m), GlProfitLossService.NetWithOwnDividend));
        // No complete month: the totals hold no Current figure (the cells are dashes), so there is no revenue to be a share of.
        var none = Result(DBNull.Value, DBNull.Value, DBNull.Value);
        Assert.Null(Revenue(none, GlProfitLossService.NetWithOwnDividend));
        Assert.Null(Revenue(none, "Net Income"));   // every other row: null, as before
        // The words under the drill's title, from the method the window calls (found by name: it did not exist before the fix).
        var noteOf = typeof(GlProfitLossView).GetMethod("OtherNetsRevenueNote", Any);
        Assert.NotNull(noteOf);
        string Note(GlProfitLossService.BuildResult r, string line) => (string)noteOf!.Invoke(null, new object[] { r, line })!;
        Assert.Equal(" | % Rev is not shown: no month in the range is complete", Note(none, GlProfitLossService.NetWithOwnDividend));
        Assert.Equal($" | % Rev is of {1_100m:C0}, the revenue on this row's basis", Note(Result(1_000m, 400m, 300m), GlProfitLossService.NetWithOwnDividend));
        Assert.Equal("", Note(none, "Net Income"));
        var view = Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.Contains("_postedDrillPresenter.CurrentResult is { } shown ? OtherNetsRevenueNote(shown, lineItem) : \"\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain(".Select(r => ReadDecimal(r, \"Current\")).FirstOrDefault();", view, StringComparison.Ordinal);
    }

    // ── The sixteenth: no note names a member of the accounting team ─────────────────────────────────────────────────
    [Fact]
    public void NoDefinition_Caveat_McpTool_OrAskText_NamesAMemberOfTheAccountingTeam()
    {
        const string name = "Daler";
        var faults = new List<string>();
        foreach (var d in FinancialMetricDefinitions.Definitions.Values)
            foreach (var (what, text) in new[] { ("name", d.DisplayName), ("description", d.Description), ("formula", d.Formula) })
                if ((text ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)) faults.Add($"definition {d.Key} {what}");
        var caveats = typeof(FinancialCaveats).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(string)).Select(f => (f.Name, Text: (string?)f.GetValue(null)))
            .Concat(typeof(FinancialCaveats).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).Select(p => (p.Name, Text: (string?)p.GetValue(null)))).ToList();
        Assert.True(caveats.Count >= 20, $"only {caveats.Count} caveat texts found: the scan is broken");
        faults.AddRange(caveats.Where(c => (c.Text ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)).Select(c => "caveat " + c.Name));
        foreach (var a in FinancialCaveats.PostedPnlAssumptions.Concat(FinancialCaveats.BilledPnlAssumptions))
            if (a.Contains(name, StringComparison.OrdinalIgnoreCase)) faults.Add("P&L assumption: " + a[..40]);
        // The MCP tools and the /ask text: every line that is not a comment (a C# comment, or a SQL one inside a query).
        var files = Directory.EnumerateFiles(Path.Combine(Root, "Kor.Operations.Mcp", "Tools"), "*.cs")
            .Append(Path.Combine(Root, "Kor.Operations.Mcp", "Ai", "AskService.cs"))
            .Append(Path.Combine(Root, "Kor.Operations.Mcp", "Brief", "BriefPrompts.cs")).ToList();
        Assert.True(files.Count >= 20, $"only {files.Count} MCP files found: the scan is broken");
        foreach (var f in files)
        {
            var n = 0;
            foreach (var line in File.ReadLines(f))
            {
                n++;
                var t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("--", StringComparison.Ordinal)) continue;
                if (t.Contains(name, StringComparison.OrdinalIgnoreCase)) faults.Add($"{Path.GetFileName(f)}:{n}");
            }
        }
        Assert.True(faults.Count == 0, $"{faults.Count} text(s) a partner can read name a member of the accounting team: " + string.Join("; ", faults));
        // What they say now, where they said the name.
        Assert.Contains("the accounting team's 2025 figures", FinancialCaveats.UsRateAwaitingShort, StringComparison.Ordinal);
        Assert.Contains("The accounting team's May 2026 deck counts 1110 and 1170 only", FinancialCaveats.AssumeCashIncludes1120, StringComparison.Ordinal);
        Assert.Contains("so they do not match the accounting team's deck", FinancialCaveats.AssumeBeforeAccountantsAdjustments, StringComparison.Ordinal);
    }

    // ── Row 10707, the last small faults (23 Dec 2026), items 1 to 5: words only, no figure ──────────────────────────────
    private static string Definition(string key) => FinancialMetricDefinitions.Definitions[key].Description ?? "";
    private static string Formula(string key) => FinancialMetricDefinitions.Definitions[key].Formula ?? "";

    [Fact]
    public void Final1_TheBacklogDefinition_SaysAskAiHasThisCardsFigure_AndAFirmWideOne()
    {
        // What Ask AI is given: this card's figure, for the scope on screen (the KPI headlines of the window's context text) ...
        Assert.Contains("sb.AppendLine(\"KPI headlines:\");", Src("Kor.Operations.App", "Financials", "ExecutiveSummaryViewModel.cs"), StringComparison.Ordinal);
        // ... and, from its own tool, a firm-wide one.
        Assert.Contains("Firmwide across active client jobs (PR.Status='A'; ", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"), StringComparison.Ordinal);
        var text = Definition("Exec_Backlog");
        Assert.DoesNotContain("Ask AI's backlog figure is, over every active project", text, StringComparison.Ordinal);
        Assert.Contains("Ask AI is given this card's figure, for the scope shown, and can also work out a firm-wide one, over every active client job", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Final2_TheCashDefinition_StaysTrue_WhenAnAccountIsListedAsUsDollars()
    {
        // The rule in the code: an account on the list is counted as USA whatever its org; with no list, every account by its org.
        // (Third review 1-9e: the rule is one method now, so it is called and not read as text.)
        var listed = new System.Collections.Generic.HashSet<string> { "1110.00" };
        Assert.Equal(("USA", "CAD"), (CashFinancialsService.CurrencyGroup("1110.00", "CAD", "CAD", listed), CashFinancialsService.CurrencyGroup("1120.00", "CAD", "CAD", listed)));
        Assert.Contains("=> CurrencyGroup(b.Account, b.Org, b.Company, usdAccounts) switch", Src("Kor.Operations.Business", "CashFinancialsService.cs"), StringComparison.Ordinal);
        var (text, formula) = (Definition("Exec_CashPosition"), Formula("Exec_CashPosition"));
        Assert.DoesNotContain("so no account is moved to another currency", text, StringComparison.Ordinal);
        Assert.Contains("unless it has been listed as a US dollar account", text, StringComparison.Ordinal);
        Assert.DoesNotContain("is empty", formula, StringComparison.Ordinal);
        Assert.Contains("except an account listed as a US dollar account", formula, StringComparison.Ordinal);
        foreach (var t in new[] { text, formula }) Assert.DoesNotContain("UsdAccounts", t, StringComparison.Ordinal);   // no setting is named
        Assert.EndsWith(FinancialCaveats.AssumeCashIncludes1120, text, StringComparison.Ordinal);   // the assumption keeps its mark
    }

    [Fact]
    public void Final3_TheYearOverYearDefinition_NamesTheRate_InTheRateNotesWords()
    {
        // The rate note's own words (FxRates.ForYear): a final rate, the average of the published daily rates, provisional, the configured rate.
        var note = Src("Kor.Operations.Business", "FxRates.cs");
        foreach (var words in new[] { "The accountants' final rate for {year}.", "published daily rates of {year} (Bank of Canada).", "Provisional until the year closes.", "The configured rate is used.", "No daily rate is stored for {year} yet, so the average of the {previous.Count} published daily rates of {year - 1} is used" })
            Assert.Contains(words, note, StringComparison.Ordinal);
        var text = Definition("BM_YoyDelta");
        Assert.DoesNotContain("converted at the average USD/CAD rate of the year each was invoiced in, so", text, StringComparison.Ordinal);
        foreach (var words in new[]
                 {
                     "the accountants' final rate for a closed year when one is entered", "the average of the Bank of Canada's published daily rates of that year",
                     "provisional until the year closes", "the configured rate when no published rate applies", "so the two years can carry different rates",
                     "before the first daily rate of a year is stored, the average of the year before",   // review 6734: the first days of a year
                 })
            Assert.Contains(words, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Final4_TheStatusDefinition_NamesTheCodesTheScreenPutsInWords_AndNoOther()
    {
        var text = Definition("Hist_Status");
        foreach (var code in new[] { "A", "I", "D" })
            Assert.Contains($"{code} is {ProjectStatus.InWords(code)}", text, StringComparison.Ordinal);
        Assert.Equal(("Active", "Inactive", "Dormant"), (ProjectStatus.InWords("A"), ProjectStatus.InWords("I"), ProjectStatus.InWords("D")));
        // No source here says what C is: the screen shows such a code as it is, and the definition says so.
        Assert.Equal("C", ProjectStatus.InWords("C"));
        Assert.DoesNotContain("C closed", text, StringComparison.Ordinal);
        Assert.Contains("Any other code is shown as Deltek holds it.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Final5_StaffUtilizationSaysADash_WhereTheScreenDrawsOne_AndAskAisTextAgreesWithTheDefinitions()
    {
        var xaml = Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml");
        foreach (var (key, binding) in new[] { ("StaffUtil_CostPerBillableHr", "CostPerBillableHr, StringFormat={}{0:C0}"), ("StaffUtil_BillablePct", "BillablePct, StringFormat={}{0:P0}"), ("StaffUtil_UtilizationPct", "UtilizationPct, StringFormat={}{0:P0}") })
        {
            Assert.Contains("{Binding " + binding + ", TargetNullValue=\u2014}", xaml, StringComparison.Ordinal);   // the screen: a dash
            Assert.DoesNotContain("Blank when", Definition(key), StringComparison.Ordinal);
            Assert.Contains("A dash when", Definition(key), StringComparison.Ordinal);
        }

        // Ask AI's hand-written copy of the definitions: the two texts that the reworded Cash and Backlog definitions left behind.
        var ask = Src("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("(Financials.Cash.UsdAccounts override is empty)", ask, StringComparison.Ordinal);
        Assert.Contains("except an account listed in the settings as a US dollar account, which is counted as USA whatever its org", ask, StringComparison.Ordinal);
        Assert.Contains("It is NOT the Executive Summary's Backlog card, which is over the scope on screen (the hot list or All active)", ask, StringComparison.Ordinal);
        foreach (var tool in new[] { "USE THE `get_cash_position` TOOL", "USE THE `get_backlog` TOOL" }) Assert.Contains(tool, ask, StringComparison.Ordinal);
        // Review 6736: the cash tool sends its own text of the rule with every answer; it says the same.
        var cashTool = Src("Kor.Operations.Mcp", "Tools", "CashTool.cs");
        Assert.DoesNotContain("reclassification is applied (Financials.Cash.UsdAccounts override is empty by default)", cashTool, StringComparison.Ordinal);
        Assert.Contains("which is counted as USA whatever its org (the list is empty by default)", cashTool, StringComparison.Ordinal);
        // Review 6740: the app and the server keep that list under different keys, so neither text names one.
        foreach (var t in new[] { ask.Substring(ask.IndexOf("- Cash Position:", StringComparison.Ordinal), 1400), cashTool }) Assert.DoesNotContain("Financials.Cash.UsdAccounts", t, StringComparison.Ordinal);
    }

    // ── Row 10707, the second look (23 Dec) ───────────────────────────────────────────────────────────────────────
    // COVERS: the texts named below, one by one. Does NOT cover a text built elsewhere with the same fault; the class check is
    // InternalCodesAreNotShownTests. A same-class fault it would NOT catch: a raw period in a tile other than Cash.

    /// <summary>Item 1: the Cash tile names the month ("Apr 2026"), not Deltek's period number.</summary>
    [Fact]
    public void SecondLook1_TheCashTile_NamesTheMonth_NotThePeriodNumber()
    {
        var cash = ExecutiveSummaryTestSupport.Kpi(ExecutiveSummaryTestSupport.Build(), "Cash Position");
        var texts = string.Join("\n", cash.GetType().GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => (string?)p.GetValue(cash)));
        Assert.Contains("What Deltek's GL summary holds, up to Apr 2026, plus", texts, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\bperiod \d{6}\b", texts);
        var service = Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.DoesNotContain("up to period {0}", service, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(service, @"up to \{0\}[.,]").Count);   // the tile's text and the one used when the ledgers could not be read
    }

    /// <summary>Item 1: the hot list and client name tooltips name no Deltek field or table.</summary>
    [Fact]
    public void SecondLook1_TheHotListAndClientTooltips_NameNoDeltekFieldOrTable()
    {
        var financials = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        var meeting = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml");
        foreach (var xaml in new[] { financials, meeting })
        {
            Assert.DoesNotContain("CustWatchlist", xaml, StringComparison.Ordinal);
            Assert.Contains("Value=\"Toggle the Deltek hot list — click to add/remove project. Changes sync to Deltek within ~5 seconds.\"", xaml, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Clendor", financials, StringComparison.Ordinal);
        Assert.Contains("Value=\"The client's name as Deltek's client list holds it. A job is counted under the party last invoiced for it", financials, StringComparison.Ordinal);
    }

    /// <summary>Item 2: the sign box is named by what it does, the same on the box, its tooltip, the drill captions and the workbook.</summary>
    [Fact]
    public void SecondLook2_TheSignBox_IsNamedByWhatItDoes_Everywhere()
    {
        var view = Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml");
        var presenter = Src("Kor.Operations.App", "Financials", "GlProfitLossPresenter.cs");
        var definitions = Src("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.GlPnL.cs");
        foreach (var text in new[] { view, presenter, definitions }) Assert.DoesNotContain("Flip Sign", text, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"FlipSignCheckBox\" Content=\"Show revenue as positive\" IsChecked=\"{Binding FlipSign}\"", view, StringComparison.Ordinal);
        var d = FinancialMetricDefinitions.Definitions["GlPnL_FlipSign"];
        Assert.Equal("Show revenue as positive", d.DisplayName);
        Assert.Contains("Ticked, revenue is shown as a positive amount and expenses as negative. Not ticked, every amount keeps the sign Deltek stores it with.", d.Description, StringComparison.Ordinal);
        Assert.Contains("Turns the sign of every general ledger amount before it is shown.", d.Description, StringComparison.Ordinal);   // the rule is kept
        Assert.Contains("(\"Signs\", applied.FlipSign ? \"Revenue positive, expenses negative\" : \"As Deltek stores them\")", presenter, StringComparison.Ordinal);
        Assert.Contains("flipSign ? \"revenue shown as positive\" : \"signs as Deltek stores them\"", presenter, StringComparison.Ordinal);
    }

    /// <summary>Item 2, not a fault in the app: a month's drill is titled with the month alone on both P&amp;Ls, and looks up by the period.
    /// The look's host built its own row from the raw column name. PartnerPlainWordsRow10707Tests reads the rows themselves.</summary>
    [Fact]
    public void SecondLook2_AMonthsDrill_IsTitledWithTheMonth_AndLooksUpByThePeriod()
    {
        var view = Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.Contains("new BilledPeriodRow(account, PnlPresenterParts.MonthHeading(col), i < periods.Length ? periods[i] : 0,", view, StringComparison.Ordinal);
        Assert.Contains("new PnLPeriodAmountRow(lineItem, PnlPresenterParts.MonthHeading(periodCol), period,", view, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(view, @"new (?:BilledPeriodRow|PnLPeriodAmountRow)\(").Count);
        Assert.Contains("var title = $\"{lineItem} - {periodRow.PeriodLabel}\";", view, StringComparison.Ordinal);
        Assert.Contains("var title = $\"{row.LineItem} - {row.PeriodLabel}\";", view, StringComparison.Ordinal);
        Assert.Equal("Jan-26", PnlPresenterParts.MonthHeading("Jan-26 (202601)"));
    }

    /// <summary>Item 3: five calculations that tooltips gave as a line of code are sentences, and each keeps its rule.</summary>
    [Fact]
    public void SecondLook3_TooltipCalculations_AreSentences_AndKeepTheirRules()
    {
        const string month = "the baseline plus the trend slope times the number of months ahead, multiplied by that calendar month's seasonal index.";
        var window = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.DoesNotContain("seasonal_index", window, StringComparison.Ordinal);
        Assert.DoesNotContain("forecast[i]", window, StringComparison.Ordinal);
        Assert.DoesNotContain("Per-month forecast formula", window, StringComparison.Ordinal);
        Assert.Contains("<TextBlock Text=\"Each forecast month is " + month + "\"", window, StringComparison.Ordinal);
        Assert.Contains("Forecast fee billed from the seasonal trend model. Each month is " + month + " Assumes", window, StringComparison.Ordinal);
        // The three parts the sentence names are still defined beside it.
        foreach (var part in new[] { ">Baseline:</Run>", ">Trend slope:</Run>", ">Seasonal index:</Run>" }) Assert.Contains(part, window, StringComparison.Ordinal);

        var d = FinancialMetricDefinitions.Definitions;
        Assert.Contains("Sum of monthly forecasts. Each month is " + month, d["Forecast_Next3"].Description, StringComparison.Ordinal);
        Assert.StartsWith("The change from Prior to Current (Current less Prior), divided by Prior. Blank when there is no Prior, when Prior is 0,",
            d["GlPnL_MoMPct"].Description.Substring(d["GlPnL_MoMPct"].Description.IndexOf("HOW IT IS CALCULATED:\n", StringComparison.Ordinal) + 22), StringComparison.Ordinal);
        Assert.EndsWith("Each bar is as wide as the partner's selected-year billings divided by the highest partner total.", d["BM_12MoChart"].Description, StringComparison.Ordinal);
        Assert.EndsWith("Each bar is as wide as the size of the partner's year-over-year change, up or down, divided by the largest such change among the partners.", d["BM_YoyChart"].Description, StringComparison.Ordinal);
        var written = d.Where(kv => !kv.Key.StartsWith("Bd", StringComparison.Ordinal))
            .Where(kv => Regex.IsMatch(kv.Value.Description, @"\b\w+\[\w+\]|seasonal_index|\bBar width =|\bMoM %? =")).Select(kv => kv.Key).ToList();
        Assert.True(written.Count == 0, "a calculation written as code: " + string.Join(", ", written));

        Assert.Contains("ToolTip=\"Unbilled fee as a percentage of total fee: the fee less the fee billed, divided by the fee.\"", Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml"), StringComparison.Ordinal);
        var delivery = Src("Kor.Operations.App", "Financials", "DeliveryConfidenceCalculator.cs");
        Assert.DoesNotContain("(burn - billed)", delivery, StringComparison.Ordinal);
        Assert.Contains("Burn vs billed gap: {PercentText.Of(gap)} (the share of hours spent less the share of fee billed)", delivery, StringComparison.Ordinal);
    }

    /// <summary>Item 4: six developer's words in tooltips and notes are plain words.</summary>
    [Fact]
    public void SecondLook4_DevelopersWords_AreNotInTooltips()
    {
        var summary = Src("Kor.Operations.App", "Financials", "ExecutiveSummaryView.xaml");
        Assert.Contains("ToolTip=\"Copy a text summary of the dashboard, to paste into an email or Teams.\"", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Markdown", summary, StringComparison.Ordinal);
        Assert.Contains("\"Executive Summary copied. Paste it into an email or Teams.\"", Src("Kor.Operations.App", "Financials", "ExecutiveSummaryView.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"Search by a figure's name or any word in its definition\"", Src("Kor.Operations.App", "Financials", "FinancialMetricDictionaryWindow.xaml"), StringComparison.Ordinal);
        var people = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.Contains("\"One grade is kept for each quarter, and it is updated each time this window loads.\"", people, StringComparison.Ordinal);
        Assert.DoesNotContain("Snapshots save", people, StringComparison.Ordinal);
        var analytics = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.DoesNotContain("YYYYMM", analytics, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.ToolTip=\"The accounting month, as the year then the month (202611 is November 2026). Opening balance is Deltek's period 0:", analytics, StringComparison.Ordinal);

        var d = FinancialMetricDefinitions.Definitions;
        var words = d.Where(kv => !kv.Key.StartsWith("Bd", StringComparison.Ordinal)).Where(kv => Regex.IsMatch(kv.Value.Description, @"USA-org|\bbucketed\b|\bMarkdown\b|YYYYMM")).Select(kv => kv.Key).ToList();
        Assert.True(words.Count == 0, "a developer's word in: " + string.Join(", ", words));
        Assert.Contains("Partner billings on the jobs whose org in Deltek is not USA.", d["BM_CadGrid"].Description, StringComparison.Ordinal);
        Assert.Contains("Partner billings on the jobs whose org in Deltek is USA.", d["BM_UsdGrid"].Description, StringComparison.Ordinal);
        // The rule the old words carried is kept: the USA org's amounts are converted.
        Assert.Contains("Amounts in the USA org are converted to CAD", d["StaffUtil_LaborCost"].Description, StringComparison.Ordinal);
        var service = Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.Equal(3, Regex.Matches(service, "Amounts in the USA org are converted to CAD-equivalent").Count);
        foreach (var old in new[] { "USA-org rows are", "USA-org rows FX" }) Assert.DoesNotContain(old, service, StringComparison.Ordinal);
    }

    /// <summary>Item 5: the Backlog Trend alert's definition says in one sentence that nothing is measured yet; the title, the alert's
    /// own "Not measured:" line and the proof registry's reason (it shows no figure) stay as they were.</summary>
    [Fact]
    public void SecondLook5_TheBacklogTrendAlert_SaysPlainlyThatNothingIsMeasuredYet()
    {
        var d = FinancialMetricDefinitions.Definitions["Alert_BacklogDeclining"];
        Assert.Equal("Alert: Backlog Trend", d.DisplayName);
        Assert.StartsWith("WHAT:\nThe backlog's history is not measured yet, so no warning that it is falling is given.\n\nWHY IT MATTERS:\n", d.Description, StringComparison.Ordinal);
        foreach (var old in new[] { "A place kept", "on every load", "Placeholder" }) Assert.DoesNotContain(old, d.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("It is not calculated: this window does not yet compare the backlog with earlier weeks.", d.Description, StringComparison.Ordinal);
        var alert = Assert.Single(ExecutiveSummaryTestSupport.Build().Alerts, a => a.Title == "Backlog Trend");
        Assert.StartsWith("Not measured:", alert.Message, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\d", alert.Message);   // no figure, as the proof registry's reason says
        Assert.Contains("[\"Alert_BacklogDeclining\"] = \"The alert shows no figure: it says that no history of the backlog is loaded.\"",
            Src("Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "ProofRegistry.cs"), StringComparison.Ordinal);
    }

    /// <summary>Item 6: three more definitions name the US dollar rate in the rate note's words, as the year-over-year one does
    /// (Final3 above checks those words against the note itself).</summary>
    [Theory]
    [InlineData("BM_12MoTotal", "converts USA rows at the USD/CAD rate of the year each was invoiced in (")]
    [InlineData("Exec_CashPosition", "converted to CAD at the US dollar rate of the year the balance date is in (")]
    [InlineData("StaffUtil_LaborCost", "converted to CAD-equivalent at the US dollar rate of the year each timesheet line is dated in (")]
    public void SecondLook6_ThreeDefinitions_NameTheRate_InTheRateNotesWords(string key, string lead)
    {
        const string rate = "the accountants' final rate for a closed year when one is entered, otherwise the average of the Bank of Canada's published daily rates of that year, " +
                            "provisional until the year closes (before the first daily rate of a year is stored, the average of the year before), or the configured rate when no published rate applies";
        var text = Definition(key);
        Assert.Contains(lead + rate, text, StringComparison.Ordinal);
        Assert.Contains(rate, Definition("BM_YoyDelta"), StringComparison.Ordinal);   // the same words as the year-over-year definition
        Assert.DoesNotMatch(@"at the average (?:US dollar|USD/CAD) rate of the year", text);
        if (key == "Exec_CashPosition") Assert.Contains("; a balance at a date, not a year's activity).", text, StringComparison.Ordinal);
    }

    /// <summary>Item 7: Ask AI's Collection Exposure text gives the rule and no reading taken on one day; its tool name is unchanged.</summary>
    [Fact]
    public void SecondLook7_AskAisCollectionExposureText_CarriesNoDatedReading()
    {
        var line = Src("Kor.Operations.Mcp", "Ai", "AskService.cs").Split('\n').Single(l => l.StartsWith("- Collection Exposure (AR / 90-day Billed):", StringComparison.Ordinal));
        Assert.Contains("USE THE `get_collection_exposure` TOOL", line, StringComparison.Ordinal);
        Assert.Contains("It is NOT the Executive Summary's collection exposure, which counts the active jobs in its scope only and reads lower whenever a job that is no longer active still has an open balance. Say which one you are quoting.", line, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b\d{1,2} (?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)\w* 20\d\d\b", line);
        foreach (var figure in new[] { "1.85", "1.22", "0.94", "830,551", "37 jobs" }) Assert.DoesNotContain(figure, line, StringComparison.Ordinal);
    }

    /// <summary>Item 1: the GL workbook names its statement in words, first in the row, where the line-name column holds it on one line.</summary>
    [Fact]
    public void SecondLook1_TheGlWorkbook_NamesItsStatementInWords_OnOneLine()
    {
        var name = PnlPresenterParts.StatementName("1500 - Income Statement Grouped Expenses");
        Assert.Equal("Income Statement Grouped Expenses, as laid out in Deltek", name);
        Assert.Equal("The income statement, as laid out in Deltek", PnlPresenterParts.StatementName(""));
        var presenter = Src("Kor.Operations.App", "Financials", "GlProfitLossPresenter.cs");
        Assert.DoesNotContain("(\"Table\", applied.TableDisplay)", presenter, StringComparison.Ordinal);
        Assert.Contains("var filters = new[]\n            {\n                // Row 10707, the second look: the statement is named in words, first, where the wide line-name column holds it on one line.\n                (\"Statement\", PnlPresenterParts.StatementName(applied.TableDisplay)),",
            presenter.Replace("\r\n", "\n"), StringComparison.Ordinal);

        // The second net row is on every GL workbook; its name sets the width of the column the statement's name stands in.
        var snap = new PnlPresenterParts.ExportSnapshot
        {
            PeriodHeaders = new[] { "Oct-26", "Nov-26" },
            Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Summary", LineItem = "Net Income without the dividend from KOR's own US company (account 4500)", RowKind = "Total", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false } } },
        };
        var filters = new[] { ("Statement", name), ("From", "2026-10-01"), ("To", "2026-11-30"), ("Org", "CAD") };
        var (label, value, width) = ReadBack(p => PnlPresenterParts.ExportToExcel(p, snap, "GL", filters), ws => (ws.Cell(2, 1).GetString(), ws.Cell(2, 2).GetString(), ws.Column(2).Width));
        Assert.Equal("Statement", label);
        Assert.Equal(name, value);
        Assert.DoesNotMatch(@"\d", value);
        Assert.True(width >= value.Length, $"the statement's name ({value.Length} characters) is in a column {width:N0} wide");
    }

    // ── Row 10707, the last look (23 Dec 2026), fault 1: the split by year marks the rate accounting has not confirmed. Words only. ──
    private static FxRates LastLookRates(params FxYearFinalRate[] finals)
        => FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.39m) }, finals,
            FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2025:1.3985,2026:1.378457" }), new DateOnly(2026, 12, 22));

    /// <summary>The three split-by-year windows (the Billings detail, the client detail, the job page) wrote "2025: ... x 1.3985 (final)"
    /// with no mark, while the rate notes say of the same rate that it is not yet confirmed by accounting. COVERS: the year lines
    /// FxYearSplit.Lines builds, marked for a year exactly when FxRates.YearNote marks that year's rate (the entered final 1.3985; a
    /// 2025 rate the accountants give; the configured rate before the tables are set up); the amounts and the other lines, by value;
    /// and, by source text, that the three windows take their text from that one builder. DOES NOT COVER: what the windows draw (the
    /// layout tests draw the client detail), the closing "In the total shown" line (the position year's rate, 2026 today), or a text
    /// that names the 2025 rate without going through YearNote or the split. A same-class fault it would NOT catch: a fourth window
    /// that formats the years itself from FxYearSplit.Years.</summary>
    [Fact]
    public void LastLook1_TheSplitByYear_MarksTheRateAccountingHasNotConfirmed_AndChangesNoFigure()
    {
        var years = new[] { (2025, 50_000m), (2026, 10_000m) };
        var entered = LastLookRates(new FxYearFinalRate(2025, 1.3985m, "migration 017"));
        var split = FxYearSplit.Build(entered, years)!;
        var lines = split.Lines();

        Assert.Equal("2025: USD 50,000.00 x 1.3985 (final, worked out from the accounting team's 2025 figures, not yet confirmed by accounting) = CAD 69,925.00", lines[1]);
        Assert.Contains($"({(split.Years[0].IsProvisional ? "provisional" : "final")}, {FinancialCaveats.UsRateAwaitingShort})", lines[1], StringComparison.Ordinal);
        // Words only: the year's figures, the sum and the closing line are what they were.
        Assert.Equal((2025, 50_000m, 1.3985m, false, 69_925.00m), (split.Years[0].Year, split.Years[0].Usd, split.Years[0].Rate, split.Years[0].IsProvisional, split.Years[0].Cad));
        Assert.Equal("2026: USD 10,000.00 x 1.39 (provisional: 1 daily rate to 21 Dec 2026) = CAD 13,900.00", lines[2]);
        Assert.Equal("Sum of the years: USD 60,000.00 = CAD 83,825.00", lines[3]);
        Assert.Equal("Difference from converting the whole at this year's rate: CAD -425.00", lines[4]);
        Assert.Equal("In the total shown: USD 60,000.00 x 1.39, the 2026 rate (provisional: 1 daily rate to 21 Dec 2026) = CAD 83,400.00", lines[5]);
        Assert.Equal(1, lines.Count(l => l.Contains(FinancialCaveats.UsRateAwaitingShort, StringComparison.Ordinal)));

        // The same condition as the rate notes: a year's line carries the mark exactly when YearNote marks that year's rate.
        var given = LastLookRates(new FxYearFinalRate(2025, 1.397762m, "ilalonde"));
        var notSetUp = FxRates.NotRead(FxConfiguredRates.From(new FinancialsOptions { UsdToCadRateByYear = "2025:1.3985,2026:1.378457" }), new DateOnly(2026, 12, 22), "The US dollar rate tables are not set up yet.");
        var marked = 0;
        foreach (var (fx, use) in new[] { (entered, FxConfiguredUse.Billed), (given, FxConfiguredUse.Billed), (notSetUp, FxConfiguredUse.ByYear) })
            foreach (var (line, year) in FxYearSplit.Build(fx, years, use)!.Lines().Skip(1).Take(2).Zip(new[] { 2025, 2026 }))
            {
                var note = FxRates.YearNote(fx.ForYear(year, use)).Contains(FinancialCaveats.UsRateAwaitingShort, StringComparison.Ordinal);
                Assert.True(note == line.Contains(FinancialCaveats.UsRateAwaitingShort, StringComparison.Ordinal), $"the rate note {(note ? "marks" : "does not mark")} {year}, and the split line reads: {line}");
                if (note) marked++;
            }
        Assert.Equal(1, marked);   // the entered 1.3985 only: this comparison is not two blanks agreeing
        Assert.Equal(1.3985m, notSetUp.ForYear(2025, FxConfiguredUse.ByYear).Rate);   // the same year and rate, configured: provisional, no mark

        // One place builds the lines, and the three windows show its text.
        Assert.Contains("return split?.ToText() ?? \"\";", Src("Kor.Operations.App", "Financials", "FinancialsService.cs"), StringComparison.Ordinal);
        foreach (var window in new[] { "MetricDetailWindow.xaml.cs", "ProjectFinancialDetailWindow.xaml.cs", "FinancialsViewModel.cs" })
            Assert.Contains("BilledSplitTextAsync(", Src("Kor.Operations.App", "Financials", window), StringComparison.Ordinal);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.Financials;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Row 10707, step 6: the small faults a reader of Analytics, Staff Utilization and the Overview's totals strip took for errors
/// (faults 18 to 20 of the look of 23 Dec; fault 21, the workbook, is in WordsAndLabelsRow10571Tests, Item9). COMPARES: the words
/// the real windows draw on made-up rows, the room a heading and a name have, and the scale the totals strip is drawn at; each
/// window is also written as a picture (%TEMP%\kor-small-faults) to be looked at. DOES NOT COMPARE: any figure with Deltek, or a
/// colour other than the ones named. A same-class fault it would NOT catch: a new column, on a view not drawn here, that writes "$-1".
/// Final6 (23 Dec 2026): the percents of the over-budget, budget burn and delivery-risk lists of a KPI's detail, on the row and in the
/// copied text, on made-up rows. It does NOT read the trend, Analytics or Staff percents. The summary lines above those lists (burn of
/// listed projects, firmwide utilization) are read by Look2_Item9b.
/// </summary>
public sealed class SmallFaultsRow10707Tests
{
    /// <summary>What is drawn under <paramref name="root"/>, collapsed parts left out; ThirdReviewPackage6Tests reads it too.</summary>
    internal static IEnumerable<DependencyObject> Under(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            yield return child;
            foreach (var below in Under(child)) yield return below;
        }
    }

    private static string TextOf(TextBlock t) => new TextRange(t.ContentStart, t.ContentEnd).Text;
    private static List<string> Words(Window w) => Under((DependencyObject)w.Content).OfType<TextBlock>().Select(TextOf).ToList();

    private static void Draw(Window window, string name, int width = 1900)
        => InspectionsWindowRenderTests.Render(window, new Size(width, 1000),
            Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-small-faults")).FullName, name + ".png"));

    // ── Item 1, Analytics ───────────────────────────────────────────────────────────────────────

    private const string LongName = "Wilhelmina Montgomery";   // made up, as long as the names that were cut

    private static List<HistoricalProjectRow> Jobs()
    {
        var opened = new DateTime(2025, 1, 1);
        var jobs = Enumerable.Range(0, 1200).Select(i => new HistoricalProjectRow
        {
            Wbs1 = $"4{i:0000}-01", Name = $"Made-up job {i}", Status = "D", Fee = 1000, EngHrs = 4, OpenDate = opened,
        }).ToList();
        jobs.Add(new HistoricalProjectRow { Wbs1 = "50001-01", Name = "Made-up loss", Pm = LongName, DraftingManager = "Drafter One", Status = "I", Fee = 10_000, FeeBilled = 10_000, EngHrs = 40, SubCost = 11_234, Phase = "4.CD", ConstructionType = "Woodframe", OpenDate = opened });
        jobs.Add(new HistoricalProjectRow { Wbs1 = "50002-01", Name = "Made-up running job", Pm = "Manager Two", DraftingManager = "Drafter One", Status = "A", Fee = 90_000, EngHrs = 300, OpenDate = opened });
        jobs.AddRange(Enumerable.Range(0, 1300).Select(i => new HistoricalProjectRow { Wbs1 = $"6{i:0000}-01", Name = "No hours", Status = "A" }));   // hidden by the Data filter
        return jobs;
    }

    private static void Analytics(Action<HistoricalAnalyticsWindow, HistoricalAnalyticsViewModel> body) => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var window = new HistoricalAnalyticsWindow(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" });
        var vm = (HistoricalAnalyticsViewModel)window.DataContext;
        vm.SetRows(Jobs());
        body(window, vm);
    });

    [Fact]
    public void Item1_TheCounts_HaveTheirCommas_AndTheRowWithNoManagerIsSaid() => Analytics((window, vm) =>
    {
        Draw(window, "analytics-projects");
        var words = Words(window);
        Assert.Contains(words, t => t.StartsWith("1,202 projects ·", StringComparison.Ordinal));
        Assert.Contains("1,300 projects hidden by filter", words);
        foreach (var (view, unit, people) in new[] { ("PM Summary", "PMs", 2), ("DM Summary", "DMs", 1) })
        {
            vm.ViewMode = view;
            Draw(window, "analytics-" + unit);
            words = Words(window);
            Assert.Contains(words, t => t.StartsWith($"{people} {unit}, and 1 row for jobs with no manager named ·", StringComparison.Ordinal));
            Assert.Contains("1,200", words);   // the "#" column
            Assert.DoesNotContain("1200", words);
        }
        // With a manager on every job there is no such row, and nothing is said of one.
        vm.SetRows(Jobs().Where(j => j.Pm.Length > 0).ToList());
        vm.ViewMode = "PM Summary";
        Assert.Equal((2, "PMs ·"), (vm.KpiCount, vm.KpiCountUnit));
        vm.ViewMode = "Projects";
        Assert.Equal("projects ·", vm.KpiCountUnit);
    });

    /// <summary>Every column of a count in the window's tables is written with its comma, the two "Sample" columns too.</summary>
    [Fact]
    public void Item1_EveryCountColumn_HasTheCommaFormat() => Analytics((window, _) =>
    {
        Draw(window, "analytics-projects");
        var counts = typeof(HistoricalAnalyticsWindow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(f => f.GetValue(window)).OfType<DataGrid>().SelectMany(g => g.Columns).OfType<DataGridTextColumn>().Select(c => c.Binding).OfType<System.Windows.Data.Binding>()   // a share or rate column binds its base too (3-14, third review)
            .Where(b => b.Path.Path is "ProjectCount" or "ClosedProjectCount").ToList();
        Assert.Equal(2, counts.Count(b => b.Path.Path == "ClosedProjectCount"));
        Assert.All(counts, b => Assert.Equal("{0:N0}", b.StringFormat));
    });

    /// <summary>The words follow the rows: a filter that takes the last job with no manager away takes the words with it.</summary>
    [Fact]
    public void Item1_TheWordsBesideTheCount_FollowTheFilter()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(Jobs());
        vm.ViewMode = "PM Summary";
        var told = new List<string>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.KpiCountUnit)) told.Add(vm.KpiCountUnit); };
        vm.SearchText = "Made-up loss";
        Assert.Equal("PMs ·", told.LastOrDefault());
    }

    [Fact]
    public void Item1_AJobsRow_SaysItsStatusInWords_ItsLossWithTheMinusFirst_AndItsManagersWholeName() => Analytics((window, vm) =>
    {
        vm.SearchText = "Made-up loss";
        Draw(window, "analytics-loss");
        var row = Assert.Single(vm.Rows);
        Assert.Equal(-1_234, row.Margin, 6);   // the figure itself
        var grid = Under((DependencyObject)window.Content).OfType<DataGrid>().First(g => g.Items.Contains(row));
        TextBlock Cell(string heading) => (TextBlock)grid.Columns.Single(c => (c.Header as string) == heading).GetCellContent(row);
        Assert.Equal("-$1,234", Cell("Profit").Text);
        Assert.Equal("Inactive", Cell("Status").Text);
        foreach (var heading in new[] { "PM", "Status" })
        {
            var cell = Cell(heading);
            var free = new TextBlock { Text = cell.Text, FontFamily = cell.FontFamily, FontSize = cell.FontSize, FontWeight = cell.FontWeight };
            free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(free.DesiredSize.Width <= cell.ActualWidth, $"{heading}: \"{cell.Text}\" needs {free.DesiredSize.Width:0} px and has {cell.ActualWidth:0}");
        }
        var words = Words(window);
        Assert.Contains("Supplier costs: $11,234", words);
        Assert.DoesNotContain(words, t => t.Contains(":$", StringComparison.Ordinal) || t.Contains("$-", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData("A", "Active")]
    [InlineData("active", "Active")]
    [InlineData(" i ", "Inactive")]
    [InlineData("D", "Dormant")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("X", "X")]   // a code that is not one of the three is shown as it is, not guessed
    public void Item1_AStatusCode_InWords(string? code, string words) => Assert.Equal(words, ProjectStatus.InWords(code));

    [Fact]
    public void Item1_ALabelThatHoldsNothing_IsNotDrawn() => Analytics((window, vm) =>
    {
        // Each label with its value is one text, "Phase: 4.CD"; the filter bar's own "PM:" has its box beside it and no space after. "Duration: " is not listed: it is always drawn,
        // with a dash of its own when the job has no dates.
        string[] Labels() => Words(window).Where(t => new[] { "PM: ", "DM: ", "Phase: ", "Status: ", "Type: ", "Category: ", "Drafting: " }.Any(l => t.StartsWith(l, StringComparison.Ordinal))).ToArray();
        vm.SelectedRow = vm.Rows.First(r => r.Wbs1 == "40000-01");
        Draw(window, "analytics-empty-labels");
        Assert.Equal(new[] { "Status: Dormant" }, Labels());
        vm.SelectedRow = vm.Rows.First(r => r.Wbs1 == "50001-01");
        Draw(window, "analytics-full-labels");
        Assert.Equal(new[] { "PM: " + LongName, "DM: Drafter One", "Phase: 4.CD", "Status: Inactive", "Type: Woodframe" }, Labels());
    });

    // ── Item 2, Staff Utilization ───────────────────────────────────────────────────────────────

    [Fact]
    public void Item2_NothingToMeasureAgainst_IsADashInNoColour_AMeasuredZeroStays_AndNoHeadingIsCut() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        StaffUtilizationRow Row(string id, double reg, double billable, bool entries) => StaffUtilizationRow.Build(StaffUtilizationPeriod.Weeks12, new DateTime(2026, 12, 21),
            id, "Person " + id, entries ? 37.5 : 0, entries ? 150 : 0, reg, 0, billable, 0, 1, entries ? 20_000 : 0, 0, entries);
        var (busy, none, noTime) = (Row("One", 450, 400, true), Row("Two", 450, 0, true), Row("Three", 0, 0, false));
        var window = new StaffUtilizationWindow(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" }, new FinancialsOptions());
        var grid = (DataGrid)window.FindName("UtilGrid");
        grid.ItemsSource = new[] { busy, none, noTime };
        Draw(window, "staff");

        // Every heading, its info icon included, ends inside its column.
        var headings = Under(grid).OfType<DataGridColumnHeader>().Where(h => h.Column is not null).ToList();
        Assert.Equal(grid.Columns.Count, headings.Count);
        var cut = (from h in headings
                   let name = string.Join(" ", Under(h).OfType<TextBlock>().Select(TextOf))
                   let right = Under(h).OfType<TextBlock>().Select(t => VisualTreeHelper.GetParent(t) is Border icon ? (FrameworkElement)icon : t)
                       .Max(p => p.TransformToAncestor(h).Transform(new Point(p.ActualWidth, 0)).X)
                   where right > h.ActualWidth
                   select $"{name} ends at {right:0} of {h.ActualWidth:0} px").ToList();
        Assert.Empty(cut);

        TextBlock Cell(string path, StaffUtilizationRow row) => (TextBlock)grid.Columns.OfType<DataGridTextColumn>()
            .Single(c => ((System.Windows.Data.Binding)c.Binding).Path.Path == path).GetCellContent(row);
        Color Colour(TextBlock t) => ((SolidColorBrush)t.Foreground).Color;
        var red = (Color)ColorConverter.ConvertFromString("#991B1B");
        Assert.Equal("—", Cell("CostPerBillableHr", none).Text);   // no billable hour to divide by
        foreach (var path in new[] { "CostPerBillableHr", "BillablePct", "UtilizationPct" })
        {
            Assert.Equal("—", Cell(path, noTime).Text);
            Assert.NotEqual(red, Colour(Cell(path, noTime)));
            Assert.NotEqual("—", Cell(path, busy).Text);
        }
        // 450 hours logged and none of them billable is measured, 0 of 450: it stays, in its colour.
        Assert.Equal((0.0).ToString("P0"), Cell("BillablePct", none).Text);
        Assert.Equal(red, Colour(Cell("BillablePct", none)));
    });

    // ── Item 4, the Overview's totals strip ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(1536)]
    [InlineData(1900)]
    public void Item4_TheTotalsStrip_IsDrawnAtItsFullSize_WithEveryFigure(int width) => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        // Made up, each as long as a real one.
        typeof(FinancialsViewModel).GetProperty("Headline", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(vm, new FinancialsHeadlineKpis
        {
            Projects = 777, WonProjects = 444, InPursuitProjects = 188, PromotionalProjects = 138, OverheadProjects = 7,
            TotalFees = 44_444_444, TotalFeeBilled = 22_222_000, TotalUnpostedFeeBilled = 222, TotalUnbilled = 22_222_222, PercentFeeUnbilled = 0.5,
            HoursSpent = 144_444.4, HoursBudgeted = 188_888.8, PercentHoursSpent = 0.76, HoursLeft = 77_777, HoursOver = 33_333,
            JobsWithHoursLeft = 188, JobsOverHours = 88, JobsWithNoBudget = 444, TeamDaysRemaining = 444.44, ProductionHeadcount = 22,
        });
        vm.SectionIndex = 0;
        var window = new FinancialsWindow(vm);
        Draw(window, $"overview-{width}", width);
        DependencyObject strip = Under((DependencyObject)window.Content).OfType<TextBlock>().Single(t => TextOf(t) == "Team-Days Remaining");
        while (strip is not Viewbox) strip = VisualTreeHelper.GetParent(strip);
        var drawn = Under(strip).OfType<TextBlock>().ToList();
        foreach (var words in new[] { "Money", "Hours", "Remaining work", "Projects, active in Deltek", "Total Fees (lifetime)", "Total Fee Billed (lifetime)", "Total Unbilled (lifetime)",
                     "% Fee Unbilled", "Hours Spent", "Hours Budgeted", "% Hours Spent", "Hours Left and Hours Over", "Team-Days Remaining",
                     "777", vm.Headline.ProjectsSplitText, vm.Headline.HoursLeftText, vm.Headline.HoursOverText, vm.Headline.HoursLeftOverNote, vm.Headline.TeamDaysText, vm.Headline.TeamDaysNote })
            Assert.Contains(words, drawn.Select(TextOf));
        Rect In(TextBlock t, Rect r) => t.TransformToAncestor((Visual)strip).TransformBounds(r);
        var scale = In(drawn[0], new Rect(0, 0, 100, 100)).Width / 100;   // one scale for the whole strip
        Assert.True(scale > 0.999, $"at {width} the strip is drawn at {scale:P0} of its size");
        // No figure lies over another.
        var boxes = drawn.Where(t => t.ActualWidth > 2 && t.ActualHeight > 2).Select(t => (Text: TextOf(t), Box: In(t, new Rect(1, 1, t.ActualWidth - 2, t.ActualHeight - 2)))).ToList();
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Box.IntersectsWith(boxes[j].Box), $"\"{boxes[i].Text}\" is drawn over \"{boxes[j].Text}\"");
    });

    // ── Row 10707, the last small faults (23 Dec 2026), item 6: the percents the layout work left ────────────────────────

    [Fact]
    public void Final6_TheOverBudgetBurnAndRiskLists_WriteAShareOfNothingAsADash_OnScreenAndCopied_AndNoMinusZero()
    {
        const string Dash = "\u2014";
        string P1(double v) => v.ToString("P1", CultureInfo.CurrentCulture);
        string Copied(MetricDetailVm vm, string job) => vm.ToClipboardText().Split('\n').Single(l => l.Contains(job, StringComparison.Ordinal)).TrimEnd();

        // Over budget: a job with no fee has no billed share; a share that rounds to nothing has no minus sign; a fee with nothing billed is a real 0%.
        var over = new MetricDetailVm(MetricKind.Kpi, "Projects Over Budget", "2", "", "", projectDrilldownRows: new[]
        {
            new KpiProjectDrilldownRow("31004-01", "Job with no fee", "Lee", 12, -0.0001, 0, 0, false, HasFee: false),
            new KpiProjectDrilldownRow("31005-01", "Job with a fee", "Lee", 12, 1.25, 0, 0.5, true),
        });
        var (noFee, fee) = (over.PagedProjectDrilldownRows.Single(r => r.Wbs1 == "31004-01"), over.PagedProjectDrilldownRows.Single(r => r.Wbs1 == "31005-01"));
        Assert.Equal((P1(0), Dash, Dash), (noFee.PercentEngUsedText, noFee.PercentBilledText, noFee.PercentBilledWithUnpostedText));
        Assert.Equal((P1(1.25), P1(0), P1(0.5)), (fee.PercentEngUsedText, fee.PercentBilledText, fee.PercentBilledWithUnpostedText));
        Assert.EndsWith($"| Eng used {P1(0)} | Billed incl. unposted {Dash} (posted {Dash})", Copied(over, "31004-01"), StringComparison.Ordinal);
        Assert.EndsWith($"| Eng used {P1(1.25)} | Billed incl. unposted {P1(0.5)} (posted {P1(0)})", Copied(over, "31005-01"), StringComparison.Ordinal);

        // Budget burn: the copied line says what the row on screen says.
        var burn = new MetricDetailVm(MetricKind.Alert, "Billing Lagging Burn", "", "", "", budgetBurnRows: new[]
        {
            new KpiBudgetBurnRow("31006-01", "No budget", "Lee", 40, 0, 0, -40),
            new KpiBudgetBurnRow("31007-01", "Budgeted", "Lee", 50, 100, 0.5, 50),
        });
        foreach (var row in burn.PagedBudgetBurnRows)
            Assert.Contains($"| Budget {row.EngBudgetText} | Used {row.PercentUsedText} |", Copied(burn, row.Wbs1), StringComparison.Ordinal);
        Assert.Contains($"| Budget {Dash} | Used {Dash} |", Copied(burn, "31006-01"), StringComparison.Ordinal);
        Assert.Contains($"| Budget {100.0.ToString("N1", CultureInfo.CurrentCulture)} | Used {P1(0.5)} |", Copied(burn, "31007-01"), StringComparison.Ordinal);

        // Delivery risk: the same.
        var risk = new MetricDetailVm(MetricKind.Kpi, "Delivery Risk", "", "", "", deliveryRiskRows: new[]
        {
            new KpiDeliveryRiskRow("31008-01", "No budget", "Lee", "No budget", "No budget", 0, 0),
            new KpiDeliveryRiskRow("31009-01", "Hardly started", "Lee", "High Confidence", "On budget", -0.0001, 300),
        });
        foreach (var row in risk.PagedDeliveryRiskRows)
            Assert.Contains($"| Engineering used {row.PercentUsedText} |", Copied(risk, row.Wbs1), StringComparison.Ordinal);
        Assert.Contains($"| Engineering used {Dash} |", Copied(risk, "31008-01"), StringComparison.Ordinal);
        Assert.Contains($"| Engineering used {P1(0)} |", Copied(risk, "31009-01"), StringComparison.Ordinal);
    }

    // ── Row 10707, the second look (23 Dec 2026), new 7: tooltips that hold nothing ─────────────────────────────────────

    /// <summary>The rows of the Analytics detail panel (a person's, a PM's, a fee band's), drawn by the window's own template: a row or an
    /// explanation card with nothing to say has no tooltip (an empty text is drawn by Windows as an empty box), and a row with a tooltip
    /// keeps it. COVERS the two elements of that template that carry a tooltip. NOT the other tooltips of the window, nor a popup.</summary>
    [Fact]
    public void Look2_Item8_ADetailRowWithNothingToSay_HasNoTooltip_AndOneWithATooltipKeepsIt() => Analytics((window, _) =>
    {
        var panel = (Panel)window.FindName("SummaryDetailContent");
        var template = panel.Children.OfType<ItemsControl>().First().ItemTemplate;
        var rows = new ItemsControl
        {
            ItemTemplate = template,
            ItemsSource = new[] { DetailMetric.Explanation("How the grade works: made-up words."), new DetailMetric("Made-up figure", "12"), new DetailMetric("Made-up figure with a note", "34", "Why it is 34.") },
        };
        var picture = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-small-faults")).FullName, "look2-item8-detail-rows.png");
        try { InspectionsWindowRenderTests.Render(new Window { Content = new Border { Child = rows, Background = Brushes.White, Padding = new Thickness(8) } }, new Size(460, 220), picture); }
        catch (Xunit.Sdk.TrueException) when (File.Exists(picture)) { }   // a picture this small is under the shared renderer's "not blank" floor
        var tips = Under(rows).OfType<FrameworkElement>().Where(e => e.ToolTip is not null).Select(e => e.ToolTip as string).ToList();
        Assert.Equal(new[] { "Why it is 34." }, tips);
    });

    // ── Row 10707, the second look (23 Dec 2026), 9: what the merge left ────────────────────────────────────────────────

    /// <summary>9a: the morning brief's line for an over-budget job with no fee says it has no billed share (it read "billed 0.0 %").
    /// COVERS that one line of MorningFacts, with and without a fee. NOT the other rows the brief writes.</summary>
    [Fact]
    public void Look2_Item9a_TheMorningBriefsOverBudgetLine_SaysAJobWithNoFeeHasNoBilledShare()
    {
        var write = typeof(Kor.MorningBrief.MorningFacts).GetMethod("ExecutiveRow", BindingFlags.NonPublic | BindingFlags.Static)!;
        string Line(KpiProjectDrilldownRow row) => (string)write.Invoke(null, new object[] { row })!;
        string P(double v) => v.ToString("P1", CultureInfo.InvariantCulture);

        var noFee = Line(new KpiProjectDrilldownRow("31004-01", "Job with no fee", "Lee", 12, 1.25, 0, 0, false, HasFee: false));
        Assert.EndsWith($"engineering used {P(1.25)}; no fee, so no billed share; unposted billing no.", noFee, StringComparison.Ordinal);
        Assert.DoesNotContain("billed " + P(0), noFee, StringComparison.Ordinal);
        var fee = Line(new KpiProjectDrilldownRow("31005-01", "Job with a fee", "Lee", 12, 1.25, 0, 0.5, true));
        Assert.EndsWith($"engineering used {P(1.25)}; billed {P(0)}, with unposted {P(0.5)}; unposted billing yes.", fee, StringComparison.Ordinal);
    }

    /// <summary>9b: the copied lines above the budget burn and utilization lists write a dash for a share of nothing (they read "0.0%"),
    /// and the Deltek proof's reader of those lines takes the dash as blank, as its independent side now does. COVERS the two lines on
    /// made-up rows and the app side's reader (keys "budget burn line share [%1]" / "Burn of listed projects" and "utilization line,
    /// share [%1]" / "Firmwide utilization"). NOT the independent side's arithmetic, which only a live run reads.</summary>
    [Fact]
    public void Look2_Item9b_TheCopiedSummaryLines_WriteAShareOfNothingAsADash_AndTheProofReadsItAsBlank()
    {
        const string Dash = "\u2014";
        string P1(double v) => v.ToString("P1", CultureInfo.CurrentCulture);
        string Burn(params KpiBudgetBurnRow[] rows) => new MetricDetailVm(MetricKind.Alert, "Billing Lagging Burn", "", "", "", budgetBurnRows: rows).BudgetBurnSummaryText;
        string Utilization(params KpiUtilizationRow[] rows) => new MetricDetailVm(MetricKind.Kpi, "Utilization", "", "", "", utilizationRows: rows).UtilizationSummaryText;

        var noBudget = Burn(new KpiBudgetBurnRow("31006-01", "No budget", "Lee", 40, 0, 0, -40));
        Assert.Equal($"Burn of listed projects {Dash} | Over budget projects {1:N0}", noBudget);
        Assert.Equal($"Burn of listed projects {P1(0.75)} | Over budget projects {0:N0}", Burn(new KpiBudgetBurnRow("31007-01", "Budgeted", "Lee", 75, 100, 0.75, 25)));
        Assert.Equal($"Burn of listed projects {P1(0)} | Over budget projects {0:N0}", Burn(new KpiBudgetBurnRow("31008-01", "Not started", "Lee", 0, 100, 0, 100)));   // a real zero stays

        var noHours = Utilization(new KpiUtilizationRow("31006-01", "No hours", "Lee", 0, 0, 0, 0));
        Assert.EndsWith($"| Firmwide utilization {Dash}", noHours, StringComparison.Ordinal);
        Assert.EndsWith($"| Firmwide utilization {P1(0.75)}", Utilization(new KpiUtilizationRow("31007-01", "Hours", "Lee", 30, 10, 40, 0.75)), StringComparison.Ordinal);

        // The proof's app side: a dash is a blank (NaN), not a zero and not a missing figure; the count beside it is still read.
        const string e = "2 Executive / Hot list / detail ";
        var f = new Kor.Operations.App.Tests.Financials.DeltekProof.Figures();
        Kor.Operations.App.Tests.Financials.DeltekProof.AppFigures.BurnLine(f, e, noBudget);
        Assert.True(double.IsNaN(f.Groups[e + "budget burn line share [%1]"]["Burn of listed projects"]));
        Assert.Equal(1, f.Groups[e + "budget burn line [n]"]["Over budget projects"]);
        var parts = typeof(Kor.Operations.App.Tests.Financials.DeltekProof.AppFigures).GetMethod("Parts", BindingFlags.NonPublic | BindingFlags.Static)!;
        var read = ((IEnumerable<(string Name, double? Value)>)parts.Invoke(null, new object[] { noHours.Replace(" hrs", "", StringComparison.Ordinal), '|' })!).ToDictionary(x => x.Name, x => x.Value);
        Assert.Equal(3, read.Count);
        Assert.Null(read["Firmwide utilization"]);
        Assert.Equal(0.0, read["Billable"]);
    }

    // ── Row 10707, the second look (23 Dec 2026), fault 14: the workbooks ───────────────────────────────────────────────

    /// <summary>The Overview workbook and the PM Capacity workbook, engineering and drafting sheets: a job with no budget has a dash under
    /// the budget (it read 0.0 beside "no budget") and a job with no fee a dash under % Billed (it read 0.0%). COVERS those two cells of
    /// the four sheets, that a dash cell is text while a budget and the Overview's share stay numbers, and that a job with a fee and
    /// nothing billed keeps its zero. NOT the PM group and meeting sheets' own % Billed (text before this), nor the sheets' other columns.
    /// Would miss a dash written by a number format over a real zero on a sheet this does not open.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Look2_Item1_TheWorkbooks_WriteADashForNoBudgetAndForNoFee_AndKeepEveryRealNumberANumber(bool engineering)
    {
        const string Dash = "\u2014";
        FinancialsProjectRow Job(string wbs1, double fee, double billed, double budget) => new()
        {
            Wbs1 = wbs1, Name = "Job " + wbs1, Pm = "Lee", Phase = "CD", Fee = fee, FeeBilled = billed,
            EngBudget = budget, EngHrs = 10, DraftBudget = budget, DraftHrs = 10,
        };
        var jobs = new[] { Job("31001-01", 0, 0, 0), Job("31002-01", 100_000, 0, 100), Job("31003-01", 100_000, 40_000, 100) };
        var eng = engineering ? jobs.Select(UtilizationRow.FromProject).ToList() : null;
        var draft = engineering ? null : jobs.Select(DraftUtilizationRow.FromProject).ToList();
        Assert.Equal(0, engineering ? eng![0].Fee : draft![0].Fee);

        var dir = Directory.CreateTempSubdirectory("look2-item1-").FullName;
        try
        {
            var (overview, capacity) = (Path.Combine(dir, "overview.xlsx"), Path.Combine(dir, "capacity.xlsx"));
            FinancialsWindow.WriteUtilizationWorkbook(overview, eng, draft, 1.36, "Basis.");
            PmToolsExportService.ExportUtilization(capacity, engineering ? "Engineering" : "Drafting", engineering, eng, draft, 1.36, "Basis.");

            foreach (var (path, numericShare) in new[] { (overview, true), (capacity, false) })
            {
                using var wb = new ClosedXML.Excel.XLWorkbook(path);
                var ws = wb.Worksheet(1);
                ClosedXML.Excel.IXLCell Cell(string wbs1, string header)
                    => ws.Cell(ws.CellsUsed().Single(c => c.GetString() == wbs1).Address.RowNumber,
                               ws.Row(3).CellsUsed().Single(c => c.GetString() == header).Address.ColumnNumber);
                var budget = engineering ? "Eng Budget" : "Draft Budget";

                // No budget, no fee: a dash, held as text (a sum leaves it out, a sort puts it after the numbers).
                foreach (var header in new[] { budget, "% Billed" })
                {
                    Assert.Equal(Dash, Cell("31001-01", header).GetString());
                    Assert.Equal(ClosedXML.Excel.XLDataType.Text, Cell("31001-01", header).DataType);
                }

                // A budget is still a number; a fee with nothing billed is still a zero, not a dash.
                foreach (var wbs1 in new[] { "31002-01", "31003-01" })
                {
                    Assert.Equal(ClosedXML.Excel.XLDataType.Number, Cell(wbs1, budget).DataType);
                    Assert.Equal(100, Cell(wbs1, budget).GetDouble(), 6);
                }
                if (numericShare)
                {
                    Assert.Equal(ClosedXML.Excel.XLDataType.Number, Cell("31002-01", "% Billed").DataType);
                    Assert.Equal(0, Cell("31002-01", "% Billed").GetDouble(), 6);
                    Assert.Equal(0.4, Cell("31003-01", "% Billed").GetDouble(), 6);
                }
                else
                {
                    Assert.Equal(0.0.ToString("P0", CultureInfo.CurrentCulture), Cell("31002-01", "% Billed").GetString());
                    Assert.Equal(0.4.ToString("P0", CultureInfo.CurrentCulture), Cell("31003-01", "% Billed").GetString());
                }
            }
        }
        finally { Directory.Delete(dir, true); }
    }
}

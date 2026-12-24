#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10373 (Ian 20 Dec, #157098): the Historical window is called "Analytics &amp; Insights" wherever a person sees it,
/// and the Financials Overview bar was rebuilt as cards (which projects, budget assumptions, the views, the windows of their own).
///
/// WHAT IT COVERS: the window title, the Help title, the launcher card, the Ask provider name and the KPI Dictionary category
/// say "Analytics &amp; Insights" and none of them says "Historical"; the 16 handlers the old bar wired (a hand list) are each wired
/// exactly once, and every *_Click handler in FinancialsWindow.xaml.cs (read from the file) is wired at least once; the rates,
/// the method and the scope still bind to the same view-model properties; the rate explanation keeps its method detail and no
/// longer says most budgets are peer-based (Target Rate is the default); each of the 10 totals sits in the column span of its
/// heading (Money / Hours / Remaining work), read from the XAML.
/// WHAT IT DOES NOT COVER: how the bar looks or whether it clips (that is the look in the running app); that a click does what
/// it did (the handlers are unchanged code, not exercised here); a handler wired twice that is not in the hand list; the BD
/// "Historical RFPs" screens, which mean old RFPs and keep their name. A same-class fault it would NOT catch: a new screen that
/// opens this window under the old name from somewhere other than the Financials window.
/// </summary>
public sealed class OverviewBarAndAnalyticsNameTests
{
    private const string Name = "Analytics &amp; Insights";

    [Fact]
    public void The_window_is_called_Analytics_and_Insights_wherever_a_person_sees_it()
    {
        var window = Read("PMTools", "HistoricalAnalyticsWindow.xaml");
        var help = Read("PMTools", "HistoricalAnalyticsHelpWindow.xaml");
        var vm = Read("PMTools", "HistoricalAnalyticsViewModel.cs");
        var definitions = Read("Financials", Path.Combine("MetricDefinitions", "Definitions.Historical.cs"));
        var financials = Read("Financials", "FinancialsWindow.xaml");

        Assert.Contains($"Title=\"KOR Operations — {Name}\"", window, StringComparison.Ordinal);
        Assert.Contains($"Title=\"{Name} — How It Works\"", help, StringComparison.Ordinal);
        Assert.Contains("ProviderName => \"Analytics & Insights\";", vm, StringComparison.Ordinal);
        Assert.Contains($"Text=\"{Name} ↗\"", financials, StringComparison.Ordinal);

        Assert.DoesNotContain("Category = \"Historical\"", definitions, StringComparison.Ordinal);
        Assert.Equal(
            Regex.Matches(definitions, @"Category = ""[^""]*""").Count,
            Regex.Matches(definitions, @"Category = ""Analytics & Insights""").Count);

        foreach (var text in new[] { window, help, financials })
            Assert.DoesNotMatch(@"(Title|Content|Text|ToolTip)=""[^""]*Historical (Project )?Analytics", text);
        Assert.DoesNotContain("Content=\"Historical\"", financials, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ScopeWatchlist_Click")]
    [InlineData("ScopeAllActive_Click")]
    [InlineData("RecalculateBtn_Click")]
    [InlineData("ShowCommandCenter_Click")]
    [InlineData("ShowExecutiveSummary_Click")]
    [InlineData("PnLReportBtn_Click")]
    [InlineData("ShowPartnerFinancials_Click")]
    [InlineData("ShowClients_Click")]
    [InlineData("ShowForecast_Click")]
    [InlineData("StaffUtilizationBtn_Click")]
    [InlineData("HistoricalAnalyticsBtn_Click")]
    [InlineData("CollectionsBtn_Click")]
    [InlineData("RefreshBtn_Click")]
    [InlineData("CloseBtn_Click")]
    [InlineData("MetricDictionaryBtn_Click")]
    [InlineData("DumpDeltekSchemaBtn_Click")]
    public void Every_handler_of_the_old_bar_is_wired_once(string handler)
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");
        Assert.Single(Regex.Matches(financials, $@"Click=""{handler}"""));
    }

    /// <summary>
    /// D99 (Codex 20 Dec): a button can keep its name and its Click and still be hidden, which every check above passes.
    /// COVERS: the element that wires each of these handlers carries no literal Visibility Collapsed/Hidden and no literal
    /// IsEnabled False on its own tag. DOES NOT COVER: a hide by binding, style, trigger or code-behind, or a collapsed
    /// parent (that needs the rendered window's automation peers - ledger NEEDS). Dump Deltek Schema is left out on
    /// purpose: it is collapsed in the XAML and shown only to admins. A same-class fault it would NOT catch: a launcher
    /// moved inside a panel whose Visibility is bound to a flag that is never true.
    /// </summary>
    [Theory]
    [InlineData("ScopeWatchlist_Click")]
    [InlineData("ScopeAllActive_Click")]
    [InlineData("RecalculateBtn_Click")]
    [InlineData("ShowCommandCenter_Click")]
    [InlineData("ShowExecutiveSummary_Click")]
    [InlineData("PnLReportBtn_Click")]
    [InlineData("ShowPartnerFinancials_Click")]
    [InlineData("ShowClients_Click")]
    [InlineData("ShowForecast_Click")]
    [InlineData("StaffUtilizationBtn_Click")]
    [InlineData("HistoricalAnalyticsBtn_Click")]
    [InlineData("CollectionsBtn_Click")]
    [InlineData("RefreshBtn_Click")]
    [InlineData("CloseBtn_Click")]
    [InlineData("MetricDictionaryBtn_Click")]
    public void D99_No_launcher_is_hidden_or_disabled_by_a_literal_attribute(string handler)
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");
        Assert.Equal("", LiteralHide(financials, handler));
        Assert.Equal("", HiddenAbove(financials, handler));   // D99 (third review, 23 Dec): a collapsed panel around it hides it as well
    }

    [Theory]
    [InlineData("<Grid Visibility=\"Collapsed\"><StackPanel><Button Click=\"X_Click\"/></StackPanel></Grid>", "Grid Visibility=Collapsed")]
    [InlineData("<Grid><StackPanel IsEnabled=\"False\"><Button Click=\"X_Click\"/></StackPanel></Grid>", "StackPanel IsEnabled=False")]
    [InlineData("<Grid><StackPanel Visibility=\"Collapsed\"/><Button Click=\"X_Click\"/></Grid>", "")]
    [InlineData("<Grid Visibility=\"{Binding Shown}\"><Button Click=\"X_Click\"/></Grid>", "")]
    [InlineData("<Grid/>", "no launcher")]
    public void D99_The_parent_check_sees_a_panel_hidden_around_the_launcher(string xaml, string expected)
        => Assert.Equal(expected, HiddenAbove(xaml, "X_Click"));

    /// <summary>The literal hide on any element around the tag that wires <paramref name="handler"/>, or "". It reads attributes only:
    /// a panel hidden by its Style, by a binding or by code is NOT seen, nor one of zero size.</summary>
    private static string HiddenAbove(string xaml, string handler)
    {
        var launcher = System.Xml.Linq.XDocument.Parse(xaml).Descendants().FirstOrDefault(e => (string?)e.Attribute("Click") == handler);
        if (launcher is null) return "no launcher";
        return launcher.Ancestors().SelectMany(e => e.Attributes()
                .Where(a => (a.Name.LocalName == "Visibility" && a.Value is "Collapsed" or "Hidden") || (a.Name.LocalName == "IsEnabled" && a.Value == "False"))
                .Select(a => $"{e.Name.LocalName} {a.Name.LocalName}={a.Value}"))
            .FirstOrDefault() ?? "";
    }

    [Theory]
    [InlineData("<Button Content=\"Go\" Click=\"X_Click\" Visibility=\"Collapsed\"/>", "Visibility=\"Collapsed\"")]
    [InlineData("<Button Visibility=\"Hidden\"\n   Click=\"X_Click\">", "Visibility=\"Hidden\"")]
    [InlineData("<MenuItem Header=\"Go\" IsEnabled=\"False\" Click=\"X_Click\"/>", "IsEnabled=\"False\"")]
    [InlineData("<Button Click=\"X_Click\" Visibility=\"{Binding Shown}\"/>", "")]
    [InlineData("<Button Click=\"X_Click\"/>\n<Button Click=\"Y_Click\" Visibility=\"Collapsed\"/>", "")]
    public void D99_The_literal_hide_detector_reads_only_the_handlers_own_tag(string xaml, string expected)
        => Assert.Equal(expected, LiteralHide(xaml, "X_Click"));

    /// <summary>The literal hide on the tag that wires <paramref name="handler"/>, or "" if none (or no such tag).</summary>
    private static string LiteralHide(string xaml, string handler)
    {
        var tag = Regex.Match(xaml, $@"<\w+\b[^<>]*\bClick=""{Regex.Escape(handler)}""[^<>]*>");
        if (!tag.Success) return "";
        var hide = Regex.Match(tag.Value, @"Visibility=""(Collapsed|Hidden)""|IsEnabled=""False""");
        return hide.Success ? hide.Value : "";
    }

    [Fact]
    public void Every_click_handler_in_the_code_behind_is_wired_in_the_window()
    {
        // Read from the code-behind, not a hand list: a handler the rebuild dropped from the XAML fails here even if
        // nobody thought to name it above.
        var financials = Read("Financials", "FinancialsWindow.xaml");
        var codeBehind = Read("Financials", "FinancialsWindow.xaml.cs");
        var handlers = Regex.Matches(codeBehind, @"void (\w+_Click)\(object sender, RoutedEventArgs e\)")
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(handlers);
        var unwired = handlers.Where(h => !financials.Contains($"Click=\"{h}\"", StringComparison.Ordinal)).ToList();
        Assert.True(unwired.Count == 0, "Handlers in FinancialsWindow.xaml.cs no control calls: " + string.Join(", ", unwired));
    }

    [Fact]
    public void The_budget_assumptions_bind_the_same_numbers_and_keep_the_explanation()
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");

        foreach (var binding in new[]
                 {
                     "{Binding EngRate, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0.##}}",
                     "{Binding DraftRate, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0.##}}",
                     "{Binding TargetBilling, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0.##}}",
                     "{Binding CombinedRate, Mode=OneWay, StringFormat={}{0:0.##}}",
                     "IsChecked=\"{Binding IsPeerBudgetMode}\"",
                     "IsChecked=\"{Binding IsTargetRateBudgetMode}\"",
                     "Tag=\"{Binding IsWatchlistOnly}\"",
                     "Tag=\"{Binding IsAllActive}\"",
                 })
            Assert.Single(Regex.Matches(financials, Regex.Escape(binding)));

        // Row 10464: the peer fee band read ±50% (the estimator uses ±15%, then ±30%), and the split and the target were stated
        // as fixed figures although both come from the boxes.
        // The rate explanation that was the bar's tooltip: its method detail kept, its "most projects use peer-based"
        // corrected, because Target Rate is the default (FinancialsViewModel._useTargetRateBudget = true) and under it the
        // formula sets every budget (FinancialsService: "Target Rate mode: formula for everything").
        Assert.Contains("the median hours of 3 or more similar closed projects with fee within ±15% (±30% when fewer than 3 are found) and 50+ hours, best match on construction type, category and phase, the 8 closest in fee.", financials, StringComparison.Ordinal);
        Assert.Contains("(Fee / Target) × (Combined / Rate). Used for every project under Target Rate (the default), and under Peer-based only when fewer than 3 peers are found.", financials, StringComparison.Ordinal);
        Assert.Contains("the engineering and drafting rates set how they are split (474 and 655 give 58% / 42%). The target is a setting you choose, not a measured figure.", financials, StringComparison.Ordinal);
        Assert.DoesNotContain("Most projects use peer-based estimates", financials, StringComparison.Ordinal);
        Assert.DoesNotContain("Most budgets come from", financials, StringComparison.Ordinal);

        // Closed until asked for: the panel shows only while the Budget assumptions button is pressed.
        Assert.Contains("Visibility=\"{Binding IsChecked, ElementName=BudgetAssumptionsToggle, Converter={StaticResource BoolToVis}}\"", financials, StringComparison.Ordinal);
    }

    [Fact]
    public void The_totals_sit_under_Money_Hours_and_Remaining_work()
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");
        foreach (var heading in new[] { "Money", "Hours", "Remaining work" })
            Assert.Single(Regex.Matches(financials, $@"<TextBlock Text=""{heading}"" FontWeight=""Bold"""));
        Assert.Equal(10, Regex.Matches(financials, @"<StackPanel Grid.Row=""[13]"" Grid.Column=""\d"" Margin=""0,0,(18|28|0),0"">").Count);

        // Each heading's span, read from the XAML, and the figure each cell shows: every figure sits under its heading.
        (int Row, int Start, int End) Span(string heading)
        {
            var m = Regex.Match(financials, $@"<Border Grid.Row=""(\d)"" Grid.Column=""(\d)"" Grid.ColumnSpan=""(\d)""[^>]*>\s*<TextBlock Text=""{heading}""");
            Assert.True(m.Success, $"no heading {heading}");
            int At(int group) => int.Parse(m.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
            return (At(1), At(2), At(2) + At(3) - 1);
        }
        var cells = Regex.Matches(financials, @"<StackPanel Grid.Row=""([13])"" Grid.Column=""(\d)""(?:(?!<StackPanel Grid.Row=""[13]"").)*?\{Binding Headline\.(\w+)", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[3].Value, m => (Row: int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), Column: int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(10, cells.Count);
        Assert.Equal((1, 0), cells["Projects"]);
        foreach (var (heading, figures) in new[]
                 {
                     ("Money", new[] { "TotalFees", "TotalFeeBilledWithUnposted", "TotalUnbilled", "PercentFeeUnbilledText" }),
                     ("Hours", new[] { "HoursSpent", "HoursBudgeted", "PercentHoursSpentText" }),
                     ("Remaining work", new[] { "HoursLeftText", "TeamDaysText" }),   // A11, A6: the two hours figures and team-days at the counted headcount
                 })
        {
            var (row, start, end) = Span(heading);   // row 10707: the strip is two rows, each with its headings over it
            foreach (var figure in figures)
            {
                Assert.True(cells.ContainsKey(figure), $"no cell shows Headline.{figure}");
                Assert.Equal(row + 1, cells[figure].Row);
                Assert.InRange(cells[figure].Column, start, end);
            }
        }
    }

    private static string Read(string folder, string file)
        => File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.App", folder, file));

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "Kor.Operations.App")))
            dir = Directory.GetParent(dir)?.FullName ?? throw new DirectoryNotFoundException("Could not find repo root.");
        return dir;
    }
}

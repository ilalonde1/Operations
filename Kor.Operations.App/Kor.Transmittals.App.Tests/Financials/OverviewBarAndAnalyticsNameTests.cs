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
/// say "Analytics &amp; Insights" and none of them says "Historical"; every click handler the old bar wired is wired exactly once
/// in the new one (a card lost or doubled in the rebuild fails here); the rates, the method and the scope still bind to the
/// same view-model properties; the rate explanation is kept word for word.
/// WHAT IT DOES NOT COVER: how the bar looks or whether it clips (that is the look in the running app); that a click does what
/// it did (the handlers are unchanged code, not exercised here); the BD "Historical RFPs" screens, which mean old RFPs and keep
/// their name. A same-class fault it would NOT catch: a new screen that opens this window under the old name from somewhere
/// other than the Financials window.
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

    [Fact]
    public void The_budget_assumptions_bind_the_same_numbers_and_keep_the_explanation()
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");

        foreach (var binding in new[]
                 {
                     "{Binding EngRate, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0}}",
                     "{Binding DraftRate, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0}}",
                     "{Binding TargetBilling, UpdateSourceTrigger=LostFocus, StringFormat={}{0:0}}",
                     "{Binding CombinedRate, Mode=OneWay, StringFormat={}{0:0}}",
                     "IsChecked=\"{Binding IsPeerBudgetMode}\"",
                     "IsChecked=\"{Binding IsTargetRateBudgetMode}\"",
                     "Tag=\"{Binding IsWatchlistOnly}\"",
                     "Tag=\"{Binding IsAllActive}\"",
                 })
            Assert.Single(Regex.Matches(financials, Regex.Escape(binding)));

        // The rate explanation that was the bar's tooltip, kept word for word.
        Assert.Contains("Peer-based — median hours from similar completed projects (fee ±50%, same construction type/phase, 50+ hrs, top 8 by fee proximity).", financials, StringComparison.Ordinal);
        Assert.Contains("Formula — (Fee / Target) × (Combined / Rate). Only used when fewer than 3 peers found.", financials, StringComparison.Ordinal);
        Assert.Contains("These rates only affect the formula fallback. Most projects use peer-based estimates. Eng/Draft rates control the 58%/42% split. Target = portfolio median $/hr.", financials, StringComparison.Ordinal);
        Assert.Contains("Affects formula fallback budgets only; peer-based budgets continue to use matched historical projects.", financials, StringComparison.Ordinal);

        // Closed until asked for: the panel shows only while the Budget assumptions button is pressed.
        Assert.Contains("Visibility=\"{Binding IsChecked, ElementName=BudgetAssumptionsToggle, Converter={StaticResource BoolToVis}}\"", financials, StringComparison.Ordinal);
    }

    [Fact]
    public void The_totals_sit_under_Money_Hours_and_Remaining_work()
    {
        var financials = Read("Financials", "FinancialsWindow.xaml");
        foreach (var heading in new[] { "Money", "Hours", "Remaining work" })
            Assert.Single(Regex.Matches(financials, $@"<TextBlock Text=""{heading}"" FontWeight=""Bold"""));
        Assert.Equal(10, Regex.Matches(financials, @"<StackPanel Grid.Row=""1"" Grid.Column=""\d"" Margin=""0,0,(18|28|0),0"">").Count);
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

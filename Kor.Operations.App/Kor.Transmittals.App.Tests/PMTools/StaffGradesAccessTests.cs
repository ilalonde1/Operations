#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>Ian 24 Dec 2026 (#161023): staff grades have an access list of their own, apart from Financials. Today it holds the same three.
/// COVERS: the view card, the view set by code, the jobs managed grade in the PM and DM details, working out and saving a grade, the shipped list.
/// DOES NOT COVER: the MCP server's own grade tools. A same-class fault it would NOT catch: a new screen that shows a grade and does not ask.</summary>
public sealed class StaffGradesAccessTests
{
    private static string Source(string relative, [CallerFilePath] string here = "")
        => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void WithoutAccess_ThereIsNoGradeView_AndNoWayIntoIt()
    {
        var with = new HistoricalAnalyticsViewModel();
        Assert.Contains(with.ViewCards, c => c.Name == HistoricalAnalyticsViewModel.PerformanceSummaryView);

        var without = new HistoricalAnalyticsViewModel(canSeeStaffGrades: false);
        Assert.Equal(with.ViewCards.Count - 1, without.ViewCards.Count);
        Assert.DoesNotContain(without.ViewCards, c => c.Name == HistoricalAnalyticsViewModel.PerformanceSummaryView);
        var before = without.ViewMode;
        without.ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView;
        Assert.Equal(before, without.ViewMode);
        Assert.False(without.IsPerformanceSummaryView);
    }

    [Theory]
    [InlineData("Project Manager")]
    [InlineData("Drafting Manager")]
    public void WithoutAccess_AManagersDetailsHaveNoGrade_AndKeepTheRest(string role)
    {
        var row = new PmPerformanceSummaryRow { ProjectCount = 3, TotalFee = 1000 };
        static string[] Labels(HistoricalAnalyticsViewModel vm) => vm.DetailMetrics.Select(m => m.Label).ToArray();
        var with = new HistoricalAnalyticsViewModel();
        with.SetPmSummaryDetail(row, role);
        var without = new HistoricalAnalyticsViewModel(canSeeStaffGrades: false);
        without.SetPmSummaryDetail(row, role);

        Assert.Contains(Labels(with), l => l.Contains("GRADE", StringComparison.Ordinal));
        Assert.DoesNotContain(Labels(without), l => l.Contains("GRADE", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Delivery Health", Labels(without));
        Assert.Contains("Supplier Costs", Labels(without));
        Assert.Contains("Repeat Rate", Labels(without));
    }

    [Fact]
    public void TheShippedList_IsIanJimAndJohn_AndTheWindowAsks()
    {
        var keys = XDocument.Parse(Source("App.config")).Descendants("add").Where(a => a.Attribute("key") is not null)
            .ToDictionary(a => (string)a.Attribute("key")!, a => (string?)a.Attribute("value") ?? "");
        Assert.Equal("ilalonde@korstructural.com;jdesroches@korstructural.com;jmarkulin@korstructural.com", keys["SecurityGroup.StaffGrades.Members"]);
        Assert.Equal(3, keys["SecurityGroup.Financials.Members"].Split(';').Length);
        Assert.Contains("?.IsInGroup(KnownRoles.StaffGrades) == true) { }", Source(Path.Combine("PMTools", "HistoricalAnalyticsWindow.xaml.cs")), StringComparison.Ordinal);

        // The test host has no such list: then nobody sees a grade.
        Assert.False(Kor.Operations.Services.SecurityGroupAccess.IsUserInGroup(Kor.Operations.App.Services.KnownRoles.StaffGrades, "ilalonde@korstructural.com"));
    }

    /// <summary>The window and its Help as a partner without access gets them, drawn to be looked at (%TEMP%\kor-grade2), and their words read.</summary>
    [Fact]
    public void TheWindowAndItsHelp_WithoutAccess_SayNothingOfStaffGrades() => Financials.FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-grade2")).FullName;
        string Words(System.Windows.Window w) => string.Join("|", SmallFaultsRow10707Tests.Under((System.Windows.DependencyObject)w.Content).OfType<System.Windows.Controls.TextBlock>()
            .Where(t => t.IsVisible || w is HistoricalAnalyticsHelpWindow).Where(Shown).Select(t => new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text));
        static bool Shown(System.Windows.DependencyObject? d)
        {
            for (; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d)) if (d is System.Windows.UIElement { Visibility: not System.Windows.Visibility.Visible }) return false;
            return true;
        }
        foreach (var can in new[] { true, false })
        {
            var window = new HistoricalAnalyticsWindow(new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" }, can);
            InspectionsWindowRenderTests.Render(window, new System.Windows.Size(1900, 1100), Path.Combine(folder, can ? "with-access.png" : "without-access.png"));
            var help = new HistoricalAnalyticsHelpWindow { DataContext = window.DataContext };
            InspectionsWindowRenderTests.Render(help, new System.Windows.Size(720, 3200), Path.Combine(folder, can ? "help-with-access.png" : "help-without-access.png"));
            Assert.Equal(can, Words(help).Contains("Performance Summary", StringComparison.Ordinal));
            Assert.Equal(can, Words(help).Contains("trust this grade", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(can, Words(help).Contains("score", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(can, Words(help).Contains("grade", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("MEDIAN across all projects", Words(help), StringComparison.Ordinal);
            var cards = SmallFaultsRow10707Tests.Under((System.Windows.DependencyObject)window.Content).OfType<System.Windows.Controls.TextBlock>().Select(t => t.Text).ToList();
            Assert.Equal(can, cards.Contains("Performance Summary"));
            Assert.Contains("PM Summary", cards);
        }
    });
}

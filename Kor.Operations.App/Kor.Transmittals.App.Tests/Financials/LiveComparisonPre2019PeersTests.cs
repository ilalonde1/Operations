#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Board row 10574, item 6 (a rule that WAITS FOR IAN'S YES, with the other rules about jobs with labour before 2019): such a
/// job's hours are incomplete, so it is no peer in "what similar jobs took".
/// COMPARES: the similar jobs the view model lists, and the window's words. DOES NOT COMPARE: the Financials budget's peer mode
/// (PeerBudgetEstimator.Estimate, whose rows carry no such mark), nor a figure against Deltek (the live proof does).
/// A same-class fault it would NOT catch: another list of past jobs that takes hours from a pre-2019 job.
/// </summary>
public sealed class LiveComparisonPre2019PeersTests
{
    private static HistoricalProjectRow Job(string id, double fee, int early = 0) => new()
    {
        Wbs1 = id, Name = id, Pm = "Ann", Status = "C", Fee = fee, EngHrs = 60, DraftHrs = 40, TotalAllHrs = 100, LaborRowsBeforeTimesheets = early,
    };

    [Fact]
    public void SimilarJobs_LeaveOutAJobWithLabourBefore2019()
    {
        var rows = new List<HistoricalProjectRow>
        {
            Job("S", 10_000), Job("A1", 10_300), Job("A2", 10_400), Job("A3", 10_500), Job("E1", 10_001, early: 1), Job("E2", 10_002, early: 4),
        };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(rows);
        vm.SelectedRow = rows[0];
        Assert.Equal(new[] { "A1", "A2", "A3" }, vm.SimilarProjects.Select(r => r.Wbs1).ToArray());
        Assert.Equal(3, vm.PeerCount);
    }

    [Fact]
    public void SimilarJobs_TheWindowSaysSo_InTheBudgetAccuracyWords()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
        var vm = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));
        const string words = "A job with labour before 1 January 2019 is left out, because its hours from before that date are not in Deltek.";
        Assert.Contains(words, vm);   // the Budget Accuracy tooltip's sentence
        var at = xaml.IndexOf("SIMILAR COMPLETED PROJECTS", StringComparison.Ordinal);
        Assert.Contains(words, xaml[at..xaml.IndexOf("<!-- Peer project list -->", at, StringComparison.Ordinal)]);
    }
}

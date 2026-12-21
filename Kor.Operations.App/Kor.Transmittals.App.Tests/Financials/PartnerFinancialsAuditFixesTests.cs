#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;
using Row = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex Financials audit, 20 Dec 2026 (board row 10467): D71-D74 on Partner Financials.
/// Covers: the year list and the clock, an empty year, two year loads crossing and a failed one (a fake load), the
/// 60-month chart against its source month by month (CAD rows, so no FX), net-zero projects, zero-prior deltas,
/// credit widths, header streak, and the three grids' expand glyph (XAML text).
/// Does NOT cover: the LedgerAR SQL (BilledFinancialsService, not this worker's file), how WPF draws any of it,
/// the year-over-year basis and the FX year (decisions for Ian, see the ledger).
/// A same-class fault it would miss: a USD row converted at a different rate in the chart than in the grid.
/// </summary>
public sealed class PartnerFinancialsAuditFixesTests
{
    private static Row R(string id, string name, string wbs1, int period, decimal amount, string org = "CAD")
        => new(id, name, wbs1, "Project " + wbs1, period, org, amount);

    private static PartnerFinancialsViewModel Vm(DateTime today,
        Func<int, int, CancellationToken, Task<IReadOnlyList<Row>>>? load = null)
        => new(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions(),
            load ?? ((_, _, _) => Task.FromResult<IReadOnlyList<Row>>(Array.Empty<Row>())), () => today);

    [Fact]
    public void D71_January2027CanBeSelected()
    {
        var vm = Vm(new DateTime(2027, 1, 15));
        Assert.Contains(2027, vm.Years);
        Assert.Equal(2027, vm.SelectedYear);
    }

    [Fact]
    public void D71_AnEmptyYearDoesNotAnnounceDecember()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[] { R("E1", "Pat", "30001", 202505, 100m) });
        Assert.DoesNotContain("Dec", vm.LastMoPeriodLabel);
        Assert.DoesNotContain("December", vm.AsOfLabel);
    }

    [Fact]
    public Task D71_TwoYearsAskedInFlight_TheSecondIsLoadedAndShownWithItsOwnYear() => Task.Run(async () =>
    {
        var pending = new Dictionary<int, TaskCompletionSource<IReadOnlyList<Row>>>();
        var vm = Vm(new DateTime(2026, 6, 1), (min, max, _) =>
        {
            var tcs = new TaskCompletionSource<IReadOnlyList<Row>>();
            pending[max / 100] = tcs;
            return tcs.Task;
        });
        var first = vm.RefreshAsync(CancellationToken.None);         // 2026 on open
        pending[2026].SetResult(new[] { R("E1", "Pat", "30001", 202603, 600m) });
        await first;

        vm.SelectedYear = 2024;                                       // slow
        vm.SelectedYear = 2026;                                       // asked while 2024 runs
        Assert.True(pending.ContainsKey(2026) && pending[2026].Task.IsCompleted == false, "the 2026 request was dropped");
        pending[2026].SetResult(new[] { R("E1", "Pat", "30001", 202603, 700m) });
        pending[2024].SetResult(new[] { R("E1", "Pat", "30001", 202403, 900m) }); // the old one lands last

        Assert.Equal(2026, vm.SelectedYear);
        Assert.Equal(700.0, vm.CombinedRows.Single(r => r.IsHeader).TotalBilled, 6);
        Assert.Contains("2026", vm.CombinedGridTitle);
    }); // off the xUnit context, so a completed load continues inline

    [Fact]
    public async Task D71_AFailedSwitchGoesBackToTheYearShown()
    {
        var vm = Vm(new DateTime(2026, 6, 1), (min, max, _) => max / 100 == 2025
            ? Task.FromException<IReadOnlyList<Row>>(new InvalidOperationException("ODBC down"))
            : Task.FromResult<IReadOnlyList<Row>>(new[] { R("E1", "Pat", "30001", 202603, 600m) }));
        await vm.RefreshAsync(CancellationToken.None);
        vm.SelectedYear = 2025;
        Assert.Equal(2026, vm.SelectedYear);
        Assert.Contains("ODBC down", vm.ErrorMessage);
        Assert.Equal(600.0, vm.CombinedRows.Single(r => r.IsHeader).TotalBilled, 6);
    }

    [Fact]
    public void D72_The60MonthChartAddsUpToItsSourceEveryMonth()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        var rows = new[]
        {
            R("E1", "Pat Smith", "30001", 202603, 500m),
            R("E2", "Pat Smith", "30002", 202603, 200m),   // a second ID with the same name
            R("E3", "Lee Gone", "20001", 202304, 300m),     // a partner active only three years ago
            R("E1", "Pat Smith", "30001", 202402, 100m),
        };
        vm.ApplyRows(rows);

        foreach (var bar in vm.MonthBars)
        {
            var period = int.Parse(DateTime.ParseExact(bar.PeriodLabel, "MMM yy", System.Globalization.CultureInfo.InvariantCulture).ToString("yyyyMM"));
            var source = (double)rows.Where(r => r.Period == period).Sum(r => r.Amount);
            Assert.True(Math.Abs(bar.TotalBilled - source) < 0.01, $"{bar.PeriodLabel}: chart {bar.TotalBilled} vs source {source}");
        }
        Assert.Contains(vm.MonthBars, b => b.PeriodLabel == "Apr 23" && b.Segments.Count == 1);
    }

    [Fact]
    public void D72_ANetZeroProjectIsStillListed()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[]
        {
            R("E1", "Pat", "30001", 202603, 600m),
            R("E1", "Pat", "30009", 202601, 100m),
            R("E1", "Pat", "30009", 202602, -100m),
        });
        var header = vm.CombinedRows.Single(r => r.IsHeader);
        vm.TogglePartner(header);
        Assert.Contains(vm.CombinedRows, r => r.Wbs1 == "30009");
    }

    [Fact]
    public void D73_ADeltaFromAZeroPriorYearIsShown()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[] { R("E1", "Pat", "30001", 202603, 500m) });
        var header = vm.CombinedRows.Single(r => r.IsHeader);
        Assert.StartsWith("+", header.YoyDeltaText);
        Assert.Equal(500.0, header.YoyDelta, 6);
    }

    // D73 (Ian 21 Dec, #157839): a year still being billed is compared with the SAME months of the prior year (January
    // to the last billed month), never with the whole prior year. 2026 billed Jan-Mar at 100 a month; 2025 billed every
    // month at 100: the comparison is 300 against 300 (no change), not 300 against 1,200 (-900).
    [Fact]
    public void D73_AYearStillBeingBilled_IsComparedWithTheSameMonthsOfThePriorYear()
    {
        var vm = Vm(new DateTime(2026, 4, 15));
        var rows = Enumerable.Range(1, 12).Select(m => R("E1", "Pat", "30001", 202500 + m, 100m))
            .Concat(Enumerable.Range(1, 3).Select(m => R("E1", "Pat", "30001", 202600 + m, 100m)))
            .ToArray();

        vm.ApplyRows(rows, 2026);

        var header = vm.CombinedRows.Single(r => r.IsHeader);
        Assert.Equal(0.0, header.YoyDelta, 6);
        Assert.Equal(300.0, vm.YoyLastYearTotal, 6);
        Assert.Equal(300.0, vm.YoyCurrentYearTotal, 6);
        Assert.Contains("Jan", vm.YoyBasisText);
        Assert.Contains("Mar", vm.YoyBasisText);
    }

    [Fact]
    public void D73_AFinishedYear_IsComparedWithTheWholePriorYear()
    {
        var vm = Vm(new DateTime(2027, 2, 1));
        var rows = Enumerable.Range(1, 12).Select(m => R("E1", "Pat", "30001", 202500 + m, 100m))
            .Concat(Enumerable.Range(1, 3).Select(m => R("E1", "Pat", "30001", 202600 + m, 100m)))
            .ToArray();

        vm.ApplyRows(rows, 2026);

        Assert.Equal(-900.0, vm.CombinedRows.Single(r => r.IsHeader).YoyDelta, 6);   // 2026 is over: all of it vs all of 2025
        Assert.Equal(1200.0, vm.YoyLastYearTotal, 6);
    }

    [Fact]
    public void D73_CreditsNeverGiveANegativeWidthOrAPositiveStack()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[]
        {
            R("E1", "Pat", "30001", 202603, 500m),
            R("E2", "Lee", "30002", 202603, -200m),  // a credit-only partner
        });
        Assert.All(vm.ChartEntries, e => Assert.True(e.BarWidth >= 0, e.PartnerName));
        var march = vm.MonthBars.Single(b => b.PeriodLabel == "Mar 26");
        Assert.Equal(300.0, march.TotalBilled, 6);
        Assert.All(march.Segments, s => Assert.True(s.SegmentHeight >= 0));
        Assert.True(march.Segments.Sum(s => s.SegmentHeight) <= 160.0 + 1e-9);
        Assert.DoesNotContain(march.Segments, s => s.Tooltip.StartsWith("Lee", StringComparison.Ordinal));
    }

    [Fact]
    public void D74_TheHeaderStreakIsAStreak_ActiveMonthsAreSaidAsActiveMonths()
    {
        var vm = Vm(new DateTime(2026, 6, 1));
        vm.ApplyRows(new[]
        {
            R("E1", "Pat", "30001", 202601, 100m),
            R("E1", "Pat", "30001", 202603, 100m),
        });
        var header = vm.CombinedRows.Single(r => r.IsHeader);
        vm.TogglePartner(header);
        var project = vm.CombinedRows.Single(r => r.Wbs1 == "30001");
        Assert.Equal(project.StreakText, header.StreakText);   // both 1 mo: March only
        Assert.Contains("2/12 active months", header.InfoText);
    }

    [Fact]
    public void D74_EveryGridsExpandButtonFollowsItsRow()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.App", "Financials", "PartnerFinancialsView.xaml"));
        Assert.DoesNotContain("Content=\"+\" Click=\"ToggleBtn_Click\"", xaml);
        Assert.Equal(3, Regex.Matches(xaml, "Click=\"ToggleBtn_Click\"").Count);
        Assert.Equal(3, Regex.Matches(xaml, Regex.Escape("Style=\"{StaticResource PartnerToggleButton}\"")).Count);
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "Kor.Operations.App")))
            dir = Directory.GetParent(dir)?.FullName ?? throw new DirectoryNotFoundException("Could not find repo root.");
        return dir;
    }
}

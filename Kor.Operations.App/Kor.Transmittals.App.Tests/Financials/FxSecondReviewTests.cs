#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials;

// The second code review of fin-r17-fx, at 5ead07e5 (22 Dec 2026): B2 and N1 to N3, each seen failing first.
//   B2 the client's split by year read every job listed under the client, the receivable-only rows of jobs another
//      client owns included, so its "In the total shown" could exceed the Lifetime Billed beside it.
//   N1 the Backlog tile said the split by year is in its detail; that detail has none.
//   N2 the job detail took a fresh read of the rates for its split and wrote the rate with four decimals beside the
//      split's own: one read for the window, one precision.
//   N3 eight static texts still called the current year's rate an average, which the configured rate is not.
// COVERS: the list of jobs the client split reads and that, on made-up invoices, the split's total is the client's
// Lifetime Billed in US dollars at the position rate; the three source texts named. DOES NOT COVER: the SQL as Deltek
// runs it; the Billings detail's and the job detail's populations (read in code: the tile's rows are the jobs of its
// total; a job's detail is the one job); the Billings detail still takes its own read of the rates.
// A SAME-CLASS FAULT IT WOULD MISS: a total that drops a job for another reason (an excluded WBS1 prefix) while the
// split's list still holds it.
public sealed class FxSecondReviewTests
{
    [Fact]
    public void B2_The_clients_split_reads_the_jobs_its_Lifetime_Billed_counts_and_ties_to_it()
    {
        var client = new ClientRollupRow { ClientId = "C1", ClientName = "Client One" };
        client.Projects.Add(new ClientProjectRow { Wbs1 = "30001-00" });                                // its own US-dollar job
        client.Projects.Add(new ClientProjectRow { Wbs1 = "30002-00", IsReceivableOnly = true });      // owed on another client's job

        var jobs = FinancialsViewModel.BilledJobsOf(client);

        Assert.Equal(new[] { "30001-00" }, jobs);

        // Made-up invoices: USD 1,000 on its own job, USD 500 on the other client's. Lifetime Billed counts the first only.
        var invoices = new[] { (Wbs1: "30001-00", Year: 2026, Usd: 1_000m), (Wbs1: "30002-00", Year: 2026, Usd: 500m) };
        var fx = FxRates.FixedForTests(1.4);
        var lifetimeBilledCad = 1_000m * (decimal)fx.PositionRate();
        var split = FxYearSplit.Build(fx, invoices.Where(i => jobs.Contains(i.Wbs1)).Select(i => (i.Year, i.Usd)))!;
        Assert.Equal(lifetimeBilledCad, split.CadAsShown);
    }

    [Fact]
    public void N1_Only_the_tile_whose_detail_has_the_split_says_so()
    {
        var lines = File.ReadAllLines(Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"));
        var saying = lines.Where(l => l.Contains("FxYearSplit.InTheDetail", StringComparison.Ordinal)).ToList();
        Assert.Single(saying);
        Assert.Contains("Lifetime fee billed across the current scope", saying[0], StringComparison.Ordinal);
    }

    [Fact]
    public void N2_The_job_detail_uses_the_read_its_row_came_with_and_writes_the_rate_as_the_split_does()
    {
        var window = File.ReadAllText(Source("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs"));
        Assert.Contains("BilledSplitTextAsync(new[] { _wbs1 }, System.Threading.CancellationToken.None, _rates)", window, StringComparison.Ordinal);
        Assert.DoesNotContain("fx.ToString(\"0.####\"", window, StringComparison.Ordinal);
        Assert.Contains("FxRates.RateText((decimal)fx)", window, StringComparison.Ordinal);
        Assert.Equal("1.39347", FxRates.RateText(1.393470m));
    }

    [Fact]
    public void N3_No_static_text_calls_the_current_years_rate_an_average()
    {
        var claim = new Regex(@"average[^.""]{0,60}rate of the current year|current year's average|each year's average rate\)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var repo = Path.GetDirectoryName(Source("Kor.Operations.Business", "FxRates.cs"))!;
        repo = Path.GetDirectoryName(repo)!;
        var roots = new[] { Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools"), "Kor.Operations.Business", "Kor.Operations.Mcp" };
        var found = new List<string>();
        var files = 0;
        foreach (var file in roots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo, r), "*.*", SearchOption.AllDirectories))
                     .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                                 && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                 && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                 && !f.Contains("Tests", StringComparison.Ordinal)))
        {
            files++;
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                if (claim.IsMatch(line)) found.Add($"{Path.GetRelativePath(repo, file)}:{n}");
            }
        }
        Assert.True(files > 150, $"only {files} files read");
        Assert.True(found.Count == 0, $"{found.Count} text(s) of {files} files call the current year's rate an average: " + string.Join("; ", found));
    }

    private static string Source(params string[] parts)
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        return Path.Combine(new[] { repo!.FullName }.Concat(parts).ToArray());
    }
}

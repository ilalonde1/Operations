#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Code review of fin-r17-fx at 5ee4383a (22 Dec 2026), B1 with M1 and M2: a read of the US dollar rates held longer
/// than one load. ProjectAnalyticsService read the rates in its constructor and the MCP server registers it as a
/// singleton, so the server's project tools would have kept the start-up rate until a restart (the configured 1.36 if
/// migration 017 ran later) and the old year after 1 January, while get_ar and get_billed_pnl re-read per call. The same
/// shape: DeltekClientContextService (a desktop singleton, a Lazy read) and the two P&amp;L presenters (the rate words from
/// a read cached for the window's life while the services re-read per load).
/// THE CLASS: a member that holds an FxRates (or a year's rate taken from one) must be either the RESULT of one load
/// (set by that load, replaced by the next) or RE-READ at the top of every load. Nothing reads the rates once and keeps them.
/// COMPARES: every .cs file under Kor.Operations.App/Financials, /PMTools, /Compensation, /Crm, Kor.Operations.Business,
/// Kor.Operations.Mcp and tools/MorningBrief (not the rule's own three files): (1) each field or property of type
/// FxRates, FxRates?, Lazy&lt;FxRates&gt;, FxYearRate or FxYearRate? is listed in <see cref="Holders"/> with what makes it
/// safe, and the statement that sets it per load is in the same file, word for word; (2) no Lazy&lt;FxRates&gt; anywhere;
/// (3) a read-if-empty ("??= FxRates.Load(") only in a file whose holder is re-read per load.
/// DOES NOT COMPARE: that the listed statement really runs at the top of every load (it is found as text, not traced);
/// a rate copied into a double or decimal field and kept (the review's class is a kept READ; EveryConversionGoesThroughTheRuleTests
/// refuses a configured rate read outside the rule, not a stale copy of a rule rate); a service that caches whole
/// results for minutes (DeltekClientContextService's 5-minute client cache keeps figures, converted when read);
/// a local variable captured by a long-lived lambda.
/// A same-class fault it would NOT catch: a singleton that stores fx.PositionRate() as a double in its constructor.
/// </summary>
public sealed class NoHolderKeepsARateReadTests(ITestOutputHelper output)
{
    private static readonly string[] Roots =
    {
        Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools"),
        Path.Combine("Kor.Operations.App", "Compensation"), Path.Combine("Kor.Operations.App", "Crm"),
        "Kor.Operations.Business", "Kor.Operations.Mcp", Path.Combine("tools", "MorningBrief"),
    };

    /// <summary>The rule's own files: the rule, its reader (with the fixed source the tests use) and the split built from one read.</summary>
    private static readonly string[] RuleFiles = { "FxRates.cs", "FxRateStore.cs", "FxYearSplit.cs" };

    internal static readonly Regex Member = new(
        @"^\s*(?:(?:private|internal|public|protected|static|readonly)\s+)+(?<type>Lazy<FxRates>|FxRates\??|FxYearRate\??)\s+(?<name>\w+)\b(?!\s*\()",
        RegexOptions.CultureInvariant);

    internal static readonly Regex LazyRead = new(@"Lazy<FxRates>", RegexOptions.CultureInvariant);
    internal static readonly Regex ReadIfEmpty = new(@"\?\?=\s*FxRates\.Load\(", RegexOptions.CultureInvariant);

    /// <summary>File, member, what makes it safe, and the statement in the same file that sets it for each load.</summary>
    private static readonly (string File, string Name, string Why, string SetBy)[] Holders =
    {
        ("FinancialsService.cs", "_loadFx", "re-read at the top of every snapshot load", "_loadFx = await FxRates.LoadOffThreadAsync(_financialsOptions, ct);"),
        ("FinancialsService.cs", "LoadFx", "the accessor of _loadFx", "_loadFx = await FxRates.LoadOffThreadAsync(_financialsOptions, ct);"),
        ("FinancialsService.cs", "Fx", "FinancialsSnapshot.Fx: the result of one load", "Fx = LoadFx,"),
        ("FinancialsService.cs", "Rates", "FinancialsProjectRow.Rates: the read the row was converted on, the result of one load", "Rates = LoadFx,"),
        ("ProjectFinancialDetailWindow.xaml.cs", "_rates", "the read its job row came with, for the life of that one window", "_rates = project.Rates;"),
        ("ExecutiveSummaryDeltekLoader.cs", "Fx", "ExecutiveSummaryDeltekData.Fx: the result of one load", "Fx = fx,"),
        ("PartnerFinancialsViewModel.cs", "_fx", "re-read each time the rows are loaded", "var fxRead = FxRates.LoadOffThreadAsync(_financialsOptions, ct);"),
        ("PartnerFinancialsViewModel.cs", "RowsFx", "the accessor of _fx", "var fxRead = FxRates.LoadOffThreadAsync(_financialsOptions, ct);"),
        ("PartnerFinancialsViewModel.cs", "_fxYear", "taken from _fx each time the year or the rows change", "_fxYear = (_fx ?? FxRates.Unloaded).ForYear(SelectedYear, FxConfiguredUse.ByYear);"),
        ("CompensationService.cs", "_fx", "re-read at the top of every load", "_fx = FxRates.Load(_fxOptions);"),
        ("CompensationService.cs", "Fx", "the accessor of _fx", "_fx = FxRates.Load(_fxOptions);"),
        ("ProjectAnalyticsService.cs", "_fx", "re-read at the top of every load of the project rows", "_fx = FxRates.Load(_financialsOpts);"),
        ("ProjectAnalyticsService.cs", "Fx", "the accessor of _fx", "_fx = FxRates.Load(_financialsOpts);"),
        ("BilledFinancialsService.cs", "Fx", "BilledFinancialsResult.Fx: the result of one load", "Fx = fx,"),
        ("GlProfitLossService.cs", "Fx", "BuildResult.Fx: the result of one load", "Fx = fx,"),
        ("BilledFinancialsPresenter.cs", "_resultFx", "the read of the result on screen, replaced by each result", "_resultFx = result.Fx;"),
        ("BilledFinancialsPresenter.cs", "PnlFx", "the accessor of _resultFx", "_resultFx = result.Fx;"),
        ("GlProfitLossPresenter.cs", "_resultFx", "the read of the result on screen, replaced by each result", "_resultFx = result.Fx;"),
        ("GlProfitLossPresenter.cs", "PnlFx", "the accessor of _resultFx", "_resultFx = result.Fx;"),
    };

    [Fact]
    public void EveryMemberThatHoldsARateRead_IsAResultOfOneLoad_OrReReadPerLoad()
    {
        // KOR_FX_CHECK_ROOT points the check at another checkout: how it is seen failing on a tree before the fix.
        var given = Environment.GetEnvironmentVariable("KOR_FX_CHECK_ROOT");
        var repo = new DirectoryInfo(string.IsNullOrWhiteSpace(given) ? AppContext.BaseDirectory : given);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        static bool Built(string f) => f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                       || f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var files = Roots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.cs", SearchOption.AllDirectories))
            .Where(f => !Built(f) && !RuleFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.True(files.Count > 150, $"only {files.Count} files found under {repo!.FullName}: the roots have moved");

        var faults = new List<string>();
        var used = new HashSet<int>();
        var members = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var text = File.ReadAllText(file);
            var rel = Path.GetRelativePath(repo!.FullName, file);
            var n = 0;
            var perLoad = false;
            var readIfEmptyAt = new List<int>();
            foreach (var line in text.Split('\n'))
            {
                n++;
                if (LazyRead.IsMatch(line)) faults.Add($"{rel}:{n}: a Lazy<FxRates> reads the rates once and keeps them: {line.Trim()}");
                if (ReadIfEmpty.IsMatch(line)) readIfEmptyAt.Add(n);
                var m = Member.Match(line);
                if (!m.Success) continue;
                members++;
                var i = Array.FindIndex(Holders, h => h.File.Equals(name, StringComparison.OrdinalIgnoreCase) && h.Name == m.Groups["name"].Value);
                if (i < 0) { faults.Add($"{rel}:{n}: {m.Groups["type"].Value} {m.Groups["name"].Value} holds a rate read and is not listed as a result of one load or re-read per load: {line.Trim()}"); continue; }
                used.Add(i);
                if (!text.Contains(Holders[i].SetBy, StringComparison.Ordinal))
                    faults.Add($"{rel}:{n}: {m.Groups["name"].Value} is listed as \"{Holders[i].Why}\" but the file does not hold the statement that makes it so: {Holders[i].SetBy}");
                else if (Holders[i].SetBy.Contains("FxRates.Load", StringComparison.Ordinal) || Holders[i].SetBy.Contains("reread: true", StringComparison.Ordinal)) perLoad = true;
            }
            if (!perLoad)
                foreach (var at in readIfEmptyAt) faults.Add($"{rel}:{at}: reads the rates if it has none and then keeps them (\"??= FxRates.Load(\") in a file with no per-load re-read");
        }

        output.WriteLine($"{files.Count} files under {repo!.FullName}; {members} members hold a rate read; {faults.Count} fault(s).");
        foreach (var f in faults) output.WriteLine(f);
        Assert.True(faults.Count == 0, $"{faults.Count} holder(s) keep a rate read past one load, of {members} members in {files.Count} files:\n" + string.Join("\n", faults));
        if (string.IsNullOrWhiteSpace(given))
        {
            var unused = Enumerable.Range(0, Holders.Length).Where(i => !used.Contains(i)).Select(i => $"{Holders[i].File}::{Holders[i].Name}").ToList();
            Assert.True(unused.Count == 0, "Listed holders that are no longer there (remove them): " + string.Join("; ", unused));
        }
    }

    [Theory]
    [InlineData("    private readonly FxRates _fx;", "_fx")]
    [InlineData("        private FxRates? _pnlFx;", "_pnlFx")]
    [InlineData("    private readonly Lazy<FxRates> _fx;", "_fx")]
    [InlineData("        private FxYearRate? _fxYear;", "_fxYear")]
    [InlineData("        public FxRates Fx { get; set; } = FxRates.Unloaded;", "Fx")]
    [InlineData("        private FxRates PnlFx => _pnlFx ??= FxRates.Load(_financialsOptions);", "PnlFx")]
    public void TheCheckSeesAMemberThatHoldsARead(string line, string name)
        => Assert.Equal(name, Member.Match(line).Groups["name"].Value);

    [Theory]
    [InlineData("            var fx = FxRates.Load(_financialsOptions);")]
    [InlineData("        public static FxRates Load(FinancialsOptions? options)")]
    [InlineData("        private static double Fx(ImpactLedgerRow r, FxRates fx) => 1.0;")]
    [InlineData("        internal async Task<FxYearSplit?> GetBilledSplitByYearAsync(IReadOnlyList<string> wbs1s, CancellationToken ct)")]
    public void TheCheckLeavesLocalsParametersAndMethodsAlone(string line)
        => Assert.DoesNotMatch(Member, line);
}

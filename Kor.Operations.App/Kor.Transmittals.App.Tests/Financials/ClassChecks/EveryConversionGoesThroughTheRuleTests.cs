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
/// Board row 10572 (Ian, 22 Dec 2026): one US dollar rule on every screen and in the MCP server. Before it, 14 readers
/// used a flat 1.36, one a year table, three more a literal fallback, and two SQL builders multiplied by a bound constant.
/// The rule is Kor.Operations.Financials.FxRates (Kor.Operations.Business/FxRates.cs); this check fails on a conversion
/// that does not go through it.
/// COMPARES, line by line, every .cs file under Kor.Operations.App/Financials, /PMTools, /Compensation, /Crm and
/// /CompositionModules, Kor.Operations.Business, Kor.Operations.Mcp (but not its bin/obj), tools/MorningBrief, and the
/// .xaml files under Kor.Operations.App/Financials and /PMTools, for five things:
///   1. a literal rate: 1.36, or a number from 1.3 to 1.5 written with four to six decimals (1.3985, 1.378457), in code, text or comment;
///   2. a read of a configured rate outside the rule: .BilledUsdToCadRate, .UsdToCadRateByYear, options.CashUsdToCadRate,
///      or OrgFx's ParseUsdToCadRate / ParseUsdToCadRateTable / ResolveUsdToCadRate / DefaultUsdToCadRate;
///   3. FxRates.FixedForTests in product code;
///   4. SQL that multiplies by a bound parameter at the end of a line ("* ?"): the shape the two constant-rate builders had;
///   5. a text that names a rate setting (Financials.Billed.UsdToCadRate, Financials.Cash.UsdToCadRate) as the rate.
/// Each is refused except on the lines named in <see cref="Allowed"/>, each with its reason.
/// DOES NOT COMPARE: the Deltek proof's independent side (DeltekProof/Independent*.cs), which must NOT use the rule and
/// holds the constants of before it on purpose; other test code; .sql files, App.config and appsettings.json (where the
/// configured values live; the rule reads them for its empty-table case); the paused Collections server code's own SQL;
/// a conversion written with a rate that reached the code some other way (a rate read from a file, a rate typed as
/// 1.4, 1.37 or 1.5, a division by a rate); whether a place that converts asks the rule for the RIGHT year.
/// A same-class fault it would NOT catch: a new screen that adds US dollars to Canadian without converting at all, or
/// one that converts a 2025 invoice at the 2026 rate through FxRates.PositionRate.
/// </summary>
public sealed class EveryConversionGoesThroughTheRuleTests(ITestOutputHelper output)
{
    private static readonly string[] CsRoots =
    {
        Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools"),
        Path.Combine("Kor.Operations.App", "Compensation"), Path.Combine("Kor.Operations.App", "Crm"),
        Path.Combine("Kor.Operations.App", "CompositionModules"),
        "Kor.Operations.Business", "Kor.Operations.Mcp", Path.Combine("tools", "MorningBrief"),
    };

    private static readonly string[] XamlRoots = { Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools") };

    internal static readonly (string Name, Regex Pattern)[] Rules =
    {
        ("1 literal rate", new Regex(@"(?<![\d.])1\.(?:36|[34]\d{3,5})m?(?![\d.])", RegexOptions.CultureInvariant)),
        ("2 config read outside the rule", new Regex(@"\.\s*(?:BilledUsdToCadRate|UsdToCadRateByYear)\b|[oO]pt(?:ion)?s\??\s*\.\s*CashUsdToCadRate\b|\b(?:ParseUsdToCadRate|ParseUsdToCadRateTable|ResolveUsdToCadRate|DefaultUsdToCadRate)\b", RegexOptions.CultureInvariant)),
        ("3 test-only rate in product code", new Regex(@"\bFixedForTests\b", RegexOptions.CultureInvariant)),
        ("4 SQL multiplies by a bound constant", new Regex(@"\*\s*\?\s*$", RegexOptions.CultureInvariant)),
        ("5 text names a rate setting", new Regex(@"Financials\.(?:Billed|Cash)\.UsdToCadRate(?!ByYear)", RegexOptions.CultureInvariant)),
    };

    /// <summary>File name, a text the line holds, and why the line is left alone.</summary>
    private static readonly (string File, string Text, string Why)[] Allowed =
    {
        // The rule itself and its parser: where the configured values are read, for the empty-table case only.
        ("FxRates.cs", "", "the rule: the one place that reads the configured rates and names their settings"),
        ("OrgFx.cs", "", "the configured-rate parser the rule calls, and its built-in default"),
        ("SharedOptions.cs", "", "the options class: declarations of the configured values and their comments"),
        // D90: the screen says when a configured value could not be read. A diagnostic of the setting, not a conversion.
        ("FinancialsViewModel.cs", "OrgFx.RateConfigProblem(", "says a configured value could not be read"),
        ("FinancialsViewModel.cs", "OrgFx.ParseUsdToCadRateTable(options.UsdToCadRateByYear, out var rejected)", "finds the year-table entries that could not be read"),
        ("FinancialsViewModel.cs", "Financials.Billed.UsdToCadRateByYear: ", "names the entries that could not be read, with an example of the syntax"),
        // History in comments: what a figure was before a fix. Not a rate in use.
        ("AnalyticsThresholds.cs", "a USD job's budget was 26% low at 1.36", "a comment on a past fault"),
        ("FirmHealthService.cs", "$39.51/hr approx 53.90/1.36", "a comment with a worked example of cost stored in the job's currency"),
        // Row 10652: the 2025 rate accounting has not confirmed, named so the words beside it can say so. Compared with the
        // rate the rule gives (FxRates.AwaitsConfirmation); nothing is multiplied by it.
        ("FinancialCaveats.cs", "public const decimal UsRateAwaiting = 1.3985m;", "the entered rate the 'not yet confirmed' words are tied to; never a multiplier"),
        ("FinancialCaveats.cs", "the 2025 US dollar rate of 1.3985 (the rate entered as final for 2025;", "the sentence that says the 2025 rate is not confirmed"),
    };

    [Fact]
    public void NoConversionBypassesTheRule()
    {
        // KOR_FX_CHECK_ROOT points the check at another checkout: how it was seen failing on the tree before the rule.
        var given = Environment.GetEnvironmentVariable("KOR_FX_CHECK_ROOT");
        var repo = string.IsNullOrWhiteSpace(given) ? new DirectoryInfo(AppContext.BaseDirectory) : new DirectoryInfo(given);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);

        static bool Built(string f) => f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                       || f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var files = CsRoots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.cs", SearchOption.AllDirectories))
            .Concat(XamlRoots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.xaml", SearchOption.AllDirectories)))
            .Where(f => !Built(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.True(files.Count > 150, $"only {files.Count} files found under {repo!.FullName}: the roots have moved");

        var found = new List<string>();
        var allowedUsed = new HashSet<int>();
        var lines = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                lines++;
                foreach (var (rule, pattern) in Rules)
                {
                    if (!pattern.IsMatch(line)) continue;
                    var ok = -1;
                    for (var i = 0; i < Allowed.Length && ok < 0; i++)
                        if (Allowed[i].File.Equals(name, StringComparison.OrdinalIgnoreCase) && line.Contains(Allowed[i].Text, StringComparison.Ordinal)) ok = i;
                    if (ok >= 0) { allowedUsed.Add(ok); continue; }
                    found.Add($"{rule}: {Path.GetRelativePath(repo!.FullName, file)}:{n}: {(line.Trim().Length > 160 ? line.Trim()[..160] + "..." : line.Trim())}");
                }
            }
        }

        output.WriteLine($"{files.Count} files, {lines:N0} lines read under {repo!.FullName}; {found.Count} conversions outside the rule; {allowedUsed.Count} of {Allowed.Length} allowed entries used.");
        foreach (var f in found) output.WriteLine(f);
        Assert.True(found.Count == 0, $"{found.Count} conversion(s) or rate text(s) outside the rule (FxRates), of {lines:N0} lines in {files.Count} files:\n" + string.Join("\n", found.Take(60)));
        if (string.IsNullOrWhiteSpace(given))
        {
            var unused = Enumerable.Range(0, Allowed.Length).Where(i => !allowedUsed.Contains(i)).Select(i => $"{Allowed[i].File}: \"{Allowed[i].Text}\"").ToList();
            Assert.True(unused.Count == 0, "Allowed entries that match no line any more (remove them): " + string.Join("; ", unused));
        }
    }

    [Theory]
    [InlineData("var fx = OrgFx.IsUsaOrg(org) ? 1.36 : 1.0;", "1 literal rate")]
    [InlineData("public double UsdToCadRate { get; set; } = 1.36;", "1 literal rate")]
    [InlineData("var rate = table[2025] = 1.3985m;", "1 literal rate")]
    [InlineData("\"2026:1.378457\"", "1 literal rate")]
    [InlineData("_usdToCadRate = OrgFx.ParseUsdToCadRate(financialsOpts?.BilledUsdToCadRate);", "2 config read outside the rule")]
    [InlineData("var fxRate = OrgFx.ParseUsdToCadRate(_financialsOptions.CashUsdToCadRate);", "2 config read outside the rule")]
    [InlineData("var t = OrgFx.ResolveUsdToCadRate(table, SelectedYear, fallback);", "2 config read outside the rule")]
    [InlineData("return LoadCore(cn, FxRates.FixedForTests(1.5), ct);", "3 test-only rate in product code")]
    [InlineData("                    THEN COALESCE(t.BillExt, 0) * ?", "4 SQL multiplies by a bound constant")]
    [InlineData("\"USA -> CAD at Financials.Billed.UsdToCadRate) that ad-hoc SUMs miss.\"", "5 text names a rate setting")]
    public void TheCheckSeesEachShapeItNames(string line, string rule)
        => Assert.Contains(Rules, r => r.Name == rule && r.Pattern.IsMatch(line));

    [Theory]
    [InlineData("var usdToCadRate = fx.PositionRate();")]
    [InlineData("amt *= fx.ForYear(period / 100).Rate;")]
    [InlineData("THEN COALESCE(t.BillExt, 0) * {fxByYear}")]
    [InlineData("deltek.CashUsa, usdCadEquivalent, deltek.CashUsdToCadRate, deltek.FxPositionNote(FxConfiguredUse.Cash))")]
    [InlineData("private const double Target = 185, EngRate = 474, DraftRate = 655, Overhead = 1.65;")]
    [InlineData("if (ratio > 11.35) return;")]
    [InlineData("var x = 21.36 + 11.36;")]
    public void TheCheckLeavesTheRulesOwnShapesAlone(string line)
        => Assert.DoesNotContain(Rules, r => r.Pattern.IsMatch(line));
}

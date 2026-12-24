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

    // ══ CLASS K7 (third Codex review, 23 Dec 2026; rows 1-1 and 1-2 here, ten more in other packages) ══════════════════
    // THE CLASS: a period, a year or a rate table is taken from text, from a number or from the calendar without checking
    // that it is a real and complete one, so a malformed period is priced, a year turn throws, or a year with holes is
    // called final.
    // COMPARES: (1) by reflection, every non-private method and constructor of the Business and App assemblies with a
    // parameter named period, periodText, yyyymm, year, fromYear or toYear (an int, an int? or a string) is filed in
    // K7Members as driven here, as open under a row of another package, or as holding no rate, with the reason; a new
    // one fails until filed. (2) The rule's own members are run over one table of hard periods (198912, 202513, 210101,
    // 0, 1, 7, a date written as a number, junk text, blank, null), hard years (int.MinValue to int.MaxValue) and four
    // days called today (22 Dec 2026, 31 Dec 2026, 2 and 15 Jan 2027), on five reads of the rate tables (full, stopped at
    // 21 Dec, one stored day a year, a year with holes, not read): none throws; a number and the same period as text
    // take the same rate; a period that is not a real one takes this year's rate AND is counted and named on the read
    // (FxRates.PeriodsNotRead); a year with one stored day or with holes is provisional.
    // DOES NOT COMPARE: the members filed as open (KnownOpenK7: their rows carry their own tests until the merge); the
    // proof's own side (DeltekProof/Independent*.cs, package 4); private methods; a period read inside SQL; whether a
    // caller hands the rule the RIGHT year or period; whether a screen SHOWS PeriodsNotRead.
    // A same-class fault it would NOT catch: a valid period of the wrong year (a 2025 invoice priced at 2026's rate
    // through PositionRate), or a method that takes its period under another parameter name ("p", "ym").

    /// <summary>The rows of class K7 that live in other packages: open until the merge. Row, file, package.</summary>
    internal static readonly (string Row, string File, int Package)[] KnownOpenK7 =
    {
        ("1-11c", "Kor.Operations.App/Financials/Loaders/RevenueLoader.cs", 1),
        ("D90", "Kor.Operations.Business/OrgFx.cs", 3),
        ("D93", "Kor.Operations.Business/ImpactHistory.cs", 3),
        ("2-3", "Kor.Operations.App/Financials/FinancialsService.cs", 3),
        ("2-27", "Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove1.cs", 4),
        ("2-33b", "Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Fx.cs", 4),
        ("2-34", "Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove1.cs", 4),
        ("P7", "Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof/Independent.Prove2.cs", 4),
    };

    private static readonly string[] K7ParameterNames = { "period", "periodText", "yyyymm", "year", "fromYear", "toYear" };

    private const string Driven = "driven", Open = "open", NoRate = "no rate";

    /// <summary>Every member the reflection finds: Type.Member, its state, and why. "driven" = run over the hard table below.</summary>
    private static readonly (string Member, string State, string Why)[] K7Members =
    {
        ("FxRates.ForYear", Driven, "the rule"),
        ("FxRates.Rate", Driven, "the rule's rate as a number"),
        ("FxRates.RateForPeriod", Driven, "both forms of a period, one parser (row 1-1)"),
        ("FxRates.ForPeriod", Driven, "the same with the reason kept"),
        ("FxRates.YearOfPeriod", Driven, "the one period parser's year"),
        ("FxRates.ReadPeriod", Driven, "the one period parser"),
        ("FxRates.LastBusinessDay", Driven, "the last publishing day of a year"),
        ("FxRates.RateByYearSql", Driven, "refuses a span over 60 years by name; never loops over one"),
        ("FxRates.UsaFactorByYearSql", Driven, "the same shape"),
        ("FxRates.RatesNote", Driven, "the words beside converted figures"),
        ("FxRates.BalanceNote", Driven, "the words beside a balance"),
        ("FxConfiguredRates.For", Driven, "the configured rate of a year"),
        ("OrgFx.ResolveUsdToCadRate", NoRate, "a lookup in the settings table by year: any year not in it takes the fallback and is provisional; the rule reaches it through FxConfiguredRates.For, driven above"),
        ("BilledFinancialsService.DrillCurrencyFactorSql", NoRate, "hands period / 100 to FxRates.UsaFactorByYearSql, driven above; the period is one of a built result's own months"),
        ("BilledFinancialsService.LoadLedgerTransactionsAsync", NoRate, "a drill's read of one month of a built result; its rate comes from DrillCurrencyFactorSql"),
        ("GlProfitLossService.LoadLineItemTransactionsAsync", NoRate, "a drill's read of one month of a built result; its rate comes from FxRates.ForYear, driven above"),
        ("GlProfitLossPresenter.LoadDrillAsync", NoRate, "hands the drill's month on to the service, with the rates of the result on screen"),
        ("BilledFinancialsPresenter.LoadDrillAsync", NoRate, "the same for the Billed page"),
        ("GlProfitLossPresenter.AppliedBasisFor", NoRate, "a caption, from PnlPresenterParts.DrillBasis"),
        ("BilledFinancialsPresenter.AppliedBasisFor", NoRate, "a caption, from PnlPresenterParts.DrillBasis"),
        ("PnlPresenterParts.DrillBasis", NoRate, "a caption naming a month's rate through FxRates.RatesNote, driven above; 0 names no month"),
        ("GlProfitLossService.PeriodColumnHeader", NoRate, "a heading: a number whose month is not 1 to 12 is shown as it is"),
        ("PartnerFinancialsViewModel.ApplyRows", NoRate, "the year picked on the screen; each row's rate is FxRates.ForYear, driven above"),
        ("PartnerFinancialsViewModel.FxTooltipFor", NoRate, "words from FxRates.ForYear and RatesNote, driven above, for the year picked"),
        ("PrSummaryPeriod.Label", NoRate, "a label: what is no month comes back as it was written"),
        ("PrSummaryPeriod.TryParse", NoRate, "a month's first day, or false; it tests the year and the month and prices nothing"),
        ("PeriodRevenue.IsOpeningPeriod", NoRate, "true for zeros only; the row's rate and its note come from FxRates.ForPeriod, driven above"),
        ("YearTrendService.MonthsCovered", NoRate, "how many months of an opening year Deltek holds: a comparison of whole numbers"),
        ("ImpactHistory.PeriodMonthsBefore", Open, "row D93 (package 3): a period with no real month throws in the date"),
        ("BilledPeriodRow.ctor", NoRate, "a drill row holding the month it is given"),
        ("PnLPeriodAmountRow.ctor", NoRate, "a drill row holding the month it is given"),
        ("CashHistoryRowVm.ctor", NoRate, "a grid row holding the month it is given"),
    };

    [Fact]
    public void K7_EveryMemberThatTakesAPeriodOrAYear_IsFiled()
    {
        var assemblies = new[] { typeof(Kor.Operations.Financials.FxRates).Assembly, typeof(Kor.Operations.Financials.BilledFinancialsViewModel).Assembly };
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        static bool Takes(System.Reflection.MethodBase m) => !m.IsPrivate && m.GetParameters().Any(p =>
            K7ParameterNames.Contains(p.Name, StringComparer.Ordinal)
            && (p.ParameterType == typeof(int) || p.ParameterType == typeof(int?) || p.ParameterType == typeof(string)));
        static Type[] TypesOf(System.Reflection.Assembly a)
        {
            try { return a.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException e) { return e.Types.Where(t => t is not null).ToArray()!; }
        }
        var found = assemblies.Distinct().SelectMany(TypesOf)
            .Where(t => (t.Namespace ?? "").StartsWith("Kor.Operations", StringComparison.Ordinal) && !t.Name.StartsWith("<", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all)).Where(Takes)
                .Select(m => $"{t.Name}.{(m.IsConstructor ? "ctor" : m.Name)}"))
            .Where(n => !n.Contains('<', StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var filed = K7Members.Select(m => m.Member).ToHashSet(StringComparer.Ordinal);
        var unfiled = found.Where(n => !filed.Contains(n)).ToList();
        var gone = filed.Where(n => !found.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        output.WriteLine($"K7: {found.Count} members take a period or a year; {K7Members.Count(m => m.State == Driven)} driven, {K7Members.Count(m => m.State == Open)} open, {K7Members.Count(m => m.State == NoRate)} hold no rate; {KnownOpenK7.Length} rows open in other packages.");
        foreach (var n in unfiled) output.WriteLine("NOT FILED: " + n);
        Assert.True(unfiled.Count == 0, $"{unfiled.Count} member(s) take a period or a year and are not filed in K7Members (drive it over the hard table, or say why not):\n" + string.Join("\n", unfiled));
        Assert.True(gone.Count == 0, "Filed in K7Members and no longer there (remove them): " + string.Join("; ", gone));
        Assert.All(K7Members, m => Assert.Contains(m.State, new[] { Driven, Open, NoRate }));
        Assert.All(K7Members.Where(m => m.State == Open), m => Assert.Contains(KnownOpenK7, k => m.Why.StartsWith("row " + k.Row + " ", StringComparison.Ordinal)));
    }

    private static readonly Kor.Operations.Financials.FxConfiguredRates K7Configured =
        new(1.11, 1.12, new Dictionary<int, (double Rate, bool IsProvisional)> { [2024] = (1.24, true) });

    private static IEnumerable<Kor.Operations.Financials.FxDailyRate> Weekdays(DateOnly from, DateOnly to, Func<DateOnly, bool>? keep = null)
    {
        for (var d = from; d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && (keep is null || keep(d)))
                yield return new Kor.Operations.Financials.FxDailyRate(d, d.Year == 2026 ? 1.39m : d.Year == 2025 ? 1.40m : 1.37m);
    }

    /// <summary>The five reads of the rate tables, each on the four days called today.</summary>
    private static IEnumerable<(string Name, Kor.Operations.Financials.FxRates Fx)> K7Reads()
    {
        var todays = new[] { new DateOnly(2026, 12, 22), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 15) };
        var none = Array.Empty<Kor.Operations.Financials.FxYearFinalRate>();
        foreach (var today in todays)
        {
            var t = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            yield return ("full to today, on " + t, Kor.Operations.Financials.FxRates.Build(Weekdays(new DateOnly(2024, 1, 2), today.AddDays(-1)), none, K7Configured, today));
            yield return ("stopped at 21 Dec 2026, on " + t, Kor.Operations.Financials.FxRates.Build(Weekdays(new DateOnly(2024, 1, 2), new DateOnly(2026, 12, 21)), none, K7Configured, today));
            yield return ("one stored day a year, on " + t, Kor.Operations.Financials.FxRates.Build(
                new[] { new Kor.Operations.Financials.FxDailyRate(new DateOnly(2024, 6, 14), 1.37m), new Kor.Operations.Financials.FxDailyRate(new DateOnly(2025, 1, 10), 1.40m) }, none, K7Configured, today));
            yield return ("2025 with holes, on " + t, Kor.Operations.Financials.FxRates.Build(
                Weekdays(new DateOnly(2024, 1, 2), today.AddDays(-1), d => d.Year != 2025 || d.Month is not (3 or 4)), none, K7Configured, today));
            yield return ("not read, on " + t, Kor.Operations.Financials.FxRates.NotRead(K7Configured, today, "The US dollar rate tables could not be read."));
        }
    }

    private static readonly int[] HardPeriodNumbers = { 198912, 202513, 202600, 210101, 202612, 202501, 0, 1, 7, 99, 100001, 999999, 1000000, 20251231, -5, -202512, int.MinValue, int.MaxValue };
    private static readonly string?[] HardPeriodTexts =
    {
        "198912", "202513", "210101", "202612", " 202612 ", "2025junk", "2025xx", "2025", "20251", "000001", "000000", "0", "", "   ", null,
        "20251231", "2025-12", "+20251", "-20251", "２０２５１２", "99999999999999999999",
    };
    private static readonly int[] HardYears = { int.MinValue, -1, 0, 1, 1899, 1989, 2016, 2024, 2025, 2026, 2027, 2028, 2100, 2101, 9999, 10000, int.MaxValue };

    /// <summary>What FxRates.PeriodsNotRead holds, read by name so that this file compiles on the tree before the fix.</summary>
    private static IReadOnlyCollection<string> NotRead(Kor.Operations.Financials.FxRates fx)
    {
        var p = typeof(Kor.Operations.Financials.FxRates).GetProperty("PeriodsNotRead");
        Assert.True(p is not null, "FxRates has no PeriodsNotRead: a period that is not a real one is priced in silence (row 1-1).");
        return (IReadOnlyCollection<string>)p!.GetValue(fx)!;
    }

    [Fact]
    public void K7_TheHardTable_NothingThrows_NumberAndTextAgree_AndABadPeriodIsCountedAndNamed()
    {
        var faults = new List<string>();
        var runs = 0;
        void Try(string what, Action a)
        {
            runs++;
            try { a(); }
            catch (Exception e) { faults.Add($"{what}: threw {e.GetType().Name}"); }
        }

        foreach (var (name, fx) in K7Reads())
        {
            var thisYear = fx.Rate(fx.Today.Year);
            // Periods as numbers: each takes the same rate as its text, plain and padded to six digits.
            foreach (var n in HardPeriodNumbers)
            {
                var text = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Try($"{name}: RateForPeriod({n})", () =>
                {
                    var asNumber = fx.RateForPeriod(n);
                    var asText = fx.RateForPeriod(text);
                    if (asNumber != asText) faults.Add($"{name}: period {n} takes {asNumber} as a number and {asText} as text (row 1-1)");
                    if (n is >= 0 and <= 999999 && fx.RateForPeriod(n.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)) is var padded && padded != asNumber)
                        faults.Add($"{name}: period {n} takes {asNumber} as a number and {padded} as six digits of text (row 1-1)");
                });
            }
            // Periods as text.
            foreach (var s in HardPeriodTexts)
            {
                Try($"{name}: RateForPeriod(\"{s}\")", () => fx.RateForPeriod(s));
                Try($"{name}: YearOfPeriod(\"{s}\")", () => Kor.Operations.Financials.FxRates.YearOfPeriod(s));
            }
            // A period that is not a real one takes this year's rate, and the read counts and names it.
            foreach (var bad in new[] { "2025junk", "2025xx", "000001", "20251231", "2025-12", "210101", "" })
            {
                Try($"{name}: bad period \"{bad}\"", () =>
                {
                    var rate = fx.RateForPeriod(bad);
                    if (rate != thisYear) faults.Add($"{name}: \"{bad}\" is no real period and is priced at {rate}, not this year's {thisYear} (row 1-1)");
                    if (!NotRead(fx).Contains(bad.Length == 0 ? "(blank)" : bad)) faults.Add($"{name}: \"{bad}\" is no real period and the read does not name it (row 1-1)");
                });
            }
            // A real period, and Deltek's period 0, are not named as unread.
            Try($"{name}: real periods", () =>
            {
                fx.RateForPeriod("202612"); fx.RateForPeriod(202501); fx.RateForPeriod(0); fx.RateForPeriod("0"); fx.RateForPeriod("000000"); fx.RateForPeriod(198912);
                foreach (var good in new[] { "202612", "202501", "0", "000000", "198912" })
                    if (NotRead(fx).Contains(good)) faults.Add($"{name}: \"{good}\" is a real period (or Deltek's period 0) and is named as unread");
            });
            // Years: the rule's members, none throws.
            foreach (var y in HardYears)
            {
                Try($"{name}: ForYear({y})", () => { foreach (var use in Enum.GetValues<Kor.Operations.Financials.FxConfiguredUse>()) { fx.ForYear(y, use).Describe(); fx.Rate(y, use); } });
                Try($"{name}: BalanceNote({y})", () => fx.BalanceNote(y));
                Try($"{name}: RatesNote({y}, {y})", () => fx.RatesNote(y, y));
                Try($"{name}: RateByYearSql({y}, {y})", () => fx.RateByYearSql("YEAR(d)", y, y));
                Try($"{name}: LastBusinessDay({y})", () => Kor.Operations.Financials.FxRates.LastBusinessDay(y));
                Try($"{name}: FxConfiguredRates.For({y})", () => K7Configured.For(y, Kor.Operations.Financials.FxConfiguredUse.ByYear));
                Try($"{name}: FxYearSplit.Build({y})", () => Kor.Operations.Financials.FxYearSplit.Build(fx, new[] { (y, 100m), (2025, 50m) })!.ToText());
            }
            Try($"{name}: Position", () => { fx.Position().Describe(); fx.PositionNote(); fx.ForDate(fx.Today); });
            // Spans of years: a note over any span comes back; the SQL shape refuses a span over 60 years by name and never loops over one.
            foreach (var (from, to) in new[] { (2024, 2027), (2027, 2024), (0, 2026), (1989, 2101), (int.MinValue, int.MaxValue), (int.MaxValue, int.MinValue), (-1, 1) })
            {
                Try($"{name}: RatesNote({from}, {to})", () => { if (fx.RatesNote(from, to).Length > 20_000) faults.Add($"{name}: RatesNote({from}, {to}) is over 20,000 characters"); });
                runs++;
                try { fx.RateByYearSql("YEAR(d)", from, to); fx.UsaFactorByYearSql("o", "YEAR(d)", from, to); }
                catch (ArgumentOutOfRangeException) { /* the stated refusal of a span over 60 years */ }
                catch (Exception e) { faults.Add($"{name}: RateByYearSql({from}, {to}) threw {e.GetType().Name}"); }
            }
        }

        output.WriteLine($"K7: {runs:N0} calls over the hard table; {faults.Count} fault(s).");
        foreach (var f in faults.Take(80)) output.WriteLine(f);
        Assert.True(faults.Count == 0, $"{faults.Count} fault(s) of {runs:N0} calls over the hard table:\n" + string.Join("\n", faults.Take(40)));
    }

    /// <summary>Row 1-2: a year is final on the average of its days only when its stored days reach its last business day
    /// and there are at least FxRates.MinDaysOfACompleteYear of them. One stored day, or two months missing, is provisional.</summary>
    [Fact]
    public void K7_AYearWithOneStoredDay_OrWithHoles_IsNotCalledFinal()
    {
        var faults = new List<string>();
        foreach (var (name, fx) in K7Reads())
        {
            if (name.StartsWith("one stored day", StringComparison.Ordinal))
                foreach (var y in new[] { 2024, 2025 })
                    if (fx.ForYear(y) is { IsProvisional: false } r) faults.Add($"{name}: {y} is called final on {r.Days} stored day(s) (row 1-2)");
            if (name.StartsWith("2025 with holes", StringComparison.Ordinal) && fx.ForYear(2025) is { IsProvisional: false } holes)
                faults.Add($"{name}: 2025 is called final on {holes.Days} stored days, two months missing (row 1-2)");
            // A whole year stays final: the count test must not turn a complete year provisional.
            if ((name.StartsWith("full", StringComparison.Ordinal) || name.StartsWith("stopped", StringComparison.Ordinal)) && fx.ForYear(2024) is { IsProvisional: true } whole)
                faults.Add($"{name}: 2024 is whole ({whole.Days} days) and is called provisional");
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    /// <summary>The check sees the faults it names: each row of the hard table on the code as it was, written out.</summary>
    [Theory]
    [InlineData("198912", 1989)]
    [InlineData("202512", 2025)]
    [InlineData("202513", null)]     // no month 13 (row 3-8)
    [InlineData("202500", null)]
    [InlineData(" 202612 ", 2026)]
    [InlineData("2025junk", null)]
    [InlineData("2025xx", null)]
    [InlineData("000001", null)]
    [InlineData("0", null)]
    [InlineData("210101", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void K7_YearOfPeriod_IsTheYearOfARealPeriodOnly(string? period, int? year)
        => Assert.Equal(year, Kor.Operations.Financials.FxRates.YearOfPeriod(period));
}

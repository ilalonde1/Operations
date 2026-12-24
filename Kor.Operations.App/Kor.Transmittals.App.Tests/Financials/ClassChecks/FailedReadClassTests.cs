#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using AppFin = Kor.Operations.Financials;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Class check C3 (board row 10469, office rule 11): A FAILED READ REACHES THE EXECUTIVE SUMMARY AS "UNAVAILABLE",
/// NEVER A ZERO OR AN ALL-CLEAR. Codex 20 Dec findings of the class it covers: D55, D56, D60, D70 (and the flags D57
/// left). Reaches every flag by reflection only, so the same file runs on the audited code (which lacks most flags).
///
/// For EVERY bool *Loaded flag on ExecutiveSummaryDeltekData (the set is asserted equal to <see cref="Guards"/>, so a new
/// flag with no row fails), one at a time: build a baseline where every field behind the flag holds a value a real read
/// could return (asserted), then the same with those fields at the value a failed read leaves (zeros, empty lists) and
/// the flag still true (a REAL zero), then the same with the flag false (a FAILED read). Every KPI, trend and alert of
/// ExecutiveSummaryService.Build whose rendered output changes between the first two is a member fed by the flag
/// (found by running the code, not listed by hand). Each one, on the failed read, must: still be there, differ from the
/// real zero, say so in its visible text (fail / unavailable / could not / not loaded), and, for a flag that guards a
/// whole read, show no digit in its value. Also asserted: every non-flag field of the data is behind a flag or on the
/// stated <see cref="Unguarded"/> list.
///
/// Does NOT compare: the loader SETTING each flag (that is <see cref="FailedReadLoaderProbeTests"/> for the parts a
/// failed connection reaches; ExecutiveSummaryDeltekLoader itself opens its own connection and is only probed as a
/// whole); the WPF binding of these texts (ExecutiveSummaryViewModel / XAML); MetricDetailWindow; the Financials
/// Overview, Clients, Forecast, Analytics, Staff Utilization, Partner and P&amp;L screens (their VMs are not built here).
/// Same-class fault it would NOT catch: a tile fed by a field that is in the wrong row of <see cref="Guards"/> (its
/// dependency is found under the wrong flag, so a failure of the right read is never simulated for it); a tile whose
/// output does not change when its data goes to zero in the synthetic baseline (it is not seen as fed by the flag);
/// a failure text that happens to contain "unavailable" for another reason.
/// </summary>
public sealed class FailedReadExecutiveSummaryClassTests
{
    /// <summary>Flag, Codex finding, the read it stands for, whether it guards a whole read (no number may show) or a
    /// part (the figure may stand with a failure note), the fields a failure of that read leaves at zero, and why a flag
    /// may have no visible member (null = it must have at least one).</summary>
    internal static readonly (string Flag, string Finding, string Read, bool Whole, string[] Fields, string? NoVisibleMember)[] Guards =
    {
        ("ArLoaded", "D55", "AR", true, new[]
        {
            "ArOutstanding", "ArScopedOutstanding", "ArOver60", "ArFirmwideOutstanding", "ArFirmwideOver60",
            "ArFirmwideOutstandingCad", "ArFirmwideOutstandingUsa", "ArProjectRows", "ArInvoiceRows", "ArPayerRows",
            "ArFirmwideOutstandingInCollections", "ArFirmwideOutstandingRegular", "DaysSalesOutstanding",
        }, null),
        ("CashLoaded", "D55", "cash", true, new[]
        {
            "CashUnmatchedLines", "CashUnmatchedGrossCad", "CashUnmatchedGrossUsd", "CashNoLedgerLineNote", "CashCombinedCadEquivalent", "CashCad", "CashUsa", "CashBcc", "CashPeriod", "CashHistory",
            "CashPerAccount", "CashOverlayCadEquivalent", "CashUnmatchedCad", "CashUnmatchedUsd", "CashPostedAheadNote",
        }, null),
        ("RevenueLoaded", "D56", "PRSummaryMain revenue series", true, new[]
        {
            "Revenue30", "Revenue90", "Billed30", "Billed90", "RevenueSeries", "BilledSeries", "ArSeries", "SeriesLatestPeriod",
        }, null),
        ("RevenuePayerRowsLoaded", "D56", "revenue / billing per-project breakdown", false, new[]
        {
            "RevenuePayerRows", "BilledPayerRows",
        }, null),
        ("RealtimeOverlayLoaded", "D56", "real-time LedgerAR", false, new[]
        {
            "LedgerArInvoicedSinceLatestPosted", "LedgerArInvoicedSincePeriod",
        }, null),
        ("UtilizationLoaded", "D56", "timesheet utilization", true, new[]
        {
            "UtilizationPct30", "UtilizationBillableHours30", "UtilizationTotalHours30", "UtilizationProjectRows",
        }, null),
        ("UtilizationRowsLoaded", "D56", "utilization per-project breakdown", false, new[]
        {
            "UtilizationProjectRows",
        }, null),
        ("CashOverlayLoaded", "D60", "cash sub-ledger overlay", false, new[]
        {
            "CashOverlayCadEquivalent", "CashUnmatchedCad", "CashUnmatchedUsd", "CashPostedAheadNote",
            "CashUnmatchedLines", "CashUnmatchedGrossCad", "CashUnmatchedGrossUsd", "CashNoLedgerLineNote",
        }, null),
        ("FirmHealthDataLoaded", "D55", "trailing-12-month firm health", true, new[]
        {
            "NetServiceRevenue12Mo", "DirectLaborCost12Mo", "NetMultiplier", "NetProfit12Mo", "DaysSalesOutstanding",
            "FirmHealthFromPeriod", "FirmHealthToPeriod",
        }, null),
        ("FirmHealthBilledLoaded", "D57a", "last 12 months' invoices", true, new[] { "NetServiceRevenue12Mo", "NetMultiplier", "NetProfit12Mo", "DaysSalesOutstanding" }, null),
        ("FirmHealthLabourLoaded", "D57a", "last 12 months' labour cost", true, new[] { "DirectLaborCost12Mo", "NetMultiplier", "NetProfit12Mo" }, null),
        ("ArPayerRowsLoaded", "D56c", "AR of the projects in scope", false, new[] { "ArPayerRows" }, null),
        ("GlPnlDataLoaded", "class", "GL P&L trailing 12 months", true, new[]
        {
            "GlRevenue12Mo", "GlExpenses12Mo", "GlNetIncome12Mo", "GlPnlFromPeriod", "GlPnlToPeriod", "GlPnlMaxPostedPeriod", "GlOwnDividend12Mo",
        }, null),
    };

    /// <summary>Fields no read failure zeroes: configured FX rates, the two message lists that REPORT failures, and the
    /// reason the collections-case lookup did not run (D12: it reports a failure, of an HTTP lookup, not a Deltek read).</summary>
    internal static readonly string[] Unguarded =
    {
        "ArDoubtfulAllowance",   // null when it could not be read, and the tile says so
        "ArDoubtfulAllowanceRead",   // tells that null from an account with no entry (1-23b); ThirdReviewPackage1Tests holds the three texts apart
        "CashUsdToCadRate", "ArFirmwideUsdToCadRate", "Fx",   // Fx: the rate read; a failed one says so itself (provisional, with the reason)
        "SchemaDriftMessages", "LoaderFailureMessages", "CollectionsSplitUnknownReason",
    };

    private static readonly Regex FailureWords = new("fail|unavailable|could not|not loaded", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static Type DataType => typeof(AppFin.ExecutiveSummaryDeltekData);

    public static IEnumerable<object[]> Flags() => Guards.Select(g => new object[] { g.Flag });

    [Theory]
    [MemberData(nameof(Flags))]
    public void AFailedRead_IsUnavailable_OnEveryTileTrendAndAlertItFeeds(string flag)
    {
        var g = Guards.Single(x => x.Flag == flag);
        var flagProp = DataType.GetProperty(flag);
        Assert.True(flagProp?.PropertyType == typeof(bool),
            $"{g.Finding}: ExecutiveSummaryDeltekData has no {flag} flag, so a failed {g.Read} read arrives as zeros that no tile can tell from a real zero.");

        var fields = g.Fields.Where(f => DataType.GetProperty(f) != null).ToList();
        var baseline = RichBaseline();
        var realZero = With(baseline, fields.ToDictionary(f => f, f => FailureValue(DataType.GetProperty(f)!.PropertyType)));
        var failed = With(realZero, new Dictionary<string, object?> { [flag] = false });

        var ob = Outputs(baseline);
        var oz = Outputs(realZero);
        var ox = Outputs(failed);
        var fed = ob.Keys.Where(k => !oz.TryGetValue(k, out var z) || z.All != ob[k].All).OrderBy(k => k, StringComparer.Ordinal).ToList();

        if (g.NoVisibleMember != null)
        {
            Assert.True(fed.Count == 0,
                $"{flag} is listed as having no visible member ({g.NoVisibleMember}) but {fed.Count} are fed by it now: {string.Join(", ", fed)}. Remove the reason from Guards so they are checked.");
            return;
        }

        Assert.True(fed.Count > 0, $"No KPI, trend or alert changes when the {g.Read} fields go to zero: the Guards row for {flag} is wrong, or its tiles were removed (then give a reason).");

        var faults = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        void Fault(string key, string what)
        {
            if (!faults.TryGetValue(key, out var list)) faults[key] = list = new List<string>();
            list.Add(what);
        }
        foreach (var key in fed)
        {
            if (!ox.TryGetValue(key, out var x))
            {
                Fault(key, "gone when the read failed (a missing tile is not \"unavailable\")");
                continue;
            }
            oz.TryGetValue(key, out var z);
            if (z != null && z.All == x.All)
                Fault(key, $"a failed read looks exactly like a real zero: \"{x.Visible}\"");
            else if (!FailureWords.IsMatch(x.Visible))
                Fault(key, $"says nothing about the failed read: \"{x.Visible}\"");
            // A whole read's figure: only where the figure itself is fed by the read (it changed when the data went to zero).
            if (g.Whole && x.ValueText != null && x.ValueText.Any(char.IsDigit) && (z == null || z.ValueText != ob[key].ValueText))
                Fault(key, $"shows the figure \"{x.ValueText}\" although the {g.Read} read failed");
        }

        var unexpected = faults.Where(f => !KnownNewInstances.Contains($"{flag} | {f.Key}")).ToList();
        var fixedNow = KnownNewInstances.Where(k => k.StartsWith(flag + " | ", StringComparison.Ordinal) && !faults.ContainsKey(k[(flag.Length + 3)..])).ToList();
        Assert.True(unexpected.Count == 0 && fixedNow.Count == 0,
            $"{g.Finding}: {flag} = false (the {g.Read} read failed): {unexpected.Count} member(s) of the {fed.Count} it feeds show it wrongly"
            + string.Concat(unexpected.Select(f => $"\n  {f.Key}: {string.Join("; ", f.Value)}"))
            + string.Concat(fixedNow.Select(k => $"\n  FIXED, remove from KnownNewInstances: {k}")));
    }

    /// <summary>NEW INSTANCES found on fin-audit-fixes ac2c6e1e, left for the lead (row 10464), "flag | member"; each is
    /// in the ledger docs/codex/CODEX-FINANCIALS-CLASS-CHECK-C3.md. A listed member that no longer faults fails the test
    /// (remove it); an unlisted one fails it too.</summary>
    internal static readonly HashSet<string> KnownNewInstances = new(StringComparer.Ordinal)
    {
    };

    /// <summary>Row 10464, the class outside the Executive Summary: a person's details already open when the quarterly read
    /// fails say so at once; they kept "still loading".</summary>
    [Fact]
    public async Task AFailedQuarterlyRead_ReachesTheDetailsAlreadyOpen()
    {
        var vm = new Kor.Operations.PMTools.HistoricalAnalyticsViewModel { ViewMode = Kor.Operations.PMTools.HistoricalAnalyticsViewModel.PerformanceSummaryView };
        await vm.SetEmployeeSummaryDetail(new Kor.Operations.PMTools.EmployeeSummaryRow { EmployeeId = "E1", EmployeeName = "A" });
        await vm.SetQuarterlyHoursFailed();
        var trend = vm.DetailMetrics.Single(m => m.Label == "Billable Time Trend").Tooltip;
        Assert.Contains("could not be read", trend, StringComparison.Ordinal);
        Assert.DoesNotContain("loading", trend, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Row 10464, the same class in the alert run: an AR ageing read that failed gave zero alerts, which reads as no
    /// overdue AR. The legal rules (LegalRuleBase) still do; they are not covered here.</summary>
    [Fact]
    public async Task AFailedArAgeingRead_IsAnAlert_NotNoAlerts()
    {
        var rule = new Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule(
            Microsoft.Extensions.Options.Options.Create(new Kor.Operations.Mcp.Options.McpOptions { SqlConnectionString = "Server=tcp:127.0.0.1,1;Database=missing;Connection Timeout=1;" }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule>.Instance);
        var alert = Assert.Single(await rule.RunAsync(CancellationToken.None));
        Assert.Contains("could not be read", alert.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryLoadedFlagOnTheData_HasAGuardRow()
    {
        var onType = DataType.GetProperties().Where(p => p.PropertyType == typeof(bool) && p.Name.EndsWith("Loaded", StringComparison.Ordinal)).Select(p => p.Name);
        var missing = onType.Except(Guards.Select(g => g.Flag)).ToList();
        Assert.True(missing.Count == 0, $"Flag(s) on ExecutiveSummaryDeltekData with no row in Guards, so this check never fails that read: {string.Join(", ", missing)}");
    }

    [Fact]
    public void EveryFieldOfTheData_IsBehindAFlag_OrStatedUnguarded()
    {
        var flags = Guards.Select(g => g.Flag).ToHashSet(StringComparer.Ordinal);
        var guarded = Guards.SelectMany(g => g.Fields).ToHashSet(StringComparer.Ordinal);
        var loose = DataType.GetProperties()
            .Select(p => p.Name)
            .Where(n => n != "EqualityContract" && !flags.Contains(n) && !guarded.Contains(n) && !Unguarded.Contains(n))
            .ToList();
        Assert.True(loose.Count == 0, $"Field(s) of ExecutiveSummaryDeltekData behind no *Loaded flag: a failed read of them cannot be told from a zero. Add a flag (production) or a Guards / Unguarded entry: {string.Join(", ", loose)}");
    }

    [Fact]
    public void EveryGuardedField_ExistsOnTheData_AndTheBaselineHoldsARealValue()
    {
        var baseline = RichBaseline();
        var faults = new List<string>();
        foreach (var f in Guards.SelectMany(g => g.Fields).Concat(Unguarded).Distinct())
        {
            var p = DataType.GetProperty(f);
            if (p == null) { faults.Add($"{f}: not a property of ExecutiveSummaryDeltekData"); continue; }
            if (Guards.Any(g => g.Fields.Contains(f)) && Render(p.GetValue(baseline)) == Render(FailureValue(p.PropertyType)))
                faults.Add($"{f}: the baseline holds the failure value, so no tile fed by it can be found");
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // ---- the baseline and the record edits, by reflection (the audited code lacks most flags) ----

    internal static AppFin.ExecutiveSummaryDeltekData RichBaseline()
    {
        var ar = new[] { new AppFin.ArProjectOutstandingRow("P001", "Project 1", "PM", 100_000, 40_000, 20_000, 15_000, 25_000, new DateTime(2026, 6, 1)) };
        var invoices = new[] { new AppFin.ArInvoiceOutstandingRow("P001", "Project 1", "PM", "INV1", "C1", "Client A", new DateTime(2026, 6, 1), new DateTime(2026, 7, 1), 120, 25_000) };
        var d = SyntheticDeltekData.Default(arProjectRows: ar, arInvoiceRows: invoices, cashBcc: 5_000,
            arFirmwideCad: 80_000, arFirmwideUsa: 14_706, arScopedOutstanding: 100_000);

        // Every flag says loaded (Default leaves GlPnlDataLoaded at its false default), and every guarded field still at
        // its failure value gets a value a real read could return.
        var edits = new Dictionary<string, object?>();
        foreach (var g in Guards)
            if (DataType.GetProperty(g.Flag)?.PropertyType == typeof(bool)) edits[g.Flag] = true;
        foreach (var f in Guards.SelectMany(g => g.Fields).Distinct())
        {
            var p = DataType.GetProperty(f);
            if (p == null) continue;
            if (Render(p.GetValue(d)) == Render(FailureValue(p.PropertyType)))
                edits[f] = RealValue(p.PropertyType, f);
        }
        return With(d, edits);
    }

    internal static AppFin.ExecutiveSummaryDeltekData With(AppFin.ExecutiveSummaryDeltekData source, IReadOnlyDictionary<string, object?> edits)
    {
        var clone = (AppFin.ExecutiveSummaryDeltekData)DataType.GetMethod("<Clone>$")!.Invoke(source, null)!;
        foreach (var (name, value) in edits)
            DataType.GetProperty(name)!.SetValue(clone, value);
        return clone;
    }

    /// <summary>What a failed read leaves behind (the loaders' Empty results): zero, null, "n/a", false, no rows.</summary>
    internal static object? FailureValue(Type t)
    {
        if (t == typeof(string)) return "n/a";
        if (t.IsArray) return Array.CreateInstance(t.GetElementType()!, 0);
        if (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t)) return Array.CreateInstance(t.GetGenericArguments()[0], 0);
        if (Nullable.GetUnderlyingType(t) != null) return null;
        return t.IsValueType ? Activator.CreateInstance(t) : null;
    }

    private static object? RealValue(Type t, string name)
    {
        if (t == typeof(string)) return "202611";
        if (t == typeof(bool)) return true;
        if (t == typeof(int) || t == typeof(int?)) return 202611;
        if (t == typeof(double)) return name.Contains("Pct", StringComparison.Ordinal) ? 0.8 : 12_345.0;
        if (t == typeof(double[])) return new[] { 11_000.0, 12_000.0, 13_000.0 };
        if (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t))
        {
            var e = t.GetGenericArguments()[0];
            var arr = Array.CreateInstance(e, 1);
            arr.SetValue(MakeRow(e), 0);
            return arr;
        }
        throw new InvalidOperationException($"No real value for {name} ({t.Name}).");
    }

    private static object MakeRow(Type e)
    {
        var ctor = e.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters().Select(p => p.ParameterType switch
        {
            var x when x == typeof(string) => (object?)(p.Name!.Contains("Period", StringComparison.OrdinalIgnoreCase) ? "202611" : "P001"),
            var x when x == typeof(double) => 1_000.0,
            var x when x == typeof(int) => 1,
            var x when x == typeof(bool) => true,
            var x when x == typeof(DateTime) || x == typeof(DateTime?) => new DateTime(2026, 6, 1),
            _ => p.HasDefaultValue ? p.DefaultValue : null,
        }).ToArray();
        return ctor.Invoke(args);
    }

    // ---- what the screen shows ----

    internal sealed record Shown(string Visible, string? ValueText, string All);

    private static Dictionary<string, Shown> Outputs(AppFin.ExecutiveSummaryDeltekData deltek)
    {
        var r = ExecutiveSummaryTestSupport.Build(deltek: deltek);
        var map = new Dictionary<string, Shown>(StringComparer.Ordinal);
        void Add(string kind, IEnumerable<object> items)
        {
            foreach (var group in items.GroupBy(i => (string)i.GetType().GetProperty("Title")!.GetValue(i)!))
            {
                var n = 0;
                foreach (var item in group)
                {
                    var key = n++ == 0 ? $"{kind} '{group.Key}'" : $"{kind} '{group.Key}' #{n}";
                    string? Text(string prop) => item.GetType().GetProperty(prop)?.GetValue(item) as string;
                    var visible = string.Join(" | ", new[] { "ValueText", "InlineSubText", "SubText", "StatusMessage", "Message" }
                        .Select(Text).Where(s => !string.IsNullOrEmpty(s)));
                    map[key] = new Shown(visible, Text("ValueText"), Render(item));
                }
            }
        }
        Add("KPI", r.Kpis);
        Add("Trend", r.Trends);
        Add("Alert", r.Alerts);
        return map;
    }

    internal static string Render(object? o, int depth = 0)
    {
        switch (o)
        {
            case null: return "null";
            case string s: return "\"" + s + "\"";
            case double d: return d.ToString("R", CultureInfo.InvariantCulture);
            case IFormattable f when o.GetType().IsPrimitive || o is DateTime || o is decimal: return f.ToString(null, CultureInfo.InvariantCulture);
            case bool b: return b ? "true" : "false";
            case Enum en: return en.ToString();
            case IEnumerable e:
                return "[" + string.Join(",", e.Cast<object?>().Select(x => Render(x, depth + 1))) + "]";
        }
        if (depth > 3) return o.ToString() ?? "";
        var sb = new StringBuilder("{");
        foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.Name == "EqualityContract") continue;
            sb.Append(p.Name).Append('=').Append(Render(p.GetValue(o), depth + 1)).Append(';');
        }
        return sb.Append('}').ToString();
    }
}

/// <summary>
/// Class check C3, part two (board row 10469): EVERY LOADER AND SERVICE THAT READS DELTEK, GIVEN A READ THAT FAILS,
/// EITHER THROWS THE FAILURE OR RETURNS A RESULT THAT SAYS "NOT LOADED" - never a result that looks like a successful
/// zero. Codex 20 Dec findings of the class it covers: D56 (RevenueLoader, Backlog, Utilization, RecentBilled),
/// D55 (cash, firm health), D91 (schema check), and any member added later.
///
/// Members, found by reflection (not listed): in the App and Business assemblies, every type whose namespace is under
/// Kor.Operations (App: under Kor.Operations.Financials, which includes Loaders) that either has a constructor taking
/// DeltekOdbcOptions (then every public non-void instance method it declares) or has a public / internal static method
/// taking an OdbcConnection or VpOdbcDsnFactory (then those methods). Each is called with a connection that was never
/// opened (`new OdbcConnection()`) or, where the member opens its own, options naming a DSN that does not exist - no
/// database is reached. Other arguments are filled by type. Outcome rules: (1) throwing an ODBC / closed-connection
/// failure is fine (the caller owns it); (2) a returned value must carry at least one bool *Loaded property and every
/// one must be false, except the flags in <see cref="NotAttempted"/>; (3) a member that reports failure another way is
/// in <see cref="OtherSignal"/> with the predicate it must meet. Anything else is a fault; the set of faults must equal
/// <see cref="KnownNewInstances"/> exactly (a fixed one must be removed from it, a new one fails).
///
/// Does NOT compare: a PARTIAL failure (one read fails, the others succeed) - a never-opened connection fails every read,
/// so e.g. CashFinancialsService's overlay catch (D60) and BacklogService's later parts are not reached here (the
/// Executive Summary half of those is in <see cref="FailedReadExecutiveSummaryClassTests"/>); what the CALLER does with
/// a thrown failure or a false flag (view models, windows); HTTP clients (CollectionsClient D46, WatchlistSyncClient) and
/// the Collections repository in Kor.Operations.Mcp; methods that take no connection and are static (pure helpers).
/// Same-class fault it would NOT catch: a member that fails a read, catches it and returns an object with a *Loaded
/// flag correctly false but ALSO a stale non-zero figure from a cache; a catch that only fires on a timeout or a bad row
/// (not a closed connection); an argument filled by type that makes the member return early before any read (then it
/// "returns" without having read - it is reported, not passed, unless it carries a false flag).
/// </summary>
public sealed class FailedReadLoaderProbeTests
{
    /// <summary>Flags that stay true on a total failure because their read is only attempted after an earlier read
    /// succeeded (so true = "did not fail"), with the reason.</summary>
    internal static readonly Dictionary<string, string> NotAttempted = new(StringComparer.Ordinal)
    {
        ["RevenueLoadResult.RealtimeLoaded"] = "the LedgerAR real-time read runs only after a series period was read",
    };

    /// <summary>Members that report a failed read without a *Loaded flag, and what their result must look like.</summary>
    internal static readonly Dictionary<string, (string Finding, string Rule, Func<object?, bool> Ok)> OtherSignal = new(StringComparer.Ordinal)
    {
        ["DeltekSchemaValidator.ValidateAsync(OdbcConnection,String,CancellationToken)"] =
            ("D91", "a failed schema check returns one entry starting \"(schema check could not run\" (unknown), never an empty list (clean)",
             v => v is IEnumerable<string> list && list.FirstOrDefault()?.StartsWith("(schema check could not run", StringComparison.Ordinal) == true),
    };

    /// <summary>NEW INSTANCES of the class found on fin-audit-fixes ac2c6e1e and left for the lead (row 10464); each is in
    /// the ledger docs/codex/CODEX-FINANCIALS-CLASS-CHECK-C3.md. The test asserts the faults equal this set.</summary>
    internal static readonly HashSet<string> KnownNewInstances = new(StringComparer.Ordinal)
    {
    };

    /// <summary>Finding to name in a failure, by declaring type.</summary>
    private static readonly Dictionary<string, string> FindingOf = new(StringComparer.Ordinal)
    {
        ["RevenueLoader"] = "D56", ["BacklogService"] = "D56", ["UtilizationService"] = "D56", ["RecentBilledService"] = "D56",
        ["CashFinancialsService"] = "D55/D60", ["FirmHealthService"] = "D55",
        ["ArFinancialsService"] = "D55", ["DeltekSchemaValidator"] = "D91", ["FinancialsService"] = "D02/D12/D16",
    };

    private const string NoSuchDsn = "KorFinClassCheckC3NoSuchDsn";

    internal static IReadOnlyList<MethodInfo> Members()
    {
        var app = typeof(AppFin.ExecutiveSummaryDeltekData).Assembly;
        var business = typeof(Kor.Operations.App.Options.DeltekOdbcOptions).Assembly;
        var types = app.GetTypes().Where(t => t.Namespace?.StartsWith("Kor.Operations.Financials", StringComparison.Ordinal) == true)
            .Concat(business.GetTypes().Where(t => t.Namespace?.StartsWith("Kor.Operations", StringComparison.Ordinal) == true))
            .Where(t => t.IsClass && !t.IsGenericTypeDefinition && !t.Name.Contains('<'))
            .Distinct();

        var members = new List<MethodInfo>();
        foreach (var t in types)
        {
            var takesOptions = !t.IsAbstract && t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(Kor.Operations.App.Options.DeltekOdbcOptions)));
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m.IsSpecialName || m.IsGenericMethodDefinition || m.ReturnType == typeof(void) || m.ReturnType == typeof(Task)) continue;
                if (m.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() != null) continue;
                if (m.GetParameters().Any(p => p.ParameterType.IsByRef)) continue;
                var takesConnection = m.GetParameters().Any(p => p.ParameterType == typeof(OdbcConnection) || p.ParameterType == typeof(Kor.Operations.Data.VpOdbcDsnFactory));
                var include = m.IsStatic
                    ? (m.IsPublic || m.IsAssembly) && takesConnection
                    : takesOptions && m.IsPublic;
                if (include) members.Add(m);
            }
        }
        return members.OrderBy(Key, StringComparer.Ordinal).ToList();
    }

    internal static string Key(MethodInfo m)
        => $"{m.DeclaringType!.Name}.{m.Name}({string.Join(",", m.GetParameters().Select(p => TypeName(p.ParameterType)))})";

    private static string TypeName(Type t)
        => Nullable.GetUnderlyingType(t) is { } u ? u.Name + "?"
         : t.IsGenericType ? $"{t.Name[..t.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(",", t.GetGenericArguments().Select(TypeName))}>"
         : t.Name;

    [Fact]
    public void EveryReadingMember_GivenAFailedRead_ThrowsOrSaysNotLoaded()
    {
        var members = Members();
        Assert.True(members.Count > 0, "No reading member found: the reflection walk is broken.");

        var outcomes = members.Select(m => (Key: Key(m), Fault: Probe(m))).ToList();
        var faults = outcomes.Where(o => o.Fault != null).ToList();
        var unexpected = faults.Where(f => !KnownNewInstances.Contains(f.Key)).ToList();
        var fixedNow = KnownNewInstances.Except(faults.Select(f => f.Key)).ToList();

        var report = new StringBuilder();
        report.AppendLine($"{members.Count - faults.Count} of {members.Count} reading members fail visibly; {faults.Count} do not ({KnownNewInstances.Count} known).");
        foreach (var f in unexpected)
            report.AppendLine($"  {FindingFor(f.Key)}: {f.Key}: {f.Fault}");
        foreach (var k in fixedNow)
            report.AppendLine($"  FIXED, remove from KnownNewInstances: {k}");
        report.AppendLine("Members probed: " + string.Join("; ", outcomes.Select(o => o.Key + (o.Fault == null ? " ok" : " FAULT"))));
        Assert.True(unexpected.Count == 0 && fixedNow.Count == 0, report.ToString());
    }

    private static string FindingFor(string key)
    {
        var type = key[..key.IndexOf('.', StringComparison.Ordinal)];
        return FindingOf.TryGetValue(type, out var f) ? f : "class";
    }

    /// <summary>Calls the member on a failed read; null = it failed visibly, else what is wrong.</summary>
    private static string? Probe(MethodInfo m)
    {
        object? result;
        try
        {
            object? target = null;
            if (!m.IsStatic)
            {
                var ctor = m.DeclaringType!.GetConstructors().OrderBy(c => c.GetParameters().Length).First(c => c.GetParameters().Any(p => p.ParameterType == typeof(Kor.Operations.App.Options.DeltekOdbcOptions)));
                target = ctor.Invoke(ctor.GetParameters().Select(Arg).ToArray());
            }
            // Review 5891: the member gets a token this probe owns, so a member that hangs is cancelled on the timeout
            // instead of running on in the background of the test run.
            using var cts = new CancellationTokenSource();
            var args = m.GetParameters().Select(p => p.ParameterType == typeof(CancellationToken) ? cts.Token : Arg(p)).ToArray();
            result = m.Invoke(target, args);
            if (result is Task task)
            {
                if (!task.Wait(TimeSpan.FromSeconds(60)))
                {
                    cts.Cancel();
                    return "did not finish within 60 s on a failed connection (cancelled)";
                }
                result = task.GetType().GetProperty("Result")!.GetValue(task);
            }
        }
        catch (Exception ex)
        {
            var root = Unwrap(ex);
            return IsReadFailure(root) ? null : $"threw {root.GetType().Name} \"{root.Message}\" - not the read failure (argument filled wrongly, or a fault before the read)";
        }

        var key = Key(m);
        if (OtherSignal.TryGetValue(key, out var other))
            return other.Ok(result) ? null : $"{other.Finding}: returned {Describe(result)}; must: {other.Rule}";
        if (result == null)
            return "returned null, which reads as \"nothing there\", not as a failed read";

        var flags = result.GetType().GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.Name.EndsWith("Loaded", StringComparison.Ordinal))
            .ToList();
        if (flags.Count == 0)
            return $"returned {result.GetType().Name} with no *Loaded flag, so the failure looks like a successful {Describe(result)}";
        var claimed = flags.Where(p => (bool)p.GetValue(result)! && !NotAttempted.ContainsKey($"{result.GetType().Name}.{p.Name}")).Select(p => p.Name).ToList();
        return claimed.Count == 0 ? null : $"returned {result.GetType().Name} with {string.Join(", ", claimed)} = true after every read failed";
    }

    private static Exception Unwrap(Exception ex)
    {
        while (true)
        {
            if (ex is TargetInvocationException { InnerException: { } t }) { ex = t; continue; }
            if (ex is AggregateException { InnerExceptions.Count: 1 } a) { ex = a.InnerExceptions[0]; continue; }
            return ex;
        }
    }

    private static bool IsReadFailure(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is OdbcException) return true;
            if (e is InvalidOperationException && e.Message.Contains("onnection", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string Describe(object? v) => v switch
    {
        null => "null",
        string s => $"\"{s}\"",
        ICollection c => $"{v.GetType().Name} of {c.Count}",
        _ => v.GetType().Name,
    };

    private static object? Arg(ParameterInfo p)
    {
        var t = p.ParameterType;
        if (t == typeof(OdbcConnection)) return new OdbcConnection();
        if (t == typeof(Kor.Operations.Data.VpOdbcDsnFactory)) return new Kor.Operations.Data.VpOdbcDsnFactory(NoSuchDsn, "", "");
        if (t == typeof(Kor.Operations.App.Options.DeltekOdbcOptions)) return new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = NoSuchDsn, OdbcDsn = NoSuchDsn };
        if (t == typeof(CancellationToken)) return CancellationToken.None;
        if (p.HasDefaultValue) return p.DefaultValue;
        if (t == typeof(string)) return "P001"; // non-empty: an empty account or WBS1 returns before any read
        if (t == typeof(bool)) return false;
        if (t == typeof(int)) return 30;
        if (t == typeof(long)) return 1L;
        if (t == typeof(double)) return 1.36;
        if (t == typeof(decimal)) return 1.36m;
        if (t == typeof(DateTime)) return DateTime.Today;
        if (Nullable.GetUnderlyingType(t) != null) return null;
        if (t.IsAssignableFrom(typeof(List<string>))) return new List<string> { "P001" };
        if (t.IsAssignableFrom(typeof(Dictionary<string, string>))) return new Dictionary<string, string>();
        if (t.IsEnum) return Enum.GetValues(t).GetValue(0);
        if (t.IsValueType) return Activator.CreateInstance(t);
        if (!t.IsAbstract && !t.IsInterface && t.GetConstructor(Type.EmptyTypes) != null) return Activator.CreateInstance(t);
        return null;
    }
}

/// <summary>
/// Class check C3, the SCREENS (adversarial round 1, 21 Dec 2026, row 10464): A READ THAT FAILED, OR HAS NOT FINISHED, NEVER
/// LOOKS LIKE A REAL FIGURE. <see cref="Loaders"/> files every SQL-running method of the Financials and PM Tools screens (the
/// app and business entries of OneRowPerKeyQueryRegistryTests.Registry, which is itself held to the source) under the case
/// here that fails it, or under a reason it is not checked. A new read with no case fails
/// <see cref="EveryReadOfTheScreens_HasACase"/>.
///
/// COMPARES, per case, on the real view model, presenter or window with its reads failing (no such ODBC source, or a double
/// that throws): no figure is shown (the figures are hidden, or the grid and the cards are empty), and the words on the
/// screen say it could not be read. Then, for each screen that switches scope or range after a good load: nothing of the old
/// scope shows under the new one while it is read, and a failed switch goes back to what is shown. And that each figure
/// panel of the pages is bound to the property the case tests (the XAML, as text).
/// DOES NOT COMPARE: one read of the Overview's snapshot failing alone. The snapshot is all or nothing
/// (FinancialsService.LoadSnapshotAsync awaits every read, and each throws: FailedReadLoaderProbeTests), except the
/// collections split, the calendar, the inspection allowances and the trend, which are tested here or in
/// ProjectFinancialDetailWindowRenderTests. Nor a read that returns fewer rows without an error, nor the loaders filed
/// NOT CHECKED. Same-class fault it would NOT catch: a new panel of figures on a page that is not bound to FiguresVisibility
/// or TotalsVisibility and is not in the list of panels below.
/// </summary>
public sealed class FailedReadScreenClassTests
{
    private const string Fin = "Kor.Operations.App/Financials/", Pm = "Kor.Operations.App/PMTools/", Bus = "Kor.Operations.Business/";
    private const string NotChecked = "NOT CHECKED: ";

    internal static readonly IReadOnlyDictionary<string, string> Loaders = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // The one snapshot behind Overview, Clients and Forecast.
        [Fin + "FinancialsService.cs::LoadBaseProjectsSync"] = "Overview", [Fin + "FinancialsService.cs::LoadFeeBilledSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadHourlyRevenueSync"] = "Overview", [Fin + "FinancialsService.cs::LoadFeeSplitSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadHoursByLaborSync"] = "Overview", [Fin + "FinancialsService.cs::LoadCostByLaborSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadEarlierLaborSync"] = "Overview", [Fin + "ExecutiveSummaryDeltekLoader.cs::LoadDoubtfulAllowance"] = "Executive",
        [Fin + "FinancialsService.cs::LoadApSync"] = "Overview", [Fin + "FinancialsService.cs::LoadClientLookupSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadInspectionCountsSync"] = "Overview", [Fin + "FinancialsService.cs::LoadPeerProjectsSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadInspectionAllowancesSync"] = "Overview", [Fin + "FinancialsService.cs::LoadMaxPostedPeriodSync"] = "Overview",
        [Fin + "FinancialsService.cs::LoadClientPortfolioSync"] = "Clients", [Fin + "FinancialsService.cs::LoadInCollectionsByWbs1AndClientSync"] = "Clients",
        [Fin + "FinancialsService.cs::LoadRevenueHistorySync"] = "Forecast",
        [Fin + "JobActivity.cs::Load"] = "Overview",   // round 2, accountant: read inside the one snapshot, so its failure fails the snapshot
        // P&L
        [Bus + "GlProfitLossService.cs::LoadTables"] = "GlPnl", [Bus + "GlProfitLossService.cs::LoadSections"] = "GlPnl",
        [Bus + "GlProfitLossService.cs::LoadLineGroups"] = "GlPnl", [Bus + "GlProfitLossService.cs::LoadAmountsByGroupAndPeriod"] = "GlPnl",
        [Bus + "GlProfitLossService.cs::LoadOwnDividend"] = "GlPnl",
        [Bus + "GlProfitLossService.cs::LoadOffStatement"] = "GlPnl", [Bus + "GlProfitLossService.cs::HasAnyGlSummaryInRange"] = "GlPnl",
        [Bus + "GlProfitLossService.cs::LoadMaxGlPeriodSync"] = "GlPnl",
        [Bus + "BilledFinancialsService.cs::LoadAccountNames"] = "BilledPnl", [Bus + "BilledFinancialsService.cs::LoadLedgerRanges"] = "BilledPnl",
        [Bus + "BilledFinancialsService.cs::LoadReconciliation"] = "BilledPnl", [Bus + "BilledFinancialsService.cs::LoadRevenue"] = "BilledPnl",
        [Bus + "BilledFinancialsService.cs::LoadMaxBilledPeriod"] = "BilledPnl", [Bus + "BilledFinancialsService.cs::LoadMaxPostedPeriod"] = "BilledPnl",
        [Bus + "BilledFinancialsService.cs::LoadPartnerBilledRevenueByPeriod"] = "Partner",
        // Project detail
        [Fin + "ProjectFinancialDetailWindow.xaml.cs::LoadFeeElementsAsync"] = "ProjectDetail",
        [Fin + "ProjectFinancialDetailWindow.xaml.cs::TeamBreakdownExpander_Expanded"] = NotChecked + "says it on the page; read in code",
        [Fin + "ProjectFinancialDetailWindow.xaml.cs::EmployeeEntry_DrillDown"] = NotChecked + "message box; read in code",
        [Fin + "ProjectFinancialDetailWindow.xaml.cs::HourlyExtra_DrillDown"] = NotChecked + "message box; read in code",
        // PM Tools
        [Fin + "FinancialsService.cs::LoadDeadlinesSync"] = "MeetingDeadlines",
        [Fin + "FinancialsService.cs::GetRecentDraftersAsync"] = "MeetingDrafters",
        [Fin + "FinancialsService.cs::LoadJobNamesSync"] = "MeetingJobNames",
        [Fin + "FinancialsService.cs::LoadUsaBilledByYearSync"] = NotChecked + "a failed read is a plain sentence in place of the split, and the total is not affected; FinancialsService.BilledSplitTextAsync",
        [Pm + "StaffUtilizationWindow.xaml.cs::ReadRows"] = "Staff",
        // Analytics
        [Bus + "Analytics/ProjectAnalyticsService.cs::LoadProjectRowsSync"] = "Analytics", [Bus + "Analytics/ProjectAnalyticsService.cs::LoadRevenueTimelineSync"] = "Analytics",
        [Bus + "Analytics/EmployeeAnalyticsService.cs::LoadEmployeeRatesSync"] = "Analytics", [Bus + "Analytics/EmployeeAnalyticsService.cs::LoadEmployeeProjectHoursSync"] = "Analytics",
        [Bus + "Analytics/EmployeeAnalyticsService.cs::LoadEmployeeWeeklyUtilizationSync"] = "Analytics", [Bus + "Analytics/FirmAnalyticsService.cs::LoadFirmUtilizationSync"] = "Analytics",
        [Bus + "Analytics/EmployeeAnalyticsService.cs::LoadQuarterlyEmployeeHoursSync"] = NotChecked + "D36, AnalyticsAuditW2Tests",
        [Bus + "Analytics/EmployeeAnalyticsService.cs::LoadEmployeeIds"] = NotChecked + "same-name suggestions, no figure",
        [Bus + "Analytics/EmployeeIdentityLinkStore.cs::LoadAsync"] = NotChecked + "says it on the status line; read in code",
        [Bus + "FxRateStore.cs::LoadAsync"] = NotChecked + "a failed read is the configured rates, provisional, with the reason in the rate note; FxRatesTests, FxEverywhereTests",
        [Bus + "FxRateStore.cs::Load"] = NotChecked + "a failed read is the configured rates, provisional, with the reason in the rate note; FxRatesTests, FxEverywhereTests",
        [Pm + "EmployeeScoreSnapshotStore.cs::LoadTrendAsync"] = NotChecked + "D36, the saved-quarters line",
        [Pm + "EmployeeScoreSnapshotStore.cs::SaveSnapshotsAsync"] = NotChecked + "a write",
        // Executive Summary: FailedReadExecutiveSummaryClassTests, tile by tile.
        [Bus + "ArFinancialsService.cs::LoadInvoiceArBalances"] = "Executive", [Bus + "ArFinancialsService.cs::LoadFirmwideArTotals"] = "Executive",
        [Bus + "UtilizationService.cs::LoadUtilization30ProjectRows"] = "Executive", [Bus + "UtilizationService.cs::LoadUtilization30Firmwide"] = "Executive",
        [Bus + "CashFinancialsService.cs::LoadBankAccounts"] = "Executive", [Bus + "CashFinancialsService.cs::LoadCashHistory"] = "Executive",
        [Bus + "CashFinancialsService.cs::LoadUnpostedCashOverlay"] = "Executive", [Bus + "CashFinancialsService.cs::LoadPostedCash"] = "Executive", [Bus + "CashFinancialsService.cs::LoadPostedAhead"] = "Executive",
        [Bus + "CashFinancialsService.cs::FindLatestGlPeriodForAccounts"] = "Executive",
        [Bus + "FirmHealthService.cs::LoadTrailing12MoBilled"] = "Executive", [Bus + "FirmHealthService.cs::LoadTrailing12MoDirectLaborCost"] = "Executive",
        [Fin + "Loaders/GlPnlT12moLoader.cs::LoadMaxGlPeriod"] = "Executive", [Fin + "Loaders/RevenueLoader.cs::LoadLedgerArInvoicedSince"] = "Executive",
        [Fin + "Loaders/RevenueLoader.cs::LoadPayerByWbs1"] = "Executive", [Fin + "Loaders/RevenueLoader.cs::LoadPrAmountByProjectForPeriods"] = "Executive",
        [Fin + "Loaders/RevenueLoader.cs::LoadPrSummaryByPeriod"] = "Executive", [Fin + "Loaders/RevenueLoader.cs::TryLoadCalendar"] = "Executive",
        [Fin + "DeltekSchemaValidator.cs::HasColumn"] = "Executive", [Fin + "DeltekSchemaValidator.cs::RunValidationAsync"] = "Executive",
        // Other windows, and the /ask tools
        [Pm + "CalendarHeatmapPanel.xaml.cs::ReadDays"] = NotChecked + "staff hours detail, not in this batch",
        [Pm + "ProjectWeekDrillDownWindow.xaml.cs::LoadWeekRowsForProject"] = NotChecked + "staff hours detail, not in this batch",
        [Pm + "StaffHoursDetailWindow.xaml.cs::LoadProjectRows"] = NotChecked + "staff hours detail, not in this batch",
        [Pm + "StaffHoursDetailWindow.xaml.cs::LoadWeekRows"] = NotChecked + "staff hours detail, not in this batch",
        [Pm + "Inspections/InspectionsDataService.cs::LoadBookings"] = NotChecked + "Inspections window, not in this batch",
        [Pm + "Inspections/InspectionsDataService.cs::LoadDeltek"] = NotChecked + "Inspections window, not in this batch",
        [Bus + "BilledFinancialsService.cs::LoadLedgerTransactionsAsync"] = NotChecked + "P&L drill, message box; read in code",
        [Bus + "GlProfitLossService.cs::LoadLineItemTransactionsAsync"] = NotChecked + "P&L drill, message box; read in code",
        [Bus + "BacklogService.cs::LoadActiveProjectsFirmwide"] = NotChecked + "/ask tool", [Bus + "BacklogService.cs::LoadFeeBilledFirmwide"] = NotChecked + "/ask tool",
        [Bus + "BacklogService.cs::LoadHourlyRevenueFirmwide"] = NotChecked + "/ask tool", [Bus + "RecentBilledService.cs::LoadPerPeriodFirmwide"] = NotChecked + "/ask tool",
        [Bus + "RecentBilledService.cs::LoadLatestPeriods"] = NotChecked + "/ask tool", [Bus + "ImpactHistory.cs::LoadAsync"] = NotChecked + "not a Financials screen",
    };

    private static readonly Regex SaysUnread = new("could not|unable to|failed|not loaded", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>What a screen shows: whether its figures are on screen, and the words beside them.</summary>
    private sealed record Shown(bool Figures, string Words);

    private static readonly Dictionary<string, Func<Task<Shown>>> Cases = new(StringComparer.Ordinal)
    {
        ["Overview"] = () => FinancialsPage(0), ["Clients"] = () => FinancialsPage(4), ["Forecast"] = () => FinancialsPage(5),
        ["GlPnl"] = async () =>
        {
            var (p, grid) = Gl();
            await p.RefreshAsync(false);
            var v = p.ViewModel;
            return new(grid.ItemsSource != null || p.CurrentResult != null || (v.SummaryRevenue + v.SummaryExpenses + v.SummaryNet + v.SummaryMargin + v.AsOfLabel).Length > 0, v.ErrorMessage);
        },
        ["BilledPnl"] = async () =>
        {
            var (p, grid) = Billed();
            await p.RefreshAsync(false);
            var v = p.ViewModel;
            return new(grid.ItemsSource != null || p.CurrentResult != null || (v.SummaryRevenue + v.SummaryExpenses + v.SummaryNet + v.SummaryMargin + v.AsOfLabel + v.ReconciliationBanner).Length > 0, v.ErrorMessage);
        },
        ["Partner"] = async () =>
        {
            var vm = PartnerVm((_, _, _) => throw new InvalidOperationException("ODBC down"));
            Assert.Equal(Visibility.Collapsed, vm.FiguresVisibility);    // nor $0 totals before the first load
            await vm.RefreshAsync(CancellationToken.None);
            return new(vm.FiguresVisibility == Visibility.Visible || vm.AsOfVisibility == Visibility.Visible, vm.ErrorMessage + " " + vm.DataStateMessage);
        },
        ["Analytics"] = () =>
        {
            var vm = new Kor.Operations.PMTools.HistoricalAnalyticsViewModel();
            Assert.Equal(Visibility.Collapsed, vm.FiguresVisibility);
            vm.ErrorMessage = "ODBC down.";                              // what the window's one load sets when any read fails
            var shown = new Shown(vm.FiguresVisibility == Visibility.Visible, vm.DataStateMessage);
            vm.SetRows(new());
            Assert.Equal(Visibility.Visible, vm.FiguresVisibility);      // and a good load shows them
            return Task.FromResult(shown);
        },
        ["MeetingDeadlines"] = () =>
        {
            using var panel = new Kor.Operations.App.PMTools.WorkloadMeetingPanelViewModel(new Moq.Mock<Kor.Operations.Data.IWorkloadMeetingStore>().Object, "a@b.c",
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Kor.Operations.App.PMTools.WorkloadMeetingPanelViewModel>.Instance);
            panel.SetDeadlines(null, "Could not read deadlines from Deltek: ODBC down");
            return Task.FromResult(new Shown(panel.NoDeadlineTitle.Contains("No deadline", StringComparison.Ordinal) || panel.ShowNothingDue, panel.DeadlinesError + " " + panel.NoDeadlineNote));
        },
        ["MeetingDrafters"] = async () =>
        {
            var vm = Kor.Operations.App.Tests.PMTools.AdversarialRound1StateTests.PmTools(_ => Task.FromResult(Snap(1)));
            await vm.ReloadAsync(false);
            await Kor.Operations.PMTools.WorkloadMeetingWindowFlow.GroupByDrafterAsync(vm, () => throw new InvalidOperationException("ODBC down"));
            return new(vm.PmGroups.Any(g => g.PmName == Kor.Operations.PMTools.PmToolsViewModel.NoRecentDrafterLabel), string.Join(" ", vm.PmGroups.Select(g => g.PmName)));
        },
        ["MeetingJobNames"] = async () =>
        {
            var names = new Kor.Operations.PMTools.MeetingJobNames((_, _) => throw new InvalidOperationException("ODBC down"));
            await names.ReadAsync(new[] { "31001-01" }, CancellationToken.None);
            return new(names.For("31001-01").Name != null, names.Error ?? "");
        },
        ["PmTools"] = async () =>
        {
            var vm = Kor.Operations.App.Tests.PMTools.AdversarialRound1StateTests.PmTools(_ => throw new InvalidOperationException("ODBC down"));
            await vm.ReloadAsync(false);
            return new(vm.FiguresVisibility == Visibility.Visible, vm.ErrorMessage + " " + vm.DataStateMessage);
        },
        ["Staff"] = () => OnTheApp(async () =>
        {
            var window = new Kor.Operations.PMTools.StaffUtilizationWindow(NoSource(), new Kor.Operations.App.Options.FinancialsOptions());
            await window.LoadAsync();                                    // the real read, on no such source
            return new Shown(((System.Windows.Controls.DataGrid)window.FindName("UtilGrid")).Items.Count > 0, Words(window, "StatusText"));
        }),
        ["ProjectDetail"] = () => OnTheApp(async () =>
        {
            var window = new AppFin.ProjectFinancialDetailWindow(new AppFin.FinancialsProjectRow { Wbs1 = "31001-01", Name = "Job", Fee = 1000 });
            for (var i = 0; i < 1000 && Words(window, "FeeBreakdownError").Length == 0; i++) await Task.Delay(10);
            var card = (FrameworkElement)window.FindName("FeeBreakdownCard");
            var content = (FrameworkElement)window.FindName("FeeBreakdownContent");
            Assert.Equal(Visibility.Visible, card.Visibility);
            return new Shown(content.Visibility == Visibility.Visible || Words(window, "GrandTotal").Length > 0, Words(window, "FeeBreakdownError"));
        }),
    };

    public static IEnumerable<object[]> CaseNames() => Cases.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void AFailedRead_ShowsNoFigure_AndSaysSo(string screen)
    {
        Shown? shown = null;
        Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ => shown = await Cases[screen](), timeoutSeconds: 120);
        Assert.False(shown!.Figures, $"{screen}: figures are on screen after every read failed; the words are \"{shown.Words}\"");
        Assert.True(SaysUnread.IsMatch(shown.Words), $"{screen}: nothing says the read failed; the words are \"{shown.Words}\"");
    }

    [Fact]
    public void EveryReadOfTheScreens_HasACase()
    {
        var reads = OneRowPerKeyQueryRegistryTests.Registry.Keys.Where(k => !k.StartsWith("Kor.Operations.Mcp/", StringComparison.Ordinal)).ToList();
        var noCase = reads.Where(r => !Loaders.ContainsKey(r)).ToList();
        Assert.True(noCase.Count == 0, "Reads with no failed-read case here:\n  " + string.Join("\n  ", noCase));
        var gone = Loaders.Keys.Except(reads).ToList();
        Assert.True(gone.Count == 0, "Filed here, but no longer a read:\n  " + string.Join("\n  ", gone));
        var unknown = Loaders.Values.Where(v => !v.StartsWith(NotChecked, StringComparison.Ordinal) && v != "Executive" && !Cases.ContainsKey(v)).Distinct().ToList();
        Assert.True(unknown.Count == 0, "Filed under a case that does not exist: " + string.Join(", ", unknown));
    }

    // ── a switch of scope or range, while it is read and after it fails ──

    [Fact]
    public void AFinancialsScopeSwitch_HidesTheOldScope_AndAFailureBringsItBack() => Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ =>
    {
        var vm = LoadedOnTheHotList();
        await vm.RefreshAsync(false, CancellationToken.None);
        Assert.Equal(Visibility.Visible, vm.TotalsVisibility);
        Assert.Equal(Visibility.Visible, vm.ExecutiveSummary.FiguresVisibility);
        // One read failing among good ones: the trend's database is not there, and the summary says that, not "no history".
        Assert.Contains("trend", vm.ExecutiveSummary.DataFreshnessBanner, StringComparison.Ordinal);

        vm.ShowWatchlistOnly = false;
        var load = vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(Visibility.Collapsed, vm.TotalsVisibility);
        Assert.Equal(Visibility.Collapsed, vm.PortfolioVisibility);
        Assert.Contains("all active", vm.DataStateMessage, StringComparison.Ordinal);
        Assert.Equal(Visibility.Collapsed, vm.ExecutiveSummary.FiguresVisibility);
        Assert.Contains("All Active", vm.ExecutiveSummary.FiguresMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("KPI headlines", ((Kor.Operations.Services.IAiContextProvider)vm.ExecutiveSummary).BuildContext(), StringComparison.Ordinal);
        Assert.DoesNotContain("## Key Metrics", vm.ExecutiveSummary.BuildMarkdownSummary(), StringComparison.Ordinal);

        await load;                                                      // no such source: it fails
        Assert.True(vm.IsWatchlistOnly);
        Assert.Contains("still shows the hot list", vm.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(Visibility.Visible, vm.TotalsVisibility);
        Assert.Equal(Visibility.Visible, vm.ExecutiveSummary.FiguresVisibility);
        Assert.Contains("Hot list", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);
    }, timeoutSeconds: 120);

    /// <summary>Code review 21 Dec: the other scope is picked and the first one clicked again before either load ends, and the
    /// last load fails. The summary's label stayed on the scope left behind, over the hot list's figures.</summary>
    [Fact]
    public void AScopeClickedBack_WhoseLoadFails_KeepsTheScopeOfTheFigures() => Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ =>
    {
        var vm = LoadedOnTheHotList();
        await vm.RefreshAsync(false, CancellationToken.None);
        vm.ShowWatchlistOnly = false;
        var away = vm.RefreshAsync(true, CancellationToken.None);
        Assert.Contains("All Active", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);
        vm.ShowWatchlistOnly = true;
        var back = vm.RefreshAsync(true, CancellationToken.None);
        Assert.Contains("Hot list", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);   // while it is read, too
        Assert.Equal(Visibility.Visible, vm.ExecutiveSummary.FiguresVisibility);
        await Task.WhenAll(away, back);                                  // no such source: both fail
        Assert.NotEqual("", vm.ErrorMessage);
        Assert.True(vm.IsWatchlistOnly);
        Assert.Contains("Hot list  1 projects", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);
        Assert.Equal(Visibility.Visible, vm.ExecutiveSummary.FiguresVisibility);
        Assert.DoesNotContain("All Active", ((Kor.Operations.Services.IAiContextProvider)vm.ExecutiveSummary).BuildContext(), StringComparison.Ordinal);
    }, timeoutSeconds: 120);

    [Fact]
    public void AnOverviewScope_ShowsItsTotalsAsSoonAsTheyAreIn_NotTheOldSummary() => Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ =>
    {
        var vm = LoadedOnTheHotList();
        await vm.RefreshAsync(false, CancellationToken.None);
        Cache(vm, watchlistOnly: false, Snap(3));
        vm.ShowWatchlistOnly = false;
        var seen = new List<(int Rows, Visibility Totals, Visibility Summary)>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.TotalsVisibility)) seen.Add((vm.Rows.Count, vm.TotalsVisibility, vm.ExecutiveSummary.FiguresVisibility)); };
        await vm.RefreshAsync(false, CancellationToken.None);
        // Announced: hidden while reading, then the new rows with the summary still held back, then both.
        Assert.Contains((3, Visibility.Visible, Visibility.Collapsed), seen);
        Assert.DoesNotContain(seen, s => s.Rows == 1 && s.Totals == Visibility.Visible);
        Assert.Equal(Visibility.Visible, vm.ExecutiveSummary.FiguresVisibility);
        Assert.Contains("All Active  3 projects", vm.ExecutiveSummary.ScopeEcho, StringComparison.Ordinal);
    }, timeoutSeconds: 120);

    [Fact]
    public void AnotherRange_ClearsBothPnls_WhileItIsRead() => Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ =>
    {
        var (billed, billedGrid) = Billed();
        Put(billed, nameof(billed.AppliedFilters), ((DateTime, DateTime, string?)?)(new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), null));
        Put(billed.ViewModel, nameof(billed.ViewModel.SummaryRevenue), "$1,234");
        billedGrid.ItemsSource = new[] { 1 };
        (billed.ViewModel.FromDate, billed.ViewModel.ToDate) = (new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));
        var load = billed.RefreshAsync(false);
        Assert.Null(billedGrid.ItemsSource);
        Assert.Equal("", billed.ViewModel.SummaryRevenue);
        Assert.Contains("Loading", billed.ViewModel.AsOfLabel, StringComparison.Ordinal);
        await load;
        Assert.Equal("", billed.ViewModel.AsOfLabel);

        var (gl, glGrid) = Gl();
        gl.ViewModel.SelectedTable = new AppFin.GlTableInfo { TableNo = 1500 };
        Put(gl, nameof(gl.AppliedFilters), ((short, string, DateTime, DateTime, string?, bool)?)((short)1500, "", new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), "", false));
        Put(gl.ViewModel, nameof(gl.ViewModel.SummaryRevenue), "$1,234");
        glGrid.ItemsSource = new[] { 1 };
        (gl.ViewModel.FromDate, gl.ViewModel.ToDate) = (new DateTime(2025, 1, 1), new DateTime(2025, 12, 31));
        load = gl.RefreshAsync(false);
        Assert.Null(glGrid.ItemsSource);
        Assert.Equal("", gl.ViewModel.SummaryRevenue);
        await load;

        // Leaving a mode takes its figures off the grid the two modes share.
        Put(gl, nameof(gl.AppliedFilters), ((short, string, DateTime, DateTime, string?, bool)?)((short)1500, "", new DateTime(2026, 1, 1), new DateTime(2026, 6, 30), "", false));
        glGrid.ItemsSource = new[] { 1 };
        gl.Cancel();
        Assert.Null(glGrid.ItemsSource);
    }, timeoutSeconds: 120);

    [Fact]
    public void AnotherPartnerYear_IsNotShownAsTheOldOne_WhileItIsRead() => Kor.Operations.App.Tests.PMTools.UiThread.Run(async _ =>
    {
        var answer = new TaskCompletionSource<IReadOnlyList<AppFin.BilledFinancialsService.PartnerBilledRevenueRow>>();
        var vm = PartnerVm((_, max, _) => max / 100 == 2026 ? Task.FromResult<IReadOnlyList<AppFin.BilledFinancialsService.PartnerBilledRevenueRow>>(new[]
        {
            new AppFin.BilledFinancialsService.PartnerBilledRevenueRow("E1", "Pat", "30001", "P", 202603, "CAD", 600m),
        }) : answer.Task);
        await vm.RefreshAsync(CancellationToken.None);
        Assert.Equal(Visibility.Visible, vm.FiguresVisibility);
        vm.SelectedYear = 2025;
        Assert.Equal(Visibility.Collapsed, vm.FiguresVisibility);
        Assert.Contains("2025", vm.DataStateMessage, StringComparison.Ordinal);
        answer.SetException(new InvalidOperationException("ODBC down"));
        for (var i = 0; i < 500 && vm.IsLoading; i++) await Task.Delay(10);
        Assert.Equal((2026, Visibility.Visible), (vm.SelectedYear, vm.FiguresVisibility));
    });

    [Fact]
    public void AnotherStaffPeriod_HidesTheOldRows_AndAFailureBringsThemBack() => Kor.Operations.App.Tests.PMTools.UiThread.Run(_ => OnTheApp(async () =>
    {
        var window = new Kor.Operations.PMTools.StaffUtilizationWindow(NoSource(), new Kor.Operations.App.Options.FinancialsOptions());
        var grid = (System.Windows.Controls.DataGrid)window.FindName("UtilGrid");
        window.ReadFromDeltek = (p, d) => new() { new Kor.Operations.PMTools.StaffUtilizationRow { EmployeeName = "Pat" } };
        await window.LoadAsync();
        Assert.Equal((1, Visibility.Visible), (grid.Items.Count, grid.Visibility));

        using var held = new ManualResetEventSlim();
        window.ReadFromDeltek = (p, d) => { held.Wait(TimeSpan.FromSeconds(20)); throw new InvalidOperationException("ODBC down"); };
        var box = (System.Windows.Controls.ComboBox)window.FindName("PeriodBox");
        var first = box.SelectedItem;
        box.SelectedIndex = box.SelectedIndex == 0 ? 1 : 0;              // the picker's own handler starts the load
        Assert.NotEqual(Visibility.Visible, grid.Visibility);
        held.Set();
        for (var i = 0; i < 1000 && !Words(window, "StatusText").StartsWith("Could not", StringComparison.Ordinal); i++) await Task.Delay(10);
        Assert.Equal((first, Visibility.Visible), (box.SelectedItem, grid.Visibility));
        return new Shown(false, "");
    }), timeoutSeconds: 120);

    /// <summary>The panels of figures on each page hide with the property the cases above test (text of the XAML).</summary>
    [Theory]
    [InlineData("Financials/ExecutiveSummaryView.xaml", "FiguresVisibility", 2)]
    [InlineData("Financials/PartnerFinancialsView.xaml", "FiguresVisibility", 3)]
    [InlineData("Financials/FinancialsWindow.xaml", "TotalsVisibility", 7)]
    [InlineData("PMTools/PmCapacityWindow.xaml", "FiguresVisibility", 3)]
    [InlineData("PMTools/WorkloadMeetingWindow.xaml", "FiguresVisibility", 1)]
    [InlineData("PMTools/HistoricalAnalyticsWindow.xaml", "FiguresVisibility", 1)]
    public void ThePanelsOfFigures_AreBound(string page, string property, int panels)
    {
        var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", page));
        Assert.Equal(panels, Regex.Matches(xaml, "Visibility=\"\\{Binding " + property + "\\}\"").Count);
        Assert.Contains("{Binding " + (page.EndsWith("ExecutiveSummaryView.xaml", StringComparison.Ordinal) ? "FiguresMessage" : "DataStateMessage"), xaml, StringComparison.Ordinal);
    }

    // ── the screens, with no source ──

    private static Kor.Operations.App.Options.DeltekOdbcOptions NoSource() => new() { Dsn = "KorFinClassCheckC3NoSuchDsn", OdbcDsn = "KorFinClassCheckC3NoSuchDsn", Catalog = "NoSuchCatalog" };

    private static AppFin.FinancialsSnapshot Snap(int jobs) => new()
    {
        RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36,
        Rows = Enumerable.Range(1, jobs).Select(i => new AppFin.FinancialsProjectRow { Wbs1 = $"3100{i}-01", Name = "Job", Pm = "Pat", Org = "CAD", Fee = 1000 }).ToList(),
    };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Put(object o, string property, object? value) => o.GetType().GetProperty(property, Any)!.SetValue(o, value);

    /// <summary>A snapshot in the service's own cache, so the next unforced load of that scope is a good one.</summary>
    private static void Cache(AppFin.FinancialsViewModel vm, bool watchlistOnly, AppFin.FinancialsSnapshot snap)
    {
        var svc = typeof(AppFin.FinancialsViewModel).GetField("_svc", Any)!.GetValue(vm)!;
        void Set(string field, object? value) => svc.GetType().GetField(field, Any)!.SetValue(svc, value);
        Set("_cache", snap);
        Set("_cacheWatchlistOnly", (bool?)watchlistOnly);
        Set("_cacheTargetMode", (bool?)vm._odbcOptions!.UseTargetRateBudget);
        // B1/B5 (row 10464): the cache is reused only at the rates it was built with.
        Set("_cacheRates", (vm._odbcOptions.EngRate, vm._odbcOptions.DraftRate, vm._odbcOptions.TargetBillingRate, vm._odbcOptions.UseTargetRateBudget));
    }

    /// <summary>The Financials window's real view model with no Deltek source and no trend database. The trend store fails on its
    /// connection text, not on a server that does not answer: that failure counts in the app's one circuit breaker
    /// (RetryPolicy.Pipeline), which would then refuse the LocalDB tests that run after this class.</summary>
    private static AppFin.FinancialsViewModel NewFinancials()
    {
        var (odbc, fin) = (NoSource(), new Kor.Operations.App.Options.FinancialsOptions());
        var svc = new AppFin.FinancialsService(odbc, fin);
        var store = new Kor.Operations.Data.SqlFinancialPortfolioSnapshotStore("not a connection string");
        return new(svc, store, new AppFin.ExecutiveSummaryViewModel(new AppFin.ExecutiveSummaryService(svc, store, new AppFin.ExecutiveSummaryDeltekLoader(odbc, fin))),
            new AppFin.PartnerFinancialsViewModel(new AppFin.BilledFinancialsService(odbc, fin), fin), odbc, fin);
    }

    private static AppFin.FinancialsViewModel LoadedOnTheHotList()
    {
        var vm = NewFinancials();
        Cache(vm, watchlistOnly: true, Snap(1));
        return vm;
    }

    private static async Task<Shown> FinancialsPage(int section)
    {
        var vm = NewFinancials();
        vm.SectionIndex = section;
        await vm.RefreshAsync(false, CancellationToken.None);
        Assert.Equal(Visibility.Visible, section == 0 ? vm.DataStateVisibility : vm.NotLoadedVisibility);
        return new(vm.TotalsVisibility == Visibility.Visible || vm.PortfolioVisibility == Visibility.Visible, vm.ErrorMessage + " " + vm.DataStateMessage);
    }

    private static (System.Windows.Controls.DataGrid Grid, System.Windows.Controls.Canvas Net, System.Windows.Shapes.Polyline Line, System.Windows.Controls.Canvas Rev,
        System.Windows.Controls.Primitives.UniformGrid A, System.Windows.Controls.Primitives.UniformGrid B) Parts() => (new(), new(), new(), new(), new(), new());

    private static (AppFin.GlProfitLossPresenter, System.Windows.Controls.DataGrid) Gl()
    {
        var (o, s) = (new Kor.Operations.App.Options.FinancialsOptions(), Parts());
        return (new(new System.Windows.Controls.Border(), new AppFin.GlProfitLossService(NoSource(), o), o, s.Grid, s.Net, s.Line, s.Rev, s.A, s.B), s.Grid);
    }

    private static (AppFin.BilledFinancialsPresenter, System.Windows.Controls.DataGrid) Billed()
    {
        var (o, s) = (new Kor.Operations.App.Options.FinancialsOptions(), Parts());
        return (new(new AppFin.BilledFinancialsService(NoSource(), o), o, s.Grid, s.Net, s.Line, s.Rev, s.A, s.B), s.Grid);
    }

    private static AppFin.PartnerFinancialsViewModel PartnerVm(Func<int, int, CancellationToken, Task<IReadOnlyList<AppFin.BilledFinancialsService.PartnerBilledRevenueRow>>> load)
    {
        var o = new Kor.Operations.App.Options.FinancialsOptions();
        return new(new AppFin.BilledFinancialsService(NoSource(), o), o, load, () => new DateTime(2026, 12, 21));
    }

    private static string Words(Window window, string name) => ((System.Windows.Controls.TextBlock)window.FindName(name)).Text;

    /// <summary>Runs a body that builds a real window, with the app's resources, on its own pumped UI thread.</summary>
    private static Task<Shown> OnTheApp(Func<Task<Shown>> body)
    {
        Shown? shown = null;
        FinancialsWindowRenderTests.WithTheApp(() =>
        {
            Exception? failure = null;
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            var frame = new System.Windows.Threading.DispatcherFrame();
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { shown = await body(); }
                catch (Exception ex) { failure = ex; }
                finally { frame.Continue = false; }
            }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        });
        return Task.FromResult(shown!);
    }
}

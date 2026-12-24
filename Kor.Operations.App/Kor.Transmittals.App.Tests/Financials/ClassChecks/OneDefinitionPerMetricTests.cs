#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;
using PartnerRow = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Financials class check C2 (board row 10469, office rule 11): ONE METRIC, ONE DEFINITION. The class: one metric is
/// computed or described in two places (two formulas, a copied method, a tooltip or dictionary text written apart from
/// the code) and the two drift, so the screen, its detail, its tooltip and the KPI Dictionary disagree. Codex 20 Dec:
/// D17 D18 D20 D22 D24 D74 D77 D86 D87 D92 D95 D96.
///
/// COMPARES, part (a), the dictionary and the screens:
///  - every metric Key a screen names (every <c>FinancialMetricTooltip Key=</c> in every app XAML, every prefixed key
///    literal in app C#) resolves through the production <c>TryGetTooltipText</c>;
///  - no two definitions share a display name (the 8 found on 21 Dec are a known list the test asserts on, row 10464);
///  - no DataGrid column on a Financials / PM Tools screen whose header IS a dictionary display name carries its own
///    literal tooltip (known list, so a new one fails);
///  - the Overview's Budget Src tooltip and the HoursBudgeted entry name exactly the budget sources FinancialsService
///    writes (D96; read from the source, the service needs Deltek).
/// COMPARES, part (b), metrics computed by two code paths, the same synthetic input through both production paths:
///  - every column of the PM and DM summary grids (from the XAML) against the figure the detail panel shows for the
///    same row (D20);
///  - the Partner Financials header streak against the project streak, over every subset of six months (D74);
///  - the project detail badge against its risk drivers, over a sweep of hours, budgets and billing (D87);
///  - every method name declared in two or more Financials / PM Tools types (found by reflection) must be classified:
///    both copies call one shared rule (read from the IL), or a stated reason they are different things (D77, D22);
///  - D18 (Overview vs Analytics budget): both call AnalyticsThresholds.TargetRateBudgetHours (Ian 21 Dec, built), USD in CAD first, peers only in peer mode.
/// DOES NOT COMPARE: what any description SAYS against what the code does, beyond the budget sources (D24, D92, D96's
/// other entries are their own tests in AnalyticsAuditW2Tests / FinancialsSharedAuditFixesTests); D17 and D86 (the
/// Overview half is SQL only Deltek runs: no offline path, not covered here); literal tooltips on columns whose header
/// is not a display name exactly (e.g. "Billed/Hours" vs the entry's "Billed / Hours"); tooltips inside a header
/// template (the column's ToolTip attribute and its HeaderStyle ToolTip setter are read); template columns of the PM /
/// DM grids; the WPF rendering.
/// SAME-CLASS FAULTS IT WOULD NOT CATCH: a detail panel or tooltip that restates a metric under a different name with
/// its own wording (e.g. the PM grid's "Billed" tooltip still says "Weighted % of fee billed" while the detail says
/// unposted invoices are included); an inline copy of a formula inside a larger method (D18's Analytics budget is
/// inline in a SQL reader loop, so the copy detector cannot see it by name).
/// </summary>
public sealed class OneDefinitionPerMetricTests
{
    private static string Root => XamlStaticResourceOrderTests.GetRepoRoot();
    private static string App => Path.Combine(Root, "Kor.Operations.App");

    private static IEnumerable<string> AppFiles(string pattern) => Directory
        .EnumerateFiles(App, pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                 && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                 && !f.Contains("Kor.Transmittals.App.Tests", StringComparison.OrdinalIgnoreCase));

    private static string Rel(string f) => Path.GetRelativePath(Root, f).Replace('\\', '/');

    // ── billing: one Earned expression, one Billed one (P1 of the Deltek proof, 21 Dec 2026) ──────

    /// <summary>
    /// Pay (Compensation/CompensationService.cs) still has the old rule twice, on purpose: what it pays on is Ian's to change.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> KnownEarnedCopies = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Kor.Operations.App/Compensation/CompensationService.cs"] = 2,
    };

    /// <summary>
    /// P1: "BilledFee, else Revenue" was written out in 24 places in 7 files, most of them read as "billed", and counted
    /// 18,806.96 twice. It is EARNED and is written once, BillingSql.Earned. COVERS: every .cs file of the app, Business, the
    /// MCP server, the opportunities projects and the tools: a SQL CASE or COALESCE / ISNULL / NULLIF choice between BilledFee
    /// and Revenue. DOES NOT COVER: .sql scripts (db/KorTransmittals/008 has it), the choice made in C# on two values read
    /// apart, or a caller that uses BillingSql.Earned for a figure labelled billed.
    /// </summary>
    [Fact]
    public void TheEarnedRule_IsWrittenOnce()
    {
        var copy = new Regex(@"CASE\s+WHEN\s+[^""]{0,40}?\bBilledFee\b[^""]{0,120}?\bRevenue\b|\b(?:COALESCE|ISNULL)\s*\(\s*(?:NULLIF\s*\(\s*)?[\w.{}]*BilledFee\b[^""]{0,40}?\bRevenue\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        var files = 0;
        foreach (var f in ProductFiles("*.cs"))
        {
            files++;
            var n = copy.Matches(File.ReadAllText(f)).Count;
            if (n > 0) found[Rel(f)] = n;
        }
        Assert.True(files > 500, $"only {files} files read: the scan is broken");
        Assert.Equal(1, found.GetValueOrDefault("Kor.Operations.Business/BillingSql.cs"));
        var bad = found.Where(x => x.Key != "Kor.Operations.Business/BillingSql.cs" && x.Value != KnownEarnedCopies.GetValueOrDefault(x.Key))
            .Select(x => $"{x.Key}: {x.Value}").OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.True(bad.Count == 0, $"copies of the Earned rule (use BillingSql.Earned; for billed to date use BillingSql.BilledPerWbs1): {string.Join("; ", bad)}");
    }

    /// <summary>
    /// P2: every read that adds up P&amp;L money over the ledgers goes through LedgerSql (all four, SkipGL = 'Y' left out).
    /// COVERS: any "FROM ...dbo.LedgerAP / LedgerEX / LedgerMisc" in the product code. DOES NOT COVER: LedgerAR alone (invoices),
    /// or the cash overlay, which adds bank accounts and is proved on its own.
    /// </summary>
    [Fact]
    public void TheLedgers_AreReadThroughOneRule()
    {
        var bad = ProductFiles("*.cs").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bFROM\s+\S*dbo\.Ledger(?:AP|EX|Misc)\b", RegexOptions.CultureInvariant)
                .Select(m => $"{Rel(f)}: {m.Value}"))
            .Where(x => !x.StartsWith("Kor.Operations.Mcp/Ai/AskService.cs", StringComparison.Ordinal)).ToList();   // an example for free queries
        Assert.True(bad.Count == 0, "ledger reads outside LedgerSql.AllPostingLines: " + string.Join("; ", bad));
        var uses = new[] { "BilledFinancialsService.cs", "GlProfitLossService.cs" }.ToDictionary(f => f, f => Regex.Matches(
            File.ReadAllText(Path.Combine(Root, "Kor.Operations.Business", f)), @"LedgerSql\.AllPostingLines\(").Count);
        Assert.Equal(2, uses["BilledFinancialsService.cs"]);   // the lines and their month drill
        Assert.Equal(2, uses["GlProfitLossService.cs"]);       // the month drill, and the check of every line (1-16a)
    }

    /// <summary>
    /// Item 6, 21 Dec: no open invoice has a due date, so an age is days since the invoice date and no Financials or Analytics text
    /// may call it past due or overdue. COVERS: the screens, their code and the dictionary, by text. DOES NOT COVER: names in code, or
    /// the meeting report, whose "overdue" is a job's deadline and not an invoice (third review, 3-33).
    /// </summary>
    [Fact]
    public void NoArText_CallsAnAgePastDue()
    {
        var word = new Regex(@"past[- ]due|overdue", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var bad = AppFiles("*.xaml").Concat(AppFiles("*.cs")).Where(f => Rel(f) is var r && (r.Contains("/Financials/", StringComparison.Ordinal) || r.Contains("/PMTools/", StringComparison.Ordinal)) && !r.EndsWith("/WorkloadMeetingReport.cs", StringComparison.Ordinal))
            .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (l, Where: $"{Rel(f)}:{i + 1}")))
            .Where(x => word.IsMatch(x.l) && !x.l.TrimStart().StartsWith("//", StringComparison.Ordinal) && !x.l.TrimStart().StartsWith("<!--", StringComparison.Ordinal))
            .Select(x => x.Where).ToList();
        Assert.True(bad.Count == 0, "these say past due or overdue: " + string.Join("; ", bad));
    }

    private static IEnumerable<string> ProductFiles(string pattern)
        => new[] { "Kor.Operations.App", "Kor.Operations.Business", "Kor.Operations.Mcp", "Kor.Opportunities.Data", "tools" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root, d), pattern, SearchOption.AllDirectories))
            .Where(f => Rel(f) is var r && !r.Contains("/bin/", StringComparison.Ordinal) && !r.Contains("/obj/", StringComparison.Ordinal)
                     && !r.Contains(".Tests/", StringComparison.Ordinal));

    // ── (a) the dictionary and the screens ─────────────────────────────────────────────────────

    [Fact]
    public void EveryMetricKeyAScreenNames_ResolvesInTheDictionary()
    {
        var named = new List<(string Key, string Where)>();
        foreach (var f in AppFiles("*.xaml"))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"FinancialMetricTooltip\s+Key=([A-Za-z0-9_]+)"))
                named.Add((m.Groups[1].Value, Rel(f)));

        // Key literals in C#: a quoted word whose prefix (before the first _) is a prefix the dictionary uses 3+ times.
        var prefixes = FinancialMetricDefinitions.Definitions.Keys.Where(k => k.Contains('_'))
            .GroupBy(k => k[..k.IndexOf('_')], StringComparer.Ordinal).Where(g => g.Count() >= 3).Select(g => g.Key).ToHashSet();
        var literal = new Regex("\"(" + string.Join("|", prefixes.Select(Regex.Escape)) + @")_[A-Za-z0-9_]+""");
        foreach (var f in AppFiles("*.cs").Where(f => !f.Replace('\\', '/').Contains("/MetricDefinitions/", StringComparison.Ordinal)))
            foreach (Match m in literal.Matches(File.ReadAllText(f)))
                named.Add((m.Value.Trim('"'), Rel(f)));

        Assert.True(named.Count > 100, $"only {named.Count} keys found on screens: the scan is broken");
        var missing = named.Where(n => FinancialMetricDefinitions.TryGetTooltipText(n.Key) is null)
            .Select(n => $"{n.Key} ({n.Where})").Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0,
            $"{missing.Count} of {named.Count} metric keys named by a screen have no dictionary text: " + string.Join("; ", missing));
    }

    /// <summary>D95's remaining instances: the 8 found 21 Dec were each folded (one metric, one entry, the second key an
    /// alias) or renamed (two metrics, two names) by fin-r2c, row 10464. Empty: a shared name fails.</summary>
    private static readonly string[] KnownSharedDisplayNames = Array.Empty<string>();

    [Fact]
    public void AFoldedKey_IsNotASecondEntry_AndReadsItsMetricsOneText()
    {
        // Row 10464: a folded key keeps working for its caller but the dictionary shows the metric once.
        var faults = new List<string>();
        foreach (var (alias, canonical) in FinancialMetricDefinitions.Aliases)
        {
            if (FinancialMetricDefinitions.Definitions.ContainsKey(alias)) faults.Add($"{alias} is an alias and still an entry");
            if (!FinancialMetricDefinitions.Definitions.ContainsKey(canonical)) faults.Add($"{alias} points at {canonical}, which is no entry");
            else if (FinancialMetricDefinitions.TryGetTooltipText(alias) != FinancialMetricDefinitions.TryGetTooltipText(canonical))
                faults.Add($"{alias} does not read {canonical}'s text");
            if (FinancialMetricDefinitions.TryGetAiMethodology(alias) is null) faults.Add($"{alias} has no methodology");
        }
        Assert.True(FinancialMetricDefinitions.Aliases.Count >= 4, "the folded keys are gone: the test is stale");
        Assert.True(faults.Count == 0, string.Join("; ", faults));
    }

    [Fact]
    public void TheDeliveryRiskEntry_SaysWhatTheBadgeComputes()
    {
        // The one Delivery Risk entry (row 10464): its levels are DeliveryConfidenceCalculator's, at its thresholds.
        var text = FinancialMetricDefinitions.TryGetTooltipText("PmTools_DeliveryRisk") ?? "";
        var faults = new List<string>();
        foreach (var expected in new[]
                 {
                     $"more than {AnalyticsThresholds.DeliveryCriticalGapThreshold * 100:0} percentage points",
                     $"more than {AnalyticsThresholds.DeliveryGapThreshold * 100:0} percentage points",
                     $"below {AnalyticsThresholds.WatchRemainingFraction * 100:0}% of the total budgeted hours",
                 })
            if (!text.Contains(expected, StringComparison.Ordinal)) faults.Add($"does not say '{expected}'");
        if (text.Contains("exceeds contracted fee", StringComparison.OrdinalIgnoreCase))
            faults.Add("says Critical is billing past the fee, which the badge never tests");
        Assert.True(faults.Count == 0, "Delivery Risk entry: " + string.Join("; ", faults));
    }

    [Fact]
    public void NoTwoDefinitionsShareADisplayName_BeyondTheKnownList()
    {
        var shared = FinancialMetricDefinitions.Definitions.Values
            .GroupBy(d => d.DisplayName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => string.Join(" / ", g.Select(d => d.Key)), StringComparer.OrdinalIgnoreCase);

        var added = shared.Keys.Except(KnownSharedDisplayNames, StringComparer.OrdinalIgnoreCase).Select(k => $"{k} = {shared[k]}").ToList();
        Assert.True(added.Count == 0, "D95 class: a display name now names two definitions: " + string.Join("; ", added));
        var gone = KnownSharedDisplayNames.Except(shared.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(gone.Count == 0, "Fixed, take it off KnownSharedDisplayNames: " + string.Join("; ", gone));
    }

    /// <summary>A Financials / PM Tools grid column headed with a dictionary display name and carrying its own literal
    /// tooltip: two texts for one metric. Known on 21 Dec (file|header), row 10464.</summary>
    private static readonly string[] KnownLiteralTooltipsOnDictionaryColumns =
    {
        // Metrics: none. The C2 ledger's NEW INSTANCES were moved onto the dictionary by fin-r2c (FinancialsWindow's four)
        // and fin-r2g (HistoricalAnalyticsWindow's "Total Fee"), row 10464.
        // Identity fields, not figures (allowed: a field's name, nothing computed).
        "Kor.Operations.App/Financials/FinancialsWindow.xaml|Drafting Manager",
        "Kor.Operations.App/Financials/FinancialsWindow.xaml|Opened",
        "Kor.Operations.App/Financials/FinancialsWindow.xaml|Phase",
        "Kor.Operations.App/Financials/FinancialsWindow.xaml|Project #",
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Drafting Manager",
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Project Manager",
        // Found when the check began reading HeaderStyle setters (fin-r2g, row 10464): identity fields too.
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Phase",
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Project #",
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Project Name",
        "Kor.Operations.App/PMTools/HistoricalAnalyticsWindow.xaml|Status",
    };

    /// <summary>A grid column's header tooltip, wherever the column sets it: its own ToolTip attribute
    /// (ToolTipService.ToolTip), else a ToolTip setter in its HeaderStyle (row 10464, fin-r2g: the setter form used to
    /// get past these checks).</summary>
    private static string? ColumnTooltip(XElement col) => OwnTooltip(col) ?? HeadingStyleTooltip(col);

    private static string? OwnTooltip(XElement col)
        => col.Attributes().FirstOrDefault(a => a.Name.LocalName.EndsWith("ToolTip", StringComparison.Ordinal))?.Value;

    private static string? HeadingStyleTooltip(XElement col)
        => col.Elements().Where(e => e.Name.LocalName.EndsWith(".HeaderStyle", StringComparison.Ordinal))
                 .Descendants().Where(s => s.Name.LocalName == "Setter" && (string?)s.Attribute("Property") == "ToolTip")
                 .Select(s => (string?)s.Attribute("Value")).FirstOrDefault();

    private static IEnumerable<XElement> GridColumns(XElement grid) => grid.Elements().Where(e => e.Name.LocalName == "DataGrid.Columns").Elements()
        .Where(e => e.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal) && e.Name.LocalName.EndsWith("Column", StringComparison.Ordinal));

    /// <summary>
    /// Row 10464, 22 Dec 2026: 116 grid columns had a tooltip that WPF never handed to their heading, so nobody could read one.
    /// COMPARES: every DataGrid in every XAML file of the app that sets a tooltip on a column, drawn with those columns and their
    /// HeaderStyle tooltips, against the tooltip each drawn heading carries; and that the app registers the carrier at start.
    /// DOES NOT COMPARE: a grid whose columns are made in code, a tooltip inside a heading's own content, or the popup itself.
    /// A same-class fault it would NOT catch: a heading whose custom template covers it with an element that has another tooltip.
    /// </summary>
    [Fact]
    public void EveryColumnTooltip_ReachesItsHeading() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var faults = new List<string>();
        var (tips, files) = (0, new HashSet<string>());
        foreach (var f in AppFiles("*.xaml"))
            foreach (var xaml in XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "DataGrid"))
            {
                var columns = GridColumns(xaml).ToList();
                if (!columns.Any(c => OwnTooltip(c) is not null)) continue;
                files.Add(Rel(f));
                var grid = new System.Windows.Controls.DataGrid { AutoGenerateColumns = false, HeadersVisibility = System.Windows.Controls.DataGridHeadersVisibility.Column };
                var expected = new Dictionary<System.Windows.Controls.DataGridColumn, (string Header, string Tip)>();
                foreach (var c in columns)
                {
                    var header = (string?)c.Attribute("Header") ?? c.Name.LocalName;
                    var column = new System.Windows.Controls.DataGridTextColumn { Header = header, Width = 60 };
                    if (OwnTooltip(c) is { } own)
                    {
                        System.Windows.Controls.ToolTipService.SetToolTip(column, own);
                        expected[column] = (header, own);
                    }
                    if (HeadingStyleTooltip(c) is { } styled)
                        column.HeaderStyle = new System.Windows.Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) { Setters = { new System.Windows.Setter(System.Windows.FrameworkElement.ToolTipProperty, styled) } };
                    grid.Columns.Add(column);
                }
                tips += expected.Count;
                var host = new System.Windows.Window { Content = grid };
                var size = new System.Windows.Size(60 * columns.Count + 200, 200);
                grid.Measure(size);
                grid.Arrange(new System.Windows.Rect(size));
                grid.UpdateLayout();
                Kor.Operations.App.Tests.PMTools.InspectionsWindowRenderTests.DrainDispatcher();
                var carried = Headings(grid).Where(h => h.Column is not null).ToDictionary(h => h.Column, h => TooltipText(h.ToolTip));
                GC.KeepAlive(host);
                foreach (var (column, (header, tip)) in expected)
                    if (tip.StartsWith("{Binding", StringComparison.Ordinal)) faults.Add($"{Rel(f)} '{header}': a binding on a column has nothing to bind to");
                    else if (!carried.TryGetValue(column, out var shown) || shown != tip) faults.Add($"{Rel(f)} '{header}'");
            }
        Assert.True(tips >= 100 && files.Count >= 4, $"only {tips} column tooltips in {files.Count} files found: the scan is broken");
        Assert.True(faults.Count == 0, $"{faults.Count} of {tips} column tooltips do not reach their heading: " + string.Join("; ", faults));
        Assert.Contains("GridHeadingTooltip.Register();", File.ReadAllText(Path.Combine(App, "App.xaml.cs")));
    });

    /// <summary>Row 10464, 22 Dec 2026: the column texts were read against the code before they were shown for the first time.
    /// COMPARES: the count read, and the claims found untrue then. DOES NOT COMPARE: what the other texts say; a reworded or a new
    /// text is caught only by the count, when it adds one.</summary>
    [Fact]
    public void TheColumnTexts_AreTheOnesReadAgainstTheCode_AndTheUntrueClaimsAreGone()
    {
        var texts = AppFiles("*.xaml").SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "DataGrid").SelectMany(GridColumns)
            .Select(c => (Where: $"{Path.GetFileName(f)} '{(string?)c.Attribute("Header")}'", Binding: (string?)c.Attribute("Binding") ?? "", Tip: OwnTooltip(c) ?? "")))
            .Where(t => t.Tip.Length > 0 && !t.Tip.StartsWith("{", StringComparison.Ordinal)).ToList();
        Assert.True(texts.Count == 91, $"{texts.Count} literal column texts, 91 were read: read the new one against its code, then change the count");
        var faults = new List<string>();
        foreach (var t in texts)
        {
            if (t.Tip.Contains("being posted", StringComparison.Ordinal)) faults.Add($"{t.Where}: the months are invoices; a partial one is under 40% of the usual month (MarkPartialMonths), whatever is posted");
            if (t.Tip.Contains("ideal target rate", StringComparison.Ordinal)) faults.Add($"{t.Where}: one target rate makes every budget, from another fee than this median's");
            if (t.Tip.Contains("SD/DD/CD/CA", StringComparison.Ordinal)) faults.Add($"{t.Where}: leaves out PD, a phase the column shows");
            if (t.Binding.Contains("WithUnposted", StringComparison.Ordinal) && !t.Tip.Contains("posted", StringComparison.Ordinal)) faults.Add($"{t.Where}: does not say it counts invoices not yet posted");
        }
        Assert.True(faults.Count == 0, string.Join("; ", faults));
        Assert.DoesNotContain("posted", BoolToActualLabelConverter.Partial);
    }

    /// <summary>Third review, class K10: sentences found untrue, by row. Those of package 5 are gone and may not come back; one is left in another
    /// package's file and is listed with it.</summary>
    private static readonly (string Row, string Sentence, string? OpenIn)[] SentencesFoundUntrue =
    {
        ("1-47", "The last entry, December", null),                        // it did not say as of when
        ("3-28", "ully-burdened labor cost", null), ("3-28", "ully-loaded labor cost", null), ("3-28", "to break even on their", null),
        ("3-30b", "what the job has cost KOR", null),
        ("3-33", "due in the next {weeks} weeks", null),
        ("3-39", "the estimate is a formula on the fee", null),            // it is not in peer mode
        ("3-39", "the estimate, which is a formula on the fee", "Kor.Operations.Mcp/Ai/AskService.cs"),
    };

    /// <summary>COMPARES: the sentences above against the text of every .cs and .xaml file of the app, Business, the MCP server and the tools;
    /// and how many definition and caveat texts hold a word that claims a lot (always, every, never, only, add up, match ...), a count that
    /// may only fall: each was not read against its code (the plan's "not yet proven" baseline). DOES NOT COMPARE: a sentence reworded and
    /// still untrue. A SAME-CLASS FAULT IT WOULD NOT CATCH: a new untrue sentence with none of those words.</summary>
    [Fact]
    public void TheSentencesFoundUntrue_AreGone_AndNoNewClaimIsAddedUnread()
    {
        var texts = ProductFiles("*.cs").Concat(ProductFiles("*.xaml")).Select(f => (File: Rel(f), Text: File.ReadAllText(f))).ToList();
        Assert.True(texts.Count > 500, $"only {texts.Count} files read: the scan is broken");
        var back = SentencesFoundUntrue.SelectMany(s => texts.Where(t => t.File != s.OpenIn && t.Text.Contains(s.Sentence, StringComparison.Ordinal)).Select(t => $"{s.Row} in {t.File}: {s.Sentence}")).ToList();
        Assert.True(back.Count == 0, "untrue sentences: " + string.Join("; ", back));

        var claim = new Regex(@"\b(?:always|every|all|never|only|adds? up|reconciles?|match(?:es)?|by construction|equals|capped|fully|actual|locked in)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var shown = FinancialMetricDefinitions.Definitions.Values.Select(d => d.Description)
            .Concat(typeof(FinancialCaveats).GetFields().Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetValue(null)!)).ToList();
        var claims = shown.Count(t => claim.IsMatch(t));
        Assert.True(claims <= TextsWithAClaimNotYetProven, $"{claims} of {shown.Count} texts claim a lot, {TextsWithAClaimNotYetProven} did on 23 Dec: read the new one against its code, then change the count");
    }
    private const int TextsWithAClaimNotYetProven = 103;

    [Fact]
    public void AHeadingsOwnTooltip_IsKept_AndAReusedHeadingFollowsItsColumn() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var column = new System.Windows.Controls.DataGridTextColumn { Header = "A", Width = 60 };
        System.Windows.Controls.ToolTipService.SetToolTip(column, "the column's");
        var other = new System.Windows.Controls.DataGridTextColumn { Header = "B", Width = 60, HeaderStyle = new System.Windows.Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) { Setters = { new System.Windows.Setter(System.Windows.FrameworkElement.ToolTipProperty, "the heading's") } } };
        System.Windows.Controls.ToolTipService.SetToolTip(other, "never shown");
        var grid = new System.Windows.Controls.DataGrid { AutoGenerateColumns = false, Columns = { column, other } };
        var host = new System.Windows.Window { Content = grid };
        grid.Measure(new System.Windows.Size(400, 200));
        grid.Arrange(new System.Windows.Rect(0, 0, 400, 200));
        grid.UpdateLayout();
        GC.KeepAlive(host);
        System.Windows.Controls.Primitives.DataGridColumnHeader Of(System.Windows.Controls.DataGridColumn c) => Headings(grid).Single(h => h.Column == c);
        Assert.Equal("the heading's", Of(other).ToolTip);
        Assert.Equal("the column's", TooltipText(Of(column).ToolTip));
        // The column's text changes, then goes: the heading follows when the pointer comes to it.
        foreach (var now in new[] { "another", null })
        {
            System.Windows.Controls.ToolTipService.SetToolTip(column, now);
            Of(column).RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            Assert.Equal(now, Of(column).ToolTip is null ? null : TooltipText(Of(column).ToolTip));
        }
    });

    private static IEnumerable<System.Windows.Controls.Primitives.DataGridColumnHeader> Headings(System.Windows.DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is System.Windows.Controls.Primitives.DataGridColumnHeader h) yield return h;
            foreach (var g in Headings(c)) yield return g;
        }
    }

    private static string? TooltipText(object? tip) => tip switch
    {
        System.Windows.Controls.ToolTip t => TooltipText(t.Content),
        System.Windows.Controls.TextBlock b => b.Text,
        _ => tip as string,
    };

    private static IEnumerable<string> ScreenXaml() => AppFiles("*.xaml").Where(f =>
    {
        var r = f.Replace('\\', '/');
        return r.Contains("/Financials/", StringComparison.Ordinal) || r.Contains("/PMTools/", StringComparison.Ordinal);
    });

    [Fact]
    public void NoGridColumnNamedByTheDictionary_CarriesItsOwnTooltipText()
    {
        var names = FinancialMetricDefinitions.Definitions.Values.Select(d => d.DisplayName.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        var columns = 0;
        foreach (var f in ScreenXaml())
        {
            var doc = XDocument.Load(f);
            foreach (var col in doc.Descendants().Where(e => e.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal)
                                                          && e.Name.LocalName.EndsWith("Column", StringComparison.Ordinal)))
            {
                columns++;
                var header = (string?)col.Attribute("Header");
                if (header is null || !names.Contains(header.Trim())) continue;
                var tip = ColumnTooltip(col);
                if (tip is null || tip.TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
                found.Add($"{Rel(f)}|{header.Trim()}");
            }
        }
        Assert.True(columns > 50, $"only {columns} grid columns found: the scan is broken");
        var added = found.Except(KnownLiteralTooltipsOnDictionaryColumns, StringComparer.Ordinal).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0,
            $"{added.Count} grid columns (of {columns}) are headed with a dictionary name but say their own text: " + string.Join("; ", added));
        var gone = KnownLiteralTooltipsOnDictionaryColumns.Except(found, StringComparer.Ordinal).ToList();
        Assert.True(gone.Count == 0, "Fixed, take it off the known list: " + string.Join("; ", gone));
    }

    /// <summary>Row 10464: a grid column that shows a with-unposted figure (its binding ends in WithUnposted, or WithUnpostedText) and takes
    /// its tooltip from the dictionary must get an entry whose HOW IT IS CALCULATED counts the unposted invoices, so the
    /// key matches what the column shows. Reads the column's ToolTip attribute and its HeaderStyle ToolTip setter
    /// (ColumnTooltip). Would NOT catch: a tooltip inside a header template (DataGridTemplateColumn.Header content), or a
    /// figure that includes unposted invoices under another binding name.</summary>
    [Fact]
    public void AColumnShowingUnpostedBilling_TakesAnEntryThatCountsIt()
    {
        var keyed = new List<(string Where, string Path, string Key)>();
        foreach (var f in ScreenXaml())
            foreach (var col in XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "DataGridTextColumn"))
            {
                var tip = ColumnTooltip(col) ?? "";
                var key = Regex.Match(tip,@"FinancialMetricTooltip\s+Key=([A-Za-z0-9_]+)");
                var path = Regex.Match((string?)col.Attribute("Binding") ?? "", @"^\{Binding\s+(?:Path=)?([A-Za-z0-9_]+)");
                if (key.Success && path.Success && path.Groups[1].Value.EndsWith("WithUnposted", StringComparison.Ordinal) || key.Success && path.Groups[1].Value.EndsWith("WithUnpostedText", StringComparison.Ordinal))
                    keyed.Add(($"{Rel(f)}|{col.Attribute("Header")?.Value}", path.Groups[1].Value, key.Groups[1].Value));
            }
        Assert.True(keyed.Count >= 2, $"only {keyed.Count} with-unposted columns take a dictionary tooltip (FinancialsWindow's two % Billed columns should)");
        var faults = keyed.Where(k => !(FinancialMetricDefinitions.TryGetAiMethodology(k.Key) ?? "").Contains("not yet posted", StringComparison.OrdinalIgnoreCase))
            .Select(k => $"{k.Where} shows {k.Path} but {k.Key}'s calculation does not count unposted invoices").ToList();
        Assert.True(faults.Count == 0, string.Join("; ", faults));
    }

    [Fact]
    public void TheBudgetSourceTooltipAndTheDictionary_NameExactlyTheSourcesTheOverviewWrites()
    {
        // The sources FinancialsService writes into BudgetSource: the named list it writes from (review 5890 minor, row
        // 10464 round 2 - this used to parse FinancialsService.cs with a regex). The SQL-backed writer itself cannot run
        // offline; that it uses only these names is held by the constants, not by a text read.
        var written = BudgetSources.All.ToList();
        Assert.True(written.Count >= 2, "budget sources not found: " + string.Join(", ", written));

        var xaml = XDocument.Load(Path.Combine(App, "Financials", "FinancialsWindow.xaml"));
        var col = xaml.Descendants().Single(e => (string?)e.Attribute("Header") == "Budget Src");
        var tip = col.Attributes().First(a => a.Name.LocalName.EndsWith("ToolTip", StringComparison.Ordinal)).Value;
        var entry = FinancialMetricDefinitions.Definitions["HoursBudgeted"].Description;

        var faults = new List<string>();
        foreach (var s in written)
        {
            if (!tip.Contains(s, StringComparison.Ordinal)) faults.Add($"Budget Src tooltip does not name '{s}'");
            if (!entry.Contains(s, StringComparison.Ordinal)) faults.Add($"HoursBudgeted entry does not name '{s}'");
        }
        // A source the code never writes, offered as one: "Deltek (entered ...)" / "Deltek budget if entered".
        foreach (var (text, where) in new[] { (tip, "Budget Src tooltip"), (entry, "HoursBudgeted entry") })
            if (Regex.IsMatch(text, @"Deltek \(entered|Deltek budget if entered", RegexOptions.IgnoreCase))
                faults.Add($"{where} offers a Deltek-entered budget, which FinancialsService never writes (sources: {string.Join(", ", written)})");
        Assert.True(faults.Count == 0, "D96: " + string.Join("; ", faults));
    }

    // ── class K8: one "has unposted billing" test ──────────────────────────────────────────────

    /// <summary>The copies other packages of the third review own: the member, its file, its row and its package. One leaves
    /// the code with its row, so an entry may be gone without failing (the packages are fixed side by side); the lead empties
    /// the list at the merge.</summary>
    private static readonly (string Member, string File, string Row, int Package)[] KnownOpenK8 =
    {
        ("KpiBacklogRow.get_HasUnpostedBilling", "Kor.Operations.App/Financials/ExecutiveSummaryService.cs", "1-12b", 1),
        ("KpiBillingsRow.get_HasUnpostedBilling", "Kor.Operations.App/Financials/ExecutiveSummaryService.cs", "1-12b", 1),
        ("FinancialsHeadlineKpis.get_HasUnpostedBilling", "Kor.Operations.App/Financials/FinancialsHeadlineCalculator.cs", "2-7", 3),
        ("ClientProjectRow.get_HasUnpostedBilling", "Kor.Operations.App/Financials/FinancialsService.cs", "2-7", 3),
        ("ClientRollupRow.get_HasUnpostedBilling", "Kor.Operations.App/Financials/FinancialsService.cs", "2-7", 3),
        ("FinancialsProjectRow.get_HasUnpostedBilling", "Kor.Operations.App/Financials/FinancialsService.cs", "2-7", 3),
        ("HistoricalProjectRow.get_HasUnpostedBilling", "Kor.Operations.Business/Analytics/AnalyticsModels.cs", "3-16", 6),
        ("PmPerformanceSummaryRow.get_HasUnpostedBilling", "Kor.Operations.Business/Analytics/PmPerformanceSummaryRow.cs", "no ledger row; the plan review names it", 6),
    };

    /// <summary>
    /// Third review, class K8 (23 Dec 2026): "has unposted billing" was tested in nine places, each for a positive amount, so a
    /// pending credit lowered a figure and no mark or words showed it.
    /// COMPARES: every member named HasUnposted* in the App and Business assemblies that works its answer out (read from the IL):
    /// it calls UnpostedBilling.Has, or hands on another HasUnposted*; and every line of the App, Business, MCP and tools source that
    /// compares an Unposted amount with a number or the floor, either way round: as many in a file as it has copies listed as open.
    /// DOES NOT COMPARE: what a screen says once the mark is on; a carried flag (an auto property) against its source; a test on
    /// a with-unposted total, which is another question ("is there any billing").
    /// A SAME-CLASS FAULT IT WOULD NOT CATCH: a copy on a local under a name without "unposted" in it, or one written in SQL.
    /// </summary>
    [Fact]
    public void EveryUnpostedBillingTest_CallsTheOneRule()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var members = new[] { typeof(FinancialsService).Assembly, typeof(GlProfitLossService).Assembly }.Distinct().SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(all)).Where(m => Regex.IsMatch(m.Name, "^(?:get_)?HasUnposted"))
            .Where(m => !m.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)).ToList();   // an auto property carries a flag
        Assert.True(members.Count >= 5, $"only {members.Count} members work out 'has unposted billing', 9 did on 23 Dec: the scan is broken");
        var faults = new List<string>();
        var open = 0;
        foreach (var m in members)
        {
            var who = $"{m.DeclaringType!.Name}.{m.Name}";
            var calls = Calls(m);
            if (calls.Contains("UnpostedBilling.Has") || calls.Any(c => c.Contains(".get_HasUnposted", StringComparison.Ordinal))) continue;
            if (KnownOpenK8.Any(k => k.Member == who)) open++;
            else faults.Add($"{who} tests the amount itself");
        }

        const string amount = @"\b(?!\w*WithUnposted)\w*[Uu]nposted\w*";
        const string number = @"(?:-?\d|AnalyticsThresholds)";
        var compare = new Regex(amount + @"(?:\s*\?\?\s*0(?:\.0)?)?\s*\)?\s*(?:[<>]=?|[!=]=|is\s+[<>]=?)\s*" + number + "|" + number + @"[\w.]*\s*[<>]=?\s*(?:Math\.Abs\()?[\w.]*?" + amount, RegexOptions.CultureInvariant);
        foreach (var f in ProductFiles("*.cs").Where(f => Path.GetFileName(f) != "UnpostedBilling.cs"))
        {
            // A file with open copies may hold one line for each that is still open, and no more.
            var allowed = members.Count(m => !Calls(m).Contains("UnpostedBilling.Has") && KnownOpenK8.Any(k => k.File == Rel(f) && k.Member == $"{m.DeclaringType!.Name}.{m.Name}"));
            var hits = File.ReadAllLines(f).Select((line, i) => (line, i)).Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal) && compare.IsMatch(x.line)).ToList();
            if (hits.Count > allowed) faults.Add($"{Rel(f)} compares an unposted amount itself {hits.Count} times, {allowed} listed (lines {string.Join(", ", hits.Select(x => x.i + 1))})");
        }
        Assert.True(faults.Count == 0, $"K8, {members.Count} members read, {open} open in packages 1, 3 and 6; use UnpostedBilling.Has: " + string.Join("; ", faults));
    }

    // ── (b) one metric, two code paths ─────────────────────────────────────────────────────────

    /// <summary>PM / DM grid header to the detail label showing the same figure. A grid column missing here fails.
    /// "Contains": the detail shows the figure inside a longer text (the split).</summary>
    private static readonly Dictionary<string, (string? Label, bool Contains)> GridToDetail = new(StringComparer.Ordinal)
    {
        ["Project Manager"] = (null, false),   // the row's identity: the detail title
        ["Drafting Manager"] = (null, false),
        ["#"] = ("Projects", false),
        ["Total Fee"] = ("Total Fee", false),
        ["Billed"] = ("% Billed", false),
        ["Eng"] = ("Engineering Hours", false),
        ["Draft"] = ("Drafting Hours", false),
        ["E%"] = ("Eng / Draft Split", true),
        ["Fee/Hr"] = ("Fee Per Hour", false),
        ["Supp%"] = ("Supplier %", false),
        ["AR 90+"] = ("AR 90+ Days", false),
    };

    [Theory]
    [InlineData("PmSummaryRows", "PM")]
    [InlineData("DmSummaryRows", "DM")]
    public void EverySummaryGridColumn_ShowsTheSameFigureInTheDetail(string itemsSource, string role)
    {
        // Every number distinct, and unposted billing present, so a column bound to a sibling property shows.
        var row = new PmPerformanceSummaryRow
        {
            Pm = "Alice", ProjectCount = 3, TotalFee = 100_000, TotalFeeBilled = 40_000, TotalUnpostedFeeBilled = 20_000,
            TotalEngHrs = 700, TotalDraftHrs = 300, TotalSubCost = 7_000, TotalArOutstanding = 9_000, TotalAr90Plus = 1_234,
        };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetPmSummaryDetail(row, role);
        var detail = vm.DetailMetrics.Where(m => !m.IsHeader).ToDictionary(m => m.Label, m => m.Value, StringComparer.Ordinal);

        var xaml = XDocument.Load(Path.Combine(App, "PMTools", "HistoricalAnalyticsWindow.xaml"));
        var grid = xaml.Descendants().Single(e => e.Name.LocalName == "DataGrid" && (string?)e.Attribute("ItemsSource") == "{Binding " + itemsSource + "}");
        var columns = grid.Descendants().Where(e => e.Name.LocalName == "DataGridTextColumn").ToList();
        Assert.True(columns.Count >= 8, $"{itemsSource}: only {columns.Count} columns found");

        var faults = new List<string>();
        foreach (var col in columns)
        {
            var header = (string?)col.Attribute("Header") ?? "";
            if (!GridToDetail.TryGetValue(header, out var map)) { faults.Add($"column '{header}' is not mapped to a detail figure"); continue; }
            if (map.Label is null) continue;
            var shown = GridText(row, (string?)col.Attribute("Binding") ?? "");
            if (!detail.TryGetValue(map.Label, out var inDetail)) { faults.Add($"'{header}' {shown}: the detail has no '{map.Label}'"); continue; }
            var same = map.Contains ? inDetail.Contains(shown, StringComparison.Ordinal) : inDetail == shown;
            if (!same) faults.Add($"'{header}' shows {shown}, the detail's '{map.Label}' shows {inDetail}");
        }
        Assert.True(faults.Count == 0, $"D20 class, {role} grid vs detail ({columns.Count} columns): " + string.Join("; ", faults));
    }

    /// <summary>The text a DataGridTextColumn shows: its binding path read off the row, through its StringFormat.</summary>
    private static string GridText(object row, string binding)
    {
        var m = Regex.Match(binding, @"^\{Binding\s+(?:Path=)?([A-Za-z0-9_]+)\s*(?:,\s*StringFormat=(.+))?\}$");
        Assert.True(m.Success, $"binding not understood: {binding}");
        var value = row.GetType().GetProperty(m.Groups[1].Value)!.GetValue(row);
        if (!m.Groups[2].Success) return Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
        var fmt = m.Groups[2].Value.Trim().Trim('\'').Replace("\\{", "{").Replace("\\}", "}");
        if (fmt.StartsWith("{}", StringComparison.Ordinal)) fmt = fmt[2..];
        if (!fmt.Contains("{0", StringComparison.Ordinal)) fmt = "{0:" + fmt + "}";
        return string.Format(CultureInfo.CurrentCulture, fmt, value);
    }

    [Fact]
    public void ThePartnerHeaderStreak_IsTheProjectStreak_ForEveryPatternOfSixMonths()
    {
        // One partner, one project: the header's streak and the project's must be the same number for any months.
        var year = DateTime.Today.Year;
        var faults = new List<string>();
        for (var mask = 1; mask < 64; mask++)
        {
            var rows = Enumerable.Range(0, 6).Where(i => (mask & (1 << i)) != 0)
                .Select(i => new PartnerRow("E1", "Pat", "30001", "Project 30001", year * 100 + i + 1, "CAD", 100m)).ToList();
            var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions());
            vm.ApplyRows(rows);
            var header = vm.CombinedRows.Single(r => r.IsHeader);
            vm.TogglePartner(header);
            var project = vm.CombinedRows.Single(r => r.Wbs1 == "30001");
            if (header.StreakText != project.StreakText)
                faults.Add($"months {string.Join(",", rows.Select(r => r.Period % 100))}: header {header.StreakText}, project {project.StreakText}");
        }
        Assert.True(faults.Count == 0, $"D74 class, {faults.Count} of 63 month patterns: " + string.Join("; ", faults.Take(8)));
    }

    [Fact]
    public void TheDetailBadge_AndItsRiskDrivers_AgreeOverASweep()
    {
        var faults = new List<string>();
        var cases = 0;
        foreach (var eng in new[] { 0.0, 20, 60, 95, 110, 200 })
        foreach (var draft in new[] { 0.0, 50, 100, 130 })
        foreach (var (billed, unposted) in new[] { (0.0, 0.0), (40.0, 0.0), (90.0, 20.0), (120.0, 0.0) })
        {
            cases++;
            var p = new FinancialsProjectRow { Wbs1 = "S" + cases, Fee = 100, EngHrs = eng, EngBudget = 100, DraftHrs = draft, DraftBudget = 100, FeeBilled = billed, UnpostedFeeBilled = unposted };
            // Reached by reflection: the view model is internal on the new code and private on the audited code, and
            // the same file runs on both (the only allowance for the old code in this file).
            var vm = Activator.CreateInstance(DetailVmType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { p }, null)!;
            T Get<T>(string name) => (T)DetailVmType.GetProperty(name)!.GetValue(vm)!;
            var badge = Get<string>("DeliveryConfidence");
            var drivers = Get<System.Collections.ObjectModel.ObservableCollection<string>>("RiskDrivers").Count;
            var at = $"eng {eng}/100 draft {draft}/100 billed {billed}+{unposted}/100";
            if (badge != "High Confidence" && drivers == 0)
                faults.Add($"{at}: badge {badge}, no driver listed");
            if (Get<System.Windows.Visibility>("OverbilledVisibility") == System.Windows.Visibility.Visible && drivers == 0)
                faults.Add($"{at}: Overbilled shown, no driver listed");
        }
        Assert.True(faults.Count == 0, $"D87 class, {faults.Count} of {cases} projects: " + string.Join("; ", faults.Take(8)));
    }

    private static Type DetailVmType => typeof(ProjectFinancialDetailWindow)
        .GetNestedType("ProjectFinancialDetailVm", BindingFlags.Public | BindingFlags.NonPublic)!;

    // ── a copied method: every method name declared in two Financials / PM Tools types ──────────

    /// <summary>A method name declared in two or more types: either every copy calls one shared rule (the IL says so),
    /// or they compute different things (the reason says what). A new copied name fails until it is classified here.</summary>
    private static readonly Dictionary<string, (string? SharedRule, string? Different)> Classified = new(StringComparer.Ordinal)
    {
        // D77: the GL and Billed executive columns, one comparison-window rule.
        ["ComputeExecutiveColumns"] = ("GlProfitLossService.ExecutiveWindow", null),
        // D22: the DM summary is the PM builder grouped by drafting manager.
        // The other Build methods (StaffUtilizationRow, InspectionsSummary, ExecutiveSummaryService, SparklineBuilder,
        // EmployeePerformanceService, YearTrendService, ImpactHistory) each build their own result: see SharedRuleOnlyFor.
        ["Build"] = ("PmPerformanceService.BuildBy", "every other Build builds its own result type"),
        // Row 10464 (C2 NEW INSTANCE 3): every row built from a project takes its confidence level from the badge's one
        // mapping; the 'At risk' rule is held once (TheConfidenceLevel_AndTheAtRiskRule_AreEachHeldOnce).
        ["FromProject"] = ("DeliveryConfidenceCalculator.LevelOf", null),
        // Row 10464 (C2 NEW INSTANCE 4): the Overview's and PM Tools' utilization tabs filter and list PMs by one rule.
        ["MatchesUtilizationFilters"] = ("UtilizationRow.MatchesFilters", null),
        ["BuildUtilizationPmOptions"] = ("UtilizationRow.RebuildPmOptions", null),

        // Row 10464 (C2 NEW INSTANCE 5, fin-r2f, Ian 21 Dec #157864): the Billed and GL P&L presenters were parallel copies;
        // what they show the same way is now PnlPresenterParts / PnlCharts, and each presenter's own method of these names
        // (its own result type, banners, captions) calls the one shared part (PnlPresenterDifferentialTests).
        ["BindGrid"] = ("PnlPresenterParts.BindGrid", null),
        ["ApplySummary"] = ("PnlPresenterParts.SummaryCards", null),
        ["PrepareWorkbook"] = ("PnlPresenterParts.ExportToExcel", null),

        // KNOWN COPIES, 21 Dec, row 10464 (NEW INSTANCES in the C2 ledger): one rule in two or more places.

        // DIFFERENT THINGS under one name (read 21 Dec: different inputs and purpose).
        ["Apply"] = (null, "InspectionsViewModel, ExecutiveSummaryViewModel and EmployeeTrend each apply their own loaded result"),
        ["BuildSummary"] = (null, "two drill windows' text summaries of different rows (project-week vs staff)"),
        ["Compute"] = (null, "DeliveryConfidenceCalculator (the badge) vs FinancialsHeadlineCalculator (the Overview tiles)"),
        ["CreateConnection"] = (null, "an ODBC connection per service"),
        ["GetDate"] = (null, "a data-reader cell read"),
        ["Load"] = (null, "UnpagedGrid paging vs the GL T12 and revenue loaders"),
        ["LoadCore"] = (null, "each Executive service's own Deltek read"),
        ["Note"] = (null, "HoursLeftOver (jobs with no hours budget) and CashPostedAhead (cash posted under a later date): two sentences on two things"),
        ["Compose"] = (null, "FirmAnalyticsService, FirmHealthService and BacklogService each put their own result together from their own reads"),
        ["PrepareExport"] = (null, "each P&L presenter's own result, file name and filters; both write through PnlPresenterParts.ExportToExcel (PrepareWorkbook)"),
        ["SaveAsync"] = (null, "each P&L presenter's Export button; both call PnlPresenterParts.SaveAsync"),
        ["LoadDrillAsync"] = (null, "each P&L presenter's own ledger rows, at the rates of its own result"),
    };

    private const string KnownCopy = "KNOWN COPY (row 10464): ";

    /// <summary>A shared rule that binds only some of the types declaring the name (a common name like Build).</summary>
    private static readonly Dictionary<string, string[]> SharedRuleOnlyFor = new(StringComparer.Ordinal)
    {
        ["Build"] = new[] { "PmPerformanceService", "DmPerformanceService" },
    };

    private const int MinIlBytes = 120;

    [Fact]
    public void EveryMethodDeclaredInTwoMetricTypes_CallsOneSharedRule_OrSaysWhyItDiffers()
    {
        var groups = MetricMethods()
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .Where(g => g.Select(m => m.DeclaringType).Distinct().Count() > 1)
            .OrderBy(g => g.Key, StringComparer.Ordinal).ToList();

        var faults = new List<string>();
        foreach (var g in groups)
        {
            var who = string.Join(", ", g.Select(m => m.DeclaringType!.Name).Distinct());
            if (!Classified.ContainsKey(g.Key)) faults.Add($"{g.Key} declared in {who}: not classified");
        }

        // A shared rule binds every method of that name, of any size (a delegating copy is small): each must call it,
        // and there must be at least two, or the entry is stale.
        var everyMethod = MetricMethods(minIlBytes: 0).ToList();
        var rules = 0;
        foreach (var (name, c) in Classified.Where(kv => kv.Value.SharedRule is not null))
        {
            SharedRuleOnlyFor.TryGetValue(name, out var only);
            var members = everyMethod.Where(m => m.Name == name && (only is null || only.Contains(m.DeclaringType!.Name))).ToList();
            var who = string.Join(", ", members.Select(m => m.DeclaringType!.Name).Distinct());
            if (members.Select(m => m.DeclaringType).Distinct().Count() < 2) { faults.Add($"{name}: fewer than two declarations ({who}), stale entry"); continue; }
            foreach (var m in members)
            {
                rules++;
                var self = $"{m.DeclaringType!.Name}.{m.Name}";
                if (self == c.SharedRule) continue;
                if (!Calls(m).Contains(c.SharedRule!))
                    faults.Add($"{self} does not call the shared rule {c.SharedRule}: a second copy of {name} ({who})");
            }
        }
        Assert.True(faults.Count == 0,
            $"D77 / D22 class, {groups.Count} method names declared in two metric types, {rules} shared-rule members: " + string.Join("; ", faults));
    }

    /// <summary>Row 10464 (C2 NEW INSTANCE 3). Every method and constructor of a Financials / PM Tools type (App assembly):
    /// (1) one that reads a badge's Status and loads a level's word ("Critical", "At Risk", "Watch") maps the status to a
    /// level itself - only DeliveryConfidenceCalculator may; (2) one that loads both "At risk" and its colour "Amber" holds
    /// the remaining-hours rule - exactly one may (UtilizationRow.RiskOf).
    /// Would NOT catch: a mapping written without those literals (an enum parse, a switch on another field), or an
    /// 'At risk' rule that names no colour.</summary>
    [Fact]
    public void TheConfidenceLevel_AndTheAtRiskRule_AreEachHeldOnce()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var members = typeof(FinancialsService).Assembly.GetTypes()
            .Where(t => (t.Namespace ?? "").StartsWith("Kor.Operations.Financials", StringComparison.Ordinal)
                     || (t.Namespace ?? "").StartsWith("Kor.Operations.PMTools", StringComparison.Ordinal))
            .Where(t => !t.Name.Contains('<') && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .SelectMany(t => t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)))
            .Where(m => !m.Name.Contains('<'))
            .ToList();
        Assert.True(members.Count > 500, $"only {members.Count} members found: the scan is broken");

        var levelWords = new[] { "Critical", "At Risk", "Watch" };
        var mappings = new List<string>();
        var atRiskRules = new List<string>();
        foreach (var m in members)
        {
            var (calls, strings) = Il(m);
            var who = $"{m.DeclaringType!.Name}.{m.Name}";
            if (m.DeclaringType != typeof(DeliveryConfidenceCalculator) && calls.Contains("Result.get_Status")
                && levelWords.Any(strings.Contains))
                mappings.Add(who);
            if (strings.Contains("At risk") && strings.Contains("Amber")) atRiskRules.Add(who);
        }
        var faults = new List<string>();
        if (mappings.Count > 0)
            faults.Add($"{mappings.Count} map a badge's status to a level themselves (DeliveryConfidenceCalculator.LevelOf is the one mapping): " + string.Join(", ", mappings));
        if (atRiskRules.Count != 1 || atRiskRules[0] != "UtilizationRow.RiskOf")
            faults.Add($"the 'At risk' rule is held in {atRiskRules.Count} places ({string.Join(", ", atRiskRules)}); the one rule is UtilizationRow.RiskOf");
        Assert.True(faults.Count == 0, $"Row 10464 (C2 NEW INSTANCE 3), {members.Count} members read: " + string.Join("; ", faults));
    }

    /// <summary>H2 (second code review, row 10464): the delivery gap and its Critical and At Risk levels are DeliveryGapRule's; the
    /// Overview's badge calls it and holds no copy. Would NOT catch: a copy in a type other than the badge's.</summary>
    [Fact]
    public void TheDeliveryGap_IsHeldOnce_AndTheBadgeCallsIt()
    {
        var calls = Calls(typeof(DeliveryConfidenceCalculator).GetMethod("Compute", BindingFlags.Static | BindingFlags.NonPublic)!);
        Assert.Contains("DeliveryGapRule.Gap", calls);
        Assert.Contains("DeliveryGapRule.LevelOf", calls);
    }

    [Fact]
    public void TheAnalyticsBudget_AndTheOverviewBudget_CallOneRule()
    {
        // D18, Ian 21 Dec (#157839): Analytics follows the Overview. The rule lives in Kor.Operations.Business (the App
        // references Business, not the other way), so both the Overview's CalcBudget and the Analytics loader call
        // AnalyticsThresholds.TargetRateBudgetHours; neither keeps its own fee ÷ target.
        const string rule = "AnalyticsThresholds.TargetRateBudgetHours";
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
        var overview = typeof(FinancialsService).GetMethods(all).Where(m => m.Name == "CalcBudget").ToList();
        Assert.True(overview.Count == 1 && Calls(overview[0]).Contains(rule), "D18: the Overview's CalcBudget does not call " + rule);
        var analytics = typeof(Kor.Operations.PMTools.ProjectAnalyticsService).GetMethods(all).Where(m => Calls(m).Contains(rule)).ToList();
        Assert.True(analytics.Count > 0, "D18: ProjectAnalyticsService computes its own budget (fee ÷ target inline)");
    }

    [Theory]
    [InlineData("USA", 136.0)]   // W2's example: 18,500 USD at 1.36 = 25,160 CAD / 185 = 136 h (the Overview gave 100)
    [InlineData("CAD", 100.0)]
    public void D18_TheTargetRateBudget_ConvertsUsdToCad_BeforeDividingByTheCadRate(string org, double hours)
        => Assert.Equal(hours, AnalyticsThresholds.TargetRateBudgetHours(18_500, org, 1.36, 185, 1, 1), 6);

    [Theory]
    [InlineData(true, 100.0)]    // target-rate mode (the default): the formula stays, as on the Overview
    [InlineData(false, 999.0)]   // peer mode: peers replace it, as on the Overview
    public void D18_AnalyticsUsesPeers_OnlyInTheOverviewsPeerMode(bool targetRateMode, double expectedEng)
    {
        var opts = new Kor.Operations.App.Options.DeltekOdbcOptions { UseTargetRateBudget = targetRateMode };
        Kor.Operations.PMTools.HistoricalPeerBudgetEstimator peers = (_, _, _, _, _, _) => (999.0, 999.0, 5);
        var svc = new Kor.Operations.PMTools.ProjectAnalyticsService(opts, null, peers);
        var row = new Kor.Operations.PMTools.HistoricalProjectRow { Wbs1 = "30001", Status = "A", Fee = 18_500, EstEngBudget = 100, EstDraftBudget = 100 };
        typeof(Kor.Operations.PMTools.ProjectAnalyticsService).GetMethod("ApplyPeerBudgetEstimates", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(svc, new object[] { new List<Kor.Operations.PMTools.HistoricalProjectRow> { row } });
        Assert.Equal(expectedEng, row.EstEngBudget);
    }

    private static IEnumerable<MethodInfo> MetricMethods(int minIlBytes = MinIlBytes)
    {
        var assemblies = new[] { typeof(FinancialsService).Assembly, typeof(GlProfitLossService).Assembly }.Distinct();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var a in assemblies)
        foreach (var t in a.GetTypes())
        {
            var ns = t.Namespace ?? "";
            if (!(ns.StartsWith("Kor.Operations.Financials", StringComparison.Ordinal) || ns.StartsWith("Kor.Operations.PMTools", StringComparison.Ordinal))) continue;
            if (t.Name.Contains('<') || t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) continue;
            var implementsInterface = t.IsInterface ? new HashSet<MethodInfo>() : t.GetInterfaces()
                .SelectMany(i => t.GetInterfaceMap(i).TargetMethods).Where(m => m.DeclaringType == t).ToHashSet();
            foreach (var m in t.GetMethods(all))
            {
                if (m.IsSpecialName || m.Name.Contains('<') || m.Name.Contains('.') || m.IsAbstract) continue;
                if (m.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) continue; // record members
                if (implementsInterface.Contains(m)) continue;                              // an interface's member (Convert, ...)
                if (m.GetBaseDefinition() != m) continue;                                   // an override
                var ps = m.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(object) && typeof(EventArgs).IsAssignableFrom(ps[1].ParameterType)) continue; // an event handler
                if ((m.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0) < minIlBytes) continue;
                yield return m;
            }
        }
    }

    // ── a small IL reader: the methods a method calls (call, callvirt, newobj, ldftn), lambdas and state machines included ──

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static HashSet<string> Calls(MethodBase method) => Il(method).Calls;

    /// <summary>The methods a method calls and the string literals it loads (ldstr), lambdas and state machines included.</summary>
    private static (HashSet<string> Calls, HashSet<string> Strings) Il(MethodBase method)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var strings = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<MethodBase>();
        void Walk(MethodBase m, int depth)
        {
            if (!seen.Add(m) || depth > 3) return;
            var il = m.GetMethodBody()?.GetILAsByteArray();
            if (il is null) return;
            var i = 0;
            while (i < il.Length)
            {
                short v = il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i];
                i += il[i] == 0xFE ? 2 : 1;
                if (!OpCodesByValue.TryGetValue(v, out var op)) break;
                var size = op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                    _ => 4,
                };
                if (op.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        var target = m.Module.ResolveMethod(BitConverter.ToInt32(il, i),
                            m.DeclaringType?.IsGenericType == true ? m.DeclaringType.GetGenericArguments() : null,
                            m.IsGenericMethod ? m.GetGenericArguments() : null);
                        if (target?.DeclaringType is { } dt)
                        {
                            result.Add($"{dt.Name}.{target.Name}");
                            // A lambda, local function or state machine of this type: follow it.
                            if (target.Name.Contains('<') || dt.Name.Contains('<')) Walk(target, depth + 1);
                            if (dt.Name.Contains('<') && dt.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is { } mn) Walk(mn, depth + 1);
                        }
                    }
                    catch (ArgumentException) { }
                }
                else if (op.OperandType == OperandType.InlineString)
                {
                    try { strings.Add(m.Module.ResolveString(BitConverter.ToInt32(il, i))); }
                    catch (ArgumentException) { }
                }
                i += size;
            }
        }
        Walk(method, 0);
        return (result, strings);
    }
}

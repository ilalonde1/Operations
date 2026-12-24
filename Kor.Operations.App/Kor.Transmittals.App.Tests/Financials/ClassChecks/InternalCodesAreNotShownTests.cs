#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Row 10464: finding and row numbers ("(D103)", "D41, Codex 20 Dec", "row 10365") had got into tooltips and help text.
/// COVERS: every metric definition's texts; every XAML line outside a comment; and every C# string literal outside a
/// comment, in Financials, PM Tools and the Business project. Does NOT cover: text held in a database, a code built from
/// parts at run time, or a finding letter other than D, R or E (P1-P5, P25 and Q3 are real words on these screens).
/// A same-class fault it would NOT catch: a code in a window outside those folders.
///
/// Row 10707, step 6 adds the names a program gives things: Deltek tables and columns, settings, migrations, query functions
/// and tool names. COVERS the name and description of every definition outside Business Development (there also any
/// JoinedWord); every text constant of FinancialCaveats; the XAML text outside bindings, with App.xaml's shared styles; and every C# text with a space in it
/// that is not a query. Does NOT cover a definition's Formula, which is shown only in the closed "Technical detail" part and
/// sent to Ask AI; the texts in <see cref="NotOnAPartnersScreen"/>, each with its reason; JoinedWords outside the definitions;
/// or a name put into a text at run time (an exception's message).
/// A same-class fault it would NOT catch: a Deltek column not in the list, named in a XAML tooltip.
///
/// Row 10707, the second look (23 Dec) adds to the names every table the SQL in Financials, PM Tools and Business reads that was
/// not listed (Clendor, the GLGroup and CFG tables, the staff grade and deadline tables) and Deltek's custom fields (CustWatchlist
/// and the other "Cust" names), and adds <see cref="CodeForm"/>: words only a developer uses (seasonal_index, YYYYMM, Markdown,
/// USA-org, bucketed, Flip Sign) and, in XAML and the definitions, a subscript written as code (forecast[i]). Same places as the
/// names. Does NOT cover: the table "Bookings" and the bare "PR" and "AR", which are also plain words; a calculation written with
/// "=" and brackets ("MoM % = (Current - Prior) / Prior": WordsAndLabelsRow10571Tests names those one by one); a subscript in a C#
/// text (an indexer inside a format hole reads the same). A same-class fault it would NOT catch: another developer's word not in the list.
///
/// Third review, class K9 (rows 1-43 and 2-19b, 23 Dec): the names SpecialOvtAmt, LineItemApprovalStatus, PostSeq and BilledFee; a subscript in
/// any letter case; the Business Development definitions, as a count that may only fall (<see cref="BdDefinitionsNamingOne"/>); and every
/// place an exception's message or type goes into a text, as a count per file (<see cref="ExceptionTexts"/>). The closed "Technical detail" part
/// of the KPI Dictionary (a definition's Formula) may keep Deltek's names: an assumption, not yet confirmed by the partners (question 10, row
/// 3-43), so it is still not read. Does NOT cover what an exception's message SAYS: Deltek's driver can put a table's name in it. A same-class
/// fault it would NOT catch: an exception's message kept in a variable first and shown from there.
/// </summary>
public sealed class InternalCodesAreNotShownTests
{
    private static readonly Regex Code = new(@"\b[DRE]\d{1,3}\b|\bCodex\b|\b[Rr]ow \d{4,5}\b|#1\d{5}\b(?![0-9A-Fa-f])", RegexOptions.Compiled);

    // A comment, a character, or a string (verbatim, raw, plain); comments and characters are matched so a quote in one does not open a string.
    private static readonly Regex Token = new(
        "//[^\\n]*|/\\*.*?\\*/|'(?:\\\\.|[^'\\\\\\n])'|\\$*\"\"\".*?\"\"\"|(?:\\$@|@\\$|@)\"(?:\"\"|[^\"])*\"|\\$?\"(?:\\\\.|[^\"\\\\\\n])*\"",
        RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>The codes in the text a user could read: format holes ("{x:D2}"), SQL comments and colours taken out.</summary>
    private static IEnumerable<string> CodesIn(string text)
    {
        text = Regex.Replace(text, @"\{[^{}]*\}|--[^\n]*", " ");
        if (Regex.IsMatch(text.Trim('"', '$', '@'), "^#[0-9A-Fa-f]{6,8}$")) yield break;
        foreach (Match m in Code.Matches(text)) yield return m.Value;
    }

    private static IEnumerable<string> InFile(string path)
    {
        var text = File.ReadAllText(path);
        if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            text = Regex.Replace(text, "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            text = Regex.Replace(text, "\"#[0-9A-Fa-f]{3,8}\"", "\"\"");
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                foreach (var code in CodesIn(lines[i]))
                    yield return $"{Path.GetFileName(path)}:{i + 1} {code}";
            yield break;
        }
        foreach (Match token in Token.Matches(text))
        {
            if (token.Value[0] is '/' or '\'') continue;
            foreach (var code in CodesIn(token.Value))
                yield return $"{Path.GetFileName(path)}:{text.AsSpan(0, token.Index).Count('\n') + 1} {code}";
        }
    }

    private static List<string> ScreenFiles()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var files = new[] { "Kor.Operations.App/Financials", "Kor.Operations.App/PMTools", "Kor.Operations.Business" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"only {files.Count} files were read");
        files.Add(Path.Combine(root, "Kor.Operations.App", "App.xaml"));   // the shared styles, tooltips among them
        return files;
    }

    [Fact]
    public void NoVisibleText_CarriesAnInternalCode()
    {
        var shown = ScreenFiles().SelectMany(InFile).ToList();
        foreach (var (key, d) in FinancialMetricDefinitions.Definitions)
            shown.AddRange(new[] { d.DisplayName, d.Description, d.Formula, d.Category }.SelectMany(CodesIn).Select(c => $"definition {key}: {c}"));

        Assert.True(shown.Count == 0, $"{shown.Count} internal codes in text a user can see: {string.Join("; ", shown)}");
    }

    [Theory]
    [InlineData("a dash means no hours (D103).", 1)]
    [InlineData("R14 applies", 1)]
    [InlineData("How it works (row 10365):", 1)]
    [InlineData("priorities P1-P5, P25 to P75, {month:D2}", 0)]
    public void TheCheck_FindsACode_AndLeavesRealWords(string text, int found) => Assert.Equal(found, CodesIn(text).Count());

    private static readonly Regex Name = new(
        @"\b(?:Ledger(?:AR|AP|EX|Misc)|GLSummary|GLTable|GLGroup\w*|GLParent\w+|CFG[A-Z]\w+|Clendor|Cust[A-Z][a-z]\w*|EmployeeScoreSnapshots|Projects_Deadlines|PRSummaryMain|tkDetail|EMCompany|EMMain|ProjectCustomTabFields|EmployeeIdentityLink" +
        @"|TransType|TransDate|SkipGL|InvBalance\w*|LaborCode|RegHrs|OvtHrs|SpecialOvtHrs|RegAmt|OvtAmt|SpecialOvtAmt|LineItemApprovalStatus|PostSeq|BilledFee|WBS[123]|KorTransmittals|FxDailyRate|FxYearFinalRate)\b" +
        @"|\b(?:PR|pr|AR)\.[A-Z]\w*|\bPR table\b|\bApp\.config\b|\bFinancials\.[A-Z]\w*|\bmigration \d+|\b(?:SUM|COUNT|COALESCE|DATEDIFF|MAX|AVG)\s*\(|\bNOT IN\b|\bSSMS\b|\bget_[a-z_]+|\bMCP\b|\bvia ODBC\b",
        RegexOptions.Compiled);

    // The second look: words only a developer uses, and (XAML and the definitions only) a subscript written as code.
    private static readonly Regex CodeForm = new(@"seasonal_index|\bYYYYMM\b|\bMarkdown\b|\bUSA-org\b|\bbucketed\b|\bFlip Sign\b", RegexOptions.Compiled);
    private static readonly Regex Subscript = new(@"\b[A-Za-z_]\w*\[[A-Za-z_]\w*\]", RegexOptions.Compiled);

    /// <summary>What the check finds in a XAML line or a definition's text: a name, a developer's word, a subscript.</summary>
    private static IEnumerable<Match> InXaml(string text) => Name.Matches(text).Concat(CodeForm.Matches(text)).Concat(Subscript.Matches(text));

    // Two or more capitalised parts run together (FeeBilledWithUnposted). ZweigGroup is a firm's name.
    private static readonly Regex JoinedWord = new(@"\b(?!ZweigGroup\b)[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]+)+\b", RegexOptions.Compiled);

    private static readonly Regex Query = new(@"\b(?:SELECT|FROM|JOIN|WHERE|GROUP BY|ORDER BY|CASE|THEN|INSERT|UNION|LIKE|BETWEEN|IS NULL|AS|OR)\b|WBS1 IN \(|SkipGL, ''|WBS1, |\bs\.WBS1|COALESCE\(|DATEADD|LTRIM\(", RegexOptions.Compiled);

    /// <summary>C# texts that name such a thing and are not on a partner's screen in normal use: file, words in the text, why.</summary>
    private static readonly (string File, string Words, string Why)[] NotOnAPartnersScreen =
    {
        ("AnalyticsAiService.cs", "call get_", "sent to Ask AI, not shown"),
        ("StaffUtilizationWindow.AiContext.cs", "(tkDetail)", "sent to Ask AI, not shown"),
        ("FinancialsViewModel.cs", "  WBS1: ", "sent to Ask AI, not shown"),
        ("FinancialsService.cs", "duplicate WBS1 rows", "a debug build's check"),
        ("RevenueLoader.cs", "Failed to load real-time LedgerAR", "a log line"),
        ("HistoricalAnalyticsViewModel.cs", "no connection to KorTransmittals", "a log line"),
        ("GlProfitLossService.cs", "has no section mapping", "a log line since 1-42 was fixed; the screen shows NoSectionsShown, which is read here"),
        ("FinancialsViewModel.cs", "Financials.Billed.UsdToCadRateByYear", "a warning that a setting could not be read; it has to name it (reported, row 10707)"),
        ("HotlistToggle.cs", "App.config", "an error that a setting is missing; it has to name it"),
        ("WatchlistSyncClient.cs", "App.config", "an error that a setting is missing; it has to name it"),
        ("WorkloadMeetingPanelViewModel.cs", "KorTransmittals migration 013", "an error naming the database update to apply"),
        ("FinancialsService.cs", "Accounting calendar read failed", "a log line"),
    };

    private static IEnumerable<string> NamesInFile(string path)
    {
        var file = Path.GetFileName(path);
        var text = File.ReadAllText(path);
        if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            text = Regex.Replace(text, "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                foreach (Match m in InXaml(Regex.Replace(lines[i], "\\b(?:x:Class|x:Name|Tag|SortMemberPath)=\"[^\"]*\"|=\"\\{[^\"]*\"", " ")))
                    yield return $"{file}:{i + 1} {m.Value}";
            yield break;
        }
        if (path.Contains($"{Path.DirectorySeparatorChar}MetricDefinitions{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) yield break;   // read as definitions
        foreach (Match token in Token.Matches(text))
        {
            if (token.Value[0] is '/' or '\'') continue;
            var words = Regex.Replace(token.Value, @"\{[^{}]*\}", " ");
            if (!words.Trim('"', '$', '@', ' ').Contains(' ') || Query.IsMatch(words)) continue;
            if (NotOnAPartnersScreen.Any(n => n.File == file && token.Value.Contains(n.Words, StringComparison.Ordinal))) continue;
            foreach (Match m in Name.Matches(words).Concat(CodeForm.Matches(words)))
                yield return $"{file}:{text.AsSpan(0, token.Index).Count('\n') + 1} {m.Value}";
        }
    }

    /// <summary>The definitions a partner can open in Financials and Analytics (the Business Development ones have their own window).</summary>
    private static List<FinancialMetricDefinition> PartnerDefinitions()
        => FinancialMetricDefinitions.Definitions.Where(kv => !kv.Key.StartsWith("Bd", StringComparison.Ordinal)).Select(kv => kv.Value).ToList();

    private static List<string> NamesInDefinition(FinancialMetricDefinition d)
        => new[] { d.DisplayName, d.Description }.SelectMany(t => InXaml(t).Concat(JoinedWord.Matches(t))).Select(m => m.Value).Distinct().ToList();

    [Fact]
    public void NoDefinition_OrCaveat_NamesATable_ASetting_OrAPieceOfCode()
    {
        var definitions = PartnerDefinitions();
        Assert.True(definitions.Count > 120, $"only {definitions.Count} definitions were read");
        var faults = definitions.Select(d => (d.Key, Names: NamesInDefinition(d))).Where(d => d.Names.Count > 0).Select(d => $"{d.Key} [{string.Join(", ", d.Names)}]").ToList();
        Assert.True(faults.Count == 0, $"{faults.Count} of {definitions.Count} definitions name one: {string.Join("; ", faults)}");

        var caveats = typeof(FinancialCaveats).GetFields().Where(f => f.FieldType == typeof(string)).Select(f => (Name: f.Name, Text: (string)f.GetValue(null)!))
            .Append((Name: nameof(FinancialCaveats.BadDebtNote), Text: FinancialCaveats.BadDebtNote)).ToList();
        Assert.True(caveats.Count >= 20, $"only {caveats.Count} caveats were read");
        Assert.Empty(caveats.SelectMany(c => Name.Matches(c.Text).Select(m => $"{c.Name}: {m.Value}")));
    }

    /// <summary>Business Development definitions whose name or description names a field, a class or a setting on 23 Dec 2026: row 2-19a (rule question 10 leaves the technical part as it is).</summary>
    private const int BdDefinitionsNamingOne = 17;

    [Fact]
    public void TheBusinessDevelopmentDefinitions_NameNoMoreThanTheyDid()
    {
        var bd = FinancialMetricDefinitions.Definitions.Where(kv => kv.Key.StartsWith("Bd", StringComparison.Ordinal)).ToList();
        Assert.True(bd.Count >= 15, $"only {bd.Count} Business Development definitions were read");
        var naming = bd.Where(kv => NamesInDefinition(kv.Value).Count > 0).Select(kv => $"{kv.Key} [{string.Join(", ", NamesInDefinition(kv.Value))}]").ToList();
        Assert.True(naming.Count <= BdDefinitionsNamingOne, $"{naming.Count} of {bd.Count} name one, {BdDefinitionsNamingOne} did on 23 Dec: {string.Join("; ", naming)}");
    }

    /// <summary>Every file of Financials and PM Tools that puts an exception's message or type into a text, how many times (it may fall, not
    /// rise), and why it may. "after": the text says first, in plain words, what could not be read or done, and the program's words come after.</summary>
    private static readonly IReadOnlyDictionary<string, (int Times, string Why)> ExceptionTexts = new Dictionary<string, (int, string)>(StringComparer.Ordinal)
    {
        ["BilledFinancialsPresenter.cs"] = (1, "after"), ["DeltekSchemaValidator.cs"] = (2, "the check of Deltek's tables: one is the log, one the banner of a check that could not run"),
        ["ExecutiveSummaryDeltekLoader.cs"] = (8, "the list of loads that failed, with the exception's type: open, the same fault as row 3-44"),
        ["ExecutiveSummaryView.xaml.cs"] = (1, "after"), ["FinancialsService.cs"] = (1, "the type of a failed read in the split by year: open, the same fault as row 3-44"),
        ["FinancialsWindow.xaml.cs"] = (3, "after"), ["GlProfitLossPresenter.cs"] = (2, "after"), ["GlProfitLossView.xaml.cs"] = (2, "after"),
        ["HotlistToggle.cs"] = (3, "after"), ["MetricDetailWindow.xaml.cs"] = (2, "after"), ["PartnerFinancialsViewModel.cs"] = (2, "after"),
        ["PnlPresenterParts.cs"] = (1, "after"), ["ProjectFinancialDetailWindow.xaml.cs"] = (4, "after"),
        ["CalendarHeatmapPanel.xaml.cs"] = (1, "after"), ["GradeReviewSheet.cs"] = (1, "after: HistoricalAnalyticsWindow.xaml.cs says first that the sheet was not written"), ["HistoricalAnalyticsViewModel.cs"] = (1, "after"), ["HistoricalAnalyticsWindow.xaml.cs"] = (2, "after"),
        ["InspectionsDataService.cs"] = (4, "after"), ["InspectionsPdfDocument.cs"] = (1, "after"), ["InspectionsWindow.xaml.cs"] = (1, "after"),
        ["MeetingJobNames.cs"] = (1, "after"), ["PmCapacityWindow.xaml.cs"] = (1, "after"), ["PmToolsChooserWindow.xaml.cs"] = (1, "after"),
        ["PmToolsViewModel.cs"] = (1, "the type and the message after the plain words: open, the same fault as row 3-44"), ["ProjectWeekDrillDownWindow.xaml.cs"] = (1, "after"),
        ["StaffHoursDetailWindow.xaml.cs"] = (1, "after"), ["StaffUtilizationWindow.xaml.cs"] = (1, "after"), ["WorkloadMeetingWindow.xaml.cs"] = (3, "after"),
        ["WorkloadMeetingWindowFlow.cs"] = (1, "after"),
    };

    [Fact]
    public void AnExceptionsWords_ReachAScreen_OnlyWhereListed()
    {
        var put = new Regex(@"\b(?:ex|exception)\.(?:Message\b|GetType\(\)\.Name)", RegexOptions.IgnoreCase);
        int Listed(string file) => ExceptionTexts.TryGetValue(file, out var known) ? known.Times : 0;
        var found = ScreenFiles().Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !f.Contains("Kor.Operations.Business", StringComparison.Ordinal))
            .Select(f => (File: Path.GetFileName(f), Times: File.ReadLines(f).Count(l => put.IsMatch(l) && !l.Contains("Log.", StringComparison.Ordinal) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal))))
            .Where(f => f.Times > 0).ToList();
        Assert.True(found.Sum(f => f.Times) > 30, $"only {found.Sum(f => f.Times)} found: the scan is broken");
        var faults = found.Where(f => f.Times > Listed(f.File)).Select(f => $"{f.File}: {f.Times} times, {Listed(f.File)} listed").ToList();
        Assert.True(faults.Count == 0, "an exception's words put into a text and not listed: " + string.Join("; ", faults));
    }

    [Fact]
    public void NoScreenText_NamesATable_ASetting_OrAPieceOfCode()
    {
        var faults = ScreenFiles().SelectMany(NamesInFile).ToList();
        Assert.True(faults.Count == 0, $"{faults.Count} names in text on a screen: {string.Join("; ", faults)}");
    }

    [Theory]
    [InlineData("The job's invoices in Deltek (LedgerAR)", 1)]
    [InlineData("the firmwide rate is configurable in App.config (Financials.PnL.OverheadRate, default 1.65)", 2)]
    [InlineData("(KorTransmittals migration 017)", 2)]
    [InlineData("Hours charged to general labor code (LaborCode 60)", 1)]
    [InlineData("SUM(RegAmt + OvtAmt + SpecialOvtAmt) where LineItemApprovalStatus is not R, by PostSeq, on BilledFee", 7)]
    [InlineData("The job's invoices in Deltek, AR over 60 days, the P&L and the PR firm", 0)]
    public void TheNameCheck_FindsAName_AndLeavesPlainWords(string text, int found) => Assert.Equal(found, Name.Matches(text).Count);

    [Theory]
    [InlineData("Toggle the Deltek hot list (the CustWatchlist field)", 1)]
    [InlineData("Client display name from Deltek Clendor table.", 1)]
    [InlineData("forecast[i] = (baseline + slope × i) × seasonal_index[month]", 3)]   // two subscripts and the word
    [InlineData("cost[Year2] over hours[month]", 2)]
    [InlineData("Accounting period (YYYYMM format). Copy a Markdown snapshot. USA-org rows bucketed as CAD. Flip Sign", 5)]
    [InlineData("Customer bookings by month; the client's custom fields; a group of accounts; the months [Jan to Dec]", 0)]
    public void TheSecondLooksCheck_FindsFieldsTablesAndDevelopersWords_AndLeavesPlainWords(string text, int found) => Assert.Equal(found, InXaml(text).Count());
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
namespace Kor.Operations.Financials
{
    public sealed class GlProfitLossService
    {
        private static readonly HashSet<short> DefaultIncomeGroupTypes = new() { 4, 8 };
        private static readonly HashSet<short> DefaultExpenseGroupTypes = new() { 5, 6, 7 };

        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public GlProfitLossService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public async Task<IReadOnlyList<GlTableInfo>> GetTablesAsync(CancellationToken cancelToken)
        {
            return await Task.Run(() =>
            {
                cancelToken.ThrowIfCancellationRequested();
                using var cn = CreateConnection();
                cn.Open();
                return LoadTables(cn, _catalog, _financialsOptions.PnLGlTableNameLike, cancelToken);
            }, cancelToken).ConfigureAwait(false);
        }

        /// <summary>The Deltek GL tables whose name matches the configured pattern ("%Income Statement%" when blank).</summary>
        public static IReadOnlyList<GlTableInfo> LoadTables(OdbcConnection cn, string catalog, string? tableNameLike, CancellationToken cancelToken)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $"SELECT TableNo, TableName, FilterOrg, FilterCode FROM [{catalog}].dbo.GLTable WHERE TableName LIKE ? ORDER BY TableNo;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = string.IsNullOrWhiteSpace(tableNameLike) ? "%Income Statement%" : tableNameLike });

            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var list = new List<GlTableInfo>();
            while (r.Read())
            {
                cancelToken.ThrowIfCancellationRequested();
                list.Add(new GlTableInfo
                {
                    TableNo = r.IsDBNull(0) ? (short)0 : r.GetInt16(0),
                    TableName = r.IsDBNull(1) ? "" : r.GetString(1),
                    FilterOrg = r.IsDBNull(2) ? "" : r.GetString(2),
                    FilterCode = r.IsDBNull(3) ? "" : r.GetString(3),
                });
            }

            return list;
        }

        /// <summary>
        /// The Income Statement table a P&amp;L opens on when nobody picked one: the one choice for the GL P&amp;L tab, the Executive
        /// Net Income tile and get_gl_pnl. Codex P5 (row 10464, 21 Dec): the tab scored "grouped expense" 50 higher and opened
        /// on 1500, the tile kept an older copy of the scoring and read 1001, and the tool took the first table (1001), so the
        /// three gave three figures for the same year. Null when there is no table.
        /// </summary>
        public static GlTableInfo? DefaultTable(IReadOnlyList<GlTableInfo> tables)
        {
            static int Score(string? name)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return 0;

                var n = name.Trim().ToLowerInvariant();
                bool Has(string part) => n.Contains(part, StringComparison.Ordinal);
                var score = 0;

                if (Has("income statement")) score += 200;
                if (Has("profit") && Has("loss")) score += 200;
                if (Has("p&l") || Has("pnl")) score += 180;
                if (Has("income")) score += 60;
                if (Has("statement")) score += 20;
                if (Has("operating")) score += 20;
                if (Has("grouped") && Has("expense")) score += 50;
                if (Has("balance sheet")) score -= 200;
                if (Has("cash flow") || Has("cashflow")) score -= 200;
                if (Has("ar ") || Has(" a/r") || Has("accounts receivable")) score -= 60;
                if (Has("ap ") || Has(" a/p") || Has("accounts payable")) score -= 60;
                return score;
            }

            var best = tables.Select(t => (Table: t, Score: Score(t.TableName))).OrderByDescending(x => x.Score).FirstOrDefault();
            return best.Table is null || best.Score > 0 ? best.Table : tables[0];
        }

        /// <summary>
        /// Income, expense (signed as the grid holds it) and net of one table over a period range, all orgs in CAD, read the way
        /// the grid is built, so a tile and the grid agree. Codex P5 (row 10464, 21 Dec): the Executive tile had its own SQL that
        /// also counted a section the statement does not show ("Project Costing - Internal"), whose accounts are already in
        /// Revenue.
        /// </summary>
        public static (double Income, double Expense, double Net, double OwnDividend) LoadTotals(
            OdbcConnection cn, string catalog, short tableNo, int fromPeriod, int toPeriod,
            HashSet<short> incomeGroupTypes, HashSet<short> expenseGroupTypes, bool flipSign, FxRates fx, CancellationToken cancelToken)
        {
            var sections = LoadSections(cn, tableNo, catalog, cancelToken);
            var lines = LoadLineGroups(cn, tableNo, catalog, cancelToken);
            var amounts = LoadAmountsByGroupAndPeriod(catalog, cn, tableNo, fromPeriod, toPeriod, null, flipSign, convertUsaToCad: true, fx, cancelToken);
            var (income, expense) = SumShownSections(
                sections.Select(s => (s.Code, s.GroupType)),
                lines.Select(l => (l.Code, l.ParentSectionId)).ToList(),
                amounts.GroupBy(a => a.Key.GlGroup).ToDictionary(g => g.Key, g => g.Sum(a => a.Value)),
                incomeGroupTypes, expenseGroupTypes);
            foreach (var line in LoadOffStatement(cn, catalog, tableNo, fromPeriod, toPeriod, null, flipSign, convertUsaToCad: true, fx, cancelToken))
            {
                if (line.IsIncome) income += line.ByPeriod.Values.Sum();
                else expense += line.ByPeriod.Values.Sum();
            }
            var dividend = LoadOwnDividend(cn, catalog, fromPeriod, toPeriod, null, flipSign, fx, cancelToken).Sum(l => l.ByPeriod.Values.Sum());
            return ((double)income, (double)expense, (double)(income + expense), (double)dividend);
        }

        /// <summary>The grid's grand totals: each line counted under each SHOWN section that holds it, by that section's type.</summary>
        public static (decimal Income, decimal Expense) SumShownSections(
            IEnumerable<(short Code, short GroupType)> shownSections,
            IReadOnlyList<(short Group, short? Section)> lines,
            IReadOnlyDictionary<short, decimal> amountByGroup,
            HashSet<short> incomeGroupTypes,
            HashSet<short> expenseGroupTypes)
        {
            RefuseOverlappingGroupTypes(incomeGroupTypes, expenseGroupTypes);
            decimal income = 0m, expense = 0m;
            var any = false;
            foreach (var section in shownSections)
            {
                any = true;
                var total = lines.Where(l => l.Section == section.Code).Sum(l => amountByGroup.TryGetValue(l.Group, out var a) ? a : 0m);
                if (incomeGroupTypes.Contains(section.GroupType)) income += total;
                if (expenseGroupTypes.Contains(section.GroupType)) expense += total;
            }
            // Refused as the grid refuses it (D81): the tile showed $0 for such a table; now it says it was not loaded.
            return any ? (income, expense) : throw new InvalidOperationException(NoSectionsText("The GL table"));
        }

        /// <summary>Third review 1-42: what the screen says is in plain words; Deltek's table names go to the log.</summary>
        public const string NoSectionsShown =
            "Deltek's layout of this income statement does not say which of its lines are revenue and which are expense, so the P&L cannot be totalled. Ask accounting to set up the statement's sections in Deltek.";

        private static string NoSectionsText(string table)
        {
            Serilog.Log.Warning("{Table} has no section mapping (GLParentHeading / GLParentGroup / GLParentDetail): its lines cannot be classified as revenue or expense.", table);
            return NoSectionsShown;
        }

        /// <summary>Third review 1-19b: a group type in both the income and the expense setting put its lines in Net Income twice.
        /// Refused where the totals are added (the grid's and the tile's), in plain words; the setting names go to the log.</summary>
        public static void RefuseOverlappingGroupTypes(HashSet<short> incomeGroupTypes, HashSet<short> expenseGroupTypes)
        {
            var both = incomeGroupTypes.Intersect(expenseGroupTypes).OrderBy(t => t).ToList();
            if (both.Count == 0) return;
            Serilog.Log.Warning("PnLIncomeGroupTypes and PnLExpenseGroupTypes both hold {Types}.", string.Join(", ", both));
            throw new InvalidOperationException(
                $"The P&L settings count Deltek group type {string.Join(" and ", both)} as income and as expense at once, so its lines would be in Net Income twice. The P&L is not shown until whoever keeps the app's settings corrects them.");
        }

        public sealed record BuildResult(
            DataTable Table,
            int[] Periods,
            string[] PeriodColumnNames,
            decimal[] NetIncomeTrendValues,
            decimal[] RevenueTrendValues,
            decimal[] ExpenseTrendValues,
            string[] TrendLabels,
            int? MaxPostedPeriod,
            // True when revenue is shown positive; false in Deltek's own sign (the "Show revenue as positive" box not ticked).
            bool FlipSign = true)
        {
            /// <summary>The one read of the US dollar rule this result was converted on (FxRates). Null for a result built without one (tests).</summary>
            public FxRates? Fx { get; init; }

            /// <summary>Third review 1-37: the revenue and expense trends signed as the grid holds them. The two arrays above are sizes
            /// (what the stacked bars draw); a loss of revenue growing from -10 to -20 was told to Ask as 10, 20, "rising".</summary>
            public decimal[] RevenueTrendSigned { get; init; } = Array.Empty<decimal>();
            public decimal[] ExpenseTrendSigned { get; init; } = Array.Empty<decimal>();

            /// <summary>Third review 1-16a: every shown statement line of every month beside its ledger rows, on the grid's own read.
            /// Null for a result built without the check (tests).</summary>
            public PostedTieCheck? TieCheck { get; init; }

            /// <summary>What a reader of these figures must be told, as whole sentences: an account on two lines (D81), an org outside
            /// the three (1-36), the lines their ledger rows do not explain (1-16a). The screen, the workbook, Ask and get_gl_pnl show them.</summary>
            public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
        }

        /// <summary>
        /// Finding 17 (row 10464): a margin or a share of revenue means nothing when revenue is zero or less, so it is blank.
        /// December 2026 CAD (revenue -2,400) showed a margin of 7,321.4% on a loss. The one rule for the P&amp;L cards, the
        /// % Rev columns, their exports and the two P&amp;L tools.
        /// </summary>
        /// <summary>Item 9: the revenue the second net row ("with" or "without the dividend") is a share of. The dividend is revenue, and
        /// the two net rows differ by exactly the dividend of the month, so that row's revenue is the statement's revenue moved by the
        /// same amount. It divided by the statement's revenue, so in a month with a dividend the percent was not the row's own. In a
        /// month with none (November 2026: both rows 123,796.31, 29.1%) the two percents are equal, rightly.</summary>
        public static decimal RevenueOnTheOtherNetsBasis(decimal revenue, decimal otherNet, decimal net) => revenue + (otherNet - net);

        public static decimal? ShareOfRevenue(decimal amount, decimal revenue, bool revenueIsPositive = true)
            => (revenueIsPositive ? revenue : -revenue) > 0.01m ? amount / revenue : null;

        // Row 10571, item 12: the ledger drill's grid takes its headings from these names (GlProfitLossView.DrilldownGrid), and
        // showed "TransDate", "DocumentNo", "TransType" and "EntryCount". The headings are now words.
        public sealed record LedgerTransactionDrilldownRow(
            string Source,
            int Period,
            [property: System.ComponentModel.DisplayName("Date")] DateTime? TransDate,
            [property: System.ComponentModel.DisplayName("Document")] string DocumentNo,
            string Counterparty,
            string Account,
            [property: System.ComponentModel.DisplayName("Type")] string TransType,
            string Description,
            decimal Amount,
            [property: System.ComponentModel.DisplayName("Entries")] int EntryCount)
        {
            /// <summary>The line group of a row of the batch read of every line (1-16a); 0 for a row of one line's drill.</summary>
            [System.ComponentModel.Browsable(false)]
            public short LineGroupCode { get; init; }

            /// <summary>Deltek's posting run of the row (ledger PostSeq), in the order it posts.</summary>
            [System.ComponentModel.Browsable(false)]
            public int PostSeq { get; init; }

            /// <summary>Blank for a row the posted GL line holds; <see cref="NotYetInPostedGl"/> for one it does not hold yet.</summary>
            public string Posted { get; init; } = "";
        }

        public const string NotYetInPostedGl = "In the ledgers, not yet in the posted GL";

        /// <summary>A posted GL line beside its ledger rows (B7, row 10464, 21 Dec 2026).</summary>
        public sealed record PostedTie(IReadOnlyList<LedgerTransactionDrilldownRow> Rows, decimal PostedLine, decimal LedgerTotal,
            decimal NotYetPosted, int NotYetPostedRows, bool Explained)
        {
            /// <summary>The words under the drill's title: the posted line, the ledger rows, and the named difference.</summary>
            public string Summary => NotYetPostedRows == 0 && Explained
                ? $"{Rows.Count:N0} grouped entries add up to the posted GL line | Total {LedgerTotal:C0}"
                : Explained
                    // Third review 1-16c: the rows ADD UP TO the line; that they are its rows is not checked (DOES NOT CHECK, below).
                    ? $"Posted GL line {PostedLine:C0}: the first {Rows.Count - NotYetPostedRows:N0} grouped entries add up to it | {NotYetInPostedGl}: {NotYetPosted:C0} in {NotYetPostedRows:N0} entries, marked in the Posted column (Deltek has not yet added these posting runs to its GL summary) | All ledger rows {LedgerTotal:C0}"
                    // Third review 1-16b: to the cent. A difference of 31 cents read "Difference $0 NOT EXPLAINED".
                    : $"Posted GL line {PostedLine:C2} | Ledger rows {LedgerTotal:C2} in {Rows.Count:N0} grouped entries | Difference {PostedLine - LedgerTotal:C2} NOT EXPLAINED by posting order: the rows below do not add up to the line";
        }

        /// <summary>
        /// B7 (row 10464, 21 Dec 2026): the GL P&amp;L cell is Deltek's GL summary and its drill is the ledger rows. In the running
        /// month Deltek's ledgers hold posting runs its GL summary does not hold yet: on 21 Dec, GLSummary 202612 was the ledger
        /// rows of PostSeq 96 and earlier for 85 of 85 account-orgs, and the ledgers ran to PostSeq 103 (Revenue CAD: cell 21,100,
        /// ledger rows -2,400, the 23,500 between them one credit of PostSeq 101). So the rows are split at the latest posting
        /// run up to which they add up to the posted line; the later rows are marked and totalled, and the cell stays posted.
        /// When no posting run splits them so, the difference is said to be unexplained, never hidden.
        /// DOES NOT CHECK: a line whose later rows happen to net to zero (it reads as fully posted, and the totals agree).
        /// </summary>
        public static PostedTie TieToPostedLine(IReadOnlyList<LedgerTransactionDrilldownRow> rows, decimal postedLine)
        {
            var total = rows.Sum(r => r.Amount);
            if (Math.Abs(total - postedLine) < 0.01m) return new PostedTie(rows, postedLine, total, 0m, 0, true);
            foreach (var cut in rows.Select(r => r.PostSeq).Distinct().OrderByDescending(s => s))
            {
                var posted = rows.Where(r => r.PostSeq < cut).Sum(r => r.Amount);
                if (Math.Abs(posted - postedLine) >= 0.01m) continue;
                var marked = rows.Select(r => r.PostSeq >= cut ? r with { Posted = NotYetInPostedGl } : r)
                    .OrderBy(r => r.Posted.Length > 0).ToList();
                return new PostedTie(marked, postedLine, total, total - posted, marked.Count(r => r.Posted.Length > 0), true);
            }
            return new PostedTie(rows, postedLine, total, total - postedLine, 0, false);
        }

        public async Task<BuildResult> BuildProfitLossAsync(
            short tableNo,
            DateTime fromDate,
            DateTime toDate,
            string? orgFilter,
            bool flipSign,
            bool forceRefresh,
            CancellationToken cancelToken)
        {
            // forceRefresh currently unused; kept to align with UI and future caching.
            _ = forceRefresh;

            return await Task.Run(() =>
            {
                cancelToken.ThrowIfCancellationRequested();
                var catalog = _catalog;

                using var cn = CreateConnection();
                cn.Open();

                var periods = BuildMonthPeriods(fromDate, toDate);
                if (periods.Count == 0)
                    throw new InvalidOperationException("No accounting periods found for the selected date range.");

                var minP = periods.Min();
                var maxP = periods.Max();
                // Resolve the max posted GL period first so the empty-range error can
                // tell the user where data does exist instead of the bare "no data found"
                // (the next operator would otherwise have to guess the post lag).
                var maxPostedPeriod = LoadMaxGlPeriodSync(cn, catalog, orgFilter, cancelToken);
                if (!HasAnyGlSummaryInRange(cn, minP, maxP, orgFilter, catalog, cancelToken))
                {
                    var hint = maxPostedPeriod.HasValue
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            " GL is posted through {0:0000}-{1:00}; pick a To-date that includes that period or earlier.",
                            maxPostedPeriod.Value / 100,
                            maxPostedPeriod.Value % 100)
                        : string.Empty;
                    throw new InvalidOperationException(
                        "No GL summary data found for the selected date range." + hint);
                }

                var periodColumnNames = periods.Select(PeriodColumnHeader).ToArray();

                // Load parent groups (sections) and detail groups (line items) for the selected GL table.
                var sections = LoadSections(cn, tableNo, catalog, cancelToken);
                var lines = LoadLineGroups(cn, tableNo, catalog, cancelToken);

                // Aggregate amounts per (GLGroup, Period) for the table, filtered by org if provided.
                // When org filter is blank we consolidate USA-org rows to CAD using the configured FX rate.
                var convertUsaToCad = string.IsNullOrWhiteSpace(orgFilter);
                var fx = FxRates.Load(_financialsOptions);
                var seen = new List<(short Group, string Account, string Org)>();
                var amounts = LoadAmountsByGroupAndPeriod(catalog, cn, tableNo, minP, maxP, orgFilter, flipSign, convertUsaToCad, fx, cancelToken, seen);

                // Build output table.
                var dt = new DataTable("PnL");
                dt.Columns.Add("Section", typeof(string));
                dt.Columns.Add("LineItem", typeof(string));
                dt.Columns.Add("RowKind", typeof(string));           // Detail, SectionTotal, GrandTotal
                dt.Columns.Add("LineGroupCode", typeof(short));
                dt.Columns.Add("SectionSort", typeof(int));
                dt.Columns.Add("SectionGroupType", typeof(short));
                dt.Columns.Add("LineSort", typeof(int));
                dt.Columns.Add("IsAllZero", typeof(bool));

                foreach (var col in periodColumnNames)
                    dt.Columns.Add(col, typeof(decimal));

                // Executive columns
                dt.Columns.Add("Current", typeof(decimal));
                dt.Columns.Add("Prior", typeof(decimal));
                dt.Columns.Add("MoM", typeof(decimal));
                dt.Columns.Add("MoMPct", typeof(decimal));
                dt.Columns.Add("YTD", typeof(decimal));
                dt.Columns.Add("TTM", typeof(decimal));
                dt.Columns.Add("PctOfRevenue", typeof(decimal));

                // Map periods to columns by index.
                var colByPeriod = new Dictionary<int, string>();
                for (var i = 0; i < periods.Count; i++)
                    colByPeriod[periods[i]] = periodColumnNames[i];

                // If we have section mappings, use them; otherwise, just list all line groups as one section.
                if (sections.Count > 0)
                {
                    foreach (var sec in sections.OrderBy(s => s.SortOrder).ThenBy(s => s.Description))
                    {
                        var secLines = lines.Where(l => l.ParentSectionId == sec.Code).OrderBy(l => l.SortOrder).ThenBy(l => l.Description).ToList();
                        if (secLines.Count == 0)
                            continue;

                        foreach (var line in secLines)
                            AddLine(dt, sec.Description, sec.SortOrder, sec.GroupType, line.Description, line.SortOrder, line.Code, colByPeriod, amounts);
                    }
                }
                else
                {
                    // D81 (Codex 20 Dec): with no section (parent group) mapping nothing says which lines are revenue
                    // and which are expense; every line used to get group type 0, so the totals read $0 beside real
                    // detail. Refuse with the reason instead of showing zero totals.
                    throw new InvalidOperationException(NoSectionsText($"GL table {tableNo}"));
                }

                var incomeTypes = ParseGroupTypeSet(_financialsOptions.PnLIncomeGroupTypes, DefaultIncomeGroupTypes);
                var expenseTypes = ParseGroupTypeSet(_financialsOptions.PnLExpenseGroupTypes, DefaultExpenseGroupTypes);
                var offStatement = LoadOffStatement(cn, catalog, tableNo, minP, maxP, orgFilter, flipSign, convertUsaToCad, fx, cancelToken);
                // Q6 (round 3): the dividend is a named line under every org; one org's totals keep it, so it is marked as in them.
                offStatement.AddRange(LoadOwnDividend(cn, catalog, minP, maxP, orgFilter, flipSign, fx, cancelToken)
                    .Where(d => !offStatement.Any(l => l.Code == d.Code)));
                AddOffStatementLines(dt, offStatement, colByPeriod, incomeTypes, expenseTypes);
                AddSectionTotals(dt, periodColumnNames);
                AddGrandTotals(
                    dt,
                    periodColumnNames,
                    incomeTypes,
                    expenseTypes);
                AddOwnDividendNet(dt, periodColumnNames, colByPeriod, offStatement);
                // Third review D81, 1-36, 1-16a: what the reader must be told of these figures, from the grid's own read.
                var notes = new List<string>();
                var shownPlacements = sections.SelectMany(sec => lines.Where(l => l.ParentSectionId == sec.Code)
                    .Select(l => (l.Code, l.Description, sec.Description))).ToList();
                if (AccountsOnTwoShownLines(seen.Select(s => (s.Group, s.Account)), shownPlacements) is { Length: > 0 } twice) notes.Add(twice);
                if (convertUsaToCad && OtherOrgsNote(seen.Select(s => s.Org)) is { Length: > 0 } otherOrgs) notes.Add(otherOrgs);
                if (UnmappedExpenseNote(offStatement) is { Length: > 0 } unmapped) notes.Add(unmapped);
                // Before the months not begun are blanked, so every cell checked is a figure.
                var tieCheck = CheckEveryLineAgainstItsLedgerRows(dt, periods.ToArray(), periodColumnNames, tableNo, minP, maxP, orgFilter, flipSign, fx, cancelToken);
                if (tieCheck.Note.Length > 0) notes.Add(tieCheck.Note);
                // Findings 4 and 5: Current, the comparisons, TTM and the trends end at a complete month.
                // Item 3 (row 10464, 21 Dec): a month that has not begun and holds no amount on any line is blank (a dash on screen and
                // in the workbook), not $0, as on the Billed P&L (B9). After the totals, so they add the same.
                BlankMonthsNotBegun(dt, periods.ToArray(), periodColumnNames, DateTime.Today);
                var lastComplete = PrSummaryPeriod.LastComplete(maxPostedPeriod, DateTime.Today);
                ComputeExecutiveColumns(dt, periods.ToArray(), periodColumnNames, lastComplete, flipSign);

                 var trendMonths = TrendMonths(periods, lastComplete);
                 var trendColumns = periodColumnNames[trendMonths];
                 var netTrend = GetTrend(dt, "Net Income", trendColumns);
                 var revSigned = GetTrend(dt, "Total Revenue", trendColumns);
                 var expSigned = GetTrend(dt, "Total Expenses", trendColumns);
                 var revTrend = revSigned.Select(Math.Abs).ToArray();
                 var expTrend = expSigned.Select(Math.Abs).ToArray();
                 var trendLabels = periods.ToArray()[trendMonths].Select(PeriodChartLabel).ToArray();

                 return new BuildResult(dt, periods.ToArray(), periodColumnNames, netTrend, revTrend, expTrend, trendLabels, maxPostedPeriod, flipSign)
                {
                    Fx = fx,
                    RevenueTrendSigned = revSigned,
                    ExpenseTrendSigned = expSigned,
                    TieCheck = tieCheck,
                    Notes = notes,
                };
             }, cancelToken).ConfigureAwait(false);
         }

        private static int ToPeriod(DateTime d) => (d.Year * 100) + d.Month;

        // ── third review: an account on two lines (D81), an org outside the three (1-36) ─────────────────────────────────

        /// <summary>
        /// Third review D81: Deltek's statement layout can put one account inside two shown lines (two line groups whose account
        /// ranges overlap, or one line group under two sections). Each line then holds the account's money, and a total that adds
        /// both holds it twice. The figures are Deltek's own layout and are left as they are; this is the sentence that says so, naming
        /// the accounts and their lines. Empty when no account with money in the range is on two shown lines.
        /// <paramref name="accountGroups"/>: each (line group, account) the grid's read returned.
        /// <paramref name="shownPlacements"/>: each (line group, line name, section name) the grid shows.
        /// </summary>
        public static string AccountsOnTwoShownLines(
            IEnumerable<(short Group, string Account)> accountGroups,
            IReadOnlyList<(short Group, string Line, string Section)> shownPlacements)
        {
            var twice = accountGroups.Select(a => (a.Group, Account: (a.Account ?? "").Trim())).Distinct()
                .GroupBy(a => a.Account, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Account: g.Key, Lines: shownPlacements.Where(p => g.Any(a => a.Group == p.Group))
                    .Select(p => $"{p.Line} under {p.Section}").Distinct().ToList()))
                .Where(a => a.Lines.Count > 1)
                .ToList();
            if (twice.Count == 0) return "";
            // The accounts of one pair of lines are named together, so the two lines are said once.
            var pairs = twice.GroupBy(a => string.Join(" and ", a.Lines), StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    var accounts = g.Select(a => a.Account).OrderBy(a => a, StringComparer.Ordinal).ToList();
                    return $"{g.Key} ({string.Join(", ", accounts.Take(12))}{(accounts.Count > 12 ? $" and {accounts.Count - 12:N0} more" : "")})";
                }).ToList();
            return $"Deltek's layout of this statement puts {twice.Count:N0} account{(twice.Count == 1 ? "" : "s")} on more than one line, so each of those lines holds the same money and a total that adds them holds it more than once: "
                   + string.Join("; ", pairs) + ". The figures are left as Deltek lays them out; whether the statement means it so is not known.";
        }

        /// <summary>Ian 21 Dec (#157864): all orgs is CAD + USA + BCC.</summary>
        public static readonly IReadOnlyList<string> TheThreeOrgs = new[] { "CAD", "USA", "BCC" };

        /// <summary>Third review 1-36: "All" is said to be CAD + USA + BCC, and the read takes every org. A row of any other org is
        /// added at face value; this is the sentence that names it. Empty when every row is of the three.</summary>
        public static string OtherOrgsNote(IEnumerable<string?> orgs)
        {
            var others = orgs.Select(o => (o ?? "").Trim()).Where(o => !TheThreeOrgs.Contains(o, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(o => o, StringComparer.Ordinal).ToList();
            return others.Count == 0 ? ""
                : $"All orgs also holds rows of {string.Join(", ", others.Select(o => o.Length == 0 ? "no org" : "org " + o))}, added as they are stored: they are in none of CAD, USA or BCC.";
        }

        // ── third review 1-16a: every shown line beside its ledger rows ───────────────────────────────────────────────────

        /// <summary>One posted figure its ledger rows do not explain.</summary>
        public sealed record PostedTieCell(string Section, string LineItem, int Period, decimal PostedLine, decimal LedgerTotal);

        /// <summary>The check of a whole grid: whether it ran, how many figures it compared, and the ones not explained.</summary>
        public sealed record PostedTieCheck(bool Ran, string WhyNot, int Compared, IReadOnlyList<PostedTieCell> NotExplained)
        {
            /// <summary>The sentence for the screen, the workbook, Ask and the tool; empty when the check ran and every figure is explained.</summary>
            public string Note => !Ran
                ? $"The posted figures were NOT compared with their ledger rows ({WhyNot}), so no line is marked. A month's own comparison still runs when it is opened."
                : NotExplained.Count == 0 ? ""
                : $"{NotExplained.Count:N0} of {Compared:N0} posted figures are NOT EXPLAINED by their ledger rows (marked in the grid; which side is wrong is not known): "
                  + string.Join("; ", NotExplained.Take(6).Select(c => $"{c.LineItem} {PrSummaryPeriod.Label(c.Period.ToString(CultureInfo.InvariantCulture))}: posted {c.PostedLine:C2}, ledger rows {c.LedgerTotal:C2}"))
                  + (NotExplained.Count > 6 ? $"; and {NotExplained.Count - 6:N0} more" : "") + ".";
        }

        /// <summary>The grid shows whole dollars, so a gap under a dollar (4 cents on 23 Dec 2026) marks no figure and no total. The month's own list still says it to the cent.</summary>
        public const decimal SmallestMarkedGap = 1m;

        /// <summary>The hidden column holding what a row's name is marked with (ShownLineItem adds it).</summary>
        public const string TieNoteColumn = "TieNote";

        /// <summary>The hidden column holding the mark of one month's cell: null when the figure is explained or was not compared.</summary>
        public static string TieColumn(string periodColumn) => periodColumn + " tie";

        private static string TieMark(DataRow row)
            => row.Table.Columns.Contains(TieNoteColumn) && row[TieNoteColumn] is string { Length: > 0 } note ? " [" + note + "]" : "";

        /// <summary>
        /// Third review 1-16a: <see cref="TieToPostedLine"/> ran only when one month of one line was opened, so the cell, the line,
        /// the totals, the cards, the workbook, Ask and get_gl_pnl never said that a posted figure was not its ledger rows. Here it
        /// runs for every statement line of every month of a built grid, on the ledger rows of one batch read
        /// (<paramref name="ledger"/>: line group, month, posting run, amount signed and converted as the grid's), and marks
        /// the cell (<see cref="TieColumn"/>), the line and every total that adds the line (<see cref="TieNoteColumn"/>).
        /// COMPARES: the detail rows with a line group of 0 or more. DOES NOT COMPARE: an account on no statement line and the
        /// dividend's own line (negative codes; their month's comparison runs when opened); what TieToPostedLine does not (later
        /// rows that net to zero). Would not catch: a posted figure and ledger rows that are both wrong by the same amount.
        /// </summary>
        public static PostedTieCheck ApplyTieCheck(DataTable dt, int[] periods, string[] periodColumnNames,
            IEnumerable<(short Group, int Period, int PostSeq, decimal Amount)> ledger)
        {
            if (!dt.Columns.Contains(TieNoteColumn)) dt.Columns.Add(TieNoteColumn, typeof(string));
            foreach (var col in periodColumnNames)
                if (!dt.Columns.Contains(TieColumn(col))) dt.Columns.Add(TieColumn(col), typeof(string));
            var byCell = ledger.GroupBy(l => (l.Group, l.Period)).ToDictionary(g => g.Key, g => (IReadOnlyList<LedgerTransactionDrilldownRow>)g
                .Select(x => new LedgerTransactionDrilldownRow("", x.Period, null, "", "", "", "", "", x.Amount, 1) { PostSeq = x.PostSeq }).ToList());
            static bool Is(DataRow r, string kind) => string.Equals(Convert.ToString(r["RowKind"]), kind, StringComparison.OrdinalIgnoreCase);
            var details = dt.Rows.Cast<DataRow>().Where(r => Is(r, "Detail")).ToList();
            var notExplained = new List<PostedTieCell>();
            var compared = 0;
            foreach (var row in details)
            {
                if (row["LineGroupCode"] is not short code || code < 0) continue;
                var months = new List<string>();
                for (var i = 0; i < periodColumnNames.Length && i < periods.Length; i++)
                {
                    if (row[periodColumnNames[i]] is not decimal posted) continue;
                    var rows = byCell.TryGetValue((code, periods[i]), out var found) ? found : Array.Empty<LedgerTransactionDrilldownRow>();
                    if (posted == 0m && rows.Count == 0) continue;
                    compared++;
                    var tie = TieToPostedLine(rows, posted);
                    if (tie.Explained || Math.Abs(posted - tie.LedgerTotal) < SmallestMarkedGap) continue;
                    row[TieColumn(periodColumnNames[i])] = $"Posted {posted:C2}; its ledger rows add up to {tie.LedgerTotal:C2}. The difference of {posted - tie.LedgerTotal:C2} is NOT EXPLAINED by posting order. Which side is wrong is not known.";
                    months.Add(PrSummaryPeriod.Label(periods[i].ToString(CultureInfo.InvariantCulture)));
                    notExplained.Add(new PostedTieCell(Convert.ToString(row["Section"]) ?? "", Convert.ToString(row["LineItem"]) ?? "", periods[i], posted, tie.LedgerTotal));
                }
                if (months.Count > 0) row[TieNoteColumn] = "ledger rows do not explain " + string.Join(", ", months);
            }

            // Every total that adds a marked line is marked in the same months.
            string Bucket(DataRow r) => dt.Columns.Contains(TotalBucketColumn) ? Convert.ToString(r[TotalBucketColumn]) ?? "" : "";
            foreach (var total in dt.Rows.Cast<DataRow>().Where(r => Is(r, "SectionTotal") || Is(r, "GrandTotal")).ToList())
            {
                var line = Convert.ToString(total["LineItem"]) ?? "";
                var adds = Is(total, "SectionTotal")
                    ? details.Where(d => Equals(d["Section"], total["Section"]) && Equals(d["SectionSort"], total["SectionSort"]))
                    : line == "Total Revenue" ? details.Where(d => Bucket(d) == "Income")
                    : line == "Total Expenses" ? details.Where(d => Bucket(d) == "Expense")
                    : details.Where(d => Bucket(d) is "Income" or "Expense");
                var marked = 0;
                foreach (var col in periodColumnNames)
                {
                    var lines = adds.Where(d => d[TieColumn(col)] is string).Select(d => Convert.ToString(d["LineItem"]) ?? "").Distinct().ToList();
                    if (lines.Count == 0) continue;
                    marked = Math.Max(marked, lines.Count);
                    total[TieColumn(col)] = $"Adds {lines.Count:N0} figure{(lines.Count == 1 ? "" : "s")} NOT EXPLAINED by the ledger rows: {string.Join("; ", lines)}.";
                }
                if (marked > 0) total[TieNoteColumn] = "adds a line its ledger rows do not explain";
            }
            return new PostedTieCheck(true, "", compared, notExplained);
        }

        /// <summary>The seconds the batch read of the ledger rows may take before the grid is shown without the comparison (and says so).</summary>
        public const int TieCheckSeconds = SqlTimeouts.UiFacing;

        /// <summary>1-16a: the batch read and <see cref="ApplyTieCheck"/>. A read that fails or runs out of time does not stop the grid:
        /// the result says the comparison did not run.</summary>
        private PostedTieCheck CheckEveryLineAgainstItsLedgerRows(DataTable dt, int[] periods, string[] periodColumnNames, short tableNo,
            int minPeriod, int maxPeriod, string? orgFilter, bool flipSign, FxRates fx, CancellationToken cancelToken)
        {
            try
            {
                var rows = LoadLineItemTransactionsAsync(tableNo, 0, minPeriod, orgFilter, flipSign, cancelToken, fx, toPeriod: maxPeriod, everyLine: true)
                    .GetAwaiter().GetResult();
                return ApplyTieCheck(dt, periods, periodColumnNames, rows.Select(r => (r.LineGroupCode, r.Period, r.PostSeq, r.Amount)));
            }
            catch (OperationCanceledException) when (cancelToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                cancelToken.ThrowIfCancellationRequested();   // the driver reports a cancelled command as its own error: a reader's cancel is not a failed read
                Serilog.Log.Warning(ex, "GL P&L: the batch read of the ledger rows for table {TableNo}, {From}-{To} failed; the grid is shown without the comparison.", tableNo, minPeriod, maxPeriod);
                return new PostedTieCheck(false, $"the read of the ledger rows failed or took longer than {TieCheckSeconds} seconds", 0, Array.Empty<PostedTieCell>());
            }
        }

        /// <summary>Item 3: blanks each month after <paramref name="today"/>'s in which no detail line has an amount. Returns the months blanked.</summary>
        public static List<int> BlankMonthsNotBegun(DataTable dt, int[] periods, string[] periodColumnNames, DateTime today)
        {
            var now = ToPeriod(today);
            var blanked = new List<int>();
            for (var i = 0; i < periods.Length; i++)
            {
                var col = periodColumnNames[i];
                if (periods[i] <= now) continue;
                if (dt.Rows.Cast<DataRow>().Any(r => string.Equals(Convert.ToString(r["RowKind"]), "Detail", StringComparison.OrdinalIgnoreCase) && r[col] is decimal d && d != 0m)) continue;
                foreach (DataRow r in dt.Rows) r[col] = DBNull.Value;
                blanked.Add(periods[i]);
            }
            return blanked;
        }

        /// <summary>Item 3: a month-on-month percent only on a prior month that is an amount of the line's own kind: above zero for
        /// income and net income, below zero for an expense line (shown negative when revenue is shown positive; the other way round in
        /// Deltek's own sign). A loss of 100 after a loss of 50 read +100.0%; a credit on an expense line did the same.</summary>
        public static bool HasMoMPct(decimal prior, bool expenseLine, bool revenuePositive)
            => prior != 0m && (prior > 0m) == (expenseLine != revenuePositive);

        /// <summary>An expense detail line, an expense section's total, or Total Expenses.</summary>
        public static bool IsExpenseRow(DataRow r, HashSet<short> expenseGroupTypes)
            => string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase)
                ? string.Equals(Convert.ToString(r["LineItem"]), "Total Expenses", StringComparison.OrdinalIgnoreCase)
                : r["SectionGroupType"] is short gt && expenseGroupTypes.Contains(gt);

        private static void AddLine(
            DataTable dt,
            string section,
            int sectionSort,
            short sectionGroupType,
            string lineItem,
            int lineSort,
            short glGroup,
            Dictionary<int, string> colByPeriod,
            Dictionary<(short GlGroup, int Period), decimal> amounts)
        {
            var row = dt.NewRow();
            row["Section"] = section;
            row["LineItem"] = lineItem;
            row["RowKind"] = "Detail";
            row["LineGroupCode"] = glGroup;
            row["SectionSort"] = sectionSort;
            row["SectionGroupType"] = sectionGroupType;
            row["LineSort"] = lineSort;

            foreach (var kvp in colByPeriod)
            {
                var period = kvp.Key;
                var col = kvp.Value;
                row[col] = amounts.TryGetValue((glGroup, period), out var a) ? a : 0m;
            }

            dt.Rows.Add(row);
        }

        private static void AddSectionTotals(DataTable dt, string[] periodColumnNames)
        {
            var sections = dt.Rows.Cast<DataRow>()
                .Where(r => string.Equals(Convert.ToString(r["RowKind"]), "Detail", StringComparison.OrdinalIgnoreCase))
                .GroupBy(r => new
                {
                    Section = Convert.ToString(r["Section"]) ?? "",
                    Sort = r["SectionSort"] is int i ? i : 0
                })
                .OrderBy(g => g.Key.Sort)
                .ThenBy(g => g.Key.Section, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var g in sections)
            {
                var tr = dt.NewRow();
                tr["Section"] = g.Key.Section;
                tr["LineItem"] = "Total";
                tr["RowKind"] = "SectionTotal";
                tr["LineGroupCode"] = DBNull.Value;
                tr["SectionSort"] = g.Key.Sort;
                tr["SectionGroupType"] = g.FirstOrDefault()?["SectionGroupType"] is short gt ? gt : (short)0;
                tr["LineSort"] = int.MaxValue - 10;

                foreach (var col in periodColumnNames)
                {
                    var sum = 0m;
                    foreach (var r in g)
                        sum += r[col] is decimal d ? d : 0m;
                    tr[col] = sum;
                }

                dt.Rows.Add(tr);
            }
        }

        /// <summary>
        /// Row 10707, F7: the name a total is shown under. "Total Revenue" in the Summary adds every income section (Revenue and Other
        /// Income, the dividend line with it under one org), and the Revenue section's own total stood under it as "Total", with another
        /// figure. The Summary's total now names the sections it adds, and a section's total its section. LineItem stays the row's key: the
        /// cards, the trends and the drills find their rows by it.
        /// </summary>
        public static string ShownLineItem(DataRow row)
        {
            var line = Convert.ToString(row["LineItem"]) ?? "";
            var kind = Convert.ToString(row["RowKind"]);
            if (row.Table is not { } table || !table.Columns.Contains(TotalBucketColumn)) return line;   // the Billed P&L: its totals are named
            if (string.Equals(kind, "SectionTotal", StringComparison.OrdinalIgnoreCase))
            {
                var section = Convert.ToString(row["Section"]) ?? "";
                // Second look, new 5: the total of the lines named again read only "Total", under totals that already hold them.
                if (line == "Total" && section == OwnDividendInTotalsSection) return OwnDividendTotalShown;
                if (line != "Total" || section.Length == 0) return line + TieMark(row);
                // Third review 1-39: a section named in more than 40 characters had a total called only "Total", under totals of
                // other names. Its name is shortened at a word, and kept.
                return (section.Length > 40 ? ShortSection(section) : section) + " section total" + TieMark(row);
            }
            if (!string.Equals(kind, "GrandTotal", StringComparison.OrdinalIgnoreCase)) return line + TieMark(row);
            var bucket = line switch { "Total Revenue" => "Income", "Total Expenses" => "Expense", _ => "" };
            if (bucket.Length == 0) return line + TieMark(row);
            var sections = table.Rows.Cast<DataRow>()
                .Where(r => Convert.ToString(r["RowKind"]) == "Detail" && Convert.ToString(r[TotalBucketColumn]) == bucket)
                .Select(r => Convert.ToString(r["Section"]) ?? "").Distinct().ToList();
            return (sections.Count > 1 ? $"{line} ({string.Join(" + ", sections)})" : line) + TieMark(row);
        }

        /// <summary>1-39: the first 40 characters of a section's name, cut back to a whole word, with "..." for the rest.</summary>
        internal static string ShortSection(string section)
        {
            var cut = section[..40];
            var space = cut.LastIndexOf(' ');
            return (space > 20 ? cut[..space] : cut).TrimEnd(' ', '(', ',') + "...";
        }

        /// <summary>D81: the column naming the grand total a detail line is counted in ("Income", "Expense" or blank).</summary>
        public const string TotalBucketColumn = "TotalBucket";

        private static void AddGrandTotals(
            DataTable dt,
            string[] periodColumnNames,
            HashSet<short> incomeGroupTypes,
            HashSet<short> expenseGroupTypes)
        {
            static short GtOf(DataRow r) => r["SectionGroupType"] is short s ? s : (short)0;

            RefuseOverlappingGroupTypes(incomeGroupTypes, expenseGroupTypes);
            var detailRows = dt.Rows.Cast<DataRow>()
                .Where(r => string.Equals(Convert.ToString(r["RowKind"]), "Detail", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var incomeRows = detailRows.Where(r => incomeGroupTypes.Contains(GtOf(r))).ToList();
            var expenseRows = detailRows.Where(r => expenseGroupTypes.Contains(GtOf(r))).ToList();

            // D81 (Codex 20 Dec): each detail line carries the total it is counted in, so a grand-total drill lists the
            // SAME lines (by group type), not lines whose section name says "revenue" / "expense". A revenue group
            // named "Fees" used to vanish from the drill, and unclassified lines entered the Net Income drill.
            if (!dt.Columns.Contains(TotalBucketColumn))
                dt.Columns.Add(TotalBucketColumn, typeof(string));
            foreach (var r in incomeRows) r[TotalBucketColumn] = "Income";
            foreach (var r in expenseRows) r[TotalBucketColumn] = "Expense";

            AddGrand("Total Revenue", incomeRows);
            AddGrand("Total Expenses", expenseRows);
            AddGrand("Net Income", incomeRows.Concat(expenseRows).ToList());

            void AddGrand(string lineItem, List<DataRow> src)
            {
                var r = dt.NewRow();
                r["Section"] = "Summary";
                r["LineItem"] = lineItem;
                r["RowKind"] = "GrandTotal";
                r["LineGroupCode"] = DBNull.Value;
                // Keep Summary at the top for exec-first scanning.
                r["SectionSort"] = -1;
                r["LineSort"] = lineItem switch
                {
                    "Total Revenue" => int.MaxValue - 100,
                    "Total Expenses" => int.MaxValue - 99,
                    _ => int.MaxValue - 98
                };

                foreach (var col in periodColumnNames)
                {
                    var sum = 0m;
                    foreach (var rr in src)
                        sum += rr[col] is decimal d ? d : 0m;
                    r[col] = sum;
                }

                dt.Rows.Add(r);
            }
        }

        private void ComputeExecutiveColumns(DataTable dt, int[] periods, string[] periodColumnNames, int? maxPostedPeriod, bool flipSign)
        {
            if (periods.Length == 0)
                return;

            var fyStartMonth = ReadInt("Financials.PnL.FiscalYearStartMonth", 1);
            fyStartMonth = Math.Clamp(fyStartMonth, 1, 12);
            var window = ExecutiveWindow(periods, maxPostedPeriod, fyStartMonth);
            var curIdx = window.CurrentIndex;
            var priorIdx = window.PriorIndex;
            if (curIdx < 0)
            {
                // No complete month in the range (row 10574): Current, Prior, MoM, YTD, TTM and % Rev stay blank.
                foreach (DataRow r in dt.Rows)
                    r["IsAllZero"] = periodColumnNames.All(c => !(r[c] is decimal d && d != 0m));
                return;
            }

            var expenseTypes = ParseGroupTypeSet(_financialsOptions.PnLExpenseGroupTypes, DefaultExpenseGroupTypes);
            var curCol = periodColumnNames[curIdx];
            var priorCol = priorIdx >= 0 ? periodColumnNames[priorIdx] : null;

            // The statement's own Net Income in the current month: the second net row differs from it by the month's dividend (item 9).
            var netCurrent = dt.Rows.Cast<DataRow>().Where(r => Convert.ToString(r["RowKind"]) == "GrandTotal" && Convert.ToString(r["LineItem"]) == "Net Income").Select(r => r[curCol] is decimal nd ? nd : 0m).FirstOrDefault();
            // Revenue denominator uses grand total "Total Revenue" current period.
            var revenueCurrent = 0m;
            foreach (DataRow r in dt.Rows)
            {
                if (!string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(Convert.ToString(r["LineItem"]), "Total Revenue", StringComparison.OrdinalIgnoreCase))
                    continue;
                revenueCurrent = r[curCol] is decimal d ? d : 0m;
                break;
            }

            foreach (DataRow r in dt.Rows)
            {
                var cur = r[curCol] is decimal cd ? cd : 0m;
                r["Current"] = cur;

                // D77 (Codex 20 Dec): with no prior month in the range, Prior / MoM / MoM % are blank, not "prior = 0".
                if (priorCol != null)
                {
                    var prior = r[priorCol] is decimal pd ? pd : 0m;
                    var mom = cur - prior;
                    r["Prior"] = prior;
                    r["MoM"] = mom;
                    if (HasMoMPct(prior, IsExpenseRow(r, expenseTypes), flipSign))
                        r["MoMPct"] = mom / prior;
                }

                // D77: YTD and TTM only over complete windows ending at the current month; otherwise blank.
                if (window.YtdIndexes != null) r["YTD"] = Sum(r, window.YtdIndexes.ToList());
                if (window.TtmIndexes != null) r["TTM"] = Sum(r, window.TtmIndexes.ToList());

                // Item 9 (row 10464): the second net row's percent is of the revenue on its own basis (with or without the dividend).
                var revenueForRow = Convert.ToString(r["LineItem"]) is NetWithOwnDividend or NetWithoutOwnDividend
                    ? RevenueOnTheOtherNetsBasis(revenueCurrent, cur, netCurrent) : revenueCurrent;
                if (ShareOfRevenue(cur, revenueForRow, flipSign) is { } share)
                    r["PctOfRevenue"] = share;

                r["IsAllZero"] = IsAllZero(r);
            }

            decimal Sum(DataRow row, List<int> idxs)
            {
                var s = 0m;
                foreach (var i in idxs)
                {
                    var col = periodColumnNames[i];
                    s += row[col] is decimal d ? d : 0m;
                }
                return s;
            }

            bool IsAllZero(DataRow row)
            {
                foreach (var col in periodColumnNames)
                {
                    if (row[col] is decimal d && d != 0m)
                        return false;
                }
                return true;
            }
        }

        private static decimal[] GetTrend(DataTable dt, string lineItem, string[] periodColumnNames)
        {
            var row = dt.Rows.Cast<DataRow>()
                .FirstOrDefault(r =>
                    string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Convert.ToString(r["LineItem"]), lineItem, StringComparison.OrdinalIgnoreCase));

            if (row == null)
                return Array.Empty<decimal>();

            return periodColumnNames.Select(c => row[c] is decimal d ? d : 0m).ToArray();
        }

        /// <summary>
        /// The months of the trend charts: up to 12, ending at Current (<see cref="ExecutiveWindow"/>), the last posted
        /// month in the range. They used to end at the range's last month, so months not posted yet drew as $0.
        /// </summary>
        public static Range TrendMonths(IReadOnlyList<int> periods, int? lastPostedPeriod)
        {
            var end = ExecutiveWindow(periods, lastPostedPeriod, fyStartMonth: 1).CurrentIndex + 1;
            return Math.Max(0, end - 12)..end;
        }

        /// <summary>
        /// D77 (Codex 20 Dec): the comparison windows of the P&amp;L executive columns, shared by the GL and Billed P&amp;L
        /// (BilledFinancialsPresenter used its own copy). Current = the last month on or before the last posted / billed
        /// month. Prior = the month before it, -1 if not in the range. YTD = fiscal-year start through Current, null if
        /// the range does not reach back to the fiscal-year start. TTM = the 12 months ending at Current, null if the
        /// range holds fewer. The old code took TTM as the last 12 DISPLAYED months (two unposted months in, two posted
        /// out) and treated a missing prior or year start as zero. CurrentIndex is -1, and the rest empty, when a last
        /// month is given and no month of the range is on or before it: the callers leave the columns blank.
        /// </summary>
        public static (int CurrentIndex, int PriorIndex, IReadOnlyList<int>? YtdIndexes, IReadOnlyList<int>? TtmIndexes)
            ExecutiveWindow(IReadOnlyList<int> periods, int? lastPostedPeriod, int fyStartMonth)
        {
            var curIdx = periods.Count - 1;
            if (lastPostedPeriod.HasValue)
            {
                var clampedIdx = -1;
                for (var i = 0; i < periods.Count; i++)
                    if (periods[i] <= lastPostedPeriod.Value) clampedIdx = i;
                // Row 10574 (22 Dec 2026): a range that begins after the last complete month has no Current. It took the range's
                // last month, so January to March 2027 read Current 0, Prior 0 and YTD 0 beside the dashes of months not begun.
                if (clampedIdx < 0)
                    return (-1, -1, null, null);
                curIdx = clampedIdx;
            }

            var priorIdx = curIdx >= 1 ? curIdx - 1 : -1;

            var curFy = FiscalYear(periods[curIdx], fyStartMonth);
            var fyStartPeriod = (fyStartMonth <= periods[curIdx] % 100 ? periods[curIdx] / 100 : (periods[curIdx] / 100) - 1) * 100 + fyStartMonth;
            IReadOnlyList<int>? ytd = periods.Take(curIdx + 1).Contains(fyStartPeriod)
                ? Enumerable.Range(0, curIdx + 1).Where(i => FiscalYear(periods[i], fyStartMonth) == curFy).ToList()
                : null;

            IReadOnlyList<int>? ttm = curIdx >= 11 ? Enumerable.Range(curIdx - 11, 12).ToList() : null;
            return (curIdx, priorIdx, ytd, ttm);
        }

        private static int FiscalYear(int yyyymm, int fyStartMonth)
        {
            var year = yyyymm / 100;
            var month = yyyymm % 100;
            return month >= fyStartMonth ? year : year - 1;
        }

        private int ReadInt(string key, int @default)
        {
            var raw = key == "Financials.PnL.FiscalYearStartMonth"
                ? _financialsOptions.FiscalYearStartMonth
                : null;
            if (string.IsNullOrWhiteSpace(raw))
                return @default;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                return v;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.CurrentCulture, out v))
                return v;
            return @default;
        }

        private static List<int> BuildMonthPeriods(DateTime fromDate, DateTime toDate)
        {
            var a = new DateTime(fromDate.Year, fromDate.Month, 1);
            var b = new DateTime(toDate.Year, toDate.Month, 1);
            if (b < a) (a, b) = (b, a);

            var list = new List<int>();
            var cur = a;
            while (cur <= b)
            {
                list.Add(ToPeriod(cur));
                cur = cur.AddMonths(1);
            }

            return list;
        }

        private static bool HasAnyGlSummaryInRange(OdbcConnection cn, int minPeriod, int maxPeriod, string? orgFilter, string catalog, CancellationToken cancelToken)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;

            var whereOrg = "";
            if (!string.IsNullOrWhiteSpace(orgFilter))
                whereOrg = " AND Org = ? ";

            cmd.CommandText = $@"
SELECT TOP 1 Period
FROM [{catalog}].dbo.GLSummary
WHERE Period >= ? AND Period <= ?
{whereOrg};";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = minPeriod });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = maxPeriod });
            if (!string.IsNullOrWhiteSpace(orgFilter))
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter.Trim() });

            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                cancelToken.ThrowIfCancellationRequested();
                return !r.IsDBNull(0);
            }

            return false;
        }

        private static int? LoadMaxGlPeriodSync(OdbcConnection cn, string catalog, string? orgFilter, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            var whereOrg = string.IsNullOrWhiteSpace(orgFilter) ? "" : " WHERE Org = ?";
            cmd.CommandText = $"SELECT MAX(Period) FROM [{catalog}].dbo.GLSummary{whereOrg};";
            if (!string.IsNullOrWhiteSpace(orgFilter))
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter.Trim() });
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            var v = cmd.ExecuteScalar();
            if (v == null || v == DBNull.Value) return null;
            var raw = Convert.ToInt32(v, CultureInfo.InvariantCulture);
            return raw > 0 ? raw : (int?)null;
        }

        /// <summary>The P&amp;L period column's name, "MMM-yy (yyyymm)" (a screen heads it with the month alone): one rule for the GL and the Billed P&amp;L (C2, row 10464).</summary>
        internal static string PeriodColumnHeader(int period)
        {
            // Prefer deterministic labels. CFGPostControl dates appear inconsistent in this environment.
            var y = period / 100;
            var m = period % 100;
            if (m < 1 || m > 12) return period.ToString(CultureInfo.InvariantCulture);
            var d = new DateTime(y, m, 1);
            return $"{d.ToString("MMM-yy", CultureInfo.InvariantCulture)} ({period})";
        }

        private static string PeriodChartLabel(int period)
        {
            var y = period / 100;
            var m = period % 100;
            if (m < 1 || m > 12) return period.ToString(CultureInfo.InvariantCulture);
            var d = new DateTime(y, m, 1);
            // Two-line label reads cleanly under narrow bars.
            return $"{d.ToString("MMM", CultureInfo.InvariantCulture)}\n{d.ToString("yy", CultureInfo.InvariantCulture)}";
        }

        private sealed class SectionDef
        {
            public short Code { get; init; }
            public string Description { get; init; } = "";
            public short SortOrder { get; init; }
            public short GroupType { get; init; }
        }

        private sealed class LineDef
        {
            public short Code { get; init; }
            public string Description { get; init; } = "";
            public short SortOrder { get; init; }
            public short? ParentSectionId { get; init; }
        }

        private static List<SectionDef> LoadSections(OdbcConnection cn, short tableNo, string catalog, CancellationToken cancelToken)
        {
            // Sections come from GLParentHeading/GLParentGroup.
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT h.GLGroup, pg.Description, h.SortOrder, pg.GroupType
FROM [{catalog}].dbo.GLParentHeading h
JOIN [{catalog}].dbo.GLParentGroup pg
  ON pg.Code = h.GLGroup
WHERE h.TableNo = ?
ORDER BY h.SortOrder;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });

            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var list = new List<SectionDef>();
            while (r.Read())
            {
                cancelToken.ThrowIfCancellationRequested();
                list.Add(new SectionDef
                {
                    Code = r.IsDBNull(0) ? (short)0 : r.GetInt16(0),
                    Description = r.IsDBNull(1) ? "" : r.GetString(1),
                    SortOrder = r.IsDBNull(2) ? (short)0 : r.GetInt16(2),
                    GroupType = r.IsDBNull(3) ? (short)0 : r.GetInt16(3),
                });
            }

            return list;
        }

        private static List<LineDef> LoadLineGroups(OdbcConnection cn, short tableNo, string catalog, CancellationToken cancelToken)
        {
            // Line items come from GLParentDetail (child group IDs) and GLGroup/GLGroupHeading.
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT d.DetailGroupID AS ChildGroupId,
       g.Description,
       COALESCE(gh.SortOrder, 0) AS SortOrder,
       d.GLGroup AS ParentSectionId
FROM [{catalog}].dbo.GLParentDetail d
JOIN [{catalog}].dbo.GLGroup g
  ON g.Code = d.DetailGroupID
LEFT JOIN [{catalog}].dbo.GLGroupHeading gh
  ON gh.TableNo = d.TableNo AND gh.GLGroup = d.DetailGroupID
WHERE d.TableNo = ?
ORDER BY ParentSectionId, SortOrder, g.Description;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });

            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            var list = new List<LineDef>();
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    cancelToken.ThrowIfCancellationRequested();
                    list.Add(new LineDef
                    {
                        Code = r.IsDBNull(0) ? (short)0 : r.GetInt16(0),
                        Description = r.IsDBNull(1) ? "" : r.GetString(1),
                        SortOrder = r.IsDBNull(2) ? (short)0 : Convert.ToInt16(r.GetValue(2), CultureInfo.InvariantCulture),
                        ParentSectionId = r.IsDBNull(3) ? null : (short?)r.GetInt16(3),
                    });
                }
            }

            // If no parent detail exists for this table, fall back to all groups in GLGroupHeading for the table.
            if (list.Count == 0)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = $@"
SELECT gh.GLGroup, g.Description, gh.SortOrder
FROM [{catalog}].dbo.GLGroupHeading gh
JOIN [{catalog}].dbo.GLGroup g
  ON g.Code = gh.GLGroup
WHERE gh.TableNo = ?
ORDER BY gh.SortOrder, g.Description;";
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });

                using (var r2 = cmd.ExecuteReader())
                {
                    while (r2.Read())
                    {
                        cancelToken.ThrowIfCancellationRequested();
                        list.Add(new LineDef
                        {
                            Code = r2.IsDBNull(0) ? (short)0 : r2.GetInt16(0),
                            Description = r2.IsDBNull(1) ? "" : r2.GetString(1),
                            SortOrder = r2.IsDBNull(2) ? (short)0 : r2.GetInt16(2),
                            ParentSectionId = null
                        });
                    }
                }
            }

            return list;
        }

        private static Dictionary<(short GlGroup, int Period), decimal> LoadAmountsByGroupAndPeriod(
            string catalog,
            OdbcConnection cn,
            short tableNo,
            int minPeriod,
            int maxPeriod,
            string? orgFilter,
            bool flipSign,
            bool convertUsaToCad,
            FxRates fx,
            CancellationToken cancelToken,
            // Third review D81 and 1-36: each (line group, account, org) the read returned, for the notes of the result.
            List<(short Group, string Account, string Org)>? seen = null)
        {
            // Join GLGroupDetail ranges to GLSummary and roll up per group + period.
            // Org is included in the GROUP BY so we can FX-convert USA rows to CAD before
            // collapsing to (GLGroup, Period). Without this, a USD amount and a CAD amount
            // get summed as if they were the same currency.
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;

            var whereOrg = "";
            if (!string.IsNullOrWhiteSpace(orgFilter))
                whereOrg = " AND s.Org = ? ";

            // Normalize accounts for BETWEEN comparisons (lexical safety).
            cmd.CommandText = $@"
SELECT gd.GLGroup,
       s.Period,
       s.Org,
       SUM(s.Amount) AS Amount,
       s.Account
FROM [{catalog}].dbo.GLSummary s
-- D81 (Codex 20 Dec): one row per (account, group) however many of the group's ranges overlap, the same EXISTS
-- membership the line drill uses. A plain JOIN on the ranges counted an account once per overlapping range.
JOIN (SELECT DISTINCT TableNo, GLGroup FROM [{catalog}].dbo.GLGroupDetail WHERE TableNo = ?) gd
  ON EXISTS (SELECT 1 FROM [{catalog}].dbo.GLGroupDetail rg
             WHERE rg.TableNo = gd.TableNo AND rg.GLGroup = gd.GLGroup
               AND RIGHT(REPLICATE('0', 13) + s.Account, 13) >= RIGHT(REPLICATE('0', 13) + rg.StartAccount, 13)
               AND RIGHT(REPLICATE('0', 13) + s.Account, 13) <= RIGHT(REPLICATE('0', 13) + rg.EndAccount, 13))
WHERE s.Period >= ? AND s.Period <= ?
{whereOrg}{(convertUsaToCad ? $" AND {IsNotOwnDividend("s.Account")}" : "")}
GROUP BY gd.GLGroup, s.Period, s.Org, s.Account;";
            // By account as well (third review D81): the rows add up to the same (line group, month) figures as before, and say
            // which accounts each line holds, so an account on two shown lines can be named.

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = minPeriod });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = maxPeriod });
            if (!string.IsNullOrWhiteSpace(orgFilter))
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter.Trim() });

            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var dict = new Dictionary<(short, int), decimal>();
            while (r.Read())
            {
                cancelToken.ThrowIfCancellationRequested();

                if (r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(3))
                    continue;

                var group = r.GetInt16(0);
                var period = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture);
                var org = r.IsDBNull(2) ? "" : (Convert.ToString(r.GetValue(2), CultureInfo.InvariantCulture) ?? "").Trim();
                var amt = Convert.ToDecimal(r.GetValue(3), CultureInfo.InvariantCulture);
                if (amt != 0m)
                    seen?.Add((group, r.IsDBNull(4) ? "" : (Convert.ToString(r.GetValue(4), CultureInfo.InvariantCulture) ?? "").Trim(), org));

                if (convertUsaToCad && string.Equals(org, "USA", StringComparison.OrdinalIgnoreCase))
                    amt *= fx.ForYear(period / 100).Rate;

                if (flipSign)
                    amt = -amt;

                dict[(group, period)] = (dict.TryGetValue((group, period), out var prev) ? prev : 0m) + amt;
            }

            return dict;
        }

        /// <summary>
        /// P3 of the Deltek proof (row 10464, 21 Dec 2026): an income or expense account (4000 to 9999) with money in the
        /// general ledger that no line of the statement table holds; one line per account number, amounts signed as the grid's.
        /// Account 7955 (California income tax, 62,609 USD in 12 months) was left out of the GL P&amp;L, the Net Income tile and
        /// get_gl_pnl. When the account is added to the table in Deltek its line here goes away, so it is never counted twice.
        /// </summary>
        public sealed record OffStatementLine(string Account, string Name, IReadOnlyDictionary<int, decimal> ByPeriod, bool LeftOut = false, bool InTotals = false)
        {
            private string Number => Account.Length > 4 ? Account[..4] : Account;
            /// <summary>Third review 1-46a (an assumption, FinancialCaveats.UnmappedExpenseOfThe8000s): 8200 and 8300 are expenses, as on the
            /// Billed P&amp;L and by its list.</summary>
            public bool IsExpenseOfThe8000s => BilledFinancialsService.ExpenseAccountsInThe8000s.Contains(Number);
            /// <summary>4xxx and 8xxx are income, less 8200 and 8300; 5xxx, 6xxx, 7xxx and 9xxx expense.</summary>
            public bool IsIncome => Account[0] is '4' or '8' && !IsExpenseOfThe8000s;
            public string Section => InTotals ? OwnDividendInTotalsSection : LeftOut ? LeftOutSection : IsIncome ? "Revenue on no statement line" : "Expenses on no statement line";
            public string LineItem => $"{(Name.Length > 0 ? Name : "Account")} ({Account})";
            /// <summary>The line's code for its drill: the account number, negative, so it never meets a Deltek line group.</summary>
            public short Code => (short)-int.Parse(Number, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Finding 1 of the first adversarial round (row 10464): 4500 is the dividend KOR's Canadian books receive from KOR's own
        /// US company. With all orgs together that company's profit is already counted once, so the dividend counted it twice
        /// (12 months to Nov 2026: net 801,547 instead of 414,955). Over all orgs it is a line of its own, outside the totals;
        /// in the CAD view it is income and stays on its statement line.
        /// </summary>
        public const string OwnDividendAccount = "4500";

        /// <summary>The section of the lines shown but not counted.</summary>
        public const string LeftOutSection = "Left out of All orgs (already counted as the US company's own profit)";

        // Q6 (round 3, row 10464): "Net Income" says on each screen what is in it. One name for the dividend, everywhere.
        public const string OwnDividendName = "Dividend from KOR's own US company";

        /// <summary>The section of the dividend's named line under one org: its money is already in that org's totals.</summary>
        public const string OwnDividendInTotalsSection = "Named again, already in the totals above (account 4500)";
        /// <summary>The name the total row of that section is shown under, on the screen and in the workbook (ShownLineItem).</summary>
        public const string OwnDividendTotalShown = "Total of account 4500, named again";

        public const string NetWithOwnDividend = "Net Income with the dividend from KOR's own US company (account 4500)";
        public const string NetWithoutOwnDividend = "Net Income without the dividend from KOR's own US company (account 4500)";

        /// <summary>Beside a Net Income that leaves the dividend out: the amount and why. Empty when there is none.</summary>
        public static string OwnDividendLeftOutText(decimal amount, string why)
            => Math.Abs(amount) < 0.5m ? ""
                : string.Format(CultureInfo.CurrentCulture, "Left out: the dividend of {0:C0} from KOR's own US company (account 4500), {1}.", amount, why);

        /// <summary>Beside a Net Income that holds the dividend (GL P&amp;L, one org): the amount and the net without it.</summary>
        public static string OwnDividendIncludedText(decimal amount, decimal netWithout)
            => Math.Abs(amount) < 0.5m ? ""
                : string.Format(CultureInfo.CurrentCulture, "Includes the dividend of {0:C0} from KOR's own US company (account 4500). Without it: {1:C0}.", amount, netWithout);

        public const string OwnDividendAlreadyCounted = "whose profit is already counted";
        public const string OwnDividendNotBilling = "which is not billing; the GL P&L shows it as its own line";

        /// <summary>The second net row: over all orgs (dividend left out) the net WITH it; under one org (dividend in the
        /// totals) the net WITHOUT it. No row when the range has no dividend.</summary>
        public static void AddOwnDividendNet(
            DataTable dt, string[] periodColumnNames, Dictionary<int, string> colByPeriod, IReadOnlyList<OffStatementLine> offStatement)
        {
            var dividend = offStatement.FirstOrDefault(l => l.Code == OwnDividendCode);
            var net = dt.Rows.Cast<DataRow>().FirstOrDefault(r =>
                string.Equals(Convert.ToString(r["RowKind"]), "GrandTotal", StringComparison.Ordinal)
                && string.Equals(Convert.ToString(r["LineItem"]), "Net Income", StringComparison.Ordinal));
            if (dividend == null || net == null) return;
            // Left out of the totals: add it. In the totals (InTotals, or an account on no statement line): take it off.
            var sign = dividend.LeftOut ? 1m : -1m;
            var row = dt.NewRow();
            row["Section"] = net["Section"];
            row["LineItem"] = dividend.LeftOut ? NetWithOwnDividend : NetWithoutOwnDividend;
            row["RowKind"] = "GrandTotal";
            row["LineGroupCode"] = DBNull.Value;
            row["SectionSort"] = net["SectionSort"];
            row["LineSort"] = int.MaxValue - 97;
            foreach (var col in periodColumnNames)
                row[col] = net[col] is decimal d ? d : 0m;
            foreach (var p in dividend.ByPeriod)
                if (colByPeriod.TryGetValue(p.Key, out var c))
                    row[c] = (row[c] is decimal d ? d : 0m) + (sign * p.Value);
            dt.Rows.Add(row);
        }

        /// <summary>The dividend of a built statement over its months, and the net income beside the grid's own: (amount,
        /// the other net, true when the grid's Net Income leaves the dividend out). Null when the range has no dividend.</summary>
        public static (decimal Dividend, decimal OtherNet, bool LeftOut)? OwnDividendOf(DataTable table, IReadOnlyList<string> periodColumnNames)
        {
            decimal Sum(DataRow r) => periodColumnNames.Sum(c => table.Columns.Contains(c) && r[c] is decimal d ? d : 0m);
            var rows = table.Rows.Cast<DataRow>().ToList();
            var other = rows.FirstOrDefault(r => Convert.ToString(r["RowKind"]) == "GrandTotal"
                && Convert.ToString(r["LineItem"]) is NetWithOwnDividend or NetWithoutOwnDividend);
            var net = rows.FirstOrDefault(r => Convert.ToString(r["RowKind"]) == "GrandTotal" && Convert.ToString(r["LineItem"]) == "Net Income");
            if (other == null || net == null) return null;
            var leftOut = Convert.ToString(other["LineItem"]) == NetWithOwnDividend;
            var dividend = leftOut ? Sum(other) - Sum(net) : Sum(net) - Sum(other);
            return (dividend, Sum(other), leftOut);
        }

        private static string IsNotOwnDividend(string account) => $"LEFT(LTRIM({account}), 4) <> '{OwnDividendAccount}'";

        /// <summary>The dividend account over all orgs, as its own line: none when it has no money in the range.</summary>
        private static List<OffStatementLine> LoadOwnDividend(
            OdbcConnection cn, string catalog, int minPeriod, int maxPeriod, string? orgFilter, bool flipSign, FxRates fx, CancellationToken cancelToken)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT s.Account, COALESCE(ca.Name, '') AS Name, s.Period, s.Org, SUM(s.Amount) AS Amount
FROM [{catalog}].dbo.GLSummary s
LEFT JOIN [{catalog}].dbo.CA ca ON ca.Account = s.Account
WHERE s.Period >= ? AND s.Period <= ?
  AND LEFT(LTRIM(s.Account), 4) = '{OwnDividendAccount}'{(string.IsNullOrWhiteSpace(orgFilter) ? "" : " AND s.Org = ?")}
GROUP BY s.Account, COALESCE(ca.Name, ''), s.Period, s.Org;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = minPeriod });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = maxPeriod });
            if (!string.IsNullOrWhiteSpace(orgFilter))
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter.Trim() });
            return OwnDividendLines(ReadAccountRows(cmd, cancelToken), flipSign, allOrgs: string.IsNullOrWhiteSpace(orgFilter), fx);
        }

        /// <summary>The dividend rows as its named line: over all orgs left out of the totals (USA in CAD); under one org a
        /// line that repeats what that org's statement line already counts, so it is of a type no total counts either.</summary>
        public static List<OffStatementLine> OwnDividendLines(
            IEnumerable<(string Account, string Name, int Period, string Org, decimal Amount)> rows, bool flipSign, bool allOrgs, FxRates fx)
        {
            return GroupOffStatement(rows, flipSign, convertUsaToCad: allOrgs, fx)
                .Select(l => l with { Name = OwnDividendName, LeftOut = allOrgs, InTotals = !allOrgs }).ToList();
        }

        /// <summary>True when no line the statement SHOWS holds the account. Binds one parameter: the table number.</summary>
        private static string OnNoShownLineSql(string catalog, string account) => $@"NOT EXISTS
(
    SELECT 1
    FROM [{catalog}].dbo.GLGroupDetail od
    JOIN [{catalog}].dbo.GLParentDetail op ON op.TableNo = od.TableNo AND op.DetailGroupID = od.GLGroup
    JOIN [{catalog}].dbo.GLParentHeading oh ON oh.TableNo = op.TableNo AND oh.GLGroup = op.GLGroup
    WHERE od.TableNo = ?
      AND RIGHT(REPLICATE('0', 13) + {account}, 13) >= RIGHT(REPLICATE('0', 13) + od.StartAccount, 13)
      AND RIGHT(REPLICATE('0', 13) + {account}, 13) <= RIGHT(REPLICATE('0', 13) + od.EndAccount, 13)
)";

        private static List<OffStatementLine> LoadOffStatement(
            OdbcConnection cn, string catalog, short tableNo, int minPeriod, int maxPeriod, string? orgFilter,
            bool flipSign, bool convertUsaToCad, FxRates fx, CancellationToken cancelToken)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT s.Account, COALESCE(ca.Name, '') AS Name, s.Period, s.Org, SUM(s.Amount) AS Amount
FROM [{catalog}].dbo.GLSummary s
LEFT JOIN [{catalog}].dbo.CA ca ON ca.Account = s.Account
WHERE s.Period >= ? AND s.Period <= ?
  AND LTRIM(s.Account) LIKE '[4-9][0-9][0-9][0-9]%'
  {(string.IsNullOrWhiteSpace(orgFilter) ? "" : "AND s.Org = ?")}
  {(convertUsaToCad ? $"AND {IsNotOwnDividend("s.Account")}" : "")}
  AND {OnNoShownLineSql(catalog, "s.Account")}
GROUP BY s.Account, COALESCE(ca.Name, ''), s.Period, s.Org;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = minPeriod });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = maxPeriod });
            if (!string.IsNullOrWhiteSpace(orgFilter))
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter.Trim() });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });
            return GroupOffStatement(ReadAccountRows(cmd, cancelToken), flipSign, convertUsaToCad, fx);
        }

        /// <summary>The rows of a (Account, Name, Period, Org, Amount) query over GLSummary.</summary>
        private static List<(string Account, string Name, int Period, string Org, decimal Amount)> ReadAccountRows(OdbcCommand cmd, CancellationToken cancelToken)
        {
            using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var rows = new List<(string Account, string Name, int Period, string Org, decimal Amount)>();
            while (r.Read())
            {
                cancelToken.ThrowIfCancellationRequested();
                if (r.IsDBNull(0) || r.IsDBNull(2) || r.IsDBNull(4)) continue;
                rows.Add((
                    (Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture) ?? "").Trim(),
                    (Convert.ToString(r.GetValue(1), CultureInfo.InvariantCulture) ?? "").Trim(),
                    Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture),
                    r.IsDBNull(3) ? "" : (Convert.ToString(r.GetValue(3), CultureInfo.InvariantCulture) ?? "").Trim(),
                    Convert.ToDecimal(r.GetValue(4), CultureInfo.InvariantCulture)));
            }
            return rows;
        }

        /// <summary>The rows above as lines: one per four-digit account number, USA in CAD when asked, all-zero lines left out.</summary>
        public static List<OffStatementLine> GroupOffStatement(
            IEnumerable<(string Account, string Name, int Period, string Org, decimal Amount)> rows, bool flipSign, bool convertUsaToCad, FxRates fx)
            => rows.GroupBy(r => r.Account.Length > 4 ? r.Account[..4] : r.Account)
                .Select(g => new OffStatementLine(
                    string.Join(", ", g.Select(r => r.Account).Distinct().OrderBy(a => a, StringComparer.Ordinal)),
                    g.Select(r => r.Name).FirstOrDefault(n => n.Length > 0) ?? "",
                    g.GroupBy(r => r.Period).ToDictionary(p => p.Key, p => p.Sum(r =>
                        r.Amount * (convertUsaToCad && OrgFx.IsUsaOrg(r.Org) ? fx.ForYear(r.Period / 100).Rate : 1m) * (flipSign ? -1m : 1m)))))
                .Where(l => l.ByPeriod.Values.Any(v => v != 0m))
                .OrderBy(l => l.Account, StringComparer.Ordinal)
                .ToList();

        /// <summary>Third review 1-46a: the mark of an 8200 or 8300 account that is on no statement line and so is counted by the Billed
        /// P&amp;L's rule; empty when there is none.</summary>
        public static string UnmappedExpenseNote(IReadOnlyList<OffStatementLine> offStatement)
            => offStatement.Any(l => l is { LeftOut: false, InTotals: false, IsExpenseOfThe8000s: true }) ? FinancialCaveats.UnmappedExpenseOfThe8000s : "";

        /// <summary>Adds them to the grid as detail lines of their own section, after the statement's, with a type the totals
        /// count, or for a line left out (<see cref="OwnDividendAccount"/>) type 0, which no total counts.</summary>
        public static void AddOffStatementLines(
            DataTable dt, IReadOnlyList<OffStatementLine> offStatement, Dictionary<int, string> colByPeriod,
            HashSet<short> incomeGroupTypes, HashSet<short> expenseGroupTypes)
        {
            var after = dt.Rows.Cast<DataRow>().Select(r => r["SectionSort"] is int i ? i : 0).DefaultIfEmpty(0).Max();
            foreach (var line in offStatement)
                AddLine(dt, line.Section, after + (line.InTotals ? 4 : line.LeftOut ? 3 : line.IsIncome ? 1 : 2),
                    line.LeftOut || line.InTotals ? (short)0 : (line.IsIncome ? incomeGroupTypes : expenseGroupTypes).Min(),
                    line.LineItem, -line.Code, line.Code, colByPeriod,
                    line.ByPeriod.ToDictionary(p => (line.Code, p.Key), p => p.Value));
        }

        private static decimal ReadDecimalOption(string? raw, decimal fallback)
        {
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                return value;
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value))
                return value;
            return fallback;
        }

        private static HashSet<short> ParseGroupTypeSet(string raw, HashSet<short> fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new HashSet<short>(fallback);
            var set = new HashSet<short>();
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (short.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                    set.Add(v);
            }
            return set.Count == 0 ? new HashSet<short>(fallback) : set;
        }

        private OdbcConnection CreateConnection()
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var user = _odbcOptions.User ?? string.Empty;
            var pwd = _odbcOptions.Password ?? string.Empty;
            var factory = new VpOdbcDsnFactory(dsn, user, pwd, () => new Dictionary<string, string>());
            return factory.Create();
        }

        /// <summary>The code of the dividend's own line (All orgs: left out; one org: named, already in its statement line).</summary>
        public static readonly short OwnDividendCode = (short)-int.Parse(OwnDividendAccount, CultureInfo.InvariantCulture);

        public static bool IsOwnDividendLine(short glGroup) => glGroup == OwnDividendCode;

        /// <summary>Which ledger rows a line's drill holds. The dividend line: its account alone (one parameter). Another
        /// negative code: that account, on no shown statement line (two). A statement line: its account ranges (two), less
        /// the dividend over all orgs, where it is left out of the totals; under one org it stays in its line.</summary>
        public static string DrillMembershipSql(string catalog, short glGroup, bool allOrgs)
            => IsOwnDividendLine(glGroup)
                ? "LEFT(LTRIM(l.Account), 4) = ?"
                : glGroup < 0
                ? $"LEFT(LTRIM(l.Account), 4) = ? AND {OnNoShownLineSql(catalog, "l.Account")}"
                : (allOrgs ? IsNotOwnDividend("l.Account") + " AND " : "") + $@"EXISTS
(
    SELECT 1
    FROM [{catalog}].dbo.GLGroupDetail gd
    WHERE gd.TableNo = ?
      AND gd.GLGroup = ?
      AND RIGHT(REPLICATE('0', 13) + l.Account, 13) >= RIGHT(REPLICATE('0', 13) + gd.StartAccount, 13)
      AND RIGHT(REPLICATE('0', 13) + l.Account, 13) <= RIGHT(REPLICATE('0', 13) + gd.EndAccount, 13)
)";

        /// <summary>
        /// Third review 1-18b: the vendor's name for a drill, one row per vendor. The drills joined Clendor on Vendor before they
        /// added, so two Clendor rows of one vendor doubled every entry of that vendor. One name per key (the last by name), for the
        /// Billed and the GL drill alike. A blank vendor has no name here.
        /// </summary>
        public static string OneNamePerVendorSql(string catalog)
            => $"(SELECT Vendor, MAX(Name) AS Name FROM [{catalog}].dbo.Clendor WHERE Vendor IS NOT NULL AND LTRIM(RTRIM(Vendor)) <> '' GROUP BY Vendor)";

        public async Task<IReadOnlyList<LedgerTransactionDrilldownRow>> LoadLineItemTransactionsAsync(
            short tableNo,
            short glGroup,
            int period,
            string? orgFilter,
            bool flipSign,
            CancellationToken cancelToken,
            // Third review D75: the rates of the result the drill opens from. The drill read the rates again, so a rate that
            // changed (the 15:00 daily job) or a read that failed between the grid and the drill made it miss its parent.
            // Null (a caller with no result: the proofs) reads them now.
            FxRates? parentFx = null,
            // Third review 1-16a: with everyLine, the ledger rows of EVERY statement line of the table from period to toPeriod,
            // one row per (line group, month, org, posting run), for the comparison of the whole grid; glGroup is not read.
            int? toPeriod = null,
            bool everyLine = false)
        {
            return await Task.Run(() =>
            {
                cancelToken.ThrowIfCancellationRequested();
                var catalog = _catalog;
                using var cn = CreateConnection();
                cn.Open();

                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;

                if (everyLine)
                {
                    var allOrgs = string.IsNullOrWhiteSpace(orgFilter);
                    var rates = parentFx ?? FxRates.Load(_financialsOptions);
                    cmd.CommandTimeout = TieCheckSeconds;
                    // The ledger lines are added up by account first, so the line groups' account ranges are tested once per
                    // account and month, not once per ledger line.
                    cmd.CommandText = $@"
SELECT g.GLGroup, l.Period, l.Org, l.PostSeq, SUM(l.Amount) AS Amount, SUM(l.EntryCount) AS EntryCount
FROM
(
    SELECT x.Account, x.Period, x.Org, x.PostSeq, SUM(x.Amount) AS Amount, COUNT(*) AS EntryCount
    FROM
    (
{LedgerSql.AllPostingLines(catalog, "l.Account, l.Period, l.Org, l.Amount, l.PostSeq", "l.Period >= ? AND l.Period <= ?" + (allOrgs ? "" : " AND l.Org = ? "))}
    ) x
    GROUP BY x.Account, x.Period, x.Org, x.PostSeq
) l
JOIN (SELECT DISTINCT TableNo, GLGroup FROM [{catalog}].dbo.GLGroupDetail WHERE TableNo = ?) g
  ON EXISTS (SELECT 1 FROM [{catalog}].dbo.GLGroupDetail rg
             WHERE rg.TableNo = g.TableNo AND rg.GLGroup = g.GLGroup
               AND RIGHT(REPLICATE('0', 13) + l.Account, 13) >= RIGHT(REPLICATE('0', 13) + rg.StartAccount, 13)
               AND RIGHT(REPLICATE('0', 13) + l.Account, 13) <= RIGHT(REPLICATE('0', 13) + rg.EndAccount, 13))
{(allOrgs ? "WHERE " + IsNotOwnDividend("l.Account") : "")}
GROUP BY g.GLGroup, l.Period, l.Org, l.PostSeq;";
                    for (var i = 0; i < LedgerSql.SubLedgers.Count; i++)
                    {
                        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = period });
                        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = toPeriod ?? period });
                        if (!allOrgs)
                            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter!.Trim() });
                    }
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });

                    var all = new List<LedgerTransactionDrilldownRow>(4096);
                    using var regAll = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
                    using var ra = cmd.ExecuteReader();
                    while (ra.Read())
                    {
                        cancelToken.ThrowIfCancellationRequested();
                        if (ra.IsDBNull(0) || ra.IsDBNull(1) || ra.IsDBNull(4)) continue;
                        var rowPeriod = Convert.ToInt32(ra.GetValue(1), CultureInfo.InvariantCulture);
                        var org = ra.IsDBNull(2) ? "" : (Convert.ToString(ra.GetValue(2), CultureInfo.InvariantCulture) ?? "").Trim();
                        var amount = Convert.ToDecimal(ra.GetValue(4), CultureInfo.InvariantCulture);
                        if (allOrgs && string.Equals(org, "USA", StringComparison.OrdinalIgnoreCase))
                            amount *= rates.ForYear(rowPeriod / 100).Rate;
                        if (flipSign)
                            amount = -amount;
                        all.Add(new LedgerTransactionDrilldownRow("", rowPeriod, null, "", "", "", "", "", amount,
                            ra.IsDBNull(5) ? 0 : Convert.ToInt32(ra.GetValue(5), CultureInfo.InvariantCulture))
                        {
                            PostSeq = ra.IsDBNull(3) ? 0 : Convert.ToInt32(ra.GetValue(3), CultureInfo.InvariantCulture),
                            LineGroupCode = Convert.ToInt16(ra.GetValue(0), CultureInfo.InvariantCulture),
                        });
                    }
                    return (IReadOnlyList<LedgerTransactionDrilldownRow>)all;
                }

                // The line is GLSummary, so the drill reads the ledger lines Deltek posts to it (LedgerSql). The lines it does
                // not post, all the Org-NULL payroll rows among them, doubled Salaries & Benefits for 202611 (line 154,749.95,
                // drill 309,499.90; N1, row 10464, 21 Dec 2026).
                var whereOrg = string.IsNullOrWhiteSpace(orgFilter) ? "" : " AND l.Org = ? ";
                var convertUsaToCad = string.IsNullOrWhiteSpace(orgFilter);
                var fx = parentFx ?? FxRates.Load(_financialsOptions);
                // An off-statement line (LoadOffStatement) has the negative of its account number as its code; so has the
                // dividend line of All orgs, whose account IS on a statement line (that line's own drill leaves it out there).
                // Q6 (round 3): under one org the dividend line is named too (its account stays in its statement line there).
                var isOwnDividend = IsOwnDividendLine(glGroup);
                var membership = DrillMembershipSql(catalog, glGroup, convertUsaToCad);
                cmd.CommandText = $@"
SELECT
    l.Source,
    l.Period,
    MAX(l.TransDate) AS TransDate,
    COALESCE(NULLIF(l.Invoice, ''), NULLIF(l.Voucher, ''), NULLIF(l.RefNo, ''), '(none)') AS DocumentNo,
    COALESCE(
        NULLIF(cc.Name, ''),
        NULLIF(cv.Name, ''),
        NULLIF(LTRIM(RTRIM(COALESCE(em.FirstName, '') + ' ' + COALESCE(em.LastName, ''))), ''),
        NULLIF(l.Vendor, ''),
        NULLIF(l.Employee, ''),
        '(unmapped)') AS Counterparty,
    l.Account,
    l.Org,
    l.TransType,
    MAX(COALESCE(NULLIF(l.Desc1, ''), NULLIF(l.Desc2, ''), '')) AS Description,
    SUM(l.Amount) AS Amount,
    COUNT(*) AS EntryCount,
    l.PostSeq
FROM
(
{LedgerSql.AllPostingLines(catalog, "'{Source}' AS Source, l.Period, l.WBS1, l.Account, l.Org, l.TransType, l.RefNo, l.TransDate, l.Desc1, l.Desc2, l.Amount, l.Invoice, l.Voucher, l.Employee, l.Vendor, l.PostSeq", "l.Period = ?" + whereOrg)}
) l
LEFT JOIN
(
    SELECT ar.Invoice, ar.WBS1, ar.ClientID,
           -- Tie-breaker on ClientID DESC: when both dates are null on
           -- multiple AR rows sharing the same (Invoice, WBS1), the picked
           -- ClientID otherwise depends on storage order.
           ROW_NUMBER() OVER (PARTITION BY ar.Invoice, ar.WBS1
                              ORDER BY COALESCE(ar.InvoiceDate, ar.DueDate) DESC,
                                       ar.ClientID DESC) AS rn
    FROM [{catalog}].dbo.AR ar
    WHERE ar.ClientID IS NOT NULL
      AND LTRIM(RTRIM(ar.ClientID)) <> ''
) arx
  ON arx.Invoice = l.Invoice
 AND arx.WBS1 = l.WBS1
 AND arx.rn = 1
LEFT JOIN [{catalog}].dbo.Clendor cc
  ON cc.ClientID = arx.ClientID
LEFT JOIN {OneNamePerVendorSql(catalog)} cv
  ON cv.Vendor = l.Vendor
LEFT JOIN [{catalog}].dbo.EMMain em
  ON em.Employee = l.Employee
WHERE {membership}
GROUP BY
    l.Source,
    l.Period,
    COALESCE(NULLIF(l.Invoice, ''), NULLIF(l.Voucher, ''), NULLIF(l.RefNo, ''), '(none)'),
    COALESCE(
        NULLIF(cc.Name, ''),
        NULLIF(cv.Name, ''),
        NULLIF(LTRIM(RTRIM(COALESCE(em.FirstName, '') + ' ' + COALESCE(em.LastName, ''))), ''),
        NULLIF(l.Vendor, ''),
        NULLIF(l.Employee, ''),
        '(unmapped)'),
    l.Account,
    l.Org,
    l.TransType,
    l.PostSeq
ORDER BY ABS(SUM(l.Amount)) DESC, MAX(l.TransDate) DESC;";

                for (var i = 0; i < LedgerSql.SubLedgers.Count; i++)
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = period });
                    if (!string.IsNullOrWhiteSpace(orgFilter))
                        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.NVarChar, Value = orgFilter!.Trim() });
                }
                if (glGroup < 0)
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = (-glGroup).ToString("0000", CultureInfo.InvariantCulture) });
                    if (!isOwnDividend)
                        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });
                }
                else
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = tableNo });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.SmallInt, Value = glGroup });
                }

                var rows = new List<LedgerTransactionDrilldownRow>(256);
                using var reg = cancelToken.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    cancelToken.ThrowIfCancellationRequested();

                    var rowOrg = r.IsDBNull(6) ? "" : (Convert.ToString(r.GetValue(6), CultureInfo.InvariantCulture) ?? "").Trim();
                    var amount = r.IsDBNull(9) ? 0m : Convert.ToDecimal(r.GetValue(9), CultureInfo.InvariantCulture);
                    if (convertUsaToCad && string.Equals(rowOrg, "USA", StringComparison.OrdinalIgnoreCase))
                        amount *= fx.ForYear(period / 100).Rate;
                    if (flipSign)
                        amount = -amount;

                    rows.Add(new LedgerTransactionDrilldownRow(
                        Source: r.IsDBNull(0) ? "" : Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture) ?? "",
                        Period: r.IsDBNull(1) ? period : Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture),
                        TransDate: r.IsDBNull(2) ? null : Convert.ToDateTime(r.GetValue(2), CultureInfo.InvariantCulture),
                        DocumentNo: r.IsDBNull(3) ? "" : Convert.ToString(r.GetValue(3), CultureInfo.InvariantCulture) ?? "",
                        Counterparty: r.IsDBNull(4) ? "" : Convert.ToString(r.GetValue(4), CultureInfo.InvariantCulture) ?? "",
                        Account: r.IsDBNull(5) ? "" : Convert.ToString(r.GetValue(5), CultureInfo.InvariantCulture) ?? "",
                        TransType: r.IsDBNull(7) ? "" : Convert.ToString(r.GetValue(7), CultureInfo.InvariantCulture) ?? "",
                        Description: r.IsDBNull(8) ? "" : Convert.ToString(r.GetValue(8), CultureInfo.InvariantCulture) ?? "",
                        Amount: amount,
                        EntryCount: r.IsDBNull(10) ? 0 : Convert.ToInt32(r.GetValue(10), CultureInfo.InvariantCulture))
                    { PostSeq = r.IsDBNull(11) ? 0 : Convert.ToInt32(r.GetValue(11), CultureInfo.InvariantCulture) });
                }

                return (IReadOnlyList<LedgerTransactionDrilldownRow>)rows;
            }, cancelToken).ConfigureAwait(false);
        }
    }

    public sealed class GlTableInfo
    {
        public short TableNo { get; init; }
        public string TableName { get; init; } = "";
        public string FilterOrg { get; init; } = "";
        public string FilterCode { get; init; } = "";

        public string Display => $"{TableNo} - {TableName}";
    }
}

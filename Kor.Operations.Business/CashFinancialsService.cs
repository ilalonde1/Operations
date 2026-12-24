#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Cash-position canonical service for KOR's GL-derived cash balances. Owns the
    /// same SQL and currency-bucketing logic that the WPF cash tile uses,
    /// so MCP-side answers match the App by construction. Predicates/exclusions/
    /// account override sets are read from FinancialsOptions so the App.config /
    /// appsettings.Production.json values stay the source of truth.
    /// </summary>
    public sealed class CashFinancialsService
    {
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public CashFinancialsService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public CashFinancialsResult Load(OdbcConnection cn, CancellationToken ct, FxRates? rates = null)
            => LoadCore(cn, ct, rates);

        public async Task<CashFinancialsResult> LoadAsync(CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var cn = CreateConnection();
                cn.Open();
                return LoadCore(cn, ct);
            }, ct).ConfigureAwait(false);
        }

        private CashFinancialsResult LoadCore(OdbcConnection cn, CancellationToken ct, FxRates? rates = null)
        {
            ct.ThrowIfCancellationRequested();
            // A cash balance is a balance at a date: it converts at the rate of the year its date is in (FxRates; row 10572).
            var fx = rates ?? FxRates.Load(_financialsOptions); // the caller's one read when it has one
            var fxRate = fx.PositionRate(FxConfiguredUse.Cash);
            var usdAccounts = ParseAccountSet(_financialsOptions.CashUsdAccounts);
            var whitelist = ParseAccountSet(_financialsOptions.CashAccountWhitelist);

            var banks = LoadBankAccounts(cn, whitelist, ct);
            // 1-9a (third review, 23 Dec): no bank account is not a balance of zero. It used to come back as a good read of
            // "n/a" and 0, which the tile showed as $0.
            if (banks.Count == 0)
                return NoBankAccounts(fxRate);

            var todayPeriod = DateTime.Today.ToString("yyyyMM", CultureInfo.InvariantCulture);
            var targetPeriod = FindLatestGlPeriodForAccounts(cn, banks, todayPeriod, ct);
            if (string.IsNullOrWhiteSpace(targetPeriod))
                targetPeriod = todayPeriod;

            var (history, perAccount) = LoadCashHistory(cn, banks, targetPeriod, usdAccounts, ct);

            // Sub-ledger overlay: GLSummary lags the ledgers, and the newest month is often only PARTLY in it (live 21 Dec
            // 2026: December held 63,070.07 of the ledgers' 80,132.57). Add per account what the Ledger* tables hold and
            // GLSummary does not, by period (LoadUnpostedCashOverlay), so the headline cash position matches the accountant's
            // real-time balance sheet. Same posting-lag pattern BacklogService
            // uses for UnpostedFeeBilled. Posted history (older period points)
            // remain untouched — only the latest snapshot picks up the overlay.
            Dictionary<(string Account, string Org), double> overlay;
            // D60 (Codex 20 Dec): a failed overlay read is reported (OverlayLoaded false), not shown as "no activity".
            var overlayLoaded = true;
            var unmatched = CashUnmatched.None;
            var noLedgerLine = (Cad: 0.0, Usd: 0.0);
            try
            {
                (overlay, unmatched, noLedgerLine) = LoadUnpostedCashOverlay(cn, banks, targetPeriod, usdAccounts, ct);
                Log.Information(
                    "CashFinancialsService overlay: banks={Banks}, targetPeriod={Period}, rows={Rows}, total={Total}",
                    banks.Count, targetPeriod, overlay.Count, overlay.Values.Sum());
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // If the sub-ledger query fails for any reason, fall back to
                // GL-only numbers rather than blanking the cash tile. Surface
                // the cause so the silent failure mode is debuggable.
                Log.Warning(ex,
                    "CashFinancialsService overlay query failed; falling back to GL-only. banks={Banks}, targetPeriod={Period}",
                    banks.Count, targetPeriod);
                overlay = new Dictionary<(string, string), double>();
                overlayLoaded = false;
            }

            // 1-8c (third review, 23 Dec): the figure is cash as of today, so what Deltek has posted under a later date is not in it. It is said.
            var postedAhead = CashPostedAhead.None;
            if (overlayLoaded)
            {
                try { postedAhead = LoadPostedAhead(cn, banks, targetPeriod, usdAccounts, ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    ct.ThrowIfCancellationRequested();   // the driver reports a cancelled command as its own error
                    Log.Warning(ex, "CashFinancialsService: the read of posted lines dated after today failed.");
                    postedAhead = CashPostedAhead.NotRead;
                }
            }

            (perAccount, var overlayBuckets) = ApplyOverlay(perAccount, overlay, usdAccounts);

            history = history.Select(h => h with { UsdToCadRate = fx.RateForPeriod(h.Period, FxConfiguredUse.Cash) }).ToList();
            if (history.Count == 0)
            {
                var combinedNoHistory = overlayBuckets.Cad + (overlayBuckets.Usa * fxRate) + overlayBuckets.Bcc;
                return new CashFinancialsResult(targetPeriod, overlayBuckets.Cad, overlayBuckets.Usa, overlayBuckets.Bcc,
                    combinedNoHistory, fxRate, perAccount, history, overlayBuckets, OverlayLoaded: overlayLoaded, UnmatchedCad: unmatched.Cad, UnmatchedUsd: unmatched.Usd)
                {
                    PostedAhead = postedAhead,
                    Unmatched = unmatched,
                    PostedNoLedgerLineCad = noLedgerLine.Cad,
                    PostedNoLedgerLineUsd = noLedgerLine.Usd,
                };
            }

            var latestPosted = history[^1];
            fxRate = latestPosted.UsdToCadRate;
            var cad = latestPosted.Cad + overlayBuckets.Cad;
            var usa = latestPosted.Usa + overlayBuckets.Usa;
            var bcc = latestPosted.Bcc + overlayBuckets.Bcc;
            var combined = cad + (usa * fxRate) + bcc;
            return new CashFinancialsResult(latestPosted.Period, cad, usa, bcc, combined, fxRate, perAccount, history, overlayBuckets, OverlayLoaded: overlayLoaded, UnmatchedCad: unmatched.Cad, UnmatchedUsd: unmatched.Usd)
            {
                Unmatched = unmatched,
                PostedNoLedgerLineCad = noLedgerLine.Cad,
                PostedNoLedgerLineUsd = noLedgerLine.Usd,
                // 3-8: a balance month that cannot be read as a period says it has no year; it used to pass as this year's.
                FxNote = "US dollars at the rate of the year of the balance date: " + FxRates.YearNote(fx.ForPeriod(latestPosted.Period, FxConfiguredUse.Cash)) + ".",
                PostedAhead = postedAhead,
            };
        }

        /// <summary>1-9a: the result when Deltek's bank list gives no account to count: not loaded, with the reason in words.</summary>
        public static CashFinancialsResult NoBankAccounts(double usdToCadRate)
            => CashFinancialsResult.Empty with
            {
                UsdToCadRate = usdToCadRate,
                NotLoadedReason = "No bank account was found in Deltek: its bank list is empty, or none of the accounts set to count is in it. No cash figure is shown.",
            };

        /// <summary>
        /// D60 (Codex 20 Dec): the bank account a sub-ledger line belongs to. The full account and org first; a 4-character
        /// prefix only when exactly one bank account of that org has it. Two accounts sharing the prefix used to send the
        /// whole overlay to the first; now an ambiguous line goes to neither (null) and is reported.
        /// 1-9c (third review, 23 Dec): the prefix only joins the short and the long way of writing ONE account ("1110" and
        /// "1110.00"). A line on 1110.10 used to be added to bank account 1110.00, though the GL summary side matches the full
        /// account, so it was added and could never be taken off.
        /// </summary>
        public static (string Account, string Org)? MatchOverlayAccount(
            IEnumerable<(string Account, string Org)> banks, string ledgerAccount, string ledgerOrg)
        {
            var acct = (ledgerAccount ?? string.Empty).Trim();
            var org = (ledgerOrg ?? string.Empty).Trim();
            var sameOrg = banks.Where(b => string.Equals((b.Org ?? string.Empty).Trim(), org, StringComparison.OrdinalIgnoreCase)).ToList();
            var exact = sameOrg.Where(b => string.Equals((b.Account ?? string.Empty).Trim(), acct, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            var prefix = ExtractAccountPrefix(acct);
            var byPrefix = sameOrg.Where(b => string.Equals(ExtractAccountPrefix(b.Account), prefix, StringComparison.OrdinalIgnoreCase)
                && (IsShortForm(acct) || IsShortForm((b.Account ?? string.Empty).Trim()))).ToList();
            return byPrefix.Count == 1 ? byPrefix[0] : null;
        }

        private static bool IsShortForm(string account) => account.Length > 0 && account.Length <= 4;

        /// <summary>The currency group of a cash account, one rule for a balance and for a ledger line (1-9e, third review, 23 Dec):
        /// an account listed as a US dollar account is USA whatever its org; else its org, else its company. A line that matched
        /// no account went by its org alone, so one on a listed US dollar account was named CAD.</summary>
        public static string CurrencyGroup(string account, string? org, string? company, HashSet<string> usdAccounts)
            => MatchesAccountSet(account, usdAccounts)
                ? "USA"
                : (!string.IsNullOrWhiteSpace(org) ? org : company ?? string.Empty).Trim().ToUpperInvariant();

        /// <summary>One ledger's cash amounts onto the bank accounts by period: adds each matched one to <paramref name="matched"/> and
        /// returns those that match no single bank account (D60), CAD and USD apart. 1-9d (third review, 23 Dec): with how many
        /// there are and their size whatever the sign, so +100 and -100 no longer read as nothing to report.</summary>
        public static CashUnmatched MatchLedgerLines(
            IReadOnlyCollection<(string Account, string Org)> banks,
            IEnumerable<CashLedgerAmount> lines,
            Dictionary<(string Account, string Org, string Period), CashLedgerSum> matched,
            HashSet<string> usdAccounts)
        {
            var left = CashUnmatched.None;
            foreach (var line in lines)
            {
                if (MatchOverlayAccount(banks, line.Account, line.Org) is { } bank)
                {
                    var key = (bank.Account, bank.Org, line.Period);
                    matched.TryGetValue(key, out var sum);
                    matched[key] = new CashLedgerSum(sum.ToDate + line.Amount, sum.Lines + line.Lines);
                    continue;
                }
                if (line.LinesToDate == 0 || line.Size == 0.0) continue;   // dated after today only: they are in no figure
                Log.Warning("CashFinancialsService overlay: ledger line {Account}/{Org} ({Amount}) matched no single bank account.", line.Account, line.Org, line.Amount);
                left += CurrencyGroup(line.Account, line.Org, null, usdAccounts) == "USA"
                    ? new CashUnmatched(0.0, line.Amount, 0.0, line.Size, line.LinesToDate)
                    : new CashUnmatched(line.Amount, 0.0, line.Size, 0.0, line.LinesToDate);
            }
            return left;
        }

        /// <summary>
        /// The ledger amounts of one ledger's cash accounts, by account, org and period: what is dated up to today, and how many lines
        /// there are at any date. 1-8b (third review, 23 Dec): the lines Deltek marks "do not post" are left out, by the one rule
        /// for reading the ledgers (LedgerSql). Values in order: the day after today three times, the first period, the account prefixes.
        /// </summary>
        public static string OverlaySql(string catalog, string ledger, int prefixCount) => $@"
SELECT LTRIM(RTRIM(COALESCE(Account,''))) AS Acct,
       COALESCE(Org,'') AS Org,
       Period,
       SUM(CASE WHEN TransDate < ? THEN COALESCE(Amount,0) ELSE 0 END) AS Amt,
       COUNT(*) AS Lines,
       SUM(CASE WHEN TransDate < ? THEN ABS(COALESCE(Amount,0)) ELSE 0 END) AS Size,
       SUM(CASE WHEN TransDate < ? THEN 1 ELSE 0 END) AS LinesToDate
FROM [{catalog}].dbo.{ledger}
WHERE Period >= ?
  AND {LedgerSql.PostsToGl()}
  AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ({string.Join(",", Enumerable.Repeat("?", prefixCount))})
GROUP BY LTRIM(RTRIM(COALESCE(Account,''))), COALESCE(Org,''), Period;";

        private (Dictionary<(string Account, string Org), double> Overlay, CashUnmatched Unmatched, (double Cad, double Usd) NoLedgerLine) LoadUnpostedCashOverlay(
            OdbcConnection cn, List<BankAcct> banks, string targetPeriod, HashSet<string> usdAccounts, CancellationToken ct)
        {
            var result = new Dictionary<(string Account, string Org, string Period), CashLedgerSum>();
            var nothing = (new Dictionary<(string Account, string Org), double>(), CashUnmatched.None, (0.0, 0.0));
            var unmatched = CashUnmatched.None;
            var bankAccounts = banks.Select(b => (b.Account, b.Org)).ToList();
            var fromPeriod = OverlayFromPeriod(targetPeriod);
            if (fromPeriod.Length == 0) return nothing;

            // Reduce CFGBanks rows to the set of 4-char account prefixes we need
            // to query. KOR's Account column is varchar 'NNNN.00' but other
            // installs store the bare 'NNNN' — using LEFT(LTRIM(RTRIM(...)),4)
            // sidesteps that drift (same predicate BilledFinancialsService uses).
            var prefixes = banks
                .Select(b => ExtractAccountPrefix(b.Account))
                .Where(p => p.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (prefixes.Count == 0) return nothing;

            // Query each sub-ledger that can touch a cash account. Filter by
            // account prefix and by period, from fromPeriod on. What GLSummary
            // already holds for those periods is taken off after the loop, so the
            // rest is the net cash not yet in it. E5 (Codex second review, 21 Dec):
            // it used to take only lines DATED after the latest summary period, so
            // the lines of a partly summarised month were in neither.
            var ledgers = new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" };
            foreach (var ledger in ledgers)
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                // D60 (Codex 20 Dec): the full account is read (so two accounts sharing a prefix are told apart) and
                // the amount is bounded at today: a future-dated line used to pass the lower bound alone.
                cmd.CommandText = OverlaySql(_catalog, ledger, prefixes.Count);

                for (var i = 0; i < 3; i++)
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = DateTime.Today.AddDays(1) });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = fromPeriod });
                foreach (var p in prefixes)
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = p });

                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                var rowsRead = 0;
                var lines = new List<CashLedgerAmount>();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    rowsRead++;
                    lines.Add(new CashLedgerAmount(GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3), (int)GetDouble(r, 4), GetDouble(r, 5), (int)GetDouble(r, 6)));
                }

                // Map each ledger line back to the canonical (Account, Org) key that the GL side uses, so ApplyOverlay
                // joins cleanly. A line on an Org the GL side does not track, or (D60) whose prefix matches two bank
                // accounts, is not guessed at: its amount is stated on the tile and in the MCP answer (row 10464).
                unmatched += MatchLedgerLines(bankAccounts, lines, result, usdAccounts);

                Log.Information("CashFinancialsService overlay {Ledger}: rowsRead={Read}, nonZero={Kept}", ledger, rowsRead, lines.Count(l => l.Amount != 0.0));
            }
            var (overlay, noLedgerLine) = UnpostedCash(result, LoadPostedCash(cn, banks, fromPeriod, targetPeriod, ct));
            var usdNoLine = noLedgerLine.Where(x => CurrencyGroup(x.Key.Account, x.Key.Org, null, usdAccounts) == "USA").Sum(x => x.Value);
            return (overlay, unmatched, (Math.Round(noLedgerLine.Values.Sum() - usdNoLine, 2), Math.Round(usdNoLine, 2)));
        }

        /// <summary>One ledger's lines on one account in one period: the net of those dated up to today, how many lines there are at any
        /// date, and the size (whatever the sign) and number of those dated up to today.</summary>
        public sealed record CashLedgerAmount(string Account, string Org, string Period, double Amount, int Lines, double Size, int LinesToDate);

        /// <summary>The same, added up over the ledgers for one bank account and period.</summary>
        public readonly record struct CashLedgerSum(double ToDate, int Lines);

        /// <summary>1-8c: the ledger lines of the periods the overlay compares, by account, period and posting run, with the part dated
        /// after today apart, and what the GL summary holds for the same accounts and periods; the split is <see cref="PostedAheadOf"/>.</summary>
        private CashPostedAhead LoadPostedAhead(OdbcConnection cn, List<BankAcct> banks, string targetPeriod, HashSet<string> usdAccounts, CancellationToken ct)
        {
            var fromPeriod = OverlayFromPeriod(targetPeriod);
            var prefixes = banks.Select(b => ExtractAccountPrefix(b.Account)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (fromPeriod.Length == 0 || prefixes.Count == 0) return CashPostedAhead.None;

            var lines = new List<CashLedgerRun>();
            using (var cmd = cn.CreateCommand())
            {
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $@"
SELECT z.Account, z.Org, z.Period, z.PostSeq, SUM(z.ToDate) AS ToDate, SUM(z.Ahead) AS Ahead
FROM (
{LedgerSql.AllPostingLines(_catalog, "l.Account, l.Org, l.Period, l.PostSeq, CASE WHEN l.TransDate >= ? THEN 0 ELSE COALESCE(l.Amount,0) END AS ToDate, CASE WHEN l.TransDate >= ? THEN COALESCE(l.Amount,0) ELSE 0 END AS Ahead",
    $"l.Period >= ? AND l.Period <= ? AND LEFT(LTRIM(RTRIM(COALESCE(l.Account,''))), 4) IN ({string.Join(",", Enumerable.Repeat("?", prefixes.Count))})")}
) z
GROUP BY z.Account, z.Org, z.Period, z.PostSeq;";
                foreach (var _ in LedgerSql.SubLedgers)
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = DateTime.Today.AddDays(1) });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = DateTime.Today.AddDays(1) });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = fromPeriod });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = targetPeriod });
                    foreach (var p in prefixes)
                        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = p });
                }
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    lines.Add(new CashLedgerRun(GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), (int)GetDouble(r, 3), GetDouble(r, 4), GetDouble(r, 5)));
                }
            }
            if (lines.All(l => l.Ahead == 0.0)) return CashPostedAhead.None;

            var posted = new List<(string Account, string Org, string Period, double Amount)>();
            using (var cmd = cn.CreateCommand())
            {
                cmd.CommandTimeout = SqlTimeouts.Batch;
                cmd.CommandText = $"SELECT Account, Org, Period, SUM(COALESCE(Amount,0)) AS Amt FROM [{_catalog}].dbo.GLSummary WHERE Period >= ? AND Period <= ? GROUP BY Account, Org, Period;";
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = fromPeriod });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = targetPeriod });
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    posted.Add((GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3)));
                }
            }
            return PostedAheadOf(banks.Select(b => (b.Account, b.Org)).ToList(), lines, posted, usdAccounts);
        }

        /// <summary>One posting run's lines on one account in one period: the part dated to today, and the part dated after it.</summary>
        public sealed record CashLedgerRun(string Account, string Org, string Period, int PostSeq, double ToDate, double Ahead);

        /// <summary>
        /// 1-8c: how much of the cash lines dated after today Deltek's GL summary already holds. Which lines it holds is read as on the
        /// P&amp;L drill (<see cref="GlProfitLossService.TieToPostedLine"/>): the posting runs up to which the ledger lines of an account and
        /// month add up to the summary. An account and month with lines dated ahead that no run explains is not guessed at: it is told apart.
        /// </summary>
        public static CashPostedAhead PostedAheadOf(IReadOnlyCollection<(string Account, string Org)> banks, IEnumerable<CashLedgerRun> lines,
            IReadOnlyCollection<(string Account, string Org, string Period, double Amount)> posted, HashSet<string> usdAccounts)
        {
            var (cad, usd, unknownCad, unknownUsd) = (0m, 0m, 0m, 0m);
            foreach (var month in lines.Select(l => (Bank: MatchOverlayAccount(banks, l.Account, l.Org), Line: l)).Where(x => x.Bank is not null)
                         .GroupBy(x => (Bank: x.Bank!.Value, x.Line.Period)))
            {
                if (month.All(x => x.Line.Ahead == 0.0)) continue;
                var (account, org) = month.Key.Bank;
                var line = (decimal)posted.Where(p => p.Period == month.Key.Period && string.Equals(p.Account, account, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Org, org, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Amount);
                static GlProfitLossService.LedgerTransactionDrilldownRow Row(int seq, string part, double amount)
                    => new("", 0, null, "", "", "", "", part, (decimal)amount, 1) { PostSeq = seq };
                var tie = GlProfitLossService.TieToPostedLine(
                    month.SelectMany(x => new[] { Row(x.Line.PostSeq, "to today", x.Line.ToDate), Row(x.Line.PostSeq, "ahead", x.Line.Ahead) }).ToList(), line);
                var ahead = tie.Rows.Where(r => r.Description == "ahead" && r.Posted.Length == 0).Sum(r => r.Amount);
                var isUsd = CurrencyGroup(account, org, null, usdAccounts) == "USA";
                if (!tie.Explained) { if (isUsd) unknownUsd += ahead; else unknownCad += ahead; }
                else if (isUsd) usd += ahead;
                else cad += ahead;
            }
            return new CashPostedAhead((double)Math.Round(cad, 2), (double)Math.Round(usd, 2), (double)Math.Round(unknownCad, 2), (double)Math.Round(unknownUsd, 2));
        }

        /// <summary>How many summary periods, ending at the latest, are compared with the ledgers: the newest month is
        /// often part-posted, and an entry can still be posted to the two before it.</summary>
        public const int OverlayPeriods = 3;

        /// <summary>The first period of that comparison (yyyyMM), or empty when the period is not a month.</summary>
        public static string OverlayFromPeriod(string latestPeriod)
            => TryParsePeriodEnd(latestPeriod, out var end)
                ? end.AddMonths(1 - OverlayPeriods).ToString("yyyyMM", CultureInfo.InvariantCulture)
                : string.Empty;

        /// <summary>
        /// Per bank account: what the ledgers hold up to today less what GLSummary holds, month by month, to the cent.
        /// 1-8a (third review, 23 Dec): a month of an account that is posted and has NO ledger line at any date is left as posted: there
        /// is nothing in the ledgers to hold it against. It used to be taken off, so posted cash of 100 read 0. It comes back in
        /// <c>NoLedgerLine</c>, so the tile says it is counted. Where the ledgers do hold lines for that month the figure is
        /// theirs up to today, as before (posted lines dated after today are named by <see cref="PostedAheadOf"/>).
        /// </summary>
        public static (Dictionary<(string Account, string Org), double> Unposted, Dictionary<(string Account, string Org), double> NoLedgerLine) UnpostedCash(
            IReadOnlyDictionary<(string Account, string Org, string Period), CashLedgerSum> ledger,
            IReadOnlyDictionary<(string Account, string Org, string Period), double> posted)
        {
            static Dictionary<(string Account, string Org), double> ByAccount(IEnumerable<((string Account, string Org, string Period) Key, double Net)> months)
                => months.GroupBy(x => (x.Key.Account, x.Key.Org))
                    .Select(g => (g.Key, Net: Math.Round(g.Sum(x => x.Net), 2)))
                    .Where(x => x.Net != 0.0)
                    .ToDictionary(x => x.Key, x => x.Net);
            return (ByAccount(ledger.Select(l => (l.Key, l.Value.ToDate - posted.GetValueOrDefault(l.Key)))),
                ByAccount(posted.Where(p => !ledger.TryGetValue(p.Key, out var l) || l.Lines == 0).Select(p => (p.Key, p.Value))));
        }

        /// <summary>GLSummary's net per bank account and period from <paramref name="fromPeriod"/> to <paramref name="toPeriod"/>.</summary>
        private Dictionary<(string Account, string Org, string Period), double> LoadPostedCash(
            OdbcConnection cn, List<BankAcct> banks, string fromPeriod, string toPeriod, CancellationToken ct)
        {
            var posted = new Dictionary<(string, string, string), double>();
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT Account, Org, Period, SUM(COALESCE(Amount,0)) AS Amt
FROM [{_catalog}].dbo.GLSummary
WHERE Period >= ? AND Period <= ?
GROUP BY Account, Org, Period;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = fromPeriod });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = toPeriod });
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var (account, org, period, amt) = (GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3));
                // The account and org exactly, as LoadCashHistory matches them.
                var bank = banks.FirstOrDefault(b => string.Equals(b.Account, account, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(b.Org, org, StringComparison.OrdinalIgnoreCase));
                if (bank != null) posted[(bank.Account, bank.Org, period)] = posted.GetValueOrDefault((bank.Account, bank.Org, period)) + amt;
            }
            return posted;
        }

        private static string ExtractAccountPrefix(string account)
        {
            if (string.IsNullOrWhiteSpace(account)) return string.Empty;
            var trimmed = account.Trim();
            return trimmed.Length <= 4 ? trimmed : trimmed[..4];
        }

        private static (IReadOnlyList<CashAccountBalanceRow> PerAccount, CashUnpostedOverlay Buckets) ApplyOverlay(
            IReadOnlyList<CashAccountBalanceRow> perAccount,
            Dictionary<(string Account, string Org), double> overlay,
            HashSet<string> usdAccounts)
        {
            double cad = 0, usa = 0, bcc = 0;
            var augmented = new List<CashAccountBalanceRow>(perAccount.Count);
            foreach (var row in perAccount)
            {
                overlay.TryGetValue((row.Account, row.Org), out var delta);
                augmented.Add(new CashAccountBalanceRow(row.Company, row.Account, row.Org, row.Currency, row.Balance + delta));

                if (delta == 0.0) continue;
                switch (CurrencyGroup(row.Account, row.Org, row.Company, usdAccounts))
                {
                    case "USA": usa += delta; break;
                    case "BCC": bcc += delta; break;
                    default:    cad += delta; break;
                }
            }
            return (augmented, new CashUnpostedOverlay(cad, usa, bcc));
        }

        private static bool TryParsePeriodEnd(string period, out DateTime endDate)
        {
            endDate = default;
            if (string.IsNullOrWhiteSpace(period) || period.Length != 6) return false;
            if (!int.TryParse(period[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)) return false;
            if (!int.TryParse(period[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) return false;
            if (m < 1 || m > 12) return false;
            endDate = new DateTime(y, m, DateTime.DaysInMonth(y, m));
            return true;
        }

        private (IReadOnlyList<CashHistoryPoint> History, IReadOnlyList<CashAccountBalanceRow> PerAccount) LoadCashHistory(
            OdbcConnection cn, List<BankAcct> banks, string targetPeriod, HashSet<string> usdAccounts, CancellationToken ct)
        {
            var byPeriod = new Dictionary<string, (double Cad, double Usa, double Bcc)>(StringComparer.OrdinalIgnoreCase);
            var byAccountPeriod = new Dictionary<(string Company, string Account, string Org, string Period), double>();

            foreach (var chunk in Chunk(banks, 25))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                var clauses = string.Join(" OR ", Enumerable.Repeat("(Account = ? AND Org = ?)", chunk.Count));
                cmd.CommandText = $@"
SELECT Period, Account, Org, SUM(COALESCE(Amount,0)) AS Amt
FROM [{_catalog}].dbo.GLSummary
WHERE Period <= ?
  AND ({clauses})
GROUP BY Period, Account, Org;";

                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = targetPeriod });
                foreach (var b in chunk)
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = b.Account });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = b.Org });
                }

                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    var period = GetTrimmed(r, 0);
                    if (period.Length != 6 || !period.All(char.IsDigit)) continue;
                    var acct = GetTrimmed(r, 1);
                    var org = GetTrimmed(r, 2);
                    var amt = GetDouble(r, 3);

                    var match = chunk.FirstOrDefault(x =>
                        string.Equals(x.Account, acct, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(x.Org, org, StringComparison.OrdinalIgnoreCase));
                    if (match == null) continue;

                    var key = (match.Company, match.Account, match.Org, period);
                    byAccountPeriod[key] = (byAccountPeriod.TryGetValue(key, out var prev) ? prev : 0.0) + amt;

                    byPeriod.TryGetValue(period, out var cur);
                    switch (CurrencyGroup(match.Account, match.Org, match.Company, usdAccounts))
                    {
                        case "USA": cur.Usa += amt; break;
                        case "BCC": cur.Bcc += amt; break;
                        default:    cur.Cad += amt; break;
                    }
                    byPeriod[period] = cur;
                }
            }

            var ordered = byPeriod.Keys
                .Where(p => p.Length == 6 && p.All(char.IsDigit))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
            if (ordered.Count == 0)
                return (Array.Empty<CashHistoryPoint>(), BuildZeroPerAccountRows(banks, usdAccounts));

            var cumulative = new List<CashHistoryPoint>(ordered.Count);
            double runCad = 0, runUsa = 0, runBcc = 0;
            foreach (var p in ordered)
            {
                var v = byPeriod[p];
                runCad += v.Cad; runUsa += v.Usa; runBcc += v.Bcc;
                cumulative.Add(new CashHistoryPoint(p, runCad, runUsa, runBcc));
            }

            var perAccount = BuildPerAccountRows(banks, byAccountPeriod, ordered, usdAccounts);
            if (cumulative.Count > 12) cumulative = cumulative.TakeLast(12).ToList();   // the last 12 months with an entry (1-21c): a month with none has no row
            return (cumulative, perAccount);
        }

        private List<BankAcct> LoadBankAccounts(OdbcConnection cn, HashSet<string> whitelist, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT Company, Account, Org
FROM [{_catalog}].dbo.CFGBanks
WHERE COALESCE(Account,'') <> '';";

            var list = new List<BankAcct>(64);
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var company = GetTrimmed(r, 0);
                var account = GetTrimmed(r, 1);
                var org = GetTrimmed(r, 2);
                if (company.Length == 0 || account.Length == 0) continue;
                if (string.IsNullOrWhiteSpace(org)) org = company;
                if (whitelist.Count > 0 && !MatchesAccountSet(account, whitelist)) continue;
                list.Add(new BankAcct(company, account, org));
            }
            return list
                .GroupBy(b => string.Join("|", b.Company, b.Account, b.Org), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
        }

        private string FindLatestGlPeriodForAccounts(OdbcConnection cn, List<BankAcct> accts, string todayPeriod, CancellationToken ct)
        {
            string latest = string.Empty;
            foreach (var chunk in Chunk(accts, 40))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                var clauses = string.Join(" OR ", Enumerable.Repeat("(Account = ? AND Org = ?)", chunk.Count));
                cmd.CommandText = $@"
SELECT MAX(Period) AS MaxPeriod
FROM [{_catalog}].dbo.GLSummary
WHERE Period <= ? AND ({clauses});";
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = todayPeriod });
                foreach (var b in chunk)
                {
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = b.Account });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = b.Org });
                }
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                var v = cmd.ExecuteScalar();
                var p = (v == null || v == DBNull.Value) ? string.Empty : (Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty);
                p = p.Trim();
                if (p.Length > 0 && string.CompareOrdinal(p, latest) > 0) latest = p;
            }
            return latest;
        }

        private static IReadOnlyList<CashAccountBalanceRow> BuildZeroPerAccountRows(List<BankAcct> banks, HashSet<string> usdAccounts)
            => banks
                .OrderBy(b => b.Company, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Account, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Org, StringComparer.OrdinalIgnoreCase)
                .Select(b => new CashAccountBalanceRow(b.Company, b.Account, b.Org, ResolveCurrency(b, usdAccounts), 0.0))
                .ToList();

        private static IReadOnlyList<CashAccountBalanceRow> BuildPerAccountRows(
            List<BankAcct> banks,
            Dictionary<(string Company, string Account, string Org, string Period), double> byAccountPeriod,
            List<string> orderedPeriods,
            HashSet<string> usdAccounts)
        {
            var balances = banks.ToDictionary(b => (b.Company, b.Account, b.Org), _ => 0.0);
            foreach (var period in orderedPeriods)
                foreach (var b in banks)
                    if (byAccountPeriod.TryGetValue((b.Company, b.Account, b.Org, period), out var amt))
                        balances[(b.Company, b.Account, b.Org)] += amt;

            return banks
                .OrderBy(b => b.Company, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Account, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Org, StringComparer.OrdinalIgnoreCase)
                .Select(b => new CashAccountBalanceRow(b.Company, b.Account, b.Org,
                    ResolveCurrency(b, usdAccounts),
                    balances[(b.Company, b.Account, b.Org)]))
                .ToList();
        }

        private static string ResolveCurrency(BankAcct b, HashSet<string> usdAccounts)
            => CurrencyGroup(b.Account, b.Org, b.Company, usdAccounts) switch { "USA" => "USA", "BCC" => "BCC", _ => "CAD" };

        private static HashSet<string> ParseAccountSet(string? raw)
            => (raw ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        private static bool MatchesAccountSet(string account, HashSet<string> set)
        {
            if (set.Count == 0 || string.IsNullOrWhiteSpace(account)) return false;
            if (set.Contains(account)) return true;
            var dot = account.IndexOf('.');
            if (dot > 0 && set.Contains(account[..dot])) return true;
            return false;
        }

        private OdbcConnection CreateConnection()
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User, _odbcOptions.Password, () => new Dictionary<string, string>());
            return factory.Create();
        }

        private static IEnumerable<List<T>> Chunk<T>(IList<T> source, int size)
        {
            for (var i = 0; i < source.Count; i += size)
                yield return source.Skip(i).Take(size).ToList();
        }

        private static string GetTrimmed(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : (Convert.ToString(r.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty).Trim();

        private static double GetDouble(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? 0.0 : Convert.ToDouble(r.GetValue(ordinal), CultureInfo.InvariantCulture);

        private sealed record BankAcct(string Company, string Account, string Org);
    }

    public sealed record CashFinancialsResult(
        string Period,
        double Cad,
        double Usa,
        double Bcc,
        double CombinedCadEquivalent,
        double UsdToCadRate,
        IReadOnlyList<CashAccountBalanceRow> PerAccount,
        IReadOnlyList<CashHistoryPoint> History,
        CashUnpostedOverlay UnpostedOverlay,
        // D60 (Codex 20 Dec): false when the sub-ledger overlay read failed and the figures are GL-only.
        bool OverlayLoaded = true,
        // Ledger lines on a cash account that match no single bank account, each in its own currency, never added together.
        double UnmatchedCad = 0.0,
        double UnmatchedUsd = 0.0)
    {
        // D59 (third review, 23 Dec): there is no total here of CAD, USD and BCC added as if they were one currency. The
        // converted total is CombinedCadEquivalent.

        // The rate in words (FxRates): the year, the rate and, for a provisional one, the days it rests on and the last date.
        public string FxNote { get; init; } = "";

        /// <summary>1-9d: the ledger lines that match no single bank account, with their count and size (the net is also in
        /// UnmatchedCad and UnmatchedUsd).</summary>
        public CashUnmatched Unmatched { get; init; } = CashUnmatched.None;

        /// <summary>1-8a: cash the GL summary holds for a month in which the ledgers hold no line of the account. It IS in the figures.</summary>
        public double PostedNoLedgerLineCad { get; init; }
        public double PostedNoLedgerLineUsd { get; init; }

        /// <summary>The sentence for it; empty when there is none.</summary>
        public string PostedNoLedgerLineNote() => CashPostedAhead.Amounts(PostedNoLedgerLineCad, PostedNoLedgerLineUsd) is { Length: > 0 } amounts
            ? $"In this figure as Deltek's GL summary has it, with no ledger line behind it: {amounts}. {FinancialCaveats.PostedCashNoLedgerLineCounted}"
            : "";

        /// <summary>False when no cash figure was read (1-9a, third review): the read failed, or Deltek gave no bank account.
        /// The amounts are then zeros that stand for nothing; <see cref="NotLoadedReason"/> says why.</summary>
        public bool DataLoaded { get; init; } = true;

        public string NotLoadedReason { get; init; } = "";

        /// <summary>1-8c (third review): cash lines Deltek has posted under a date after today. They are not in any figure here.</summary>
        public CashPostedAhead PostedAhead { get; init; } = CashPostedAhead.None;

        public static readonly CashFinancialsResult Empty = new(
            "n/a", 0.0, 0.0, 0.0, 0.0, FxRates.UnloadedRate,
            Array.Empty<CashAccountBalanceRow>(),
            Array.Empty<CashHistoryPoint>(),
            CashUnpostedOverlay.Zero)
        {
            DataLoaded = false,
            NotLoadedReason = "The cash read from Deltek failed.",
        };
    }

    /// <summary>
    /// Sub-ledger overlay applied on top of the GLSummary cumulative cash
    /// balance. Captures transactions with TransDate beyond the latest closed
    /// GL period (C9, round 3: Deltek's posted GL summary runs behind its ledgers only inside the running month), so without
    /// this overlay the cash tile lags the accountant's balance sheet by
    /// roughly that window.
    /// </summary>
    public sealed record CashUnpostedOverlay(double Cad, double Usa, double Bcc)
    {
        public static readonly CashUnpostedOverlay Zero = new(0.0, 0.0, 0.0);
    }

    /// <summary>
    /// 1-9d (third review, 23 Dec): the ledger lines on a cash account that match no single bank account, CAD and USD apart: their net,
    /// their size whatever the sign, and how many there are. +100 and -100 net to 0 and are still two lines in no figure.
    /// </summary>
    public sealed record CashUnmatched(double Cad, double Usd, double GrossCad, double GrossUsd, int Lines)
    {
        public static readonly CashUnmatched None = new(0.0, 0.0, 0.0, 0.0, 0);

        public static CashUnmatched operator +(CashUnmatched a, CashUnmatched b)
            => new(Math.Round(a.Cad + b.Cad, 2), Math.Round(a.Usd + b.Usd, 2), Math.Round(a.GrossCad + b.GrossCad, 2), Math.Round(a.GrossUsd + b.GrossUsd, 2), a.Lines + b.Lines);
    }

    /// <summary>
    /// 1-8c (third review, 23 Dec): the net of the cash lines dated after today that Deltek has already posted, Canadian and US dollars
    /// apart (negative = payments). The unknown pair is of accounts where it could not be told whether they are posted.
    /// </summary>
    public sealed record CashPostedAhead(double Cad, double Usd, double UnknownCad = 0.0, double UnknownUsd = 0.0, bool Read = true)
    {
        public static readonly CashPostedAhead None = new(0.0, 0.0);
        public static readonly CashPostedAhead NotRead = new(0.0, 0.0, Read: false);

        /// <summary>The sentence for the Cash tile, Liquidity and get_cash_position; empty when there is nothing to say.</summary>
        public string Note()
        {
            if (!Read) return "Whether Deltek holds posted receipts or payments dated after today could not be read; any there are is not in this figure.";
            var said = new List<string>();
            if (Amounts(Cad, Usd) is { Length: > 0 } known) said.Add($"Already posted in Deltek but dated after today, so not in this figure: {known}.");
            if (Amounts(UnknownCad, UnknownUsd) is { Length: > 0 } unknown) said.Add($"Also dated after today and not in this figure, and not known to be posted: {unknown}.");
            return string.Join(" ", said);
        }

        internal static string Amounts(double cad, double usd)
            => string.Join(" and ", new[] { ("CAD", cad), ("USD", usd) }.Where(a => Math.Abs(a.Item2) > AnalyticsThresholds.RoundingDollarFloor)
                .Select(a => string.Format(CultureInfo.CurrentCulture, "{0} {1:N0} of {2}", a.Item1, Math.Abs(a.Item2), a.Item2 < 0 ? "payments, net" : "receipts, net")));
    }

    public sealed record CashAccountBalanceRow(string Company, string Account, string Org, string Currency, double Balance);

    public sealed record CashHistoryPoint(string Period, double Cad, double Usa, double Bcc)
    {
        /// <summary>The CAD-per-USD rate of this month's balance: the rate of the year the month is in (FxRates). 0 when not set.</summary>
        public double UsdToCadRate { get; init; }

        /// <summary>The month's balance in CAD-equivalent, US dollars at this month's own rate.</summary>
        public double CadEquivalent => Cad + (Usa * UsdToCadRate) + Bcc;
    }
}

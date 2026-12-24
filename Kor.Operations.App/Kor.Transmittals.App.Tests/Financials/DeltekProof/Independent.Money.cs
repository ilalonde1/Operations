#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>Executive Summary, the two P&amp;Ls, Clients, Partner Financials and the Collections picker, from raw rows.</summary>
internal sealed partial class Independent
{
    private bool OpenAr(Receivable a) => Math.Abs(a.Balance) > 0.004m;

    private void ExecutiveScoped(string scope, List<Job> jobs)
    {
        var p = $"2 Executive / {scope} / ";
        var mine = jobs.ToDictionary(j => j.W1, j => j, Ic);
        var fees = jobs.Sum(j => j.Fee * j.Fx);
        var billed = jobs.Sum(j => j.Billed * j.Fx);
        _f.One(p + "Backlog as shown [$0]", fees - billed);
        _f.One(p + "Billings To Date as shown [$0]", billed);
        _f.Declare(p + "Over budget by job, hours over [h]");
        foreach (var j in jobs)
        {
            var left = (j.Fee - j.Billed) * j.Fx;
            if (Math.Abs(left) > 0.004) _f.Put(p + "Backlog by job [$]", j.W1, left);
            if (Math.Abs(j.Billed * j.Fx) > 0.004)
            {
                _f.Put(p + "Billings by job [$]", j.W1, j.Billed * j.Fx);
                _f.Put(p + "Billings by job, share [r]", j.W1, j.Billed * j.Fx / billed);
            }
            if (j.EngBudget > 0 && j.Eng > j.EngBudget) _f.Put(p + "Over budget by job, hours over [h]", j.W1, j.Eng - j.EngBudget);
        }
        var over = (double)jobs.Count(j => j.EngBudget > 0 && j.Eng > j.EngBudget);
        _f.One(p + "Portfolio Delivery Risk [n]", (double)jobs.Count(j => j.Level <= 1));
        _f.One(p + "Projects Over Budget [n]", over);
        _f.One(p + "Alert Projects Over Budget [n]", over);
        _f.One(p + "AR of the jobs in scope [$]", jobs.Sum(j => j.Ar * j.Fx));

        var rows = _postings.Where(x => mine.ContainsKey(x.W1)).ToList();
        // Closed months only: the month's last day is before today.
        var closed = rows.Where(x => IsMonth(x.Period, out var m) && new DateTime(m / 100, m % 100, 1).AddMonths(1) <= _today).Select(x => int.Parse(x.Period, CultureInfo.InvariantCulture)).ToList();
        if (closed.Count == 0) NoClosedMonth(p);
        else ClosedMonths(p, jobs, mine, rows, closed.Max());

        var burn = BurnTable(jobs);   // the alert's one rule (Independent.Prove3.cs): this side held it twice, and here over the hours of jobs with no budget too (2-27a)
        _f.One(p + "Alert Billing Lagging Burn, shown or not [n]", burn is null ? 0.0 : 1.0);
        _f.One(p + "Alert Billing Lagging Burn, jobs listed [n]", (double?)burn?.Count);
    }

    /// <summary>D62a: a scope with no closed month has no month to show. The screen says so in words, so each figure of the closed months is
    /// blank, and the two trends and the list behind them have no rows. The receivables of today are there as always.</summary>
    private void NoClosedMonth(string p)
    {
        foreach (var name in new[] { "Latest period [n]", "Invoiced, latest period [$]", "Invoiced, last 3 periods [$]", "Real-time invoiced since the latest period [$]", "AR Outstanding (Recent Months) as shown [$0]", "Collection exposure [r]" })
            _f.One(p + name, (double?)null);
        foreach (var name in new[] { "Invoiced trend [$]", "AR trend [$]", "Invoiced by job, last 3 periods [$]" }) _f.Declare(p + name);
    }

    /// <summary>The line under a trend. D62a: with no closed month there is no month in it: a blank latest, as on the page, and no lowest,
    /// highest or points.</summary>
    internal static (string Part, double Value)[] TrendLines(double[] v)
        => v.Length == 0 ? new[] { ("Latest", double.NaN) } : new[] { ("Min", v.Min()), ("Max", v.Max()), ("Points", (double)v.Length), ("Latest", v[^1]) };

    private void ClosedMonths(string p, List<Job> jobs, Dictionary<string, Job> mine, List<Posting> rows, int last)
    {
        double Sum(int from, int to, Func<Posting, decimal> what) => (double)rows.Where(x => IsMonth(x.Period, out var m) && m >= from && m <= to).Sum(x => what(x) * JobFx(x.W1, x.Period));
        var from3 = AddMonths(last, -2);
        _f.One(p + "Latest period [n]", (double)last);
        _f.One(p + "Invoiced, latest period [$]", Sum(last, last, x => x.Billed));
        var billed3 = Sum(from3, last, x => x.Billed);
        _f.One(p + "Invoiced, last 3 periods [$]", billed3);
        for (var i = 0; i < 12; i++)
        {
            var m = AddMonths(last, i - 11);
            _f.Put(p + "Invoiced trend [$]", $"{i:00}", Sum(m, m, x => x.Billed));
            // AR holds each period's change; the balance is every change up to the month, the opening one included.
            _f.Put(p + "AR trend [$]", $"{i:00}", (double)rows.Where(x => (int.TryParse(x.Period, out var q) ? q : 0) <= m).Sum(x => x.Ar * JobFx(x.W1)));
        }
        _f.One(p + "AR Outstanding (Recent Months) as shown [$0]", (double)rows.Where(x => (int.TryParse(x.Period, out var q) ? q : 0) <= last).Sum(x => x.Ar * JobFx(x.W1)));
        foreach (var (name, what) in new (string, Func<Posting, decimal>)[] { ("Invoiced by job, last 3 periods [$]", x => x.Billed) })
        {
            _f.Declare(p + name);
            foreach (var g in rows.Where(x => IsMonth(x.Period, out var m) && m >= from3 && m <= last).GroupBy(x => x.W1, Ic))
            {
                var v = (double)g.Sum(x => what(x) * JobFx(x.W1, x.Period));
                if (Math.Abs(v) > 0.004) _f.Put(p + name, g.Key, v);
            }
        }
        _f.One(p + "Real-time invoiced since the latest period [$]", (double)Invoices.Where(e => mine.ContainsKey(e.W1) && e.Period > last).Sum(e => -e.Amount * Fx(e.Org, e.Period)));
        _f.One(p + "Collection exposure [r]", billed3 > 0.004 ? jobs.Sum(j => j.Ar * j.Fx) / billed3 : (double?)null);
    }

    private void ExecutiveFirmWide()
    {
        const string p = "2 Executive / firm-wide / ";
        // Cash: accounts 1110, 1120 and 1170 only (Ian's ruling), each in its bank record's org.
        var banks = _raw.Rows("Bank").Select(r => (Account: r[1].Trim(), Org: r[2].Trim())).Where(b => CashAccounts.Contains(b.Account[..4])).Distinct().ToList();
        // The rules of package 1 of the third review, written here on their own. The GL summary is held by the whole account number (1-9c).
        bool Mine(string account, string org, (string Account, string Org) b) => account.Equals(b.Account, StringComparison.OrdinalIgnoreCase) && org.Equals(b.Org, StringComparison.OrdinalIgnoreCase);
        // A ledger line is the bank account written the same way, or the one account of its org that is the short and long way of writing
        // it ("1110", "1110.00"). A line on 1110.10 is nobody's (1-9c). A line Deltek marks not to post is no cash (1-8b).
        (string Account, string Org)? BankOf(Entry e)
        {
            var ofOrg = banks.Where(b => b.Org.Equals(e.Org, StringComparison.OrdinalIgnoreCase)).ToList();
            var same = ofOrg.Where(b => b.Account.Equals(e.Account, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 1) return same[0];
            var alike = ofOrg.Where(b => b.Account[..4] == e.A4 && (e.Account.Length <= 4 || b.Account.Length <= 4)).ToList();
            return alike.Count == 1 ? alike[0] : null;
        }
        var cashLines = _ledger.Where(e => !e.NotInGl && CashAccounts.Contains(e.A4)).Select(e => (E: e, Bank: BankOf(e))).Where(x => x.Bank is not null).ToLookup(x => x.Bank!.Value, x => x.E);
        var now = P(_today);
        var latest = _gl.Where(g => g.Period <= now && banks.Any(b => Mine(g.Account, g.Org, b))).Max(g => g.Period);
        var from = AddMonths(latest, -2);
        double cad = 0, usd = 0, later = 0;
        foreach (var b in banks)
        {
            var posted = _gl.Where(g => g.Period <= latest && Mine(g.Account, g.Org, b)).Sum(g => g.Amount);
            var lines = cashLines[b].Where(e => e.Period >= from).ToList();
            var ledgers = lines.Where(e => e.Date is DateTime d && d.Date <= _today).Sum(e => e.Amount);
            // Only the months the ledgers hold a line for, at any date, are the ledgers'; a month posted with no line behind it stays as posted (1-8a).
            var theirs = lines.Select(e => e.Period).ToHashSet();
            var held = _gl.Where(g => g.Period >= from && g.Period <= latest && theirs.Contains(g.Period) && Mine(g.Account, g.Org, b)).Sum(g => g.Amount);
            var balance = (double)(posted + ledgers - held);
            _f.Put(p + "Cash by account [$]", $"{b.Account}/{b.Org}", balance);
            if (IsUsa(b.Org)) usd += balance; else cad += balance;
            later += (double)((ledgers - held) * Fx(b.Org, latest));
            // A second route to the same balance: every ledger line ever booked to the account, to today, with no summary at all.
            _notes.Add($"Cash {b.Account} {b.Org}: {balance:#,0.00} by the summary plus later lines; {cashLines[b].Where(e => e.Date is DateTime d && d.Date <= _today).Sum(e => e.Amount):#,0.00} by every ledger line to today");
        }
        var cash = cad + usd * (double)YearRate(latest / 100);
        _f.One(p + "Cash Position [$]", cash);
        _f.One(p + "Cash Position as shown [$0]", cash);
        _f.One(p + "Cash, CAD accounts [$]", cad);
        _f.One(p + "Cash, USD accounts [$]", usd);
        _f.One(p + "Cash, not yet in the summary [$]", later);
        var periods = _gl.Where(g => g.Period <= latest && banks.Any(b => Mine(g.Account, g.Org, b))).Select(g => g.Period).Distinct().OrderByDescending(x => x).Take(12).ToList();
        foreach (var m in periods)
            _f.Put(p + "Cash month-ends [$]", m.ToString(CultureInfo.InvariantCulture), (double)_gl.Where(g => g.Period <= m && banks.Any(b => Mine(g.Account, g.Org, b))).Sum(g => g.Amount * Fx(g.Org, m)));

        // A second route to the supplier costs: Deltek's own project summary, what is spent on a job less its labour. It holds KOR's own
        // charges (plotting, units) and leaves out what is booked to a job on an overhead account (7000 to 8999: legal fees). With those
        // two put right it must agree on every job (21 Dec: 781 of 781 active jobs; 9 closed ones differ, all of it bad debt, 6930).
        var other = _raw.Rows("PRSummary").Where(r => r.Length > 9).GroupBy(r => r[0].Trim(), Ic).ToDictionary(g => g.Key, g => g.Sum(r => RawDeltek.Num(r[9]) - RawDeltek.Num(r[8])), Ic);
        if (other.Count > 0)
        {
            var costs = _ledger.Where(e => e.Ledger != "LedgerAR" && e.A4.Length == 4 && e.A4[0] is >= '5' and <= '8' && (!e.NotInGl || e.Type == "HE")).ToList();
            var own = costs.Where(e => e.Type == "UN" || e.A4 is "5070" or "5080" or "6070").GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount), Ic);
            var overhead = costs.Where(e => e.A4[0] is '7' or '8').GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount), Ic);
            decimal Second(Job j) => Of(other, j.W1) - Of(own, j.W1) + Of(overhead, j.W1);
            foreach (var (name, set) in new[] { ("active client jobs", Jobs.Values.Where(j => j.M.Active).ToList()), ("all client jobs", Jobs.Values.ToList()) })
            {
                var apart = set.Where(j => Math.Abs(j.Sub - (double)Second(j)) > 1).ToList();
                _notes.Add($"Supplier costs, {name}: {set.Sum(j => j.Sub * j.Fx):#,0.00} by the ledgers, {set.Sum(j => (double)Second(j) * j.Fx):#,0.00} by Deltek's project summary; {apart.Count} of {set.Count} jobs more than 1 apart, {apart.Sum(j => (j.Sub - (double)Second(j)) * j.Fx):#,0.00} together; on overhead accounts {set.Sum(j => (double)Of(overhead, j.W1) * j.Fx):#,0.00}");
            }
        }

        // Receivables: open balances, USD jobs converted by the job's org, aged on the due date (else the invoice date).
        var open = _ar.Where(OpenAr).ToList();
        var ar = (double)open.Sum(a => a.Balance * JobFx(a.W1));
        var over60 = (double)open.Where(a => DaysOld(a.Age) > 60).Sum(a => a.Balance * JobFx(a.W1));
        _f.One(p + "AR Outstanding [$]", ar);
        _f.One(p + "AR Outstanding as shown [$0]", ar);
        _f.One(p + "AR, CAD jobs [$]", (double)open.Where(a => JobFx(a.W1) == 1m).Sum(a => a.Balance));
        _f.One(p + "AR, USD jobs [$]", (double)open.Where(a => JobFx(a.W1) != 1m).Sum(a => a.Balance));
        _f.One(p + "AR over 60 days [$]", over60);
        _f.One(p + "AR over 60 days as shown [$0]", over60);
        _f.One(p + "Alert AR over 60 days [$0]", over60);
        _f.One(p + "Liquidity as shown [$0]", cash + ar);
        foreach (var g in open.GroupBy(a => JobOrNone(a.W1), Ic))
        {
            double Between(int lo, int hi) => (double)g.Where(a => a.Age.HasValue && DaysOld(a.Age) >= lo && DaysOld(a.Age) <= hi).Sum(a => a.Balance * JobFx(a.W1));
            var parts = new[] { (double)g.Sum(a => a.Balance * JobFx(a.W1)), Between(int.MinValue + 1, 30), Between(31, 60), Between(61, 90), Between(91, int.MaxValue) };
            if (parts.All(v => Math.Abs(v) < 0.005)) continue;
            foreach (var (name, v) in new[] { "total", "0-30", "31-60", "61-90", "90+" }.Zip(parts)) _f.Put(p + $"AR by job, {name} [$]", g.Key, v);
        }
        foreach (var g in open.GroupBy(a => JobOrNone(a.W1) + "/" + a.Invoice, Ic)) _f.Put(p + "AR by invoice [$]", g.Key, (double)g.Sum(a => a.Balance * JobFx(a.W1)));

        // Up to this month: an entry already posted to a month still to come is not in it (1-23a); an account with no entry has no amount, not 0 (1-23b).
        var allowance = _gl.Where(g => g.Account.StartsWith("1205", StringComparison.Ordinal) && g.Period <= now).ToList();
        _f.One(p + "Allowance for doubtful accounts [$]", allowance.Count == 0 ? (double?)null : -(double)allowance.Sum(g => g.Amount * Fx(g.Org)));

        // The 12 whole months before this one.
        var end = new DateTime(_today.Year, _today.Month, 1);
        var start = end.AddMonths(-12);
        var revenue = (double)Invoices.Where(e => e.Period >= P(start) && e.Period < P(end)).Sum(e => -e.Amount * Fx(e.Org, e.Period));
        var labour = (double)_time.Where(t => !t.Rejected && t.Emp.Length > 0 && t.Date >= start && t.Date < end && t.Code is not (70 or 80) && ClientJob(t.W1)).Sum(t => t.Amount * JobFx(t.W1, t.Date));
        _f.One(p + "Net service revenue, 12 months [$]", revenue);
        _f.One(p + "Direct labour cost, 12 months [$]", labour);
        _f.One(p + "Net Multiplier [r]", revenue / labour);
        _f.One(p + "Net Multiplier as shown [2dp]", revenue / labour);
        _f.One(p + "Labor Margin as shown [$0]", revenue - labour);
        _f.One(p + "Days Sales Outstanding [r]", ar / revenue * 365);

        // Complete months only (finding 5): the current month is not finished.
        var lastPosted = Math.Min(_gl.Max(g => g.Period), AddMonths(P(_today), -1));
        var gl = GlLines(1500, AddMonths(lastPosted, -11), lastPosted, "");
        var income = (double)gl.Where(l => l.Type is 4 or 8).Sum(l => l.Amount);
        var spend = -(double)gl.Where(l => l.Type is 5 or 6 or 7).Sum(l => l.Amount) - (double)Unmapped(1500, AddMonths(lastPosted, -11), lastPosted, "").Sum(u => u.Amount);
        _f.One(p + "Net Income 12 months, revenue [$]", income);
        _f.One(p + "Net Income 12 months, expenses [$]", spend);
        _f.One(p + "Net Income 12 months [$]", income - spend);
        _f.One(p + "Net Income as shown [$0]", income - spend);
        _f.One(p + "Net Income, dividend left out [$]", -(double)_gl.Where(g => IsDividend(g.Account) && g.Period >= AddMonths(lastPosted, -11) && g.Period <= lastPosted).Sum(g => g.Amount * Fx(g.Org, g.Period)));
        _notes.Add($"GL net income {AddMonths(lastPosted, -11)}..{lastPosted}: {income - spend:#,0.00} by Income Statement table 1500; {-_gl.Where(g => g.Period >= AddMonths(lastPosted, -11) && g.Period <= lastPosted && !IsDividend(g.Account) && g.Account.Length > 0 && g.Account[0] is >= '4' and <= '9').Sum(g => g.Amount * Fx(g.Org)):#,0.00} by a plain sum of accounts 4000 to 9999");

        // Utilization: the 30 whole days before today, active staff only.
        var window = _time.Where(t => !t.Rejected && t.Emp.Length > 0 && t.Date >= _today.AddDays(-30) && t.Date < _today && (!_company.TryGetValue(t.Emp, out var c) || c.Active)).ToList();
        bool Billable(Time t) => t.Code is not (70 or 80) && ClientJob(t.W1);
        var total = window.Sum(t => t.Hours);
        var billable = window.Where(Billable).Sum(t => t.Hours);
        _f.One(p + "Utilization [r]", billable / total);
        _f.One(p + "Utilization as shown [%1]", billable / total);
        _f.One(p + "Utilization billable hours [h]", billable);
        _f.One(p + "Utilization total hours [h]", total);
        foreach (var g in window.GroupBy(t => t.W1.Length == 0 ? "(no project)" : t.W1, Ic))
        {
            var (a, b) = (g.Sum(t => t.Hours), g.Where(Billable).Sum(t => t.Hours));
            if (Math.Abs(a) < 0.004 && Math.Abs(b) < 0.004) continue;
            _f.Put(p + "Utilization by job, total [h]", g.Key, a);
            _f.Put(p + "Utilization by job, billable [h]", g.Key, b);
        }
    }

    /// <summary>Open AR on a line with no job number is a row of its own under these words, so that the rows add up to the total (1-10a).</summary>
    private static string JobOrNone(string w1) => w1.Length == 0 ? "(no job)" : w1;

    private readonly List<string> _notes = new();

    internal decimal CashMonthEnd(int period, string account) => _gl.Where(g => g.Period <= period && g.Account.StartsWith(account, StringComparison.Ordinal)).Sum(g => g.Amount);

    /// <summary>P10 (round 2): the raw GLSummary rows of one account (its first four digits), for the bad debt note.</summary>
    internal IReadOnlyList<(int Period, string Org, decimal Amount)> GlAccount(string account) => _gl.Where(g => g.Account.StartsWith(account, StringComparison.Ordinal)).Select(g => (g.Period, g.Org, g.Amount)).ToList();

    /// <summary>The two P&amp;Ls' default ranges, stated here from the written rule and not taken from the app's side (third review, 2-26):
    /// Billed runs from 1 January of the year of the last finished month to that month's end (KOR's year starts in January); the posted GL
    /// over the 12 months to that month's end. The app's side reads what the window itself selects (AppFigures.BilledDefault, GlDefault).</summary>
    internal static (DateTime From, DateTime To) BilledRange(DateTime today) { var end = today.Date.AddDays(-today.Day); return (new DateTime(end.Year, 1, 1), end); }
    internal static (DateTime From, DateTime To) GlRange(DateTime today) { var end = today.Date.AddDays(-today.Day); return (new DateTime(end.Year, end.Month, 1).AddMonths(-11), end); }

    private void BilledPnl()
    {
        var (from, to) = BilledRange(_today);
        var months = Enumerable.Range(0, 12).Select(i => AddMonths(P(from), i)).Where(m => m <= P(to)).ToList();
        static bool Expense(Entry e) => e.A4 is "8200" or "8300" || (e.A4.Length == 4 && e.A4[0] is '5' or '6' or '7' && e.A4 is not ("7290" or "7970"));
        static bool Other(Entry e) => e.A4 == "7970" || (e.A4.Length == 4 && e.A4[0] == '8' && e.A4 is not ("8200" or "8300"));
        foreach (var org in new[] { "CAD", "USA", "BCC", "" })
        {
            var p = $"3 Billed P&L / {(org.Length == 0 ? "All orgs" : org)} / ";
            // What Deltek marks "do not post to the general ledger" is not an expense of the company: it is a second copy (see the notes).
            bool InOrg(string o) => org.Length == 0 ? o.ToUpperInvariant() is "CAD" or "USA" or "BCC" : o.Equals(org, StringComparison.OrdinalIgnoreCase);
            decimal Rate(string o, int period) => org.Length == 0 ? Fx(o, period) : 1m;   // each month at the rate of its own year
            var range = _ledger.Where(e => e.Period >= P(from) && e.Period <= P(to) && InOrg(e.Org)).ToList();
            var parts = new (string Section, List<Entry> Rows, int Sign)[]
            {
                ("Revenue", range.Where(e => e.Ledger == "LedgerAR" && e.Type == "IN" && RevenueAccounts.Contains(e.A4)).ToList(), -1),
                ("Expenses", range.Where(e => !e.NotInGl && Expense(e)).ToList(), 1),
                ("Other Income", range.Where(e => !e.NotInGl && Other(e)).ToList(), -1),
            };
            var totals = new Dictionary<string, decimal[]>();
            foreach (var (section, rows, sign) in parts)
            {
                totals[section] = months.Select(m => rows.Where(e => e.Period == m).Sum(e => sign * e.Amount * Rate(e.Org, e.Period))).ToArray();
                foreach (var g in rows.GroupBy(e => e.Account, Ic))
                    foreach (var m in months) _f.Put(p + $"{section} by account and month [$]", $"{g.Key}/{m}", (double)g.Where(e => e.Period == m).Sum(e => sign * e.Amount * Rate(e.Org, e.Period)));
            }
            var net = months.Select((_, i) => totals["Revenue"][i] + totals["Other Income"][i] - totals["Expenses"][i]).ToArray();
            for (var i = 0; i < months.Count; i++)
            {
                var m = months[i].ToString(CultureInfo.InvariantCulture);
                _f.Put(p + "Total Revenue by month [$]", m, totals["Revenue"][i]);
                _f.Put(p + "Total Expenses by month [$]", m, totals["Expenses"][i]);
                _f.Put(p + "Total Other Income by month [$]", m, totals["Other Income"][i]);
                _f.Put(p + "Net Income by month [$]", m, net[i]);
            }
            var rev = totals["Revenue"].Sum();
            _f.One(p + "card Revenue [$]", rev);
            _f.One(p + "card Expenses [$]", totals["Expenses"].Sum());
            _f.One(p + "card Net Income [$]", net.Sum());
            _f.One(p + "card Net Margin [r]", rev > 0.01m ? net.Sum() / rev : (decimal?)null);
            // Current is the latest month in the range with billing; the range starts in January, so year to date is every month to it.
            var billedTo = Invoices.Where(e => InOrg(e.Org)).Select(e => e.Period).DefaultIfEmpty(0).Max();
            var at = billedTo == 0 || months.All(m => m > billedTo) ? months.Count - 1 : months.FindLastIndex(m => m <= billedTo);
            void Columns(string key, decimal[] v)
            {
                var prior = at > 0 ? v[at - 1] : (decimal?)null;
                _f.Put(p + "column Current [$]", key, v[at]);
                _f.Put(p + "column Prior [$]", key, prior);
                _f.Put(p + "column MoM [$]", key, v[at] - prior);
                _f.Put(p + "column MoMPct [r]", key, prior is decimal q && q > 0 ? (v[at] - q) / q : null);   // B9 (row 10464): the Billed P&L gives no percent on a prior month of zero or less
                _f.Put(p + "column YTD [$]", key, v.Take(at + 1).Sum());
                _f.Put(p + "column TTM [$]", key, at >= 11 ? v.Skip(at - 11).Take(12).Sum() : null);
                _f.Put(p + "column PctOfRevenue [r]", key, totals["Revenue"][at] > 0.01m ? v[at] / totals["Revenue"][at] : null);
            }
            foreach (var (section, rows, sign) in parts)
            {
                Columns("Total " + section, totals[section]);
                foreach (var g in rows.GroupBy(e => e.Account, Ic)) Columns(section + "/" + g.Key, months.Select(m => g.Where(e => e.Period == m).Sum(e => sign * e.Amount * Rate(e.Org, e.Period))).ToArray());
            }
            Columns("Net Income", net);
            var posted = _gl.Where(g => g.Period >= P(from) && g.Period <= P(to) && InOrg(g.Org) && g.Account.Length >= 4 && RevenueAccounts.Contains(g.Account[..4])).Sum(g => -g.Amount * Rate(g.Org, g.Period));
            _f.One(p + "reconciliation, posted [$]", posted);
            _f.One(p + "reconciliation, difference [$]", rev - posted);
            if (org.Length == 0) _notes.Add($"Billed P&L, ledger lines with no org left out of All orgs: {_ledger.Count(e => e.Period >= P(from) && e.Period <= P(to) && e.Org.Length == 0 && e.Ledger != "LedgerAR" && (Expense(e) || Other(e)))} lines, {_ledger.Where(e => e.Period >= P(from) && e.Period <= P(to) && e.Org.Length == 0 && e.Ledger != "LedgerAR" && (Expense(e) || Other(e))).Sum(e => e.Amount):#,0.00}");
        }
    }

    /// <summary>4500: the dividend from KOR's own US company, whose profit all orgs together already hold (finding 1).</summary>
    private static bool IsDividend(string account) => account.StartsWith("4500", StringComparison.Ordinal);

    private sealed record GlLine(string Section, int Type, string Group, int Period, decimal Amount);

    /// <summary>Income Statement table lines: GLSummary summed over each line group's account ranges, revenue positive.</summary>
    private List<GlLine> GlLines(int table, int from, int to, string org)
    {
        static string Pad(string a) => a.Trim().PadLeft(13, '0');
        var kinds = _raw.Rows("GLParentGroup").ToDictionary(r => r[0], r => (Name: r[1].Trim(), Type: RawDeltek.Int(r[2])));
        var sections = _raw.Rows("GLParentHeading").Where(r => RawDeltek.Int(r[0]) == table).Select(r => r[1]).ToList();
        var groups = _raw.Rows("GLParentDetail").Where(r => RawDeltek.Int(r[0]) == table).Select(r => (Section: r[1], Group: r[2])).ToList();
        var ranges = _raw.Rows("GLGroupDetail").Where(r => RawDeltek.Int(r[0]) == table).ToLookup(r => r[1], r => (From: Pad(r[2]), To: Pad(r[3])));
        var gl = _gl.Where(g => g.Period >= from && g.Period <= to && (org.Length == 0 ? !IsDividend(g.Account) : g.Org.Equals(org, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(g => (g.Account, g.Period)).Select(g => (A: Pad(g.Key.Account), g.Key.Period, Amount: g.Sum(x => -x.Amount * (org.Length == 0 ? Fx(x.Org, x.Period) : 1m)))).ToList();
        var months = Enumerable.Range(0, 400).Select(i => AddMonths(from, i)).TakeWhile(m => m <= to).ToList();
        return (from s in sections from g in groups.Where(g => g.Section == s) from m in months
                select new GlLine(kinds[s].Name, kinds[s].Type, g.Group, m, gl.Where(x => x.Period == m && ranges[g.Group].Any(r => string.CompareOrdinal(x.A, r.From) >= 0 && string.CompareOrdinal(x.A, r.To) <= 0)).Sum(x => x.Amount))).ToList();
    }

    /// <summary>Income and expense accounts (4000 to 9999) with money that no line of the table holds: they are in the ledger, not on the statement.</summary>
    private List<(string Account, string Org, int Period, decimal Amount)> Unmapped(int table, int from, int to, string org)
    {
        static string Pad(string a) => a.Trim().PadLeft(13, '0');
        var sections = _raw.Rows("GLParentHeading").Where(r => RawDeltek.Int(r[0]) == table).Select(r => r[1]).ToHashSet();
        var groups = _raw.Rows("GLParentDetail").Where(r => RawDeltek.Int(r[0]) == table && sections.Contains(r[1])).Select(r => r[2]).ToHashSet();
        var ranges = _raw.Rows("GLGroupDetail").Where(r => RawDeltek.Int(r[0]) == table && groups.Contains(r[1])).Select(r => (From: Pad(r[2]), To: Pad(r[3]))).ToList();
        return _gl.Where(g => g.Period >= from && g.Period <= to && (org.Length == 0 ? !IsDividend(g.Account) : g.Org.Equals(org, StringComparison.OrdinalIgnoreCase)) && g.Account.Length > 0 && g.Account[0] is >= '4' and <= '9' && g.Amount != 0
                && !ranges.Any(r => string.CompareOrdinal(Pad(g.Account), r.From) >= 0 && string.CompareOrdinal(Pad(g.Account), r.To) <= 0))
            .Select(g => (g.Account, g.Org, g.Period, -g.Amount * (org.Length == 0 ? Fx(g.Org, g.Period) : 1m))).ToList();
    }

    private void GlPnl()
    {
        _f.One("3 GL P&L / table opened [n]", 1500.0);
        var (from, to) = GlRange(_today);
        foreach (var org in new[] { "CAD", "USA", "" })
        {
            var p = $"3 GL P&L / {(org.Length == 0 ? "All orgs" : org)} / ";
            var lines = GlLines(1500, P(from), P(to), org);
            // An income or expense account on no line of the table is a line of its own, from raw GLSummary (P3, lead's brief 21 Dec).
            foreach (var a in Unmapped(1500, P(from), P(to), org).GroupBy(u => u.Account[..4]).Where(a => a.GroupBy(u => u.Period).Any(m => m.Sum(u => u.Amount) != 0)))
            {
                // Package 2 of the third review (1-46a, an assumption the screen marks): 8200 and 8300 are expenses, as on the Billed P&L; every other 8xxx is income.
                var income8 = a.Key[0] == '4' || (a.Key[0] == '8' && a.Key is not ("8200" or "8300"));
                foreach (var m in Enumerable.Range(0, 400).Select(i => AddMonths(P(from), i)).TakeWhile(m => m <= P(to)))
                    lines.Add(new GlLine(income8 ? "Revenue on no statement line" : "Expenses on no statement line", income8 ? 4 : 5, "-" + a.Key, m, a.Where(u => u.Period == m).Sum(u => u.Amount)));
            }
            // Over all orgs the dividend is a line of its own, of a type no total counts.
            if (org.Length == 0)
                foreach (var m in Enumerable.Range(0, 400).Select(i => AddMonths(P(from), i)).TakeWhile(m => m <= P(to)))
                    lines.Add(new GlLine("Left out of All orgs (already counted as the US company's own profit)", 0, "-4500", m, _gl.Where(g => g.Period == m && IsDividend(g.Account)).Sum(g => -g.Amount * Fx(g.Org, g.Period))));
            // Q6 (round 3): under one org the dividend stays in its statement line and is named again, of a type no total counts.
            decimal Dividend(int m) => _gl.Where(g => g.Period == m && IsDividend(g.Account) && (org.Length == 0 || g.Org.Equals(org, StringComparison.OrdinalIgnoreCase))).Sum(g => -g.Amount * (org.Length == 0 ? Fx(g.Org, g.Period) : 1m));
            var dividendMonths = Enumerable.Range(0, 400).Select(i => AddMonths(P(from), i)).TakeWhile(m => m <= P(to)).ToList();
            var hasDividend = dividendMonths.Any(m => Dividend(m) != 0);
            if (org.Length > 0 && hasDividend && !lines.Any(l => l.Group == "-4500"))
                foreach (var m in dividendMonths)
                    lines.Add(new GlLine("Named again, already in the totals above (account 4500)", 0, "-4500", m, Dividend(m)));
            var months = lines.Select(l => l.Period).Distinct().OrderBy(m => m).ToList();
            var posted = _gl.Where(g => org.Length == 0 || g.Org.Equals(org, StringComparison.OrdinalIgnoreCase)).Max(g => g.Period);
            var current = months.Last(m => m <= posted);
            foreach (var l in lines) _f.Put(p + "lines by month [$]", $"{l.Section}/{l.Group}/{l.Period}", l.Amount);
            foreach (var g in lines.GroupBy(l => (l.Section, l.Period))) _f.Put(p + "section totals by month [$]", $"Total {g.Key.Section}/{g.Key.Period}", g.Sum(l => l.Amount));
            decimal[] By(Func<GlLine, bool> which) => months.Select(m => lines.Where(l => l.Period == m && which(l)).Sum(l => l.Amount)).ToArray();
            var income = By(l => l.Type is 4 or 8);
            var spend = By(l => l.Type is 5 or 6 or 7);
            var net = income.Zip(spend, (a, b) => a + b).ToArray();
            var at = months.IndexOf(current);
            // The percent is given only on a prior month of the line's own kind (the app's rule since 800276bd, written here on its own): above
            // zero on a revenue line or a net, below zero on an expense line (expenses are negative on this side). Live 21 Dec: USA
            // "Job Cost Variance", a revenue-section line, was -6,385.91 in October and -7,419.82 in November: no percent.
            void Columns(string key, decimal[] v, bool expense, decimal[]? revenueOf = null)
            {
                var prior = at > 0 ? v[at - 1] : (decimal?)null;
                _f.Put(p + "column Current [$]", key, v[at]);
                _f.Put(p + "column Prior [$]", key, prior);
                _f.Put(p + "column MoM [$]", key, v[at] - prior);
                _f.Put(p + "column MoMPct [r]", key, prior is decimal q && (expense ? q < 0 : q > 0) ? (v[at] - q) / q : null);
                _f.Put(p + "column YTD [$]", key, months.Contains(current / 100 * 100 + 1) ? months.Select((m, i) => m / 100 == current / 100 && m <= current ? v[i] : 0).Sum() : null);
                _f.Put(p + "column TTM [$]", key, at >= 11 ? v.Skip(at - 11).Take(12).Sum() : null);
                // The second net row is a share of the revenue on its own basis: revenue moved by the month's dividend, as the row is.
                var revenue = (revenueOf ?? income)[at];
                _f.Put(p + "column PctOfRevenue [r]", key, revenue > 0.01m ? v[at] / revenue : null);
            }
            foreach (var g in lines.GroupBy(l => (l.Section, l.Group))) Columns($"{g.Key.Section}/{g.Key.Group}", months.Select(m => g.Where(l => l.Period == m).Sum(l => l.Amount)).ToArray(), g.First().Type is 5 or 6 or 7);
            // The second net row: over all orgs the net WITH the dividend, under one org the net WITHOUT it; none when there is no dividend.
            var otherNet = months.Select((m, i) => net[i] + (org.Length == 0 ? 1 : -1) * Dividend(m)).ToArray();
            var totalRows = new List<(string, decimal[])> { ("Total Revenue", income), ("Total Expenses", spend), ("Net Income", net) };
            if (hasDividend) totalRows.Add((org.Length == 0 ? "Net Income with the dividend from KOR's own US company (account 4500)" : "Net Income without the dividend from KOR's own US company (account 4500)", otherNet));
            foreach (var (name, v) in totalRows)
            {
                Columns(name, v, name == "Total Expenses", ReferenceEquals(v, otherNet) ? income.Select((x, i) => x + (otherNet[i] - net[i])).ToArray() : null);
                for (var i = 0; i < months.Count; i++) _f.Put(p + $"{name} by month [$]", months[i].ToString(CultureInfo.InvariantCulture), v[i]);
            }
            _f.One(p + "card Revenue [$]", income.Sum());
            _f.One(p + "card Expenses [$]", -spend.Sum());
            _f.One(p + "card Net Income [$]", net.Sum());
            _f.One(p + "card Net Margin [r]", income.Sum() > 0.01m ? net.Sum() / income.Sum() : (decimal?)null);   // 2-25: blank on revenue of zero or less, as the card
            _notes.Add($"GL P&L {(org.Length == 0 ? "All orgs" : org)} {months[0]}..{months[^1]}: net {net.Sum():#,0.00}; plain sum of accounts 4000 to 9999 {-_gl.Where(g => g.Period >= P(from) && g.Period <= P(to) && (org.Length == 0 || g.Org == org) && g.Account.Length > 0 && g.Account[0] is >= '4' and <= '9').Sum(g => g.Amount * (org.Length == 0 ? Fx(g.Org) : 1m)):#,0.00}");
        }
    }

    private Dictionary<string, string>? _clientOf;
    /// <summary>A job's client: the client on its most recent invoice, else the one on the job.</summary>
    private Dictionary<string, string> ClientOf => _clientOf ??= Jobs.Values.ToDictionary(j => j.W1, j => _latestClient.Value.GetValueOrDefault(j.W1) ?? j.M.Client, Ic);
    private Lazy<Dictionary<string, string>> _latestClient => new(() => _ar.Where(a => a.Client.Length > 0).GroupBy(a => a.W1, Ic)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.Issued ?? a.Due ?? DateTime.MinValue).ThenByDescending(a => a.Invoice, Ic).First().Client, Ic));

    /// <summary>The clients the page leaves out (row D12): no open invoice, and no job with a fee or an invoice. Looked at item by item: a client
    /// whose items net to nothing has them, and is listed; so is one with 100 posted and -100 not yet posted (2-23).</summary>
    private static bool HasNothing(List<Job> jobs, List<(string W1, double Total, double Old)> owed, Dictionary<string, (DateTime? First, DateTime? Last)> invoicedOn)
        => owed.Count == 0 && jobs.All(j => Math.Abs(j.Fee) <= 0.004 && Math.Abs(j.Billed) <= 0.004 && !(invoicedOn.TryGetValue(j.W1, out var d) && d.First.HasValue));

    private void Clients()
    {
        const string p = "4 Clients / ";
        var owner = ClientOf;
        var debts = new Dictionary<string, List<(string W1, double Total, double Old)>>(Ic);
        foreach (var g in _ar.Where(a => OpenAr(a) && owner.ContainsKey(a.W1)).GroupBy(a => (C: (a.Client.Length > 0 ? a.Client : owner[a.W1]).ToUpperInvariant(), W: a.W1.ToUpperInvariant())))
        {
            if (!debts.TryGetValue(g.Key.C, out var list)) debts[g.Key.C] = list = new();
            list.Add((g.Key.W, (double)g.Sum(a => a.Balance * JobFx(a.W1)), (double)g.Where(a => DaysOld(a.Age) > 90).Sum(a => a.Balance * JobFx(a.W1))));
        }
        var rows = Jobs.Values.GroupBy(j => owner[j.W1], Ic).ToDictionary(g => g.Key, g => g.ToList(), Ic);
        // A5: the raw rows' own dates. Hours booked (not rejected, not after today) and invoices, per job.
        var hoursOn = _time.Where(t => !t.Rejected && t.Hours != 0 && t.Date <= _today).GroupBy(t => t.W1, Ic).ToDictionary(g => g.Key, g => g.Max(t => t.Date), Ic);
        var invoicedOn = Invoices.GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => (First: g.Min(e => e.Date), Last: g.Max(e => e.Date)), Ic);
        var yearAgo = _today.AddMonths(-12);
        var list2 = new List<(string Id, int N, int Active, double Fee, double Billed, double Owed, double Old, bool Cold)>();
        foreach (var id in rows.Keys.Union(debts.Keys, Ic))
        {
            var jobs = rows.GetValueOrDefault(id) ?? new();
            var owed = debts.GetValueOrDefault(id) ?? new();
            double fee = jobs.Sum(j => j.Fee * j.Fx), billed = jobs.Sum(j => j.Billed * j.Fx), ar = owed.Sum(o => o.Total), old = owed.Sum(o => o.Old);
            if (HasNothing(jobs, owed, invoicedOn)) continue;
            var cost = jobs.Sum(j => j.DirectCost * j.Fx);   // one labour rule for a job's profit (code review 21 Dec)
            var profit = billed - cost - jobs.Sum(j => j.Sub * j.Fx) - cost * Overhead;
            var active = jobs.Count(j => j.M.Active);
            // A5: cold = billed, and no hour and no invoice on any of its jobs in the last 12 months.
            var warm = jobs.Any(j => hoursOn.GetValueOrDefault(j.W1) >= yearAgo || (invoicedOn.TryGetValue(j.W1, out var d) && d.Last >= yearAgo));
            // A12: the jobs with a fee or a billing.
            var valued = jobs.Count(j => Math.Abs(j.Fee * j.Fx) > 0.004 || Math.Abs(j.Billed * j.Fx) > 0.004);
            list2.Add((id, valued, active, fee, billed, ar, old, Math.Abs(billed) > 0.004 && !warm));
            var began = jobs.SelectMany(j => new[] { j.M.Open, invoicedOn.TryGetValue(j.W1, out var d2) ? d2.First : null }).Where(d => d.HasValue).Min();
            if (jobs.Count > 0) _f.Put(p + "grid Tenure start [d]", id.Length == 0 ? "(none)" : id, began is DateTime b ? (double)b.Date.Subtract(new DateTime(2000, 1, 1)).Days : (double?)null);
            var k = id.Length == 0 ? "(none)" : id;
            _f.Put(p + "grid Projects [n]", k, (double)jobs.Count);
            _f.Put(p + "grid Active projects [n]", k, (double)active);
            _f.Put(p + "grid Lifetime Fee [$]", k, fee);
            _f.Put(p + "grid Billed [$]", k, billed);
            _f.Put(p + "grid Average fee [$]", k, jobs.Count > 0 ? fee / jobs.Count : 0);
            _f.Put(p + "grid % Billed [r]", k, Ratio(billed, fee));
            _f.Put(p + "grid Multiplier [r]", k, cost > 0.004 ? billed / cost : 0);
            _f.Put(p + "grid Margin [r]", k, Share(profit, billed));
            _f.Put(p + "grid Profit [$]", k, profit);
            _f.Put(p + "grid Outstanding [$]", k, ar);
            _f.Put(p + "grid Outstanding 90+ [$]", k, old);
            foreach (var j in jobs)
            {
                _f.Put(p + "client's jobs, Total Fee [$]", k + "/" + j.W1, j.Fee * j.Fx);
                _f.Put(p + "client's jobs, Billed [$]", k + "/" + j.W1, j.Billed * j.Fx);
                _f.Put(p + "client's jobs, Outstanding [$]", k + "/" + j.W1, owed.Where(o => Ic.Equals(o.W1, j.W1)).Sum(o => o.Total));
            }
            foreach (var o in owed.Where(o => !jobs.Any(j => Ic.Equals(j.W1, o.W1))))
            {
                _f.Put(p + "client's jobs, Total Fee [$]", k + "/" + o.W1, 0.0);
                _f.Put(p + "client's jobs, Billed [$]", k + "/" + o.W1, 0.0);
                _f.Put(p + "client's jobs, Outstanding [$]", k + "/" + o.W1, o.Total);
            }
        }
        // A12: the repeat share is over the clients with a job that has a fee or a billing; "Clients" stays every client with a project.
        var clients = list2.Where(c => c.N > 0).ToList();
        var withProject = rows.Keys.Count(id => list2.Any(c => Ic.Equals(c.Id, id)));
        var topFee = list2.Where(c => c.Id.Length > 0 && _clientNames.GetValueOrDefault(c.Id, "").Length > 0).Select(c => c.Fee).OrderByDescending(v => v).FirstOrDefault();   // 2-23: 0 when no client has a name
        var allFees = list2.Sum(c => c.Fee);
        _f.One(p + "Clients [n]", (double)withProject);
        _f.One(p + "Repeat clients % [r]", clients.Count > 0 ? (double)clients.Count(c => c.N > 1) / clients.Count : 0);
        _f.One(p + "Lifetime Fee [$]", list2.Sum(c => c.Fee));
        _f.One(p + "Lifetime Billed [$]", list2.Sum(c => c.Billed));
        _f.One(p + "Outstanding AR [$]", list2.Sum(c => c.Owed));
        _f.One(p + "Outstanding AR 90+ [$]", list2.Sum(c => c.Old));
        _f.One(p + "Clients at AR risk [n]", (double)list2.Count(c => c.Old > 5000));
        _f.One(p + "Cold clients [n]", (double)list2.Count(c => c.Cold));
        _f.One(p + "Top client fee [$]", topFee);
        _f.One(p + "Top client % of total [r]", allFees > 0 ? topFee / allFees : 0);
        Prove1Clients(rows, debts, hoursOn, invoicedOn);   // row 10574
    }

    private string PartnerOf(string w1)
    {
        var id = _master.TryGetValue(w1, out var m) ? m.Principal : "";
        var name = id.Length == 0 ? "(unassigned)" : PersonName(id);
        return name == "James DesRoches" ? "Jim DesRoches" : name;   // the name he goes by, as in Daler's deck
    }

    private void Partners()
    {
        foreach (var year in new[] { _today.Year, _today.Year - 1 })
        {
            var rate = PartnerYearRate(year);
            var inv = Invoices.Where(e => ClientJob(e.W1) && e.Period / 100 >= year - 4 && e.Period / 100 <= year)
                .Select(e => (e.W1, e.Period, Usa: _master.TryGetValue(e.W1, out var m) && IsUsa(m.Org), Amount: -e.Amount)).ToList();
            // Client jobs only, compared through the last complete month with billing (findings 4 and 14).
            // 0: no month of the year is complete and billed yet (each January, until its month is over; 2-27: it threw).
            var last = inv.Where(e => e.Period / 100 == year && e.Period < P(_today)).GroupBy(e => (e.W1, e.Period)).Where(g => Math.Abs(g.Sum(e => e.Amount)) > 0.004m).Select(g => g.Key.Period % 100).DefaultIfEmpty(0).Max();
            var compared = year >= _today.Year ? last : 12;
            foreach (var (grid, which, usd) in new[] { ("CAD+USD", (bool?)null, rate), ("CAD", false, 1m), ("USD", true, 1m) })
            {
                var p = $"6 Partner / {year} / {grid} / ";
                var rows = inv.Where(e => which is null || e.Usa == which).Select(e => (e.W1, e.Period, V: e.Amount * (e.Usa && usd != 1m ? PartnerYearRate(e.Period / 100) : 1m))).ToList();
                foreach (var partner in rows.GroupBy(e => PartnerOf(e.W1)))
                {
                    var any = false;
                    foreach (var job in partner.GroupBy(e => e.W1, Ic))
                    {
                        var both = Months(job.Select(e => (e.Period, e.V)), year).Concat(Months(job.Select(e => (e.Period, e.V)), year - 1));
                        if (both.All(v => Math.Abs(v) <= 0.004)) continue;
                        any = true;
                        Row("job", partner.Key + "/" + job.Key, job.Select(e => (e.Period, e.V)).ToList());
                        // 2-24: the row's label, its number and the job's name (the number alone where Deltek holds no name).
                        var name = _master.TryGetValue(job.Key, out var its) ? its.Name.Trim() : "";
                        _f.Text(p + "job label [n]", partner.Key + "/" + job.Key, Prove2Raw.Clean($"{job.Key}  |  {(name.Length > 0 ? name : job.Key)}"));
                    }
                    if (!any) continue;
                    Row("partner", partner.Key, partner.Select(e => (e.Period, e.V)).ToList());
                    var months = Months(partner.Select(e => (e.Period, e.V)), year);
                    _f.Put(p + "partner info, projects [n]", partner.Key, (double)partner.GroupBy(e => e.W1, Ic).Count(j => Months(j.Select(e => (e.Period, e.V)), year).Any(v => Math.Abs(v) > 0.004)));
                    _f.Put(p + "partner info, active months [n]", partner.Key, (double)months.Count(v => Math.Abs(v) > 0.004));
                    if (which is null) _f.Put($"6 Partner / {year} / chart, billed by partner [$]", partner.Key, months.Sum());
                }
                void Row(string level, string key, List<(int Period, decimal V)> v)
                {
                    var m = Months(v, year);
                    for (var i = 0; i < 12; i++) _f.Put(p + $"{level} months [$]", $"{key}/{i + 1:00}", m[i]);
                    _f.Put(p + $"{level} total [$]", key, m.Sum());
                    _f.Put(p + $"{level} last month [$]", key, last > 0 ? m[last - 1] : 0);
                    _f.Put(p + $"{level} month before [$]", key, last > 1 ? m[last - 2] : 0);
                    _f.Put(p + $"{level} streak [n]", key, (double)m.Take(last).Reverse().TakeWhile(x => Math.Abs(x) > 0.004).Count());
                    _f.Put(p + $"{level} YoY [$]", key, m.Take(compared).Sum() - Months(v, year - 1).Take(compared).Sum());
                    PartnerTrend(p + $"{level} trend arrow [n]", key, m, last);
                }
            }
            var q = $"6 Partner / {year} / ";
            var cad = inv.Select(e => (e.Period, V: e.Amount * (e.Usa ? PartnerYearRate(e.Period / 100) : 1m))).ToList();
            for (var i = 0; i < 60; i++) _f.Put(q + "60-month chart totals [$]", $"{i:00}", (double)cad.Where(e => e.Period == (year - 4 + i / 12) * 100 + i % 12 + 1).Sum(e => e.V));
            foreach (var partner in inv.GroupBy(e => PartnerOf(e.W1)))
                for (var i = 0; i < 60; i++)
                    if ((double)partner.Where(e => e.Period == (year - 4 + i / 12) * 100 + i % 12 + 1).Sum(e => e.Amount * (e.Usa ? PartnerYearRate(e.Period / 100) : 1m)) is > 0.004 and var stacked) _f.Put(q + "60-month chart, by partner as shown [$0]", $"{i:00}/{partner.Key}", stacked);
            var (now, before) = (Months(cad, year), Months(cad, year - 1));
            for (var i = 0; i < compared; i++)
            {
                var name = CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(i + 1);
                _f.Put(q + "YoY last year by month [$]", name, before[i]);
                _f.Put(q + "YoY this year by month [$]", name, now[i]);
            }
            if (compared == 0) foreach (var g in new[] { "YoY last year by month [$]", "YoY this year by month [$]" }) _f.Put(q + g, AppFigures.NoMonthYet, (double?)null);
            _f.One(q + "YoY last year total [$]", before.Take(compared).Sum());
            _f.One(q + "YoY this year total [$]", now.Take(compared).Sum());
        }
        static double[] Months(IEnumerable<(int Period, decimal V)> v, int year) { var l = v.ToList(); return Enumerable.Range(1, 12).Select(m => (double)l.Where(e => e.Period == year * 100 + m).Sum(e => e.V)).ToArray(); }
    }

    /// <summary>The case editor's invoice list: every invoice still owed by a client, its issued amount, and what is paid.</summary>
    private void CollectionsPicker()
    {
        const string p = "7 Collections / invoice picker / ";
        foreach (var c in _ar.Where(a => a.Balance != 0 && a.Client.Length > 0).Select(a => a.Client).Distinct(Ic)) _f.Put(p + "clients asked [n]", c, 1.0);
        var issued = _ledger.Where(e => e.Ledger == "LedgerAR" && e.Type == "IN").GroupBy(e => (e.W1 + "/" + e.Doc).ToUpperInvariant()).ToDictionary(g => g.Key, g => Math.Abs(g.Sum(e => e.Amount)));
        foreach (var g in _ar.Where(a => a.Client.Length > 0).GroupBy(a => (a.Client.ToUpperInvariant(), (a.W1 + "/" + a.Invoice).ToUpperInvariant())))
        {
            var owed = g.Sum(a => a.Balance);
            if (owed <= 0) continue;
            var key = g.Key.Item2;
            decimal? original = issued.TryGetValue(key, out var o) ? o : null;
            _f.Put(p + "Outstanding [$]", key, owed);
            _f.Put("7 Collections / installed server / Outstanding [$]", key, owed);
            _f.Put("7 Collections / installed server / Original [$]", key, original);
            _f.Put(p + "Original [$]", key, original);
            _f.Put(p + "Paid [$]", key, original - owed);
            _f.Put(p + "Days outstanding [n]", key, g.Max(a => a.Issued) is DateTime d ? (_today - d.Date).TotalDays : (double?)null);
        }
    }
}

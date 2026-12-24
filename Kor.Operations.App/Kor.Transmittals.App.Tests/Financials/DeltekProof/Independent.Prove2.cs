#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The independent side of the secondary figures (row 10574, groups 2 of 2): each worked from the raw rows of <see cref="RawDeltek"/> and
/// <see cref="Prove2Raw"/> by its written definition. It calls no app calculation and no app SQL. The rules, as read here:
///  - fee breakdown: a task with a fee of 0 that has been invoiced is hourly work; a phase holds the hours of its own other tasks; an extra
///    (a phase starting X) with a fee is a fixed extra, on its tasks when they carry fees, else on the phase; hours on anything else are tracked work;
///  - a person's day, week and month: timesheet rows not rejected; the calendar is the 365 days to today, the last 4 weeks are 28 days;
///  - a deadline: the earliest not completed, today or later; past = the 365 days before today;
///  - a drill: the ledger rows Deltek posts (SkipGL not Y); revenue on the Billed P&amp;L is the invoices;
///  - inspections: a booking not cancelled nor TEST, by its day in BC; a day charged = one job, one date with hours on code 40; a report = a
///    moved PDF in the list of its own month.
/// DOES NOT PROVE: that a rule is what the partners mean, nor a word on a screen.
/// </summary>
internal sealed partial class Independent
{
    private const string UnlistedParty = "(unmapped)";
    private readonly record struct Slip(string Emp, string W1, string W2, string W3, int Code, string Category, DateTime? Date, decimal Reg, decimal Ot, bool Rejected)
    {
        public decimal Hours => Reg + Ot;
    }
    private readonly record struct Line(string Src, int Period, string W1, string Account, string Org, string Type, string Ref, decimal Amount, string Invoice, string Voucher, string Emp, string Vendor, string Run, bool NotInGl, DateTime? Date = null)
    {
        public string A4 => Account.Length > 4 ? Account[..4] : Account;
        public string Doc => Invoice.Length > 0 ? Invoice : Voucher.Length > 0 ? Voucher : Ref.Length > 0 ? Ref : "(none)";
    }

    private List<Slip> _slips = new();
    private List<Line> _lines = new();
    private Dictionary<string, string[]> _fields = new(Ic);

    private string Named(string id) => id.Length == 0 ? "" : _names.TryGetValue(id, out var n) && n.Length > 0 ? $"{n} ({id})" : id;
    private static double? Ymd(DateTime? d) => d is DateTime v ? v.Year * 10000 + v.Month * 100 + v.Day : null;
    /// <summary>A figure as a screen writes it, to so many decimals: text is compared with text.</summary>
    private static double Shown(double v, int decimals) => double.Parse(v.ToString("F" + decimals, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    private string Field(string w1, int i) => _fields.TryGetValue(w1, out var r) ? r[i].Trim() : "";

    private void ReadSlipsAndLines()
    {
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        string S(string s) { s = s.Trim(); if (pool.TryGetValue(s, out var x)) return x; pool[s] = s; return s; }
        _slips = _raw.Rows("P2Time").Select(r => new Slip(S(r[0]), S(r[1]), S(r[2]), S(r[3]), RawDeltek.Code(r[4]), S(r[5]), RawDeltek.Date(r[6]), RawDeltek.Num(r[7]), RawDeltek.Num(r[8]) + RawDeltek.Num(r[9]), r[10].Trim().Equals("R", StringComparison.OrdinalIgnoreCase)))
            .Where(t => !t.Rejected).ToList();
        _lines = new[] { ("AR", "LedgerAR"), ("AP", "LedgerAP"), ("EX", "LedgerEX"), ("Misc", "LedgerMisc") }.SelectMany(t => _raw.Rows("P2" + t.Item2).Select(r =>
            new Line(t.Item1, RawDeltek.Int(r[0]), r[1].Trim(), r[2].Trim(), r[3].Trim(), r[4].Trim(), r[5].Trim(), RawDeltek.Num(r[7]), r[8].Trim(), r[9].Trim(), r[10].Trim(), r[11].Trim(), r[12].Trim(), r[13].Trim().Equals("Y", StringComparison.OrdinalIgnoreCase), RawDeltek.Date(r[6])))).ToList();
    }

    private void Prove2()
    {
        ReadSlipsAndLines();
        foreach (var r in _raw.Rows("P2Custom").Where(r => Blank(r[1]) && Blank(r[2]))) _fields.TryAdd(r[0].Trim(), r);
        foreach (var (scope, hot) in new[] { ("Hot list", true), ("All active", false) })
        {
            var jobs = Jobs.Values.Where(j => j.M.Active && (!hot || j.Hot)).ToList();
            OverviewWordsAndPage(scope, jobs);
            ExecutiveDetail(scope, jobs);
            Meeting(scope, jobs);
            Prove3Scope(scope, jobs);   // row 10574, the figures the walk found with no comparison
        }
        ExecutiveDetailFirmWide();
        ProjectPage(Jobs.Values.Where(j => j.M.Active).ToList());
        Prove3Pages(Jobs.Values.Where(j => j.M.Active).ToList());
        Drills();
        Calendar();
        TopList();
        Inspections();
    }

    // ---------------------------------------------------------------- Overview and the page's summary
    private void Rates(string group, params string[] names)
    {
        foreach (var (name, v) in names.Zip(new[] { EngRate, DraftRate, Math.Round(1 / (1 / EngRate + 1 / DraftRate), 0), Target })) _f.Put(group, name, v);
    }

    /// <summary>The last count of each week, weeks from Monday, over the 84 days before today.</summary>
    private List<(DateTime Day, int[] Counts)> Weekly(string scope)
        => _raw.Rows("P2Weekly").Where(r => r[1].Trim() == (scope == "Hot list" ? "Watchlist" : "AllActive")).Select(r => (Day: RawDeltek.Date(r[0])!.Value, Counts: r.Skip(2).Select(RawDeltek.Int).ToArray()))
            .Where(r => r.Day >= _today.AddDays(-84)).GroupBy(r => r.Day.AddDays(-(((int)r.Day.DayOfWeek + 6) % 7))).Select(g => g.MaxBy(x => x.Day)).OrderBy(r => r.Day).ToList();

    private void OverviewWordsAndPage(string scope, List<Job> jobs)
    {
        var p = $"1 Overview / {scope} / ";
        Rates(p + "budget rates, KOR settings [$]", "fee per engineering hour", "fee per drafting hour", "both together", "target fee per hour");
        _f.One(p + "Jobs with hours left [n]", (double)jobs.Count(j => j.Budget > 0 && j.Spent < j.Budget));
        _f.One(p + "Jobs over their hours [n]", (double)jobs.Count(j => j.Budget > 0 && j.Spent > j.Budget));
        _f.One(p + "Jobs with no budget, not rated [n]", (double)jobs.Count(j => j.Budget <= 0));
        foreach (var (day, n) in Weekly(scope).TakeLast(12))
            foreach (var (name, i) in new[] { ("healthy", 0), ("watch", 1), ("critical", 2), ("projects", 3) })
                _f.Put(p + $"weekly trend, {name} [n]", day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), (double)n[i]);
        foreach (var j in jobs)
        {
            var k = j.W1;
            _f.Text(p + "grid Name [n]", k, j.M.Name);
            _f.Text(p + "grid Phase [n]", k, Field(k, 3));
            _f.Text(p + "grid Construction Type [n]", k, Field(k, 4));
            _f.Text(p + "grid Category [n]", k, Field(k, 5));
            _f.Text(p + "grid Drafting Type [n]", k, Field(k, 6));
            _f.Text(p + "grid Budget Src [n]", k, "Target Rate");   // the setting in force: fee over the target fee per hour
            var fixedFee = (double)(j.M.Fee ?? 0) * j.Fx;
            var left = (j.Fee - j.Billed) * j.Fx;
            _f.Put(p + "page Fixed Fee [$]", k, fixedFee);
            _f.Put(p + "page Backlog [$]", k, left);
            _f.Put(p + "page Backlog % [r]", k, Ratio(left, j.Fee * j.Fx));
            _f.Put(p + "page Hours Spent [h]", k, j.Spent);
            _f.Put(p + "page Hours Budgeted [h]", k, j.Budget);
            _f.Put(p + "page Hours Remaining [h]", k, j.Budget - j.Spent);
            _f.Put(p + "page % Hours Spent [r]", k, j.Budget > 0 ? j.Spent / j.Budget : 0);
            var rows = _timeByJob[k].Where(t => !t.Rejected && t.Date is DateTime day && day.Date <= _today).ToList();   // row 2-5b
            var parts = new (string Name, int[] Codes)[] { ("Eng", new[] { 10, 30 }), ("Draft", new[] { 20 }), ("Insp", new[] { 40 }), ("DocPrep", new[] { 50 }), ("Gen", new[] { 60 }), ("Admin", new[] { 70 }), ("NonBill", new[] { 80 }) }
                .Select(d => (d.Name, Hours: rows.Where(t => d.Codes.Contains(t.Code)).Sum(t => t.Hours))).ToList();
            var all = parts.Sum(d => d.Hours);
            foreach (var (name, hours) in parts)
            {
                _f.Put(p + "page discipline hours [h]", k + "/" + name, hours);
                _f.Put(p + "page discipline share [r]", k + "/" + name, Ratio(hours, all));
            }
        }
    }

    // ---------------------------------------------------------------- the project page
    private void ProjectPage(List<Job> jobs)
    {
        const string p = "1 Overview / project page / ";
        _f.One(p + "pages whose breakdown could not be read [n]", 0.0);
        _f.One(p + "pages whose total differs from the Overview [n]", 0.0);
        var elements = _elements.Where(e => e.W2.Length > 0).ToLookup(e => e.W1, Ic);
        var slips = _slips.ToLookup(t => t.W1, Ic);
        var invoices = Invoices.ToLookup(e => e.W1, Ic);
        foreach (var j in jobs)
        {
            var job = j.W1;
            var fx = (decimal)j.Fx;
            bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
            var mine = slips[job].Where(t => t.Date is DateTime day && day.Date <= _today).ToList();   // row 2-5b: nothing dated after today
            decimal Billed(string w2, string w3) => invoices[job].Where(e => Same(e.W2, w2) && Same(e.W3, w3)).Sum(e => -e.Amount) * fx;
            List<Slip> On(string w2, Func<string, bool> w3) => mine.Where(t => Same(t.W2, w2) && w3(t.W3)).ToList();
            var all = elements[job].ToList();
            var hourly = all.Where(e => e.W3.Length > 0 && (e.Fee ?? 0) == 0 && Billed(e.W2, e.W3) != 0).ToList();
            var lines = new List<(string Section, string W2, string W3, decimal Amount, List<Slip> Time)>();
            foreach (var e in hourly) lines.Add(("hourly", e.W2, e.W3, Billed(e.W2, e.W3), On(e.W2, w3 => Same(w3, e.W3))));
            foreach (var e in all.Except(hourly))
            {
                var extra = e.W2.StartsWith('X') || e.W2.StartsWith('x');
                var tasks = all.Where(t => Same(t.W2, e.W2) && t.W3.Length > 0).ToList();
                if (!extra && e.W3.Length == 0)
                {
                    var own = tasks.Except(hourly).Select(t => t.W3).ToList();
                    lines.Add(("contract", e.W2, "", (e.Fee ?? 0) * fx, On(e.W2, w3 => w3.Length == 0 || own.Contains(w3, Ic))));
                }
                else if (extra && (e.Fee ?? 0) != 0 && (e.W3.Length > 0 || tasks.All(t => (t.Fee ?? 0) == 0)))
                    lines.Add(("fixed extras", e.W2, e.W3, (e.Fee ?? 0) * fx, On(e.W2, w3 => Same(w3, e.W3))));
                else if (extra && (e.Fee ?? 0) != 0 && e.Fee - tasks.Sum(t => t.Fee ?? 0) is { } left && Math.Abs(left) > 0.004m)   // D86: what the extra's own fee holds past its tasks
                    lines.Add(("fixed extras", e.W2, "", left * fx, On(e.W2, w3 => w3.Length == 0)));
                else if (e.W3.Length > 0 && (extra || !all.Any(t => Same(t.W2, e.W2) && t.W3.Length == 0)))
                {
                    var time = On(e.W2, w3 => Same(w3, e.W3));
                    if (time.Sum(t => t.Hours) != 0) lines.Add(("tracked", e.W2, e.W3, 0, time));
                }
            }
            // What is booked on the job itself or on something the job does not list.
            var held = lines.SelectMany(l => l.Time).Sum(t => t.Hours);
            var rest = mine.Sum(t => t.Hours) - held;
            if (rest != 0) lines.Add(("tracked", "", "", 0, new()));
            decimal HoursOf((string Section, string W2, string W3, decimal Amount, List<Slip> Time) l) => l.W2.Length == 0 ? rest : l.Time.Sum(t => t.Hours);

            foreach (var l in lines)
            {
                var k = $"{job}/{l.Section}/{l.W2}/{l.W3}";
                var hours = HoursOf(l);
                _f.Put(p + "fee line amount [$]", k, l.Amount);
                _f.Put(p + "fee line hours [h]", k, hours);
                _f.Put(p + "fee line dollars per hour [$]", k, !LeftOut(job) && l.Amount > 0 && hours > 0 ? (double)(l.Amount / hours) : 0);
                if (!j.Hot || hours == 0 || l.W2.Length == 0) continue;
                foreach (var g in l.Time.GroupBy(t => (Emp: t.Emp.ToUpperInvariant(), t.Category)).Where(g => g.Sum(t => t.Hours) != 0))
                {
                    var pk = $"{k}/{g.First().Emp}/{g.Key.Category}";
                    _f.Put(p + "person hours [h]", pk, g.Sum(t => t.Hours));
                    double? Month(DateTime? d) => d is DateTime v ? P(v) : null;
                    _f.Put(p + "person first month [n]", pk, Month(g.Min(t => t.Date)));
                    _f.Put(p + "person last month [n]", pk, Month(g.Max(t => t.Date)));
                    foreach (var m in g.GroupBy(t => t.Date?.ToString("yyyyMM", CultureInfo.InvariantCulture) ?? "no date")) _f.Put(p + "person month hours [h]", pk + "/" + m.Key, m.Sum(t => t.Hours));
                    foreach (var d in g.GroupBy(t => t.Date?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "no date"))
                    {
                        _f.Put(p + "person day hours [h]", pk + "/" + d.Key, d.Sum(t => t.Hours));
                        _f.Put(p + "person day overtime [h]", pk + "/" + d.Key, d.Sum(t => t.Ot));
                    }
                }
            }
            foreach (var g in lines.GroupBy(l => l.Section))
            {
                if (g.Key != "tracked") _f.Put(p + "subtotals, dollars [$0]", $"{job}/{g.Key}", g.Sum(l => l.Amount));
                _f.Put(p + "subtotals, hours [h]", $"{job}/{g.Key}", Shown((double)g.Sum(HoursOf), 1));
            }
            var fee = (double)(j.M.Fee ?? 0) * j.Fx;
            var fixedHours = (double)lines.Where(l => l.Section != "hourly").Sum(HoursOf);
            var hours2 = (double)lines.Sum(HoursOf);
            _f.Put(p + "subtotals, dollars [$0]", $"{job}/fixed fee total", fee);
            _f.Put(p + "subtotals, hours [h]", $"{job}/fixed fee total", Shown(fixedHours, 1));
            _f.Put(p + "subtotals, dollars [$0]", $"{job}/total project value", j.Fee * j.Fx);
            _f.Put(p + "subtotals, hours [h]", $"{job}/total project value", Shown(hours2, 1));
            if (Shown(fixedHours, 1) > 0) _f.Put(p + "totals, dollars per hour [$0]", $"{job}/fixed fee total", LeftOut(job) ? (double?)null : fee / fixedHours);
            if (Shown(hours2, 1) > 0) _f.Put(p + "totals, dollars per hour [$0]", $"{job}/total project value", LeftOut(job) ? (double?)null : j.Fee * j.Fx / hours2);

            var team = mine.Sum(t => t.Hours);
            foreach (var g in mine.GroupBy(t => t.Emp, Ic).OrderByDescending(g => g.Sum(t => t.Hours)))
            {
                var name = _names.TryGetValue(g.Key, out var n) && n.Length > 0 ? n : "(Unknown)";
                _f.Put(p + "team hours [h]", $"{job}/{name}", g.Sum(t => t.Hours));
                _f.Put(p + "team share [r]", $"{job}/{name}", team == 0 ? 0 : (double)(g.Sum(t => t.Hours) / team));
            }
        }
    }

    // ---------------------------------------------------------------- Executive detail tables
    private string AgeBand(DateTime? age) => age is null ? "undated" : DaysOld(age) <= 30 ? "0-30" : DaysOld(age) <= 60 ? "31-60" : DaysOld(age) <= 90 ? "61-90" : "90+";

    private void ExecutiveDetailFirmWide()
    {
        const string p = "2 Executive / firm-wide / detail ";
        var open = _ar.Where(OpenAr).ToList();
        decimal Cad(Receivable a) => a.Balance * JobFx(a.W1);
        foreach (var g in open.GroupBy(a => JobOrNone(a.W1), Ic))
        {
            var bands = g.GroupBy(a => AgeBand(a.Age)).ToDictionary(b => b.Key, b => b.Sum(Cad));
            var over60 = bands.GetValueOrDefault("61-90") + bands.GetValueOrDefault("90+");
            if (new[] { "61-90", "90+" }.Any(b => Math.Abs(bands.GetValueOrDefault(b)) > 0.004m)) _f.Put(p + "AR over 60 by job [$]", g.Key, over60);   // either old bucket lists the job, though the two cancel out (1-22a)
            if (bands.Values.Append(g.Sum(Cad)).All(v => Math.Abs(v) < 0.005m)) continue;
            _f.Put(p + "AR by job, oldest invoice date [n]", g.Key, Ymd(g.Min(a => a.Issued ?? a.Due)));
            var m = _master.GetValueOrDefault(g.Key);
            _f.Text(p + "AR by job, name [n]", g.Key, m?.Name);
            _f.Text(p + "AR by job, PM [n]", g.Key, Named(m?.Pm ?? ""));
        }
        foreach (var g in open.GroupBy(a => (W: JobOrNone(a.W1).ToUpperInvariant(), I: a.Invoice.ToUpperInvariant(), Band: AgeBand(a.Age))))
        {
            var k = $"{g.Key.W}/{g.Key.I}/{g.Key.Band}";
            var (issued, due) = (g.Min(a => a.Issued), g.Min(a => a.Due));
            _f.Put(p + "invoice, invoice date [n]", k, Ymd(issued));
            _f.Put(p + "invoice, due date [n]", k, Ymd(due));
            _f.Put(p + "invoice, age in days [n]", k, (due ?? issued) is DateTime d ? Math.Max(0, DaysOld(d)) : 0.0);
            _f.Put(p + "invoice, balance [$]", k, g.Sum(Cad));
            var client = g.First().Client;
            _f.Text(p + "invoice, client [n]", k, _clientNames.TryGetValue(client, out var name) && name.Length > 0 ? name : client);
            if (g.Key.Band is "61-90" or "90+" && Math.Abs(g.Sum(Cad)) > 0.004m) _f.Put(p + "AR over 60 by invoice [$]", k, g.Sum(Cad));
        }
        var total = (double)open.Sum(Cad);
        double Band(params string[] bands) => (double)open.Where(a => bands.Contains(AgeBand(a.Age))).Sum(Cad);
        foreach (var (name, band) in new[] { ("Current", "0-30"), ("31-60", "31-60"), ("61-90", "61-90"), ("90+", "90+") }) _f.Put(p + "AR summary line [$0]", name, Band(band));
        if (Math.Abs(Band("undated")) >= 0.005) _f.Put(p + "AR summary line [$0]", "No date", Band("undated"));
        _f.Put(p + "AR summary line share [%1]", "Over 60", Band("61-90", "90+") / total);

        var banks = _raw.Rows("Bank").Select(r => (Account: r[1].Trim(), Org: r[2].Trim())).Where(b => CashAccounts.Contains(b.Account[..4])).Distinct().ToList();
        var cash = _gl.Where(g => g.Period <= P(_today) && banks.Any(b => g.Account.Equals(b.Account, StringComparison.OrdinalIgnoreCase) && g.Org.Equals(b.Org, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var month in cash.Select(g => g.Period).Distinct().OrderByDescending(x => x).Take(12))
            foreach (var org in new[] { "CAD", "USA", "BCC" })
                _f.Put(p + $"cash month-ends, {org} column [$]", month.ToString(CultureInfo.InvariantCulture), (double)cash.Where(g => g.Period <= month && g.Org.Equals(org, StringComparison.OrdinalIgnoreCase)).Sum(g => g.Amount));
        foreach (var b in banks) _f.Text(p + "cash by account, currency [n]", $"{b.Account}/{b.Org}", IsUsa(b.Org) ? "USD" : "CAD");

        var window = _time.Where(t => !t.Rejected && t.Emp.Length > 0 && t.Date >= _today.AddDays(-30) && t.Date < _today && (!_company.TryGetValue(t.Emp, out var c) || c.Active)).ToList();
        var (hours, billable) = (window.Sum(t => t.Hours), window.Where(BillableTime).Sum(t => t.Hours));
        _f.Put(p + "utilization line, hours [h]", "Billable", Shown(billable, 1));
        _f.Put(p + "utilization line, hours [h]", "Non-billable", Shown(hours - billable, 1));
        _f.Put(p + "utilization line, share [%1]", "Firmwide utilization", hours > 0 ? billable / hours : double.NaN);   // second look, 9b: no hours, no share: the line shows a dash, read as blank
        foreach (var g in window.GroupBy(t => t.W1.Length == 0 ? "(no project)" : t.W1, Ic))
        {
            var (a, b) = (g.Sum(t => t.Hours), g.Where(BillableTime).Sum(t => t.Hours));
            if (Math.Abs(a) < 0.004 && Math.Abs(b) < 0.004) continue;
            _f.Put(p + "utilization by job, non-billable [h]", g.Key, a - b);
            _f.Put(p + "utilization by job, % [r]", g.Key, a > 0 ? b / a : 0);
        }
    }

    private void ExecutiveDetail(string scope, List<Job> jobs)
    {
        var x = $"2 Executive / {scope} / ";
        var p = x + "detail ";
        static string Budget(Job j) => j.EngBudget <= 0 ? "No budget" : j.Eng > j.EngBudget ? "Over budget" : j.EngBudget - j.Eng < 0.15 * j.EngBudget ? "At risk" : "Healthy";
        double Used(Job j) => j.EngBudget > 0 ? j.Eng / j.EngBudget : 0;
        foreach (var j in jobs.Where(j => j.EngBudget > 0 && j.Eng > j.EngBudget))
        {
            _f.Put(p + "over budget, engineering used [r]", j.W1, Used(j));
            _f.Put(p + "over budget, % billed [r]", j.W1, j.Pct);
        }
        var backlog = jobs.Select(j => (j, V: (j.Fee - j.Billed) * j.Fx)).Where(b => Math.Abs(b.V) > 0.004).ToList();
        foreach (var (j, _) in backlog)
        {
            _f.Put(p + "backlog, Fee [$]", j.W1, j.Fee * j.Fx);
            _f.Put(p + "backlog, Billed [$]", j.W1, j.Billed * j.Fx);
            _f.Put(p + "backlog, % billed [r]", j.W1, j.Pct);
        }
        static double Top5(IEnumerable<double> v) { var s = v.ToList(); return s.OrderByDescending(a => a).Take(5).Sum() / s.Sum(); }
        _f.Put(p + "backlog line [$0]", "Total backlog", backlog.Sum(b => b.V));
        _f.Put(p + "backlog line share [%1]", "Top 5 concentration", Top5(backlog.Select(b => b.V)));
        var billed = jobs.Where(j => Math.Abs(j.Billed * j.Fx) > 0.004).ToList();
        foreach (var j in billed)
        {
            _f.Put(p + "billings, Fee [$]", j.W1, j.Fee * j.Fx);
            _f.Put(p + "billings, % billed [r]", j.W1, j.Pct);
        }
        _f.Put(p + "billings line [$0]", "Total billed", billed.Sum(j => j.Billed * j.Fx));
        _f.Put(p + "billings line share [%1]", "Top 5 concentration", Top5(billed.Select(j => j.Billed * j.Fx)));

        var risky = jobs.Where(j => j.Level <= 1).ToList();
        foreach (var j in risky)
        {
            _f.Text(p + "delivery risk, level [n]", j.W1, j.Level == 0 ? "Critical" : "At Risk");
            _f.Text(p + "delivery risk, budget status [n]", j.W1, Budget(j));
            _f.Put(p + "delivery risk, engineering used [r]", j.W1, Used(j));
            _f.Put(p + "delivery risk, engineering hours remaining [h]", j.W1, j.EngBudget - j.Eng);
        }
        _f.One(p + "delivery risk, rows listed [n]", (double)risky.Count);
        _f.Put(p + "delivery risk line [n]", "Critical", (double)risky.Count(j => j.Level == 0));
        _f.Put(p + "delivery risk line [n]", "At Risk", (double)risky.Count(j => j.Level == 1));
        _f.Put(p + "delivery risk line [n]", "Over budget", (double)risky.Count(j => j.Eng > j.EngBudget));

        var burnTable = BurnTable(jobs);   // null while the alert does not fire (the rule is written once, Independent.Prove3.cs)
        foreach (var (name, of) in new (string, Func<Job, double>)[] { ("Hours [h]", j => j.Spent), ("Budget [h]", j => j.Budget), ("% used [r]", j => j.Spent / j.Budget), ("Remaining [h]", j => j.Budget - j.Spent) })
        {
            if (burnTable is null) _f.One(p + "budget burn, " + name, (double?)null);
            else foreach (var j in burnTable) _f.Put(p + "budget burn, " + name, j.W1, of(j));
        }

        var weekly = Weekly(scope);
        foreach (var (day, n) in weekly) _f.Put(p + "critical trend [n]", day.ToString("yyyyMMdd", CultureInfo.InvariantCulture), (double)n[2]);
        _f.One(p + "critical trend, latest as shown [n]", (double)weekly[^1].Counts[2]);
        _f.Declare(p + "critical trend, jobs listed [n]");
        foreach (var j in jobs.Where(j => j.Level == 0)) _f.Put(p + "critical trend, jobs listed [n]", j.W1, 1.0);
        foreach (var (name, v) in new[] { ("invoiced trend", Series("Invoiced trend [$]")), ("AR trend", Series("AR trend [$]")), ("critical trend", weekly.Select(w => (double)w.Counts[2]).ToArray()) })
            foreach (var (part, value) in new[] { ("Min", v.Min()), ("Max", v.Max()), ("Points", v.Length), ("Latest", v[^1]) }) _f.Put(p + "trend lines, lowest, highest and points [$0]", $"{name}/{part}", value);
        double[] Series(string g) => _f.Groups[x + g].OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Value).ToArray();

        // The project rows behind the two trends: invoiced over the last 3 closed months, and open AR today.
        var invoiced = _f.Groups[x + "Invoiced by job, last 3 periods [$]"];
        var owed = jobs.Where(j => Math.Abs(j.Ar * j.Fx) > 0.004).ToDictionary(j => j.W1, j => j.Ar * j.Fx, Ic);
        double In(string w) => invoiced.GetValueOrDefault(w);
        double Ar(string w) => owed.GetValueOrDefault(w);
        static double? Rate(double ar, double inv) => inv > 0.004 ? Shown(ar / inv, 3) : null;
        foreach (var (name, set) in new[] { ("invoiced trend", invoiced.Keys.Union(owed.Keys, Ic).ToList()), ("AR trend", owed.Keys.ToList()) })
        {
            foreach (var w in set)
            {
                _f.Put(p + name + " rows, invoiced [$]", w, In(w));
                _f.Put(p + name + " rows, AR [$]", w, Ar(w));
                _f.Put(p + name + " rows, AR/Invoiced [%1]", w, Rate(Ar(w), In(w)));
                _f.Text(p + name + " rows, Deltek name [n]", w, _master[w].Name.Length > 0 ? _master[w].Name : w);
            }
            var (sumIn, sumAr) = (set.Sum(In), set.Sum(Ar));
            if (name == "invoiced trend")
            {
                _f.Put(p + name + " line [$0]", "Invoiced", sumIn);
                _f.Put(p + name + " line [$0]", "AR outstanding", sumAr);
                _f.Put(p + name + " line [$0]", "High exposure projects", (double)set.Count(w => In(w) > 0.004 && Ar(w) / In(w) >= 0.5));
                _f.Put(p + name + " line share [%1]", "AR/Invoiced", Rate(sumAr, sumIn));
            }
            else
            {
                _f.Put(p + name + " line [$0]", "Outstanding AR", sumAr);
                _f.Put(p + name + " line share [%1]", "AR/Invoiced of these projects", Rate(sumAr, sumIn));
            }
        }
        var old = _ar.Where(a => OpenAr(a) && owed.ContainsKey(a.W1) && DaysOld(a.Age) > 90).GroupBy(a => a.W1, Ic).ToDictionary(g => g.Key, g => Math.Max(0, (double)g.Sum(a => a.Balance * JobFx(a.W1))), Ic);
        var worst = owed.Where(o => o.Value > 0.004).OrderByDescending(o => old.GetValueOrDefault(o.Key)).ThenByDescending(o => o.Value).Select(o => (KeyValuePair<string, double>?)o).FirstOrDefault();   // none: no line on the screen
        _f.Text(p + "top collection risk, job [n]", "", worst is { } job ? _master[job.Key].Name : "");
        _f.Put(p + "top collection risk [$0]", "over 90 days", worst is { } late ? old.GetValueOrDefault(late.Key) : (double?)null);
        _f.Put(p + "top collection risk [$0]", "owing", worst?.Value);
        var none = owed.Where(o => o.Value > 0.004 && In(o.Key) <= 0.004).ToList();
        _f.Put(p + "open AR with no billing in 3 periods [$0]", "projects", (double)none.Count);
        _f.Put(p + "open AR with no billing in 3 periods [$0]", "amount", none.Sum(o => o.Value));
    }

    // ---------------------------------------------------------------- P&L drill lists
    private void Drills()
    {
        var clientOf = _raw.Rows("AR").Where(r => !Blank(r[2])).GroupBy(r => (r[1].Trim().ToUpperInvariant(), r[0].Trim().ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => RawDeltek.Date(r[3]) ?? RawDeltek.Date(r[4]) ?? DateTime.MinValue).ThenByDescending(r => r[2].Trim(), StringComparer.OrdinalIgnoreCase).First()[2].Trim());
        var vendors = _raw.Rows("P2Vendors").Where(r => !Blank(r[1])).GroupBy(r => r[1].Trim(), Ic).ToDictionary(g => g.Key, g => g.First()[2].Trim(), Ic);
        string Party(Line l)
        {
            if (clientOf.TryGetValue((l.Invoice.ToUpperInvariant(), l.W1.ToUpperInvariant()), out var c) && _clientNames.TryGetValue(c, out var client) && client.Length > 0) return client;
            if (vendors.TryGetValue(l.Vendor, out var vendor) && vendor.Length > 0) return vendor;
            if (_names.TryGetValue(l.Emp, out var person) && person.Length > 0) return person;
            return l.Vendor.Length > 0 ? l.Vendor : l.Emp.Length > 0 ? l.Emp : UnlistedParty;
        }
        // One listed row per ledger, document, name, account and type; on the GL also per org and posting run.
        string Listed(Line l, bool byRun) => string.Join("|", l.Src, l.Doc, Party(l), l.Account, l.Type, byRun ? l.Org + "|" + l.Run : "").ToUpperInvariant();
        void List(string p, string key, List<(Line L, decimal Amount)> rows, bool byRun)
        {
            _f.Put(p + "total [$]", key, rows.Sum(r => r.Amount));
            _f.Put(p + "entries [n]", key, (double)rows.Count);
            _f.Put(p + "rows listed [n]", key, (double)rows.Select(r => Listed(r.L, byRun)).Distinct().Count());
            foreach (var g in rows.GroupBy(r => $"{key}/{r.L.Src}/{Prove2Raw.Clean(r.L.Doc)}/{r.L.Account}/{r.L.Type}", Ic))
            {
                _f.Put(p + "by document [$]", g.Key, g.Sum(r => r.Amount));
                _f.Put(p + "latest date [n]", g.Key, Ymd(g.Max(r => r.L.Date)));   // row 10574: the Date column of the list
                foreach (var who in g.Select(r => Party(r.L)).Distinct(Ic)) _f.Text(p + "counterparty [n]", g.Key, Prove2Raw.Clean(who));
            }
        }
        var (_, to) = BilledRange(_today);
        var months = new[] { P(to), AddMonths(P(to), -1) };
        foreach (var org in new[] { "CAD", "USA", "BCC", "" })
        {
            var p = $"3 Billed P&L / {(org.Length == 0 ? "All orgs" : org)} / drill ";
            bool InOrg(string o) => org.Length == 0 ? o.ToUpperInvariant() is "CAD" or "USA" or "BCC" : o.Equals(org, StringComparison.OrdinalIgnoreCase);
            string? Section(Line l) => l.Src == "AR" && l.Type == "IN" && RevenueAccounts.Contains(l.A4) ? "Revenue"
                : l.NotInGl || l.A4.Length != 4 ? null
                : l.A4 is "8200" or "8300" || (l.A4[0] is '5' or '6' or '7' && l.A4 is not ("7290" or "7970")) ? "Expenses"
                : l.A4 == "7970" || l.A4[0] == '8' ? "Other Income" : null;
            foreach (var g in _lines.Where(l => months.Contains(l.Period) && InOrg(l.Org)).Select(l => (L: l, S: Section(l))).Where(x => x.S != null).GroupBy(x => $"{x.S}/{x.L.Account}/{x.L.Period}", Ic))
                List(p, g.Key, g.Select(x => (x.L, x.L.Amount * (x.S == "Expenses" ? 1 : -1) * (org.Length == 0 ? Fx(x.L.Org, x.L.Period) : 1m))).ToList(), false);
        }

        static string Pad(string a) => a.Trim().PadLeft(13, '0');
        var shown = _raw.Rows("GLParentHeading").Where(r => RawDeltek.Int(r[0]) == 1500).Select(r => r[1]).ToHashSet();
        var groups = _raw.Rows("GLParentDetail").Where(r => RawDeltek.Int(r[0]) == 1500 && shown.Contains(r[1])).Select(r => r[2]).Distinct().ToList();
        var ranges = _raw.Rows("GLGroupDetail").Where(r => RawDeltek.Int(r[0]) == 1500).ToLookup(r => r[1], r => (From: Pad(r[2]), To: Pad(r[3])));
        bool Holds(string group, string account) => ranges[group].Any(r => string.CompareOrdinal(Pad(account), r.From) >= 0 && string.CompareOrdinal(Pad(account), r.To) <= 0);
        var kinds = _raw.Rows("GLParentGroup").GroupBy(r => r[1].Trim()).ToDictionary(g => g.Key, g => RawDeltek.Int(g.First()[2]));
        var running = new[] { AddMonths(P(_today), -1), P(_today) };
        foreach (var org in new[] { "CAD", "USA", "" })
        {
            var q = $"3 GL P&L / {(org.Length == 0 ? "All orgs" : org)} / ";
            var p = q + "drill ";
            bool InOrg(string o) => org.Length == 0 || o.Equals(org, StringComparison.OrdinalIgnoreCase);
            decimal Rate(string o, int period) => org.Length == 0 ? Fx(o, period) : 1m;   // each month at the rate of its own year (P7: December at January's rate)
            // A statement line holds its account ranges (over all orgs without the dividend); an account on no line, and the dividend, are lines of their own.
            IEnumerable<string> LinesOf(string account)
            {
                if (IsDividend(account)) yield return "-4500";
                if (org.Length == 0 && IsDividend(account)) yield break;
                var on = groups.Where(g => Holds(g, account)).ToList();
                foreach (var g in on) yield return g;
                if (on.Count == 0 && !IsDividend(account) && account.Length >= 4 && account[0] is >= '4' and <= '9' && account[..4].All(char.IsDigit)) yield return "-" + account[..4];
            }
            var posted = _gl.Where(g => running.Contains(g.Period) && InOrg(g.Org)).SelectMany(g => LinesOf(g.Account).Select(l => (Key: $"{l}/{g.Period}", Amount: -g.Amount * Rate(g.Org, g.Period)))).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            var ties = new List<(string, IReadOnlyList<(int, decimal)>, decimal)>();
            foreach (var g in _lines.Where(l => running.Contains(l.Period) && !l.NotInGl && InOrg(l.Org)).SelectMany(l => LinesOf(l.Account).Select(k => (Key: $"{k}/{l.Period}", L: l))).GroupBy(x => x.Key))
            {
                var rows = g.Select(x => (x.L, -x.L.Amount * Rate(x.L.Org, x.L.Period))).ToList();
                List(p, g.Key, rows, true);
                _f.Put(p + "posted line [$]", g.Key, posted.GetValueOrDefault(g.Key));
                _f.Put(p + "not yet posted [$]", g.Key, NotYetPosted(rows.Select(r => (int.TryParse(r.L.Run, out var its) ? its : 0, r.Item2)).ToList(), posted.GetValueOrDefault(g.Key)));
                // Row 10574: how many of the listed rows are marked as not yet posted.
                _f.Put(p + "not yet posted, entries [n]", g.Key, (double)LaterEntries(rows.Select(r => (Listed(r.L, true), int.TryParse(r.L.Run, out var run) ? run : 0, r.Item2)).ToList(), posted.GetValueOrDefault(g.Key)));
                ties.Add((g.Key, rows.Select(r => (int.TryParse(r.L.Run, out var run) ? run : 0, r.Item2)).ToList(), posted.GetValueOrDefault(g.Key)));
            }
            Ties(_f, p, ties.Concat(PostedOnly(posted, ties.Select(t => t.Item1))));

            var last = _f.Groups[q + "lines by month [$]"].Keys.Select(k => k[(k.LastIndexOf('/') + 1)..]).Max()!;
            int Kind(string section) => section.StartsWith("Revenue on no", StringComparison.Ordinal) ? 4 : section.StartsWith("Expenses on no", StringComparison.Ordinal) ? 5 : kinds.GetValueOrDefault(section);
            var current = _f.Groups[q + "lines by month [$]"].Where(r => r.Key.EndsWith("/" + last, StringComparison.Ordinal)).Select(r => (Kind: Kind(r.Key.Split('/')[0]), r.Value)).ToList();
            foreach (var (name, of) in new[] { ("Total Revenue", new[] { 4, 8 }), ("Total Expenses", new[] { 5, 6, 7 }), ("Net Income", new[] { 4, 5, 6, 7, 8 }) })
            {
                _f.Put(p + "contributing lines listed [n]", name, (double)current.Count(c => of.Contains(c.Kind)));
                _f.Put(p + "contributing lines, Current [$]", name, current.Where(c => of.Contains(c.Kind)).Sum(c => c.Value));
            }
        }
    }

    // ---------------------------------------------------------------- Staff Utilization: the calendar, the weeks of one job
    private void Calendar()
    {
        const string p = "8 Staff Utilization / calendar / ", q = "8 Staff hours detail / 12 weeks / ";
        var rows = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date > _today.AddDays(-365) && d.Date <= _today).ToLookup(t => t.Emp, Ic);
        var from = _today.AddDays(-83);
        static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        var mondays = Enumerable.Range(0, 14).Select(i => Monday(from).AddDays(7 * i)).Where(m => m <= _today).ToList();
        foreach (var id in _company.Where(c => c.Value.Active).Select(c => c.Key))
        {
            foreach (var day in rows[id].GroupBy(t => t.Date!.Value.Date))
            {
                var jobs = day.GroupBy(t => t.W1, Ic).Select(g => (Job: g.Key, Hours: g.Sum(t => t.Hours), Billable: g.Where(BillableTime).Sum(t => t.Hours))).Where(j => Math.Abs(j.Hours) >= 0.005 || Math.Abs(j.Billable) >= 0.005).ToList();
                if (jobs.Count == 0) continue;
                var k = $"{id}/{day.Key:yyyyMMdd}";
                var (hours, billable) = (jobs.Sum(j => j.Hours), jobs.Sum(j => j.Billable));
                _f.Put(p + "day hours [h]", k, hours);
                _f.Put(p + "day billable % [r]", k, hours > 0 ? billable / hours : (double?)null);   // D44 (23 Dec): the share as it is, as on Staff Utilization; the old rule held it to 0-100%
                _f.Put(p + "day billable hours [h]", k, billable);
                _f.Put(p + "day jobs behind '+N more' [n]", k, (double)Math.Max(0, jobs.Count - 5));
                foreach (var j in jobs) { _f.Put(p + "day hours by job [h]", k + "/" + j.Job, j.Hours); _f.Put(p + "day job is overhead [n]", k + "/" + j.Job, Math.Abs(j.Billable) < 0.005 ? 1.0 : 0.0); }
            }
            _f.Put(q + "weeks listed [n]", id, (double)mondays.Count);
            foreach (var g in rows[id].Where(t => t.Date!.Value.Date >= from).GroupBy(t => t.W1, Ic).Where(g => Math.Abs(g.Sum(t => t.Hours)) >= 0.005))
            {
                var k = $"{id}/{g.Key}";
                var name = _master.GetValueOrDefault(g.Key)?.Name ?? "";
                _f.Text(q + "job Name [n]", k, name.Length > 0 ? name : g.Key);
                _f.Text(q + "job Phase [n]", k, Field(g.Key, 3));
                _f.Put(q + "job Total [h]", k, g.Sum(t => t.Hours));
                foreach (var m in mondays)
                {
                    var week = g.Where(t => Monday(t.Date!.Value) == m).ToList();
                    _f.Put(q + "one job's weeks, Regular [h]", $"{k}/{m:yyyy-MM-dd}", week.Sum(t => t.Reg));
                    _f.Put(q + "one job's weeks, Overtime [h]", $"{k}/{m:yyyy-MM-dd}", week.Sum(t => t.Ot));
                    _f.Put(q + "one job's weeks, Total [h]", $"{k}/{m:yyyy-MM-dd}", week.Sum(t => t.Hours));
                }
            }
        }
    }

    // ---------------------------------------------------------------- Workload Meeting
    private Dictionary<string, int>? _priorities;
    /// <summary>The latest meeting's priorities: by meeting date, then by when it was made.</summary>
    private Dictionary<string, int> Priorities
    {
        get
        {
            if (_priorities is not null) return _priorities;
            var latest = _raw.Rows("P2Meetings").OrderByDescending(r => r[1], StringComparer.Ordinal).ThenByDescending(r => r[2], StringComparer.Ordinal).First()[0];
            return _priorities = _raw.Rows("P2MeetingJobs").Where(r => r[0] == latest).ToDictionary(r => r[1].Trim(), r => RawDeltek.Int(r[2]), Ic);
        }
    }

    private Dictionary<string, (DateTime Date, string What)>? _next;
    private Dictionary<string, int> _past = new(Ic);
    private Dictionary<string, (DateTime Date, string What)> Next
    {
        get
        {
            if (_next is not null) return _next;
            var open = _raw.Rows("P2Deadlines").Where(r => !Blank(r[0]) && r[1].Length > 0 && r[2].Length == 0).Select(r => (W: r[0].Trim(), Date: RawDeltek.Date(r[1])!.Value, Issue: r[3].Trim(), Remarks: r[4].Trim())).ToList();
            _past = open.Where(d => d.Date.Date < _today && d.Date.Date >= _today.AddDays(-365)).GroupBy(d => d.W, Ic).ToDictionary(g => g.Key, g => g.Count(), Ic);
            return _next = open.Where(d => d.Date.Date >= _today).GroupBy(d => d.W, Ic).ToDictionary(g => g.Key, g =>
            {
                var d = g.OrderBy(x => x.Date).ThenBy(x => x.Issue, Ic).First();
                return (d.Date, string.Join(" - ", new[] { d.Issue, d.Remarks }.Where(s => s.Length > 0)));
            }, Ic);
        }
    }

    private void Meeting(string scope, List<Job> jobs)
    {
        var w = $"8 Workload Meeting / {scope} / ";
        Rates(w + "budget rates, KOR settings [$]", "Eng", "Draft", "Combined", "Target $/hr");
        string Pm(Job j) => PersonName(j.M.Pm).Length > 0 ? PersonName(j.M.Pm) : "(No PM)";
        foreach (var g in jobs.GroupBy(Pm, Ic))
        {
            var set = g.Where(j => Priorities.GetValueOrDefault(j.W1) is >= 1 and <= 5).ToList();
            _f.Put(w + "PM group prioritised jobs [n]", g.Key, (double)set.Count);
            _f.Put(w + "PM group prioritised fee [$]", g.Key, set.Sum(j => j.Fee * j.Fx));
            _f.Put(w + "PM group prioritised unbilled [$]", g.Key, set.Sum(j => (j.Fee - j.Billed) * j.Fx));
        }
        foreach (var j in jobs)
        {
            var k = j.W1;
            var original = (j.PublishedFee - j.ExtraFee) * j.Fx;
            var next = Next.TryGetValue(k, out var n) ? n : ((DateTime Date, string What)?)null;
            _f.Put(w + "job % of Orig [r]", k, original > 0.004 ? j.Billed * j.Fx / original : (double?)null);
            _f.Put(w + "job Next Due date [n]", k, Ymd(next?.Date));
            _f.Text(w + "job Next Due deliverable [n]", k, next?.What);
            _f.Put(w + "job past, not completed [n]", k, (double)_past.GetValueOrDefault(k));
            _f.Put(w + "job Priority [n]", k, (double)Priorities.GetValueOrDefault(k));
            _f.Text(w + "job Phase [n]", k, Field(k, 3));
            _f.Text(w + "job CAD/Revit [n]", k, Field(k, 6).ToUpperInvariant() switch { "RV" => "Revit", _ => Field(k, 6) });
            _f.Text(w + "job Drafting Mgr [n]", k, PersonName(j.Dm));
            foreach (var (name, hours, budget) in new[] { ("Eng", j.Eng, j.EngBudget), ("Draft", j.Draft, j.DraftBudget) })
            {
                _f.Put(w + $"job {name} hours [h]", k, hours);
                _f.Put(w + $"job {name} budget [h]", k, budget);
                _f.Put(w + $"job {name} % [r]", k, budget > 0 ? hours / budget : (double?)null);
                _f.Put(w + $"job {name} remaining [h]", k, budget > 0 ? budget - hours : (double?)null);
            }
            _f.Put(w + "job Insp hours [h]", k, j.Insp);
            _f.Put(w + "job # Insp [n]", k, (double)j.InspDays);
            _f.Put(w + "job # Insp last month [n]", k, (double)j.InspLastMonth);
        }
        foreach (var g in jobs.GroupBy(j => PersonName(j.Dm).Length > 0 ? PersonName(j.Dm) : "(No drafting manager)", Ic))
        {
            _f.Put(w + "drafting manager group jobs [n]", g.Key, (double)g.Count());
            _f.Put(w + "drafting manager group fee [$]", g.Key, g.Sum(j => j.Fee * j.Fx));
        }
        // "Who booked drafting hours in the last 4 weeks": the 28 days ending today, as the staff screens count 4 weeks.
        var drafters = _time.Where(t => !t.Rejected && t.Code == 20 && t.Date > _today.AddDays(-28) && t.Date <= _today).GroupBy(t => (W: t.W1.ToUpperInvariant(), E: t.Emp.ToUpperInvariant()))
            .Where(g => g.Sum(t => t.Hours) > 0).Select(g => (g.Key.W, Name: PersonName(g.First().Emp))).Distinct().ToLookup(x => x.W, x => x.Name, Ic);
        foreach (var g in drafters) foreach (var name in g) _f.Text(w + "drafters of the last 4 weeks [n]", g.Key, name);
        foreach (var g in jobs.SelectMany(j => drafters[j.W1].DefaultIfEmpty("(No drafting hours in 4 weeks)").Select(name => (name, j))).GroupBy(x => x.name, Ic))
        {
            _f.Put(w + "drafter group jobs [n]", g.Key, (double)g.Count());
            _f.Put(w + "drafter group unbilled [$]", g.Key, g.Sum(x => (x.j.Fee - x.j.Billed) * x.j.Fx));
        }
    }

    private void TopList()
    {
        const string t = "8 Workload Meeting / top list / ";
        var set = Priorities.Where(j => j.Value is >= 1 and <= 5).ToList();
        foreach (var g in set.GroupBy(j => j.Value)) _f.Put(t + "jobs at each priority [n]", "P" + g.Key, (double)g.Count());
        foreach (var (job, _) in set)
        {
            var m = _master.GetValueOrDefault(job);
            _f.Text(t + "job name [n]", job, m is null || m.Name.Length == 0 ? job : m.Name);
            _f.Text(t + "job PM [n]", job, m is null ? "" : PersonName(m.Pm));
            _f.Text(t + "job drafting manager [n]", job, PersonName(_extra.GetValueOrDefault(job)?.Dm ?? ""));
        }
        _f.Declare(t + "due in the window, date [n]");
        foreach (var weeks in new[] { 2, 3, 4, 6 })
        {
            var end = _today.AddDays(7 * weeks);
            foreach (var (job, _) in set.Where(j => Next.TryGetValue(j.Key, out var d) && d.Date.Date <= end)) _f.Put(t + "due in the window, date [n]", $"{weeks} weeks/{job}", Ymd(Next[job].Date));
            _f.Put(t + "due later [n]", $"{weeks} weeks", (double)set.Count(j => Next.TryGetValue(j.Key, out var d) && d.Date.Date > end));
        }
        var none = set.Where(j => !Next.ContainsKey(j.Key)).ToList();
        _f.One(t + "no deadline, count as shown [n]", (double)none.Count);
        foreach (var (job, _) in none) _f.Put(t + "no deadline, jobs [n]", job, 1.0);
    }

    // ---------------------------------------------------------------- Inspections
    /// <summary>The calendar day in BC of a UTC moment. BC has kept summer time (UTC-7) all year since 1 November 2026.</summary>
    private static DateTime BcDay(DateTime utc)
        => (utc >= new DateTime(2026, 11, 1, 9, 0, 0) ? utc.AddHours(-7) : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"))).Date;

    private void Inspections()
    {
        const string p = "8 Inspections / default range / ";
        var from = new DateTime(2026, 6, 1);   // the range the window opens on
        static string Job(string w1) { var t = w1.Trim(); return t.Length > 5 ? t[..5].Trim() : t; }
        bool In(DateTime d) => d >= from && d <= _today;
        var booked = _raw.Rows("P2Bookings").Where(r => r[0].Length > 0 && r[1].Length > 0 && r[2].Length > 0 && !r[1].Trim().Equals("Cancelled", StringComparison.OrdinalIgnoreCase) && !r[0].StartsWith("TEST", StringComparison.OrdinalIgnoreCase))
            .Select(r => (Job: Job(r[0]), Day: BcDay(RawDeltek.Date(r[2])!.Value))).Where(b => In(b.Day)).ToList();
        var ever = _slips.Where(t => t.Code == 40 && t.Hours > 0 && t.Date is DateTime d && d.Date <= _today).Select(t => (Job: Job(t.W1), Day: t.Date!.Value.Date)).Distinct().ToList();
        var charged = ever.Where(d => In(d.Day)).ToList();
        static DateTime Month(DateTime d) => new(d.Year, d.Month, 1);
        var listed = _raw.Rows("P2ReportLists").Where(r => r[1] == "1").Select(r => Regex.Match(r[0], @"_(\d\d)-(\d{4})\.csv$")).Where(m => m.Success)
            .Select(m => new DateTime(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 1).AddMonths(-1)).ToHashSet();
        var reports = _raw.Rows("P2Reports").Where(r => !r[4].Trim().Equals("True", StringComparison.OrdinalIgnoreCase) && (Blank(r[3]) || r[3].Trim().Equals("Moved", StringComparison.OrdinalIgnoreCase)) && r[2].Trim().EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            .Select(r => (Day: Regex.Match(r[2], @"\d{4}-\d{2}-\d{2}"), Job: Regex.Match(r[2], @"^\s*(\d{5})") is { Success: true } a ? a : Regex.Match(r[1], @"^\s*(\d{5})")))
            .Where(r => r.Day.Success && r.Job.Success && DateTime.TryParseExact(r.Day.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .Select(r => (Job: r.Job.Groups[1].Value, Day: DateTime.ParseExact(r.Day.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture))).Where(r => In(r.Day) && listed.Contains(Month(r.Day))).ToList();
        _f.One(p + "Bookings [n]", (double)booked.Count);
        _f.One(p + "Days charged [n]", (double)charged.Count);
        _f.One(p + "Reports [n]", (double)reports.Count);
        _f.One(p + "Bookings on a day already booked [n]", (double)(booked.Count - booked.Distinct().Count()));
        for (var m = from; m <= _today; m = m.AddMonths(1))
        {
            var k = m.ToString("yyyyMM", CultureInfo.InvariantCulture);
            _f.Put(p + "month Bookings [n]", k, (double)booked.Count(b => Month(b.Day) == m));
            _f.Put(p + "month Days charged [n]", k, (double)charged.Count(b => Month(b.Day) == m));
            _f.Put(p + "month Reports [n]", k, listed.Contains(m) ? reports.Count(b => Month(b.Day) == m) : (double?)null);
        }
        var included = _raw.Rows("P2Custom").Where(r => Blank(r[1])).GroupBy(r => Job(r[0]), Ic).ToDictionary(g => g.Key, g => g.Select(r => RawDeltek.Num(r[7])).ToList(), Ic);
        var names = _elements.Where(e => e.W2.Length == 0).GroupBy(e => Job(e.W1), Ic).ToDictionary(g => g.Key, g => g.Select(e => e.Name).Max(StringComparer.OrdinalIgnoreCase) ?? "", Ic);
        int overCount = 0, flagged = 0;
        foreach (var job in booked.Concat(charged).Concat(reports).Select(b => b.Job).Distinct(Ic))
        {
            var (b, d) = (booked.Count(x => Ic.Equals(x.Job, job)), charged.Count(x => Ic.Equals(x.Job, job)));
            var used = ever.Count(x => Ic.Equals(x.Job, job));
            var fee = included.GetValueOrDefault(job) ?? new();
            var limit = fee.Any(v => v >= 99999) ? 99999m : fee.Where(v => v > 0).Sum();
            var over = limit is > 0 and < 99999 && used > limit;
            var flags = new List<string>();
            if (job == "99999" && d > 0) flags.Add("Charged to 99999");
            else if (d > 0 && b == 0) flags.Add("Never booked");
            else if (b - d > 2) flags.Add("More bookings than days");
            else if (d - b > 2) flags.Add("More days than bookings");
            if (over) { flags.Add("Over allowance"); overCount++; }
            if (flags.Count > 0) flagged++;
            _f.Text(p + "project Name [n]", job, names.GetValueOrDefault(job));
            _f.Put(p + "project Bookings [n]", job, (double)b);
            _f.Put(p + "project Days charged [n]", job, (double)d);
            _f.Put(p + "project Reports [n]", job, (double)reports.Count(x => Ic.Equals(x.Job, job)));
            _f.Put(p + "project Gap [n]", job, (double)(b - d));
            _f.Put(p + "project Included [h]", job, limit);
            _f.Put(p + "project Used to date [n]", job, (double)used);
            _f.Put(p + "project Left [h]", job, limit is > 0 and < 99999 ? limit - used : (decimal?)null);
            _f.Text(p + "project Flag [n]", job, string.Join("; ", flags));
        }
        _f.One(p + "Jobs over their allowance [n]", (double)overCount);
        _f.One(p + "Projects flagged [n]", (double)flagged);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>What in Deltek itself looks wrong and moves a shown figure (for Daler to correct in Deltek), and the measured size of the
/// known open point on "invoiced but not yet posted". Prints; decides nothing. Each line gives its count and amount.</summary>
internal sealed partial class Independent
{
    private static string M(decimal v) => v.ToString("#,0.00", CultureInfo.InvariantCulture);
    private static string M(double v) => v.ToString("#,0.00", CultureInfo.InvariantCulture);

    internal IReadOnlyList<string> DataQuality()
    {
        var o = new List<string>(_notes.Select(n => "CHECK " + n));
        void Say(string what, IEnumerable<string>? each = null, int show = 40)
        {
            o.Add("QUALITY " + what);
            var list = each?.ToList() ?? new();
            o.AddRange(list.Take(show).Select(e => "    " + e));
            if (list.Count > show) o.Add($"    and {list.Count - show} more");
        }
        if (_oddCodes.Count > 0) Say($"timesheet lines on a labour code that is none of the eight: {_oddCodes.Values.Sum()}", _oddCodes.OrderByDescending(c => c.Value).Select(c => $"code \"{c.Key}\": {c.Value} lines"));
        var open = _ar.Where(OpenAr).ToList();
        Say($"open invoices with no due date: {open.Count(a => a.Due is null)} of {open.Count} AR lines, {M(open.Where(a => a.Due is null).Sum(a => a.Balance * JobFx(a.W1)))} of {M(open.Sum(a => a.Balance * JobFx(a.W1)))} CAD (age is then counted from the invoice date)");
        Say($"open invoice lines with no client: {open.Count(a => a.Client.Length == 0)}; with no invoice date: {open.Count(a => a.Issued is null)}; dated in the future: {open.Count(a => a.Issued > _today)}");
        var credits = open.GroupBy(a => a.W1 + "/" + a.Invoice, Ic).Select(g => (g.Key, V: g.Sum(a => a.Balance * JobFx(a.W1)), D: g.Min(a => a.Issued))).Where(g => g.V < -0.004m).OrderBy(g => g.V).ToList();
        Say($"open invoices in credit: {credits.Count}, {M(credits.Sum(c => c.V))} CAD", credits.Select(c => $"{c.Key} {M(c.V)} dated {c.D:yyyy-MM-dd}"));
        var old = open.GroupBy(a => a.W1 + "/" + a.Invoice, Ic).Select(g => (g.Key, V: g.Sum(a => a.Balance * JobFx(a.W1)), D: g.Max(a => a.Issued))).Where(g => g.V > 0.004m && DaysOld(g.D) > 365).OrderByDescending(g => g.V).ToList();
        Say($"open invoices more than a year old: {old.Count}, {M(old.Sum(c => c.V))} CAD", old.Select(c => $"{c.Key} {M(c.V)} dated {c.D:yyyy-MM-dd}"), 15);
        var notClient = open.Where(a => !_master.TryGetValue(a.W1, out _) || !ClientJob(a.W1)).GroupBy(a => a.W1, Ic).ToList();
        Say($"open invoices on numbers that are not client jobs (in AR Outstanding, not in Clients): {notClient.Count} numbers, {M(notClient.Sum(g => g.Sum(a => a.Balance * JobFx(a.W1))))} CAD", notClient.Select(g => $"{g.Key} {M(g.Sum(a => a.Balance))}"));

        var active = Jobs.Values.Where(j => j.M.Active).ToList();
        var shells = active.Where(j => j.M.Principal.Length == 0 || j.M.Pm.Length == 0).ToList();
        Say($"active jobs with no partner or no project manager: {shells.Count} of {active.Count}; of these with a fee, billing or hours: {shells.Count(j => j.Fee != 0 || j.Billed != 0 || j.AllCodes != 0)}", shells.Where(j => j.Fee != 0 || j.Billed != 0 || j.AllCodes != 0).Select(j => $"{j.W1} {j.M.Name}: fee {M(j.Fee)}, billed {M(j.Billed)}, hours {j.AllCodes:N1}"));
        var noFee = active.Where(j => j.PublishedFee <= 0 && j.Spent > 0).OrderByDescending(j => j.Spent).ToList();
        Say($"active jobs with engineering or drafting hours and no fee (no budget, not rated): {noFee.Count}, {noFee.Sum(j => j.Spent):N1} h", noFee.Select(j => $"{j.W1} {j.M.Name}: {j.Spent:N1} h, billed {M(j.Billed)}, hot list {(j.Hot ? "yes" : "no")}"), 25);
        var emptyJobs = active.Where(j => j.PublishedFee == 0 && j.Billed == 0 && j.AllCodes == 0).ToList();
        Say($"active jobs with no fee, no billing and no hours: {emptyJobs.Count} of {active.Count} (they raise only the count of active projects)");
        var over = active.Where(j => j.PublishedFee > 0 && j.Billed > j.PublishedFee + 0.5).OrderByDescending(j => (j.Billed - j.PublishedFee) * j.Fx).ToList();
        Say($"active jobs billed above their fee (the excess is part of their total fee): {over.Count}, {M(over.Sum(j => (j.Billed - j.PublishedFee) * j.Fx))} CAD", over.Select(j => $"{j.W1} {j.M.Name}: fee {M(j.PublishedFee)}, billed {M(j.Billed)}, over by {M(j.Billed - j.PublishedFee)}"), 15);
        var lastWork = _time.Where(t => !t.Rejected && t.Hours != 0 && t.Date <= _today).GroupBy(t => t.W1, Ic).ToDictionary(g => g.Key, g => g.Max(t => t.Date), Ic);
        var lastBill = Invoices.GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Max(e => e.Date), Ic);
        var stale = active.Where(j => j.Fee - j.Billed > 0.5 && !(lastWork.GetValueOrDefault(j.W1) > _today.AddMonths(-24)) && !(lastBill.GetValueOrDefault(j.W1) > _today.AddMonths(-24)) && !(j.M.Open > _today.AddMonths(-24))).OrderByDescending(j => (j.Fee - j.Billed) * j.Fx).ToList();
        Say($"active jobs with unbilled fee but no time, invoice or opening in 24 months (they are in Backlog): {stale.Count}, {M(stale.Sum(j => (j.Fee - j.Billed) * j.Fx))} CAD", stale.Select(j => $"{j.W1} {j.M.Name}: unbilled {M(j.Fee - j.Billed)}, last time {lastWork.GetValueOrDefault(j.W1):yyyy-MM-dd}, last invoice {lastBill.GetValueOrDefault(j.W1):yyyy-MM-dd}"), 20);

        var later = _time.Where(t => t.Date > _today).ToList();
        Say($"timesheet lines dated after today: {later.Count}, {later.Sum(t => t.Hours):N1} h, {later.Where(t => ClientJob(t.W1)).Sum(t => t.Hours):N1} h of it on client jobs", later.Where(t => t.Hours != 0).Select(t => $"{t.Emp} {t.W1} {t.Date:yyyy-MM-dd} {t.Hours:N1} h"));
        var bigDays = _time.Where(t => !t.Rejected && t.Date > _today.AddMonths(-24)).GroupBy(t => (t.Emp, t.Date)).Where(g => g.Sum(t => t.Hours) > 24).ToList();
        Say($"days with more than 24 hours booked by one person, last 24 months: {bigDays.Count}", bigDays.Select(g => $"{g.Key.Emp} {g.Key.Date:yyyy-MM-dd} {g.Sum(t => t.Hours):N1} h"));
        var noRate = _time.Where(t => !t.Rejected && t.Date <= _today && BillableTime(t) && !t.Emp.StartsWith("P", StringComparison.OrdinalIgnoreCase) && !(_company.TryGetValue(t.Emp, out var c) && c.Cost > 0)).GroupBy(t => t.Emp, Ic).Where(g => g.Sum(t => t.Hours) > 0).ToList();
        Say($"people with billable hours and no cost rate (their time costs nothing in Analytics): {noRate.Count}", noRate.Select(g => $"{g.Key} {PersonName(g.Key)} {g.Sum(t => t.Hours):N1} h"));

        var orgs = Invoices.Where(e => e.Period / 100 >= _today.Year - 1 && _master.TryGetValue(e.W1, out var m) && !m.Org.Equals(e.Org, StringComparison.OrdinalIgnoreCase)).GroupBy(e => e.W1, Ic).ToList();
        Say($"jobs invoiced in {_today.Year - 1} or {_today.Year} under another org than the job's own: {orgs.Count}, {M(orgs.Sum(g => g.Sum(e => -e.Amount)))}", orgs.Select(g => $"{g.Key} job {_master[g.Key].Org}, ledger {string.Join("/", g.Select(e => e.Org).Distinct())}: {M(g.Sum(e => -e.Amount))}"));
        var twins = Invoices.Where(e => e.Period / 100 >= _today.Year - 1).GroupBy(e => (W: e.W1.ToUpperInvariant(), e.Doc)).Select(g => (g.Key.W, g.Key.Doc, V: g.Sum(e => -e.Amount), D: g.Max(e => e.Date)?.Date)).Where(g => Math.Abs(g.V) > 0.004m)
            .GroupBy(g => (g.W, g.D, g.V)).Where(g => g.Count() > 1 && g.Key.V > 0).ToList();
        Say($"pairs of invoices on one job with the same date and amount, {_today.Year - 1} and {_today.Year}: {twins.Count}, {M(twins.Sum(g => g.Key.V * (g.Count() - 1)))} would be repeated", twins.Select(g => $"{g.Key.W} {g.Key.D:yyyy-MM-dd} {M(g.Key.V)}: {string.Join(", ", g.Select(x => x.Doc))}"));
        var reversed = Invoices.Where(e => e.Period / 100 == _today.Year).GroupBy(e => (W: e.W1.ToUpperInvariant(), e.Doc)).Select(g => (g.Key.W, g.Key.Doc, V: g.Sum(e => -e.Amount))).Where(g => g.V < -0.004m).OrderBy(g => g.V).ToList();
        Say($"credit notes issued in {_today.Year}: {reversed.Count}, {M(reversed.Sum(r => r.V))}", reversed.Select(r => $"{r.W} {r.Doc} {M(r.V)}"), 20);

        var fallback = _postings.Where(p => ClientJob(p.W1) && (p.BilledFee ?? 0) == 0 && p.Revenue != 0).ToList();
        Say($"posted months where BilledFee is 0 and Revenue stands in for it: {fallback.Count} lines, {M(fallback.Sum(p => p.Revenue * JobFx(p.W1)))} CAD; on active jobs {M(fallback.Where(p => Jobs[p.W1].M.Active).Sum(p => p.Revenue * JobFx(p.W1)))}");
        var noOpen = active.Count(j => j.M.Open is null);
        Say($"active jobs with no open date: {noOpen} of {active.Count}; with no client on the job or an invoice: {active.Count(j => ClientOf[j.W1].Length == 0)}; with no drafting manager and drafting hours: {active.Count(j => j.Dm.Length == 0 && j.Draft > 0)}");
        var allNoClient = Jobs.Values.Where(j => ClientOf[j.W1].Length == 0).ToList();
        Say($"all jobs with no client anywhere (shown as \"(unknown)\" on Clients): {allNoClient.Count} of {Jobs.Count}, fee {M(allNoClient.Sum(j => j.Fee * j.Fx))} CAD, billed {M(allNoClient.Sum(j => j.Billed * j.Fx))} CAD");
        Say("fee basis: active jobs with no fee anywhere that have billed (all hourly): " + active.Count(j => j.PublishedFee == 0 && j.Billed > 0) + $", {M(active.Where(j => j.PublishedFee == 0 && j.Billed > 0).Sum(j => j.Billed * j.Fx))} CAD; hot list {M(active.Where(j => j.Hot && j.PublishedFee == 0 && j.Billed > 0).Sum(j => j.Billed * j.Fx))} CAD; all jobs {Jobs.Values.Count(j => j.PublishedFee == 0 && j.Billed > 0)}, {M(Jobs.Values.Where(j => j.PublishedFee == 0 && j.Billed > 0).Sum(j => j.Billed * j.Fx))} CAD");
        o.AddRange(Ledgers());
        o.AddRange(OpenPoint());
        return o;
    }

    /// <summary>Second routes to the same totals: ledgers against the general ledger summary, Deltek's Billed column against the invoices.</summary>
    private List<string> Ledgers()
    {
        var o = new List<string>();
        var year = _today.Year;
        static bool Cost(string a) => a.Length >= 4 && (a[0] is '5' or '6' or '7' || a[..4] is "8200" or "8300") && a[..4] is not ("7290" or "7970");
        foreach (var org in new[] { "CAD", "USA" })
        {
            var mine = _ledger.Where(e => e.Period / 100 == year && e.Org == org && Cost(e.Account)).ToList();
            var gl = _gl.Where(g => g.Period / 100 == year && g.Org == org && Cost(g.Account)).Sum(g => g.Amount);
            o.Add($"CONTROL expenses {year} {org}: GL {M(gl)}; AP+EX+Misc (the screen) {M(mine.Where(e => e.Ledger != "LedgerAR").Sum(e => e.Amount))}; all four ledgers {M(mine.Sum(e => e.Amount))}; all four, lines marked not-for-GL left out {M(mine.Where(e => !e.NotInGl).Sum(e => e.Amount))}; marked lines {mine.Count(e => e.NotInGl)}");
        }
        o.Add($"CONTROL lines marked not-for-GL {year}, by ledger, type and org: " + string.Join("; ", _ledger.Where(e => e.NotInGl && e.Period / 100 == year).GroupBy(e => (e.Ledger, e.Type, e.Org)).Select(g => $"{g.Key.Ledger} {g.Key.Type} [{g.Key.Org}] {g.Count()} {M(g.Sum(e => e.Amount))}")));
        o.Add($"CONTROL invoices {year} marked not-for-GL: {M(Invoices.Where(e => e.NotInGl && e.Period / 100 == year).Sum(e => -e.Amount))}");
        var inv = Invoices.Where(e => ClientJob(e.W1) && e.Period >= 202201).GroupBy(e => e.Period).ToDictionary(g => g.Key, g => g.Sum(e => -e.Amount * JobFx(e.W1)));
        var col = _postings.Where(p => ClientJob(p.W1) && IsMonth(p.Period, out var m) && m >= 202201).GroupBy(p => int.Parse(p.Period, CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => (Billed: g.Sum(p => p.Billed * JobFx(p.W1)), Shown: g.Sum(p => p.Fee * JobFx(p.W1))));
        o.Add($"CONTROL client billing by month since Jan 2022: Deltek's Billed column equals the invoices to the cent in {inv.Count(i => Math.Abs(col.GetValueOrDefault(i.Key).Billed - i.Value) < 0.005m)} of {inv.Count} months; BilledFee-else-Revenue does in {inv.Count(i => Math.Abs(col.GetValueOrDefault(i.Key).Shown - i.Value) < 0.005m)}");
        var act = Jobs.Values.Where(j => j.M.Active).ToList();
        var off = act.Where(j => Math.Abs(j.AppBilled - j.Billed) > 0.005).OrderByDescending(j => Math.Abs(j.AppBilled - j.Billed) * j.Fx).ToList();
        o.Add($"CONTROL billed per active job, app method against invoices: {off.Count} of {act.Count} jobs off, app {M(act.Sum(j => j.AppBilled * j.Fx))}, invoices {M(act.Sum(j => j.Billed * j.Fx))}, Billed column {M(act.Sum(j => j.Posted * j.Fx))}: " + string.Join("; ", off.Take(10).Select(j => $"{j.W1} app {M(j.AppBilled)} invoiced {M(j.Billed)}")));
        o.Add($"CONTROL receivables: GL 1200.00 CAD {M(_gl.Where(g => g.Account == "1200.00" && g.Org == "CAD").Sum(g => g.Amount))}, open invoices on CAD jobs {M(_ar.Where(a => JobFx(a.W1) == 1m).Sum(a => a.Balance))}; GL 1200.00 USA {M(_gl.Where(g => g.Account == "1200.00" && g.Org == "USA").Sum(g => g.Amount))}, open invoices on USD jobs {M(_ar.Where(a => JobFx(a.W1) != 1m).Sum(a => a.Balance))}; allowance for doubtful accounts 1205.00 " + string.Join(", ", _gl.Where(g => g.Account == "1205.00").GroupBy(g => g.Org).Select(g => $"{g.Key} {M(g.Sum(x => x.Amount))}")));
        o.Add("CONTROL accounts with money on no line of Income Statement table 1500, last 24 months: " + string.Join("; ", Unmapped(1500, AddMonths(_gl.Max(g => g.Period), -23), _gl.Max(g => g.Period), "").GroupBy(u => (u.Account, u.Org)).Select(g => $"{g.Key.Account} {g.Key.Org} {M(g.Sum(u => u.Amount))} CAD ({string.Join(" ", g.Select(u => u.Period))})")));
        return o;
    }

    /// <summary>"Invoiced but not yet posted" counted in months that ARE posted, where the invoice was above the posted fee.</summary>
    private List<string> OpenPoint()
    {
        var o = new List<string>();
        var extra = _invoicedByMonth.Where(x => x.Post != 0 && x.Inv - x.Post > 0.004m && Jobs.ContainsKey(x.W)).ToList();
        var pending = _invoicedByMonth.Where(x => x.Post == 0 && x.Inv > 0.004m && Jobs.ContainsKey(x.W)).ToList();
        bool Act(string w) => Jobs[w].M.Active;
        decimal Cad(IEnumerable<(string W, int Period, decimal Inv, decimal Post, bool HasPosting)> l) => l.Sum(x => (x.Inv - x.Post) * JobFx(x.W));
        o.Add($"OPENPOINT months already posted, invoice above the posted fee: all jobs {extra.Select(x => x.W).Distinct().Count()} jobs, {extra.Count} job-months, {M(extra.Sum(x => x.Inv - x.Post))} in job currency, {M(Cad(extra))} CAD; active {extra.Where(x => Act(x.W)).Select(x => x.W).Distinct().Count()} jobs, {M(extra.Where(x => Act(x.W)).Sum(x => x.Inv - x.Post))} in job currency, {M(Cad(extra.Where(x => Act(x.W))))} CAD; hot list {M(Cad(extra.Where(x => Act(x.W) && Jobs[x.W].Hot)))} CAD");
        o.Add($"OPENPOINT months with nothing posted: all jobs {pending.Select(x => x.W).Distinct().Count()} jobs, {M(Cad(pending))} CAD; active {pending.Where(x => Act(x.W)).Select(x => x.W).Distinct().Count()} jobs, {M(Cad(pending.Where(x => Act(x.W))))} CAD; by month " + string.Join(", ", pending.GroupBy(x => x.Period).OrderByDescending(g => g.Key).Take(8).Select(g => $"{g.Key} {M(Cad(g))}")));
        var billedColumn = _postings.GroupBy(p => (p.W1.ToUpperInvariant(), p.Period)).ToDictionary(g => g.Key, g => g.Sum(p => p.Billed));
        var same = extra.Where(x => billedColumn.TryGetValue((x.W, x.Period.ToString(CultureInfo.InvariantCulture)), out var b) && Math.Abs(b - x.Inv) <= 0.01m).ToList();
        o.Add($"OPENPOINT of the {extra.Count} job-months, Deltek's own Billed column equals the invoice in {same.Count} ({M(Cad(same))} CAD): the invoice IS posted, and the gap is what it held beyond the fee");
        var byAccount = extra.ToDictionary(x => (x.W, x.Period), x => x.Inv - x.Post);
        var lines = Invoices.Where(e => byAccount.ContainsKey((e.W1.ToUpperInvariant(), e.Period))).GroupBy(e => e.A4).OrderBy(g => g.Key).Select(g => $"{g.Key} {M(g.Sum(e => -e.Amount * JobFx(e.W1)))}");
        o.Add("OPENPOINT what those invoices hold, CAD by account: " + string.Join(", ", lines));

        // The grades with only the invoices of months that have nothing posted.
        var time = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).ToList();
        var byJob = time.ToLookup(t => t.W1, Ic);
        var drop = extra.GroupBy(x => x.W, Ic).ToDictionary(g => g.Key, g => (double)Cad(g), Ic);
        Dictionary<string, Past> Build(Func<Job, double> billed) => Jobs.Values.ToDictionary(j => j.W1, j => new Past
        {
            J = j, Fx = j.Fx, Fee = j.PublishedFee * j.Fx, Size = j.PublishedFee * j.Fx, Billed = billed(j) * j.Fx,
            Eng = byJob[j.W1].Where(t => t.Code is 10 or 30).Sum(t => t.Hours), Draft = byJob[j.W1].Where(t => t.Code == 20).Sum(t => t.Hours),
        }, Ic);
        var before = Grade(Build(j => j.AppBilled), time).ToDictionary(p => p.Id, p => p, Ic);
        var after = Grade(Build(j => j.AppBilled - drop.GetValueOrDefault(j.W1) / j.Fx), time).ToDictionary(p => p.Id, p => p, Ic);
        var invoiced = Grade(Build(j => j.Billed), time).ToDictionary(p => p.Id, p => p, Ic);
        var byInvoices = before.Values.Where(p => p.Score.HasValue && invoiced[p.Id].Score != p.Score).ToList();
        o.Add($"OPENPOINT staff grades moved if billed is the LedgerAR invoices alone: {byInvoices.Count}" + (byInvoices.Count == 0 ? "" : ": " + string.Join("; ", byInvoices.Select(p => $"{PersonName(p.Id)} {p.Score:0} -> {invoiced[p.Id].Score:0}"))));
        var moved = before.Values.Where(p => p.Score.HasValue && after.TryGetValue(p.Id, out var q) && q.Score != p.Score).ToList();
        o.Add($"OPENPOINT staff grades moved by it: {moved.Count} of {before.Values.Count(p => p.Score.HasValue)}" + (moved.Count == 0 ? "" : ": " + string.Join("; ", moved.Select(p => $"{PersonName(p.Id)} {p.Score:0} -> {after[p.Id].Score:0}"))));
        o.Add("OPENPOINT largest value-index change among graded people: " + M(before.Values.Where(p => p.Score.HasValue).Max(p => Math.Abs(p.Value - after[p.Id].Value)) * 100) + " hundredths");
        var act = Jobs.Values.Where(j => j.M.Active).ToList();
        int Level(Job j, bool without)
        {
            var save = (j.Billed, j.Posted);
            j.Billed = j.AppBilled - (without ? drop.GetValueOrDefault(j.W1) / j.Fx : 0);
            var l = Risk(j);
            (j.Billed, j.Posted) = save;
            return l;
        }
        var risk = act.Where(j => Level(j, true) != Level(j, false)).ToList();
        o.Add($"OPENPOINT active jobs whose Delivery Risk level moves: {risk.Count}" + (risk.Count == 0 ? "" : ": " + string.Join(", ", risk.Select(j => $"{j.W1} {Level(j, false)}->{Level(j, true)}"))));
        o.Add("OPENPOINT largest on active jobs: " + string.Join("; ", extra.Where(x => Act(x.W)).GroupBy(x => x.W).OrderByDescending(g => Cad(g)).Take(12).Select(g => $"{g.Key} {M(Cad(g))} ({string.Join(" ", g.Select(x => x.Period))})")));
        return o;
    }
}

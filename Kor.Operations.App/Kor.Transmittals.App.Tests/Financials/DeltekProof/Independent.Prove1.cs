#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The Deltek side of the secondary figures (board row 10574), from the same raw rows and by what each screen's own words say
/// (labels, tooltips, the metric dictionary) and Ian's rulings. It calls no app code. A saved grade is compared with KOR's own
/// saved rows (<see cref="Prove1Raw"/>), because Deltek does not hold it.
/// COVERS: the groups AppFigures.Prove1.cs names. DOES NOT COVER: whether a rule is the one the partners want; a same-class
/// fault it would NOT catch: words that are read the same wrong way here and on the screen (the tier order of the similar jobs
/// is written only in the code, so a match there proves the arithmetic alone).
/// </summary>
internal sealed partial class Independent
{
    private static double? DayNumber(DateTime? d) => d is DateTime v ? v.Year * 10000 + v.Month * 100 + v.Day : null;
    private double Own(string group, string key = "") => _f.Groups[group][key];
    /// <summary>The published letter of a score: A+ from 93, then 87, 83, 77, 73, 70, 67, 63, 60, 57, 53 and 50; below it F.</summary>
    private static string Letter(double score)
    {
        var steps = new (double From, string Name)[] { (93, "A+"), (87, "A"), (83, "A-"), (77, "B+"), (73, "B"), (70, "B-"), (67, "C+"), (63, "C"), (60, "C-"), (57, "D+"), (53, "D"), (50, "D-") };
        foreach (var (from, name) in steps) if (score >= from) return name;
        return "F";
    }
    /// <summary>The value a quarter (or three quarters) of the list is at or below: the middle one of the ranks, no blend of two.</summary>
    private static double Quarter(IEnumerable<double> values, double share)
    {
        var s = values.OrderBy(v => v).ToArray();
        return s.Length == 0 ? 0 : s[Math.Clamp((int)Math.Ceiling(s.Length * share) - 1, 0, s.Length - 1)];
    }

    // ---- Revenue Forecast ----
    private void Prove1Forecast(string p, double pace, double slope, List<int> months, int complete, int last, double backlog)
    {
        _f.One(p + "Baseline pace, KOR method, as shown [$0]", pace > 0 ? pace : (double?)null);
        _f.One(p + "Trend a month, KOR method, as shown [$0]", pace > 0 && slope != 0 ? slope : (double?)null);
        for (var i = 0; i < months.Count; i++) _f.Put(p + "chart, month marked partial [n]", months[i].ToString(CultureInfo.InvariantCulture), i >= complete ? 1.0 : 0.0);
        string Month(int ahead) { var m = AddMonths(last, ahead); return new DateTime(m / 100, m % 100, 1).ToString("MMM yyyy", CultureInfo.CurrentCulture); }
        _f.Text(p + "months named on the forecast tiles [n]", "3 months", $"{Month(1)} to {Month(3)}");
        _f.Text(p + "months named on the forecast tiles [n]", "12 months", $"{Month(1)} to {Month(12)}");
        _f.One(p + "Idle share of the backlog as shown [2dp]", backlog > 0 ? Own(p + "Backlog on jobs idle 6 months [$]") / backlog : 0);
    }

    // ---- Clients ----
    private void Prove1Clients(Dictionary<string, List<Job>> rows, Dictionary<string, List<(string W1, double Total, double Old)>> debts, Dictionary<string, DateTime?> hoursOn, Dictionary<string, (DateTime? First, DateTime? Last)> invoicedOn)
    {
        const string p = "4 Clients / ";
        int repeat = 0, valuedClients = 0, owedOnly = 0;
        var top = (Name: "", Fee: double.MinValue);
        var empty = new List<List<Job>>();
        foreach (var id in rows.Keys.Union(debts.Keys, Ic))
        {
            var jobs = rows.GetValueOrDefault(id) ?? new();
            var owed = debts.GetValueOrDefault(id) ?? new();
            double fee = jobs.Sum(j => j.Fee * j.Fx), billed = jobs.Sum(j => j.Billed * j.Fx), old = owed.Sum(o => o.Old);
            if (HasNothing(jobs, owed, invoicedOn)) { empty.Add(jobs); continue; }
            var k = id.Length == 0 ? "(none)" : id;
            var valued = jobs.Count(j => Math.Abs(j.Fee) > 0.004 || Math.Abs(j.Billed) > 0.004);
            if (valued > 1) repeat++;
            if (valued > 0) valuedClients++;
            if (jobs.Count == 0) owedOnly++;
            var name = _clientNames.GetValueOrDefault(id, "");
            if (name.Length > 0 && fee > top.Fee) top = (name, fee);

            var starts = jobs.SelectMany(j => new[] { j.M.Open, invoicedOn.TryGetValue(j.W1, out var d) ? d.First : null }).Where(d => d.HasValue).ToList();
            _f.Put(p + "grid Tenure, years [2dp]", k, starts.Count == 0 ? 0 : Math.Max(0, (_today - starts.Min()!.Value).TotalDays / 365.25));
            var acts = jobs.SelectMany(j => new[] { hoursOn.GetValueOrDefault(j.W1), invoicedOn.TryGetValue(j.W1, out var d) ? d.Last : null }).Where(d => d.HasValue).ToList();
            var lastAct = acts.Count == 0 ? null : acts.Max();
            _f.Put(p + "grid Last Activity [n]", k, DayNumber(lastAct));
            _f.Put(p + "grid 90+ AR column [$]", k, old);
            _f.Put(p + "grid repeat star [n]", k, valued > 1 ? 1.0 : 0.0);
            _f.Put(p + "grid AR RISK mark [n]", k, old > 5000 ? 1.0 : 0.0);
            _f.Put(p + "grid COLD mark [n]", k, Math.Abs(billed) > 0.004 && !(lastAct >= _today.AddMonths(-12)) ? 1.0 : 0.0);
            var cost = jobs.Sum(j => j.DirectCost * j.Fx);
            var margin = Share(billed - cost - jobs.Sum(j => j.Sub * j.Fx) - cost * Overhead, billed);
            _f.Text(p + "grid Multiplier colour [n]", k, MultiplierColour(billed, cost));
            _f.Text(p + "grid Margin colour [n]", k, MarginColour(billed, margin));
            Prove3Client(k, id, jobs);   // row 10574: the client's name and the US dollars of its jobs by year
            foreach (var j in jobs)
            {
                var jk = k + "/" + j.W1;
                _f.Put(p + "client's jobs, Opened [n]", jk, DayNumber(j.M.Open));
                _f.Put(p + "client's jobs, % Billed [r]", jk, j.Pct);
                _f.Put(p + "client's jobs, 90+ [$]", jk, owed.Where(o => Ic.Equals(o.W1, j.W1)).Sum(o => o.Old));
                _f.Text(p + "client's jobs, Phase [n]", jk, PhaseOf(j.W1));
                _f.Text(p + "client's jobs, Name [n]", jk, j.M.Name);
            }
            foreach (var o in owed.Where(o => !jobs.Any(j => Ic.Equals(j.W1, o.W1))))   // billed to this client on a job that is now another's
            {
                var jk = k + "/" + o.W1;
                _f.Put(p + "client's jobs, Opened [n]", jk, DayNumber(_master[o.W1].Open));
                _f.Put(p + "client's jobs, % Billed [r]", jk, 0.0);
                _f.Put(p + "client's jobs, 90+ [$]", jk, o.Old);
                _f.Text(p + "client's jobs, Phase [n]", jk, PhaseOf(o.W1));
            }
        }
        _f.One(p + "Repeat clients [n]", (double)repeat);
        _f.One(p + "Clients with a fee or a billing [n]", (double)valuedClients);
        _f.One(p + "Clients with open AR and no project [n]", (double)owedOnly);
        _f.Text(p + "Top client name [n]", "top", top.Name.Length > 0 ? top.Name : "—");   // 2-23: no client with a name, a dash
        Prove3LeftOut(empty);   // row 10574: the clients not listed, counted under Total Clients
        _notes.Add($"P1 Total Clients: {rows.Count} clients have a project in Deltek; {empty.Count} of them have no fee, no billing and nothing owed on any job and are left out; their projects {empty.Sum(e => e.Count)}, active {empty.Sum(e => e.Count(j => j.M.Active))}, with hours booked {empty.Sum(e => e.Count(j => j.AllCodes != 0))}; in pursuit {empty.Sum(e => e.Count(j => j.M.Stage == "InPursuit"))}, promotional {empty.Sum(e => e.Count(j => j.M.ChargeType == "P"))}; shown {rows.Count - empty.Count}, of them with a fee or a billing {valuedClients}");
    }

    // ---- Partner Financials, year over year ----
    /// <summary>A dollar figure as the screen writes it ("C0": to the dollar, a half away from zero).</summary>
    private static double ShownDollars(double v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);

    private void Prove1Partner()
    {
        foreach (var year in new[] { _today.Year, _today.Year - 1 })
        {
            var rate = PartnerYearRate(year);
            var q = $"6 Partner / {year} / ";
            var inv = Invoices.Where(e => ClientJob(e.W1) && e.Period / 100 >= year - 1 && e.Period / 100 <= year)
                .Select(e => (e.W1, e.Period, Cad: -e.Amount * (_master.TryGetValue(e.W1, out var m) && IsUsa(m.Org) ? PartnerYearRate(e.Period / 100) : 1m), Plain: -e.Amount, Usa: _master.TryGetValue(e.W1, out var n) && IsUsa(n.Org))).ToList();
            // The last complete month of the year with billing: the current month is not finished (finding 4).
            var last = inv.Where(e => e.Period / 100 == year && e.Period < P(_today)).GroupBy(e => (e.W1, e.Period)).Where(g => Math.Abs(g.Sum(e => e.Plain)) > 0.004m).Select(g => g.Key.Period % 100).DefaultIfEmpty(0).Max();   // 0: no such month yet (2-27)
            var months = year >= _today.Year ? last : 12;
            double Of(int y, int m) => (double)inv.Where(e => e.Period == y * 100 + m).Sum(e => e.Cad);
            double nowTotal = 0, beforeTotal = 0;
            for (var m = 1; m <= months; m++)
            {
                var name = CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m);
                double now = Of(year, m), before = Of(year - 1, m);
                nowTotal += now;
                beforeTotal += before;
                _f.Put(q + "YoY DIFF by month as shown [$0]", name, ShownDollars(now) - ShownDollars(before));   // second look, fault 17: of the two figures as shown
                _f.Put(q + "YoY CHANGE by month as shown [2dp]", name, before > 0.004 ? (now - before) / before : (double?)null);   // of nothing, or of a credit, there is no share
            }
            if (months == 0) foreach (var g in new[] { "YoY DIFF by month as shown [$0]", "YoY CHANGE by month as shown [2dp]" }) _f.Put(q + g, AppFigures.NoMonthYet, (double?)null);
            _f.One(q + "YoY months compared [n]", (double)months);
            _f.One(q + "YoY difference, total as shown [$0]", months == 0 ? (double?)null : ShownDollars(nowTotal) - ShownDollars(beforeTotal));   // package 2: no month compared, no total, on the page a dash
            foreach (var partner in inv.GroupBy(e => PartnerOf(e.W1)))
            {
                if (partner.GroupBy(e => (W: e.W1.ToUpperInvariant(), e.Period)).All(g => Math.Abs(g.Sum(e => e.Cad)) <= 0.004m)) continue;
                var delta = (double)(partner.Where(e => e.Period / 100 == year && e.Period % 100 <= months).Sum(e => e.Cad) - partner.Where(e => e.Period / 100 == year - 1 && e.Period % 100 <= months).Sum(e => e.Cad));
                _f.Put(q + "growth chart by partner as shown [$0]", partner.Key, Math.Abs(delta) < 0.004 ? (double?)null : delta);
            }
            string Month(int m) => new DateTime(year, m, 1).ToString("MMM yy", CultureInfo.InvariantCulture);
            _f.Text(q + "months named above the columns [n]", "last", last > 0 ? Month(last) : $"none in {year}");
            _f.Text(q + "months named above the columns [n]", "before", last > 1 ? Month(last - 1) : "");

            // Measured, row 10572: the partner page's own rate beside the 1.36 of every other screen.
            foreach (var y in new[] { year, year - 1 })
            {
                var usd = inv.Where(e => e.Usa && e.Period / 100 == y).Sum(e => e.Plain);
                var cad = inv.Where(e => !e.Usa && e.Period / 100 == y).Sum(e => e.Plain);
                _notes.Add($"P1 US rate, page of {year}, invoices of {y}: USD {usd:#,0.00}, CAD {cad:#,0.00}; at {rate} {cad + usd * rate:#,0.00}, at {Usd} {cad + usd * Usd:#,0.00}: {usd * (rate - Usd):#,0.00} apart ({(cad + usd * Usd == 0 ? 0 : usd * (rate - Usd) / (cad + usd * Usd)):P3})");
            }
            foreach (var g in inv.Where(e => e.Period / 100 == year).GroupBy(e => PartnerOf(e.W1)).Select(g => (g.Key, Gap: g.Where(e => e.Usa).Sum(e => e.Plain) * (rate - Usd))).Where(g => g.Gap != 0).OrderByDescending(g => Math.Abs(g.Gap)))
                _notes.Add($"P1 US rate, partner {g.Key}, {year}: {g.Gap:#,0.00} apart");
            for (var m = 1; m <= 12 && year == _today.Year; m++)
            {
                var usd = inv.Where(e => e.Usa && e.Period == year * 100 + m).Sum(e => e.Plain);
                if (usd != 0) _notes.Add($"P1 US rate, month {year * 100 + m}: Partner page {Of(year, m):#,0.00}, Forecast chart {Of(year, m) - (double)(usd * (rate - Usd)):#,0.00}, {usd * (rate - Usd):#,0.00} apart");
            }
        }
        _notes.Add($"P1 US rate, the two partner pages: invoices of {_today.Year - 1} are at {PartnerYearRate(_today.Year - 1)} on both, invoices of {_today.Year} at {PartnerYearRate(_today.Year)}");   // 2-34: it read a table of three years by today's, and stopped every run of 2027
    }

    // ---- Analytics ----
    private void Prove1Analytics(Dictionary<string, Past> past, List<Past> shown, List<Time> time)
    {
        TopCards(past, shown);
        ProjectDetails(past, shown);
        var (pm, dm) = (ManagerNames(shown.Select(x => x.J.M.Pm)), ManagerNames(shown.Select(x => x.J.Dm)));
        ManagerDetails("PM Summary", shown, x => pm(x.J.M.Pm), drafting: false);
        ManagerDetails("DM Summary", shown, x => dm(x.J.Dm), drafting: true);
        PeopleDetails(past, time);

        // Measured, row 10572: Project Billable %.
        var hours = shown.Select(x => (X: x, H: HoursOf(x.J.W1))).ToList();
        var under = hours.Where(h => h.H.Billable < h.X.All - 0.0001).ToList();
        _notes.Add($"P1 Project Billable %: {hours.Count - under.Count} of {hours.Count} jobs shown are exactly 100%; {hours.Sum(h => h.H.Billable):N1} of {hours.Sum(h => h.X.All):N1} h = {hours.Sum(h => h.H.Billable) / hours.Sum(h => h.X.All):P4}; codes 70 and 80 on them {hours.Sum(h => h.H.Overhead):N1} h; the {under.Count} jobs under 100%: {string.Join(", ", under.OrderBy(u => u.H.Billable / u.X.All).Take(10).Select(u => $"{u.X.J.W1} {u.H.Billable / u.X.All:P2}"))}");
        foreach (var t in new[] { Bands, Years }) _notes.Add($"P1 Project Billable %, {t}{string.Join("; ", _f.Groups[t + "Billable % [r]"].Select(r => $"{r.Key} {r.Value:P4}"))}");
        var every = _time.Where(t => !t.Rejected && t.Date <= _today && t.Code is 70 or 80).ToList();
        _notes.Add($"P1 Project Billable %: hours on codes 70 and 80, firm-wide {every.Sum(t => t.Hours):N1}, on client jobs {every.Where(t => ClientJob(t.W1)).Sum(t => t.Hours):N1}");
    }

    private void TopCards(Dictionary<string, Past> past, List<Past> shown)
    {
        const string p = "9 Analytics / top cards / ";
        var big = shown.Where(x => x.Production >= 50).ToList();
        var rated = big.Where(x => !LeftOut(x)).ToList();
        _f.One(p + "Fee per hour, low [$]", Quarter(rated.Select(x => x.Fee / x.Production), 0.25));
        _f.One(p + "Fee per hour, high [$]", Quarter(rated.Select(x => x.Fee / x.Production), 0.75));
        _f.One(p + "Jobs left out of the rates [n]", (double)shown.Count(LeftOut));
        _f.One(p + "Draft share [r]", shown.Sum(x => x.Draft) / shown.Sum(x => x.Production));
        _f.One(p + "Closed jobs the accuracy is measured on [n]", (double)big.Count(x => !x.Early && !x.J.M.Active && x.EngBudget + x.DraftBudget > 0));
        _f.One(p + "Projects loaded [n]", (double)past.Count);
        _f.One(p + "Projects hidden by filter [n]", (double)(past.Count - shown.Count));
        _f.One(p + "PMs shown [n]", (double)shown.Select(x => x.J.M.Pm).Where(n => PersonName(n).Length > 0).Distinct(Ic).Count());
        _f.One(p + "DMs shown [n]", (double)shown.Select(x => x.J.Dm).Where(n => PersonName(n).Length > 0).Distinct(Ic).Count());
        _f.One(p + "Projects shown with no open date [n]", (double)shown.Count(x => x.J.M.Open is null));
        // "Deltek holds an opening date only from": the first month with five or more dated jobs.
        var dated = past.Values.Where(x => x.J.M.Open.HasValue).Select(x => x.J.M.Open!.Value).ToList();
        var from = dated.GroupBy(d => new DateTime(d.Year, d.Month, 1)).Where(g => g.Count() >= 5).Min(g => g.Key);
        _f.Put(p + "Opening dates note [n]", "from", DayNumber(from));
        _f.Put(p + "Opening dates note [n]", "jobs with none", (double)(past.Count - dated.Count));
        _f.Put(p + "Opening dates note [n]", "of all jobs", (double)past.Count);
        _f.Put(p + "Opening dates note [n]", "jobs dated before", (double)dated.Count(d => d < from));

        double Net(Past x) => (x.Fee - x.Sub) / x.Production;
        var limit = Quarter(rated.Select(Net), 0.25);
        _f.One(p + "vs Net $ per hour, median [$]", Median(rated.Select(Net)));
        _f.One(p + "vs Fee per hour, median [$]", Median(rated.Select(x => x.Fee / x.Production)));
        _f.One(p + "vs Eng share, median [r]", Median(big.Select(x => x.Eng / x.Production)));
        _f.One(p + "vs Supplier %, median [r]", Median(big.Select(x => x.Sub / x.Fee)));
        _f.One(p + "Net fee per hour, limit of the red rows [$]", limit);
        // "Red row: this project earns less per hour (after supplier costs) than about 75% of the projects shown": a loss is less too.
        foreach (var x in shown) _f.Put(p + "row marked Low earning rate [n]", x.J.W1, !LeftOut(x) && Net(x) < limit ? 1.0 : 0.0);
        var losses = shown.Where(x => !LeftOut(x) && Net(x) <= 0).ToList();
        _notes.Add($"P1 red rows: {losses.Count} jobs shown have supplier costs at or above their fee, a net rate of zero or less: {string.Join(", ", losses.Select(x => $"{x.J.W1} {Net(x):N2}"))}; of the marked rows {shown.Count(x => !LeftOut(x) && Net(x) < limit && x.Production < 50)} have under 50 production hours");
    }

    private void ProjectDetails(Dictionary<string, Past> past, List<Past> shown)
    {
        const string p = "9 Analytics / project totals / every job, ";
        string Field(string w1, int i) => CustomOf(w1) is { } r && r.Length > i ? r[i].Trim() : "";
        foreach (var x in past.Values)
        {
            var k = x.J.W1;
            _f.Put(p + "Cost [$]", k, x.Cost + x.Sub + x.Cost * Overhead);
            _f.Put(p + "Cost, overhead part [$]", k, x.Cost * Overhead);
            _f.Put(p + "Net Fee [$]", k, x.Fee - x.Sub);
            _f.Text(p + "Type [n]", k, Field(k, 6));
            _f.Text(p + "Category [n]", k, Field(k, 9));
            _f.Text(p + "Drafting [n]", k, Field(k, 10));
            _f.Put(p + "Peers Used [n]", k, 0.0);   // the budget is the fee over the target rate (Ian 21 Dec, #157839), so no peer is used
            _f.Put(p + "Invoices in months not posted [$]", k, (x.J.Billed - x.J.Posted) * x.Fx);
        }

        // "Closed projects with 50+ production hours and a fee within 15% (30% when fewer than 3 are that close), matched by
        // construction type, category and phase when possible; the 8 closest in fee."
        const string s = "9 Analytics / similar jobs / ";
        var pool = past.Values.Where(x => !x.J.M.Active && x.Production >= 50 && !LeftOut(x))   // "A job with labour before 1 January 2019 is left out" (row 10574, item 6; a rule that waits for Ian's yes)
            .Select(x => (X: x, Fee: Math.Round((decimal)x.Fee, 4), Type: Field(x.J.W1, 6), Cat: Field(x.J.W1, 9), Phase: PhaseOf(x.J.W1))).ToList();
        int none = 0, early = 0, tied = 0; var tiedJobs = new List<string>();
        var edge = new List<string>();   // jobs whose peers change when the limits are worked in binary fractions: a fee exactly 15% or 30% away
        foreach (var x in shown)
        {
            var k = x.J.W1;
            var fee = Math.Round((decimal)x.Fee, 4);
            string type = Field(k, 6), cat = Field(k, 9), phase = PhaseOf(k);
            List<(Past X, decimal Fee, string Type, string Cat, string Phase)> Choose(bool binary)
            {
            var chosen = new List<(Past X, decimal Fee, string Type, string Cat, string Phase)>();
            foreach (var part in new[] { 0.15m, 0.30m })
            {
                var near = pool.Where(c => !Ic.Equals(c.X.J.W1, k) && (binary
                    ? c.X.Fee >= x.Fee * (1.0 - (double)part) && c.X.Fee <= x.Fee * (1.0 + (double)part)
                    : c.Fee >= fee * (1 - part) && c.Fee <= fee * (1 + part))).ToList();
                if (near.Count < 3) continue;
                bool T((Past X, decimal Fee, string Type, string Cat, string Phase) c) => type.Length > 0 && Ic.Equals(c.Type, type);
                bool C((Past X, decimal Fee, string Type, string Cat, string Phase) c) => cat.Length > 0 && Ic.Equals(c.Cat, cat);
                bool H((Past X, decimal Fee, string Type, string Cat, string Phase) c) => phase.Length > 0 && Ic.Equals(c.Phase, phase);
                foreach (var tier in new[] { near.Where(c => T(c) && C(c) && H(c)), near.Where(c => T(c) && H(c)), near.Where(c => T(c) && C(c)), near.Where(T), near.Where(H), near })
                {
                    chosen = tier.ToList();
                    if (chosen.Count >= 3) break;
                }
                break;
            }
            return chosen;
            }
            var chosen = Choose(false);
            if (!chosen.Select(c => c.X).ToHashSet().SetEquals(Choose(true).Select(c => c.X))) edge.Add(k);
            // "The 8 closest in fee; equally close, the lower job number first" (row 10574: it was the order Deltek returned the rows in).
            var ranked = chosen.OrderBy(c => Math.Abs(c.Fee - fee)).ThenBy(c => c.X.J.W1, StringComparer.Ordinal).ToList();
            if (ranked.Count > 8 && Math.Abs(ranked[7].Fee - fee) == Math.Abs(ranked[8].Fee - fee)) { tied++; tiedJobs.Add(k); }
            var peers = ranked.Take(8).Select(c => c.X).ToList();
            if (peers.Count == 0) none++;
            if (peers.Any(e => e.Early)) early++;
            _f.Put(s + "Peers [n]", k, (double)peers.Count);
            // "No similar closed project was found ... The figures below show a dash" (row 10574, item 5): no figure, not 0.
            double? Dash(double median) => peers.Count > 0 ? median : null;
            _f.Put(s + "Peer Median Eng Hrs [h]", k, Dash(Median(peers.Select(e => e.Eng))));
            _f.Put(s + "Peer Median Draft Hrs [h]", k, Dash(Median(peers.Select(e => e.Draft))));
            _f.Put(s + "Peer Median Total [h]", k, Dash(Median(peers.Select(e => e.Production))));
            _f.Put(s + "Peer Median $ per hour [$]", k, Dash(Median(peers.Where(e => !LeftOut(e)).Select(e => e.Fee / e.Production))));
            foreach (var e in peers) _f.Put(s + "jobs listed [n]", k + "/" + e.J.W1, 1.0);
        }
        _notes.Add($"P1 similar jobs: {none} of {shown.Count} jobs shown have none; on {early} the median hours take in a job with labour before 2019, whose hours are short ({pool.Count(c => c.X.Early)} of the {pool.Count} closed jobs that can be a peer); on {tied} the eighth and ninth are equally close in fee: {string.Join(", ", tiedJobs)}");
        _notes.Add($"P1 similar jobs, a fee exactly at the 15% or 30% limit falls out in binary arithmetic: {edge.Count} jobs: {string.Join(", ", edge)}");
    }

    private void ManagerDetails(string view, List<Past> shown, Func<Past, string> who, bool drafting)
    {
        var q = $"9 Analytics / {view} / ";
        var invoiced = Invoices.GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.GroupBy(e => e.Period).Select(m => (Period: m.Key, V: (double)m.Sum(e => -e.Amount * JobFx(e.W1, e.Period)))).OrderBy(m => m.Period).ToList(), Ic);
        var invoices = Invoices.ToLookup(e => e.W1, Ic);
        int undated = 0, before = 0, otherClient = 0;
        var later = new List<string>();
        foreach (var g in shown.GroupBy(x => who(x).Length == 0 ? "No manager named" : who(x), Ic))
        {
            var k = g.Key;
            var jobs = g.ToList();
            var named = who(jobs[0]).Length > 0;
            var whole = jobs.Where(x => !x.Early).ToList();
            var hours = whole.Sum(x => x.Production);
            var production = jobs.Sum(x => x.Production);
            _f.Put(q + "E% [r]", k, production > 0 ? jobs.Sum(x => x.Eng) / production : 0);
            _f.Put(q + "Draft share [r]", k, production > 0 ? jobs.Sum(x => x.Draft) / production : 0);
            _f.Put(q + "Billed per hour [$]", k, hours > 0 ? whole.Sum(x => x.Billed) / hours : 0);
            _f.Put(q + "Internal fee per hour [$]", k, hours > 0 ? whole.Sum(x => x.Fee - x.Sub) / hours : 0);
            _f.Put(q + "Jobs left out of the rates [n]", k, (double)(jobs.Count - whole.Count));
            _f.Put(q + "Supplier costs [$]", k, jobs.Sum(x => x.Sub));
            _f.Put(q + "AR outstanding [$]", k, jobs.Sum(x => x.Ar));

            // "Average months from the month a project opened to the month of its first invoice in or after that month, over the jobs
            // that have one. An invoice dated before the opening month is not counted" (row 10574, item 3: the words changed, not the figure).
            var waits = new List<double>();        // for the note only: the first invoice of all, as the words read before
            var waitsAfter = new List<double>();   // the figure: the first invoice in or after the opening month
            double inSix = 0, feeDated = 0;   // row 3-7 (23 Dec): the invoices of the six months at the rate the fee is at, this year's; it was each year's
            foreach (var x in jobs)
            {
                if (x.J.M.Open is not DateTime open) { undated++; continue; }
                feeDated += x.Fee;
                if (!invoiced.TryGetValue(x.J.W1, out var bills)) continue;
                var first = bills.FirstOrDefault(b => b.V > 0);
                var after = bills.FirstOrDefault(b => b.V > 0 && b.Period >= P(open));
                if (after.Period > 0) waitsAfter.Add((after.Period / 100 - open.Year) * 12 + after.Period % 100 - open.Month);
                if (first.Period > 0)
                {
                    waits.Add((first.Period / 100 - open.Year) * 12 + first.Period % 100 - open.Month);
                    if (first.Period < P(open)) before++;
                }
                inSix += invoices[x.J.W1].Where(e => e.Period >= P(open) && e.Period <= AddMonths(P(open), 5)).Sum(e => -(double)e.Amount) * x.Fx;
            }
            _f.Put(q + "Avg months to first bill [r]", k, waitsAfter.Count > 0 ? waitsAfter.Average() : (double?)null);
            later.Add($"{k} {(waits.Count > 0 ? waits.Average() : 0):0.######}");
            // "Share of the total fee invoiced in the opening month and the five after it": only a job with an opening month has one.
            _f.Put(q + "% billed within 6 months [r]", k, feeDated > 0 ? inSix / feeDated : 0);

            var clients = jobs.Where(x => x.J.M.Client.Length > 0).GroupBy(x => x.J.M.Client, Ic).ToList();
            otherClient += jobs.Count(x => !Ic.Equals(ClientOf[x.J.W1], x.J.M.Client));
            _f.Put(q + "Unique clients [n]", k, (double)clients.Count);
            _f.Put(q + "Repeat clients [n]", k, (double)clients.Count(c => c.Count() > 1));
            _f.Put(q + "Repeat rate [r]", k, clients.Count > 0 ? (double)clients.Count(c => c.Count() > 1) / clients.Count : 0);

            var closed = whole.Where(x => !x.J.M.Active).ToList();
            var eng = closed.Where(x => x.EngBudget > 0 && x.Eng > 0).Select(x => (Estimate: x.EngBudget, Hours: x.Eng)).ToList();
            var draft = closed.Where(x => x.DraftBudget > 0 && x.Draft > 0).Select(x => (Estimate: x.DraftBudget, Hours: x.Draft)).ToList();
            _f.Put(q + "Avg Eng Delta, KOR method [h]", k, eng.Count > 0 ? eng.Average(j => j.Estimate - j.Hours) : (double?)null);
            _f.Put(q + "Avg Draft Delta, KOR method [h]", k, draft.Count > 0 ? draft.Average(j => j.Estimate - j.Hours) : (double?)null);
            var scored = drafting ? draft : eng;
            _f.Put(q + "Estimate error, % of hours estimated, KOR method [r]", k, scored.Count > 0 ? scored.Sum(j => Math.Abs(j.Estimate - j.Hours)) / scored.Sum(j => j.Estimate) : (double?)null);
            _f.Put(q + "Estimate error, hours a job, KOR method [h]", k, scored.Count > 0 ? scored.Average(j => Math.Abs(j.Estimate - j.Hours)) : (double?)null);
            _f.Put(q + "Estimate error, jobs it is over [n]", k, (double)scored.Count);
            _f.Put(q + "Owed anything, so AR is scored [n]", k, jobs.Sum(x => x.Owed) > 0 ? 1.0 : 0.0);
            _f.Text(q + "Grade letter, KOR method [n]", k, named ? Letter(Own(q + "Score, KOR method [n]", k)) : "—");
        }
        _notes.Add($"P1 {view}: {undated} of {shown.Count} jobs shown have no opening date, so the two billing speed figures leave them out ({shown.Where(x => x.J.M.Open is null).Sum(x => x.Fee):#,0} of {shown.Sum(x => x.Fee):#,0} total fee); {before} jobs have an invoice dated before the month they opened; {otherClient} jobs have another client in Deltek's project record than on their latest invoice");
        _notes.Add($"P1 {view}, months to the first invoice of all (one before the opening month counted, as the words read before 22 Dec): {string.Join("; ", later)}");
    }

    private void PeopleDetails(Dictionary<string, Past> past, List<Time> time)
    {
        const string e = "9 Analytics / Performance Summary / ";
        var since = _today.AddMonths(-24);
        string Who(string id) => ApprovedLinks.GetValueOrDefault(id, id);
        var typical = past.Values.Where(x => x.Production >= 50 && x.Billed > 0 && !x.Early).GroupBy(x => BandOf(x.Fee)).ToDictionary(g => g.Key, g => Median(g.Select(x => x.PerHour)));
        double? Index(Past x) => !x.Early && typical.TryGetValue(BandOf(x.Fee), out var m) && m > 0 ? Math.Min(3, x.PerHour / m) : null;
        var recent = time.Where(t => t.Date >= since && t.Emp.Length > 0).ToList();

        // The value estimate's range: 80%, from the weighted spread of the fit's misses and the inverse of its own system.
        var teams = recent.Where(t => t.Code is 10 or 20 or 30 && past.ContainsKey(t.W1)).GroupBy(t => t.W1, Ic)
            .Select(g => (X: past[g.Key], Team: g.GroupBy(t => t.Emp, Ic).Select(m => (m.Key, H: m.Sum(t => t.Hours))).Where(m => m.H > 0).GroupBy(m => Who(m.Key), Ic).ToDictionary(m => m.Key, m => m.Sum(v => v.H), Ic)))
            .Where(t => t.Team.Values.Sum() >= 50 && t.X.Billed > 0 && Index(t.X).HasValue)
            .Select(t => (W: Math.Min(t.Team.Values.Sum(), 1000) / 1000, Y: Math.Log(Math.Clamp(Index(t.X)!.Value, 1.0 / 3, 3)), Shares: t.Team.ToDictionary(m => m.Key, m => m.Value / t.Team.Values.Sum(), Ic))).ToList();
        var all = teams.SelectMany(t => t.Shares.Keys).Distinct(Ic).ToList();
        var at = all.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, Ic);
        var system = new double[all.Count, all.Count];
        var right = new double[all.Count];
        for (var i = 0; i < all.Count; i++) system[i, i] = 8;
        foreach (var t in teams)
            foreach (var (one, s1) in t.Shares)
            {
                right[at[one]] += t.W * s1 * t.Y;
                foreach (var (two, s2) in t.Shares) system[at[one], at[two]] += t.W * s1 * s2;
            }
        var effect = Solve(system, right);
        var spread = teams.Sum(t => t.W * Math.Pow(t.Y - t.Shares.Sum(s => s.Value * effect[at[s.Key]]), 2)) / teams.Sum(t => t.W);
        double Error(int i) { var unit = new double[all.Count]; unit[i] = 1; return Math.Sqrt(spread * Solve(system, unit)[i]); }

        var people = Grade(past, time).Select(r =>
        {
            var ids = ApprovedLinks.Where(l => Ic.Equals(l.Value, r.Id)).Select(l => l.Key).Append(r.Id).ToList();
            var jobs = recent.Where(t => ids.Contains(t.Emp, Ic) && t.Code is 10 or 20 or 30 && ids.Contains(t.Emp, Ic) && past.ContainsKey(t.W1)).GroupBy(t => t.W1, Ic).Select(g => (X: past[g.Key], H: g.Sum(t => t.Hours))).Where(g => Math.Abs(g.H) > 0.004).ToList();
            var production = r.Eng + r.Draft;
            var withRate = production - jobs.Where(j => j.X.Early).Sum(j => j.H);
            var type = jobs.Where(j => j.H > 0).GroupBy(j => CustomOf(j.X.J.W1) is { } c ? c[6].Trim() : "", Ic).Where(g => g.Key.Length > 0).OrderByDescending(g => g.Sum(j => j.H)).Select(g => g.Key).FirstOrDefault() ?? "";
            return (P: r, Ids: ids, Jobs: jobs, Role: production == 0 ? "No recent production" : r.Eng >= r.Draft ? "Engineering" : "Drafting", PerHour: withRate > 0 ? r.Credit / withRate : 0, Type: type, Graded: r.Score.HasValue);
        }).ToList();

        // The trend: the billable share of available hours, by calendar quarter, against the typical graded person of the role.
        static int QuarterOf(DateTime d) => d.Year * 4 + (d.Month - 1) / 3;
        var lastQuarter = Math.Min(time.Where(t => t.Emp.Length > 0).Max(t => QuarterOf(t.Date!.Value)), QuarterOf(_today));
        Dictionary<string, double?> AgainstTypical(Func<int, bool> quarters)
        {
            var share = people.Where(x => x.Graded).ToDictionary(x => x.P.Id, x =>
            {
                var mine = time.Where(t => x.Ids.Contains(t.Emp, Ic) && quarters(QuarterOf(t.Date!.Value))).ToList();
                var available = mine.Where(t => !Leave.Contains(t.W1)).Sum(t => t.Hours);
                return available < 300 ? (double?)null : (mine.Where(BillableTime).Sum(t => t.Hours) + 0.5 * mine.Where(t => Bd.Contains(t.W1)).Sum(t => t.Hours)) / available;
            }, Ic);
            return people.Where(x => x.Graded).ToDictionary(x => x.P.Id, x =>
            {
                var usual = Median(people.Where(o => o.Graded && o.Role == x.Role && share[o.P.Id].HasValue).Select(o => share[o.P.Id]!.Value));
                return usual > 0 ? share[x.P.Id] / usual * 100 : null;
            }, Ic);
        }
        var late = AgainstTypical(v => v > lastQuarter - 4 && v <= lastQuarter);
        var soon = AgainstTypical(v => v > lastQuarter - 8 && v <= lastQuarter - 4);
        var odd = AgainstTypical(v => v > lastQuarter - 8 && v <= lastQuarter && v % 2 == 1);
        var even = AgainstTypical(v => v > lastQuarter - 8 && v <= lastQuarter && v % 2 == 0);
        var gaps = odd.Keys.Where(id => odd[id].HasValue && even[id].HasValue).Select(id => Math.Abs(odd[id]!.Value - even[id]!.Value)).OrderBy(v => v).ToList();
        var wobble = gaps.Count < 5 ? (double?)null : gaps[(int)Math.Floor(0.8 * (gaps.Count - 1))];

        _f.One(e + "Employees shown [n]", (double)people.Count);
        _f.One(e + "Trend wobble, KOR method [r]", wobble);
        _f.Declare(e + "Possible earlier ID [n]");
        _f.Declare(e + "working, time corrections [h]");
        var given = _raw.Rows("EM").GroupBy(r => r[0].Trim(), Ic).ToDictionary(g => g.Key, g => (First: g.First()[1].Trim(), Last: g.First()[2].Trim()), Ic);
        bool Current(string id) => MayBeGraded(id);   // the app's list of IDs that may be one person reads status A alone too (3-4a)
        foreach (var x in people)
        {
            var (r, k) = (x.P, x.P.Id);
            var group = people.Where(o => o.Graded && o.Role == x.Role).ToList();
            double? Graded(double v) => x.Graded ? v : null;
            var billable = r.Available > 0 ? r.Billable / r.Available : 0;
            var usualTime = Median(group.Select(o => o.P.Billable / o.P.Available));
            var usualValue = Median(group.Select(o => o.P.Value));
            var billPart = usualTime > 0 ? billable / usualTime * 100 : 0;
            double ScoreAt(double value) => Math.Round(Math.Clamp(75 + 0.4 * (billPart - 100) + 0.6 * (value / usualValue * 100 - 100), 0, 100), 0);
            var measured = at.TryGetValue(k, out var i);
            double low = 1, high = 1;
            if (measured) { var se = Error(i); low = Math.Exp(effect[i] - 1.2816 * se); high = Math.Exp(effect[i] + 1.2816 * se); }
            _f.Text(e + "Name [n]", k, PersonName(k));
            _f.Text(e + "Grade letter, KOR method [n]", k, x.Graded ? Letter(r.Score!.Value) : "n/a");
            _f.Text(e + "Role [n]", k, x.Role);
            _f.Put(e + "Graded people in the role [n]", k, Graded(group.Count));
            _f.Put(e + "Billable vs typical, KOR method [r]", k, Graded(billPart));
            _f.Put(e + "Value vs typical, KOR method [r]", k, Graded(usualValue > 0 ? r.Value / usualValue * 100 : 0));
            _f.Put(e + "Likely range, low, KOR method [n]", k, x.Graded ? ScoreAt(low) : null);
            _f.Put(e + "Likely range, high, KOR method [n]", k, x.Graded ? ScoreAt(high) : null);
            _f.Text(e + "Band word, KOR method [n]", k, !x.Graded ? "" : ScoreAt(low) > 75 ? "Above typical" : ScoreAt(high) < 75 ? "Below typical" : "Typical");
            _f.Put(e + "Value range, low, KOR method [r]", k, measured ? low : (double?)null);
            _f.Put(e + "Value range, high, KOR method [r]", k, measured ? high : (double?)null);
            _f.Put(e + "Value, projects' worth of hours, KOR method [r]", k, teams.Sum(t => t.Shares.GetValueOrDefault(k)));
            var indexed = x.Jobs.Where(j => j.H > 0 && Index(j.X).HasValue).ToList();
            _f.Put(e + "Value, plain average, KOR method [r]", k, !measured ? null : indexed.Count > 0 ? indexed.Sum(j => j.H * Index(j.X)!.Value) / indexed.Sum(j => j.H) : 1.0);
            _f.Put(e + "Eng share [r]", k, r.Eng + r.Draft > 0 ? r.Eng / (r.Eng + r.Draft) : 0);
            _f.Put(e + "Draft share [r]", k, r.Eng + r.Draft > 0 ? r.Draft / (r.Eng + r.Draft) : 0);   // row 10574: the other half of "Eng / Draft Split"
            _f.Put(e + "All hours incl. leave [h]", k, r.Available + r.LeaveHours);

            var mine = recent.Where(t => x.Ids.Contains(t.Emp, Ic)).ToList();
            var places = mine.Where(t => !Bd.Contains(t.W1) && !Leave.Contains(t.W1) && !BillableTime(t))
                .GroupBy(t => past.ContainsKey(t.W1) ? "non-billable time on projects" : _master.TryGetValue(t.W1, out var m) && m.Name.Length > 0 ? $"{m.Name} ({t.W1})" : "overhead " + t.W1, Ic)
                .Select(g => (g.Key, H: g.Sum(t => t.Hours))).Where(g => g.H > 0.5).OrderByDescending(g => g.H).ToList();
            _f.Put(e + "Non-billable hours [h]", k, places.Sum(g => g.H));
            for (var n = 0; n < Math.Min(2, places.Count); n++) _f.Put(e + "Largest non-billable places [h]", $"{k}/{n + 1} {places[n].Key}", places[n].H);

            _f.Put(e + "Billed fee per hour [$]", k, x.PerHour);
            _f.Put(e + "Average project fee [$]", k, x.Jobs.Any(j => j.H > 0) ? x.Jobs.Where(j => j.H > 0).Average(j => j.X.Fee) : 0);
            var hired = x.Ids.Where(id => _company.ContainsKey(id) && time.Any(t => Ic.Equals(t.Emp, id))).Select(id => _company[id].Hired).Where(d => d.HasValue).Min();
            _f.Put(e + "Tenure, years [2dp]", k, hired is DateTime h ? Math.Max(0, (_today - h).TotalDays / 365.25) : (double?)null);
            _f.Text(e + "Primary type [n]", k, x.Type);
            var peers = x.PerHour > 0 && x.Type.Length > 0 ? people.Where(o => o.P.Id != k && o.Graded && o.PerHour > 0 && Ic.Equals(o.Type, x.Type)).Select(o => o.PerHour).ToList() : new();
            var enough = peers.Count >= 2;
            _f.Put(e + "Peers of the same type [n]", k, enough ? (double)peers.Count : 0);
            _f.Put(e + "Peer median fee per hour [$]", k, enough ? Median(peers) : (double?)null);
            _f.Put(e + "vs Peers [r]", k, enough ? x.PerHour / Median(peers) : (double?)null);

            var ever = time.Where(t => x.Ids.Contains(t.Emp, Ic)).ToList();
            var made = ever.Where(t => t.Code is 10 or 20 or 30 && past.ContainsKey(t.W1)).GroupBy(t => t.W1, Ic).Select(g => (X: past[g.Key], H: g.Sum(t => t.Hours))).ToList();
            var madeRated = made.Where(j => !j.X.Early).ToList();
            var here = ever.Where(t => !Leave.Contains(t.W1)).Sum(t => t.Hours);
            _f.Put(e + "Whole history, production hours [h]", k, made.Sum(j => j.H));
            _f.Put(e + "Whole history, billed fee per hour [$]", k, madeRated.Sum(j => j.H) > 0 ? madeRated.Sum(j => j.H * j.X.PerHour) / madeRated.Sum(j => j.H) : 0);
            _f.Put(e + "Whole history, billable % [r]", k, here > 0 ? (ever.Where(BillableTime).Sum(t => t.Hours) + 0.5 * ever.Where(t => Bd.Contains(t.W1)).Sum(t => t.Hours)) / here : 0);
            _f.Put(e + "Whole history, projects [n]", k, (double)made.Count(j => j.H > 0));

            var (now, was) = (late.GetValueOrDefault(k), soon.GetValueOrDefault(k));
            var both = wobble.HasValue && now.HasValue && was.HasValue;
            _f.Put(e + "Trend, 4 quarters before, KOR method [r]", k, both ? was : null);
            _f.Put(e + "Trend, last 4 quarters, KOR method [r]", k, both ? now : null);
            _f.Text(e + "Trend word, KOR method [n]", k, !both ? "" : Math.Abs(now!.Value - was!.Value) <= wobble ? "Steady" : now > was ? "Improving" : "Slipping");

            foreach (var j in x.Jobs)
            {
                var wk = k + "/" + j.X.J.W1;
                if (j.H <= 0) { _f.Put(e + "working, time corrections [h]", wk, j.H); continue; }
                _f.Put(e + "working, hours on the job [h]", wk, j.H);
                _f.Put(e + "working, job billed per hour [$]", wk, j.X.Early ? (double?)null : j.X.PerHour);
                _f.Put(e + "working, times typical, KOR method [r]", wk, Index(j.X));
                if (!j.X.Early && typical.TryGetValue(BandOf(j.X.Fee), out var usual)) _f.Groups.TryAdd(e + "working, typical billed per hour by job size [$]", new Dictionary<string, double>(Ic));
                if (!j.X.Early && typical.TryGetValue(BandOf(j.X.Fee), out usual)) _f.Groups[e + "working, typical billed per hour by job size [$]"][BandOf(j.X.Fee)] = usual;
            }

            // "A former Deltek ID with exactly this person's first and last name", not on the approved list.
            if (given.TryGetValue(k, out var name) && name.First.Length > 0 && name.Last.Length > 0 && Current(k))
            {
                var same = given.Where(g => Ic.Equals(g.Value.First, name.First) && Ic.Equals(g.Value.Last, name.Last)).Select(g => g.Key).ToList();
                if (same.Count(Current) == 1) foreach (var old in same.Where(id => !Current(id) && !ApprovedLinks.ContainsKey(id))) _f.Put(e + "Possible earlier ID [n]", old + ">" + k, 1.0);
            }
        }
        SavedGrades(e, people.Select(x => (x.P.Id, x.Ids)).ToList());

        // The raw rows behind the two groups that may be empty (ProofRegistry.MayBeEmpty), counted here so an empty group can be read
        // against what Deltek holds: the time rows before any netting, and every ID that shares a name.
        var shownIds = people.SelectMany(x => x.Ids).ToHashSet(Ic);
        var theirs = recent.Where(t => shownIds.Contains(t.Emp) && t.Code is 10 or 20 or 30 && past.ContainsKey(t.W1)).ToList();
        var personJobs = people.Sum(x => x.Jobs.Count);
        var netted = theirs.GroupBy(t => (Who(t.Emp), t.W1.ToUpperInvariant())).Count();
        _notes.Add($"P1 time corrections, raw: {theirs.Count} production time rows since {since:yyyy-MM-dd} of the {people.Count} people shown, {theirs.Count(t => t.Hours < 0)} of them with negative hours; netted, {netted} person-jobs, {people.Sum(x => x.Jobs.Count(j => j.H <= 0))} with net hours of 0 or less beyond a cent of an hour, {netted - personJobs} netting to nothing (not listed), {people.Sum(x => x.Jobs.Count(j => j.H > 0))} above 0");
        var shared = given.Where(g => g.Value.First.Length > 0 && g.Value.Last.Length > 0).GroupBy(g => g.Value.First + "|" + g.Value.Last, Ic).Where(g => g.Count() > 1).ToList();
        var former = shared.SelectMany(g => g).Where(g => !Current(g.Key)).Select(g => g.Key).ToList();
        _notes.Add($"P1 possible earlier IDs, raw: {_raw.Rows("EM").Count()} EM rows, {given.Count} IDs; {shared.Count} names are held by more than one ID ({string.Join("; ", shared.Select(g => string.Join("+", g.Select(x => x.Key + (Current(x.Key) ? "" : " left")))))}); of their {former.Count} IDs that have left, {former.Count(ApprovedLinks.ContainsKey)} are approved links; possible earlier IDs shown: {(_f.Groups.TryGetValue(e + "Possible earlier ID [n]", out var poss) ? poss.Count : 0)}");
    }

    /// <summary>D35: a saved row is of today's rule when it carries that rule's number (1, the rule of 22 Dec 2026), and only then. A row saved
    /// before migration 018 has none, and so has every row of a read kept before this side asked for it.</summary>
    internal static bool OfTodaysRule(string[] savedRow) => savedRow.Length > 6 && savedRow[6].Trim() == "1";

    /// <summary>The saved quarterly grades of a person, from KOR's own rows: those made by today's rule, one a quarter, the
    /// current ID's first.</summary>
    private void SavedGrades(string e, List<(string Id, List<string> Ids)> people)
    {
        var all = _raw.Rows("KorScores").ToList();
        var saved = all.Where(OfTodaysRule).Select(r => (Id: r[0], On: RawDeltek.Date(r[1])!.Value.Date, Score: double.Parse(r[2], CultureInfo.InvariantCulture), Grade: r[3], Time: double.Parse(r[4], CultureInfo.InvariantCulture), Value: double.Parse(r[5], CultureInfo.InvariantCulture))).ToList();
        string shown = e + "saved grades as shown, KOR rows [n]", change = e + "saved grades, first to last, KOR rows [n]";
        _f.Declare(change);
        foreach (var (id, ids) in people)
        {
            var mine = saved.Where(s => ids.Contains(s.Id, Ic)).GroupBy(s => s.On).Select(g => g.OrderBy(s => Ic.Equals(s.Id, id) ? 0 : 1).First()).OrderBy(s => s.On).ToList();
            if (mine.Count < 2) { _f.Text(shown, id + " Status", "Collecting data — trend appears after 2 quarters"); continue; }
            var (first, last) = (mine[0], mine[^1]);
            var moved = last.Score - first.Score;
            _f.Text(shown, id + " Latest Quarter", $"{last.Score:0} ({last.Grade})");
            _f.Text(shown, id + " Trajectory", moved > 3 ? "↑ Improving" : moved < -3 ? "↓ Declining" : "→ Stable");
            _f.Text(shown, id + " Recent Quarters", string.Join(" → ", mine.TakeLast(8).Select(s => s.Grade)));
            _f.Text(change, id, $"{first.Grade} → {last.Grade} over {mine.Count} quarters ({moved.ToString("+0;-0;0", CultureInfo.InvariantCulture)} pts)");
        }
        _notes.Add($"P1 saved grades: {all.Count} rows in KorTransmittals, {saved.Count} of them carry today's rule number, dates {string.Join(", ", saved.GroupBy(s => s.On).OrderBy(g => g.Key).Select(g => $"{g.Key:yyyy-MM-dd} x{g.Count()}"))}");
    }
}

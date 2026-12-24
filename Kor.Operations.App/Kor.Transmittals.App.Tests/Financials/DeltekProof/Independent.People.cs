#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>Staff Utilization and Analytics. A score is a KOR method, not a Deltek figure: its inputs are summed here from raw rows,
/// then the PUBLISHED formula is worked again for every person, with this file's own solver.</summary>
internal sealed partial class Independent
{
    private static bool BillableTime(Time t) => t.Code is not (70 or 80) && ClientJob(t.W1);

    /// <summary>The weeks a person was available in the <paramref name="days"/> ending <paramref name="today"/> (row 10572, item 6), worked
    /// out here and not taken from the app: the days over 7 for a person hired on or before the first day, or with no hire date; from
    /// a later hire date, the Mondays to Fridays from it to today over 5 (whole weeks times 5, plus the weekdays of the days left over).</summary>
    internal static double StaffWeeks(DateTime today, int days, DateTime? hired)
    {
        var first = today.Date.AddDays(1 - days);
        if (hired is not DateTime h || h.Date <= first) return days / 7.0;
        var span = (today.Date.AddDays(1) - h.Date).Days;
        if (span <= 0) return 0;
        var weekdays = span / 7 * 5;
        for (var i = 0; i < span % 7; i++)
            if (h.Date.AddDays(i).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) weekdays++;
        return weekdays / 5.0;
    }

    /// <summary>The periods the page offers on a day, worked out here: five of whole weeks, and the year to date from the year's 28th day (a
    /// shorter one would cut the 4-week average short). From 1 to 27 January there are five, from the 28th six.</summary>
    internal static IReadOnlyList<(string Label, int Days)> StaffPeriods(DateTime today)
    {
        var periods = new List<(string, int)> { ("4 weeks", 28), ("8 weeks", 56), ("12 weeks", 84), ("26 weeks", 182), ("52 weeks", 364) };
        if (today.DayOfYear >= 28) periods.Add(("Year to date", today.DayOfYear));
        return periods;
    }

    private void Staff()
    {
        var active = _company.Where(c => c.Value.Active).Select(c => c.Key).ToList();
        var byPerson = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).ToLookup(t => t.Emp, Ic);
        foreach (var (label, days) in StaffPeriods(_today))
        {
            var p = $"8 Staff Utilization / {label} / ";
            foreach (var id in active)
            {
                double Since(int n) => byPerson[id].Where(t => t.Date >= _today.AddDays(1 - n)).Sum(t => t.Hours);
                var rows = byPerson[id].Where(t => t.Date >= _today.AddDays(1 - days)).ToList();
                // A13: availability starts at the hire date (EMCompany, raw). Row 10572, item 6: from a hire date inside the period, in working days.
                var weeks = StaffWeeks(_today, days, _company[id].Hired);
                var hours = rows.Sum(t => t.Hours);
                var leave = rows.Where(t => Leave.Contains(t.W1)).Sum(t => t.Hours);
                var billable = rows.Where(BillableTime).Sum(t => t.Hours);
                var cost = (double)rows.Sum(t => t.Amount * JobFx(t.W1, t.Date));
                var available = 37.5 * weeks - leave;
                _f.Put(p + "This Week [h]", id, Since(7));
                _f.Put(p + "4-Wk Avg [h]", id, Since(28) / 4);
                _f.Put(p + "Period Total [h]", id, hours);
                _f.Put(p + "Period Avg [h]", id, weeks > 0 ? hours / weeks : 0);
                _f.Put(p + "Overtime [h]", id, rows.Sum(t => t.Ot));
                _f.Put(p + "Leave [h]", id, leave);
                _f.Put(p + "Labor Cost [$]", id, cost);
                _f.Put(p + "OT Cost [$]", id, (double)rows.Sum(t => t.OtAmt * JobFx(t.W1, t.Date)));
                _f.Put(p + "Cost per billable hour [$]", id, billable > 0 ? cost / billable : (double?)null);
                _f.Put(p + "Billable % [r]", id, hours > 0 ? billable / hours : (double?)null);
                _f.Put(p + "Projects [n]", id, (double)rows.Where(t => ClientJob(t.W1)).GroupBy(t => t.W1, Ic).Count(g => Math.Abs(g.Sum(t => t.Hours)) >= 0.005));   // a job whose hours net to zero is not counted, as the hours detail does not list it (package 5, 3-26)
                _f.Put(p + "Utilization % [r]", id, rows.Count == 0 || available < 37.5 ? null : (hours - leave) / available);
                StaffDetails(p, id, days, rows.Count > 0, Since(28) / 4, hours, leave, weeks, Since(7));
            }
        }
    }

    private sealed class Past
    {
        public Job J = null!;
        public double Fx, Fee, Size, Billed, Eng, Draft, All, Cost, Sub, Ar, Old, Owed, OwedOld, EngBudget, DraftBudget;
        public double Production => Eng + Draft;
        /// <summary>A3: a posting before 2019 holds labour, so the timesheets (from 1 January 2019) do not hold all the job's hours.</summary>
        public bool Early;
        public double PerHour => !Early && Production > 0 ? Billed / Production : 0;
    }

    private void Analytics()
    {
        foreach (var (old, now) in ApprovedLinks) _f.Put("9 Analytics / approved ID links [n]", old + ">" + now, 1.0);
        var time = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).ToList();
        var byJob = time.ToLookup(t => t.W1, Ic);
        var arByJob = _ar.ToLookup(a => a.W1, Ic);
        var before2019 = _postings.Where(p => string.CompareOrdinal(p.Period, "201901") < 0).GroupBy(p => p.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(p => p.Labour), Ic);
        // A3, by the raw rows: any posting before 2019 with labour on it, whatever the rows add up to.
        var early = _postings.Where(p => string.CompareOrdinal(p.Period, "201901") < 0 && p.Labour != 0).Select(p => p.W1).ToHashSet(Ic);
        var past = new Dictionary<string, Past>(Ic);
        foreach (var j in Jobs.Values)
        {
            var rows = byJob[j.W1].ToList();
            var x = new Past { J = j, Fx = j.Fx, Fee = j.Fee * j.Fx, Size = j.Fee * j.Fx, Billed = j.Billed * j.Fx, Sub = j.Sub * j.Fx, EngBudget = j.EngBudget, DraftBudget = j.DraftBudget, Ar = j.Ar * j.Fx };
            x.Eng = rows.Where(t => t.Code is 10 or 30).Sum(t => t.Hours);
            x.Draft = rows.Where(t => t.Code == 20).Sum(t => t.Hours);
            x.All = rows.Sum(t => t.Hours);
            x.Early = early.Contains(j.W1);
            // Labour at the timesheets' own amounts (codes 10 to 60), plus what was posted before they begin (finding 12).
            x.Cost = (double)rows.Where(t => CostCodes.Contains(t.Code)).Sum(t => t.Amount) * j.Fx + (double)Of(before2019, j.W1) * j.Fx;
            x.Old = (double)arByJob[j.W1].Where(a => OpenAr(a) && DaysOld(a.Age) > 90).Sum(a => a.Balance) * j.Fx;
            foreach (var inv in arByJob[j.W1].GroupBy(a => a.Invoice, Ic))
            {
                var balance = (double)inv.Sum(a => a.Balance) * j.Fx;
                if (inv.Sum(a => a.Balance) <= 0.004m) continue;
                x.Owed += balance;
                if (DaysOld(inv.Max(a => a.Age)) > 90) x.OwedOld += balance;
            }
            past[j.W1] = x;
        }

        var invoiceDays = Invoices.Where(e => e.Date.HasValue).ToLookup(e => e.W1, e => e.Date!.Value, Ic);
        const string p = "9 Analytics / project totals / ";
        foreach (var x in past.Values)
        {
            var k = x.J.W1;
            _f.Put(p + "every job, Total Fee [$]", k, x.Fee);
            // P1 (round 2), by the raw rows: the first to the last day among the job's timesheet rows that hold hours (C4; not rejected, not after today)
            // and its invoice lines (LedgerAR, type IN, the five revenue accounts); -1 when it has neither.
            var worked = byJob[k].Where(t => t.Date.HasValue && t.Hours != 0).Select(t => t.Date!.Value).Concat(invoiceDays[k]).ToList();
            _f.Put(p + "every job, Duration [r]", k, worked.Count == 0 ? -1 : (worked.Max() - worked.Min()).TotalDays / 30.44);
            _f.Put(p + "every job, Billed [$]", k, x.Billed);
            _f.Put(p + "every job, Labour cost [$]", k, x.Cost);
            _f.Put(p + "every job, Margin [$]", k, x.Billed - x.Cost - x.Sub - x.Cost * Overhead);
            _f.Put(p + "every job, Eng hours [h]", k, x.Eng);
            _f.Put(p + "every job, Draft hours [h]", k, x.Draft);
            _f.Put(p + "every job, All hours [h]", k, x.All);
            // Item 1: no rate on a job with a posting before 2019 that holds labour (x.Early, from the raw postings).
            _f.Put(p + "every job, Fee per hour [$]", k, LeftOut(x) ? 0 : Ratio(x.Fee, x.Production));
            _f.Put(p + "every job, Net fee per hour [$]", k, LeftOut(x) ? 0 : Ratio(x.Fee - x.Sub, x.Production));
            _f.Put(p + "every job, Sub cost [$]", k, x.Sub);
            _f.Put(p + "every job, AR [$]", k, x.Ar);
            _f.Put(p + "every job, AR 90+ [$]", k, x.Old);
            AnalyticsDetails(p, x, byJob[k].ToList());
        }
        foreach (var g in Invoices.Where(e => past.ContainsKey(e.W1)).GroupBy(e => (W: e.W1.ToUpperInvariant(), e.Period)))
            if (g.Sum(e => e.Amount) != 0) _f.Put(p + "every job, invoices by month [$]", g.Key.W + "/" + g.Key.Period, -(double)g.Sum(e => e.Amount * JobFx(e.W1, e.Period)));
        var shown = past.Values.Where(x => x.Production > 0 && x.Fee > 0).ToList();
        var sample = shown.Where(x => x.Production >= 50).ToList();
        var rated = sample.Where(x => !LeftOut(x)).ToList();   // item 1: the median and its count leave out the jobs with labour before 2019
        var closed = sample.Where(x => !x.Early && !x.J.M.Active && x.EngBudget + x.DraftBudget > 0).Select(x => x.Production / (x.EngBudget + x.DraftBudget)).ToList();
        _f.One(p + "Projects shown [n]", (double)shown.Count);
        _f.One(p + "Total Fee [$]", shown.Sum(x => x.Fee));
        _f.One(p + "Eng share [r]", shown.Sum(x => x.Eng) / shown.Sum(x => x.Production));
        _f.One(p + "Median fee per hour [$]", Median(rated.Select(x => x.Fee / x.Production)));
        _f.One(p + "Median fee per hour, jobs in the sample [n]", (double)rated.Count);
        _f.One(p + "Budget accuracy, KOR method [r]", (double)closed.Count(r => r is >= 0.5 and <= 1.5) / closed.Count);
        _f.One(p + "Typical error, KOR method [r]", Median(closed.Select(r => Math.Abs(r - 1))));
        // "Firm billable %": every hour booked up to today, every employee, as its definition says (row 3-29: it counted hours dated ahead).
        var ever = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).ToList();
        _f.One(p + "Firm billable % [r]", ever.Where(BillableTime).Sum(t => t.Hours) / ever.Sum(t => t.Hours));
        _f.One(p + "Total sub cost [$]", shown.Sum(x => x.Sub));
        _f.One(p + "Total AR outstanding [$]", shown.Sum(x => x.Ar));

        AnalyticsTables(shown);       // item 2: Fee Bands, Construction Type, YoY Trend
        AnalyticsTableRates(shown);   // their dollars-per-hour columns, with the rule of item 1
        var (pm, dm) = (ManagerNames(shown.Select(x => x.J.M.Pm)), ManagerNames(shown.Select(x => x.J.Dm)));
        Managers("PM Summary", shown, x => pm(x.J.M.Pm), x => (x.EngBudget, x.Eng));
        Managers("DM Summary", shown, x => dm(x.J.Dm), x => (x.DraftBudget, x.Draft));
        People(past, time);
        Prove1Analytics(past, shown, time);   // row 10574
    }

    private void Managers(string view, List<Past> shown, Func<Past, string> who, Func<Past, (double Budget, double Hours)> scored)
    {
        var p = $"9 Analytics / {view} / ";
        // Round 1, 24: the jobs with nobody named are one line of the view, with totals and no score.
        var nobody = shown.Where(x => who(x).Length == 0).ToList();
        if (nobody.Count > 0) Totals("No manager named", nobody, Rate(nobody, x => x.Fee));
        // A3: a rate is over the jobs whose hours are whole.
        static double Rate(IEnumerable<Past> jobs, Func<Past, double> money)
        {
            var whole = jobs.Where(x => !x.Early).ToList();
            var hours = whole.Sum(x => x.Production);
            return hours > 0 ? whole.Sum(money) / hours : 0;
        }
        void Totals(string name, List<Past> jobs, double perHour)
        {
            _f.Put(p + "Projects [n]", name, (double)jobs.Count);
            _f.Put(p + "Total Fee [$]", name, jobs.Sum(x => x.Fee));
            _f.Put(p + "% Billed [r]", name, jobs.Sum(x => x.Billed) / jobs.Sum(x => x.Fee));
            _f.Put(p + "Eng hours [h]", name, jobs.Sum(x => x.Eng));
            _f.Put(p + "Draft hours [h]", name, jobs.Sum(x => x.Draft));
            _f.Put(p + "Fee per hour [$]", name, perHour);
            _f.Put(p + "Sub % of fee [r]", name, jobs.Sum(x => x.Sub) / jobs.Sum(x => x.Fee));
            _f.Put(p + "AR 90+ [$]", name, jobs.Sum(x => x.Old));
        }

        var groups = shown.Where(x => who(x).Length > 0).GroupBy(who, Ic).Select(g =>
        {
            // C3 (round 3): a job with labour before 2019 (Early, from the raw postings) is out of delivery and estimation.
            var rated = g.Where(x => !x.Early).Select(scored).Where(b => b.Budget > 0).ToList();
            var estimated = g.Where(x => !x.Early && !x.J.M.Active).Select(scored).Where(b => b.Budget > 0 && b.Hours > 0).ToList();   // closed jobs only (Ian 21 Dec, 10)
            return (Name: g.Key, Rows: g.ToList(), PerHour: Rate(g, x => x.Fee), Rated: Rate(g, x => x.Billed),   // billed, not fee (Ian 21 Dec, 11)
               
                Delivery: rated.Count == 0 ? 50 : 100.0 * rated.Count(b => b.Hours <= b.Budget * 1.35) / rated.Count,
                // P7 (round 2), from the raw rows: the errors of the closed jobs as a share of the hours estimated on them (it was their mean in hours).
                Error: estimated.Count == 0 ? (double?)null : estimated.Sum(b => Math.Abs(b.Budget - b.Hours)) / estimated.Sum(b => b.Budget),
                Ar: g.Sum(x => x.Owed) > 0 ? 100 * (1 - g.Sum(x => x.OwedOld) / g.Sum(x => x.Owed)) : 100);
        }).ToList();
        // Rank share 0-100: beaten by none = 100, ties share the middle.
        static double Rank(double mine, List<double> all, bool lowIsGood)
            => all.Count < 2 ? 50 : 100 * (all.Count(v => lowIsGood ? v > mine : v < mine) + 0.5 * (all.Count(v => v == mine) - 1)) / (all.Count - 1);
        var errors = groups.Where(g => g.Error.HasValue).Select(g => g.Error!.Value).ToList();
        var rates = groups.Where(g => g.Rated > 0).Select(g => g.Rated).ToList();
        foreach (var g in groups)
        {
            var estimation = g.Error is double e ? Rank(e, errors, true) : 50;
            var revenue = g.Rated > 0 ? Rank(g.Rated, rates, false) : 50;
            Totals(g.Name, g.Rows, g.PerHour);
            _f.Put(p + "Score part Delivery, KOR method [r]", g.Name, g.Delivery);
            _f.Put(p + "Score part Estimation, KOR method [r]", g.Name, estimation);
            _f.Put(p + "Score part Revenue, KOR method [r]", g.Name, revenue);
            _f.Put(p + "Score part AR, KOR method [r]", g.Name, g.Ar);
            _f.Put(p + "Score, KOR method [n]", g.Name, Math.Round(0.3 * g.Delivery + 0.3 * estimation + 0.2 * revenue + 0.2 * g.Ar, 0));
        }
    }


    private void People(Dictionary<string, Past> past, List<Time> time)
    {
        const string p = "9 Analytics / Performance Summary / ";
        foreach (var row in Grade(past, time))
        {
            _f.Put(p + "Projects [n]", row.Id, (double)row.Jobs);
            _f.Put(p + "Eng hours, 24 months [h]", row.Id, row.Eng);
            _f.Put(p + "Draft hours, 24 months [h]", row.Id, row.Draft);
            _f.Put(p + "Billable hours incl. half BD [h]", row.Id, row.Billable);
            _f.Put(p + "BD hours [h]", row.Id, row.BdHours);
            _f.Put(p + "Leave hours [h]", row.Id, row.LeaveHours);
            _f.Put(p + "Available hours [h]", row.Id, row.Available);
            _f.Put(p + "Billable % [r]", row.Id, row.Available > 0 ? row.Billable / row.Available : 0);
            _f.Put(p + "Fee credited [$]", row.Id, row.Credit);
            _f.Put(p + "Value index, KOR method [r]", row.Id, row.Value);
            _f.Put(p + "Score, KOR method [n]", row.Id, row.Score);
        }
    }

    private sealed record Person(string Id, int Jobs, double Eng, double Draft, double Billable, double BdHours, double LeaveHours, double Available, double Credit, double Value, double? Score);

    /// <summary>Package 6 (D31): a role whose hours net below zero is a correction of the other: it comes off that one, and neither is below zero.</summary>
    internal static (double Eng, double Draft) Netted(double eng, double draft)
        => eng < 0 ? (0, Math.Max(0, draft + eng)) : draft < 0 ? (Math.Max(0, eng + draft), 0) : (eng, draft);

    /// <summary>The value half's jobs (Ian 23 Dec, #160720): every job with 50 or more hours by the team since 1 January 2020, each person's hours in it under all
    /// their IDs, and its weight: its hours up to 1,000, halved for every eight calendar quarters of its age. The age is the average over its hours of how many
    /// quarters before the newest quarter of any time they were booked, a person's net hours in a quarter counting only when above zero.</summary>
    private List<(Past X, Dictionary<string, double> Team, double Weight)> ValueTeams(Dictionary<string, Past> past, List<Time> time, Func<Past, double?> index)
    {
        static int QuarterNumber(DateTime d) => d.Year * 4 + (d.Month - 1) / 3;
        var lines = time.Where(t => t.Emp.Length > 0 && t.Date >= new DateTime(2020, 1, 1)).ToList();
        if (lines.Count == 0) return new();
        var newest = lines.Max(t => QuarterNumber(t.Date!.Value));
        var teams = new List<(Past X, Dictionary<string, double> Team, double Weight)>();
        foreach (var job in lines.Where(t => t.Code is 10 or 20 or 30 && past.ContainsKey(t.W1)).GroupBy(t => t.W1, Ic))
        {
            var x = past[job.Key];
            var team = job.GroupBy(t => ApprovedLinks.GetValueOrDefault(t.Emp, t.Emp), Ic).Select(p => (p.Key, H: p.Sum(t => t.Hours))).Where(p => p.H > 0).ToDictionary(p => p.Key, p => p.H, Ic);
            var total = team.Values.Sum();
            if (total < 50 || x.Billed <= 0 || index(x) is null) continue;
            var booked = job.GroupBy(t => (Id: t.Emp.ToUpperInvariant(), Back: newest - QuarterNumber(t.Date!.Value))).Select(b => (b.Key.Back, H: b.Sum(t => t.Hours))).Where(b => b.H > 0).ToList();
            var quartersOld = booked.Sum(b => b.H * b.Back) / booked.Sum(b => b.H);
            teams.Add((x, team, Math.Min(total, 1000) / 1000 / Math.Pow(2, quartersOld / 8)));
        }
        return teams;
    }

    private List<Person> Grade(Dictionary<string, Past> past, List<Time> time)
    {
        var since = _today.AddMonths(-24);
        string Who(string id) => ApprovedLinks.GetValueOrDefault(id, id);
        static int Band(double fee) => fee < 25e3 ? 0 : fee < 50e3 ? 1 : fee < 100e3 ? 2 : fee < 250e3 ? 3 : fee < 500e3 ? 4 : fee < 1e6 ? 5 : 6;
        var typical = past.Values.Where(x => x.Production >= 50 && x.Billed > 0 && !x.Early).GroupBy(x => Band(x.Size)).ToDictionary(g => g.Key, g => Median(g.Select(x => x.PerHour)));
        double? Index(Past x) => !x.Early && typical.TryGetValue(Band(x.Size), out var m) && m > 0 ? Math.Min(3, x.PerHour / m) : null;

        var recent = time.Where(t => t.Date >= since && t.Emp.Length > 0).ToList();
        var made = recent.Where(t => t.Code is 10 or 20 or 30 && past.ContainsKey(t.W1)).ToList();
        var teams = ValueTeams(past, time, Index);
        var people = teams.SelectMany(t => t.Team.Keys).Distinct(Ic).ToList();
        var at = people.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, Ic);
        var n = people.Count;
        var a = new double[n, n];
        var b = new double[n];
        for (var i = 0; i < n; i++) a[i, i] = 8;   // the published ridge strength
        foreach (var (x, team, w) in teams)
        {
            var total = team.Values.Sum();
            var y = Math.Log(Math.Clamp(Index(x)!.Value, 1.0 / 3, 3));
            foreach (var (one, h1) in team)
            {
                b[at[one]] += w * h1 / total * y;
                foreach (var (two, h2) in team) a[at[one], at[two]] += w * h1 / total * h2 / total;
            }
        }
        var effect = Solve(a, b);
        var value = people.ToDictionary(id => id, id => Math.Exp(effect[at[id]]), Ic);

        var rows = new List<(Person P, string Role, bool Graded)>();
        foreach (var id in time.Where(t => t.Emp.Length > 0).Select(t => Who(t.Emp)).Distinct(Ic))
        {
            if (!MayBeGraded(id)) continue;
            var ids = ApprovedLinks.Where(l => Ic.Equals(l.Value, id)).Select(l => l.Key).Append(id).ToList();
            if (ids.Any(NotListed.Contains)) continue;
            var mine = recent.Where(t => ids.Contains(t.Emp, Ic)).ToList();
            var jobs = made.Where(t => ids.Contains(t.Emp, Ic)).GroupBy(t => t.W1, Ic).Select(g => (X: past[g.Key], H: g.Sum(t => t.Hours))).Where(g => Math.Abs(g.H) > 0.004).ToList();
            var (eng, draft) = Netted(mine.Where(t => t.Code is 10 or 30 && past.ContainsKey(t.W1)).Sum(t => t.Hours), mine.Where(t => t.Code == 20 && past.ContainsKey(t.W1)).Sum(t => t.Hours));
            var bd = mine.Where(t => Bd.Contains(t.W1)).Sum(t => t.Hours);
            var leave = mine.Where(t => Leave.Contains(t.W1)).Sum(t => t.Hours);
            var billable = mine.Where(BillableTime).Sum(t => t.Hours) + 0.5 * bd;
            var available = Math.Max(0, mine.Sum(t => t.Hours) - leave);
            var career = time.Where(t => ids.Contains(t.Emp, Ic) && t.Code is 10 or 20 or 30 && ids.Contains(t.Emp, Ic) && past.ContainsKey(t.W1)).Sum(t => t.Hours);
            var count = jobs.Count(g => g.H > 0);
            if (!(available > 0 && count > 0) && career <= 0) continue;
            rows.Add((new Person(id, count, eng, draft, billable, bd, leave, available, jobs.Sum(g => g.H * g.X.PerHour), value.GetValueOrDefault(id, 1), null),
                eng >= draft ? "Engineering" : "Drafting", eng + draft >= 500 && value.ContainsKey(id)));
        }
        var result = new List<Person>();
        foreach (var role in rows.GroupBy(r => r.Graded ? r.Role : ""))
        {
            var typicalBillable = Median(role.Select(r => r.P.Billable / r.P.Available));
            var typicalValue = Median(role.Select(r => r.P.Value));
            foreach (var r in role)
                result.Add(!r.Graded || role.Count() < 2 ? r.P : r.P with
                {
                    Score = Math.Round(Math.Clamp(75 + 0.4 * (r.P.Billable / r.P.Available / typicalBillable * 100 - 100) + 0.6 * (r.P.Value / typicalValue * 100 - 100), 0, 100), 0),
                });
        }
        return result;
    }

    /// <summary>Solves a symmetric positive system by Cholesky (the app uses Gauss-Jordan, so the two cannot share a slip).</summary>
    private static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        var l = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j <= i; j++)
            {
                var s = a[i, j];
                for (var k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                l[i, j] = i == j ? Math.Sqrt(s) : s / l[j, j];
            }
        var x = (double[])b.Clone();
        for (var i = 0; i < n; i++) { for (var k = 0; k < i; k++) x[i] -= l[i, k] * x[k]; x[i] /= l[i, i]; }
        for (var i = n - 1; i >= 0; i--) { for (var k = i + 1; k < n; k++) x[i] -= l[k, i] * x[k]; x[i] /= l[i, i]; }
        return x;
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>The Deltek side of the cases added for the proof registry (row 10473), from the same raw rows and by the written
/// definitions. It calls no app code.</summary>
internal sealed partial class Independent
{
    private Dictionary<string, string[]>? _custom;
    /// <summary>The project-level custom fields (phase, task both blank), one row per job.</summary>
    private string[]? CustomOf(string w1)
    {
        if (_custom is null)
        {
            _custom = new(Ic);
            foreach (var r in _raw.Rows("Custom").Where(r => Blank(r[1]) && Blank(r[2]))) _custom.TryAdd(r[0].Trim(), r);
        }
        return _custom.GetValueOrDefault(w1);
    }
    private string PhaseOf(string w1) => CustomOf(w1) is { Length: > 8 } r ? r[8].Trim() : "";

    private void OverviewDetails(string p, List<Job> jobs)
    {
        var measured = jobs.Where(j => (_extra.GetValueOrDefault(j.W1)?.Gfa ?? 0) > 0).ToList();
        _f.One(p + "Average fee per square foot [$]", measured.Count == 0 ? 0 : measured.Sum(j => j.Fee * j.Fx) / (double)measured.Sum(j => _extra[j.W1].Gfa));
        // "Inspections included": 99999 or more on any project-level line is Unlimited, none is Not set (0).
        var included = _raw.Rows("Custom").Where(r => Blank(r[1])).GroupBy(r => r[0].Trim(), Ic)
            .ToDictionary(g => g.Key, g => g.Select(r => RawDeltek.Num(r[7])).Where(v => v > 0).ToList(), Ic);
        var figures = new[] { AppFigures.DriverShares, AppFigures.DriverAmounts, AppFigures.DriverHours }.ToDictionary(g => g, _ => 0);
        _f.Declare(p + "detail Risk Drivers listed [n]");
        foreach (var j in jobs)
        {
            var k = j.W1;
            _f.Text(p + "grid Project Manager [n]", k, PersonName(j.M.Pm));
            _f.Text(p + "grid Drafting Manager [n]", k, PersonName(j.Dm));
            var past = j.PublishedFee > 0 ? (j.Billed - j.PublishedFee) * j.Fx : 0;
            _f.Put(p + "detail Burn Risk flag [n]", k, j.Budget > 0 && j.Spent / j.Budget - (j.Fee > 0 ? j.Billed / j.Fee : 0) > 0.15 ? 1.0 : 0.0);
            _f.Put(p + "detail Over Budget flag [n]", k, j.Budget > 0 && j.Spent > j.Budget ? 1.0 : 0.0);
            _f.Put(p + "detail Billed past the original fee flag [n]", k, past > 0.5 ? 1.0 : 0.0);
            var visits = included.GetValueOrDefault(k) ?? new();
            var limit = visits.Any(v => v >= 99999) ? 99999 : (double)visits.Sum();
            _f.Put(p + "detail Inspections included [n]", k, limit);
            _f.Put(p + "detail Inspections left [n]", k, limit is 0 or 99999 ? (double?)null : limit - j.InspDays);

            // The three most severe: the Delivery Risk itself, then what is over (largest share first), then few hours left.
            // Each with the figures its sentence gives, in the order it gives them (third review, 2-21b: only the word was compared).
            const string share = AppFigures.DriverShares, amount = AppFigures.DriverAmounts, hour = AppFigures.DriverHours;
            var over = new List<(double Share, string Word, (string Group, double Value)[] Says)>();
            if (j.EngBudget > 0 && j.Eng > j.EngBudget) over.Add((j.Eng / j.EngBudget, "engineering over budget", new[] { (share, j.Eng / j.EngBudget - 1) }));
            if (j.DraftBudget > 0 && j.Draft > j.DraftBudget) over.Add((j.Draft / j.DraftBudget, "drafting over budget", new[] { (share, j.Draft / j.DraftBudget - 1) }));
            if (past > 0.5)
            {
                var beyond = j.Billed / j.PublishedFee - 1;
                over.Add((j.Billed / j.PublishedFee, "billed past the fee", beyond >= 0.005 ? new[] { (amount, past), (share, beyond) } : new[] { (amount, past) }));   // a share under half a percent is not written
            }
            var left = j.Budget - j.Spent;
            var engLeft = j.EngBudget - j.Eng;
            var risk = j.Level switch
            {
                4 => new[] { (hour, Shown(j.Spent, 1)) },                                                       // no budget: the hours spent
                0 or 1 => new[] { (share, j.Spent / j.Budget), (share, j.Fee > 0 ? j.Billed / j.Fee : 0) },     // hours used, fee billed
                2 when engLeft < 0 => j.EngBudget > 0 ? new[] { (amount, -engLeft), (share, -engLeft / j.EngBudget) } : new[] { (amount, -engLeft) },
                _ => new[] { (amount, engLeft) },
            };
            var drivers = (j.Level == 3 ? Enumerable.Empty<(string, (string, double)[])>() : new[] { ("Delivery Risk", risk) }).Concat(over.OrderByDescending(o => o.Share).Select(o => (o.Word, o.Says)));
            if (j.Budget > 0 && left >= 0 && left < 0.15 * j.Budget) drivers = drivers.Append(("few hours left", new[] { (share, 0.15), (share, left / j.Budget) }));
            foreach (var ((word, says), rank) in drivers.Take(3).Select((d, i) => (d, i + 1)))
            {
                _f.Text(p + "detail Risk Drivers listed [n]", $"{k}/{rank}", word);
                foreach (var ((group, value), i) in says.Select((v, i) => (v, i + 1))) { _f.Put(p + group, $"{k}/{rank}/{i}", value); figures[group]++; }
            }
        }
        foreach (var (group, n) in figures) _f.Put(p + group, AppFigures.DriverCount, (double)n);   // so that a day with none still compares
    }

    private void AnalyticsDetails(string p, Past x, List<Time> rows)
    {
        var k = x.J.W1;
        static double? Day(DateTime? d) => d is DateTime v ? v.Year * 10000 + v.Month * 100 + v.Day : null;
        double Code(int c) => rows.Where(t => t.Code == c).Sum(t => t.Hours);
        _f.Text(p + "every job, Project Name [n]", k, x.J.M.Name);
        _f.Text(p + "every job, Project Manager [n]", k, PersonName(x.J.M.Pm));
        _f.Text(p + "every job, Drafting Manager [n]", k, PersonName(x.J.Dm));
        _f.Text(p + "every job, Phase [n]", k, PhaseOf(k));
        _f.Text(p + "every job, Status [n]", k, x.J.M.Status);
        _f.Put(p + "every job, Opened [n]", k, Day(x.J.M.Open));
        _f.Put(p + "every job, Closed [n]", k, Day(x.J.M.Close));
        _f.Put(p + "every job, % Billed [r]", k, Ratio(x.Billed, x.Fee));
        _f.Put(p + "every job, Eng share [r]", k, Ratio(x.Eng, x.Production));
        _f.Put(p + "every job, Draft share [r]", k, Ratio(x.Draft, x.Production));
        _f.Put(p + "every job, Insp hours [h]", k, Code(40));
        _f.Put(p + "every job, Doc prep hours [h]", k, Code(50));
        _f.Put(p + "every job, General hours [h]", k, Code(60));
        _f.Put(p + "every job, Admin hours [h]", k, Code(70));
        _f.Put(p + "every job, Non-billable hours [h]", k, Code(80));
        _f.Put(p + "every job, Billable % [r]", k, Ratio(rows.Where(BillableTime).Sum(t => t.Hours), x.All));
        _f.Put(p + "every job, Eng Budget, KOR method [h]", k, x.EngBudget);
        _f.Put(p + "every job, Draft Budget, KOR method [h]", k, x.DraftBudget);
        _f.Put(p + "every job, Eng Budget less hours [h]", k, x.EngBudget > 0 ? x.EngBudget - x.Eng : 0);
        _f.Put(p + "every job, Draft Budget less hours [h]", k, x.DraftBudget > 0 ? x.DraftBudget - x.Draft : 0);
        _f.Put(p + "every job, Sub % of fee [r]", k, Ratio(x.Sub, x.Fee));
        var visits = rows.Where(t => t.Code == 40 && t.Hours > 0).Select(t => t.Date!.Value.Date).Distinct().ToList();
        var month = new DateTime(_today.Year, _today.Month, 1);
        _f.Put(p + "every job, # Insp [n]", k, (double)visits.Count);
        _f.Put(p + "every job, # Insp last month [n]", k, (double)visits.Count(d => d >= month.AddMonths(-1) && d < month));
        _arByJob ??= _ar.Where(OpenAr).ToLookup(a => a.W1, Ic);
        double Owed(int from, int to) => (double)_arByJob[k].Where(a => a.Age.HasValue && DaysOld(a.Age) >= from && DaysOld(a.Age) <= to).Sum(a => a.Balance) * x.Fx;
        _f.Put(p + "every job, AR 0-30 [$]", k, Owed(int.MinValue + 1, 30));
        _f.Put(p + "every job, AR 31-60 [$]", k, Owed(31, 60));
        _f.Put(p + "every job, AR 61-90 [$]", k, Owed(61, 90));
    }
    private ILookup<string, Receivable>? _arByJob;

    private void StaffDetails(string p, string id, int days, bool any, double fourWeekAverage, double hours, double leave, double weeks, double weekHours)
    {
        var (arrow, status) = StaffArrowAndStatus(days, any, fourWeekAverage, hours, leave, weeks, weekHours);
        _f.Put(p + "Trend arrow [n]", id, arrow);
        _f.Text(p + "Status [n]", id, status);
    }

    /// <summary>The published Staff Utilization rule, worked from raw figures (round 3, C7). <paramref name="weeks"/> is the
    /// weeks available (<see cref="StaffWeeks"/>: the period's days over 7, or from a hire date inside it the working days over 5);
    /// <paramref name="weekHours"/> the hours of the last 7 days.</summary>
    internal static (double? Arrow, string Status) StaffArrowAndStatus(int days, bool any, double fourWeekAverage, double hours, double leave, double weeks, double weekHours)
    {
        // A13, from the raw figures: availability and the period's average run from the hire date; no arrow when the period is
        // the 4 weeks, when the last 7 days hold no time (that week's timesheet is not in), or when the person has 4 weeks or less.
        var average = weeks > 0 ? hours / weeks : 0;
        var available = 37.5 * weeks - leave;
        double? arrow = !any || days <= 28 || weekHours == 0 || weeks <= 4 ? (double?)null : fourWeekAverage > average * 1.10 ? 1 : fourWeekAverage < average * 0.90 ? -1 : 0;
        var share = (hours - leave) / available;
        var short1 = available < 37.5;   // less than one week available
        // Package 5, 3-27: under a week because of the hire date is a new hire, whatever leave was booked.
        return (arrow, !any ? "No time" : short1 && weeks < days / 7.0 && weeks < 1 ? "New hire" : short1 ? "On leave" : share >= 0.90 ? "High" : share >= 0.60 ? "Normal" : "Low");
    }

    /// <summary>"Staff hours detail": one person's 84 days, by job and by week (Monday to Sunday).</summary>
    private void StaffHoursDetail()
    {
        const string p = "8 Staff hours detail / 12 weeks / ";
        var from = _today.AddDays(-83);
        var byPerson = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date >= from && d.Date <= _today).ToLookup(t => t.Emp, Ic);
        foreach (var id in _company.Where(c => c.Value.Active).Select(c => c.Key))
        {
            var mine = byPerson[id].ToList();
            var total = mine.Sum(t => t.Hours);
            foreach (var g in mine.GroupBy(t => t.W1, Ic))
            {
                var hours = g.Sum(t => t.Hours);
                if (Math.Abs(hours) < 0.005) continue;
                _f.Put(p + "job Regular [h]", id + "/" + g.Key, g.Sum(t => t.Reg));
                _f.Put(p + "job Overtime [h]", id + "/" + g.Key, g.Sum(t => t.Ot));
                _f.Put(p + "job % of total [r]", id + "/" + g.Key, total >= 0.005 ? hours / total : (double?)null);   // a share of hours that net to nothing or less is a dash (package 5, 3-26)
            }
            for (var monday = from.AddDays(-(((int)from.DayOfWeek + 6) % 7)); monday <= _today; monday = monday.AddDays(7))
            {
                var week = mine.Where(t => t.Date!.Value.Date >= monday && t.Date.Value.Date < monday.AddDays(7)).ToList();
                var k = id + "/" + monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                _f.Put(p + "week Regular [h]", k, week.Sum(t => t.Reg));
                _f.Put(p + "week Overtime [h]", k, week.Sum(t => t.Ot));
                _f.Put(p + "week Total [h]", k, week.Sum(t => t.Hours));   // row 10574: the Total column of the weeks list
                // A week the 84 days only partly cover is not compared with a full week.
                _f.Put(p + "week vs 37.5 Target [h]", k, monday < from || monday.AddDays(6) > _today ? (double?)null : week.Sum(t => t.Hours) - 37.5);
            }
        }
    }

    /// <summary>"Trend Direction": the 3 months to the latest complete billed month against the 3 before; more than 5% is up or down.</summary>
    private void PartnerTrend(string group, string key, double[] months, int last)
    {
        double? arrow = null;
        if (last >= 6)
        {
            var now = months.Skip(last - 3).Take(3).Sum() / 3;
            var before = months.Skip(last - 6).Take(3).Sum() / 3;
            arrow = now - before > 0.05 * Math.Abs(before) + 0.004 ? 1 : before - now > 0.05 * Math.Abs(before) + 0.004 ? -1 : 0;
        }
        _f.Put(group, key, arrow);
    }

    /// <summary>The BD client card: the contract fee of every job with an invoice to the client, and Deltek's own flags.</summary>
    private void ClientCard()
    {
        const string p = "4 Clients / BD client card / ";
        var flags = new Dictionary<string, string[]>(Ic);
        foreach (var r in _raw.Rows("Client")) flags.TryAdd(r[0].Trim(), r);
        foreach (var g in _ar.Where(a => a.Client.Length > 0).GroupBy(a => a.Client, Ic))
        {
            var jobs = g.Select(a => a.W1).Distinct(Ic).Where(_master.ContainsKey).Select(w => _master[w]);
            _f.Put(p + "Lifetime Fee, contract fees [$]", g.Key, jobs.Sum(m => (m.Fee ?? 0) * JobFx(m.W1)));
            if (!flags.TryGetValue(g.Key, out var c)) continue;
            foreach (var (name, i) in new[] { ("Prior Work", 2), ("Recommend", 3), ("Government Agency", 4), ("Competitor", 5) })
                _f.Put(p + $"flag {name} [n]", g.Key, c.Length > i ? c[i].Trim().ToUpperInvariant() is "Y" or "YES" or "TRUE" or "1" ? 1.0 : 0.0 : (double?)null);
        }
    }
}

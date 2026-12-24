#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Item 2 of the leftovers (row 10464, 21 Dec): the Fee Bands, Construction Type and YoY Trend tabs of Analytics, from the raw
/// rows: each job's figures are this side's own (PR, the ledgers, tkDetail), grouped here by this side's own reading of the
/// band limits, ProjectCustomTabFields.CustConstructionType and PR.OpenDate. Nothing is taken from the app's rows.
/// COVERS: every column of the three grids bar dollars per hour (Independent.TableRates.cs). DOES NOT COVER: a job the
/// screen's default filter hides (no production hours or no fee), as on the screen.
/// </summary>
internal sealed partial class Independent
{
    private const string Bands = "9 Analytics / Fee Bands / ", Types = "9 Analytics / Construction Type / ", Years = "9 Analytics / YoY Trend / ";

    /// <summary>The seven bands as printed on the screen: lower limit in, upper limit out.</summary>
    private static readonly (string Label, double From)[] BandLimits =
    {
        ("$0 – $25K", 0), ("$25K – $50K", 25_000), ("$50K – $100K", 50_000), ("$100K – $250K", 100_000),
        ("$250K – $500K", 250_000), ("$500K – $1M", 500_000), ("$1M+", 1_000_000),
    };
    private static string BandOf(double fee) => BandLimits.Last(b => fee >= b.From).Label;

    private Dictionary<string, string>? _types;
    /// <summary>The job's construction type, upper case; "(NO TYPE)" when the top-level custom row has none.</summary>
    private string TypeOf(string w1)
    {
        if (_types is null)
        {
            _types = new Dictionary<string, string>(Ic);
            foreach (var r in _raw.Rows("Custom").Where(r => Blank(r[1]) && Blank(r[2]))) _types.TryAdd(r[0].Trim(), r[6].Trim());
        }
        return _types.TryGetValue(w1, out var t) && t.Length > 0 ? t.ToUpperInvariant() : "(NO TYPE)";
    }

    private Dictionary<string, (double Billable, double Overhead)>? _jobHours;
    /// <summary>Per job, the hours not on codes 70 and 80, and the hours on them (not rejected, not after today).</summary>
    private (double Billable, double Overhead) HoursOf(string w1)
    {
        _jobHours ??= _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).GroupBy(t => t.W1, Ic)
            .ToDictionary(g => g.Key, g => (g.Where(t => t.Code is not (70 or 80)).Sum(t => t.Hours), g.Where(t => t.Code is 70 or 80).Sum(t => t.Hours)), Ic);
        return _jobHours.TryGetValue(w1, out var h) ? h : (0, 0);
    }

    private void AnalyticsTables(List<Past> shown)
    {
        void Common(string p, string k, List<Past> jobs)
        {
            var production = jobs.Sum(x => x.Production);
            var fee = jobs.Sum(x => x.Fee);
            _f.Put(p + "Projects [n]", k, (double)jobs.Count);
            _f.Put(p + "Total Fee [$]", k, fee);
            _f.Put(p + "Eng share [r]", k, production > 0 ? jobs.Sum(x => x.Eng) / production : -1);
            _f.Put(p + "Draft share [r]", k, production > 0 ? jobs.Sum(x => x.Draft) / production : -1);
            _f.Put(p + "Sub % of fee [r]", k, fee > 0 ? jobs.Sum(x => x.Sub) / fee : 0);
            _f.Put(p + "AR outstanding [$]", k, jobs.Sum(x => x.Ar));
        }
        void Accuracy(string p, string k, List<Past> jobs)
        {
            // C3 (waits for Ian's yes): as the Budget Accuracy card, not a job with labour before 2019 (Early, from the raw postings).
            var closed = jobs.Where(x => !x.Early && !x.J.M.Active && x.EngBudget + x.DraftBudget > 0 && x.Production >= 50).Select(x => x.Production / (x.EngBudget + x.DraftBudget)).ToList();
            _f.Put(p + "Budget accuracy, KOR method [r]", k, closed.Count > 0 ? (double)closed.Count(r => r is >= 0.5 and <= 1.5) / closed.Count : 0);
            _f.Put(p + "Accuracy sample [n]", k, (double)closed.Count);
        }
        void Hours(string p, string k, List<Past> jobs)
        {
            var all = jobs.Sum(x => x.All);
            _f.Put(p + "Billable % [r]", k, all > 0 ? jobs.Sum(x => HoursOf(x.J.W1).Billable) / all : 0);
            _f.Put(p + "Overhead share of hours [r]", k, all > 0 ? jobs.Sum(x => HoursOf(x.J.W1).Overhead) / all : 0);
        }

        foreach (var g in shown.GroupBy(x => BandOf(x.Fee)))
        {
            var jobs = g.ToList();
            Common(Bands, g.Key, jobs);
            Hours(Bands, g.Key, jobs);
            Accuracy(Bands, g.Key, jobs);
        }
        foreach (var g in shown.GroupBy(x => TypeOf(x.J.W1), StringComparer.Ordinal))
        {
            var jobs = g.ToList();
            Common(Types, g.Key, jobs);
            Accuracy(Types, g.Key, jobs);
        }
        // "Firm Bill%": every hour booked in the calendar year, every code and job, less rejected lines, dated up to today (row 3-29); billable = not code 70 or 80, on a client job.
        var firm = _time.Where(t => !t.Rejected && t.Date is DateTime d && d.Date <= _today).GroupBy(t => t.Date!.Value.Year)
            .ToDictionary(g => g.Key, g => (All: g.Sum(t => t.Hours), Billable: g.Where(BillableTime).Sum(t => t.Hours)));
        foreach (var g in shown.Where(x => x.J.M.Open.HasValue).GroupBy(x => x.J.M.Open!.Value.Year))
        {
            var jobs = g.ToList();
            var k = g.Key.ToString(CultureInfo.InvariantCulture);
            var fee = jobs.Sum(x => x.Fee);
            Common(Years, k, jobs);
            Hours(Years, k, jobs);
            _f.Put(Years + "Average fee [$]", k, fee / jobs.Count);
            _f.Put(Years + "Fee on active jobs [r]", k, fee > 0 ? jobs.Where(x => x.J.M.Active).Sum(x => x.Fee) / fee : 0);
            _f.Put(Years + "Firm billable % [r]", k, firm.TryGetValue(g.Key, out var u) && u.All > 0 ? u.Billable / u.All : -1);
        }
    }
}

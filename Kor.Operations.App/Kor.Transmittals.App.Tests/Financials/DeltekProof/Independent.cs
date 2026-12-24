#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The independent side of the Deltek proof: the plain-words definitions (Financials/MetricDefinitions and Ian's rulings) applied
/// in memory to the raw rows of <see cref="RawDeltek"/>. It calls no app calculation and no app SQL, and holds its own copies
/// of the settled constants, so a changed app setting shows as a difference. Where a definition is silent, the plain reading is
/// used and the difference, if any, is reported rather than copied.
/// </summary>
internal sealed partial class Independent
{
    // Settled constants, typed here on purpose.
    private const decimal Settled = 1.36m;                                         // the one rate of before the US dollar rule; today only where no published rate applies (Independent.Fx.cs)
    private static readonly Dictionary<int, decimal> PartnerUsd = new() { [2024] = 1.3698m, [2025] = 1.3985m, [2026] = 1.378457m };
    private const double Target = 185, EngRate = 474, DraftRate = 655, Overhead = 1.65;
    private static readonly HashSet<string> RevenueAccounts = new() { "4001", "4003", "4210", "4220", "4240" };
    private static readonly HashSet<string> CashAccounts = new() { "1110", "1120", "1170" };
    private static readonly HashSet<string> Leave = new(StringComparer.OrdinalIgnoreCase) { "99999-03", "99999-04", "99999-05", "99999-06", "99999-12" };
    /// <summary>The Christmas closures, day by day as this side read them in tkDetail (24 Dec 2026): booked on General Overhead, and time off (Ian, #161023).
    /// Weekends inside a closure are left out: no General Overhead is booked on one (read 24 Dec 2026).</summary>
    private static readonly HashSet<string> Closed = new(StringComparer.Ordinal)
    {
        "2019-12-24", "2019-12-25", "2019-12-26", "2019-12-27", "2019-12-30", "2019-12-31",
        "2020-12-24", "2020-12-25", "2020-12-28", "2020-12-29", "2020-12-30", "2020-12-31",
        "2023-12-25", "2023-12-26", "2023-12-27", "2023-12-28", "2023-12-29",
        "2024-12-24", "2024-12-25", "2024-12-26", "2024-12-27", "2024-12-30", "2024-12-31",
        "2025-12-24", "2025-12-25", "2025-12-26", "2025-12-29", "2025-12-30", "2025-12-31", "2026-01-01", "2026-01-02",
        "2026-12-24", "2026-12-25", "2026-12-28", "2026-12-29", "2026-12-30", "2026-12-31", "2027-01-01",
    };
    /// <summary>A time row that is leave: a leave code, or General Overhead on a day the office was closed.</summary>
    private static bool OnLeave(Time t) => Leave.Contains(t.W1) || (t.W1 == "99999-00" && t.Date is DateTime d && Closed.Contains(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    private static readonly HashSet<string> Bd = new(StringComparer.OrdinalIgnoreCase) { "99999-10", "99999-01" };
    private static readonly Dictionary<string, string> ApprovedLinks = new(StringComparer.OrdinalIgnoreCase) { ["P0011"] = "E0062" };   // Ian 21 Dec, #157891
    private static readonly HashSet<string> NotListed = new(StringComparer.OrdinalIgnoreCase) { "E0036", "E0050", "E0044", "E0003", "C0062", "P0015" };

    private static readonly StringComparer Ic = StringComparer.OrdinalIgnoreCase;
    private readonly DateTime _today;
    private readonly Figures _f = new();

    private sealed record Element(string W1, string W2, string W3, string Name, string Status, string Pm, string Principal, string Org, decimal? Fee, DateTime? Open, DateTime? Close, string Client, string Stage = "", string ChargeType = "")
    {
        public bool Active => Status.Equals("A", StringComparison.OrdinalIgnoreCase) || Status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase);
    }
    private sealed record Extra(string W1, bool Hot, string Dm, decimal Gfa);
    private sealed record Posting(string W1, string W2, string W3, string Period, decimal? BilledFee, decimal Revenue, decimal Billed, decimal Ar, decimal Labour)
    {
        /// <summary>Fee billed as posted: BilledFee, or Revenue where BilledFee is 0.</summary>
        public decimal Fee => BilledFee is decimal b && b != 0 ? b : Revenue;
    }
    private sealed record Receivable(string W1, string Invoice, string Client, DateTime? Issued, DateTime? Due, decimal Balance)
    {
        public DateTime? Age => Due ?? Issued;
    }
    private sealed record Entry(string Ledger, string W1, int Period, string Type, string Account, string Org, decimal Amount, DateTime? Date, string Doc, bool NotInGl, string W2, string W3)
    {
        public string A4 => Account.Length > 4 ? Account[..4] : Account;
    }
    private readonly record struct Time(string Emp, string W1, int Code, DateTime? Date, double Reg, double Ot, decimal RegAmt, decimal OtAmt, decimal BillExt, bool Rejected)
    {
        public double Hours => Reg + Ot;
        public decimal Amount => RegAmt + OtAmt;
    }

    private readonly List<Element> _elements;
    private readonly Dictionary<string, Element> _master = new(Ic);
    private readonly Dictionary<string, Extra> _extra = new(Ic);
    private readonly Dictionary<string, string> _names = new(Ic);
    private readonly Dictionary<string, (bool Active, double Cost, DateTime? Hired)> _company = new(Ic);
    private readonly List<Posting> _postings;
    private HashSet<string>? _earlyLabour;
    /// <summary>Item 1, by the raw rows: the jobs with a posting before 2019 that holds labour. No dollars per hour is taken from them.</summary>
    private HashSet<string> EarlyLabour => _earlyLabour ??= _postings.Where(p => string.CompareOrdinal(p.Period, "201901") < 0 && p.Labour != 0).Select(p => p.W1).ToHashSet(Ic);
    private readonly List<Receivable> _ar;
    private readonly List<Entry> _ledger;
    private readonly List<(int Period, string Account, string Org, decimal Amount)> _gl;
    private readonly List<Time> _time;
    private readonly Dictionary<string, decimal> _suppliers;
    private readonly Dictionary<string, string> _clientNames = new(Ic);
    private readonly RawDeltek _raw;

    // Per job.
    private readonly Dictionary<string, decimal> _posted, _unposted, _hourly;
    /// <summary>The settled billing basis: invoices in LedgerAR on the five revenue accounts.</summary>
    private readonly Dictionary<string, decimal> _invoiced;
    private readonly ILookup<string, Time> _timeByJob;

    /// <summary>The labour codes, as sets and never as a range (third review, 2-22): the eight the Overview has a column for, and the six whose
    /// amounts are a job's direct cost. A code in neither (15, "X", none) is in no figure built on them.</summary>
    private static readonly HashSet<int> EightCodes = new() { 10, 20, 30, 40, 50, 60, 70, 80 }, CostCodes = new() { 10, 20, 30, 40, 50, 60 };
    /// <summary>The timesheet lines on any other code, by the code as Deltek stores it; DataQuality names each.</summary>
    private readonly Dictionary<string, int> _oddCodes = new(StringComparer.OrdinalIgnoreCase);

    private static bool IsUsa(string org) => org.Trim().Equals("USA", StringComparison.OrdinalIgnoreCase);
    private static bool Blank(string s) => s.Trim().Length == 0;
    /// <summary>Client work: not a number starting with a letter, 9 then a letter, or 99 (intercompany, staff, partner, overhead).</summary>
    internal static bool ClientJob(string w1)
    {
        var w = w1.Trim();
        return w.Length > 0 && !char.IsLetter(w[0]) && !(w.Length > 1 && w[0] == '9' && (w[1] == '9' || char.IsLetter(w[1])));
    }
    private int DaysOld(DateTime? d) => d is DateTime x ? (int)(_today - x.Date).TotalDays : int.MinValue;
    private static decimal Of(Dictionary<string, decimal> d, string k) => d.GetValueOrDefault(k);
    private static double Ratio(double a, double b) => Math.Abs(b) > 0.004 ? a / b : 0;
    /// <summary>A share of billing or revenue: nothing when that is zero or a net credit (finding 17).</summary>
    private static double Share(double part, double billed) => billed > 0.004 ? part / billed : 0;
    private static int AddMonths(int period, int n) { var d = new DateTime(period / 100, period % 100, 1).AddMonths(n); return d.Year * 100 + d.Month; }
    private static int P(DateTime d) => d.Year * 100 + d.Month;
    private static bool IsMonth(string period, out int p) => int.TryParse(period, out p) && p is > 199000 and < 210013 && p % 100 is >= 1 and <= 12;
    private static double Median(IEnumerable<double> values)
    {
        var s = values.OrderBy(v => v).ToArray();
        return s.Length == 0 ? 0 : s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
    }

    internal Independent(RawDeltek raw, DateTime today)
    {
        _raw = raw;
        _today = today.Date;
        _elements = raw.Rows("PR").Select(r => new Element(r[0].Trim(), r[1].Trim(), r[2].Trim(), r[3].Trim(), r[4].Trim(), r[5].Trim(), r[6].Trim(), r[7].Trim(),
            r[8].Length == 0 ? null : RawDeltek.Num(r[8]), RawDeltek.Date(r[9]), RawDeltek.Date(r[10]), r[11].Trim(), r.Length > 13 ? r[12].Trim() : "", r.Length > 13 ? r[13].Trim() : "")).ToList();
        foreach (var e in _elements.Where(e => e.W2.Length == 0 && e.W3.Length == 0 && e.W1.Length > 0)) _master.TryAdd(e.W1, e);
        foreach (var r in raw.Rows("Custom").Where(r => Blank(r[1]) && Blank(r[2])))
            _extra.TryAdd(r[0].Trim(), new Extra(r[0].Trim(), r[3].Trim().ToUpperInvariant() is "Y" or "YES" or "TRUE" or "1", r[4].Trim(), RawDeltek.Num(r[5])));
        foreach (var r in raw.Rows("EM")) _names[r[0].Trim()] = (r[1].Trim() + " " + r[2].Trim()).Trim();
        foreach (var g in raw.Rows("EMCompany").GroupBy(r => r[0].Trim(), Ic))
        {
            if (g.Any(r => r[1].Trim().Equals("A", StringComparison.OrdinalIgnoreCase))) _statusA.Add(g.Key);
            var on = g.Where(r => r[1].Trim().Length == 0 || r[1].Trim().Equals("A", StringComparison.OrdinalIgnoreCase)).ToList();
            var from = on.Count > 0 && on.Any(r => r[3].Length > 0) ? on : g.ToList();
            _company[g.Key] = (on.Count > 0, (double)from.Max(r => RawDeltek.Num(r[3])), g.Min(r => RawDeltek.Date(r[2])));
        }
        _postings = raw.Rows("PRSummary").Select(r => new Posting(r[0].Trim(), r[1].Trim(), r[2].Trim(), r[3].Trim(), r[4].Length == 0 ? null : RawDeltek.Num(r[4]),
            RawDeltek.Num(r[5]), RawDeltek.Num(r[6]), RawDeltek.Num(r[7]), RawDeltek.Num(r[8]))).ToList();
        _ar = raw.Rows("AR").Select(r => new Receivable(r[0].Trim(), r[1].Trim(), r[2].Trim(), RawDeltek.Date(r[3]), RawDeltek.Date(r[4]), RawDeltek.Num(r[5]))).ToList();
        foreach (var r in raw.Rows("Client")) _clientNames.TryAdd(r[0].Trim(), r[1].Trim());
        _ledger = new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" }.SelectMany(t => raw.Rows(t).Select(r =>
            new Entry(t, r[0].Trim(), RawDeltek.Int(r[1]), r[2].Trim(), r[3].Trim(), r[4].Trim(), RawDeltek.Num(r[5]), RawDeltek.Date(r[6]), r[7].Trim(), r.Length > 8 && r[8].Trim().Equals("Y", StringComparison.OrdinalIgnoreCase), t == "LedgerAR" ? r[^2].Trim() : "", t == "LedgerAR" ? r[^1].Trim() : ""))).ToList();
        _gl = raw.Rows("GLSummary").Select(r => (RawDeltek.Int(r[0]), r[1].Trim(), r[2].Trim(), RawDeltek.Num(r[3]))).ToList();
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        string S(string s) { s = s.Trim(); if (pool.TryGetValue(s, out var x)) return x; pool[s] = s; return s; }
        double H(string s) => s.Length == 0 ? 0 : double.Parse(s, CultureInfo.InvariantCulture);
        int Code(string stored)
        {
            var code = RawDeltek.Code(stored);
            if (!EightCodes.Contains(code)) _oddCodes[S(stored)] = _oddCodes.GetValueOrDefault(S(stored)) + 1;
            return code;
        }
        _time = raw.Rows("Time").Select(r => new Time(S(r[0]), S(r[1]), Code(r[2]), RawDeltek.Date(r[3]), H(r[4]), H(r[5]) + H(r[6]),
            RawDeltek.Num(r[7]), RawDeltek.Num(r[8]) + RawDeltek.Num(r[9]), RawDeltek.Num(r[10]), r[11].Trim().Equals("R", StringComparison.OrdinalIgnoreCase))).ToList();
        // Supplier costs (finding 2, 21 Dec): the job's expense lines, 5000 to 8999, in the three cost ledgers, in the job's own org's
        // currency. Not a second copy or a payment (marked not to post), except the history loaded at Deltek's start (HE); not what
        // KOR charges itself (units, in-house plotting) nor bad debt.
        _suppliers = _ledger.Where(e => e.Ledger != "LedgerAR" && e.A4.Length == 4 && e.A4[0] is >= '5' and <= '8' && e.Type != "UN" && (!e.NotInGl || e.Type == "HE")
            && e.A4 is not ("5070" or "5080" or "6070" or "6930")).GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount), Ic);

        _posted = _postings.GroupBy(p => p.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(p => p.Fee), Ic);
        // Invoices issued but not yet posted: per job and month, what was invoiced above what is posted (settled basis).
        var postedByMonth = _postings.GroupBy(p => p.W1.ToUpperInvariant() + "|" + p.Period).ToDictionary(g => g.Key, g => g.Sum(p => p.Fee));
        _invoicedByMonth = Invoices.GroupBy(e => (W: e.W1.ToUpperInvariant(), e.Period)).Select(g => (g.Key.W, g.Key.Period, Inv: g.Sum(e => -e.Amount),
            Post: postedByMonth.GetValueOrDefault(g.Key.W + "|" + g.Key.Period), HasPosting: postedByMonth.ContainsKey(g.Key.W + "|" + g.Key.Period))).ToList();
        _unposted = _invoicedByMonth.GroupBy(x => x.W, Ic).ToDictionary(g => g.Key, g => g.Sum(x => Math.Max(0, x.Inv - x.Post)), Ic);
        // Hourly work: the invoices on tasks (phase and task both set) whose own fee is zero. A phase with a fee of zero is not
        // hourly work on its own: KOR bills progress on the fixed fee there (40116-01: fee 49,000, all billed on 1.PD).
        var noFee = _elements.Where(e => e.W2.Length > 0 && e.W3.Length > 0 && e.Fee == 0m).Select(e => Key(e.W1, e.W2, e.W3)).ToHashSet();
        _hourlyRows = Invoices.Where(p => p.W2.Length > 0 && p.W3.Length > 0 && noFee.Contains(Key(p.W1, p.W2, p.W3))).ToList();
        _hourly = _hourlyRows.GroupBy(p => p.W1, Ic).ToDictionary(g => g.Key, g => Math.Max(0, g.Sum(p => -p.Amount)), Ic);
        _invoiced = Invoices.GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(e => -e.Amount), Ic);
        _timeByJob = _time.ToLookup(t => t.W1, Ic);
        static string Key(string a, string b, string c) => (a + "|" + b + "|" + c).ToUpperInvariant();
    }

    private readonly List<(string W, int Period, decimal Inv, decimal Post, bool HasPosting)> _invoicedByMonth;
    private readonly List<Entry> _hourlyRows;
    private IEnumerable<Entry> Invoices => _ledger.Where(e => e.Ledger == "LedgerAR" && e.Type == "IN" && RevenueAccounts.Contains(e.A4));

    private sealed class Job
    {
        public Element M = null!;
        public bool Hot;
        public string Dm = "";
        public double Fx, Fee, PublishedFee, Billed, AppBilled, Posted, Sub, Eng, Draft, Insp, AllCodes, DirectCost, AllCost, EngBudget, DraftBudget, ExtraFee, Earned, Ar;
        public int InspDays, InspLastMonth, Level;
        public string W1 => M.W1;
        public double Spent => Eng + Draft;
        public double Budget => EngBudget + DraftBudget;
                public double Pct => Ratio(Billed, Fee);
        public double Profit => Billed - DirectCost - Sub - DirectCost * Overhead;
    }

    private Dictionary<string, Job>? _jobs;
    /// <summary>Every client job (its master row), with the figures of the Overview's definitions.</summary>
    private Dictionary<string, Job> Jobs => _jobs ??= BuildJobs();

    private (double Eng, double Draft) Budget(double fee, bool usa)
    {
        if (fee <= 0) return (0, 0);
        var hours = fee * (usa ? (double)Usd : 1) / Target;
        var both = 1 / (1 / EngRate + 1 / DraftRate);
        return (hours * both / EngRate, hours * both / DraftRate);
    }

    /// <summary>0 Critical, 1 At Risk, 2 Watch, 3 High Confidence, 4 No budget (the published Delivery Risk rule).</summary>
    private static int Risk(Job j)
    {
        if (j.Budget <= 0) return 4;
        var gap = j.Spent / j.Budget - (j.Fee > 0 ? j.Billed / j.Fee : 0);
        return gap > 0.50 ? 0 : gap > 0.15 ? 1 : j.EngBudget - j.Eng < 0.15 * j.Budget ? 2 : 3;
    }

    private Dictionary<string, Job> BuildJobs()
    {
        var thisMonth = new DateTime(_today.Year, _today.Month, 1);
        var earlier = _postings.Where(p => string.CompareOrdinal(p.Period, "201901") < 0).GroupBy(p => p.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(p => p.Labour), Ic);
        var inPosted = _invoicedByMonth.Where(x => x.HasPosting).GroupBy(x => x.W, Ic).ToDictionary(g => g.Key, g => g.Sum(x => x.Inv), Ic);
        var ar = _ar.Where(a => Math.Abs(a.Balance) > 0.004m).GroupBy(a => a.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(a => a.Balance), Ic);
        var xFee = _elements.Where(e => e.W2.StartsWith("X", StringComparison.OrdinalIgnoreCase) && e.W3.Length == 0).GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(e => e.Fee ?? 0), Ic);
        var xHourly = _hourlyRows.Where(p => p.W2.StartsWith("X", StringComparison.OrdinalIgnoreCase)).GroupBy(p => p.W1, Ic).ToDictionary(g => g.Key, g => g.Sum(p => -p.Amount), Ic);
        var all = new Dictionary<string, Job>(Ic);
        foreach (var m in _master.Values.Where(m => ClientJob(m.W1)))
        {
            var j = new Job { M = m, Hot = _extra.GetValueOrDefault(m.W1)?.Hot ?? false, Dm = _extra.GetValueOrDefault(m.W1)?.Dm ?? "", Fx = (double)(IsUsa(m.Org) ? Usd : 1m) };
            j.PublishedFee = (double)((m.Fee ?? 0) + Of(_hourly, m.W1));
            j.Billed = (double)Of(_invoiced, m.W1);
            j.Posted = (double)Of(inPosted, m.W1);
            j.AppBilled = (double)(Of(_posted, m.W1) + Of(_unposted, m.W1));
            // Ian 21 Dec (#158121): overages past the fixed fee are part of the total fee. What is billed beyond the fixed fee and the
            // hourly tasks is added, so a job with no fee is worth what it has billed.
            j.Fee = j.PublishedFee + (j.Billed > j.PublishedFee ? j.Billed - j.PublishedFee : 0);
            j.Sub = (double)Of(_suppliers, m.W1);
            j.Ar = (double)Of(ar, m.W1);
            j.ExtraFee = (double)(Of(xFee, m.W1) + Of(xHourly, m.W1));
            var days = new HashSet<DateTime>();
            // A line dated after today is neither an hour, nor a cost, nor earned fee yet (rows 2-5b, D18: the app cut the cost alone).
            foreach (var t in _timeByJob[m.W1].Where(t => !t.Rejected && t.Date is DateTime day && day.Date <= _today))
            {
                if (t.Code is 10 or 30) j.Eng += t.Hours;
                if (t.Code == 20) j.Draft += t.Hours;
                if (t.Code == 40) j.Insp += t.Hours;
                if (EightCodes.Contains(t.Code)) { j.AllCodes += t.Hours; j.AllCost += (double)t.Amount; }
                if (CostCodes.Contains(t.Code)) j.DirectCost += (double)t.Amount;
                j.Earned += (double)t.BillExt;
                if (t.Code == 40 && t.Hours > 0 && t.Date is DateTime d) days.Add(d.Date);
            }
            // Labour before 2019, when the timesheets begin, is only in Deltek's posted total (finding 12).
            j.DirectCost += (double)Of(earlier, m.W1);
            j.InspDays = days.Count;
            j.InspLastMonth = days.Count(d => d >= thisMonth.AddMonths(-1) && d < thisMonth);
            (j.EngBudget, j.DraftBudget) = Budget(j.PublishedFee, IsUsa(m.Org));
            j.Level = Risk(j);
            all[m.W1] = j;
        }
        return all;
    }

    /// <summary>The IDs Deltek lists with status A. Package 6 (3-4a): only they are graded; a person with no status, or in no company, is not. The
    /// staff pages and the firm's utilization still take no status as active (<see cref="_company"/>): two rules, each said on its screen.</summary>
    private readonly HashSet<string> _statusA = new(Ic);
    internal bool MayBeGraded(string id) => _statusA.Contains(id);

    /// <summary>Package 6 (3-6a): managers are told apart by their Deltek ID. Two IDs among these with one name each carry their ID.</summary>
    internal Func<string, string> ManagerNames(IEnumerable<string> ids)
    {
        var twice = ids.Where(i => i.Length > 0).Distinct(Ic).GroupBy(PersonName, Ic).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(Ic);
        return id => id.Length > 0 && twice.Contains(PersonName(id)) ? $"{PersonName(id)} ({id})" : PersonName(id);
    }

    private string PersonName(string id) => _names.TryGetValue(id, out var n) && n.Length > 0 ? n : id;

    internal Figures Calculate()
    {
        _f.Rates.Add(UsdRates.Read);   // which US dollar rates this side converts on: the result file says it, and the gate asks (2-33a)
        foreach (var (scope, hot) in new[] { ("Hot list", true), ("All active", false) })
        {
            var jobs = Jobs.Values.Where(j => j.M.Active && (!hot || j.Hot)).ToList();
            Overview(scope, jobs);
            ExecutiveScoped(scope, jobs);
            PmTools(scope, jobs);
            Forecast(scope, jobs, !hot);
        }
        ExecutiveFirmWide();
        BilledPnl();
        GlPnl();
        Clients();
        Partners();
        CollectionsPicker();
        ClientCard();
        Staff();
        StaffHoursDetail();
        Analytics();
        Prove1Partner();   // row 10574
        Prove2();   // row 10574, groups 2 of 2
        return _f;
    }

    /// <summary>One screen alone, for the offline tests on a few made-up rows (ThirdReviewPackage4Tests): <see cref="Calculate"/> needs every table.
    /// The scoped screens are of the active jobs.</summary>
    internal Figures Only(string screen)
    {
        _f.Rates.Add(UsdRates.Read);
        var active = Jobs.Values.Where(j => j.M.Active).ToList();
        switch (screen)
        {
            case "Overview": Overview("All active", active); break;
            case "Executive": ExecutiveScoped("All active", active); break;
            case "Forecast": Forecast("All active", active, true); break;
            case "Clients": Clients(); break;
            case "Partners": Partners(); Prove1Partner(); break;
            case "Cash": ExecutiveFirmWide(); ExecutiveDetailFirmWide(); break;
            case "Staff": Staff(); StaffHoursDetail(); break;
            case "GL": ReadSlipsAndLines(); GlPnl(); Drills(); break;
            default: throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
        }
        return _f;
    }
    internal IReadOnlyDictionary<string, int> OddCodes => _oddCodes;

    private void Overview(string scope, List<Job> jobs)
    {
        var p = $"1 Overview / {scope} / ";
        var fees = jobs.Sum(j => j.Fee * j.Fx);
        var billed = jobs.Sum(j => j.Billed * j.Fx);
        var spent = jobs.Sum(j => j.Spent);
        var budget = jobs.Sum(j => j.Budget);
        _f.One(p + "Projects [n]", (double)jobs.Count);
        _f.One(p + "Total Fees [$]", fees);
        _f.One(p + "Total Fee Billed [$]", billed);
        _f.One(p + "Total Fee Billed, posted part [$]", jobs.Sum(j => j.Posted * j.Fx));
        // Row 10572, part 10, in this side's own code: the US-dollar jobs' invoices by the year invoiced, each year at its own rate,
        // and the closing line: the whole at this year's rate less the sum of the years.
        var byYear = UsdByYearOf(jobs.Select(j => j.W1));   // the one working of US dollars by year (Independent.Prove3.cs), shared with every detail
        _f.Declare(p + AppFigures.SplitUsd);
        _f.Declare(p + AppFigures.SplitCad);
        WriteByYear(p + AppFigures.SplitUsd, p + AppFigures.SplitCad, "", byYear);
        _f.One(p + AppFigures.SplitClosing, byYear.Sum(y => y.Usd) * Usd - byYear.Sum(y => y.Usd * YearRate(y.Year)));
        _f.One(p + "Hours Spent [h]", spent);
        _f.One(p + "Hours Budgeted [h]", budget);
        _f.One(p + "Total Unbilled [$]", fees - billed);
        _f.One(p + "% Fee Unbilled [r]", Math.Abs(fees) > 0.004 ? (fees - billed) / fees : (double?)null);   // 2-25: a share of nothing is a dash on the screen, blank here
        _f.One(p + "Hours Remaining [h]", budget - spent);
        _f.One(p + "% Hours Spent [r]", budget > 0.004 ? jobs.Where(j => j.Budget > 0).Sum(j => j.Spent) / budget : (double?)null);   // Q5 (round 3): the hours of the jobs that have a budget
        // A6: the people with engineering, drafting or checking hours above zero in the last 84 days, from the raw time rows.
        var producers = _time.Where(t => !t.Rejected && t.Code is 10 or 20 or 30 && t.Date > _today.AddDays(-84) && t.Date <= _today)
            .GroupBy(t => t.Emp, Ic).Count(g => g.Sum(t => t.Hours) > 0);
        _f.One(p + "Production headcount, 12 weeks [n]", (double)producers);
        // A11: hours left and hours over, job by job, on the jobs that have a budget; the others are counted.
        var budgeted = jobs.Where(j => j.Budget > 0).ToList();
        var hoursLeft = budgeted.Where(j => j.Budget > j.Spent).Sum(j => j.Budget - j.Spent);
        var hoursOver = budgeted.Where(j => j.Spent > j.Budget).Sum(j => j.Spent - j.Budget);
        _f.One(p + "Hours left [h]", hoursLeft);
        _f.One(p + "Hours over [h]", hoursOver);
        _f.One(p + "Jobs with no hours budget [n]", (double)(jobs.Count - budgeted.Count));
        _f.One(p + "Team Days Remaining [d]", producers > 0 ? hoursLeft / 7.5 / producers : (double?)null);   // C5 (round 3): hours left only, never less the hours over
        // A4: what the active jobs are, by the master row's charge type and stage.
        _f.One(p + "Projects won [n]", (double)jobs.Count(j => j.M.ChargeType is not ("P" or "H") && j.M.Stage == "~WDEF~"));
        _f.One(p + "Projects in pursuit [n]", (double)jobs.Count(j => j.M.ChargeType is not ("P" or "H") && j.M.Stage == "InPursuit"));
        _f.One(p + "Projects promotional [n]", (double)jobs.Count(j => j.M.ChargeType == "P"));
        _f.One(p + "Projects overhead [n]", (double)jobs.Count(j => j.M.ChargeType == "H"));
        _f.One(p + "Risk Exposure fee [$]", jobs.Where(j => j.Level == 0).Sum(j => j.Fee * j.Fx));
        foreach (var (name, level) in new[] { ("Critical", 0), ("At Risk", 1), ("Watch", 2), ("High Confidence", 3) })
            _f.One(p + $"{name} count [n]", (double)jobs.Count(j => j.Level == level));
        foreach (var j in jobs)
        {
            var k = j.W1;
            _f.Put(p + "grid Total Fee [$]", k, j.Fee * j.Fx);
            _f.Put(p + "grid Fee Billed [$]", k, j.Billed * j.Fx);
            _f.Put(p + "grid Supplier Costs [$]", k, j.Sub * j.Fx);
            _f.Put(p + "grid % Billed [r]", k, j.Pct);
            _f.Put(p + "grid Multiplier [r]", k, j.DirectCost > 0.004 ? j.Billed / j.DirectCost : 0);
            _f.Put(p + "grid Margin [r]", k, Share(j.Profit, j.Billed));
            _f.Put(p + "grid Profit [$]", k, j.Profit * j.Fx);
            _f.Put(p + "grid Eng hours [h]", k, j.Eng);
            _f.Put(p + "grid Draft hours [h]", k, j.Draft);
            _f.Put(p + "grid Insp hours [h]", k, j.Insp);
            _f.Put(p + "grid # Insp [n]", k, (double)j.InspDays);
            _f.Put(p + "grid # Insp last month [n]", k, (double)j.InspLastMonth);
            _f.Put(p + "grid Draft Budget [h]", k, j.DraftBudget);
            _f.Put(p + "grid Eng Budget [h]", k, j.EngBudget);
            _f.Put(p + "grid Draft % [r]", k, j.DraftBudget > 0 ? j.Draft / j.DraftBudget : 0);
            _f.Put(p + "grid Eng % [r]", k, j.EngBudget > 0 ? j.Eng / j.EngBudget : 0);
            _f.Put(p + "grid Fee/Hours [$]", k, !LeftOut(k) && j.Spent > 0 ? j.Fee * j.Fx / j.Spent : 0);
            _f.Put(p + "grid Billed/Hours [$]", k, !LeftOut(k) && j.AllCodes != 0 ? j.Billed * j.Fx / j.AllCodes : 0);
        }
        Capacity(p, jobs);
        OverviewDetails(p, jobs);
    }

    private void Capacity(string p, List<Job> jobs)
    {
        static double Status(double budget, double hours) => budget <= 0 ? 3 : hours > budget ? 0 : budget - hours < 0.15 * budget ? 1 : 2;
        foreach (var j in jobs)
        {
            _f.Put(p + "capacity Eng remaining [h]", j.W1, j.EngBudget - j.Eng);
            _f.Put(p + "capacity Eng % used [r]", j.W1, j.EngBudget > 0 ? j.Eng / j.EngBudget : 0);
            _f.Put(p + "capacity Delivery Risk level [n]", j.W1, (double)j.Level);
            _f.Put(p + "capacity Eng risk status [n]", j.W1, Status(j.EngBudget, j.Eng));
            _f.Put(p + "capacity Draft remaining [h]", j.W1, j.DraftBudget - j.Draft);
            _f.Put(p + "capacity Draft % used [r]", j.W1, j.DraftBudget > 0 ? j.Draft / j.DraftBudget : 0);
            _f.Put(p + "capacity Draft risk status [n]", j.W1, Status(j.DraftBudget, j.Draft));
        }
    }

    private void Forecast(string scope, List<Job> jobs, bool firmWide)
    {
        var p = $"5 Forecast / {scope} / ";
        // "Historical billings": the invoices of client jobs, by accounting month.
        var byMonth = Invoices.Where(e => ClientJob(e.W1)).GroupBy(e => e.Period).ToDictionary(g => g.Key, g => (double)g.Sum(e => -e.Amount * JobFx(e.W1, e.Period)));
        // The chart ends at the latest month with a client invoice; with none at all, at the last calendar month (2-21d: it threw on no invoices).
        var last = byMonth.Where(m => IsMonth(m.Key.ToString(CultureInfo.InvariantCulture), out _) && Math.Abs(m.Value) > 0.004).Select(m => m.Key).DefaultIfEmpty(AddMonths(P(_today), -1)).Max();
        var months = Enumerable.Range(-23, 24).Select(i => AddMonths(last, i)).ToList();
        var history = months.Select(m => byMonth.GetValueOrDefault(m)).ToList();
        foreach (var (m, v) in months.Zip(history)) _f.Put(p + "chart, months billed [$]", m.ToString(CultureInfo.InvariantCulture), v);
        // Recent months still being posted: under 40% of the median of the months before the last four, from the end backwards.
        var usual = Median(history.Take(20).Where(v => v > 0));
        var complete = months.Zip(history).ToList();
        for (var i = 0; i < 4 && complete[^1].Second < 0.4 * usual; i++) complete.RemoveAt(complete.Count - 1);
        var last12 = complete.TakeLast(12).Select(x => x.Second).ToArray();
        _f.One(p + "Trailing 12 months [$]", last12.Sum());
        _f.One(p + "Trailing 3 months [$]", last12.TakeLast(3).Sum());
        var backlog = jobs.Sum(j => Math.Max(0, (j.Fee - j.Billed) * j.Fx));
        _f.One(p + "Backlog [$]", backlog);
        // A10: the part of it on jobs with no hour booked and no invoice in the last 6 months, by the raw rows' own dates.
        var worked = _time.Where(t => !t.Rejected && t.Hours != 0 && t.Date <= _today).GroupBy(t => t.W1, Ic).ToDictionary(g => g.Key, g => g.Max(t => t.Date), Ic);
        var invoiced = Invoices.GroupBy(e => e.W1, Ic).ToDictionary(g => g.Key, g => g.Max(e => e.Date), Ic);
        var since = _today.AddMonths(-6);
        _f.One(p + "Backlog on jobs idle 6 months [$]", jobs.Where(j => !(worked.GetValueOrDefault(j.W1) >= since) && !(invoiced.GetValueOrDefault(j.W1) >= since)).Sum(j => Math.Max(0, (j.Fee - j.Billed) * j.Fx)));
        var pace = (3 * Median(last12.TakeLast(6)) + Median(last12)) / 4;
        var slopes = (from a in Enumerable.Range(0, last12.Length) from b in Enumerable.Range(a + 1, last12.Length - a - 1) select (last12[b] - last12[a]) / (b - a)).ToList();
        var slope = Math.Clamp(Median(slopes), -0.15 * Math.Abs(pace), 0.15 * Math.Abs(pace));
        var positive = complete.Where(x => x.Second > 0).ToList();
        var typical = Median(positive.Select(x => x.Second));
        var next = Enumerable.Range(1, 12).Select(i =>
        {
            var month = AddMonths(last, i);
            var same = positive.Where(x => x.First % 100 == month % 100).Select(x => x.Second).ToList();
            var season = same.Count >= 2 && positive.Count >= 6 ? 0.5 + 0.5 * Median(same) / typical : 1;
            return (month, v: Math.Max(0, (pace + slope * i) * season));
        }).ToList();
        foreach (var (m, v) in next) _f.Put(p + "chart, months projected, KOR method [$]", m.ToString(CultureInfo.InvariantCulture), v);
        _f.One(p + "Next 3 months, KOR method [$]", next.Take(3).Sum(x => x.v));
        _f.One(p + "Next 12 months, KOR method [$]", next.Sum(x => x.v));
        _f.One(p + "Months of runway, KOR method [r]", firmWide && pace > 0 ? backlog / pace : (double?)null);
        Prove1Forecast(p, pace, slope, months, complete.Count, last, backlog);   // row 10574
    }

    private void PmTools(string scope, List<Job> jobs)
    {
        var p = $"8 PM Capacity / {scope} / ";
        _f.One(p + "Active projects [n]", (double)jobs.Count);
        // Round 3 (C5, Q4): hours left on the jobs under their budget and hours over on the jobs past it, each discipline; a job with no budget is in neither.
        _f.One(p + "Eng hours remaining [h]", jobs.Where(j => j.EngBudget > 0 && j.EngBudget > j.Eng).Sum(j => j.EngBudget - j.Eng));
        _f.One(p + "Eng hours over [h]", jobs.Where(j => j.EngBudget > 0 && j.Eng > j.EngBudget).Sum(j => j.Eng - j.EngBudget));
        _f.One(p + "Draft hours remaining [h]", jobs.Where(j => j.DraftBudget > 0 && j.DraftBudget > j.Draft).Sum(j => j.DraftBudget - j.Draft));
        _f.One(p + "Draft hours over [h]", jobs.Where(j => j.DraftBudget > 0 && j.Draft > j.DraftBudget).Sum(j => j.Draft - j.DraftBudget));
        _f.One(p + "Over eng budget [n]", (double)jobs.Count(j => j.EngBudget > 0 && j.Eng > j.EngBudget));
        _f.One(p + "Over draft budget [n]", (double)jobs.Count(j => j.DraftBudget > 0 && j.Draft > j.DraftBudget));
        _f.One(p + "Fee remaining [$]", jobs.Sum(j => (j.Fee - j.Billed) * j.Fx));
        _f.One(p + "Risk exposure fee [$]", jobs.Where(j => j.Level == 0).Sum(j => j.Fee * j.Fx));
        foreach (var (name, level) in new[] { ("Critical", 0), ("At Risk", 1), ("Watch", 2), ("High Confidence", 3) }) _f.One(p + $"{name} [n]", (double)jobs.Count(j => j.Level == level));
        Capacity(p, jobs);

        var w = $"8 Workload Meeting / {scope} / ";
        foreach (var g in jobs.GroupBy(j => PersonName(j.M.Pm).Length > 0 ? PersonName(j.M.Pm) : "(No PM)", Ic))
        {
            _f.Put(w + "PM group jobs [n]", g.Key, (double)g.Count());
            _f.Put(w + "PM group fee [$]", g.Key, g.Sum(j => j.Fee * j.Fx));
            _f.Put(w + "PM group unbilled [$]", g.Key, g.Sum(j => (j.Fee - j.Billed) * j.Fx));
            _f.Put(w + "PM group eng hours [h]", g.Key, g.Sum(j => j.Eng));
            _f.Put(w + "PM group eng budget [h]", g.Key, g.Sum(j => j.EngBudget));
            _f.Put(w + "PM group draft hours [h]", g.Key, g.Sum(j => j.Draft));
            _f.Put(w + "PM group draft budget [h]", g.Key, g.Sum(j => j.DraftBudget));
            _f.Put(w + "PM group at risk or critical [n]", g.Key, (double)g.Count(j => j.Level <= 1));
        }
        foreach (var j in jobs)
        {
            var k = j.W1;
            _f.Put(w + "job Fee [$]", k, j.Fee * j.Fx);
            _f.Put(w + "job Original fee [$]", k, (j.PublishedFee - j.ExtraFee) * j.Fx);
            _f.Put(w + "job Extra fee [$]", k, j.ExtraFee * j.Fx);
            _f.Put(w + "job Earned [$]", k, j.Earned * j.Fx);
            _f.Put(w + "job Labour cost [$]", k, j.AllCost * j.Fx);
            _f.Put(w + "job Billed / earned [r]", k, j.Earned * j.Fx > 0.004 ? j.Billed / j.Earned : 0);
            _f.Put(w + "job Billed / cost [r]", k, j.AllCost * j.Fx > 0.004 ? j.Billed / j.AllCost : 0);
            _f.Put(w + "job % billed [r]", k, j.Pct);
            _f.Put(w + "job Fee per hour [$]", k, !LeftOut(k) && j.Spent > 0 ? j.Fee * j.Fx / j.Spent : 0);
            _f.Put(w + "job Billed per hour [$]", k, !LeftOut(k) && j.AllCodes != 0 ? j.Billed * j.Fx / j.AllCodes : 0);
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The independent side of the figures the walk of row 10574 found with no comparison (22 Dec 2026; the app's side is
/// AppFigures.Prove3.cs). Each is worked from the raw rows by its written definition; no app calculation and no app SQL. The rules, as read here:
///  - a scope button counts the active client jobs of its scope: the hot list's jobs, and every active job;
///  - the labour code warning shows when a timesheet line of one of the scope's jobs, not rejected, is on a code none of the eight columns holds;
///  - a colour: Multiplier (billed over direct labour cost) under 2 Critical, under 3 AtRisk, else Healthy, NoData with no cost;
///    Margin under 0 Critical, under 10% AtRisk, else Healthy, NoData with nothing billed;
///  - a job's delivery risk is one level everywhere it is shown (0 Critical to 3 High Confidence, 4 no budget);
///  - a budget tooltip says the budget was made by the target fee per hour, the setting in force (as the grid's Budget Src);
///  - the burn line is over the jobs the burn table lists: their hours over their budgets, and how many are past their budget;
///  - US dollars by year: the invoices of the US company's jobs by the year invoiced, each year at its own rate;
///  - a client not listed has a project and no fee, no billing and nothing owed on any job;
///  - a drill entry's date is the latest date of the ledger rows it groups; the entries not yet posted are those of the posting
///    runs after the last run up to which the entries add up to the posted line.
/// NEVER RUN LIVE when written. DOES NOT PROVE: that a rule is what the partners mean, nor a word on a screen.
/// </summary>
internal sealed partial class Independent
{
    internal static string MultiplierColour(double billed, double cost) => cost <= 0.004 ? "NoData" : billed / cost < 2 ? "Critical" : billed / cost < 3 ? "AtRisk" : "Healthy";
    internal static string MarginColour(double billed, double margin) => billed <= 0.004 ? "NoData" : margin < 0 ? "Critical" : margin < 0.10 ? "AtRisk" : "Healthy";

    /// <summary>
    /// How many listed entries belong to posting runs after the last run up to which the entries add up to the posted line: 0 when
    /// they add up whole, and 0 when no run splits them so (the difference is then unexplained, and said so in its own group).
    /// Entry is the key of a listed row, its posting run included (the key the drill's "rows listed" counts).
    /// </summary>
    internal static int LaterEntries(IReadOnlyList<(string Entry, int Run, decimal Amount)> rows, decimal postedLine)
    {
        if (Math.Abs(rows.Sum(r => r.Amount) - postedLine) < 0.01m) return 0;
        foreach (var cut in rows.Select(r => r.Run).Distinct().OrderByDescending(r => r))
            if (Math.Abs(rows.Where(r => r.Run < cut).Sum(r => r.Amount) - postedLine) < 0.01m)
                return rows.Where(r => r.Run >= cut).Select(r => r.Entry).Distinct().Count();
        return 0;
    }

    /// <summary>
    /// What a posted GL line leaves unexplained (23 Dec): 0 when its ledger rows add up to it whole, or up to one of their posting runs
    /// (the later rows are then not yet posted); otherwise the ledger rows less the posted line. Deltek itself can leave such a line:
    /// its GL summary and its ledgers may hold different amounts of the same timesheet posting. That is a finding, not a fault of the app.
    /// </summary>
    internal static decimal Unexplained(IReadOnlyList<(int Run, decimal Amount)> rows, decimal postedLine)
    {
        var over = rows.Sum(r => r.Amount) - postedLine;
        if (Math.Abs(over) < 0.01m) return 0m;
        var upTo = 0m;
        foreach (var run in rows.GroupBy(r => r.Run).OrderBy(g => g.Key))
        {
            if (Math.Abs(upTo - postedLine) < 0.01m) return 0m;   // the runs before this one are the posted line
            upTo += run.Sum(r => r.Amount);
        }
        return over;
    }

    internal const string UnexplainedCount = "lines not explained by posting order [n]", UnexplainedAmount = "amount not explained by posting order [$]";

    /// <summary>Each line of a GL drill with what it leaves unexplained (0 when it ties), and how many lines leave something.</summary>
    internal static void Ties(Figures f, string p, IEnumerable<(string Line, IReadOnlyList<(int Run, decimal Amount)> Rows, decimal Posted)> lines)
    {
        var n = 0;
        foreach (var (line, rows, posted) in lines)
        {
            var left = Unexplained(rows, posted);
            f.Put(p + UnexplainedAmount, line, left);
            if (left != 0m) n++;
        }
        f.One(p + UnexplainedCount, (double)n);
    }

    /// <summary>The posted lines that no ledger row stands behind (third review, P6): the walk went over the ledger's lines only, so such a line
    /// was in neither side's list. A posted amount inside a cent is nothing.</summary>
    internal static IEnumerable<(string Line, IReadOnlyList<(int Run, decimal Amount)> Rows, decimal Posted)> PostedOnly(IReadOnlyDictionary<string, decimal> posted, IEnumerable<string> withRows)
    {
        var has = withRows.ToHashSet(StringComparer.Ordinal);
        return posted.Where(l => !has.Contains(l.Key) && Math.Abs(l.Value) >= 0.01m).Select(l => (l.Key, (IReadOnlyList<(int, decimal)>)Array.Empty<(int, decimal)>(), l.Value));
    }

    /// <summary>What the drill calls not yet posted (third review, P7): nothing when the rows add up to the posted line within a cent; the rows
    /// after the last posting run up to which they add up to it; else the whole difference.</summary>
    internal static decimal NotYetPosted(IReadOnlyList<(int Run, decimal Amount)> rows, decimal postedLine)
    {
        var total = rows.Sum(r => r.Amount);
        if (Math.Abs(total - postedLine) < 0.01m) return 0m;
        foreach (var cut in rows.Select(r => r.Run).Distinct().OrderByDescending(r => r))
            if (rows.Where(r => r.Run < cut).Sum(r => r.Amount) is var held && Math.Abs(held - postedLine) < 0.01m) return total - held;
        return total - postedLine;
    }

    /// <summary>The name of a statement line, for a person: the comparison's key is its code.</summary>
    internal string LineName(string code) => _raw.Rows("GLGroup").Where(r => r[0].Trim() == code).Select(r => r[1].Trim()).FirstOrDefault() ?? "accounts on no line";

    private ILookup<string, (int Year, decimal Usd)>? _usdByJob;
    /// <summary>The invoices of each US-company job, by the year invoiced, in US dollars.</summary>
    private ILookup<string, (int Year, decimal Usd)> UsdByJob => _usdByJob ??= Invoices.Where(e => _master.TryGetValue(e.W1, out var m) && IsUsa(m.Org))
        .Select(e => (e.W1, Year: YearOfPeriod(e.Period), Usd: -e.Amount)).ToLookup(e => e.W1, e => (e.Year, e.Usd), Ic);

    /// <summary>The US dollars invoiced on the US-company jobs among these, by the year invoiced; a year that nets to nothing is left out.</summary>
    private List<(int Year, decimal Usd)> UsdByYearOf(IEnumerable<string> jobs)
        => jobs.Distinct(Ic).SelectMany(w => UsdByJob[w]).GroupBy(e => e.Year).Select(g => (Year: g.Key, Usd: g.Sum(e => e.Usd))).Where(y => y.Usd != 0m).OrderBy(y => y.Year).ToList();

    /// <summary>Each year in US dollars, and at its own year's rate, in the two groups named (the Overview's total and every detail write them here).</summary>
    private void WriteByYear(string usdGroup, string cadGroup, string key, List<(int Year, decimal Usd)> byYear)
    {
        foreach (var y in byYear)
        {
            _f.Put(usdGroup, key + y.Year.ToString(CultureInfo.InvariantCulture), y.Usd);
            _f.Put(cadGroup, key + y.Year.ToString(CultureInfo.InvariantCulture), y.Usd * YearRate(y.Year));
        }
    }

    /// <summary>The jobs the budget burn table lists; null while the alert does not fire (the alert's rule, read here once for the table and its line).</summary>
    private static List<Job>? BurnTable(List<Job> jobs)
    {
        // 2-27a: with no hours budget nothing is burnt, and with no fee nothing of it is billed: each share is then 0, as the alert's own.
        var (budget, fees) = (jobs.Sum(j => j.Budget), jobs.Sum(j => j.Fee * j.Fx));
        var burn = budget > 0 ? jobs.Where(j => j.Budget > 0).Sum(j => j.Spent) / budget : 0;
        var billed = Math.Abs(fees) > 0.004 ? jobs.Sum(j => j.Billed * j.Fx) / fees : 0;
        var fires = burn >= 0.60 && burn - billed >= 0.15;
        return fires ? jobs.Where(j => j.Budget > 0 && j.Spent / j.Budget >= 0.60 && j.Spent / j.Budget - j.Pct >= 0.15).ToList() : null;
    }

    private void SplitByYear(string group, string key, IEnumerable<string> jobs)
    {
        var byYear = UsdByYearOf(jobs);
        WriteByYear(group + AppFigures.UsdByYear, group + AppFigures.UsdByYearCad, key, byYear);
        _f.Put(group + AppFigures.UsdByYear, key + AppFigures.AllYears, byYear.Sum(y => y.Usd));
        _f.Put(group + AppFigures.UsdByYearCad, key + AppFigures.AllYears, byYear.Sum(y => y.Usd * YearRate(y.Year)));
    }

    private void Prove3Scope(string scope, List<Job> jobs)
    {
        var p = $"1 Overview / {scope} / ";
        var w = $"8 Workload Meeting / {scope} / ";
        var hot = scope == "Hot list";
        _f.Put(p + "scope buttons, jobs counted [n]", "Hot list", (double)(hot ? jobs.Count : jobs.Count(j => j.Hot)));
        _f.Put(p + "scope buttons, jobs counted [n]", "All active", hot ? (double?)null : jobs.Count);   // a hot-list read does not know it
        // The warning shows when a timesheet line of one of the scope's jobs, not rejected, is on a labour code none of the eight columns holds.
        _f.One(p + "labour code warning, shown or not [n]", jobs.Any(j => _timeByJob[j.W1].Any(t => !t.Rejected && t.Code is not (10 or 20 or 30 or 40 or 50 or 60 or 70 or 80))) ? 1.0 : 0.0);
        foreach (var j in jobs)
        {
            _f.Text(p + "grid Multiplier colour [n]", j.W1, MultiplierColour(j.Billed, j.DirectCost));
            _f.Text(p + "grid Margin colour [n]", j.W1, MarginColour(j.Billed, Share(j.Profit, j.Billed)));
            _f.Put(p + "grid row colour, delivery risk [n]", j.W1, (double)j.Level);
            _f.Put(w + "job Delivery Risk [n]", j.W1, (double)j.Level);
            _f.Text(w + "job budget tooltip, how the budget was made [n]", j.W1, AppFigures.BudgetByTargetRate);   // the setting in force, as the grid's Budget Src
        }

        var x = $"2 Executive / {scope} / detail ";
        // The line is there only while the alert fires and its table lists a job.
        var listed = BurnTable(jobs) is { Count: > 0 } table ? table : null;
        _f.Put(x + "budget burn line share [%1]", "Burn of listed projects", listed is null ? (double?)null : listed.Sum(j => j.Spent) / listed.Sum(j => j.Budget));   // every job of the table has a budget (BurnTable)
        _f.Put(x + "budget burn line [n]", "Over budget projects", listed is null ? (double?)null : listed.Count(j => j.Budget - j.Spent < 0));
        SplitByYear(x + "billings, ", "", jobs.Where(j => Math.Abs(j.Billed * j.Fx) > 0.004).Select(j => j.W1));
    }

    private void Prove3Pages(List<Job> active)
    {
        const string page = "1 Overview / project page / ";
        _f.Declare(page + AppFigures.UsdByYear);
        _f.Declare(page + AppFigures.UsdByYearCad);
        foreach (var j in active.Where(j => IsUsa(j.M.Org))) SplitByYear(page, j.W1 + "/", new[] { j.W1 });
    }

    /// <summary>A listed client's name and the US dollars of its own jobs (a job listed only because the client is owed on it is another client's).</summary>
    private void Prove3Client(string k, string id, List<Job> jobs)
    {
        var name = _clientNames.GetValueOrDefault(id, "");
        _f.Text("4 Clients / grid Client name [n]", k, Prove2Raw.Clean(name.Length > 0 ? name : "(unknown)"));
        SplitByYear("4 Clients / client's ", k + "/", jobs.Select(j => j.W1));
    }

    private void Prove3LeftOut(List<List<Job>> empty)
    {
        var withProject = empty.Where(e => e.Count > 0).ToList();
        _f.Put("4 Clients / clients not listed [n]", "clients", (double)withProject.Count);
        _f.Put("4 Clients / clients not listed [n]", "their projects", (double)withProject.Sum(e => e.Count));
        _f.Put("4 Clients / clients not listed [n]", "their active projects", (double)withProject.Sum(e => e.Count(j => j.M.Active)));
    }
}

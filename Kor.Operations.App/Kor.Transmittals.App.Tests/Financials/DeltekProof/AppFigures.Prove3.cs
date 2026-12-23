#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app's side of the figures the walk of row 10574 found on the 14 groups' screens with no comparison
/// (docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md, 22 Dec 2026): the counts on the Overview's two scope buttons, whether its
/// labour code warning shows,
/// the colours of its grid, the delivery risk and the budget tooltip of the Workload Meeting's jobs, the line above the Executive's
/// budget burn table, the US dollars by year of a job's page, of the Billings table and of an opened client, a client's name, the
/// clients not listed, the dates of the P&amp;L drill lists and their entries not yet posted. Same rules as the rest of
/// <see cref="AppFigures"/>: the screens' own rows, view models and service calls, nothing written.
/// NEVER RUN LIVE when written (the live proof could not start on its base): its first live run is the release gate's.
/// DOES NOT COVER: the wording around a figure, and the XAML (a right figure under a wrong label).
/// </summary>
internal static partial class AppFigures
{
    internal const string UsdByYear = "US dollars by year [$]", UsdByYearCad = "US dollars by year in CAD [$]", AllYears = "all years";

    /// <summary>A client's key in every Clients comparison: its Deltek number, or "(none)" for the row of jobs with no client.</summary>
    internal static string ClientKey(ClientRollupRow c) => c.ClientId.Length == 0 ? "(none)" : c.ClientId;

    /// <summary>The key of the listed rows of one document in a drill list: the list opened, the ledger, the document, the account and the kind of entry.</summary>
    internal static string DocumentKey(string key, string source, string doc, string account, string type) => $"{key}/{source}/{One(doc)}/{One(account)}/{One(type)}";

    /// <summary>The delivery risk word a screen shows, as the level the comparison holds: 0 Critical to 3 High Confidence, 4 no budget.</summary>
    internal static double RiskLevel(string? word) => word switch { "Critical" => 0, "At Risk" => 1, "Watch" => 2, "High Confidence" => 3, DeliveryConfidenceCalculator.NoBudgetStatus => 4, _ => -1 };

    /// <summary>A split's years, in US dollars and in Canadian dollars, in the two groups named (the Overview's total and every detail write them here).</summary>
    internal static void SplitYears(Figures f, string usdGroup, string cadGroup, string key, FxYearSplit? split)
    {
        foreach (var y in split?.Years ?? Array.Empty<FxSplitYear>())
        {
            f.Put(usdGroup, key + y.Year.ToString(CultureInfo.InvariantCulture), y.Usd);
            f.Put(cadGroup, key + y.Year.ToString(CultureInfo.InvariantCulture), y.Cad);
        }
    }

    /// <summary>The split a detail shows, by year, with a row for all years so that jobs with no US dollars still give a row.</summary>
    internal static void Split(Figures f, string group, string key, FxYearSplit? split)
    {
        var years = split?.Years ?? Array.Empty<FxSplitYear>();
        SplitYears(f, group + UsdByYear, group + UsdByYearCad, key, split);
        f.Put(group + UsdByYear, key + AllYears, years.Sum(y => y.Usd));
        f.Put(group + UsdByYearCad, key + AllYears, years.Sum(y => y.Cad));
    }

    // ---- Overview: the two scope buttons, the grid's colours ----
    internal static void Prove3Overview(Figures f, string scope, IReadOnlyList<FinancialsProjectRow> rows, FinancialsViewModel vm, string? laborCodeNote)
    {
        var p = $"1 Overview / {scope} / ";
        Call(vm, "UpdateScopeCounts", rows, scope == "Hot list");   // what a finished load does with its rows
        f.Put(p + "scope buttons, jobs counted [n]", "Hot list", Shown(vm.WatchlistCountDisplay.Trim('(', ')')));
        f.Put(p + "scope buttons, jobs counted [n]", "All active", Shown(vm.AllActiveCountDisplay.Trim('(', ')')));
        f.One(p + "labour code warning, shown or not [n]", laborCodeNote is null ? 0.0 : 1.0);   // the warning under the tiles (FinancialsViewModel.LaborCodeNote)
        foreach (var r in rows)
        {
            f.Text(p + "grid Multiplier colour [n]", r.Wbs1, r.MultiplierTier);
            f.Text(p + "grid Margin colour [n]", r.Wbs1, r.MarginTier);
            f.Put(p + "grid row colour, delivery risk [n]", r.Wbs1, RiskLevel(r.HealthStatus));
        }
    }

    internal const string BudgetByTargetRate = "by the target fee per hour";

    /// <summary>How a budget tooltip says the hours budget was made, read from the tooltip's own sentence (PmProjectRow.BudgetTooltip).</summary>
    internal static string BudgetWay(string tooltip)
        => tooltip.Contains("Peer-based: median of", StringComparison.Ordinal) ? "from similar jobs"
        : tooltip.Contains("the target fee per hour, split between", StringComparison.Ordinal) ? BudgetByTargetRate
        : tooltip.Contains("Formula, because fewer than 3", StringComparison.Ordinal) ? "by the formula"
        : "not said";

    // ---- Workload Meeting: each job's delivery risk and how its budget tooltip says the budget was made ----
    internal static void Prove3Workload(Figures f, string w, IEnumerable<PmProjectRow> rows)
    {
        foreach (var r in rows)
        {
            f.Put(w + "job Delivery Risk [n]", r.Wbs1, RiskLevel(r.DeliveryRisk));
            f.Text(w + "job budget tooltip, how the budget was made [n]", r.Wbs1, BudgetWay(r.BudgetTooltip));
        }
    }

    // ---- Executive detail: the line above the budget burn table, the US dollars of the Billings table ----
    internal static async Task Prove3ExecutiveAsync(Figures f, string scope, IEnumerable<ExecutiveKpi> kpis, IEnumerable<ExecutiveAlert> alerts, FinancialsService svc, CancellationToken ct)
    {
        var p = $"2 Executive / {scope} / detail ";
        // The alert's own table is there only while the alert fires: no line then, on either side.
        var burn = alerts.SingleOrDefault(a => a.Title.StartsWith("Billing Lagging", StringComparison.Ordinal));
        var line = burn is null ? "" : new MetricDetailVm(MetricKind.Alert, burn.Title, "", "", burn.Message, budgetBurnRows: burn.BudgetBurnRows).BudgetBurnSummaryText;
        BurnLine(f, p, line);
        var billings = kpis.Single(k => k.Title == "Billings To Date");
        var jobs = new MetricDetailVm(MetricKind.Kpi, billings.Title, billings.ValueText, billings.SubText, billings.StatusMessage, billingsRows: billings.BillingsRows).BilledSplitJobs;
        Split(f, p + "billings, ", "", jobs.Count == 0 ? null : await svc.GetBilledSplitByYearAsync(jobs, ct));
    }

    /// <summary>"Burn of listed projects 61.2% | Over budget projects 3", as two figures; none of either when the line is empty.</summary>
    internal static void BurnLine(Figures f, string p, string line)
    {
        var parts = Parts(line).ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
        f.Put(p + "budget burn line share [%1]", "Burn of listed projects", parts.GetValueOrDefault("Burn of listed projects"));
        f.Put(p + "budget burn line [n]", "Over budget projects", parts.GetValueOrDefault("Over budget projects"));
    }

    // ---- The US dollars by year of a US job's page; Clients: the names, the clients not listed, an opened client's US dollars ----
    internal static async Task Prove3PagesAsync(Figures f, FinancialsSnapshot active, FinancialsService svc, CancellationToken ct)
    {
        const string page = "1 Overview / project page / ";
        f.Declare(page + UsdByYear);
        f.Declare(page + UsdByYearCad);
        foreach (var r in active.Rows.Where(r => OrgFx.IsUsaOrg(r.Org)))   // the page reads the split for a US job only, on the row's own rates
            Split(f, page, r.Wbs1 + "/", await svc.GetBilledSplitByYearAsync(new[] { r.Wbs1 }, ct, r.Rates));
    }

    internal static void Prove3Clients(Figures f, FinancialsSnapshot active)
    {
        const string p = "4 Clients / ";
        foreach (var c in active.ClientRollups) f.Text(p + "grid Client name [n]", ClientKey(c), One(c.ClientName));
        f.Put(p + "clients not listed [n]", "clients", (double)active.ClientsLeftOut.Clients);
        f.Put(p + "clients not listed [n]", "their projects", (double)active.ClientsLeftOut.Projects);
        f.Put(p + "clients not listed [n]", "their active projects", (double)active.ClientsLeftOut.ActiveProjects);
    }

    internal static async Task Prove3ClientSplitsAsync(Figures f, FinancialsSnapshot active, FinancialsService svc, CancellationToken ct)
    {
        foreach (var c in active.ClientRollups)
        {
            var jobs = FinancialsViewModel.BilledJobsOf(c);   // the jobs the opened client's split is read for
            Split(f, "4 Clients / client's ", ClientKey(c) + "/", jobs.Count == 0 ? null : await svc.GetBilledSplitByYearAsync(jobs, ct));
        }
    }

    // ---- P&L drill lists: the date of each listed entry ----
    /// <summary>The latest date among the listed rows of one document, account and kind of entry (each listed row carries the latest of its own).</summary>
    internal static void DrillDates(Figures f, string p, string key, IEnumerable<(string Source, string Doc, string Account, string Type, DateTime? Date)> rows)
    {
        foreach (var g in rows.GroupBy(r => DocumentKey(key, r.Source, r.Doc, r.Account, r.Type), StringComparer.OrdinalIgnoreCase))
            f.Put(p + "latest date [n]", g.Key, Ymd(g.Max(r => r.Date)));
    }
}

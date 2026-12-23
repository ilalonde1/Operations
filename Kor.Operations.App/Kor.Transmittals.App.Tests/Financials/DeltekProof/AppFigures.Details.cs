#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using Kor.Operations.App.Crm;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app's side of the cases added for the proof registry (row 10473): dictionary metrics that no figure group compared.
/// Same rules as the rest of <see cref="AppFigures"/>: the screens' own rows and view models, nothing written.
/// </summary>
internal static partial class AppFigures
{
    internal static void OverviewDetails(Figures f, string scope, FinancialsSnapshot snap)
    {
        var p = $"1 Overview / {scope} / ";
        f.One(p + "Average fee per square foot [$]", snap.Headline.AvgFeePerFt2);
        foreach (var r in snap.Rows)
        {
            var k = r.Wbs1;
            f.Text(p + "grid Project Manager [n]", k, r.Pm);
            f.Text(p + "grid Drafting Manager [n]", k, r.DraftingManager);
            // The project detail page, built from the same row as when the row is opened.
            var d = new ProjectFinancialDetailWindow.ProjectFinancialDetailVm(r);
            static double On(Visibility v) => v == Visibility.Visible ? 1 : 0;
            f.Put(p + "detail Burn Risk flag [n]", k, On(d.BurnRiskVisibility));
            f.Put(p + "detail Over Budget flag [n]", k, On(d.OverBudgetVisibility));
            f.Put(p + "detail Billed past the original fee flag [n]", k, On(d.OverbilledVisibility));
            f.Put(p + "detail Inspections included [n]", k, d.InspectionsIncludedText switch { "Unlimited" => 99999.0, "Not set" => 0.0, "n/a" => -1.0, var t => Shown(t) });
            f.Put(p + "detail Inspections left [n]", k, Shown(d.InspectionsLeftText));
            f.Declare(p + "detail Risk Drivers listed [n]");
            foreach (var s in d.RiskDrivers)
                f.Text(p + "detail Risk Drivers listed [n]", k,
                    s == d.DeliveryConfidenceSummary ? "Delivery Risk"
                    : s.Contains("past the fixed fee", StringComparison.Ordinal) ? "billed past the fee"
                    : s.StartsWith("Engineering hours are", StringComparison.Ordinal) ? "engineering over budget"
                    : s.StartsWith("Drafting hours are", StringComparison.Ordinal) ? "drafting over budget"
                    : s.StartsWith("Remaining hours are below", StringComparison.Ordinal) ? "few hours left"
                    : s);
        }
    }

    private static void AnalyticsDetails(Figures f, string p, HistoricalProjectRow r)
    {
        var k = r.Wbs1;
        static double? Day(DateTime? d) => d is DateTime x ? x.Year * 10000 + x.Month * 100 + x.Day : null;
        f.Text(p + "every job, Project Name [n]", k, r.Name);
        f.Text(p + "every job, Project Manager [n]", k, r.Pm);
        f.Text(p + "every job, Drafting Manager [n]", k, r.DraftingManager);
        f.Text(p + "every job, Phase [n]", k, r.Phase);
        f.Text(p + "every job, Status [n]", k, r.Status);
        f.Put(p + "every job, Opened [n]", k, Day(r.OpenDate));
        f.Put(p + "every job, Closed [n]", k, Day(r.CloseDate));
        f.Put(p + "every job, % Billed [r]", k, r.PercentBilledWithUnposted);
        f.Put(p + "every job, Eng share [r]", k, r.EngPct);
        f.Put(p + "every job, Draft share [r]", k, r.DraftPct);
        f.Put(p + "every job, Insp hours [h]", k, r.InspHrs);
        f.Put(p + "every job, Doc prep hours [h]", k, r.DocPrepHrs);
        f.Put(p + "every job, General hours [h]", k, r.GenHrs);
        f.Put(p + "every job, Admin hours [h]", k, r.AdminHrs);
        f.Put(p + "every job, Non-billable hours [h]", k, r.NonBillHrs);
        f.Put(p + "every job, Billable % [r]", k, r.BillablePct);
        f.Put(p + "every job, Eng Budget, KOR method [h]", k, r.EstEngBudget);
        f.Put(p + "every job, Draft Budget, KOR method [h]", k, r.EstDraftBudget);
        f.Put(p + "every job, Eng Budget less hours [h]", k, r.EngBudgetDelta);
        f.Put(p + "every job, Draft Budget less hours [h]", k, r.DraftBudgetDelta);
        f.Put(p + "every job, Sub % of fee [r]", k, r.SubPctOfFee);
        f.Put(p + "every job, # Insp [n]", k, (double)r.TotalInspections);
        f.Put(p + "every job, # Insp last month [n]", k, (double)r.LastMonthInspections);
        f.Put(p + "every job, AR 0-30 [$]", k, r.ArCurrent);
        f.Put(p + "every job, AR 31-60 [$]", k, r.Ar31To60);
        f.Put(p + "every job, AR 61-90 [$]", k, r.Ar61To90);
    }

    internal static void StaffDetails(Figures f, string p, StaffUtilizationRow row)
    {
        f.Put(p + "Trend arrow [n]", row.EmployeeId, row.Trend switch { "↑" => 1.0, "→" => 0.0, "↓" => -1.0, _ => (double?)null });
        f.Text(p + "Status [n]", row.EmployeeId, row.Status);
    }

    /// <summary>The Staff Hours Detail window's two grids, for every active person, over the default 12 weeks.</summary>
    private static void StaffHoursDetail(Figures f, ServiceProvider sp, DeltekOdbcOptions odbc, IEnumerable<StaffUtilizationRow> staff)
    {
        const string p = "8 Staff hours detail / 12 weeks / ";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        foreach (var person in staff)
        {
            // The window's own two reads; the window itself is never built or shown.
            var w = RuntimeHelpers.GetUninitializedObject(typeof(StaffHoursDetailWindow));
            typeof(StaffHoursDetailWindow).GetField("_staff", Any)!.SetValue(w, person);
            typeof(StaffHoursDetailWindow).GetField("_odbcOptions", Any)!.SetValue(w, odbc);
            var (start, end) = StaffHoursDetailWindow.PeriodOf(person);
            foreach (var j in (List<ProjectDetailRow>)Call(w, "LoadProjectRows", cn, start, end)!)
            {
                var k = person.EmployeeId + "/" + j.Wbs1;
                f.Put(p + "job Regular [h]", k, j.RegHrs);
                f.Put(p + "job Overtime [h]", k, j.OvtHrs);
                f.Put(p + "job % of total [r]", k, j.PctOfTotal);
            }
            foreach (var x in (List<WeekDetailRow>)Call(w, "LoadWeekRows", cn, start, end)!)
            {
                var k = person.EmployeeId + "/" + x.WeekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                f.Put(p + "week Regular [h]", k, x.RegHrs);
                f.Put(p + "week Overtime [h]", k, x.OvtHrs);
                f.Put(p + "week Total [h]", k, x.TotalHrs);   // row 10574: the Total column of the weeks list
                f.Put(p + "week vs 37.5 Target [h]", k, x.IsPartial ? null : x.VsTarget);
            }
        }
    }

    internal static void PartnerRowDetails(Figures f, string p, string level, PartnerFinancialsFlatRow r, string key)
    {
        f.Put(p + $"{level} trend arrow [n]", key, r.TrendArrow switch { "Up" => 1.0, "->" => 0.0, "Down" => -1.0, _ => (double?)null });
        if (!r.IsHeader) return;
        var info = r.InfoText.Split('|');   // "12 projects | 7/12 active months"
        f.Put(p + "partner info, projects [n]", key, Shown(info[0]));
        f.Put(p + "partner info, active months [n]", key, Shown(info[1].Split('/')[0]));
    }

    internal static void PartnerCharts(Figures f, string q, PartnerFinancialsViewModel vm)
    {
        foreach (var e in vm.ChartEntries) f.Put(q + "chart, billed by partner [$]", e.PartnerName, e.TotalBilled);
        foreach (var (bar, i) in vm.MonthBars.Select((b, i) => (b, i)))
            foreach (var s in bar.Segments)
            {
                var cut = s.Tooltip.LastIndexOf(": ", StringComparison.Ordinal);
                f.Put(q + "60-month chart, by partner as shown [$0]", $"{i:00}/{s.Tooltip[..cut]}", Shown(s.Tooltip[cut..]));
            }
    }

    /// <summary>The client card of Business Development: its contract fee and Deltek's four client flags, every client ever invoiced.</summary>
    private static void ClientCard(Figures f, ServiceProvider sp, DeltekOdbcOptions odbc, FinancialsOptions fin)
    {
        const string p = "4 Clients / BD client card / ";
        var factory = sp.GetRequiredService<VpOdbcDsnFactory>();
        var catalog = DeltekCatalogValidator.ResolveCatalog(odbc.Catalog);
        var svc = new DeltekClientContextService(factory, odbc, fin);
        using var cn = factory.Create();
        cn.Open();
        var clients = new List<string>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = $"SELECT DISTINCT ClientID FROM [{catalog}].dbo.AR";
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (!r.IsDBNull(0) && r.GetString(0).Trim().Length > 0) clients.Add(r.GetString(0).Trim());
        }
        foreach (var c in clients.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (_, fee, _) = ((int, decimal, DateTime?))Call(svc, "LoadProjectAggregate", cn, catalog, c, CancellationToken.None)!;
            f.Put(p + "Lifetime Fee, contract fees [$]", c, fee);
            var facts = (DeltekCompanyFacts?)Call(svc, "LoadCompanyFacts", cn, catalog, c, CancellationToken.None, null);
            if (facts is null) continue;
            f.Put(p + "flag Prior Work [n]", c, facts.PriorWork ? 1.0 : 0.0);
            f.Put(p + "flag Recommend [n]", c, facts.Recommend ? 1.0 : 0.0);
            f.Put(p + "flag Government Agency [n]", c, facts.GovernmentAgency ? 1.0 : 0.0);
            f.Put(p + "flag Competitor [n]", c, facts.Competitor ? 1.0 : 0.0);
        }
    }
}

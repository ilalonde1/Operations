#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Board row 10364 (X32). With KOR_FINANCIALS_RENDER_LIVE=1 this reads LIVE Deltek, read-only, through the
/// Historical screen's own loader (HistoricalAnalyticsService: the project rows and the per-employee hours) and the
/// Employee Summary's own builder (EmployeePerformanceService.Build, the app's excluded IDs), and prints the summary
/// sorted by score, as Employee Summary shows it, with each person's Deltek IDs, hire date and hours. It asserts
/// that every person holds at most one summary row, and that a folded person's row carries more than one ID.
/// Without the variable each test is reported SKIPPED (LiveFinancialsFactAttribute; no Deltek on a build machine).
///
/// WHAT IT COVERS: the loader's SQL and the fold run end to end against the real catalog; the rows a person sees.
/// WHAT IT DOES NOT: the screen's filters (it uses every project row, as the "All" filters do; a filter that hides
/// projects changes the numbers), the quarterly trend (that reads the app database), the layout. A same-class
/// fault it would NOT catch: one person whose name is spelled differently on two IDs (two rows, by the rule's design).
/// </summary>
[Trait("Speed", "Slow")]
public sealed class HistoricalEmployeeSummaryLiveTests
{
    private readonly ITestOutputHelper _out;
    public HistoricalEmployeeSummaryLiveTests(ITestOutputHelper output) => _out = output;

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveEmployeeSummaryHasOneRowPerPerson()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);

        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);

        var folded = hours.Where(h => !h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase))
            .GroupBy(h => (h.SourceEmployeeId, h.EmployeeId))
            .Select(g => $"{g.Key.SourceEmployeeId} -> {g.Key.EmployeeId}: {g.Sum(h => h.TotalHrs):N1} h on {g.Count()} projects")
            .ToList();
        _out.WriteLine($"LIVE {rows.Count} project rows, {hours.Count} employee-project rows, {summary.Count} summary rows; folded IDs:");
        foreach (var f in folded) _out.WriteLine("  " + f);

        var rank = 0;
        foreach (var r in summary.OrderBy(r => r.GradeRole).ThenByDescending(r => r.ProductivityScore).ThenByDescending(r => r.AttributedFee))
            _out.WriteLine($"#{++rank,2} {r.EmployeeName,-24} {r.GradeRole,-11} ({r.RoleGroupSize,2}) score {r.ProductivityScore,3:N0} {r.ProductivityGrade,-3} " +
                           $"bill% {r.BillablePct,4:P0} (vs typ {r.BillableRateScore,3:N0}) value {r.ValueIndex,4:0.00} raw {r.RawValueIndex,4:0.00} (vs typ {r.EfficiencyScore,3:N0}) leave {r.LeaveHrs,4:N0} {r.NoGradeReason} " +
                           $"prod24 {r.TotalEngHrs + r.TotalDraftHrs,7:N0} career {r.CareerProductionHrs,7:N0} @ ${r.CareerFeePerHr,4:N0} projects {r.ProjectCount}\n      SYNOPSIS: {r.Synopsis}\n      WHY: {r.Reasoning}");

        // D98 (Codex 20 Dec): one row per PERSON is one row per Deltek ID here, not per name (two real active namesakes
        // used to fail a name check). And this run passes no approved links (D29), so no ID may be folded at all; the old
        // "folded rows have two IDs" check ran over an empty set and passed whatever the loader did.
        LiveReport.RequireSample("people in the summary", summary.Count, 2);
        Assert.Equal(summary.Count, summary.Select(r => r.EmployeeId.Trim().ToUpperInvariant()).Distinct().Count());
        var idOwners = summary.SelectMany(r => r.DeltekIds.Select(id => (Id: id.Trim().ToUpperInvariant(), r.EmployeeId)))
            .GroupBy(x => x.Id).Where(g => g.Select(x => x.EmployeeId).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(g => g.Key).ToList();
        Assert.True(idOwners.Count == 0, "Deltek IDs in more than one person: " + string.Join(", ", idOwners));
        Assert.All(hours, h => Assert.True(string.IsNullOrWhiteSpace(h.SourceEmployeeId)
            || h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase),
            $"{h.SourceEmployeeId} was folded into {h.EmployeeId} with no approved link"));
    }

    /// <summary>
    /// Ian 21 Dec ("yes to both", #157880): the value half of the grade measured BOTH ways, for him to choose. LIFETIME (the
    /// grade today): a job's billed per production hour over its whole life. WINDOW: the same grade built from the last
    /// ReviewWindowMonths only, billing and hours. Same builder, same people, same billable half; only the project rows
    /// differ, and the fee bands stay on the whole contract fee. Read-only; prints; asserts the sample and that every job's
    /// billed equals its invoices, read here on their own.
    /// LIMITS: billing is by month and hours by day, so the window's first month is whole for billing; bills follow the work,
    /// so jobs started lately read low in WINDOW. Approved ID links are not read; KOR_GRADE_LINKS stands in. A fault it would NOT
    /// show: billing posted to the wrong month.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async System.Threading.Tasks.Task LiveGradesBothWays()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        // KOR_GRADE_LINKS=old>current;old>current grades as if those earlier IDs were approved (D29); the list itself is not touched.
        var links = (Environment.GetEnvironmentVariable("KOR_GRADE_LINKS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('>')).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None, links);
        _out.WriteLine($"earlier IDs treated as approved: {(links.Count == 0 ? "none" : string.Join(", ", links.Select(l => l.Key + " -> " + l.Value)))}");
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var from = DateTime.Today.AddMonths(-EmployeePerformanceService.ReviewWindowMonths);
        var fromPeriod = from.Year * 100 + from.Month;
        // Invoices issued per job and month, on the loader's own basis (D17), in the job's currency.
        var issued = new Dictionary<string, Dictionary<int, double>>(StringComparer.OrdinalIgnoreCase);
        var factory = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<VpOdbcDsnFactory>(sp);
        using (var cn = factory.Create())
        {
            cn.Open();
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText = $@"SELECT WBS1, Period, SUM(-Amount) FROM [{DeltekCatalogValidator.ResolveCatalog(odbc.Catalog)}].dbo.LedgerAR
WHERE TransType = 'IN' AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ('4001', '4003', '4210', '4220', '4240') GROUP BY WBS1, Period";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(2)) continue;
                var job = Convert.ToString(r.GetValue(0), inv)!.Trim();
                if (!issued.TryGetValue(job, out var m)) issued[job] = m = new Dictionary<int, double>();
                var period = Convert.ToInt32(r.GetValue(1), inv);
                m[period] = m.GetValueOrDefault(period) + Convert.ToDouble(r.GetValue(2), inv);
            }
        }

        var usd = OrgFx.ParseUsdToCadRate(fin.BilledUsdToCadRate);
        var recent = hours.GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Eng: g.Sum(h => h.RecentEngHrs), Draft: g.Sum(h => h.RecentDraftHrs)), StringComparer.OrdinalIgnoreCase);
        // Billed is the job's invoices (Ian 21 Dec; BillingSql), in CAD: every one for LIFETIME, those of the window's months for WINDOW.
        double Billed(HistoricalProjectRow p, int since) => !issued.TryGetValue(p.Wbs1, out var m) ? 0
            : m.Where(kv => kv.Key >= since).Sum(kv => kv.Value) * (OrgFx.IsUsaOrg(p.Org) ? usd : 1.0);

        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}: {rows.Count} jobs; billed, all time: here {rows.Sum(p => Billed(p, 0)):N2}, the loader {rows.Sum(p => p.FeeBilledWithUnposted):N2}; window from {fromPeriod}.");
        var off = rows.Where(p => Math.Abs(Billed(p, 0) - p.FeeBilledWithUnposted) > 0.01).ToList();
        LiveReport.RequireSample("jobs with invoices", rows.Count(p => Billed(p, 0) != 0), 100);
        Assert.True(off.Count == 0, $"{off.Count} of {rows.Count} jobs are not billed what their invoices add up to: "
            + string.Join("; ", off.Take(5).Select(p => $"{p.Wbs1} invoices {Billed(p, 0):N2}, the loader {p.FeeBilledWithUnposted:N2}")));

        var windowRows = rows.Select(p => new HistoricalProjectRow
        {
            Wbs1 = p.Wbs1, Name = p.Name, Pm = p.Pm, DraftingManager = p.DraftingManager, Phase = p.Phase, Status = p.Status, Org = p.Org,
            OpenDate = p.OpenDate, CloseDate = p.CloseDate, ConstructionType = p.ConstructionType, Fee = p.Fee, HourlyRevenue = p.HourlyRevenue,
            FeeBilled = Billed(p, fromPeriod),
            EngHrs = recent.GetValueOrDefault(p.Wbs1).Eng, DraftHrs = recent.GetValueOrDefault(p.Wbs1).Draft,
        }).ToList();

        var life = EmployeePerformanceService.Build(rows, hours, excluded).ToDictionary(r => r.EmployeeId, StringComparer.OrdinalIgnoreCase);
        var window = EmployeePerformanceService.Build(windowRows, hours, excluded).ToDictionary(r => r.EmployeeId, StringComparer.OrdinalIgnoreCase);
        LiveReport.RequireSample("graded people", life.Values.Count(r => r.HasGrade), 2);
        static string G(EmployeeSummaryRow r) => r.HasGrade
            ? $"{r.ProductivityScore,3:N0} {r.ProductivityGrade,-3} ({r.ScoreLow,3:N0}-{r.ScoreHigh,3:N0}) value {r.ValueIndex:0.00} vs typ {r.EfficiencyScore,3:N0}, {r.ValueProjects,3} jobs" : "n/a " + r.NoGradeReason;
        foreach (var r in life.Values.OrderBy(r => r.GradeRole).ThenByDescending(r => r.HasGrade).ThenByDescending(r => r.ProductivityScore))
        {
            var w = window[r.EmployeeId];
            _out.WriteLine($"{r.EmployeeName,-24} {r.GradeRole,-11} bill {r.BillableRateScore,3:N0} | LIFETIME {G(r)} | WINDOW {G(w)} | {(r.HasGrade && w.HasGrade ? (w.ProductivityScore - r.ProductivityScore).ToString("+0;-0;0", inv) : "-")}");
        }

        var counted = rows.Where(p => p.FeeBilledWithUnposted > 0 && recent.TryGetValue(p.Wbs1, out var h) && h.Eng + h.Draft > 0).ToList();
        var old = counted.Count(p => p.TotalEngDraft - recent[p.Wbs1].Eng - recent[p.Wbs1].Draft > 0.1 * p.TotalEngDraft);
        _out.WriteLine($"Jobs with billing and hours in the window: {counted.Count}; {old} of them had more than 10% of their production hours before it.");
    }

    /// <summary>
    /// Ian, 19 Dec: "should there be more weight given to people doing bd work in the evaluation. Conor and Jim and Omar
    /// do a lot. Kevin and Jason do little". Read-only: each graded person's last-24-month hours on Business Development
    /// (99999-10) and Promotional &amp; Marketing (99999-01), which count at EmployeePerformanceService.BdCreditWeight of a
    /// project hour (Ian 19 Dec; inside TotalBillableHrs); and what their billable % and score would be WITHOUT them (each role's typical
    /// recomputed), so the effect of the rule can be read off. Asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveBdHours()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded).Where(r => r.HasGrade).ToList();

        LiveReport.RequireSample("graded people", summary.Count, 2);   // D97
        var firmBd = hours.Where(h => EmployeePerformanceService.IsBd(h.Wbs1)).Sum(h => h.RecentTotalHrs);
        _out.WriteLine($"BD+marketing hours, last {EmployeePerformanceService.ReviewWindowMonths} months: all staff {firmBd:N0} h; graded people below.");
        _out.WriteLine("name                     role         score  bill%   BD h  BD%avail  bill%-BD  score if BD did NOT count");
        foreach (var role in summary.GroupBy(r => r.GradeRole))
        {
            var withoutBd = role.Select(r => (Row: r, BdH: r.BdHrs, Alt: r.TotalAllHrs > 0 ? (r.TotalBillableHrs - EmployeePerformanceService.BdCreditWeight * r.BdHrs) / r.TotalAllHrs : 0)).ToList();
            var typAlt = PerformanceScoring.Median(withoutBd.Select(x => x.Alt).ToList());
            foreach (var x in withoutBd.OrderByDescending(x => x.BdH))
            {
                var altScore = PerformanceScoring.ScoreFromParts(typAlt > 0 ? x.Alt / typAlt * 100 : 100, x.Row.EfficiencyScore);
                _out.WriteLine($"{x.Row.EmployeeName,-24} {role.Key,-11} {x.Row.ProductivityScore,5:N0}  {x.Row.BillablePct,5:P0}  {x.BdH,5:N0}  {(x.Row.TotalAllHrs > 0 ? x.BdH / x.Row.TotalAllHrs : 0),7:P1}  {x.Alt,7:P0}  {altScore,6:N0} ({altScore - x.Row.ProductivityScore:+0;-0;0})");
            }
        }
    }

    /// <summary>
    /// Ian, 19 Dec: "why is conor so low?". Read-only: does the Okanagan earn less per hour for everyone (a market effect
    /// the grade would wrongly charge to the person), or is it the person? Projects whose Deltek name holds an Okanagan town
    /// are compared, size for size, with the rest (project index = billed $/hr ÷ the fee band's median, since 2020, 50+
    /// production hours); then each named person's index on Okanagan jobs and on the rest. Asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveRegionEffect()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);

        var towns = new[] { "Kelowna", "Vernon", "Penticton", "Okanagan", "Lake Country", "Peachland", "Summerland", "Salmon Arm", "Kamloops" };
        bool Okanagan(HistoricalProjectRow p) => towns.Any(t => (p.Name ?? "").Contains(t, StringComparison.OrdinalIgnoreCase));
        var medians = EmployeePerformanceService.BandMedians(rows);
        var scored = rows.Where(p => p.TotalEngDraft >= 50 && int.TryParse((p.Wbs1 ?? "").Split('-')[0], out _))
            .Select(p => (P: p, Idx: EmployeePerformanceService.ProjectIndex(p, medians)))
            .Where(x => x.Idx.HasValue).Select(x => (x.P, Idx: x.Idx!.Value)).ToList();
        LiveReport.RequireSample("projects with an index and 50+ h", scored.Count, 10);   // D97
        var ok = scored.Where(x => Okanagan(x.P)).ToList();
        var rest = scored.Where(x => !Okanagan(x.P)).ToList();
        double HoursWeighted(IEnumerable<(HistoricalProjectRow P, double Idx)> xs) { var l = xs.ToList(); var h = l.Sum(x => x.P.TotalEngDraft); return h > 0 ? l.Sum(x => x.Idx * x.P.TotalEngDraft) / h : 0; }
        _out.WriteLine($"PROJECTS (50+ prod h, index = billed $/hr / fee-band median): Okanagan-named {ok.Count}, others {rest.Count}");
        _out.WriteLine($"  median index: Okanagan {PerformanceScoring.Median(ok.Select(x => x.Idx).ToList()):0.00}, others {PerformanceScoring.Median(rest.Select(x => x.Idx).ToList()):0.00}");
        _out.WriteLine($"  hours-weighted index: Okanagan {HoursWeighted(ok):0.00}, others {HoursWeighted(rest):0.00}");
        foreach (var band in scored.GroupBy(x => EmployeePerformanceService.FeeBandOf(x.P)).OrderBy(g => g.Key))
        {
            var o = band.Where(x => Okanagan(x.P)).ToList(); var r = band.Where(x => !Okanagan(x.P)).ToList();
            _out.WriteLine($"  {band.Key,-14} Okanagan n {o.Count,3} median {(o.Count > 0 ? PerformanceScoring.Median(o.Select(x => x.Idx).ToList()) : 0):0.00} | others n {r.Count,4} median {(r.Count > 0 ? PerformanceScoring.Median(r.Select(x => x.Idx).ToList()) : 0):0.00}");
        }

        // Deltek Org (office / company) as a second, wider region test than names.
        _out.WriteLine("BY DELTEK ORG (projects, hours-weighted index):");
        foreach (var org in scored.GroupBy(x => string.IsNullOrWhiteSpace(x.P.Org) ? "(blank)" : x.P.Org.Trim()).OrderByDescending(g => g.Count()))
            _out.WriteLine($"  {org.Key,-16} n {org.Count(),4}  hours-weighted {HoursWeighted(org):0.00}  median {PerformanceScoring.Median(org.Select(x => x.Idx).ToList()):0.00}");
        var lookup = scored.ToDictionary(x => x.P.Wbs1, x => x, StringComparer.OrdinalIgnoreCase);
        _out.WriteLine("CONOR'S jobs by Deltek Org (his production hours):");
        foreach (var og in hours.Where(h => h.EmployeeName.StartsWith("Conor", StringComparison.OrdinalIgnoreCase) && lookup.ContainsKey(h.Wbs1))
                     .GroupBy(h => string.IsNullOrWhiteSpace(lookup[h.Wbs1].P.Org) ? "(blank)" : lookup[h.Wbs1].P.Org.Trim()))
            _out.WriteLine($"  {og.Key,-16} {og.Sum(h => h.EngHrs + h.DraftHrs),7:N0} h on {og.Count(),3} jobs, his hours-weighted index {og.Sum(h => lookup[h.Wbs1].Idx * (h.EngHrs + h.DraftHrs)) / Math.Max(1, og.Sum(h => h.EngHrs + h.DraftHrs)):0.00}");
        _out.WriteLine("PEOPLE with 300+ production hours on Okanagan-named jobs since 2020 (hours-weighted index, Okanagan | others):");
        foreach (var person in hours.GroupBy(h => h.EmployeeName))
        {
            var on = person.Where(h => lookup.ContainsKey(h.Wbs1)).Select(h => (X: lookup[h.Wbs1], H: h.EngHrs + h.DraftHrs)).Where(t => t.H > 0).ToList();
            var okH = on.Where(t => Okanagan(t.X.P)).ToList(); var reH = on.Where(t => !Okanagan(t.X.P)).ToList();
            if (okH.Sum(t => t.H) < 300) continue;
            double W(List<((HistoricalProjectRow P, double Idx) X, double H)> l) => l.Sum(t => t.H) > 0 ? l.Sum(t => t.X.Idx * t.H) / l.Sum(t => t.H) : 0;
            _out.WriteLine($"  {person.Key,-24} Okanagan {W(okH),4:0.00} ({okH.Sum(t => t.H),6:N0} h on {okH.Count,3} jobs) | others {W(reH),4:0.00} ({reH.Sum(t => t.H),6:N0} h on {reH.Count,3} jobs)");
        }
    }

    /// <summary>
    /// Ian, 18 Dec: "make the grading more accurate ... rock solid empirical evidence". Read-only evidence of what
    /// drives each person's grade today, printed per person and firm-wide: the share of their production hours on
    /// ACTIVE projects (full contract fee over hours so far), their fee/hr on all projects vs closed projects only vs
    /// fee BILLED so far, and the hour-weighted open year of their projects; firm-wide, the median closed-project
    /// fee/hr by open year, and the rank correlation of the grade with each. It asserts nothing about the numbers.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveGradingEvidence()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        static bool Active(HistoricalProjectRow p) => (p.Status ?? "").Trim().Equals("A", StringComparison.OrdinalIgnoreCase);

        _out.WriteLine($"EVIDENCE excluded={string.Join(",", excluded)}; {summary.Count} people graded; {rows.Count} projects ({rows.Count(Active)} active)");
        _out.WriteLine("name                     score  fee/hr  closed$/hr billed$/hr  active%  meanYr  prodHrs  bill%  eff  health");
        var stats = new List<(double Score, double ActiveShare, double MeanYear, double FeePerHr, double ClosedFph)>();
        LiveReport.RequireSample("people in the summary", summary.Count(), 2);   // D97
        foreach (var r in summary.OrderByDescending(r => r.ProductivityScore))
        {
            var mine = hours.Where(h => h.EmployeeId.Equals(r.EmployeeId, StringComparison.OrdinalIgnoreCase) && proj.ContainsKey(h.Wbs1))
                .Select(h => (H: h.EngHrs + h.DraftHrs, P: proj[h.Wbs1])).Where(x => x.H > 0 && x.P.TotalEngDraft > 0).ToList();
            var prod = mine.Sum(x => x.H);
            if (prod <= 0) { _out.WriteLine($"{r.EmployeeName,-24} no production hours"); continue; }
            var activeShare = mine.Where(x => Active(x.P)).Sum(x => x.H) / prod;
            var closed = mine.Where(x => !Active(x.P)).ToList();
            var closedFph = closed.Sum(x => x.H) > 0 ? closed.Sum(x => x.P.TotalFee * x.H / x.P.TotalEngDraft) / closed.Sum(x => x.H) : 0;
            var billedFph = mine.Sum(x => x.P.FeeBilled * x.H / x.P.TotalEngDraft) / prod;
            var dated = mine.Where(x => x.P.OpenDate.HasValue).ToList();
            var meanYear = dated.Sum(x => x.H) > 0 ? dated.Sum(x => x.P.OpenDate!.Value.Year * x.H) / dated.Sum(x => x.H) : 0;
            stats.Add((r.ProductivityScore, activeShare, meanYear, r.FeePerHr, closedFph));
            _out.WriteLine($"{r.EmployeeName,-24} {r.ProductivityScore,4:N0}  {r.FeePerHr,7:N0}  {closedFph,9:N0}  {billedFph,9:N0}  {activeShare,6:P0}  {meanYear,6:N1}  {prod,7:N0}  {r.BillableRateScore,4:N0}  {r.EfficiencyScore,3:N0}  {r.ProjectHealthScore,5:N0}");
        }

        _out.WriteLine("FIRM closed projects with 50+ production hours: median fee/hr by open year (n)");
        foreach (var y in rows.Where(p => !Active(p) && p.OpenDate.HasValue && p.TotalEngDraft >= 50 && p.TotalFee > 0)
                     .GroupBy(p => p.OpenDate!.Value.Year).OrderBy(g => g.Key))
            _out.WriteLine($"  {y.Key}: ${PerformanceScoring.Median(y.Select(p => p.TotalFee / p.TotalEngDraft).ToList()),5:N0} ({y.Count()})");
        _out.WriteLine("FIRM active projects with 50+ production hours: median fee/hr " +
                       $"${PerformanceScoring.Median(rows.Where(p => Active(p) && p.TotalEngDraft >= 50 && p.TotalFee > 0).Select(p => p.TotalFee / p.TotalEngDraft).ToList()):N0}, " +
                       $"median billed/hr ${PerformanceScoring.Median(rows.Where(p => Active(p) && p.TotalEngDraft >= 50 && p.TotalFee > 0).Select(p => p.FeeBilled / p.TotalEngDraft).ToList()):N0}");

        _out.WriteLine($"SPEARMAN over {stats.Count} people: score~active% {Spearman(stats.Select(s => s.Score), stats.Select(s => s.ActiveShare)):N2}; " +
                       $"score~meanYear {Spearman(stats.Select(s => s.Score), stats.Select(s => s.MeanYear)):N2}; " +
                       $"fee/hr~meanYear {Spearman(stats.Select(s => s.FeePerHr), stats.Select(s => s.MeanYear)):N2}; " +
                       $"fee/hr~closed fee/hr {Spearman(stats.Select(s => s.FeePerHr), stats.Select(s => s.ClosedFph)):N2}");
    }

    /// <summary>
    /// Row 10365: split-half reliability of each grade component. Each person's quarterly hours (tkDetail by year and
    /// quarter, folded per person) are split into odd and even quarters; each component is computed on each half and
    /// the two halves are rank-correlated across the people graded. A component that ranks people differently on two
    /// halves of their own work measures the work's luck, not the person. Read-only; asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveSplitHalfReliability()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The same people the summary grades, with their folded IDs.
        var people = EmployeePerformanceService.Build(rows, hours, excluded)
            .Where(r => r.TotalEngHrs + r.TotalDraftHrs >= 500).ToList();
        var idToPerson = people.SelectMany(p => p.DeltekIds.Select(id => (id, p.EmployeeId)))
            .ToDictionary(x => x.id, x => x.EmployeeId, StringComparer.OrdinalIgnoreCase);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medianBilledByType = rows.Where(p => p.TotalEngDraft >= 50 && p.FeeBilled > 0)
            .GroupBy(p => string.IsNullOrWhiteSpace(p.ConstructionType) ? "(none)" : p.ConstructionType.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => PerformanceScoring.Median(g.Select(p => p.FeeBilled / p.TotalEngDraft).ToList()), StringComparer.OrdinalIgnoreCase);

        var comps = new Dictionary<string, Func<List<QuarterlyEmployeeHours>, double?>>
        {
            ["billable % (own time)"] = q => q.Sum(h => h.TotalHrs) > 100 ? q.Sum(h => h.BillableHrs) / q.Sum(h => h.TotalHrs) : null,
            ["contract fee/hr (today's 40%)"] = q => Share(q, p => p.TotalFee),
            ["billed fee/hr"] = q => Share(q, p => p.FeeBilled),
            ["billed fee/hr vs same-type median"] = q => Share(q, p =>
                medianBilledByType.TryGetValue(string.IsNullOrWhiteSpace(p.ConstructionType) ? "(none)" : p.ConstructionType.Trim(), out var m) && m > 0
                    ? p.FeeBilled / m : 0, perHourIndex: true),
            ["project health (today's 30%)"] = q =>
            {
                var on = q.Where(h => proj.ContainsKey(h.Wbs1) && h.EngHrs + h.DraftHrs > 0).ToList();
                var tot = on.Sum(h => h.EngHrs + h.DraftHrs);
                if (tot < 100) return null;
                return on.Where(h => proj[h.Wbs1].EstEngBudget <= 0 || proj[h.Wbs1].EngHrs <= proj[h.Wbs1].EstEngBudget * Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor)
                         .Sum(h => h.EngHrs + h.DraftHrs) / tot;
            },
        };

        double? Share(List<QuarterlyEmployeeHours> q, Func<HistoricalProjectRow, double> value, bool perHourIndex = false)
        {
            var on = q.Where(h => proj.TryGetValue(h.Wbs1, out var p) && p.TotalEngDraft > 0 && h.EngHrs + h.DraftHrs > 0).ToList();
            var tot = on.Sum(h => h.EngHrs + h.DraftHrs);
            if (tot < 100) return null;
            // fee share = value x (my hours / project hours); per hour = / my hours. For the index, value is already
            // billed fee / (type median $/hr), so value / project hours is the project's $/hr as a multiple of its type.
            return on.Sum(h => value(proj[h.Wbs1]) * (h.EngHrs + h.DraftHrs) / proj[h.Wbs1].TotalEngDraft) / tot;
        }

        LiveReport.RequireSample("people built", people.Count(), 2);   // D97
        var byPerson = quarterly.Where(h => idToPerson.ContainsKey(h.EmployeeId))
            .GroupBy(h => idToPerson[h.EmployeeId], StringComparer.OrdinalIgnoreCase).ToList();
        _out.WriteLine($"SPLIT-HALF over {byPerson.Count} people with 500+ production hours; quarters {quarterly.Min(h => h.Year)}-{quarterly.Max(h => h.Year)}; odd vs even quarter index");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g =>
            {
                var odd = g.Where(h => ((h.Year * 4 + h.Quarter) % 2) == 1).ToList();
                var even = g.Where(h => ((h.Year * 4 + h.Quarter) % 2) == 0).ToList();
                return (A: f(odd), B: f(even));
            }).Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
        // Split by PROJECT (stable hash of WBS1): the two halves are different work, so a project-level figure cannot
        // agree with itself just because the same projects sit in both halves (they do in the quarter split).
        static int Half(string wbs1) { unchecked { var h = 17; foreach (var c in wbs1.Trim().ToUpperInvariant()) h = h * 31 + c; return h & 1; } }
        _out.WriteLine("SPLIT-HALF BY PROJECT (different work in each half):");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g => (A: f(g.Where(h => Half(h.Wbs1) == 0).ToList()), B: f(g.Where(h => Half(h.Wbs1) == 1).ToList())))
                .Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
        // Recent vs older: the same component on the last 8 quarters vs everything before.
        var cut = quarterly.Max(h => h.Year * 4 + h.Quarter) - 8;
        _out.WriteLine($"RECENT (last 8 quarters) vs EARLIER, same people:");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g => (A: f(g.Where(h => h.Year * 4 + h.Quarter > cut).ToList()), B: f(g.Where(h => h.Year * 4 + h.Quarter <= cut).ToList())))
                .Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
    }

    /// <summary>
    /// Row 10365: one person's grade, line by line (KOR_GRADE_PERSON = part of the name). Every project with their
    /// production hours in the review period: their hours, the project's production hours, contract fee, posted
    /// billed, unposted billed, % billed and status; and where their non-production time went. Read-only.
    /// </summary>
    [LiveFinancialsFact(AlsoNeeds = "KOR_GRADE_PERSON")]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LivePersonBreakdown()
    {
        var who = Environment.GetEnvironmentVariable("KOR_GRADE_PERSON") ?? "";   // set: the attribute skips otherwise

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var mine = hours.Where(h => h.EmployeeName.Contains(who, StringComparison.OrdinalIgnoreCase)).ToList();
        _out.WriteLine($"PERSON {who}: {mine.Select(h => h.EmployeeName).Distinct().FirstOrDefault()} ids {string.Join("+", mine.Select(h => h.SourceEmployeeId).Distinct())}; " +
                       $"period hours all {mine.Sum(h => h.RecentTotalHrs):N1}, billable {mine.Sum(h => h.RecentBillableHrs):N1}, production {mine.Sum(h => h.RecentEngHrs + h.RecentDraftHrs):N1}");
        _out.WriteLine("wbs1       st  myHrs  projProd   contract     posted   unposted  %billed  posted$/hr  incl.unposted$/hr  name");
        LiveReport.RequireSample($"hour rows for {who}", mine.Count, 1);   // D97
        foreach (var h in mine.Where(h => h.RecentEngHrs + h.RecentDraftHrs > 0 && proj.ContainsKey(h.Wbs1)).OrderByDescending(h => h.RecentEngHrs + h.RecentDraftHrs))
        {
            var p = proj[h.Wbs1];
            var my = h.RecentEngHrs + h.RecentDraftHrs;
            _out.WriteLine($"{p.Wbs1,-10} {p.Status,-2} {my,6:N0} {p.TotalEngDraft,9:N0} {p.TotalFee,10:N0} {p.FeeBilled,10:N0} {p.UnpostedFeeBilled,10:N0} {p.PercentBilledWithUnposted,7:P0} " +
                           $"{(p.TotalEngDraft > 0 ? p.FeeBilled / p.TotalEngDraft : 0),10:N0} {(p.TotalEngDraft > 0 ? p.FeeBilledWithUnposted / p.TotalEngDraft : 0),17:N0}  {p.Name}");
        }
        _out.WriteLine("NON-PRODUCTION hours in the period by project number (top 15):");
        foreach (var h in mine.Where(h => h.RecentTotalHrs - (h.RecentEngHrs + h.RecentDraftHrs) > 0)
                     .OrderByDescending(h => h.RecentTotalHrs - h.RecentEngHrs - h.RecentDraftHrs).Take(15))
            _out.WriteLine($"  {h.Wbs1,-10} total {h.RecentTotalHrs,7:N1} prod {h.RecentEngHrs + h.RecentDraftHrs,7:N1} billable {h.RecentBillableHrs,7:N1}  {(proj.TryGetValue(h.Wbs1, out var q) ? q.Name : "(not a project row)")}");
    }

    /// <summary>
    /// Row 10365, Ian 19 Dec: "There must be a way for you to derive that." Each person's OWN effect on project
    /// results, teammates held constant: ridge regression ("adjusted plus-minus") of each project's
    /// ln(billed $/hr ÷ the typical for its fee band) on the team's hour shares. Fitted on each half of the projects
    /// (stable hash of WBS1) and rank-correlated for the people with enough hours in both halves: if the halves agree,
    /// the effect is the person's, not their projects' luck. Fitted on the review period's hours and on all hours.
    /// Read-only; asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveAdjustedContribution()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);
        LiveReport.RequireSample("people in the summary", summary.Count(), 2);   // D97
        var names = hours.GroupBy(h => h.EmployeeId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().EmployeeName, StringComparer.OrdinalIgnoreCase);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medians = EmployeePerformanceService.BandMedians(proj.Values);
        static int Half(string wbs1) { unchecked { var h = 17; foreach (var c in wbs1.Trim().ToUpperInvariant()) h = h * 31 + c; return h & 1; } }

        foreach (var (label, hrsOf) in new (string, Func<EmployeeProjectHours, double>)[]
                 { ("REVIEW PERIOD hours", h => h.RecentEngHrs + h.RecentDraftHrs), ("ALL hours since 2020", h => h.EngHrs + h.DraftHrs) })
        {
            // Projects: 50+ team hours in the chosen hours, a typical for their band, something billed.
            var teams = hours.Where(h => hrsOf(h) > 0 && proj.ContainsKey(h.Wbs1))
                .GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Wbs1: g.Key, P: proj[g.Key], Team: g.GroupBy(h => h.EmployeeId, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Sum(hrsOf), StringComparer.OrdinalIgnoreCase)))
                .Where(t => t.Team.Values.Sum() >= 50 && t.P.FeeBilledWithUnposted > 0 && EmployeePerformanceService.ProjectIndex(t.P, medians).HasValue)
                .ToList();
            var people = teams.SelectMany(t => t.Team.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            _out.WriteLine($"ADJUSTED ({label}): {teams.Count} projects, {people.Count} people");

            foreach (var lambda in new[] { 2.0, 8.0 })
            {
                var a = Fit(teams.Where(t => Half(t.Wbs1) == 0).ToList(), people, medians, lambda);
                var b = Fit(teams.Where(t => Half(t.Wbs1) == 1).ToList(), people, medians, lambda);
                var both = summary.Where(r => r.HasGrade && a.Exposure.GetValueOrDefault(r.EmployeeId) >= 2 && b.Exposure.GetValueOrDefault(r.EmployeeId) >= 2).ToList();
                var rhoAdj = Spearman(both.Select(r => a.Beta[r.EmployeeId]), both.Select(r => b.Beta[r.EmployeeId]));
                // The same halves for today's hours-weighted value index, for comparison.
                double Simple(List<(string Wbs1, HistoricalProjectRow P, Dictionary<string, double> Team)> ts, string id)
                {
                    var mine = ts.Where(t => t.Team.ContainsKey(id)).ToList();
                    var hsum = mine.Sum(t => t.Team[id]);
                    return hsum > 0 ? mine.Sum(t => t.Team[id] * EmployeePerformanceService.ProjectIndex(t.P, medians)!.Value) / hsum : 1;
                }
                var ha = teams.Where(t => Half(t.Wbs1) == 0).ToList();
                var hb = teams.Where(t => Half(t.Wbs1) == 1).ToList();
                var rhoSimple = Spearman(both.Select(r => Simple(ha, r.EmployeeId)), both.Select(r => Simple(hb, r.EmployeeId)));
                _out.WriteLine($"  lambda {lambda,4:N1}: split-half rho adjusted {rhoAdj,5:N2} vs simple hours-weighted {rhoSimple,5:N2} (n {both.Count} graded people)");
            }

            var full = Fit(teams, people, medians, 8.0);
            _out.WriteLine("  effect per person (lambda 8; x typical when they do the whole job; exposure = projects-equivalent):");
            foreach (var id in full.Beta.Keys.Where(k => full.Exposure[k] >= 2).OrderByDescending(k => full.Beta[k]))
            {
                var row = summary.FirstOrDefault(r => r.EmployeeId.Equals(id, StringComparison.OrdinalIgnoreCase));
                _out.WriteLine($"    {names.GetValueOrDefault(id, id),-24} {row?.GradeRole ?? "(not in summary)",-11} x{Math.Exp(full.Beta[id]),5:0.00}  exposure {full.Exposure[id],6:N1}  simple value {row?.ValueIndex ?? 0,4:0.00}");
            }
        }
    }

    /// <summary>
    /// Row 10365, the strongest test: does a person's value estimated from 2020-2024 PREDICT their value on projects
    /// they worked in 2025-2026 that were NOT in the 2020-2024 data? Training outcomes: closed projects or 80%+
    /// billed ("mature"), or all. Predictors: the adjusted effect (ridge) and the simple hours-weighted index, each
    /// rank-correlated with the person's 2025-26 simple index on new projects. Billable % is tested the same way.
    /// Read-only; asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LivePredictiveValidity()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var personOf = hours.Where(h => !string.IsNullOrWhiteSpace(h.SourceEmployeeId)).GroupBy(h => h.SourceEmployeeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().EmployeeId, StringComparer.OrdinalIgnoreCase);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staff = EmployeePerformanceService.Build(rows, hours, excluded).Where(r => r.GradeRole is "Engineering" or "Drafting").Select(r => r.EmployeeId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medians = EmployeePerformanceService.BandMedians(proj.Values);
        static bool Active(HistoricalProjectRow p) => (p.Status ?? "").Trim().Equals("A", StringComparison.OrdinalIgnoreCase);
        bool Mature(HistoricalProjectRow p) => !Active(p) || p.PercentBilledWithUnposted >= 0.80;

        var q = quarterly.Select(h => (Person: personOf.TryGetValue(h.EmployeeId, out var p) ? p : h.EmployeeId, H: h)).ToList();
        LiveReport.RequireSample("engineers and drafters graded", staff.Count(), 3);   // D97
        var train = q.Where(x => x.H.Year <= 2024).ToList();
        var test = q.Where(x => x.H.Year >= 2025).ToList();
        var trainProjects = train.Where(x => x.H.EngHrs + x.H.DraftHrs > 0).Select(x => x.H.Wbs1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<(string Wbs1, HistoricalProjectRow P, Dictionary<string, double> Team)> Teams(IEnumerable<(string Person, QuarterlyEmployeeHours H)> src, Func<HistoricalProjectRow, bool> keep)
            => src.Where(x => x.H.EngHrs + x.H.DraftHrs > 0 && proj.ContainsKey(x.H.Wbs1))
                .GroupBy(x => x.H.Wbs1, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Wbs1: g.Key, P: proj[g.Key], Team: g.GroupBy(x => x.Person, StringComparer.OrdinalIgnoreCase).ToDictionary(y => y.Key, y => y.Sum(z => z.H.EngHrs + z.H.DraftHrs), StringComparer.OrdinalIgnoreCase)))
                .Where(t => t.Team.Values.Sum() >= 50 && t.P.FeeBilledWithUnposted > 0 && EmployeePerformanceService.ProjectIndex(t.P, medians).HasValue && keep(t.P))
                .ToList();
        double? SimpleOf(List<(string Wbs1, HistoricalProjectRow P, Dictionary<string, double> Team)> ts, string id, double minHrs)
        {
            var mine = ts.Where(t => t.Team.ContainsKey(id)).ToList();
            var hsum = mine.Sum(t => t.Team[id]);
            return hsum >= minHrs ? mine.Sum(t => t.Team[id] * EmployeePerformanceService.ProjectIndex(t.P, medians)!.Value) / hsum : null;
        }

        // Outcome: 2025-26 simple index on NEW projects only (none of their 2020-24 hours), 200+ hours.
        var testNew = Teams(test.Where(x => !trainProjects.Contains(x.H.Wbs1)), _ => true);
        _out.WriteLine($"PREDICTIVE: train 2020-2024, test 2025-2026 on {testNew.Count} new projects; staff {staff.Count}");
        foreach (var (label, keep) in new (string, Func<HistoricalProjectRow, bool>)[] { ("all train projects", _ => true), ("mature train projects (closed or 80%+ billed)", Mature) })
        {
            var tr = Teams(train, keep);
            var people = tr.SelectMany(t => t.Team.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var lambda in new[] { 4.0, 8.0, 16.0 })
            {
                var fit = Fit(tr, people, medians, lambda);
                var pairsAdj = staff.Select(id => (A: fit.Beta.TryGetValue(id, out var b) && fit.Exposure[id] >= 2 ? b : (double?)null, B: SimpleOf(testNew, id, 200)))
                    .Where(p => p.A.HasValue && p.B.HasValue).ToList();
                var pairsSimple = staff.Select(id => (A: SimpleOf(tr, id, 200), B: SimpleOf(testNew, id, 200))).Where(p => p.A.HasValue && p.B.HasValue).ToList();
                _out.WriteLine($"  {label}, lambda {lambda,4:N0} ({tr.Count} projects): adjusted predicts rho {Spearman(pairsAdj.Select(p => p.A!.Value), pairsAdj.Select(p => p.B!.Value)),5:N2} (n {pairsAdj.Count}); " +
                               $"simple predicts rho {Spearman(pairsSimple.Select(p => p.A!.Value), pairsSimple.Select(p => p.B!.Value)),5:N2} (n {pairsSimple.Count})");
            }
        }
        // Billable % (own time, leave out): 2020-24 vs 2025-26.
        double? Bill(IEnumerable<(string Person, QuarterlyEmployeeHours H)> src, string id)
        {
            var mine = src.Where(x => x.Person.Equals(id, StringComparison.OrdinalIgnoreCase)).Select(x => x.H).ToList();
            var leave = mine.Where(h => EmployeePerformanceService.LeaveWbs1.Contains(h.Wbs1, StringComparer.OrdinalIgnoreCase)).Sum(h => h.TotalHrs);
            var avail = mine.Sum(h => h.TotalHrs) - leave;
            return avail >= 500 ? mine.Sum(h => h.BillableHrs) / avail : null;
        }
        var pb = staff.Select(id => (A: Bill(train, id), B: Bill(test, id))).Where(p => p.A.HasValue && p.B.HasValue).ToList();
        LiveReport.RequireVaried("billable %, 2020-24 against 2025-26", pb.Select(p => p.A!.Value), pb.Select(p => p.B!.Value));   // D97 (third review)
        _out.WriteLine($"  billable % (leave out): 2020-24 predicts 2025-26 rho {Spearman(pb.Select(p => p.A!.Value), pb.Select(p => p.B!.Value)),5:N2} (n {pb.Count})");
    }

    /// <summary>
    /// Row 10464 (D28): the trust figures on the CURRENT grade. Every number comes out of the grade's own builder
    /// (EmployeePerformanceService.Build), fed quarterly hours for a chosen set of quarters as its review period, so there is
    /// no second copy of the method here (the 19 Dec tests above hold their own, on all years since 2020).
    ///  - STABLE: the last 8 quarters. Billable %: alternate quarters. Value: the person's jobs dealt at random into two
    ///    halves, 200 seeded deals, the median agreement (one deal is luck). People graded on the full 8 quarters, with half the
    ///    grade's minimum hours in each half.
    ///  - PREDICTS: graded on 2023-24 (8 quarters) vs 2025-26: billable %, and the plain hours-weighted job index on jobs nobody
    ///    worked on before 2025 (50+ hours, 200+ hours per person).
    /// COVERS: the measures behind the grade. DOES NOT COVER: the 0-100 score itself, or people who have since left (only
    /// current staff are graded). A same-class fault it would NOT show: a job's whole-life rate used in both periods is
    /// today's, not the rate known at the end of 2024.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async System.Threading.Tasks.Task LiveTrustOnTheCurrentGrade()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var links = (Environment.GetEnvironmentVariable("KOR_GRADE_LINKS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('>')).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None, links);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var who = hours.GroupBy(h => h.SourceEmployeeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (g.First().EmployeeId, g.First().EmployeeName, Gradable: g.Any(h => h.IsGradable)), StringComparer.OrdinalIgnoreCase);

        static int Q(QuarterlyEmployeeHours h) => h.Year * 4 + h.Quarter;
        Dictionary<string, EmployeeSummaryRow> Grade(IEnumerable<QuarterlyEmployeeHours> period)
            => EmployeePerformanceService.Build(rows, period.GroupBy(h => (Id: h.EmployeeId.ToUpperInvariant(), Job: h.Wbs1.ToUpperInvariant())).Select(g =>
            {
                var first = g.First();
                var p = who.TryGetValue(first.EmployeeId, out var w) ? w : (EmployeeId: first.EmployeeId, EmployeeName: first.EmployeeName, Gradable: false);
                double eng = g.Sum(h => h.EngHrs), draft = g.Sum(h => h.DraftHrs), bill = g.Sum(h => h.BillableHrs), total = g.Sum(h => h.TotalHrs);
                var leave = EmployeePerformanceService.LeaveWbs1.Contains(first.Wbs1, StringComparer.OrdinalIgnoreCase) ? total : 0;
                return new EmployeeProjectHours
                {
                    EmployeeId = p.EmployeeId, SourceEmployeeId = first.EmployeeId, EmployeeName = p.EmployeeName, IsGradable = p.Gradable, Wbs1 = first.Wbs1,
                    EngHrs = eng, DraftHrs = draft, BillableHrs = bill, TotalHrs = total, LeaveHrs = leave,
                    RecentEngHrs = eng, RecentDraftHrs = draft, RecentBillableHrs = bill, RecentTotalHrs = total, RecentLeaveHrs = leave,
                };
            }).ToList(), excluded).ToDictionary(r => r.EmployeeId, StringComparer.OrdinalIgnoreCase);
        static double Prod(EmployeeSummaryRow r) => r.TotalEngHrs + r.TotalDraftHrs;
        (double Rho, int N) Agree(IEnumerable<string> ids, Dictionary<string, EmployeeSummaryRow> a, Dictionary<string, EmployeeSummaryRow> b,
            double minA, double minB, Func<EmployeeSummaryRow, double?> fa, Func<EmployeeSummaryRow, double?> fb)
        {
            var pairs = ids.Where(id => a.ContainsKey(id) && b.ContainsKey(id) && Prod(a[id]) >= minA && Prod(b[id]) >= minB)
                .Select(id => (A: fa(a[id]), B: fb(b[id]))).Where(p => p.A.HasValue && p.B.HasValue).ToList();
            // D97 (third review, 23 Dec): on two pairs, or on one value repeated, a rank agreement means nothing; the trust text quotes these.
            LiveReport.RequireVaried("pairs compared", pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value));
            return (Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)), pairs.Count);
        }
        static double? Value(EmployeeSummaryRow r) => r.ValueProjects > 0 ? r.ValueIndex : null;
        static double? Billable(EmployeeSummaryRow r) => r.TotalAllHrs > 0 ? r.BillablePct : null;
        const double half = EmployeePerformanceService.MinGradeProductionHours / 2;

        var last = quarterly.Max(Q);
        var window = quarterly.Where(h => Q(h) > last - 8).ToList();
        var full = Grade(window);
        var graded = full.Values.Where(r => r.HasGrade).Select(r => r.EmployeeId).ToList();
        // The quarters stand in for the screen's 24 months to the day: the two must grade nearly the same.
        var screen = EmployeePerformanceService.Build(rows, hours, excluded).Where(r => r.HasGrade).ToDictionary(r => r.EmployeeId, StringComparer.OrdinalIgnoreCase);
        LiveReport.RequireSample("people graded on the last 8 quarters", graded.Count, 10);
        var both = graded.Where(screen.ContainsKey).ToList();
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}: graded on the last 8 quarters {graded.Count}, on the screen {screen.Count}, in both {both.Count}; largest score difference {both.Max(id => Math.Abs(full[id].ProductivityScore - screen[id].ProductivityScore)):N0}");

        var odd = Grade(window.Where(h => Q(h) % 2 == 1)); var even = Grade(window.Where(h => Q(h) % 2 == 0));
        var b1 = Agree(graded, odd, even, half, half, Billable, Billable);
        var v1 = Agree(graded, odd, even, half, half, Value, Value);
        _out.WriteLine($"STABLE, alternate quarters: billable {b1.Rho:N2} (n {b1.N}); value {v1.Rho:N2} (n {v1.N}; the same jobs sit in both halves)");
        var jobs = window.Select(h => h.Wbs1.ToUpperInvariant()).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var deals = Enumerable.Range(0, 200).Select(seed =>
        {
            var rnd = new Random(seed);
            var left = jobs.Where(_ => rnd.Next(2) == 0).ToHashSet(StringComparer.Ordinal);
            var a = Grade(window.Where(h => left.Contains(h.Wbs1.ToUpperInvariant()))); var b = Grade(window.Where(h => !left.Contains(h.Wbs1.ToUpperInvariant())));
            var fit = Agree(graded, a, b, half, half, Value, Value);
            var raw = Agree(graded, a, b, half, half, r => r.RawValueIndex, r => r.RawValueIndex);
            return (Fit: fit.Rho, Raw: raw.Rho, fit.N);
        }).ToList();
        static string Spread(IEnumerable<double> xs) { var s = xs.OrderBy(x => x).ToList(); return $"median {PerformanceScoring.Median(s):N2}, middle half {s[s.Count / 4]:N2} to {s[s.Count * 3 / 4]:N2}"; }
        _out.WriteLine($"STABLE, jobs in two halves, 200 deals: value {Spread(deals.Select(d => d.Fit))}; plain job average {Spread(deals.Select(d => d.Raw))}; people {deals.Min(d => d.N)}-{deals.Max(d => d.N)}");

        var before2025 = quarterly.Where(h => h.Year < 2025 && h.EngHrs + h.DraftHrs > 0).Select(h => h.Wbs1.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        var train = Grade(quarterly.Where(h => h.Year is 2023 or 2024));
        var later = Grade(quarterly.Where(h => h.Year >= 2025));
        var newJobs = quarterly.Where(h => h.Year >= 2025 && h.EngHrs + h.DraftHrs > 0 && !before2025.Contains(h.Wbs1.ToUpperInvariant()))
            .GroupBy(h => h.Wbs1.ToUpperInvariant()).Where(g => g.Sum(h => h.EngHrs + h.DraftHrs) >= EmployeePerformanceService.BandMedianMinHours
                && rows.Any(p => p.Wbs1.Equals(g.Key, StringComparison.OrdinalIgnoreCase) && p.FeeBilledWithUnposted > 0)).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var onNew = Grade(quarterly.Where(h => h.Year >= 2025 && newJobs.Contains(h.Wbs1.ToUpperInvariant())));
        var trained = train.Values.Where(r => r.HasGrade).Select(r => r.EmployeeId).ToList();
        LiveReport.RequireSample("people graded on 2023-24", trained.Count, 3);
        var pb = Agree(trained, train, later, 0, half, Billable, Billable);
        var pv = Agree(trained, train, onNew, 0, 200, Value, r => r.RawValueIndex);
        var pr = Agree(trained, train, onNew, 0, 200, r => r.RawValueIndex, r => r.RawValueIndex);
        _out.WriteLine($"PREDICTS, 2023-24 to 2025-26: billable {pb.Rho:N2} (n {pb.N}); value on {newJobs.Count} new jobs {pv.Rho:N2} (n {pv.N}); plain job average {pr.Rho:N2} (n {pr.N}); graded on 2023-24 {trained.Count}");

        // LIKE FOR LIKE: the same people, builder and new jobs, with the value fitted on every year since 2020 instead of 24
        // months (what the grade did until 20 Dec), and how often the longer period agrees better when the people are redrawn.
        var trainAll = Grade(quarterly.Where(h => h.Year < 2025));
        var same = trained.Where(id => trainAll.ContainsKey(id) && onNew.ContainsKey(id) && Prod(onNew[id]) >= 200
            && Value(train[id]).HasValue && Value(trainAll[id]).HasValue).ToList();
        double Rho(IReadOnlyList<string> ids, Dictionary<string, EmployeeSummaryRow> t) => Spearman(ids.Select(id => t[id].ValueIndex), ids.Select(id => onNew[id].RawValueIndex));
        var draw = new Random(1);
        var gaps = Enumerable.Range(0, 5000).Select(_ => { var ids = same.Select(_ => same[draw.Next(same.Count)]).ToList(); return Rho(ids, trainAll) - Rho(ids, train); }).OrderBy(x => x).ToList();
        _out.WriteLine($"SAME {same.Count} PEOPLE, value predicts new jobs: 24 months {Rho(same, train):N2}, all years since 2020 {Rho(same, trainAll):N2}; difference, 80% of redraws {gaps[500]:N2} to {gaps[4500]:N2}, longer period better in {gaps.Count(g => g > 0) / 5000.0:P0}");
        var allJobs = quarterly.Select(h => h.Wbs1.ToUpperInvariant()).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var allDeals = Enumerable.Range(0, 200).Select(seed =>
        {
            var rnd = new Random(seed);
            var left = allJobs.Where(_ => rnd.Next(2) == 0).ToHashSet(StringComparer.Ordinal);
            return Agree(graded, Grade(quarterly.Where(h => left.Contains(h.Wbs1.ToUpperInvariant()))), Grade(quarterly.Where(h => !left.Contains(h.Wbs1.ToUpperInvariant()))), half, half, Value, Value).Rho;
        }).ToList();
        _out.WriteLine($"SAME PEOPLE, jobs in two halves, all years since 2020: value {Spread(allDeals)}");
    }

    /// <summary>
    /// Jim X39, Ian 20 Dec: "Workload Pattern" shows Erratic for most people. Read-only: for each person on the Performance
    /// Summary, the measure as it was built until 20 Dec (in PerformanceScoring: coefficient of variation of the review
    /// window's production hours ACROSS PROJECTS; Steady &lt; 0.3, Variable &lt; 0.6, Erratic otherwise), recomputed here and
    /// labelled with those thresholds (the row was removed 20 Dec on Ian's word, #157089), beside two candidates:
    /// how concentrated the hours are (top job's share; jobs holding 80%)
    /// and the week-to-week spread of billable hours over the loader's 12 weeks (EmployeeAnalyticsService weekly query).
    /// Prints the label counts and the quartiles of each. Asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]   // D97: a readout for a person, with only a minimum-sample check
    public async System.Threading.Tasks.Task LiveWorkloadPattern()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, weekly, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);
        LiveReport.RequireSample("people in the summary", summary.Count(), 2);   // D97
        var known = rows.Select(r => r.Wbs1).ToHashSet(StringComparer.OrdinalIgnoreCase);

        static double Cv(IReadOnlyList<double> v)
        {
            if (v.Count == 0) return 0;
            var mean = v.Average();
            return mean > 0 ? Math.Sqrt(v.Sum(h => (h - mean) * (h - mean)) / v.Count) / mean : 0;
        }
        // The removed row's own thresholds (Ian 20 Dec "Remove the row", #157089), kept here as the record of why.
        static string OldLabel(double cv) => cv switch { < 0.3 => "Steady", < 0.6 => "Variable", _ => "Erratic" };
        static string Q(IEnumerable<double> v)
        {
            var s = v.OrderBy(x => x).ToList();
            if (s.Count == 0) return "n/a";
            double At(double p) => s[Math.Min(s.Count - 1, (int)Math.Floor(p * (s.Count - 1)))];
            return $"min {s[0]:0.00} p25 {At(0.25):0.00} median {At(0.5):0.00} p75 {At(0.75):0.00} max {s[^1]:0.00} (n {s.Count})";
        }

        var weeks = weekly.Select(w => w.WeekStart).Distinct().OrderBy(d => d).ToList();
        _out.WriteLine($"LIVE {summary.Count} summary rows; weekly data {weeks.Count} weeks {weeks.FirstOrDefault():yyyy-MM-dd}..{weeks.LastOrDefault():yyyy-MM-dd}");
        _out.WriteLine("name                     role        grade  jobs  CV-across-jobs label     top-job%  jobs-for-80%  weekly-bill-CV  weeks");
        var lines = new List<(EmployeeSummaryRow R, int Jobs, double Cv, double Top, int J80, double WeekCv, int Weeks)>();
        foreach (var r in summary)
        {
            var perJob = hours.Where(h => h.EmployeeId.Equals(r.EmployeeId, StringComparison.OrdinalIgnoreCase)
                                          && known.Contains(h.Wbs1) && (h.RecentEngHrs + h.RecentDraftHrs) > 0)
                .GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Sum(h => h.RecentEngHrs + h.RecentDraftHrs)).OrderByDescending(x => x).ToList();
            var cv = perJob.Count >= 3 ? Cv(perJob) : 0;
            var total = perJob.Sum();
            var top = total > 0 ? perJob[0] / total : 0;
            var j80 = 0; var run = 0.0;
            foreach (var h in perJob) { if (total <= 0 || run >= 0.8 * total) break; run += h; j80++; }
            var ids = r.DeltekIds.Count > 0 ? r.DeltekIds.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { r.EmployeeId };
            var byWeek = weeks.Select(wk => weekly.Where(w => w.WeekStart == wk && ids.Contains(w.EmployeeId)).Sum(w => w.BillableHrs)).ToList();
            var worked = weeks.Where(wk => weekly.Any(w => w.WeekStart == wk && ids.Contains(w.EmployeeId) && w.TotalHrs > 0)).ToList();
            var workedBill = worked.Select(wk => weekly.Where(w => w.WeekStart == wk && ids.Contains(w.EmployeeId)).Sum(w => w.BillableHrs)).ToList();
            lines.Add((r, perJob.Count, cv, top, j80, Cv(workedBill), worked.Count));
        }
        foreach (var x in lines.OrderBy(x => x.R.GradeRole).ThenByDescending(x => x.R.ProductivityScore))
            _out.WriteLine($"{x.R.EmployeeName,-24} {x.R.GradeRole,-11} {(x.R.HasGrade ? x.R.ProductivityScore.ToString("0") : "n/a"),5}  {x.Jobs,4}  {x.Cv,14:0.00} {OldLabel(x.Cv),-9} {x.Top,8:P0}  {x.J80,12}  {x.WeekCv,14:0.00}  {x.Weeks,5}");

        var graded = lines.Where(x => x.R.HasGrade).ToList();
        _out.WriteLine($"GRADED {graded.Count}: labels " + string.Join(", ", graded.GroupBy(x => OldLabel(x.Cv)).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        _out.WriteLine("  CV across jobs:       " + Q(graded.Select(x => x.Cv)));
        _out.WriteLine("  jobs (3+ needed):     " + Q(graded.Select(x => (double)x.Jobs)));
        _out.WriteLine("  top job share:        " + Q(graded.Select(x => x.Top)));
        _out.WriteLine("  jobs holding 80%:     " + Q(graded.Select(x => (double)x.J80)));
        _out.WriteLine("  weekly billable CV:   " + Q(graded.Select(x => x.WeekCv)));
    }

    /// <summary>
    /// Ian 20 Dec (#157085): "Do 1 and 2. And be clear - I'm not trying to influence you to include BAD data". Read-only
    /// test of two figures to SHOW (not score), each dropped if it is not stable enough:
    /// 1 TREND - billable % and value (hours-weighted project index, the grade's ProjectIndex) on the last 4 quarters vs
    ///   the 4 before, each as % of the role's typical (median graded person) in that period. Noise band = the 80th
    ///   percentile, across people, of |odd quarters - even quarters| over the same 8 quarters (two halves of one period:
    ///   no real change to find). A change is called only outside the band. Prints how many people that is.
    /// 2 CONSISTENCY - over the review window's jobs, how many of the person's most influential jobs (largest
    ///   |index - 1| x hours) must be removed before their value is within 5% of typical: 0 = at typical already,
    ///   1-2 = "rests on N jobs", more = "broad". Stability: the same label built on two disjoint halves of their jobs
    ///   (stable hash of WBS1) - agreement printed. Asserts nothing.
    /// </summary>
    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task LiveTrendAndConsistency()
    {

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var graded = EmployeePerformanceService.Build(rows, hours, excluded).Where(r => r.HasGrade).ToList();
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medians = EmployeePerformanceService.BandMedians(proj.Values);
        var idToPerson = graded.SelectMany(p => (p.DeltekIds.Count > 0 ? p.DeltekIds : new[] { p.EmployeeId }).Select(id => (id, p.EmployeeId)))
            .GroupBy(x => x.id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().EmployeeId, StringComparer.OrdinalIgnoreCase);
        var byPerson = quarterly.Where(q => idToPerson.ContainsKey(q.EmployeeId))
            .GroupBy(q => idToPerson[q.EmployeeId], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var leave = EmployeePerformanceService.LeaveWbs1.ToHashSet(StringComparer.OrdinalIgnoreCase);

        double? Billable(IEnumerable<QuarterlyEmployeeHours> q) => EmployeeTrend.BillablePct(q);   // the screen's definition (review 5797)
        double? billableBand = null;
        double? Value(IEnumerable<QuarterlyEmployeeHours> q)
        {
            double w = 0, s = 0;
            foreach (var g in q.GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase))
            {
                if (!proj.TryGetValue(g.Key, out var p)) continue;
                var ix = EmployeePerformanceService.ProjectIndex(p, medians);
                var hrs = g.Sum(h => h.EngHrs + h.DraftHrs);
                if (ix is null || hrs <= 0) continue;
                w += hrs; s += hrs * ix.Value;
            }
            return w >= 150 ? s / w : null;
        }
        var maxQ = quarterly.Max(q => q.Year * 4 + (q.Quarter - 1));
        int Qi(QuarterlyEmployeeHours q) => q.Year * 4 + (q.Quarter - 1);
        bool Recent(QuarterlyEmployeeHours q) => Qi(q) > maxQ - 4;
        bool Earlier(QuarterlyEmployeeHours q) => Qi(q) <= maxQ - 4 && Qi(q) > maxQ - 8;
        bool In8(QuarterlyEmployeeHours q) => Qi(q) > maxQ - 8;
        _out.WriteLine($"Quarters: recent = last 4 to {maxQ / 4} Q{maxQ % 4 + 1} (the current quarter is partial), earlier = the 4 before. {graded.Count} graded people.");

        foreach (var (label, f) in new (string, Func<IEnumerable<QuarterlyEmployeeHours>, double?>)[] { ("billable %", Billable), ("value index", Value) })
        {
            // Each person's figure as % of the role's typical in the same slice.
            Dictionary<string, double?> Rel(Func<QuarterlyEmployeeHours, bool> slice)
            {
                var raw = graded.ToDictionary(p => p.EmployeeId, p => byPerson.TryGetValue(p.EmployeeId, out var l) ? f(l.Where(slice)) : null, StringComparer.OrdinalIgnoreCase);
                var typ = graded.GroupBy(p => p.GradeRole).ToDictionary(g => g.Key, g => PerformanceScoring.Median(g.Where(p => raw[p.EmployeeId].HasValue).Select(p => raw[p.EmployeeId]!.Value).ToList()));
                return graded.ToDictionary(p => p.EmployeeId, p => raw[p.EmployeeId] is double v && typ[p.GradeRole] > 0 ? v / typ[p.GradeRole] * 100 : (double?)null, StringComparer.OrdinalIgnoreCase);
            }
            var rec = Rel(Recent); var ear = Rel(Earlier);
            var odd = Rel(q => In8(q) && Qi(q) % 2 == 1); var even = Rel(q => In8(q) && Qi(q) % 2 == 0);
            var noise = graded.Where(p => odd[p.EmployeeId].HasValue && even[p.EmployeeId].HasValue)
                .Select(p => Math.Abs(odd[p.EmployeeId]!.Value - even[p.EmployeeId]!.Value)).OrderBy(x => x).ToList();
            var band = noise.Count > 0 ? noise[(int)Math.Floor(0.8 * (noise.Count - 1))] : double.NaN;
            if (label == "billable %") billableBand = band;
            var pairs = graded.Where(p => rec[p.EmployeeId].HasValue && ear[p.EmployeeId].HasValue).ToList();
            var rho = Spearman(pairs.Select(p => rec[p.EmployeeId]!.Value), pairs.Select(p => ear[p.EmployeeId]!.Value));
            _out.WriteLine($"\nTREND {label}: noise band (80th pct of |odd - even| quarters, n {noise.Count}) = {band:0.0} pts of typical; median |odd-even| {(noise.Count > 0 ? noise[noise.Count / 2] : double.NaN):0.0}; recent vs earlier rank rho {rho:0.00} (n {pairs.Count})");
            var calls = 0;
            foreach (var p in pairs.OrderBy(p => p.GradeRole).ThenByDescending(p => rec[p.EmployeeId]!.Value - ear[p.EmployeeId]!.Value))
            {
                var d = rec[p.EmployeeId]!.Value - ear[p.EmployeeId]!.Value;
                var call = Math.Abs(d) <= band ? "steady" : d > 0 ? "IMPROVING" : "SLIPPING";
                if (call != "steady") calls++;
                _out.WriteLine($"  {p.EmployeeName,-24} {p.GradeRole,-11} earlier {ear[p.EmployeeId]!.Value,5:0} recent {rec[p.EmployeeId]!.Value,5:0} change {d,+6:+0;-0;0} -> {call}");
            }
            _out.WriteLine($"  called a change: {calls} of {pairs.Count}");
        }

        // The screen's own code (EmployeeTrend, billable % only) must give the band and calls printed above.
        var prodBand = EmployeeTrend.Apply(graded, quarterly);
        Assert.True(billableBand.HasValue && prodBand.HasValue, "a band from both the readout and EmployeeTrend.Apply");
        Assert.Equal(billableBand!.Value, prodBand!.Value, 9);   // the screen's code and this readout agree (review 5797)
        _out.WriteLine($"\nEmployeeTrend.Apply (the screen's code): band {prodBand:0.0}; " +
            string.Join(", ", graded.GroupBy(r => r.BillableTrend).OrderBy(g => g.Key).Select(g => $"{(g.Key == "" ? "no trend" : g.Key)} {g.Count()}")));

        // CONSISTENCY over the review window (the grade's own period, EmployeeProjectHours Recent*).
        static int Half(string wbs1) { unchecked { var h = 17; foreach (var c in wbs1.Trim().ToUpperInvariant()) h = h * 31 + c; return h & 1; } }
        var typValue = graded.GroupBy(p => p.GradeRole).ToDictionary(g => g.Key, g => PerformanceScoring.Median(g.Select(p => p.RawValueIndex).ToList()));
        string Consistency(List<(double Hrs, double Ix)> jobs, double typical)
        {
            if (jobs.Sum(j => j.Hrs) < 150) return "n/a";
            double V(IEnumerable<(double Hrs, double Ix)> js) { var l = js.ToList(); var w = l.Sum(j => j.Hrs); return w > 0 ? l.Sum(j => j.Hrs * j.Ix) / w : typical; }
            if (Math.Abs(V(jobs) / typical - 1) <= 0.05) return "at typical";
            var side = Math.Sign(V(jobs) - typical);
            var left = jobs.OrderByDescending(j => side * (j.Ix - typical) * j.Hrs).ToList();
            for (var n = 1; n <= 2 && left.Count > n; n++)
                if (Math.Abs(V(left.Skip(n)) / typical - 1) <= 0.05 || Math.Sign(V(left.Skip(n)) - typical) != side) return $"rests on {n} job{(n > 1 ? "s" : "")}";
            return "broad";
        }
        List<(double Hrs, double Ix)> Jobs(EmployeeSummaryRow p, Func<string, bool> keep) =>
            hours.Where(h => (p.DeltekIds.Count > 0 ? p.DeltekIds : new[] { p.EmployeeId }).Contains(h.SourceEmployeeId ?? h.EmployeeId, StringComparer.OrdinalIgnoreCase)
                             || h.EmployeeId.Equals(p.EmployeeId, StringComparison.OrdinalIgnoreCase))
                .Where(h => keep(h.Wbs1) && proj.ContainsKey(h.Wbs1) && h.RecentEngHrs + h.RecentDraftHrs > 0)
                .GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Hrs: g.Sum(h => h.RecentEngHrs + h.RecentDraftHrs), Ix: EmployeePerformanceService.ProjectIndex(proj[g.Key], medians)))
                .Where(j => j.Ix.HasValue).Select(j => (j.Hrs, j.Ix!.Value)).ToList();
        _out.WriteLine("\nCONSISTENCY (review window; value within 5% of typical after removing the most influential jobs):");
        int agree = 0, both = 0;
        foreach (var p in graded.OrderBy(p => p.GradeRole).ThenByDescending(p => p.ProductivityScore))
        {
            var t = typValue[p.GradeRole];
            var all = Jobs(p, _ => true);
            var top2 = all.Count > 0 ? all.OrderByDescending(j => j.Hrs).Take(2).Sum(j => j.Hrs) / all.Sum(j => j.Hrs) : 0;
            var c = Consistency(all, t); var a = Consistency(Jobs(p, w => Half(w) == 0), t); var b = Consistency(Jobs(p, w => Half(w) == 1), t);
            static string Kind(string s) => s.StartsWith("rests") ? "rests" : s;
            if (a != "n/a" && b != "n/a") { both++; if (Kind(a) == Kind(b)) agree++; }
            _out.WriteLine($"  {p.EmployeeName,-24} {p.GradeRole,-11} raw value {p.RawValueIndex / t * 100,4:0} of typical, {all.Count,3} jobs, top-2 hours {top2,4:P0} -> {c,-14} halves: {a} / {b}");
        }
        _out.WriteLine($"  label kind agrees on two disjoint halves of the jobs: {agree} of {both}");
    }

    /// <summary>
    /// Ian 20 Dec (#157092): one person's review sheet from live data, the screen's own path (grade, then the trend from the
    /// quarterly hours, then GradeReviewSheet.WritePdf). KOR_GRADE_PERSON = part of the name; KOR_SHEET_DIR = where to
    /// write (default the temp folder). Read-only on Deltek; asserts the PDF was written and is not empty.
    /// </summary>
    [LiveFinancialsFact(AlsoNeeds = "KOR_GRADE_PERSON")]
    public async System.Threading.Tasks.Task LiveReviewSheet()
    {
        var who = Environment.GetEnvironmentVariable("KOR_GRADE_PERSON") ?? "";   // set: the attribute skips otherwise

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);
        EmployeeTrend.Apply(summary, svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None));
        var person = summary.Single(r => r.EmployeeName.Contains(who, StringComparison.OrdinalIgnoreCase));

        var dir = Environment.GetEnvironmentVariable("KOR_SHEET_DIR") is { Length: > 0 } d ? d : System.IO.Path.GetTempPath();
        var path = GradeReviewSheet.WritePdf(person, dir, out var error);
        _out.WriteLine($"{person.EmployeeName}: {(path ?? "NOT WRITTEN: " + error)}");
        Assert.NotNull(path);
        Assert.True(new System.IO.FileInfo(path!).Length > 1000);
    }

    /// <summary>Weighted ridge regression: y = ln(project index) for each project; x = each person's share of the
    /// project's hours; weight = min(team hours, 1000) / 1000; penalty lambda on every coefficient (shrinks to typical).
    /// Exposure = sum of a person's shares (how many whole projects' worth of evidence they have).</summary>
    private static (Dictionary<string, double> Beta, Dictionary<string, double> Exposure) Fit(
        List<(string Wbs1, HistoricalProjectRow P, Dictionary<string, double> Team)> teams, List<string> people,
        IReadOnlyDictionary<string, double> medians, double lambda)
    {
        var idx = people.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i, StringComparer.OrdinalIgnoreCase);
        var n = people.Count;
        var m = new double[n, n + 1];
        var exposure = people.ToDictionary(p => p, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        foreach (var t in teams)
        {
            var total = t.Team.Values.Sum();
            var w = Math.Min(total, 1000) / 1000.0;
            var y = Math.Log(Math.Clamp(EmployeePerformanceService.ProjectIndex(t.P, medians)!.Value, 1.0 / 3, 3));
            var x = t.Team.Select(kv => (I: idx[kv.Key], S: kv.Value / total)).ToList();
            foreach (var (i, si) in x)
            {
                exposure[people[i]] += si;
                m[i, n] += w * si * y;
                foreach (var (j, sj) in x) m[i, j] += w * si * sj;
            }
        }
        for (var i = 0; i < n; i++) m[i, i] += lambda;
        // Gaussian elimination (the matrix is symmetric positive definite after the ridge term).
        for (var c = 0; c < n; c++)
        {
            var piv = m[c, c];
            for (var k = c; k <= n; k++) m[c, k] /= piv;
            for (var r = 0; r < n; r++)
            {
                if (r == c || m[r, c] == 0) continue;
                var f = m[r, c];
                for (var k = c; k <= n; k++) m[r, k] -= f * m[c, k];
            }
        }
        var beta = people.Select((p, i) => (p, b: m[i, n])).ToDictionary(x => x.p, x => x.b, StringComparer.OrdinalIgnoreCase);
        return (beta, exposure);
    }

    private static double Spearman(IEnumerable<double> a, IEnumerable<double> b)
    {
        static double[] Ranks(double[] v)
        {
            var order = v.Select((x, i) => (x, i)).OrderBy(t => t.x).ToArray();
            var r = new double[v.Length];
            for (var k = 0; k < order.Length;)
            {
                var j = k;
                while (j + 1 < order.Length && order[j + 1].x == order[k].x) j++;
                for (var m = k; m <= j; m++) r[order[m].i] = (k + j) / 2.0 + 1;
                k = j + 1;
            }
            return r;
        }
        var ra = Ranks(a.ToArray()); var rb = Ranks(b.ToArray());
        var n = ra.Length; if (n < 3) return 0;
        double ma = ra.Average(), mb = rb.Average();
        var cov = ra.Zip(rb, (x, y) => (x - ma) * (y - mb)).Sum();
        var den = Math.Sqrt(ra.Sum(x => (x - ma) * (x - ma)) * rb.Sum(y => (y - mb) * (y - mb)));
        return den > 0 ? cov / den : 0;
    }
}

/// <summary>
/// D97 (Codex 20 Dec): the live readouts (Kind=Report) printed tables and asserted nothing, so an empty grouping passed
/// an empty loop. Each now asserts its cohort has a minimum sample before it prints. COVERS: an empty or too-small
/// cohort fails, naming it. DOES NOT COVER: whether the printed figures are right (a readout is read by a person), or the
/// runs without KOR_FINANCIALS_RENDER_LIVE, which are reported SKIPPED (LiveFinancialsFactAttribute, round 2; xunit 2.9.2 has no runtime
/// skip, so the attribute sets Skip at discovery). A same-class fault it would NOT catch: a
/// cohort of the right size built from the wrong rows.
/// </summary>
internal static class LiveReport
{
    public static void RequireSample(string what, int count, int minimum)
        => Assert.True(count >= minimum, $"{what}: {count} in the sample, at least {minimum} needed for this readout to mean anything");

    /// <summary>D97 (third review, 23 Dec): the pairs a rank agreement is taken over: 3 or more, and each side holds more than one value.</summary>
    public static void RequireVaried(string what, IEnumerable<double> a, IEnumerable<double> b)
    {
        var (x, y) = (a.ToList(), b.ToList());
        RequireSample(what, x.Count, 3);
        Assert.True(x.Distinct().Count() > 1 && y.Distinct().Count() > 1, $"{what}: one side holds a single value on all {x.Count} pairs, so there is no order to agree on");
    }
}

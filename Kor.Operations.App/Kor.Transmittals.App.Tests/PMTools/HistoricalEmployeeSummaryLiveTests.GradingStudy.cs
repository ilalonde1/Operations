#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

public sealed partial class HistoricalEmployeeSummaryLiveTests
{
    /// <summary>One way of working out the value half. Quarters null = every quarter since 2020. HalfLife in months: a job's WEIGHT in
    /// the fit halves for every so many months of its age; hours, shares and the 50-hour minimum are not touched.</summary>
    private sealed record Way(string Key, string Label, int? Quarters, double? HalfLife, double Lambda, bool Plain);
    private readonly record struct Cell(string Person, string Job, int Q, double Hours);
    private readonly record struct Est(double Effect, double Low, double High, double Exposure);

    /// <summary>
    /// Ian 23 Dec ("yes i want better grading"): the study he chooses from. Six ways of working out the value half of the own work
    /// grade, on four cuts, against: (a) prediction of jobs nobody had worked on before the cut, by two outcomes; (b) redraws of the
    /// SAME people for every way, so differences are paired; (c) two halves of each way's own period; (d) whether the value follows
    /// office, job size or time at KOR; then what each would do to today's grades. Everything outside the value is the grade's own
    /// builder on 24 months. Changes no rule and saves nothing; no person is named in the output (KOR_GRADE_NAMES_OUT = a file for the names).
    /// COVERS: the ways listed, on current staff and, as a check, with the people who have since left.
    /// DOES NOT COVER: a job's rate as it was known at the cut (each job is at its whole-life rate, so later results are in every
    /// training period); independent cuts (their test periods overlap). A same-class fault it would NOT show: one that is in the
    /// hours or the billing of every way alike.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async System.Threading.Tasks.Task LiveGradingMethodStudy()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var linkText = Environment.GetEnvironmentVariable("KOR_GRADE_LINKS") ?? "";
        var links = linkText.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('>')).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None, links);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var who = hours.GroupBy(h => h.SourceEmployeeId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (g.First().EmployeeId, g.First().EmployeeName, Gradable: g.Any(h => h.IsGradable)), StringComparer.OrdinalIgnoreCase);
        var everyone = who.ToDictionary(kv => kv.Key, kv => (kv.Value.EmployeeId, kv.Value.EmployeeName, Gradable: true), StringComparer.OrdinalIgnoreCase);
        var proj = new Dictionary<string, HistoricalProjectRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) proj.TryAdd(r.Wbs1, r);
        var medians = EmployeePerformanceService.BandMedians(proj.Values);
        double? Index(string job) => proj.TryGetValue(job, out var p) ? EmployeePerformanceService.ProjectIndex(p, medians) : null;
        static double LnIndex(double ix) => Math.Log(Math.Clamp(ix, ContributionModel.IndexFloor, EmployeePerformanceService.ProjectIndexCap));

        static int Q(QuarterlyEmployeeHours h) => h.Year * 4 + h.Quarter;
        var cells = quarterly.Where(h => h.EngHrs + h.DraftHrs != 0 && proj.ContainsKey(h.Wbs1))
            .Select(h => new Cell((who.TryGetValue(h.EmployeeId, out var w) ? w.EmployeeId : h.EmployeeId).ToUpperInvariant(), h.Wbs1.ToUpperInvariant(), Q(h), h.EngHrs + h.DraftHrs)).ToList();
        var last = quarterly.Max(Q);
        static string QName(int q) => $"{(q - 1) / 4} Q{(q - 1) % 4 + 1}";
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}: {rows.Count} jobs, {quarterly.Count} quarterly rows, last quarter {QName(last)}; KOR_GRADE_LINKS {(linkText.Length == 0 ? "not set" : "set, " + links.Count)}");

        Dictionary<string, Est> Value(IEnumerable<Cell> src, int end, Way c, Func<string, double>? yOf = null)
            => StudyValue(src.Where(x => x.Q <= end && (c.Quarters is not int k || x.Q > end - k)), end, c, Index, job => proj[job].FeeBilledWithUnposted > 0, yOf ?? (job => LnIndex(Index(job)!.Value)), yOf is not null);

        var ways = new List<Way>
        {
            new("1", "today's rule, 24 months", 8, null, 8, false),
            new("2", "plain job average, 24 months", 8, null, 8, true),
            new("3", "all years since 2020, equal", null, null, 8, false),
            new("4", "all years, half-life 24 months", null, 24, 8, false),
            new("5", "all years, half-life 12 months", null, 12, 8, false),
            new("6", "36 months", 12, null, 8, false),
            new("2b", "reference: plain job average, all years", null, null, 8, true),
        };

        // PROOF: the copy with no decay at lambda 8 is the production fit, on the screen's hours and at every cut.
        double Gap(IReadOnlyDictionary<string, ContributionEstimate> a, Dictionary<string, Est> b)
        {
            Assert.Equal(a.Count, b.Count);
            return a.Max(kv => { var e = b[kv.Key.ToUpperInvariant()]; var p = kv.Value; return new[] { p.Effect - e.Effect, p.Low - e.Low, p.High - e.High, p.Exposure - e.Exposure }.Max(Math.Abs); });
        }
        var screenCells = hours.Where(h => h.RecentEngHrs + h.RecentDraftHrs != 0 && proj.ContainsKey(h.Wbs1)).Select(h => new Cell(h.EmployeeId.ToUpperInvariant(), h.Wbs1.ToUpperInvariant(), last, h.RecentEngHrs + h.RecentDraftHrs)).ToList();
        var gaps = new List<(string What, double Gap, int N)> { ("screen's 24 months", Gap(ContributionModel.Fit(proj, hours, medians), Value(screenCells, last, ways[0])), Value(screenCells, last, ways[0]).Count) };
        var cutEnds = new[] { 2022 * 4 + 4, 2023 * 4 + 4, 2024 * 4 + 4, 2025 * 4 + 2 };
        foreach (var end in cutEnds.Append(last))
            foreach (var c in ways.Where(w => !w.Plain && w.HalfLife is null))
            {
                var src = cells.Where(x => x.Q <= end && (c.Quarters is not int k || x.Q > end - k)).ToList();
                var prod = ContributionModel.Fit(proj, src.Select(x => new EmployeeProjectHours { EmployeeId = x.Person, Wbs1 = x.Job, RecentEngHrs = x.Hours }).ToList(), medians);
                gaps.Add(($"way {c.Key} to {QName(end)}", Gap(prod, Value(cells, end, c)), prod.Count));
            }
        _out.WriteLine($"PROOF: the copy against ContributionModel.Fit, {gaps.Count} fits, {gaps.Min(g => g.N)}-{gaps.Max(g => g.N)} people each: largest difference in effect, range or evidence {gaps.Max(g => g.Gap):E1}");
        Assert.True(gaps.Max(g => g.Gap) < 1e-9, "the study's copy of the fit is not the production fit");

        // The decay: a half-life without end is no decay; and hours all 24 months old at a 24-month half-life weigh half, which is the undecayed fit at twice the lambda.
        double Same(Dictionary<string, Est> a, Dictionary<string, Est> b) { Assert.Equal(a.Count, b.Count); return a.Max(kv => Math.Abs(kv.Value.Effect - b[kv.Key].Effect)); }
        var endless = Same(Value(cells, last, ways[3] with { HalfLife = 1e15 }), Value(cells, last, ways[2]));
        var halved = Same(Value(screenCells, last + 8, ways[3]), Value(screenCells, last + 8, ways[2] with { Lambda = 16 }));
        _out.WriteLine($"PROOF: the decay, an endless half-life against way 3: largest difference {endless:E1}; every job one half-life old against twice the lambda: {halved:E1}");
        Assert.True(endless < 1e-9 && halved < 1e-9, "the study's decay is not the weight it says");

        var screen = EmployeePerformanceService.Build(rows, hours, excluded);
        var plainScreen = Value(screenCells, last, ways[1]);
        var plainGap = screen.Where(r => r.HasGrade).Max(r => Math.Abs(r.RawValueIndex - plainScreen[r.EmployeeId.ToUpperInvariant()].Effect));
        _out.WriteLine($"PROOF: the plain average against the builder's RawValueIndex, {screen.Count(r => r.HasGrade)} people: largest difference {plainGap:E1}");
        Assert.True(plainGap < 1e-9, "the study's plain average is not the builder's");

        // ── (a) and (b) ──
        var cuts = cutEnds.Select(end =>
        {
            var before = cells.Where(x => x.Q <= end && x.Hours > 0).Select(x => x.Job).ToHashSet();
            var newJobs = cells.Where(x => x.Q > end && x.Hours > 0 && !before.Contains(x.Job)).GroupBy(x => x.Job)
                .Where(g => g.Sum(x => x.Hours) >= EmployeePerformanceService.BandMedianMinHours && proj[g.Key].FeeBilledWithUnposted > 0).Select(g => g.Key).ToHashSet();
            (List<string> Ids, Dictionary<string, double> Out, Dictionary<string, string> Role, int Graded) Cohort(Dictionary<string, (string, string, bool)> people)
            {
                var train = GradeOn(rows, people, excluded, quarterly.Where(h => Q(h) <= end && Q(h) > end - 8));
                var onNew = GradeOn(rows, people, excluded, quarterly.Where(h => Q(h) > end && newJobs.Contains(h.Wbs1.ToUpperInvariant())));
                var trained = train.Values.Where(r => r.HasGrade).Select(r => r.EmployeeId).ToList();
                var ids = trained.Where(id => onNew.TryGetValue(id, out var o) && o.TotalEngHrs + o.TotalDraftHrs >= 200).ToList();
                return (ids.Select(i => i.ToUpperInvariant()).ToList(), ids.ToDictionary(i => i.ToUpperInvariant(), i => onNew[i].RawValueIndex), ids.ToDictionary(i => i.ToUpperInvariant(), i => train[i].GradeRole), trained.Count);
            }
            var staff = Cohort(who); var all = Cohort(everyone);
            var known = Value(cells, end, ways[0]);
            var teams = cells.Where(x => x.Q > end && newJobs.Contains(x.Job) && Index(x.Job).HasValue).GroupBy(x => x.Job)
                .Select(g => (Job: g.Key, Team: g.GroupBy(x => x.Person).Select(p => (Person: p.Key, H: p.Sum(x => x.Hours))).Where(p => p.H > 0).ToList()))
                .Select(t => (t.Job, Team: t.Team.Select(p => (p.Person, S: p.H / t.Team.Sum(x => x.H))).ToList(), Y: LnIndex(Index(t.Job)!.Value))).ToList();
            var used = teams.Where(t => t.Team.Where(p => known.ContainsKey(p.Person)).Sum(p => p.S) >= 0.5).ToList();
            _out.WriteLine($"CUT to {QName(end)}: {newJobs.Count} new jobs ({teams.Count} with a rate); graded then and still here {staff.Graded}, with 200+ hours on new jobs {staff.Ids.Count}; with people who have left {all.Graded}, {all.Ids.Count}; new jobs with half or more of the hours by people measured before the cut {used.Count}");
            return (End: end, Staff: staff, All: all, Jobs: used);
        }).ToList();
        foreach (var c in cuts) LiveReport.RequireSample($"people at the cut {QName(c.End)}", c.Staff.Ids.Count, 5);

        // Per cut and way: every person's value; then the four predictions.
        Dictionary<string, Est>[] ValuesOf(Way c) => cuts.Select(k => Value(cells, k.End, c)).ToArray();
        double V(Dictionary<string, Est> t, string id) => t.TryGetValue(id, out var e) ? e.Effect : 1.0;
        double People(IReadOnlyList<string> ids, Dictionary<string, Est> t, Dictionary<string, double> y) => Spearman(ids.Select(i => V(t, i)), ids.Select(i => y[i]));
        double JobPrediction(int k, Dictionary<string, Est> t) => Spearman(cuts[k].Jobs.Select(j => j.Team.Sum(p => p.S * Math.Log(V(t, p.Person)))), cuts[k].Jobs.Select(j => j.Y));
        (double P, double J) Point(Way c)
        {
            var t = ValuesOf(c);
            return (cuts.Select((k, i) => People(k.Staff.Ids, t[i], k.Staff.Out)).Average(), cuts.Select((_, i) => JobPrediction(i, t[i])).Average());
        }
        var best = ways.Where(w => w.Key is "1" or "3" or "4" or "5" or "6").OrderByDescending(w => { var p = Point(w); return p.P + p.J; }).First();
        _out.WriteLine($"HIGHEST of the five model ways, average of both outcomes over the four cuts: way {best.Key} ({best.Label}); lambda 4 and 16 are tried on it");
        ways.Add(best with { Key = best.Key + "/L4", Label = best.Label + ", lambda 4", Lambda = 4 });
        ways.Add(best with { Key = best.Key + "/L16", Label = best.Label + ", lambda 16", Lambda = 16 });
        var W = ways.Count; var K = cuts.Count;
        var vals = ways.Select(ValuesOf).ToArray();   // [way][cut]

        const int Draws = 5000;
        static string Signed(double x) { var v = Math.Round(x, 2); return v == 0 ? "0.00" : v.ToString("+0.00;-0.00"); }
        static string Range(IEnumerable<double> xs) { var s = xs.OrderBy(x => x).ToList(); return $"{s[(int)(0.025 * s.Count)],5:N2} to {s[Math.Min(s.Count - 1, (int)(0.975 * s.Count))],5:N2}"; }
        void Table(string title, Func<int, int, double> point, double[,,] d)
        {
            _out.WriteLine("");
            _out.WriteLine(title);
            _out.WriteLine("  way   " + string.Join("  ", cuts.Select(c => $"{QName(c.End),-21}")) + "  mean of the 4 cuts     less way 1, same redraws       better than 1 in");
            for (var w = 0; w < W; w++)
            {
                double Mean(int r, int way) => Enumerable.Range(0, K).Average(k => d[r, way, k]);
                var diff = Enumerable.Range(0, Draws).Select(r => Mean(r, w) - Mean(r, 0)).ToList();
                _out.WriteLine($"  {ways[w].Key,-6}" + string.Join("  ", Enumerable.Range(0, K).Select(k => $"{point(w, k),5:N2} ({Range(Enumerable.Range(0, Draws).Select(r => d[r, w, k]))})"))
                    + $"  {Enumerable.Range(0, K).Average(k => point(w, k)),5:N2} ({Range(Enumerable.Range(0, Draws).Select(r => Mean(r, w)))})"
                    + $"  {Signed(Enumerable.Range(0, K).Average(k => point(w, k) - point(0, k)))} ({Range(diff)})  {diff.Count(x => x > 0) / (double)Draws:P0}");
            }
            _out.WriteLine("  pairs, mean of the 4 cuts, first less second: " + string.Join("; ", new[] { ("3", "2"), ("3", "6"), ("3", "4"), ("4", "2"), ("4", "5"), ("4", "6"), ("3", "2b"), ("4", "2b") }.Select(p =>
            {
                int a = ways.FindIndex(x => x.Key == p.Item1), b = ways.FindIndex(x => x.Key == p.Item2);
                var diff = Enumerable.Range(0, Draws).Select(r => Enumerable.Range(0, K).Average(k => d[r, a, k] - d[r, b, k])).ToList();
                return $"{p.Item1}-{p.Item2} {Signed(Enumerable.Range(0, K).Average(k => point(a, k) - point(b, k)))} ({Range(diff)}), {diff.Count(x => x > 0) / (double)Draws:P0}";
            })));
        }
        // One draw of people serves every way and every cut, so the differences are paired and the overlap of the cuts is carried.
        void PeopleTable(string title, Func<int, List<string>> ids, Func<int, int, string, double> x, Func<int, string, double> y)
        {
            var union = Enumerable.Range(0, K).SelectMany(ids).Distinct().OrderBy(i => i, StringComparer.Ordinal).ToList();
            var rnd = new Random(1);
            var d = new double[Draws, W, K];
            for (var r = 0; r < Draws; r++)
            {
                var drawn = union.Select(_ => union[rnd.Next(union.Count)]).ToList();
                for (var k = 0; k < K; k++)
                {
                    var inCut = ids(k).ToHashSet(); var mine = drawn.Where(inCut.Contains).ToList();
                    var ys = mine.Select(i => y(k, i)).ToList();
                    for (var w = 0; w < W; w++) d[r, w, k] = Spearman(mine.Select(i => x(w, k, i)), ys);
                }
            }
            Table($"{title}; people {string.Join(", ", Enumerable.Range(0, K).Select(k => ids(k).Count))} ({union.Count} different)", (w, k) => Spearman(ids(k).Select(i => x(w, k, i)), ids(k).Select(i => y(k, i))), d);
        }
        PeopleTable("(a1) PREDICTS A PERSON'S PLAIN AVERAGE ON NEW JOBS, current staff (today's harness)", k => cuts[k].Staff.Ids, (w, k, i) => V(vals[w][k], i), (k, i) => cuts[k].Staff.Out[i]);
        PeopleTable("(a1, check) the same with the people who have since left", k => cuts[k].All.Ids, (w, k, i) => V(vals[w][k], i), (k, i) => cuts[k].All.Out[i]);
        // The grade compares a person with the typical of their role, so an order that is only engineers against drafters is worth nothing to it.
        double TypX(int w, int k, string role) => PerformanceScoring.Median(cuts[k].All.Ids.Where(j => cuts[k].All.Role[j] == role).Select(j => V(vals[w][k], j)).ToList());
        double TypY(int k, string role) => PerformanceScoring.Median(cuts[k].All.Ids.Where(j => cuts[k].All.Role[j] == role).Select(j => cuts[k].All.Out[j]).ToList());
        var roles = cuts.SelectMany(c => c.All.Role.Values).Distinct().ToList();
        var typX = (from w in Enumerable.Range(0, W) from k in Enumerable.Range(0, K) from r in roles select (w, k, r)).ToDictionary(t => t, t => TypX(t.w, t.k, t.r));
        var typY = (from k in Enumerable.Range(0, K) from r in roles select (k, r)).ToDictionary(t => t, t => TypY(t.k, t.r));
        PeopleTable("(a1, check) with the people who have left, each side against the typical of the role, as the grade does", k => cuts[k].All.Ids,
            (w, k, i) => V(vals[w][k], i) / typX[(w, k, cuts[k].All.Role[i])], (k, i) => cuts[k].All.Out[i] / typY[(k, cuts[k].All.Role[i])]);
        {
            var union = cuts.SelectMany(c => c.Jobs.SelectMany(j => j.Team.Select(p => p.Person))).Distinct().OrderBy(i => i, StringComparer.Ordinal).ToList();
            var rx = ways.Select((_, w) => cuts.Select((c, k) => Ranks(c.Jobs.Select(j => j.Team.Sum(p => p.S * Math.Log(V(vals[w][k], p.Person)))).ToArray())).ToArray()).ToArray();
            var ry = cuts.Select(c => Ranks(c.Jobs.Select(j => j.Y).ToArray())).ToArray();
            var rnd = new Random(1);
            var d = new double[Draws, W, K];
            for (var r = 0; r < Draws; r++)
            {
                var times = new Dictionary<string, int>();
                foreach (var _ in union) { var i = union[rnd.Next(union.Count)]; times[i] = times.GetValueOrDefault(i) + 1; }
                for (var k = 0; k < K; k++)
                {
                    // A job counts as often as its team was drawn, by share.
                    var weight = cuts[k].Jobs.Select(j => j.Team.Sum(p => p.S * times.GetValueOrDefault(p.Person))).ToArray();
                    for (var w = 0; w < W; w++) d[r, w, k] = StudyWeightedCorrelation(rx[w][k], ry[k], weight);
                }
            }
            Table($"(a2) PREDICTS A NEW JOB'S RESULT FROM ITS TEAM'S SHARES AND VALUES; jobs {string.Join(", ", cuts.Select(c => c.Jobs.Count))} ({union.Count} people)", (w, k) => JobPrediction(k, vals[w][k]), d);
        }

        // ── (c) ──
        var graded = screen.Where(r => r.HasGrade).Select(r => r.EmployeeId.ToUpperInvariant()).OrderBy(i => i, StringComparer.Ordinal).ToList();
        const double half = EmployeePerformanceService.MinGradeProductionHours / 2;
        var allJobs = cells.Select(x => x.Job).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var deals = Enumerable.Range(0, 200).AsParallel().AsOrdered().Select(seed =>
        {
            var rnd = new Random(seed);
            var left = allJobs.Where(_ => rnd.Next(2) == 0).ToHashSet();
            var a = cells.Where(x => left.Contains(x.Job)).ToList(); var b = cells.Where(x => !left.Contains(x.Job)).ToList();
            Dictionary<string, double> Hrs(List<Cell> s) => s.Where(x => x.Q > last - 8).GroupBy(x => x.Person).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
            var ha = Hrs(a); var hb = Hrs(b);
            var ids = graded.Where(i => ha.GetValueOrDefault(i) >= half && hb.GetValueOrDefault(i) >= half).ToHashSet();
            return (Ids: ids, V: ways.Select(c => { var va = Value(a, last, c); var vb = Value(b, last, c); return ids.ToDictionary(i => i, i => (A: V(va, i), B: V(vb, i))); }).ToArray());
        }).ToList();
        double Halves(int w, IReadOnlyList<string> people) => PerformanceScoring.Median(deals.Select(d => { var m = people.Where(d.Ids.Contains).ToList(); return Spearman(m.Select(i => d.V[w][i].A), m.Select(i => d.V[w][i].B)); }).ToList());
        var rh = new Random(1);
        var redraws = Enumerable.Range(0, 1000).Select(_ => graded.Select(_ => graded[rh.Next(graded.Count)]).ToList()).ToList();
        var hd = redraws.AsParallel().AsOrdered().Select(p => ways.Select((_, w) => Halves(w, p)).ToArray()).ToList();
        _out.WriteLine("");
        _out.WriteLine($"(c) TWO HALVES OF THE SAME PERIOD: jobs dealt in two at random, 200 deals, the median agreement; people {deals.Min(d => d.Ids.Count)}-{deals.Max(d => d.Ids.Count)} of {graded.Count}, 250+ hours of the last 24 months in each half for every way; range from 1,000 redraws of people");
        for (var w = 0; w < W; w++)
            _out.WriteLine($"  {ways[w].Key,-6}{Halves(w, graded),5:N2} ({Range(hd.Select(h => h[w]))})   less way 1 {Signed(Halves(w, graded) - Halves(0, graded))} ({Range(hd.Select(h => h[w] - h[0]))}), higher in {hd.Count(h => h[w] > h[0]) / 1000.0:P0}");

        // ── (d) ──
        var now = ways.Select(c => Value(cells, last, c)).ToArray();
        var row = screen.ToDictionary(r => r.EmployeeId.ToUpperInvariant());
        var size = graded.ToDictionary(i => i, i => { var m = cells.Where(x => x.Person == i && x.Q > last - 8 && proj[x.Job].TotalFee > 0).ToList(); return m.Sum(x => x.Hours * Math.Log(proj[x.Job].TotalFee)) / m.Sum(x => x.Hours); });
        double Rel(int w, string i) => Math.Log(V(now[w], i) / PerformanceScoring.Median(graded.Where(j => row[j].GradeRole == row[i].GradeRole).Select(j => V(now[w], j)).ToList()));
        var rel = ways.Select((_, w) => graded.ToDictionary(i => i, i => Rel(w, i))).ToArray();
        // Deltek holds no office: EMCompany.Org is one value for all 80 people and EMMain.Location is empty (read 23 Dec). Hours on
        // jobs named for an Okanagan town stand in, as in LiveRegionEffect.
        var region = graded.ToDictionary(i => i, i => { var m = cells.Where(x => x.Person == i && x.Q > last - 8).ToList(); return m.Where(x => OkanaganNamed(proj[x.Job])).Sum(x => x.Hours) / m.Sum(x => x.Hours); });
        double Region(int w, IReadOnlyList<string> ids) => Spearman(ids.Select(i => rel[w][i]), ids.Select(i => region[i]));
        var dated = graded.Where(i => row[i].HireDate.HasValue).ToList();
        _out.WriteLine("");
        _out.WriteLine($"(d) FAIRNESS on today's {graded.Count} graded people (value against the typical of the role). People with any hours on Okanagan-named jobs {graded.Count(i => region[i] > 0)}, over a tenth of their hours {graded.Count(i => region[i] > 0.1)}; hire date known {dated.Count}; roles {string.Join(", ", graded.GroupBy(i => row[i].GradeRole).Select(g => $"{g.Key} {g.Count()}"))}");
        _out.WriteLine("  way   engineers' median value / drafters' | rank relation with job size (95%), less way 1 | with time at KOR (95%), less way 1 | with the share of hours on Okanagan-named jobs (95%), less way 1 | spread of value (middle half)");
        double Size(int w, IReadOnlyList<string> ids) => Spearman(ids.Select(i => rel[w][i]), ids.Select(i => size[i]));
        double Tenure(int w, IReadOnlyList<string> ids) { var m = ids.Where(i => row[i].HireDate.HasValue).ToList(); return Spearman(m.Select(i => rel[w][i]), m.Select(i => row[i].TenureYears)); }
        for (var w = 0; w < W; w++)
        {
            double Med(string role) => PerformanceScoring.Median(graded.Where(i => row[i].GradeRole == role).Select(i => V(now[w], i)).ToList());
            var s = rel[w].Values.OrderBy(x => x).ToList();
            _out.WriteLine($"  {ways[w].Key,-6}{Med("Engineering"):N2} / {Med("Drafting"):N2} | {Size(w, graded),5:N2} ({Range(redraws.Select(p => Size(w, p)))}), {Signed(Size(w, graded) - Size(0, graded))} ({Range(redraws.Select(p => Size(w, p) - Size(0, p)))})"
                + $" | {Tenure(w, graded),5:N2} ({Range(redraws.Select(p => Tenure(w, p)))}), {Signed(Tenure(w, graded) - Tenure(0, graded))} ({Range(redraws.Select(p => Tenure(w, p) - Tenure(0, p)))})"
                + $" | {Region(w, graded),5:N2} ({Range(redraws.Select(p => Region(w, p)))}), {Signed(Region(w, graded) - Region(0, graded))} ({Range(redraws.Select(p => Region(w, p) - Region(0, p)))}) | {Math.Exp(s[s.Count / 4]):N2} to {Math.Exp(s[s.Count * 3 / 4]):N2}");
        }

        // ── EFFECT ── the value alone is replaced; billable time, role and the 500-hour gate stay on 24 months.
        List<EmployeeSummaryRow> With(int w)
        {
            var s = EmployeePerformanceService.Build(rows, hours, excluded);
            foreach (var r in s.Where(r => r.HasGrade && now[w].ContainsKey(r.EmployeeId.ToUpperInvariant())))
            { var e = now[w][r.EmployeeId.ToUpperInvariant()]; r.ValueIndex = e.Effect; r.ValueLow = e.Low; r.ValueHigh = e.High; }
            PerformanceScoring.ScoreWithinRole(s);
            return s;
        }
        var results = ways.Select((_, w) => With(w).ToDictionary(r => r.EmployeeId.ToUpperInvariant())).ToArray();
        var yearNow = Value(cells, last, ways[1] with { Quarters = 4 });
        var yearBefore = Value(cells, last - 4, ways[1] with { Quarters = 4 });
        double YearRel(Dictionary<string, Est> t, string i) => V(t, i) / PerformanceScoring.Median(graded.Where(j => row[j].GradeRole == row[i].GradeRole).Select(j => V(t, j)).ToList());
        var both = graded.Where(i => yearNow.ContainsKey(i) && yearBefore.ContainsKey(i)).ToList();
        var improved = both.Where(i => YearRel(yearNow, i) > YearRel(yearBefore, i) * 1.10).ToList();
        var slipped = both.Where(i => YearRel(yearNow, i) < YearRel(yearBefore, i) * 0.90).ToList();
        _out.WriteLine("");
        _out.WriteLine($"EFFECT on the {graded.Count} graded today, against the grade on the screen. Way 1 here is the same rule by whole quarters: its changes are only the difference between quarters and days.");
        _out.WriteLine($"  In the last 4 quarters against the 4 before, the plain average of a person's jobs (against the typical of the role) rose by over 10% for {improved.Count} and fell by over 10% for {slipped.Count} of {both.Count}.");
        var ungraded = screen.Where(r => !r.HasGrade).Select(r => r.EmployeeId.ToUpperInvariant()).ToList();
        _out.WriteLine($"  Not graded today: {ungraded.Count}, by reason {string.Join("; ", screen.Where(r => !r.HasGrade).GroupBy(r => r.NoGradeReason).Select(g => $"{g.Key} {g.Count()}"))}; most production hours any of them has since 2020: {(ungraded.Count > 0 ? ungraded.Max(i => cells.Where(x => x.Person == i).Sum(x => x.Hours)) : 0):N0}.");
        var ln = Math.Log(1.10);
        for (var w = 0; w < W; w++)
        {
            var res = results[w];
            double Move(string i) => res[i].ProductivityScore - row[i].ProductivityScore;
            var letters = graded.Where(i => res[i].ProductivityGrade != row[i].ProductivityGrade).ToList();
            var steps = new[] { "F", "D-", "D", "D+", "C-", "C", "C+", "B-", "B", "B+", "A-", "A", "A+" };
            int Step(string i) => Array.IndexOf(steps, res[i].ProductivityGrade) - Array.IndexOf(steps, row[i].ProductivityGrade);
            double Prod(string i) => cells.Where(x => x.Person == i && (ways[w].Quarters is not int k || x.Q > last - k)).Sum(x => x.Hours);
            var gain = screen.Where(r => !r.HasGrade && !graded.Contains(r.EmployeeId.ToUpperInvariant()) && Prod(r.EmployeeId.ToUpperInvariant()) >= EmployeePerformanceService.MinGradeProductionHours && now[w].ContainsKey(r.EmployeeId.ToUpperInvariant())).ToList();
            var lose = graded.Count(i => Prod(i) < EmployeePerformanceService.MinGradeProductionHours);
            // A made-up 10% improvement of one person alone: how much of it the value shows, had it begun a year ago, and had it always been so.
            double Shows(string i, bool lastYearOnly)
            {
                var inPeriod = cells.Where(x => ways[w].Quarters is not int k || x.Q > last - k).ToList();
                var mine = inPeriod.Where(x => x.Person == i).GroupBy(x => x.Job).ToDictionary(g => g.Key, g => (All: g.Sum(x => x.Hours), Late: g.Where(x => x.Q > last - 4).Sum(x => x.Hours)));
                var team = inPeriod.Where(x => mine.ContainsKey(x.Job)).GroupBy(x => x.Job).ToDictionary(g => g.Key, g => g.GroupBy(x => x.Person).Select(p => p.Sum(x => x.Hours)).Where(h => h > 0).Sum());
                var t = Value(cells, last, ways[w], job => !mine.TryGetValue(job, out var m) || m.All <= 0 || team[job] <= 0 ? 0 : Math.Clamp((lastYearOnly ? m.Late : m.All) / team[job], 0, 1) * ln);
                return Math.Log(V(t, i)) / ln;
            }
            var late = PerformanceScoring.Median(graded.Select(i => Shows(i, true)).ToList()); var always = PerformanceScoring.Median(graded.Select(i => Shows(i, false)).ToList());
            _out.WriteLine($"  {ways[w].Key,-6}letter changes {letters.Count} (up {letters.Count(i => Step(i) > 0)}, down {letters.Count(i => Step(i) < 0)}, two or more steps {letters.Count(i => Math.Abs(Step(i)) >= 2)}); score up {graded.Count(i => Move(i) > 0)}, down {graded.Count(i => Move(i) < 0)}, largest rise {graded.Max(Move):+0;-0;0}, largest fall {graded.Min(Move):+0;-0;0}, median size {PerformanceScoring.Median(graded.Select(i => Math.Abs(Move(i))).ToList()):N1}; "
                + $"above/typical/below mark changes {graded.Count(i => res[i].Band != row[i].Band)}; typical range width {PerformanceScoring.Median(graded.Select(i => res[i].ScoreHigh - res[i].ScoreLow).ToList()):N0} points; no value by this way {graded.Count(i => !now[w].ContainsKey(i))}\n"
                + $"        if the 500 hours were ALSO counted over this way's period: {gain.Count} gain a grade, {lose} lose one\n"
                + $"        a person 10% better alone: the value shows {always:P0} of it if always so, {late:P0} if it began a year ago ({late * 6:N1} points of score); average move of those whose value rose in the last year {(improved.Count > 0 ? improved.Average(Move) : 0):+0.0;-0.0}, fell {(slipped.Count > 0 ? slipped.Average(Move) : 0):+0.0;-0.0}");
        }
        if (Environment.GetEnvironmentVariable("KOR_GRADE_NAMES_OUT") is { Length: > 0 } path)
            System.IO.File.WriteAllLines(path, new[] { $"Read from Deltek {DateTime.Now:yyyy-MM-dd HH:mm}. Score and letter today, then by each way (value changed only). NOT for git.", $"{"name",-26}{"role",-13}{"today",-9}" + string.Concat(ways.Select(c => $"{c.Key,-9}")) + "value rose in the last year" }
                .Concat(graded.OrderBy(i => row[i].GradeRole).ThenByDescending(i => row[i].ProductivityScore).Select(i => $"{row[i].EmployeeName,-26}{row[i].GradeRole,-13}{row[i].ProductivityScore + " " + row[i].ProductivityGrade,-9}"
                    + string.Concat(results.Select(r => $"{r[i].ProductivityScore + " " + r[i].ProductivityGrade,-9}")) + (improved.Contains(i) ? "rose" : slipped.Contains(i) ? "fell" : ""))));
    }

    /// <summary>The production fit (ContributionModel.Fit) with two things it does not take: lambda, and a weight per job that halves
    /// with the job's age (hours-weighted, in months before the end quarter). Plain = the hours-weighted average of the jobs' indexes.</summary>
    private static Dictionary<string, Est> StudyValue(IEnumerable<Cell> cells, int end, Way c, Func<string, double?> index, Func<string, bool> billed, Func<string, double> y, bool yIsMadeUp)
    {
        var jobs = cells.Where(x => index(x.Job).HasValue).GroupBy(x => x.Job)
            .Select(g => (Job: g.Key, Team: g.GroupBy(x => x.Person).Select(p => (Person: p.Key, H: p.Sum(x => x.Hours))).Where(p => p.H > 0).ToList(),
                Age: 3 * g.Where(x => x.Hours > 0).Sum(x => x.Hours * (end - x.Q)) / Math.Max(1e-9, g.Where(x => x.Hours > 0).Sum(x => x.Hours)))).ToList();
        if (c.Plain)
            return jobs.SelectMany(j => j.Team.Select(p => (p.Person, p.H, X: yIsMadeUp ? y(j.Job) : index(j.Job)!.Value))).GroupBy(p => p.Person)
                .ToDictionary(g => g.Key, g => { var v = g.Sum(p => p.H * p.X) / g.Sum(p => p.H); if (yIsMadeUp) v = Math.Exp(v); return new Est(v, v, v, 0); });
        jobs = jobs.Where(j => j.Team.Sum(p => p.H) >= ContributionModel.MinTeamHours && billed(j.Job)).ToList();
        var people = jobs.SelectMany(j => j.Team.Select(p => p.Person)).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var idx = people.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
        var n = people.Count;
        var m = new double[n, 2 * n + 1];
        var exposure = new double[n];
        var lines = new List<(double W, double Y, (int I, double S)[] X)>();
        foreach (var j in jobs)
        {
            var total = j.Team.Sum(p => p.H);
            var w = Math.Min(total, 1000) / 1000.0 * (c.HalfLife is double hl ? Math.Pow(0.5, j.Age / hl) : 1);
            var x = j.Team.Select(p => (I: idx[p.Person], S: p.H / total)).ToArray();
            var yj = y(j.Job);
            lines.Add((w, yj, x));
            foreach (var (i, si) in x)
            {
                exposure[i] += si;
                m[i, 2 * n] += w * si * yj;
                foreach (var (k, sk) in x) m[i, k] += w * si * sk;
            }
        }
        for (var i = 0; i < n; i++) { m[i, i] += c.Lambda; m[i, n + i] = 1; }
        for (var p = 0; p < n; p++)
        {
            var piv = m[p, p];
            for (var k = 0; k <= 2 * n; k++) m[p, k] /= piv;
            for (var r = 0; r < n; r++)
            {
                if (r == p || m[r, p] == 0) continue;
                var f = m[r, p];
                for (var k = 0; k <= 2 * n; k++) m[r, k] -= f * m[p, k];
            }
        }
        var sw = lines.Sum(l => l.W);
        var sigma2 = sw > 0 ? lines.Sum(l => { var e = l.Y - l.X.Sum(v => m[v.I, 2 * n] * v.S); return l.W * e * e; }) / sw : 0;
        return people.Select((p, i) => (p, i)).ToDictionary(t => t.p, t =>
        {
            var b = m[t.i, 2 * n]; var se = Math.Sqrt(Math.Max(0, sigma2 * m[t.i, n + t.i]));
            return new Est(Math.Exp(b), Math.Exp(b - ContributionModel.Z80 * se), Math.Exp(b + ContributionModel.Z80 * se), exposure[t.i]);
        });
    }

    /// <summary>The grade's own builder on a chosen set of quarters as its review period (shared by the trust test and the study).</summary>
    private static Dictionary<string, EmployeeSummaryRow> GradeOn(IReadOnlyList<HistoricalProjectRow> rows, Dictionary<string, (string EmployeeId, string EmployeeName, bool Gradable)> who,
        HashSet<string> excluded, IEnumerable<QuarterlyEmployeeHours> period)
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

    /// <summary>A job whose Deltek name holds an Okanagan town (LiveRegionEffect and the study).</summary>
    private static bool OkanaganNamed(HistoricalProjectRow p)
        => new[] { "Kelowna", "Vernon", "Penticton", "Okanagan", "Lake Country", "Peachland", "Summerland", "Salmon Arm", "Kamloops" }.Any(t => (p.Name ?? "").Contains(t, StringComparison.OrdinalIgnoreCase));

    private static double StudyWeightedCorrelation(double[] a, double[] b, double[] w)
    {
        var s = w.Sum(); if (s <= 0) return 0;
        double ma = 0, mb = 0, c = 0, va = 0, vb = 0;
        for (var i = 0; i < w.Length; i++) { ma += w[i] * a[i] / s; mb += w[i] * b[i] / s; }
        for (var i = 0; i < w.Length; i++) { c += w[i] * (a[i] - ma) * (b[i] - mb); va += w[i] * (a[i] - ma) * (a[i] - ma); vb += w[i] * (b[i] - mb) * (b[i] - mb); }
        return va > 0 && vb > 0 ? c / Math.Sqrt(va * vb) : 0;
    }
}

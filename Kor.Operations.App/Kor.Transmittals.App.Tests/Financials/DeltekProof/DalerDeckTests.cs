#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The one outside reference: Daler Singh's Power BI deck "May Financial Performance.pdf" (8 pages, 2026 year to date through May;
/// Desktop/Finance/BB Financials). Its figures are typed here as fixed values, page 1 (billing by partner) and page 8 (cash).
/// COVERS: Partner Financials' 2026 grids, Jan to May, CAD, USD and combined, per partner and in total; the cash month-ends.
/// DOES NOT COVER: June onward (not in the deck), and its income, expense and profit pages (3, 4, 7), which hold the accountants'
/// (DMCL) entries made outside Deltek and are known not to match. A same-class fault it would NOT catch: one the deck shares.
/// </summary>
[Trait("Speed", "Slow")]
[Collection("DeltekProof")]
public sealed class DalerDeckTests
{
    private readonly ProofRun _run;
    private readonly ITestOutputHelper _out;
    public DalerDeckTests(ProofRun run, ITestOutputHelper output) { _run = run; _out = output; }

    private static readonly Dictionary<string, double[]> Cad = new()
    {
        ["Rory Beirne"] = new[] { 54678.80, 36625.00, 23358.80, 12626.68, 21600.00 },
        ["Omar Alcazar Pastrana"] = new[] { 37325.00, 18150.00, 19910.17, 17606.17, 12350.00 },
        ["Kevin Wurmlinger"] = new[] { 13100.00, 6400.00, 23268.01, 23518.51, 43000.00 },
        ["John Markulin"] = new[] { 207457.19, 163326.89, 123513.86, 106207.17, 94512.59 },
        ["John Bryson"] = new[] { 39343.30, 31405.61, 31212.82, 38387.50, 39647.39 },
        ["Jim DesRoches"] = new[] { 13000.00, 81312.45, 76800.00, 86000.00, 45000.00 },
        ["Jason Stuart"] = new[] { 61742.50, 53017.50, 64632.50, 26225.00, 38053.27 },
        ["Daler Singh"] = new[] { -16.58, 0.00, -2500.00, 0.00, 0.00 },
        ["Conor Murtagh"] = new[] { 19836.90, 38734.40, 20701.33, 14739.12, 4850.00 },
        ["Total"] = new[] { 446467.11, 428971.85, 380897.49, 325310.15, 299013.25 },
    };
    private static readonly Dictionary<string, double[]> Usd = new()
    {
        ["Jim DesRoches"] = new[] { 49655.00, 18400.00, 32690.00, 29230.00, 9500.00 },
        ["John Bryson"] = new[] { 3862.50, 7550.00, 21383.20, 678.32, 500.00 },
        ["Conor Murtagh"] = new[] { 0.00, 0.00, 3000.00, 0.00, 0.00 },
        ["Total"] = new[] { 53517.50, 25950.00, 57073.20, 29908.32, 10000.00 },
    };
    private static readonly double[] BothTotal = { 520238.67, 464742.81, 459570.43, 366537.48, 312797.82 };
    private static readonly double[] CashClosing = { 101120.61, 263681.85, 179699.19, 295319.21, 151822.46 };

    /// <summary>Moves since the deck was made, each named: job 31130-01's partner is now Omar, and the screen groups by today's partner.</summary>
    private static readonly (string From, string To, int Month, double Amount, string Why)[] Moved =
    {
        ("John Markulin", "Omar Alcazar Pastrana", 1, 6950.00, "job 31130-01, invoice of January 2026"),
        ("John Markulin", "Omar Alcazar Pastrana", 2, 6950.00, "job 31130-01, invoice of February 2026"),
    };

    /// <summary>In the deck, no longer on the screen (finding 14, 21 Dec): the invoices of staff and partner numbers, all Daler Singh's.</summary>
    private static readonly Dictionary<int, double> InternalRecharges = new() { [1] = -16.58, [3] = -2500.00 };

    [LiveFinancialsFact]
    public async Task PartnerBillingsAndCash_AgainstTheDeck()
    {
        await _run.ReadyAsync();
        foreach (var l in _run.Log.Where(l => l.StartsWith("LIVE", StringComparison.Ordinal) || l.StartsWith("REPLAY", StringComparison.Ordinal))) _out.WriteLine(l);
        var off = new List<string>();
        var checks = 0;
        void Check(string what, double app, double deck, double tolerance = 0.005)
        {
            checks++;
            if (Math.Abs(app - deck) > tolerance + 1e-9) off.Add($"{what}: app {app.ToString("N2", CultureInfo.InvariantCulture)}, deck {deck.ToString("N2", CultureInfo.InvariantCulture)}");
        }
        foreach (var (grid, deck) in new[] { ("CAD", Cad), ("USD", Usd) })
        {
            var app = _run.App.Groups[$"6 Partner / 2026 / {grid} / partner months [$]"];
            for (var m = 1; m <= 5; m++)
            {
                Check($"{grid} total month {m}", app.Where(r => r.Key.EndsWith($"/{m:00}", StringComparison.Ordinal)).Sum(r => r.Value), deck["Total"][m - 1] - (grid == "CAD" ? InternalRecharges.GetValueOrDefault(m) : 0));
                foreach (var (partner, months) in deck.Where(d => d.Key != "Total"))
                {
                    var moved = grid == "CAD" ? Moved.Where(x => x.Month == m).Sum(x => x.To == partner ? x.Amount : x.From == partner ? -x.Amount : 0) : 0;
                    Check($"{grid} {partner} month {m}", app.GetValueOrDefault($"{partner}/{m:00}"), months[m - 1] + moved - (partner == "Daler Singh" ? InternalRecharges.GetValueOrDefault(m) : 0));
                }
            }
        }
        // The deck adds partner lines it has already rounded, so its converted totals can sit a cent off.
        var both = _run.App.Groups["6 Partner / 2026 / CAD+USD / partner months [$]"];
        for (var m = 1; m <= 5; m++) Check($"CAD+USD total month {m}", both.Where(r => r.Key.EndsWith($"/{m:00}", StringComparison.Ordinal)).Sum(r => r.Value), BothTotal[m - 1] - InternalRecharges.GetValueOrDefault(m), 0.0151);
        foreach (var x in Moved) _out.WriteLine($"moved since the deck: {x.Amount:N2} from {x.From} to {x.To}, {x.Why}");
        // The deck's cash is accounts 1110 and 1170 at 1.378457; the screen's is 1110, 1120 and 1170 at 1.36 (Ian's ruling on accounts).
        for (var m = 1; m <= 5; m++)
        {
            var own = _run.CashMonthEnd(202600 + m, "1110") + _run.CashMonthEnd(202600 + m, "1170") * 1.378457m;
            // The deck carries each month's rounded flows forward, so its closing balance drifts by a few cents.
            Check($"cash 1110 + 1170 month {m} from Deltek", (double)own, CashClosing[m - 1], 0.05);
            _out.WriteLine($"cash end of 2026-{m:00}: deck {CashClosing[m - 1]:N2}; the screen {_run.App.Groups["2 Executive / firm-wide / Cash month-ends [$]"].GetValueOrDefault($"{202600 + m}"):N2}, which adds account 1120 and converts at 1.36");
        }
        _out.WriteLine($"{checks - off.Count} of {checks} deck figures match");
        Assert.True(off.Count == 0, $"{off.Count} of {checks} differ from the deck:\n  " + string.Join("\n  ", off));
    }
}

/// <summary>Offline: the comparison itself has teeth. A cent, a missing row, an extra row, a repeated row and a blank each show.</summary>
public sealed class ProofComparisonTests
{
    private static Figures.Result Compare(string unit, (string, double?)[] app, (string, double?)[] own)
    {
        var (a, o) = (new Figures(), new Figures());
        a.Declare("g " + unit);
        foreach (var (k, v) in app) a.Put("g " + unit, k, v);
        foreach (var (k, v) in own) o.Put("g " + unit, k, v);
        return Figures.Compare("g " + unit, a, o);
    }

    [Fact]
    public void ADifferenceOfOneCent_OneRow_OrOneBlank_IsNeverAMatch()
    {
        var own = new (string, double?)[] { ("a", 100), ("b", null) };
        Assert.True(Compare("[$]", own, own).Matches);
        Assert.False(Compare("[$]", new (string, double?)[] { ("a", 100.01), ("b", null) }, own).Matches);
        Assert.False(Compare("[$]", new (string, double?)[] { ("a", 100) }, own).Matches);
        Assert.False(Compare("[$]", new (string, double?)[] { ("a", 100), ("b", null), ("c", 0) }, own).Matches);
        Assert.False(Compare("[$]", new (string, double?)[] { ("a", 100), ("a", 100), ("b", null) }, own).Matches);
        Assert.False(Compare("[$]", new (string, double?)[] { ("a", 100), ("b", 0) }, own).Matches);
        Assert.False(Compare("[n]", new (string, double?)[] { ("a", 101) }, new (string, double?)[] { ("a", 100) }).Matches);
        Assert.False(Compare("[r]", new (string, double?)[] { ("a", 0.123457) }, new (string, double?)[] { ("a", 0.123456) }).Matches);
    }
}

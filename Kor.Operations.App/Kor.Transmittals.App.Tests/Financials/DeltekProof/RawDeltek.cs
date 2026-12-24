#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The independent side's only source (row 10464): plain SELECTs of single Deltek tables, no join, no filter that decides a
/// figure, no app SQL. Every rule is applied afterwards, in memory, in <see cref="Independent"/>. Read-only.
/// COVERS: the tables listed in <see cref="Sql"/>. DOES NOT COVER: whether Deltek itself is right (see the data-quality list).
/// </summary>
internal sealed class RawDeltek
{
    internal const char Tab = '\t';

    internal static IReadOnlyList<(string Name, string Sql)> Sql(string db, string skip) => new (string, string)[]
    {
        ("PR", $"SELECT WBS1, WBS2, WBS3, Name, Status, ProjMgr, Principal, Org, Fee, OpenDate, CloseDate, ClientID, Stage, ChargeType FROM {db}.PR"),
        ("Custom", $"SELECT WBS1, WBS2, WBS3, CustWatchlist, CustDraftingManager, CustActualGFA, CustConstructionType, CustInspectionsIncludedinFee, CustProjectPhase, CustProjectCategory, CustDraftingType FROM {db}.ProjectCustomTabFields"),
        ("EM", $"SELECT Employee, FirstName, LastName FROM {db}.EMMain"),
        ("EMCompany", $"SELECT Employee, Status, HireDate, ProvCostRate FROM {db}.EMCompany"),
        ("PRSummary", $"SELECT WBS1, WBS2, WBS3, Period, BilledFee, Revenue, Billed, AR, LaborCost, SpentCostLessOH FROM {db}.PRSummaryMain"),
        ("AR", $"SELECT WBS1, Invoice, ClientID, InvoiceDate, DueDate, InvBalanceSourceCurrency FROM {db}.AR"),
        ("Client", $"SELECT ClientID, Name, PriorWork, Recommend, GovernmentAgency, Competitor FROM {db}.Clendor"),
        ("LedgerAR", $"SELECT WBS1, Period, TransType, Account, Org, Amount, TransDate, Invoice{skip}, WBS2, WBS3 FROM {db}.LedgerAR"),
        ("LedgerAP", $"SELECT WBS1, Period, TransType, Account, Org, Amount, TransDate, Voucher{skip} FROM {db}.LedgerAP"),
        ("LedgerEX", $"SELECT WBS1, Period, TransType, Account, Org, Amount, TransDate, Voucher{skip} FROM {db}.LedgerEX"),
        ("LedgerMisc", $"SELECT WBS1, Period, TransType, Account, Org, Amount, TransDate, Voucher{skip} FROM {db}.LedgerMisc"),
        ("GLSummary", $"SELECT Period, Account, Org, Amount FROM {db}.GLSummary"),
        ("Time", $"SELECT Employee, WBS1, LaborCode, TransDate, RegHrs, OvtHrs, SpecialOvtHrs, RegAmt, OvtAmt, SpecialOvtAmt, BillExt, LineItemApprovalStatus FROM {db}.tkDetail"),
        ("GLTable", $"SELECT TableNo, TableName FROM {db}.GLTable"),
        ("GLParentHeading", $"SELECT TableNo, GLGroup, SortOrder FROM {db}.GLParentHeading"),
        ("GLParentGroup", $"SELECT Code, Description, GroupType FROM {db}.GLParentGroup"),
        ("GLParentDetail", $"SELECT TableNo, GLGroup, DetailGroupID FROM {db}.GLParentDetail"),
        ("GLGroupDetail", $"SELECT TableNo, GLGroup, StartAccount, EndAccount FROM {db}.GLGroupDetail"),
        ("GLGroup", $"SELECT Code, Description FROM {db}.GLGroup"),
        ("Account", $"SELECT Account, Name FROM {db}.CA"),
        ("Bank", $"SELECT Company, Account, Org FROM {db}.CFGBanks"),
        ("Calendar", $"SELECT Period, StartDate, EndDate FROM {db}.CFGAcctngCalendarData"),
    };

    private readonly string _dir;
    private RawDeltek(string dir) => _dir = dir;

    internal static RawDeltek FromFolder(string dir) => new(dir);

    /// <summary>Reads every table to a file in <paramref name="dir"/>. Returns the reader over them.</summary>
    internal static RawDeltek Read(OdbcConnection cn, string db, string dir, Action<string> log)
    {
        Directory.CreateDirectory(dir);
        var skip = SkipColumn(cn, db, log);
        foreach (var (name, sql) in Sql(db, skip))
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = sql;
            Write(cmd, dir, name, trim: false, log);
        }
        Prove1Raw.Read(dir, log);   // row 10574: the grades KOR saves
        return new RawDeltek(dir);
    }

    /// <summary>Deltek marks a ledger line it does not post to the general ledger in SkipGL. The column is looked up, never assumed.</summary>
    private static string SkipColumn(OdbcConnection cn, string db, Action<string> log)
    {
        var with = new List<string>();
        foreach (var t in new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = $"SELECT COLUMN_NAME FROM {db[..^4]}.INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = '{t}'";
            using var r = cmd.ExecuteReader();
            var names = new List<string>();
            while (r.Read()) names.Add(r.GetString(0).Trim());
            log($"    columns {t}: {string.Join(",", names)}");
            if (names.Contains("SkipGL", StringComparer.OrdinalIgnoreCase)) with.Add(t);
        }
        return with.Count == 4 ? ", SkipGL" : "";
    }

    /// <summary>The one writer of a raw table's file: a line per row, a tab between cells, nothing for a null. Prove2Raw's tables
    /// go through it too, with <paramref name="trim"/>: its text cells are trimmed, this file's are not, and each keeps its bytes
    /// (FourthReviewFixesTests, on a saved sample).</summary>
    internal static void Write(DbCommand cmd, string dir, string name, bool trim, Action<string> log)
    {
        var started = DateTime.Now;
        cmd.CommandTimeout = 600;
        using var r = cmd.ExecuteReader();
        using var w = new StreamWriter(Path.Combine(dir, name + ".tsv"), false, new UTF8Encoding(false));
        var n = 0;
        var line = new StringBuilder();
        while (r.Read())
        {
            line.Clear();
            for (var i = 0; i < r.FieldCount; i++)
            {
                if (i > 0) line.Append(Tab);
                if (!r.IsDBNull(i)) line.Append(Text(r.GetValue(i), trim));
            }
            w.WriteLine(line);
            n++;
        }
        log($"    raw {name}: {n:N0} rows in {(DateTime.Now - started).TotalSeconds:N0} s");
    }

    private static string Text(object v, bool trim) => v switch
    {
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => trim ? Prove2Raw.Clean(v.ToString()) : (v.ToString() ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '),
    };

    internal IEnumerable<string[]> Rows(string table) => File.ReadLines(Path.Combine(_dir, table + ".tsv")).Select(l => l.Split(Tab));

    internal static decimal Num(string s) => s.Length == 0 ? 0m : decimal.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    internal static DateTime? Date(string s) => s.Length == 0 ? null : DateTime.ParseExact(s, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    /// <summary>What a labour code that is not a whole number reads as (third review, 2-22): it is in none of the explicit sets the figures
    /// are added over, and <see cref="Independent.DataQuality"/> names it. It used to stop the whole proof.</summary>
    internal const int NotACode = -1;
    /// <summary>A labour code: its number, 0 for none, <see cref="NotACode"/> for anything else.</summary>
    internal static int Code(string s)
    {
        if (s.Trim().Length == 0) return 0;
        return decimal.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n == decimal.Truncate(n) && Math.Abs(n) < 1_000_000 ? (int)n : NotACode;
    }
    internal static int Int(string s) => s.Trim().Length == 0 ? 0 : (int)decimal.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The raw tables that differ between two reads, a line each: every file both reads wrote (Deltek's, KOR's own, the US
    /// dollar rates), row by row and in any order. DOES NOT COVER: a change put back between the two reads.</summary>
    internal static List<string> Moved(string before, string after)
    {
        static IEnumerable<string> Names(string dir) => Directory.EnumerateFiles(dir, "*.tsv").Append(Path.Combine(dir, "fxrates.txt")).Where(File.Exists).Select(p => Path.GetFileName(p));
        static IEnumerable<string> Lines(string dir, string name) => File.Exists(Path.Combine(dir, name)) ? File.ReadLines(Path.Combine(dir, name)) : Enumerable.Empty<string>();
        var moved = new List<string>();
        foreach (var name in Names(before).Union(Names(after), StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.Ordinal))
            if (Changed(Lines(before, name), Lines(after, name)) is { } how) moved.Add(Path.GetFileNameWithoutExtension(name) + (name == "KorScores.tsv" ? " (the saved grades)" : name == "fxrates.txt" ? " (the US dollar rates)" : "") + ": " + how);
        return moved;
    }

    /// <summary>Null when the second read holds the rows of the first, in any order; otherwise how many came and went (a row changed in place is one of each).</summary>
    internal static string? Changed(IEnumerable<string> first, IEnumerable<string> second)
    {
        if (first.SequenceEqual(second, StringComparer.Ordinal)) return null;
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var l in second) count[l] = count.GetValueOrDefault(l) + 1;
        foreach (var l in first) count[l] = count.GetValueOrDefault(l) - 1;
        var came = count.Values.Where(n => n > 0).Sum();
        var went = -count.Values.Where(n => n < 0).Sum();
        return came == 0 && went == 0 ? null : $"{came} rows came, {went} went";
    }
}

/// <summary>A set of shown figures: one group per figure (or grid column), one key per row. The unit at the end of a group's
/// name sets the tolerance: [$] and [h] half a cent / half a hundredth of an hour, [n] exact, [r] 0.0000005 (a ratio),
/// [$0] half a dollar (text shown rounded to the dollar), [%1] 0.0005 (text shown to a tenth of a percent), [2dp] 0.005, [1dp] 0.05.
/// Those last four are figures AS SHOWN, and are also compared as shown (third review, P4): both sides rounded as the screen rounds
/// must be the same figure, so 10.0% against 10.0501% differs, though it is inside the tolerance.</summary>
internal sealed class Figures
{
    internal readonly SortedDictionary<string, Dictionary<string, double>> Groups = new(StringComparer.Ordinal);

    /// <summary>The part of the app being read, and which parts wrote each group (AppFigures.Batches). Null and empty on the independent side.</summary>
    internal string? Part;
    /// <summary>Every part read, in order, with the seconds it took.</summary>
    internal readonly List<(string Name, double Seconds)> Parts = new();
    internal readonly Dictionary<string, HashSet<string>> WrittenBy = new(StringComparer.Ordinal);
    /// <summary>The US dollar rates behind these figures: "stored" (KOR's tables) or "configured" (the constants, after a failed read), with
    /// the days and the finals read (third review, 2-33a).</summary>
    internal readonly List<RatesRead> Rates = new();
    internal sealed record RatesRead(string Source, int Days, int Finals)
    {
        internal const string Stored = "stored", Configured = "configured", NotSaid = "not said";
        /// <summary>The one to judge a run by: any read that was not the stored rates, else the one with the fewest days.</summary>
        internal static RatesRead Worst(IEnumerable<RatesRead> reads) => reads.OrderBy(r => r.Source == Stored ? 1 : 0).ThenBy(r => r.Days).FirstOrDefault() ?? new RatesRead(NotSaid, 0, 0);
    }

    private void Note(string group)
    {
        if (Part is null) return;
        if (!WrittenBy.TryGetValue(group, out var by)) WrittenBy[group] = by = new HashSet<string>(StringComparer.Ordinal);
        by.Add(Part);
    }

    /// <summary>Adds what a later read's parts wrote, so that a part that first wrote a case then is read again with it.</summary>
    internal void AddWriters(Figures later)
    {
        foreach (var (g, by) in later.WrittenBy)
            if (WrittenBy.TryGetValue(g, out var mine)) mine.UnionWith(by); else WrittenBy[g] = new HashSet<string>(by, StringComparer.Ordinal);
    }

    internal void Put(string group, string key, double? value)
    {
        Note(group);
        if (!Groups.TryGetValue(group, out var g)) Groups[group] = g = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var k = key.Trim();
        var n = 2;
        while (g.ContainsKey(k)) k = key.Trim() + "#" + n++;   // a repeated row is kept, so it shows as a difference
        g[k] = value ?? double.NaN;
    }

    internal void Put(string group, string key, decimal? value) => Put(group, key, value is decimal d ? (double)d : null);
    internal void One(string group, double? value) => Put(group, "", value);
    internal void One(string group, decimal? value) => Put(group, "", value);
    /// <summary>A shown word (a name, a phase, a status): the row and its word are the key, so a different word is a row of its own on each side.</summary>
    internal void Text(string group, string key, string? word) => Put(group, key + " = " + (word ?? "").Trim(), 1.0);
    /// <summary>A grid column with no rows is still a figure.</summary>
    internal void Declare(string group) { Note(group); if (!Groups.ContainsKey(group)) Groups[group] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); }

    internal static double Tolerance(string group)
        => group.EndsWith("[n]", StringComparison.Ordinal) ? 0
        : group.EndsWith("[r]", StringComparison.Ordinal) ? 5e-7
        : group.EndsWith("[$0]", StringComparison.Ordinal) ? 0.500001
        : group.EndsWith("[%1]", StringComparison.Ordinal) ? 0.000501
        : group.EndsWith("[1dp]", StringComparison.Ordinal) ? 0.050001
        : group.EndsWith("[2dp]", StringComparison.Ordinal) ? 0.005001
        : 0.005;

    /// <summary>To how many decimals a group's figures are shown, for the groups that hold a figure as the screen writes it; null for the others.</summary>
    internal static int? ShownDecimals(string group)
        => group.EndsWith("[$0]", StringComparison.Ordinal) ? 0
        : group.EndsWith("[%1]", StringComparison.Ordinal) ? 3   // a tenth of a percent, as a fraction
        : group.EndsWith("[1dp]", StringComparison.Ordinal) ? 1
        : group.EndsWith("[2dp]", StringComparison.Ordinal) ? 2
        : null;

    /// <summary>The same figure once rounded as the screens round (a half away from zero). Excused is only what adding the same amounts in
    /// another order leaves in a double, at the edge between two shown figures: 10.05% against 10.0499999999%.</summary>
    internal static bool SameAsShown(double one, double other, int decimals)
    {
        static double Noise(double v) => Math.Max(1e-9, 1e-12 * Math.Abs(v));
        double R(double v) => Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        var (a, b) = (new[] { R(one - Noise(one)), R(one + Noise(one)) }, new[] { R(other - Noise(other)), R(other + Noise(other)) });
        return a.Any(x => b.Contains(x));
    }

    internal void Save(string path)
    {
        using (var w = new StreamWriter(path))
            foreach (var (g, rows) in Groups)
            {
                w.WriteLine(g + "\t\t");
                foreach (var (k, v) in rows) w.WriteLine(g + "\t" + (k.Length == 0 ? "." : k) + "\t" + v.ToString("R", CultureInfo.InvariantCulture));
            }
        // Beside it: which part wrote each group, the parts read and the rates behind them, so a replay settles by the same rule.
        File.WriteAllLines(path + ".parts", Parts.Select(p => "P\t" + p.Name + "\t" + p.Seconds.ToString("R", CultureInfo.InvariantCulture))
            .Concat(Rates.Select(r => $"R\t{r.Source}\t{r.Days}\t{r.Finals}"))
            .Concat(WrittenBy.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => "W\t" + g.Key + "\t" + string.Join("\t", g.Value.OrderBy(p => p, StringComparer.Ordinal)))));
    }

    internal static Figures Load(string path)
    {
        var f = new Figures();
        foreach (var p in File.ReadLines(path).Select(l => l.Split('\t')))
        {
            f.Declare(p[0]);
            if (p[1].Length > 0) f.Groups[p[0]][p[1] == "." ? "" : p[1]] = double.Parse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        foreach (var p in File.Exists(path + ".parts") ? File.ReadLines(path + ".parts").Select(l => l.Split('\t')) : Enumerable.Empty<string[]>())   // a read kept before 23 Dec has none
        {
            if (p[0] == "P") f.Parts.Add((p[1], double.Parse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture)));
            if (p[0] == "R") f.Rates.Add(new RatesRead(p[1], int.Parse(p[2], CultureInfo.InvariantCulture), int.Parse(p[3], CultureInfo.InvariantCulture)));
            if (p[0] == "W") f.WrittenBy[p[1]] = p.Skip(2).ToHashSet(StringComparer.Ordinal);
        }
        return f;
    }

    internal sealed record Result(string Group, int AppRows, int OwnRows, double AppSum, double OwnSum, double LargestGap, int Off, IReadOnlyList<string> Examples)
    {
        internal bool Matches => Off == 0;
    }

    internal static Result Compare(string group, Figures app, Figures own)
    {
        var empty = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var a = app.Groups.GetValueOrDefault(group) ?? empty;
        var o = own.Groups.GetValueOrDefault(group) ?? empty;
        var tol = Tolerance(group);
        var decimals = ShownDecimals(group);
        var gaps = new List<(double Gap, string Text)>();
        var largest = 0.0;
        foreach (var k in a.Keys.Union(o.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var inA = a.TryGetValue(k, out var av);
            var inO = o.TryGetValue(k, out var ov);
            if (inA && inO && double.IsNaN(av) && double.IsNaN(ov)) continue;
            var gap = inA && inO && !double.IsNaN(av) && !double.IsNaN(ov) ? Math.Abs(av - ov) : double.PositiveInfinity;
            largest = Math.Max(largest, gap);
            if (gap <= tol && (decimals is not int d || SameAsShown(av, ov, d))) continue;
            string T(bool there, double v) => !there ? "no row" : double.IsNaN(v) ? "blank" : v.ToString("#,0.######", CultureInfo.InvariantCulture);
            gaps.Add((gap, $"{(k.Length == 0 ? "value" : k)}: app {T(inA, av)}, Deltek {T(inO, ov)}"));
        }
        static double Sum(Dictionary<string, double> d) => d.Values.Where(v => !double.IsNaN(v)).Sum();
        return new Result(group, a.Count, o.Count, Sum(a), Sum(o), largest, gaps.Count,
            gaps.OrderByDescending(g => g.Gap).Take(12).Select(g => g.Text).ToList());
    }
}

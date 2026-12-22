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
    internal static int Int(string s) => s.Trim().Length == 0 ? 0 : (int)decimal.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Row count and a sum per money table, read again after the app's side, to say whether Deltek changed meanwhile.</summary>
    internal static string Fingerprint(OdbcConnection cn, string db)
    {
        var parts = new List<string>();
        foreach (var (t, c) in new[] { ("PR", "Fee"), ("PRSummaryMain", "Billed"), ("AR", "InvBalanceSourceCurrency"), ("LedgerAR", "Amount"), ("LedgerAP", "Amount"), ("LedgerEX", "Amount"), ("LedgerMisc", "Amount"), ("GLSummary", "Amount"), ("tkDetail", "RegHrs") })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 180;
            cmd.CommandText = $"SELECT COUNT(*), SUM({c}) FROM {db}.{t}";
            using var r = cmd.ExecuteReader();
            r.Read();
            parts.Add($"{t}={Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture)}/{Convert.ToString(r.GetValue(1), CultureInfo.InvariantCulture)}");
        }
        return string.Join("; ", parts);
    }
}

/// <summary>A set of shown figures: one group per figure (or grid column), one key per row. The unit at the end of a group's
/// name sets the tolerance: [$] and [h] half a cent / half a hundredth of an hour, [n] exact, [r] 0.0000005 (a ratio),
/// [$0] half a dollar (text shown rounded to the dollar), [%1] 0.0005 (text shown to a tenth of a percent), [2dp] 0.005.</summary>
internal sealed class Figures
{
    internal readonly SortedDictionary<string, Dictionary<string, double>> Groups = new(StringComparer.Ordinal);

    internal void Put(string group, string key, double? value)
    {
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
    internal void Declare(string group) { if (!Groups.ContainsKey(group)) Groups[group] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); }

    internal static double Tolerance(string group)
        => group.EndsWith("[n]", StringComparison.Ordinal) ? 0
        : group.EndsWith("[r]", StringComparison.Ordinal) ? 5e-7
        : group.EndsWith("[$0]", StringComparison.Ordinal) ? 0.500001
        : group.EndsWith("[%1]", StringComparison.Ordinal) ? 0.000501
        : 0.005;

    internal void Save(string path)
    {
        using var w = new StreamWriter(path);
        foreach (var (g, rows) in Groups)
        {
            w.WriteLine(g + "\t\t");
            foreach (var (k, v) in rows) w.WriteLine(g + "\t" + (k.Length == 0 ? "." : k) + "\t" + v.ToString("R", CultureInfo.InvariantCulture));
        }
    }

    internal static Figures Load(string path)
    {
        var f = new Figures();
        foreach (var p in File.ReadLines(path).Select(l => l.Split('\t')))
        {
            f.Declare(p[0]);
            if (p[1].Length > 0) f.Groups[p[0]][p[1] == "." ? "" : p[1]] = double.Parse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture);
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
        var gaps = new List<(double Gap, string Text)>();
        var largest = 0.0;
        foreach (var k in a.Keys.Union(o.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var inA = a.TryGetValue(k, out var av);
            var inO = o.TryGetValue(k, out var ov);
            if (inA && inO && double.IsNaN(av) && double.IsNaN(ov)) continue;
            var gap = inA && inO && !double.IsNaN(av) && !double.IsNaN(ov) ? Math.Abs(av - ov) : double.PositiveInfinity;
            largest = Math.Max(largest, gap);
            if (gap <= tol) continue;
            string T(bool there, double v) => !there ? "no row" : double.IsNaN(v) ? "blank" : v.ToString("#,0.######", CultureInfo.InvariantCulture);
            gaps.Add((gap, $"{(k.Length == 0 ? "value" : k)}: app {T(inA, av)}, Deltek {T(inO, ov)}"));
        }
        static double Sum(Dictionary<string, double> d) => d.Values.Where(v => !double.IsNaN(v)).Sum();
        return new Result(group, a.Count, o.Count, Sum(a), Sum(o), largest, gaps.Count,
            gaps.OrderByDescending(g => g.Gap).Take(12).Select(g => g.Text).ToList());
    }
}

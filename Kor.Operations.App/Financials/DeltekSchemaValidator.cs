#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Data;
using Kor.Operations.Financials.Loaders;
using Serilog;

namespace Kor.Operations.Financials;

/// <summary>Reads the schema check's messages, once for the Executive Summary banner and the Morning Brief.</summary>
public static class SchemaCheckMessages
{
    /// <summary>D91 (Codex 20 Dec): a "(schema check could not run" entry is UNKNOWN, not drift; only missing columns are drift.</summary>
    public static (IReadOnlyList<string> Missing, IReadOnlyList<string> CouldNotRun) Split(IEnumerable<string>? messages)
    {
        var byKind = (messages ?? Array.Empty<string>())
            .ToLookup(m => m.StartsWith(DeltekSchemaValidator.CheckFailedPrefix, StringComparison.Ordinal));
        return (byKind[false].ToList(), byKind[true].ToList());
    }
}

/// <summary>
/// Verifies that the columns the financial loaders depend on actually exist in
/// the live Deltek catalog. A Deltek upgrade that renames or drops a column
/// would otherwise produce silent NULLs and zero-valued tiles. This is a
/// preflight contract check, run once per process per catalog and surfaced to
/// the user as a banner if drift is detected.
/// </summary>
internal static class DeltekSchemaValidator
{
    /// <summary>Optional columns are probed separately; absence is not required-schema drift.</summary>
    internal static bool HasColumn(OdbcConnection cn, string catalog, string table, string column, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var resolved = DeltekCatalogValidator.ResolveCatalog(catalog);
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"SELECT COUNT(*) FROM [{resolved}].INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = ? AND COLUMN_NAME = ?;";
        cmd.Parameters.Add(new OdbcParameter("@table", OdbcType.NVarChar, 128) { Value = table });
        cmd.Parameters.Add(new OdbcParameter("@column", OdbcType.NVarChar, 128) { Value = column });
        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* cancellation may race disposal */ } });
        try { return Convert.ToInt32(cmd.ExecuteScalar()) > 0; }
        catch (OdbcException ex)
        {
            ct.ThrowIfCancellationRequested();
            Log.Warning(ex, "Optional Deltek column could not be checked: {Table}.{Column}.", table, column);
            return false;
        }
    }

    /// <summary>
    /// (Table, Column) pairs the financial loaders rely on. Update this list
    /// whenever a loader adds a new dependency. The cost of a false-positive
    /// (a missing column that's actually optional) is much lower than the cost
    /// of silent NULL data; err on the side of including a column here.
    /// </summary>
    internal static readonly IReadOnlyList<(string Table, string Column)> ExpectedColumns =
        new[]
        {
            ("AR", "WBS1"),
            ("AR", "InvBalanceSourceCurrency"),
            ("AR", "InvoiceDate"),
            ("AR", "DueDate"),
            ("PR", "WBS1"),
            ("PR", "WBS2"),
            ("PR", "Org"),
            ("PR", "Name"),
            ("PR", "ProjMgr"),
            ("PRSummaryMain", "WBS1"),
            ("PRSummaryMain", "Period"),
            ("PRSummaryMain", "BilledFee"),
            ("PRSummaryMain", "Revenue"),
            ("PRSummaryMain", "Billed"),
            ("PRSummaryMain", "AR"),
            ("LedgerAR", "TransType"),
            ("LedgerAR", "Amount"),
            ("LedgerAR", "Account"),
            ("LedgerAR", "Period"),
            ("CFGBanks", "Account"),
            ("CFGBanks", "Org"),
            ("CFGBanks", "Company"),
            ("GLSummary", "Account"),
            ("GLSummary", "Period"),
            ("EMMain", "Employee"),
            ("EMMain", "FirstName"),
            ("EMMain", "LastName"),
            ("EMCompany", "Employee"),
            ("EMCompany", "Status"),
            ("tkDetail", "WBS1"),
            ("tkDetail", "RegHrs"),
            ("tkDetail", "LaborCode"),
            ("tkDetail", "Employee"),
        };

    // D91 (Codex 20 Dec): only a check that RAN is kept, keyed by source (server, database) and catalog, for
    // CacheLifetime. A failed check used to be cached as "clean" for the life of the process, across connections.
    private static readonly ConcurrentDictionary<string, (IReadOnlyList<string> Missing, DateTime CheckedUtc)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    internal static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(1);

    /// <summary>D91: the first entry of the result when the check could not run (validation status unknown).</summary>
    internal const string CheckFailedPrefix = "(schema check could not run";

    /// <summary>
    /// Returns the qualified names (e.g., "AR.InvBalanceSourceCurrency") of
    /// columns the financial loaders expect but the live catalog does not
    /// have. Empty list = clean. A check that could not run returns one entry
    /// starting with <see cref="CheckFailedPrefix"/> (unknown, not clean) and is
    /// tried again on the next call.
    /// </summary>
    public static Task<IReadOnlyList<string>> ValidateAsync(
        OdbcConnection cn,
        string catalog,
        CancellationToken ct)
    {
        var trimmed = (catalog ?? string.Empty).Trim();
        var key = $"{SafeSource(cn)}|{trimmed}";
        return ValidateAsync(key, () => RunValidationAsync(cn, trimmed, ct), DateTime.UtcNow);
    }

    internal static async Task<IReadOnlyList<string>> ValidateAsync(
        string key, Func<Task<(IReadOnlyList<string> Missing, bool Ran)>> probe, DateTime nowUtc)
    {
        // D91 (third review, 23 Dec): a source whose name could not be read is checked each time and never kept. Two such
        // sources used to share one key, so one's check answered for the other for an hour.
        var known = !key.StartsWith(UnknownSource + "|", StringComparison.Ordinal);
        if (known && _cache.TryGetValue(key, out var hit) && nowUtc - hit.CheckedUtc < CacheLifetime)
            return hit.Missing;

        var (missing, ran) = await probe().ConfigureAwait(false);
        if (ran && known) _cache[key] = (missing, nowUtc);
        else _cache.TryRemove(key, out _);
        return missing;
    }

    /// <summary>The label of a connection whose server and database could not be read.</summary>
    internal const string UnknownSource = "(unknown source)";

    private static string SafeSource(OdbcConnection cn)
    {
        try { return $"{cn.DataSource}|{cn.Database}"; }
        // silent-catch OK: only the cache KEY's label; an unreadable source is checked every time (never cached), the check still runs.
        catch (Exception ex) when (ex is InvalidOperationException or OdbcException) { return UnknownSource; }
    }

    private static async Task<(IReadOnlyList<string> Missing, bool Ran)> RunValidationAsync(
        OdbcConnection cn,
        string catalog,
        CancellationToken ct)
    {
        try
        {
            var resolved = DeltekCatalogValidator.ResolveCatalog(catalog);
            var expectedTables = ExpectedColumns
                .Select(c => c.Table)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // Pull every column on every expected table once, then bucket in memory.
            // Cheaper than N round-trips and keeps the SQL trivial / injection-safe
            // (table names come from a hard-coded constant set, not user input).
            var inList = string.Join(",", expectedTables.Select(t => $"'{t.Replace("'", "''")}'"));
            cmd.CommandText = $@"
SELECT TABLE_NAME, COLUMN_NAME
FROM [{resolved}].INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME IN ({inList});";

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = await Task.Run(() => cmd.ExecuteReader(), ct).ConfigureAwait(false);
            while (await Task.Run(() => r.Read(), ct).ConfigureAwait(false))
            {
                var t = (r.GetValue(0)?.ToString() ?? string.Empty).Trim();
                var col = (r.GetValue(1)?.ToString() ?? string.Empty).Trim();
                if (t.Length > 0 && col.Length > 0) found.Add($"{t}.{col}");
            }

            var missing = ExpectedColumns
                .Select(c => $"{c.Table}.{c.Column}")
                .Where(qn => !found.Contains(qn))
                .ToList();

            if (missing.Count > 0)
            {
                Log.ForContext(typeof(DeltekSchemaValidator)).Warning(
                    "Deltek schema drift detected on catalog {Catalog}: missing {MissingCount} columns: {Missing}",
                    catalog, missing.Count, string.Join(", ", missing));
            }

            return (missing, true);
        }
        catch (Exception ex)
        {
            Log.ForContext(typeof(DeltekSchemaValidator)).Warning(ex,
                "Schema validation could not run on catalog {Catalog}; status unknown, tried again next time. {ErrorType}: {ErrorMessage}",
                catalog, ex.GetType().Name, ex.Message);
            return (new[] { $"{CheckFailedPrefix}: {ex.GetType().Name}: {ex.Message})" }, false);
        }
    }
}

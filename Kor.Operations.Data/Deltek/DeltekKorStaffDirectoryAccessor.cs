#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Odbc;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kor.Opportunities.Core.Deltek;

namespace Kor.Operations.Data.Deltek;

/// <summary>
/// Reads ACTIVE KOR employees (name + email) from Deltek over ODBC. Read-only.
/// "Active" is an EMCompany row with Status 'A' for the employee (board row 2462, 29 Nov 2026):
/// EMMain carries no usable status, and the earlier "filter on EMMain.Status if the column
/// exists, otherwise take everyone" returned the people who had left as well. The join and the
/// column are the ones WorkloadFridayReminderDeltek.EmployeesSql and CompensationService read.
/// If the active test cannot be applied (EMCompany or its Status column missing, no permission)
/// the query FAILS and the caller gets the exception: it never falls back to everyone.
/// </summary>
public sealed class DeltekKorStaffDirectoryAccessor : IKorStaffDirectoryAccessor
{
    private const string DefaultCatalog = "C0000052267P_1_KOR00000000";
    private static readonly Regex CatalogNamePattern = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly VpOdbcDsnFactory _factory;
    private readonly string _catalog;

    public DeltekKorStaffDirectoryAccessor(VpOdbcDsnFactory factory, string? catalog)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _catalog = ResolveCatalog(catalog);
    }

    public Task<IReadOnlyList<DeltekStaffRow>> GetActiveStaffAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<DeltekStaffRow>>(() =>
        {
            using var cn = _factory.Create();
            try { cn.Open(); }
            catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (staff directory sync).", ex); }

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 60;
            cmd.CommandText = ActiveStaffSql(_catalog);

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort */ } });
            using var r = cmd.ExecuteReader();
            var rows = new List<DeltekStaffRow>();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var email = GetString(r, 3);
                if (string.IsNullOrWhiteSpace(email)) continue;
                rows.Add(new DeltekStaffRow(
                    Employee: GetString(r, 0) ?? string.Empty,
                    FirstName: GetString(r, 1),
                    LastName: GetString(r, 2),
                    Email: email));
            }

            return rows;
        }, ct);
    }

    /// <summary>
    /// Employees with an email AND at least one EMCompany row with Status 'A'. EXISTS, not a join:
    /// an employee with several EMCompany rows comes back once and is active if ANY row is 'A';
    /// one with no EMCompany row is not known to be active and is left out.
    /// Public only so the test project can read the text (this assembly cannot grant it internals:
    /// the linked AppConfigKeys would then clash with the app's own copy, CS0433).
    /// </summary>
    public static string ActiveStaffSql(string catalog) => $@"
SELECT m.Employee, m.FirstName, m.LastName, m.EMail
FROM   [{catalog}].dbo.EMMain m
WHERE  m.EMail IS NOT NULL AND LTRIM(RTRIM(m.EMail)) <> ''
  AND  EXISTS (SELECT 1
               FROM   [{catalog}].dbo.EMCompany ec
               WHERE  ec.Employee = m.Employee
                 AND  UPPER(LTRIM(RTRIM(ec.Status))) = 'A')
ORDER BY m.LastName, m.FirstName;";

    private static string ResolveCatalog(string? catalog)
    {
        var value = string.IsNullOrWhiteSpace(catalog) ? DefaultCatalog : catalog.Trim();
        if (!CatalogNamePattern.IsMatch(value))
        {
            throw new InvalidOperationException("Deltek catalog name contains unsupported characters.");
        }

        return value;
    }

    private static string? GetString(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return null;
        return Convert.ToString(r.GetValue(i))?.Trim();
    }
}

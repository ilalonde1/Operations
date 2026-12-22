#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Round 2, accountant, A13: is there a leaving date in Deltek's employee tables? Read-only, LIVE only
/// (KOR_FINANCIALS_RENDER_LIVE=1). It prints the columns of EMMain and EMCompany whose names suggest one, and how many
/// rows hold a value, so that the rule "availability ends at the leaving date" is built on a column that was looked at.
/// It asserts nothing about the app: until this has been read, Staff Utilization infers no leaving date.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class R2LeavingDateProbeTests
{
    private readonly ITestOutputHelper _out;
    public R2LeavingDateProbeTests(ITestOutputHelper output) => _out = output;

    [LiveFinancialsFact]
    public void ColumnsThatCouldHoldALeavingDate()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var catalog = DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<DeltekOdbcOptions>().Catalog);
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var found = new List<(string Table, string Column, string Type)>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = $@"SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM [{catalog}].INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_NAME IN ('EMMain', 'EMCompany')
  AND (COLUMN_NAME LIKE '%Term%' OR COLUMN_NAME LIKE '%Leav%' OR COLUMN_NAME LIKE '%Separat%' OR COLUMN_NAME LIKE '%EndDate%' OR COLUMN_NAME LIKE '%Rehire%' OR COLUMN_NAME LIKE '%HireDate%')
ORDER BY TABLE_NAME, COLUMN_NAME";
            using var r = cmd.ExecuteReader();
            while (r.Read()) found.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
        }
        _out.WriteLine($"LEAVING-DATE PROBE|columns found|{found.Count}");
        foreach (var (table, column, type) in found)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*), COUNT([{column}]) FROM [{catalog}].dbo.[{table}]";
            using var r = cmd.ExecuteReader();
            r.Read();
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "LEAVING-DATE PROBE|{0}.{1}|{2}|rows {3}|with a value {4}", table, column, type, r.GetValue(0), r.GetValue(1)));
        }
    }

    /// <summary>
    /// Item 7 of the leftovers (row 10464, 21 Dec): does anyone ON the Staff Utilization list have a leaving date inside a
    /// period the screen offers? The list is the people with an EMCompany row of status A (or none). For each, the
    /// EMCompany.TerminationDate values are compared with the longest periods (52 weeks and the year to date, to today).
    /// Read-only, LIVE only. It prints the counts and each person found (ID, date); it asserts nothing about the app.
    /// </summary>
    [LiveFinancialsFact]
    public void LeavingDatesOfThePeopleOnTheList_ComparedWithThePeriods()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var catalog = DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<DeltekOdbcOptions>().Catalog);
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var today = DateTime.Today;
        var from52 = today.AddDays(1 - 364);
        var fromYear = new DateTime(today.Year, 1, 1);
        var rows = new List<(string Id, string Status, DateTime? Hire, DateTime? Left)>();
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = $"SELECT Employee, Status, HireDate, TerminationDate FROM [{catalog}].dbo.EMCompany";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                rows.Add((Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture)!.Trim(), r.IsDBNull(1) ? "" : Convert.ToString(r.GetValue(1), CultureInfo.InvariantCulture)!.Trim().ToUpperInvariant(),
                    r.IsDBNull(2) ? null : Convert.ToDateTime(r.GetValue(2), CultureInfo.InvariantCulture), r.IsDBNull(3) ? null : Convert.ToDateTime(r.GetValue(3), CultureInfo.InvariantCulture)));
        }
        var onList = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) if (r.Status is "" or "A") onList.Add(r.Id);
        var listRows = rows.FindAll(r => onList.Contains(r.Id));
        var withDate = listRows.FindAll(r => r.Left.HasValue);
        var in52 = withDate.FindAll(r => r.Left >= from52 && r.Left <= today);
        var inYear = withDate.FindAll(r => r.Left >= fromYear && r.Left <= today);
        var later = withDate.FindAll(r => r.Left > today);
        _out.WriteLine($"LEAVING-DATE PERIODS|EMCompany rows {rows.Count}|with a TerminationDate {rows.FindAll(r => r.Left.HasValue).Count}|people on the list {onList.Count}|their rows with a TerminationDate {withDate.Count}");
        _out.WriteLine($"LEAVING-DATE PERIODS|on the list, left inside the last 52 weeks ({from52:yyyy-MM-dd} to {today:yyyy-MM-dd})|{in52.Count}");
        _out.WriteLine($"LEAVING-DATE PERIODS|on the list, left inside the year to date|{inYear.Count}");
        _out.WriteLine($"LEAVING-DATE PERIODS|on the list, leaving date after today|{later.Count}");
        foreach (var r in withDate)
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "LEAVING-DATE PERIODS|person|{0}|status {1}|hired {2:yyyy-MM-dd}|left {3:yyyy-MM-dd}|after the hire date {4}", r.Id, r.Status.Length == 0 ? "(none)" : r.Status, r.Hire, r.Left, r.Hire.HasValue && r.Left > r.Hire));
    }
}

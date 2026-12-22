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
}

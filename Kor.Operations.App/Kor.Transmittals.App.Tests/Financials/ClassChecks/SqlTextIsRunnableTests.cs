#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Codex second review 21 Dec, E3: the D57 fix removed a join and left a WHERE line on its alias, and added a date marker
/// without its value, so the direct-labor query could never run and Net Multiplier, Labor Margin and DSO had no value.
/// No test saw it: the offline tests never send SQL.
/// COMPARES, for every verbatim SQL text assigned to CommandText in Kor.Operations.Business and the app's Financials and
/// PMTools folders: each alias used as "alias.Column" is declared in that text; and, where the text and its parameters
/// are both fixed (no interpolated text that itself carries markers, no loop adding values), the number of "?" markers
/// equals the number of values added before the command runs.
/// DOES NOT COMPARE: column names, table names, types, parameter order or values, SQL held in a helper or a constant, or
/// texts whose markers are built at run time (their count is printed as skipped).
/// A same-class fault it would NOT catch: two date values added in the wrong order, or a misspelt column.
/// </summary>
public sealed class SqlTextIsRunnableTests(ITestOutputHelper output)
{
    private static readonly string[] Roots =
        { "Kor.Operations.Business", Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools") };

    private sealed record SqlText(string Where, string Sql, string After);

    private static IEnumerable<SqlText> Texts()
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        foreach (var file in Roots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.cs", SearchOption.AllDirectories))
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var code = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(code, @"CommandText\s*=\s*(?:\$@|@\$|@)""(?<sql>(?:\{[^{}]*\}|[^""{]|"""")*)"""))
            {
                var line = code.Take(m.Index).Count(c => c == '\n') + 1;
                var rest = code[(m.Index + m.Length)..];
                var end = Regex.Match(rest, @"\.Execute\w*\(");
                yield return new SqlText($"{Path.GetFileName(file)}:{line}", m.Groups["sql"].Value, end.Success ? rest[..end.Index] : "");
            }
        }
    }

    private static string Bare(string sql)
    {
        sql = Regex.Replace(sql, @"--[^\r\n]*", " ");
        sql = Regex.Replace(sql, @"'(?:[^']|'')*'", "''");
        return Regex.Replace(sql, @"\{[^{}]*\}", " X ");
    }

    [Fact]
    public void EveryAliasUsed_IsDeclaredInTheSameText()
    {
        var texts = Texts().ToList();
        Assert.True(texts.Count >= 40, $"only {texts.Count} SQL texts found; the scan has lost its files");
        var bad = new List<string>();
        foreach (var t in texts)
        {
            if (Regex.IsMatch(t.Sql, @"\{\w*(From|Join|Cte|Sql|Source)\w*[({}]", RegexOptions.IgnoreCase)) continue; // aliases come from a shared fragment
            var sql = Bare(t.Sql);
            var declared = Regex.Matches(sql, @"(?:\bdbo\.\[?\w+\]?|\)|\b(?:FROM|JOIN|APPLY)\s+\[?\w+\]?)\s+(?:AS\s+)?\[?(\w+)\]?", RegexOptions.IgnoreCase)
                .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var a in Regex.Matches(sql, @"(?<![\w.\]])([A-Za-z_]\w*)\.(?!\w+\.)\[?\w+").Select(m => m.Groups[1].Value)
                         .Where(a => !a.Equals("dbo", StringComparison.OrdinalIgnoreCase) && !a.Equals("X", StringComparison.Ordinal))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
                if (!declared.Contains(a)) bad.Add($"{t.Where}: alias '{a}' is used but never declared");
        }
        output.WriteLine($"{texts.Count} SQL texts read");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void EveryMarker_HasItsValue()
    {
        var bad = new List<string>();
        int read = 0, skipped = 0;
        foreach (var t in Texts())
        {
            var markers = Bare(t.Sql).Count(c => c == '?');
            var holes = Regex.Matches(t.Sql, @"\{([^{}]*)\}").Select(m => m.Groups[1].Value)
                .Where(h => !Regex.IsMatch(h, @"^(_?catalog|\w*\.?LaborCodes\.\w+|Kor\.Operations\.Financials\.LaborCodes\.\w+|[A-Z]\w+)$")).ToList();
            var values = Regex.Matches(t.After, @"\.Parameters\.Add\w*\(").Count;
            if (holes.Count > 0 || t.After.Length == 0 || Regex.IsMatch(t.After, @"\b(foreach|for|if|CommandText)\b"))
            {
                skipped++;
                continue;
            }
            read++;
            if (markers != values && !(markers == 0 && t.Sql.Contains('@', StringComparison.Ordinal)))
                bad.Add($"{t.Where}: {markers} marker(s), {values} value(s)");
        }
        output.WriteLine($"{read} texts compared, {skipped} skipped (markers or values built at run time)");
        Assert.True(read >= 10, $"only {read} texts compared, {skipped} skipped");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }
}

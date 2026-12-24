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
/// Round 3, accountant C2 (21 Dec 2026): SQL that asked the Deltek server for "today" ran a day ahead of the PC late in the
/// evening, so Analytics, the weekly trend, the job's last time and the labour of a job's profit covered one more day than
/// the screens and the proof beside them. Today is the PC's local date (DateTime.Today), written into the SQL by
/// JobCostSql.Today; no SQL asks its server for the date.
/// COMPARES: every .cs file under Kor.Operations.App/Financials, Kor.Operations.App/PMTools, Kor.Operations.Business and
/// Kor.Operations.Mcp/Tools, and the two files Kor.Operations.Mcp/Ai/AskService.cs and
/// Kor.Operations.Mcp/Alerts/Rules/Cash/ArAgingRule.cs: none holds a server-date word (GETDATE(), GETUTCDATE(),
/// SYSDATETIME(), SYSUTCDATETIME(), SYSDATETIMEOFFSET(), CURRENT_TIMESTAMP, CURRENT_DATE), in SQL, a prompt or a comment,
/// in any letter case, except the lines named in <see cref="Allowed"/>.
/// DOES NOT COMPARE: the rest of Kor.Operations.Mcp (the paused Collections\CollectionsRepository.cs:168, the four
/// Alerts\Rules\Legal rules, and the stamps the server writes to its own tables in AlertRepository, AuditLogger,
/// CooBriefRepository and CooCardRepository); SQL in .sql files, views or stored procedures; SQL the /ask model writes at
/// run time; whether the C# date handed in is the PC's; a date taken on one side of midnight and used on the other.
/// A same-class fault it would NOT catch: a view in Deltek that uses GETDATE() itself, or a C# caller that passes
/// DateTime.UtcNow to the builder.
///
/// CLASS K5 (third review, 23 Dec 2026; rows 2-5b, D18, 3-10c): one read of the timesheets stopped at today and its twin did not, so
/// a line dated ahead counted in the hours and not in the cost beside them. <see cref="EveryReadOfTheTimesheets_HasAnUpperDate"/>
/// COMPARES: every "FROM ... tkDetail" in the same folders and in Kor.Operations.App/Compensation is followed, before its GROUP BY, ORDER BY or the end of its text, by an upper
/// bound on TransDate: JobCostSql.NotAfterToday, or "TransDate &lt;" with a date or a parameter.
/// DOES NOT COMPARE: that the bound is the right day; reads of the ledgers and of PRSummaryMain (rows 1-8c and 1-13c, package 1);
/// SQL built outside the scanned folders. A same-class fault it would NOT catch: a read bound at the end of the week
/// beside one bound at today.
/// </summary>
public sealed class OneClockInSqlTests(ITestOutputHelper output)
{
    private static readonly string[] Roots =
    {
        Path.Combine("Kor.Operations.App", "Financials"), Path.Combine("Kor.Operations.App", "PMTools"),
        "Kor.Operations.Business", Path.Combine("Kor.Operations.Mcp", "Tools"),
    };
    private static readonly string[] Files =
    {
        Path.Combine("Kor.Operations.Mcp", "Ai", "AskService.cs"),
        Path.Combine("Kor.Operations.Mcp", "Alerts", "Rules", "Cash", "ArAgingRule.cs"),
    };

    /// <summary>File name and the text a line must hold to be left alone: the app's own store on KOR-APP01, not a Deltek figure.</summary>
    private static readonly (string File, string Text)[] Allowed =
    {
        ("AskService.cs", "s.LastSeenAtUtc >= DATEADD(DAY, -120, sysdatetimeoffset())"),   // which staff the server has seen: its own table, in UTC
    };

    internal static readonly Regex ServerDate = new(
        @"\b(?:GETDATE|GETUTCDATE|SYSDATETIME|SYSUTCDATETIME|SYSDATETIMEOFFSET)\s*\(\s*\)|\bCURRENT_TIMESTAMP\b|\bCURRENT_DATE\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void NoSqlAsksItsServerForToday()
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        var files = Roots.SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Concat(Files.Select(f => Path.Combine(repo!.FullName, f))).ToList();
        var found = new List<string>();
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (ServerDate.IsMatch(lines[i]) && !Allowed.Any(a => Path.GetFileName(file) == a.File && lines[i].Contains(a.Text, StringComparison.Ordinal)))
                    found.Add($"{Path.GetRelativePath(repo!.FullName, file)}:{i + 1}: {lines[i].Trim()}");
        }
        output.WriteLine($"{files.Count} files read, {found.Count} lines ask a server for the date");
        Assert.True(files.Count > 100, $"only {files.Count} files were read: the folders have moved");
        Assert.True(found.Count == 0, $"{found.Count} lines ask a server for today's date; pass the PC's date through JobCostSql.Today:\n  " + string.Join("\n  ", found));
    }

    private static readonly Regex TimeRead = new(@"^\s*(?:FROM|JOIN)\s+\[\{_?catalog\}\]\.dbo\.tkDetail\b", RegexOptions.CultureInvariant);
    private static readonly Regex UpperBound = new(@"NotAfterToday\(|TransDate\s*<=?\s*(?:\?|DATEADD|\{)", RegexOptions.CultureInvariant);
    private static readonly Regex ReadEnds = new(@"^\s*(?:GROUP BY|ORDER BY)\b|"";\s*$", RegexOptions.CultureInvariant);

    private static readonly Regex TextEnds = new(@""";\s*$", RegexOptions.CultureInvariant);

    /// <summary>The line of each read of the timesheets that has no upper date.</summary>
    internal static (int Reads, List<int> Unbounded) TimesheetReads(IReadOnlyList<string> lines)
    {
        var (reads, open) = (0, new List<int>());
        for (var i = 0; i < lines.Count; i++)
        {
            if (!TimeRead.IsMatch(lines[i])) continue;
            reads++;
            var (bound, depth) = (false, 0);   // the brackets opened since the read began: a query inside a join has its own GROUP BY
            for (var j = i; j < lines.Count && !bound; j++)
            {
                if (depth == 0 && ReadEnds.IsMatch(lines[j])) { bound = UpperBound.IsMatch(lines[j]); break; }
                bound = UpperBound.IsMatch(lines[j]);
                depth += lines[j].Count(c => c == '(') - lines[j].Count(c => c == ')');
                if (depth < 0 || TextEnds.IsMatch(lines[j])) break;
            }
            if (!bound) open.Add(i + 1);
        }
        return (reads, open);
    }

    [Fact]
    public void EveryReadOfTheTimesheets_HasAnUpperDate()
    {
        // KOR_FX_CHECK_ROOT points the check at another checkout: how it is seen failing on a tree before the fix.
        var given = Environment.GetEnvironmentVariable("KOR_FX_CHECK_ROOT");
        var repo = new DirectoryInfo(string.IsNullOrWhiteSpace(given) ? AppContext.BaseDirectory : given);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        Assert.NotNull(repo);
        var (reads, open) = (0, new List<string>());
        foreach (var file in Roots.Append(Path.Combine("Kor.Operations.App", "Compensation")).SelectMany(r => Directory.EnumerateFiles(Path.Combine(repo!.FullName, r), "*.cs", SearchOption.AllDirectories))
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                              && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var (n, at) = TimesheetReads(File.ReadAllLines(file));
            reads += n;
            open.AddRange(at.Select(line => $"{Path.GetRelativePath(repo!.FullName, file)}:{line}"));
        }
        output.WriteLine($"{reads} reads of tkDetail, {open.Count} with no upper date");
        Assert.True(reads >= 24, $"only {reads} reads of the timesheets were found (26 on 23 Dec 2026): the pattern or the folders have moved");
        Assert.True(open.Count == 0, $"{open.Count} of {reads} reads of the timesheets count lines dated after today; add JobCostSql.NotAfterToday:\n  " + string.Join("\n  ", open));
    }

    [Fact]
    public void TheTimesheetReader_SeesAReadWithNoBound()
    {
        var bad = new[] { "FROM [{catalog}].dbo.tkDetail", "WHERE WBS1 = ?", "GROUP BY WBS1\";", "FROM [{catalog}].dbo.tkDetail t", "JOIN (SELECT E FROM X", "GROUP BY E) e ON 1 = 1", "WHERE t.TransDate < ?", "ORDER BY 1\";",
            "    FROM [{catalog}].dbo.tkDetail", "    WHERE WBS1 = ?", ") h", "WHERE TransDate < ?\";" };   // the bound is another read's
        var (reads, open) = TimesheetReads(bad);
        Assert.Equal(3, reads);
        Assert.Equal(new[] { 1, 9 }, open);
    }

    [Theory]
    [InlineData("CAST(GETDATE() AS date)", true)]
    [InlineData("getdate ( )", true)]
    [InlineData("WHERE d < CURRENT_TIMESTAMP", true)]
    [InlineData("SYSUTCDATETIME()", true)]
    [InlineData("var d = GetDate(r, 7);", false)]
    [InlineData("GetDateOrNull(r, 4)", false)]
    public void TheWordList_SeesSqlAndNotTheReaders(string line, bool expected) => Assert.Equal(expected, ServerDate.IsMatch(line));

    // The PC's date on the evening of 21 Dec 2026, when the Deltek server already read 22 Dec.
    [Fact]
    public void TheBuilders_WriteTheDateTheyAreHanded()
    {
        var pc = new DateTime(2026, 12, 21);
        Assert.Equal("CAST('20261221' AS date)", Kor.Operations.Financials.JobCostSql.Today(pc));
        Assert.Equal("TransDate < DATEADD(day, 1, CAST('20261221' AS date))", Kor.Operations.Financials.JobCostSql.NotAfterToday(pc));
        foreach (var sql in new[]
                 {
                     Kor.Operations.Financials.JobCostSql.DirectLaborPerWbs1("Cat", pc),
                     Kor.Operations.Financials.JobActivitySet.TimeDatesSql("Cat", pc),
                     Kor.Operations.Financials.JobActivitySet.ProductionHeadcountSql("Cat", pc),
                 })
        {
            Assert.Contains("CAST('20261221' AS date)", sql, StringComparison.Ordinal);
            Assert.DoesNotMatch(ServerDate, sql);
        }
    }
}

using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Start;

/// <summary>
/// Named working-tree plans: list numbered, unfinished steps without an existing Commitment Id.
/// This checks row existence only, across all owners and states; it does not judge what that row delivers.
/// The literal line grammar also treats a year at the start of a line as a step, including inside code fences.
/// </summary>
public static class PlanSteps
{
    private sealed record Step(string Number, string Title, bool Done, IReadOnlyList<int> Rows);
    private sealed record Plan(string Path, string Heading, IReadOnlyList<Step> Steps, string? Why);

    // Shared with Plan.PlanStepGate (row 9657, IAN'S PLAN item 6): one step grammar, one row grammar, one section reader.
    internal static readonly Regex Numbered = new(@"^ {0,3}([0-9]+[a-z]?)\. (.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex Bold = new(@"\*\*(.+?)\*\*", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    internal static readonly Regex Done = new(@"\bDONE\b", RegexOptions.CultureInvariant);
    internal static readonly Regex RowNames = new(@"\brows?\b\s+(?<id>[0-9]+)\b(?:(?:, | and )(?<id>[0-9]+)\b)*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Every row number <see cref="RowNames"/> reads in <paramref name="text"/> ("row 9657", "Rows 2240, 1933").</summary>
    internal static IEnumerable<int> RowsIn(string text) =>
        RowNames.Matches(text).SelectMany(m => m.Groups["id"].Captures.Cast<System.Text.RegularExpressions.Capture>())
            .Select(c => int.TryParse(c.Value, out var id) ? (int?)id : null).Where(n => n.HasValue).Select(n => n!.Value);

    /// <summary>The lines of the first "## " heading that starts with <paramref name="heading"/>: the heading line itself first,
    /// then every line up to the next "## " heading. Null when no such heading.</summary>
    internal static string[]? Section(string text, string heading)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var at = Array.FindIndex(lines, l => l.StartsWith("## ", StringComparison.Ordinal) && l[3..].StartsWith(heading, StringComparison.Ordinal));
        if (at < 0) return null;
        var end = at + 1;
        while (end < lines.Length && !lines[end].StartsWith("## ", StringComparison.Ordinal)) end++;
        return lines[at..end];
    }
    private const string Advice = "A step with no row is worked by nobody: add its row to the board, or name the row in the step.";

    /// <summary>Read every plan, then resolve all named row numbers in one query. Failed reads stay visible individually.</summary>
    public static IReadOnlyList<string> Load(IReadOnlyList<string> specs, string? fromDir,
        Func<IReadOnlyList<int>, IReadOnlySet<int>> query, Func<string, string>? readFile = null)
    {
        if (specs.Count == 0) return Array.Empty<string>();
        var plans = specs.Select(spec => Read(spec, readFile ?? (path => ReadWorkingTree(fromDir, path)))).ToList();
        var ids = plans.SelectMany(p => p.Steps).SelectMany(s => s.Rows).Distinct().ToArray();
        IReadOnlySet<int> existing = new HashSet<int>();
        string? queryWhy = null;
        if (ids.Length > 0)
        {
            try { existing = query(ids); }
            catch (Exception e) when (e is not OutOfMemoryException) { queryWhy = "row query failed: " + Short(e.Message, 90); }
        }
        var lines = new List<string>();
        foreach (var plan in plans)
        {
            if ((plan.Why ?? queryWhy) is { } why)
            {
                lines.Add($"!! PLAN NOT READ: {Short(plan.Path, 180)}#{Short(plan.Heading, 100)} ({Short(why, 120)})");
                continue;
            }
            var missing = plan.Steps.Where(s => !s.Done && !s.Rows.Any(existing.Contains)).ToList();
            if (missing.Count > 0) lines.Add(Line(plan, missing));
        }
        return lines;
    }

    /// <summary>One parameter, including when there are more than SQL Server's 2,100 parameter limit worth of Ids.</summary>
    public static IReadOnlySet<int> ExistingRows(BrainDb db, IReadOnlyList<int> ids)
    {
        using var c = db.Command("SELECT Id FROM oversight.Commitment WHERE Id IN (SELECT CAST([value] AS int) FROM OPENJSON(@ids))", 3);
        c.Parameters.Add("@ids", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(ids);
        using var r = c.ExecuteReader();
        var found = new HashSet<int>();
        while (r.Read()) found.Add(r.GetInt32(0));
        return found;
    }

    private static Plan Read(string spec, Func<string, string> read)
    {
        var split = spec.IndexOf('#');
        var path = (split < 0 ? spec : spec[..split]).Replace('\\', '/');
        var heading = split < 0 ? "" : spec[(split + 1)..];
        Plan Failed(string why) => new(path, heading, Array.Empty<Step>(), why);
        if (path.Length == 0 || heading.Length == 0 || Path.IsPathRooted(path) || path.Split('/').Contains("..") || path.Contains(':'))
            return Failed("expected a repo-relative path#heading");
        try
        {
            var lines = Section(read(path), heading);
            if (lines is null) return Failed("heading not found");
            const int at = 0;
            var end = lines.Length;
            var steps = new List<Step>();
            for (var i = at + 1; i < end; i++)
            {
                var start = Numbered.Match(lines[i]);
                if (!start.Success) continue;
                var next = i + 1;
                while (next < end && !Numbered.IsMatch(lines[next])) next++;
                var text = start.Groups[2].Value + "\n" + string.Join("\n", lines[(i + 1)..next]);
                var bold = Bold.Match(text);
                var title = bold.Success ? PyText.Squash(bold.Groups[1].Value) : PyText.Head(PyText.Squash(text), 60);
                var ids = RowsIn(text).ToArray();
                steps.Add(new(start.Groups[1].Value, title, Done.IsMatch(lines[i]), ids));
                i = next - 1;
            }
            return steps.Count == 0 ? Failed("no numbered steps") : new(path, lines[at][3..], steps, null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Failed(Short(e.Message, 120)); }
    }

    private static string ReadWorkingTree(string? fromDir, string path)
    {
        var dir = Git.RepositoryFiles(fromDir ?? Environment.CurrentDirectory)?.Top;
        if (dir is null) throw new IOException("start folder is not in a repo");
        var file = Path.Combine(dir, path);
        try
        {
            if (new FileInfo(file).Length > 1024 * 1024) throw new IOException("file too large");
            return File.ReadAllText(file, Encoding.UTF8);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IOException("file missing", e);
        }
    }

    private static string Line(Plan plan, IReadOnlyList<Step> missing)
    {
        var kept = missing.Count;
        string Render() => $"PLAN STEPS WITH NO BOARD ROW - {plan.Path} \"{plan.Heading}\": " +
            string.Join(", ", missing.Select((s, i) => i < kept ? $"{s.Number} \"{s.Title}\"" : s.Number)) +
            $" ({missing.Count} of {plan.Steps.Count} steps)." + (kept < missing.Count ? $" {missing.Count - kept} titles dropped." : "") + $" {Advice}";
        var line = Render();
        while (PyText.Len(line) > 700 && kept > 0) { kept--; line = Render(); }
        return line; // Numbers survive even when the numbers alone exceed the budget, like BoardRender.Rows.
    }

    private static string Short(string text, int cap) => PyText.Head(PyText.Squash(text), cap);
}

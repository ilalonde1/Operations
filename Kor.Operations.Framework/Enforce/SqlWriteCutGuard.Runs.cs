using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class SqlWriteCutGuard
{
    /// <summary>
    /// One SQL input a command really RUNS: a literal sqlcmd / Invoke-Sqlcmd -Q/-Query, an -i/-InputFile file, an
    /// Invoke-KorSqlScript -Path file, or an oq.py -q/-Q/-i input. <see cref="Sql"/> is its text (null = it could not be read:
    /// <see cref="Unreadable"/> says why); <see cref="File"/> is the resolved path of a file input (null for a query).
    /// </summary>
    public sealed record SqlRun(string Segment, string Input, string? Sql, string? Unreadable, string? File = null);

    /// <summary>
    /// THE extraction of the SQL a Bash / PowerShell command really runs (one method; the Budget / row-pin guard and
    /// <see cref="SqlSchemaGuard"/> both read it). Segments come from <see cref="CommandSegments.Of"/>, so a heredoc body, a
    /// commit message, an echo, a grep pattern or any other argument is never SQL that runs; cd / Set-Location / pushd move the
    /// folder a relative input is read from. Null when the command itself cannot be segmented (the caller warns).
    /// <paramref name="read"/> (replays) supplies a file's text as it was at the time; null or a null answer reads the disk.
    /// DOES NOT: read a SQL text built at run time (-Q $var, a path in a variable), a .sql the same command writes before it runs it
    /// (the disk copy is read), SQL inside a program the command runs (python x.py, a stored procedure, dynamic SQL), oqwide.py.
    /// </summary>
    public static List<SqlRun>? SqlRuns(string tool, string command, string? cwd, Func<string, string?>? read = null)
    {
        var runs = new List<SqlRun>();
        IReadOnlyList<CommandSegment> segments;
        try
        {
            segments = CommandSegments.Of(command, tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, cwd);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
        {
            return null;
        }
        var dir = cwd;
        foreach (var seg in segments)
        {
            try
            {
                var (words, _) = DrafterPythonGuard.Parse(seg.Text, seg.Shell);
                if (words.Count == 0) continue;
                if (words[0] == "&" && words.Count > 1) words.RemoveAt(0);
                var program = Path.GetFileNameWithoutExtension(words[0].Replace('\\', '/')).ToLowerInvariant();
                if (program is "cd" or "set-location" or "sl" or "pushd" && words.Count > 1)
                {
                    dir = CommandSegments.ResolvePath(words[^1], dir ?? Environment.CurrentDirectory);
                    continue;
                }
                var sqlClient = program is "sqlcmd" or "invoke-sqlcmd";
                var oqStart = program is "python" or "python3" or "py" ? OqArgumentsStart(words) : -1;
                var oq = oqStart >= 0;
                var script = program == "invoke-korsqlscript" || program is "powershell" or "pwsh" && words.Skip(1).Any(w => Path.GetFileNameWithoutExtension(w.Replace('\\', '/')).Equals("Invoke-KorSqlScript", StringComparison.OrdinalIgnoreCase));
                if (!sqlClient && !oq && !script) continue;
                for (var i = oq ? oqStart : 1; i < words.Count; i++)
                {
                    // sqlcmd (also oq.py's forwarded arguments) is case-sensitive: -I is a switch, -i is a file.
                    // PowerShell parameter names remain case-insensitive.
                    var sqlcmdFlags = program == "sqlcmd" || oq;
                    var flag = sqlcmdFlags ? words[i] : words[i].ToLowerInvariant();
                    var file = sqlcmdFlags ? flag == "-i" : flag is "-i" or "-inputfile" || script && flag == "-path";
                    var query = sqlcmdFlags ? flag is "-q" or "-Q" : flag is "-q" or "-query";
                    if (!file && !query) continue;
                    if (++i >= words.Count) { runs.Add(new(seg.Text, flag, null, "SQL input is missing")); continue; }
                    var input = $"{flag} {words[i]}";
                    string? path = null;
                    try
                    {
                        if (file)
                        {
                            path = CommandSegments.ResolvePath(words[i], dir ?? Environment.CurrentDirectory);
                            var given = path is null ? null : read?.Invoke(path);
                            if (given is not null) { runs.Add(new(seg.Text, input, given, null, path)); continue; }
                            if (path is null || !System.IO.File.Exists(path) || new FileInfo(path).Length > CommandSegments.MaxScriptBytes)
                            { runs.Add(new(seg.Text, input, null, "SQL input file cannot be inspected", path)); continue; }
                            runs.Add(new(seg.Text, input, System.IO.File.ReadAllText(path), null, path));
                        }
                        else
                        {
                            var sql = words[i];
                            if (sql.StartsWith('$') || sql.StartsWith('@'))
                            { runs.Add(new(seg.Text, input, null, "SQL input is not literal")); continue; }
                            runs.Add(new(seg.Text, input, sql, null));
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
                    {
                        runs.Add(new(seg.Text, input, null, "SQL inspection failed", path));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException or NotSupportedException)
            {
                runs.Add(new(seg.Text, "the segment's SQL inputs", null, "SQL segment inspection failed"));
            }
        }
        return runs;
    }
}

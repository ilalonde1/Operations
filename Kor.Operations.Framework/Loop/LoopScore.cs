using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Loop;

/// <summary>
/// THE SCORE IS RUN HERE, never told: the command names a file that is there (words typed into -c, -Command or an echo are no file), it
/// runs in the loop's folder, exits 0 inside <see cref="Most"/> and prints one line "SCORE X of Y". The hash kept is of the file that
/// holds the score's rules: the command's own file, or the one --score-file names; for a project, its .cs and .csproj files.
/// DOES NOT SEE: a script that prints a fixed line; the files a script calls or reads; what a built .exe or .dll was built from (name
/// its source with --score-file). A score over <see cref="Most"/> is refused, not left running: a score takes about a minute.
/// </summary>
public static class LoopScore
{
    public static readonly TimeSpan Most = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan T = TimeSpan.FromSeconds(1);
    private static readonly Regex Line = new(@"^[ \t]*SCORE[ \t]+(?<x>\d{1,9})[ \t]+of[ \t]+(?<y>\d{1,9})\b", RegexOptions.Multiline | RegexOptions.CultureInvariant, T);
    private static readonly Regex Inline = new(@"\A-{1,2}(?:c|co[a-z]*|e|ec|en[a-z]*|eval)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, T);
    private static readonly string[] Hosts = { "pwsh", "powershell", "cmd", "bash", "sh", "python", "py", "node", "dotnet" };

    public sealed record Ran(Score? Score, string? Why, string Output);

    /// <summary>The command's words: "double quotes" hold a word together, a backslash is a backslash.</summary>
    private static List<string> Words(string command) => Regex.Matches(command, @"(?:""[^""]*""|[^\s""])+", RegexOptions.None, T).Select(m => m.Value.Replace("\"", "", StringComparison.Ordinal)).ToList();

    /// <summary>The file the command runs, or null when it names none that is there.</summary>
    public static string? FileOf(string command, string dir)
    {
        var words = Words(command);
        if (words.Count == 0) return null;
        var hosted = Hosts.Contains(Path.GetFileNameWithoutExtension(words[0]).ToLowerInvariant());
        foreach (var w in hosted ? words.Skip(1).TakeWhile(w => !Inline.IsMatch(w)) : words.Take(1))
        {
            var full = Path.GetFullPath(w, dir);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    public static string Hash(string file)
    {
        var folder = file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(file)! : null;
        var files = folder is null ? new[] { file } : Directory.EnumerateFiles(folder, "*.cs*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cs" or ".csproj" && !Path.GetRelativePath(folder, f).Split('\\', '/').Any(p => p is "bin" or "obj")).Order(StringComparer.Ordinal).ToArray();
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var f in files) using (var s = File.OpenRead(f)) h.AppendData(SHA256.HashData(s));
        return Convert.ToHexString(h.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>The SHA-256 of a file's bytes, as Get-FileHash gives it.</summary>
    public static string FileHash(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static Ran Run(string command, string dir, TimeSpan? most = null)
    {
        var words = Words(command);
        var start = new ProcessStartInfo(File.Exists(Path.GetFullPath(words[0], dir)) ? Path.GetFullPath(words[0], dir) : words[0])
            { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var w in words.Skip(1)) start.ArgumentList.Add(w);
        var text = new StringBuilder();
        void Keep(string? line) { if (line is not null) lock (text) text.AppendLine(line); }
        int exit;
        try
        {
            using var p = Process.Start(start)!;
            p.StandardInput.Close();
            p.OutputDataReceived += (_, e) => Keep(e.Data);
            p.ErrorDataReceived += (_, e) => Keep(e.Data);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (!p.WaitForExit((int)(most ?? Most).TotalMilliseconds))
            {
                p.Kill(entireProcessTree: true);
                return new(null, $"the score did not end in {(most ?? Most).TotalMinutes:0.#} minutes and was stopped; a score takes about a minute, over saved inputs", "");
            }
            p.WaitForExit();
            exit = p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception e) { return new(null, "the score's command could not start: " + e.Message, ""); }
        string output;
        lock (text) output = text.ToString();
        var tail = output.Trim() is { Length: > 0 } t ? (t.Length > 300 ? "..." + t[^300..] : t).ReplaceLineEndings(" ") : "it printed nothing";
        if (exit != 0) return new(null, $"the score's command failed (exit {exit}): {tail}", output);
        var found = Line.Matches(output);
        if (found.Count != 1) return new(null, $"the score's command prints one line \"SCORE X of Y\", for all the jobs together; it printed {found.Count}: {tail}", output);
        var s = new Score(int.Parse(found[0].Groups["x"].Value), int.Parse(found[0].Groups["y"].Value));
        return s.Of < 1 || s.Right > s.Of ? new(null, $"SCORE {s} is not a score", output) : new(s, null, output);
    }
}

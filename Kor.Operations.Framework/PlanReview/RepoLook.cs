using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// LOOKS INSTEAD OF GUESSING (1 Jan 2027, after three counts in which a guess from a command's words stopped plain work): while a list waits for Ian's ok, the lock (<see cref="WriteLock"/>)
/// stops the calls that are certain to write, lets any other shell call run, and compares the repo right after it with how it stood right before: which commit it is on, and every file git calls
/// changed or new, by its content. A file changed without an ok is told to the session at once and kept (changed-&lt;session&gt;.json); until it is put back or he types ok, only reading goes on.
/// NOT BLAMED ON THE SESSION: a file that another session, or a helper whose brief has passed, changed or may have changed by a call of its own around that time (read off their transcripts).
/// DOES NOT COVER: what a program still running after the call changes, or a call that was broken off; what git ignores, but for the settings that switch the lock off; a repo the call names nowhere. CANNOT TELL: a
/// file somebody changes by hand in the same seconds; it is taken for the session's until he types ok. It sees a change, it does not undo one.
/// </summary>
public static class RepoLook
{
    /// <param name="Files">what git calls changed or new, and the settings that hold the lock: the path there, and a stamp of its content.</param>
    public sealed record Look(string Root, string Head, Dictionary<string, string> Files);
    public sealed record Before(DateTimeOffset At, string Said, List<Look> Looks);
    /// <param name="Was">its stamp before the call; null = it was clean, or not there.</param>
    public sealed record Changed(string Root, string Rel, string? Was);

    private const string Commit = "(the commit it is on)";
    private static readonly TimeSpan GitTime = TimeSpan.FromSeconds(8);

    private static string LookOf(string session, string? call) => SessionFile.Path_("look", session + "-" + call);
    private static string ChangedOf(string session) => SessionFile.Path_("changed", session);

    // ---- before the call --------------------------------------------------------------------------------------------------------------

    /// <summary>How the repos stand right before a call. Throws <see cref="IOException"/> when git cannot say.</summary>
    internal static void Take(string session, string call, string said, IEnumerable<string> roots)
    {
        var looks = roots.Distinct(StringComparer.OrdinalIgnoreCase).Select(Now).ToList();
        foreach (var old in SessionFile.All("look", session + "-", ".json").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1))) File.Delete(old);   // of a call that was broken off
        SessionFile.Write(LookOf(session, call), new Before(DateTimeOffset.UtcNow, said, looks));
    }

    /// <summary>What a call changed without his ok and has not been put back; empty = nothing is open.</summary>
    internal static List<Changed> Open(string session)
    {
        // a look that failed after its call is made up for first
        foreach (var left in SessionFile.All("look", session + "-", ".left")) Compare(session, left, null, null);
        if (SessionFile.Read<List<Changed>>(ChangedOf(session)) is not { Count: > 0 } kept) return [];
        var now = kept.Select(c => c.Root).Distinct().ToDictionary(r => r, Now);
        bool IsOpen(Changed c) => !now.TryGetValue(c.Root, out var look) || Stamp(look, c.Rel) != c.Was;
        List<Changed> open = [];
        SessionFile.Change<List<Changed>>(ChangedOf(session), held => open = (held ?? kept).Where(IsOpen).ToList());
        return open;
    }

    /// <summary>His ok covers what was changed too.</summary>
    internal static void Forget(string session) { if (File.Exists(ChangedOf(session))) File.Delete(ChangedOf(session)); }

    // ---- right after it ---------------------------------------------------------------------------------------------------------------

    /// <summary>What to tell the session after a shell call that ran while its list waited, or null = nothing in the repos changed by it.</summary>
    public static string? After(string? session, string? call, string? transcript, string? projects = null)
    {
        if (string.IsNullOrEmpty(session) || !File.Exists(LookOf(session, call))) return null;
        try { return Compare(session, LookOf(session, call), transcript, projects); }
        catch (Exception e) when (e is not OutOfMemoryException) { File.Move(LookOf(session, call), LookOf(session, call) + ".left", overwrite: true); throw; }
    }

    private static string? Compare(string session, string file, string? transcript, string? projects)
    {
        if (SessionFile.Read<Before>(file) is not { } before) return null;
        var changed = new List<Changed>();
        foreach (var was in before.Looks)
        {
            var now = Now(was.Root);
            changed.AddRange(was.Files.Keys.Union(now.Files.Keys).Append(Commit).Where(rel => Stamp(was, rel) != Stamp(now, rel) && (rel == Commit ? !OnlyFree(was, now, before.Said) : !WriteLock.Free(rel, before.Said))).Select(rel => new Changed(was.Root, rel, Stamp(was, rel))));
        }
        if (changed.Count > 0) changed = NotOthers(changed, session, transcript, before.At, projects);
        if (changed.Count > 0) SessionFile.Change<List<Changed>>(ChangedOf(session), held => [.. held ?? [], .. changed.Where(c => held?.Any(k => k.Root == c.Root && k.Rel == c.Rel) != true)]);
        File.Delete(file);
        if (changed.Count == 0) return null;
        return "LIST: this call changed " + Say(changed) + " and Ian has not typed ok. " + HowToMend;
    }

    internal const string HowToMend = "Put it back now: git restore -- <file>, or remove a new file; a commit: git reset --soft to the one before it; where it says it was changed before, do not restore it, tell Ian what was in it. " +
        "Until then only reading goes on. If it was not this session, say so to Ian: his ok to the list opens it too.";

    internal static string Say(IReadOnlyCollection<Changed> changed) => string.Join(", ", changed.Take(8).Select(c => $"{Path.GetFileName(c.Root)}/{c.Rel}" + (c.Rel == Commit ? $", before it {c.Was![..Math.Min(9, c.Was!.Length)]}" : c.Was is not null ? " (changed before, too)" : ""))) + (changed.Count > 8 ? $" and {changed.Count - 8} more" : "");

    /// <summary>The commits between the two hold nothing but what needs no ok: the lead's notes and briefs.</summary>
    private static bool OnlyFree(Look was, Look now, string said) =>
        Git.Exec(was.Root, GitTime, "-c", "core.quotepath=off", "diff", "--name-only", "-z", was.Head, now.Head) is { Ok: true } r && r.Stdout!.Split('\0', StringSplitOptions.RemoveEmptyEntries).All(f => WriteLock.Free(f, said));

    // ---- how a repo stands ------------------------------------------------------------------------------------------------------------

    private static string? Stamp(Look look, string rel) => rel == Commit ? look.Head : look.Files.GetValueOrDefault(rel);

    private static Look Now(string root)
    {
        var said = Git.Exec(root, GitTime, "--no-optional-locks", "-c", "core.quotepath=off", "status", "--porcelain=v2", "--branch", "-z", "-uall");
        if (!said.Ok) throw new IOException($"git could not say how {root} stands");
        var (head, files) = ("", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var parts = said.Stdout!.Split('\0');
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith("# branch.oid ", StringComparison.Ordinal)) head = parts[i][13..];
            var fields = parts[i].Length == 0 ? 0 : parts[i][0] switch { '1' => 9, '2' => 10, 'u' => 11, '?' => 2, _ => 0 };
            if (fields == 0 || parts[i].Split(' ', fields) is not { } f || f.Length < fields) continue;
            files[f[^1]] = Content(Path.Combine(root, f[^1]));   // not whether it is staged: git add changes no file
            if (fields == 10) i++;   // a rename names its old path next
        }
        foreach (var settings in new[] { ".claude/settings.local.json", ".claude/settings.json" })
            if (File.Exists(Path.Combine(root, settings))) files[settings] = Content(Path.Combine(root, settings));
        return new(root, head, files);
    }

    private static string Content(string path)
    {
        try
        {
            var f = new FileInfo(path);
            if (!f.Exists) return "gone";
            var size = $"{f.Length} {f.LastWriteTimeUtc.Ticks}";   // for one too large to read each time, or held by another program
            if (f.Length > 4 << 20) return size;
            try { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return Convert.ToHexString(SHA256.HashData(s)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return size; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "held by another program"; }
    }

    // ---- whose it is ------------------------------------------------------------------------------------------------------------------

    private static readonly Regex MovesACommit = new(@"\bgit\b[^\n]*\b(?:commit|merge|pull|rebase|checkout|switch|reset|cherry-pick|am)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static List<Changed> NotOthers(List<Changed> changed, string session, string? own, DateTimeOffset from, string? projects)
    {
        projects ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        if (!Directory.Exists(projects)) return changed;
        var since = from.AddMinutes(-10);   // a command of theirs may have been running for a while
        var left = changed.ToList();
        foreach (var f in new DirectoryInfo(projects).EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 })
                     .Where(f => f.LastWriteTimeUtc >= since.UtcDateTime && !(f.Name.Equals(session + ".jsonl", StringComparison.OrdinalIgnoreCase) || own is not null && f.FullName.Equals(Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase))))
        {
            if (left.Count == 0) break;
            foreach (var line in (TurnCapture.TailOf(f.FullName) ?? "").Split('\n').Where(l => l.Contains("\"tool_use\"", StringComparison.Ordinal)))
            {
                List<(string Tool, string What, string? Cwd)> calls;
                try
                {
                    using var d = JsonDocument.Parse(line);
                    if (!d.RootElement.TryGetProperty("timestamp", out var t) || !t.TryGetDateTimeOffset(out var at) || at < since) continue;
                    calls = CallsOf(d.RootElement);
                }
                catch (JsonException) { continue; }   // the first line of a tail, or a half-written last one
                left.RemoveAll(c => calls.Any(x => Theirs(x, c)));
            }
        }
        return left;
    }

    private static string S(JsonElement o, string name) => ApprovalPrompt.S(o, name) ?? "";

    private static List<(string Tool, string What, string? Cwd)> CallsOf(JsonElement line) =>
        !line.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.Array ? []
        : c.EnumerateArray().Where(b => S(b, "type") == "tool_use" && b.TryGetProperty("input", out _)).Select(b => (S(b, "name"), b.GetProperty("input") is var i && S(i, "file_path") is { Length: > 0 } f ? f : S(i, "command"), S(line, "cwd") is { Length: > 0 } d ? d : null)).ToList();

    /// <summary>Another's call that can have made this change: a file tool on that very file, or a shell command that may write, in that repo, and names it (or moves its commit).</summary>
    private static bool Theirs((string Tool, string What, string? Cwd) call, Changed c)
    {
        var name = Path.GetFileName(c.Rel);
        if (call.Tool is not ("Bash" or "PowerShell")) return WriteLock.FileTools.Contains(call.Tool) && c.Rel != Commit && call.What.Replace('\\', '/').Equals(Path.Combine(c.Root, c.Rel).Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        if (!(call.What + " " + call.Cwd).Contains(Path.GetFileName(c.Root), StringComparison.OrdinalIgnoreCase)) return false;
        try { return c.Rel == Commit ? MovesACommit.IsMatch(call.What) : call.What.Contains(name, StringComparison.OrdinalIgnoreCase) && ShellWrites.Of(call.What, call.Tool == "Bash" ? Shell.Bash : Shell.PowerShell, call.Cwd).Count > 0; }
        catch (RegexMatchTimeoutException) { return c.Rel != Commit; }
    }
}

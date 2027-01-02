using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// A JOB'S LIST (Ian, #171943): the short list of what he will get, kept as one file a session beside the stored reviews (list-&lt;session&gt;.json), and where it stands.
/// IT OPENS with his ok (<see cref="HisOk"/>), typed after some reply since the list was kept showed him every line of it, word for word; replies and questions may stand
/// between the two. Any other message leaves it shut, and nothing he types after his ok takes it back. IT ENDS when a reply shows every line ticked with its proof
/// (<see cref="Ticked"/>, counted when the session stops), or when another list is kept in its place. The next write then needs a new list.
/// AFTER HIS OK every source the list file names is read first (<see cref="Sources"/>): until then the list is <see cref="State.Unread"/>, which stops what waiting for the ok stops.
/// The ok is read off the transcript each time; past <see cref="AskedGuard.MostRead"/> of it, or when it cannot be read, the one stored when it was first seen holds.
/// DOES NOT COVER: a second job begun before the first is ticked, and a session that never ticks; whether the list is what he asked for, or the work what the
/// list says; whether a proof proves; an ok typed with a picture (not read: he types it again). SAME-CLASS MISS: an ok to another question, typed after the list was shown.
/// </summary>
public static class JobList
{
    /// <param name="At">when it was kept: a reply before that did not show it, and an ok before that is not for it.</param>
    /// <param name="Ok">the id of his message, once seen.</param>
    /// <param name="Ended">when a reply showed it ticked.</param>
    /// <param name="Counted">when its sources were counted; null = it was kept before 2 Jan 2027 and names none: open with his ok alone.</param>
    /// <param name="Read">when the last of them was read or skipped.</param>
    /// <param name="Line">the one line he gets about that, until it is said.</param>
    public sealed record Kept(string Text, DateTimeOffset At, string? Ok = null, DateTimeOffset? Ended = null, DateTimeOffset? Counted = null, DateTimeOffset? Read = null, string? Line = null)
    {
        /// <summary>Nothing of it is left to read.</summary>
        internal bool AllRead => Counted is null || Read is not null;
    }

    public enum State { NoList, Waiting, Unread, Ok, Ended, Unreadable }

    /// <summary>Where the session stands: his last typed message, its list, and what is still to be read.</summary>
    public sealed record Standing(string Said, State List, string? Left = null);

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);

    // ---- the file ---------------------------------------------------------------------------------------------------------------------

    internal static string FileOf(string session) => SessionFile.Path_("list", session);

    /// <summary>The session's list; null = none was kept. One that cannot be read throws <see cref="IOException"/>.</summary>
    public static Kept? Of(string session) => SessionFile.Read<Kept>(FileOf(session)) is not { } kept ? null : kept.Text is not null ? kept : throw new IOException("the kept list holds no text");

    private static void Change(string session, Func<Kept?, Kept?> change, bool overDamage = false) => SessionFile.Change(FileOf(session), change, overDamage);

    // ---- what a list is ---------------------------------------------------------------------------------------------------------------

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => Regex.Replace(l.Trim(), @"\A(?:[-*•+]|\d+[.)])\s+(?:\[[ x]?\]\s*)?", "", I, Rx)).Where(l => l.Length > 0).ToList();

    /// <summary>What is wrong with a list, or null: 3 to 8 lines, each at most 20 words. The program counts; it does not judge.</summary>
    public static string? Fault(string text)
    {
        var lines = Lines(text);
        if (lines.Count is < 3 or > 8) return $"a list has 3 to 8 lines, each one thing he gets; this has {lines.Count}";
        return lines.FirstOrDefault(l => Py.Split(l).Length > 20) is { } l ? $"a line has at most 20 words; this one has {Py.Split(l).Length}: {l}" : null;
    }

    private static string Plain(string s) => Regex.Replace(s, @"[^\p{L}\p{N}]+", " ", RegexOptions.None, Rx).Trim().ToLowerInvariant();

    /// <summary>The list stands in the reply: every line, in order, word for word; marks, numbering and line breaks do not count.</summary>
    public static bool Shown(string list, string reply)
    {
        var (said, at) = (" " + Plain(reply) + " ", 0);
        foreach (var line in Lines(list).Select(l => " " + Plain(l) + " "))
            if ((at = said.IndexOf(line, at, StringComparison.Ordinal)) < 0) return false;
            else at += line.Length - 1;
        return true;
    }

    /// <summary>The reply shows the job finished: every line of the list with [x] before it and something after it on the same line.</summary>
    public static bool Ticked(string list, string reply)
    {
        var ticked = Regex.Matches(reply.ReplaceLineEndings("\n"), @"\[x\](?<t>(?:(?!\[[ x]?\])[^\n])*)", I, Rx).Select(m => Plain(m.Groups["t"].Value)).ToList();
        return Lines(list).Select(Plain).All(line => ticked.Any(t => t.StartsWith(line + " ", StringComparison.Ordinal)));
    }

    // ---- what happens to it -----------------------------------------------------------------------------------------------------------

    /// <summary><c>kor plan-review list &lt;file&gt;</c>: 0 kept, 2 refused.</summary>
    public static int Put(string path, TextWriter output) => Put(path, output, Sources.Live);

    internal static int Put(string path, TextWriter output, Sources.Books books)
    {
        var (text, named, skips) = Sources.Parts(Py.ReadText(path));
        if ((ReviewStore.Session() is null ? "no CLAUDE_CODE_SESSION_ID: a list belongs to a session" : Fault(text)) is { } fault)
        {
            output.WriteLine("refused: " + fault);
            return 2;
        }
        var session = ReviewStore.Session()!;
        bool Same(Kept? held) => held is { Text: not null, Ended: null } && BoardReview.TextSha(held.Text) == BoardReview.TextSha(text);
        var (goesOn, at) = (false, DateTimeOffset.UtcNow);
        try { goesOn = Same(Of(session)); } catch (IOException) { }
        if (Sources.Put(session, text, named, skips, goesOn, Environment.CurrentDirectory, books, at) is { } wrong)
        {
            output.WriteLine("refused: " + wrong);
            return 2;
        }
        // the same lines again, with a source or a skip more: his ok stays, and what is left to read is looked at anew
        Change(session, held => Same(held) ? held! with { Counted = at, Read = null, Line = null }
            // a file that was there and cannot be read: the same words he said ok to open again, whenever that was, so that damage never loses an ok; that the
            // job had been ticked is lost with it
            : new Kept(text, held?.Text is null && File.Exists(FileOf(session)) ? DateTimeOffset.MinValue : DateTimeOffset.UtcNow, Counted: at), overDamage: true);
        if (goesOn && Of(session)?.Ok is not null)
        {
            output.WriteLine("kept, and his ok stands. " + Sources.Said(session, text));
            return 0;
        }
        output.WriteLine($"kept. Now end your reply with these lines, word for word, ask Ian to type {HisOk.Words} alone on the first line, or say what is wrong, and stop; no other answer opens it:\n" + text.Trim() + "\n\n" + Sources.Said(session, text) +
            "\n\nThe Sources line goes under them. No file changes until each is opened with the Read tool, whole, here or by a read-only helper (Explore), or skipped: a line \"skip: <thing> - <reason>\" under Sources in this file, then this command again. Reading needs no ok: do it now or after."+
            "\n\nWhen the job is done, end your reply with the same lines, each with [x] before it and its proof after it on the same line. That ends the job: the next one needs its own list and its own ok.");
        return 0;
    }

    /// <summary>The session stops with <paramref name="reply"/>: a job he said ok to ends when it is ticked there. Gives when it ended; null = it goes on.</summary>
    public static DateTimeOffset? End(string session, string? transcript, string reply)
    {
        if (!File.Exists(FileOf(session)) || Of(session) is not { Ended: null } kept || !Ticked(kept.Text, reply)) return null;
        if (kept.Ok is null && Read(session, transcript ?? "", headless: false)?.List is not (State.Ok or State.Unread)) return null;   // the boxes shown to him before his ok end nothing
        DateTimeOffset? ended = null;
        Change(session, held => held is { Ended: null } && held.At == kept.At ? held with { Ended = ended = DateTimeOffset.UtcNow } : null);
        return ended;
    }

    /// <summary>The reply that ended it was sent back to the session before he saw it: the job goes on.</summary>
    public static void Resume(string session, DateTimeOffset ended) => Change(session, held => held?.Ended == ended ? held with { Ended = null } : null);

    /// <summary>His ok was seen and the job goes on: the quick answer, without the transcript, for a call that writes nothing.</summary>
    internal static bool OkSeen(string session)
    {
        try { return Of(session) is { Ok: not null, Ended: null, AllRead: true }; } catch (IOException) { return false; }
    }

    /// <summary>With his ok typed: open when its sources are read, and what is left when they are not. When that cannot be seen it stays shut, and says why.</summary>
    private static Standing WithOk(string said, string session, string? transcript, Kept kept)
    {
        if (kept.AllRead) return new(said, State.Ok);
        try
        {
            var now = Sources.Now(session, kept.Text, transcript);
            if (now.Left is not null) return new(said, State.Unread, $"{now}, left: {now.Left}");
            // what cannot be stored is looked at again at the next call, as his ok is
            try { Change(session, held => held is { Ended: null, Read: null } && held.At == kept.At && held.Counted == now.At ? held with { Read = DateTimeOffset.UtcNow, Line = now.All == 0 ? null : now + Sources.Skips(session, kept.Text) } : null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (Of(session)?.Counted != now.At) return new(said, State.Unread, "its sources were counted anew at this moment: try again, and if that does not help keep the list again");   // one may have come in
            return new(said, State.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(said, State.Unread, $"what was read cannot be seen ({e.Message}); keep the list again"); }
    }

    /// <summary>The one line he gets, once: null = there is none to say now.</summary>
    public static string? Tell(string session)
    {
        string? line = null;
        try
        {
            if (Of(session)?.Line is not null) Change(session, held => { line = held?.Line; return line is null ? null : held! with { Line = null }; });
            return line;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }   // it is still kept: said at the next call
    }

    /// <summary>A file the session is about to change was not read whole: what is left of it; null = it may be changed.</summary>
    internal static string? NotRead(string session, string? transcript, string path)
    {
        try { return Of(session) is { Counted: not null } kept ? Sources.MayChange(session, kept.Text, transcript, path) : null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return $"what was read of it cannot be seen ({e.Message})"; }   // not seen is not read
    }

    private static bool StillHeld(string session, DateTimeOffset at)
    {
        try { return Of(session) is { Ended: null } held && held.At == at; } catch (IOException) { return true; }
    }

    /// <summary>Where the session stands; null = he typed nothing in it and it keeps no list: nobody is there to say ok. A transcript that cannot be read leaves what the kept list says,
    /// and throws when there is none.</summary>
    /// <param name="headless">the sandbox's switch: a headless session's messages count as typed.</param>
    public static Standing? Read(string session, string transcript, bool headless)
    {
        var (kept, state) = ((Kept?)null, State.NoList);
        try { if ((kept = Of(session)) is not null) state = kept.Ended is null ? State.Waiting : State.Ended; }
        catch (IOException) { state = State.Unreadable; }
        try
        {
            if (Typed(session, transcript, headless, state == State.Waiting ? kept : null) is not { } read) return state == State.NoList ? null : new("", state);
            if (read.Ok is null) return new(read.Said, state);
            // stored for the day the transcript has grown past what is read; until then it is read again, so a store that is full loses nothing
            if (kept!.Ok != read.Ok)
                try { Change(session, held => held is { Ended: null } && held.At == kept.At ? held with { Ok = read.Ok } : null); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            // another list may have been kept, or this one ticked, while the transcript was read
            return !StillHeld(session, kept.At) ? Read(session, transcript, headless) : WithOk(read.Said, session, transcript, kept);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException && state != State.NoList)
        {
            return state == State.Waiting && kept!.Ok is not null ? WithOk("", session, transcript, kept) : new("", state);
        }
    }

    /// <summary>His last typed message, and the id of the one that is his ok to <paramref name="kept"/>; null = he typed nothing. Read from the end: most answers stand in the last 4 MB.</summary>
    private static (string Said, string? Ok)? Typed(string session, string transcript, bool headless, Kept? kept)
    {
        using var f = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        for (var window = 4L << 20; ; window = AskedGuard.MostRead)
        {
            var from = Math.Max(0, f.Length - window);
            var bytes = new byte[f.Length - from];
            f.Seek(from, SeekOrigin.Begin);
            f.ReadExactly(bytes);
            // where each line stands; only his own and the replies he answered are made into text
            var lines = new List<(int At, int Length)>();
            for (int at = 0, n; at < bytes.Length; at += n + 1) lines.Add((at, n = bytes.AsSpan(at).IndexOf((byte)'\n') is >= 0 and var end ? end : bytes.Length - at));
            if (from > 0 && lines.Count > 0) lines.RemoveAt(0);   // a tail's first line may be cut
            Span<byte> Raw(int line) => bytes.AsSpan(lines[line].At, lines[line].Length);
            string Line(int line) => Encoding.UTF8.GetString(Raw(line));
            var typed = new List<(int Line, DateTimeOffset At, string Text, string Id)>();
            for (var i = 0; i < lines.Count; i++)
            {
                if (Raw(i).IndexOf("\"promptSource\""u8) < 0 && Raw(i).IndexOf("queued_command"u8) < 0) continue;
                try
                {
                    using var d = JsonDocument.Parse(Line(i));
                    if (ApprovalPrompt.Typed(d.RootElement, session, DateTimeOffset.UtcNow, out var at, out var text, out _, headless)) typed.Add((i, at, text, ApprovalPrompt.S(d.RootElement, "uuid") ?? at.ToString("O")));
                }
                catch (JsonException) { }   // a half-written line is none
            }
            for (var k = typed.Count - 1; kept is not null && k >= 0 && typed[k].At >= kept.At; k--)
            {
                if (!HisOk.Is(typed[k].Text)) continue;
                for (var j = k; j >= 0 && typed[j].At >= kept.At; j--)   // the reply he answered, and those before it
                {
                    var since = j > 0 ? typed[j - 1].Line : 0;
                    if (TurnCapture.TurnsOf([TurnCapture.FakePrompt, .. Enumerable.Range(since, typed[j].Line - since).Select(Line)]).Any(t => (t.EndAt is null || t.EndAt >= kept.At) && Shown(kept.Text, t.FinalReply)))
                        return (typed[^1].Text, typed[k].Id);
                }
                break;   // an earlier ok had no more replies before it
            }
            if (from > 0 && window < AskedGuard.MostRead) continue;
            if (from > 0 && kept?.Ok is not null) return (typed.LastOrDefault().Text ?? "", kept.Ok);
            // none of his in 32 MB: a session somebody sits at still waits for his ok
            return typed.Count > 0 || from > 0 && bytes.AsSpan().IndexOf("\"entrypoint\":\"cli\""u8) >= 0 ? (typed.LastOrDefault().Text ?? "", null) : null;
        }
    }
}

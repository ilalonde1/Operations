using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// UNDERSTAND (Ian, 1 Jan 2027, #171943, item 1 of the build plan; in place of the lead half of #168665, where a reader passed a lead's plan):
/// a session shows Ian a short list of what he will get and changes no file until he has typed ok. One list per session, beside the stored
/// reviews: list-&lt;session&gt;.json. <c>kor plan-review list &lt;file&gt;</c> keeps it; <see cref="PlanReviewGate.DecideLead"/> asks for the ok.
/// HIS OK is a message he typed that is nothing but a yes (<see cref="IsOk"/>), where a reply since his message before it held every line of the
/// list, word for word. Any other message leaves the list open. What he types after his ok locks nothing; only another list does.
/// The ok is read off the transcript each time; past <see cref="AskedGuard.MostRead"/> of it, the one stored when it was first seen holds.
/// DOES NOT COVER: a second job in the same session with no new list; whether the list is what he asked for, or the work what the list says; a
/// stored ok written by hand in a session past 32 MB; a yes typed with a picture (not read: he types it again). SAME-CLASS MISS: a yes to
/// another question in the reply that also held the list.
/// </summary>
public static class JobList
{
    /// <param name="Before">the hashes of this session's earlier lists: an ok typed before this one was kept is not for it.</param>
    /// <param name="Ok">the id of his message, once seen.</param>
    public sealed record Kept(string Text, DateTimeOffset At, IReadOnlyList<string> Before, string? Ok = null);

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);

    private static string FileOf(string session) => Path.Combine(ReviewStore.Directory_(), "list-" + Regex.Replace(session, @"[^\w-]", "_", RegexOptions.None, Rx) + ".json");

    public static Kept? Of(string session) => File.Exists(FileOf(session)) ? JsonSerializer.Deserialize<Kept>(File.ReadAllText(FileOf(session))) : null;

    private static void Keep(string session, Kept kept)
    {
        var temp = FileOf(session) + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(kept));
        File.Move(temp, FileOf(session), overwrite: true);
    }

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => Regex.Replace(l.Trim(), @"\A(?:[-*•+]|\d+[.)])\s+(?:\[[ x]?\]\s*)?", "", I, Rx)).Where(l => l.Length > 0).ToList();

    /// <summary>What is wrong with a list, or null: 3 to 8 lines, each at most 20 words. The program counts; it does not judge.</summary>
    public static string? Fault(string text)
    {
        var lines = Lines(text);
        if (lines.Count is < 3 or > 8) return $"a list has 3 to 8 lines, each one thing he gets; this has {lines.Count}";
        return lines.FirstOrDefault(l => Py.Split(l).Length > 20) is { } l ? $"a line has at most 20 words; this one has {Py.Split(l).Length}: {l}" : null;
    }

    /// <summary><c>kor plan-review list &lt;file&gt;</c>: 0 kept, 2 refused.</summary>
    public static int Put(string path, TextWriter output)
    {
        var text = Py.ReadText(path);
        if ((ReviewStore.Session() is null ? "no CLAUDE_CODE_SESSION_ID: a list belongs to a session" : Fault(text)) is { } fault)
        {
            output.WriteLine("refused: " + fault);
            return 2;
        }
        var (session, sha) = (ReviewStore.Session()!, Board.BoardReview.TextSha(text));
        var held = Of(session);
        if (held is null || Board.BoardReview.TextSha(held.Text) != sha)
            Keep(session, new Kept(text, DateTimeOffset.UtcNow, held is null ? [] : [.. held.Before, Board.BoardReview.TextSha(held.Text)]));
        output.WriteLine("kept. Now end your reply with these lines, word for word, ask Ian to type ok or say what is wrong, and stop:\n" + text.Trim());
        return 0;
    }

    /// <summary>The list stands in the reply: every line, in order, word for word; marks, numbering and line breaks do not count.</summary>
    public static bool Shown(string list, string reply)
    {
        static string Plain(string s) => Regex.Replace(s, @"[^\p{L}\p{N}]+", " ", RegexOptions.None, Rx).Trim().ToLowerInvariant();
        var (said, at) = (" " + Plain(reply) + " ", 0);
        foreach (var line in Lines(list).Select(l => " " + Plain(l) + " "))
            if ((at = said.IndexOf(line, at, StringComparison.Ordinal)) < 0) return false;
            else at += line.Length - 1;
        return true;
    }

    // his words, off what he typed on 18 Dec to 1 Jan (1,533 messages)
    private const string Yes = @"(?:go ahead|go for it|all good|sounds good|looks good|ok|okay|yes|yep|yup|yeah|go|good|sure|fine|do it|lfg|(?:all )?as (?:you )?recommended?|do as you recommend)";
    private const string On = @"(?:" + Yes + @"|to (?:both|all|it|that|this|merge|go|(?:all )?(?:your|the|those|these) (?!first|second|third|last|next|one|two|other|rest|\d)\w+)|carry on|x ?\d|please|thanks|thank you|now|for me|that'?s (?:good|fine|it|the (?:plan|one))" +
        @"|(?:that |it )?(?:sounds|looks) (?:good|right|great|fine|like a (?:real )?(?:solid|good) plan)|let'?s (?:go|do it|do this|get going|get it done)|efficiently|well|then|finally|already" +
        @"|ffs|wtf|jfc|(?:for )?fuck(?:'?s)? ?(?:sakes?|yes)?|fucking|damn ?it|god ?damn ?it|jesus(?: christ)?|holy (?:shit|fuck)|tedious)";
    private static readonly Regex Start = new(@"\A\W*" + Yes + @"(?:[\s.,;:!/–—-]+" + On + @"\b)*(?=[\s.,;:!/–—-]|\z)", I, Rx);
    private static readonly Regex Only = new(@"\A" + On + @"\z", I, Rx);
    private static readonly Regex Bare = new(@"\A\W*(?:run|install|start|merge|build)(?: (?:it|this|that|all|them|the (?:plan|list)))?(?: now)?\W*\z", I, Rx);
    private static readonly HashSet<string> Work = [.. "do make build start run install merge fix finish get give use film push publish commit ship release carry to".Split(' ')];
    private static readonly HashSet<string> Link = [.. "the a an it this that to me my of in on for with now please later all both them done then work going".Split(' ')];
    private static readonly Regex Turns = new(@"\A(?:\d+|not|no|don'?t|never|but|except|only|just|unless|until|instead|also|too|and|or|add|change|remove|drop|without|rather|first|second|third|last|next|one|two|before|after" +
        @"|wait|hold|stop|why|what|how|when|where|who|which|should|would|could|can|if|is|are|was|has|more|less|wrong|missing|back|away)\z", I, Rx);

    /// <summary>A message that is a yes and nothing else: it begins with one, and what follows is a yes again, or tells to do what the reply already
    /// says in the reply's own words ("yes, do the filter bar work"). A question, a but, a number or a word the reply does not have is no ok: asked again costs one word,
    /// work on a no costs the job.</summary>
    public static bool IsOk(string text, string reply)
    {
        text = text.Replace('’', '\'');
        if (text.Contains('?')) return false;
        if (Bare.IsMatch(text)) return true;
        if (Start.Match(text) is not { Success: true } yes) return false;
        var have = Words(reply).ToHashSet();
        foreach (var clause in Regex.Split(text[yes.Length..], @"[.!;,\n]+|\s[-–—]+\s", RegexOptions.None, Rx))
        {
            var words = Words(clause).SkipWhile(w => w is "please" or "then").ToList();
            if (words.Count == 0 || Only.IsMatch(string.Join(' ', words))) continue;
            if (words.Count > 10 || !Work.Contains(words[0]) && !yes.Value.TrimStart().StartsWith("y", StringComparison.OrdinalIgnoreCase) || words[0] == "fix" && words.Any(w => w is "plan" or "list" or "line")) return false;
            if (words.Skip(Work.Contains(words[0]) ? 1 : 0).Any(w => w != "and" && !Link.Contains(w) && (!have.Contains(w) || Turns.IsMatch(w)))) return false;
        }
        return true;
    }

    private static IEnumerable<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[a-z0-9']+", RegexOptions.None, Rx).Select(m => m.Value);

    /// <summary>Where the session stands: his last typed message, and whether its list has his ok.</summary>
    public sealed record Standing(string Said, bool Listed, bool Ok);

    /// <summary>Null = he typed nothing in this session: nobody is there to say ok. A transcript that is not there throws.</summary>
    /// <param name="headless">the sandbox's switch: a headless session's messages count as typed.</param>
    public static Standing? Read(string session, string transcript, bool headless)
    {
        using var f = new FileStream(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var kept = Of(session);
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
            var later = kept is { Before.Count: > 0 };   // a list in another's place, a shorter one too, needs an ok typed after it
            for (var k = typed.Count - 1; kept is not null && k >= 0; k--)
            {
                if (later && typed[k].At < kept.At) break;
                if (!Start.IsMatch(typed[k].Text) && !Bare.IsMatch(typed[k].Text)) continue;   // no yes: the reply need not be looked up
                var since = k > 0 ? typed[k - 1].Line : 0;
                if (TurnCapture.TurnsOf([TurnCapture.FakePrompt, .. Enumerable.Range(since, typed[k].Line - since).Select(Line)]).FirstOrDefault(t => Shown(kept.Text, t.FinalReply)) is not { } shown || !IsOk(typed[k].Text, shown.FinalReply)) continue;
                if (kept.Ok != typed[k].Id) Keep(session, kept with { Ok = typed[k].Id });
                return new(typed[^1].Text, true, true);
            }
            if (from > 0 && window < AskedGuard.MostRead) continue;
            if (from > 0 && kept?.Ok is not null) return new(typed.LastOrDefault().Text ?? "", true, true);
            // none of his in 32 MB: a session somebody sits at still waits for his ok
            return typed.Count > 0 || from > 0 && bytes.AsSpan().IndexOf("\"entrypoint\":\"cli\""u8) >= 0 ? new(typed.LastOrDefault().Text ?? "", kept is not null, false) : null;
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.Recall;

/// <summary>
/// THE ONE LOOK at a message before Ian sees it (Ian, 30 Dec, #168665: "cut it down to the five"; this is number 4). A Stop check, kor recall
/// --push-back. It asks three questions (<see cref="OneQuestionRules"/>), each of its own fresh reader, side by side, and nothing else:
///   DONE (PushBack.Fresh.cs): is every done claim backed by a result in this turn or a pointer that exists;
///   ALREADY SAID (PushBack.AlreadySaid.cs): does it ask him what he already answered, refused or ordered;
///   HANDOVER TEXT (PushBack.Fresh.cs): is a handover given with its text to paste.
/// COVERS: the reply that ends a turn opened by his prompt or by a worker's report (<see cref="JudgedOpener"/>) and matches a question's free
/// trigger. What the readers refuse goes back in ONE refusal that names it all, logged as one oversight.GuardRefusal row under
/// <see cref="GuardName"/> whose Rule names the questions. Never twice for one reply (<see cref="ReplyKey"/>), never when a Stop hook is already
/// active. Every fault passes the message, logged.
/// DOES NOT COVER, cut on #168665: a claim that Ian has seen something; "I opened / I read" and "searched" checked by a lookup; a question that is an
/// engineer's or a reviewer's; a question his recorded decisions answer (only his typed lines are read); a turn a peer session opened; a helper's reply.
/// SAME-CLASS MISS: a claim or an ask in words outside a trigger ("all green now", "I'll hold it until you tell me") is read by nothing.
/// </summary>
public static partial class PushBack
{
    /// <summary>The GuardRefusal Guard of a refusal; its Rule is the questions' names.</summary>
    public const string GuardName = "kor-message";

    /// <summary>A question's answer: refused or not, why, and what the log keeps of the reply.</summary>
    public sealed record Verdict(bool Refuse, string Reason, string? Matched = null);

    /// <summary>The reply as the ledger keeps it: letters and digits in lower case, hashed (each hook call is a new process).</summary>
    public static string ReplyKey(string reply) =>
        "reply:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Regex.Replace(reply.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim())))[..16];

    /// <summary>The reply without code, fences, quotes and '&gt;' lines.</summary>
    private static string Prose(string reply)
    {
        var text = Regex.Replace(reply, @"(?ms)^\s*(`{3,}|~{3,})[^\n]*\n.*?(?:^\s*\1[^\n]*(?:\n|$)|\z)", " ");
        text = Regex.Replace(text, @"(?m)^\s*>.*$", " ");
        text = Regex.Replace(text, @"(`+)([^`]*?)\1", " ");
        return Regex.Replace(text, "\"[^\"]*\"|“[^”]*”|‘[^’]*’|(?<!\\w)'[^'\\n]*'(?!\\w)", " ");
    }

    private static string Cut(string s, int most) => s.Length <= most ? s : s[..(most - 3)] + "...";
}

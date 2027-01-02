using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// WHAT IS HIS OK (Ian, 1 Jan 2027): a message whose first line is ok, yes, go or lfg and nothing else, in any case, with or without closing punctuation. What stands on
/// later lines does not matter. Any other message keeps the lock shut: no free words are read, because reading them is judging.
/// DOES NOT COVER: one of the four typed in answer to another question after the list was shown.
/// </summary>
public static class HisOk
{
    /// <summary>The four, as the session is told them.</summary>
    public const string Words = "ok, yes, go or lfg";

    private static readonly Regex Four = new(@"\A(?:ok|yes|go|lfg)[\s.!,;:…]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool Is(string message) => Four.IsMatch(message.Trim().Split('\n')[0].Trim());
}

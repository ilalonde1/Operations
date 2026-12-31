using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Context;

namespace Kor.Operations.Framework.Cli;

/// <summary><c>kor context --hook</c> on UserPromptSubmit (board row 1474): the spend line, and from <see cref="NearlyFullTokens"/> one line
/// more. It refuses nothing and holds nothing (Ian, 30 Dec, #168665: "saving by itself, stopping nobody").</summary>
public static partial class Program
{
    /// <summary>Ian's line (5 Nov, "Yeah to 850", board row 1797), a stop until 31 Dec.</summary>
    internal const long NearlyFullTokens = 850_000;

    internal static string NearlyFullText(string? module) =>
        "This session is nearly full: write the handover and start the replacement: python -I \"C:/VIsual Studio Projects/Framework/tools/kor_handover.py\" hand " +
        $"--role <role> --module \"{(string.IsNullOrWhiteSpace(module) ? "<module>" : module)}\" --state-file <the handover you wrote> --brief-file <the role's standing brief>";

    /// <summary>Any other event, or an input that is not the hook's JSON: nothing. Exit 0 always.</summary>
    private static int ContextVerb(Options o, Func<string?> stdin, TextWriter output, bool hook, string hookErrorLog)
    {
        var raw = stdin();
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        string? session, transcript;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "hook_event_name") != "UserPromptSubmit") return 0;
            session = Str(root, "session_id");
            transcript = Str(root, "transcript_path");
        }
        catch (JsonException) { return 0; }
        var tokens = 0L;
        try { tokens = ContextTranscript.TokensOf(transcript); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LogHookError(hookErrorLog, o, e); }   // the spend line is still owed
        var said = new[] { tokens >= NearlyFullTokens ? NearlyFullText(o.Get("--module")) : null, SpendLineForHook(o, hookErrorLog) }.Where(s => s is not null).ToList();
        if (said.Count == 0) return 0;
        var text = string.Join("\n", said);
        output.WriteLine(hook ? JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "UserPromptSubmit", additionalContext = text } }) : text);
        return 0;
    }
}

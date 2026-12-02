using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// This session's exact coordinator token, younger than 12 hours, from brain.Event. The transcript is ingestion only;
/// recorder files and cached timestamps never grant. Errors deny and are reported to the hook logger/caller.
/// Does not authenticate an INSERT-capable database login. Same-class miss: a typed token is unavailable on another
/// machine until the typing session's next tool/reader call; see ApprovalStore for cache and race limits.
/// </summary>
public static class CoordinatorApproval
{
    public static DateTimeOffset? FindCached(string? session, string? promptsDir, string? transcript, DateTimeOffset now,
        string cacheDir, BrainDb? db = null, Action<Exception>? log = null) => Find(session, promptsDir, transcript, now, db, cacheDir, log);

    public static DateTimeOffset? Find(string? session, string? promptsDir, string? transcript, DateTimeOffset now,
        BrainDb? db = null, string? cacheDir = null, Action<Exception>? log = null)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown") return null;
        try
        {
            return ApprovalStore.Find("^" + Regex.Escape(CoordinatorRoleGuard.Approval) + "$", now.AddHours(-12), session,
                db, now, session, transcript, cacheDir)?.At;
        }
        catch (Exception e)
        {
            var error = new InvalidOperationException("coordinator approval unavailable; database/transcript read failed; no typed approval", e);
            if (log is not null) log(error); else Console.Error.WriteLine(error.Message);
            return null;
        }
    }

    /// <summary>Historical replay only: shared prompt predicate plus the unchanged coordinator token/window.</summary>
    public static bool TypedApproval(JsonElement root, string session, DateTimeOffset now, out DateTimeOffset at, out string prompt) =>
        ApprovalPrompt.Typed(root, session, now, out at, out prompt, out _)
        && now - at < TimeSpan.FromHours(12) && ApprovalPrompt.Lines(prompt).Contains(CoordinatorRoleGuard.Approval);
}

using System.Globalization;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Budget;

/// <summary>
/// Exact budget token and row, this session, younger than 12 hours: the decision comes only from brain.Event.
/// Local transcript discovery feeds ApprovalStore ingestion; the recorder is no longer authority. Errors deny and say so.
/// Does not authenticate an INSERT-capable login. Same-class miss: another machine cannot see a newly typed token
/// before the producer's next tool/reader call. ApprovalStore documents duplicate races and incremental-scan limits.
/// </summary>
public static class BudgetApproval
{
    public static DateTimeOffset? Find(int row, string token, string? session, string? promptsDir, string? projectsDir,
        DateTimeOffset now, BrainDb? db = null, string? cacheDir = null, Action<Exception>? log = null, string? transcript = null)
    {
        if (row <= 0 || !SessionRoles.ValidSession(session) || session == "unknown"
            || token is not ("IAN-APPROVED-OVER-BUDGET" or "IAN-APPROVED-BUDGET")) return null;
        try
        {
            var wanted = token + " " + row.ToString(CultureInfo.InvariantCulture);
            return ApprovalStore.Find("^" + Regex.Escape(wanted) + "$", now.AddHours(-12), session, db, now, session,
                transcript, cacheDir, projectsDir)?.At;
        }
        catch (Exception e)
        {
            var error = new InvalidOperationException("budget approval unavailable; database/transcript read failed; no typed approval", e);
            if (log is not null) log(error); else Console.Error.WriteLine(error.Message);
            return null;
        }
    }
}

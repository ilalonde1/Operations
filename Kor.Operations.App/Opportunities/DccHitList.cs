using System;
using Kor.Opportunities.Core.Models;

namespace Kor.Operations.App.Opportunities;

/// <summary>The DCC filter shared by the existing list and its offline fixture tests.</summary>
public static class DccHitList
{
    public static bool Matches(Opportunity opportunity, DateTimeOffset now)
    {
        var end = opportunity.IsAdvanceNotice ? opportunity.NoticeExpiryUtc : opportunity.SubmissionDeadlineUtc;
        return IsOpenWithoutDate(opportunity) && (end is null || end > now);
    }

    private static bool IsOpenWithoutDate(Opportunity o) =>
        o.OpportunityKey.StartsWith("MERXDCC-", StringComparison.OrdinalIgnoreCase)
        && o.DismissedAtUtc is null && o.ConsultantRoute != "NotApplicable"
        && o.Status is OpportunityStatus.New or OpportunityStatus.Pursuing or OpportunityStatus.Submitted;

    public static int Compare(Opportunity left, Opportunity right)
    {
        var route = StringComparer.Ordinal.Compare(left.ConsultantRoute ?? "Unclassified", right.ConsultantRoute ?? "Unclassified");
        if (route != 0) return route;
        var value = Nullable.Compare(right.EstimatedValue, left.EstimatedValue);
        return value != 0 ? value : StringComparer.Ordinal.Compare(left.OpportunityKey, right.OpportunityKey);
    }
}

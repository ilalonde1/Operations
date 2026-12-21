#nullable enable
using System;
using System.Linq;
using Kor.MorningBrief;
using Kor.Operations.Financials;
using Kor.Opportunities.Data.Crm;
using Xunit;

namespace Kor.Operations.App.Tests.BusinessDevelopment;

/// <summary>
/// D93 (Codex 20 Dec, round 2): the morning brief's DSO line goes by ImpactMonth.DsoKnown (W1), not by Dso &gt; 0.
/// COVERS: which months the "AR and DSO at month end" line shows and how. DOES NOT COVER: how DsoKnown is computed
/// (FinancialsSharedAuditFixesTests) or the brief's other lines. A same-class fault it would miss: a month whose DSO is
/// known but wrong.
/// </summary>
public sealed class MorningImpactDsoKnownTests
{
    [Fact]
    public void AKnownZeroDso_IsShown_AndAMonthWithoutAYearBehindIt_IsSaidUnknown()
    {
        var months = Enumerable.Range(0, 3)
            .Select(i => new ImpactMonth(202609 + i, 10_000, 10_000, i == 2 ? 0 : 50_000, 0, DsoKnown: i == 2))
            .ToList();

        var line = MorningImpact.Fact(months, Array.Empty<ImpactReading>()).Lines
            .Single(l => l.StartsWith("AR and DSO at month end: ", StringComparison.Ordinal));

        Assert.Contains("Nov 2026 $0 / 0 days", line, StringComparison.Ordinal);   // known: no AR is 0 days, not hidden
        Assert.Contains("Sep 2026 $50,000 / DSO not known", line, StringComparison.Ordinal);   // unknown: said, not dropped
        Assert.DoesNotContain("Sep 2026 $50,000 / 0 days", line, StringComparison.Ordinal);
    }
}

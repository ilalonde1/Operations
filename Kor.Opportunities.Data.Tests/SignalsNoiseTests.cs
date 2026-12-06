using System.Text.Json;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Ingestion.EmailAdapters;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

// Covers the saved title/summary corpus and the shared email parser. Does not
// validate current live rows, feed drift or articles omitted from RSS summaries.
// A building project described only in a linked article can still be refused.
public sealed class SignalsNoiseTests
{
    public static IEnumerable<object?[]> NewsCases()
    {
        using var stream = typeof(SignalsNoiseTests).Assembly.GetManifestResourceStream(
            "Kor.Opportunities.Data.Tests.Fixtures.bcgov-signals-20261206.json")!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("Rows").EnumerateArray().Select(row => new object?[]
        {
            row.GetProperty("Title").GetString(), row.GetProperty("Description").GetString(),
            row.GetProperty("Keep").GetBoolean()
        }).ToArray();
    }

    [Theory]
    [MemberData(nameof(NewsCases))]
    public void SavedNewsHasExpectedVerdict(string title, string? description, bool keep)
    {
        var actual = StructuralRelevanceGate.EvaluateForSource("BCGovNewsRss", title, description, null);
        Assert.True(actual.Keep == keep, $"{title}: expected keep={keep}, got {actual}");
    }

    [Theory]
    [InlineData("APC - Notification of New Postings for KOR Structural AB - daily")]
    [InlineData("APC Opportunity AB-2026-06999 Closed")]
    [InlineData("Upcoming Enhancements to E-submission in APC")]
    [InlineData("Fwd: APC – Opportunity AB-2026-06999 Closed")]
    [InlineData("APC newsletter: upcoming enhancements")]
    [InlineData("APC Opportunity AB-2026-04147 Awarded")]
    [InlineData("APC Opportunity AB-2026-03317 Amended")]
    [InlineData("APC Opportunity AB-2026-03317 Cancelled")]
    [InlineData("Bidders and Pre-qualified Suppliers List")]
    [InlineData("Your APC Account Sign-in Email Has Changed")]
    [InlineData("Test RFP From Acme BC Inc")]
    public void MailboxParserRefusesPortalMail(string subject)
    {
        var candidate = new GenericEmailFormatAdapter().Parse(new EmailMessage(
            "message-1", "alerts@example.test", subject,
            "New school construction. https://example.test/posting", DateTimeOffset.UtcNow));
        Assert.Null(candidate);
        var decision = StructuralRelevanceGate.EvaluateForSource("BdAlertsMailbox", subject,
            "New school construction", null);
        Assert.False(decision.Keep);
        Assert.NotNull(decision.RejectReason);
    }

    [Theory]
    [InlineData("New community recreation centre coming to town", null)]
    [InlineData("Construction starts on replacement courthouse", null)]
    [InlineData("Expanded hospital opens", null)]
    [InlineData("School seismic retrofit begins", null)]
    [InlineData("New university science building approved", null)]
    [InlineData("Building new affordable housing", null)]
    [InlineData("New&nbsp;long-term care home", "<p>Construction begins.</p>")]
    [InlineData("New community centre on 123 Main Road", null)]
    public void BuildingAnnouncementsPassBothGates(string title, string? description)
        => Assert.True(StructuralRelevanceGate.EvaluateForSource("bcgovnewsrss", title, description, null).Keep);

    [Theory]
    [InlineData("Minister's statement about new school construction", null)]
    [InlineData("Highway closures beside new hospital", "School construction is also underway")]
    [InlineData("New hospital vaccination guidelines", null)]
    [InlineData("New school funding programme", null)]
    [InlineData("New funding helps schools", null)]
    [InlineData("New hospital services announced", null)]
    [InlineData("New hospital CEO appointed", null)]
    [InlineData("School expansion cancelled", null)]
    [InlineData("New CT scanner installed in hospital", null)]
    [InlineData("No building announced", "Funding program for school construction applications")]
    [InlineData("Community festival", "At the school, with new activities for children")]
    [InlineData("New nurses coming to hospital", null)]
    [InlineData("School opens for the new term", null)]
    [InlineData("Hospital issues driver notice", "Construction starts on the bridge")]
    [InlineData("New funding programme for school construction", null)]
    [InlineData("New hospital at the gold mine", "Construction begins")]
    [InlineData("Building a stronger economy", null)]
    public void NonCapitalOrOutOfLaneAnnouncementsAreRefused(string title, string? description)
        => Assert.False(StructuralRelevanceGate.EvaluateForSource("BCGovNewsRss", title, description, "University").Keep);

    [Theory]
    [MemberData(nameof(NewsCases))]
    public void OtherSourcesRetainTheOriginalGate(string title, string? description, bool unused)
    {
        _ = unused;
        Assert.Equal(StructuralRelevanceGate.Evaluate(title, description, null),
            StructuralRelevanceGate.EvaluateForSource("SomeOtherRssSource", title, description, null));
    }

    [Theory]
    [InlineData("RFP AB-2026-04147 Prime Consultant Services - Peace River Pool")]
    [InlineData("New hospital structural design RFP")]
    [InlineData("APC Opportunity AB-2026-06999 - New school design")]
    public void RealMailboxLeadsRemainCandidates(string subject)
    {
        var candidate = new GenericEmailFormatAdapter().Parse(new EmailMessage("real", "buyer@example.test",
            subject, "Company: Real Buyer\nSchool construction https://example.test/real", DateTimeOffset.UtcNow));
        Assert.NotNull(candidate);
        Assert.Equal("Real Buyer", candidate.Buyer);
        Assert.True(StructuralRelevanceGate.EvaluateForSource("BdAlertsMailbox", candidate.Title,
            candidate.Description, candidate.Buyer).Keep);
    }
}

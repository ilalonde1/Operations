using System.Text.Json;
using AngleSharp.Html.Parser;
using Kor.Operations.App.BusinessDevelopment.Workspace;
using Kor.Operations.App.Opportunities;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Core.Scoring;
using Kor.Opportunities.Data.Ingestion;
using Kor.Opportunities.Data.HistoricalOpportunities;
using Kor.Opportunities.Data.Observations;
using Kor.Opportunities.Data.Sources;
using Kor.Opportunities.Data.Opportunities;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Kor.Opportunities.Worker.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.BusinessDevelopment;

public sealed partial class OpportunityDetailRegressionTests
{
    // SQL contracts only: no database, schema/trigger/row-count validation or proof
    // of persisted status changes. A deployed view that has not been migrated escapes these checks.
    [Theory]
    [InlineData("nightly")]
    [InlineData("retirement-expiry")]
    [InlineData("retirement-age")]
    [InlineData("prime-pipeline")]
    public void DccOpenReadersChooseNoticeExpiryInsteadOfNullBidDeadline(string reader)
    {
        var sql = reader switch
        {
            "nightly" => LiveOppDetailEnrichmentJob.TargetsSql,
            "retirement-expiry" => DataRetirementJob.ExpireOpportunitiesSql,
            "retirement-age" => DataRetirementJob.AgeOutOpportunitiesSql,
            _ => File.ReadAllText(Path.Combine(BdDirectorBuildersRegressionTests.RepoRoot(),
                "Kor.Opportunities.Data", "Schema", "391_DccNoticeExpiry.sql")),
        };
        var prefix = reader.StartsWith("retirement", StringComparison.Ordinal) ? "" : "o.";
        var end = $"(CASE WHEN {prefix}IsAdvanceNotice=1 THEN {prefix}NoticeExpiryUtc ELSE {prefix}SubmissionDeadlineUtc END)";
        Assert.Contains(end + (reader == "retirement-expiry" ? " <=" : reader == "retirement-age" ? " IS NULL" : " >"), sql);
        Assert.DoesNotContain($"AND {prefix}SubmissionDeadlineUtc IS NULL", sql);
        if (reader.StartsWith("retirement", StringComparison.Ordinal))
        {
            Assert.Contains("WHERE Status = 1", sql);
            Assert.Contains("AND OwnerStaffId IS NULL", sql);
        }
        if (reader == "prime-pipeline")
        {
            Assert.Contains("AND o.DismissedAtUtc IS NULL", sql);
            Assert.Contains("AS EstimatedValueCurrency", sql);
            Assert.Contains("AND m.RetiredAtUtc IS NULL", sql);
        }
    }

    // Local browser routes only. Compares all parsed fields, including complete
    // description, with and without a synthetic read-more mutation of a saved page.
    // Does not certify live MERX behavior, authentication, or database persistence.
    [Theory]
    [InlineData("CN88357", false)]
    [InlineData("CN88357", true)]
    [InlineData("APN_ER26BD", false)]
    [InlineData("APN_ER26BD", true)]
    public async Task DccBackfillAndNightlyExtractSameSavedDecisionFields(string prefix, bool collapsed)
    {
        var root = Path.Combine(BdDirectorBuildersRegressionTests.RepoRoot(), "Kor.Opportunities.Data.Tests", "Fixtures", "Dcc");
        var html = File.ReadAllText(Directory.GetFiles(root, prefix + "*.html").Single());
        var expected = MerxDccLiveDetailExtractor.ParseHtml(html);
        if (collapsed)
        {
            var doc = new HtmlParser().ParseDocument(html);
            var description = doc.QuerySelector("#descriptionText")!;
            var full = description.InnerHtml;
            description.TextContent = "Truncated public description.";
            html = doc.DocumentElement.OuterHtml + "<button id='descriptionTextReadMore'>Read more</button><script>" +
                "document.querySelector('#descriptionTextReadMore').onclick=()=>{document.querySelector('#descriptionText').innerHTML=" +
                JsonSerializer.Serialize(full) + ";};</script>";
            Assert.NotEqual(expected.Description, MerxDccLiveDetailExtractor.ParseHtml(html).Description);
        }
        await using var pool = new PlaywrightBrowserPool(NullLogger<PlaywrightBrowserPool>.Instance);
        await using var context = await pool.AcquireContextAsync(CancellationToken.None);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/*", route => route.FulfillAsync(new() { ContentType = "text/html; charset=utf-8", Body = html }));
        var extractor = new MerxDccLiveDetailExtractor(new MerxCredentials(), NullLogger<MerxDccLiveDetailExtractor>.Instance);
        var nightly = await extractor.ExtractAsync(page, "https://dcc.test/abstract", CancellationToken.None);
        var backfill = await LiveOppDetailEnrichmentJob.ExtractDccBackfillAsync(extractor, page, "https://dcc.test/abstract", CancellationToken.None);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(nightly));
        Assert.Equal(JsonSerializer.Serialize(nightly), JsonSerializer.Serialize(backfill));
    }

    [Theory]
    [InlineData(-14)]
    [InlineData(14)]
    [InlineData(null)]
    public async Task DccListingRefreshReplacesEnrichedExpiryUnlessMissing(int? amendmentDays)
    {
        var parsed = DccFixture("CN88357");
        var existing = new Opportunity { Id = 42, OpportunityKey = "MERXDCC-CN88357",
            IsAdvanceNotice = true, NoticeExpiryUtc = parsed.NoticeExpiryUtc,
            PostingDescription = parsed.Description };
        var candidate = new OpportunityCandidate { IsAdvanceNotice = true,
            NoticeExpiryUtc = amendmentDays is { } days ? parsed.NoticeExpiryUtc!.Value.AddDays(days) : null };
        var store = new Mock<IOpportunityStore>();
        Opportunity? written = null;
        store.Setup(s => s.UpdateAsync(It.IsAny<Opportunity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Opportunity o, string _, CancellationToken _) => { written = o; return o; });
        var service = new IngestionService(Mock.Of<IOpportunitySourceStore>(), Mock.Of<IOpportunityObservationStore>(),
            store.Object, Mock.Of<IHistoricalOpportunityStore>(), Mock.Of<IHistoricalOpportunityObservationStore>(),
            Mock.Of<IOpportunityScoringService>(), Mock.Of<IIngestionRunStore>(), Mock.Of<IRelevanceGateRejectStore>(),
            NullLogger<IngestionService>.Instance);
        // Call the shared refresh used by both duplicate and new-observation ingestion.
        // Tests the object sent to the store, not SQL persistence or concurrent edits.
        await service.RefreshExistingAsync(existing, candidate, existing.OpportunityKey,
            new OpportunityScoringContext(OpportunityKind.Bid, null), CancellationToken.None);
        Assert.NotNull(written);
        Assert.Equal(candidate.NoticeExpiryUtc ?? existing.NoticeExpiryUtc, written.NoticeExpiryUtc);
        Assert.Null(written.SubmissionDeadlineUtc);
        Assert.Equal(existing.PostingDescription, written.PostingDescription);
    }

    [Theory]
    [InlineData(null, "  AB/SK/MB  ", "AB/SK/MB")]
    [InlineData(" ", "  QC  ", "QC")]
    [InlineData("BC", "ON", "BC")]
    [InlineData(null, "   ", null)]
    [InlineData(null, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ", "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWX")]
    public async Task DccListingRefreshNormalizesFillOnlyProvince(string? stored, string? incoming, string? expected)
    {
        var store = new Mock<IOpportunityStore>();
        Opportunity? written = null;
        store.Setup(s => s.UpdateAsync(It.IsAny<Opportunity>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Opportunity o, string _, CancellationToken _) => { written = o; return o; });
        var service = new IngestionService(Mock.Of<IOpportunitySourceStore>(), Mock.Of<IOpportunityObservationStore>(),
            store.Object, Mock.Of<IHistoricalOpportunityStore>(), Mock.Of<IHistoricalOpportunityObservationStore>(),
            Mock.Of<IOpportunityScoringService>(), Mock.Of<IIngestionRunStore>(), Mock.Of<IRelevanceGateRejectStore>(),
            NullLogger<IngestionService>.Instance);
        // Both DCC and other providers use this shared refresh.
        foreach (var key in new[] { "MERXDCC-42", "APC-42" })
        {
            await service.RefreshExistingAsync(new Opportunity { Id = 42, ProjectProvince = stored },
                new OpportunityCandidate { ProjectProvince = incoming }, key,
                new OpportunityScoringContext(OpportunityKind.Bid, null), CancellationToken.None);
            Assert.Equal(expected, written!.ProjectProvince);
        }
    }

    [Theory]
    [InlineData("BCBID", "BCBID-42")]
    [InlineData("BIDSTEND", "BIDSTEND-42")]
    [InlineData("APC", "APC-42")]
    [InlineData("MERXDCC", "APC-42")]
    [InlineData("APC", "MERXDCC-42")]
    public void DccDecisionCommandsIgnoreOtherPortalsAndKeys(string portal, string key)
    {
        var commands = LiveOppDetailEnrichmentJob.BuildDecisionCommands(42, key, DccFixture("CN88357"), portal);
        try { Assert.Empty(commands); }
        finally { foreach (var command in commands) command.Dispose(); }
    }

    [Fact]
    public void DccHubSortUsesNoticeExpiryForOpenAndClosedGroups()
    {
        var now = DateTimeOffset.Parse("2026-12-05T00:00:00Z");
        OpportunityRowView Apn(long id, int days) => new(new Opportunity { Id = id,
            IsAdvanceNotice = true, NoticeExpiryUtc = now.AddDays(days) }) { Kind = OpportunityKind.Bid };
        var unknown = new OpportunityRowView(new Opportunity { Id = 3 }) { Kind = OpportunityKind.Bid };
        Assert.Equal(new long[] { 2, 1, 3 }, OpportunityHubSelection.Sort(
            [unknown, Apn(1, -1), Apn(2, 1)], OpportunityHubSegment.Bids, now).Select(r => r.Id));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void DccBazaarClosesApnsOnNoticeExpiry(int days, bool expected)
    {
        var now = DateTimeOffset.Parse("2026-12-05T00:00:00Z");
        var apn = new Opportunity { IsAdvanceNotice = true, NoticeExpiryUtc = now.AddDays(days),
            Status = OpportunityStatus.New, OpportunityKey = "MERXDCC-CN88357" };
        Assert.Equal(expected, BazaarOpportunitySelector.SelectDefaultView([apn], now).Any());
        Assert.True(BazaarOpportunitySelector.SelectDefaultView([apn with
            { IsAdvanceNotice = false, SubmissionDeadlineUtc = now.AddDays(1) }], now).Any());
    }
}

using System.Reflection;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Core.Scoring;
using Kor.Opportunities.Data.Ingestion;
using Kor.Opportunities.Data.Observations;
using Kor.Opportunities.Data.Opportunities;
using Kor.Opportunities.Data.Sources;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

public sealed class SignalsIntakeTests
{
    // Exercise both callers of RefreshExistingAsync, including a same-hash
    // resend. The passing candidate ensures the intake gate cannot hide a reset
    // of dismissal state. SQL persistence/locking is outside this fake-store test.
    [Theory]
    [InlineData("BCGovNewsRss", true)]
    [InlineData("BCGovNewsRss", false)]
    [InlineData("BdAlertsMailbox", true)]
    [InlineData("BdAlertsMailbox", false)]
    public async Task ResentItemRefreshesExistingOpportunityWithoutRestoringDismissal(string sourceName, bool duplicate)
    {
        var source = new OpportunitySource
        {
            Id = Guid.NewGuid(), Name = sourceName,
            SourceType = sourceName == "BCGovNewsRss" ? OpportunitySourceType.Rss : OpportunitySourceType.GraphEmail
        };
        var existing = new Opportunity
        {
            Id = 42, OpportunityKey = "existing-key", Name = "New school construction", BuyerName = "Unknown",
            DismissedAtUtc = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            DismissedBy = SignalsCleanup.Actor, DismissedReason = "bcgov-no-building-project: earlier observation",
            RowVersion = [0, 0, 0, 0, 0, 0, 0, 9]
        };
        var candidate = new OpportunityCandidate
        {
            Title = existing.Name, ExternalReference = "same-item", Url = "https://example.test/same-item",
            Buyer = "School District", ProjectProvince = "BC"
        };
        var updates = new List<Opportunity>();
        var links = 0;
        var sourceStore = Stub<IOpportunitySourceStore>.Make((method, _) => method == "GetMappingsAsync"
            ? Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["bd.kind"] = "other" })
            : Unexpected(method));
        var runStore = Stub<IIngestionRunStore>.Make((method, _) => method switch
        {
            "StartAsync" => Task.FromResult(Guid.NewGuid()),
            "CompleteAsync" => Task.CompletedTask,
            _ => Unexpected(method)
        });
        var observations = Stub<IOpportunityObservationStore>.Make((method, args) =>
        {
            if (method == "TryInsertAsync")
                return Task.FromResult<OpportunityObservation?>(duplicate ? null : (OpportunityObservation)args[0]! with { Id = 123 });
            if (method != "LinkAsync") return Unexpected(method);
            Assert.Equal(123L, args[0]);
            Assert.Equal(existing.Id, args[1]);
            links++;
            return Task.CompletedTask;
        });
        var opportunities = Stub<IOpportunityStore>.Make((method, args) =>
        {
            if (method == "GetByKeyAsync") return Task.FromResult<Opportunity?>(existing);
            if (method == "KeyBelongsToDifferentSourceAsync") return Task.FromResult(false);
            if (method != "UpdateAsync") return Unexpected(method);
            Assert.Equal("ingestion", args[1]);
            var refreshed = (Opportunity)args[0]!;
            updates.Add(refreshed);
            return Task.FromResult(refreshed);
        });
        var scorer = Stub<IOpportunityScoringService>.Make((method, _) => method == "Score"
            ? new OpportunityScore(25m, RelevanceTier.High) : Unexpected(method));
        var rejects = Stub<IRelevanceGateRejectStore>.Make((method, _) => Unexpected(method));
        var service = new IngestionService(sourceStore, observations, opportunities, null!, null!, scorer,
            runStore, rejects, NullLogger<IngestionService>.Instance);

        var result = await service.IngestAsync(new Provider([candidate]), source, null, CancellationToken.None);

        Assert.True(result.Success, result.ErrorSummary);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(duplicate ? 1 : 0, result.Duplicate);
        Assert.Equal(duplicate ? 0 : 1, result.Inserted);
        Assert.Equal(duplicate ? 0 : 1, links);
        var update = Assert.Single(updates);
        Assert.Equal(existing.Id, update.Id);
        Assert.Equal(existing.DismissedAtUtc, update.DismissedAtUtc);
        Assert.Equal(existing.DismissedBy, update.DismissedBy);
        Assert.Equal(existing.DismissedReason, update.DismissedReason);
        Assert.Equal(existing.RowVersion, update.RowVersion);
        Assert.Equal("School District", update.BuyerName);
        Assert.Equal("BC", update.ProjectProvince);
        Assert.Equal(25m, update.RelevanceScore);
    }

    [Fact]
    public async Task NewsCorpusIsFilteredBeforeObservationPersistenceAndRejectsAreRecorded()
    {
        var cases = SignalsNoiseTests.NewsCases().ToArray();
        var candidates = cases.Select(c => new OpportunityCandidate
        {
            Title = (string)c[0]!, Description = (string?)c[1], Url = "https://example.test/news"
        }).ToArray();
        var persisted = await Ingest("BCGovNewsRss", candidates,
            cases.Where(c => !(bool)c[2]!).Select(c => (string)c[0]!).ToArray());
        Assert.Equal(cases.Where(c => (bool)c[2]!).Select(c => (string)c[0]!), persisted);
    }

    [Fact]
    public async Task MailboxGateRejectsPortalNoticesAndAcknowledgesWithoutPersistingThem()
    {
        string[] reject = ["APC - Notification of New Postings", "APC Opportunity AB-2026-06999 Closed",
            "Upcoming Enhancements to E-submission in APC"];
        var candidates = reject.Append("New hospital design RFP").Select(title => new OpportunityCandidate
        {
            Title = title, Description = "School construction", Url = "https://example.test/mail"
        }).ToArray();
        Assert.Equal(["New hospital design RFP"], await Ingest("BdAlertsMailbox", candidates, reject));
    }

    private static async Task<string[]> Ingest(string sourceName, OpportunityCandidate[] candidates, string[] expectedRejects)
    {
        var recorded = new List<string>();
        var acknowledgements = new List<string>();
        var persisted = new List<string>();
        var sourceStore = Stub<IOpportunitySourceStore>.Make((method, _) => method == "GetMappingsAsync"
            ? Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()) : Unexpected(method));
        var runStore = Stub<IIngestionRunStore>.Make((method, _) => method switch
        {
            "StartAsync" => Task.FromResult(Guid.NewGuid()),
            "CompleteAsync" => Task.CompletedTask,
            _ => Unexpected(method)
        });
        var rejects = Stub<IRelevanceGateRejectStore>.Make((method, args) =>
        {
            if (method != "RecordAsync") return Unexpected(method);
            Assert.Equal(sourceName, args[0]);
            Assert.False(string.IsNullOrWhiteSpace((string)args[2]!));
            recorded.Add(((OpportunityCandidate)args[1]!).Title);
            return Task.CompletedTask;
        });
        var observations = Stub<IOpportunityObservationStore>.Make((method, args) =>
        {
            // Simulate an existing duplicate at the persistence boundary. This
            // test verifies which candidates reach storage, not SQL insert/dedup.
            if (method == "TryInsertAsync") persisted.Add(((OpportunityObservation)args[0]!).Title);
            else if (method != "TryGetByHashAsync") return Unexpected(method);
            return Task.FromResult<OpportunityObservation?>(null);
        });
        var opportunities = Stub<IOpportunityStore>.Make((method, _) => method == "GetByKeyAsync"
            ? Task.FromResult<Opportunity?>(null) : Unexpected(method));
        var service = new IngestionService(sourceStore, observations, opportunities, null!, null!, null!,
            runStore, rejects, NullLogger<IngestionService>.Instance);
        candidates = candidates.Select(c => c with
        {
            OnRejectedAsync = _ => { acknowledgements.Add(c.Title); return Task.CompletedTask; }
        }).ToArray();
        var result = await service.IngestAsync(new Provider(candidates), new OpportunitySource
        {
            Id = Guid.NewGuid(), Name = sourceName,
            SourceType = sourceName == "BCGovNewsRss" ? OpportunitySourceType.Rss : OpportunitySourceType.GraphEmail
        }, null, CancellationToken.None);
        Assert.True(result.Success, result.ErrorSummary);
        Assert.Equal(0, result.Failed);
        Assert.Equal(expectedRejects.Length, result.Skipped);
        Assert.Equal(candidates.Length - expectedRejects.Length, result.Duplicate);
        Assert.Equal(expectedRejects, recorded);
        Assert.Equal(expectedRejects, acknowledgements);
        return persisted.ToArray();
    }

    private static object Unexpected(string method) => throw new Xunit.Sdk.XunitException("Unexpected store call: " + method);

    private sealed class Provider(OpportunityCandidate[] candidates) : IOpportunityProvider
    {
        public OpportunitySourceType SourceType => OpportunitySourceType.Rss;
        public Task<IReadOnlyList<OpportunityCandidate>> FetchAsync(OpportunitySource source,
            IReadOnlyDictionary<string, string> config, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<OpportunityCandidate>>(candidates);
    }

    public class Stub<T> : DispatchProxy where T : class
    {
        private Func<string, object?[], object?> _invoke = null!;
        public static T Make(Func<string, object?[], object?> invoke)
        {
            var proxy = Create<T, Stub<T>>();
            ((Stub<T>)(object)proxy)._invoke = invoke;
            return proxy;
        }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => _invoke(targetMethod!.Name, args ?? []);
    }
}

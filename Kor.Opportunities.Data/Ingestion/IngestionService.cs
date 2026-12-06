#nullable enable
using System;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Core.Scoring;
using Kor.Opportunities.Data.HistoricalOpportunities;
using Kor.Opportunities.Data.Observations;
using Kor.Opportunities.Data.Opportunities;
using Kor.Opportunities.Data.Sources;
using Microsoft.Extensions.Logging;

namespace Kor.Opportunities.Data.Ingestion;

/// <summary>
/// Orchestrates one ingestion pass: opens an <see cref="IngestionRun"/>, asks
/// a provider for candidates, dedupes via SHA-256 on the observation table,
/// and on each new observation creates a canonical <see cref="Opportunity"/>
/// (scored by the rules engine) and links the observation to it.
///
/// Hash key: <c>UPPER(Title) + "|" + UPPER(Buyer) + "|" + UPPER(Location) + "|" + UPPER(Url)</c>.
/// The unique index <c>UX_Opp_Obs_HashSha256</c> enforces uniqueness server-side;
/// <see cref="IOpportunityObservationStore.TryInsertAsync"/> swallows the collision
/// so duplicates increment a counter rather than raising.
///
/// Auto-merge of multiple observations onto one canonical opportunity is a Phase 7
/// concern. v1 inserts one Opportunity per non-duplicate observation.
/// </summary>
public interface IIngestionService
{
    /// <summary>
    /// Runs one ingestion pass against <paramref name="source"/> using
    /// <paramref name="provider"/>. The run is recorded in <c>opportunities.IngestionRuns</c>
    /// regardless of outcome.
    /// </summary>
    Task<IngestionResult> IngestAsync(
        IOpportunityProvider provider,
        OpportunitySource source,
        string? correlationId,
        CancellationToken ct);
}

public sealed class IngestionService : IIngestionService
{
    /// <summary>
    /// Actor string written to <c>Opportunity.CreatedBy</c> / <c>UpdatedBy</c> for
    /// rows that came from automated ingestion. Distinguishes them from manual
    /// WPF entries (which use the Windows user) when auditing later.
    /// </summary>
    private const string IngestionActor = "ingestion";

    private readonly IOpportunitySourceStore _sourceStore;
    private readonly IOpportunityObservationStore _observationStore;
    private readonly IOpportunityStore _opportunityStore;
    private readonly IHistoricalOpportunityStore _historicalOpportunityStore;
    private readonly IHistoricalOpportunityObservationStore _historicalObservationStore;
    private readonly IOpportunityScoringService _scoringService;
    private readonly IIngestionRunStore _runStore;
    private readonly IRelevanceGateRejectStore _gateRejectStore;
    private readonly ILogger<IngestionService> _logger;

    public IngestionService(
        IOpportunitySourceStore sourceStore,
        IOpportunityObservationStore observationStore,
        IOpportunityStore opportunityStore,
        IHistoricalOpportunityStore historicalOpportunityStore,
        IHistoricalOpportunityObservationStore historicalObservationStore,
        IOpportunityScoringService scoringService,
        IIngestionRunStore runStore,
        IRelevanceGateRejectStore gateRejectStore,
        ILogger<IngestionService> logger)
    {
        _sourceStore = sourceStore;
        _observationStore = observationStore;
        _opportunityStore = opportunityStore;
        _historicalOpportunityStore = historicalOpportunityStore;
        _historicalObservationStore = historicalObservationStore;
        _scoringService = scoringService;
        _runStore = runStore;
        _gateRejectStore = gateRejectStore;
        _logger = logger;
    }

    public async Task<IngestionResult> IngestAsync(
        IOpportunityProvider provider,
        OpportunitySource source,
        string? correlationId,
        CancellationToken ct)
    {
        var providerName = $"{source.Name} ({provider.SourceType})";
        var hostInstance = SafeHostName();
        var runId = await _runStore.StartAsync(providerName, hostInstance, correlationId, ct).ConfigureAwait(false);

        var inserted = 0;
        var duplicate = 0;
        var skipped = 0;
        var failed = 0;
        string? errorSummary = null;

        try
        {
            var mappings = await _sourceStore.GetMappingsAsync(source.Id, ct).ConfigureAwait(false);
            mappings.TryGetValue("bd.kind", out var kindMetadata);
            var sourceKind = OpportunityKinds.FromSource(source.SourceType, kindMetadata);

            // Ambient degradation channel: a provider that survives in a worse
            // mode (Socrata dropping $where, a scraper hitting its page cap)
            // reports it here; drained into ErrorSummary below with Success
            // left honest.
            IngestionRunDiagnostics.BeginRun();
            var candidates = await provider.FetchAsync(source, mappings, ct).ConfigureAwait(false);

            _logger.LogInformation(
                "Ingestion {Run} for {Source}: provider returned {Count} candidate(s).",
                runId, source.Name, candidates.Count);

            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(candidate.Title) || string.IsNullOrWhiteSpace(candidate.Url))
                {
                    skipped++;
                    await RunRejectedAckAsync(source, candidate, ct).ConfigureAwait(false);
                    continue;
                }

                var relevance = StructuralRelevanceGate.EvaluateForSource(source.Name, candidate.Title, candidate.Description, candidate.Buyer);
                if (!relevance.Keep)
                {
                    skipped++;
                    _logger.LogInformation(
                        "Ingestion {Run}: rejected '{Title}' from {Source} as non-structural ({Reason}).",
                        runId,
                        candidate.Title,
                        source.Name,
                        relevance.RejectReason);
                    await _gateRejectStore.RecordAsync(
                        source.Name,
                        candidate,
                        relevance.RejectReason ?? "unspecified",
                        ct).ConfigureAwait(false);
                    await RunRejectedAckAsync(source, candidate, ct).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    var outcome = await ProcessCandidateAsync(source, sourceKind, candidate, ct).ConfigureAwait(false);
                    switch (outcome)
                    {
                        case CandidateOutcome.Inserted:
                            inserted++;
                            break;
                        case CandidateOutcome.Duplicate:
                            duplicate++;
                            break;
                        case CandidateOutcome.Skipped:
                            skipped++;
                            break;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogError(ex,
                        "Ingestion {Run}: failed to process candidate '{Title}' from {Source}.",
                        runId, candidate.Title, source.Name);
                }
            }

            // The reject store deliberately swallows OperationCanceledException;
            // don't let a cancellation on the final candidate fall through to a
            // successful completion.
            ct.ThrowIfCancellationRequested();

            var success = failed == 0;

            var degradations = IngestionRunDiagnostics.Drain();
            if (degradations.Count > 0)
            {
                errorSummary = Truncate("DEGRADED: " + string.Join(" | ", degradations), 2000);
                _logger.LogWarning(
                    "Ingestion {Run} for {Source} completed DEGRADED: {Degradations}",
                    runId, source.Name, string.Join(" | ", degradations));
            }

            await _runStore.CompleteAsync(runId, success, inserted, duplicate, skipped, failed, errorSummary, CancellationToken.None)
                .ConfigureAwait(false);

            return new IngestionResult
            {
                RunId = runId,
                Inserted = inserted,
                Duplicate = duplicate,
                Skipped = skipped,
                Failed = failed,
                Success = success,
                ErrorSummary = errorSummary,
            };
        }
        catch (OperationCanceledException)
        {
            errorSummary = "cancelled";
            await _runStore.CompleteAsync(runId, success: false, inserted, duplicate, skipped, failed, errorSummary, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            errorSummary = Truncate(ex.Message, 2000);
            _logger.LogError(ex, "Ingestion {Run} for {Source} failed.", runId, source.Name);
            await _runStore.CompleteAsync(runId, success: false, inserted, duplicate, skipped, failed, errorSummary, CancellationToken.None)
                .ConfigureAwait(false);

            return new IngestionResult
            {
                RunId = runId,
                Inserted = inserted,
                Duplicate = duplicate,
                Skipped = skipped,
                Failed = failed,
                Success = false,
                ErrorSummary = errorSummary,
            };
        }
    }

    private async Task<CandidateOutcome> ProcessCandidateAsync(
        OpportunitySource source,
        OpportunityKind sourceKind,
        OpportunityCandidate candidate,
        CancellationToken ct)
    {
        if (source.IsHistorical)
        {
            return await ProcessHistoricalCandidateAsync(source, candidate, ct).ConfigureAwait(false);
        }

        var hash = ComputeHash(candidate);

        var observation = new OpportunityObservation
        {
            OpportunitySourceId = source.Id,
            Title = Truncate(candidate.Title.Trim(), 400),
            Buyer = Truncate(string.IsNullOrWhiteSpace(candidate.Buyer) ? "Unknown" : candidate.Buyer.Trim(), 300),
            Location = string.IsNullOrWhiteSpace(candidate.Location) ? null : Truncate(candidate.Location.Trim(), 300),
            Url = Truncate(candidate.Url.Trim(), 2000),
            Description = candidate.Description,
            RawJson = candidate.RawJson,
            PostedDateUtc = candidate.PostedDateUtc,
            HashSha256 = hash,
            IsActive = true,
        };

        var key = ComposeOpportunityKey(source, candidate, hash);
        var persistedObservation = await _observationStore.TryInsertAsync(observation, ct).ConfigureAwait(false);
        if (persistedObservation is null)
        {
            var alreadyLinked = await _opportunityStore.GetByKeyAsync(key, ct).ConfigureAwait(false);
            if (alreadyLinked is not null)
            {
                // ⚠ A DUPLICATE OBSERVATION IS NOT A REASON TO SKIP THE OPPORTUNITY
                // REFRESH — and for a long time it was. Returning here meant any
                // field NOT in the dedup hash was frozen at whatever it said the
                // first time anybody saw the posting, because the only way to
                // reach the refresh was to change the hash.
                //
                // That produced three separate defects on 2026-09-04 alone, each
                // debugged as if it were its own bug: a changed DESCRIPTION never
                // landed; a newly learned CONTACT never landed (387 of 389
                // Coquitlam applicants); and a newly parsed DATE never landed (all
                // 349 Langford applications, whose re-run reported 349 duplicates
                // and 0 inserts while the dates stayed null). Description and
                // contact were each patched into the hash — treating the symptom.
                // This is the class: the refresh now runs whether or not the
                // observation was new. It is fill-only, so it still cannot clobber
                // a human edit.
                // A duplicate sighting can be older than another observation. The
                // read context holds the newest persisted description in that case.
                await RefreshExistingAsync(alreadyLinked, candidate, key,
                    alreadyLinked.ScoringContext ?? new(sourceKind, candidate.Description), ct).ConfigureAwait(false);
                await RunPersistedAckAsync(source, candidate, ct).ConfigureAwait(false);
                return CandidateOutcome.Duplicate;
            }

            // Duplicate hash but NO opportunity: a prior run committed the
            // observation and then failed before persisting the opportunity.
            // Without repair the candidate is permanently dropped — every later
            // run hits the hash and returns Duplicate. Recover the stranded
            // observation and fall through to create + link (audit 2026-07-01 C2).
            // Repair ONLY genuinely stranded observations (OpportunityId null):
            // an already-linked one means the composed key drifted since the
            // original ingest — re-pointing it would steal it from its opportunity.
            persistedObservation = await _observationStore.TryGetByHashAsync(hash, ct).ConfigureAwait(false);
            if (persistedObservation is null || persistedObservation.OpportunityId is not null)
            {
                return CandidateOutcome.Duplicate;
            }
        }

        // The key prefix is only 8 alphanumeric characters of the source name, so
        // sibling tenants collide (48 sources reduce to BIDSTEND). Re-keying the
        // corpus to fix that would re-insert every opportunity as new, so instead
        // the collision is disambiguated HERE, for the colliding candidate only:
        // existing keys never move, and two municipalities can no longer land in
        // one row. Verified damage before this existed: BIDSTEND-26-067 held both
        // Maple Ridge's and Coquitlam's tender #26-067.
        if (await _opportunityStore
                .KeyBelongsToDifferentSourceAsync(key, source.Id, candidate.Url, ct)
                .ConfigureAwait(false))
        {
            var disambiguated = DisambiguateKey(key, source);
            _logger.LogWarning(
                "OpportunityKey {Key} is already held by another source at a different url; using {NewKey} for {SourceName}.",
                key, disambiguated, source.Name);
            key = disambiguated;
        }

        var existing = await _opportunityStore.GetByKeyAsync(key, ct).ConfigureAwait(false);
        long opportunityId;
        if (existing is null)
        {
            var opportunity = BuildOpportunity(source, candidate, key) with
            { ScoringContext = new(sourceKind, candidate.Description) };
            var scored = _scoringService.Score(opportunity);
            opportunity = opportunity with
            {
                RelevanceScore = scored.Score,
                RelevanceTier = scored.Tier,
            };

            var persisted = await _opportunityStore.InsertAsync(opportunity, IngestionActor, ct).ConfigureAwait(false);
            opportunityId = persisted.Id;
        }
        else
        {
            var kind = existing.ScoringContext is { } previous
                ? (previous.Kind == sourceKind ? sourceKind : OpportunityKind.Other) : sourceKind;
            opportunityId = await RefreshExistingAsync(existing, candidate, key,
                new(kind, candidate.Description), ct).ConfigureAwait(false);
        }

        await _observationStore.LinkAsync(persistedObservation.Id, opportunityId, ct).ConfigureAwait(false);
        await RunPersistedAckAsync(source, candidate, ct).ConfigureAwait(false);
        return CandidateOutcome.Inserted;
    }

    /// <summary>
    /// Fill-only refresh of an opportunity we already hold, from a fresh sighting
    /// of it. Re-scores against current rules, backfills a "Unknown" buyer, and
    /// fills discipline/contact/province where blank for every provider. Province
    /// uses the same trim and 50-character limit as insert. Fresh listing publication dates,
    /// bid deadlines and APN expiry replace stored dates; absent dates retain them.
    ///
    /// Called from BOTH the new-observation path and the duplicate-observation
    /// path. That second caller is the point: a posting whose title and url never
    /// change still hashes identically forever, so if the refresh only ran on a
    /// changed hash, every field outside the hash stayed frozen at first sight.
    /// DetailEnrichedAtUtc does not gate listing refresh. Dismissal metadata is
    /// preserved: a feed refresh is never an audited lifecycle restore.
    /// </summary>
    internal async Task<long> RefreshExistingAsync(
        Opportunity existing,
        OpportunityCandidate candidate,
        string key,
        OpportunityScoringContext context,
        CancellationToken ct)
    {
        existing = existing with { ScoringContext = context };
        var scored = _scoringService.Score(existing);

        // Backfill BuyerName when the existing row was ingested before the
        // provider could parse a buyer (existing value = "Unknown" placeholder).
        // Don't overwrite user-edited or already-meaningful buyers, and don't
        // accept another "Unknown" from the candidate.
        var candidateBuyer = string.IsNullOrWhiteSpace(candidate.Buyer)
            ? null
            : candidate.Buyer.Trim();
        var shouldBackfillBuyer =
            candidateBuyer is not null
            && !string.Equals(candidateBuyer, "Unknown", StringComparison.OrdinalIgnoreCase)
            && string.Equals(existing.BuyerName, "Unknown", StringComparison.OrdinalIgnoreCase);

        // .Date, not .UtcDateTime: RfpReleaseDate is the date the buyer PUBLISHED
        // on, in its own locale, and PublishedClock keeps the source's offset so
        // that date is recoverable. Taking the UTC date instead moves any posting
        // made at 5pm Pacific or later to the following day -- 107 BC Bid
        // observations sit at hour 17-23 local.
        var candidateRfpDate = candidate.PostedDateUtc.HasValue
            ? DateOnly.FromDateTime(candidate.PostedDateUtc.Value.Date)
            : (DateOnly?)null;

        var refreshedDiscipline = existing.Discipline == OpportunityDiscipline.Unknown
            ? DisciplineClassifier.Classify(candidate)
            : existing.Discipline;

        var refreshed = existing with
        {
            RelevanceScore = scored.Score,
            RelevanceTier = scored.Tier,
            SubmissionDeadlineUtc = (candidate.IsAdvanceNotice ?? existing.IsAdvanceNotice) ? null : candidate.SubmissionDeadlineUtc ?? existing.SubmissionDeadlineUtc,
            IsAdvanceNotice = candidate.IsAdvanceNotice ?? existing.IsAdvanceNotice,
            // Listing amendments must reach previously enriched rows too, including earlier expiry dates.
            NoticeExpiryUtc = candidate.NoticeExpiryUtc ?? existing.NoticeExpiryUtc,
            ProjectProvince = string.IsNullOrWhiteSpace(existing.ProjectProvince)
                ? (string.IsNullOrWhiteSpace(candidate.ProjectProvince) ? null : Truncate(candidate.ProjectProvince.Trim(), 50))
                : existing.ProjectProvince,
            RfpReleaseDate = candidateRfpDate ?? existing.RfpReleaseDate,
            EstimatedValue = existing.EstimatedValue ?? candidate.EstimatedValueCad,
            BuyerName = shouldBackfillBuyer ? Truncate(candidateBuyer!, 300) : existing.BuyerName,
            Discipline = refreshedDiscipline,
            BuyerContactName = string.IsNullOrWhiteSpace(existing.BuyerContactName) && !string.IsNullOrWhiteSpace(candidate.BuyerContactName)
                ? Truncate(candidate.BuyerContactName.Trim(), 120) : existing.BuyerContactName,
            BuyerContactEmail = string.IsNullOrWhiteSpace(existing.BuyerContactEmail) && !string.IsNullOrWhiteSpace(candidate.BuyerContactEmail)
                ? Truncate(candidate.BuyerContactEmail.Trim(), 255) : existing.BuyerContactEmail,
            BuyerContactPhone = string.IsNullOrWhiteSpace(existing.BuyerContactPhone) && !string.IsNullOrWhiteSpace(candidate.BuyerContactPhone)
                ? Truncate(candidate.BuyerContactPhone.Trim(), 40) : existing.BuyerContactPhone,
        };

        try
        {
            var persisted = await _opportunityStore.UpdateAsync(refreshed, IngestionActor, ct).ConfigureAwait(false);
            return persisted.Id;
        }
        catch (OpportunityConcurrencyException)
        {
            // A user is editing concurrently — their edit wins; the next run picks
            // up the new RowVersion.
            _logger.LogInformation(
                "Opportunity {Key} updated concurrently; skipping ingestion-side refresh.", key);
            return existing.Id;
        }
    }

    /// <summary>
    /// Archive-pipeline twin of <see cref="ProcessCandidateAsync"/>. Writes the
    /// observation + opportunity into the HistoricalOpportunities tables instead
    /// of the active pipeline. No scoring (archive rows aren't actionable).
    /// </summary>
    private async Task<CandidateOutcome> ProcessHistoricalCandidateAsync(
        OpportunitySource source,
        OpportunityCandidate candidate,
        CancellationToken ct)
    {
        var hash = ComputeHash(candidate);

        var observation = new OpportunityObservation
        {
            OpportunitySourceId = source.Id,
            Title = Truncate(candidate.Title.Trim(), 400),
            Buyer = Truncate(string.IsNullOrWhiteSpace(candidate.Buyer) ? "Unknown" : candidate.Buyer.Trim(), 300),
            Location = string.IsNullOrWhiteSpace(candidate.Location) ? null : Truncate(candidate.Location.Trim(), 300),
            Url = Truncate(candidate.Url.Trim(), 2000),
            Description = candidate.Description,
            RawJson = candidate.RawJson,
            PostedDateUtc = candidate.PostedDateUtc,
            HashSha256 = hash,
            IsActive = true,
        };

        var key = ComposeOpportunityKey(source, candidate, hash);
        var persistedObservation = await _historicalObservationStore.TryInsertAsync(observation, ct).ConfigureAwait(false);
        if (persistedObservation is null)
        {
            if (await _historicalOpportunityStore.GetByKeyAsync(key, ct).ConfigureAwait(false) is not null)
            {
                await RunPersistedAckAsync(source, candidate, ct).ConfigureAwait(false);
                return CandidateOutcome.Duplicate;
            }

            // Same repair as ProcessCandidateAsync (audit 2026-07-01 C2): duplicate
            // hash with no historical opportunity = a prior run failed mid-persist.
            // Only genuinely stranded observations (OpportunityId null) qualify —
            // see the live-path comment about key drift stealing linked rows.
            persistedObservation = await _historicalObservationStore.TryGetByHashAsync(hash, ct).ConfigureAwait(false);
            if (persistedObservation is null || persistedObservation.OpportunityId is not null)
            {
                return CandidateOutcome.Duplicate;
            }
        }

        var existing = await _historicalOpportunityStore.GetByKeyAsync(key, ct).ConfigureAwait(false);
        long opportunityId;
        if (existing is null)
        {
            var opportunity = BuildOpportunity(source, candidate, key);
            var persisted = await _historicalOpportunityStore.InsertAsync(
                opportunity, IngestionActor, candidate.SourceInternalId, candidate.Url, ct).ConfigureAwait(false);
            opportunityId = persisted.Id;
        }
        else
        {
            var candidateRfpDate = candidate.PostedDateUtc.HasValue
                ? DateOnly.FromDateTime(candidate.PostedDateUtc.Value.Date)
                : (DateOnly?)null;

            var refreshed = existing with
            {
                SubmissionDeadlineUtc = candidate.SubmissionDeadlineUtc ?? existing.SubmissionDeadlineUtc,
                RfpReleaseDate = candidateRfpDate ?? existing.RfpReleaseDate,
            };

            var persisted = await _historicalOpportunityStore.UpdateAsync(
                refreshed, IngestionActor, candidate.SourceInternalId, candidate.Url, ct).ConfigureAwait(false);
            opportunityId = persisted.Id;
        }

        await _historicalObservationStore.LinkAsync(persistedObservation.Id, opportunityId, ct).ConfigureAwait(false);
        await RunPersistedAckAsync(source, candidate, ct).ConfigureAwait(false);
        return CandidateOutcome.Inserted;
    }

    private async Task RunPersistedAckAsync(
        OpportunitySource source,
        OpportunityCandidate candidate,
        CancellationToken ct)
    {
        if (candidate.OnPersistedAsync is null)
        {
            return;
        }

        try
        {
            await candidate.OnPersistedAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Post-persist acknowledgement failed for candidate '{Title}' from {Source}.",
                candidate.Title,
                source.Name);
        }
    }

    /// <summary>
    /// Runs the provider's rejection acknowledgement (if any) when a candidate
    /// is dropped before persistence — relevance-gate reject or blank-title/url
    /// skip. Without this, stateful providers (GraphEmail) re-fetch and
    /// re-reject the same source items on every tick, forever.
    /// </summary>
    private async Task RunRejectedAckAsync(
        OpportunitySource source,
        OpportunityCandidate candidate,
        CancellationToken ct)
    {
        if (candidate.OnRejectedAsync is null)
        {
            return;
        }

        try
        {
            await candidate.OnRejectedAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Rejection acknowledgement failed for candidate '{Title}' from {Source}.",
                candidate.Title,
                source.Name);
        }
    }

    /// <summary>
    /// Composes a stable business key. When the provider supplies a non-empty
    /// <see cref="OpportunityCandidate.ExternalReference"/> we use it, prefixed by
    /// the source; otherwise we fall back to a short hash-derived suffix so the key
    /// remains deterministic and idempotent across runs.
    ///
    /// ⚠ THE PREFIX IS THE FIRST 8 ALPHANUMERIC CHARACTERS OF THE SOURCE NAME, so
    /// "different sources never collide" — which this comment used to claim — is
    /// true only while no two sources share those 8 characters. Adversarial review
    /// 2026-09-04 caught the overstatement: "Victoria_DevelopmentApplications" and a
    /// future "Victoria_BuildingPermits" both reduce to VICTORIA, and would then
    /// collide on any permit number the two systems happen to share.
    ///
    /// The algorithm is NOT changeable — every OpportunityKey on record is built
    /// from it, so touching it re-keys the whole corpus. The precondition is
    /// enforced instead, by the <c>source_key_prefix_collision</c> invariant in
    /// <c>tools/BdIntegrityCheck</c>. Name a new source so its first 8 alphanumeric
    /// characters are unique.
    /// </summary>
    private static string ComposeOpportunityKey(OpportunitySource source, OpportunityCandidate candidate, byte[] hash)
    {
        var prefix = SourcePrefix(source);

        if (!string.IsNullOrWhiteSpace(candidate.ExternalReference))
        {
            var sanitized = Sanitize(candidate.ExternalReference!.Trim());
            var budget = 64 - prefix.Length - 1;  // -1 for the '-' separator
            if (sanitized.Length <= budget)
            {
                return $"{prefix}-{sanitized}";
            }

            // External reference too long to fit. Hash it for uniqueness.
            // First 12 hex chars of SHA-256(externalReference) gives 48 bits -
            // collision-resistant enough that two different references colliding
            // is astronomically unlikely.
            var refHash = SHA256.HashData(Encoding.UTF8.GetBytes(candidate.ExternalReference!.Trim()));
            var refHashHex = Convert.ToHexString(refHash, 0, 6);
            return $"{prefix}-{refHashHex}";
        }

        // Use the first 6 bytes of the hash (12 hex chars) - collisions across distinct
        // candidates are astronomically unlikely.
        var shortHash = Convert.ToHexString(hash, 0, 6);
        return $"{prefix}-{shortHash}";
    }

    /// <summary>
    /// Inserts six hex characters of the source's own id into an otherwise
    /// colliding key. Deterministic, so the same source composes the same
    /// disambiguated key every run, and applied ONLY on a proven collision so no
    /// existing key ever moves.
    /// </summary>
    private static string DisambiguateKey(string key, OpportunitySource source)
    {
        var disc = source.Id.ToString("N", CultureInfo.InvariantCulture)[..6].ToUpperInvariant();
        var dash = key.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            return Truncate($"{key}{disc}", 64);
        }

        var prefix = key[..dash];
        var rest = key[(dash + 1)..];
        var budget = 64 - prefix.Length - disc.Length - 1;
        if (rest.Length > budget && budget > 0)
        {
            rest = rest[..budget];
        }

        return $"{prefix}{disc}-{rest}";
    }

    private static string SourcePrefix(OpportunitySource source)
    {
        // Short, alphanumeric prefix so keys read cleanly. Falls back to source type
        // when the configured Name has no usable letters (defensive only).
        var raw = source.Name ?? "";
        var sb = new StringBuilder(8);
        foreach (var c in raw)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToUpperInvariant(c));
            }

            if (sb.Length >= 8)
            {
                break;
            }
        }

        if (sb.Length == 0)
        {
            sb.Append(source.SourceType.ToString().ToUpperInvariant());
        }

        return sb.ToString();
    }

    private static string Sanitize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
            {
                sb.Append(c);
            }
            else if (char.IsWhiteSpace(c) || c == '/')
            {
                sb.Append('-');
            }
        }

        return sb.Length == 0 ? "x" : sb.ToString();
    }

    private static Opportunity BuildOpportunity(OpportunitySource source, OpportunityCandidate candidate, string opportunityKey)
    {
        var name = Truncate(candidate.Title.Trim(), 400);
        var buyer = Truncate(string.IsNullOrWhiteSpace(candidate.Buyer) ? "Unknown" : candidate.Buyer.Trim(), 300);

        return new Opportunity
        {
            OpportunityKey = opportunityKey,
            Name = name,
            BuyerName = buyer,
            BuyerType = GuessBuyerType(buyer, source),
            ProjectCity = string.IsNullOrWhiteSpace(candidate.ProjectCity) ? null : Truncate(candidate.ProjectCity.Trim(), 150),
            ProjectProvince = string.IsNullOrWhiteSpace(candidate.ProjectProvince) ? null : Truncate(candidate.ProjectProvince.Trim(), 50),
            EstimatedValue = candidate.EstimatedValueCad,
            EstimatedValueCurrency = "CAD",
            BuyerContactName = string.IsNullOrWhiteSpace(candidate.BuyerContactName) ? null : Truncate(candidate.BuyerContactName.Trim(), 120),
            BuyerContactEmail = string.IsNullOrWhiteSpace(candidate.BuyerContactEmail) ? null : Truncate(candidate.BuyerContactEmail.Trim(), 255),
            BuyerContactPhone = string.IsNullOrWhiteSpace(candidate.BuyerContactPhone) ? null : Truncate(candidate.BuyerContactPhone.Trim(), 40),
            RfpReleaseDate = candidate.PostedDateUtc.HasValue
                ? DateOnly.FromDateTime(candidate.PostedDateUtc.Value.Date)
                : null,
            SubmissionDeadlineUtc = candidate.SubmissionDeadlineUtc,
            IsAdvanceNotice = candidate.IsAdvanceNotice == true,
            NoticeExpiryUtc = candidate.NoticeExpiryUtc,
            Status = OpportunityStatus.New,
            IdentifiedAtUtc = candidate.PostedDateUtc ?? DateTimeOffset.UtcNow,
            Discipline = DisciplineClassifier.Classify(candidate),
        };
    }

    private static BuyerType GuessBuyerType(string buyer, OpportunitySource source)
    {
        // CanadaBuys is overwhelmingly federal-issued. Cheap default for v1;
        // users can refine to Provincial/Municipal via the WPF entry dialog.
        if (string.Equals(source.Name, "CanadaBuys", StringComparison.OrdinalIgnoreCase))
        {
            return BuyerType.Federal;
        }

        if (string.Equals(source.Name, "SamGov", StringComparison.OrdinalIgnoreCase))
        {
            return BuyerType.Federal;
        }

        return BuyerType.Unknown;
    }

    /// <summary>
    /// Builds the dedup key — uppercased, pipe-separated
    /// <c>Title|Buyer|Location|Url|Deadline|Description</c> — and returns its
    /// SHA-256 digest.
    ///
    /// The submission deadline joined the key in the 2026-07-01 completeness
    /// audit: without it, an AMENDED posting (deadline extension — same
    /// title/buyer/url) collided with its original observation and returned
    /// Duplicate before ever reaching the refresh block, so deadline changes
    /// were silently never picked up and opportunities auto-expired on stale
    /// dates.
    ///
    /// THE DESCRIPTION JOINED IT ON 2026-09-04 for the same reason, one field
    /// over. A posting whose SCOPE TEXT changes while its title and url stay put
    /// hashed identically and was returned as a Duplicate, so the new text was
    /// never written — the listing stayed frozen at whatever it said the first
    /// time anybody saw it. Found while verifying a fix that could not take
    /// effect: Coquitlam file 22-067 gained "Phase two … a townhouse site with 92
    /// units" upstream and the row went on showing phase one only.
    ///
    /// THE CONTACT JOINED IT ON 2026-09-04, third instance of the same shape. A
    /// duplicate hash returns before the opportunity refresh block, so a newly
    /// learned contact never landed: teaching the ArcGIS adapter to put
    /// Coquitlam's APPLICANT in the contact slot changed nothing on 387 of 389
    /// rows, because title, url and description were all unchanged. The people
    /// that fix was for — Ledingham McAllister and the rest — stayed invisible.
    ///
    /// Changing the formula is safe without rebuilding the observation table:
    /// the first re-observation of each posting simply inserts a new observation
    /// row and flows through the key-matched refresh path (idempotent; no
    /// duplicate opportunities are created). Expect exactly one wave of
    /// re-observations across every source on the next run after a formula
    /// change, then steady state.
    /// </summary>
    private static byte[] ComputeHash(OpportunityCandidate candidate)
    {
        var key = string.Join("|",
            (candidate.Title ?? "").Trim().ToUpperInvariant(),
            (candidate.Buyer ?? "").Trim().ToUpperInvariant(),
            (candidate.Location ?? "").Trim().ToUpperInvariant(),
            (candidate.Url ?? "").Trim().ToUpperInvariant(),
            candidate.SubmissionDeadlineUtc?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) ?? "",
            (candidate.Description ?? "").Trim().ToUpperInvariant(),
            (candidate.BuyerContactName ?? "").Trim().ToUpperInvariant());

        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    private static string Truncate(string value, int max)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        return value.Length <= max ? value : value.Substring(0, max);
    }

    private static string SafeHostName()
    {
        try
        {
            return Dns.GetHostName();
        }
        catch
        {
            return Environment.MachineName;
        }
    }

    private enum CandidateOutcome
    {
        Inserted,
        Duplicate,
        Skipped,
    }
}

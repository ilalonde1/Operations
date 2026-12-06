#nullable enable
using System;

namespace Kor.Opportunities.Core.Models;

/// <summary>
/// Canonical opportunity record. One row per real-world RFP — many
/// <c>OpportunityObservations</c> may link to the same canonical
/// row (auto-merged or manual).
///
/// Mirrors <c>opportunities.Opportunities</c>. RowVersion drives optimistic
/// concurrency on every update path.
/// </summary>
public sealed record Opportunity
{
    /// <summary>IDENTITY column. 0 for unsaved rows.</summary>
    public long Id { get; init; }

    /// <summary>Stable business key (UNIQUE). For manual entries, callers compose
    /// a value such as <c>MAN-yyyyMMdd-{shortHash}</c>; ingestion sources use
    /// their own naming convention (e.g. <c>CB-{noticeId}</c>).</summary>
    public string OpportunityKey { get; init; } = "";

    public string Name { get; init; } = "";

    // Buyer / issuer
    public string BuyerName { get; init; } = "";
    public BuyerType BuyerType { get; init; } = BuyerType.Unknown;
    public string? DeltekClientId { get; init; }
    /// <summary>FK to Deltek dbo.Contacts.ContactID. Null when the buyer-side person isn't in Deltek yet.</summary>
    public string? DeltekContactId { get; init; }
    /// <summary>Free-text buyer-side contact name for prospects not yet in Deltek.</summary>
    public string? BuyerContactName { get; init; }
    /// <summary>Free-text buyer-side contact email for prospects not yet in Deltek.</summary>
    public string? BuyerContactEmail { get; init; }
    /// <summary>Free-text buyer-side contact phone for prospects not yet in Deltek.</summary>
    public string? BuyerContactPhone { get; init; }

    // Project location
    public string? ProjectAddress { get; init; }
    public string? ProjectCity { get; init; }
    public string? ProjectProvince { get; init; }
    public string? ProjectPostalCode { get; init; }
    public decimal? ProjectLatitude { get; init; }
    public decimal? ProjectLongitude { get; init; }

    // Discipline classification
    public OpportunityDiscipline Discipline { get; init; } = OpportunityDiscipline.Unknown;
    public string? ConstructionType { get; init; }
    public string? ProjectCategory { get; init; }

    // Money + timeline
    public decimal? EstimatedValue { get; init; }
    public string EstimatedValueCurrency { get; init; } = "CAD";
    public DateOnly? RfpReleaseDate { get; init; }
    public DateTimeOffset? SubmissionDeadlineUtc { get; init; }
    public string? PostingDescription { get; init; }
    public string? EstimatedValueText { get; init; }
    public string? DeliveryModel { get; init; }
    public string? SecurityLevel { get; init; }
    public string? ConsultantRoute { get; init; }
    public bool IsAdvanceNotice { get; init; }
    public DateTimeOffset? NoticeExpiryUtc { get; init; }

    /// <summary>End of the listing's open period. An APN expiry is never a bid deadline.</summary>
    public DateTimeOffset? OpenUntilUtc => IsAdvanceNotice ? NoticeExpiryUtc : SubmissionDeadlineUtc;

    /// <summary>Publisher's month/season/fiscal quarter; never an invented bid date.</summary>
    public string? AnticipatedPostingText { get; init; }

    // Pursuit lifecycle
    public OpportunityStatus Status { get; init; } = OpportunityStatus.New;
    public DateTimeOffset IdentifiedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReviewingSinceUtc { get; init; }
    public DateTimeOffset? QualifiedAtUtc { get; init; }
    public DateTimeOffset? PursuingSinceUtc { get; init; }
    public DateTimeOffset? ProposalSubmittedAtUtc { get; init; }
    public DateTimeOffset? OutcomeAtUtc { get; init; }

    // Assignment
    public string? OwnerStaffId { get; init; }

    /// <summary>Comma-separated reviewer staff IDs (matches the schema's nvarchar(500) bag).</summary>
    public string? ReviewerStaffIds { get; init; }

    // Pursuit lifecycle (migration 284): a human "not for us" — distinct from
    // system retirement/expiry and never a delete. Set/cleared ONLY through
    // SqlPursuitLifecycleStore (audited); read here for board filtering.
    public DateTimeOffset? DismissedAtUtc { get; init; }
    public string? DismissedBy { get; init; }
    public string? DismissedReason { get; init; }

    // Scoring (refreshed on insert/update by the scoring service in Phase 3)
    public decimal? RelevanceScore { get; init; }
    public RelevanceTier? RelevanceTier { get; init; }

    /// <summary>Read-side / ingestion evidence for scoring; never persisted on this row.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Scoring.OpportunityScoringContext? ScoringContext { get; init; }

    // Outcome
    public WonLostOutcome? WonLostOutcome { get; init; }
    public string? OutcomeReason { get; init; }
    public string? WonProjectWbs1 { get; init; }
    public decimal? AwardedValue { get; init; }

    // Prime-consultant RFP classification
    public bool? IsPrimeConsultantRfp { get; init; }
    public decimal? PrimeConfidence { get; init; }
    public string? PrimeDisciplineType { get; init; }
    public string? PrimeProjectSector { get; init; }
    public string? PrimeLikelyType { get; init; }
    public bool? PrimeKorSectorMatch { get; init; }
    public bool? PrimeKorLocationMatch { get; init; }
    public DateTimeOffset? PrimeClassifiedAtUtc { get; init; }

    // Audit
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; init; } = "";
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; init; } = "";

    /// <summary>Optimistic-concurrency token. SQL Server <c>rowversion</c>; opaque 8-byte value.</summary>
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
}

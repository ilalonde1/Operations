#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Kor.Opportunities.Worker.Options;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace Kor.Opportunities.Worker.Services;

/// <summary>
/// Source-agnostic live-opportunity detail enricher. For each registered
/// <see cref="ILiveOppDetailExtractor"/> (BC Bid, Bids&amp;Tenders, …) it walks live
/// opps whose observation URL that extractor handles and that haven't been read
/// yet (DetailEnrichedAtUtc IS NULL), opens the detail page, and FILL-ONLY
/// persists the recovered Discipline (from commodity codes or the scraped
/// description), buyer contact, and documents. Every attempted opp is stamped
/// DetailEnrichedAtUtc so it is processed exactly once — never re-queued.
///
/// The detail URL comes from opportunities.OpportunityObservations.Url (populated
/// for every source), so adding a portal is one new extractor + a DI registration
/// — this job never changes.
/// </summary>
[DisallowConcurrentExecution]
internal sealed class LiveOppDetailEnrichmentJob : IJob
{
    private readonly IOptions<OpportunitiesWorkerOptions> _options;
    private readonly ILogger<LiveOppDetailEnrichmentJob> _logger;
    private readonly IEnumerable<ILiveOppDetailExtractor> _extractors;
    private readonly PlaywrightBrowserPool _browserPool;
    private readonly Kor.Opportunities.Data.Awards.IOpportunityInterestedFirmStore _interestStore;

    public LiveOppDetailEnrichmentJob(
        IOptions<OpportunitiesWorkerOptions> options,
        ILogger<LiveOppDetailEnrichmentJob> logger,
        IEnumerable<ILiveOppDetailExtractor> extractors,
        PlaywrightBrowserPool browserPool,
        Kor.Opportunities.Data.Awards.IOpportunityInterestedFirmStore interestStore)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _extractors = extractors ?? throw new ArgumentNullException(nameof(extractors));
        _browserPool = browserPool ?? throw new ArgumentNullException(nameof(browserPool));
        _interestStore = interestStore ?? throw new ArgumentNullException(nameof(interestStore));
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var opt = _options.Value;
        if (!opt.LiveOppDetailEnrichmentEnabled)
        {
            _logger.LogInformation("{Job}: disabled by configuration", nameof(LiveOppDetailEnrichmentJob));
            return;
        }

        var ct = context.CancellationToken;
        var batch = Math.Max(1, opt.LiveOppDetailEnrichmentBatchSize);
        var db = opt.OpportunitiesDb!;

        int totalProcessed = 0, totalDiscipline = 0, totalContact = 0, totalDocs = 0, totalFirms = 0, totalFail = 0;

        foreach (var extractor in _extractors)
        {
            ct.ThrowIfCancellationRequested();
            if (!extractor.IsAvailable)
            {
                _logger.LogInformation("{Job}: extractor {Src} unavailable; skipping", nameof(LiveOppDetailEnrichmentJob), extractor.Name);
                continue;
            }

            var targets = await LoadTargetsAsync(db, extractor.UrlHostLike, batch, ct).ConfigureAwait(false);
            if (targets.Count == 0) continue;

            _logger.LogInformation("{Job}: {Src} — {Count} opps", nameof(LiveOppDetailEnrichmentJob), extractor.Name, targets.Count);

            await using var ctxRef = await _browserPool.AcquireContextAsync(ct).ConfigureAwait(false);
            var page = await ctxRef.NewPageAsync().ConfigureAwait(false);
            if (extractor.RequiresLogin)
            {
                await extractor.LoginAsync(page, ct).ConfigureAwait(false);
            }

            foreach (var t in targets)
            {
                ct.ThrowIfCancellationRequested();
                totalProcessed++;
                LiveDetailResult? result = null;
                try
                {
                    result = await extractor.ExtractAsync(page, t.Url, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    totalFail++;
                    _logger.LogWarning(ex, "{Key}: {Src} detail extract failed; marking attempted", t.OpportunityKey, extractor.Name);
                }

                try
                {
                    var (d, c, docs) = await PersistAsync(db, t, result, extractor.Name, ct).ConfigureAwait(false);
                    totalDiscipline += d; totalContact += c; totalDocs += docs;

                    // Plan-holder / document-request firms (MERX DCC) go through
                    // the interested-firm store — idempotent upsert, same rail
                    // as APC interest and BcBid plan-takers.
                    if (result?.InterestedFirms is { Count: > 0 } firms)
                    {
                        foreach (var firm in firms)
                        {
                            await _interestStore.UpsertAsync(
                                t.Id, firm, resolvedCanonicalOrgId: null, resolvedKind: null,
                                sourcePortal: extractor.Name, sourcePostingUrl: t.Url,
                                expressedAtUtc: null, notes: "document-request list",
                                rawJson: null, ct).ConfigureAwait(false);
                            totalFirms++;
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    totalFail++;
                    _logger.LogWarning(ex, "{Key}: {Src} detail persist failed", t.OpportunityKey, extractor.Name);
                }
            }
        }

        var summary = $"processed={totalProcessed}; disciplineSet={totalDiscipline}; contactSet={totalContact}; docs={totalDocs}; interestedFirms={totalFirms}; failures={totalFail}";
        _logger.LogInformation("{Job}: {Summary}", nameof(LiveOppDetailEnrichmentJob), summary);
        context.Result = summary;
    }

    /// <summary>
    /// Which opportunities each run reads. Three rules, all from 2026-10-20 when the APC reader went live and read 1 of 37
    /// live postings in its first run while skipping the one KOR had grabbed:
    ///   1. A grabbed opportunity (status Pursuing, or any opportunity with a CRM pursuit) is read too, and FIRST: its
    ///      documents and contact are what the bid team needs. New-only (Status IN (0,1)) left Banff Centre unread.
    ///   2. A posting whose deadline has passed is not read: the batch was spent on closed tenders, soonest-closing first.
    ///   3. Then soonest-closing first, as before; an opportunity with no deadline (development applications) sorts with them.
    /// This is NOT the actionable pool (it includes owned opportunities on purpose), so it does not filter dismissal: doctrine
    /// D11 keeps that predicate in vw_ActionableOpportunities, and reading a dismissed posting's detail does no harm.
    /// </summary>
    internal const string TargetsSql = @"
SELECT TOP (@batch) o.Id, o.OpportunityKey, o.Name, obs.Url
FROM opportunities.Opportunities o
CROSS APPLY (
    SELECT TOP 1 x.Url
    FROM opportunities.OpportunityObservations x
    WHERE x.OpportunityId = o.Id AND x.Url IS NOT NULL
    ORDER BY x.IsActive DESC, x.IngestedAtUtc DESC
) obs
WHERE o.Status IN (0, 1, 4)
  AND o.DetailEnrichedAtUtc IS NULL
  AND ((CASE WHEN o.IsAdvanceNotice=1 THEN o.NoticeExpiryUtc ELSE o.SubmissionDeadlineUtc END) IS NULL
       OR (CASE WHEN o.IsAdvanceNotice=1 THEN o.NoticeExpiryUtc ELSE o.SubmissionDeadlineUtc END) > SYSDATETIMEOFFSET())
  AND obs.Url LIKE @host
ORDER BY CASE WHEN o.Status = 4 OR EXISTS (SELECT 1 FROM opportunities.CrmEngagements e WHERE e.OpportunityId = o.Id) THEN 0 ELSE 1 END,
         CASE WHEN o.IsAdvanceNotice=1 THEN o.NoticeExpiryUtc ELSE o.SubmissionDeadlineUtc END ASC;";

    private static async Task<IReadOnlyList<Target>> LoadTargetsAsync(string db, string hostLike, int batch, CancellationToken ct)
    {
        await using var con = new SqlConnection(db);
        await con.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand(TargetsSql, con) { CommandTimeout = 30 };
        cmd.Parameters.Add("@batch", SqlDbType.Int).Value = batch;
        cmd.Parameters.Add("@host", SqlDbType.NVarChar, 200).Value = hostLike;
        var list = new List<Target>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Target(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        }
        return list;
    }

    /// <summary>Fill-only persist (except APN expiry), optional DCC decision repair,
    /// idempotent docs + always-mark-attempted.</summary>
    private static async Task<(int discipline, int contact, int docs)> PersistAsync(
        string db, Target t, LiveDetailResult? result, string sourcePortal, CancellationToken ct, bool repair = false)
    {
        int discSet = 0, contactSet = 0, docsWritten = 0;
        await using var con = new SqlConnection(db);
        await con.OpenAsync(ct).ConfigureAwait(false);

        if (result is not null)
        {
            foreach (var command in BuildDecisionCommands(t.Id, t.OpportunityKey, result, sourcePortal, repair))
            {
                using (command)
                {
                    command.Connection = con;
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
            // Discipline from structured codes (BC Bid) or the scraped description (B&T).
            var discipline = DisciplineClassifier.Classify(result.CommodityCodes, t.Name, result.Description);
            if (discipline != OpportunityDiscipline.Unknown)
            {
                discSet += await ExecAsync(con,
                    "UPDATE opportunities.Opportunities SET Discipline=@v WHERE Id=@id AND Discipline=0",
                    ("@v", SqlDbType.Int, (int)discipline), ("@id", SqlDbType.BigInt, t.Id));
            }
            if (!string.IsNullOrWhiteSpace(result.ContactEmail))
            {
                contactSet += await ExecAsync(con,
                    "UPDATE opportunities.Opportunities SET BuyerContactEmail=@v WHERE Id=@id AND BuyerContactEmail IS NULL",
                    ("@v", SqlDbType.NVarChar, Trunc(result.ContactEmail, 255)), ("@id", SqlDbType.BigInt, t.Id));
            }
            if (!string.IsNullOrWhiteSpace(result.ContactName))
            {
                await ExecAsync(con,
                    "UPDATE opportunities.Opportunities SET BuyerContactName=@v WHERE Id=@id AND BuyerContactName IS NULL",
                    ("@v", SqlDbType.NVarChar, Trunc(result.ContactName, 120)), ("@id", SqlDbType.BigInt, t.Id));
            }
            if (!string.IsNullOrWhiteSpace(result.ContactPhone))
            {
                await ExecAsync(con,
                    "UPDATE opportunities.Opportunities SET BuyerContactPhone=@v WHERE Id=@id AND BuyerContactPhone IS NULL",
                    ("@v", SqlDbType.NVarChar, Trunc(result.ContactPhone, 40)), ("@id", SqlDbType.BigInt, t.Id));
            }
            foreach (var doc in result.Documents)
            {
                if (string.IsNullOrWhiteSpace(doc.Url)) continue;
                docsWritten += await ExecAsync(con, @"
INSERT INTO opportunities.OpportunityDocuments (OpportunityId, DocumentName, DocumentUrl, SourcePortal)
SELECT @id, @name, @url, @portal
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OpportunityDocuments
                  WHERE OpportunityId=@id AND DocumentUrl=@url)",
                    ("@id", SqlDbType.BigInt, t.Id),
                    ("@name", SqlDbType.NVarChar, Trunc(doc.Name, 400)),
                    ("@url", SqlDbType.NVarChar, Trunc(doc.Url, 1000)),
                    ("@portal", SqlDbType.NVarChar, sourcePortal));
            }
        }

        // Always mark attempted (success, no-data, or failure) — no opp re-queues.
        await ExecAsync(con,
            "UPDATE opportunities.Opportunities SET DetailEnrichedAtUtc=sysdatetimeoffset() WHERE Id=@id AND DetailEnrichedAtUtc IS NULL",
            ("@id", SqlDbType.BigInt, t.Id));

        return (discSet, contactSet, docsWritten);
    }

    // Builds the actual parameterized commands used above; tests can inspect them without a database.
    internal static IReadOnlyList<SqlCommand> BuildDecisionCommands(
        long id, string opportunityKey, LiveDetailResult result, string sourcePortal, bool repair = false)
    {
        if (sourcePortal != "MERXDCC" || !opportunityKey.StartsWith("MERXDCC-", StringComparison.Ordinal))
        {
            if (repair)
                throw new ArgumentException("Decision repair is restricted to MERXDCC rows.", nameof(opportunityKey));
            return Array.Empty<SqlCommand>();
        }

        var commands = new List<SqlCommand>();
        void Add(string sql, params (string Name, SqlDbType Type, object? Value)[] parameters)
        {
            var command = new SqlCommand(sql) { CommandTimeout = 30 };
            command.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
            foreach (var (name, type, value) in parameters)
                command.Parameters.Add(name, type).Value = value ?? DBNull.Value;
            commands.Add(command);
        }

        var description = Kor.Opportunities.Data.Ingestion.PostingText.ToPlain(result.Description);
        var fields = new[]
        {
            (Column: "EstimatedValueText", Value: result.EstimatedValueText, Limit: 200),
            (Column: "ProjectProvince", Value: result.ProjectProvince, Limit: 50),
            (Column: "DeliveryModel", Value: result.DeliveryModel, Limit: 100),
            (Column: "SecurityLevel", Value: result.SecurityLevel, Limit: 100),
            (Column: "ConsultantRoute", Value: result.ConsultantRoute, Limit: 40),
            (Column: "AnticipatedPostingText", Value: result.AnticipatedPostingText, Limit: 200),
        };
        if (repair)
        {
            // Repair replaces all ten decision fields, including null/false extractions.
            // Guard the write as well as the selector, so a mismatched id cannot repair another source.
            Add(@"
UPDATE opportunities.Opportunities
SET EstimatedValue=@value,
    EstimatedValueCurrency=CASE WHEN @value IS NOT NULL THEN 'CAD' ELSE EstimatedValueCurrency END,
    PostingDescription=@description,
    " + string.Join(",\n    ", fields.Select(f => f.Column + "=@" + f.Column)) + @",
    IsAdvanceNotice=@apn, NoticeExpiryUtc=@expiry,
    SubmissionDeadlineUtc=CASE WHEN @apn=1 THEN NULL ELSE SubmissionDeadlineUtc END
WHERE Id=@id AND OpportunityKey LIKE 'MERXDCC-%'",
                ("@value", SqlDbType.Decimal, result.EstimatedValue),
                ("@description", SqlDbType.NVarChar, description.Length == 0 ? null : description),
                ("@apn", SqlDbType.Bit, result.IsAdvanceNotice),
                ("@expiry", SqlDbType.DateTimeOffset, result.NoticeExpiryUtc));
            foreach (var (column, field, limit) in fields)
                commands[0].Parameters.Add("@" + column, SqlDbType.NVarChar, limit).Value =
                    string.IsNullOrWhiteSpace(field) ? DBNull.Value : Trunc(field, limit);
        }
        else
        {
            if (description.Length > 0)
                Add("UPDATE opportunities.Opportunities SET PostingDescription=@v WHERE Id=@id AND NULLIF(PostingDescription,'') IS NULL",
                    ("@v", SqlDbType.NVarChar, description));
            if (result.EstimatedValue is { } value)
                Add("UPDATE opportunities.Opportunities SET EstimatedValue=@v, EstimatedValueCurrency='CAD' WHERE Id=@id AND EstimatedValue IS NULL",
                    ("@v", SqlDbType.Decimal, value));
            foreach (var (column, field, limit) in fields)
                if (!string.IsNullOrWhiteSpace(field))
                    Add($"UPDATE opportunities.Opportunities SET {column}=@v WHERE Id=@id AND NULLIF({column},'') IS NULL",
                        ("@v", SqlDbType.NVarChar, Trunc(field, limit)));
            if (sourcePortal == "MERXDCC" && result.IsAdvanceNotice)
                // Fresh amended expiry wins; preserve the old expiry/deadline only when absent.
                Add(@"
UPDATE opportunities.Opportunities
SET NoticeExpiryUtc=COALESCE(@expiry,NoticeExpiryUtc,SubmissionDeadlineUtc),
    IsAdvanceNotice=1, SubmissionDeadlineUtc=NULL
WHERE Id=@id",
                    ("@expiry", SqlDbType.DateTimeOffset, result.NoticeExpiryUtc));
        }
        if (!(sourcePortal == "MERXDCC" && result.IsAdvanceNotice) && result.SubmissionDeadlineUtc is { } deadline)
            Add("UPDATE opportunities.Opportunities SET SubmissionDeadlineUtc=@v WHERE Id=@id AND SubmissionDeadlineUtc IS NULL AND IsAdvanceNotice=0",
                ("@v", SqlDbType.DateTimeOffset, deadline));
        return commands;
    }

    private static async Task<int> ExecAsync(SqlConnection con, string sql, params (string, SqlDbType, object)[] ps)
    {
        await using var cmd = new SqlCommand(sql, con) { CommandTimeout = 30 };
        foreach (var (n, ty, v) in ps) cmd.Parameters.Add(n, ty).Value = v;
        return await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s.Substring(0, n);

    internal const string DccBackfillTargetsSql = @"
SELECT o.Id, o.OpportunityKey, o.Name, obs.Url
FROM opportunities.Opportunities o
OUTER APPLY (
    SELECT TOP 1 x.Url FROM opportunities.OpportunityObservations x
    WHERE x.OpportunityId=o.Id AND x.Url LIKE '%merx.com%'
    ORDER BY x.IsActive DESC, x.IngestedAtUtc DESC
) obs
WHERE o.OpportunityKey LIKE 'MERXDCC-%'
ORDER BY o.Id;";

    /// <summary>Explicit one-off replay. Never used by the nightly selector.</summary>
    internal static async Task<int> BackfillDccAsync(string db, CancellationToken ct, bool repair = false)
    {
        var targets = new List<Target>();
        await using (var con = new SqlConnection(db))
        {
            await con.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new SqlCommand(DccBackfillTargetsSql, con) { CommandTimeout = 60 };
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                targets.Add(new Target(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? "" : reader.GetString(3)));
        }
        await using var pool = new PlaywrightBrowserPool(Microsoft.Extensions.Logging.Abstractions.NullLogger<PlaywrightBrowserPool>.Instance);
        await using var browserContext = await pool.AcquireContextAsync(ct).ConfigureAwait(false);
        var page = await browserContext.NewPageAsync().ConfigureAwait(false);
        var extractor = new MerxDccLiveDetailExtractor(new MerxCredentials(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MerxDccLiveDetailExtractor>.Instance);
        var failed = 0;
        foreach (var target in targets)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await ExtractDccBackfillAsync(extractor, page, target.Url, ct).ConfigureAwait(false);
                await PersistAsync(db, target, result, "MERXDCC", ct, repair).ConfigureAwait(false);
                Console.WriteLine($"{target.OpportunityKey}: updated");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                // Do not print exception messages: SQL errors can contain connection details.
                Console.Error.WriteLine($"{target.OpportunityKey}: failed ({ex.GetType().Name})");
            }
            await Task.Delay(300, ct).ConfigureAwait(false);
        }
        Console.WriteLine($"DCC backfill: selected={targets.Count}; succeeded={targets.Count - failed}; failed={failed}");
        return failed == 0 ? 0 : 1;
    }

    // Same navigation, read-more expansion and parser as nightly enrichment. Anonymous
    // extraction suffices for decision fields; document/plan-holder tabs are not repaired.
    internal static async Task<LiveDetailResult> ExtractDccBackfillAsync(
        MerxDccLiveDetailExtractor extractor, Microsoft.Playwright.IPage page, string url, CancellationToken ct)
    {
        var result = await extractor.ExtractAsync(page, url, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(result?.Description))
            throw new InvalidOperationException("No MERX description (possibly a login/error page).");
        return result;
    }

    private sealed record Target(long Id, string OpportunityKey, string Name, string Url);
}

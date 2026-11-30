#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Opportunities.Core.Deltek;
using Kor.Opportunities.Data.Crm;
using Kor.Opportunities.Worker.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace Kor.Opportunities.Worker.Services;

/// <summary>
/// Keeps opportunities.BdStaff (the BD owner-identity directory, plan D2)
/// current from the authoritative Deltek employee list (EMMain, active by
/// EMCompany.Status 'A'). Passes:
///   1. Register every active employee's email as a routable identity (so a
///      grabbed pursuit's UPN owner carries a DisplayName and self-routes).
///   1b. Set IsActive = 0 on every 'deltek:emmain' row whose person is no longer
///      in the active read (DeactivateLeaversAsync, board row 2462).
///   2. Bridge a legacy first-name owner ("Conor", "Jim") to a mailbox ONLY on
///      an unambiguous single first-name match — never a guess; ambiguous or
///      unmatched names are left unrouted and logged.
/// Read-only against Deltek; writes only the small BdStaff table. Safe no-op
/// when Deltek is unavailable (the directory keeps its last-synced rows).
/// </summary>
[DisallowConcurrentExecution]
public sealed class BdStaffDirectorySyncJob : IJob
{
    private readonly IKorStaffDirectoryAccessor _accessor;
    private readonly IBdStaffDirectory _directory;
    private readonly IOptions<OpportunitiesWorkerOptions> _options;
    private readonly ILogger<BdStaffDirectorySyncJob> _logger;

    public BdStaffDirectorySyncJob(
        IKorStaffDirectoryAccessor accessor,
        IBdStaffDirectory directory,
        IOptions<OpportunitiesWorkerOptions> options,
        ILogger<BdStaffDirectorySyncJob> logger)
    {
        _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var opt = _options.Value;
        if (!opt.BdStaffDirectorySyncEnabled)
        {
            _logger.LogDebug("{Job} skipped: disabled.", nameof(BdStaffDirectorySyncJob));
            return;
        }

        if (_accessor is NullKorStaffDirectoryAccessor)
        {
            _logger.LogDebug("{Job} skipped: Deltek access unavailable.", nameof(BdStaffDirectorySyncJob));
            return;
        }

        var ct = context.CancellationToken;
        var sw = Stopwatch.StartNew();

        IReadOnlyList<DeltekStaffRow> staff;
        try
        {
            staff = await _accessor.GetActiveStaffAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Job}: EMMain read failed; directory left as-is.", nameof(BdStaffDirectorySyncJob));
            return;
        }

        // Pass 1: every employee email is a routable identity.
        var registered = 0;
        foreach (var s in staff)
        {
            ct.ThrowIfCancellationRequested();
            var email = s.Email.Trim();
            var display = $"{s.FirstName} {s.LastName}".Trim();
            try
            {
                await _directory.UpsertAsync(email, email, string.IsNullOrWhiteSpace(display) ? null : display,
                    isActive: true, source: EmMainSource, ct).ConfigureAwait(false);
                registered++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "{Job}: upsert failed for {Email}.", nameof(BdStaffDirectorySyncJob), email);
            }
        }

        var deactivated = await DeactivateLeaversAsync(staff, ct).ConfigureAwait(false);

        // Pass 2: bridge legacy first-name owners on an UNAMBIGUOUS match only.
        // Group active staff by first name; a name owned by exactly one employee
        // fills that name's unrouted directory row. >1 employee → ambiguous, skip.
        var byFirstName = staff
            .Where(s => !string.IsNullOrWhiteSpace(s.FirstName))
            .GroupBy(s => s.FirstName!.Trim(), StringComparer.OrdinalIgnoreCase);

        var bridged = 0;
        var ambiguous = 0;
        foreach (var group in byFirstName)
        {
            ct.ThrowIfCancellationRequested();
            var emails = group.Select(g => g.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (emails.Count != 1)
            {
                ambiguous++;
                _logger.LogInformation(
                    "{Job}: first name '{Name}' maps to {Count} employees — left unrouted (no guess).",
                    nameof(BdStaffDirectorySyncJob), group.Key, emails.Count);
                continue;
            }

            var winner = group.First();
            var display = $"{winner.FirstName} {winner.LastName}".Trim();
            try
            {
                if (await _directory.FillMailboxIfEmptyAsync(group.Key, emails[0],
                        string.IsNullOrWhiteSpace(display) ? null : display,
                        "deltek:firstname-match", ct).ConfigureAwait(false))
                {
                    bridged++;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "{Job}: first-name fill failed for {Name}.", nameof(BdStaffDirectorySyncJob), group.Key);
            }
        }

        // Pass 3: surface owners STILL unrouted after the sync so they can be
        // given a manual mailbox (config override or a BdStaff edit) — e.g. a
        // nickname ("Jim" is John Markulin in Deltek) or an ambiguous first name
        // ("John" maps to three employees). Never guessed here.
        try
        {
            var pending = (await _directory.GetAllAsync(ct).ConfigureAwait(false))
                .Where(s => string.IsNullOrWhiteSpace(s.Mailbox))
                .Select(s => s.StaffKey)
                .ToList();
            if (pending.Count > 0)
            {
                _logger.LogInformation(
                    "{Job}: {Count} owner(s) still unrouted after sync (need a manual mailbox): {Keys}.",
                    nameof(BdStaffDirectorySyncJob), pending.Count, string.Join(", ", pending));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "{Job}: unrouted-summary pass failed (non-fatal).", nameof(BdStaffDirectorySyncJob));
        }

        _logger.LogInformation(
            "{Job}: staff={Staff} registered={Registered} deactivated={Deactivated} firstNameBridged={Bridged} ambiguousNames={Ambiguous} elapsedMs={Ms}.",
            nameof(BdStaffDirectorySyncJob), staff.Count, registered, deactivated, bridged, ambiguous, sw.ElapsedMilliseconds);
    }

    /// <summary>The Source this job writes in pass 1, and the only Source it may deactivate.</summary>
    internal const string EmMainSource = "deltek:emmain";

    /// <summary>
    /// Board row 2462 (29 Nov 2026): a person who has left is no longer in the active read, and
    /// nothing used to mark their row, so the directory kept every leaver active and addressable.
    /// After a SUCCESSFUL, NON-EMPTY active read, every ACTIVE 'deltek:emmain' row whose StaffKey
    /// and Mailbox are both absent from today's active emails is set IsActive = 0. Pass 1's upsert
    /// sets it back to 1 if the person returns.
    /// Never touched: a row with any other Source ('ian-verified', 'deltek:firstname-match', seeds),
    /// and anybody at all when the read came back empty (an empty list is a broken read, not a firm
    /// with no staff) - a failed read never reaches here, Execute returns first.
    /// Returns how many rows were deactivated.
    /// </summary>
    private async Task<int> DeactivateLeaversAsync(IReadOnlyList<DeltekStaffRow> staff, CancellationToken ct)
    {
        var activeEmails = new HashSet<string>(
            staff.Select(s => (s.Email ?? string.Empty).Trim()).Where(e => e.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        if (activeEmails.Count == 0)
        {
            _logger.LogWarning(
                "{Job}: the active-staff read returned nobody; no directory row deactivated.",
                nameof(BdStaffDirectorySyncJob));
            return 0;
        }

        IReadOnlyList<BdStaffRow> rows;
        try
        {
            rows = await _directory.GetAllAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Job}: directory read failed; no row deactivated.", nameof(BdStaffDirectorySyncJob));
            return 0;
        }

        var leavers = rows
            .Where(r => r.IsActive
                && string.Equals((r.Source ?? string.Empty).Trim(), EmMainSource, StringComparison.OrdinalIgnoreCase)
                && !activeEmails.Contains(r.StaffKey.Trim())
                && !activeEmails.Contains((r.Mailbox ?? string.Empty).Trim()))
            .Select(r => r.StaffKey)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var done = new List<string>();
        foreach (var key in leavers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await _directory.DeactivateAsync(key, EmMainSource, ct).ConfigureAwait(false)) done.Add(key);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "{Job}: deactivate failed for {Key}.", nameof(BdStaffDirectorySyncJob), key);
            }
        }

        if (done.Count > 0)
        {
            _logger.LogInformation(
                "{Job}: deactivated {Count} directory row(s) no longer active in Deltek (EMCompany.Status): {Keys}.",
                nameof(BdStaffDirectorySyncJob), done.Count, string.Join(", ", done));
        }
        else
        {
            _logger.LogInformation("{Job}: deactivated 0 directory rows.", nameof(BdStaffDirectorySyncJob));
        }

        return done.Count;
    }
}

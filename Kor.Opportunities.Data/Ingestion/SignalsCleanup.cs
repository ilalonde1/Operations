using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;

namespace Kor.Opportunities.Data.Ingestion;

/// <summary>Operator-run, reversible cleanup using the exact intake rules.
/// Help and invalid arguments return before a store/connection is constructed.</summary>
public static class SignalsCleanup
{
    public const string Actor = "signals-cleanup";

    public static Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct)
        => RunAsync(args, output, error, db => new SqlSignalsCleanupStore(db), ct);

    internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error,
        Func<string, ISignalsCleanupStore> createStore, CancellationToken ct)
    {
        if (args.Length == 1 && args[0] == "--help")
        {
            WriteHelp(output);
            return 0;
        }
        string? db = null;
        var apply = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--apply" && !apply) apply = true;
            else if (args[i] == "--db" && db is null && i + 1 < args.Length
                     && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) db = args[++i];
            else
            {
                WriteHelp(error);
                return 2;
            }
        }
        if (string.IsNullOrWhiteSpace(db))
        {
            WriteHelp(error);
            return 2;
        }

        try
        {
            var store = createStore(db);
            var rows = await store.ReadUndismissedAsync(ct).ConfigureAwait(false);
            output.WriteLine(apply ? "APPLY: signals cleanup" : "DRY RUN: signals cleanup (no writes)");
            var keep = 0;
            var refuse = 0;
            var dismissed = 0;
            var changed = 0;
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var decision = Evaluate(row);
                var sources = string.Join(", ", row.Observations.Select(o => o.SourceName).Distinct());
                if (decision.Keep)
                {
                    keep++;
                    output.WriteLine($"KEEP {row.Id} | {OneLine(sources)} | {OneLine(row.Title)} | {decision.Reason}");
                    continue;
                }

                refuse++;
                var action = "WOULD DISMISS";
                if (apply)
                {
                    if (await store.TryDismissAsync(row, decision.Reason, ct).ConfigureAwait(false))
                    {
                        dismissed++;
                        action = "DISMISSED";
                    }
                    else
                    {
                        changed++;
                        action = "SKIP CHANGED";
                    }
                }
                output.WriteLine($"{action} {row.Id} | {OneLine(sources)} | {OneLine(row.Title)} | {decision.Reason}");
            }
            output.WriteLine($"Total={rows.Count}; keep={keep}; would-dismiss={refuse}; dismissed={dismissed}; changed={changed}.");
            return changed == 0 ? 0 : 3;
        }
        catch (Exception ex)
        {
            // A connection-string error can contain credentials: never echo
            // arguments, connection strings, SQL exception messages or stacks.
            error.WriteLine($"Signals cleanup failed ({ex.GetType().Name}). Earlier DISMISSED rows, if any, remain dismissed; rerun to continue.");
            return 1;
        }
    }

    internal static (bool Keep, string Reason) Evaluate(SignalsCleanupRow row)
    {
        // Match the lifecycle guard in dry-run output too. Apply rechecks this
        // in SQL along with RowVersion in case an owner grabs it after the read.
        if (row.Status != OpportunityStatus.New || row.OwnerStaffId is not null)
            return (true, "outside dismissal pool: only unowned New opportunities can be dismissed");

        // A merged/cross-posted opportunity can have a genuine posting elsewhere.
        // A source-specific cleanup must not dismiss that canonical opportunity.
        if (row.Observations.Count == 0 || row.Observations.Any(o => !IsTarget(o.SourceName)))
            return (true, "outside cleanup scope: missing or additional source membership");
        var decisions = row.Observations.Select(o => StructuralRelevanceGate.EvaluateForSource(
            o.SourceName, o.Title, o.Description, o.Buyer)).ToArray();
        if (decisions.Any(d => d.Keep)) return (true, "passes intake rules for at least one source");
        var reason = string.Join("; ", decisions.Select(d => d.RejectReason).Distinct());
        return (false, reason.Length <= 1000 ? reason : reason[..1000]);
    }

    private static bool IsTarget(string name) =>
        string.Equals(name, StructuralRelevanceGate.BcGovNewsSource, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, StructuralRelevanceGate.BdAlertsSource, StringComparison.OrdinalIgnoreCase);

    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

    private static void WriteHelp(TextWriter output)
    {
        output.WriteLine("Usage: Kor.Opportunities.Worker signals-cleanup --db <connection-string> [--apply]");
        output.WriteLine("Dry run by default: prints every KEEP / WOULD DISMISS and counts for undismissed BCGovNewsRss and BdAlertsMailbox opportunities.");
        output.WriteLine("--apply uses the audited lifecycle dismissal for unowned New opportunities: DismissedBy='signals-cleanup', DismissedReason names the intake rule. Never deletes.");
        output.WriteLine("Records OppDismiss in OpportunityAssignmentLog and stamps dismissal/update metadata; restore through SqlPursuitLifecycleStore.RestoreOpportunityAsync (audited OppRestore).");
        output.WriteLine("Uses the latest observation per source; preserves rows also held by other sources. Concurrent changes or lifecycle conflicts are skipped (exit 3).");
        output.WriteLine("Undo: review IDs with DismissedBy='signals-cleanup' and use that existing lifecycle restore; do not clear fields directly.");
    }
}

internal sealed record SignalsCleanupObservation(long Id, string SourceName, string Title, string? Description, string? Buyer);
internal sealed record SignalsCleanupRow(long Id, string Title, byte[] RowVersion, IReadOnlyList<SignalsCleanupObservation> Observations,
    OpportunityStatus Status = OpportunityStatus.New, string? OwnerStaffId = null);

internal interface ISignalsCleanupStore
{
    Task<IReadOnlyList<SignalsCleanupRow>> ReadUndismissedAsync(CancellationToken ct);
    Task<bool> TryDismissAsync(SignalsCleanupRow row, string reason, CancellationToken ct);
}

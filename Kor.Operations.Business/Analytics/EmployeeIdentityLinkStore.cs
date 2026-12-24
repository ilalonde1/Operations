#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// D29 (Codex 20 Dec; Ian 20 Dec #157824 "Approved list, names only suggest"): the earlier-ID -> current-ID pairs
    /// Ian has approved, from KorTransmittals dbo.EmployeeIdentityLink (migration 015). Read-only. When the table is
    /// not there yet, no pair is applied and <see cref="Result.Status"/> says so. Used by the app's Performance Summary and by the MCP server's get_employee_performance, so /ask grades the same people.
    /// </summary>
    public sealed class EmployeeIdentityLinkStore
    {
        /// <param name="ListUnread">The list exists or should, but could not be read: the grades may miss a person's earlier
        /// hours, so they are shown with a warning and never saved over the quarter's saved ones (second review 21 Dec).</param>
        /// <param name="ListAbsent">D29 (third review, 23 Dec): there is no list to read (the table is not set up, or the app has no
        /// connection to it). Not the same as an empty list that was read: grades built without the list are shown, never saved.</param>
        public sealed record Result(IReadOnlyDictionary<string, string> Links, string Status, bool ListUnread = false, bool ListAbsent = false)
        {
            /// <summary>True only when the list itself was read (it may be empty).</summary>
            public bool WasRead => !ListUnread && !ListAbsent;
        }

        private readonly string _cs;

        public EmployeeIdentityLinkStore(string connectionString)
            => _cs = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

        public Task<Result> LoadAsync(CancellationToken ct) => LoadAsync(async token =>
        {
            var pairs = new List<(string, string)>();
            await using var cn = new SqlConnection(_cs);
            await cn.OpenAsync(token).ConfigureAwait(false);
            await using var cmd = new SqlCommand(
                "SELECT OldEmployeeId, CurrentEmployeeId FROM dbo.EmployeeIdentityLink", cn) { CommandTimeout = 30 };
            await using var r = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await r.ReadAsync(token).ConfigureAwait(false))
                pairs.Add((r.GetString(0).Trim(), r.GetString(1).Trim()));
            return pairs;
        }, ct);

        /// <summary>The list from a read of its pairs: the one place that tells a list that was read (empty or not) from one
        /// that is not there (SQL error 208, invalid object name: migration 015 not applied). Any other failure is the caller's.</summary>
        public static async Task<Result> LoadAsync(Func<CancellationToken, Task<IReadOnlyList<(string Old, string Current)>>> read, CancellationToken ct)
        {
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var (old, current) in await read(ct).ConfigureAwait(false))
                    links[old] = current;
                var resolved = Resolve(links);
                var refused = links.Count - resolved.Count;
                return new Result(resolved, (resolved.Count == 0 ? "No earlier Deltek IDs are approved to combine." : $"{resolved.Count} approved earlier-ID link(s) applied.")
                    + (refused == 0 ? "" : $" {refused} approved pairs run in a circle and are not applied."));
            }
            catch (SqlException ex) when (AbsentAt(ex.Number) is not null)
            {
                return AbsentAt(ex.Number)!;
            }
        }

        /// <summary>What a SQL error number says of the list: 208 (invalid object name) is a list that is not there, migration 015 not
        /// applied. Null for any other error: the list may be there and was not read.</summary>
        public static Result? AbsentAt(int sqlErrorNumber) => sqlErrorNumber != 208 ? null
            : new Result(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), "The approved-ID list is not set up yet, so every Deltek ID is graded on its own.", ListAbsent: true);

        /// <summary>3-4b (third review, 23 Dec): each earlier ID mapped to the person's CURRENT ID, a chain (A to B, B to C) followed to its
        /// end; it stopped after one step, so A's hours stood under B, which is graded as nobody. A pair that leads into a circle has no
        /// current ID and is left out.</summary>
        public static IReadOnlyDictionary<string, string> Resolve(IReadOnlyDictionary<string, string> links)
        {
            var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (old, first) in links)
            {
                var end = first;
                var steps = 0;
                while (steps <= links.Count && links.TryGetValue(end, out var next)) { end = next; steps++; }
                if (steps <= links.Count) resolved[old] = end;
            }
            return resolved;
        }

        /// <summary>The list, or why there is none, in words fit to show. Never throws except on cancel; <paramref name="onError"/>
        /// gets a failed read, to log.</summary>
        public static async Task<Result> LoadOrExplainAsync(string? connectionString, Action<Exception> onError, CancellationToken ct)
        {
            var empty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(connectionString))
                return new Result(empty, "The approved-ID list cannot be read (the app has no connection to it), so every Deltek ID is graded on its own.", ListAbsent: true);
            try { return await new EmployeeIdentityLinkStore(connectionString).LoadAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                onError(ex);
                return new Result(empty, "The approved-ID list could not be read, so every Deltek ID is graded on its own.", ListUnread: true);
            }
        }
    }
}

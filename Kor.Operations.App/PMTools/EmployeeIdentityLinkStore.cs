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
    /// not there yet, no pair is applied and <see cref="Result.Status"/> says so.
    /// </summary>
    internal sealed class EmployeeIdentityLinkStore
    {
        /// <param name="ListUnread">The list exists or should, but could not be read: the grades may miss a person's earlier
        /// hours, so they are shown with a warning and never saved over the quarter's saved ones (second review 21 Dec).</param>
        internal sealed record Result(IReadOnlyDictionary<string, string> Links, string Status, bool ListUnread = false);

        private readonly string _cs;

        internal EmployeeIdentityLinkStore(string connectionString)
            => _cs = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

        internal async Task<Result> LoadAsync(CancellationToken ct)
        {
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                await using var cn = new SqlConnection(_cs);
                await cn.OpenAsync(ct).ConfigureAwait(false);
                await using var cmd = new SqlCommand(
                    "SELECT OldEmployeeId, CurrentEmployeeId FROM dbo.EmployeeIdentityLink", cn) { CommandTimeout = 30 };
                await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                    links[r.GetString(0).Trim()] = r.GetString(1).Trim();
                return new Result(links, links.Count == 0 ? "No earlier Deltek IDs are approved to combine." : $"{links.Count} approved earlier-ID link(s) applied.");
            }
            catch (SqlException ex) when (ex.Number == 208) // invalid object name: migration 015 not applied
            {
                return new Result(links, "The approved-ID list is not set up yet (KorTransmittals migration 015), so every Deltek ID is graded on its own.");
            }
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Kor.Operations.PMTools
{
    /// <summary>A job's name, PM and drafting manager from its Deltek master row.</summary>
    internal sealed record JobNames(string Name, string Pm, string DraftingManager);

    /// <summary>
    /// Adversarial round 1, 22: the meeting's prioritised jobs that the grid does not hold (the hot-list scope, or a job no
    /// longer active) showed their number as the name and no PM, though Deltek has both. The window hands the missing job
    /// numbers here; each is read once and kept while the window is open. A failed read is said (<see cref="Error"/>) and
    /// not repeated until <see cref="TryAgain"/> (the next reload). Call from the UI thread.
    /// </summary>
    internal sealed class MeetingJobNames
    {
        private readonly Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, JobNames>>> _read;
        private readonly Dictionary<string, JobNames?> _known = new(StringComparer.OrdinalIgnoreCase);   // null: Deltek has no such job
        private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

        internal MeetingJobNames(Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, JobNames>>> read)
            => _read = read ?? throw new ArgumentNullException(nameof(read));

        /// <summary>Set while names are missing because the read failed; null otherwise.</summary>
        internal string? Error { get; private set; }

        /// <summary>True while a read is on its way.</summary>
        internal bool Reading => _reads > 0;
        private int _reads;

        internal (string? Name, string? Pm, string? DraftingManager) For(string wbs1)
            => _known.TryGetValue(wbs1, out var n) && n is not null ? (n.Name, n.Pm, n.DraftingManager) : (null, null, null);

        /// <summary>Forget which jobs a failed read left out, so the next <see cref="ReadAsync"/> asks for them again.</summary>
        internal void TryAgain() => _asked.IntersectWith(_known.Keys);

        /// <summary>Reads the jobs not asked for yet. True when there is something new to show (names, or the failure).</summary>
        internal async Task<bool> ReadAsync(IEnumerable<string> wbs1s, CancellationToken ct)
        {
            var wanted = wbs1s.Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
            var missing = wanted.Where(_asked.Add).ToList();
            if (missing.Count == 0)
            {
                // A failure is over when every job still wanted is known: the others are in the grid now, or in no meeting shown.
                if (Error is null || !wanted.All(_known.ContainsKey)) return false;
                Error = null;
                return true;
            }
            _reads++;
            try
            {
                var read = await _read(missing, ct).ConfigureAwait(true);
                foreach (var w in missing) _known[w] = read.TryGetValue(w, out var n) ? n : null;
                if (wanted.All(_known.ContainsKey)) Error = null;
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _asked.ExceptWith(missing);
                return false;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Workload Meeting: names of {Count} jobs outside the grid could not be read.", missing.Count);
                Error = $"The names and PMs of {missing.Count} job{(missing.Count == 1 ? "" : "s")} outside the project list could not be read from Deltek ({ex.Message}). Press Refresh to try again.";
                return true;
            }
            finally
            {
                _reads--;
            }
        }
    }
}

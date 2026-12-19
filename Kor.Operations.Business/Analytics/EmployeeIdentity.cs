#nullable enable
namespace Kor.Operations.PMTools;

/// <summary>One Deltek employee ID (EMMain + EMCompany), as read for the identity rule.</summary>
public sealed record DeltekEmployeeId(string EmployeeId, string FirstName, string LastName, bool IsActive);

/// <summary>
/// One person can hold more than one Deltek employee ID: a partner who becomes an employee is closed on the
/// old ID and opened on a new one. Read 18 Dec 2026: Mark Bakhtavar P0011 (terminated 31 Jul 2026, 15,729.5 h)
/// and E0062 (hired 3 Aug 2026); Jeremy Atkinson P0015 (terminated 30 Jun 2025, 15,434.5 h) and C0062 (hired
/// Apr 2026). Employee Summary kept only active IDs, so it showed Mark with 0.4 years and 787.5 hours (Jim,
/// 18 Dec: "the fact that Mark is second behind JM tells me that this is not right"; board row 10364).
///
/// The rule: an inactive ID is folded into an active ID when both carry the same first and last name (trimmed,
/// case ignored) and that name has exactly ONE active ID. Nothing else is folded:
///  - a name with no active ID is a leaver, left out as before;
///  - a name with two or more active IDs is ambiguous, so none of its IDs are folded;
///  - a blank first or last name never matches.
/// It does NOT catch one person whose name is spelled differently on the two IDs (a married name, a nickname):
/// those stay two rows, as today.
/// </summary>
public static class EmployeeIdentity
{
    /// <summary>Inactive ID -> the active ID it belongs to. IDs not in the map stand for themselves.</summary>
    public static IReadOnlyDictionary<string, string> BuildAliasMap(IEnumerable<DeltekEmployeeId> ids)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byName = ids
            .Where(i => !string.IsNullOrWhiteSpace(i.EmployeeId)
                     && !string.IsNullOrWhiteSpace(i.FirstName)
                     && !string.IsNullOrWhiteSpace(i.LastName))
            .GroupBy(i => (i.FirstName.Trim().ToUpperInvariant(), i.LastName.Trim().ToUpperInvariant()));

        foreach (var person in byName)
        {
            // One ID may come back once per company row; an ID counts as active if any of its rows is.
            var perId = person
                .GroupBy(i => i.EmployeeId.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => (Id: g.Key, Active: g.Any(i => i.IsActive)))
                .ToList();
            var active = perId.Where(p => p.Active).ToList();
            if (active.Count != 1) continue;
            foreach (var old in perId.Where(p => !p.Active))
                map[old.Id] = active[0].Id;
        }
        return map;
    }
}

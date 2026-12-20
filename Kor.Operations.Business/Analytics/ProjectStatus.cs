#nullable enable

namespace Kor.Operations.PMTools;

/// <summary>
/// A Deltek project status read one way everywhere (review 5786, 20 Dec: four copies of this check - the Historical
/// screen's Active/Closed filter, the YoY Trend's Fee Active, the peer-budget pool and the financials loader).
/// </summary>
public static class ProjectStatus
{
    /// <summary>Active in Deltek: status A or ACTIVE, trimmed, any case. Everything else (I, D, blank) is not active.</summary>
    public static bool IsActive(string? status)
    {
        var s = (status ?? "").Trim();
        return s.Equals("A", StringComparison.OrdinalIgnoreCase) || s.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase);
    }
}

#nullable enable

namespace Kor.Operations.PMTools;

/// <summary>
/// A Deltek project status read one way everywhere (review 5786, 20 Dec: four copies of this check - the Historical
/// screen's Active/Closed filter, the YoY Trend's Fee Active, the peer-budget pool and the financials loader).
/// </summary>
public static class ProjectStatus
{
    /// <summary>Active in Deltek: status A or ACTIVE, trimmed, any case. Everything else (I, D, blank) is not active, and the estimating
    /// and accuracy figures take it as closed: an assumption, said on screen (FinancialCaveats.NotActiveCountsAsClosed; 3-17).</summary>
    public static bool IsActive(string? status)
    {
        var s = (status ?? "").Trim();
        return s.Equals("A", StringComparison.OrdinalIgnoreCase) || s.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deltek's status code in words, as its project table defines them: A Active, I Inactive, D Dormant (Vantagepoint
    /// help, Project Table Formats). A code that is none of these is shown as it is, not guessed.</summary>
    public static string InWords(string? status)
    {
        var s = (status ?? "").Trim();
        return IsActive(s) ? "Active"
            : s.Equals("I", StringComparison.OrdinalIgnoreCase) ? "Inactive"
            : s.Equals("D", StringComparison.OrdinalIgnoreCase) ? "Dormant"
            : s;
    }
}

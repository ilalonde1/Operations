#nullable enable

namespace Kor.Operations.Core;

/// <summary>
/// Where the FileSync report moves write their monthly lists, and where PM Tools → Inspections reads them.
/// One contract for the writer (MoveReportsToEor, MoveReportsToToSend) and the reader (the app), so the
/// folder is set in one place: the <see cref="KnobName"/> knob of the <see cref="WriterJobName"/> job in
/// FileSync.JobKnobs, else <see cref="DefaultFolder"/> (review D12, 27 Nov 2026).
/// </summary>
public static class ReportListsLocation
{
    /// <summary>The folder when no knob is set.</summary>
    public const string DefaultFolder = @"\\KOR-FS01\Projects\Reporting\Number Of Reports";

    /// <summary>The FileSync job whose monthly reports lists the Inspections page counts.</summary>
    public const string WriterJobName = "MoveReportsToEor";

    /// <summary>The FileSync.JobKnobs knob that moves the folder.</summary>
    public const string KnobName = "AuditLogDir";

    /// <summary>The configured folder when <paramref name="knobValue"/> is set, else <see cref="DefaultFolder"/>.</summary>
    public static string Resolve(string? knobValue)
        => string.IsNullOrWhiteSpace(knobValue) ? DefaultFolder : knobValue.Trim();
}

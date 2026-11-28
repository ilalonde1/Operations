#nullable enable
namespace Kor.Operations.FileSync.Service.Jobs.MoveReportsToEor;

// Knob-driven config for the EOR mover. Defaults match Move_Reports_To_EOR.ps1
// so a freshly-seeded job works without rows in FileSync.JobKnobs.
internal sealed record MoveReportsToEorOptions(
    string EorRootRelativePath,
    string EorCsvFileName,
    string ProjectFolderRegex,
    string ReportsSubfolderName,
    string CatchAllFolderName,
    string ArchivedFolderName,
    string AuditLogDir,
    string SenderAddress,
    string GlobalCc,
    string CatchAllReportTo,
    string ShadowOutputDir)
{
    public const string DefaultEorRootRelativePath = "_FIELD REVIEWS TO INITIAL";
    public const string DefaultEorCsvFileName = "EOR.csv";
    public const string DefaultProjectFolderRegex = @"^[0-9]{5}-[0-9]{2}";
    public const string DefaultReportsSubfolderName = "Reports";
    public const string DefaultCatchAllFolderName = "CatchAll";
    public const string DefaultArchivedFolderName = "_Archived";
    // One folder for the writer and the app's reader (Kor.Operations.Core.ReportListsLocation, review D12).
    public const string DefaultAuditLogDir = Kor.Operations.Core.ReportListsLocation.DefaultFolder;
    public const string DefaultSenderAddress = "ilalonde@korstructural.com";
    public const string DefaultGlobalCc = "ilalonde@korstructural.com";
    // Who fixes EOR.csv. Gets one mail per run listing every project whose
    // reports went to CatchAll and why; same inbox the 5th-of-month summary
    // already goes to.
    public const string DefaultCatchAllReportTo = "admin@korstructural.com";

    public static string DefaultShadowOutputDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "KorOperations", "FileSync", "shadow", "MoveReportsToEor");

    public static MoveReportsToEorOptions FromKnobs(IReadOnlyDictionary<string, string?> knobs)
    {
        string Get(string key, string fallback)
            => knobs.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v! : fallback;

        return new MoveReportsToEorOptions(
            EorRootRelativePath: Get("EorRootRelativePath", DefaultEorRootRelativePath),
            EorCsvFileName: Get("EorCsvFileName", DefaultEorCsvFileName),
            ProjectFolderRegex: Get("ProjectFolderRegex", DefaultProjectFolderRegex),
            ReportsSubfolderName: Get("ReportsSubfolderName", DefaultReportsSubfolderName),
            CatchAllFolderName: Get("CatchAllFolderName", DefaultCatchAllFolderName),
            ArchivedFolderName: Get("ArchivedFolderName", DefaultArchivedFolderName),
            AuditLogDir: Get(Kor.Operations.Core.ReportListsLocation.KnobName, DefaultAuditLogDir),
            SenderAddress: Get("SenderAddress", DefaultSenderAddress),
            GlobalCc: Get("GlobalCc", DefaultGlobalCc),
            CatchAllReportTo: Get("CatchAllReportTo", DefaultCatchAllReportTo),
            ShadowOutputDir: Get("ShadowOutputDir", DefaultShadowOutputDir));
    }
}

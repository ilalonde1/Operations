#nullable enable
using Kor.Operations.FileSync.Service.Jobs.Shared;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// Resolved per-run from FileSync.JobKnobs, the same way WeeklyPmDeadlinesOptions and
// KorMapSyncOptions are. Anything missing in the DB falls back to these defaults, so the job
// runs on its FileSync.Jobs row alone.
//
// Tunables only. The Deltek login is FileSyncOptions.DeltekUser / DeltekPassword (env vars on
// KOR-APP01), the one KorMapSync already uses.
internal sealed record WorkloadFridayReminderOptions(
    string SenderAddress,
    string Subject,
    string GlobalCc,
    string ShadowOutputDir,
    string DeltekDsn,
    string DeltekCatalog,
    IReadOnlyList<string> IgnoreNames)
{
    // Ian, 29 Nov 2026: the reminder goes out from Jim.
    public const string DefaultSenderAddress = "jdesroches@korstructural.com";
    public const string DefaultGlobalCc = "";
    public const string DefaultIgnoreNames = "";

    public static string DefaultShadowOutputDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "KorOperations",
        "FileSync",
        "shadow",
        "WorkloadFridayReminder");

    public static WorkloadFridayReminderOptions FromKnobs(IReadOnlyDictionary<string, string?> knobs)
    {
        string Get(string key, string fallback)
            => knobs.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v!.Trim() : fallback;

        return new WorkloadFridayReminderOptions(
            SenderAddress: Get("SenderAddress", DefaultSenderAddress),
            Subject: Get("Subject", WorkloadFridayReminderMessage.DefaultSubject),
            GlobalCc: Get("GlobalCc", DefaultGlobalCc),
            ShadowOutputDir: Get("ShadowOutputDir", DefaultShadowOutputDir),
            DeltekDsn: Get("DeltekDsn", DeltekOdbc.DefaultDsn),
            DeltekCatalog: Get("DeltekCatalog", DeltekOdbc.DefaultCatalog),
            IgnoreNames: SplitList(Get("IgnoreNames", DefaultIgnoreNames)));
    }

    // "a; b, c" -> [a, b, c]. The separators WeeklyPmDeadlinesOptions uses for IgnorePMs and GlobalCc.
    public static IReadOnlyList<string> SplitList(string? raw)
        => (raw ?? string.Empty)
            .Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

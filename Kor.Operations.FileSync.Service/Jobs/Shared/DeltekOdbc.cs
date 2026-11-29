#nullable enable
namespace Kor.Operations.FileSync.Service.Jobs.Shared;

// The one route this service has into Deltek: the System ODBC DSN "Deltek" on KOR-APP01
// (64-bit, DataDirect HDP 4.6), read-only. Moved here from KorMapSyncOptions on 29 Nov 2026 so a
// second job that reads Deltek (WorkloadFridayReminder) shares it instead of copying it.
//
// Credentials are never here: they are FileSyncOptions.DeltekUser / DeltekPassword
// (KOR_FILESYNC_DELTEKUSER / KOR_FILESYNC_DELTEKPASSWORD on KOR-APP01).
internal static class DeltekOdbc
{
    public const string DefaultDsn = "Deltek";
    public const string DefaultCatalog = "C0000052267P_1_KOR00000000";

    public static string BuildConnectionString(string dsn, string user, string password)
        => $"DSN={dsn};UID={user};PWD={password};";

    // The catalog is a knob and is written into the SQL text as {catalog}.dbo.Table, so it may
    // only be a plain name. Letters, digits and underscore: the same rule as
    // Kor.Operations.Data DeltekKorStaffDirectoryAccessor.CatalogNamePattern.
    public static bool IsSafeCatalogName(string? catalog)
        => !string.IsNullOrEmpty(catalog)
           && catalog.All(c => c == '_' || (c < 128 && char.IsLetterOrDigit(c)));
}

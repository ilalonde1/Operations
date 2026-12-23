#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Kor.Operations.Data;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.StandardDetails;

/// <param name="ReviewStatus">A SHEET's review (db 209 vw_SheetCatalog.ReviewStatus: Approved, Held, Rejected, Pending); null for a detail.
/// F07 (audit 18 Dec): a sheet's IsPlaceable is 0 by design, so it never says whether the sheet is approved.</param>
internal sealed record PaletteDetailRow(string DetailNumber, string Title, string Discipline, string Kind, bool IsSheet, string ViewGroup, string Confidence, bool IsPlaceable, bool VariantsDiverge, int VariantCount, DateTime? CapturedAtUtc = null,
    string? ReviewStatus = null);
internal sealed record SheetComposerDetailRow(string DetailNumber, string Title, string Discipline, string Kind, string CanonicalViewName);
internal sealed record PublishedDetailViewRow(string DetailNumber, long ViewElementId);
/// <summary>F01: one view a detail is drawn in, in the MASTER (detail.DetailOccurrence).</summary>
internal sealed record DetailOccurrenceChoice(Guid OccurrenceId, long ViewElementId, string ViewName, string ViewKind)
{
    public override string ToString() => $"{ViewName}  (view {ViewElementId}{(ViewKind.Length > 0 ? ", " + ViewKind : "")})";
}
internal sealed record CatalogueBindingRow(string DetailNumber, string Title, string DocumentName, long? ViewElementId, string ViewName);
internal sealed record ProjectDrawing(string Title, byte[]? Pdf, DateTime? CapturedAtUtc);
internal sealed record ComponentRegisterRow(string Palette, string Label, string FamilyName, string TypeName, string Origin, bool IsRetired, int InstanceCount, int UsedInDetails);
// The Quick Insert catalog: the placeable, governed parts (family+type) production reads. Same
// confidence ladder as details, so a part is Approved/Pending exactly like a detail.
internal sealed record QuickInsertPartRow(string Palette, string Label, string FamilyName, string TypeName, string Confidence, bool IsPlaceable);
/// <summary>Row 10369: one proposal (db 211 detail.vw_Proposal). Kind is "new" or "change"; DetailNumber is the detail a change is to.</summary>
internal sealed record ProposalRow(int Id, string Kind, string DetailNumber, string Title, string SetName, string DrawingAt, string Why,
    string ProposedBy, DateTimeOffset ProposedAtUtc, string Status, string DecidedBy, DateTimeOffset? DecidedAtUtc, string DecidedBecause,
    string ResultDetailNumber);

internal sealed class KorStandardsReadRepository : IMasterPublishCatalogue
{
    private const int QueryMax = 2000;
    private readonly string _connectionString;

    internal KorStandardsReadRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    internal async Task<IReadOnlyList<PaletteDetailRow>> LoadPaletteDetailsAsync(string query, string? discipline = null, string? kind = null, bool? isSheet = null, bool orderByViewGroup = false)
    {
        // Sheets live in their own view since db 155: vw_PaletteCatalog is also what the Revit
        // palette reads, and it must never offer a sheet as a detail to place. A sheet's title starts
        // with its own number (S1.01 …), so within a collection sheets list in sheet order.
        var source = isSheet == true ? "detail.vw_SheetCatalog" : "detail.vw_PaletteCatalog";
        var within = isSheet == true ? "MIN(Title)" : "DetailNumber";
        // F07 (db 209, NEEDS 209: before it vw_SheetCatalog has no ReviewStatus and the Sheets tab cannot load): a sheet's own review.
        var reviewStatus = isSheet == true ? "MIN(ReviewStatus)" : "CAST(NULL AS nvarchar(16))";
        var sql = $@"
SELECT DetailNumber,
       MIN(Title) AS Title,
       MIN(Discipline) AS Discipline,
       MIN(Kind) AS Kind,
       MAX(CAST(IsSheet AS int)) AS IsSheet,
       MIN(ViewGroup) AS ViewGroup,
       MIN(Confidence) AS Confidence,
       MAX(CAST(IsPlaceable AS int)) AS IsPlaceable,
       MAX(CAST(VariantsDiverge AS int)) AS VariantsDiverge,
       COUNT(*) AS VariantCount,
       MAX(drawing.RenderedAtUtc) AS CapturedAtUtc,
       {reviewStatus} AS ReviewStatus
FROM {source}
LEFT JOIN detail.RenderedImage drawing ON drawing.EntityKind = N'detail' AND drawing.EntityKey = DetailNumber
WHERE (@q = '' OR DetailNumber LIKE @like OR Title LIKE @like OR ViewName LIKE @like OR ViewGroup LIKE @like)
  AND (@discipline IS NULL OR Discipline = @discipline)
  AND (@kind IS NULL OR Kind = @kind)
  AND (@isSheet IS NULL OR IsSheet = @isSheet)
GROUP BY DetailNumber
ORDER BY CASE WHEN @orderByViewGroup = 1 THEN MIN(ViewGroup) ELSE N'' END, {within};";

        var q = query?.Trim() ?? string.Empty;
        var rows = new List<PaletteDetailRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@q", QueryMax, q);
        AddNVarChar(cmd, "@like", QueryMax + 2, $"%{q}%");
        AddNullableNVarChar(cmd, "@discipline", 80, discipline);
        AddNullableNVarChar(cmd, "@kind", 16, kind);
        AddNullableBit(cmd, "@isSheet", isSheet);
        AddBit(cmd, "@orderByViewGroup", orderByViewGroup);

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new PaletteDetailRow(
                r.GetStringOrEmpty(0),
                r.GetStringOrEmpty(1),
                r.GetStringOrEmpty(2),
                r.GetStringOrEmpty(3),
                !r.IsDBNull(4) && r.GetInt32(4) == 1,
                r.GetStringOrEmpty(5),
                r.GetStringOrEmpty(6),
                !r.IsDBNull(7) && r.GetInt32(7) == 1,
                !r.IsDBNull(8) && r.GetInt32(8) == 1,
                r.IsDBNull(9) ? 0 : r.GetInt32(9),
                r.IsDBNull(10) ? null : r.GetDateTimeOffset(10).UtcDateTime,
                r.IsDBNull(11) ? null : r.GetString(11)));
        }

        return rows;
    }

    internal async Task<int> CountDistinctDetailsAsync()
    {
        const string sql = @"
SELECT COUNT(DISTINCT DetailNumber)
FROM detail.vw_PaletteCatalog;";

        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        return System.Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);
    }

    /// <summary>Row 10472 W4 (Griffin 2.1): the subject groups of the live details (db 212 detail.vw_DetailGroup), a detail once per group it
    /// is in. Empty where the view does not exist yet (before 212): the list is then not grouped.</summary>
    internal async Task<IReadOnlyList<DetailGroupMembership>> LoadDetailGroupsAsync()
    {
        const string sql = @"
SELECT DetailNumber, GroupName, GroupSortOrder
FROM " + DetailGroupSource + @"
ORDER BY GroupSortOrder, DetailNumber;";

        var rows = new List<DetailGroupMembership>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        try
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) rows.Add(new DetailGroupMembership(r.GetString(0), r.GetString(1), r.GetInt32(2)));
        }
        catch (SqlException ex) when (ex.Number == InvalidObjectName) // no detail.vw_DetailGroup: migration 212 not applied here
        {
            return Array.Empty<DetailGroupMembership>();
        }

        return rows;
    }

    public async Task<IReadOnlySet<string>> LoadApprovedDetailNumbersAsync()
    {
        const string sql = @"
SELECT DISTINCT DetailNumber
FROM detail.vw_PaletteCatalog
WHERE IsPlaceable = 1
ORDER BY DetailNumber;";

        var rows = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var detailNumber = r.GetStringOrEmpty(0).Trim();
            if (!string.IsNullOrWhiteSpace(detailNumber))
            {
                rows.Add(detailNumber);
            }
        }

        return rows;
    }

    /// <summary>F01 (audit 18 Dec): a detail's views in one document (detail.DetailOccurrence, by DocumentName - the MASTER's file name, the
    /// name every occurrence is recorded under): what an office placement names as its occurrenceId.</summary>
    internal async Task<IReadOnlyList<DetailOccurrenceChoice>> LoadOccurrencesAsync(string detailNumber, string documentName)
    {
        const string sql = @"
SELECT o.Id, o.ViewElementId, ISNULL(o.ViewName, N''), ISNULL(o.ViewKind, N'')
FROM detail.DetailOccurrence o
JOIN detail.Detail d ON d.Id = o.DetailId
WHERE d.DetailNumber = @dn AND d.RetiredAtUtc IS NULL AND o.DocumentName = @doc AND o.ViewElementId IS NOT NULL
ORDER BY o.ViewName, o.ViewElementId;";
        var rows = new List<DetailOccurrenceChoice>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@dn", 64, detailNumber.Trim());
        AddNVarChar(cmd, "@doc", 260, documentName.Trim());
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            rows.Add(new DetailOccurrenceChoice(r.GetGuid(0), r.GetInt64(1), r.GetString(2), r.GetString(3)));
        return rows;
    }

    /// <summary>F06: every live catalogue sheet's KOR-D number by its sheet number (detail.vw_SheetCatalog.SheetNumber). A sheet number held
    /// by two catalogue sheets is refused: its capture could not be stored under one of them.</summary>
    public async Task<IReadOnlyDictionary<string, string>> LoadSheetDetailNumbersAsync()
    {
        const string sql = @"SELECT DISTINCT SheetNumber, DetailNumber FROM detail.vw_SheetCatalog WHERE NULLIF(LTRIM(SheetNumber), N'') IS NOT NULL;";
        var rows = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var sheet = r.GetString(0).Trim();
            var number = r.GetStringOrEmpty(1).Trim();
            if (rows.TryGetValue(sheet, out var other) && !string.Equals(other, number, System.StringComparison.OrdinalIgnoreCase))
                throw new System.InvalidOperationException($"Sheet {sheet} is two catalogue sheets ({other} and {number}), so its PDF could not be stored. Nothing was published. Tell Ian.");
            rows[sheet] = number;
        }

        return rows;
    }

    /// <summary>The live details printed on a catalogue SHEET (board row 103): every detail whose occurrence
    /// records that sheet's number (DetailOccurrence.OnSheet), keyed by the sheet entry's own KOR-D number.</summary>
    internal async Task<IReadOnlyList<(string DetailNumber, string Title)>> LoadDetailsOnSheetAsync(string sheetDetailNumber)
    {
        const string sql = @"
SELECT d.DetailNumber, MIN(d.Title) AS Title
FROM detail.DetailOccurrence o
JOIN detail.Detail d ON d.Id = o.DetailId
WHERE o.OnSheet = (SELECT TOP 1 s.SheetNumber FROM detail.vw_SheetCatalog s WHERE s.DetailNumber = @dn)
  AND d.IsSheet = 0
  AND d.RetiredAtUtc IS NULL
GROUP BY d.DetailNumber
ORDER BY d.DetailNumber;";

        var rows = new List<(string, string)>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@dn", 64, sheetDetailNumber.Trim());
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add((r.GetStringOrEmpty(0).Trim(), r.GetStringOrEmpty(1)));
        }

        return rows;
    }

    /// <summary>N01: whether a live catalogue number is a sheet (a sheet's approval names no drawing). Not found: false.</summary>
    internal async Task<bool> IsSheetAsync(string detailNumber)
    {
        const string sql = "SELECT TOP 1 CAST(IsSheet AS int) FROM detail.Detail WHERE DetailNumber = @dn AND RetiredAtUtc IS NULL;";
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@dn", 64, detailNumber.Trim());
        var result = await cmd.ExecuteScalarAsync();
        return result is not null and not System.DBNull && System.Convert.ToInt32(result) == 1;
    }

    internal async Task<long?> GetCanonicalViewElementIdAsync(string detailNumber)
    {
        const string sql = @"
SELECT TOP 1 o.ViewElementId
FROM detail.DetailOccurrence o
JOIN detail.Detail d ON d.Id = o.DetailId
WHERE d.DetailNumber = @dn
  AND o.ViewElementId IS NOT NULL
ORDER BY CASE WHEN o.ViewKind = N'DraftingView' THEN 0 ELSE 1 END,
         o.ViewElementId;";

        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@dn", 64, detailNumber.Trim());
        var result = await cmd.ExecuteScalarAsync();
        return result is null || result is System.DBNull ? null : System.Convert.ToInt64(result);
    }

    internal async Task<IReadOnlyList<PublishedDetailViewRow>> LoadPublishedDetailViewElementIdsAsync()
    {
        const string sql = @"
WITH placeable AS
(
    SELECT DISTINCT DetailNumber
    FROM detail.vw_PaletteCatalog
    WHERE IsPlaceable = 1
),
ranked AS
(
    SELECT d.DetailNumber,
           o.ViewElementId,
           ROW_NUMBER() OVER (
               PARTITION BY d.DetailNumber
               ORDER BY CASE WHEN o.ViewKind = N'DraftingView' THEN 0 ELSE 1 END,
                        o.ViewElementId) AS rn
    FROM detail.DetailOccurrence o
    JOIN detail.Detail d ON d.Id = o.DetailId
    JOIN placeable p ON p.DetailNumber = d.DetailNumber
    WHERE o.ViewElementId IS NOT NULL
)
SELECT DetailNumber, ViewElementId
FROM ranked
WHERE rn = 1
ORDER BY DetailNumber;";

        var rows = new List<PublishedDetailViewRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var detailNumber = r.GetStringOrEmpty(0).Trim();
            if (!string.IsNullOrWhiteSpace(detailNumber))
            {
                rows.Add(new PublishedDetailViewRow(detailNumber, r.GetInt64(1)));
            }
        }

        return rows;
    }

    /// <summary>
    /// The catalogue half of reconcile: every live detail with the Revit view it claims to live in.
    /// Reads detail.vw_CatalogueBinding (migration 102) so the join is written once, in the database,
    /// rather than re-derived by each caller. Retired details are excluded — a retired detail whose
    /// view is gone is not drift, it is the expected end state.
    /// </summary>
    public async Task<IReadOnlyList<CatalogueBindingRow>> LoadCatalogueBindingAsync(bool includeSheets = true, bool includeRetired = false)
    {
        const string sql = @"
SELECT DetailNumber, Title, ISNULL(DocumentName, N''), ViewElementId, ISNULL(ViewName, N'')
FROM detail.vw_CatalogueBinding
WHERE (@includeRetired = 1 OR RetiredAtUtc IS NULL)
  AND (@includeSheets = 1 OR IsSheet = 0)
ORDER BY DetailNumber;";

        var rows = new List<CatalogueBindingRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        cmd.Parameters.Add("@includeSheets", SqlDbType.Bit).Value = includeSheets;
        cmd.Parameters.Add("@includeRetired", SqlDbType.Bit).Value = includeRetired;

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new CatalogueBindingRow(
                r.GetStringOrEmpty(0).Trim(),
                r.GetStringOrEmpty(1),
                r.GetStringOrEmpty(2),
                // NULL when a detail has no occurrence at all — itself a finding, so it is carried
                // through as null rather than dropped.
                r.IsDBNull(3) ? null : r.GetInt64(3),
                r.GetStringOrEmpty(4)));
        }

        return rows;
    }

    internal async Task<IReadOnlyList<SheetComposerDetailRow>> LoadSheetComposerDetailsAsync(string query)
    {
        const string sql = @"
SELECT DetailNumber,
       Title,
       Discipline,
       Kind,
       ViewName AS CanonicalViewName
FROM
(
    SELECT DetailNumber,
           Title,
           Discipline,
           Kind,
           ViewName,
           ROW_NUMBER() OVER (
               PARTITION BY DetailNumber
               ORDER BY
                   CASE WHEN ViewKind = N'DraftingView' THEN 0 ELSE 1 END,
                   CASE WHEN NULLIF(SizeToken, N'') IS NULL THEN 0 ELSE 1 END,
                   ViewName) AS rn
    FROM detail.vw_PaletteCatalog
    WHERE IsPlaceable = 1
      AND IsSheet = 0
      AND (@q = '' OR DetailNumber LIKE @like OR Title LIKE @like OR ViewName LIKE @like)
) ranked
WHERE rn = 1
ORDER BY DetailNumber;";

        var q = query?.Trim() ?? string.Empty;
        var rows = new List<SheetComposerDetailRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@q", QueryMax, q);
        AddNVarChar(cmd, "@like", QueryMax + 2, $"%{q}%");

        var skipped = 0;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var detailNumber = r.GetStringOrEmpty(0).Trim();
            var viewName = r.GetStringOrEmpty(4).Trim();
            // One bad catalogue row (no number, or no view to place) is skipped and counted, never allowed to break the
            // composer for everyone (review 4873/4874); the count is shown in the composer's status line.
            if (string.IsNullOrWhiteSpace(detailNumber) || string.IsNullOrWhiteSpace(viewName))
            {
                skipped++;
                continue;
            }

            rows.Add(new SheetComposerDetailRow(
                detailNumber,
                r.GetStringOrEmpty(1),
                r.GetStringOrEmpty(2),
                r.GetStringOrEmpty(3),
                viewName));
        }

        LastComposerRowsSkipped = skipped;
        return rows;
    }

    /// <summary>Catalogue rows the last LoadSheetComposerDetailsAsync skipped (no detail number or no view name).</summary>
    internal int LastComposerRowsSkipped { get; private set; }

    internal async Task<IReadOnlyList<ComponentRegisterRow>> LoadComponentRegisterAsync(string query)
    {
        const string sql = @"
SELECT Palette, Label, FamilyName, TypeName, Origin, IsRetired, InstanceCount, UsedInDetails
FROM detail.vw_ComponentRegister
WHERE (@q = '' OR Label LIKE @like OR FamilyName LIKE @like OR TypeName LIKE @like OR Palette LIKE @like)
ORDER BY Palette, Label, FamilyName, TypeName;";

        var q = query?.Trim() ?? string.Empty;
        var rows = new List<ComponentRegisterRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@q", QueryMax, q);
        AddNVarChar(cmd, "@like", QueryMax + 2, $"%{q}%");

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new ComponentRegisterRow(
                r.GetStringOrEmpty(0),
                r.GetStringOrEmpty(1),
                r.GetStringOrEmpty(2),
                r.GetStringOrEmpty(3),
                r.GetStringOrEmpty(4),
                !r.IsDBNull(5) && r.GetBoolean(5),
                r.IsDBNull(6) ? 0 : r.GetInt32(6),
                r.IsDBNull(7) ? 0 : r.GetInt32(7)));
        }

        return rows;
    }

    // Parts = the Quick Insert catalog (placeable, governed). This is what production reads; it carries
    // the confidence ladder + IsPlaceable, so parts get the SAME Approved/Pending treatment as details.
    internal async Task<IReadOnlyList<QuickInsertPartRow>> LoadQuickInsertPartsAsync(string query)
    {
        const string sql = @"
SELECT Palette, Label, FamilyName, TypeName, Confidence, CAST(IsPlaceable AS int) AS IsPlaceable
FROM detail.vw_QuickInsertCatalog
WHERE (@q = '' OR Label LIKE @like OR FamilyName LIKE @like OR TypeName LIKE @like OR Palette LIKE @like)
ORDER BY Label, FamilyName, TypeName;";

        var q = query?.Trim() ?? string.Empty;
        var rows = new List<QuickInsertPartRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@q", QueryMax, q);
        AddNVarChar(cmd, "@like", QueryMax + 2, $"%{q}%");

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new QuickInsertPartRow(
                r.GetStringOrEmpty(0),
                r.GetStringOrEmpty(1),
                r.GetStringOrEmpty(2),
                r.GetStringOrEmpty(3),
                r.GetStringOrEmpty(4),
                !r.IsDBNull(5) && r.GetInt32(5) == 1));
        }

        return rows;
    }

    internal async Task<ProjectDrawing?> LoadProjectDrawingAsync(string number)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(@"
SELECT TOP(1) p.Title, r.Pdf, r.RenderedAtUtc
FROM detail.vw_PaletteCatalog p
LEFT JOIN detail.RenderedImage r ON r.EntityKind=N'detail' AND r.EntityKey=p.DetailNumber
WHERE p.DetailNumber=@key AND p.IsPlaceable=1 AND p.IsSheet=0", cn);
        AddNVarChar(cmd, "@key", 64, number);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new ProjectDrawing(reader.GetStringOrEmpty(0), reader.IsDBNull(1) ? null : (byte[])reader.GetValue(1),
            reader.IsDBNull(2) ? null : reader.GetDateTimeOffset(2).UtcDateTime);
    }

    /// <summary>When the drawing was captured, and the capture's own source line (kept for the tooltip: "R24 sheet D1.05
    /// v15059045 Rvt2026 bw" is machine text, not a caption). Null when no drawing is captured.</summary>
    internal async Task<(DateTime? CapturedAtUtc, string? Source)?> LoadDrawingProvenanceAsync(string number)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(@"
SELECT RenderedAtUtc, Source
FROM detail.RenderedImage WHERE EntityKind=N'detail' AND EntityKey=@key", cn);
        AddNVarChar(cmd, "@key", 64, number);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return (reader.IsDBNull(0) ? null : reader.GetDateTimeOffset(0).UtcDateTime, reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    /// <summary>The catalogue history (detail.GovernanceLog). A drawing capture is one line per publish, not two per detail
    /// (walk 9 Dec, row 9677: every Publish to Master logs a Pdf and a Png row for each of ~573 details, so one publish filled
    /// the 1000-row view). The PDF bytes move a few bytes every publish because Revit's export varies its wrapper (dates, the
    /// document id, XMP, the font's checksum), not the drawing: 572 of 572 decoded page contents were equal between the 17 and
    /// 18 Dec publishes (PublishCaptureChurnTests). Lines group by Basis and ChangedBy: a publish's Basis carries its own time, so
    /// publishes stay apart; captures sharing any other Basis would merge into one "N details" line (21 Dec: 0 such groups hold more
    /// than one detail in detail.GovernanceLog), and a capture alone names its detail.</summary>
    internal const string CatalogueHistorySql = @"
SELECT TOP(1000) DetailNumber, Field, FromValue, ToValue, ChangedBy, ChangedAtUtc, Basis
FROM (
    SELECT EntityKey AS DetailNumber, Field, FromValue, ToValue, ChangedBy, ChangedAtUtc, Basis
    FROM detail.GovernanceLog WHERE EntityKind=N'detail' AND Field NOT IN (N'Png', N'Pdf')
    UNION ALL
    -- A capture of many drawings at once (a publish) is one line, named as such (polish item 20, display only: the stored rows are not
    -- touched). Its count is details AND sheets: on 21 Dec the 19 Dec publish captured 628 = 572 approved details + 56 sheets, while the
    -- Details list showed 630 = those 572 + 58 not approved, which a publish does not capture (read from GovernanceLog, vw_PaletteCatalog
    -- and vw_SheetCatalog). A sheet is told from a detail by today's vw_SheetCatalog.
    SELECT CASE WHEN COUNT(DISTINCT g.EntityKey) = 1 THEN MIN(g.EntityKey) ELSE N'Publish' END,
           CASE WHEN COUNT(DISTINCT g.EntityKey) = 1 THEN N'Drawing captured'
                ELSE CONCAT(N'Drawing captured - ', COUNT(DISTINCT CASE WHEN s.DetailNumber IS NULL THEN g.EntityKey END), N' details',
                            CASE WHEN COUNT(DISTINCT s.DetailNumber) > 0 THEN CONCAT(N', ', COUNT(DISTINCT s.DetailNumber), N' sheets') ELSE N'' END) END,
           NULL,
           CONCAT(SUM(CASE WHEN g.Field = N'Pdf' THEN 1 ELSE 0 END), N' PDF, ', SUM(CASE WHEN g.Field = N'Png' THEN 1 ELSE 0 END), N' preview'),
           g.ChangedBy, MAX(g.ChangedAtUtc), g.Basis
    FROM detail.GovernanceLog g
    LEFT JOIN (SELECT DISTINCT DetailNumber FROM detail.vw_SheetCatalog) s ON s.DetailNumber = g.EntityKey
    WHERE g.EntityKind=N'detail' AND g.Field IN (N'Png', N'Pdf')
    GROUP BY g.Basis, g.ChangedBy
) history
ORDER BY ChangedAtUtc DESC";

    internal async Task<DataTable> LoadReviewHistoryAsync()
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var permission = new SqlCommand(@"
SELECT CASE WHEN HAS_PERMS_BY_NAME(N'detail.DetailHistory',N'OBJECT',N'SELECT')=1
 AND HAS_PERMS_BY_NAME(N'detail.Detail',N'OBJECT',N'SELECT')=1 THEN 1 ELSE 0 END", cn);
        var canReadReviews = (int)(await permission.ExecuteScalarAsync())! == 1;
        var sql = canReadReviews ? @"
SELECT TOP(1000) d.DetailNumber, d.Title, h.ToConfidence, h.ChangedBy, h.ChangedAtUtc, h.Basis
FROM detail.DetailHistory h JOIN detail.Detail d ON d.Id=h.DetailId ORDER BY h.ChangedAtUtc DESC" : CatalogueHistorySql;
        await using var cmd = new SqlCommand(sql, cn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var table = new DataTable(canReadReviews ? "Reviews" : "Catalogue changes");
        table.Load(reader);
        return table;
    }

    // Art is keyed by DetailNumber for details and FamilyName|TypeName for parts.
    // Degrades to null if the store table is not installed (migration 073).
    internal async Task<byte[]?> LoadRenderedImageAsync(string entityKind, string entityKey)
    {
        const string sql = @"SELECT TOP 1 Png FROM detail.RenderedImage WHERE EntityKind = @kind AND EntityKey = @key;";
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand(sql, cn);
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddNVarChar(cmd, "@kind", 16, entityKind);
            AddNVarChar(cmd, "@key", 410, entityKey);
            var result = await cmd.ExecuteScalarAsync();
            return result as byte[];
        }
        catch (SqlException ex) when (ex.Number is InvalidObjectName or InvalidColumnName)
        {
            // Store not installed yet — no art, but never a crash.
            return null;
        }
    }

    // The captured vector PDF for the same governed entity. Missing migration/table/column means
    // no static PDF yet; callers can fall back to live export where a bridge is available.
    internal async Task<byte[]?> LoadRenderedPdfAsync(string entityKind, string entityKey)
        => (await LoadRenderedPdfAndDateAsync(entityKind, entityKey)).Pdf;

    /// <summary>The stored PDF and when it was captured, read together: a publish on any PC may have replaced both since the list
    /// was loaded, and a page must never carry one drawing with another's date.</summary>
    internal async Task<(byte[]? Pdf, DateTime? CapturedAtUtc)> LoadRenderedPdfAndDateAsync(string entityKind, string entityKey)
    {
        const string sql = @"SELECT TOP 1 Pdf, RenderedAtUtc FROM detail.RenderedImage WHERE EntityKind = @kind AND EntityKey = @key AND Pdf IS NOT NULL;";
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand(sql, cn);
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddNVarChar(cmd, "@kind", 16, entityKind);
            AddNVarChar(cmd, "@key", 410, entityKey);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return (null, null);
            return ((byte[])r.GetValue(0), r.IsDBNull(1) ? null : r.GetDateTimeOffset(1).UtcDateTime);
        }
        catch (SqlException ex) when (ex.Number is InvalidObjectName or InvalidColumnName)
        {
            return (null, null);
        }
    }

    // -------------------------------------------------------------------------- proposals (db 211, row 10369)

    /// <summary>What the app says, in words, before db 211 is installed (one text: the Proposals tab and, with "Nothing was sent.", a proposal action).</summary>
    internal const string ProposalsNotInstalled = "Proposals are not switched on in the catalogue yet (database update 211).";

    /// <summary>Proposals, newest first: the open ones (a gatekeeper's list) or one person's (My proposals). Null when db 211 is
    /// not installed yet (no detail.vw_Proposal), so the window says so instead of failing.</summary>
    internal async Task<IReadOnlyList<ProposalRow>?> LoadProposalsAsync(bool openOnly, string? proposedBy)
    {
        const string sql = @"
SELECT Id, Kind, DetailNumber, Title, SetName, DrawingAt, Why, ProposedBy, ProposedAtUtc, Status, DecidedBy, DecidedAtUtc, DecidedBecause, ResultDetailNumber
FROM detail.vw_Proposal
WHERE (@open = 0 OR Status = N'open') AND (@by IS NULL OR ProposedBy = @by)
ORDER BY ProposedAtUtc DESC, Id DESC;";
        try
        {
            var rows = new List<ProposalRow>();
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand(sql, cn);
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            cmd.Parameters.Add("@open", SqlDbType.Bit).Value = openOnly;
            AddNullableNVarChar(cmd, "@by", 150, proposedBy);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                rows.Add(new ProposalRow(r.GetInt32(0), r.GetStringOrEmpty(1), r.GetStringOrEmpty(2), r.GetStringOrEmpty(3), r.GetStringOrEmpty(4),
                    r.GetStringOrEmpty(5), r.GetStringOrEmpty(6), r.GetStringOrEmpty(7), r.GetDateTimeOffset(8), r.GetStringOrEmpty(9),
                    r.GetStringOrEmpty(10), r.IsDBNull(11) ? null : r.GetDateTimeOffset(11), r.GetStringOrEmpty(12), r.GetStringOrEmpty(13)));
            }

            return rows;
        }
        catch (SqlException ex) when (ex.Number is InvalidObjectName or InvalidColumnName)
        {
            return null;
        }
    }

    /// <summary>How many proposals wait for a gatekeeper; null when db 211 is not installed yet.</summary>
    internal async Task<int?> CountOpenProposalsAsync()
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("SELECT COUNT(*) FROM detail.Proposal WHERE Status = N'open';", cn);
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            return (int)(await cmd.ExecuteScalarAsync() ?? 0);
        }
        catch (SqlException ex) when (ex.Number is InvalidObjectName or InvalidColumnName)
        {
            return null;
        }
    }

    /// <summary>Row 10472 W2 item 4: a mark that moves when the catalogue the window lists does - the newest catalogue-history line (a publish
    /// writes its drawings and its office build there; a title, a retirement, a new detail, a project set too) and a SHA-256 of every
    /// detail's, sheet's and part's decision as the lists read it (vw_PaletteCatalog, vw_SheetCatalog with its review, vw_QuickInsertCatalog):
    /// approvals are kept in detail.DetailHistory and detail.ComponentHistory, which the reader may not read. One line per detail, sheet
    /// or part and decision (DISTINCT: a view has a row per occurrence), in a fixed order, so equal rows never cancel out (review 6092:
    /// a CHECKSUM_AGG did). Since 22 Dec (cleanup row 57) also every subject-group membership the list reads (db 212 detail.vw_DetailGroup:
    /// the detail, its group's name and the group's order) - the groups change by migration, which writes no history line, so nothing else
    /// here moved when a detail joined or left a group or a group was renamed or reordered. A database without 212 has no such view (208):
    /// the mark is then read without the groups, as before. Does not cover: a change that is in none of those (a placement count, a view
    /// name; a group with no live detail in it, which the list never shows). Measured 21 Dec (before 18:35) on the live catalogue, before
    /// the groups were added: 0.35 s for the whole sqlcmd call, login included.</summary>
    internal Task<string> LoadCatalogueStampAsync() => LoadCatalogueStampAsync(DetailGroupSource);

    /// <summary>The mark with the memberships read from <paramref name="groupSource"/>. Internal so a test reads it against the live
    /// catalogue with one membership left out, and with a source that does not exist (what a database before 212 answers).</summary>
    internal async Task<string> LoadCatalogueStampAsync(string groupSource)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        try
        {
            return await ReadStampAsync(cn, CatalogueStampSql(groupSource));
        }
        catch (SqlException ex) when (ex.Number == InvalidObjectName)
        {
            return await ReadStampAsync(cn, CatalogueStampSql(null)); // any other missing object fails here again, and is the caller's
        }
    }

    private static async Task<string> ReadStampAsync(SqlConnection cn, string sql)
    {
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        return (string)(await cmd.ExecuteScalarAsync() ?? "");
    }

    /// <summary>Where the list's subject groups are read (db 212), by <see cref="LoadDetailGroupsAsync"/> and by the catalogue's mark.</summary>
    internal const string DetailGroupSource = "detail.vw_DetailGroup";

    /// <summary>SQL Server's "Invalid object name" (208).</summary>
    internal const int InvalidObjectName = 208;

    /// <summary>The mark's query; <paramref name="groupSource"/> null leaves the memberships out (a database before 212).</summary>
    internal static string CatalogueStampSql(string? groupSource) => @"
SELECT CONCAT((SELECT MAX(Id) FROM detail.GovernanceLog), N'|', CONVERT(varchar(64), HASHBYTES('SHA2_256',
    (SELECT STRING_AGG(CONVERT(nvarchar(max), CONCAT(k, N'=', c, N'/', p)), N';') WITHIN GROUP (ORDER BY k, c, p)
     FROM (SELECT DISTINCT N'd:' + DetailNumber AS k, Confidence AS c, CAST(IsPlaceable AS int) AS p FROM detail.vw_PaletteCatalog
           UNION SELECT DISTINCT N's:' + DetailNumber, ISNULL(Confidence, N'') + N'/' + ISNULL(ReviewStatus, N''), 0 FROM detail.vw_SheetCatalog
           UNION SELECT DISTINCT N'p:' + FamilyName + N'|' + TypeName, Confidence, CAST(IsPlaceable AS int) FROM detail.vw_QuickInsertCatalog"
        + (groupSource is null ? "" : @"
           UNION SELECT DISTINCT N'g:' + DetailNumber, GroupName, GroupSortOrder FROM " + groupSource + " AS grp")
        + @") x)), 2));";

    // -------------------------------------------------------------------------- project detail sets (db 197/198)

    /// <summary>The live sets of one job number and owner ('job', or 'office' with job number 'office'), with live sheet counts.
    /// Read from detail.ProjectSet, not the view: the view joins placements, and a set saved with no sheet yet has none.</summary>
    internal async Task<IReadOnlyList<ProjectSetRow>> LoadProjectSetsAsync(string jobNumber, string owner)
    {
        const string sql = @"
SELECT s.Id, s.Owner, s.JobNumber, s.Name, ISNULL(s.Instructions, N''),
       (SELECT COUNT(*) FROM detail.ProjectSheet sh WHERE sh.ProjectSetId = s.Id AND sh.RemovedAtUtc IS NULL) AS Sheets
FROM detail.ProjectSet s
WHERE s.RetiredAtUtc IS NULL AND s.JobNumber = @job AND s.Owner = @owner
ORDER BY s.Name;";

        var rows = new List<ProjectSetRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@job", 32, jobNumber.Trim());
        AddNVarChar(cmd, "@owner", 8, owner);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new ProjectSetRow(r.GetInt32(0), r.GetStringOrEmpty(1), r.GetStringOrEmpty(2), r.GetStringOrEmpty(3),
                r.GetStringOrEmpty(4), r.GetInt32(5)));
        }

        return rows;
    }

    /// <summary>A set's live sheets in order, and every placement on them from detail.vw_ProjectSetDetails. Each sheet carries its
    /// version (F23, NEEDS db 208: ProjectSheet.RowVer; before 208 this read fails), and each placement its job title (db 213). A database
    /// without 213 has no JobTitle column (error 207): the placements are then read as before it and the content says so.</summary>
    internal async Task<ProjectSetContent> LoadProjectSetContentAsync(int projectSetId)
    {
        const string sheetsSql = @"
SELECT sh.Id, sh.SortOrder, sh.SheetName, sh.SheetNumber, sh.WidthMm, sh.HeightMm,
       (SELECT COUNT(*) FROM detail.ProjectPlacement p WHERE p.ProjectSheetId = sh.Id) AS Placements,
       sh.RowVer
FROM detail.ProjectSheet sh
WHERE sh.ProjectSetId = @set AND sh.RemovedAtUtc IS NULL
ORDER BY sh.SortOrder, sh.Id;";
        const string placementsSql = PlacementsSqlHead + @", JobTitle" + PlacementsSqlTail;
        const string placementsSqlBefore213 = PlacementsSqlHead + PlacementsSqlTail;

        var sheets = new List<ProjectSheetRow>();
        var placements = new List<ProjectPlacementRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using (var cmd = new SqlCommand(sheetsSql, cn))
        {
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            cmd.Parameters.Add("@set", SqlDbType.Int).Value = projectSetId;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                sheets.Add(new ProjectSheetRow(r.GetInt32(0), r.GetInt32(1), r.GetStringOrEmpty(2), r.IsDBNull(3) ? null : r.GetString(3),
                    (double)r.GetDecimal(4), (double)r.GetDecimal(5), r.GetInt32(6), RowVersion: (byte[])r.GetValue(7)));
            }
        }

        var jobTitles = await WithJobTitlesElseWithoutAsync(with =>
        {
            placements.Clear();
            return ReadPlacementsAsync(cn, with ? placementsSql : placementsSqlBefore213, projectSetId, placements);
        });

        return new ProjectSetContent(sheets, placements, jobTitles);
    }

    /// <summary>Runs a read that names JobTitle; where the database has no such column (207: migration 213 not applied there) runs it
    /// again without, and says which it was. Any other error is the caller's. Internal so a test drives it with a real missing column.</summary>
    internal static async Task<bool> WithJobTitlesElseWithoutAsync(Func<bool, Task> read)
    {
        try
        {
            await read(true);
            return true;
        }
        catch (SqlException ex) when (ex.Number == InvalidColumnName)
        {
            await read(false);
            return false;
        }
    }

    /// <summary>SQL Server's "Invalid column name" (207).</summary>
    internal const int InvalidColumnName = 207;

    internal const string PlacementsSqlHead = @"
SELECT ProjectSheetId, PlacementOrder, DetailNumber, Title, Instructions, LeftMm, TopMm, WidthMm, HeightMm,
       OccurrenceId, Scale, LabelOffsetXmm, LabelOffsetYmm, LabelLineMm, ViewportType, OccurrenceViewName";

    internal const string PlacementsSqlTail = @"
FROM detail.vw_ProjectSetDetails
WHERE ProjectSetId = @set
ORDER BY SheetOrder, PlacementOrder;";

    private static async Task ReadPlacementsAsync(SqlConnection cn, string sql, int projectSetId, List<ProjectPlacementRow> placements)
    {
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        cmd.Parameters.Add("@set", SqlDbType.Int).Value = projectSetId;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            placements.Add(new ProjectPlacementRow(
                r.GetInt32(0), r.GetInt32(1), r.GetStringOrEmpty(2).Trim(), r.GetStringOrEmpty(3), r.GetStringOrEmpty(4),
                (double)r.GetDecimal(5), (double)r.GetDecimal(6), (double)r.GetDecimal(7), (double)r.GetDecimal(8),
                r.IsDBNull(9) ? null : r.GetGuid(9),
                r.IsDBNull(10) ? null : r.GetInt32(10),
                r.IsDBNull(11) ? null : (double)r.GetDecimal(11),
                r.IsDBNull(12) ? null : (double)r.GetDecimal(12),
                r.IsDBNull(13) ? null : (double)r.GetDecimal(13),
                r.IsDBNull(14) ? null : r.GetString(14),
                r.IsDBNull(15) ? null : r.GetString(15),
                JobTitle: r.FieldCount > 16 && !r.IsDBNull(16) && !string.IsNullOrWhiteSpace(r.GetString(16)) ? r.GetString(16).Trim() : null));
        }
    }

    /// <summary>
    /// Every office placement with the MASTER view it binds (detail.vw_ProjectSetDetails, Owner 'office'): what Save layout (row
    /// 9671) matches the MASTER's sheets against. A placement with no bound view cannot be matched and is refused here, never skipped.
    /// </summary>
    public async Task<IReadOnlyList<OfficeLayoutRow>> LoadOfficeLayoutAsync()
    {
        const string sql = @"
SELECT ProjectSetId, ProjectSheetId, SheetName, SheetNumber, SheetWidthMm, SheetHeightMm, PlacementOrder, OccurrenceViewElementId,
       DetailNumber, LeftMm, TopMm, WidthMm, HeightMm, Instructions, OccurrenceId, Scale, LabelOffsetXmm, LabelOffsetYmm, LabelLineMm, ViewportType,
       SheetRowVersion
FROM detail.vw_ProjectSetDetails
WHERE Owner = N'office'
ORDER BY ProjectSetId, SheetOrder, PlacementOrder;";

        var rows = new List<OfficeLayoutRow>();
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            decimal? D(int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);
            var detail = r.GetStringOrEmpty(8).Trim();
            var sheetNumber = r.IsDBNull(3) ? "" : r.GetString(3).Trim();
            if (r.IsDBNull(7))
                throw new InvalidOperationException($"Office sheet {sheetNumber} holds {detail} with no bound MASTER view, so its layout cannot be matched. Nothing was saved.");
            rows.Add(new OfficeLayoutRow(r.GetInt32(0), r.GetInt32(1), r.GetStringOrEmpty(2), sheetNumber,
                (double)r.GetDecimal(4), (double)r.GetDecimal(5), r.GetInt32(6), r.GetInt64(7),
                new ProjectPlacementPayload(detail, r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12),
                    r.IsDBNull(13) ? null : r.GetString(13), r.IsDBNull(14) ? null : r.GetGuid(14), r.IsDBNull(15) ? null : r.GetInt32(15),
                    D(16), D(17), D(18), r.IsDBNull(19) ? null : r.GetString(19)),
                (byte[])r.GetValue(20)));
        }

        return rows;
    }

    /// <summary>
    /// The newest recorded build of one document (detail.vw_LastOfficeBuild, db 201): what the last publish or Save layout
    /// left on the office sheets, keyed by the master's FILE NAME (e.g. KOR-Standard-Details-R24.rvt). Null when nothing has
    /// been recorded for it - the publish's drift check then stops rather than skip itself. With the hashes the build recorded
    /// (db 203; NEEDS 203 - before it the view has no hash columns and this read fails, stopping the publish before any model opens)
    /// and each file's size and write time beside its hash (db 205; NEEDS 205 the same way).
    /// Its callers: MasterPublisher.PublishAsync (Save layout does not read it) and the gated live tests (OfficeBuildLiveTests, the
    /// 302N proof), which fail the same way until 203 is applied.
    /// </summary>
    public async Task<OfficeBuild?> LoadLastOfficeBuildAsync(string document)
    {
        const string sql = @"
SELECT OfficeBuildId, Kind, Document, BuiltBy, BuiltAtUtc, SheetNumber, ViewElementId,
       LeftMm, TopMm, WidthMm, HeightMm, LabelOffsetXmm, LabelOffsetYmm, LabelLineMm,
       MasterSha256, AuthoringSha256, CatalogueSha256,
       MasterLength, MasterWrittenUtc, AuthoringLength, AuthoringWrittenUtc
FROM detail.vw_LastOfficeBuild
WHERE Document = @document
ORDER BY SheetNumber, ViewElementId;";

        var placements = new List<OfficeBuildPlacement>();
        int? id = null;
        string kind = "", name = "", builtBy = "";
        var builtAt = default(System.DateTimeOffset);
        OfficeBuildHashes? hashes = null;
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddNVarChar(cmd, "@document", 260, document.Trim());
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            id ??= r.GetInt32(0);
            kind = r.GetString(1);
            name = r.GetString(2);
            builtBy = r.GetString(3);
            builtAt = r.GetDateTimeOffset(4);
            static string? Hash(SqlDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i).Trim();
            static FileStamp? Stamp(SqlDataReader reader, int length, int written)
                => reader.IsDBNull(length) || reader.IsDBNull(written) ? null : new FileStamp(reader.GetInt64(length), reader.GetDateTime(written));
            hashes ??= new OfficeBuildHashes(Hash(r, 14), Hash(r, 15), Hash(r, 16), Stamp(r, 17, 18), Stamp(r, 19, 20));
            static double? Mm(SqlDataReader reader, int i) => reader.IsDBNull(i) ? null : (double)reader.GetDecimal(i);
            placements.Add(new OfficeBuildPlacement(r.GetString(5), r.GetInt64(6),
                (double)r.GetDecimal(7), (double)r.GetDecimal(8), (double)r.GetDecimal(9), (double)r.GetDecimal(10),
                Mm(r, 11), Mm(r, 12), Mm(r, 13)));
        }

        return id is { } buildId ? new OfficeBuild(buildId, kind, name, builtBy, builtAt, placements, hashes) : null;
    }

    private static void AddNVarChar(SqlCommand cmd, string name, int size, string value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
        p.Value = value;
    }

    private static void AddNullableNVarChar(SqlCommand cmd, string name, int size, string? value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
        p.Value = string.IsNullOrWhiteSpace(value) ? System.DBNull.Value : value.Trim();
    }

    private static void AddNullableBit(SqlCommand cmd, string name, bool? value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.Bit);
        p.Value = value.HasValue ? (object)value.Value : System.DBNull.Value;
    }

    private static void AddBit(SqlCommand cmd, string name, bool value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.Bit);
        p.Value = value;
    }
}

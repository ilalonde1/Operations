#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
// The bridge-reply readers and the KOR-D pattern live in BridgeJson, imported unqualified so the
// call sites below read exactly as they did when this class carried its own private copies.
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

internal sealed record SheetComposerOccupiedDetail(
    string DetailNumber,
    string ViewName,
    string SheetNumber,
    string SheetName);

/// <summary>
/// The composer's reads of the AUTHORING model through the bridge: which details are already on a sheet, and a catalogue
/// detail's PDF. It writes nothing into Revit. Until 8 Dec 2026 it also carried "Save to master" (ComposeAsync: newsheet,
/// setscale and placeview straight into the AUTHORING file, then savedoc), the old builder of board row 1628 that bypassed
/// the database; the one sheet builder (Publish to Master, bridge sheetlayout, from the office sets in KorStandards)
/// replaced it, and it was removed with its button.
/// </summary>
internal sealed class StandardDetailsSheetComposer
{
    private const int ParameterBatchSize = 300;
    private static readonly TimeSpan TempPdfRetention = TimeSpan.FromDays(1);
    // The KOR-D identity lives in a view's "View Prefix" parameter, not necessarily in its name.
    // Occupancy matches on that, via BridgeJson.IsDetailNumber — which MasterPublisher and the
    // detail intake also call. This class used to carry its own copy of the pattern AND its own
    // copy of the parameter reader, and the copy had already drifted from MasterPublisher's.

    private readonly DrafterBridgeClient _bridge;
    private readonly StandardDetailsMasterPublishOptions _options;

    internal StandardDetailsSheetComposer(DrafterBridgeClient bridge, StandardDetailsMasterPublishOptions options)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    internal async Task<IReadOnlyDictionary<string, SheetComposerOccupiedDetail>> LoadOccupiedDetailsAsync(TimeSpan bridgeTimeout)
    {
        await AssertAuthoringActiveAsync("load sheet occupancy", bridgeTimeout);
        var sheets = await QuerySheetsAsync(bridgeTimeout);

        // The detail number is the placed view's View Prefix parameter, read over getparams; the
        // query-sheets reply carries only view id/name, and the name is descriptive, not a KOR-D.
        var placedViewIds = sheets.SelectMany(s => s.Views.Select(v => v.Id)).Distinct();
        var prefixes = await GetViewPrefixesAsync(placedViewIds, bridgeTimeout);

        return BuildOccupiedDetails(sheets, prefixes);
    }

    private static IReadOnlyDictionary<string, SheetComposerOccupiedDetail> BuildOccupiedDetails(
        IReadOnlyList<BridgeSheet> sheets,
        IReadOnlyDictionary<long, string> prefixes)
    {
        var occupied = new Dictionary<string, SheetComposerOccupiedDetail>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            foreach (var view in sheet.Views)
            {
                var isDetail = prefixes.TryGetValue(view.Id, out var prefix) && IsDetailNumber(prefix);
                var detailNumber = isDetail ? NormalizeDetailNumber(prefix) : "";
                var record = new SheetComposerOccupiedDetail(detailNumber, view.Name, sheet.Number, sheet.Name);

                // Primary key: the KOR-D detail number, so a placement is matched by its real identity.
                if (isDetail)
                {
                    occupied.TryAdd(detailNumber, record);
                }

                // Secondary key: the view name, so an already-placed view is still caught where
                // the catalog and Revit disagree on the number. Revit's one-sheet rule is the final backstop.
                if (!string.IsNullOrWhiteSpace(view.Name))
                {
                    occupied.TryAdd($"view:{view.Name}", record);
                }
            }
        }

        return occupied;
    }

    internal async Task<string> OpenDetailPdfAsync(string detailNumber, KorStandardsReadRepository reader, TimeSpan bridgeTimeout)
    {
        detailNumber = (detailNumber ?? "").Trim();
        if (string.IsNullOrWhiteSpace(detailNumber))
        {
            throw new InvalidOperationException("Detail number is required before opening a PDF.");
        }

        var storedPdf = await reader.LoadRenderedPdfAsync("detail", detailNumber);
        if (storedPdf is { Length: > 0 })
        {
            return CopyPdfBytesToTempAndOpen(storedPdf, detailNumber);
        }

        if (string.IsNullOrWhiteSpace(_options.BridgeRoot))
        {
            throw NoCapturedPdf(detailNumber);
        }

        var viewElementId = await reader.GetCanonicalViewElementIdAsync(detailNumber);
        if (viewElementId is null)
        {
            throw new InvalidOperationException($"No drawing view is recorded for {detailNumber}; it cannot be exported as a PDF from the catalog.");
        }

        try
        {
            await AssertDocumentActiveAsync("export catalog PDF", bridgeTimeout);
        }
        catch (Exception ex) when (IsBridgeUnavailable(ex))
        {
            throw NoCapturedPdf(detailNumber, ex);
        }

        var exportFolder = Path.Combine(_options.BridgeRoot, "exports", "standard-details-views");

        BridgeReply reply;
        try
        {
            Directory.CreateDirectory(exportFolder);
            reply = await _bridge.SendAsync(new
            {
                verb = "exportviews",
                folder = exportFolder,
                colors = "color",
                views = new[] { new { id = viewElementId.Value, key = detailNumber } }
            }, bridgeTimeout);
        }
        catch (Exception ex) when (IsBridgeUnavailable(ex))
        {
            throw NoCapturedPdf(detailNumber, ex);
        }

        var exportedPdf = ResolveExportedViewPdf(reply.Result, viewElementId.Value, detailNumber);
        if (!File.Exists(exportedPdf))
        {
            throw new InvalidOperationException($"Drafter exported '{detailNumber}' to '{exportedPdf}', but the app could not read the PDF from that share path.");
        }

        return CopyPdfToTempAndOpen(exportedPdf, detailNumber);
    }

    private static InvalidOperationException NoCapturedPdf(string detailNumber, Exception? inner = null)
        => new($"No PDF captured for {detailNumber} yet. Publish to capture it, or open Drafter/Revit for a one-time live export.", inner);

    private async Task AssertAuthoringActiveAsync(string stage, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout);
        var expected = System.IO.Path.GetFileNameWithoutExtension(_options.AuthoringPath);
        if (!string.IsNullOrWhiteSpace(expected)
            && !string.IsNullOrWhiteSpace(reply.ActiveDoc)
            && reply.ActiveDoc.Contains(expected, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var activeDoc = string.IsNullOrWhiteSpace(reply.ActiveDoc) ? "(none)" : reply.ActiveDoc;
        throw new InvalidOperationException($"Drafter active document is {activeDoc}; expected AUTHORING '{expected}' before {stage}.");
    }

    private async Task AssertDocumentActiveAsync(string stage, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout);
        if (!string.IsNullOrWhiteSpace(reply.ActiveDoc))
        {
            return;
        }

        throw new InvalidOperationException($"Drafter bridge has no active Revit document before {stage}.");
    }

    private async Task<IReadOnlyList<BridgeSheet>> QuerySheetsAsync(TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new
        {
            verb = "query",
            kind = "sheets"
        }, bridgeTimeout);

        var sheets = new List<BridgeSheet>();
        foreach (var item in EnumerateResultItems(reply.Result, "sheets", "items", "results"))
        {
            if (!TryGetInt64(item, "id", out var id))
            {
                continue;
            }

            var views = new List<BridgeSheetView>();
            if (TryGetProperty(item, "views", out var viewArray) && viewArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var view in viewArray.EnumerateArray())
                {
                    if (TryGetInt64(view, "id", out var viewId))
                    {
                        views.Add(new BridgeSheetView(viewId, TryGetString(view, "name") ?? ""));
                    }
                }
            }

            sheets.Add(new BridgeSheet(
                id,
                TryGetString(item, "number") ?? "",
                TryGetString(item, "name") ?? "",
                views));
        }

        return sheets;
    }

    private static string ResolveExportedViewPdf(JsonElement result, long viewElementId, string detailNumber)
    {
        if (TryGetBool(result, "exists", out var topExists) && !topExists)
        {
            throw new InvalidOperationException($"Drafter did not export view '{detailNumber}'.");
        }

        if (TryFindViewExportItem(result, viewElementId, detailNumber, out var item))
        {
            if (TryGetBool(item, "exists", out var itemExists) && !itemExists)
            {
                throw new InvalidOperationException($"Drafter did not export view '{detailNumber}'.");
            }

            if (TryGetString(item, "pdf") is { Length: > 0 } itemPdf)
            {
                return itemPdf;
            }
        }

        if (TryGetString(result, "pdf") is { Length: > 0 } pdf)
        {
            return pdf;
        }

        throw new InvalidOperationException($"Drafter export for view '{detailNumber}' did not return a PDF path.");
    }

    private static bool TryFindViewExportItem(JsonElement result, long viewElementId, string detailNumber, out JsonElement item)
    {
        item = default;
        var fallback = default(JsonElement);
        var count = 0;
        foreach (var candidate in EnumerateResultItems(result, "views", "items", "results"))
        {
            count++;
            fallback = candidate;
            if ((TryGetInt64(candidate, "id", out var id) && id == viewElementId)
                || string.Equals(TryGetString(candidate, "key"), detailNumber, StringComparison.OrdinalIgnoreCase)
                || string.Equals(TryGetString(candidate, "detailNumber"), detailNumber, StringComparison.OrdinalIgnoreCase))
            {
                item = candidate;
                return true;
            }
        }

        if (count == 1)
        {
            item = fallback;
            return true;
        }

        return false;
    }

    private static string CopyPdfToTempAndOpen(string exportedPdf, string identity)
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "KOR-StandardDetails");
        Directory.CreateDirectory(tempFolder);
        CleanOldTempPdfs(tempFolder);

        var tempPath = Path.Combine(tempFolder, $"{SanitizeFileName(identity)}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        File.Copy(exportedPdf, tempPath, overwrite: true);

        OpenTempPdf(tempPath);
        return tempPath;
    }

    // Internal: the review set (ReviewSetComposer) opens through the same temp folder and handler.
    internal static string CopyPdfBytesToTempAndOpen(byte[] pdfBytes, string identity)
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "KOR-StandardDetails");
        Directory.CreateDirectory(tempFolder);
        CleanOldTempPdfs(tempFolder);

        var tempPath = Path.Combine(tempFolder, $"{SanitizeFileName(identity)}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        File.WriteAllBytes(tempPath, pdfBytes);
        OpenTempPdf(tempPath);
        return tempPath;
    }

    private static void OpenTempPdf(string tempPath)
    {
        Kor.Operations.Shared.ShellOpen.Path(tempPath);
    }

    private static void CleanOldTempPdfs(string tempFolder)
    {
        try
        {
            var cutoff = DateTime.UtcNow.Subtract(TempPdfRetention);
            foreach (var file in Directory.EnumerateFiles(tempFolder, "*.pdf", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    // Best-effort temp cleanup only.
                }
            }
        }
        catch
        {
            // Best-effort temp cleanup only.
        }
    }

    private static string SanitizeFileName(string sheetNumber)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(sheetNumber.Trim()
            .Select(ch => invalid.Contains(ch) ? '-' : ch)
            .ToArray());
        cleaned = Regex.Replace(cleaned, @"\s+", "-");
        cleaned = Regex.Replace(cleaned, "-{2,}", "-").Trim('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "sheet" : cleaned;
    }

    private static bool IsBridgeUnavailable(Exception ex)
        => ex is TimeoutException
           || ex is IOException
           || ex is UnauthorizedAccessException
           || ex is InvalidOperationException invalid
              && (invalid.Message.Contains("Could not queue Drafter bridge command", StringComparison.OrdinalIgnoreCase)
                  || invalid.Message.Contains("no active Revit document", StringComparison.OrdinalIgnoreCase));

    // View Prefix ("KOR-D-#####") read over getparams, the same reader MasterPublisher uses.
    // If one view is omitted from an otherwise valid reply, the view-name fallback and Revit's
    // one-sheet rule still catch duplicate placement.
    private async Task<IReadOnlyDictionary<long, string>> GetViewPrefixesAsync(IEnumerable<long> viewIds, TimeSpan bridgeTimeout)
    {
        var prefixes = new Dictionary<long, string>();
        var batch = new List<long>(ParameterBatchSize);
        foreach (var id in viewIds)
        {
            batch.Add(id);
            if (batch.Count == ParameterBatchSize)
            {
                await ReadPrefixBatchAsync(batch, prefixes, bridgeTimeout);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            await ReadPrefixBatchAsync(batch, prefixes, bridgeTimeout);
        }

        return prefixes;
    }

    private async Task ReadPrefixBatchAsync(IReadOnlyList<long> ids, IDictionary<long, string> prefixes, TimeSpan bridgeTimeout)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var reply = await _bridge.SendAsync(new { verb = "getparams", ids = ids.ToArray() }, bridgeTimeout);
        foreach (var item in EnumerateResultItems(reply.Result, "elements", "items", "results"))
        {
            if (TryGetInt64(item, "id", out var id) && TryReadViewPrefix(item, out var prefix))
            {
                prefixes[id] = prefix;
            }
        }
    }

    private sealed record BridgeSheet(long Id, string Number, string Name, IReadOnlyList<BridgeSheetView> Views);
    private sealed record BridgeSheetView(long Id, string Name);
}

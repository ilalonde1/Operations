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
    internal const string NoPdfMade = "No PDF was made.";
    private static readonly TimeSpan TempPdfRetention = TimeSpan.FromDays(1);
    private const string TempPdfStamp = "yyyyMMdd-HHmmss";
    /// <summary>The name has whole seconds, and the file is written just after it is named. A slower write only means it stays.</summary>
    internal static readonly TimeSpan WriteTolerance = TimeSpan.FromSeconds(3);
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

    /// <summary>The page Open PDF gives: a detail with its strip, a sheet as it is stored.</summary>
    internal static byte[] OwnPage(ReviewSetItem detail, bool isSheet, byte[] pdf, DateTime? capturedAtUtc)
        => isSheet ? pdf : ReviewSetComposer.BuildSingle(detail with { Pdf = pdf, CapturedAtUtc = capturedAtUtc });

    /// <param name="detail">What the page's strip says of it (ReviewSetComposer.BuildSingle); its Pdf is read here. A sheet opens as it
    /// is stored: its own title block names it, and a strip would change the size it prints at.</param>
    internal async Task<string> OpenDetailPdfAsync(ReviewSetItem detail, bool isSheet, KorStandardsReadRepository reader, TimeSpan bridgeTimeout)
    {
        var detailNumber = detail.DetailNumber.Trim();
        if (string.IsNullOrWhiteSpace(detailNumber))
        {
            throw new InvalidOperationException("Detail number is required before opening a PDF.");
        }

        var (storedPdf, capturedAtUtc) = await reader.LoadRenderedPdfAndDateAsync("detail", detailNumber);
        if (storedPdf is { Length: > 0 })
        {
            return CopyPdfBytesToTempAndOpen(OwnPage(detail, isSheet, storedPdf, capturedAtUtc), detailNumber);
        }

        if (string.IsNullOrWhiteSpace(_options.BridgeRoot))
        {
            throw NoCapturedPdf(detailNumber);
        }

        var viewElementId = await reader.GetCanonicalViewElementIdAsync(detailNumber);
        var binding = (await reader.LoadCatalogueBindingAsync(includeRetired: true)).FirstOrDefault(x =>
            viewElementId is not null && x.ViewElementId == viewElementId
            && string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase));
        if (viewElementId is null || binding is null)
        {
            throw new InvalidOperationException($"The catalogue does not say which drawing {detailNumber} is. {NoPdfMade}");
        }

        var exported = await ExportDetailPdfAsync(detailNumber, viewElementId.Value, binding.ViewName, bridgeTimeout);
        return CopyPdfBytesToTempAndOpen(OwnPage(detail, isSheet, await File.ReadAllBytesAsync(exported), DateTime.UtcNow), detailNumber);
    }

    /// <summary>Exports one detail's drawing from the AUTHORING file - opened by its path and current, never whatever is active - and
    /// only when the view still has the name the catalogue records: a view id alone could be another drawing.</summary>
    internal Task<string> ExportDetailPdfAsync(string detailNumber, long viewElementId, string viewName, TimeSpan bridgeTimeout)
        => new AuthoringFile(_bridge, _options).WithCurrentAsync(NoPdfMade, async reads =>
        {
            var view = (await reads.ViewsAsync()).FirstOrDefault(x => x.Id == viewElementId)
                ?? throw reads.Stop($"The drawing for {detailNumber} is not in the authoring file.");
            if (!string.Equals(view.Name, viewName, StringComparison.Ordinal))
            {
                throw reads.Stop($"The drawing for {detailNumber} is named \"{view.Name}\" in the authoring file, but the catalogue has \"{viewName}\". Rename it back, save and close the file, then try again.");
            }

            var folder = Path.Combine(_options.BridgeRoot, "exports", "standard-details-views");
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw reads.Stop("The Revit computer's PDF folder cannot be reached. Check that you are on the office network.", ex);
            }

            var reply = await reads.SendAsync(new
            {
                verb = "exportviews",
                docPath = reads.DocPath,
                folder,
                colors = "color",
                views = new[] { new { id = viewElementId, key = detailNumber } }
            }, $"make the PDF of {detailNumber}");

            if (!MasterPublisher.TryResolveExportedViewPdf(reply.Result, viewElementId, detailNumber, singleViewRequest: true, out var pdf, out var why))
            {
                _bridge.Log.Warning("Standard Details: the PDF of {DetailNumber} was not exported: {Why}", detailNumber, why);
                throw reads.Stop($"Revit could not make the PDF of {detailNumber}. The app's log says why.");
            }

            return File.Exists(pdf) ? pdf : throw reads.Stop($"Revit made the PDF of {detailNumber}, but it cannot be reached from this PC.");
        }, bridgeTimeout);

    private static InvalidOperationException NoCapturedPdf(string detailNumber)
        => new($"There is no PDF of {detailNumber} yet. Publishing to the master makes it.");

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

    // Internal: the review set (ReviewSetComposer) opens through the same temp folder and handler.
    internal static string CopyPdfBytesToTempAndOpen(byte[] pdfBytes, string identity)
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "KOR-StandardDetails");
        Directory.CreateDirectory(tempFolder);
        CleanOldTempPdfs(tempFolder);

        var tempPath = FreeTempPath(tempFolder, SanitizeFileName(identity), DateTime.Now);
        File.WriteAllBytes(tempPath, pdfBytes);
        OpenTempPdf(tempPath);
        return tempPath;
    }

    /// <summary>A name no file has: the same second comes twice when the clocks go back, and the first PDF may be marked up.</summary>
    internal static string FreeTempPath(string tempFolder, string name, DateTime at)
    {
        while (true)
        {
            var path = Path.Combine(tempFolder, $"{name}-{at.ToString(TempPdfStamp, CultureInfo.InvariantCulture)}.pdf");
            if (!File.Exists(path)) return path;
            at = at.AddSeconds(1);
        }
    }

    /// <summary>What opens a finished PDF; a test reads the file instead.</summary>
    internal static Action<string> OpenTempPdf { get; set; } = Kor.Operations.Shared.ShellOpen.Path;

    /// <summary>Deletes yesterday's PDFs nobody has changed. A PDF someone marked up and saved here is theirs and stays.</summary>
    internal static void CleanOldTempPdfs(string tempFolder)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(tempFolder, "*.pdf", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (MayDelete(Path.GetFileName(file), File.GetLastWriteTimeUtc(file), DateTime.UtcNow, TimeZoneInfo.Local)) File.Delete(file);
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

    /// <summary>True only for a PDF over a day old that is still as the app wrote it: last written within
    /// <see cref="WriteTolerance"/> of the time that ends its name. Written later, it has been changed; written earlier, or with
    /// no such time at the very end of its name (renamed, copied), nobody can tell, and it stays. A time in the hour the clocks
    /// repeat is read as the first of the two, so a change is seen there too; one made in the second simply stays. Not seen: a change
    /// saved within those 3 seconds.</summary>
    internal static bool MayDelete(string fileName, DateTime lastWriteUtc, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (nowUtc - lastWriteUtc <= TempPdfRetention) return false;
        var stamp = Regex.Match(fileName, @"-([0-9]{8}-[0-9]{6})\.pdf\z");
        if (!stamp.Success || !DateTime.TryParseExact(stamp.Groups[1].Value, TempPdfStamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var made)
            || zone.IsInvalidTime(made))
        {
            return false;
        }

        var offset = zone.IsAmbiguousTime(made) ? zone.GetAmbiguousTimeOffsets(made).Max() : zone.GetUtcOffset(made);
        return (lastWriteUtc - (made - offset)).Duration() <= WriteTolerance;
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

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
    /// F07 (audit 18 Dec): a REJECTED detail or sheet (its status "Rejected", or the engineer's "Rejected: not a standard") is marked
    /// REJECTED across the page, so a printed or forwarded copy says so too.
    internal static byte[] OwnPage(ReviewSetItem detail, bool isSheet, byte[] pdf, DateTime? capturedAtUtc)
    {
        var page = isSheet ? pdf : ReviewSetComposer.BuildSingle(detail with { Pdf = pdf, CapturedAtUtc = capturedAtUtc });
        return IsRejected(detail.Status) ? StatusWatermarkRenderer.Watermark(page, RejectedMark) : page;
    }

    internal const string RejectedMark = "REJECTED";

    internal static bool IsRejected(string? status) => status is { } s && s.StartsWith("Rejected", StringComparison.Ordinal);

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
            throw NoCapturedPdf(detailNumber, isSheet);
        }

        var (viewElementId, viewName) = await DrawingOfAsync(reader, detailNumber, NoPdfMade);
        var exported = await ExportDetailPdfAsync(detailNumber, viewElementId, viewName, bridgeTimeout);
        return CopyPdfBytesToTempAndOpen(OwnPage(detail, isSheet, await File.ReadAllBytesAsync(exported), DateTime.UtcNow), detailNumber);
    }

    /// <summary>The drawing the catalogue binds a detail to: its canonical view's id and the name recorded with it.</summary>
    private static async Task<(long ViewElementId, string ViewName)> DrawingOfAsync(KorStandardsReadRepository reader, string detailNumber, string nothing)
    {
        var viewElementId = await reader.GetCanonicalViewElementIdAsync(detailNumber);
        var binding = (await reader.LoadCatalogueBindingAsync(includeRetired: true)).FirstOrDefault(x =>
            viewElementId is not null && x.ViewElementId == viewElementId
            && string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase));
        if (viewElementId is null || binding is null)
        {
            throw new InvalidOperationException($"The catalogue does not say which drawing {detailNumber} is. {nothing}");
        }

        return (viewElementId.Value, binding.ViewName);
    }

    // ---------------------------------------------------------------- Export to CAD (#156958, plan PLAN-SD-REVIT-TO-CAD route A)

    /// <summary>The saved Revit export setup that writes the office's JBP_ layer names (2,340 layer rules, 17 Dec read). Never left
    /// out: without it Revit writes its own AIA names (A-DETL, G-ANNO-TEXT), which is what drafting does not want.</summary>
    internal const string KorCadSetup = "KOR_STANDARD CAD EXPORT";
    internal const string NoCadMade = "No CAD file was made.";

    /// <summary>One catalogue detail out of the published MASTER (F08) as a finished DWG at <paramref name="saveTo"/>: the drawing the
    /// catalogue binds it to, read as Open PDF reads it.</summary>
    internal async Task<string> ExportCadAsync(string detailNumber, KorStandardsReadRepository reader, string saveTo, TimeSpan bridgeTimeout)
    {
        detailNumber = detailNumber.Trim();
        if (string.IsNullOrWhiteSpace(detailNumber))
        {
            throw new InvalidOperationException("Detail number is required before exporting to CAD.");
        }

        await RequireApprovedForCadAsync(reader, detailNumber);
        var (viewElementId, viewName) = await DrawingOfAsync(reader, detailNumber, NoCadMade);
        return await ExportDetailCadAsync(detailNumber, viewElementId, viewName, saveTo, bridgeTimeout);
    }

    /// <summary>F08 (audit 18 Dec), first half: a job DWG is made only of a detail the catalogue approves NOW (read at the click, not the
    /// row on screen): a rejected, pending, held or retired detail is refused. The second half (F08):
    /// the export reads the published MASTER, not AUTHORING, so an edit made in AUTHORING since the last publish is not exported.</summary>
    internal static async Task RequireApprovedForCadAsync(IMasterPublishCatalogue catalogue, string detailNumber)
    {
        var approved = await catalogue.LoadApprovedDetailNumbersAsync();
        if (!approved.Contains(detailNumber.Trim()))
            throw new AuthoringFileException($"{detailNumber.Trim()} is not an approved detail, so it is not exported for a job. Only approved details are. {NoCadMade}");
    }

    /// <summary>
    /// Exports one detail's drawing to CAD the way Open PDF exports its PDF: from the published MASTER (F08), read only under the publish lock (AuthoringFile.WithMasterAsync),
    /// and only when the view still has the name the catalogue records. ONE exportcad (bridge 1.0.82+) with the office setup
    /// <see cref="KorCadSetup"/> and the KOR finish ("kor": every line recoloured to its KOR.ctb pen, AutoCAD on the Revit computer),
    /// into a folder of its own under the bridge share's exports; the finished DWG (and any picture it links) is copied to
    /// <paramref name="saveTo"/> and the folder removed.
    /// Before anything is opened, a folder is made on the share: someone without access to it is refused in plain words. Before the
    /// export, the office setup's DWG layer rows are read (query exportsetups "setup", F36): a file without the setup, with its DWG
    /// table unreadable, or without the six governed rules (<see cref="CadLayerRules"/>) is refused, never exported with other layer names.
    /// DOES NOT: export a sheet (the office sheets are built into the MASTER at publish, not the authoring file), write a model, or
    /// check the finished DWG's layers: the setup's six governed rules are checked before the export (F36), and the reply names the setup
    /// it used, which is checked; what lands in the DWG is not read.
    /// </summary>
    internal async Task<string> ExportDetailCadAsync(string detailNumber, long viewElementId, string viewName, string saveTo, TimeSpan bridgeTimeout)
    {
        if (string.IsNullOrWhiteSpace(saveTo))
        {
            throw new InvalidOperationException($"No place to save the CAD file was chosen. {NoCadMade}");
        }

        var folder = Path.Combine(CadExportFolder(_options.BridgeRoot),
            $"{SanitizeFileName(detailNumber)}-{DateTime.Now.ToString(TempPdfStamp, CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (UnauthorizedAccessException ex)
        {
            _bridge.Log.Warning(ex, "Standard Details: Export to CAD refused, no access to {Folder}", folder);
            throw new AuthoringFileException($"Export to CAD runs on the Revit computer, and you do not have access to its folder. Ask Ian for access. {NoCadMade}", ex);
        }
        catch (IOException ex)
        {
            _bridge.Log.Warning(ex, "Standard Details: Export to CAD could not make {Folder}", folder);
            throw new AuthoringFileException($"The Revit computer's export folder cannot be reached. Check that you are on the office network. {NoCadMade}", ex);
        }

        try
        {
            // F08 (audit 18 Dec, lead ruling): from the published MASTER - what drafters place and what the PDFs were captured from - read
            // only under the publish lock, never AUTHORING, where an approved detail may already hold edits nobody has approved.
            var dwg = await new AuthoringFile(_bridge, _options).WithMasterAsync(NoCadMade, async reads =>
            {
                var view = (await reads.ViewsAsync()).FirstOrDefault(x => x.Id == viewElementId)
                    ?? throw reads.Stop($"The drawing for {detailNumber} is not in the published master. It is there after the next Publish to Master.");
                if (!string.Equals(view.Name, viewName, StringComparison.Ordinal))
                {
                    throw reads.Stop($"The drawing for {detailNumber} is named \"{view.Name}\" in the published master, but the catalogue has \"{viewName}\". Tell Ian: the master needs publishing again.");
                }

                // F36 (audit 18 Dec, lead ruling 16:5x): the setup's DWG layer rows of the governed categories are read and the six rules
                // Ian approved (#156965) must be there, exactly. Replaces the name-only check: a missing setup is refused by this read too.
                BridgeReply setups;
                try
                {
                    setups = await reads.SendAsync(new { verb = "query", kind = "exportsetups", docPath = reads.DocPath, setup = KorCadSetup, categories = CadLayerRuleCategories },
                        "read the CAD export setup's layer rules");
                }
                catch (AuthoringFileException ex) when (ex.InnerException is InvalidOperationException { InnerException: null } said)
                {
                    throw reads.Stop($"The CAD export setup \"{KorCadSetup}\" of the published master could not be read ({said.Message}), so its layer names "
                        + "cannot be checked. Tell Ian.");
                }

                if (CadLayerRuleFaults(setups.Result) is { Count: > 0 } faults)
                {
                    _bridge.Log.Warning("Standard Details: the published master's export setup {Setup} is not the governed one: {Faults}", KorCadSetup, string.Join("; ", faults));
                    throw reads.Stop($"The CAD export setup \"{KorCadSetup}\" of the published master does not have the office's layer rules, so the "
                        + "DWG would not be on the JBP_ layers:\n" + string.Join("\n", faults.Select(f => "- " + f)) + "\nTell Ian.");
                }

                var reply = await reads.SendAsync(new
                {
                    verb = "exportcad",
                    docPath = reads.DocPath,
                    views = new[] { viewName },
                    folder,
                    setup = KorCadSetup,
                    kor = true
                }, $"make the CAD file of {detailNumber}");

                if (!TryResolveExportedCad(reply.Result, viewName, folder, out var file, out var pictures, out var why))
                {
                    _bridge.Log.Warning("Standard Details: the CAD file of {DetailNumber} was not exported: {Why}", detailNumber, why);
                    throw reads.Stop($"Revit could not make the CAD file of {detailNumber}. The app's log says why.");
                }

                return (file, pictures);
            }, bridgeTimeout);

            return CopyCadBack(dwg.file, dwg.pictures, saveTo, detailNumber, _bridge.Log);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _bridge.Log.Warning(ex, "Standard Details: the CAD export folder {Folder} was left on the share", folder);
            }
        }
    }

    /// <summary>
    /// The finished DWG and the pictures it links, into the folder the person chose. F09 (audit 18 Dec): a picture is never written over
    /// another file of the same name there (it may belong to another drawing): every name is checked BEFORE anything is copied, and a
    /// same-named file with other bytes refuses the whole save (one with the same bytes is simply kept). The DWG is copied first (the
    /// person agreed to replace it in the save dialog), then the pictures, never over anything; a failure part way removes what this
    /// save copied (a DWG that was there before is left as the copy left it).
    /// </summary>
    internal static string CopyCadBack(string file, IReadOnlyList<string> pictures, string saveTo, string detailNumber, Serilog.ILogger log)
    {
        var target = Path.GetDirectoryName(Path.GetFullPath(saveTo)) ?? "";
        List<string> clashes;
        try
        {
            clashes = pictures.Select(p => Path.Combine(target, Path.GetFileName(p)))
                .Zip(pictures, (there, made) => (there, made))
                .Where(x => File.Exists(x.there) && !SameBytes(x.there, x.made))
                .Select(x => Path.GetFileName(x.there)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning(ex, "Standard Details: the pictures already in {Target} could not be compared", target);
            throw new AuthoringFileException($"The folder you chose could not be checked for pictures of the same name, so nothing was saved there. Choose another place, then try again.", ex);
        }

        if (clashes.Count > 0)
            throw new AuthoringFileException($"The folder you chose already has {string.Join(", ", clashes)}, which is not the picture the CAD file of "
                + $"{detailNumber} links. Nothing was saved there: choose another folder, then try again.");

        var copied = new List<string>();
        var dwgWasThere = File.Exists(saveTo);
        try
        {
            if (target.Length > 0) Directory.CreateDirectory(target);
            File.Copy(file, saveTo, overwrite: true);
            if (!dwgWasThere) copied.Add(saveTo);
            foreach (var picture in pictures)
            {
                var there = Path.Combine(target, Path.GetFileName(picture));
                if (File.Exists(there)) continue; // the same bytes (checked above)
                File.Copy(picture, there, overwrite: false);
                copied.Add(there);
            }

            return saveTo;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var path in copied)
            {
                try { File.Delete(path); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { log.Warning(cleanup, "Standard Details: {Path} was left after a failed CAD save", path); }
            }

            log.Warning(ex, "Standard Details: the CAD file of {DetailNumber} was made but not copied to {SaveTo}", detailNumber, saveTo);
            throw new AuthoringFileException($"Revit made the CAD file of {detailNumber}, but it could not be saved to {saveTo}. Choose another place, then try again.", ex);
        }
    }

    private static bool SameBytes(string a, string b)
    {
        var x = new FileInfo(a);
        var y = new FileInfo(b);
        return x.Length == y.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }

    /// <summary>F36: the governed layer rules of <see cref="KorCadSetup"/> - the six Ian approved (#156965, 18 Dec), as the layers worker
    /// played them (lanes/2026-12-18/sd-layers/play/06-set/001-exportlayers.json, landed 6 of 6). Row labels are the bridge's
    /// ("Category" or "Category &gt; Sub", ExportLayerRules.Label) and are compared Ordinal, as the bridge keys its rows; a layer name is
    /// compared Ordinal and whole (the bridge's JBP_ prefix rule is OrdinalIgnoreCase, but these are exact governed names). Only these
    /// six rows are checked: 950 of 1,073 Lines rows are empty by Revit's design. A fixed list until the governed layer table exists.</summary>
    internal static readonly IReadOnlyList<(string Label, string Layer)> CadLayerRules = new[]
    {
        ("Lines > <Thin Lines>", "JBP_G_NOTES"),
        ("Title Blocks > <Medium Lines>", "JBP_G_TB"),
        ("Detail Items", "JBP_C_HATCH"),
        ("Lines > 3- STEEL - THIN - HIDDEN 3", "JBP_S_HIDDEN"),
        ("Lines > 3- STEEL - PLATE - SOLID", "JBP_S_STEEL"),
        ("Lines", "JBP_G_GRAPH2"),
    };

    /// <summary>The categories the six rules live in: the only ones asked for, so the empty Lines rows of other categories never come back.</summary>
    internal static readonly string[] CadLayerRuleCategories = { "Lines", "Title Blocks", "Detail Items" };

    /// <summary>F36: what is wrong with a query exportsetups "setup" reply for <see cref="KorCadSetup"/>, one line each; empty when the
    /// setup's DWG side was read and every governed row is there on its governed layer. Refuses: the setup not listed, its DWG side
    /// unreadable (with the bridge's dwgError words), no rows in the reply, a governed row missing, or on another layer.</summary>
    internal static IReadOnlyList<string> CadLayerRuleFaults(JsonElement result)
    {
        var faults = new List<string>();
        var listed = EnumerateResultItems(result, "setups").FirstOrDefault(x => string.Equals(TryGetString(x, "name")?.Trim(), KorCadSetup, StringComparison.OrdinalIgnoreCase));
        if (listed.ValueKind != JsonValueKind.Object)
        {
            faults.Add($"the master has no setup named \"{KorCadSetup}\"");
            return faults;
        }

        if (!(listed.TryGetProperty("dwgReadable", out var readable) && readable.ValueKind == JsonValueKind.True))
        {
            faults.Add($"its DWG layer table could not be read: {TryGetString(listed, "dwgError") ?? "the Revit computer did not say whether it could (it needs KOR.Drafter bridge 1.0.86 or later)"}");
            return faults;
        }

        var rows = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Object
                   && rules.TryGetProperty("rows", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).ToList()
            : null;
        if (rows is null)
        {
            faults.Add("the Revit computer gave no layer rows for it (it needs KOR.Drafter bridge 1.0.85 or later)");
            return faults;
        }

        foreach (var (label, layer) in CadLayerRules)
        {
            var row = rows.Where(r => string.Equals(TryGetString(r, "label"), label, StringComparison.Ordinal)).ToList();
            if (row.Count == 0) faults.Add($"{label}: no layer row (it should be on {layer})");
            else if (row.Count > 1) faults.Add($"{label}: {row.Count} layer rows, so which one Revit uses cannot be told (it should be one, on {layer})");
            else if (TryGetString(row[0], "layer") is var now && !string.Equals(now, layer, StringComparison.Ordinal))
                faults.Add($"{label}: on \"{now ?? ""}\", not {layer}");
        }

        return faults;
    }

    /// <summary>The finished DWG for the ONE view asked for out of an exportcad reply: exactly one row, for that view, made with the
    /// office setup, and a file that is in <paramref name="folder"/> and there. Anything else is refused with the reason.</summary>
    internal static bool TryResolveExportedCad(JsonElement result, string viewName, string folder, out string file, out IReadOnlyList<string> pictures, out string why)
    {
        file = "";
        pictures = Array.Empty<string>();
        if (!string.Equals(TryGetString(result, "setup"), KorCadSetup, StringComparison.OrdinalIgnoreCase))
        {
            why = $"the export used setup \"{TryGetString(result, "setup") ?? "(none)"}\", not \"{KorCadSetup}\"";
            return false;
        }

        var rows = EnumerateResultItems(result, "exported").ToList();
        if (rows.Count != 1)
        {
            why = $"the reply has {rows.Count} exported rows for one view";
            return false;
        }

        var row = rows[0];
        if (!string.Equals(TryGetString(row, "view"), viewName, StringComparison.Ordinal))
        {
            why = $"the reply exported \"{TryGetString(row, "view")}\", not \"{viewName}\"";
            return false;
        }

        var made = TryGetString(row, "file") ?? "";
        if (!InFolder(made, folder) || !string.Equals(Path.GetExtension(made), ".dwg", StringComparison.OrdinalIgnoreCase) || !File.Exists(made))
        {
            why = $"the finished DWG \"{made}\" is not a file in {folder}";
            return false;
        }

        // F10 (audit 18 Dec): the KOR finish counts the pictures the drawing links that had no file (KorCadFinish "picturesLost",
        // copied into this row by the connector, 1.0.82+). Any lost picture, or a row that does not say, refuses the DWG: it would
        // open with a hole where the picture was.
        if (!TryGetInt32(row, "picturesLost", out var lost))
        {
            why = "the reply does not say whether every picture the drawing links was kept (no picturesLost)";
            return false;
        }

        if (lost != 0)
        {
            why = $"{lost} picture(s) the drawing links had no file when it was finished (picturesLost {lost})";
            return false;
        }

        var linked = new List<string>();
        if (TryGetProperty(row, "pictures", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var picture in list.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : ""))
            {
                if (!InFolder(picture, folder) || !File.Exists(picture))
                {
                    why = $"a picture the DWG links, \"{picture}\", is not a file in {folder}";
                    return false;
                }

                linked.Add(picture);
            }
        }

        file = made;
        pictures = linked;
        why = "";
        return true;
    }

    private static bool InFolder(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return string.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd('\\', '/'), Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        // silent-catch OK: a path that cannot be resolved is not in the folder; the predicate's answer is the whole result.
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The name a detail's DWG is offered under: its number and title, as a file name.</summary>
    internal static string CadFileName(string detailNumber, string title)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var name = $"{detailNumber.Trim()} {title.Trim()}".Trim();
        var cleaned = Regex.Replace(new string(name.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()), @"\s+", " ").Trim(' ', '.');
        return (string.IsNullOrWhiteSpace(cleaned) ? "detail" : cleaned) + ".dwg";
    }

    /// <summary>#156977 (Ian 18 Dec): Export to CAD is shown only on a PC that can write the Revit computer's export folder. Checked ONCE
    /// when the window opens, off the UI thread and within <paramref name="timeout"/>: the folder the export writes into
    /// (<c>&lt;BridgeRoot&gt;\exports\standard-details-cad</c>) is made if it is not there and one empty probe file is written into it and
    /// deleted. Writable is true only when that finished in time; no share, a refusal, an error or no answer in time ("unknown") is
    /// false, and the button stays hidden. Side effects (review 5633): the export folder is created on the share when it is missing (the
    /// first export would create it anyway), and a probe that has not answered in time keeps its pool thread until the share answers or
    /// fails - its answer is then ignored.</summary>
    internal static async Task<bool> CanWriteCadFolderAsync(string? bridgeRoot, TimeSpan timeout)
        => !string.IsNullOrWhiteSpace(bridgeRoot) && await WithinAsync(() => ProbeCadFolder(bridgeRoot), timeout);

    /// <summary>True only when <paramref name="probe"/> returned true within <paramref name="timeout"/>.</summary>
    internal static async Task<bool> WithinAsync(Func<bool> probe, TimeSpan timeout)
    {
        var work = Task.Run(probe);
        var first = await Task.WhenAny(work, Task.Delay(timeout));
        return first == work && work.Status == TaskStatus.RanToCompletion && work.Result;
    }

    internal static string CadExportFolder(string bridgeRoot) => Path.Combine(bridgeRoot, "exports", "standard-details-cad");

    private static bool ProbeCadFolder(string bridgeRoot)
    {
        try
        {
            var folder = CadExportFolder(bridgeRoot);
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".write-check-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // Checked once per window: the log says why Export to CAD is hidden on this PC.
            Serilog.Log.Information(ex, "Standard Details: the CAD export folder under {BridgeRoot} is not writable here; Export to CAD is hidden", bridgeRoot);
            return false;
        }
    }

    internal const string NotApproved = "It was not approved.";

    /// <summary>N01 (audit 18 Dec): whether an approval must name the drawing it approves - a detail (not a sheet) set to human-confirmed.</summary>
    internal static bool ApprovalNeedsSignature(string toConfidence, bool isSheet)
        => string.Equals(toConfidence, "human-confirmed", StringComparison.Ordinal) && !isSheet;

    /// <summary>N01 (audit 18 Dec): the ONE way an approval gets its signature. Standard Details' Approve, the Registers' Approve and the
    /// promotion outbox all call this, so none of them approves a detail without naming the drawing approved. No signature needed
    /// (a sheet, a reject, another confidence): (null, null). Not set up to reach the Revit computer: (null, the refusal) - the caller
    /// approves nothing. A drawing that cannot be read throws (AuthoringFileException or the catalogue's refusal) - nothing approved.
    /// It does NOT cover approvals made before db 210 (all unsigned; their baseline is Ian's call, the lead's to take to him).</summary>
    internal static async Task<(string? Signature, string? Refusal)> SignApprovalAsync(string detailNumber, string toConfidence, bool isSheet,
        StandardDetailsMasterPublishOptions? options, KorStandardsReadRepository? reader, TimeSpan bridgeTimeout)
    {
        if (!ApprovalNeedsSignature(toConfidence, isSheet)) return (null, null);
        if (options is not { IsConfigured: true } || reader is null) return (null, StandardDetailsWindow.ApprovalNeedsRevit);
        var signature = await new StandardDetailsSheetComposer(new DrafterBridgeClient(options.BridgeRoot), options)
            .ApprovalSignatureAsync(detailNumber, reader, bridgeTimeout);
        return (signature, null);
    }

    /// <summary>F33 (audit 18 Dec, db 210): the content signature of the drawing a gatekeeper is approving, read in the CURRENT authoring file
    /// (bridge 1.0.86 query viewsignature), so the approval names the drawing it approved and a later change sends the detail back to
    /// pending at the next publish. The view must still have the name the catalogue records.</summary>
    internal async Task<string> ApprovalSignatureAsync(string detailNumber, KorStandardsReadRepository reader, TimeSpan bridgeTimeout)
        // N02: the same bindings the publish resolves with (MasterPublisher reads them with these two arguments).
        => await ApprovalSignatureAsync(detailNumber.Trim(), await reader.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true), bridgeTimeout);

    /// <summary>N02 (audit 18 Dec): the view signed is picked as the publish's capture picks it - the authoring file's views (MasterPublisher.ViewsOf),
    /// their View Prefixes (MasterPublisher.ReadPrefixes) and the catalogue's bindings, resolved by MasterPublisher.ResolveDetailViews, then
    /// MasterPublisher.SignedViews (a drafting view first, then the lowest id). A bound view of this number renamed in the file stops it, as before.</summary>
    internal Task<string> ApprovalSignatureAsync(string detailNumber, IReadOnlyList<CatalogueBindingRow> bindings, TimeSpan bridgeTimeout)
        => new AuthoringFile(_bridge, _options).WithCurrentAsync(NotApproved, async reads =>
        {
            var views = MasterPublisher.ViewsOf((await reads.SendAsync(new { verb = "query", kind = "views", docPath = reads.DocPath }, "list the drawings")).Result);
            // As the publish refuses an approved detail's binding: renamed in the file, or its view gone (then no other view is signed instead).
            var refused = MasterPublisher.BindingRefusals(views,
                    bindings.Where(b => string.Equals(b.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase)).ToList(),
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { detailNumber })
                .FirstOrDefault();
            if (refused is { NameInFile: { } nameInFile })
                throw reads.Stop($"The drawing for {detailNumber} is named \"{nameInFile}\" in the authoring file, but the catalogue has \"{refused.BoundName}\". Rename it back, save and close the file, then try again.");
            if (refused is not null)
                throw reads.Stop($"The drawing for {detailNumber} is not in the authoring file.");
            var prefixes = new Dictionary<long, string>();
            foreach (var ids in views.Select(v => v.Id).Chunk(MasterPublisher.PrefixBatchSize))
                MasterPublisher.ReadPrefixes((await reads.SendAsync(new { verb = "getparams", docPath = reads.DocPath, ids }, "read the drawings' detail numbers")).Result, ids, prefixes);
            var resolved = MasterPublisher.ResolveDetailViews(views.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First().Name), prefixes, bindings);
            var viewElementId = MasterPublisher.SignedViews(resolved, views)
                .FirstOrDefault(x => string.Equals(x.DetailNumber, detailNumber, StringComparison.OrdinalIgnoreCase))?.ViewElementId
                ?? throw reads.Stop($"The drawing for {detailNumber} is not in the authoring file.");
            var reply = await reads.SendAsync(new { verb = "query", kind = "viewsignature", docPath = reads.DocPath, viewId = viewElementId }, $"read the drawing of {detailNumber}");
            return MasterPublisher.SignatureOf(reply.Result)
                ?? throw reads.Stop($"The Revit computer gave no signature for the drawing of {detailNumber} (it needs KOR.Drafter bridge 1.0.86 or later). Tell Ian.");
        }, bridgeTimeout);

    /// <summary>What Open PDF asks exportviews for when no PDF is stored: black and white, the word the publish's capture sends.</summary>
    internal const string PdfColours = "bw";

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
                // F11 (audit 18 Dec): black lines, as every stored drawing is captured (MasterPublisher's "bw", Jim 16 Dec: yellow
                // cannot be read on white). It asked for "color", which the connector honours.
                colors = PdfColours,
                views = new[] { new { id = viewElementId, key = detailNumber } }
            }, $"make the PDF of {detailNumber}");

            if (!MasterPublisher.TryResolveExportedViewPdf(reply.Result, viewElementId, detailNumber, singleViewRequest: true, out var pdf, out var why))
            {
                _bridge.Log.Warning("Standard Details: the PDF of {DetailNumber} was not exported: {Why}", detailNumber, why);
                throw reads.Stop($"Revit could not make the PDF of {detailNumber}. The app's log says why.");
            }

            return File.Exists(pdf) ? pdf : throw reads.Stop($"Revit made the PDF of {detailNumber}, but it cannot be reached from this PC.");
        }, bridgeTimeout);

    /// <summary>F11 (audit 18 Dec): it said "Publishing to the master makes it" for every row - untrue for a sheet (a publish captures
    /// the approved details only, never a sheet) and for a detail not yet approved.</summary>
    internal static InvalidOperationException NoCapturedPdf(string detailNumber, bool isSheet)
        => new(isSheet
            ? $"There is no stored PDF of the sheet {detailNumber}. Publishing to the master does not make a sheet's PDF. Tell Ian."
            : $"There is no PDF of {detailNumber} yet. Publishing to the master makes it once the detail is approved.");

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

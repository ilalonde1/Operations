#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
// The bridge-reply readers and the KOR-D pattern live in BridgeJson, imported unqualified so the
// call sites below read exactly as they did when this class carried its own private copies.
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

internal sealed record StandardDetailsMasterPublishOptions(
    string AuthoringPath,
    string MasterPath,
    string BridgeRoot)
{
    internal bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AuthoringPath)
        && !string.IsNullOrWhiteSpace(MasterPath)
        && !string.IsNullOrWhiteSpace(BridgeRoot);
}

internal sealed record MasterPublishRemovedView(long ViewId, string DetailNumber, string ViewName);

internal sealed record MasterPublishPdfCaptureResult(
    int TargetCount,
    int CapturedCount,
    int SkippedCount,
    int FailedCount,
    IReadOnlyList<string> Failures)
{
    internal static MasterPublishPdfCaptureResult Empty { get; } = new(0, 0, 0, 0, Array.Empty<string>());

    internal bool IsComplete => FailedCount == 0 && Failures.Count == 0 && SkippedCount == 0 && CapturedCount == TargetCount;

    internal void EnsurePublishAllowed(bool allowPdfCaptureFailures = false)
    {
        if (!IsComplete && !allowPdfCaptureFailures)
        {
            throw new MasterPublishPdfCaptureException(this);
        }
    }
}

internal sealed class MasterPublishPdfCaptureException : InvalidOperationException
{
    internal MasterPublishPdfCaptureException(MasterPublishPdfCaptureResult capture)
        : base($"Publish refused because PDF capture is incomplete ({capture.CapturedCount}/{capture.TargetCount} stored, "
            + (capture.SkippedCount > 0 ? $"{capture.SkippedCount} skipped, " : "")
            + $"{capture.FailedCount} failure(s)). MASTER was not replaced."
            + Environment.NewLine + string.Join(Environment.NewLine, capture.Failures))
    {
    }
}

internal sealed record MasterPublishResult(
    int ApprovedCount,
    int AuthoringDetailCount,
    int MasterDetailCount,
    IReadOnlyList<MasterPublishRemovedView> RemovedViews,
    IReadOnlyList<string> ApprovedMissingFromAuthoring,
    MasterPublishPdfCaptureResult PdfCapture,
    bool Verified,
    string? BackupPath = null,
    MasterPublishSheetBuild? SheetBuild = null,
    MasterPublishTempBackups? TempBackups = null)
{
    internal bool PdfCaptureComplete => PdfCapture.IsComplete;

    /// <summary>The MASTER was replaced but what it holds was not recorded: the next publish's drift check would compare it with
    /// the build before. Never swallowed - the summary leads with it.</summary>
    internal string? BuildRecordFailure => SheetBuild?.RecordFailure;
}

/// <summary>The catalogue reads a publish makes (KorStandardsReadRepository; a test supplies its own).</summary>
internal interface IMasterPublishCatalogue
{
    Task<IReadOnlySet<string>> LoadApprovedDetailNumbersAsync();

    Task<IReadOnlyList<CatalogueBindingRow>> LoadCatalogueBindingAsync(bool includeSheets = true, bool includeRetired = false);

    Task<OfficeBuild?> LoadLastOfficeBuildAsync(string document);

    Task<IReadOnlyList<OfficeLayoutRow>> LoadOfficeLayoutAsync();
}

/// <summary>The writes a publish makes (KorStandardsPromoterRepository; a test supplies its own).</summary>
internal interface IMasterPublishRecorder
{
    Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings, string source, string changedBy, string basis,
        Func<string?> replaceMaster, Action<string?> restoreMaster,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null);

    Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
        string? note, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null);

    Task<OfficeBuildRecordResult> SaveOfficeLayoutAsync(IReadOnlyList<OfficeLayoutSheetSave> sheets, string document,
        IReadOnlyList<OfficeBuildPlacement> read, string? note, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null);
}

internal sealed class MasterPublisher
{
    private const int ParameterBatchSize = 300;
    private const int PdfCaptureBatchSize = 125;

    /// <summary>
    /// The least time any sheetlayout request (the MASTER drift check, the apply and the read on the temp copy) is given:
    /// 20 minutes. Measured on KOR-302N, Revit 2024, on copies of the 602-placement MASTER (bridge log, 7-8 Dec 2026): the
    /// first sheetlayout request after a document is opened is cold - Revit regenerates the 61 sheets on the first box read -
    /// and the check took 241,914 to 243,901 ms (4 runs); the apply (the first sheet read on the freshly saved temp copy)
    /// took 242,205 ms with 0 moves and 494,077 ms with 1 move (bridge 1.0.75, before apply's re-check was cut to the
    /// touched sheets); the warm read took 3,519 ms. 20 minutes is about 2.4x the slowest measured request; the caller's
    /// timeout is used instead when it is longer.
    /// </summary>
    internal static readonly TimeSpan MinimumSheetLayoutTimeout = TimeSpan.FromMinutes(20);

    private static TimeSpan SheetLayoutTimeout(TimeSpan bridgeTimeout)
        => bridgeTimeout > MinimumSheetLayoutTimeout ? bridgeTimeout : MinimumSheetLayoutTimeout;

    private readonly DrafterBridgeClient _bridge;
    private readonly IMasterPublishCatalogue _standardsRepository;
    private readonly StandardDetailsMasterPublishOptions _options;
    private readonly IMasterPublishRecorder? _promoterRepository;
    private readonly Action<string>? _reportProgress;

    internal MasterPublisher(
        DrafterBridgeClient bridge,
        IMasterPublishCatalogue standardsRepository,
        StandardDetailsMasterPublishOptions options)
        : this(bridge, standardsRepository, options, null, null)
    {
    }

    internal MasterPublisher(
        DrafterBridgeClient bridge,
        IMasterPublishCatalogue standardsRepository,
        StandardDetailsMasterPublishOptions options,
        IMasterPublishRecorder? promoterRepository,
        Action<string>? reportProgress)
    {
        _bridge = bridge;
        _standardsRepository = standardsRepository;
        _options = options;
        _promoterRepository = promoterRepository;
        _reportProgress = reportProgress;
    }

    internal async Task<MasterPublishResult> PublishAsync(TimeSpan bridgeTimeout, string changedBy, bool allowPdfCaptureFailures = false)
    {
        ValidateOptions();

        var masterRevitDirectory = Path.GetDirectoryName(Path.GetFullPath(_options.MasterPath))
            ?? throw new InvalidOperationException("MASTER path must include a directory.");

        var tempMasterPath = Path.Combine(
            masterRevitDirectory,
            $"{Path.GetFileNameWithoutExtension(_options.MasterPath)}.publishing.{DateTime.UtcNow:yyyyMMddHHmmss}.{Guid.NewGuid():N}{Path.GetExtension(_options.MasterPath)}");

        var tempDocToken = Path.GetFileNameWithoutExtension(tempMasterPath);
        var controllerMasterPath = ResolveControllerFilePath(_options.MasterPath);
        var controllerTempMasterPath = ResolveControllerFilePath(tempMasterPath);
        var controllerMasterDirectory = Path.GetDirectoryName(controllerMasterPath)
            ?? throw new InvalidOperationException("MASTER controller path must include a directory.");
        Directory.CreateDirectory(controllerMasterDirectory);
        using var publishLock = AcquirePublishLock(controllerMasterPath, out var previousLock);

        var tempDocumentMayBeOpen = false;
        var liveMasterReplaced = false;
        var commitStarted = false;
        var failureRecorded = false;
        try
        {
            var session = await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout);
            var sourceFile = await _bridge.SendAsync(new { verb = "query", kind = "fileinfo", path = _options.AuthoringPath }, bridgeTimeout);
            var masterFile = await _bridge.SendAsync(new { verb = "query", kind = "fileinfo", path = _options.MasterPath }, bridgeTimeout);
            RequireCompatibleRevitVersion(TryGetString(session.Result, "revit"),
                TryGetString(sourceFile.Result, "format"), TryGetString(masterFile.Result, "format"));
            await OpenAuthoringAsync(bridgeTimeout);

            var approved = await _standardsRepository.LoadApprovedDetailNumbersAsync();
            if (approved.Count == 0)
            {
                throw new InvalidOperationException("Publish to MASTER refused because the approved detail set is empty.");
            }

            var bindings = await _standardsRepository.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true);
            var detailNumbers = bindings.Where(x => x.ViewElementId is not null)
                .GroupBy(x => x.ViewElementId!.Value)
                .ToDictionary(g => g.Key, g => g.First().DetailNumber);

            // Before anything is prepared or written: has the MASTER been edited in Revit since the last build was recorded?
            var drift = await CheckMasterAgainstLastBuildAsync(session.Result, detailNumbers, bridgeTimeout);
            var lastBuild = drift.Build;

            var initialViews = await QueryViewsAsync(_options.AuthoringPath, bridgeTimeout);
            var initialPrefixes = await GetViewPrefixesAsync(initialViews.Select(x => x.Id), _options.AuthoringPath, bridgeTimeout);
            var authoringDetails = ResolveDetailViews(initialViews.ToDictionary(x => x.Id, x => x.Name), initialPrefixes, bindings);
            if (authoringDetails.Count == 0)
            {
                throw new InvalidOperationException("Publish to MASTER refused because AUTHORING contains no KOR-D detail views.");
            }

            var authoringDetailNumbers = authoringDetails
                .Select(x => x.DetailNumber)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var approvedMissingFromAuthoring = approved
                .Where(x => !authoringDetailNumbers.Contains(x))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            RequireApprovedDetails(approved, authoringDetails, "AUTHORING");

            var toRemove = authoringDetails
                .Where(x => !approved.Contains(x.DetailNumber))
                .OrderBy(x => x.DetailNumber, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ViewName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (toRemove.Count == authoringDetails.Count)
            {
                throw new InvalidOperationException("Publish to MASTER refused because it would remove every KOR-D detail view.");
            }

            // Check the complete source against the catalogue before the first model write. layout:true - the connector also
            // reads the office sheet layout from the database itself and binds it to the permit (bridge 1.0.74, row 9670).
            var prepared = await _bridge.SendAsync(new
            {
                verb = "preparestandarddetailspublish", authoringPath = _options.AuthoringPath,
                masterPath = _options.MasterPath, candidatePath = tempMasterPath, confirmed = true, changedBy, layout = true,
            }, bridgeTimeout);
            var permit = TryGetString(prepared.Result, "permit")
                ?? throw new InvalidOperationException("Revit did not authorize the checked publishing operation.");
            var checkedApproved = prepared.Result.GetProperty("approved").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var checkedRemove = prepared.Result.GetProperty("remove").EnumerateArray().Select(x => x.GetInt64()).OrderBy(x => x);
            if (!approved.SetEquals(checkedApproved) || !toRemove.Select(x => x.ViewId).OrderBy(x => x).SequenceEqual(checkedRemove))
                throw new InvalidOperationException("Operations and Revit read different catalogue contents. No model was changed; refresh and publish again.");
            if (!TryGetInt32(prepared.Result, "layoutSheets", out var layoutSheets) || layoutSheets <= 0
                || !TryGetInt32(prepared.Result, "layoutPlacements", out var layoutPlacements) || layoutPlacements <= 0)
                throw new InvalidOperationException("The Revit connector did not bind the office sheet layout to this publish (it needs KOR.Drafter bridge 1.0.74 or later). No model was changed.");
            tempDocumentMayBeOpen = true;
            await SaveDocumentAsync(tempMasterPath, _options.AuthoringPath, permit, bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "initial temp save", bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "delete", bridgeTimeout);
            if (toRemove.Count > 0)
            {
                await _bridge.SendAsync(new { verb = "delete", docPath = tempMasterPath, publishPermit = permit, ids = toRemove.Select(x => x.ViewId).ToArray() }, bridgeTimeout);
            }

            // Build the standard sheets from the layout the permit bound at prepare time. The permit accepts exactly these keys:
            // the layout is never one this request supplies.
            await AssertTempMasterActiveAsync(tempDocToken, "sheet build", bridgeTimeout);
            var applied = await _bridge.SendAsync(new { verb = "sheetlayout", mode = "apply", docPath = tempMasterPath, publishPermit = permit }, SheetLayoutTimeout(bridgeTimeout));
            var buildFindings = OfficeBuildPayload.Findings(applied.Result, detailNumbers);
            var buildMoves = OfficeBuildPayload.Moves(applied.Result, detailNumbers);
            if (!TryGetBool(applied.Result, "applied", out var sheetsBuilt) || !sheetsBuilt)
                throw new InvalidOperationException("The standard sheets could not be built: "
                    + (TryGetString(applied.Result, "refused") ?? "the connector did not confirm the build")
                    + ". MASTER was not replaced." + Environment.NewLine
                    + string.Join(Environment.NewLine, buildFindings.Select(f => "- " + f.Describe())));

            await AssertTempMasterActiveAsync(tempDocToken, "post-delete save", bridgeTimeout);
            await SaveDocumentAsync(tempMasterPath, tempMasterPath, permit, bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "verification", bridgeTimeout);

            var verifiedViews = await QueryViewsAsync(tempMasterPath, bridgeTimeout);
            var verifiedPrefixes = await GetViewPrefixesAsync(verifiedViews.Select(x => x.Id), tempMasterPath, bridgeTimeout);
            var verifiedDetails = ResolveDetailViews(verifiedViews.ToDictionary(x => x.Id, x => x.Name), verifiedPrefixes, bindings);
            RequireApprovedDetails(approved, verifiedDetails, "the prepared MASTER");
            var strayDetails = verifiedDetails
                .Where(x => !approved.Contains(x.DetailNumber))
                .OrderBy(x => x.DetailNumber, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ViewName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (strayDetails.Count > 0)
            {
                var sample = string.Join(", ", strayDetails.Take(10).Select(x => $"{x.DetailNumber} ({x.ViewId})"));
                throw new InvalidOperationException($"MASTER verification failed. Non-approved KOR-D views remain in the temp file: {sample}");
            }

            // What the publish built, read HERE: after the final save, so the open temp document equals the file on disk, and
            // that file is the one ReplaceMaster moves over the MASTER (it is not opened or saved again). It is recorded only
            // once the MASTER is replaced. A build that cannot be read in full stops the publish now, before the MASTER changes.
            var builtReply = await _bridge.SendAsync(new
            {
                verb = "sheetlayout", mode = "read", docPath = tempMasterPath,
                catalogueViewIds = verifiedDetails.Select(x => x.ViewId).Distinct().OrderBy(x => x).ToArray(),
            }, SheetLayoutTimeout(bridgeTimeout));
            var builtPlacements = OfficeBuildPayload.FromRead(builtReply.Result);
            var unframed = OfficeBuildPayload.NoTitleBlock(builtReply.Result);
            if (unframed.Count > 0)
                throw new InvalidOperationException($"MASTER verification failed. Catalogue details sit on sheets with no title block, so the build cannot be recorded: {string.Join(", ", unframed)}. MASTER was not replaced.");
            if (builtPlacements.Count != layoutPlacements)
                throw new InvalidOperationException($"MASTER verification failed. The built sheets hold {builtPlacements.Count} catalogue viewports; the office layout states {layoutPlacements}. MASTER was not replaced.");

            var captureTargets = verifiedDetails.GroupBy(x => x.DetailNumber, StringComparer.OrdinalIgnoreCase)
                .Select(g => new PublishedDetailViewRow(g.Key, g.OrderBy(x => x.ViewId).First().ViewId)).ToList();
            var (pdfCapture, drawings) = await CapturePublishedPdfsAsync(captureTargets, tempMasterPath, bridgeTimeout);
            pdfCapture.EnsurePublishAllowed(allowPdfCaptureFailures);

            var currentApproved = await _standardsRepository.LoadApprovedDetailNumbersAsync();
            if (!approved.SetEquals(currentApproved))
                throw new InvalidOperationException("Catalogue approvals changed during publishing. MASTER was not replaced; publish again to use the current approvals.");

            await ReleaseTempDocumentAsync(tempDocToken, bridgeTimeout);
            string? backupPath;
            try
            {
                string? Replace()
                {
                    commitStarted = true;
                    WritePublishLock(publishLock, "committing", controllerTempMasterPath, null);
                    var backup = ReplaceMaster(controllerTempMasterPath, controllerMasterPath);
                    try { WritePublishLock(publishLock, "committing", controllerTempMasterPath, backup); }
                    catch (Exception writeFailure)
                    {
                        try { RestoreMaster(controllerMasterPath, backup); }
                        catch (Exception recoveryFailure)
                        {
                            throw new PublishRecoveryRequiredException("The master was replaced but the recovery record could not be updated or the previous master restored.",
                                new AggregateException(writeFailure, recoveryFailure));
                        }
                        throw;
                    }
                    return backup;
                }
                backupPath = _promoterRepository is null
                    ? Replace()
                    : await _promoterRepository.CommitPublishedDrawingsAsync(drawings,
                        $"Publish {Path.GetFileName(_options.MasterPath)}", changedBy, $"Publish to Master {DateTime.UtcNow:O}",
                        Replace,
                        backup => RestoreMaster(controllerMasterPath, backup));
                liveMasterReplaced = true;
            }
            catch (Exception ex)
            {
                if (ex is not PublishRecoveryRequiredException && !liveMasterReplaced)
                {
                    WritePublishLock(publishLock, "failed", controllerTempMasterPath, null);
                    failureRecorded = true;
                }

                throw new InvalidOperationException("MASTER replacement failed after verification. Verify the live MASTER file before retrying.", ex);
            }

            // Only now, with the MASTER replaced: record what it holds, so the next publish's drift check compares with it.
            var (recordedBuildId, recordFailure) = await RecordBuildAsync(builtPlacements, changedBy, backupPath, lastBuild);

            // Outside the try above: by here the MASTER is replaced and the catalogue committed, so a lock that cannot be
            // marked complete is not a failed replacement (review 4873/4874) and must not be reported as one.
            try
            {
                WritePublishLock(publishLock, "complete", controllerTempMasterPath, backupPath);
            }
            catch (Exception lockEx)
            {
                throw new InvalidOperationException(
                    "Published: the MASTER was replaced and the catalogue committed, but the publish lock could not be marked complete. "
                    + "Do not publish again; check the lock file beside the MASTER and mark or remove it once the MASTER is confirmed. "
                    + (recordFailure ?? $"The build was recorded as build {recordedBuildId}."), lockEx);
            }

            // The temp file was moved over the MASTER; Revit's backups of it (from its second save) stay behind - remove them.
            var tempBackups = DeleteTempBackups(controllerTempMasterPath);

            return new MasterPublishResult(
                approved.Count,
                authoringDetails.Count,
                verifiedDetails.Count,
                toRemove,
                approvedMissingFromAuthoring,
                pdfCapture,
                Verified: true,
                BackupPath: backupPath,
                SheetBuild: new MasterPublishSheetBuild(drift.Build.Id, drift.Build.Kind, drift.Compared, drift.Findings, layoutSheets, layoutPlacements,
                    buildMoves, buildFindings, builtPlacements.Count, recordedBuildId, recordFailure),
                TempBackups: tempBackups);
        }
        finally
        {
            if (!liveMasterReplaced)
            {
                var cleanupTimeout = bridgeTimeout < TimeSpan.FromSeconds(30)
                    ? bridgeTimeout
                    : TimeSpan.FromSeconds(30);
                await CleanupTempArtifactsAsync(tempDocumentMayBeOpen, tempDocToken, controllerTempMasterPath, cleanupTimeout);
                if (tempDocumentMayBeOpen)
                {
                    // Best-effort on a stop, like the temp file itself just above: the stop's own error is what is reported.
                    DeleteTempBackups(controllerTempMasterPath);
                }

                // A stop before the MASTER was touched leaves the lock as it was before this publish (the last publish's
                // record), not at "preparing". Once the commit began, or the commit's catch recorded "failed" (the drawings
                // write can fail before Replace() runs), that record stands.
                if (!commitStarted && !failureRecorded)
                {
                    RestorePublishLock(publishLock, previousLock);
                }
            }
        }
    }

    /// <summary>
    /// Revit's backups of THIS publish's temp file: "&lt;temp name&gt;.NNNN.rvt" beside it (written by the temp's second save;
    /// about 111 MB each on the office MASTER). The name is derived from the temp path - which carries this publish's UTC
    /// stamp and a fresh GUID - so no other publish's file, the MASTER or the MASTER's own backups can match.
    /// </summary>
    internal static IReadOnlyList<string> TempBackupsOf(string controllerTempMasterPath)
    {
        var directory = Path.GetDirectoryName(controllerTempMasterPath)!;
        var stem = Path.GetFileNameWithoutExtension(controllerTempMasterPath);
        if (!Directory.Exists(directory)) return Array.Empty<string>();
        var pattern = new Regex("^" + Regex.Escape(stem) + @"\.\d{4}\.rvt$", RegexOptions.IgnoreCase);
        return Directory.EnumerateFiles(directory, stem + ".*.rvt")
            .Where(path => pattern.IsMatch(Path.GetFileName(path)))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Deletes <see cref="TempBackupsOf"/>; what was deleted and what could not be, for the result.</summary>
    internal static MasterPublishTempBackups DeleteTempBackups(string controllerTempMasterPath)
    {
        var deleted = new List<string>();
        var failures = new List<string>();
        IReadOnlyList<string> found;
        try { found = TempBackupsOf(controllerTempMasterPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MasterPublishTempBackups(deleted, new[] { $"{Path.GetDirectoryName(controllerTempMasterPath)}: {ex.Message}" });
        }

        foreach (var path in found)
        {
            try
            {
                File.Delete(path);
                deleted.Add(Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        return new MasterPublishTempBackups(deleted, failures);
    }

    private async Task<(MasterPublishPdfCaptureResult Capture, IReadOnlyList<PublishedDrawingCapture> Drawings)> CapturePublishedPdfsAsync(
        IReadOnlyList<PublishedDetailViewRow> targets, string documentPath, TimeSpan bridgeTimeout)
    {
        var drawings = new List<PublishedDrawingCapture>();
        if (targets.Count == 0)
        {
            return (MasterPublishPdfCaptureResult.Empty, drawings);
        }

        if (_promoterRepository is null)
        {
            return (new MasterPublishPdfCaptureResult(
                targets.Count,
                0,
                0,
                targets.Count,
                new[] { "PDF capture skipped because KorStandards promoter is not configured." }), drawings);
        }

        var exportFolder = Path.Combine(
            _options.BridgeRoot,
            "exports",
            "standard-details-publish-capture",
            DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        var captured = 0;
        var failures = new List<string>();
        var processed = 0;
        _reportProgress?.Invoke($"Capturing PDFs… 0 of {targets.Count}");

        foreach (var batch in Batch(targets, PdfCaptureBatchSize))
        {
            BridgeReply reply;
            try
            {
                Directory.CreateDirectory(exportFolder);
                reply = await _bridge.SendAsync(new
                {
                    verb = "exportviews",
                    docPath = documentPath,
                    folder = exportFolder,
                    colors = "color",
                    views = batch.Select(x => new { id = x.ViewElementId, key = x.DetailNumber }).ToArray()
                }, bridgeTimeout);
            }
            catch (Exception ex)
            {
                foreach (var target in batch)
                {
                    failures.Add($"{target.DetailNumber}: export failed ({ex.Message})");
                }

                processed += batch.Count;
                _reportProgress?.Invoke($"Capturing PDFs… {processed} of {targets.Count}");
                continue;
            }

            foreach (var target in batch)
            {
                try
                {
                    if (!TryResolveExportedViewPdf(reply.Result, target.ViewElementId, target.DetailNumber, batch.Count == 1, out var exportedPdf, out var error))
                    {
                        failures.Add($"{target.DetailNumber}: {error}");
                    }
                    else if (!File.Exists(ResolveControllerFilePath(exportedPdf)))
                    {
                        failures.Add($"{target.DetailNumber}: export returned '{exportedPdf}', but the PDF was not readable.");
                    }
                    else
                    {
                        var bytes = File.ReadAllBytes(ResolveControllerFilePath(exportedPdf));
                        var preview = await CapturedDetailPdf.RenderPreviewAsync(bytes);
                        drawings.Add(new PublishedDrawingCapture(target.DetailNumber, bytes, preview.Png, preview.Width, preview.Height));
                        captured++;
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"{target.DetailNumber}: {ex.Message}");
                }
                finally
                {
                    processed++;
                    _reportProgress?.Invoke($"Capturing PDFs… {processed} of {targets.Count}");
                }
            }
        }

        // Every target is either captured or a failure; this path skips none, so SkippedCount is 0 by construction.
        return (new MasterPublishPdfCaptureResult(targets.Count, captured, 0, failures.Count, failures), drawings);
    }

    internal static void RestoreMaster(string masterPath, string? backupPath)
    {
        // Keep the failed candidate for diagnosis; never consume the last-good backup.
        var failed = masterPath + $".failed.{Guid.NewGuid():N}.rvt";
        if (backupPath is null)
        {
            File.Move(masterPath, failed);
            return;
        }
        var restore = masterPath + $".restore.{Guid.NewGuid():N}.rvt";
        File.Copy(backupPath, restore);
        File.Replace(restore, masterPath, failed, ignoreMetadataErrors: true);
    }

    private void ValidateOptions()
    {
        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("Standard Details publish-to-master settings are incomplete.");
        }

        var authoringPath = Path.GetFullPath(_options.AuthoringPath);
        var masterPath = Path.GetFullPath(_options.MasterPath);
        if (string.Equals(authoringPath, masterPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("AUTHORING and MASTER paths must be different.");
        }
    }

    internal static void RequireCompatibleRevitVersion(string? runningVersion, string? sourceVersion, string? masterVersion)
    {
        if (string.IsNullOrWhiteSpace(sourceVersion) || string.IsNullOrWhiteSpace(runningVersion))
            throw new InvalidOperationException("Cannot verify the Revit file format before publishing. Check that the publishing connector is current and the authoring file is readable.");
        if (!string.Equals(runningVersion, sourceVersion, StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(masterVersion) && !string.Equals(runningVersion, masterVersion, StringComparison.Ordinal)))
            throw new InvalidOperationException(
                $"Publishing needs the connected Revit to match both files: the session is Revit {runningVersion}, the authoring file is "
                + $"Revit {sourceVersion} and the master is " + (string.IsNullOrWhiteSpace(masterVersion) ? "of unknown version" : $"Revit {masterVersion}")
                + ". No file was changed. Use the matching Revit version to preserve the office master format.");
    }

    private async Task OpenAuthoringAsync(TimeSpan bridgeTimeout)
    {
        await _bridge.SendAsync(new
        {
            verb = "opendoc",
            path = _options.AuthoringPath,
            detach = false,
            worksets = "preserve"
        }, bridgeTimeout);
    }

    /// <summary>
    /// THE DRIFT CHECK (row 9670, db 201). Publish rebuilds the MASTER's sheets from the database, so a viewport the gatekeeper
    /// moved in Revit on the MASTER and never saved back would be silently overwritten. So, before anything is prepared or
    /// written, the MASTER is compared with WHAT THE LAST BUILD LEFT (detail.vw_LastOfficeBuild for the master's file name) -
    /// not with the office sets, which may have been edited since on purpose. ANY finding, of any kind, stops the publish;
    /// no recorded build stops it too (the check is never skipped). The MASTER is opened the way AUTHORING is (opendoc,
    /// not detached) unless it is already open, checked read-only (sheetlayout check), and closed again without saving.
    /// </summary>
    private async Task<MasterDriftCheck> CheckMasterAgainstLastBuildAsync(JsonElement session, IReadOnlyDictionary<long, string> detailNumbers, TimeSpan bridgeTimeout)
    {
        var document = Path.GetFileName(_options.MasterPath);
        var lastBuild = await _standardsRepository.LoadLastOfficeBuildAsync(document)
            ?? throw new InvalidOperationException(
                $"No build of {document} is recorded in KorStandards (detail.vw_LastOfficeBuild), so the MASTER cannot be checked for "
                + "edits made in Revit since it was last built. Nothing was published; record the MASTER's layout first.");
        if (lastBuild.Placements.Count == 0)
            throw new InvalidOperationException($"The last recorded build of {document} (build {lastBuild.Id}) holds no placements. Nothing was published.");
        if (detailNumbers.Count == 0)
            throw new InvalidOperationException("The catalogue binds no detail views, so the MASTER's sheets cannot be checked. Nothing was published.");

        var check = await OnMasterAsync(session, new
        {
            verb = "sheetlayout", mode = "check", docPath = _options.MasterPath,
            catalogueViewIds = detailNumbers.Keys.OrderBy(x => x).ToArray(),
            sheets = OfficeBuildPayload.ToSheets(lastBuild.Placements),
        }, MasterUse.Check, bridgeTimeout);

        var hasFindings = TryGetProperty(check!.Result, "findings", out var listed) && listed.ValueKind == JsonValueKind.Array;
        var hasCount = TryGetInt32(check.Result, "placements", out var compared);
        if (!hasFindings || !hasCount)
            throw new InvalidOperationException("The Revit connector's MASTER check reply has no "
                + string.Join(" and no ", new[] { hasFindings ? null : "'findings' list", hasCount ? null : "'placements' count" }.Where(x => x is not null))
                + " (it needs KOR.Drafter bridge 1.0.77 or later). Nothing was published.");
        var findings = OfficeBuildPayload.Findings(check.Result, detailNumbers);
        if (findings.Count > 0)
            throw new MasterPublishDriftException(lastBuild, findings);
        return new MasterDriftCheck(lastBuild, compared, findings.Count);
    }

    /// <summary>Why the MASTER is opened read-only: the publish's drift check, or Save layout's read (row 9671). Only the words differ.</summary>
    private enum MasterUse
    {
        Check,
        SaveLayout,
    }

    /// <summary>
    /// Sends ONE read-only sheetlayout request to the MASTER on fs01: opened the way AUTHORING is (opendoc, not detached) unless it is
    /// already open, and closed again without saving. An already open MASTER (the gatekeeper's own session) is used as it stands
    /// and left open - but only when the connector says it has NO unsaved changes (a reply that does not say is not a clean MASTER;
    /// Save layout reads the FILE's edits, so unsaved ones would be lost). Every failure says what was and was not done.
    /// </summary>
    private async Task<BridgeReply> OnMasterAsync(JsonElement session, object request, MasterUse use, TimeSpan bridgeTimeout)
    {
        var (nothing, then, failedTo) = use == MasterUse.Check
            ? ("Nothing was published.", "then publish", "checked")
            : ("Nothing was saved.", "then Save layout", "read");
        var openMaster = FindOpenMaster(session);
        var masterWasOpen = openMaster is not null;
        if (openMaster is { } open)
        {
            if (!TryGetBool(open, "modified", out var modified))
                throw new InvalidOperationException($"The MASTER is open in Revit and the connector did not say whether it has unsaved changes, so it cannot be {failedTo}. Close the MASTER in Revit, {then}. {nothing}");
            if (modified)
                throw new InvalidOperationException(use == MasterUse.Check
                    ? $"The MASTER is open in Revit with unsaved changes. Save layout or close it without saving, {then}. {nothing}"
                    : $"The MASTER is open in Revit with unsaved changes. Save it in Revit (Save layout reads the saved file), {then}. {nothing}");
        }

        BridgeReply? reply = null;
        Exception? failure = null;
        var openFailed = false;
        try
        {
            if (!masterWasOpen)
            {
                try
                {
                    await _bridge.SendAsync(new { verb = "opendoc", path = _options.MasterPath, detach = false, worksets = "preserve" }, bridgeTimeout);
                }
                catch
                {
                    openFailed = true;
                    throw;
                }
            }

            reply = await _bridge.SendAsync(request, SheetLayoutTimeout(bridgeTimeout));
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        if (!masterWasOpen)
        {
            // The MASTER is the active document now and the API cannot close the active document: re-activate AUTHORING
            // (already open) and close the MASTER without saving - the same release the temp master gets. An opendoc that
            // failed (a timeout, say) may still have opened it, so Revit is asked first instead of assuming either way.
            try
            {
                var opened = !openFailed || FindOpenMaster((await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout)).Result) is not null;
                if (opened)
                {
                    await OpenAuthoringAsync(bridgeTimeout);
                    await _bridge.SendAsync(new { verb = "closedoc", doc = Path.GetFileNameWithoutExtension(_options.MasterPath) }, bridgeTimeout);
                }
            }
            catch (Exception closeFailure)
            {
                throw new InvalidOperationException(
                    (failure is null ? "" : $"The MASTER could not be {failedTo} ({failure.Message}). ")
                    + $"The MASTER opened for the {(use == MasterUse.Check ? "check" : "read")} may still be open - closing it failed ({closeFailure.Message}); close it in Revit without saving. {nothing}",
                    failure ?? closeFailure);
            }
        }

        if (failure is not null)
            throw new InvalidOperationException(use == MasterUse.Check
                ? $"The MASTER could not be checked against the last build: {failure.Message} {nothing}"
                : $"The MASTER's sheets could not be read: {failure.Message} {nothing}", failure);
        return reply!;
    }

    /// <summary>
    /// SAVE LAYOUT (board row 9671, Ian 7 Dec #151079): the gatekeeper moved catalogue viewports or titles on the MASTER in Revit and
    /// saved it; this reads the MASTER's sheets (sheetlayout read, the db frame), matches them with the office sets
    /// (<see cref="OfficeLayoutSave.Plan"/>) and, when nothing refuses, writes the moved placements back and records the read as a
    /// 'save-layout' build in one transaction - so the next publish's drift check reads 0 and the rebuild places them where Revit has
    /// them. Changes nothing in Revit. A refusal (an edit that is not a move) writes nothing and names every item.
    /// </summary>
    internal async Task<MasterLayoutSaveResult> SaveLayoutAsync(TimeSpan bridgeTimeout, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null)
    {
        ValidateOptions();
        if (_promoterRepository is null)
            throw new InvalidOperationException("No KorStandards promoter connection is configured, so the layout cannot be saved. Nothing was saved.");
        var session = await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout);
        await OpenAuthoringAsync(bridgeTimeout);

        var bindings = await _standardsRepository.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true);
        var detailNumbers = bindings.Where(x => x.ViewElementId is not null)
            .GroupBy(x => x.ViewElementId!.Value)
            .ToDictionary(g => g.Key, g => g.First().DetailNumber);
        if (detailNumbers.Count == 0)
            throw new InvalidOperationException("The catalogue binds no detail views, so the MASTER's sheets cannot be read. Nothing was saved.");

        _reportProgress?.Invoke("Reading the MASTER's sheets (the first read of a freshly opened file takes about 4 minutes)...");
        var reply = await OnMasterAsync(session.Result, new
        {
            verb = "sheetlayout", mode = "read", docPath = _options.MasterPath,
            catalogueViewIds = detailNumbers.Keys.OrderBy(x => x).ToArray(),
        }, MasterUse.SaveLayout, bridgeTimeout);
        var read = OfficeBuildPayload.FromRead(reply.Result);
        var unframed = OfficeBuildPayload.NoTitleBlock(reply.Result);
        if (unframed.Count > 0)
            throw new InvalidOperationException($"Catalogue details sit on MASTER sheets with no title block, so their positions cannot be stated: {string.Join(", ", unframed)}. Nothing was saved.");
        if (read.Count == 0)
            throw new InvalidOperationException("The MASTER's sheets hold no catalogue viewports. Nothing was saved.");

        var office = await _standardsRepository.LoadOfficeLayoutAsync();
        var plan = OfficeLayoutSave.Plan(office, read, detailNumbers);
        if (plan.Refusals.Count > 0)
            throw new MasterLayoutSaveRefusedException(plan.Refusals);

        _reportProgress?.Invoke($"Saving {plan.Changed} moved placement(s) on {plan.Sheets.Count} office sheet(s)...");
        var document = Path.GetFileName(_options.MasterPath);
        var recorded = await _promoterRepository.SaveOfficeLayoutAsync(plan.Sheets, document, read,
            $"Save layout {DateTime.UtcNow:O}: {plan.Changed} placement(s) on {plan.Sheets.Count} sheet(s)", changedBy, connection, transaction);
        if (!recorded.Ok || recorded.BuildId is not { } buildId)
            throw new InvalidOperationException($"The layout was not saved: {recorded.Message} Nothing was saved.");
        return new MasterLayoutSaveResult(read, plan, buildId);
    }

    /// <summary>The MASTER's entry in a ping's "openDocs", or null when it is not open.</summary>
    private JsonElement? FindOpenMaster(JsonElement ping)
    {
        foreach (var doc in EnumerateResultItems(ping, "openDocs"))
        {
            if (TryGetString(doc, "path") is { Length: > 0 } path
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_options.MasterPath), StringComparison.OrdinalIgnoreCase))
                return doc;
        }

        return null;
    }

    /// <summary>Records the build after the MASTER is replaced. A failure is returned, loud, never thrown away: the MASTER is
    /// already replaced, and the next publish's drift check would compare it with the build before this one.</summary>
    private async Task<(int? BuildId, string? Failure)> RecordBuildAsync(IReadOnlyList<OfficeBuildPlacement> built, string changedBy, string? backupPath, OfficeBuild lastBuild)
    {
        string Failed(string why) =>
            $"The MASTER was replaced, but what it holds was NOT recorded in KorStandards: {why} "
            + $"The next publish will compare the MASTER with build {lastBuild.Id} and stop; record the MASTER's layout before publishing again.";

        if (_promoterRepository is null)
            return (null, Failed("no KorStandards promoter connection is configured."));
        try
        {
            var recorded = await _promoterRepository.RecordOfficeBuildAsync("publish", Path.GetFileName(_options.MasterPath), built,
                $"Publish to Master {DateTime.UtcNow:O}" + (backupPath is null ? "" : $"; previous MASTER kept as {Path.GetFileName(backupPath)}"), changedBy);
            return recorded.Ok && recorded.BuildId is { } id ? (id, null) : (null, Failed(recorded.Message));
        }
        catch (Exception ex)
        {
            return (null, Failed(ex.Message));
        }
    }

    private async Task SaveDocumentAsync(string path, string documentPath, string permit, TimeSpan bridgeTimeout)
    {
        await _bridge.SendAsync(new
        {
            verb = "savedoc",
            publishPermit = permit,
            docPath = documentPath,
            path
        }, bridgeTimeout);
    }

    private async Task ReleaseTempDocumentAsync(string tempDocToken, TimeSpan bridgeTimeout)
    {
        await OpenAuthoringAsync(bridgeTimeout);
        await _bridge.SendAsync(new
        {
            verb = "closedoc",
            doc = tempDocToken
        }, bridgeTimeout);
    }

    private async Task AssertTempMasterActiveAsync(string tempDocToken, string stage, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new { verb = "ping" }, bridgeTimeout);
        if (!string.IsNullOrWhiteSpace(reply.ActiveDoc)
            && reply.ActiveDoc.Contains(tempDocToken, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var activeDoc = string.IsNullOrWhiteSpace(reply.ActiveDoc) ? "(none)" : reply.ActiveDoc;
        throw new InvalidOperationException($"Drafter active document is {activeDoc}; expected temp MASTER '{tempDocToken}' before {stage}.");
    }

    private async Task CleanupTempArtifactsAsync(bool tempDocumentMayBeOpen, string tempDocToken, string controllerTempMasterPath, TimeSpan bridgeTimeout)
    {
        if (tempDocumentMayBeOpen)
        {
            try
            {
                await ReleaseTempDocumentAsync(tempDocToken, bridgeTimeout);
            }
            catch
            {
                // Best-effort cleanup only; preserve the original publish failure.
            }
        }

        try
        {
            if (File.Exists(controllerTempMasterPath))
            {
                File.Delete(controllerTempMasterPath);
            }
        }
        catch
        {
            // Best-effort cleanup only; preserve the original publish failure.
        }
    }

    internal static string? ReplaceMaster(string tempMasterPath, string masterPath)
    {
        if (!File.Exists(tempMasterPath))
        {
            throw new FileNotFoundException("Verified temp MASTER file was not found for replacement.", tempMasterPath);
        }

        if (File.Exists(masterPath))
        {
            var archiveDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(masterPath))!, "_archive");
            Directory.CreateDirectory(archiveDirectory);
            var masterName = Path.GetFileNameWithoutExtension(masterPath);
            var backupPath = Path.Combine(archiveDirectory, $"{masterName}.{DateTime.Now:yyyyMMdd-HHmmss}.rvt");
            if (File.Exists(backupPath))
            {
                throw new IOException("A MASTER backup already exists for this second. Retry the publish to preserve it.");
            }

            File.Replace(tempMasterPath, masterPath, destinationBackupFileName: backupPath, ignoreMetadataErrors: true);
            PruneMasterBackups(archiveDirectory, masterName);
            return backupPath;
        }

        File.Move(tempMasterPath, masterPath);
        return null;
    }

    private static void PruneMasterBackups(string archiveDirectory, string masterName)
    {
        try
        {
            var pattern = $"^{Regex.Escape(masterName)}\\.\\d{{8}}-\\d{{6}}\\.rvt$";
            var obsolete = Directory.EnumerateFiles(archiveDirectory)
                .Where(path => Regex.IsMatch(Path.GetFileName(path), pattern, RegexOptions.IgnoreCase))
                .OrderByDescending(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .Skip(5)
                .ToList();
            foreach (var path in obsolete)
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // Retention is best-effort after a successful atomic replacement.
                }
                catch (UnauthorizedAccessException)
                {
                    // A locked-down old backup must not turn a successful publish into a failure.
                }
            }
        }
        catch (IOException)
        {
            // An unavailable archive must not obscure a successful replacement.
        }
        catch (UnauthorizedAccessException)
        {
            // Retain extra backups if the archive cannot be enumerated.
        }
    }

    /// <summary>Holds the lock file beside the MASTER for this publish and marks it "preparing". <paramref name="previous"/>: the
    /// file's bytes as the last publish left them, so a publish that stops before the MASTER is touched can put them back
    /// (<see cref="RestorePublishLock"/>) instead of leaving "preparing" behind.</summary>
    internal static FileStream AcquirePublishLock(string controllerMasterPath, out byte[] previous)
    {
        var lockPath = $"{controllerMasterPath}.publish.lock";
        try
        {
            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    previous = buffer.ToArray();
                }

                var text = System.Text.Encoding.UTF8.GetString(previous);
                if (text.TrimStart('﻿', ' ', '\t', '\r', '\n').StartsWith('{'))
                {
                    using var state = JsonDocument.Parse(text.TrimStart('﻿'));
                    if (state.RootElement.GetProperty("phase").GetString() == "committing")
                        throw new InvalidOperationException($"The previous publish stopped while replacing MASTER. Check the master, catalogue and backup recorded in '{lockPath}' before retrying; the recovery record has been preserved.");
                }
                WritePublishLock(stream, "preparing", null, null);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("Another publish-to-master run appears to be in progress.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException($"Cannot create publish-to-master lock file '{lockPath}'.", ex);
        }
    }

    /// <summary>Puts back the bytes the lock held before this publish (see <see cref="AcquirePublishLock"/>). Called from the
    /// publish's finally on a stop before the commit began; a failure here is not allowed to replace the stop's own error, and a
    /// lock left at "preparing" refuses nothing (only "committing" does).</summary>
    internal static void RestorePublishLock(FileStream stream, byte[] previous)
    {
        try
        {
            stream.Position = 0;
            stream.Write(previous);
            stream.SetLength(previous.Length);
            stream.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // The stop's own error is the one reported (see the summary).
        }
    }

    internal static void WritePublishLock(FileStream stream, string phase, string? candidate, string? backup)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            phase, candidate, backup, machine = Environment.MachineName, user = Environment.UserName, utc = DateTime.UtcNow,
        }));
        stream.Position = 0;
        stream.Write(bytes);
        stream.SetLength(bytes.Length);
        stream.Flush(flushToDisk: true);
    }

    private string ResolveControllerFilePath(string revitHostPath)
    {
        var fullPath = Path.GetFullPath(revitHostPath);
        if (!IsLocalDrivePath(fullPath))
        {
            return fullPath;
        }

        if (!TryGetBridgeDriveShare(out var host, out var driveLetter))
        {
            var bridgeRoot = Path.GetPathRoot(_options.BridgeRoot);
            if (!string.IsNullOrWhiteSpace(bridgeRoot) && bridgeRoot.StartsWith(@"\\", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("BridgeRoot must use an admin-share root like \\\\host\\C$ when MASTER uses a Revit-host local drive path.");
            }

            return fullPath;
        }

        if (!char.Equals(char.ToUpperInvariant(fullPath[0]), driveLetter))
        {
            throw new InvalidOperationException($"MASTER path '{fullPath}' is on drive {char.ToUpperInvariant(fullPath[0])}: but BridgeRoot maps drive {driveLetter}:.");
        }

        var relativePath = fullPath[3..];
        return $@"\\{host}\{driveLetter}$\{relativePath}";
    }

    private static bool IsLocalDrivePath(string path)
        => path.Length >= 3
           && path[1] == ':'
           && (path[2] == Path.DirectorySeparatorChar || path[2] == Path.AltDirectorySeparatorChar)
           && char.IsLetter(path[0]);

    private bool TryGetBridgeDriveShare(out string host, out char driveLetter)
    {
        host = "";
        driveLetter = '\0';

        var root = Path.GetPathRoot(_options.BridgeRoot);
        if (string.IsNullOrWhiteSpace(root) || !root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = root.Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[1].Length != 2 || parts[1][1] != '$' || !char.IsLetter(parts[1][0]))
        {
            return false;
        }

        host = parts[0];
        driveLetter = char.ToUpperInvariant(parts[1][0]);
        return true;
    }

    private async Task<IReadOnlyList<BridgeView>> QueryViewsAsync(string documentPath, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new
        {
            verb = "query",
            docPath = documentPath,
            kind = "views"
        }, bridgeTimeout);

        var views = new List<BridgeView>();
        foreach (var item in EnumerateResultItems(reply.Result, "views", "items", "elements", "results"))
        {
            if (!TryGetInt64(item, "id", out var id))
            {
                continue;
            }

            var name = TryGetString(item, "name") ?? "";
            views.Add(new BridgeView(id, name));
        }

        if (views.Count == 0)
        {
            throw new InvalidOperationException("Drafter bridge query returned zero views; refusing to publish an unverifiable MASTER.");
        }

        return views;
    }

    private async Task<IReadOnlyDictionary<long, string>> GetViewPrefixesAsync(IEnumerable<long> viewIds, string documentPath, TimeSpan bridgeTimeout)
    {
        var prefixes = new Dictionary<long, string>();
        var batch = new List<long>(ParameterBatchSize);

        foreach (var id in viewIds)
        {
            batch.Add(id);
            if (batch.Count == ParameterBatchSize)
            {
                await ReadPrefixBatchAsync(batch, prefixes, documentPath, bridgeTimeout);
                batch.Clear();
            }
        }

        if (batch.Count > 0)
        {
            await ReadPrefixBatchAsync(batch, prefixes, documentPath, bridgeTimeout);
        }

        return prefixes;
    }

    private async Task ReadPrefixBatchAsync(IReadOnlyList<long> ids, IDictionary<long, string> prefixes, string documentPath, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new
        {
            verb = "getparams",
            docPath = documentPath,
            ids = ids.ToArray()
        }, bridgeTimeout);

        var expected = ids.ToHashSet();
        var seen = new HashSet<long>();
        foreach (var item in EnumerateResultItems(reply.Result, "elements", "items", "results"))
        {
            if (!TryGetInt64(item, "id", out var id))
            {
                continue;
            }

            seen.Add(id);
            // A view with no (or empty) "View Prefix" is a legitimate NON-detail and must be KEPT:
            // verified live that schedules and sheets carry no View Prefix parameter, and 3D/plan
            // views carry it empty. Only a KOR-D-##### prefix marks a detail. Do NOT throw here —
            // that broke every publish on the first schedule. The real unverifiable case (a requested
            // view DROPPED entirely from the reply) is the missing-id check below.
            if (TryReadViewPrefix(item, out var prefix))
            {
                prefixes[id] = prefix;
            }
        }

        var missing = expected
            .Where(x => !seen.Contains(x))
            .Take(10)
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Drafter bridge getparams omitted {missing.Count} requested view(s): {string.Join(", ", missing)}.");
        }
    }

    internal static IReadOnlyList<MasterPublishRemovedView> ResolveDetailViews(
        IReadOnlyDictionary<long, string> viewNames,
        IReadOnlyDictionary<long, string> prefixes,
        IReadOnlyList<CatalogueBindingRow> bindings)
    {
        var details = prefixes
            .Where(x => IsDetailNumber(x.Value))
            .ToDictionary(x => x.Key, x => new MasterPublishRemovedView(
                x.Key,
                x.Value.ToUpperInvariant(),
                viewNames.TryGetValue(x.Key, out var name) ? name : ""));
        foreach (var binding in bindings)
        {
            // A catalogue identity is usable only when BOTH its element id and its recorded view name match.
            // Generated Nelson details have catalogue bindings but need not carry the legacy View Prefix.
            if (binding.ViewElementId is not { } id || !viewNames.TryGetValue(id, out var name)
                || !string.Equals(name, binding.ViewName, StringComparison.Ordinal)) continue;
            if (details.TryGetValue(id, out var existing)
                && !string.Equals(existing.DetailNumber, binding.DetailNumber, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"View {id} ({name}) has conflicting detail identities: {existing.DetailNumber} and {binding.DetailNumber}.");
            details[id] = new MasterPublishRemovedView(id, binding.DetailNumber, name);
        }
        return details.Values.ToList();
    }

    internal static void RequireApprovedDetails(IReadOnlySet<string> approved, IReadOnlyList<MasterPublishRemovedView> actual, string source)
    {
        var found = actual.Select(x => x.DetailNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = approved.Where(x => !found.Contains(x)).OrderBy(x => x).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"{missing.Count} approved detail(s) are missing from {source}: {string.Join(", ", missing)}. MASTER was not replaced. Refresh the configured authoring file from the current catalogue source before publishing.");
    }

    private static IEnumerable<IReadOnlyList<T>> Batch<T>(IReadOnlyList<T> items, int size)
    {
        for (var index = 0; index < items.Count; index += size)
        {
            yield return items.Skip(index).Take(Math.Min(size, items.Count - index)).ToList();
        }
    }

    /// <summary>
    /// Resolves the PDF the bridge exported for ONE requested view out of an <c>exportviews</c> reply.
    /// The bridge answers with successes in <c>views</c> (each carrying <c>elementId</c>, <c>key</c>,
    /// <c>pdf</c>, <c>exists</c>) and failures in <c>failures</c> (<c>elementId</c>, <c>key</c>, <c>reason</c>).
    /// A target resolves only to an item that names it. It never resolves to some other view's export:
    /// storing that under this detail number would put the wrong drawing in the governed store.
    /// Internal so the matching tests can drive it with real reply shapes.
    /// </summary>
    internal static bool TryResolveExportedViewPdf(
        JsonElement result,
        long viewElementId,
        string detailNumber,
        bool singleViewRequest,
        out string pdf,
        out string error)
    {
        pdf = "";
        error = "";

        if (TryFindViewExportItem(result, viewElementId, detailNumber, singleViewRequest, out var item))
        {
            if (TryGetBool(item, "exists", out var itemExists) && !itemExists)
            {
                error = "Drafter did not export the view.";
                return false;
            }

            if (TryGetString(item, "pdf") is { Length: > 0 } itemPdf)
            {
                pdf = itemPdf;
                return true;
            }
        }

        // A bare top-level "pdf" can only be ours when exactly one view was asked for.
        if (singleViewRequest && TryGetString(result, "pdf") is { Length: > 0 } resultPdf)
        {
            pdf = resultPdf;
            return true;
        }

        error = TryFindExportFailureReason(result, viewElementId, detailNumber) is { Length: > 0 } reason
            ? $"Drafter did not export the view: {reason}"
            : "Drafter export did not return a PDF path for this view.";
        return false;
    }

    private static bool TryFindViewExportItem(JsonElement result, long viewElementId, string detailNumber, bool singleViewRequest, out JsonElement item)
    {
        item = default;
        var lone = default(JsonElement);
        var count = 0;
        foreach (var candidate in EnumerateResultItems(result, "views", "items", "results"))
        {
            count++;
            lone = candidate;
            if (NamesTarget(candidate, viewElementId, detailNumber))
            {
                item = candidate;
                return true;
            }
        }

        // The old rule accepted ANY lone item. With batches of 125, one success and the rest failed meant
        // that one PDF was stored under every failed detail number. A lone item is accepted only when it
        // carries no identity at all (a bridge that does not echo ids or keys) AND one view was asked for.
        if (count == 1 && singleViewRequest && !CarriesIdentity(lone))
        {
            item = lone;
            return true;
        }

        return false;
    }

    private static bool NamesTarget(JsonElement candidate, long viewElementId, string detailNumber)
    {
        if ((TryGetInt64(candidate, "id", out var id) && id == viewElementId)
            || (TryGetInt64(candidate, "elementId", out var elementId) && elementId == viewElementId))
        {
            return true;
        }

        return string.Equals(TryGetString(candidate, "key"), detailNumber, StringComparison.OrdinalIgnoreCase)
            || string.Equals(TryGetString(candidate, "detailNumber"), detailNumber, StringComparison.OrdinalIgnoreCase);
    }

    private static bool CarriesIdentity(JsonElement candidate) =>
        TryGetInt64(candidate, "id", out _)
        || TryGetInt64(candidate, "elementId", out _)
        || !string.IsNullOrEmpty(TryGetString(candidate, "key"))
        || !string.IsNullOrEmpty(TryGetString(candidate, "detailNumber"));

    private static string? TryFindExportFailureReason(JsonElement result, long viewElementId, string detailNumber)
    {
        if (result.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var failure in EnumerateResultItems(result, "failures"))
        {
            if (NamesTarget(failure, viewElementId, detailNumber))
            {
                return TryGetString(failure, "reason") ?? TryGetString(failure, "error");
            }
        }

        return null;
    }

    private sealed record BridgeView(long Id, string Name);
}

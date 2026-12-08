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
    string? BackupPath = null)
{
    internal bool PdfCaptureComplete => PdfCapture.IsComplete;
}

internal sealed class MasterPublisher
{
    private const int ParameterBatchSize = 300;
    private const int PdfCaptureBatchSize = 125;

    private readonly DrafterBridgeClient _bridge;
    private readonly KorStandardsReadRepository _standardsRepository;
    private readonly StandardDetailsMasterPublishOptions _options;
    private readonly KorStandardsPromoterRepository? _promoterRepository;
    private readonly Action<string>? _reportProgress;

    internal MasterPublisher(
        DrafterBridgeClient bridge,
        KorStandardsReadRepository standardsRepository,
        StandardDetailsMasterPublishOptions options)
        : this(bridge, standardsRepository, options, null, null)
    {
    }

    internal MasterPublisher(
        DrafterBridgeClient bridge,
        KorStandardsReadRepository standardsRepository,
        StandardDetailsMasterPublishOptions options,
        KorStandardsPromoterRepository? promoterRepository,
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
        using var publishLock = AcquirePublishLock(controllerMasterPath);

        var tempDocumentMayBeOpen = false;
        var liveMasterReplaced = false;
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

            // Check the complete source against the catalogue before the first model write.
            var prepared = await _bridge.SendAsync(new
            {
                verb = "preparestandarddetailspublish", authoringPath = _options.AuthoringPath,
                masterPath = _options.MasterPath, candidatePath = tempMasterPath, confirmed = true, changedBy,
            }, bridgeTimeout);
            var permit = TryGetString(prepared.Result, "permit")
                ?? throw new InvalidOperationException("Revit did not authorize the checked publishing operation.");
            var checkedApproved = prepared.Result.GetProperty("approved").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var checkedRemove = prepared.Result.GetProperty("remove").EnumerateArray().Select(x => x.GetInt64()).OrderBy(x => x);
            if (!approved.SetEquals(checkedApproved) || !toRemove.Select(x => x.ViewId).OrderBy(x => x).SequenceEqual(checkedRemove))
                throw new InvalidOperationException("Operations and Revit read different catalogue contents. No model was changed; refresh and publish again.");
            tempDocumentMayBeOpen = true;
            await SaveDocumentAsync(tempMasterPath, _options.AuthoringPath, permit, bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "initial temp save", bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "delete", bridgeTimeout);
            if (toRemove.Count > 0)
            {
                await _bridge.SendAsync(new { verb = "delete", docPath = tempMasterPath, publishPermit = permit, ids = toRemove.Select(x => x.ViewId).ToArray() }, bridgeTimeout);
            }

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
                    WritePublishLock(publishLock, "failed", controllerTempMasterPath, null);
                throw new InvalidOperationException("MASTER replacement failed after verification. Verify the live MASTER file before retrying.", ex);
            }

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
                    + "Do not publish again; check the lock file beside the MASTER and mark or remove it once the MASTER is confirmed.", lockEx);
            }

            return new MasterPublishResult(
                approved.Count,
                authoringDetails.Count,
                verifiedDetails.Count,
                toRemove,
                approvedMissingFromAuthoring,
                pdfCapture,
                Verified: true,
                BackupPath: backupPath);
        }
        finally
        {
            if (!liveMasterReplaced)
            {
                var cleanupTimeout = bridgeTimeout < TimeSpan.FromSeconds(30)
                    ? bridgeTimeout
                    : TimeSpan.FromSeconds(30);
                await CleanupTempArtifactsAsync(tempDocumentMayBeOpen, tempDocToken, controllerTempMasterPath, cleanupTimeout);
            }
        }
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

    internal static FileStream AcquirePublishLock(string controllerMasterPath)
    {
        var lockPath = $"{controllerMasterPath}.publish.lock";
        try
        {
            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
                var previous = reader.ReadToEnd();
                if (previous.TrimStart().StartsWith('{'))
                {
                    using var state = JsonDocument.Parse(previous);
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

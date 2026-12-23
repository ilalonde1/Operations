#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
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

/// <summary>F05 (audit 18 Dec): one catalogue binding the publish refuses, as the connector's preflight does (CataloguePublishPermit.
/// BindingRefusal, bridge 1.0.86): its view is in the authoring file under another name (renamed), or an approved detail's view is not in
/// it at all (deleted). <paramref name="NameInFile"/> and <paramref name="KindInFile"/> are null for a deleted view.</summary>
internal sealed record MasterPublishBindingRefusal(string DetailNumber, long ViewId, string BoundName, string DocumentName, string? NameInFile, string? KindInFile)
{
    internal bool Renamed => NameInFile is not null;

    internal string Describe() => Renamed
        ? $"{DetailNumber}: view {ViewId} is bound as \"{BoundName}\" but is named \"{NameInFile}\" in the authoring file (renamed)"
        : $"{DetailNumber}: view {ViewId} (\"{BoundName}\") is not in the authoring file (deleted)";
}

/// <summary>F01 (bridge 1.0.86): the office placements the connector refuses to build, as its preflight names them: "The office layout cannot
/// be built (N placement(s) refused): &lt;sheet&gt; &lt;number&gt;: &lt;why&gt;; ..." - the first 20 named, then "...".</summary>
internal sealed record MasterPublishLayoutRefusal(int Count, IReadOnlyList<string> Named)
{
    private static readonly Regex Refused = new(@"The office layout cannot be built \((\d+) placement\(s\) refused\): (.+)$", RegexOptions.Singleline);

    internal static MasterPublishLayoutRefusal? TryRead(string message)
    {
        var m = Refused.Match(message ?? "");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var count) || count <= 0) return null;
        var named = m.Groups[2].Value.Trim().Split("; ").Where(x => x.Length > 0 && x != "...").ToList();
        return named.Count == 0 ? null : new MasterPublishLayoutRefusal(count, named);
    }

    /// <summary>The connector, told to leave the refused rows out, leaves out these: the same count, and the same rows named first. Past the 20 its
    /// refusal names, rows are matched by count only (review 5641) - the question said so ("... and N more"), and the summary then names every
    /// row actually left out (the prepare reply lists them all).</summary>
    internal bool Matches(int count, IReadOnlyList<string> leftOut)
        => count == Count && leftOut.Count >= Named.Count && leftOut.Take(Named.Count).SequenceEqual(Named, StringComparer.Ordinal);
}

/// <summary>F01: the publish stopped at prepare because office placements cannot be built; nothing was written. The window shows the list and
/// asks whether to publish without them.</summary>
internal sealed class MasterPublishLayoutRefusedException : InvalidOperationException
{
    internal MasterPublishLayoutRefusedException(MasterPublishLayoutRefusal refusal, Exception inner)
        : base($"{refusal.Count} office sheet placement(s) cannot be built, so nothing was published:" + Environment.NewLine
            + string.Join(Environment.NewLine, refusal.Named.Select(x => "- " + x))
            + (refusal.Count > refusal.Named.Count ? Environment.NewLine + $"- ... and {refusal.Count - refusal.Named.Count} more" : ""), inner)
        => Refusal = refusal;

    internal MasterPublishLayoutRefusal Refusal { get; }
}

/// <summary>F05: the publish stops before anything is prepared or written when a binding is renamed or an approved detail's view is deleted.</summary>
internal sealed class MasterPublishBindingRefusedException : InvalidOperationException
{
    internal MasterPublishBindingRefusedException(IReadOnlyList<MasterPublishBindingRefusal> refusals)
        : base($"Publish stopped: {refusals.Count} catalogue drawing(s) no longer match the authoring file, and a renamed or deleted drawing is never skipped. "
            + "Nothing was published." + Environment.NewLine + string.Join(Environment.NewLine, refusals.Select(r => "- " + r.Describe())))
        => Refusals = refusals;

    internal IReadOnlyList<MasterPublishBindingRefusal> Refusals { get; }
}

internal sealed record MasterPublishPdfCaptureResult(
    int TargetCount,
    int CapturedCount,
    int SkippedCount,
    int FailedCount,
    IReadOnlyList<string> Failures,
    IReadOnlyList<string>? NotCaptured = null)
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

/// <summary>F03: the MASTER on the share is not the file the publish hashed at its start (someone saved it meanwhile, or it could not
/// be read to tell). The MASTER is not replaced and the drawings write is rolled back.</summary>
internal sealed class MasterChangedDuringPublishException : InvalidOperationException
{
    internal MasterChangedDuringPublishException(Exception? inner = null)
        : base("The MASTER file changed while the publish was running (or could not be read again to tell), so it was not replaced: "
            + "whatever was saved into it is still there. Check the MASTER, then publish again. Nothing was published.", inner)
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
    MasterPublishTempBackups? TempBackups = null,
    string? NothingToPublish = null,
    MasterPublishSheetCapture? SheetCapture = null,
    IReadOnlyList<string>? LayoutLeftOut = null)
{
    internal bool PdfCaptureComplete => PdfCapture.IsComplete;

    /// <summary>A publish that had nothing to do (<see cref="PublishSkip.Decide"/>): no model opened, nothing written, the MASTER
    /// as it was. <paramref name="why"/> says so in words.</summary>
    internal static MasterPublishResult Nothing(string why, int approvedCount)
        => new(approvedCount, 0, 0, Array.Empty<MasterPublishRemovedView>(), Array.Empty<string>(), MasterPublishPdfCaptureResult.Empty,
            Verified: false, NothingToPublish: why);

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

    /// <summary>F06: each catalogue SHEET's KOR-D number by its sheet number (detail.vw_SheetCatalog): the key a built sheet's capture is stored under.</summary>
    Task<IReadOnlyDictionary<string, string>> LoadSheetDetailNumbersAsync();
}

/// <summary>F06: the sheets captured at publish (stored with the details in the one commit), and the built sheets that have no catalogue
/// sheet to be stored under (named, not stored). Since 22 Dec the sheets captured are every catalogue sheet that IS in the built file,
/// built by this publish or not (D1.03 is in the file and in no office set, so its picture stayed 30 Oct's); <see cref="NotInFile"/>
/// names the catalogue sheets the built file does not hold - no picture can be captured for those, and the summary says so.</summary>
internal sealed record MasterPublishSheetCapture(IReadOnlyList<string> Captured, IReadOnlyList<string> NotInCatalogue, IReadOnlyList<PublishedDrawingCapture> Drawings)
{
    internal static MasterPublishSheetCapture None { get; } = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<PublishedDrawingCapture>());

    /// <summary>Catalogue sheets that are not in the built file: not captured, named in the publish's summary, never a reason to stop.</summary>
    internal IReadOnlyList<string> NotInFile { get; init; } = Array.Empty<string>();

    /// <summary>The publish summary's lines about the sheets' own PDFs.</summary>
    internal IEnumerable<string> SummaryLines()
    {
        yield return $"Sheet PDFs captured: {Captured.Count}";
        if (NotInCatalogue.Count > 0)
            yield return $"Built sheets that are not catalogue sheets, so their PDF was not stored: {string.Join(", ", NotInCatalogue)}";
        if (NotInFile.Count > 0)
            yield return $"Catalogue sheets that are not in the MASTER file, so no PDF was captured for them: {string.Join(", ", NotInFile)}";
    }
}

/// <summary>The writes a publish makes (KorStandardsPromoterRepository; a test supplies its own).</summary>
internal interface IMasterPublishRecorder
{
    Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings, string source, string changedBy, string basis,
        Func<string?> replaceMaster, Action<string?> restoreMaster,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null);

    /// <param name="hashes">What the build was made from (db 203); null records none (Save layout).</param>
    Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
        string? note, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null,
        OfficeBuildHashes? hashes = null);

    Task<OfficeBuildRecordResult> SaveOfficeLayoutAsync(IReadOnlyList<OfficeLayoutSheetSave> sheets, string document,
        IReadOnlyList<OfficeBuildPlacement> read, string? note, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null);

    /// <summary>F33 (db 210, NEEDS 210): detail.CheckCapturedSignature - the drawing about to be captured against the one approved.</summary>
    Task<CapturedSignatureCheck> CheckCapturedSignatureAsync(string detailNumber, string signature, string changedBy);
}

/// <summary>F33: detail.CheckCapturedSignature's answer: 'same', 'adopted' (none was recorded at approval), 'back-to-pending' (the drawing
/// changed after it was approved; the detail is pending again) or 'not-approved'.</summary>
internal sealed record CapturedSignatureCheck(string DetailNumber, string Outcome)
{
    internal bool StaysApproved => Outcome is "same" or "adopted";
}

/// <summary>F33 (DECIDE 6, Ian #156968: "a changed drawing must be re-approved before publish"): details whose drawing changed after it was
/// approved are pending again; the publish stops before the capture, naming them, and the next publish leaves them out.</summary>
internal sealed class MasterPublishSignatureChangedException : InvalidOperationException
{
    internal MasterPublishSignatureChangedException(IReadOnlyList<CapturedSignatureCheck> changed)
        : base($"Publish stopped: {changed.Count} detail(s) changed in the authoring file after they were approved, so they are pending again and "
            + "need approving again. Nothing was published; the MASTER was not replaced. Publish again to publish without them, or approve them again first."
            + Environment.NewLine + string.Join(Environment.NewLine, changed.Select(c => $"- {c.DetailNumber}: "
                + (c.Outcome == "back-to-pending" ? "its drawing differs from the one approved" : "it is no longer approved"))))
        => Changed = changed;

    internal IReadOnlyList<CapturedSignatureCheck> Changed { get; }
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

    /// <summary>The publisher logs its steps where its bridge client logs each call (the app's log, or a test's).</summary>
    private ILogger Log => _bridge.Log;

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

    /// <param name="skipRefusedLayoutRows">F01: the office placements the person agreed to leave out of this build, as the connector named them
    /// (<see cref="MasterPublishLayoutRefusedException"/>); null sends no "layoutSkipRefused".</param>
    internal async Task<MasterPublishResult> PublishAsync(TimeSpan bridgeTimeout, string changedBy, bool allowPdfCaptureFailures = false,
        MasterPublishLayoutRefusal? skipRefusedLayoutRows = null)
    {
        ValidateOptions();
        // F24 (audit 18 Dec): without the promoter connection a publish can neither store the drawings it captures nor record what it
        // built, and it used to replace the MASTER anyway (as a capture "failure" the person could publish past). It does not start.
        if (_promoterRepository is null)
            throw new InvalidOperationException(NoPromoter);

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
        var steps = new PublishSteps(Log, "Publish to Master");
        try
        {
            var session = await FirstPingAsync(bridgeTimeout);
            // F04 (audit 18 Dec, bridge 1.0.87): both models are hashed ON THE REVIT COMPUTER ("hash": true); this PC never reads them.
            var authoringStampBefore = AuthoringStamp();
            var sourceFile = await _bridge.SendAsync(FileHashCommand(_options.AuthoringPath), bridgeTimeout);
            var masterFile = await _bridge.SendAsync(FileHashCommand(_options.MasterPath), bridgeTimeout);
            var authoringHashed = ReadBridgeHash(sourceFile.Result, "authoring file");
            var masterHashed = ReadBridgeHash(masterFile.Result, "MASTER");
            Log.Information("Publish to Master: hashed on the Revit computer - MASTER {Master} in {MasterMs} ms, AUTHORING {Authoring} in {AuthoringMs} ms",
                Short(masterHashed.Sha256), masterHashed.HashMs, Short(authoringHashed.Sha256), authoringHashed.HashMs);
            RequireCompatibleRevitVersion(TryGetString(session.Result, "revit"),
                TryGetString(sourceFile.Result, "format"), TryGetString(masterFile.Result, "format"));
            steps.Done("ping and file formats");

            // The catalogue is read BEFORE any model is opened (row 9674): with the hashes below it decides whether there is
            // anything to publish at all.
            var approved = await _standardsRepository.LoadApprovedDetailNumbersAsync();
            if (approved.Count == 0)
            {
                throw new InvalidOperationException("Publish to MASTER refused because the approved detail set is empty.");
            }

            var bindings = await _standardsRepository.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true);
            var detailNumbers = bindings.Where(x => x.ViewElementId is not null)
                .GroupBy(x => x.ViewElementId!.Value)
                .ToDictionary(g => g.Key, g => g.First().DetailNumber);
            var lastBuild = await LoadLastBuildAsync(detailNumbers);
            RequireRecordedSinceLastPublish(previousLock, lastBuild);
            IReadOnlyList<OfficeLayoutRow>? office = null;
            try { office = await _standardsRepository.LoadOfficeLayoutAsync(); }
            catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.SqlClient.SqlException)
            {
                // Only the 'nothing to publish' decision needs it: without it the publish runs in full, as before row 9674.
                Log.Warning(ex, "Publish to Master: the office layout could not be read for the nothing-to-publish decision; publishing in full");
            }

            steps.Done("catalogue reads");

            var inputs = PublishInputsOf(session.Result, approved, bindings, office, masterHashed, authoringHashed, authoringStampBefore);
            steps.Done("MASTER and AUTHORING hashes");
            var decision = PublishSkip.Decide(lastBuild, inputs.Hashes, inputs.AuthoringHasUnsavedEdits,
                office is null ? null : OfficeLayoutSave.Plan(office, lastBuild.Placements, detailNumbers));
            Log.Information("Publish to Master: {Decision} (last build {BuildId} {Kind}; MASTER {Master}, AUTHORING {Authoring}, catalogue {Catalogue})",
                decision.Why, lastBuild.Id, lastBuild.Kind, Short(inputs.Hashes.MasterSha256), Short(inputs.Hashes.AuthoringSha256), Short(inputs.Hashes.CatalogueSha256));
            if (decision.NothingToPublish)
            {
                steps.Done("nothing to publish");
                return MasterPublishResult.Nothing(decision.Why, approved.Count);
            }

            // F03: the MASTER's bytes at the start are what the replace is checked against; a MASTER there but not hashed (being written
            // while it was read, or unreadable) would only be refused after the whole build, so it stops now (review 5595).
            if (inputs.Hashes.MasterSha256 is null && StandardDetailsShareFiles.Instance.Stamp(controllerMasterPath) is not null)
                throw new InvalidOperationException("The MASTER file could not be read whole at the start of the publish (it was being written, or it cannot be read). Wait a minute, then publish again. Nothing was published.");

            // The file itself, never a copy left open from before (the last publish leaves one): what is hashed above is what is
            // built. The lock is already held here.
            var openedAt = await new AuthoringFile(_bridge, _options).OpenCurrentUnderHeldLockAsync("Nothing was published.", bridgeTimeout);
            if (inputs.AuthoringStamp != openedAt)
                throw new AuthoringFileException("The authoring file was saved while the publish was starting. Publish again to use the saved file. Nothing was published.");
            steps.Done("open AUTHORING");

            // Before anything is prepared or written: has the MASTER been edited in Revit since the last build was recorded?
            var drift = await CheckMasterAgainstLastBuildAsync(session.Result, detailNumbers, lastBuild, inputs.Hashes.MasterSha256, bridgeTimeout);
            steps.Done(drift.SkippedByHash ? "drift check (skipped: MASTER hash equals the last build's)" : "drift check in Revit");

            var initialViews = await QueryViewsAsync(_options.AuthoringPath, bridgeTimeout);
            // F05 (audit 18 Dec): a renamed view, or an approved detail's deleted one, stops the publish here - before prepare, which
            // refuses it too (bridge 1.0.86) - named, with how to fix it (N06: no re-bind offer); ResolveDetailViews used to skip it silently.
            var bindingRefusals = BindingRefusals(initialViews, bindings, approved);
            if (bindingRefusals.Count > 0)
                throw new MasterPublishBindingRefusedException(bindingRefusals);
            var initialPrefixes = await GetViewPrefixesAsync(initialViews.Select(x => x.Id), _options.AuthoringPath, bridgeTimeout);
            var authoringDetails = ResolveDetailViews(initialViews.ToDictionary(x => x.Id, x => x.Name), initialPrefixes, bindings);
            steps.Done("AUTHORING views and prefixes");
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
            // F01 (audit 18 Dec, bridge 1.0.86): an office placement the connector cannot build (no view, another file, no longer approved)
            // refuses the whole layout, named. The person is shown the list (MasterPublishLayoutRefusedException) and only on their yes is the
            // publish run again with "layoutSkipRefused": true - and then only when the connector leaves out exactly the rows they agreed to.
            BridgeReply prepared;
            try
            {
                prepared = await _bridge.SendAsync(skipRefusedLayoutRows is null
                    ? (object)new
                    {
                        verb = "preparestandarddetailspublish", authoringPath = _options.AuthoringPath,
                        masterPath = _options.MasterPath, candidatePath = tempMasterPath, confirmed = true, changedBy, layout = true,
                    }
                    : new
                    {
                        verb = "preparestandarddetailspublish", authoringPath = _options.AuthoringPath,
                        masterPath = _options.MasterPath, candidatePath = tempMasterPath, confirmed = true, changedBy, layout = true,
                        layoutSkipRefused = true,
                    }, bridgeTimeout);
            }
            catch (InvalidOperationException ex) when (skipRefusedLayoutRows is null && MasterPublishLayoutRefusal.TryRead(ex.Message) is { } refusal)
            {
                throw new MasterPublishLayoutRefusedException(refusal, ex);
            }

            var leftOut = EnumerateResultItems(prepared.Result, "layoutRefused").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList();
            var leftOutCount = TryGetInt32(prepared.Result, "layoutRefusedCount", out var n0) ? n0 : leftOut.Count;
            if (skipRefusedLayoutRows is null ? leftOutCount > 0 : !skipRefusedLayoutRows.Matches(leftOutCount, leftOut))
                throw new InvalidOperationException("The office placements the connector leaves out are not the ones you agreed to leave out "
                    + $"({leftOutCount} now: {string.Join("; ", leftOut.Take(20))}). No model was changed; publish again to see the list as it is now.");
            var permit = TryGetString(prepared.Result, "permit")
                ?? throw new InvalidOperationException("Revit did not authorize the checked publishing operation.");
            var checkedApproved = prepared.Result.GetProperty("approved").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var checkedRemove = prepared.Result.GetProperty("remove").EnumerateArray().Select(x => x.GetInt64()).OrderBy(x => x);
            if (!approved.SetEquals(checkedApproved) || !toRemove.Select(x => x.ViewId).OrderBy(x => x).SequenceEqual(checkedRemove))
                throw new InvalidOperationException("Operations and Revit read different catalogue contents. No model was changed; refresh and publish again.");
            if (!TryGetInt32(prepared.Result, "layoutSheets", out var layoutSheets) || layoutSheets <= 0
                || !TryGetInt32(prepared.Result, "layoutPlacements", out var layoutPlacements) || layoutPlacements <= 0)
                throw new InvalidOperationException("The Revit connector did not bind the office sheet layout to this publish (it needs KOR.Drafter bridge 1.0.74 or later). No model was changed.");
            steps.Done("prepare (permit)");
            tempDocumentMayBeOpen = true;
            await SaveDocumentAsync(tempMasterPath, _options.AuthoringPath, permit, bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "initial temp save", bridgeTimeout);
            steps.Done("save-as temp");
            await AssertTempMasterActiveAsync(tempDocToken, "delete", bridgeTimeout);
            if (toRemove.Count > 0)
            {
                await _bridge.SendAsync(new { verb = "delete", docPath = tempMasterPath, publishPermit = permit, ids = toRemove.Select(x => x.ViewId).ToArray() }, bridgeTimeout);
            }

            steps.Done($"delete {toRemove.Count} non-approved view(s)");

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
            steps.Done($"sheet build (apply, {buildMoves.Count} change(s))");

            await AssertTempMasterActiveAsync(tempDocToken, "post-delete save", bridgeTimeout);
            await SaveDocumentAsync(tempMasterPath, tempMasterPath, permit, bridgeTimeout);
            await AssertTempMasterActiveAsync(tempDocToken, "verification", bridgeTimeout);
            steps.Done("save temp");

            var verifiedViews = await QueryViewsAsync(tempMasterPath, bridgeTimeout);
            var verifiedPrefixes = await GetViewPrefixesAsync(verifiedViews.Select(x => x.Id), tempMasterPath, bridgeTimeout);
            var verifiedDetails = ResolveDetailViews(verifiedViews.ToDictionary(x => x.Id, x => x.Name), verifiedPrefixes, bindings);
            steps.Done("verify temp views and prefixes");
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

            // What the publish built: the file on disk after the final save, which is the one ReplaceMaster moves over the MASTER
            // (it is not opened or saved again). It is recorded only once the MASTER is replaced; a build that cannot be accounted
            // for in full stops the publish now, before the MASTER changes.
            // Row 9674: it is taken from the apply's reply ("built", bridge 1.0.79) when it can be - a full read here, after an
            // apply that moved anything, paid Revit's recompute of all 61 sheets again (302N, 8 Dec: 275,376 ms; ~3.8 s with
            // nothing moved). Those rows were read before the final save, and that holds because the save and the view queries
            // between the apply and here move no viewport. When the apply could not answer, the file is read HERE, in full.
            var catalogueViewIds = verifiedDetails.Select(x => x.ViewId).Distinct().OrderBy(x => x).ToArray();
            JsonElement builtResult;
            if (OfficeBuildPayload.BuiltByApply(applied.Result, catalogueViewIds) is { } fromApply)
            {
                builtResult = fromApply;
                Log.Information("Publish to Master: the built sheets are the apply's reply ({Count} viewports; read after its commit: {Sheets}, {Ms} ms) - no second full read",
                    TryGetInt32(fromApply, "count", out var n) ? n : -1,
                    string.Join(", ", EnumerateResultItems(fromApply, "sheetsReadAfterCommit").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString())),
                    TryGetInt64(fromApply, "readAfterCommitMs", out var ms) ? ms : -1);
                steps.Done("the built sheets (from the apply's reply)");
            }
            else
            {
                builtResult = (await _bridge.SendAsync(new
                {
                    verb = "sheetlayout", mode = "read", docPath = tempMasterPath, catalogueViewIds,
                }, SheetLayoutTimeout(bridgeTimeout))).Result;
                steps.Done("read the built sheets in full");
            }

            var builtPlacements = OfficeBuildPayload.FromRead(builtResult);
            var unframed = OfficeBuildPayload.NoTitleBlock(builtResult);
            if (unframed.Count > 0)
                throw new InvalidOperationException($"MASTER verification failed. Catalogue details sit on sheets with no title block, so the build cannot be recorded: {string.Join(", ", unframed)}. MASTER was not replaced.");
            if (builtPlacements.Count != layoutPlacements)
                throw new InvalidOperationException($"MASTER verification failed. The built sheets hold {builtPlacements.Count} catalogue viewports; the office layout states {layoutPlacements}. MASTER was not replaced.");
            steps.Done("check the built sheets");

            // N02 (audit 18 Dec): the view signed here is the one Approve signed - the same rule (SignedViews), not the lowest id alone.
            var captureTargets = SignedViews(verifiedDetails, verifiedViews).ToList();
            // F33 (audit 18 Dec, DECIDE 6): each approved drawing about to be captured is signed (bridge 1.0.86 query viewsignature) and checked
            // against the drawing that was approved (db 210 CheckCapturedSignature); one that changed is pending again and stops the publish here.
            var changedSinceApproval = await CheckSignaturesAsync(captureTargets, tempMasterPath, changedBy, bridgeTimeout);
            steps.Done($"drawings checked against their approvals ({captureTargets.Count})");
            if (changedSinceApproval.Count > 0)
                throw new MasterPublishSignatureChangedException(changedSinceApproval);

            var (pdfCapture, drawings) = await CapturePublishedPdfsAsync(captureTargets, tempMasterPath, bridgeTimeout);
            steps.Done($"PDF capture ({pdfCapture.CapturedCount} of {pdfCapture.TargetCount})");
            pdfCapture.EnsurePublishAllowed(allowPdfCaptureFailures);

            // F06 (audit 18 Dec): every built sheet is captured too, from the same built file, and stored with the details in the one commit.
            // 22 Dec: and every other catalogue sheet the built file holds (one in no office set is not built, so it was never captured again).
            // A sheet that cannot be captured stops the publish (never skipped, never "allowed"); a built sheet with no catalogue entry has no
            // key to be stored under and is named in the summary, as is a catalogue sheet the built file does not hold (that one stops nothing).
            var sheetKeys = await _standardsRepository.LoadSheetDetailNumbersAsync();
            var sheetCapture = await CaptureBuiltSheetsAsync(builtPlacements.Select(p => p.Sheet).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(), sheetKeys, await QuerySheetNumbersAsync(tempMasterPath, bridgeTimeout), tempMasterPath, bridgeTimeout);
            drawings = drawings.Concat(sheetCapture.Drawings).ToList();
            steps.Done($"sheet capture ({sheetCapture.Captured.Count} captured; {sheetCapture.NotInCatalogue.Count} built sheets not in the catalogue; {sheetCapture.NotInFile.Count} catalogue sheets not in the file)");

            var currentApproved = await _standardsRepository.LoadApprovedDetailNumbersAsync();
            if (!approved.SetEquals(currentApproved))
                throw new InvalidOperationException("Catalogue approvals changed during publishing. MASTER was not replaced; publish again to use the current approvals.");
            if (AuthoringStamp() is not { } authoringNow)
                throw new AuthoringFileException("The authoring file cannot be reached any more, so it is not known whether it was saved while the publish was running. The master was not replaced. Nothing was published.");
            if (authoringNow != openedAt)
                throw new AuthoringFileException("The authoring file was saved while the publish was running, so the master was not replaced. Publish again to use the saved file. Nothing was published.");

            // F03 (audit 18 Dec): the drift check compares only the standard sheets' viewports and titles, and only at the start. The
            // MASTER is hashed again here, in full ON THE REVIT COMPUTER (F04, bridge 1.0.87), and must be byte-for-byte the file hashed at
            // the start; its size and write time are compared once more at the very moment of the replace.
            var masterChecked = await RequireMasterAsAtStartAsync(controllerMasterPath, inputs.Hashes.MasterSha256, bridgeTimeout);
            steps.Done("MASTER hashed again on the Revit computer: unchanged since the start");

            await ReleaseTempDocumentAsync(tempDocToken, bridgeTimeout);
            steps.Done("release the temp document");
            long? replaceMs = null;
            string? backupPath;
            try
            {
                string? Replace()
                {
                    if (!Equals(StandardDetailsShareFiles.Instance.Stamp(controllerMasterPath), masterChecked))
                        throw new MasterChangedDuringPublishException();
                    commitStarted = true;
                    var replaceClock = System.Diagnostics.Stopwatch.StartNew();
                    WritePublishLock(publishLock, "committing", controllerTempMasterPath, null);
                    var backup = ReplaceMaster(controllerTempMasterPath, controllerMasterPath);
                    replaceMs = replaceClock.ElapsedMilliseconds;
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
                // Never without the promoter (F24, refused at the start): the replace runs only inside the drawings commit.
                backupPath = await _promoterRepository!.CommitPublishedDrawingsAsync(drawings,
                        $"Publish {Path.GetFileName(_options.MasterPath)}", changedBy, $"Publish to Master {DateTime.UtcNow:O}",
                        Replace,
                        backup => RestoreMaster(controllerMasterPath, backup));
                liveMasterReplaced = true;
                // G4 (row 9674): the drawings write and the replace run inside one commit; the replace is timed on its own, so
                // the database's share is the rest (it is one stored-procedure pair per drawing, in one transaction).
                steps.Done($"commit: {drawings.Count} drawing(s) written and the MASTER replaced (the replace itself {replaceMs} ms)");
            }
            catch (MasterChangedDuringPublishException)
            {
                // Refused before the replace began: the drawings write was rolled back, the MASTER is as someone saved it, and the
                // lock goes back to the last publish's record (the finally).
                throw;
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

            // Only now, with the MASTER replaced: record what it holds, so the next publish's drift check compares with it - with
            // the hash of the MASTER READ BACK from the share (never the temp's: what the next publish compares is the file there).
            var built = await HashesOfWhatWasBuiltAsync(controllerMasterPath, inputs, pdfCapture.IsComplete, bridgeTimeout);
            steps.Done("hash the MASTER read back");
            var (recordedBuildId, recordFailure) = await RecordBuildAsync(builtPlacements, changedBy, backupPath, lastBuild, built);
            steps.Done("record the build");

            // Outside the try above: by here the MASTER is replaced and the catalogue committed, so a lock that cannot be
            // marked complete is not a failed replacement (review 4873/4874) and must not be reported as one.
            // F25 (audit 18 Dec): a build that was NOT recorded leaves the lock "unrecorded", naming the build the MASTER no longer
            // matches; the next publish holds until a later build is recorded (Save layout) - see RequireRecordedSinceLastPublish.
            try
            {
                if (recordFailure is null) WritePublishLock(publishLock, "complete", controllerTempMasterPath, backupPath);
                else WritePublishLock(publishLock, Unrecorded, controllerTempMasterPath, backupPath, unrecordedAfterBuild: lastBuild.Id);
            }
            catch (Exception lockEx)
            {
                throw new InvalidOperationException(
                    "Published: the MASTER was replaced and the catalogue committed, but the publish lock could not be marked complete. "
                    + "Do not publish again; check the lock file beside the MASTER and mark or remove it once the MASTER is confirmed. "
                    + (recordFailure ?? $"The build was recorded as build {recordedBuildId}."), lockEx);
            }

            // F26 (audit 18 Dec): old MASTER backups are pruned only now - the commit returned and the build is recorded - and never
            // the one this publish made. A publish whose build was not recorded prunes nothing.
            if (recordFailure is null && backupPath is not null)
                PruneMasterBackups(Path.GetDirectoryName(backupPath)!, Path.GetFileNameWithoutExtension(controllerMasterPath), keep: backupPath);

            // The temp file was moved over the MASTER; Revit's backups of it (from its second save) stay behind - remove them.
            var tempBackups = DeleteTempBackups(controllerTempMasterPath);
            steps.Done("remove the temp's Revit backups; published");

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
                    buildMoves, buildFindings, builtPlacements.Count, recordedBuildId, recordFailure, drift.SkippedByHash),
                TempBackups: tempBackups,
                SheetCapture: sheetCapture,
                LayoutLeftOut: leftOut);
        }
        catch (Exception ex)
        {
            steps.Stopped(ex);
            throw;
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
                new[] { "PDF capture skipped because KorStandards promoter is not configured." }, targets.Select(t => t.DetailNumber).ToList()), drawings);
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

        // G1 (row 9674): the 8 Dec publish spent ~122 s between exportviews replies handling each batch's PDFs one at a time
        // (read over SMB, normalise, render a 2400 px PNG) while Revit sat idle. Now the NEXT batch's export is queued before this
        // batch's PDFs are handled, and they are handled CaptureParallelism at a time off the caller's thread. Revit's own export
        // time is unchanged; only the app's share overlaps it. The result is the same set in the same order: drawings and failures
        // are gathered per target and emitted in target order.
        // SAFE ONLY BECAUSE (review 4942): the connector's exportviews (KOR.Drafter BridgeExec.ExportViews) never clears the folder -
        // it deletes and rewrites only <key>.pdf for each view it is asked for - and each key is a detail number, which the targets
        // hold once (grouped by detail number above), so no batch's export can touch a file of another batch.
        var batches = Batch(targets, PdfCaptureBatchSize).ToList();
        Task<BridgeReply> Export(IReadOnlyList<PublishedDetailViewRow> batch)
        {
            Directory.CreateDirectory(exportFolder);
            return _bridge.SendAsync(new
            {
                verb = "exportviews",
                docPath = documentPath,
                folder = exportFolder,
                colors = "bw",
                views = batch.Select(x => new { id = x.ViewElementId, key = x.DetailNumber }).ToArray()
            }, bridgeTimeout);
        }

        Task<BridgeReply>? pending = null;
        try { pending = Export(batches[0]); }
        catch (Exception ex) { pending = Task.FromException<BridgeReply>(ex); }
        try
        {
            for (var b = 0; b < batches.Count; b++)
            {
                var batch = batches[b];
                BridgeReply? reply = null;
                Exception? exportFailure = null;
                try { reply = await pending!; }
                catch (Exception ex) { exportFailure = ex; }

                // Queue the next export now, so Revit works on it while this batch's PDFs are handled here.
                if (b + 1 < batches.Count)
                {
                    try { pending = Export(batches[b + 1]); }
                    catch (Exception ex) { pending = Task.FromException<BridgeReply>(ex); }
                }

                if (exportFailure is not null)
                {
                    foreach (var target in batch)
                    {
                        failures.Add($"{target.DetailNumber}: export failed ({exportFailure.Message})");
                    }

                    processed += batch.Count;
                    _reportProgress?.Invoke($"Capturing PDFs… {processed} of {targets.Count}");
                    continue;
                }

                var handleClock = System.Diagnostics.Stopwatch.StartNew();
                var outcomes = new (PublishedDrawingCapture? Drawing, string? Failure)[batch.Count];
                using (var gate = new SemaphoreSlim(CaptureParallelism))
                {
                    await Task.WhenAll(batch.Select(async (target, i) =>
                    {
                        await gate.WaitAsync();
                        try { outcomes[i] = await Task.Run(() => CaptureOneAsync(reply!.Result, target, batch.Count == 1)); }
                        finally { gate.Release(); }
                        _reportProgress?.Invoke($"Capturing PDFs… {Interlocked.Increment(ref processed)} of {targets.Count}");
                    }));
                }

                foreach (var (drawing, failure) in outcomes)
                {
                    if (drawing is not null)
                    {
                        drawings.Add(drawing);
                        captured++;
                    }
                    else
                    {
                        failures.Add(failure!);
                    }
                }

                Log.Information("Publish to Master: PDF batch {Batch} of {Batches} ({Count} views) handled in {Ms} ms while the next export ran",
                    b + 1, batches.Count, batch.Count, handleClock.ElapsedMilliseconds);
            }
        }
        catch
        {
            // Review 4945: a stop here must not leave the next batch's export running in Revit with nobody waiting for it - wait for
            // it (its own failure is not the one reported) so nothing the cleanup sends next can overtake it.
            if (pending is { IsCompleted: false } running)
            {
                try { await running; }
                catch (Exception ex) { Log.Warning("Publish to Master: the export queued ahead also failed ({Error})", ex.Message); }
            }

            throw;
        }

        // Every target is either captured or a failure; this path skips none, so SkippedCount is 0 by construction.
        // F13: the detail numbers with no drawing captured, so the Bluebeam sets written after a publish-anyway leave them out.
        var capturedNumbers = drawings.Select(d => d.DetailNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notCaptured = targets.Select(t => t.DetailNumber).Where(n => !capturedNumbers.Contains(n)).ToList();
        return (new MasterPublishPdfCaptureResult(targets.Count, captured, 0, failures.Count, failures, notCaptured), drawings);
    }

    /// <summary>
    /// F06 (audit 18 Dec, D contract): each built sheet that is a catalogue sheet, exported ONE at a time from the built file
    /// ({"verb":"exportsheets","docPath","sheets":["&lt;exact number&gt;"],"folder","filename","colors":"bw"}), read, previewed and returned
    /// to be stored with the details in the one commit. The reply must say the PDF exists and name EXACTLY one sheet, "&lt;number&gt; - &lt;name&gt;"
    /// (the verb falls back to a unique CONTAINS match, which would be another sheet): anything else, an empty PDF or no answer stops the
    /// publish - a sheet capture is never skipped.
    /// 22 Dec (Ian #159928): the sheets exported are <see cref="SheetsToCapture"/>'s - every catalogue sheet the built file holds, not only
    /// those this publish built. A catalogue sheet the file does not hold is not asked for (there is nothing to export): it is named in
    /// the result's NotInFile and the publish goes on.
    /// </summary>
    private async Task<MasterPublishSheetCapture> CaptureBuiltSheetsAsync(IReadOnlyList<string> builtSheets, IReadOnlyDictionary<string, string> sheetKeys,
        IReadOnlyCollection<string> sheetsInFile, string documentPath, TimeSpan bridgeTimeout)
    {
        var (wanted, notInCatalogue, notInFile) = SheetsToCapture(builtSheets, sheetKeys, sheetsInFile);
        if (wanted.Count == 0) return MasterPublishSheetCapture.None with { NotInCatalogue = notInCatalogue, NotInFile = notInFile };

        var folder = Path.Combine(_options.BridgeRoot, "exports", "standard-details-publish-sheets", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        var drawings = new List<PublishedDrawingCapture>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var sheet = wanted[i];
            _reportProgress?.Invoke($"Capturing the sheets… {i + 1} of {wanted.Count}");
            BridgeReply reply;
            try
            {
                Directory.CreateDirectory(folder);
                reply = await _bridge.SendAsync(new { verb = "exportsheets", docPath = documentPath, sheets = new[] { sheet }, folder, filename = $"sheet-{i + 1:000}", colors = "bw" }, bridgeTimeout);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Sheet {sheet} could not be captured ({ex.Message}). Nothing was published; the MASTER was not replaced.", ex);
            }

            if (!TryResolveExportedSheetPdf(reply.Result, sheet, out var pdf, out var why))
                throw new InvalidOperationException($"Sheet {sheet} could not be captured: {why}. Nothing was published; the MASTER was not replaced.");
            var path = ResolveControllerFilePath(pdf);
            var bytes = File.Exists(path) ? await File.ReadAllBytesAsync(path) : Array.Empty<byte>();
            if (bytes.Length == 0)
                throw new InvalidOperationException($"Sheet {sheet} could not be captured: the exported PDF is missing or empty. Nothing was published; the MASTER was not replaced.");
            var preview = await CapturedDetailPdf.RenderPreviewAsync(bytes);
            drawings.Add(new PublishedDrawingCapture(sheetKeys[sheet], bytes, preview.Png, preview.Width, preview.Height));
        }

        return new MasterPublishSheetCapture(wanted, notInCatalogue, drawings) { NotInFile = notInFile };
    }

    /// <summary>Which sheets the publish captures (22 Dec): every catalogue sheet (<paramref name="sheetKeys"/>, by sheet number) that this
    /// publish built or that the built file holds (<paramref name="sheetsInFile"/>, the file's own sheet numbers), in sheet-number order.
    /// Also the built sheets with no catalogue sheet (nothing to store their PDF under), and the catalogue sheets that are neither built nor
    /// in the file (nothing to export). Sheet numbers are compared without regard to case, as the catalogue's keys are.</summary>
    internal static (IReadOnlyList<string> Wanted, IReadOnlyList<string> NotInCatalogue, IReadOnlyList<string> NotInFile) SheetsToCapture(
        IReadOnlyList<string> builtSheets, IReadOnlyDictionary<string, string> sheetKeys, IReadOnlyCollection<string> sheetsInFile)
    {
        // A sheet is asked for by the number the FILE gives it (the export's reply is checked against that exact number); the catalogue's
        // own spelling is used only to name a sheet the file does not hold.
        var catalogue = new HashSet<string>(sheetKeys.Keys, StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(builtSheets.Where(catalogue.Contains), StringComparer.OrdinalIgnoreCase);
        wanted.UnionWith(sheetsInFile.Where(catalogue.Contains));
        return (wanted.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(),
            builtSheets.Where(s => !catalogue.Contains(s)).ToList(),
            catalogue.Where(s => !wanted.Contains(s)).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The sheet numbers of the sheets in <paramref name="documentPath"/> (query kind=sheets, the connector's QuerySheets: each
    /// sheet's "number"). Sheets with no number are left out.</summary>
    private async Task<IReadOnlyCollection<string>> QuerySheetNumbersAsync(string documentPath, TimeSpan bridgeTimeout)
    {
        var reply = await _bridge.SendAsync(new { verb = "query", docPath = documentPath, kind = "sheets" }, bridgeTimeout);
        return EnumerateResultItems(reply.Result, "sheets")
            .Select(item => TryGetString(item, "number")?.Trim() ?? "")
            .Where(number => number.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>F06: an exportsheets reply for ONE sheet: "exists" true, a "pdf", and "sheets" holding exactly one entry that starts
    /// "&lt;number&gt; - " (the exact sheet, not a contains match).</summary>
    internal static bool TryResolveExportedSheetPdf(JsonElement result, string sheetNumber, out string pdf, out string why)
    {
        pdf = TryGetString(result, "pdf") ?? "";
        var named = EnumerateResultItems(result, "sheets").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList();
        why = !TryGetBool(result, "exists", out var exists) || !exists ? "Revit did not say the PDF exists"
            : pdf.Length == 0 ? "the reply names no PDF"
            : named.Count != 1 ? $"the reply names {named.Count} sheets for one"
            : !named[0].StartsWith(sheetNumber + " - ", StringComparison.Ordinal) ? $"Revit exported \"{named[0]}\", not sheet {sheetNumber}"
            : "";
        return why.Length == 0;
    }

    /// <summary>F33: each target's view signed in <paramref name="documentPath"/> and checked against its approval, one at a time; the details
    /// that are no longer approved (changed since approval, or approval withdrawn). A connector that gives no signature stops the publish.</summary>
    private async Task<IReadOnlyList<CapturedSignatureCheck>> CheckSignaturesAsync(IReadOnlyList<PublishedDetailViewRow> targets, string documentPath,
        string changedBy, TimeSpan bridgeTimeout)
    {
        // Every signature is read BEFORE KorStandards is asked about any (review 5639): a connector that cannot sign one stops the publish
        // with no detail's state changed. The checks themselves write ('adopted', 'back-to-pending') and stand even if the publish stops later.
        var signatures = new List<(PublishedDetailViewRow Target, string Signature)>();
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            _reportProgress?.Invoke($"Reading each drawing's signature… {i + 1} of {targets.Count}");
            var reply = await _bridge.SendAsync(new { verb = "query", kind = "viewsignature", docPath = documentPath, viewId = target.ViewElementId }, bridgeTimeout);
            signatures.Add((target, SignatureOf(reply.Result)
                ?? throw new InvalidOperationException($"The Revit connector gave no drawing signature for {target.DetailNumber} (it needs KOR.Drafter bridge 1.0.86 or later), "
                    + "so it cannot be told whether the drawing is the one approved. Nothing was published.")));
        }

        var changed = new List<CapturedSignatureCheck>();
        for (var i = 0; i < signatures.Count; i++)
        {
            var (target, signature) = signatures[i];
            _reportProgress?.Invoke($"Checking each drawing against the one approved… {i + 1} of {signatures.Count}");
            var check = await _promoterRepository!.CheckCapturedSignatureAsync(target.DetailNumber, signature, changedBy);
            if (!check.StaysApproved)
            {
                if (check.Outcome is not ("back-to-pending" or "not-approved"))
                    throw new InvalidOperationException($"KorStandards answered '{check.Outcome}' for {target.DetailNumber}'s drawing, which this app does not know. Nothing was published.");
                changed.Add(check);
            }
        }

        return changed;
    }

    /// <summary>A viewsignature reply's "signature": 64 hex characters, lower case (db 210's form); null when there is none.</summary>
    internal static string? SignatureOf(JsonElement result)
        => TryGetString(result, "signature")?.Trim().ToLowerInvariant() is { Length: 64 } s && s.All(Uri.IsHexDigit) ? s : null;

    /// <summary>How many exported PDFs are read and rendered at once. Each holds one PDF (about 0.1-1 MB) and one 2400 px PNG.</summary>
    internal const int CaptureParallelism = 4;

    /// <summary>One exported view: its PDF read from the share, normalised and previewed - or why it could not be.</summary>
    private async Task<(PublishedDrawingCapture? Drawing, string? Failure)> CaptureOneAsync(JsonElement exportReply, PublishedDetailViewRow target, bool singleViewRequest)
    {
        try
        {
            if (!TryResolveExportedViewPdf(exportReply, target.ViewElementId, target.DetailNumber, singleViewRequest, out var exportedPdf, out var error))
                return (null, $"{target.DetailNumber}: {error}");
            var path = ResolveControllerFilePath(exportedPdf);
            if (!File.Exists(path))
                return (null, $"{target.DetailNumber}: export returned '{exportedPdf}', but the PDF was not readable.");
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
                return (null, $"{target.DetailNumber}: Revit exported an empty PDF; it is not stored."); // F35
            var preview = await CapturedDetailPdf.RenderPreviewAsync(bytes);
            return (new PublishedDrawingCapture(target.DetailNumber, bytes, preview.Png, preview.Width, preview.Height), null);
        }
        catch (Exception ex)
        {
            return (null, $"{target.DetailNumber}: {ex.Message}");
        }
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

    /// <summary>F24: why a publish with no promoter connection does not start.</summary>
    internal const string NoPromoter = "No KorStandards promoter connection is configured on this PC, so a publish could not store the drawings it "
        + "captures or record what it built. Nothing was published. Tell Ian.";

    /// <summary>
    /// ROW 10361: the publish's first question to the Revit computer waits <see cref="AuthoringFile.FirstAnswerTimeout"/> (or the
    /// caller's timeout when that is shorter), not the publish's 15 minutes: on 16 Dec 23:26-23:41 a publish waited 15 minutes on
    /// this ping because no Revit was open on KOR-302N. Nothing is opened, hashed or written before it answers; the publish lock is
    /// put back as it was (the finally of <see cref="PublishAsync"/>).
    /// </summary>
    private async Task<BridgeReply> FirstPingAsync(TimeSpan bridgeTimeout)
    {
        var wait = AuthoringFile.FirstAnswerTimeout < bridgeTimeout ? AuthoringFile.FirstAnswerTimeout : bridgeTimeout;
        try
        {
            return await _bridge.SendAsync(new { verb = "ping" }, wait);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException(NoRevitAnswering(_options, wait), ex);
        }
    }

    /// <summary>The words of a first ping that got no answer: the computer named from the bridge share, the seconds waited.</summary>
    internal static string NoRevitAnswering(StandardDetailsMasterPublishOptions options, TimeSpan waited)
        => $"No Revit answering on {RevitComputer(options)}: it did not answer within {waited.TotalSeconds:0} seconds. "
           + "Open Revit there (with no message box waiting), then publish again. Nothing was published.";

    /// <summary>The Revit computer's name, read from the bridge share (\\KOR-302N\...); "the Revit computer" when it is not a share.</summary>
    internal static string RevitComputer(StandardDetailsMasterPublishOptions options)
    {
        var root = options.BridgeRoot ?? "";
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var host = root.TrimStart('\\').Split('\\', '/')[0];
            if (host.Length > 0) return host.ToUpperInvariant();
        }

        return "the Revit computer";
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
        await _bridge.SendAsync(OpenDocumentCommand(_options.AuthoringPath), bridgeTimeout);
    }

    /// <summary>How Standard Details opens a file in Revit: the file itself, not a detached copy. Shared with <see cref="AuthoringFile"/>.</summary>
    internal static object OpenDocumentCommand(string path) => new
    {
        verb = "opendoc",
        path,
        detach = false,
        worksets = "preserve"
    };

    /// <summary>The newest recorded build of the MASTER (detail.vw_LastOfficeBuild for its file name). No build, an empty one, or a
    /// catalogue that binds no views STOPS the publish - before any model is opened - and is never read as "nothing changed".</summary>
    private async Task<OfficeBuild> LoadLastBuildAsync(IReadOnlyDictionary<long, string> detailNumbers)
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
        return lastBuild;
    }

    /// <summary>What this publish is about to build from, hashed (row 9674): the MASTER and AUTHORING files as they are on the share
    /// now (hashed by the bridge, one request each; a file not there or moved while hashed gives null, which matches nothing; no hash
    /// in the reply throws), the catalogue as read, and whether Revit
    /// holds unsaved AUTHORING edits (the ping's "modified"; a reply that does not say counts as unsaved). Also AUTHORING's size and
    /// write time, so the record can tell whether it changed while the publish ran.
    /// F04 (audit 18 Dec): BOTH FILES ARE HASHED IN FULL, every time - on the Revit computer (bridge 1.0.87 query fileinfo "hash": true,
    /// streamed there over the office LAN), never on this PC (Ian 8 Dec: "NOTHING should be over vpn"; O-A's local read took 46-93 s per
    /// ~111 MB file over the VPN). Db 205 let a file whose size and write time equalled the recorded ones reuse the recorded hash; a
    /// skip is still decided only on bytes hashed now. A file the bridge says moved while it hashed it ("stable": false) gives no hash
    /// (null: counts as changed); so does AUTHORING when its size or write time here moved across the request (metadata only).</summary>
    private PublishInputs PublishInputsOf(JsonElement session, IReadOnlySet<string> approved, IReadOnlyList<CatalogueBindingRow> bindings,
        IReadOnlyList<OfficeLayoutRow>? office, BridgeFileHash master, BridgeFileHash authoring, FileStamp? authoringStampBefore)
    {
        var authoringHash = Equals(authoringStampBefore, AuthoringStamp()) ? authoring.Sha256 : null; // written while it was hashed
        var catalogue = office is null ? null : PublishSkip.CatalogueSha256(approved, bindings, office);
        var open = FindOpenDocument(session, _options.AuthoringPath);
        var unsaved = open is { } doc && (!TryGetBool(doc, "modified", out var modified) || modified);
        return new PublishInputs(new OfficeBuildHashes(master.Sha256, authoringHash, catalogue), unsaved, authoringStampBefore);
    }

    /// <summary>F04: what a fileinfo "hash": true reply says of one model. <see cref="Sha256"/> is upper-case hex, as the build records it;
    /// null when the file is not there (<see cref="Exists"/> false) or moved while the bridge hashed it.</summary>
    internal sealed record BridgeFileHash(bool Exists, string? Sha256, FileStamp? Stamp, long? HashMs);

    /// <summary>F04: the request that hashes a model on the Revit computer (bridge 1.0.87). Keys: verb, kind, path, hash - none the
    /// client overwrites (DrafterBridgeClient sets only "id").</summary>
    internal static object FileHashCommand(string revitHostPath) => new { verb = "query", kind = "fileinfo", path = revitHostPath, hash = true };

    internal static string NoBridgeHash(string label) => $"The Revit computer gave no hash of the {label} (it needs KOR.Drafter bridge 1.0.87 or later), "
        + "and this PC never reads the models itself. Nothing was published. Tell Ian.";

    /// <summary>F04: reads a fileinfo "hash": true reply. A file that exists with no well-formed sha256 is refused (an older bridge); never
    /// read locally instead.</summary>
    internal static BridgeFileHash ReadBridgeHash(JsonElement result, string label)
    {
        if (TryGetBool(result, "exists", out var exists) && !exists) return new BridgeFileHash(false, null, null, null);
        var sha = TryGetString(result, "sha256");
        if (sha is not { Length: 64 } || !sha.All(Uri.IsHexDigit)) throw new InvalidOperationException(NoBridgeHash(label));
        long? ms = result.TryGetProperty("hashMs", out var t) && t.TryGetInt64(out var v) ? v : null;
        if (!TryGetBool(result, "stable", out var stable) || !stable) return new BridgeFileHash(true, null, null, ms); // moved while hashed
        FileStamp? stamp = result.TryGetProperty("length", out var l) && l.TryGetInt64(out var length)
                           && DateTime.TryParse(TryGetString(result, "lastWriteUtc"), CultureInfo.InvariantCulture,
                               DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var written)
            ? new FileStamp(length, DateTime.SpecifyKind(written, DateTimeKind.Utc))
            : null;
        return new BridgeFileHash(true, sha.ToUpperInvariant(), stamp, ms);
    }

    /// <summary>AUTHORING's size and last write time on the share, or null when they cannot be read.</summary>
    private FileStamp? AuthoringStamp()
    {
        try
        {
            return StandardDetailsShareFiles.Instance.Stamp(ResolveControllerFilePath(_options.AuthoringPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Log.Warning(ex, "Publish to Master: AUTHORING's size and last write time could not be read on the share");
            return null;
        }
    }

    /// <summary>The hashes recorded with the build: the MASTER as READ BACK from the share now that it is replaced; AUTHORING's only
    /// when Revit held no unsaved edits of it at the start and the file is as it was then (else null: the next publish runs in full);
    /// the catalogue as read at the start (approvals were re-checked equal before the replace; bindings and the layout were NOT - the
    /// connector binds the layout at prepare, later). An edit to either made during the publish and LEFT is caught: the catalogue hash
    /// covers approvals, bindings and layout, so the next publish's hash differs and it runs in full. The gap is an edit made during
    /// the publish and UNDONE before the next one (review 4946): the hash matches again while the MASTER holds the edited state - the
    /// placements comparison in PublishSkip.Decide catches that for a layout position, not for a binding. A publish whose PDF capture was NOT
    /// complete (published anyway after the "PDFs may remain stale" prompt) records neither AUTHORING's nor the catalogue's hash
    /// (review 4942): Publish to Master is the only path that captures the MASTER's drawings, so the next publish must not answer
    /// "nothing to publish" while drawings are missing. The MASTER's hash is still recorded - the drift check's skip stays sound.</summary>
    private async Task<OfficeBuildHashes> HashesOfWhatWasBuiltAsync(string controllerMasterPath, PublishInputs inputs, bool pdfCaptureComplete, TimeSpan bridgeTimeout)
    {
        // ALWAYS a full hash (row 9674, db 205): no recorded hash or stamp is reused. The bytes there were written by Revit's save of
        // the temp and moved in by File.Replace, so only hashing them proves them. F04: hashed on the Revit computer (bridge 1.0.87),
        // never read on this PC; the stamp recorded is the bridge's, read around its hash (null when the file moved while hashed).
        string? master = null;
        FileStamp? masterStamp = null;
        try
        {
            var read = ReadBridgeHash((await _bridge.SendAsync(FileHashCommand(_options.MasterPath), bridgeTimeout)).Result, "replaced MASTER");
            (master, masterStamp) = (read.Sha256, read.Stamp);
            Log.Information("Publish to Master: the replaced MASTER hashed on the Revit computer, sha256 {Hash}, in {Ms} ms", Short(master), read.HashMs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
        {
            // The MASTER is already replaced: nothing can be refused now. No hash is recorded, so the next publish checks it in Revit.
            Log.Warning("Publish to Master: the replaced MASTER could not be hashed on the Revit computer ({Error}); the next publish checks it in Revit", ex.Message);
        }

        if (!pdfCaptureComplete)
        {
            Log.Warning("Publish to Master: PDF capture was incomplete, so the build records no AUTHORING or catalogue hash; the next publish runs in full");
            return new OfficeBuildHashes(master, null, null, MasterStamp: masterStamp);
        }

        // AUTHORING's stamp is the one read before its hash at the start, unchanged after that read and unchanged now.
        var authoringKept = !inputs.AuthoringHasUnsavedEdits && inputs.AuthoringStamp is not null && Equals(inputs.AuthoringStamp, AuthoringStamp());
        var authoring = authoringKept ? inputs.Hashes.AuthoringSha256 : null;
        return new OfficeBuildHashes(master, authoring, inputs.Hashes.CatalogueSha256,
            MasterStamp: masterStamp, AuthoringStamp: authoring is null ? null : inputs.AuthoringStamp);
    }

    private sealed record PublishInputs(OfficeBuildHashes Hashes, bool AuthoringHasUnsavedEdits, FileStamp? AuthoringStamp);

    /// <summary>F03: the MASTER hashed again in full just before the commit; it must be the bytes hashed at the start (none there at the
    /// start: none there now). F04: the hash is the Revit computer's (bridge 1.0.87), never a read on this PC. Returns the MASTER's size and
    /// write time as this PC sees them (metadata only), taken before and after the bridge's hash and equal to the size and write time the
    /// bridge hashed - which the replace compares once more. Throws <see cref="MasterChangedDuringPublishException"/> otherwise,
    /// including when the start hash is not known or the file moved while it was hashed: a change cannot then be ruled out. A bridge that
    /// gives no hash is refused (no local read instead).</summary>
    private async Task<FileStamp?> RequireMasterAsAtStartAsync(string controllerMasterPath, string? masterSha256AtStart, TimeSpan bridgeTimeout)
    {
        var before = StandardDetailsShareFiles.Instance.Stamp(controllerMasterPath);
        if (before is null)
            return masterSha256AtStart is null ? null : throw new MasterChangedDuringPublishException();

        BridgeFileHash read;
        try { read = ReadBridgeHash((await _bridge.SendAsync(FileHashCommand(_options.MasterPath), bridgeTimeout)).Result, "MASTER"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            throw new MasterChangedDuringPublishException(ex);
        }

        var after = StandardDetailsShareFiles.Instance.Stamp(controllerMasterPath);
        if (read.Stamp is null || !PublishSkip.Same(read.Sha256, masterSha256AtStart) || before != after || read.Stamp != after)
        {
            Log.Warning("Publish to Master: the MASTER is not the file hashed at the start (start {Start}, now {Now}; here {Before} / {After}, bridge {Bridge}); not replaced",
                Short(masterSha256AtStart), Short(read.Sha256), before, after, read.Stamp);
            throw new MasterChangedDuringPublishException();
        }

        return after;
    }

    /// <summary>The first 12 hex characters of a hash, for the log; "none" when it is not known.</summary>
    private static string Short(string? hash) => hash is { Length: >= 12 } ? hash[..12] : "none";

    /// <summary>
    /// THE DRIFT CHECK (row 9670, db 201). Publish rebuilds the MASTER's sheets from the database, so a viewport the gatekeeper
    /// moved in Revit on the MASTER and never saved back would be silently overwritten. So, before anything is prepared or
    /// written, the MASTER is compared with WHAT THE LAST BUILD LEFT (detail.vw_LastOfficeBuild for the master's file name) -
    /// not with the office sets, which may have been edited since on purpose. ANY finding, of any kind, stops the publish;
    /// no recorded build stops it too (<see cref="LoadLastBuildAsync"/>, before any model is opened). The check runs IN REVIT
    /// only when the MASTER file's sha256 differs from the one the last build recorded (row 9674, db 203; a build recorded without
    /// one - before 203, a baseline, a Save layout - always differs): a MASTER byte-identical to what the build left cannot hold an
    /// edit made since. A MASTER open in Revit with unsaved edits stops the publish either way. When it runs, the MASTER is opened
    /// the way AUTHORING is (opendoc, not detached) unless it is already open, checked read-only (sheetlayout check), and closed
    /// again without saving.
    /// </summary>
    private async Task<MasterDriftCheck> CheckMasterAgainstLastBuildAsync(JsonElement session, IReadOnlyDictionary<long, string> detailNumbers,
        OfficeBuild lastBuild, string? masterSha256Now, TimeSpan bridgeTimeout)
    {
        if (!PublishSkip.DriftCheckNeeded(lastBuild, masterSha256Now))
        {
            RequireCleanIfOpen(FindOpenMaster(session), MasterUse.Check);
            Log.Information("Publish to Master: drift check not sent to Revit - the MASTER's sha256 {Hash} equals build {BuildId}'s", Short(masterSha256Now), lastBuild.Id);
            return new MasterDriftCheck(lastBuild, 0, 0, SkippedByHash: true);
        }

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
        var (nothing, _, failedTo) = Words(use);
        var openMaster = FindOpenMaster(session);
        var masterWasOpen = openMaster is not null;
        RequireCleanIfOpen(openMaster, use);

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
    /// <remarks>The authoring file is opened current and the publish lock held throughout, because closing the MASTER makes the authoring
    /// file the active one. What is READ is the MASTER: one already open and clean is read as it stands in Revit, which can be older
    /// than the file on the share (<see cref="OnMasterAsync"/>).</remarks>
    internal async Task<MasterLayoutSaveResult> SaveLayoutAsync(TimeSpan bridgeTimeout, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection = null, Microsoft.Data.SqlClient.SqlTransaction? transaction = null)
    {
        ValidateOptions();
        if (_promoterRepository is not { } recorder)
            throw new InvalidOperationException("No KorStandards promoter connection is configured, so the layout cannot be saved. Nothing was saved.");
        return await new AuthoringFile(_bridge, _options).WithCurrentAsync("Nothing was saved.",
            reads => SaveLayoutAsync(reads.Session, recorder, bridgeTimeout, changedBy, connection, transaction), bridgeTimeout);
    }

    private async Task<MasterLayoutSaveResult> SaveLayoutAsync(JsonElement session, IMasterPublishRecorder recorder, TimeSpan bridgeTimeout, string changedBy,
        Microsoft.Data.SqlClient.SqlConnection? connection, Microsoft.Data.SqlClient.SqlTransaction? transaction)
    {
        var bindings = await _standardsRepository.LoadCatalogueBindingAsync(includeSheets: false, includeRetired: true);
        var detailNumbers = bindings.Where(x => x.ViewElementId is not null)
            .GroupBy(x => x.ViewElementId!.Value)
            .ToDictionary(g => g.Key, g => g.First().DetailNumber);
        if (detailNumbers.Count == 0)
            throw new InvalidOperationException("The catalogue binds no detail views, so the MASTER's sheets cannot be read. Nothing was saved.");

        _reportProgress?.Invoke("Reading the MASTER's sheets (the first read of a freshly opened file takes about 4 minutes)...");
        var reply = await OnMasterAsync(session, new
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
        var recorded = await recorder.SaveOfficeLayoutAsync(plan.Sheets, document, read,
            $"Save layout {DateTime.UtcNow:O}: {plan.Changed} placement(s) on {plan.Sheets.Count} sheet(s)", changedBy, connection, transaction);
        if (!recorded.Ok || recorded.BuildId is not { } buildId)
            throw new InvalidOperationException($"The layout was not saved: {recorded.Message} Nothing was saved.");
        return new MasterLayoutSaveResult(read, plan, buildId);
    }

    private static (string Nothing, string Then, string FailedTo) Words(MasterUse use) => use == MasterUse.Check
        ? ("Nothing was published.", "then publish", "checked")
        : ("Nothing was saved.", "then Save layout", "read");

    /// <summary>A MASTER open in Revit is used only when the connector says it has NO unsaved changes (a reply that does not say is
    /// not a clean MASTER). Throws, naming what was and was not done, otherwise. Nothing to do when it is not open.</summary>
    private static void RequireCleanIfOpen(JsonElement? openMaster, MasterUse use)
    {
        if (openMaster is not { } open) return;
        var (nothing, then, failedTo) = Words(use);
        if (!TryGetBool(open, "modified", out var modified))
            throw new InvalidOperationException($"The MASTER is open in Revit and the connector did not say whether it has unsaved changes, so it cannot be {failedTo}. Close the MASTER in Revit, {then}. {nothing}");
        if (modified)
            throw new InvalidOperationException(use == MasterUse.Check
                ? $"The MASTER is open in Revit with unsaved changes. Save it in Revit and use Save layout (which reads only the saved file), or close it without saving, {then}. {nothing}"
                : $"The MASTER is open in Revit with unsaved changes. Save it in Revit (Save layout reads the saved file), {then}. {nothing}");
    }

    /// <summary>The MASTER's entry in a ping's "openDocs", or null when it is not open.</summary>
    private JsonElement? FindOpenMaster(JsonElement ping) => FindOpenDocument(ping, _options.MasterPath);

    /// <summary>The entry for <paramref name="documentPath"/> in a ping's "openDocs", or null when it is not open.</summary>
    internal static JsonElement? FindOpenDocument(JsonElement ping, string documentPath)
    {
        foreach (var doc in EnumerateResultItems(ping, "openDocs"))
        {
            if (TryGetString(doc, "path") is { Length: > 0 } path
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(documentPath), StringComparison.OrdinalIgnoreCase))
                return doc;
        }

        return null;
    }

    /// <summary>Records the build after the MASTER is replaced. A failure is returned, loud, never thrown away: the MASTER is
    /// already replaced, and the next publish's drift check would compare it with the build before this one.</summary>
    private async Task<(int? BuildId, string? Failure)> RecordBuildAsync(IReadOnlyList<OfficeBuildPlacement> built, string changedBy, string? backupPath, OfficeBuild lastBuild,
        OfficeBuildHashes hashes)
    {
        string Failed(string why) =>
            $"The MASTER was replaced, but what it holds was NOT recorded in KorStandards: {why} "
            + $"The next publish is held (the MASTER no longer matches build {lastBuild.Id}); use Save layout to record the MASTER's sheets before publishing again.";

        if (_promoterRepository is null)
            return (null, Failed("no KorStandards promoter connection is configured."));
        try
        {
            var recorded = await _promoterRepository.RecordOfficeBuildAsync("publish", Path.GetFileName(_options.MasterPath), built,
                $"Publish to Master {DateTime.UtcNow:O}" + (backupPath is null ? "" : $"; previous MASTER kept as {Path.GetFileName(backupPath)}"), changedBy,
                hashes: hashes);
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

            // No pruning here (F26): the backup just made is what a failed commit restores, so old ones are pruned by the publish
            // only after the commit and the build record (PruneMasterBackups).
            File.Replace(tempMasterPath, masterPath, destinationBackupFileName: backupPath, ignoreMetadataErrors: true);
            return backupPath;
        }

        File.Move(tempMasterPath, masterPath);
        return null;
    }

    /// <summary>Keeps the five newest backups of this MASTER by name, and ALWAYS <paramref name="keep"/> (the one the publish just made,
    /// even when five later-named ones are there, e.g. after a clock correction). Best-effort: a file that cannot be deleted stays.</summary>
    internal static void PruneMasterBackups(string archiveDirectory, string masterName, string keep)
    {
        try
        {
            var pattern = $"^{Regex.Escape(masterName)}\\.\\d{{8}}-\\d{{6}}\\.rvt$";
            var kept = Path.GetFullPath(keep);
            var obsolete = Directory.EnumerateFiles(archiveDirectory)
                .Where(path => Regex.IsMatch(Path.GetFileName(path), pattern, RegexOptions.IgnoreCase))
                .Where(path => !string.Equals(Path.GetFullPath(path), kept, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .Skip(4)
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

    /// <summary>
    /// F25 (audit 18 Dec): a publish that replaced the MASTER and could not record its build leaves the lock <see cref="Unrecorded"/>
    /// with the build it no longer matches. The next publish HOLDS until a later build is recorded (Save layout records one): the
    /// drift check would otherwise compare the MASTER with that older build, and identical placements would pass it. Only Publish to
    /// Master holds; Add detail, Open PDF and the other users of the lock do not change the MASTER and are not stopped.
    /// </summary>
    internal static void RequireRecordedSinceLastPublish(byte[] previousLock, OfficeBuild lastBuild)
    {
        var text = System.Text.Encoding.UTF8.GetString(previousLock).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (!text.StartsWith('{')) return;
        using var state = JsonDocument.Parse(text);
        if (!state.RootElement.TryGetProperty("phase", out var phase) || phase.GetString() != Unrecorded) return;
        var after = state.RootElement.TryGetProperty("unrecordedAfterBuild", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : int.MaxValue;
        if (lastBuild.Id > after) return;
        throw new InvalidOperationException(
            $"The last publish replaced the MASTER but could not record what it built, so the MASTER cannot be checked against build {lastBuild.Id}. "
            + "Use Save layout to record the MASTER's sheets, then publish again. Nothing was published."
            + (after == int.MaxValue ? " (The lock file beside the MASTER does not name the build it was left after, so it holds until it is cleared by hand: tell Ian.)" : ""));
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
            // The stop's own error is the one reported (see the summary); the log keeps this one.
            Serilog.Log.Warning(ex, "Publish to Master: the publish lock's previous contents could not be put back");
        }
    }

    /// <summary>F25: the lock's phase after a publish that replaced the MASTER but could not record what it built.</summary>
    internal const string Unrecorded = "unrecorded";

    /// <param name="unrecordedAfterBuild">With <see cref="Unrecorded"/>: the last build recorded before that publish; the next publish holds
    /// until a later one is recorded.</param>
    internal static void WritePublishLock(FileStream stream, string phase, string? candidate, string? backup, int? unrecordedAfterBuild = null)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            phase, candidate, backup, machine = Environment.MachineName, user = Environment.UserName, utc = DateTime.UtcNow, unrecordedAfterBuild,
        }));
        stream.Position = 0;
        stream.Write(bytes);
        stream.SetLength(bytes.Length);
        stream.Flush(flushToDisk: true);
    }

    private string ResolveControllerFilePath(string revitHostPath) => ResolveControllerFilePath(_options, revitHostPath);

    /// <summary>The path this PC reaches a Revit-host file by. Shared with <see cref="AuthoringFile"/>.</summary>
    internal static string ResolveControllerFilePath(StandardDetailsMasterPublishOptions options, string revitHostPath)
    {
        var fullPath = Path.GetFullPath(revitHostPath);
        if (!IsLocalDrivePath(fullPath))
        {
            return fullPath;
        }

        if (!TryGetBridgeDriveShare(options, out var host, out var driveLetter))
        {
            var bridgeRoot = Path.GetPathRoot(options.BridgeRoot);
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

    private static bool TryGetBridgeDriveShare(StandardDetailsMasterPublishOptions options, out string host, out char driveLetter)
    {
        host = "";
        driveLetter = '\0';

        var root = Path.GetPathRoot(options.BridgeRoot);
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

        var views = ViewsOf(reply.Result);
        if (views.Count == 0)
        {
            throw new InvalidOperationException("Drafter bridge query returned zero views; refusing to publish an unverifiable MASTER.");
        }

        return views;
    }

    /// <summary>The views of a query kind=views reply (templates included, as the publish has always read them). N02: Approve reads
    /// the authoring file's views through this too, so both pick the signed view from the same set.</summary>
    internal static IReadOnlyList<BridgeView> ViewsOf(JsonElement result)
    {
        var views = new List<BridgeView>();
        foreach (var item in EnumerateResultItems(result, "views", "items", "elements", "results"))
        {
            if (!TryGetInt64(item, "id", out var id))
            {
                continue;
            }

            var name = TryGetString(item, "name") ?? "";
            views.Add(new BridgeView(id, name, TryGetString(item, "type") ?? ""));
        }

        return views;
    }

    /// <summary>N02 (audit 18 Dec): which view of each detail number is signed - at Approve (in AUTHORING) and at the publish's capture (in
    /// the built file) alike: of the views that resolve to the number (ResolveDetailViews), a drafting view first, then the lowest id. The
    /// one rule; both callers pass the same kind of set (a file's views, their View Prefixes and the catalogue's bindings).</summary>
    internal static IReadOnlyList<PublishedDetailViewRow> SignedViews(IReadOnlyList<MasterPublishRemovedView> resolved, IReadOnlyList<BridgeView> views)
    {
        var kinds = views.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First().Kind);
        return resolved.GroupBy(x => x.DetailNumber, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PublishedDetailViewRow(g.Key, g
                .OrderBy(x => string.Equals(kinds.GetValueOrDefault(x.ViewId), "DraftingView", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(x => x.ViewId)
                .First().ViewId))
            .ToList();
    }

    internal const int PrefixBatchSize = ParameterBatchSize;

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

        ReadPrefixes(reply.Result, ids, prefixes);
    }

    /// <summary>The View Prefixes in one getparams reply for <paramref name="ids"/>. N02: Approve reads them through this too.</summary>
    internal static void ReadPrefixes(JsonElement result, IReadOnlyList<long> ids, IDictionary<long, string> prefixes)
    {
        var expected = ids.ToHashSet();
        var seen = new HashSet<long>();
        foreach (var item in EnumerateResultItems(result, "elements", "items", "results"))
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

    internal sealed record BridgeView(long Id, string Name, string Kind = "");

    /// <summary>F05: the bindings the connector's preflight refuses (CataloguePublishPermit.BindingRefusal, bridge 1.0.86), with the same
    /// rule: a view in the file whose name is not EXACTLY the bound one (any binding, approved or not); an approved detail whose view is not in
    /// the file. A pending or rejected detail whose view is gone, or a binding with no view, is not refused (nothing to remove).</summary>
    internal static IReadOnlyList<MasterPublishBindingRefusal> BindingRefusals(IReadOnlyList<BridgeView> views, IReadOnlyList<CatalogueBindingRow> bindings,
        IReadOnlySet<string> approved)
    {
        var byId = views.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        var refusals = new List<MasterPublishBindingRefusal>();
        foreach (var binding in bindings)
        {
            if (binding.ViewElementId is not { } id) continue;
            if (byId.TryGetValue(id, out var view))
            {
                if (!string.Equals(view.Name, binding.ViewName, StringComparison.Ordinal))
                    refusals.Add(new MasterPublishBindingRefusal(binding.DetailNumber, id, binding.ViewName, binding.DocumentName, view.Name, view.Kind));
            }
            else if (approved.Contains(binding.DetailNumber))
            {
                refusals.Add(new MasterPublishBindingRefusal(binding.DetailNumber, id, binding.ViewName, binding.DocumentName, null, null));
            }
        }

        return refusals.OrderBy(r => r.DetailNumber, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>
/// The step log of a publish (board row 9674): each step's own time and the time since the start, as Serilog lines in the app's
/// log (%APPDATA%\KorOperations\logs), so a real run is measured from the log alone. Each bridge call inside a step logs its own
/// queued / detected / read lines (<see cref="DrafterBridgeClient"/>); the step line closes the gap between them.
/// </summary>
internal sealed class PublishSteps
{
    private readonly ILogger _log;
    private readonly string _what;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private long _last;
    private string _lastStep = "start";

    internal PublishSteps(ILogger log, string what)
    {
        _log = log;
        _what = what;
        _log.Information("{What}: started", what);
    }

    internal void Done(string step)
    {
        var now = _clock.ElapsedMilliseconds;
        _log.Information("{What} step: {Step} took {StepMs} ms ({TotalMs} ms since the start)", _what, step, now - _last, now);
        _last = now;
        _lastStep = step;
    }

    internal void Stopped(Exception ex)
        => _log.Warning("{What}: stopped {StepMs} ms after step '{LastStep}' ({TotalMs} ms since the start): {Error}",
            _what, _clock.ElapsedMilliseconds - _last, _lastStep, _clock.ElapsedMilliseconds, ex.Message);
}

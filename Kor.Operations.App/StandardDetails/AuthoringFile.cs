#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

/// <summary>A stop whose message is written for the person at the screen: shown as it is, with nothing added.</summary>
internal sealed class AuthoringFileException : InvalidOperationException
{
    internal AuthoringFileException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>One view as the authoring file holds it (view templates left out).</summary>
internal sealed record AuthoringView(long Id, string Name, string Kind);

/// <summary>
/// The authoring file, open and CURRENT in the connected Revit, for whoever uses it: Add detail, Reconcile, Open PDF, Publish to
/// Master and Save layout.
/// Every read is sent with the file's path (never "whatever is active"), under the same lock a publish holds, so neither can
/// switch files under the other.
///
/// WHY "CURRENT". A publish leaves the authoring file open on the Revit computer, and opening an open file again only shows the
/// copy in memory. So a copy this object did not open itself, or one older than the file on the share, is closed and opened
/// again. closedoc DISCARDS unsaved edits and the Revit API cannot close the active document; so the MASTER is opened first
/// (and closed again when it was not open), and just before closing, Revit is asked again: unsaved edits, an answer that does
/// not say, a file still active, or two open files with one title, all stop it.
///
/// Asking and closing are two requests: an edit made on the Revit computer in the moment between them would be lost, and only the
/// connector could close that gap (a closedoc that refuses a changed file).
///
/// DOES NOT: see a drawing somebody has not saved, or write to any model. Whether Revit keeps the file locked while it holds it
/// open (so whether "open on another computer" is ever noticed here) is not known until it is tried in Revit.
/// </summary>
internal sealed class AuthoringFile
{
    /// <summary>How long the first question to the Revit computer waits: a Revit that is open answers a ping in seconds; none open
    /// never answers. Publish to Master's first ping waits this long too (row 10361), not the publish's 15 minutes.</summary>
    internal static readonly TimeSpan FirstAnswerTimeout = TimeSpan.FromSeconds(60);

    private readonly DrafterBridgeClient _bridge;
    private readonly StandardDetailsMasterPublishOptions _options;

    /// <summary>The file's size and write time when this object last opened it: while they stand, the open copy is the file.</summary>
    private FileStamp? _openedAt;

    internal AuthoringFile(DrafterBridgeClient bridge, StandardDetailsMasterPublishOptions options)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Runs <paramref name="work"/> with the authoring file open and current, holding the publish lock throughout.</summary>
    /// <param name="nothing">What a stop did not do, as a sentence ("No number was used."); it ends every message.</param>
    internal async Task<T> WithCurrentAsync<T>(string nothing, Func<Reads, Task<T>> work, TimeSpan timeout)
    {
        var (held, previous) = await Task.Run(() => TakeLock(nothing));
        try
        {
            var reads = new Reads(this, nothing, timeout);
            await MakeCurrentAsync(reads);
            return await work(reads);
        }
        finally
        {
            MasterPublisher.RestorePublishLock(held, previous);
            held.Dispose();
        }
    }

    /// <summary>
    /// F08 (audit 18 Dec, lead ruling): runs <paramref name="work"/> on the published MASTER, read only, under the publish lock - the way
    /// the publish's drift check reads it (MasterPublisher.OnMasterAsync): a MASTER already open is used where it stands, only when Revit
    /// says it has no unsaved changes, and left open; otherwise it is opened (opendoc, not detached) and, afterwards, the authoring file is
    /// made active again and the MASTER closed without saving. Nothing is saved into either file. The authoring file is made current first
    /// (WithCurrentAsync): the MASTER cannot be closed while it is the active document.
    /// </summary>
    internal Task<T> WithMasterAsync<T>(string nothing, Func<Reads, Task<T>> work, TimeSpan timeout)
        => WithCurrentAsync(nothing, async reads =>
        {
            var open = MasterPublisher.FindOpenDocument(reads.Session, _options.MasterPath);
            if (open is { } already) RequireSaved(already, "published master", reads);
            var onMaster = new Reads(this, nothing, timeout, _options.MasterPath) { Session = reads.Session };
            if (open is not null) return await work(onMaster);

            Exception? failure = null;
            var result = default(T)!;
            try
            {
                await OpenAsync(_options.MasterPath, "open the published master", reads);
                result = await work(onMaster);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            try
            {
                // An opendoc that failed (a lost reply) may still have opened it: Revit is asked rather than assumed either way.
                if (MasterPublisher.FindOpenDocument(await reads.PingAsync(), _options.MasterPath) is not null)
                {
                    await OpenAsync(_options.AuthoringPath, "open the authoring file", reads);
                    await reads.SendAsync(new { verb = "closedoc", doc = Path.GetFileNameWithoutExtension(_options.MasterPath) }, "close the published master");
                }
            }
            catch (Exception ex)
            {
                _bridge.Log.Warning(ex, "Standard Details: the MASTER opened read-only was not closed again");
                throw new AuthoringFileException((failure is null ? "" : failure.Message + " ")
                    + "The published master may still be open on the Revit computer; close it there without saving." + (failure is null ? " " + nothing : ""), failure ?? ex);
            }

            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            return result;
        }, timeout);

    /// <summary>The same for a caller that already holds the publish lock (Publish to Master). Returns the size and write time of the
    /// file that was opened, so the caller can tell whether it is the one it hashed.</summary>
    internal Task<FileStamp> OpenCurrentUnderHeldLockAsync(string nothing, TimeSpan timeout) => MakeCurrentAsync(new Reads(this, nothing, timeout));

    private (FileStream Held, byte[] Previous) TakeLock(string nothing)
    {
        var master = PathFromHere(_options.MasterPath, nothing);
        try
        {
            var held = MasterPublisher.AcquirePublishLock(master, out var previous);
            return (held, previous);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or KeyNotFoundException)
        {
            _bridge.Log.Warning(ex, "Standard Details: the publish lock was not taken");
            throw new AuthoringFileException(ex.InnerException switch
            {
                DirectoryNotFoundException => "The master's folder cannot be reached. Check that you are on the office network.",
                IOException => "Someone is publishing, or using the authoring file, right now. Wait until they finish, then try again.",
                UnauthorizedAccessException => "You do not have permission to write in the master's folder, which this needs.",
                _ when ex is not InvalidOperationException => "The record the last publish left beside the master cannot be read. Tell Ian.",
                _ => "The last publish stopped part way and has to be checked first. Tell Ian.",
            } + " " + nothing, ex);
        }
    }

    private string PathFromHere(string path, string nothing)
    {
        try
        {
            return MasterPublisher.ResolveControllerFilePath(_options, path);
        }
        catch (InvalidOperationException ex)
        {
            _bridge.Log.Warning(ex, "Standard Details: a configured path cannot be reached from this PC");
            throw new AuthoringFileException("The Standard Details settings on this PC are not right. Tell Ian. " + nothing, ex);
        }
    }

    private async Task<FileStamp> MakeCurrentAsync(Reads reads)
    {
        var file = PathFromHere(_options.AuthoringPath, reads.Nothing);
        var onShare = await StampAsync(file)
            ?? throw reads.Stop("The authoring file cannot be reached. Check that you are on the office network.");

        var ping = await reads.PingAsync(FirstAnswerTimeout);
        reads.Session = ping;
        await RequireSameYearAsync(ping, reads);

        var open = MasterPublisher.FindOpenDocument(ping, _options.AuthoringPath);
        if (open is { } already)
        {
            RequireSaved(already, "authoring file", reads);
            if (_openedAt is { } opened && opened == onShare)
            {
                return onShare;
            }

            _openedAt = null;
            await ReopenAsync(file, MasterPublisher.FindOpenDocument(ping, _options.MasterPath) is not null, reads);
        }
        else
        {
            await RequireClosedEverywhereAsync(file, reads);
            await OpenAsync(_options.AuthoringPath, "open the authoring file", reads);
        }

        if (await StampAsync(file) is not { } after || after != onShare)
        {
            throw reads.Stop("The authoring file was being saved while it was opened. Wait a minute, then try again.");
        }

        _openedAt = onShare;
        return onShare;
    }

    /// <summary>Closes the open copy and opens the file again. The MASTER stands in as the active file while that happens and is closed
    /// afterwards if it was not open before; on a stop, the authoring file is opened again and the MASTER closed the same way.</summary>
    private async Task ReopenAsync(string file, bool masterWasOpen, Reads reads)
    {
        Exception? failure = null;
        try
        {
            await OpenAsync(_options.MasterPath, "open the published master", reads);
            await CloseSavedAsync(_options.AuthoringPath, "authoring file", reads);
            await RequireClosedEverywhereAsync(file, reads);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        try
        {
            await OpenAsync(_options.AuthoringPath, "open the authoring file", reads);
            if (!masterWasOpen)
            {
                await CloseSavedAsync(_options.MasterPath, "published master", reads);
            }
        }
        catch (Exception ex)
        {
            _bridge.Log.Warning(ex, "Standard Details: the MASTER opened to reopen AUTHORING was not closed again");
            throw new AuthoringFileException(
                (failure ?? ex).Message + (masterWasOpen ? "" : " The published master may still be open on the Revit computer; close it there without saving."),
                failure ?? ex);
        }

        if (failure is not null)
        {
            throw failure;
        }
    }

    /// <summary>Closes one open file, and only when Revit says, just before, that it has no unsaved edits and is not the active one.</summary>
    private async Task CloseSavedAsync(string path, string what, Reads reads)
    {
        var ping = await reads.PingAsync();
        if (MasterPublisher.FindOpenDocument(ping, path) is not { } document)
        {
            return;
        }

        RequireSaved(document, what, reads);
        var title = TryGetString(document, "title") ?? "";
        var sameTitle = EnumerateResultItems(ping, "openDocs").Count(x => string.Equals(TryGetString(x, "title"), title, StringComparison.OrdinalIgnoreCase));
        if (title.Length == 0 || sameTitle != 1)
        {
            throw reads.Stop($"Two files with the same name as the {what} are open on the Revit computer. Close the other one there, then try again.");
        }

        if (TryGetString(ping, "activeDoc") is not { Length: > 0 } active || string.Equals(active, title, StringComparison.OrdinalIgnoreCase))
        {
            throw reads.Stop($"Revit is still showing the {what}, so it could not be closed and opened again. Close it on the Revit computer, then try again.");
        }

        await reads.SendAsync(new { verb = "closedoc", doc = title }, $"close the {what}");
    }

    private static Task<BridgeReply> OpenAsync(string path, string doing, Reads reads)
        => reads.SendAsync(MasterPublisher.OpenDocumentCommand(path), doing);

    private static void RequireSaved(JsonElement document, string what, Reads reads)
    {
        if (!TryGetBool(document, "modified", out var modified))
        {
            throw reads.Stop($"The Revit computer did not say whether the {what} has unsaved changes. Close it there, then try again.");
        }

        if (modified)
        {
            throw reads.Stop($"The {what} is open on the Revit computer with unsaved changes. Save it or close it there, then try again.");
        }
    }

    private async Task RequireSameYearAsync(JsonElement ping, Reads reads)
    {
        var authoring = await FormatAsync(_options.AuthoringPath, reads);
        var master = await FormatAsync(_options.MasterPath, reads);
        var running = TryGetString(ping, "revit");
        try
        {
            MasterPublisher.RequireCompatibleRevitVersion(running, authoring, master);
        }
        catch (InvalidOperationException ex)
        {
            throw reads.Stop(string.IsNullOrWhiteSpace(running) || string.IsNullOrWhiteSpace(authoring)
                ? "The Revit computer could not read the authoring file. Check that it is on the office network."
                : string.Equals(running, authoring, StringComparison.Ordinal)
                    ? $"The published master is a Revit {master} file, but the authoring file is Revit {authoring}. Tell Ian."
                    : $"The Revit computer is running Revit {running}, but the authoring file is Revit {authoring}. Open Revit {authoring} there, then try again.", ex);
        }
    }

    private static async Task<string?> FormatAsync(string path, Reads reads)
        => TryGetString((await reads.SendAsync(new { verb = "query", kind = "fileinfo", path }, "read the authoring file")).Result, "format");

    private static Task<FileStamp?> StampAsync(string file) => Task.Run(() =>
    {
        try
        {
            return StandardDetailsShareFiles.Instance.Stamp(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The caller says "cannot be reached" in its own words; the log keeps the cause that message leaves out.
            Serilog.Log.Warning(ex, "Standard Details: the authoring file {File} could not be stamped", file);
            return null;
        }
    });

    /// <summary>Stops when another program holds the file open. Asked only while the Revit computer itself does not have it open.</summary>
    private static async Task RequireClosedEverywhereAsync(string file, Reads reads)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int lockViolation = unchecked((int)0x80070021);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Task.Run(() => { using var alone = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None); });
                return;
            }
            catch (IOException ex) when (ex.HResult is sharingViolation or lockViolation)
            {
                if (attempt == 3)
                {
                    throw reads.Stop("The authoring file is open on another computer. Save it and close it there, then try again.", ex);
                }

                await Task.Delay(500); // a backup or a virus check lets go in a moment; a person at Revit does not
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw reads.Stop("The authoring file cannot be opened. Check that you are on the office network.", ex);
            }
        }
    }

    /// <summary>What can be asked of the authoring file while it is current. Every refusal comes back in plain words; the connector's
    /// own words go to the app's log.</summary>
    internal sealed class Reads
    {
        private readonly AuthoringFile _file;
        private readonly TimeSpan _timeout;

        private readonly string? _docPath;

        internal Reads(AuthoringFile file, string nothing, TimeSpan timeout, string? docPath = null)
            => (_file, Nothing, _timeout, _docPath) = (file, nothing, timeout, docPath);

        /// <summary>What a stop did not do, as a sentence; it ends every message.</summary>
        internal string Nothing { get; }

        /// <summary>The path every read names, as the bridge's "docPath": the authoring file, or the MASTER inside <see cref="WithMasterAsync"/>.</summary>
        internal string DocPath => _docPath ?? _file._options.AuthoringPath;

        /// <summary>Revit's answer to the ping taken under the lock, before anything was opened. Reopening leaves the same files open.</summary>
        internal JsonElement Session { get; set; }

        internal AuthoringFileException Stop(string why, Exception? inner = null) => new($"{why} {Nothing}", inner);

        internal async Task<JsonElement> PingAsync(TimeSpan? atMost = null)
            => (await SendAsync(new { verb = "ping" }, "answer", atMost)).Result;

        internal async Task<BridgeReply> SendAsync(object command, string doing, TimeSpan? atMost = null)
        {
            try
            {
                return await _file._bridge.SendAsync(command, atMost is { } cap && cap < _timeout ? cap : _timeout);
            }
            catch (Exception ex) when (ex is not AuthoringFileException)
            {
                _file._bridge.Log.Warning(ex, "Standard Details: the Revit computer could not {Doing}", doing);
                throw ex switch
                {
                    TimeoutException => Stop("The Revit computer did not answer. Check that Revit is open there with no message box waiting, then try again.", ex),
                    IOException or UnauthorizedAccessException => Stop("The Revit computer cannot be reached. Check that it is on and that you are on the office network.", ex),
                    { InnerException: IOException or UnauthorizedAccessException } => Stop("The Revit computer cannot be reached. Check that it is on and that you are on the office network.", ex),
                    _ => Stop($"Revit could not {doing}. The app's log says why.", ex),
                };
            }
        }

        /// <summary>Every view in the authoring file except view templates (a template is a setting, not a drawing).</summary>
        internal async Task<IReadOnlyList<AuthoringView>> ViewsAsync()
        {
            var reply = await SendAsync(new { verb = "query", kind = "views", docPath = DocPath }, "list the drawings");
            var views = new List<AuthoringView>();
            foreach (var item in EnumerateResultItems(reply.Result, "views", "items", "elements", "results"))
            {
                if (TryGetInt64(item, "id", out var id) && !(TryGetBool(item, "isTemplate", out var isTemplate) && isTemplate))
                {
                    views.Add(new AuthoringView(id, TryGetString(item, "name") ?? "", TryGetString(item, "type") ?? ""));
                }
            }

            return views;
        }
    }
}

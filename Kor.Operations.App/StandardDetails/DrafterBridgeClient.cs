#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Serilog;
// Reading a bridge reply is BridgeJson's job — this class used to carry byte-identical copies of
// TryGetProperty and TryGetString, which made it the third reader of the same payload.
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

internal sealed record BridgeReply(
    string Id,
    string Verb,
    bool Ok,
    JsonElement Result,
    string? Error,
    string? ActiveDoc,
    IReadOnlyList<string> Dialogs);

internal sealed class DrafterBridgeClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _bridgeRoot;
    private readonly Action<string, string>? _queued;
    private readonly IBridgeReplyProbe _probe;

    /// <param name="queued">Told (id, verb) of every command this client puts in the inbox, once it is there - so a caller
    /// can name exactly the requests it sent (the 302N proof), never infer them from the shared done folder.</param>
    /// <param name="log">Where every call's timing goes (queued, reply detected, read, parsed); the app's log when not given.
    /// A test passes its own, so nothing static is shared between test classes.</param>
    /// <param name="probe">How the outbox is looked at for the reply (a test supplies a fake share); the file system when not given.</param>
    internal DrafterBridgeClient(string bridgeRoot, Action<string, string>? queued = null, ILogger? log = null, IBridgeReplyProbe? probe = null)
    {
        _bridgeRoot = string.IsNullOrWhiteSpace(bridgeRoot)
            ? throw new ArgumentException("Bridge root is required.", nameof(bridgeRoot))
            : bridgeRoot.Trim();
        _queued = queued;
        Log = log ?? Serilog.Log.Logger;
        _probe = probe ?? FileSystemReplyProbe.Instance;
    }

    /// <summary>The log this client writes its call timings to; a publisher using this client logs its steps to the same one.</summary>
    internal ILogger Log { get; }

    /// <summary>How often the outbox is looked at while a reply is awaited.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    internal async Task<BridgeReply> SendAsync(object command, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Bridge timeout must be greater than zero.");
        }

        var id = $"ops-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
        var inbox = Path.Combine(_bridgeRoot, "inbox");
        var outbox = Path.Combine(_bridgeRoot, "outbox");
        var stagedPath = Path.Combine(inbox, $"{id}.tmp");
        var commandPath = Path.Combine(inbox, $"{id}.json");
        var replyPath = Path.Combine(outbox, $"{id}.json");

        Directory.CreateDirectory(inbox);
        Directory.CreateDirectory(outbox);

        var payload = JsonSerializer.SerializeToNode(command, JsonOptions) as JsonObject
            ?? throw new InvalidOperationException("Bridge command must serialize to a JSON object.");

        payload["id"] = id;
        var verb = payload.TryGetPropertyValue("verb", out var verbNode)
            ? verbNode?.GetValue<string>() ?? ""
            : "";

        // HOW THE REPLY IS FOUND (board row 9674, G3). The old poll asked File.Exists(replyPath) every 250 ms. On the UNC outbox
        // that goes through the SMB client's file-not-found cache: a name asked for while it was absent is answered "not found"
        // from the cache for FileNotFoundCacheLifetime (default 5 s - "Performance tuning for file servers", Microsoft Learn), so
        // a reply written just after a poll stayed hidden up to 5 s (brain #123164; ~80 s over the 8 Dec publish's 38 calls).
        // So the reply's NAME is never asked for until something has seen it: a change notification on the outbox
        // (FileSystemWatcher = ReadDirectoryChangesW, which SMB carries as a server-sent CHANGE_NOTIFY), and, every poll, a
        // directory query filtered to the name (not the not-found cache's question). Directory metadata has its own client
        // cache (DirectoryCacheLifetime, default 10 s) "in the absence of directory leases", and whether 302N's share grants
        // directory leases is NOT known here - so this is not claimed faster: each reply's log line says what saw it and how
        // long after the bridge wrote the file (its LastWriteTimeUtc), so the next real run measures it.
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable? watch = null;
        try
        {
            watch = _probe.Watch(outbox, $"{id}.json", () => seen.TrySetResult(),
                lost => Log.Warning("Bridge {Verb} {Id}: change notifications on {Outbox} were lost ({Error}); the directory query alone looks for the reply",
                    verb, id, outbox, lost.Message));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Log.Warning("Bridge {Verb} {Id}: no change notification on {Outbox} ({Error}); the directory query alone looks for the reply", verb, id, outbox, ex.Message);
        }

        using var stopWatching = watch;
        try
        {
            await File.WriteAllTextAsync(stagedPath, payload.ToJsonString(JsonOptions));
            File.Move(stagedPath, commandPath);
        }
        catch (Exception ex)
        {
            TryDelete(stagedPath);
            throw new InvalidOperationException($"Could not queue Drafter bridge command '{verb}' in '{inbox}'.", ex);
        }

        var queuedLocalUtc = DateTime.UtcNow;
        _queued?.Invoke(id, verb);
        var clock = Stopwatch.StartNew();
        // The share's clock against this PC's (review 4942): the command file's write time as the share stamped it, minus this PC's
        // time just after writing it. The reply's lag below is corrected by it, so a skew between the PC and 302N does not go into the
        // measurement (what remains is at most the command write's own duration). Null when the bridge took the file first.
        var skewMs = CommandWriteSkewMs(commandPath, queuedLocalUtc);
        Log.Information("Bridge {Verb} {Id}: queued (share clock minus PC clock {SkewMs} ms)", verb, id, skewMs);

        var deadline = DateTime.UtcNow.Add(timeout);
        Exception? lastReadError = null;
        var detectedLogged = false;
        while (DateTime.UtcNow < deadline)
        {
            var notified = seen.Task.IsCompleted;
            var listed = !notified && _probe.Listed(outbox, $"{id}.json");
            if (!notified && !listed)
            {
                var wait = deadline - DateTime.UtcNow;
                await Task.WhenAny(seen.Task, Task.Delay(wait < PollInterval ? (wait > TimeSpan.Zero ? wait : TimeSpan.Zero) : PollInterval));
                continue;
            }

            if (!detectedLogged)
            {
                detectedLogged = true;
                var written = _probe.LastWriteTimeUtc(replyPath);
                var lagMs = written is { } w ? (long)(DateTime.UtcNow - w).TotalMilliseconds + (skewMs ?? 0) : (long?)null;
                Log.Information("Bridge {Verb} {Id}: reply detected at {DetectedMs} ms by {DetectedBy}, {LagMs} ms after the bridge wrote it "
                    + "(clock skew {Corrected})", verb, id, clock.ElapsedMilliseconds, notified ? "change notification" : "directory query", lagMs,
                    skewMs is null ? "NOT corrected" : "corrected");
            }

            try
            {
                // A SYNCHRONOUS whole-file read, off the caller's thread (G2): measured on the 8 Dec publish, the async
                // File.ReadAllTextAsync of a 0.66-1.14 MB getparams reply over SMB took 5.6-7.6 s, a sync read of the same
                // files 0.31-0.42 s.
                var readStarted = clock.ElapsedMilliseconds;
                var bytes = await Task.Run(() => _probe.ReadAllBytes(replyPath));
                var readMs = clock.ElapsedMilliseconds - readStarted;
                var reply = ParseReply(DecodeUtf8(bytes), id, verb);
                Log.Information("Bridge {Verb} {Id}: reply read {Bytes} bytes in {ReadMs} ms, parsed at {ParsedMs} ms", verb, id, bytes.Length, readMs, clock.ElapsedMilliseconds);
                if (!string.Equals(reply.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Drafter bridge reply id '{reply.Id}' did not match command id '{id}'.");
                }

                if (!reply.Ok)
                {
                    var message = string.IsNullOrWhiteSpace(reply.Error)
                        ? $"Drafter bridge command '{verb}' failed."
                        : reply.Error!;
                    throw new InvalidOperationException(message);
                }

                return reply;
            }
            catch (IOException ex)
            {
                lastReadError = ex;
            }
            catch (JsonException ex)
            {
                lastReadError = ex;
            }

            await Task.Delay(PollInterval);
        }

        Log.Warning("Bridge {Verb} {Id}: no reply after {ElapsedMs} ms (timeout {Timeout})", verb, id, clock.ElapsedMilliseconds, timeout);
        var detail = lastReadError is null ? "" : $" Last read error: {lastReadError.Message}";
        var wasQueued = File.Exists(commandPath);
        TryDelete(commandPath);
        var withdrawal = File.Exists(commandPath)
            ? " The request could not be withdrawn and remains queued."
            : !wasQueued || File.Exists(Path.Combine(inbox, "done", $"{id}.json"))
                ? " The request was already picked up; it may still execute."
                : " The request was withdrawn from the inbox.";
        throw new TimeoutException($"Timed out waiting {timeout:g} for Drafter bridge command '{verb}' reply at '{replyPath}'.{withdrawal}{detail}");
    }

    /// <summary>The share's clock minus this PC's, in ms, read off the command file just queued; null when it is already gone.</summary>
    private static long? CommandWriteSkewMs(string commandPath, DateTime localUtcAfterWrite)
    {
        try
        {
            var info = new FileInfo(commandPath);
            return info.Exists ? (long)(info.LastWriteTimeUtc - localUtcAfterWrite).TotalMilliseconds : null;
        }
        // silent-catch OK: the skew is a timing note for the log line; a command file already gone or unreadable means "not known".
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The reply's text: UTF-8, with a byte-order mark dropped if the writer put one (File.ReadAllText dropped it too).</summary>
    internal static string DecodeUtf8(byte[] bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
            : Encoding.UTF8.GetString(bytes);

    private static BridgeReply ParseReply(string json, string expectedId, string fallbackVerb)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var id = TryGetString(root, "id") ?? expectedId;
        var verb = TryGetString(root, "verb") ?? fallbackVerb;
        // Absent or unparseable "ok" means not ok — a reply that does not say it succeeded never
        // counts as success.
        var ok = TryGetBool(root, "ok", out var reportedOk) && reportedOk;
        var error = TryGetString(root, "error");
        var activeDoc = TryGetString(root, "activeDoc");
        var result = TryGetProperty(root, "result", out var resultElement)
            ? resultElement.Clone()
            : default;
        var dialogs = TryGetProperty(root, "dialogs", out var dialogsElement)
            ? ReadDialogs(dialogsElement)
            : Array.Empty<string>();

        return new BridgeReply(id, verb, ok, result, error, activeDoc, dialogs);
    }

    private static IReadOnlyList<string> ReadDialogs(JsonElement dialogsElement)
    {
        if (dialogsElement.ValueKind != JsonValueKind.Array)
        {
            return dialogsElement.ValueKind == JsonValueKind.String
                ? new[] { dialogsElement.GetString() ?? "" }
                : Array.Empty<string>();
        }

        var dialogs = new List<string>();
        foreach (var item in dialogsElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                dialogs.Add(item.GetString() ?? "");
            }
            else if (TryGetString(item, "message") is { } message)
            {
                dialogs.Add(message);
            }
            else if (TryGetString(item, "text") is { } text)
            {
                dialogs.Add(text);
            }
            else
            {
                dialogs.Add(item.GetRawText());
            }
        }

        return dialogs;
    }


    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup only; the original queueing error is more useful.
        }
    }
}

/// <summary>How <see cref="DrafterBridgeClient"/> looks at the outbox for a reply: a seam so a test can stand in for an SMB share
/// that answers "not found" from a cache for a name asked for too early, which a local temp folder never does.</summary>
internal interface IBridgeReplyProbe
{
    /// <summary>Calls <paramref name="seen"/> when <paramref name="fileName"/> appears in <paramref name="directory"/> (created or
    /// renamed in). Disposing stops watching. May throw when the share offers no change notification. <paramref name="lost"/> is
    /// told when notifications were lost after watching began (the directory query is then all that looks).</summary>
    IDisposable Watch(string directory, string fileName, Action seen, Action<Exception> lost);

    /// <summary>Whether a directory query of <paramref name="directory"/> for exactly <paramref name="fileName"/> lists it.</summary>
    bool Listed(string directory, string fileName);

    DateTime? LastWriteTimeUtc(string path);

    byte[] ReadAllBytes(string path);
}

internal sealed class FileSystemReplyProbe : IBridgeReplyProbe
{
    internal static FileSystemReplyProbe Instance { get; } = new();

    public IDisposable Watch(string directory, string fileName, Action seen, Action<Exception> lost)
    {
        var watcher = new FileSystemWatcher(directory, fileName) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
        watcher.Error += (_, e) => lost(e.GetException()); // e.g. the notification buffer overflowed: the directory query still looks
        watcher.Created += (_, _) => seen();
        watcher.Renamed += (_, e) =>
        {
            if (string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase)) seen();
        };
        try { watcher.EnableRaisingEvents = true; }
        catch { watcher.Dispose(); throw; }
        return watcher;
    }

    // The name is the search pattern, so the server filters (Operations rule 4): one entry or none comes back, never the outbox.
    public bool Listed(string directory, string fileName)
    {
        // silent-catch OK: polled while a reply is awaited; not listed this time is asked again, and the wait's timeout says what was lost.
        try { return Directory.EnumerateFiles(directory, fileName).Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public DateTime? LastWriteTimeUtc(string path)
    {
        // File.GetLastWriteTimeUtc answers 1601-01-01 for a file that is not (yet) visible, which logged a reply noticed by
        // change notification before its name showed as a delay of 13,441,248,032,304 ms (8 Dec timed proof): not known instead.
        // silent-catch OK: polled like Listed; a time that cannot be read is "not known", as the comment above says.
        try { var info = new FileInfo(path); return info.Exists ? info.LastWriteTimeUtc : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
}

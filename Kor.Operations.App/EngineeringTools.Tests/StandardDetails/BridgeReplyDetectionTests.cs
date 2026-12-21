#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// How DrafterBridgeClient finds and reads a reply (board row 9674, G2 + G3), against a FAKE SHARE (<see cref="FakeShare"/>) that
/// behaves like the SMB client's file-not-found cache: a reply NAME asked for (opened, read) before the reply exists is recorded as
/// "asked too early" - on the real share that is what hides a reply for up to 5 s.
/// COVERS: the reply's name is never asked for before a change notification or a directory query has seen it; with no change
/// notification the directory query alone finds it; the reply is read as one whole-file read through the probe (not a stream) and
/// a UTF-8 byte-order mark is dropped; every call logs queued, detected (by what, and the lag after the bridge wrote it) and read.
/// DOES NOT COVER: the real SMB client - whether 302N's share sends change notifications promptly or grants directory leases is
/// only measured by the next real run's log ("reply detected at N ms by ..., M ms after the bridge wrote it"); the read's speed.
/// A same-class fault it would NOT catch: a real share where the directory query is answered from the 10 s directory cache AND no
/// change notification arrives - the fake answers both at once; only the 302N timed run shows that.
/// </summary>
public sealed class BridgeReplyDetectionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kor-bridge-detect-" + Guid.NewGuid().ToString("N"));
    private readonly ListSink _sink = new();
    private readonly ILogger _log;

    public BridgeReplyDetectionTests()
    {
        _log = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(_sink).CreateLogger();
    }

    [Fact]
    public async Task The_reply_is_found_by_its_change_notification_and_its_name_is_never_asked_for_too_early()
    {
        var share = new FakeShare();
        var client = new DrafterBridgeClient(_folder, log: _log, probe: share);
        using var bridge = FakeBridgeLoop.Start(_folder, share, replyDelay: TimeSpan.FromMilliseconds(600));

        var reply = await client.SendAsync(new { verb = "ping" }, TimeSpan.FromSeconds(5));

        Assert.True(reply.Ok);
        Assert.Equal("ping", reply.Verb);
        Assert.Empty(share.AskedTooEarly);
        Assert.Contains(_sink.Messages, m => m.Contains("reply detected") && m.Contains("by \"change notification\""));
    }

    [Fact]
    public async Task With_no_change_notification_the_directory_query_alone_finds_the_reply()
    {
        var share = new FakeShare { NotificationsSupported = false };
        var client = new DrafterBridgeClient(_folder, log: _log, probe: share);
        using var bridge = FakeBridgeLoop.Start(_folder, share, replyDelay: TimeSpan.FromMilliseconds(600));

        var reply = await client.SendAsync(new { verb = "ping" }, TimeSpan.FromSeconds(5));

        Assert.True(reply.Ok);
        Assert.Empty(share.AskedTooEarly);
        Assert.Contains(_sink.Messages, m => m.Contains("no change notification"));
        Assert.Contains(_sink.Messages, m => m.Contains("reply detected") && m.Contains("by \"directory query\""));
    }

    [Fact]
    public async Task The_reply_is_one_whole_file_read_and_a_byte_order_mark_is_dropped()
    {
        var share = new FakeShare();
        var client = new DrafterBridgeClient(_folder, log: _log, probe: share);
        using var bridge = FakeBridgeLoop.Start(_folder, share, replyDelay: TimeSpan.FromMilliseconds(100), byteOrderMark: true);

        var reply = await client.SendAsync(new { verb = "ping" }, TimeSpan.FromSeconds(5));

        Assert.True(reply.Ok);
        Assert.Equal(1, share.WholeFileReads);
        Assert.Equal("{\"x\":1}", DrafterBridgeClient.DecodeUtf8(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{\"x\":1}")).ToArray()));
    }

    [Fact]
    public void A_reply_not_yet_visible_has_no_write_time_rather_than_1601()
    {
        // 8 Dec timed proof: a reply noticed by change notification before its name showed logged a 13,441,248,032,304 ms delay,
        // because File.GetLastWriteTimeUtc answers 1601-01-01 for a missing file.
        var probe = FileSystemReplyProbe.Instance;
        Assert.Null(probe.LastWriteTimeUtc(Path.Combine(_folder, "outbox", "not-there-yet.json")));
    }

    [Fact]
    public async Task Every_call_logs_queued_detected_and_read_with_its_times()
    {
        var share = new FakeShare();
        var client = new DrafterBridgeClient(_folder, log: _log, probe: share);
        using var bridge = FakeBridgeLoop.Start(_folder, share, replyDelay: TimeSpan.FromMilliseconds(100));

        var reply = await client.SendAsync(new { verb = "ping" }, TimeSpan.FromSeconds(5));

        var mine = _sink.Messages.Where(m => m.Contains(reply.Id)).ToList();
        Assert.Contains(mine, m => m.Contains(": queued"));
        Assert.Contains(mine, m => m.Contains("reply detected at") && m.Contains("ms after the bridge wrote it"));
        Assert.Contains(mine, m => m.Contains("reply read") && m.Contains("bytes in") && m.Contains("parsed at"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort test cleanup; a temp folder left behind fails nothing */ }
        catch (UnauthorizedAccessException) { /* the same: best-effort test cleanup */ }
    }

    internal sealed class ListSink : ILogEventSink
    {
        private readonly ConcurrentQueue<string> _messages = new();

        internal IReadOnlyList<string> Messages => _messages.ToArray();

        public void Emit(LogEvent logEvent) => _messages.Enqueue(logEvent.RenderMessage());
    }

    /// <summary>The outbox as the SMB client would show it: files only the fake bridge puts there, change notifications that fire
    /// when it does, and a record of every reply name asked for before it existed (what the real not-found cache punishes).</summary>
    private sealed class FakeShare : IBridgeReplyProbe
    {
        private readonly ConcurrentDictionary<string, (byte[] Bytes, DateTime Written)> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Action> _watchers = new(StringComparer.OrdinalIgnoreCase);

        internal bool NotificationsSupported { get; init; } = true;
        internal ConcurrentBag<string> AskedTooEarly { get; } = new();
        internal int WholeFileReads;

        internal void Write(string path, byte[] bytes)
        {
            _files[path] = (bytes, DateTime.UtcNow);
            if (_watchers.TryGetValue(path, out var seen)) seen();
        }

        public IDisposable Watch(string directory, string fileName, Action seen, Action<Exception> lost)
        {
            if (!NotificationsSupported) throw new PlatformNotSupportedException("this share sends no change notifications");
            var path = Path.Combine(directory, fileName);
            _watchers[path] = seen;
            return new Unwatch(() => _watchers.TryRemove(path, out _));
        }

        public bool Listed(string directory, string fileName) => _files.ContainsKey(Path.Combine(directory, fileName));

        public DateTime? LastWriteTimeUtc(string path)
        {
            if (_files.TryGetValue(path, out var file)) return file.Written;
            AskedTooEarly.Add(path);
            return null;
        }

        public byte[] ReadAllBytes(string path)
        {
            if (!_files.TryGetValue(path, out var file))
            {
                AskedTooEarly.Add(path);
                throw new FileNotFoundException("not on the share (yet)", path);
            }

            Interlocked.Increment(ref WholeFileReads);
            return file.Bytes;
        }

        private sealed class Unwatch : IDisposable
        {
            private readonly Action _undo;

            internal Unwatch(Action undo) => _undo = undo;

            public void Dispose() => _undo();
        }
    }

    /// <summary>Takes each command from the real inbox and, after a delay, answers it on the fake share.</summary>
    private sealed class FakeBridgeLoop : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        internal static FakeBridgeLoop Start(string root, FakeShare share, TimeSpan replyDelay, bool byteOrderMark = false)
        {
            var loop = new FakeBridgeLoop();
            _ = Task.Run(async () =>
            {
                var inbox = Path.Combine(root, "inbox");
                while (!loop._stop.IsCancellationRequested)
                {
                    if (Directory.Exists(inbox))
                    {
                        foreach (var file in Directory.GetFiles(inbox, "*.json"))
                        {
                            JsonObject request;
                            try { request = JsonNode.Parse(File.ReadAllText(file))!.AsObject(); File.Delete(file); }
                            catch (IOException) { continue; }
                            await Task.Delay(replyDelay);
                            var id = request["id"]!.GetValue<string>();
                            var json = new JsonObject { ["id"] = id, ["verb"] = request["verb"]!.GetValue<string>(), ["ok"] = true, ["result"] = new JsonObject() }.ToJsonString();
                            var bytes = Encoding.UTF8.GetBytes(json);
                            share.Write(Path.Combine(root, "outbox", id + ".json"), byteOrderMark ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bytes).ToArray() : bytes);
                        }
                    }

                    try { await Task.Delay(10, loop._stop.Token); } catch (TaskCanceledException) { }
                }
            });
            return loop;
        }

        public void Dispose() => _stop.Cancel();
    }
}

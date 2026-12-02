using System.Data;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Enforce;
using Microsoft.Win32.SafeHandles;

namespace Kor.Operations.Framework.Capture;

/// <summary>
/// Records only typed CLI prompts carrying an approval token, then decides from brain.Event alone. Covers UUID
/// deduplication, session/time scope and quote/fence exclusion. Uses BrainStore's masked write and the existing
/// CheckCache incremental offset (no RecorderHash or cached permission). Database errors throw: consumers must deny.
/// Does not authenticate korbrain_app: any holder of its INSERT rights can forge an ian-typed row, just as the old
/// files could be forged. Two racing hooks can insert two rows for one UUID; harmless, Find takes the newest match.
/// Same-class miss: a token is invisible elsewhere until its producer's next tool/reader call. Growing non-append
/// transcript replacement preserving the checkpoint's last 256 bytes can evade the cache; truncation and equal-size
/// rewrites reset it. The hashed checkpoint detects ordinary growing replacements without rereading the whole file.
/// Since row 9490 (4a) an ian-typed row is either an approval (an IAN-APPROVED- line) or a typed ROLE instruction
/// (ApprovalPrompt.RoleWords): every caller of Find must anchor its pattern to what it wants - an unanchored pattern
/// now also searches role prompts (review 4523).
/// </summary>
public static class ApprovalStore
{
    public sealed record Approval(int Id, DateTimeOffset At, string Session, string Text);
    public sealed record Scan(string Transcript, long Length, DateTime LastWriteUtc, int Line, string? TailHash = null);
    private sealed record Pending(string Uuid, int Line, DateTimeOffset At, string Source, string Text, bool PartialLastLine);
    // Caller-owned transactions must not persist offsets before the caller commits (or after a test rolls back).
    private static class TransactionState
    {
        internal static readonly ConditionalWeakTable<BrainDb, Dictionary<string, Scan>> Scans = new();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Dictionary<string, Scan> ScansFor(BrainDb db) => TransactionState.Scans.GetOrCreateValue(db);

    // Per-call counters for the incremental-work regression cases; no shared state or production logging.
    // BytesRead counts the candidate scan, excluding the bounded 256-byte checkpoint fingerprint reads.
    internal sealed class ScanWork
    {
        internal long BytesRead;
        internal int ParsedLines;
        internal int DatabaseCalls;
    }

    /// <summary>Reads the appended tail, opens SQL only for candidate prompts, and checkpoints only after successful
    /// writes. Caller-owned transactions keep offsets in memory for that unit of work; their disposal loses them.</summary>
    public static int Ingest(string? session, string? transcript, DateTimeOffset now, string? cacheDir = null, BrainDb? db = null)
        => Ingest(session, transcript, now, cacheDir, db, null);

    internal static int Ingest(string? session, string? transcript, DateTimeOffset now, string? cacheDir, BrainDb? db, ScanWork? work)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown" || transcript is null || !File.Exists(transcript)) return 0;
        cacheDir ??= CheckCache.DefaultDir;
        var local = db is null ? null : ScansFor(db);
        var key = Path.GetFullPath(transcript);
        var transactionKey = session + "|" + key;
        var scan = local is null ? CheckCache.LoadApprovalScan(cacheDir, session!) : local.GetValueOrDefault(transactionKey);
        var info = ReadStamp(transcript);
        var reuse = scan is not null && scan.TailHash is not null && scan.Transcript == key && info.Length >= scan.Length
            && (info.Length != scan.Length || info.LastWriteUtc == scan.LastWriteUtc);
        if (reuse && info.Length == scan!.Length) return 0;
        return IngestTail(session!, transcript, now, cacheDir, db, work, local, key, transactionKey, info, reuse ? scan : null);
    }

    // Keep the JSON/SQL reader and its JIT dependencies off the unchanged-file path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int IngestTail(string session, string transcript, DateTimeOffset now, string cacheDir, BrainDb? db,
        ScanWork? work, Dictionary<string, Scan>? local, string key, string transactionKey,
        (long Length, DateTime LastWriteUtc) info, Scan? scan)
    {
        using var handle = File.OpenHandle(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (scan is not null && TailHash(handle, scan.Length) != scan.TailHash) scan = null;
        var tail = InspectTail(handle, scan?.Length ?? 0, scan?.Line ?? 0, work);
        var lineNumber = tail.Line;
        var length = tail.Length;
        var inserted = tail.HasToken ? RecordPrompts(session, transcript, now, db, scan, work, out lineNumber, out length) : 0;
        var next = new Scan(key, length, info.LastWriteUtc, lineNumber, TailHash(handle, length));
        if (local is not null) local[transactionKey] = next;
        else CheckCache.SaveApprovalScan(cacheDir, session, next);
        return inserted;
    }

    /// <summary>Search every appended byte, with overlap at buffer boundaries, without parsing token-free JSON.
    /// Assumes Claude writes IAN-APPROVED- literally, never as Unicode escapes (\uXXXX). Counts CR/LF/CRLF like ReadLine
    /// and retains the unfinished final line, including partial UTF-8, for the next call. This is a candidate filter,
    /// never an approval decision: a hit always takes the original typed-prompt and database path.</summary>
    private static (bool HasToken, int Line, long Length) InspectTail(SafeFileHandle handle, long start, int line, ScanWork? work)
    {
        ReadOnlySpan<byte> token = "IAN-APPROVED-"u8;
        var bytes = new byte[4096 + token.Length - 1];
        var overlap = 0;
        var hasToken = false;
        var previousCr = false;
        var position = start;
        var complete = start;
        int count;
        while ((count = RandomAccess.Read(handle, bytes.AsSpan(overlap, 4096), position)) > 0)
        {
            if (work is not null) work.BytesRead += count;
            var span = bytes.AsSpan(0, overlap + count);
            hasToken |= span.IndexOf(token) >= 0 || RoleCandidate(span);
            foreach (var b in span[overlap..])
            {
                position++;
                if (b == '\r' || b == '\n' && !previousCr) line++;
                if (b is (byte)'\r' or (byte)'\n') complete = position;
                previousCr = b == '\r';
            }
            overlap = Math.Min(token.Length - 1, span.Length);
            span[^overlap..].CopyTo(bytes);
        }
        return (hasToken, line, complete);
    }

    // Row 9490 (4a): byte candidates for ApprovalPrompt.RoleWords, searched in an ASCII-lower-cased copy so any case
    // ('Take Over', 'Stand-By') reaches the typed-prompt parser (review 4523). Over-matching only costs a parse of the
    // appended tail; the parser and RoleWords decide. Longest stem is 10 bytes, inside the IAN-APPROVED- overlap of 12.
    private static readonly byte[][] RoleStems =
    {
        "coordinator"u8[1..].ToArray(), "standby"u8[1..].ToArray(), "stand-by"u8[1..].ToArray(),
        "take over"u8[1..].ToArray(), "takes over"u8[1..].ToArray(), "successor"u8[1..].ToArray(),
    };
    private static bool RoleCandidate(ReadOnlySpan<byte> span)
    {
        var lower = span.Length <= 8192 ? stackalloc byte[span.Length] : new byte[span.Length];
        for (var i = 0; i < span.Length; i++)
            lower[i] = span[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(span[i] + 32) : span[i];
        foreach (var stem in RoleStems)
            if (((ReadOnlySpan<byte>)lower).IndexOf(stem) >= 0) return true;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RecordPrompts(string session, string transcript, DateTimeOffset now, BrainDb? db, Scan? scan,
        ScanWork? work, out int lineNumber, out long length)
    {
        var reuse = scan is not null;
        lineNumber = reuse ? scan!.Line : 0;
        var pending = new List<Pending>();
        long? incompleteAt = null;
        // FindCached's incremental scan, moved to ingestion rather than keeping an approval decision in a file.
        using var stream = File.Open(transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(scan?.Length ?? 0, SeekOrigin.Begin);
        using (var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true))
        {
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonDocument doc;
                try
                {
                    if (work is not null) work.ParsedLines++;
                    doc = JsonDocument.Parse(line);
                }
                catch (JsonException)
                {
                    // Checkpoint the complete prefix even on the first scan of a large transcript. An unfinished final
                    // line is retried by itself; a newline-terminated malformed line is consumed and cannot grant.
                    if (reader.Peek() < 0 && stream.Position > 0)
                    {
                        stream.Seek(-1, SeekOrigin.Current);
                        var last = stream.ReadByte();
                        if (last is not ('\n' or '\r'))
                        {
                            incompleteAt = LastLineStart(stream, stream.Position);
                            lineNumber--;
                            break;
                        }
                    }
                    continue;
                }
                using (doc)
                {
                    var root = doc.RootElement;
                    if (!ApprovalPrompt.Typed(root, session!, now, out var at, out var text, out var source)
                        || !Guid.TryParse(ApprovalPrompt.S(root, "uuid"), out var uuid)
                        || !(ApprovalPrompt.CarriesToken(text) || ApprovalPrompt.NamesRole(text))) continue;
                    // Mask before truncating, so a credential straddling character 4000 cannot leak a prefix. Redact the
                    // value before serialization: a retained Password= marker must not destroy the whole Detail JSON.
                    text = Redact.Text(SecretGuard.Mask(text))!;
                    var partialLastLine = text.Length > 4000 && text[4000] is not ('\n' or '\r');
                    text = text[..Math.Min(text.Length, 4000)];
                    pending.Add(new(uuid.ToString(), lineNumber, at, source, text, partialLastLine));
                }
            }
            var end = stream.Position;
            if (incompleteAt is null && end > 0)
            {
                stream.Seek(-1, SeekOrigin.Current);
                if (stream.ReadByte() is not ('\n' or '\r'))
                {
                    // Even a complete JSON object may be waiting for its newline. Record it now, but rescan just
                    // that last line next time so an arriving newline does not increment the physical line twice.
                    incompleteAt = LastLineStart(stream, end);
                    lineNumber--;
                }
            }
            length = incompleteAt ?? end;
        }
        if (pending.Count == 0) return 0;
        if (work is not null) work.DatabaseCalls++;
        var inserted = BrainDb.Use(db, d =>
        {
            var count = 0;
            foreach (var p in pending)
            {
                var reference = $"prompt {session}:{p.Uuid}";
                using var exists = d.Command("SELECT TOP (1) Id FROM brain.Event WHERE Session=@s AND Kind=N'gate' AND Outcome=N'ian-typed' AND Ref=@ref", 3);
                exists.Parameters.Add("@s", SqlDbType.NVarChar, 64).Value = session!;
                exists.Parameters.Add("@ref", SqlDbType.NVarChar, 400).Value = reference;
                if (exists.ExecuteScalar() is not null) continue;
                var detail = JsonSerializer.Serialize(new { session, uuid = p.Uuid, line = p.Line, at = p.At,
                    entrypoint = "cli", promptSource = p.Source, text = p.Text, transcript, partialLastLine = p.PartialLastLine });
                BrainStore.Insert(new("Framework", "gate", null, null, reference, "ian-typed", detail, "kor approval", session), d);
                count++;
            }
            return count;
        });
        return inserted;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string TailHash(SafeFileHandle handle, long length)
    {
        var bytes = new byte[(int)Math.Min(256, length)];
        var read = 0;
        while (read < bytes.Length)
        {
            var count = RandomAccess.Read(handle, bytes.AsSpan(read), length - bytes.Length + read);
            if (count == 0) throw new EndOfStreamException("Transcript truncated while checking the approval offset");
            read += count;
        }
        // Same SHA256 and cache representation. Windows' predefined provider avoids loading/JITting the managed
        // crypto stack in each fresh hook; never persist raw transcript bytes in this convenience cache.
        var hash = new byte[32];
        const int sha256Algorithm = 0x41; // BCRYPT_SHA256_ALG_HANDLE (Windows 10+)
        if (OperatingSystem.IsWindowsVersionAtLeast(10) && BCryptHash(sha256Algorithm, 0, 0, bytes, bytes.Length, hash, hash.Length) == 0)
            return Convert.ToHexString(hash);
        return ManagedTailHash(bytes);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ManagedTailHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    private static extern int BCryptHash(nint algorithm, nint secret, int secretLength, byte[] input, int inputLength,
        [Out] byte[] output, int outputLength);

    // FileInfo's UTC getter goes through DateTimeOffset.FromFileTime (local time) on Windows. Reading the same
    // attributes and converting the FILETIME directly to UTC avoids cold time-zone initialization on every hook.
    internal static (long Length, DateTime LastWriteUtc) ReadStamp(string path)
    {
        if (OperatingSystem.IsWindows() && GetFileAttributesExW(path, 0, out var data))
            return (((long)data.SizeHigh << 32) | data.SizeLow,
                DateTime.FromFileTimeUtc(((long)data.WriteHigh << 32) | data.WriteLow));
        return ReadStampFallback(path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Length, DateTime LastWriteUtc) ReadStampFallback(string path)
    {
        var info = new FileInfo(path); // preserve the framework's fallback/error handling
        return (info.Length, info.LastWriteTimeUtc);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributesData
    {
        public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, SizeHigh, SizeLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileAttributesExW(string path, int level, out FileAttributesData data);

    private static long LastLineStart(FileStream stream, long end)
    {
        var bytes = new byte[4096];
        while (end > 0)
        {
            var count = (int)Math.Min(bytes.Length, end);
            var start = end - count;
            stream.Seek(start, SeekOrigin.Begin);
            stream.ReadExactly(bytes, 0, count);
            for (var i = count - 1; i >= 0; i--)
                if (bytes[i] is (byte)'\n' or (byte)'\r') return start + i + 1;
            end = start;
        }
        return 0;
    }

    /// <summary>Newest matching prompt, by prompt timestamp then event id. The calling session is ingested before the
    /// query; session scopes the query only, and null searches across machines. No filesystem permission fallback.</summary>
    public static Approval? Find(string pattern, DateTimeOffset since, string? session = null, BrainDb? db = null,
        DateTimeOffset? now = null, string? callingSession = null, string? transcript = null, string? cacheDir = null, string? projectsDir = null)
    {
        if (session is not null && (!SessionRoles.ValidSession(session) || session == "unknown")) return null;
        var regex = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        var clock = now ?? DateTimeOffset.UtcNow;
        callingSession ??= BrainStore.CurrentSession();
        Ingest(callingSession, transcript ?? Transcript(callingSession, projectsDir), clock, cacheDir, db);
        Approval? Read(BrainDb d)
        {
            using var command = d.Command("""
                SELECT e.Id, p.At, e.Session, j.Detail
                FROM brain.Event e
                CROSS APPLY (VALUES (CASE WHEN ISJSON(e.Detail)=1 THEN e.Detail ELSE N'{}' END)) j(Detail)
                CROSS APPLY (VALUES (TRY_CONVERT(datetimeoffset(7), JSON_VALUE(j.Detail, '$.at')))) p(At)
                WHERE e.Kind=N'gate' AND e.Outcome=N'ian-typed'
                  AND (@s IS NULL OR e.Session=@s) AND p.At > @since AND p.At <= @now
                ORDER BY p.At DESC, e.Id DESC
                """, 3);
            command.Parameters.Add("@s", SqlDbType.NVarChar, 64).Value = (object?)session ?? DBNull.Value;
            command.Parameters.Add("@since", SqlDbType.DateTimeOffset).Value = since;
            command.Parameters.Add("@now", SqlDbType.DateTimeOffset).Value = clock;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(2)) continue;
                using var detail = JsonDocument.Parse(reader.GetString(3));
                var text = ApprovalPrompt.S(detail.RootElement, "text");
                var partialLastLine = detail.RootElement.TryGetProperty("partialLastLine", out var cut) && cut.ValueKind == JsonValueKind.True;
                if (text is not null && regex.IsMatch(string.Join("\n", ApprovalPrompt.Lines(CompleteText(text, partialLastLine)))))
                    return new(reader.GetInt32(0), reader.GetDateTimeOffset(1), reader.GetString(2), text);
            }
            return null;
        }
        return db is not null ? Read(db) : BrainDb.Read3s(Read);
    }

    // Keep the requested first 4000 characters as evidence, but a clipped final line cannot turn row 22480 into 2248.
    private static string CompleteText(string text, bool partialLastLine) =>
        !partialLastLine || text.EndsWith('\n') ? text : text[..(text.LastIndexOf('\n') + 1)];

    /// <summary>Only this session's transcript, one level under projects; never glob all transcript contents.</summary>
    public static string? Transcript(string? session, string? projectsDir = null)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown") return null;
        var projects = projectsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        if (!Directory.Exists(projects)) return null;
        foreach (var dir in Directory.EnumerateDirectories(projects))
        {
            var path = Path.Combine(dir, session + ".jsonl");
            if (File.Exists(path)) return path;
        }
        return null;
    }
}

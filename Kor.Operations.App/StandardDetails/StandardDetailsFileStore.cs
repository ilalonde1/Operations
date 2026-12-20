#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Serilog;

namespace Kor.Operations.StandardDetails;

internal sealed record StandardDetailsPreparedFile(
    string FolderPath,
    string StoragePath,
    string OriginalFileName,
    string FileExtension,
    string ContentType,
    long ContentLengthBytes,
    string Sha256Hash);

internal sealed record StandardDetailsOpenFileResult(bool FileMissing, string? Note);

/// <summary>A file's size in bytes and its LastWriteTimeUtc, as the share reports them (KorStandards db 205). Equal only when both are.</summary>
internal readonly record struct FileStamp(long Length, DateTime WrittenUtc)
{
    /// <summary>Compared by ticks: a time read back from the database (datetime2(7), Kind unspecified) equals the share's.</summary>
    public bool Equals(FileStamp other) => Length == other.Length && WrittenUtc.Ticks == other.WrittenUtc.Ticks;

    public override int GetHashCode() => HashCode.Combine(Length, WrittenUtc.Ticks);
}

/// <summary>What <see cref="StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync"/> found: the hash, the file's stamp (null when
/// it changed while it was read), and whether the hash was the recorded one, reused without reading the content.</summary>
internal sealed record FileHashRead(string Sha256, FileStamp? Stamp, bool Reused);

/// <summary>How Standard Details reads a file for its hash: its stamp (metadata only) and its content. The share in the app; a test
/// supplies a fake that counts content reads.</summary>
internal interface IStandardDetailsFiles
{
    /// <summary>The file's size and write time, or null when there is no file.</summary>
    FileStamp? Stamp(string path);

    Stream OpenContent(string path);
}

internal sealed class StandardDetailsShareFiles : IStandardDetailsFiles
{
    internal static readonly StandardDetailsShareFiles Instance = new();

    public FileStamp? Stamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc) : null;
    }

    /// <summary>Synchronous 1 MB blocks, sequential, shared read-write (see <see cref="StandardDetailsFileStore.Sha256OfFileAsync(string)"/>).</summary>
    public Stream OpenContent(string path)
        => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, FileOptions.SequentialScan);
}

internal sealed class StandardDetailsFileStore
{
    private const int FileStoragePathMax = 1024;
    private readonly string _storageRoot;

    internal StandardDetailsFileStore(string storageRoot)
    {
        _storageRoot = storageRoot ?? throw new ArgumentNullException(nameof(storageRoot));
    }

    internal static string NormalizeStorageRoot(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return @"\\Kor-fs01\Drafting";

        var value = configured.Trim().Trim('"');
        if (value.StartsWith(@"\\\\", StringComparison.Ordinal))
            value = @"\\" + value[4..].Replace(@"\\", @"\");

        return value;
    }

    internal async Task<StandardDetailsPreparedFile> PrepareVersionFileAsync(long documentId, string documentTitle, int nextVersion, string sourcePath, string ext)
    {
        var folder = Path.Combine(_storageRoot, "Document Details", $"{ToSafeFolderSegment(documentTitle)} (ID {documentId})", $"v{nextVersion}");
        Directory.CreateDirectory(folder);

        var storagePath = Path.Combine(folder, $"{Guid.NewGuid():N}{ext}");
        File.Copy(sourcePath, storagePath, false);

        if (storagePath.Length > FileStoragePathMax)
            throw new InvalidOperationException($"Generated storage path exceeds {FileStoragePathMax} characters. Shorten the record title.");

        var sha256Hash = await Sha256OfFileAsync(storagePath);

        var fi = new FileInfo(storagePath);
        return new StandardDetailsPreparedFile(folder, storagePath, Path.GetFileName(sourcePath), ext, GetContentType(ext), fi.Length, sha256Hash);
    }

    /// <summary>
    /// THE file hasher of Standard Details: the SHA-256 of a file's bytes as upper-case hex (what detail.DocumentVersion stores for an
    /// upload, and what detail.OfficeBuild stores for the MASTER and AUTHORING a publish built from - row 9674, db 203). Read
    /// synchronously in 1 MB blocks off the caller's thread: on the share, an async read of a 0.66-1.14 MB file took 5.6-7.6 s against
    /// 0.31-0.42 s for a sync read of the same files (8 Dec, the bridge's getparams replies). Shares read and write, so a model open in Revit can be
    /// hashed; a file changing underneath only gives a hash that matches nothing, which every caller treats as "changed".
    /// </summary>
    internal static Task<string> Sha256OfFileAsync(string path) => Sha256OfFileAsync(path, StandardDetailsShareFiles.Instance);

    internal static Task<string> Sha256OfFileAsync(string path, IStandardDetailsFiles files)
        => Task.Run(() =>
        {
            using var stream = files.OpenContent(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        });

    /// <summary>
    /// SINCE 18 DEC (audit F04) THE PUBLISH PASSES NO RECORDED HASH OR STAMP to this, so it always reads the bytes: a hash that decides a
    /// skip is never reused on size and write time. The reuse below, and the judgement about its fault, now apply only to a caller
    /// that passes them for an estimate.
    /// A file's sha256 and its <see cref="FileStamp"/> (board row 9674, KorStandards db 205), reading the content only when it has to.
    /// The file's size and LastWriteTimeUtc are read first (one SMB stat, no content; a full read stats again after it, two in all). When a hash was recorded for this file with a
    /// stamp, and the size AND the write time now equal that stamp's, the recorded hash is returned and no byte is read (the 8 Dec
    /// timed proof: each ~111 MB file took 46-93 s to read over the VPN; the stat takes milliseconds). Otherwise - no recorded hash,
    /// no recorded stamp (a build before 205, a Save layout: NULL = not known), or either value differs - the file is hashed in full,
    /// and the stamp returned is the one read before the hash only when it is unchanged after it (a file written while it was read
    /// gives a null stamp, so its hash is never reused by a later call).
    /// SAME-CLASS FAULT THIS MISSES: a file rewritten with DIFFERENT bytes but the SAME size and the SAME write time - two writes in
    /// one 100 ns NTFS tick, a tool that sets the old write time back (a sync, an archive extract, a scripted touch), or the SMB
    /// client's file-information cache (Windows' FileInfoCacheLifetime, 10 s by default) answering with the size and time from before
    /// a save another PC made in that window. The recorded hash is then reused and the change is not seen. JUDGED ACCEPTABLE for its
    /// two callers' files, the MASTER and AUTHORING .rvt, including for the drift check's skip: both are written by a Revit save
    /// (the publish's replace moves in a temp Revit saved; the stamp recorded for it is read after the replace), and a save stamps the time of the write, so
    /// a later save carries a later time; a copy that keeps its source's write time (File.Copy, a restore of the MASTER from
    /// _archive) keeps its source's bytes too, so the hash recorded for that stamp is right for it; nothing in this code sets a
    /// write time. What the judgement rests on and this code cannot see: that no tool on the share sets a .rvt's write time back to
    /// an earlier one while changing its bytes. If one ever does, this is the place that is wrong. The drift check's skip also still
    /// refuses a MASTER open in Revit with unsaved edits, and the publish's post-replace read-back is always a full hash.
    /// </summary>
    internal static async Task<FileHashRead> Sha256OfFileUnlessUnchangedAsync(string path, string? recordedSha256, FileStamp? recordedStamp,
        IStandardDetailsFiles? files = null)
    {
        files ??= StandardDetailsShareFiles.Instance;
        var before = files.Stamp(path) ?? throw new FileNotFoundException("The file is not there to hash.", path);
        if (recordedSha256 is { Length: > 0 } && recordedStamp is { } recorded && recorded == before)
            return new FileHashRead(recordedSha256, before, Reused: true);

        var hash = await Sha256OfFileAsync(path, files);
        return new FileHashRead(hash, files.Stamp(path) == before ? before : null, Reused: false);
    }

    internal void CleanupPreparedVersionFile(StandardDetailsPreparedFile? file)
    {
        if (file == null)
            return;

        try
        {
            if (File.Exists(file.StoragePath))
                File.Delete(file.StoragePath);
            if (Directory.Exists(file.FolderPath) && !Directory.EnumerateFileSystemEntries(file.FolderPath).Any())
                Directory.Delete(file.FolderPath, false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Standard Details: upload cleanup failed for {StoragePath}.", file.StoragePath);
        }
    }

    internal void DeleteFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Standard Details: could not delete file {Path}.", path);
            }
        }
    }

    internal StandardDetailsOpenFileResult OpenVersionFile(string storagePath, byte status, string fallbackStatusText, string? detailNumber = null)
    {
        if (!File.Exists(storagePath))
            return new StandardDetailsOpenFileResult(true, null);

        var launchPath = storagePath;
        var note = string.Empty;
        if (status != 4)
        {
            // Non-published revisions get their working-status stamp.
            StatusWatermarkRenderer.TryPrepareOpenCopy(storagePath, GetStatusWatermarkText(status, fallbackStatusText), out launchPath, out note);
        }
        else if (!string.IsNullOrWhiteSpace(detailNumber))
        {
            // Published AND linked to a KOR-D detail: this is an issued standard detail, so it
            // carries the "TYPICAL" mark with its number (the July 2024 Drafting Strategy intent).
            StatusWatermarkRenderer.TryPrepareOpenCopy(storagePath, $"TYPICAL  {detailNumber}", out launchPath, out note);
        }

        Kor.Operations.Shared.ShellOpen.Path(launchPath);
        return new StandardDetailsOpenFileResult(false, string.IsNullOrWhiteSpace(note) ? null : note);
    }

    // -------------------------------------------------------------------------- proposals (row 10369, Ian #157077)

    /// <summary>What a proposal's drawing may be: a PDF, a DWG or a picture (a pasted screenshot is saved as PNG).</summary>
    internal static readonly string[] ProposalFileExtensions = { ".pdf", ".dwg", ".png", ".jpg", ".jpeg" };

    /// <summary>Where proposal drawings are kept: KOR-Standards\proposals under the configured storage root (App.config
    /// StandardDetails.FileStorageRootPath), the folder every staff member may create files in and gatekeepers read.</summary>
    internal string ProposalFolder => Path.Combine(_storageRoot, "KOR-Standards", "proposals");

    /// <summary>True for a path other PCs can open: a UNC share path (\\server\share\...). A drive path (C:\...) is this PC's only.</summary>
    internal static bool IsSharedPath(string? path)
        => !string.IsNullOrWhiteSpace(path) && path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal);

    /// <summary>A proposal file's name: when, who (safe for a file name), a random part so two files never share a name, and the type.</summary>
    internal static string ProposalFileName(string user, string ext, DateTime nowUtc, Guid unique)
    {
        var who = ToSafeFolderSegment(user.Split('@')[0]).Replace(' ', '_');
        return $"{nowUtc:yyyyMMdd-HHmmss}-{who}-{unique:N}{ext.ToLowerInvariant()}";
    }

    /// <summary>
    /// Copies a proposal's drawing into <see cref="ProposalFolder"/> and returns its shared path (what detail.Proposal.DrawingAt keeps).
    /// Give either a file the person picked (<paramref name="sourcePath"/>, .pdf .dwg .png .jpg) or a pasted screenshot as PNG bytes.
    /// Refuses, and writes nothing, when the storage root is not a share: a C:\ path would open on this PC only.
    /// </summary>
    internal async Task<string> PrepareProposalFileAsync(string? sourcePath, byte[]? pastedPng, string user)
    {
        if (!IsSharedPath(_storageRoot))
            throw new InvalidOperationException($"Proposal drawings are kept on the office share, and the storage root '{_storageRoot}' is not one (StandardDetails.FileStorageRootPath). Nothing was saved.");
        string ext;
        if (pastedPng is { Length: > 0 }) ext = ".png";
        else if (!string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath)) ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        else throw new InvalidOperationException("Attach the drawing: pick a file or paste a screenshot.");
        if (!ProposalFileExtensions.Contains(ext))
            throw new InvalidOperationException($"A proposal's drawing is a PDF, DWG, PNG or JPG; '{ext}' is not one of them.");

        var folder = ProposalFolder;
        var target = Path.Combine(folder, ProposalFileName(user, ext, DateTime.UtcNow, Guid.NewGuid()));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            if (pastedPng is { Length: > 0 }) { using var fs = new FileStream(target, FileMode.CreateNew); fs.Write(pastedPng); } // never over another file
            else File.Copy(sourcePath!, target, overwrite: false);
        });
        return target;
    }

    internal static string ToSafeFolderSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Untitled";

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Trim().Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "Untitled" : cleaned;
    }

    private static string GetContentType(string ext)
        => ext == ".pdf" ? "application/pdf"
        : ext == ".dwg" ? "application/acad"
        : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static string GetStatusWatermarkText(byte status, string fallback)
        => status switch
        {
            0 => "DRAFT",
            1 => "SUBMITTED",
            2 => "APPROVED - NOT PUBLISHED",
            3 => "REJECTED",
            _ => string.IsNullOrWhiteSpace(fallback) ? "WORKING COPY" : fallback.ToUpperInvariant()
        };
}

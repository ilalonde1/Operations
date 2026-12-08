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
    internal static Task<string> Sha256OfFileAsync(string path)
        => Task.Run(() =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, FileOptions.SequentialScan);
            return Convert.ToHexString(SHA256.HashData(stream));
        });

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

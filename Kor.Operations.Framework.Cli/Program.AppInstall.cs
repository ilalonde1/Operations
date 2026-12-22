using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// <c>kor app-install --stage DIR --target DIR</c> (row 10473): the copy step of tools/release-kor-ops-app-local.ps1, in place of
/// robocopy /MIR, which deleted whatever the publish did not hold - and the install folder also holds the hooks' kor\, netops' cli\ and
/// files placed by hand. It deletes ONLY what an earlier release installed and this one no longer has, read from the list it keeps in
/// the target (<see cref="AppInstall.ListName"/>). No list, the first run: nothing is deleted.
/// The copy is tools/install-kor.ps1's: a changed file is renamed aside (a loaded file can be renamed, not overwritten), the new one
/// copied in, every file's hash read back.
/// COVERS: a list or package path that is absolute, climbs out, names kor\ or cli\ or crosses a link refuses the run before any copy or
/// delete; a run stopped part-way (the list names old and new files until the deletes are done).
/// DOES NOT COVER: whether the package may be released (kor release-gate decides, before this); stopping the app; stale files from
/// releases before the list, which stay. A same-class fault it would NOT catch: a package file with the name of somebody else's file
/// in the target, which is replaced and from then on counts as the app's.
/// </summary>
public static partial class Program
{
    private static int AppInstallVerb(string[] args, TextWriter output, TextWriter error)
    {
        string? stage = null, target = null;
        for (var i = 1; i < args.Length; i++)
        {
            var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) && args[i + 1].Trim().Length > 0 ? args[i + 1] : null;
            if (args[i] == "--stage" && value is not null) { stage = value; i++; }
            else if (args[i] == "--target" && value is not null) { target = value; i++; }
            else { error.WriteLine("usage: " + AppInstall.Usage); return 2; }
        }
        if (stage is null || target is null) { error.WriteLine("usage: " + AppInstall.Usage); return 2; }
        return AppInstall.Run(stage, target, output);
    }
}

internal static class AppInstall
{
    internal const string Usage = "kor app-install --stage DIR --target DIR   (copies the staged app in; deletes only what an earlier release installed and this one lacks)";
    internal const string ListName = "Kor.Operations.App.installed.json";
    /// <summary>Other products' own folders beside the app: never in a package, never on the list.</summary>
    private static readonly string[] NotTheApps = { "kor", "cli" };
    /// <summary>What an exe writes beside itself at runtime: the pattern of tools/deploy-newerforma-app.ps1 ($leavingsPattern).</summary>
    private static readonly Regex Leavings = new(@"^Kor\.Operations\.App\.exe\.WebView2\\|^logs\\|\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class RefusedException(string message) : Exception(message);

    /// <summary>0 = installed; 1 = refused (nothing changed) or stopped part-way (run it again; the list still names both releases).</summary>
    internal static int Run(string stage, string target, TextWriter output)
    {
        List<string> package;
        HashSet<string>? before;
        try
        {
            stage = Folder(stage);
            target = Folder(target);
            if (Inside(stage, target) || Inside(target, stage) || Same(stage, target)) throw new RefusedException($"the package {stage} and the target {target} are not two separate folders");
            package = PackageFiles(stage);
            before = ReadList(target);
            foreach (var path in package.Concat(before ?? new())) CheckWay(target, path);
            foreach (var path in package) if (Directory.Exists(Path.Combine(target, path))) throw new RefusedException($"the package's file {path} is a folder in the target");
        }
        catch (Exception e) when (e is RefusedException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"kor app-install: REFUSED, nothing was copied or deleted: {e.Message}");
            return 1;
        }

        try { Install(stage, target, package, before, output); return 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"kor app-install: STOPPED part-way, the app in {target} may be part old, part new and must not be used: {e.Message}");
            output.WriteLine("The list still names every file of both releases: close what holds the file and run it again, and the next run finishes.");
            return 1;
        }
    }

    private static void Install(string stage, string target, List<string> package, HashSet<string>? before, TextWriter output)
    {
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        var changed = package.Where(p => Freshness.FileSha256(Path.Combine(stage, p)) != Hash(Path.Combine(target, p))).ToList();
        var aside = changed.Where(p => File.Exists(Path.Combine(target, p))).ToDictionary(p => p, p => $"{p}.old-{stamp}", StringComparer.OrdinalIgnoreCase);
        var now = package.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var goes = (before ?? new()).Where(p => !now.Contains(p)).Concat(aside.Values).ToList();

        // Everything this run may leave behind is on the list before the first file changes: stopped anywhere, the next run can finish.
        Directory.CreateDirectory(target);
        WriteList(target, package.Concat(goes));

        foreach (var path in changed)
        {
            var to = Path.Combine(target, path);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (aside.TryGetValue(path, out var old)) Retry(() => File.Move(to, Path.Combine(target, old)));
            Retry(() => File.Copy(Path.Combine(stage, path), to, overwrite: true));
        }
        var bad = package.Where(p => Freshness.FileSha256(Path.Combine(stage, p)) != Hash(Path.Combine(target, p))).ToList();
        if (bad.Count > 0) throw new IOException($"{bad.Count} files do not match the package after the copy: {string.Join(", ", bad)}");

        var kept = new List<string>();
        var deleted = 0;
        foreach (var path in goes)
        {
            var full = Path.Combine(target, path);
            try
            {
                if (File.Exists(full))
                {
                    File.SetAttributes(full, FileAttributes.Normal);
                    File.Delete(full);
                    if (!aside.ContainsValue(path)) { deleted++; output.WriteLine($"  deleted, installed by an earlier release and not in this one: {path}"); }
                }
                RemoveEmptyFolders(target, path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                kept.Add(path);
                output.WriteLine($"  still in use, kept on the list for the next release: {path}");
            }
        }
        WriteList(target, package.Concat(kept));
        output.WriteLine($"kor app-install: {package.Count} files in the package: {changed.Count} copied, {package.Count - changed.Count} unchanged, every one hash-verified in {target}.");
        output.WriteLine(before is null
            ? $"No list of an earlier release was here, so nothing was deleted; files left by releases before this list stay. The list is now {ListName}."
            : $"{deleted} files of the earlier release deleted, {kept.Count} still in use. Nothing else in the folder was touched.");
    }

    /// <summary>Twice more, a second apart, as the robocopy before it did (/R:2 /W:1): the app has only just been stopped.</summary>
    private static void Retry(Action act)
    {
        for (var left = 2; ; left--)
        {
            try { act(); return; }
            catch (Exception e) when (left > 0 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(1000); }
        }
    }

    private static string? Hash(string path) => File.Exists(path) ? Freshness.FileSha256(path) : null;

    private static string Folder(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetPathRoot(full) is { } root && Same(Path.TrimEndingDirectorySeparator(root), full)) throw new RefusedException($"{full} is the root of a drive or share");
        if (Path.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint)) throw new RefusedException($"{full} is a link, and links are not followed");
        return full;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Inside(string folder, string path) => path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>The files the package installs, relative to it, without what an exe wrote in it at runtime.</summary>
    private static List<string> PackageFiles(string stage)
    {
        if (!File.Exists(Path.Combine(stage, ReleaseGate.AppExe))) throw new RefusedException($"no {ReleaseGate.AppExe} in the package {stage}");
        var files = new List<string>();
        void Walk(string folder)
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                var path = Path.GetRelativePath(stage, entry.FullName);
                if (Leavings.IsMatch(entry is DirectoryInfo ? path + "\\" : path)) continue;
                if (NotOurs(path)) throw new RefusedException($"the package holds {path}, which is not the app's");
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new RefusedException($"{path} in the package is a link, and links are not followed");
                if (entry is DirectoryInfo) Walk(entry.FullName);
                else files.Add(path);
            }
        }
        Walk(stage);
        return files;
    }

    private static bool NotOurs(string path) => NotTheApps.Contains(path.Split('\\')[0], StringComparer.OrdinalIgnoreCase) || Same(path, ListName);

    /// <summary>What earlier releases installed; null when there is no list. A list that cannot be read, or holds one bad path, refuses.</summary>
    private static HashSet<string>? ReadList(string target)
    {
        var file = Path.Combine(target, ListName);
        if (!File.Exists(file)) return null;
        string?[] paths;
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            if (root.GetProperty("schema").GetInt32() != 1) throw new InvalidOperationException("its schema is not 1");
            paths = root.GetProperty("files").EnumerateArray().Select(f => f.GetString()).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new RefusedException($"the list {file} is not readable: {e.Message}");
        }
        return paths.Select(p => ListedPath(target, p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A listed path as it is used, or a refusal. It must resolve to inside the target AND already be written the way it resolves:
    /// that refuses "..", a drive, a leading separator, a trailing dot and a stream name, whatever they would resolve to.
    /// </summary>
    private static string ListedPath(string target, string? listed)
    {
        var path = (listed ?? "").Replace('/', '\\');
        string full;
        try { full = Path.GetFullPath(Path.Combine(target, path)); }
        catch (ArgumentException e) { throw new RefusedException($"'{listed}' in the list {ListName} is not a path: {e.Message}"); }
        if (path.Length == 0 || path.Contains(':') || Path.IsPathRooted(path) || !Inside(target, full) || !Same(full[(target.Length + 1)..], path))
            throw new RefusedException($"'{listed}' in the list {ListName} is not a plain path inside the target");
        if (NotOurs(path) || Leavings.IsMatch(path)) throw new RefusedException($"'{listed}' in the list {ListName} is something the release never installs");
        return path;
    }

    /// <summary>Every folder on the way to the file is a real folder in the target, not a link to somewhere else.</summary>
    private static void CheckWay(string target, string path)
    {
        for (var folder = Path.GetDirectoryName(Path.Combine(target, path))!; Inside(target, folder); folder = Path.GetDirectoryName(folder)!)
        {
            if (!Path.Exists(folder)) continue;
            var attributes = File.GetAttributes(folder);
            if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new RefusedException($"{folder} is a link, and links are not followed ({path})");
            if (!attributes.HasFlag(FileAttributes.Directory)) throw new RefusedException($"{folder} is a file where the app has a folder ({path})");
        }
    }

    /// <summary>The folders a deleted file leaves empty, up to the target. One that holds anything stays.</summary>
    private static void RemoveEmptyFolders(string target, string path)
    {
        for (var folder = Path.GetDirectoryName(Path.Combine(target, path))!; Inside(target, folder); folder = Path.GetDirectoryName(folder)!)
        {
            if (!Directory.Exists(folder)) continue;
            if (Directory.EnumerateFileSystemEntries(folder).Any()) return;
            Directory.Delete(folder);
        }
    }

    /// <summary>Written beside and moved over, so a crash leaves the old list or the new one, never half of one.</summary>
    private static void WriteList(string target, IEnumerable<string> files)
    {
        var file = Path.Combine(target, ListName);
        var list = files.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new { schema = 1, files = list }, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, overwrite: true);
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Kor.Operations.StandardDetails;

/// <summary>Bluebeam Revu on this PC: its program and this person's profile folder.</summary>
internal sealed record BluebeamInstall(string Version, string RevuExe, string ProfileFolder);

internal enum BluebeamSetState
{
    /// <summary>Not in this person's Tool Chest: added by AddMissing (automatically) or by the Add button (Bluebeam's own import).</summary>
    NotAdded,

    /// <summary>In the Tool Chest, older than the office's: the office's file is copied over it while Bluebeam is closed.</summary>
    Older,

    Current,
}

/// <param name="Added">The disciplines whose sets Bluebeam now lists.</param>
/// <param name="Failure">Why nothing was added, when something was tried; null when added or when there was nothing to do.</param>
internal sealed record BluebeamAddResult(IReadOnlyList<string> Added, string? Failure)
{
    internal static BluebeamAddResult None { get; } = new(Array.Empty<string>(), null);
}

internal sealed record BluebeamSetStatus(string Discipline, string SharedPath, string? LocalPath, BluebeamSetState State);

/// <summary>
/// Puts the office's four tool sets into a person's own Bluebeam, as copies in their profile folder, so nobody holds a lock on the office's
/// file. Automatically (BluebeamAutoRefresh): AddMissing lists any set they lack in their profile, and AutoRefresh copies a newer office file
/// over the copies they have. A set a person takes out of their Tool Chest therefore comes back at the next round (Ian, 17 Dec: "I want
/// you to automatically push them to bluebeam"). The Add button uses Bluebeam's own import instead (Revu 21 Deployment Guide,
/// support.bluebeam.com/revu/installation/deployment-guide-21.html, "Revu.exe ... /btximport:[File]"), which opens Bluebeam. All of it
/// only while Bluebeam is closed: Bluebeam keeps its tool sets in memory and writes its profile when it closes.
/// </summary>
internal static class BluebeamProfile
{
    internal static BluebeamInstall? Find()
        => Find(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>The newest Revu whose program is installed and whose profile folder exists (Revu 21 on the office PCs).</summary>
    internal static BluebeamInstall? Find(string programFiles, string appData)
    {
        var root = Path.Combine(programFiles, "Bluebeam Software", "Bluebeam Revu");
        if (!Directory.Exists(root)) return null;
        return Directory.GetDirectories(root)
            .Select(d => (Dir: d, Version: Path.GetFileName(d)))
            .Where(x => int.TryParse(x.Version, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .OrderByDescending(x => Year(int.Parse(x.Version, CultureInfo.InvariantCulture)))
            .Select(x => new BluebeamInstall(x.Version, Path.Combine(x.Dir, "Revu", "Revu.exe"), Path.Combine(appData, "Bluebeam Software", "Revu", x.Version)))
            .FirstOrDefault(x => File.Exists(x.RevuExe) && Directory.Exists(x.ProfileFolder));
    }

    /// <summary>Revu's folders are named by year up to 2019, then 20 and 21: 21 is newer than 2019 (both are on KOR-302N).</summary>
    private static int Year(int folder) => folder < 100 ? 2000 + folder : folder;

    /// <summary>Bluebeam Revu runs as Revu.exe: its windows on KOR-302N belonged to the process "Revu" (trial and proof, 16 Dec).</summary>
    internal const string RevuProcessName = "Revu";

    internal static bool IsRunning() => IsRunning(name => Process.GetProcessesByName(name).Length);

    internal static bool IsRunning(Func<string, int> countByName) => countByName(RevuProcessName) > 0;

    /// <summary>
    /// The automatic refresh: each set this person has already added and whose office file is newer is replaced, only while Bluebeam
    /// is closed. It adds nothing (AddMissing does, just before it in each round); nothing starts Bluebeam or writes its profile.
    /// Returns how many were replaced; 0 when Bluebeam is open, the office folder is missing or nothing is newer.
    /// </summary>
    internal static int AutoRefresh(string sharedFolder, string profileFolder, Func<bool> isRunning)
    {
        if (isRunning() || !Directory.Exists(sharedFolder)) return 0;
        var older = Compare(sharedFolder, profileFolder).Where(s => s.State == BluebeamSetState.Older && File.Exists(s.SharedPath)).ToList();
        if (older.Count == 0) return 0;
        try
        {
            return Refresh(older, isRunning);
        }
        catch (BluebeamOpenException)
        {
            return 0;   // opened while copying: the copy was dropped, the next round tries again
        }
    }

    /// <summary>The profile Bluebeam saved last (the active one: Bluebeam rewrites it when it closes); null when the folder has none.
    /// F12 (O-A leftover, 18 Dec): the ONE profile both read (Compare) and written (AddMissing), so a set listed only in an older,
    /// inactive profile is not taken as added.</summary>
    internal static string? ActiveProfile(string profileFolder)
        => Directory.Exists(profileFolder)
            ? Directory.GetFiles(profileFolder, "*.bpx").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    /// <summary>
    /// Where this person's Tool Chest keeps a set of this title: read from the ToolSetManager of the active profile (.bpx), as Revu.bpx
    /// lists his 8 sets ("&lt;ToolSet&gt;&lt;Path&gt;My Tools.btx&lt;/Path&gt;&lt;Title&gt;My Tools&lt;/Title&gt;"); a bare name is in the profile folder.
    /// </summary>
    internal static string? LocalPathOf(string profileFolder, string setTitle)
    {
        // An active profile that cannot be read (locked, bad XML) lists nothing: every set reads NotAdded, and AddMissing then fails on
        // the same file and leaves it as it was (review 5645). Older profiles are never read instead.
        if (ActiveProfile(profileFolder) is not { } bpx) return null;
        XDocument doc;
        // silent-catch OK: an unreadable profile lists nothing by design (the comment above); AddMissing then fails on it and says so.
        try { doc = XDocument.Load(bpx); }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { return null; }

        var set = doc.Descendants("Record").Where(r => (string?)r.Attribute("Key") == "ToolSetManager").Elements("ToolSet")
            .FirstOrDefault(s => string.Equals(((string?)s.Element("Title"))?.Trim(), setTitle, StringComparison.OrdinalIgnoreCase));
        var path = ((string?)set?.Element("Path"))?.Trim();
        if (string.IsNullOrEmpty(path)) return null;
        return Path.IsPathRooted(path) ? path : Path.Combine(profileFolder, path);
    }

    internal static IReadOnlyList<BluebeamSetStatus> Compare(string sharedFolder, string profileFolder)
        => BluebeamToolSets.Disciplines.Select(d =>
        {
            var shared = Path.Combine(sharedFolder, BluebeamToolSets.FileName(d));
            var local = LocalPathOf(profileFolder, BluebeamToolSets.SetTitle(d));
            if (local is null || !File.Exists(local)) return new BluebeamSetStatus(d, shared, local, BluebeamSetState.NotAdded);
            var older = File.GetLastWriteTimeUtc(shared) > File.GetLastWriteTimeUtc(local).AddSeconds(2);
            return new BluebeamSetStatus(d, shared, local, older ? BluebeamSetState.Older : BluebeamSetState.Current);
        }).ToList();

    /// <summary>
    /// Adds the KOR sets this person lacks, with no click and no window (Ian, 17 Dec about 00:14: "I want you to automatically push them
    /// to bluebeam"), while Bluebeam is closed: each set's file is copied into the profile folder and listed in the ToolSetManager of the
    /// profile Bluebeam saved last (the active one: Bluebeam rewrites it when it closes), in the form Bluebeam's shipped Revu.bpx lists its
    /// sets (Hidden, Path = the bare file name, Title, Collapsed, ViewSymbol). Every other character of that file stays as it was.
    /// Why not Bluebeam's own "Revu.exe /s /btximport": on KOR-302N, 17 Dec 00:25:30, importing the four sets put Bluebeam's main window on
    /// the screen for 10-20 s. This route was proved there at 00:28-00:30: Bluebeam opened with the four sets, a search for 01287 found
    /// it, and Bluebeam's own save on closing kept all four.
    /// Safety: Bluebeam closed at the start and again just before the swap; the profile first copied beside itself as
    /// "&lt;name&gt;.kor-backup-&lt;time&gt;"; the files copied as "&lt;name&gt;.kor-new" and swapped in; and if the sets do not then read back, the
    /// profile is put back byte for byte and the files taken out. A set already listed whose file is missing gets its file only.
    /// </summary>
    /// <param name="afterWrite">Tests only: called with the profile's path after it is written, before it is read back.</param>
    internal static BluebeamAddResult AddMissing(string sharedFolder, string profileFolder, Func<bool> isRunning, DateTime nowUtc, Action<string>? afterWrite = null)
    {
        if (isRunning() || !Directory.Exists(sharedFolder)) return BluebeamAddResult.None;
        var missing = Compare(sharedFolder, profileFolder).Where(s => s.State == BluebeamSetState.NotAdded && File.Exists(s.SharedPath)).ToList();
        if (missing.Count == 0) return BluebeamAddResult.None;

        var profile = ActiveProfile(profileFolder); // the same one Compare read (F12)
        if (profile is null) return new BluebeamAddResult(Array.Empty<string>(), $"No Bluebeam profile (.bpx) in {profileFolder}.");
        var before = File.ReadAllBytes(profile);
        var text = new UTF8Encoding(false).GetString(before).TrimStart('\uFEFF');
        var record = text.IndexOf("<Record Key=\"ToolSetManager\">", StringComparison.Ordinal);
        var end = record < 0 ? -1 : text.IndexOf("</Record>", record, StringComparison.Ordinal);
        if (end < 0) return new BluebeamAddResult(Array.Empty<string>(), $"{profile} has no ToolSetManager list; nothing was changed.");
        var lineStart = text.LastIndexOf('\n', end) + 1;
        var next = Regex.Matches(text.Substring(record, end - record), "<ToolSet Index=\"(\\d+)\"")
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(-1).Max() + 1;

        var entries = new StringBuilder();
        var files = new List<(string Fresh, string Final)>();
        foreach (var set in missing)
        {
            var name = BluebeamToolSets.FileName(set.Discipline);
            var final = set.LocalPath ?? Path.Combine(profileFolder, name);
            files.Add((final + ".kor-new", final));
            if (set.LocalPath is not null) continue;   // listed already, file missing: the file only
            entries.Append($"    <ToolSet Index=\"{next++}\">\r\n      <Hidden>False</Hidden>\r\n      <Path>{SecurityElement.Escape(name)}</Path>\r\n"
                + $"      <Title>{SecurityElement.Escape(BluebeamToolSets.SetTitle(set.Discipline))}</Title>\r\n      <Collapsed>False</Collapsed>\r\n"
                + "      <ViewSymbol>True</ViewSymbol>\r\n    </ToolSet>\r\n");
        }

        var stamp = nowUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        // F12 (audit 18 Dec): a KOR-named set file already in the folder that no profile lists (the person's own copy, perhaps
        // customised) is copied beside itself first - "<name>.kor-backup-<time>", the newest three kept like the profile's - and on a
        // rollback it is put back as it was.
        var hadFile = files.ToDictionary(f => f.Final, f => File.Exists(f.Final) ? $"{f.Final}.kor-backup-{stamp}" : null, StringComparer.OrdinalIgnoreCase);
        var moved = new List<string>();
        var shared = missing.Select(s => s.SharedPath).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            File.Copy(shared[i], files[i].Fresh, overwrite: true);
            File.SetLastWriteTimeUtc(files[i].Fresh, File.GetLastWriteTimeUtc(shared[i]));
        }

        if (isRunning())
        {
            foreach (var (fresh, _) in files) File.Delete(fresh);
            return BluebeamAddResult.None;   // opened meanwhile: nothing was changed, the next round tries again
        }

        string why;
        try
        {
            // The backups come after the last check that Bluebeam is closed, so a round it interrupts leaves none behind (reviews
            // 5600, 5606), and inside this try, so a backup that fails is undone like any other step.
            File.Copy(profile, $"{profile}.kor-backup-{stamp}", overwrite: true);
            foreach (var (final, backupOfIt) in hadFile)
                if (backupOfIt is not null) File.Copy(final, backupOfIt, overwrite: true);

            foreach (var (fresh, final) in files)
            {
                File.Move(fresh, final, overwrite: true);
                moved.Add(final);
            }

            File.WriteAllText(profile, text.Substring(0, lineStart) + entries + text.Substring(lineStart), new UTF8Encoding(true));
            afterWrite?.Invoke(profile);

            var after = Compare(sharedFolder, profileFolder);
            var stillMissing = missing.Where(m => after.Single(a => a.Discipline == m.Discipline).State == BluebeamSetState.NotAdded).ToList();
            if (stillMissing.Count == 0)
            {
                PruneBackups(profile);
                foreach (var (final, backupOfIt) in hadFile)
                    if (backupOfIt is not null) PruneBackups(final);
                return new BluebeamAddResult(missing.Select(m => m.Discipline).ToList(), null);
            }

            why = $"{string.Join(", ", stillMissing.Select(s => BluebeamToolSets.SetTitle(s.Discipline)))} did not read back from {profile}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = $"writing {profile} failed ({ex.Message})";   // a move or the write stopped part-way: put it all back the same way
        }

        // F12: only what this call put in is taken out: a file it moved in is deleted, or - where the person's own file was there
        // before - put back from its backup. A file it never reached is left alone. A step of the undo that fails is named with
        // where the backup is, and the rest is still undone (review 5600).
        var undoFailed = new List<string>();
        void Undo(string what, Action step)
        {
            try { step(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { undoFailed.Add($"{what} ({ex.Message})"); }
        }

        Undo($"{profile} could not be put back from {profile}.kor-backup-{stamp}", () => File.WriteAllBytes(profile, before));
        foreach (var (fresh, final) in files)
        {
            if (moved.Contains(final, StringComparer.OrdinalIgnoreCase))
            {
                if (hadFile[final] is { } backupOfIt) Undo($"{final} could not be put back from {backupOfIt}", () => File.Copy(backupOfIt, final, overwrite: true));
                else Undo($"{final} could not be taken out", () => { if (File.Exists(final)) File.Delete(final); });
            }

            Undo($"{fresh} could not be removed", () => { if (File.Exists(fresh)) File.Delete(fresh); });
        }

        return new BluebeamAddResult(Array.Empty<string>(), undoFailed.Count == 0
            ? $"{why}; it was put back as it was."
            : $"{why}; putting it back failed in part: {string.Join("; ", undoFailed)}.");
    }

    /// <summary>The backups AddMissing keeps beside a profile: the newest three; older ones are removed.</summary>
    internal const int BackupsKept = 3;

    private static void PruneBackups(string profile)
    {
        foreach (var old in Directory.GetFiles(Path.GetDirectoryName(profile)!, Path.GetFileName(profile) + ".kor-backup-*")
                     .OrderByDescending(f => f, StringComparer.Ordinal).Skip(BackupsKept))
        {
            File.Delete(old);
        }
    }

    /// <summary>The arguments for Revu.exe that import these sets without prompts (Deployment Guide, Revu 21).</summary>
    internal static string ImportArguments(IEnumerable<string> sharedFiles)
        => "/s " + string.Join(" ", sharedFiles.Select(f => $"/btximport:\"{f}\""));

    /// <summary>
    /// Copies the office's file over the person's copy of each older set: first to "&lt;copy&gt;.kor-new" beside it (the slow part, over
    /// the network), then, after checking again that Bluebeam is closed, swapped in. Bluebeam opening meanwhile drops the new copy and
    /// throws <see cref="BluebeamOpenException"/>, leaving the person's copy as it was.
    /// </summary>
    internal static int Refresh(IEnumerable<BluebeamSetStatus> older, Func<bool> isRunning)
    {
        var count = 0;
        foreach (var set in older.Where(s => s.State == BluebeamSetState.Older && s.LocalPath is not null))
        {
            var local = set.LocalPath!;
            var fresh = local + ".kor-new";
            File.Copy(set.SharedPath, fresh, overwrite: true);
            File.SetLastWriteTimeUtc(fresh, File.GetLastWriteTimeUtc(set.SharedPath));
            if (isRunning())
            {
                File.Delete(fresh);
                throw new BluebeamOpenException();
            }

            File.Move(fresh, local, overwrite: true);
            count++;
        }

        return count;
    }
}

internal sealed class BluebeamOpenException : InvalidOperationException
{
    internal BluebeamOpenException()
        : base("Bluebeam is open: close it, then try again. Nothing was changed while it was open.")
    {
    }
}

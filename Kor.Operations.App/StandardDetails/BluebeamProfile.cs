#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Kor.Operations.StandardDetails;

/// <summary>Bluebeam Revu on this PC: its program and this person's profile folder.</summary>
internal sealed record BluebeamInstall(string Version, string RevuExe, string ProfileFolder);

internal enum BluebeamSetState
{
    /// <summary>Not in this person's Tool Chest: added with Bluebeam's own import.</summary>
    NotAdded,

    /// <summary>In the Tool Chest, older than the office's: the office's file is copied over it while Bluebeam is closed.</summary>
    Older,

    Current,
}

internal sealed record BluebeamSetStatus(string Discipline, string SharedPath, string? LocalPath, BluebeamSetState State);

/// <summary>
/// Puts the office's four tool sets into a person's own Bluebeam. The route is Bluebeam's own, from the Revu 21 Deployment Guide
/// (support.bluebeam.com/revu/installation/deployment-guide-21.html, "Revu.exe ... /btximport:[File] imports a Tool Set into the current
/// profile directory", "/s turns off any on-screen prompts"): a set not yet in the person's Tool Chest is imported, which copies it into
/// their profile folder, so nobody holds a lock on the office's file. A set already there is refreshed by copying the office's newer file
/// over that copy. Both only while Bluebeam is closed: Bluebeam keeps its tool sets in memory and writes its profile when it closes.
/// Nothing here writes Bluebeam's profile (.bpx); it is only read, to find where the person's copy of a set is.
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
    /// is closed. A set not added is never added (that is the button's, once per person); nothing starts Bluebeam or writes its profile.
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

    /// <summary>
    /// Where this person's Tool Chest keeps a set of this title: read from the ToolSetManager of every profile (.bpx) in their folder, as
    /// Revu.bpx lists his 8 sets ("&lt;ToolSet&gt;&lt;Path&gt;My Tools.btx&lt;/Path&gt;&lt;Title&gt;My Tools&lt;/Title&gt;"); a bare name is in the profile folder.
    /// </summary>
    internal static string? LocalPathOf(string profileFolder, string setTitle)
    {
        foreach (var bpx in Directory.GetFiles(profileFolder, "*.bpx"))
        {
            XDocument doc;
            try { doc = XDocument.Load(bpx); }
            catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { continue; }

            var set = doc.Descendants("Record").Where(r => (string?)r.Attribute("Key") == "ToolSetManager").Elements("ToolSet")
                .FirstOrDefault(s => string.Equals(((string?)s.Element("Title"))?.Trim(), setTitle, StringComparison.OrdinalIgnoreCase));
            var path = ((string?)set?.Element("Path"))?.Trim();
            if (string.IsNullOrEmpty(path)) continue;
            return Path.IsPathRooted(path) ? path : Path.Combine(profileFolder, path);
        }

        return null;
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

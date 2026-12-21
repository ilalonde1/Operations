#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Kor.Operations.StandardDetails;

/// <summary>The reads the tool sets are made from: the master's own approved set, the palette rows over the same view, the stored drawings.</summary>
internal sealed record BluebeamToolSetSource(
    Func<Task<IReadOnlySet<string>>> LoadApprovedDetailNumbersAsync,
    Func<string?, Task<IReadOnlyList<PaletteDetailRow>>> LoadPaletteDetailsAsync,
    Func<string, Task<(byte[]? Pdf, DateTime? CapturedAtUtc)>> LoadRenderedPdfAndDateAsync)
{
    internal static BluebeamToolSetSource From(KorStandardsReadRepository repository) => new(
        repository.LoadApprovedDetailNumbersAsync,
        discipline => repository.LoadPaletteDetailsAsync("", discipline, isSheet: false),
        number => repository.LoadRenderedPdfAndDateAsync("detail", number));
}

/// <param name="Tools">Per discipline, in number order: one tool per approved detail with a stored drawing.</param>
/// <param name="NoDrawing">Approved details with no stored drawing: no tool, named here.</param>
/// <param name="NoDiscipline">Approved details whose discipline is none of the four: put in General, named here.</param>
/// <param name="SeveralDisciplines">Approved details the view lists under more than one discipline: in the one the app lists them under.</param>
/// <param name="Unreadable">Approved details whose stored drawing could not be made into a page: no tool, named with the reason.</param>
/// <param name="Stale">F13 (audit 18 Dec): approved details whose drawing the publish just made could NOT capture (published anyway): the
/// stored drawing may be from before, so no tool is made for them, and they are named.</param>
internal sealed record BluebeamToolSetPlan(
    int ApprovedCount,
    IReadOnlyDictionary<string, IReadOnlyList<BluebeamTool>> Tools,
    IReadOnlyList<string> NoDrawing,
    IReadOnlyList<string> NoDiscipline,
    IReadOnlyList<string> SeveralDisciplines,
    IReadOnlyList<string> Unreadable,
    IReadOnlyList<string>? Stale = null);

internal sealed record BluebeamToolSetWritten(string Discipline, string Path, int Tools, long Bytes);

internal sealed record BluebeamToolSetsResult(
    string Folder,
    BluebeamToolSetPlan? Plan,
    IReadOnlyList<BluebeamToolSetWritten> Files,
    string? Failure,
    bool LeftOutOfPlace = false)
{
    /// <summary>What the person reads after a publish or the Tools item: written or not, the counts, and every detail left out or moved.</summary>
    internal string Summary()
    {
        if (Failure is not null)
        {
            return $"Bluebeam tool sets were NOT updated: {Failure}" + (LeftOutOfPlace ? "" : $"\nThe sets in {Folder} are as they were.");
        }

        var lines = new List<string>
        {
            $"Bluebeam tool sets written to {Folder}: {Files.Sum(f => f.Tools)} tool(s) for {Plan!.ApprovedCount} approved detail(s), "
            + $"{Files.Sum(f => f.Bytes) / 1024d / 1024d:0.0} MB.",
        };
        lines.AddRange(Files.Select(f => $"  {BluebeamToolSets.SetTitle(f.Discipline)}: {f.Tools} tool(s), {f.Bytes / 1024d / 1024d:0.0} MB"));
        void Named(string heading, IReadOnlyList<string> items)
        {
            if (items.Count == 0) return;
            lines.Add($"{heading} ({items.Count}):");
            lines.AddRange(items.Take(40).Select(x => "  " + x));
            if (items.Count > 40) lines.Add($"  ... and {items.Count - 40} more (all are in the log).");
        }

        Named("No stored drawing, so no tool", Plan.NoDrawing);
        Named("Drawing could not be made into a tool", Plan.Unreadable);
        Named("Left out: the publish could not capture its drawing, so the stored one may be old", Plan.Stale ?? Array.Empty<string>());
        Named("No discipline, put in General", Plan.NoDiscipline);
        Named("More than one discipline in the catalogue", Plan.SeveralDisciplines);
        return string.Join("\n", lines);
    }
}

/// <summary>
/// The four Bluebeam tool sets of the standard details (Ian, 16 Dec 2026, #156902/#156903): exactly the details the master is built
/// from - membership is LoadApprovedDetailNumbersAsync, the list Publish to Master publishes from (MasterPublisher), read once - with
/// each detail's title and discipline from the palette rows over the same view, and its drawing the page Open PDF gives
/// (ReviewSetComposer.BuildSingle over the stored PDF). One set per discipline of the app, named "KOR Standard Details - &lt;discipline&gt;",
/// written into a folder beside the MASTER's.
/// </summary>
internal static class BluebeamToolSets
{
    internal static readonly IReadOnlyList<string> Disciplines = new[] { "Concrete", "Steel", "General", "Wood Frame" };
    internal const string Heading = "KOR Standard Details";
    internal const string ArchiveFolderName = "_archive";

    internal static string SetTitle(string discipline) => $"{Heading} - {discipline}";

    internal static string FileName(string discipline) => SetTitle(discipline) + ".btx";

    /// <summary>"Bluebeam", a sibling of the MASTER's folder: ...\template\MASTER\x.rvt gives ...\template\Bluebeam.</summary>
    internal static string FolderBesideMaster(string masterPath)
    {
        var masterFolder = Path.GetDirectoryName(masterPath) ?? throw new ArgumentException("The MASTER path has no folder.", nameof(masterPath));
        var parent = Path.GetDirectoryName(masterFolder) ?? throw new ArgumentException("The MASTER's folder has no parent.", nameof(masterPath));
        return Path.Combine(parent, "Bluebeam");
    }

    /// <param name="stale">F13: details the publish just made could not capture: left out, named (Stale).</param>
    internal static async Task<BluebeamToolSetPlan> PlanAsync(BluebeamToolSetSource source, IReadOnlySet<string>? stale = null)
    {
        var approved = await source.LoadApprovedDetailNumbersAsync();
        var rows = (await source.LoadPaletteDetailsAsync(null))
            .GroupBy(r => r.DetailNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var listedUnder = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var discipline in Disciplines)
        {
            foreach (var row in await source.LoadPaletteDetailsAsync(discipline))
            {
                if (!listedUnder.TryGetValue(row.DetailNumber, out var list)) listedUnder[row.DetailNumber] = list = new List<string>();
                list.Add(discipline);
            }
        }

        var tools = Disciplines.ToDictionary(d => d, _ => new List<BluebeamTool>(), StringComparer.Ordinal);
        var noDrawing = new List<string>();
        var noDiscipline = new List<string>();
        var several = new List<string>();
        var unreadable = new List<string>();
        var staleList = new List<string>();
        foreach (var number in approved.OrderBy(x => x, StringComparer.Ordinal))
        {
            rows.TryGetValue(number, out var row);
            var title = row?.Title ?? "";
            var discipline = Disciplines.FirstOrDefault(d => string.Equals(d, row?.Discipline?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (discipline is null)
            {
                noDiscipline.Add($"{number} {title}".Trim() + (string.IsNullOrWhiteSpace(row?.Discipline) ? "" : $" (\"{row!.Discipline}\")"));
                discipline = "General";
            }

            if (listedUnder.TryGetValue(number, out var under) && under.Count > 1)
            {
                several.Add($"{number} {title}: {string.Join(", ", under)}; put in {discipline}");
            }

            if (stale?.Contains(number) == true)
            {
                staleList.Add($"{number} {title}".Trim());
                continue;
            }

            var (pdf, capturedAtUtc) = await source.LoadRenderedPdfAndDateAsync(number);
            if (pdf is not { Length: > 0 })
            {
                noDrawing.Add($"{number} {title}".Trim());
                continue;
            }

            try
            {
                var page = ReviewSetComposer.BuildSingle(new ReviewSetItem(number, title, discipline, row?.Kind ?? "", "Approved", pdf, capturedAtUtc));
                tools[discipline].Add(new BluebeamTool(number, title, page));
            }
            catch (Exception ex)
            {
                unreadable.Add($"{number} {title}: {ex.Message}");
            }
        }

        return new BluebeamToolSetPlan(approved.Count,
            tools.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<BluebeamTool>)kv.Value, StringComparer.Ordinal),
            noDrawing, noDiscipline, several, unreadable, staleList);
    }

    /// <summary>
    /// Writes the four sets into <paramref name="folder"/>: all four into a staging folder first, each read back and counted; only when all
    /// four are whole, the four in the folder move to _archive (replacing the set kept there) and the new four take their place. A failure
    /// is returned, never thrown, so a publish is never failed or undone by it.
    /// </summary>
    /// <param name="moveFile">Tests only: how one file is moved (File.Move), so a test can fail a move and its undoing.</param>
    internal static async Task<BluebeamToolSetsResult> WriteFolderAsync(BluebeamToolSetSource source, string folder, IReadOnlySet<string>? stale = null,
        Action<string, string>? moveFile = null)
    {
        BluebeamToolSetPlan? plan = null;
        string? staging = null;
        var keepStaging = false;
        try
        {
            plan = await PlanAsync(source, stale);
            Directory.CreateDirectory(folder);
            staging = Path.Combine(folder, $".writing-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            var written = new List<BluebeamToolSetWritten>();
            foreach (var discipline in Disciplines)
            {
                var path = Path.Combine(staging, FileName(discipline));
                var tools = plan.Tools[discipline];
                await using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                {
                    BluebeamToolSetFile.Write(fs, SetTitle(discipline), tools);
                }

                var back = BluebeamToolSetFile.Read(path);
                if (back.Title != SetTitle(discipline) || back.Tools.Count != tools.Count || back.Tools.Any(t => t.UnresolvedPointers.Count > 0))
                {
                    throw new InvalidDataException($"{FileName(discipline)} did not read back whole ({back.Tools.Count} of {tools.Count} tool(s)).");
                }

                written.Add(new BluebeamToolSetWritten(discipline, Path.Combine(folder, FileName(discipline)), tools.Count, new FileInfo(path).Length));
            }

            if (written.Sum(w => w.Tools) + plan.NoDrawing.Count + plan.Unreadable.Count + (plan.Stale?.Count ?? 0) != plan.ApprovedCount)
            {
                throw new InvalidDataException($"The sets hold {written.Sum(w => w.Tools)} tool(s) but {plan.ApprovedCount} detail(s) are approved.");
            }

            Swap(folder, staging, moveFile ?? File.Move);
            return new BluebeamToolSetsResult(folder, plan, written, null);
        }
        catch (BluebeamSwapNotUndoneException ex)
        {
            keepStaging = true; // F14: it holds files the folder and _archive no longer have
            return new BluebeamToolSetsResult(folder, plan, Array.Empty<BluebeamToolSetWritten>(), ex.Message, LeftOutOfPlace: true);
        }
        catch (Exception ex)
        {
            return new BluebeamToolSetsResult(folder, plan, Array.Empty<BluebeamToolSetWritten>(), ex.Message);
        }
        finally
        {
            if (!keepStaging && staging is not null && Directory.Exists(staging))
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Serilog.Log.Warning(ex, "Standard Details: the Bluebeam staging folder {Staging} was not removed; delete it by hand.", staging);
                }
            }
        }
    }

    /// <summary>
    /// F14 (audit 18 Dec): on a failure, EVERY recorded move is undone in reverse - one that fails no longer stops the rest - and if any
    /// could not be undone, <see cref="BluebeamSwapNotUndoneException"/> names each file where it is now and the staging folder (which
    /// holds the old archive) is kept, never deleted.
    /// </summary>
    private static void Swap(string folder, string staging, Action<string, string> moveFile)
    {
        // Every move is recorded and undone in reverse on any failure, so the folder holds the new four or the old four (and _archive
        // the set it held), never a mix. The old archive is set aside in the staging folder and dropped only once the new set is in.
        var archive = Path.Combine(folder, ArchiveFolderName);
        Directory.CreateDirectory(archive);
        var oldArchive = Path.Combine(staging, ArchiveFolderName);
        Directory.CreateDirectory(oldArchive);
        var done = new Stack<(string From, string To)>();
        void Move(string from, string to)
        {
            moveFile(from, to);
            done.Push((from, to));
        }

        try
        {
            var current = Disciplines.Select(d => Path.Combine(folder, FileName(d))).Where(File.Exists).ToList();
            if (current.Count > 0)
            {
                foreach (var old in Directory.GetFiles(archive, "*.btx")) Move(old, Path.Combine(oldArchive, Path.GetFileName(old)));
                foreach (var path in current) Move(path, Path.Combine(archive, Path.GetFileName(path)));
            }

            foreach (var discipline in Disciplines) Move(Path.Combine(staging, FileName(discipline)), Path.Combine(folder, FileName(discipline)));
        }
        catch (Exception failure)
        {
            var notUndone = new List<string>();
            while (done.Count > 0)
            {
                var (from, to) = done.Pop();
                try { moveFile(to, from); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    notUndone.Add($"{to} (it belongs at {from}): {ex.Message}");
                }
            }

            if (notUndone.Count > 0) throw new BluebeamSwapNotUndoneException(failure, staging, notUndone);
            throw;
        }
    }
}

/// <summary>F14: a swap that failed and could not be fully undone. Its message names every file left out of place and the staging folder
/// kept with the old archive in it.</summary>
internal sealed class BluebeamSwapNotUndoneException : IOException
{
    internal BluebeamSwapNotUndoneException(Exception failure, string staging, IReadOnlyList<string> notUndone)
        : base($"the swap failed ({failure.Message}) and {notUndone.Count} move(s) could not be undone: {string.Join("; ", notUndone)}. "
            + $"Nothing was deleted: the set _archive held is kept in {staging}. Tell Ian.", failure)
    {
    }
}

using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// No job package leaves without its gate pass (board row 2136, IAN'S PLAN step 5 #150929; Ian #133538 "codex audit every
/// package before it ships", #133633). A copy of a package folder to a place packages leave to is refused unless brain.Event
/// holds the Drafter's gate pass for that folder's files as they are NOW (<see cref="PassRef"/>, the manifest sha of
/// KOR.Drafter HandoffGate.Manifest). Why: SAFE packages for 31097 and 60077 left in December through hand-built folders
/// that no gate had seen. It runs inside kor enforce, beside <see cref="AppZipGuard"/>.
///
/// NOT LIVE until the Drafter writes the <see cref="LiveRef"/> event (Outcome opened, never a pass): before it, the call goes
/// through and is told what would have been refused. One exception: when the database cannot be read, the guard cannot tell
/// whether it is live, so the copy is refused, before the event too.
///
/// PLACES (listed 27 Dec, lanes/2026-12-27/PROGRESS-PACKAGE-COPY.md): Drafter-work\&lt;job&gt; on Kor-fs01, and a job's folder under
/// Projects on Kor-fs01 (For Ian\For Jim\vN), by share, by E$ or by a mapped drive that is not C:.
/// A PACKAGE: the source folder, or one above it, or the destination, is called handoff, package or delivery (alone or with
/// -something); vN counts under a place only.
///
/// COVERS (Bash and PowerShell, as <see cref="CoordinatorRoleGuard.ShellWalk"/> reads them: cd, variables set once to a literal, bash -c,
/// pwsh -Command, a shell script the command runs; also a bash for loop over written-out words, $PWD and cygpath): cp, copy,
/// Copy-Item, xcopy, robocopy, mv, Move-Item, Compress-Archive, tar -c, netops copy. The whole folder must be copied: some of its
/// files, a zip, or a source that cannot be read is refused, as is an unreadable database or a folder not hashed in
/// <see cref="HashLimit"/>. A source on a server is refused unread, so Drafter-work to For Jim is copied from this PC's gated
/// folder: on 27 Dec 114 MB there took over 6 s, and a run that gave up on such a folder was still alive at 60 s, past the entry's time limit. Ian's typed <see cref="Approval"/> line lifts one package of one job for 12 h in the session he types it in.
///
/// PASSES: a listing or a read; a fetch from the share; a copy that is no package; a move to a superseded folder, or inside
/// Drafter-work; Drafter-work folders starting with _.
///
/// DOES NOT SEE: a copy by hand in Explorer; an email attachment; a copy made by a program or tool the session runs (python
/// shutil, virtual_drafter's release, Revit saving straight to the share, ZipFile::CreateFromDirectory); a destination in a
/// variable it cannot resolve (set in an earlier call, by a command, in a PowerShell foreach or a while loop); the server by its
/// IP address; a folder changed by an earlier step of the same command (it is hashed before the command runs); a passed folder
/// copied over files already there; a wrong package that passed its gate. A session with insert rights can forge a pass row.
/// A repo that is not enrolled runs no guard.
/// SAME-CLASS FAULT IT WOULD MISS: files called neither package nor handoff copied to a new folder with a plain name in the job's folder.
/// </summary>
public static class PackageCopyGuard
{
    public const string GuardName = "kor-package-copy";
    public const string RuleName = "no job package leaves without its gate pass (row 2136)";
    public const string Approval = "IAN-APPROVED-PACKAGE-COPY";
    public static readonly TimeSpan Window = TimeSpan.FromHours(12);
    /// <summary>Inside kor enforce's 15 s entry, with room for the database reads (up to 3 s each). 142 MB on this PC's disk
    /// took 0.3 s on 27 Dec.</summary>
    public static readonly TimeSpan HashLimit = TimeSpan.FromSeconds(4);

    // the pass row, shared with KOR.Drafter (final, 27 Dec; PackageCopyGuardTests.TheSharedStrings holds them)
    public const string PassModule = "KOR.Drafter.HandoffGate";
    public const string PassKind = "gate";
    public const string PassOutcome = "pass";
    public const string PassRef = "row 2136 handoff-gate pass: ";
    public const string LiveOutcome = "opened";
    public const string LiveRef = "row 2136 handoff-gate safe live: ";

    /// <param name="Folder">the folder copied, full path; null when the command does not say one that can be hashed.</param>
    /// <param name="Fault">why no pass can match this source, whatever the store holds; null = hash the folder.</param>
    public sealed record Source(string? Folder, string? Fault);
    /// <param name="Job">the job as the lift names it (60077-01, or the job folder's name).</param>
    /// <param name="Package">the package's folder name, as the lift names it.</param>
    public sealed record Leaving(string Destination, string Job, string Package, IReadOnlyList<Source> Sources, string Text, bool PowerShell = false);
    /// <summary>What the store says: the switch, a pass for this sha, and an earlier pass of the same folder.</summary>
    public sealed record StoreAnswer(bool Live, bool Passed, bool PassedBefore);
    public sealed record Refusal(Leaving Copy, string Why, bool Live);

    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Server = new(@"\A(?://kor-fs01(?:\.[^/]+)?/|[abd-z]:/|/[abd-z]/)(?<path>.*)\z", Opt);
    private static readonly Regex DrafterWork = new(@"\A(?:.*/)?drafter-work/(?<job>[^/_][^/]*)(?:/(?<rest>.*))?\z", Opt);
    private static readonly Regex Projects = new(@"\A(?:[a-z]\\?\$/)?projects/(?:projects/)?\d\d [^/]+/(?<job>[^/]+)(?:/(?<rest>.*))?\z", Opt);
    private static readonly Regex Named = new(@"\A(?:handoff|package|delivery|deliver)(?:[-_.].*)?\z", Opt);
    private static readonly Regex Version = new(@"\Av\d+(?:[-_.].*)?\z", Opt);
    private static readonly Regex Zipped = new(@"\.(?:zip|7z|tgz|tar|gz)\z", Opt);
    private static readonly Regex JobNumber = new(@"\A\d{5}-\d{2}", Opt);
    private static readonly Regex Cygpath = new(@"\$\(\s*cygpath\s+(?:-\w+\s+)*(?:""(?<p>[^""]*)""|'(?<p>[^']*)'|(?<p>[^\s)]+))\s*\)", Opt);
    private static readonly Regex Pwd = new(@"\$\{PWD\}|\$PWD\b|\$\(pwd\)", RegexOptions.CultureInvariant);
    private static readonly Regex AdminShare = new(@"\A//[^/$]+/[a-z]\$(?:/[^$]*)?\z", Opt);
    private static readonly Regex PlaceText = new(@"drafter-work|kor-fs01|projects(?:[\\/]+projects)?[\\/]+\d\d ", Opt);
    private static readonly Regex ShareSwitch = new(@"\A//(?=[A-Za-z]{1,8}(?::\S*)?\z)", Opt);
    private static readonly Regex PsNoise = new(@"\A-(?:ea|wa|infa|proga|ev|wv|iv|ov|ob|pv|ErrorAction|WarningAction|InformationAction|ProgressAction|\w+Variable|OutBuffer|Credential)\z", Opt);
    private static readonly string[] Narrows = { "-filter", "-include", "-exclude", "/xf", "/xd", "/max", "/min", "/maxage", "/minage", "/lev", "/xo" };

    // ---- what leaves ---------------------------------------------------------------------------------------------------------

    /// <summary>Every package copy in the call that goes to a place packages leave to. Nothing is hashed here.</summary>
    public static IReadOnlyList<Leaving> Find(string tool, string input, string? cwd)
    {
        var found = new List<Leaving>();
        if (tool is not ("Bash" or "PowerShell") || string.IsNullOrWhiteSpace(input)) return found;
        var shell = tool == "PowerShell" ? Shell.PowerShell : Shell.Bash;
        // the walk is slow on a long command: only one that names a place, by itself, in its folder or in a script it runs, is walked
        if (!PlaceText.IsMatch(input) && !(cwd is not null && PlaceText.IsMatch(cwd))
            && !CommandSegments.Of(input, shell, cwd).Any(s => s.Origin != "command" && PlaceText.IsMatch(s.Text))) return found;
        if (shell == Shell.Bash) input = Unroll(Pwd.Replace(Cygpath.Replace(input, m => m.Groups["p"].Value), "."));
        var walk = new CoordinatorRoleGuard.ShellWalk(input, shell, cwd);
        var dirs = new List<string>();   // the folders the command was in: a cd inside ( ) is read as if it stayed
        foreach (var step in walk.Steps())
        {
            if (step.Dir is { } d && !dirs.Contains(d)) dirs.Insert(0, d);
            if (step.Assigned || Copy(step) is not var (to, from, reach) || to is null) continue;
            if (Destination(CoordinatorRoleGuard.Resolve(to, step.Dir) ?? to) is not { } place) continue;
            // moving a package about inside Drafter-work is not sending it
            if (CoordinatorRoleGuard.CopiesOrMoves(step.Program) && step.Program is "mv" or "move" or "move-item" or "mi" && place.Drafter && from.Count > 0
                && from.All(f => Destination(CoordinatorRoleGuard.Resolve(f, step.Dir) ?? f) is { Drafter: true })) continue;
            var sources = from.Select(f => Read(f, step, dirs, reach)).ToList();
            if (!place.Package && !sources.Any(s => s.Looks)) continue;
            var judged = sources.Count == 0 ? new List<Source> { new(null, "the command does not say which folder it copies") } : sources.Select(s => s.Source).ToList();
            var name = place.Name ?? sources.Where(s => s.Looks).Select(s => s.Name).First();
            found.Add(new(to, place.Job, name, judged, step.Segment.Text, tool == "PowerShell"));
        }
        return found;
    }

    /// <summary>How much of a source folder a step copies: with its subfolders, its own files only, a filtered part, or into a zip.</summary>
    private enum Reach { Deep, Top, Part, Zip }

    /// <summary>The destination and sources of a copying step, as written.</summary>
    private static (string? To, List<string> From, Reach Reach)? Copy(CoordinatorRoleGuard.ShellStep step)
    {
        var ps = step.Segment.Shell == Shell.PowerShell;
        var words = step.Rest.Select(w => step.Program is "robocopy" or "xcopy" ? ShareSwitch.Replace(w, "/") : w).ToList();
        if (ps)
        {
            words = words.SelectMany(w => Regex.Match(w, @"\A(?<f>-(?:Path|LiteralPath|Destination|DestinationPath|Dest)):(?<v>.+)\z", Opt) is { Success: true } m
                ? new[] { m.Groups["f"].Value, m.Groups["v"].Value } : new[] { w.TrimEnd(',') }).Where(w => w.Length > 0).ToList();
            for (var i = words.Count - 2; i >= 0; i--) if (PsNoise.IsMatch(words[i])) words.RemoveRange(i, 2);
        }
        string? Flag(params string[] names) => CoordinatorRoleGuard.Named(words, names);
        bool Has(params string[] names) => words.Any(w => names.Contains(w, StringComparer.OrdinalIgnoreCase));
        if (Has("-whatif") || step.Program is "robocopy" or "xcopy" && Has("/l")) return null;   // a rehearsal copies nothing
        switch (step.Program)
        {
            case "netops":
                return words.FirstOrDefault()?.Equals("copy", StringComparison.OrdinalIgnoreCase) == true
                    ? (Flag("--to"), Flag("--from") is { } f ? new() { f } : new(), Reach.Deep) : null;
            case "compress-archive":
            {
                var at = words.FindIndex(w => w.Length > 2 && "-destinationpath".StartsWith(w, StringComparison.OrdinalIgnoreCase));
                var args = CoordinatorRoleGuard.Arguments(words, step.Program);
                var to = at >= 0 ? words.ElementAtOrDefault(at + 1) : args.LastOrDefault();
                return (to, args.Where(a => a != to).ToList(), Reach.Zip);
            }
            case "tar":
            {
                var at = words.FindIndex(w => (w.StartsWith('-') || w == words[0]) && Regex.IsMatch(w, @"\A-?[A-Za-z]*c[A-Za-z]*f\z"));
                if (at < 0) return null;
                var to = words.ElementAtOrDefault(at + 1);
                return (to, words.Skip(at + 2).Where(w => !w.StartsWith('-')).ToList(), Reach.Zip);
            }
        }
        if (!CoordinatorRoleGuard.CopiesOrMoves(step.Program) || step.Program is "ln" or "ren" or "rename" or "rename-item") return null;
        {
            var args = CoordinatorRoleGuard.Arguments(words, step.Program);
            var to = CoordinatorRoleGuard.CopyDestination(step.Program, words, args);
            var narrowed = words.Any(w => Narrows.Contains(w.Split(':')[0], StringComparer.OrdinalIgnoreCase));
            if (step.Program == "robocopy")
                return (to, args.Take(1).ToList(), narrowed || args.Skip(2).Any(a => a is not ("*" or "*.*")) ? Reach.Part : Has("/e", "/s", "/mir") ? Reach.Deep : Reach.Top);
            var deep = step.Program is "mv" or "move" or "move-item" or "mi" || Has("--recursive", "--archive", "/s", "/e")
                || words.Any(w => ps ? w.Length > 1 && "-recurse".StartsWith(w, StringComparison.OrdinalIgnoreCase) : Regex.IsMatch(w, @"\A-[A-Za-z]*[rRa][A-Za-z]*\z"));
            return (to, args.Where(a => a != to).ToList(), narrowed ? Reach.Part : deep ? Reach.Deep : Reach.Top);
        }
    }

    private sealed record Place(bool Drafter, string Job, string? Name, bool Package);

    /// <summary>The place a path is in, or null when packages do not leave to it.</summary>
    private static Place? Destination(string path)
    {
        var p = Regex.Replace(path.Replace("\\$", "$").Replace('\\', '/'), "(?<!\\A)/{2,}", "/").TrimEnd('/');
        while (p.EndsWith("/.", StringComparison.Ordinal)) p = p[..^2];
        if (Server.Match(p) is not { Success: true } on) return null;
        p = on.Groups["path"].Value;
        var drafter = DrafterWork.Match(p);
        var m = drafter.Success ? drafter : Projects.Match(p);
        if (!m.Success) return null;
        var rest = m.Groups["rest"].Value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (rest.Any(r => r.Equals("superseded", StringComparison.OrdinalIgnoreCase)) || rest.FirstOrDefault()?.StartsWith('_') == true) return null;
        var job = m.Groups["job"].Value;
        if (JobNumber.Match(job) is { Success: true } n) job = n.Value;
        var forJim = Array.FindIndex(rest, r => r.Equals("For Jim", StringComparison.OrdinalIgnoreCase));
        var name = rest.FirstOrDefault(r => Named.IsMatch(r))
            ?? (drafter.Success && rest.Length > 0 && Version.IsMatch(rest[0]) ? rest[0] : null)
            ?? (forJim >= 0 && forJim + 1 < rest.Length && Version.IsMatch(rest[forJim + 1]) ? rest[forJim + 1] : null);
        return new(drafter.Success, job, name, name is not null);
    }

    private static (Source Source, bool Looks, string Name) Read(string word, CoordinatorRoleGuard.ShellStep step, List<string> dirs, Reach reach)
    {
        var w = word.Replace('\\', '/');
        var bash = step.Segment.Shell == Shell.Bash;
        // the folder's files: x/*, and *.* where that means every file
        var all = Leaf(w) == "*" || !bash && Leaf(w) == "*.*";
        if (all) w = w.Contains('/') ? w[..w.LastIndexOf('/')] : ".";
        var glob = !all && w.IndexOfAny(new[] { '*', '?', '[' }) >= 0;
        // the folder it is in now, else one the command was in before
        w = w.Replace("/$/", "$/");   // E\$ of a bash "..." string
        if (w.Length > 1) w = w.TrimEnd('/');
        var full = AdminShare.IsMatch(w) || w.StartsWith("//", StringComparison.Ordinal) && !CoordinatorRoleGuard.ShellState.HasVariable(w) ? w
            :(w == "." ? new[] { step.Dir } : new[] { step.Dir }.Concat(dirs)).Select(d => CoordinatorRoleGuard.Resolve(w, d)).FirstOrDefault(p => p is not null && Path.Exists(p))
            ?? CoordinatorRoleGuard.Resolve(w, step.Dir);
        var name = PackageName(full ?? w);
        var looks = name is not null;
        name ??= Leaf(full ?? w);
        (Source, bool, string) Answer(string? folder, string? fault) => (new(folder, fault), looks, name);
        if (step.Program == "netops") return Answer(null, "it is copied from another machine's side, so its files cannot be hashed here");
        if (reach == Reach.Zip || Zipped.IsMatch(w)) return Answer(null, "a zip cannot be matched with a pass: copy the gated folder itself");
        if (full is null) return Answer(null, $"the source ({Clip(word, 80)}) cannot be read from the command");
        if (OnServer(full)) return Answer(null, $"{Clip(full, 160)} is on a server, too slow to hash here: copy the gated folder from this PC");
        if (glob || !Directory.Exists(full))
            return Answer(null, glob || File.Exists(full) ? $"only some files are copied ({Clip(Leaf(word), 60)}): a pass covers a whole folder" : $"{full} is not there to check");
        if (reach != Reach.Deep || all && bash)
            // bash's * leaves out names that start with a dot
            try { if (reach == Reach.Part || reach == Reach.Top && Directory.EnumerateDirectories(full).Any() || all && bash && Directory.EnumerateFileSystemEntries(full, ".*").Any()) return Answer(null, $"only some files are copied (subfolders, a filter or names that start with a dot leave part of {full} behind): a pass covers a whole folder"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Answer(null, $"{full} cannot be read"); }
        return Answer(full, null);
    }

    /// <summary>The package folder in a source path: the nearest segment called handoff, package or delivery, or a vN under a place.</summary>
    private static string? PackageName(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.LastOrDefault(p => Named.IsMatch(p)) ?? Destination(path)?.Name;
    }

    private static bool OnServer(string path)
    {
        if (path.StartsWith("//", StringComparison.Ordinal)) return true;
        try { return path.Length > 1 && path[1] == ':' && new DriveInfo(path[..1]).DriveType == DriveType.Network; }
        catch (ArgumentException) { return false; }
    }

    private static string Leaf(string p) => p.Replace('\\', '/').TrimEnd('/').Split('/')[^1];

    /// <summary>A bash for loop over written-out words, as its body once per word with the variable set: the walk then reads
    /// D1 and D2 of `for D in "$D1" "$D2"`. A loop over a command's output, or over more than 12 words, is left as it is.</summary>
    internal static string Unroll(string input)
    {
        for (var pass = 0; pass < 6; pass++)
        {
            var neutral = ShellText.Neutralise(input, Shell.Bash).Neutral;
            // the last loop first, so an inner one is done before the loop around it
            var loop = Regex.Matches(neutral, @"(?<![\w$-])for\s+(?<n>[A-Za-z_]\w*)\s+in\s+(?<w>[^;\n]+?)\s*[;\n]\s*do\b", RegexOptions.CultureInvariant)
                .Reverse().FirstOrDefault(l => !input.Substring(l.Groups["w"].Index, l.Groups["w"].Length).Contains("$(") && !l.Groups["w"].Value.Contains('`'));
            if (loop is null) return input;
            var from = loop.Index + loop.Length;
            int end = -1, open = 1;
            foreach (Match t in Regex.Matches(neutral[from..], @"(?<=(?:\A|[;\n&|{(])\s*|\bdo\s+)(?:for|while|until)\b|(?<=[;\n&|})]\s*)done\b", RegexOptions.CultureInvariant))
                if (t.Value != "done") open++;
                else if (--open == 0) { end = from + t.Index; break; }
            if (end < 0) return input;
            var words = CommandSegments.Words(input.Substring(loop.Groups["w"].Index, loop.Groups["w"].Length));
            if (words.Count is 0 or > 12 || words.Any(w => w.Contains('"')) || input.Length > 100_000) return input;
            var body = input[from..end];
            input = input[..loop.Index] + string.Concat(words.Select(w => $"{loop.Groups["n"].Value}=\"{w}\"\n{body}\n")) + input[(end + 4)..];
        }
        return input;
    }

    // ---- has it passed -------------------------------------------------------------------------------------------------------

    /// <summary>KOR.Drafter HandoffGate.Manifest's sha: every file, "hash path\n" in ordinal order of path, hashed again. Null when
    /// the time runs out.</summary>
    public static string? ManifestSha(string folder, TimeSpan limit)
    {
        if (limit <= TimeSpan.Zero) return null;
        using var stop = new CancellationTokenSource(limit);
        var work = Task.Run(() =>
        {
            var files = new List<(string Rel, string Full)>();
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                stop.Token.ThrowIfCancellationRequested();
                files.Add((Path.GetRelativePath(folder, f).Replace('\\', '/'), f));
            }
            if (files.Count == 0) throw new IOException($"{folder} holds no file");
            files.Sort((a, b) => string.CompareOrdinal(a.Rel, b.Rel));
            var lines = new string[files.Count];
            Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stop.Token }, i =>
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var s = new FileStream(files[i].Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                var buffer = new byte[1 << 20];
                for (int n; (n = s.Read(buffer)) > 0; stop.Token.ThrowIfCancellationRequested()) hash.AppendData(buffer, 0, n);
                lines[i] = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() + " " + files[i].Rel + "\n";
            });
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines)))).ToLowerInvariant();
        });
        // the wait has its own limit: a share that stops answering does not hold the call
        try { return work.Wait(limit + TimeSpan.FromMilliseconds(250)) ? work.Result : null; }
        catch (AggregateException e) when (e.Flatten().InnerExceptions.All(x => x is OperationCanceledException)) { return null; }
        catch (AggregateException e) { throw e.Flatten().InnerExceptions.First(x => x is not OperationCanceledException); }
    }

    /// <summary>What brain.Event holds for this sha (null = only the switch is asked for).</summary>
    public static StoreAnswer Ask(BrainDb db, string? sha, string? folder)
    {
        using var c = db.Command("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM brain.Event WHERE Module=@m AND Kind=@k AND Outcome=@live AND LEFT(Ref, LEN(@liveRef + N'.') - 1)=@liveRef) THEN 1 ELSE 0 END,
                   CASE WHEN @ref IS NOT NULL AND EXISTS (SELECT 1 FROM brain.Event WHERE Module=@m AND Kind=@k AND Outcome=@pass AND Ref=@ref) THEN 1 ELSE 0 END,
                   CASE WHEN @folder IS NOT NULL AND EXISTS (SELECT 1 FROM brain.Event WHERE Module=@m AND Kind=@k AND Outcome=@pass AND LEFT(Ref, LEN(@passRef + N'.') - 1)=@passRef
                             AND CHARINDEX(N'; folder=' + @folder + NCHAR(10), REPLACE(Detail, NCHAR(13), N'') + NCHAR(10)) > 0) THEN 1 ELSE 0 END
            """, 3);
        void Add(string name, string? value) => c.Parameters.Add(name, SqlDbType.NVarChar, 400).Value = (object?)value ?? DBNull.Value;
        Add("@m", PassModule); Add("@k", PassKind); Add("@pass", PassOutcome); Add("@live", LiveOutcome); Add("@passRef", PassRef); Add("@liveRef", LiveRef);
        Add("@ref", sha is null ? null : PassRef + sha);
        Add("@folder", folder?.Replace('/', '\\'));
        using var r = c.ExecuteReader();
        r.Read();
        return new(r.GetInt32(0) == 1, r.GetInt32(1) == 1, r.GetInt32(2) == 1);
    }

    /// <summary>Why this copy may not go, or null. A database that cannot be read refuses: a package can wait. The limit is for
    /// the hashing of every folder in the copy together.</summary>
    public static Refusal? Judge(Leaving copy, Func<string?, string?, StoreAnswer> ask, TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        foreach (var s in copy.Sources)
        {
            string? sha = null, why = s.Fault;
            if (why is null)
                try
                {
                    sha = ManifestSha(s.Folder!, until - DateTime.UtcNow);
                    if (sha is null) why = $"{s.Folder} could not be hashed in {limit.TotalSeconds:0.#} s, so its pass cannot be looked up here";
                }
                catch (Exception e) { why = $"{s.Folder} cannot be read ({e.Message})"; }
            StoreAnswer a;
            try { a = ask(sha, s.Folder); }
            catch (Exception e) { return new(copy, $"the database that holds the passes could not be read ({Clip(e.Message, 120)}); wait and try again", true); }
            if (sha is not null && a.Passed) continue;
            return new(copy, why ?? (a.PassedBefore ? $"files in {s.Folder} changed since its gate pass" : $"{s.Folder} has no gate pass"), a.Live);
        }
        return null;
    }

    /// <summary>The lift: Ian's own typed line for this job and package, in this session, within <see cref="Window"/>.</summary>
    public static string Phrase(Leaving c) => "^" + Regex.Escape(Approval) + @"[ \t]+" + Regex.Escape(c.Job) + @"[ \t]+" + Regex.Escape(c.Package) + @"(?:[ \t]|\r?$)";

    public static bool Approved(Leaving copy, string? session, DateTimeOffset now, BrainDb? db = null, string? transcript = null,
        string? cacheDir = null, Action<Exception>? log = null)
    {
        if (!SessionRoles.ValidSession(session) || session == "unknown") return false;
        try { return ApprovalStore.Find(Phrase(copy), now - Window, session, db, now, session, transcript, cacheDir) is not null; }
        catch (Exception e)
        {
            log?.Invoke(new InvalidOperationException($"{Approval} {copy.Job} {copy.Package} unreadable from brain.Event; not lifted", e));
            return false;
        }
    }

    public static string Says(Refusal r)
    {
        var folder = r.Copy.Sources.Select(s => s.Folder).FirstOrDefault(f => f is not null);
        var kinds = folder is null ? Kinds : HoldsSafe(folder) ? new[] { "safe" } : Kinds.Where(k => k != "safe").ToArray();
        var takeoff = CurrentTakeoff(DrafterRepo);
        return $"{RuleName}: {r.Why}. The copy to {r.Copy.Destination} waits. Gate the whole folder, then copy it unchanged" +
               $"{(kinds.Length > 1 ? ", with the line for its kind" : "")} (put your own path where a name is in CAPITALS" +
               $"{(takeoff is null ? "; the current takeoff build could not be read from KOR.Drafter's PINS.csv, so TAKEOFF.exe is that too" : "")}):\n" +
               string.Concat(kinds.Select(k => GateCommand(takeoff ?? "TAKEOFF.exe", r.Copy, folder, k) + "\n")) +
               "It needs a look by another session, a Codex response naming the manifest, and a run record with no failed gate.\n" +
               $"Only Ian can let it go without a pass, by typing as its own line in this session: {Approval} {r.Copy.Job} {r.Copy.Package} ({Window.TotalHours:0} h).";
    }

    /// <summary>The gate's own kinds (KOR.Drafter HandoffGateVerb; PackageCopyGuardTests.TheGatesParserTakesEachPrintedLine reads them there).</summary>
    public static readonly string[] Kinds = { "safe", "drafter-set", "peer-review" };
    private const string DrafterRepo = @"C:\VIsual Studio Projects\KOR.Drafter";

    /// <summary>The gate's command for one kind, whole: every argument the gate asks for, runnable in the shell the copy was made in.</summary>
    internal static string GateCommand(string takeoff, Leaving copy, string? folder, string kind) =>
        $"{(copy.PowerShell ? "& " : "")}\"{takeoff}\" handoff-gate check --job \"{copy.Job}\" --dir \"{(folder ?? "FOLDER").Replace('\\', '/')}\" --kind {kind}" +
        $"{(kind == "drafter-set" ? " --set \"DRAWING-SET.pdf\"" : "")} --run-record \"RUN-RECORD.json\"";

    /// <summary>KOR.Drafter's one takeoff build: the row of its PINS.csv whose use is CURRENT (as its virtual_drafter.py finds it);
    /// null when there is not exactly one.</summary>
    internal static string? CurrentTakeoff(string drafter)
    {
        try
        {
            var current = File.ReadLines(Path.Combine(drafter, "tools", "takeoff-pins", "PINS.csv")).Select(l => l.Split(',')).Where(c => c.Length == 5 && c[4].Trim() == "CURRENT").ToList();
            return current.Count == 1 ? $"{drafter}/{current[0][0]}/takeoff.exe".Replace('\\', '/') : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A SAFE package: a SAFE model (.f2k or .FDB) somewhere in it. For the refusal's words only.</summary>
    private static bool HoldsSafe(string folder)
    {
        try
        {
            return new[] { "*.f2k", "*.fdb" }.Any(p => Directory.EnumerateFiles(folder, p, SearchOption.AllDirectories).Any());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..(n - 3)] + "...";
}

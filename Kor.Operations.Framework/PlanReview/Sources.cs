using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// WHAT A JOB NEEDS READ, and how far that is (item 2 of the build plan; Ian, 1 Jan 2027: "No file changes until each one is read, or skipped with a reason you can see"). The session names its sources
/// in the job's list file, under a line "Sources:"; kor counts what is in them (<see cref="Count"/>): the pages of a PDF, the files of a folder, a long text in parts, a picture, a record or board row,
/// which it prints into a file to be opened. Read is what <see cref="WhatWasRead"/> shows; skipped is a line "skip: &lt;thing&gt; - &lt;reason&gt;". Kept as sources-&lt;session&gt;.json.
/// READ ONCE: a thing is known by its content, so a second job does not ask for it again. What another session read and nobody changed is put into the print, and opening that counts for it.
/// DOES NOT COVER: whether what was read was understood (item 3); a source nobody named; a file that came into a named folder after the count; a repo inside a named folder of another;
/// what somebody else changes in a file this session has changed before (the Edit tool itself stops at that).
/// SAME-CLASS MISS: a drawing opened again from the print: its words came back, its lines did not (the count says how many came that way).
/// </summary>
public static class Sources
{
    public enum Kind { Text, Pdf, Picture, Closed }

    /// <param name="From">its first line, or its page.</param>
    /// <param name="Print">the lines of the print its kept words stand in; 0 = none.</param>
    /// <param name="Printed">the hash of those lines.</param>
    public sealed record Thing(string Name, string Hash, int From = 0, int To = 0, int Print = 0, int PrintTo = 0, string? Printed = null, string? Skip = null);

    /// <param name="Size">with <paramref name="Ticks"/>: how the file stood when it was counted.</param>
    /// <param name="Some">only some pages of it were named.</param>
    public sealed record Item(string Name, string Path, Kind Kind, long Size, long Ticks, List<Thing> Things, bool Some = false);

    /// <param name="Of">the list they belong to, by its text.</param>
    /// <param name="At">when they were counted: what was seen of an earlier count says nothing of this one.</param>
    public sealed record Kept(string Of, DateTimeOffset At, List<string> Named, List<Item> Items);

    /// <summary>How far it is: <paramref name="Left"/> null = all read or skipped.</summary>
    public sealed record Stand(int Read, int Skipped, int All, int FromPrint, string? Left, DateTimeOffset At)
    {
        public override string ToString() => $"read {Read} of {All}, skipped {Skipped}" + (FromPrint > 0 ? $" ({FromPrint} from the words kept of an earlier reading)" : "");
    }

    /// <summary>One Read call holds a part of this size whole.</summary>
    private const int PartLines = 1000, PartLength = 20_000;
    /// <summary>A line longer than this (pictures written as text, mostly) the Read tool gives up on, and it cannot be cut.</summary>
    private const int LongestLine = 50_000;
    private static readonly TimeSpan GitTime = TimeSpan.FromSeconds(10), Rx = TimeSpan.FromSeconds(1);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static string FileOf(string session) => SessionFile.Path_("sources", session);
    internal static string PrintOf(string session) => Path.GetFullPath(Path.ChangeExtension(SessionFile.Path_("print", session), ".md"));   // as the Read tool names it

    // ---- what the list file says ------------------------------------------------------------------------------------------------------

    /// <summary>The list file in its parts: the lines he gets, the sources named (null = no line "Sources:"), and what is skipped.</summary>
    internal static (string List, List<string>? Named, List<string> Skips) Parts(string text)
    {
        // the marks markdown puts around a whole line go; any other * or _ is the source's own (**/*.cs, __init__.py)
        static string Bare(string line)
        {
            line = Regex.Replace(line.Trim(), @"\A(?:[-*•+]|\d+[.)])\s+", "", I, Rx);
            return Regex.IsMatch(line, @"\A([-*_])\1{2,}\z", I, Rx) ? "" : Regex.Replace(line, @"\A(\*\*|__)(?![\s/\\])((?:(?!\1).)+)(?<!\s)\1\z", "$2", I, Rx);
        }
        var lines = text.Split('\n');
        var heads = lines.Select(l => Regex.Match(Bare(l), @"\A[\s#]*(?<mark>[*_]*)sources(?<closed>[*_]*)\s*:(?<after>.*)\z", I, Rx)).ToList();
        var at = heads.FindIndex(h => h.Success);
        if (at < 0) return (text, null, []);
        var (opened, after) = (heads[at].Groups["mark"].Value, heads[at].Groups["after"].Value);
        if (opened.Length > 0 && heads[at].Groups["closed"].Length == 0 && after.StartsWith(opened, StringComparison.Ordinal)) after = after[opened.Length..];   // **Sources:** closes after the colon
        var said = lines.Skip(at + 1).Prepend(after).Select(l => Bare(l).Replace("`", "").Trim()).Where(l => l.Length > 0).ToList();
        bool Skips(string l) => Regex.IsMatch(l, @"\Askip(?:ped)?\s*:", I, Rx);
        return (string.Join('\n', lines.Take(at)).TrimEnd(), said.Where(l => !Skips(l)).ToList(), said.Where(Skips).Select(l => l[(l.IndexOf(':') + 1)..].Trim()).ToList());
    }

    // ---- counting ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What a record (#) or a board row says; null = there is none. Tests give their own.</summary>
    internal sealed record Books(Func<int, string?> Record, Func<int, string?> Row);

    /// <summary>A source that cannot be counted, by its name.</summary>
    private sealed class NotThere(string why) : Exception(why);

    private static List<Item> Count(string source, string folder, Books books, Print print)
    {
        if (Regex.Match(source, @"\A(?:(?:record\s*)?#\s*|record\s+)(\d{1,9})\b", I, Rx) is { Success: true } r) return [Printed("record #" + r.Groups[1].Value, books.Record(int.Parse(r.Groups[1].Value)))];
        if (Regex.Match(source, @"\A(?:board\s+)?row\s*#?\s*(\d{1,9})\b", I, Rx) is { Success: true } b) return [Printed("row " + b.Groups[1].Value, books.Row(int.Parse(b.Groups[1].Value)))];
        Item Printed(string name, string? says) => says is null ? throw new NotThere($"there is no {name}") : print.Add(name, says);

        // what stands after " - " may say what it is for; a file may have that in its name, so the longest that is there is meant
        foreach (var said in Shorter(source))
        {
            var (name, from, to) = Regex.Match(said, @"\A(.+?),?\s+(?:pages?|pp?\.?)\s*(\d{1,5})(?:\s*(?:-|–|to)\s*(\d{1,5}))?\z", I, Rx) is { Success: true } m && !Path.Exists(Full(said, folder))
                ? (m.Groups[1].Value, int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : int.Parse(m.Groups[2].Value)) : (said, 0, 0);
            var full = Full(name, folder);
            var star = name.IndexOfAny(['*', '?']);
            if (star < 0 && File.Exists(full))
            {
                var item = CountFile(name, full);
                if (item.Things.Count == 0) throw new NotThere($"{name} is empty");
                if (from == 0) return [item];
                if (item.Kind != Kind.Pdf || from < 1 || to > item.Things.Count || to < from) throw new NotThere($"{name} has no pages {from} to {to}" + (item.Kind == Kind.Pdf ? $": it has {item.Things.Count}" : ""));
                return [item with { Some = true, Things = item.Things.Where(t => t.From >= from && t.From <= to).ToList() }];
            }
            var root = star < 0 ? full : Full(name[..(name.LastIndexOfAny(['/', '\\'], star) + 1)] is { Length: > 0 } above ? above : ".", folder);
            if (from > 0 || !Directory.Exists(root)) continue;
            var pattern = star < 0 ? null : new Regex(@"\A" + Regex.Escape(name[(name.LastIndexOfAny(['/', '\\'], star) + 1)..].Replace('\\', '/')).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]") + @"\z", I, Rx);
            var files = FilesIn(root).Where(f => pattern?.IsMatch(f) != false).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var under = (star < 0 ? name : name[..(name.LastIndexOfAny(['/', '\\'], star) + 1)]).Replace('\\', '/').TrimEnd('/');
            under = under is "" or "." ? "" : under + "/";
            var items = files.AsParallel().AsOrdered().Select(f => CountFile(under + f, Path.Combine(root, f))).Where(i => i.Things.Count > 0).ToList();   // an empty file holds nothing to read
            return items.Count > 0 ? items : throw new NotThere($"{name} holds no file to read");
        }
        throw new NotThere($"{source} is not there");
    }

    private static IEnumerable<string> Shorter(string said)
    {
        for (var end = said.Length; end > 0; end = said.LastIndexOf(" - ", end - 1, StringComparison.Ordinal)) yield return said[..end].Trim().Trim('"', '\'');
    }

    private static string Full(string name, string folder)
    {
        name = Regex.Replace(name, @"\A/([a-z])/", m => m.Groups[1].Value.ToUpperInvariant() + ":/", I, Rx);
        try { return Path.GetFullPath(name.Replace('*', '_').Replace('?', '_'), folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return folder + "\\?"; }   // no name a file can have
    }

    /// <summary>The files in a folder as it stands, by their path in it: what git ignores is left out, unless the folder itself is ignored, which was named.</summary>
    private static IEnumerable<string> FilesIn(string root)
    {
        if (BashGuard.GitRoot(root) is { } top && (Path.GetRelativePath(top, root) == "." || WriteLock.Ignored(top, [Path.GetRelativePath(top, root).Replace('\\', '/')]) is { Count: 0 }))
        {
            var said = Git.Exec(root, GitTime, "-c", "core.quotepath=off", "ls-files", "-co", "--exclude-standard", "-z", "--", ".");
            if (!said.Ok) throw new IOException("git could not say what is in it");
            return said.Stdout!.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().Where(f => File.Exists(Path.Combine(root, f)));
        }
        // one it may not open stops the count: it would be short, and nobody would know
        return Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false }).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'));
    }

    /// <summary>One file, as it is now.</summary>
    internal static Item CountFile(string name, string path)
    {
        try
        {
            var file = new FileInfo(path);
            var (size, ticks) = (file.Length, file.LastWriteTimeUtc.Ticks);
            var head = new byte[Math.Min(size, 8192)];
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) f.ReadExactly(head);
            Item As(Kind kind, IEnumerable<Thing> things) => new(name, path, kind, size, ticks, things.ToList());
            if (head.AsSpan().IndexOf("%PDF-"u8) >= 0) return As(Kind.Pdf, PdfPages.Hashes(path).Select((h, i) => new Thing($"page {i + 1} of {name}", h, i + 1, i + 1)));
            var picture = Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";
            if (picture || head.Contains((byte)0) && !(head is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..]))
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return As(picture ? Kind.Picture : Kind.Closed, [new(name, Convert.ToHexString(SHA256.HashData(f))[..32])]);
            var lines = TextOf(path);
            if (lines.Any(l => l.Length > LongestLine)) return As(Kind.Closed, [new(name, HashOf(lines, 1, lines.Length))]);
            var parts = PartsOf(lines).ToList();
            return As(Kind.Text, parts.Select(p => new Thing(parts.Count == 1 ? name : $"lines {p.From}-{p.To} of {name}", HashOf(lines, p.From, p.To), p.From, p.To)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException($"{name}: {e.Message}", e); }
    }

    /// <summary>A file's lines as the Read tool numbers them, without what ends them.</summary>
    private static string[] TextOf(string path)
    {
        using var f = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
        var lines = f.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    private static IEnumerable<(int From, int To)> PartsOf(string[] lines)
    {
        for (int from = 0, at = 0, length = 0; at < lines.Length; at++)
        {
            length += lines[at].Length + 1;
            if (at + 1 < lines.Length && at + 1 - from < PartLines && length + lines[at + 1].Length < PartLength) continue;
            yield return (from + 1, at + 1);
            (from, length) = (at + 1, 0);
        }
    }

    private static string HashOf(string[] lines, int from, int to) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines[(from - 1)..to]))))[..32];

    // ---- kor's own print --------------------------------------------------------------------------------------------------------------

    /// <summary>One file a session, to be opened with the Read tool like any other: its records and board rows, and what earlier sessions read of its sources and nobody changed.</summary>
    private sealed class Print(string path)
    {
        private readonly List<string> _lines = [];

        private (int From, int To) Put(string head, IEnumerable<string> says)
        {
            var from = _lines.Count + 1;
            _lines.Add("== " + head);
            _lines.AddRange(says);
            return (from, _lines.Count);
        }

        private readonly Dictionary<string, Item> _added = [];   // named twice is printed once

        internal Item Add(string name, string says)
        {
            if (_added.TryGetValue(name, out var item)) return item;
            var (from, to) = Put(name, says.ReplaceLineEndings("\n").Split('\n'));
            return _added[name] = new(name, path, Kind.Text, 0, 0, [new(name, HashOf([.. _lines], from, to), from, to)]);
        }

        internal Thing Again(Thing thing, (DateTimeOffset At, string Session) by, IEnumerable<string> says)
        {
            var (from, to) = Put($"{thing.Name}, read by session {by.Session[..Math.Min(8, by.Session.Length)]} on {by.At.ToLocalTime():d MMM HH:mm} and not changed since", says);
            return thing with { Print = from, PrintTo = to, Printed = HashOf([.. _lines], from, to) };
        }

        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (_lines.Count == 0) { File.Delete(path); return; }
            var temp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, string.Join('\n', _lines) + "\n");
            File.Move(temp, path, overwrite: true);   // never half there
        }
    }

    // ---- what happens to them ---------------------------------------------------------------------------------------------------------

    /// <summary>Counts what the list file names and keeps it. <paramref name="goesOn"/>: the same list again, so what it counted stands and only what is new is added.
    /// Gives what is wrong, by name, or null.</summary>
    internal static string? Put(string session, string list, List<string>? named, List<string> skips, bool goesOn, string folder, Books books, DateTimeOffset at = default)
    {
        if (named is null) return "no line \"Sources:\" under the list. Name below it, one a line, every file, folder (or folder/*.cs), PDF (or x.pdf pages 1-12), record (#123) and board row (row 123) this job needs, or none";
        named = named.Where(n => !n.Equals("none", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Kept? held = null;
        try { if (goesOn) held = Of(session, list); } catch (IOException) { }   // it cannot be read: counted again
        if (held?.Named.Except(named, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } gone) return $"\"{gone}\" was named and is not there now: a source is not taken out, it is skipped with a reason (skip: <thing> - <reason>)";

        var korsPrint = PrintOf(session);
        var (print, faults, items) = (new Print(korsPrint), new List<string>(), new List<Item>());
        var old = held?.Items.Where(i => i.Path != korsPrint).ToList() ?? [];   // the print is made anew each time, and so is what stands in it
        foreach (var source in named)
            try { if (held?.Named.Contains(source, StringComparer.OrdinalIgnoreCase) != true || Regex.IsMatch(source, @"\A(?:#|record\b|(?:board\s+)?row\s*#?\s*\d)", I, Rx)) items.AddRange(Count(source, folder, books, print)); }
            catch (Exception e) when (e is NotThere or IOException or UnauthorizedAccessException or AggregateException) { faults.Add((e is AggregateException { InnerException: { } inner } ? inner : e).Message); }
        if (faults.Count > 0) return "not counted: " + string.Join("; ", faults);

        items = old.Concat(items).GroupBy(i => i.Path == korsPrint ? i.Name : i.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.Count() == 1 ? g.First() : g.First() with { Some = g.All(i => i.Some), Things = g.SelectMany(i => i.Things).DistinctBy(t => (t.From, t.To)).OrderBy(t => t.From).ToList() }).ToList();
        items = items.Select(i => i with { Things = i.Things.Select(t => t with { Skip = null, Print = 0, PrintTo = 0, Printed = null }).ToList() }).ToList();
        foreach (var skip in skips) if (Skipped(items, skip, folder) is { } wrong) return wrong;
        print.Save();
        void Keep() => SessionFile.Write(FileOf(session), new Kept(BoardReview.TextSha(list), at, named, items));
        Keep();
        Now(session, list, null);   // the whole transcript is looked through here, once, and not in the middle of a call
        ReadBefore(session, items, print);
        print.Save();
        Keep();
        foreach (var (kind, days) in new[] { ("sources", 30), ("print", 30), ("read", 60) })
            foreach (var file in SessionFile.All(kind, "", "").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-days))) File.Delete(file);
        return null;
    }

    /// <summary>A line "skip: thing - reason": puts the reason on the one thing it names, or says what is wrong with it.</summary>
    private static string? Skipped(List<Item> items, string said, string folder)
    {
        foreach (var name in Shorter(said))
        {
            var reason = said[Math.Min(said.Length, said.IndexOf(name, StringComparison.Ordinal) + name.Length)..].Trim(' ', '"', '\'', '-');
            var called = Regex.Replace(Regex.Replace(name, @"\A#(?=\d+\z)", "record #", I, Rx), @"\A(?:board\s+)?row\s*#?\s*(?=\d+\z)", "row ", I, Rx).Replace('\\', '/');
            if (!Path.Exists(Full(name, folder)))   // sessions say "x.pdf page 12" as often as "page 12 of x.pdf"
                called = Regex.Replace(Regex.Replace(called, @"\A(.+?),?\s+(?:pages?|pp?\.?)\s*(\d+)(?:\s*-\s*\2)?\z", "page $2 of $1", I, Rx), @"\A(.+?),?\s+lines?\s+(\d+-\d+)\z", "lines $2 of $1", I, Rx);
            bool Is(string a) => a.Equals(called, StringComparison.OrdinalIgnoreCase);
            var page = Regex.Match(called, @"\A(page \d+|lines \d+-\d+) of (.+)\z", I, Rx);
            var file = page.Success ? page.Groups[2].Value : name;
            var hits = items.Where(i => i.Things.Any(t => Is(t.Name.Replace('\\', '/')))).ToList();
            if (hits.Count == 0) hits = items.Where(i => i.Path.Equals(Full(file, folder), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(i.Name).Equals(file, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0 && !page.Success && File.Exists(Full(name, folder))) { hits = [CountFile(name, Full(name, folder))]; items.AddRange(hits); }   // one that is about to change and nobody named
            if (hits.Count == 0) continue;
            if (hits.Count > 1) return $"skip: {hits.Count} sources are called {name}; give its path";
            if (Py.Split(reason).Length < 3) return $"skip: {name} has no reason after \" - \" (at least three words: he sees it)";
            var things = hits[0].Things;
            var which = page.Success ? things.FindAll(t => t.Name.StartsWith(page.Groups[1].Value + " ", StringComparison.OrdinalIgnoreCase)) : [.. things];
            if (which.Count == 0) return $"skip: {file} has no {page.Groups[1].Value}";
            if (hits[0].Kind == Kind.Pdf && !page.Success && things.Count > 1) return $"skip: {name} has {things.Count} pages to read; name each page you skip (page 3 of {name})";
            foreach (var t in which) things[things.IndexOf(t)] = t with { Skip = reason };
            return null;
        }
        return $"skip: nothing that is counted is called \"{said}\". One thing a line, by its name in the count, as in: skip: {items.SelectMany(i => i.Things).LastOrDefault()?.Name ?? "docs/a.md"} - <reason>";
    }

    /// <summary>What another session read and nobody changed since goes into the print, in words; a picture, and a page without words, is opened itself.</summary>
    private static void ReadBefore(string session, List<Item> items, Print print)
    {
        var (own, others) = (WhatWasRead.Of(session).Seen, WhatWasRead.ByOthers(session));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var korsPrint = PrintOf(session);
        foreach (var item in items.Where(i => i.Kind is Kind.Text or Kind.Pdf && i.Path != korsPrint))
        {
            var known = item.Things.Where(t => t.Skip is null && !own.ContainsKey(t.Hash) && others.ContainsKey(t.Hash)).ToList();
            if (known.Count == 0) continue;
            string[] lines = [];
            Dictionary<int, List<string>> words = [];
            try
            {
                if (item.Kind == Kind.Text) lines = TextOf(item.Path);
                else words = PdfPages.Words(item.Path, known.Select(t => t.From), TimeSpan.FromSeconds(20) - clock.Elapsed);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }   // then the source itself is opened
            foreach (var t in known)
                if (item.Kind == Kind.Text ? t.To <= lines.Length && HashOf(lines, t.From, t.To) == t.Hash : words.ContainsKey(t.From))
                    item.Things[item.Things.IndexOf(t)] = print.Again(t, others[t.Hash], item.Kind == Kind.Text ? lines[(t.From - 1)..t.To] : words[t.From]);
        }
    }

    private static Kept Of(string session, string list) =>
        SessionFile.Read<Kept>(FileOf(session)) is { Items: not null, Named: not null } kept && kept.Of == BoardReview.TextSha(list) ? kept : throw new IOException("the count of this list's sources is gone");

    /// <summary>How far the session is with them now. Throws <see cref="IOException"/> when the count cannot be read.</summary>
    internal static Stand Now(string session, string list, string? transcript)
    {
        var kept = Of(session, list);
        var (changed, korsPrint) = (false, PrintOf(session));
        HashSet<string> read = [], print = [];
        WhatWasRead.Use(session, transcript, came =>
        {
            var before = came.Seen.Count;
            var byPath = came.Came.ToLookup(c => c.Path, StringComparer.OrdinalIgnoreCase);
            var printed = new Lazy<(string[] Lines, bool[] Came)>(() => byPath.Contains(korsPrint) && File.Exists(korsPrint) && TextOf(korsPrint) is var lines ? (lines, WhatWasRead.Lines(lines, byPath[korsPrint])) : ([], []));
            // what stands there is still what kor printed, and all of it came back
            bool InPrint(int from, int to, string? hash) => from > 0 && printed.Value.Lines.Length >= to && HashOf(printed.Value.Lines, from, to) == hash && Enumerable.Range(from - 1, to - from + 1).All(i => printed.Value.Came[i]);
            for (var i = 0; i < kept.Items.Count; i++)
            {
                var item = kept.Items[i];
                var ofKor = item.Path == korsPrint;
                if (item.Things.All(t => t.Skip is not null)) continue;   // it need not even be there
                if (!ofKor && !came.Mine.Contains(item.Path.ToLowerInvariant()) && (byPath.Contains(item.Path) || item.Things.Any(t => came.Seen.ContainsKey(t.Hash))) && Recount(item) is { } anew) { kept.Items[i] = item = anew; changed = true; }
                if (!ofKor) See(item, byPath, came);
                foreach (var t in item.Things.Where(t => !came.Seen.ContainsKey(t.Hash)))
                    if (ofKor ? InPrint(t.From, t.To, t.Hash) : InPrint(t.Print, t.PrintTo, t.Printed)) came.Seen[t.Hash] = new(DateTimeOffset.UtcNow, korsPrint, Print: !ofKor);
                foreach (var t in item.Things) if (came.Seen.TryGetValue(t.Hash, out var seen)) { read.Add(t.Hash); if (seen.Print) print.Add(t.Hash); }
            }
            return came.Seen.Count > before;
        });
        if (changed) SessionFile.Change<Kept>(FileOf(session), held => held?.At == kept.At ? kept : null);
        var all = kept.Items.SelectMany(i => i.Things).ToList();
        var left = all.Where(t => t.Skip is null && !read.Contains(t.Hash)).ToList();
        return new(all.Count(t => t.Skip is null && read.Contains(t.Hash)), all.Count(t => t.Skip is not null), all.Count, all.Count(t => t.Skip is null && print.Contains(t.Hash)),
            left.Count == 0 ? null : string.Join(", ", left.Take(6).Select(t => t.Name)) + (left.Count > 6 ? $" and {left.Count - 6} more" : ""), kept.At);
    }

    /// <summary>The file counted anew when it is not as it was; null = it is. What is skipped stays skipped.</summary>
    private static Item? Recount(Item item)
    {
        var file = new FileInfo(item.Path);
        if (file.Exists && file.Length == item.Size && file.LastWriteTimeUtc.Ticks == item.Ticks) return null;
        if (!file.Exists) return Gone(item, -1, 0);
        var now = CountFile(item.Name, item.Path);
        if (now.Things.Count == 0) return Gone(item, now.Size, now.Ticks);   // somebody is writing it: empty is not read
        var some = item.Some && now.Kind == Kind.Pdf ? item.Things.Select(t => t.From).ToHashSet() : null;
        return now with { Some = some is not null, Things = now.Things.Where(t => some?.Contains(t.From) != false).Select(t => t with { Skip = item.Things.FirstOrDefault(o => o.Name == t.Name)?.Skip }).ToList() };
    }

    /// <summary>Nothing to read there now: what was asked for stays asked for.</summary>
    private static Item Gone(Item item, long size, long ticks) => item with { Size = size, Ticks = ticks, Things = item.Things.Select(t => t with { Hash = "gone " + t.Name }).ToList() };

    /// <summary>Marks each thing of a file that came back whole.</summary>
    private static void See(Item item, ILookup<string, WhatWasRead.Came> byPath, WhatWasRead.Kept came)
    {
        if (!byPath.Contains(item.Path) || item.Kind == Kind.Closed || item.Things.All(t => came.Seen.ContainsKey(t.Hash)) || new FileInfo(item.Path) is not { Exists: true } file) return;
        var results = byPath[item.Path].ToList();
        var lines = item.Kind == Kind.Text ? WhatWasRead.Lines(TextOf(item.Path), results) : [];
        foreach (var t in item.Things)
            if (item.Kind == Kind.Text ? t.To <= lines.Length && Enumerable.Range(t.From - 1, t.To - t.From + 1).All(i => lines[i]) : WhatWasRead.Shown(file, t.From, results))
                came.Seen.TryAdd(t.Hash, new(results[^1].At, $"{item.Path} ({t.Name})"));
    }

    /// <summary>A file the session is about to change: null = it may. One that is there must have been read whole, or stand skipped, once; a new one, and one it has changed already, may.</summary>
    internal static string? MayChange(string session, string list, string? transcript, string path)
    {
        var mine = path.ToLowerInvariant();
        if (WhatWasRead.Of(session).Mine.Contains(mine)) return null;
        string? left = null;
        var kept = Of(session, list);
        WhatWasRead.Use(session, transcript, came =>
        {
            var skipped = kept.Items.Find(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Things.Where(t => t.Skip is not null).Select(t => t.Hash).ToHashSet() ?? [];
            if (File.Exists(path))
            {
                var item = CountFile(Path.GetFileName(path), path);
                See(item, came.Came.ToLookup(c => c.Path, StringComparer.OrdinalIgnoreCase), came);
                var unread = item.Things.Where(t => !came.Seen.ContainsKey(t.Hash) && !skipped.Contains(t.Hash)).ToList();
                if (unread.Count > 0) { left = $"read {item.Things.Count - unread.Count} of {item.Things.Count}, left: " + string.Join(", ", unread.Take(6).Select(t => t.Name)) + (unread.Count > 6 ? $" and {unread.Count - 6} more" : ""); return false; }
            }
            return came.Mine.Add(mine);
        });
        return left;
    }

    /// <summary>What he and the session are told when the list is kept.</summary>
    internal static string Said(string session, string list)
    {
        var (now, kept) = (Now(session, list, null), Of(session, list));
        var closed = kept.Items.Where(i => i.Kind == Kind.Closed && i.Things.Any(t => t.Skip is null)).Select(i => i.Name).ToList();
        return $"Sources: {kept.Named.Count}, {kept.Items.Sum(i => i.Things.Count)} things to read"
            + (now.Read + now.Skipped == 0 ? "" : $": {now}" + (now.Left is null ? "" : $", left: {now.Left}"))
            + (closed.Count > 0 ? $"\n(The Read tool cannot open {string.Join(", ", closed.Take(6))}{(closed.Count > 6 ? $" and {closed.Count - 6} more" : "")}: skip it with a reason, or turn it into text and name that.)" : "")
            + (File.Exists(PrintOf(session)) ? $"\n(Records, board rows and what was read before and has not changed stand in {PrintOf(session)}: open it with the Read tool.)" : "");
    }

    /// <summary>The skipped ones with their reasons, for the one line he gets.</summary>
    internal static string Skips(string session, string list) => string.Concat(Of(session, list).Items.SelectMany(i => i.Things).Where(t => t.Skip is not null).GroupBy(t => t.Skip).Select(g => $"; skipped {string.Join(", ", g.Select(t => t.Name))}: {g.Key}"));

    /// <summary>The books as they are now.</summary>
    internal static readonly Books Live = new(
        id => BrainDb.Read3s(db => RecordStore.Get(db, id)) is not { } r ? null : r.Live ? SecretGuard.Mask($"{r.Kind} {r.Name}, {r.Lane}\n{r.Description}\n\n{r.Body}")
            : throw new NotThere($"record #{id} no longer stands" + (r.SupersededBy is { } by ? $": #{by} took its place" : "")),
        id => BrainDb.Read(KorStandardsConnection.Login.Board, db => BoardEvidenceStore.ReadRows(db, $"SELECT Owner, State, What, DoneWhen, Budget, BlockedOn, Evidence FROM oversight.Commitment WHERE Id = {id}")) is not [var row, ..] ? null
            : SecretGuard.Mask(string.Join('\n', row.Where(c => c.Value is not null).Select(c => $"{c.Key}: {c.Value}"))));
}

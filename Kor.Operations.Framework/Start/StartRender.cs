using System.Globalization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Start;

/// <summary>
/// K6 - the record part of a session's start (Framework docs/KNOWLEDGE-IDE-SPEC-K5-K6.md). Sections in priority order:
/// header (its first line: <see cref="NotReadLine"/>; module, HEAD per repo, freshness counts, when read); FIVE QUESTIONS
/// (the module's <c>_five-questions</c> record); STATE NOW (the handover's, at HEAD - <see cref="HandoverState"/>; cut
/// LAST, after every other section is at its floor); RESUME (whole when there is room) + the last session-end + the other recent resumes one line each; OPEN ISSUES; STALE with the recheck
/// commands; DECISIONS / DEAD ENDS / LESSONS / FINDINGS / OTHER (current only, each with repo:path@commit7); LAST EVENTS
/// (10); OFFICE LESSONS (cap 2,500); LEGACY MEMORY (the imported rows).
/// Over the hook budget it compacts FROM THE BOTTOM: legacy memory fills only the room left, then each section from the
/// bottom up steps down its own ladder (shorter, then ids only). The floors are fixed: every open-issue id, every stale id
/// and the resume's first 1,500 characters always survive. Superseded and resolved records never render (the views
/// exclude superseded rows; a resolution is history and is only counted).
/// THE HOOK SPLITS IT (board row 1198, 3 Nov): Claude Code caps each hook's additionalContext at 10,000 chars on its own,
/// and one 9,900 page cut KOR.Drafter's STATE NOW at 3,000 of 7,330 and four modules' legacy index to a fraction. So
/// the hook's record part (<see cref="Record(ModuleState, int?, bool, string)"/> split) carries everything but STATE NOW, the
/// RECORDS, OFFICE LESSONS and LEGACY MEMORY, and names them (the records with their counts); <see cref="State"/> carries
/// STATE NOW whole (to 9,900), <see cref="RecordsPage"/> the records across pages of 9,900 (3 Nov: KOR.Drafter's 153 were
/// one count line) and <see cref="Memory"/> office + legacy whole across pages of 9,900. --text and --part all stay one page.
/// Not covered: whether a record is TRUE; a section's floor overflowing the budget on its own (over ~1,000 open issues);
/// memory past the pages wired in settings.json (cut on the last with a note); records past the wired pages even as ids
/// and names (the last page says how many, and how to read them); a part whose hook entry is not wired.
/// Newest summaries retain every kind's count if even its newest-ten names exceed the budget, omitting whole lists
/// from the bottom. Near-full warnings apply only to the last wired hook page; an unwired hook cannot warn at all.
/// Opt-in resumePart replaces only the split record's resume/end/others with one pointer; old calls keep their bytes.
/// RESUME gets its own line-capped budget and warning. A resume longer than 9,900 is still cut, now with the whole page
/// to itself; this does not prove hook wiring, and a missing RESUME hook still leaves that content unread.
/// </summary>
public static partial class StartRender
{
    public const int HookBudget = 9900;
    public const int ResumeCap = 3000;
    public const int ResumeKeep = 1500;
    public const int OfficeMax = 2500;

    // The commit time is a PC's clock; the record time is KOR-APP01's. Inside two minutes their order is not known.
    private static readonly TimeSpan StateNowClockAllowance = TimeSpan.FromMinutes(2);

    private sealed record Section(string Name, int MaxLevel, Func<int, string> Render);

    public static string Record(ModuleState s, int? budget, string exe) => Record(s, budget, split: false, exe);

    /// <summary>
    /// The record part. <paramref name="split"/> (the SessionStart hook, board row 1198): STATE NOW, the RECORDS, OFFICE
    /// LESSONS and LEGACY MEMORY are NOT on it - STATE NOW, the RECORDS pages and the MEMORY pages are each their own hook
    /// entry with its own 9,900 (<see cref="State"/>, <see cref="RecordsPage"/>, <see cref="Memory"/>; Claude Code caps each
    /// hook's additionalContext separately; the office lessons ride on the memory pages). In their place: one line naming
    /// those parts (<see cref="PartsLine"/>) and one line with the records' counts per group (RecordsLine). Without it, one
    /// page with every section (--text, --part all).
    /// </summary>
    public static string Record(ModuleState s, int? budget, bool split, string exe) => Record(s, budget, split, exe, false);

    public static string Record(ModuleState s, int? budget, bool split, string exe, bool resumePart)
    {
        // mistake 138: every credential value in what was read is masked BEFORE any section clips it (a clipped value
        // could fall under the classifier's length rule), and each rendered section is masked again below
        s = Masked(s);
        var m = s.Module;
        var five = s.Records.FirstOrDefault(r => r.Name == ModuleState.FiveQuestionsName);
        var stale = s.Fresh.Rows.Where(r => r.Verdict == Verdict.Stale).ToList();
        var unverifiable = s.Fresh.Rows.Where(r => r.Verdict == Verdict.Unverifiable).ToList();
        var staleIds = stale.Select(r => r.Id).ToHashSet();
        var sourced = s.Records.Where(r => !r.FromFileMemory && r.Name != ModuleState.FiveQuestionsName && r.Kind != "resolution"
                                            && r.Status == "current" && !staleIds.Contains(r.Id)).ToList();
        var legacy = split ? new List<StartRecord>() : s.Records.Where(r => r.FromFileMemory).ToList();
        var sections = new List<Section>
        {
            new("header", 0, _ => Header(s, exe)),
            new("five", 2, l => FiveQuestions(five, staleIds, l, exe)),
            new("loops", 1, l => Loops(s, l)),
            split ? new("state", 0, _ => PartsLine(m, resumePart))
                  : new("state", 2, l => StateNow(s.Handover, m, s.Records, l, whole: budget is null)),
            split && resumePart ? new("resume", 0, _ => ResumeLine(s.Resume, m))
                                : new("resume", 3, l => ResumeText(s.Resume, s.LastSessionEnd, m, l)),
            new("issues", 3, l => Issues(s.OpenIssues, l)),
            new("jobs", 1, l => Jobs(s.JobLines, m, l, exe)),
            new("stale", 3, l => Stale(stale, unverifiable, l)),
            // the hook's record part (split): the records are on the RECORDS pages beside it (board row: 107 harvested
            // KOR.Drafter records were a count line at 4,783 of 9,900) - here one line with their counts and where they are
            split ? new("records", 0, _ => RecordsLine(m, sourced))
                  : new("records", 4, l => Records(m, sourced, l)),
            new("events", 3, l => Events(m, s.Events, l)),
        };
        if (!split) sections.Add(new("office", 2, l => Office(s.Office, l, exe)));
        var levels = new int[sections.Count];
        // cut from the bottom up, except STATE NOW: it is cut last, after every other section is at its floor (only the
        // issue and stale ids, every job's name and command (JOBS level 1, row 1793) and the resume's first 1,500 chars
        // outlive it)
        var cutOrder = Enumerable.Range(0, sections.Count).Reverse()
            .OrderBy(i => sections[i].Name == "state" ? 2 : sections[i].Name == "resume" ? 1 : 0).ToList();
        string Compose()
        {
            var parts = sections.Select((x, i) => SecretGuard.Mask(x.Render(levels[i]))!).Where(t => t.Length > 0).ToList();
            var head = string.Join("\n", parts);
            if (legacy.Count == 0) return head;
            // Legacy is cut FIRST: it fills the room left only while no section above it has been cut. Once one has, legacy
            // is its one line - it never refills the room a cut section gave up (seen live 3 Nov 02:24: Office cut to its
            // header while legacy rows still rendered below it).
            var room = budget is null ? (int?)null : levels.Any(l => l > 0) ? 0 : budget.Value - head.Length - 1;
            return head + "\n" + SecretGuard.Mask(Legacy(m, legacy, room));
        }
        var text = Compose();
        while (budget is not null && text.Length > budget)
        {
            var pick = cutOrder.FirstOrDefault(i => levels[i] < sections[i].MaxLevel, -1);
            if (pick < 0) break;
            levels[pick]++;
            text = Compose();
        }
        if (budget is not null && text.Length > budget)
        {
            const string cut = "\n... [cut at the session-start limit: every section is at its floor - kor start --text for all]";
            text = text[..(budget.Value - cut.Length)] + cut;
        }
        return text;
    }

    /// <summary>The state with SecretGuard.Mask applied to every text read from the brain (records, issues, office,
    /// resumes, events, the handover section). Ids, kinds and times are not text a value hides in.</summary>
    internal static ModuleState Masked(ModuleState s)
    {
        static StartRecord R(StartRecord r) => r with
        {
            Description = SecretGuard.Mask(r.Description)!, Body = SecretGuard.Mask(r.Body), CheckRef = SecretGuard.Mask(r.CheckRef),
            SourceRef = SecretGuard.Mask(r.SourceRef), Name = SecretGuard.Mask(r.Name)!,
        };
        static ResumeRow Q(ResumeRow r) => r with { ResumeBlock = SecretGuard.Mask(r.ResumeBlock)!, WrittenBy = SecretGuard.Mask(r.WrittenBy)! };
        static StoredEvent E(StoredEvent e) => e with { Ref = SecretGuard.Mask(e.Ref), Detail = SecretGuard.Mask(e.Detail), Actor = SecretGuard.Mask(e.Actor)! };
        return s with
        {
            Records = s.Records.Select(R).ToList(),
            OpenIssues = s.OpenIssues.Select(R).ToList(),
            Office = s.Office.Select(R).ToList(),
            Resume = s.Resume with
            {
                Chosen = s.Resume.Chosen is null ? null : Q(s.Resume.Chosen), Others = s.Resume.Others.Select(Q).ToList(),
                Why = SecretGuard.Mask(s.Resume.Why)!,
            },
            LastSessionEnd = s.LastSessionEnd is null ? null : E(s.LastSessionEnd),
            Events = s.Events.Select(E).ToList(),
            CheckLines = s.CheckLines.Select(l => SecretGuard.Mask(l)!).ToList(),
            Handover = s.Handover is null ? null : s.Handover with { Section = SecretGuard.Mask(s.Handover.Section) },
        };
    }

    /// <summary>Absolute paths of the files current git-sourced records cite (the FileChanged watch list), at most 200.</summary>
    public static IReadOnlyList<string> WatchPaths(FreshnessReport fresh, int max = 200)
    {
        var dirs = fresh.RepoDirs ?? new Dictionary<string, string>();
        return fresh.Rows
            .Where(r => r.Verdict == Verdict.Current && r.SourceKind == "git" && r.Repo is not null && r.Path is not null && dirs.ContainsKey(r.Repo))
            .OrderByDescending(r => r.Id)
            .Select(r => Path.GetFullPath(Path.Combine(dirs[r.Repo!], r.Path!)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();
    }

    // ---- sections ---------------------------------------------------------------------------------------------------
    private static string Stamp(DateTimeOffset t) => t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Header(ModuleState s, string exe)
    {
        var f = s.Fresh;
        var heads = f.RepoHeads.Count == 0 ? "no source-cited record read a repo"
            : string.Join(", ", f.RepoHeads.Select(h => $"{h.Key} {(h.Value is null ? "UNREADABLE" : h.Value[..Math.Min(7, h.Value.Length)])}"));
        var resolutions = s.Records.Count(r => r.Kind == "resolution") + s.ResolvedAtStart;
        var lines = new List<string>
        {
            NotReadLine,
            $"KNOWN AT START - module '{s.Module}' (KorStandards brain, read {Stamp(s.ReadAt)}). Ids: record #N = brain.Memory, " +
            "resume LaneState #N = brain.LaneState, event #N = brain.Event. A record's body: \"" + exe + "\" memory --module \"" + s.Module +
            "\"; this page uncut: kor start --module \"" + s.Module + "\" --text.",
            $"HEAD: {heads} | freshness: {f.Count(Verdict.Current)} current, {f.Count(Verdict.Stale)} stale, " +
            $"{f.Count(Verdict.Unverifiable)} unverifiable{(f.Partial ? $" (PARTIAL - cap hit after {Freshness.Secs(f.Elapsed)} s)" : "")}" +
            $" | open issues: {s.OpenIssues.Count} | resolutions in history: {resolutions}",
        };
        if (s.CheckLines.Count > 0) lines.Add("QUERY CHECKS AT START: " + string.Join(" | ", s.CheckLines));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The record part's FIRST line (found 3 Nov, done-when 1: a cold NetworkOps session wrote tool calls as text and
    /// reported invented results, "netops fleet lists 41 agents"; on the re-run a cold KOR.RevitTools session wrote
    /// &lt;invoke name="Bash"&gt; as text and then reported "I ran date, git status ... four times, and no output came back").
    /// After that line, a cold Operations session still wrote &lt;invoke&gt; AND &lt;function_results&gt; as text, with invented
    /// output ("Tue Nov  3 04:29:12 PST 2026", "OpsRows 0", trailers no commit carries) and answered from them.
    /// One line, so no compaction can separate it from the page.
    /// </summary>
    public const string NotReadLine =
        "Everything a session started here knows at start is on this page and its KNOWN AT START parts (STATE NOW, RECORDS, MEMORY) and THE BOARD. " +
        "Anything not on them was NOT read - answer 'not checked', never a value. " +
        "A command written as text runs nothing and returns nothing: never write a tool call or its result yourself - a result you did not " +
        "receive from a real tool call is invented.";

    /// <summary>The record part's line, in the split hook, naming the start parts beside it (board row 1198).</summary>
    public static string PartsLine(string module, bool resumePart = false) =>
        "STATE NOW, the RECORDS (decisions, lessons, findings, dead ends), OFFICE LESSONS and LEGACY MEMORY are not on this part: " +
        "each is a session-start part of its own beside it (blocks headed 'KNOWN AT START - STATE NOW', 'KNOWN AT START - RECORDS, " +
        "page N of M' and 'KNOWN AT START - MEMORY, page N of M'). " +
        (resumePart ? "RESUME is also its own part ('KNOWN AT START - RESUME'). " : "") + "A part not in your context was " +
        $"not read - answer what it would hold 'not checked'; all of it: kor start --module \"{module}\" --text.";

    /// <summary>The split record part's line in place of the records: their counts and the pages that carry them.</summary>
    private static string RecordsLine(string module, List<StartRecord> sourced) =>
        "RECORDS (current): " + string.Join(", ", RecordGroups(sourced).Select(g => $"{g.Rows.Count} {Label(g.Title)}")) +
        " - on the session-start part 'KNOWN AT START - RECORDS, newest N per kind' beside this one; all: " +
        $"kor start --module \"{module}\" --part records --text";

    /// <summary>One summary: every kind's count and its newest N names, using RecordsPage's stored-current selection.
    /// When names alone overflow, omit whole lists from the last kind upward, never a partial name or a count.</summary>
    public static string RecordsNewest(StartSide side, int newest, int? budget, string exe)
    {
        if (newest < 1) throw new ArgumentException("--newest needs a whole number >= 1");
        var sourced = side.Records.Where(r => !r.FromFileMemory && r.Name != ModuleState.FiveQuestionsName && r.Kind != "resolution"
            && r.Status == "current").Select(r => r with { Name = SecretGuard.Mask(r.Name.ReplaceLineEndings(" "))! }).ToList();
        var groups = RecordGroups(sourced);
        var all = $"kor start --module \"{side.Module}\" --part records --text";
        var head = SideHead(side.Module, $"RECORDS, newest {newest} per kind", side.ReadAt) + "\n" +
            $"The module's current sourced records are not all listed at start: per kind, its count and the newest {newest}. " +
            $"Records for a task: \"{exe}\" recall --module \"{side.Module}\" \"<task in plain words>\"; every record: {all}; " +
            $"one body: \"{exe}\" memory --module \"{side.Module}\".";
        string Compose(int keep)
        {
            var lines = new List<string> { head };
            for (var i = 0; i < groups.Count; i++)
            {
                var (title, rows) = groups[i];
                lines.Add(rows.Count == 0 ? $"{title}: 0 current." : $"{title} ({rows.Count} current, newest {Math.Min(newest, rows.Count)}):");
                if (i >= keep) continue;
                lines.AddRange(rows.OrderByDescending(r => r.Id).Take(newest).Select(r => $"- #{r.Id} {r.Name}"));
                if (rows.Count > newest) lines.Add($"... and {rows.Count - newest} more ({all})");
            }
            if (keep < groups.Count) lines.Add($"... [newest-{newest} lists omitted from the bottom to fit the session-start limit; counts kept - {all}]");
            return SecretGuard.Mask(string.Join("\n", lines))!;
        }
        var text = Compose(groups.Count);
        for (var keep = groups.Count - 1; budget is not null && text.Length > budget && keep >= 0; keep--)
            text = Compose(keep);
        return text;
    }

    /// <summary>
    /// The lead, 3 Nov: KOR.Drafter's 153 current records (107 just harvested) were ONE count line on a 4,783-char record
    /// part, because the record part's ladder cut RECORDS whole. The RECORDS part carries them across pages as MEMORY does:
    /// DECISIONS, LESSONS, FINDINGS, DEAD ENDS, then any other kind; newest first (by id) within each; each record one
    /// whole entry, never split across pages (an entry longer than a page is cut with a note); a group that runs onto the
    /// next page is named again there "(continued)". Page <paramref name="page"/> of the <paramref name="pages"/> wired; a
    /// page past the content is empty (nothing printed); when the content needs more than the wired pages, the last one
    /// ends with how many records are left and the command that reads them. A group with no record gets a "none current."
    /// line on the pages only where it fits - it never opens a page of its own and is dropped when it does not fit (the
    /// record part's RECORDS line gives every group's count, a 0 included). No budget (--text, no --page): every record,
    /// and every "none current." line.
    /// The records are those the record part would list - current, not imported file memory, not the five questions, not
    /// a resolution - by their STORED status (the record part's own freshness check this start is not run here).
    /// </summary>
    public static string RecordsPage(StartSide side, int page, int pages, int? budget, string exe)
    {
        if (page < 1 || pages < page) throw new ArgumentException($"--page {page} is not within 1..{pages}");
        var sourced = side.Records.Where(r => !r.FromFileMemory && r.Name != ModuleState.FiveQuestionsName && r.Kind != "resolution"
                                              && r.Status == "current").Select(r => r with
                                              {
                                                  Description = SecretGuard.Mask(r.Description)!, Name = SecretGuard.Mask(r.Name)!,
                                              }).ToList();
        var groups = RecordGroups(sourced).Select(g => (g.Title, Rows: g.Rows.OrderByDescending(r => r.Id).ToList())).ToList();
        var ordered = groups.SelectMany(g => g.Rows.Select(r => (g.Title, Row: r))).ToList();
        string GroupHead(string title, int count, bool continued) =>
            continued ? $"{title} (continued):" : $"{title} ({count}, current, newest first):";
        var counts = groups.ToDictionary(g => g.Title, g => g.Rows.Count);
        var empty = groups.Where(g => g.Rows.Count == 0).Select(g => $"{Label(g.Title).ToUpperInvariant()}: none current.").ToList();
        // the width ladder (as the board's COMPACT): the widest description that puts EVERY record on the wired pages; a
        // record is never left off for a longer description of another. -1 = id and name only.
        static string Entry(StartRecord r, int width) => width switch
        {
            int.MaxValue => $"- record #{r.Id} [{r.Kind}] {r.Name} - {r.Description} ({r.Where})",
            > 0 => $"- record #{r.Id} [{r.Kind}] {r.Name} - {Clip(r.Description, width, "...")} ({r.Where})",
            0 => $"- record #{r.Id} [{r.Kind}] {r.Name} ({r.Where})",
            _ => $"- #{r.Id} {r.Name}",
        };
        if (budget is null)
        {
            var all = new List<string> { SideHead(side.Module, "RECORDS", side.ReadAt), RecordsWhere(side.Module, int.MaxValue, exe) };
            string? at = null;
            foreach (var (title, r) in ordered)
            {
                if (title != at) { all.Add(GroupHead(title, counts[title], false)); at = title; }
                all.Add(Entry(r, int.MaxValue));
            }
            all.AddRange(empty);
            return SecretGuard.Mask(string.Join("\n", all))!;
        }
        // pack whole entries into pages of at most (budget - headRoom), the head line added on each
        const int headRoom = 400;
        var cap = budget.Value - headRoom;
        (List<List<string>> Lines, List<int> Entries) Pack(int width)
        {
            var pageLines = new List<List<string>>();
            var pageEntries = new List<int>();   // how many entries each page carries
            List<string>? cur = null;
            int curLen = 0, curCount = 0;
            string? group = null;
            void Add(string line) { cur!.Add(line); curLen += line.Length + 1; }
            void NewPage(string? continuing)
            {
                if (cur is not null) { pageLines.Add(cur); pageEntries.Add(curCount); }
                cur = new List<string>();
                curLen = 0;
                curCount = 0;
                if (pageLines.Count == 0) Add(RecordsWhere(side.Module, width, exe));
                if (continuing is not null) Add(GroupHead(continuing, counts[continuing], true));
            }
            NewPage(null);
            foreach (var (title, r) in ordered)
            {
                var raw = Entry(r, width);
                var line = raw.Length <= cap - 200 ? raw : raw[..(cap - 260)].TrimEnd() + $" ... [entry cut - \"{exe}\" memory --module \"{side.Module}\"]";
                var head = title != group ? GroupHead(title, counts[title], false) : null;
                var need = line.Length + 1 + (head is null ? 0 : head.Length + 1);
                if (curCount > 0 && curLen + need > cap) NewPage(head is null ? title : null);
                if (head is not null) { Add(head); group = title; }
                Add(line);
                curCount++;
            }
            // a "none current." line never opens a page of its own (review row 340: one spilling onto an extra page could
            // narrow every description down the ladder, or at the last rung say "0 record(s) ... past page 4"); when it does
            // not fit it is dropped - the record part's RECORDS line already gives every group's count, a 0 included
            foreach (var e in empty)
                if (curLen + e.Length + 1 <= cap) Add(e);
            pageLines.Add(cur!);
            pageEntries.Add(curCount);
            return (pageLines, pageEntries);
        }
        var packed = Pack(int.MaxValue);
        foreach (var width in new[] { 300, 200, 140, 90, 50, 0, -1 })
        {
            if (packed.Lines.Count <= pages) break;
            packed = Pack(width);
        }
        var (pagesOf, entriesOf) = packed;
        if (page > pagesOf.Count) return "";
        var shown = Math.Min(pagesOf.Count, pages);
        var lines = pagesOf[page - 1];
        if (page == pages && pagesOf.Count > pages)
        {
            // even ids and names do not fit: the last wired page drops its last entries until the note fits, and says how
            // many are left and how to read them
            var before = entriesOf.Take(page - 1).Sum();
            var kept = lines.ToList();
            var keptEntries = entriesOf[page - 1];
            string Note(int left) =>
                $"... [{left} record(s) of {ordered.Count} are past page {pages} of the session start - not read here: " +
                $"kor start --module \"{side.Module}\" --part records --text for all]";
            while (kept.Count > 0 && kept.Sum(l => l.Length + 1) + Note(ordered.Count - before - keptEntries).Length > cap)
            {
                var last = kept[^1];
                kept.RemoveAt(kept.Count - 1);
                if (last.StartsWith("- ", StringComparison.Ordinal)) keptEntries--;
            }
            while (kept.Count > 1 && kept[^1].EndsWith("):", StringComparison.Ordinal)) kept.RemoveAt(kept.Count - 1);   // no group head left without its entries
            lines = kept.Append(Note(ordered.Count - before - keptEntries)).ToList();
        }
        return SecretGuard.Mask(SideHead(side.Module, $"RECORDS, page {page} of {shown}", side.ReadAt) + "\n" + string.Join("\n", lines))!;
    }

    private static string RecordsWhere(string module, int width, string exe) =>
        $"The module's current sourced records (brain.Memory), newest first in each kind. A record's body: \"{exe}\" memory --module \"{module}\". " +
        "Listed by their stored status: this start's freshness check is on the record part, and a record its STALE section names is stale here too." +
        (width == int.MaxValue ? "" : width > 0 ? $" Descriptions are cut to {width} chars here so that every record fits the session-start pages."
            : width == 0 ? " Descriptions are left out here so that every record fits the session-start pages."
            : " Only ids and names here, so that every record fits the session-start pages.");

    /// <summary>A group's name in a count: "decisions", "lessons", "findings", "dead ends", "other".</summary>
    private static string Label(string title) => title.StartsWith("DEAD ENDS", StringComparison.Ordinal) ? "dead ends" : title.Split(' ')[0].ToLowerInvariant();

    private static List<(string Title, List<StartRecord> Rows)> RecordGroups(List<StartRecord> sourced)
    {
        var groups = PageOrder.Select(g => (g.Title, Rows: sourced.Where(r => r.Kind == g.Kind).ToList())).ToList();
        groups.Add(("OTHER SOURCED RECORDS", sourced.Where(r => PageOrder.All(g => g.Kind != r.Kind)).ToList()));
        return groups;
    }

    // the RECORDS pages' order (the lead, 3 Nov): decisions, lessons, findings, dead ends
    private static readonly (string Kind, string Title)[] PageOrder =
    {
        ("decision", "DECISIONS"), ("lesson", "LESSONS"), ("finding", "FINDINGS"), ("dead-end", "DEAD ENDS (tried, failed - do not repeat)"),
    };

    /// <summary>The first line of a side part (STATE NOW, LEGACY MEMORY pages): what it is and that it is part of the start.</summary>
    private static string SideHead(string module, string what, DateTimeOffset readAt) =>
        $"KNOWN AT START - {what} - module '{module}' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; " +
        $"read {Stamp(readAt)}).";

    /// <summary>
    /// The STATE NOW part (the SessionStart hook, board row 1198): the handover's STATE NOW section WHOLE when it fits
    /// <paramref name="budget"/>, else cut at a whole line with a note naming the rest (git show HEAD:path). Measured 3 Nov:
    /// the longest of the 6 KOR modules' (measured before KOR Website joined, 9 Nov) is KOR.Drafter's: a 7,330-char section (7,465 with the citation line above it, 7,616
    /// as the whole part), which fits whole.
    /// </summary>
    public static string State(StartSide side, int? budget)
    {
        var h = side.Handover is { } x ? x with { Section = SecretGuard.Mask(x.Section) } : null;
        var head = SideHead(side.Module, "STATE NOW", side.ReadAt);
        var body = StateNow(h, side.Module, side.Records, 0, whole: true);
        if (body.Length == 0) body = "STATE NOW: not read - no handover state was read. Answer anything that needs the module's current state 'not checked'.";
        var text = head + "\n" + body;
        var warning = budget is not null && text.Length > NearFullAt
            ? $"{NearFullPrefix}the STATE NOW section is {h?.Section?.Length ?? body.Length} chars - shorten it" : null;
        var cap = budget - (warning is null ? 0 : warning.Length + 1);
        if (cap is not null && text.Length > cap && h?.Section is not null)
        {
            var room = cap.Value - (text.Length - h.Section.Length);
            text = head + "\n" + StateNow(h with { Section = HandoverState.CapLines(h.Section, room, h.Path) }, side.Module, side.Records, 0, whole: true);
        }
        return SecretGuard.Mask(warning is null ? text : WithWarning(text, warning, budget!.Value))!;
    }

    /// <summary>Level-zero resume, last session end and other candidates on their own page. Mask before clipping;
    /// reserve the cut note and near-full warning, removing only complete lines. Text mode stays whole.</summary>
    public static string Resume(StartSide side, int? budget)
    {
        var text = SecretGuard.Mask(SideHead(side.Module, "RESUME", side.ReadAt) + "\n" +
            ResumeText(side.Resume, side.LastSessionEnd, side.Module, 0))!;
        var warning = budget is not null && text.Length > NearFullAt
            ? $"{NearFullPrefix}the RESUME section is {side.Resume.Chosen?.ResumeBlock.Trim().Length ?? text.Length} chars - shorten it" : null;
        var cap = budget - (warning is null ? 0 : warning.Length + 1);
        if (cap is not null && text.Length > cap)
        {
            var note = $"... [resume cut at the session-start limit - kor start --module \"{side.Module}\" --text for all]";
            var room = cap.Value - note.Length - 1;
            var end = text.LastIndexOf('\n', Math.Max(0, Math.Min(room, text.Length - 1)));
            text = (end < 0 ? "" : text[..end] + "\n") + note;
        }
        return SecretGuard.Mask(warning is null ? text : WithWarning(text, warning, budget!.Value))!;
    }

    private static string ResumeLine(ResumeChoice choice, string module) => (choice.Chosen is { } r
        ? $"RESUME: {(r.Id == 0 ? "not yet a LaneState" : $"LaneState #{r.Id}")} (written {Stamp(r.WrittenAtUtc)} by {r.WrittenBy}, " +
          $"session {r.Session ?? "not given"}) is on the session-start part 'KNOWN AT START - RESUME' beside this one; " +
          $"all: kor start --module \"{module}\" --part resume --text"
        : $"RESUME: {choice.Why}").ReplaceLineEndings(" ");

    /// <summary>
    /// One page of the MEMORY part (the SessionStart hook, board row 1198): OFFICE LESSONS whole, then the lane's imported
    /// file memory (LEGACY MEMORY - its curated index whole, the MEMORY.md it was imported from, else its rows), then the
    /// line saying where new memories go - split at whole lines into pages of at most <paramref name="budget"/> each.
    /// Page <paramref name="page"/> of the <paramref name="pages"/> wired; a page past the content is empty (nothing to
    /// print); content past the last wired page is cut there with a note. Measured 3 Nov: the longest is NetworkOps',
    /// 1,866 office + 21,617 legacy chars - 3 pages of the 4 wired.
    /// </summary>
    public static string Memory(StartSide side, int page, int pages, int? budget, string exe, bool index = false)
    {
        if (page < 1 || pages < page) throw new ArgumentException($"--page {page} is not within 1..{pages}");
        StartRecord M(StartRecord r) => r with
        {
            Description = SecretGuard.Mask(r.Description)!, Body = SecretGuard.Mask(r.Body),
            Name = SecretGuard.Mask(index ? r.Name.ReplaceLineEndings(" ") : r.Name)!,
        };
        var legacy = side.Records.Where(r => r.FromFileMemory).Select(M).ToList();
        var office = side.Office.Select(M).ToList();
        var blocks = new List<string> { WriteLine(side.Module, exe, index) };
        if (index || office.Count > 0) blocks.Add(Office(office, 0, exe, capOverride: int.MaxValue, index: index));
        blocks.Add(index || legacy.Count > 0 ? Legacy(side.Module, legacy, null, index, newest: index && budget is not null ? 10 : null)
            : "LEGACY MEMORY: none - this lane has no imported file memory.");
        var body = string.Join("\n", blocks);
        if (budget is null) return SecretGuard.Mask(SideHead(side.Module, "MEMORY", side.ReadAt) + "\n" + body)!;
        // the head names "page N of M"; M is the count of pages the content needs, at most the wired ones
        const int headRoom = 400;
        var chunks = Chunk(body, budget.Value - headRoom);
        if (page > chunks.Count) return "";
        var shown = Math.Min(chunks.Count, pages);
        var head = SideHead(side.Module, $"MEMORY, page {page} of {shown}", side.ReadAt);
        var text = chunks[page - 1];
        if (page == pages && chunks.Count > pages)
        {
            var note = $"\n... [memory continues past page {pages} of the session start ({chunks.Count - pages} more page(s)) - " +
                       $"kor start --module \"{side.Module}\" --part memory{(index ? " --index" : "")} --text for all]";
            // cut at a whole line too (review row 247): the first chunk of this page that leaves room for the note
            text = (Chunk(text, Math.Max(1, budget.Value - headRoom - note.Length)).FirstOrDefault() ?? "").TrimEnd() + note;
        }
        return NearFull(SecretGuard.Mask(head + "\n" + text)!, "memory", page, pages, budget, chunks.Count > pages);
    }

    private const int NearFullAt = 9000;
    internal const string NearFullPrefix = "!! START PART NEAR FULL: ";

    /// <summary>Only a last wired hook page warns. Text mode and the record part never do. Call before saving the
    /// live render, not on cache retrieval: its warning records the original size and wiring.</summary>
    public static string NearFull(string text, string part, int page, int pages, int? budget, bool continues = false)
    {
        if (budget is null || part is not ("memory" or "records" or "board") || page != pages || text.Length == 0
            || text.Length <= NearFullAt && !continues) return text;
        var next = (long)pages + 1;
        var warning = $"{NearFullPrefix}{part} page {pages} of {pages} is {text.Length} of 9,900 chars - wire page {next} " +
            $"(one more {part} page in the one settings list, kor's Enroll/HookList.cs; install kor, then kor pretool --rewrite DIR --write)";
        return WithWarning(text, warning, budget.Value);
    }

    /// <summary>Reserve the warning inside the budget, dropping only whole lines and keeping an existing cut note.
    /// Also used by cache fallback so its added banner cannot erase the original warning.</summary>
    internal static string WithWarning(string text, string warning, int budget)
    {
        if (text.Length + 1 + warning.Length <= budget) return text + "\n" + warning;
        var lines = text.Split('\n').ToList();
        var note = "... [cut at the session-start limit - kor start --text for all]";
        if (lines.Count > 0 && lines[^1].StartsWith("... [", StringComparison.Ordinal))
        {
            note = lines[^1];
            lines.RemoveAt(lines.Count - 1);
        }
        var room = budget - note.Length - warning.Length - 2;
        var used = lines.Sum(l => l.Length + 1) - 1;
        while (lines.Count > 0 && used > room)
        {
            used -= lines[^1].Length + 1;
            lines.RemoveAt(lines.Count - 1);
        }
        return string.Join("\n", lines.Append(note).Append(warning));
    }

    private static string WriteLine(string module, string exe = "kor", bool index = false) =>
        (index ? "This is an index - an Office decision is whole; every other record is its id and name. One record's body: "
               : "This is the module's memory, from the DB. A '[title](file.md)' line below names the record whose name is that file's stem: ") +
        $"python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" show --lane \"{module}\" --name <{(index ? "name" : "stem")}> (Office lines: --lane Office). " +
        (index ? $"Records for a task: \"{exe}\" recall --module \"{module}\" \"<task in plain words>\". " : "") +
        $"New memories go into the DB (kor record --module \"{module}\" ..., or as this repo's CLAUDE.md says), never into a memory file.";

    /// <summary>Whole lines into chunks of at most <paramref name="max"/> chars (a single longer line is split hard).</summary>
    internal static List<string> Chunk(string text, int max)
    {
        var chunks = new List<string>();
        var cur = new System.Text.StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw;
            while (line.Length > max) { Flush(); chunks.Add(line[..max]); line = line[max..]; }
            if (cur.Length > 0 && cur.Length + 1 + line.Length > max) Flush();
            if (cur.Length > 0) cur.Append('\n');
            cur.Append(line);
        }
        Flush();
        return chunks;
        void Flush() { if (cur.Length > 0) { chunks.Add(cur.ToString()); cur.Clear(); } }
    }

    /// <summary>Age only, not a contradiction check. Stale means a changed source, not a withdrawn decision.</summary>
    private static string? StateNowAge(HandoverState h, string module, IReadOnlyList<StartRecord> records)
    {
        if (h.Section is null) return null;
        if (h.AgeWhy is { } why)
            return $"STATE NOW's age could not be checked ({why}): a newer decision in this lane may overrule it.";
        if (h.LastChangedAt is not { } at) return null;
        var newer = records.Where(r => r.Lane == module && r.Kind == "decision" && r.Status is not ("retired" or "superseded")
                                      && r.CreatedAtUtc is { } created && created - at > StateNowClockAllowance)
                           .OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToList();
        if (newer.Count == 0) return null;
        var newest = newer[0];
        // A database name is at most 120 chars. With five int ids and the true count, the whole line is under 400.
        var name = newest.Name.ReplaceLineEndings(" ");
        var others = newer.Count == 1 ? "" : $" and {newer.Count - 1} more: " + string.Join(", ", newer.Skip(1).Take(4).Select(r => $"#{r.Id}"));
        return $"STATE NOW is older than decision #{newest.Id} {name} ({Stamp(newest.CreatedAtUtc!.Value)}){others}: that decision wins where they differ - read it.";
    }

    private static string StateNow(HandoverState? h, string module, IReadOnlyList<StartRecord> records, int level, bool whole)
    {
        if (h is null) return "";
        if (h.Section is null)
            return $"STATE NOW: not read - {h.Why}. Answer anything that needs the module's current state 'not checked'.";
        var head = $"STATE NOW - the module's current state, from its handover at HEAD ({h.Where}):";
        var lines = new List<string> { head };
        if (StateNowAge(h, module, records) is { } age) lines.Add(age);
        if (h.Dirty) lines.Add("the handover has uncommitted changes - commit them to show them here");
        lines.Add(level switch
        {
            0 => whole ? h.Section : HandoverState.CapLines(h.Section, HandoverState.Cap, h.Path),
            1 => HandoverState.CapLines(h.Section, 1500, h.Path),
            _ => $"[STATE NOW cut at the session-start limit - kor start --module \"{module}\" --text, or git show HEAD:{h.Path}]",
        });
        return string.Join("\n", lines);
    }

    private static string FiveQuestions(StartRecord? five, HashSet<int> staleIds, int level, string exe)
    {
        if (five is null)
            return "FIVE QUESTIONS: no _five-questions record in this module - read its handover (docs/HANDOVER.md) for them.";
        var state = staleIds.Contains(five.Id) || five.Status == "stale"
            ? "STALE - the handover changed since it was recorded: read the handover, then kor recheck " + five.Id
            : "current";
        var head = $"FIVE QUESTIONS (record #{five.Id}, {five.Where}, {state}) - answer them before any work:";
        var body = (five.Body ?? five.Description).Trim();
        return level switch
        {
            0 => head + "\n" + body,
            1 => head + "\n" + Clip(body, 1500, $"[cut - \"{exe}\" memory --module \"{five.Lane}\"]"),
            _ => head + " [body cut at the session-start limit - kor start --text]",
        };
    }

    private static string ResumeText(ResumeChoice c, StoredEvent? end, string module, int level)
    {
        var lines = new List<string>();
        if (c.Chosen is { } r)
        {
            var block = r.ResumeBlock.Trim();
            lines.Add((r.Id == 0 ? $"RESUME - not yet a LaneState: {r.WrittenBy}, written {Stamp(r.WrittenAtUtc)}"
                                 : $"RESUME - LaneState #{r.Id}, written {Stamp(r.WrittenAtUtc)} by {r.WrittenBy}") +
                      (r.Session is null ? "" : $" (session {r.Session})") + $"; chosen: {c.Why}:");
            // the first ResumeKeep characters are a floor: kept whole, the note goes AFTER them
            var keep = level == 0 ? int.MaxValue : level == 1 ? ResumeCap : ResumeKeep;
            lines.Add(block.Length <= keep ? block
                : block[..keep] + $" ... [resume cut at {keep} of {block.Length} chars - kor start --module \"{module}\" --text]");
        }
        else lines.Add($"RESUME: {c.Why}.");
        if (end is { } e)
            lines.Add($"LAST SESSION END: event #{e.Id} {Stamp(e.AtUtc)} ({e.Outcome ?? "no reason"})" + (e.Session is null ? "" : $" session {e.Session}"));
        if (level < 3 && c.Others.Count > 0)
        {
            lines.Add("Other recent resumes (NOT the resume - another session's, listed so none is lost):");
            foreach (var o in c.Others)
                lines.Add($"- LaneState #{o.Id} {Stamp(o.WrittenAtUtc)} by {o.WrittenBy}" + (o.Session is null ? "" : $", session {o.Session}") +
                          (o.Eligible ? "" : " - that session did no work in this module"));
        }
        return string.Join("\n", lines);
    }

    /// <summary>Row 1793 (Ian 5 Nov: "I should not have to search high and low"): the module's and Office's repeatable jobs
    /// (brain.Job), one line each with its command - read in the record part's own batch, so no new part or process. Level
    /// 1 (cut for room) keeps EVERY job's name and command and drops only the "(input ...; owner ...)" tails and the long
    /// header: a no-tools session cannot run jobs list, so a count line hid job #81 from KOR.Drafter's cold test on 2 Dec
    /// (lesson #132652: never collapse a section to a count). DOES NOT COVER (review 4611): level 1 has no further floor,
    /// so with very many jobs and every other section at its floor, the page's final hard cut can still clip the sections
    /// after JOBS or job lines themselves - "every job" holds only while the cut page fits.</summary>
    private static string Jobs(IReadOnlyList<string> jobs, string module, int level, string exe)
    {
        var how = $"\"{exe}\" jobs list --module \"{module}\"; a new one: \"{exe}\" jobs add --help";
        // none: nothing printed, so a page with no jobs is byte-for-byte the page before row 1793 (StartRetirementTests,
        // StartResumeTests hold the record part to its pre-change render)
        if (jobs.Count == 0) return "";
        if (level >= 1)
            return string.Join("\n", new[] { $"JOBS ({jobs.Count}, cut for room; run by the command, never rebuilt; input and owner: {how}):" }
                .Concat(jobs.Select(j => "- " + Short(j))));
        return string.Join("\n", new[] { $"JOBS ({jobs.Count}) - a repeatable job is run by its command, never rebuilt (row 1793, brain.Job; {how}):" }
            .Concat(jobs.Select(j => "- " + j)));
    }

    /// <summary>Row 9103: each open loop in five lines, so nobody has to know that a page about loops exists; one line each when room is
    /// short. No open loop: nothing printed, the page is byte for byte the one before.</summary>
    private static string Loops(ModuleState s, int level)
    {
        if (s.Loops.Count + s.LoopsUnread.Count == 0) return "";
        return string.Join("\n", s.Loops.Select(l => level == 0 ? Loop.LoopMachine.Block(l, s.ReadAt) : $"LOOP {l.Id} ({l.Module}): {l.Score}, pass mark {l.Pass}; next: {Loop.LoopMachine.Next(l, s.ReadAt).Next}")
            .Concat(s.LoopsUnread.Select(l => "NOT READ - " + l))
            .Prepend($"OPEN LOOPS ({s.Loops.Count + s.LoopsUnread.Count}) - one kind of mistake each, worked only through kor loop:"));
    }

    /// <summary>A JobStore.Line without its trailing "  (input ...; owner ...)" tail: the name and command stay whole.</summary>
    internal static string Short(string jobLine)
    {
        var at = jobLine.LastIndexOf("  (input ", StringComparison.Ordinal);
        return at > 0 && jobLine.EndsWith(')') ? jobLine[..at] : jobLine;
    }

    private static string Issues(IReadOnlyList<StartRecord> open, int level)
    {
        if (open.Count == 0) return "OPEN ISSUES: none.";
        var lines = new List<string>
        {
            $"OPEN ISSUES ({open.Count}) - each closes only by evidence: kor check --issue N | kor resolve --issue N (a source check) | kor issue --restates N:",
        };
        if (level >= 3)
        {
            lines.Add("ids: " + string.Join(", ", open.Select(i => $"#{i.Id}")));
            return string.Join("\n", lines);
        }
        foreach (var i in open)
        {
            var reg = i.RegressionOf is { } x ? $" (REGRESSION of #{x})" : "";
            lines.Add(level switch
            {
                0 => $"- record #{i.Id} {i.Name} [{i.Status}]{reg} - {i.Description}\n    check {i.CheckKind}: {Clip(i.CheckRef ?? "-", 300, "...")}",
                1 => $"- record #{i.Id} {i.Name} [{i.Status}]{reg} - {Clip(i.Description, 80, "...")}",
                _ => $"- #{i.Id} {i.Name}{reg}",
            });
        }
        return string.Join("\n", lines);
    }

    private static string Stale(List<Checked> stale, List<Checked> unverifiable, int level)
    {
        var lines = new List<string>();
        if (stale.Count == 0) lines.Add("STALE: none - every source-cited record read matches HEAD.");
        else
        {
            lines.Add($"STALE ({stale.Count}) - its source changed; re-check each: kor recheck <id> confirm --because \"...\" | " +
                      "supersede --because \"...\" --body-file F | withdraw --because \"...\" (a source-checked issue: kor resolve --issue <id>):");
            if (level >= 3) lines.Add("ids: " + string.Join(", ", stale.Select(r => $"#{r.Id}")));
            else
                foreach (var r in stale)
                    lines.Add(level switch
                    {
                        0 => $"- record #{r.Id} [{r.Kind}] {r.Name}  {r.Repo ?? r.SourceKind}:{r.Path} - {r.Why}",
                        1 => $"- record #{r.Id} [{r.Kind}] {r.Name}",
                        _ => $"- #{r.Id} {r.Name}",
                    });
        }
        if (unverifiable.Count > 0)
            lines.Add($"UNVERIFIABLE ({unverifiable.Count}) - not checked, neither current nor stale: " +
                      string.Join(", ", unverifiable.Select(r => level == 0 ? $"#{r.Id} {r.Name} ({r.Why})" : $"#{r.Id}")));
        return string.Join("\n", lines);
    }

    private static readonly (string Kind, string Title)[] Groups =
    {
        ("decision", "DECISIONS"), ("dead-end", "DEAD ENDS (tried, failed - do not repeat)"), ("lesson", "LESSONS"), ("finding", "FINDINGS"),
    };

    private static string Records(string module, List<StartRecord> sourced, int level)
    {
        var groups = Groups.Select(g => (g.Title, Rows: sourced.Where(r => r.Kind == g.Kind).ToList())).ToList();
        groups.Add(("OTHER SOURCED RECORDS", sourced.Where(r => Groups.All(g => g.Kind != r.Kind)).ToList()));
        if (level >= 4)
            return "RECORDS (current): " + string.Join(", ", groups.Select(g => $"{g.Rows.Count} {g.Title.Split(' ')[0].ToLowerInvariant()}")) +
                   $" - cut at the session-start limit: kor start --module \"{module}\" --text";
        var lines = new List<string>();
        foreach (var (title, rows) in groups)
        {
            if (rows.Count == 0) { if (level == 0) lines.Add($"{title}: none current."); continue; }
            if (level == 3) { lines.Add($"{title}: " + string.Join(", ", rows.Select(r => $"#{r.Id} {r.Name}"))); continue; }
            lines.Add($"{title} ({rows.Count}, current):");
            foreach (var r in rows)
                lines.Add(level switch
                {
                    0 => $"- record #{r.Id} [{r.Kind}] {r.Name} - {r.Description} ({r.Where})",
                    1 => $"- record #{r.Id} [{r.Kind}] {r.Name} - {Clip(r.Description, 80, "...")} ({r.Where})",
                    _ => $"- #{r.Id} {r.Name} ({r.Where})",
                });
        }
        return string.Join("\n", lines);
    }

    private static string Events(string module, IReadOnlyList<StoredEvent> events, int level)
    {
        if (events.Count == 0) return "LAST EVENTS: none recorded for this module.";
        if (level >= 3) return $"LAST EVENTS: cut at the session-start limit - kor events --module \"{module}\" --last 10";
        var take = level >= 2 ? 5 : 10;
        var lines = new List<string> { $"LAST EVENTS ({Math.Min(take, events.Count)}, newest first):" };
        foreach (var e in events.Take(take))
        {
            var at = e.Repo is null ? "" : $" {e.Repo}" + (e.Commit is { Length: >= 7 } c ? $"@{c[..7]}" : "");
            var line = $"- event #{e.Id} {Stamp(e.AtUtc)} {e.Kind} {e.Outcome ?? "-"}{at}";
            if (level == 0 && e.Ref is not null) line += " " + Clip(e.Ref.ReplaceLineEndings(" "), 100, "...");
            if (e.Session is not null) line += $" (session {e.Session[..Math.Min(8, e.Session.Length)]})";
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    private static string Office(IReadOnlyList<StartRecord> office, int level, string exe, int? capOverride = null, bool index = false)
    {
        if (index)
        {
            var rows = office.Where(r => r.Name != ModuleState.IndexName).OrderByDescending(r => r.Id).ToList();
            var groups = new List<string>();
            void Group(string title, IEnumerable<StartRecord> records, string detail, Func<StartRecord, string> line)
            {
                var entries = records.Select(line).ToList();
                groups.Add(entries.Count == 0 ? title + ": none."
                    : $"{title} ({entries.Count}, {detail}newest first):\n" + string.Join("\n", entries));
            }
            Group("OFFICE DECISIONS", rows.Where(r => r.Kind == "decision"), "whole, ",
                  r => $"- record #{r.Id} [decision] {r.Name} - {r.Description}");
            var lessons = rows.Where(r => r.Kind == "lesson").ToList();
            if (lessons.Any(r => r.HasLiveCheck is null))
                Group("OFFICE LESSONS", lessons, "checks not read, ", r => $"- #{r.Id} {r.Name}");
            else
            {
                Group("OFFICE LESSONS WITH A LIVE brain.Check", lessons.Where(r => r.HasLiveCheck == true), "", r => $"- #{r.Id} {r.Name}");
                Group("OFFICE LESSONS WITH NO brain.Check", lessons.Where(r => r.HasLiveCheck == false), "", r => $"- #{r.Id} {r.Name}");
            }
            Group("OTHER OFFICE RECORDS", rows.Where(r => r.Kind is not ("decision" or "lesson")), "", r => $"- #{r.Id} [{r.Kind}] {r.Name}");
            return string.Join("\n", groups);
        }
        if (office.Count == 0) return "";
        var cap = capOverride ?? (level == 0 ? OfficeMax : 1200);
        var head = $"OFFICE LESSONS (lane '{ModuleState.OfficeLane}') - every KOR lead gets these, the same day they are learned. They bind here too. " +
                   $"Body: \"{exe}\" memory --module {ModuleState.OfficeLane}.";
        if (level >= 2) return head + " [cut at the session-start limit - kor start --text]";
        var indexBody = office.FirstOrDefault(r => r.Name == ModuleState.IndexName)?.Body;
        var text = indexBody is not null ? head + "\n" + indexBody.Trim()
            : string.Join("\n", new[] { head }.Concat(office.Where(r => r.Name != ModuleState.IndexName)
                                                           .Select(r => $"- record #{r.Id} [{r.Kind}] {r.Name} - {r.Description}")));
        if (text.Length <= cap) return text;
        var note = $"\n... [Office cut at {cap} chars of {text.Length} - \"{exe}\" memory --module {ModuleState.OfficeLane}]";
        return text[..(cap - note.Length)].TrimEnd() + note;
    }

    /// <summary>
    /// The most chars of names the MEMORY part lists for imported rows its index does not name; past it, their count and
    /// how to list them. Measured 3 Nov: Framework 46 such rows (1,869 chars of names), KOR.Drafter 95 (3,796),
    /// Operations 494 (18,682 - its index names 74 of its 568 files, as Claude Code's own file memory loaded them).
    /// </summary>
    public const int UnindexedNamesMax = 4000;

    /// <summary>The index names the memory: "<c>name.md</c>" (a link target) or the bare stem as a whole token (measured
    /// 3 Nov on Framework's index: 11 stems named bare, e.g. "feedback_ian_runs_codex", were listed again below it).</summary>
    internal static bool NamedIn(string index, string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(index, @"(?<![\w.-])" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?:\.md)?(?![\w-])",
                                                     System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static string Names(string what, List<string> names, string module)
    {
        if (names.Count == 0) return "";
        var all = string.Join(", ", names);
        return all.Length <= UnindexedNamesMax
            ? $"\n{what} ({names.Count}): {all}"
            : $"\n{what}: {names.Count} rows ({all.Length.ToString("N0", CultureInfo.InvariantCulture)} chars of names) - " +
              $"python -I \"C:/VIsual Studio Projects/Framework/tools/kor_brain.py\" list --lane \"{module}\"";
    }

    private static string Legacy(string module, List<StartRecord> legacy, int? room, bool index = false, int? newest = null)
    {
        var rows = legacy.Where(r => r.Name != ModuleState.IndexName).ToList();
        if (index)
            return rows.Count == 0 ? "LEGACY MEMORY: none - this lane has no imported file memory."
                : $"LEGACY MEMORY ({rows.Count} rows imported from the file memories - weigh them below every sourced record; ids and names):\n" +
                  string.Join("\n", rows.OrderByDescending(r => r.Id).Take(newest ?? int.MaxValue)
                      .Select(r => $"- #{r.Id} {r.Name}" + (r.Status == "stale" ? " [STALE]" : ""))) +
                  (newest is { } n && rows.Count > n ? $"\n... and {rows.Count - n} more: kor start --module \"{module}\" --part memory --index --text" : "");
        var indexRecord = legacy.FirstOrDefault(r => r.Name == ModuleState.IndexName);
        var head = $"LEGACY MEMORY ({rows.Count} rows imported from the file memories - weigh them below every sourced record above; " +
                   "a row imported with its file's SHA-256 goes stale when the file changes, one imported before 168 has no source)";
        // with an index: the STALE names on a line of their own, the index whole, then the rows it does not name. Without
        // one: every row on its own line, a stale one marked there (review row 268: never a name twice, never "...: a, b:")
        var full = indexRecord?.Body is { } b
            ? head + Names("STALE - the memory file changed since it was imported (read the file, or re-import the lane)",
                           rows.Where(r => r.Status == "stale").Select(r => r.Name).ToList(), module) +
              $"\nThe lane's curated index, record #{indexRecord.Id}:\n" + b.Trim() +
              Names("Imported, not named in the index", rows.Where(r => !NamedIn(b, r.Name)).Select(r => r.Name).ToList(), module)
            : string.Join("\n", new[] { head + ":" }.Concat(rows.Select(r => $"- record #{r.Id} [{r.Kind}] {r.Name} - {r.Description}" +
                (r.Status == "stale" ? " [STALE - the memory file changed since it was imported]" : ""))));
        if (room is null || full.Length <= room) return full;
        var note = $"\n... [legacy memory cut at the session-start limit - kor start --module \"{module}\" --text for all]";
        var minimal = $"LEGACY MEMORY: {rows.Count} imported rows cut at the session-start limit - kor start --module \"{module}\" --text";
        if (room < head.Length + note.Length + 200) return minimal;
        return full[..(room.Value - note.Length)].TrimEnd() + note;
    }

    private static string Clip(string s, int max, string note) =>
        s.Length <= max ? s : s[..Math.Max(0, max - note.Length - 1)].TrimEnd() + " " + note;
}

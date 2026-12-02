# CODEX-START-PAGE - a session start that fits: records as counts + newest 10, the board on two pages, the resume whole

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker 2, session 91f2ac3d, 1 Dec 2026; board row 2092's plan, the start-page job
Ian chose; approved through the Framework Coordinator, record #147049). Every statement below is a claim: check each
against the code before you rely on it.

Worktree: `C:\VIsual Studio Projects\Operations-start-page`, branch `start-page` at origin/develop 09f31815. Work ONLY
here. Commit here; do not push, do not install kor, do not change any `.claude/settings.json`, hook or git hook, do not
write any database (SELECT only). Expected size: four renderers extended in place, two option checks, one enroll-check
block, cases in the existing test files. About 45 minutes.

Cost: 1 Codex run, about 45 min; reads only this worktree and (SELECT) KorStandards through the built kor.

## Why
Each SessionStart hook's text is capped near 10,000 chars (`StartRender.HookBudget` 9,900). Framework's start is 12
hooks, 84,070 chars, measured 1 Dec 20:0x with the installed kor 1.0.0+3f935f77 (`--hook`, additionalContext length):
record 9,841 (its RESUME cut at 3,000 of 3,338), state 1,495, memory --index pages 9,543 / 9,480 / 9,333 / 9,654 /
2,935, records pages 9,659 / 9,655 / 8,601 / 0, board 3,874 (COMPACT of 16,224: done-when, blocked-on and budget
dropped). The six other repos' boards are COMPACT in 3 of 6, their memory page cut in 6 of 6, their record part cut in
3 of 6. Ian chose (row 2092 start-page job): the record id/name lists move behind `kor recall` / `kor start --part
records --text`; the start shows per kind a count AND the newest 10 ids+names (never a bare count - record #132652:
a section collapsed to a count hid 107 records); Office decisions stay WHOLE; the board gets a second page instead of
COMPACT; the RESUME is whole; a warning when a last declared page passes about 9,000 chars.

## What exists - extend in place, build nothing parallel
- `Kor.Operations.Framework/Start/StartRender.cs`: `Record` (50-108, the section ladder and `cutOrder` at 82),
  `RecordsLine` (196), `RecordsPage` (215-321, the records pages and their width ladder), `RecordGroups`/`PageOrder`
  (333-344), `Memory` (377-407), `Office` (609-646, its `index` branch 611-633 - unchanged here), `Legacy` (671-695, its
  `index` branch 674-677), `ResumeText` (487-512; `ResumeCap` 3,000 and `ResumeKeep` 1,500 at 31-32).
- `Kor.Operations.Framework/Start/BoardState.cs`: `BoardRender.Render` (226) and `Rows` (240-312): full text, else
  the COMPACT width ladder (295-310); the tail (owed, guards, plan steps) keeps its room (244-249); `CachePart` (206).
- `Kor.Operations.Framework/Start/StartOptions.cs` (`--page/--pages` allowed only on memory/records at 36).
- `Kor.Operations.Framework.Cli/Program.Start.cs` (part dispatch 51-182; an empty memory/records page prints nothing,
  181).
- `Kor.Operations.Framework/Enroll/EnrollCheck.cs` `SettingsFindings` (243-289: memory pages 1..M complete at 270-276,
  records pages / small start at 279-287; `RecordsPages` 124).
- Tests: `StartSplitTests`, `StartPagesTests`, `StartTests`, `BoardTagTests`, `BoardWaitTests`, `StartPlanStepsTests`,
  `EnrollCheckTests` in `Kor.Operations.Framework.Tests`.

## The change
1. RECORDS SUMMARY. A new option `--newest N` on `kor start --part records` (a whole number >= 1; refused on any other
   part, and refused together with `--page`/`--pages`, with a plain message as `StartOptions` gives today). With it,
   ONE page (with `--hook` capped at the budget like the other parts):
   - `SideHead(module, "RECORDS, newest N per kind", readAt)`;
   - one line: the module's current sourced records are not all listed at start; per kind its count and the newest N;
     records for a task: `"<exe>" recall --module "<m>" "<task in plain words>"`; every record: `kor start --module
     "<m>" --part records --text`; one body: `"<exe>" memory --module "<m>"`;
   - for every group of `RecordGroups` in `PageOrder` order plus OTHER: `<TITLE> (<count> current, newest <min(N,count)>):`
     then `- #<id> <name>` newest first by Id; a group with more than N ends `... and <count-N> more (kor start ... --part
     records --text)`; a group with none: `<TITLE>: 0 current.` The same record set as `RecordsPage` (current, not file
     memory, not the five questions, not a resolution), names masked as there.
   - If even this does not fit the budget (a module with very long names), drop the newest-N lists from the bottom group
     up, keeping each group's count line - never cut a line in half, and say so in one line.
   - its own cache entry: today the cache name is built at `Program.Start.cs:142` as `records{page}of{pages}` / `all`,
     so a `--newest` run would share `records1of1all` with `--part records --text` and a late hook could serve the full
     list. Key it `records-newest{N}` (a case proves a late `--newest` hook serves the summary, not the full list).
   `RecordsPage` (no `--newest`) is unchanged byte for byte. The split record part's `RecordsLine` (196) then names the
   new part ("on the session-start part 'KNOWN AT START - RECORDS, newest N per kind' beside this one") - keep its counts.
2. LEGACY MEMORY in the memory index. In `Memory(..., index: true)` WITH a budget (the hook) only: the LEGACY MEMORY
   group prints its head with the count, the newest 10 `- #<id> <name>` (` [STALE]` kept), then `... and <n> more: kor
   start --module "<m>" --part memory --index --text` when there are more. Without a budget (`--text`) every row, as
   today. OFFICE DECISIONS whole, OFFICE LESSONS and OTHER OFFICE RECORDS ids+names: unchanged. Without `--index`: unchanged.
3. RESUME WHOLE. `ResumeText` level 0 prints the chosen resume WHOLE (no cap) and the other recent resumes; level 1 cuts
   at `ResumeCap` (3,000) + others; level 2 at `ResumeKeep` (1,500) + others; level 3 at 1,500 without others (the floor
   is unchanged: the first 1,500 always survive). In `Record`'s `cutOrder`, the resume is cut only after every other
   section except STATE NOW is at its floor (today it is cut before events reach theirs). The cut note stays.
4. BOARD PAGES. `kor start --part board --page N --pages M` (allowed by `StartOptions`; `--page/--pages` still refused on
   record and state). Without `--page/--pages` every byte is as today. With them:
   - the FULL text (every row with done when / budget / blocked on / due, as `Rows` builds it) is split at whole ROWS (a
     row's lines are never split across pages) into pages of at most budget minus a head room; the prefix (head line,
     waits, the goal line, per-owner line) is on page 1; the tail (owed, guards, plan-steps lines) is on the LAST page
     the content needs and keeps its room there.
   - page 1's head line is the board's head line today with ` - page 1 of <K>` appended (K = pages the content needs, at
     most M). Page 2+ starts `THE BOARD (continued), page <n> of <K> - <owners or tag as on page 1>` - it must NOT start
     with the page-1 head (a self-test reads the first board line as its header).
   - only when the full text needs more than M pages: the COMPACT width ladder (160 ... 0) runs over the rows packed into
     M pages, as `RecordsPage` narrows its width ladder; the COMPACT line says it. A page past the content prints nothing:
     add `"board"` to the early return at `Program.Start.cs:181` (today memory/records only), with a case through the CLI
     path, not only the renderer.
   - each page its own cache entry (`CachePart` + page), so a late board shows that page's last good text, not page 1's.
   - a status other than live (`!! BOARD ... !!`) is on EVERY page, as its FIRST line (before the "(continued)" head);
     page 2+ still never carries the page-1 head line.
5. NEAR-FULL WARNING. On `--hook` output of the LAST WIRED page of memory, records (paged) and board, and on the state
   part: when its text passes 9,000 chars, or the content continues past the last wired page, the page ends with one line
   `!! START PART NEAR FULL: <part> page <M> of <M> is <n> of 9,900 chars - wire page <M+1> (--page <M+1> --pages <M+1>
   on every <part> hook in .claude/settings.json)` (state: `... the STATE NOW section is <n> chars - shorten it`). The
   line counts inside the 9,900 (room is reserved for it; content is cut at a whole line to make room, with the existing
   cut note). Not on the record part (it has its own ladder and cut notes) and not on `--text`. A page served from the
   start cache carries the warning exactly as it was written - never added a second time, never dropped (a case).
6. ENROLL-CHECK. `SettingsFindings`: board hooks with `--page` must cover pages 1..M of the M they declare (as memory at
   270-274); a records `--newest` hook counts as the records being wired - put it in the EXISTING pages-or-small-start
   branch (137-138, 279-287) beside the recall alternative, not as a third branch; a settings file mixing a records `--newest` hook with records `--page` hooks is one finding. Nothing
   else there changes.
7. Header comments on every changed class: what it covers, what it does not, and one same-class fault it would not
   catch (office rule 11). At least: a single board row longer than a page; a module whose newest-10 names alone pass
   the budget; the warning fires only where a hook is wired.

## Cases first (commit A), then the change (commit B), then the response (commit C)
FIRST, before anything: the full `Kor.Operations.Framework.Tests` suite ONCE at 09f31815 with a trx logger (the base),
alone, nothing else running. Commit A alone, red at 09f31815 (say how many and which are red), pure where possible,
hand-built `StartSide` / `BoardRow` lists in the style of `StartSplitTests` and `BoardTagTests`, made-up ids and names
only (no real record, commit or session id):
- records `--newest 10`: a kind with 0, 1, 10 and 25 records; every count right; exactly the newest 10 by Id; the
  "and 15 more" line; the 0-kind line; `RecordsPage` output unchanged on the old cases;
- legacy in the memory index: 3 rows -> all 3; 25 rows -> newest 10 + "and 15 more"; `--text` -> all 25; STALE kept;
- resume: a 3,400-char resume renders whole on a record part with room; under pressure events/stale reach their floors
  before the resume is cut; the first 1,500 chars survive at the floor;
- board pages: a board whose full text is 16,000 chars on `--pages 2` -> two pages, every row whole with its done-when,
  each row once across the pages, tail on page 2, page 2's first line not the page-1 head; on `--pages 1` -> today's
  COMPACT byte for byte; a board that fits one page on `--pages 2` -> page 1 full, page 2 empty; 3 pages of content on
  `--pages 2` -> the ladder, every row listed;
- warning: last wired memory page at 9,100 chars warns; at 8,000 not; content past the last wired page warns; never on
  `--text`; the warned page is still <= 9,900;
- options/enroll: `--newest` on board refused; `--newest` with `--page` refused; board page 2 without page 1 is a finding;
  `--page` on board accepted.
Then commit B. Never amend A.
- PLAIN `git commit` only. NEVER `git write-tree` / `commit-tree` / `update-ref`, `--no-verify`, `-c core.hooksPath=...`
  or any way around a hook (record #146349). If a hook refuses, stop and report it.
- Proofs one at a time: the touched test classes by filter, then the full suite ONCE alone at the end, compared by name
  with the base (`kor testdiff` two-file mode).
- Measure: with the BUILT kor from this worktree (`Kor.Operations.Framework.Cli` bin, Release), from
  `C:\VIsual Studio Projects\Framework`, print the additionalContext length of: record; state; memory --index pages 1..5
  of 5; `--part records --newest 10`; board `--owner Framework --plan "docs/RESET-PLAN.md#Steps, in order" --plan
  "docs/HANDOVER.md#IAN'S PLAN"` at `--page 1 --pages 2` and `--page 2 --pages 2`. Compare with the before-numbers above
  and give the total. SELECT only; no write to any database (the record part's live run writes freshness - use `--text`
  lengths for the record part instead and say so).

## Write ONE response file
`docs/codex/CODEX-START-PAGE-RESPONSE.md`, committed last: what each part now prints, the cases red/green by name, the
targeted and full-suite numbers + testdiff, the measured sizes before/after, rule 11 lines, and anything wrong in this
brief. Say plainly that nothing is wired: the `.claude/settings.json` changes in the seven repos are a separate later
step by the worker, not yours.

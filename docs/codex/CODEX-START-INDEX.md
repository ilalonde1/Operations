# CODEX-START-INDEX - the MEMORY part of a session start as an index (board row 2196 part B)

Worktree: `C:\VIsual Studio Projects\Operations-start-pages`, branch `start-pages` at Operations develop 00bc8115.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change any settings or hooks, do not
write any database (SELECT only). Expected size: one flag, one column, three renderers extended in place, one
enroll-check finding, cases in the existing test files. About 30 minutes.

## Why (board row 2196; Ian's choice 20 Nov, record #135738; his go 30 Nov, record #144655)
A session start prints the module's memory through SessionStart hooks, each capped near 10,000 characters. Framework
wires ONE memory page; the memory part is about 77,000 characters, because the 177 Office records are printed with
their whole descriptions. A session therefore sees 25 of 177 Office records and none of the lane's imported memory.
Ian chose: titles of every record at start, bodies read on demand; an Office LESSON becomes one line; his own
DECISIONS stay whole.

## What exists - change it in place, build nothing parallel
- The lane-records half ALREADY EXISTS and is not part of this brief: `StartRender.RecordsPage`
  (`Kor.Operations.Framework/Start/StartRender.cs` 217-323) narrows down a width ladder to `- #<id> <name>` (the `-1`
  rung, line 238). Measured 30 Nov on the installed kor: wired at 3 pages it lists 503 of 503 Framework records.
- `StartRender.Memory` (379-408): `WriteLine` (410-413), then `Office(office, 0, exe, capOverride: int.MaxValue)`
  (612-626: every Office row as `- record #<id> [<kind>] <name> - <description>`), then `Legacy` (651-671: the
  curated index body whole, then names it does not hold), cut into pages by `Chunk` (416), head `SideHead`, a cut
  note on the last wired page when the content needs more.
- The Office rows and the lane rows arrive in `StartSide` (`Start/ModuleState.cs`: `StartRecord` line 10,
  `StartSide` line 53, `FromFileMemory` line 25, `OfficeLane` line 65).
- Live checks: the view `KorStandards.brain.vw_LiveCheck` (KOR.Drafter db/172: a check is live only while it is not
  retired AND its lesson is live), read today by `Kor.Operations.Framework/Enforce/CheckStore.cs` (29, 37) and
  `Kor.Operations.Framework.Cli/Program.Knowledge.cs` (220). Use the view, never the table with your own filter.
- The CLI: `Kor.Operations.Framework.Cli/Program.Start.cs` (the `--part` list at 36-37; how `--pages-wired` is
  refused on the wrong part at 52).
- enroll-check: `Enroll/EnrollCheck.cs`, `SettingsFindings`, the memory-pages block at 290-295.

## The change
1. A flag `--index` on `kor start --part memory`. On any other part it is refused with a plain message, as
   `--pages-wired` is. WITHOUT `--index` every byte of the memory part is as it is today, `--hook` and `--text`, for
   every module: six repos stay on the old wiring until Ian has looked at Framework's page.
2. `StartRecord` carries whether the record has a live brain.Check: its Id is a `MemoryId` in `brain.vw_LiveCheck`.
   Read it where the Office rows are read, on the same connection (one more result set), into a nullable init
   property (as `CreatedAtUtc` is - hand-built test records keep compiling). Three states, not two: has one, has
   none, NOT READ (null: the query failed, the login may not read the view, or it was not asked). A failed read is
   NOT READ on the page, never an exception and never a guess. A `[check: ...]` citation in a description, a hook
   path or a board row is NOT a brain.Check and is not looked at here - which is why the groups are named as below.
3. With `--index`, `Memory` prints, in this order (extend `Memory`, `Office`, `Legacy`; no new part, no new file of
   rendering code):
   a. the `SideHead` line, then ONE line: this is an index - an Office decision is whole, every other record is its
      id and name; one record's body: the `kor_brain.py show --lane <lane> --name <name>` command `WriteLine` names;
      records for a task: `"<exe>" recall --module "<module>" "<task in plain words>"`; and `WriteLine`'s sentence
      that new memories go into the DB.
   b. `OFFICE DECISIONS (N, whole, newest first):` every Office row of kind `decision`, as today:
      `- record #<id> [decision] <name> - <description>`.
   c. `OFFICE LESSONS WITH A LIVE brain.Check (N, newest first):` one line each: `- #<id> <name>`.
   d. `OFFICE LESSONS WITH NO brain.Check (N, newest first):` one line each: `- #<id> <name>`.
      When the checks were NOT READ, c and d are ONE group: `OFFICE LESSONS (N, checks not read, newest first):`.
   e. `OTHER OFFICE RECORDS (N, newest first):` every other Office row: `- #<id> [<kind>] <name>`.
   f. `LEGACY MEMORY (N rows imported from the file memories - weigh them below every sourced record; ids and
      names):` every imported lane row (`FromFileMemory`; the index record itself left out), newest first:
      `- #<id> <name>`, a stale one followed by ` [STALE]`. The curated index body is NOT printed in this mode. A
      lane with none keeps today's `LEGACY MEMORY: none - ...` line.
   A group with no row prints `<TITLE>: none.` The Office index record (`ModuleState.IndexName`), if one exists, is
   not printed in this mode and is not a row of any group. Newest first = by Id, descending.
4. Paging is unchanged: whole lines through `Chunk`, `MEMORY, page N of M`, the cut note on the last wired page.
   Names and descriptions go through `SecretGuard.Mask` as today.
5. enroll-check, ONE new finding: the SessionStart `--part memory` hook entries of one settings file either all
   carry `--index` or none do (a mixed set prints pages cut from two different texts). Nothing else there changes.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 00bc8115 (say how many are red), pure, in the style of `StartSplitTests` and
`FileMemoryTests` (hand-built `StartSide`; made-up ids and names only - no real record, commit or session):
- index mode over Office decisions, lessons with and without a check, a finding, a reference, and imported rows (one
  stale): every row's id is on the pages exactly once; each decision line holds its whole description; no lesson,
  other or legacy line holds a description; the five group heads carry the right counts; newest first in each;
- the same rows cut into pages of a small budget: no line split, the pages' lines in order equal the unpaged text's
  lines, and with too few pages wired the last one ends with the cut note;
- checks NOT READ (null) -> the one lessons group with its head; and one case that the check read failing at the
  seam you add gives NOT READ and leaves the rest of the part unchanged; a lane with no imported rows -> today's none line; an
  Office index record present -> not printed, not counted;
- a name or description holding a secret-shaped value -> masked;
- DIFFERENTIAL (office rule 11): for the same rows, `Memory` WITHOUT `--index` equals, byte for byte, the text the
  code at 00bc8115 gives - pin that text from the unchanged code in commit A, before `Memory` is touched (this case
  is green in A and must stay green in B);
- `--index` with `--part records`, `state`, `record`, `board`, `pages` -> refused, nothing printed to stdout;
- enroll-check: all memory entries with `--index` -> no finding; none with it -> no finding; mixed -> the one finding.
No existing test should need changing; if one does, list it in the response with the reason.

## Proof and hand-back
- Run ONLY the `Start*`, `FileMemory*` and `EnrollCheck*` test classes of `Kor.Operations.Framework.Tests` (filter on
  the class-name prefix), at base and after. Do NOT run the whole project and do NOT run `kor testdiff`: the
  coordinator runs the full suite alone afterwards. Use `set -o pipefail` or do not pipe a dotnet command.
- Some live tests are red at base (the coordinator expects `StartPagesLiveTests`, `FileMemoryLiveTests`,
  `StartSplitLiveTests` and `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`): take the list from
  YOUR base run's output, not from this line, report each by name before and after, and do not fix or loosen them.
- Time: report the median of 20 runs, before and after, of the memory part from the worktree's own build
  (`start --module Framework --part memory --page 1 --pages 1 --text` with a temp `--cache-dir`, never the installed
  kor), and after only, the same with `--index`. If the check read adds more than 0.10 s to the median, say so
  plainly and stop there.
- Hand back `docs/codex/CODEX-START-INDEX-RESPONSE.md`: commits A/B/C; each case red-then-green; test counts; the
  query you added; the timing; and, in its own section, what this covers, what it does not, and one same-class fault
  it would still miss (office rule 11). Start from: a lesson enforced by a hook or a test path, not a brain.Check, is listed under NO brain.Check; a check
  that exists but refuses nothing counts as a check; a
  record whose name says little is found only by recall; the lane's own lessons are not split by check (they are on
  the RECORDS pages); a start printed from the cache is as old as that cache.

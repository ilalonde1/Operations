# CODEX-STATE-NOW-AGE - kor start says when STATE NOW is older than the lane's newest decision

Worktree: `C:\VIsual Studio Projects\Operations-state-now-age`, branch `state-now-age` at Operations develop 3bc87583.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only; the tests' own rolled-back writes are allowed). Expected size: one git read, one
column, one pure function, one line in one renderer, one test file. About 30 minutes.

## Why (board row 1475)
A cold session answered from a handover STATE NOW that ordered two pieces of work one way; a decision recorded in
that lane half an hour later ordered them the other way, and `kor start` showed both as current. Wanted: the STATE
NOW part names the newest decision recorded after the handover's last commit, so a fresh session knows which wins.

## What exists - change it in place, build nothing parallel
- `Kor.Operations.Framework/Start/StartRender.cs`, private `StateNow(h, module, level, whole)` (lines 430-445) builds
  the block: the heading "STATE NOW - the module's current state, from its handover at HEAD (...)" (435), then the
  uncommitted-changes line (437), then the section. ALL three renderers call it: `State` (356-366, `--part state`, the
  part wired in Framework, Operations and KOR.Drafter today), `Record` unsplit (line 66, `--text` / `--part all`) and
  `PagesBody` (`StartPages.cs:38`). Put the new line in `StateNow`, once, so all three carry it.
- `Start/HandoverState.cs`, `Read` (36-55): resolves (repo, path) at line 38 from the lane's `_five-questions` git
  citation, else `<module>:docs/HANDOVER.md`; knows HEAD's sha (`Git.HeadFast`, 41) and the blob (44). It reads NO
  commit time, and `Commit` is HEAD, not the commit that last changed the file. It runs up to three git processes
  today (44 rev-parse, 46 cat-file, 49 hash-object - only when the working file exists), each under `t` = 3 s (43);
  a fourth (`rev-parse HEAD`, `Git.cs:218`) when the repo is a linked worktree, whose `.git` is a file.
- `Capture/Git.cs`: `Run` (23) gives null on any failure; `Exec` (33) gives exit code and `Expired` apart.
- The records: `Start/ModuleState.cs` reads `brain.vw_ModuleState` (the lane is its `Module` column; the view already
  leaves out retired and superseded rows) through `RecordColumns` (308-310) into `StartRecord` (10-12) with
  `ReadRecords` (404-412). The view HAS `CreatedAtUtc` (datetimeoffset); `RecordColumns` and `StartRecord` do not carry
  it. Lane rows and Office rows arrive as separate lists (`ReadSide` 319-335, `Read` 147-190, `Batch` 389-402).
  The open-issues result set (393-394) has its own column list and also goes through `ReadRecords`.
- Clock: `ModuleState.cs:235-240` (`JustCompacted`) only DESCRIBES the trap (this PC's clock against KOR-APP01's);
  the code has no clock allowance to reuse. One reading on 29 Nov put the two clocks under 1 s apart. Limits:
  `StartRender.HookBudget` = 9900 (line 30); `PageRoom` = 9200 (`StartPages.cs:28`).

## The change
1. `HandoverState.Read` also reads the time of the commit that last changed the handover file as of HEAD: the
   committer date of `git log -1 <HEAD sha> -- <path>` in ISO form with its offset, parsed to a `DateTimeOffset`.
   `<path>` is the one line 38 resolved - never a hard-coded name. Use `Git.Exec` with `t`. Carry the result on
   `HandoverState` as two init properties (the positional constructor is used by hand in the tests - do not change
   it): the time, or WHY it could not be read (timed out / failed / no output / unparseable - say which).
   Neither set = not asked (a test's hand-built handover): no line.
2. `CreatedAtUtc` reaches `StartRecord` as an init property (nullable), added to `RecordColumns` and read in
   `ReadRecords`; keep the open-issues set reading correctly. A record with no time is never counted as newer.
3. One pure function (handover, the lane's records) -> the line or null. Newer = `Kind == "decision"`,
   `Status == "current"`, in the LANE list only (never the Office list), `CreatedAtUtc` later than the commit time
   by MORE than the allowance. Compare instants (`DateTimeOffset`), never local text.
4. The allowance is its own named constant, 2 minutes, with a comment saying why: the commit time is a PC's clock,
   the record time is KOR-APP01's; inside it the order of the two is not known. Do not reuse `JustCompacted`.
5. The line, directly under the heading (before the uncommitted-changes line):
   `STATE NOW is older than decision #<id> <name> (<its time, as Stamp (151) prints>): that decision wins where they
   differ - read it.` Several newer: name the NEWEST and add ` and N more: #a, #b` - at most 5 ids in all, newest
   first, N the true count. Hold the whole line under 400 characters (a name is at most 120).
6. Git could not be read: ONE line in the same place, `STATE NOW's age could not be checked (<why>): a newer decision
   in this lane may overrule it.` Never the "older" line, never silence (board row 1521's class).
7. It survives a trim: in `State` the cut takes only from the section (line 364), in `Record` the lines above the
   `switch` (438) outlive every level, on the pages it is line 2 of block 1. Prove each in a case. A STATE NOW
   that was not read (`Section` null, 433-434) gets no age line. Nothing is refused; nothing else changes.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 3bc87583 (say how many are red), pure, in the style of `StartSplitTests` and `StartStateTests`
(hand-built `HandoverState` / `StartSide`; made-up ids and names only - no real record, commit or session):
- a current decision newer than the commit -> the line, naming its id, name and time, under the heading, in all
  three renderers; none newer -> no line; three newer -> the newest named, "and 2 more: #a, #b"; seven newer -> 5 ids;
- a newer FINDING, lesson or reference only -> no line; a newer decision with Status stale -> no line;
- a newer decision present only in the Office list, or with another lane's Module -> no line;
- commit time not read, with a why -> the could-not-check line with that why, and not the "older" line;
- a decision 1 minute newer -> no line; 3 minutes newer -> the line; one instant written with two offsets -> equal;
- `State` over the budget (a 15,000-char section) -> at most `HookBudget`, the line present, the cut note last;
  `Record` at `HookBudget` with every section at its floor -> the line present; page 1 of `BuildPages` holds it.
- One throwaway-repo case, as `StartTests.cs:392-409` builds one (no hooks, no signing): the handover committed,
  then a later commit that does not touch it -> the handover's own commit time, not HEAD's; the same for a handover
  under another name, reached through a `_five-questions` record citing `docs/LEAD-HANDOVER-x.md`.
- One live case on a rolled-back unit of work in a `zz-test-` lane: a superseded decision and a retired decision,
  both newer -> no line (the view drops them); a live newer decision -> the line, with the time the database gave.
  No existing test should need changing; if one does, list it in the response with the reason.

## Proof and hand-back
- Run ONLY the nine `Start*` test classes of `Kor.Operations.Framework.Tests` (filter on the class-name prefix), at
  base and after. Do NOT run the whole `Kor.Operations.Framework.Tests` project and do NOT run `kor testdiff`:
  another job's suite may be running on this PC, two at once collide in the live database, and the coordinator runs
  the full suite alone afterwards. Use `set -o pipefail` or do not pipe a dotnet command.
- `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` is reported red at base (about 3.9 s against
  2.82): confirm it in your base run and report it by name before and after - do not fix or loosen it.
- Time: this change ADDS one git process to every start that reads the handover. Report the median of 20 runs,
  before and after, of (a) the state part from the worktree's own build (`start --part state --text` with a temp
  `--cache-dir`, never the installed kor) for Framework and KOR.Drafter, and (b) that test's own load-and-render;
  same folders before and after (a worktree costs one more git run). If the added median is over 0.15 s, say so
  plainly and stop there - do not trade the could-not-check line for speed.
- Hand back `docs/codex/CODEX-STATE-NOW-AGE-RESPONSE.md`: commits A/B/C; each case red-then-green; test counts;
  the timing; and, in its own section, what this covers, what it does not, and one same-class fault it would still
  miss (office rule 11). Start from: a decision that does not contradict the handover is flagged all the same; a
  handover re-committed without being rewritten silences the line; a decision whose source file changed (Status
  stale) is missed and one re-recorded later (a new CreatedAtUtc) is flagged; an Office-lane decision that
  overrules a module's handover is never named; a start printed from the cache is as old as that cache.

# CODEX-START-PAGE-2 - the fix round: the RESUME as its own start part, whole

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker 2, session 91f2ac3d, 1 Dec 2026), the ONE fix round of CODEX-START-PAGE
(board row 2092's start-page job, approved through the Framework Coordinator, record #147049). Every statement below is a
claim: check each against the code before you rely on it.

Worktree: `C:\VIsual Studio Projects\Operations-start-page`, branch `start-page`, on top of your round 1 (c9e709ed). Work
ONLY here. Commit here; do not push, do not install kor, do not change any `.claude/settings.json`, hook or git hook, do
not write any database. Do NOT run the full test suite (the worker runs it); run the touched classes by filter.

Cost: 1 Codex run, about 30 min; reads this worktree and (SELECT) KorStandards.

## Why
Ian chose "RESUME full" (the start-page job). Round 1 made `ResumeText` level 0 whole and moved the resume's cut after
every other non-state section's floor - and the second reader found it is still cut on the very module it is for: the
live Framework record part at 22:02 (`kor start --module Framework --part record --hook`, this worktree's Release
build) printed `... [resume cut at 1500 of 2775 chars ...]`, because the fixed floors already fill 9,900 by themselves:
header (~390), FIVE QUESTIONS, the STALE ids (245 ids), UNVERIFIABLE (205 ids, 1,904 chars on its own line), the RECORDS
line, the parts line. Collapsing those id lists to a count is not allowed (record #132652: a section collapsed to a count
hid 107 records). So the resume gets a 9,900 of its own, as STATE NOW, the memory and records pages already have (each
SessionStart hook's text is capped on its own - Claude Code caps each hook's additionalContext separately, board row 1198).

## The change (extend in place; same patterns as `--part state`)
1. `kor start --part resume`: one side part, read-only like state/memory/records (`Program.Start.cs` side-part branch,
   ~129-147): `SideHead(module, "RESUME", readAt)`, then `ResumeText(..., level 0)` WHOLE (the chosen resume, LAST SESSION
   END, the other recent resumes). With `--hook`: capped at the budget - if longer, cut at a whole line with a note naming
   `kor start --module "<m>" --text`, and the round-1 near-full warning applies to it as it does to state. Its own cache
   entry (`resume`). The resume CHOICE must be exactly the record part's (same `ResumeChoice`, same source/session rules -
   read how the record part gets `s.Resume` and reuse that path; if the side read (`ModuleState.ReadSide`) does not load it,
   extend ReadSide, do not write a second chooser). The plan review found: `ReadSide` (`ModuleState.cs` ~325-353) reads no
   resume rows; the resume candidates and the last session end are two SELECTs in the record part's batch (~161-179) - move
   them into ONE shared constant both parts run; ReadSide also needs the hook's `Start` (session, source, transcript) and
   must call `NewestCompactSummary(start.TranscriptPath)` (~181) exactly as `Read` does, or `ChooseResume` (~260-311)
   picks differently for a `compact` start.
   Cache: key the resume cache by module AND session (a late part served from cache must never give one session another
   session's resume); say in the response whether the record part's cache has the same exposure (do not change it here).
2. `kor start --part record --resume-part`: in the SPLIT record part, the resume section becomes ONE line - `RESUME:
   LaneState #<id> (written <stamp> by <who>, session <id>) is on the session-start part 'KNOWN AT START - RESUME' beside
   this one; all: kor start --module "<m>" --part resume --text` (or `RESUME: <why>` when none is chosen) - and LAST SESSION
   END / other recent resumes move to the resume part. WITHOUT `--resume-part` the record part is byte-for-byte as round 1
   (repos keep working until their settings add the resume hook). `--resume-part` only on `--part record` (StartOptions;
   register it in CommandOptions as you did for --newest). The record part is split only under `--hook`
   (`Program.Start.cs` ~96); with `--text` the record part is whole and already holds the resume, so `--resume-part --text`
   is IGNORED (the whole text keeps the resume) - a case proves it.
3. `PartsLine` names the resume part when `--resume-part` is given.
4. EnrollCheck `SettingsFindings`: a record hook with `--resume-part` and no SessionStart `kor start --part resume --hook`
   in the same settings is one finding ("the resume is on no part"); a resume hook without `--resume-part` on the record
   hook is one finding (printed twice). Nothing else changes.
5. Header comments (rule 11) on what changed: covers / does not / one same-class miss (at least: a resume longer than
   9,900 is still cut, now with the whole page to itself).

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at c9e709ed (say how many): resume part prints a 2,775-char resume WHOLE with LAST SESSION END and
the other resumes; a 9,950-char resume on --hook is cut at a whole line with the note and stays <= 9,900; the record part
with --resume-part holds the one RESUME line and no resume text, under the same floor pressure that cut it today (a
fixture with 245 stale + 205 unverifiable ids); without --resume-part the record part is unchanged from round 1 (compare
bytes on the EXISTING StartSplitTests and StartTests fixtures, not only new ones); the resume part and the record part
choose the SAME LaneState on a fixture with several candidates, for a `startup` AND a `compact` source; a late resume part
served from cache for session B never shows session A's resume; options: `--resume-part` on board refused, `--part resume --page 2` refused; enroll: record --resume-part
without a resume hook = finding, both present = none. Then commit B. Never amend A. PLAIN `git commit` only; NEVER
`git write-tree` / `commit-tree` / `update-ref`, `--no-verify`, `-c core.hooksPath=...` (record #146349).
Measure, as in round 1 (read-only: the resume part reads only; for the record part use your round-1 read-only proxy with
split + resumePart): Framework resume part length and whether it is whole; record part length with --resume-part.

## Write ONE response file
`docs/codex/CODEX-START-PAGE-2-RESPONSE.md`, committed last: the parts' output, cases red/green by name, targeted numbers,
the measurements, rule 11, anything wrong here. Nothing is wired: settings are the worker's later step.

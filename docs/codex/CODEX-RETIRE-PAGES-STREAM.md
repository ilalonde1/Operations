# CODEX-RETIRE-PAGES-STREAM - cut the unused `--part pages` start stream and what only it needs (board row 2196 part B)

Worktree: `C:\VIsual Studio Projects\Operations-pages-cut`, branch `pages-cut` at Operations develop 389a6367.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). This job DELETES; it adds no feature. About 45 minutes. Do NOT run the full test
suite (the coordinator runs it alone).

## Why (Ian's choice 20 Nov, record #135738: "retire the unused --part pages stream and its tests"; go 30 Nov, #144655)
"THE PAGES" (board row 1569) printed a module's whole memory as one stream of up to 40 hook pages, with a gate that
refused the first work tool until every page was held. It is wired in 0 of 7 repos' `.claude/settings.json` (counted
30 Nov: `--part pages` 0, `--pages-wired` 0, `start-gate` 0, `kor.exe read` 0). The start now carries the memory as
an index (`--part memory --index`, shipped today) with bodies by `kor recall`. Three live tests of the dead stream
are red: `StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring` for Framework, KOR.Drafter and,
since today, Operations ("Operations needs 41 pages, 40 are wired").

## What exists (read at 3f227fc7 by a helper; check each line yourself before cutting)
- `Kor.Operations.Framework/Start/StartPages.cs`: 10-170 is the stream (`PagesSnapshot`, `PageRoom`, `PagesHead`,
  `PagesBody`, `FullEntry`, `PageRows`, `BuildPages`, `Page`, `ShortNote`, `ReadPageCommand`, `WholePages`,
  `PagesLine`, `PagesWiring`, the `StartPages.Shared` snapshot cache); 172-251 is `BodyRead` = `kor read`.
- `Start/StartRender.cs`: `Record`'s `pages` parameter and `ResumeText`'s `onPages` (50, 67, 70, 75, 489-505).
  `Chunk` and `SideHead` are SHARED with the memory, records and state parts: keep them.
- `Start/ModuleState.cs` 373-405: `ReadPages` (pages and start-proof), `ReadBodies` (`kor read`).
- `Start/StartGate.cs` (217 lines): the pages gate. SHARED and must survive: `Lifted`, `MaxDenials`, `NextDenied`,
  `ReadLines`, `Decision` - used by `start-docs` (`Program.Start.cs` 247-294, `Start/StartDocs.cs` 23, 121-137).
- `Enroll/EnrollCheck.cs`: `PagesWired` and the `onPages` block (18-19, 124-126, 249-276, and the `onPages` terms in
  298-304).
- `Start/ColdProof.cs` and `Kor.Operations.Framework.Cli/Program.StartProof.cs` (`kor start-proof`): they BUILD a
  cold session on the pages wiring (`Wiring()` writes `--part pages` / `--pages-wired`, `Grade` counts page heads).
- CLI: `Program.Start.cs` - the `pages` branch, `--pages-wired`, `SharedPages`, `ReadVerb` (218-233), `StartGateVerb`
  (320-383); line 104 `StartGate.Rearm(...)` is the pages gate - DELETE it and `StartGate.Rearm`; line 105
  `StartDocs.Rearm(...)` re-arms start-docs on a compact start - KEEP it. `Program.cs` - dispatch, the flag
  list and help text for `read`, `start-gate`, `start-proof`, `--pages-wired` (78, 81, 85, 145, 584-603).
- Tests: `StartPagesTests.cs` (renderer, gate, ColdProof, enroll and 3 live methods); rows naming `"pages"` in
  `StartAgeTests.cs` (55, 74, 81, 131, 165, 177, 221-229), `StartSplitTests.cs` (348; `Record` callers at 61, 166),
  `StartPlanStepsTests.cs` (253).
- NOT part of this: `Context/ReadGuard.cs` (its "pages" are PDF pages); the env var `KOR_START_GATE` (start-docs
  reads it too - leave it).

## The cut
1. REMOVE the stream: `--part pages`, `--pages-wired`, everything in `StartPages.cs` 10-170, `Record`'s pages
   parameter and `onPages`, `ModuleState.ReadPages`, the `EnrollCheck` pages parts. After the cut `--part pages` and
   `--pages-wired` are refused like any unknown part or option.
2. REMOVE the pages gate: the `start-gate` verb and `StartGate`'s decision logic. LEAVE `StartGate.cs` holding only
   the shared members - `Lifted`, `MaxDenials`, `SameRefusal`, `NextDenied`, `ReadLines`, `Decision` - so that
   `StartDocs.cs` and the start-docs lines of `Program.Start.cs` stay byte-identical: `start-docs` must refuse and
   lift exactly as today. Do not move them.
3. REMOVE `kor start-proof` (`ColdProof.cs`, `Program.StartProof.cs`): it proves a wiring nobody runs.
4. REMOVE `kor read` (`BodyRead`, `ReadVerb`, `ModuleState.ReadBodies`): only the pages text and the pages gate told
   a session to run it; bodies are read by `kor recall` and `kor_brain.py show`. Before deleting, grep the worktree
   for any other caller or any text that tells a session to run `kor read`; if you find one outside the stream,
   STOP on this item, leave `kor read` in, and report it.
5. Update `Program.cs` dispatch, flag list and help text so no removed verb or option is named (grep the whole
   file for `pages`, not only the lines listed). Comments elsewhere that name `kor read` or THE PAGES: reword them or
   keep them on purpose, and list them in the response. Say in the response that `KOR_START_GATE` now lifts only
   start-docs. In step 6, the shared-helper tests stay where they are if the helpers stay in `StartGate.cs`.
6. Tests: delete the tests that exist only for what was removed; MOVE the tests of the shared helpers
   (`NextDenied`, `Lifted`, the start-docs logging case) into `StartDocsTests`; in every theory that lists the parts,
   drop the `"pages"` row and keep the others. List every test deleted, moved or edited, by name, with its reason.
7. Nothing else changes. In particular the parts `record`, `state`, `memory` (with and without `--index`),
   `records`, `board` (with and without `--plan`) print every byte as before.

## Cases first (commit A), then the cut (commit B), then the response (commit C)
Commit A, before anything is deleted:
- DIFFERENTIAL pins (office rule 11), green in A and green after B: for one hand-built `StartSide`, the exact text
  of the `record` part (the split form the hooks use), the `state` part, the `memory` part without `--index`, the
  `memory` part with `--index`, and the `records` part. If such pins already exist (the start-index job added two),
  name them and add only the missing ones;
- `start-docs` behaviour pins for the five shared helpers, if `StartDocsTests` does not already hold them: an unread
  doc refuses, a read lifts, the denial count stops at `MaxDenials`;
- red in A, green in B (each pin states the exit code and the message, the same as any unknown part, option or
  verb gives today): `--part pages` refused; `--pages-wired` refused; `kor start-gate`, `kor start-proof` and
  `kor read` are unknown verbs; `kor --help` names none of them; enroll-check gives no pages finding for a settings
  text that wires `--part pages` beyond "unknown part" if you add one - say which you chose and why.
Commit B is the deletion. No behaviour of a kept part may change: if a pin moves, stop and report.

## Proof and hand-back
- Run ONLY the `Start*`, `FileMemory*`, `EnrollCheck*` and `StartDocs*` test classes, at base and after.
  `set -o pipefail` or do not pipe a dotnet command. From YOUR base run list every test red at base by name. Expected
  after the cut: the three `StartPagesLiveTests` cases are gone with their class; `FileMemoryLiveTests`,
  `StartSplitLiveTests` and `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` are still red and are
  NOT yours to fix or loosen in this job.
- Report: lines and files deleted (`git diff --shortstat`), test methods deleted / moved / edited (counts and
  names), and the size of the built `kor.dll` before and after.
- Hand back `docs/codex/CODEX-RETIRE-PAGES-STREAM-RESPONSE.md`: commits A/B/C; the pins and that they held; test
  counts; anything you left in and why; and what this loses - start from: `kor start-proof` was the only tool that
  ran a cold session and graded what it received; `kor read` printed bodies whole for a subject, X of Y; a repo
  could no longer be moved to the whole-memory start without rebuilding it.

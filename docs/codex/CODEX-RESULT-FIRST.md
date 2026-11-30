# CODEX-RESULT-FIRST - PushBack RULE 5: a run's status is told only after its result was read this turn

Worktree: `C:\VIsual Studio Projects\Operations-result-first`, branch `result-first` at Operations develop 07c8c6cf.
Work ONLY in this worktree. Commit there (normally - the installed git hooks' own capture writes are allowed); do not
push, do not install anything, do not change any `.claude/settings.json`, do not write any database yourself (the
tests' own rolled-back writes are allowed). **Do not run the full test suite** (the coordinator runs it alone
afterwards); run the PushBack / recall test classes by `--filter`. About 60-90 minutes, most of it the dry run.

## Why (board row 1646, item 5 of Ian's 15 issues - "result first")
Ian, 4 Nov 12:3x: "do whatever you need to quash that instinct. How many fucking times do I need to ask???" The rule
(Framework `docs/OVERLORD-ROLE.md` "The result first", point 1): a run's status is told only after its gates or exit
result were read THIS TURN, led with them; a new file is not a result. The case that day: a run reported to Ian from
its PDF with its failed gate unread. Measured 30 Nov 00:0x: nothing refuses it today - `kor recall --replay <that
transcript> --push-back` with the installed kor gives `{"replies":45,"refused":0}`; RULE 3 (DID) only checks
first-person "opened/read/looked at" and any earlier read clears it.

## What exists (verify every line number)
- `Kor.Operations.Framework/Recall/PushBack.cs` (394 lines): the Stop check. RULE 1-4 in its header (lines 6-35);
  RULE 3's `ReadReport` (~line 169), `IsReadingCall` (~260), `ReadRefusal` (~268), the turn/refusal window (~287),
  `Decide`. Each refusal fires once per session per key and never when the Stop hook is already active.
- `Kor.Operations.Framework.Cli/Program.Recall.cs`: `kor recall --replay <transcript.jsonl> --push-back [--last N]`,
  `RecallSearchReplay` (~line 310-321) - in-memory, prints to stdout, writes nothing. This is the dry-run tool: use it,
  do not build another.
- Capture/TurnCapture.cs (`LastTurn`, ~line 138) if the turn's tool calls are needed in another shape.
- The LIVE hook loads the transcript history only when `BuildProposals` or `ReadClaims` finds something
  (Program.Recall.cs ~line 193), and returns before judging when `stop_hook_active` is set (~line 188).
- Wiring: the Stop hook `recall --hook --push-back` is already required in every KOR repo by `kor enroll-check`
  (EnrollCheckTests enumerates it). No settings change is needed or allowed.

## The change
1. **RULE 5, RESULT**, beside RULE 3 in `PushBack.cs`, run from `Decide` and from the replay path. It fires when the
   reply states the OUTCOME of a named run or job: a sentence pairing a run/job/build/suite/test-run reference (e.g.
   "run 22", "the run", "the 31218 job", "the suite") with an outcome word (passed, failed, finished, completed, is
   done, succeeded, produced, is green/red, shipped, N of M ...). Keep the trigger the OUTCOME claim itself: a sentence
   that says the result was NOT read ("I don't have its gate count", "not read yet") is honest and must NOT fire.
2. It is satisfied when, after the last human prompt (this turn), a completed tool call read that run's RESULT: a
   Read/Bash/PowerShell call whose target or command names a gate/gates file, a console log (`*.console`, `*.log`),
   a trx / test-result file, a verdict/`-last.txt`/response file, or a build/test command whose own output carried
   its exit/result line (`dotnet test`, `dotnet build`, `kor testdiff`, `python -I *_test.py` ...). A PDF, a PNG, a
   file listing (`ls`, `dir`, Get-ChildItem), a `git log` or a process list is NOT a result read. Earlier turns do not
   count (unlike RULE 3) - the rule is "this turn".
3. Refusal text: name the run and the outcome sentence, say which result to read (gate file / exit line / console log)
   and to lead the reply with it as X of Y, and name the check owed. One behaviour only: the existing once-per-key
   ledger and the `stop_hook_active` early return stay as they are, so a claim is refused at most once per session
   (no loop, no second text). Do not add a new store.
4. The live hook path: extend the history-load condition (Program.Recall.cs ~193) so an outcome-only reply loads the
   turn's history too - otherwise `Decide` sees an empty history and refuses even when the result was read.
5. Header (office rule 11): extend the PushBack summary with RULE 5 - what it covers, what it does not (at least: a
   result read in an earlier turn and recapped; a status relayed from another session's message; "run 23 started"
   backed by a process check; the result read is NOT tied to the named run - reading another run's gate or any
   unrelated log clears the claim), and one same-class fault it would still miss.

## Cases first (commit A, red at base), then the change (B), then the dry run (C), then the response (D)
Unit cases in the existing PushBack test style (find them: `Kor.Operations.Framework.Tests/*PushBack*Tests.cs` or
the recall tests): outcome claim with no result read this turn -> refuse; with a gate-file Read this turn -> allow;
with a `dotnet test` whose output carried the result line -> allow; with only a PDF/PNG read -> refuse; with only an
`ls` -> refuse; result read in the PREVIOUS turn only -> refuse; "I don't have run N's gate count" -> allow; quoted or
code text -> allow; the same claim twice -> second Stop not refused; and one HOOK-PATH case (through the live
`recall --hook --push-back` entry, not `Decide` with supplied history): an outcome-only reply whose turn read the gate
file -> allow, and the same reply without the read -> refuse.

## The dry run (the bar: Framework docs/GUARDS-BAR.md point 2 - every refusal of legitimate work named)
Run `kor recall --replay <t> --push-back` (the built kor from this worktree, not the installed one) over every
top-level transcript `C:\Users\ilalonde\.claude\projects\*\*.jsonl` modified in the last 30 days (not `subagents`
folders; about 3,400 files - measure the time on 20 first and say the total). Write ONE local file (git-ignored, e.g.
`obj/result-first-dryrun.tsv`): transcript, line, rule, the refused sentence (cut to 200 chars), the turn's tool
calls in short, and YOUR judgment `right` / `wrong` with a reason of under 15 words. Report: RULE 5 refusals X, judged
right R, wrong W, each wrong one by transcript:line in the response, and the RULE 3 and RULE 4 counts before and
after (they must not change; the replay path runs only rules 3 and 4 today, so add RULE 5 to it and say so - rules 1-2
are not counted by this dry run). If W > 0, narrow the trigger and run again, at most twice; say what you narrowed. If RULE 5 refuses more
than 60 replies in 30 days, say so - that is too many to judge and the trigger is too wide.

## Proof and hand-back
- Red first, then green: the filtered PushBack/recall classes, totals quoted before and after. Every build/test
  command you pipe sets `set -o pipefail` or is not piped. `tools/verify_built_strings.py` (or the UTF-16 grep the
  repo uses) shows a new RULE 5 literal in the built DLL.
- `git diff --stat 07c8c6cf..HEAD`: PushBack.cs (and the replay path if it needed a change), its tests, this brief,
  the response.
- Hand back `docs/codex/CODEX-RESULT-FIRST-RESPONSE.md`: commits; before/after totals; the dry-run counts and the
  wrong-refusal list; the runtime added to one Stop check (median of 20, before vs after); the header text.

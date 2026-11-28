# CODEX-PROPOSE-AFTER-SEARCH - a reply may not propose building something with no search behind it

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a). Ian 28 Nov: "Why can't we get this very basic concept
enforced?" / "I JUST KEEP GETTING THE RUNAROUND AND THIS NEVER GETS IMPLEMENTED". ONE deliverable. Expected Codex run time: 20-30
minutes. This brief comes from a Claude session - the kind this rule controls; check every statement against the code.

GOAL: office rule 1 ("search before you build; say what you searched") applies to a PROPOSAL in a reply, not only to creating a
file. DONE WHEN: the cases below are red first, then green; the bounded replay table is written with every refusal judged; the
push-back tests stay green. BUDGET: one session; C# in PushBack.cs, its caller and their tests; no full suite (the coordinator
runs it). NOTE: `PushBack.Decide` (:96) today receives only the reply, the ranked records and the refused key - it must also be
given the turn's tool calls, so its caller (`Kor.Operations.Framework.Cli/Program.Recall.cs`, the --push-back path) changes too.

The hole (verified 28 Nov): `tools/claude_prior_art_guard.py` fires on a Write of a new file; `plan_review_guard.py` on a helper
brief or a board row; `Kor.Operations.Framework/Recall/PushBack.cs` RULE 1 only when a proposal or question sits near a
recorded Ian decision it does not name (it does not judge contradiction, :20-21), RULE 2 on "you saw". Nothing checks a reply that proposes to build or add something. The real case: session 5151ee2a
(`C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Framework\5151ee2a-*.jsonl`), jsonl line 3640: the reply
proposes "a check ... the plan review ... would refuse a Codex brief ..." with ZERO tool calls in that turn - while the record
already held that rule five times. Ian: "You proposed it without looking???"

BUILD - RULE 4, SEARCHED, in `PushBack.cs` (EXTEND it; same Stop hook `kor recall --hook --push-back`, no new hook line, no new
file but tests):
1. Trigger: a reply sentence that proposes to BUILD or ADD something - reuse `IsProposal`/`ProposalText` (:61-66) and require a
   build/add word in the proposal sentence (build, add, write, create, extend, wire, a new check/guard/hook/rule/tool/verb/
   script/table/brief, "the fix is", "the fix that would hold"). The existing Proposal regex (:35) matches "the fix is" but
   NOT "the fix that would hold is a check" - the headline case - so rule 4 needs its own trigger pattern that does; do not
   widen RULE 1's. A question to Ian with no build word is not this rule.
2. Passes when the SAME TURN (since the last human prompt; use `Kor.Operations.Framework/Whole/WholeTranscript.cs` to read the
   turn's tool calls - do not write a parser) holds at least one search call - Grep, Glob, a Bash/PowerShell grep/rg/findstr/
   git grep/git log -S/ls/dir, a SQL SELECT, `kor recall`/`kor memory` - AND the reply says what was searched (a sentence
   holding searched / looked / grep / found / checked + what). Otherwise refuse ONCE (same once-per-key and stop-active rules as
   RULE 1), saying: search for what already exists, then say what you searched and found (office rule 1).
3. Skips: quoted text, code spans and fences, negations ("I am not proposing"), a proposal that only repeats one this session
   already made after a search earlier in the transcript (say how you tell), replies under `MinReplyChars` stay skipped.
CASES FIRST, committed alone (`propose after search A: cases (codex)`), red on 43d3d399: the 5151ee2a L3640 reply with its
turn (refuse); the same reply with a Grep call added to the turn and a "searched X, found Y" sentence (allow); a question to
Ian with no build word (allow); a quoted proposal (allow); "I am not proposing a new tool" (allow). Then the change
(`propose after search B`).
REPLAY (bounded): `kor recall --replay` extended for rule 4 over exactly these three transcripts' main-session replies:
5151ee2a, cdd9af72 (`...Framework\cdd9af72-*.jsonl`) and Operations a4053fa7 (`...Operations\a4053fa7-*.jsonl`). Output EVERY
reply rule 4 would refuse (transcript, line, the proposal sentence) and judge each right or wrong yourself; give the counts.
Fix a wrong class cases-first once, replay again, then stop and report.
LIMITS: worktree `C:\VIsual Studio Projects\Operations-propose-after-search`, branch `propose-after-search` at 43d3d399;
`git -c core.hooksPath=<an empty folder>` from the first command; no push, install, settings/hook change, database write. Run
only the PushBack/Recall test classes, not the full suite. Response `docs/codex/CODEX-PROPOSE-AFTER-SEARCH-RESPONSE.md`,
committed last: the forms supported and not, cases red/green, the replay table with judgements, timing of the Stop hook before
and after (median of 20 real payloads), what it does not cover and one same-class miss. The coordinator holds back real moments
(the 27 Nov re-proposals) for the check.

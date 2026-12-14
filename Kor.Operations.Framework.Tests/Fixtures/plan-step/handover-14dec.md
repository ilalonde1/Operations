# The Framework - HANDOVER

## IAN'S PLAN - READ THIS FIRST, EVERY SESSION (refreshed 21 Nov 2026 11:3x BCDT, `date` read 11:32:50, session b6568d08)
13 DEC MEND (session f4029ff8, Ian's overnight go #151653): history moved out of this block to '## HISTORY OF IAN'S PLAN' right below it, word for word, so this block is the plan only. MEND is office-wide (#151652): keep what is right; identify, then fix, then mend only that.
Ian 21 Nov: "I need this duly noted so we don't get lost in the woods again ... I CAN NOT AFFORD to BUILD MORE PARALLEL
DUPLICATE code." This block is the plan. It stays at the top; STATE NOW blocks go BELOW it. A session that changes a step's
status edits THIS block. The original plan text is the 18 Nov block further down ("THE JOB NOW - Ian's plan, in order").

ROLES: session fa93ad77 (Framework) is the coordinator/manager from 21 Nov 19:19 (`date`), Ian "yes"; b6568d08 handed
over and stopped (its transcript kept tripping kor whole). ONE manager only. Ian opens ONE worker session; the coordinator writes
its every brief, checks its every result against the source, and reports to Ian only at done or for his decision.
NOTHING STARTS WITHOUT IAN'S GO (Ian 20 Nov: "Don't start anything").

THE RULES FOR EVERY STEP BELOW
- EXTEND OR CUT, NEVER BUILD PARALLEL. Each step starts from the inventory below; a brief that adds a new tool, guard,
  verb or script names what it searched and why nothing listed can be extended. Default answer is: extend or cut.
- NO NEW BOARD ROWS OR RECORDS unless Ian asks. Work goes on the existing row named for the step.
- ONE STEP AT A TIME. Finish, prove, close; then the next.

THE PLAN (Ian's order 1, 5, then 2, 3, 4, 6; statuses read 21 Nov 11:3x)
1. Commit, review, push all repos - DONE. 21 Nov: Framework, Operations, KOR.Drafter 0 unpushed (Operations 12 and
   KOR.Drafter 10 uncommitted files in the shared checkouts, other lanes' - not this plan's).
5. Framework rebuild - DONE 23 Nov 16:42 (row 2248 closed, `date` 16:41:42). Ian 23 Nov 16:3x: "This is about BUILDING THE
   FRAMEWORK that mitigates your shorcomings - not about solving the issues each app ... is having ... Framework is the
   assembly line and the apps are the cars", then "Yes to all". The line is proven on B1_L04: it refused to release a model
   with 669 lb of unapplied load (model-audit-14, 6 of 14, no --deliver). The model's defects are Virtual Drafter's (row 2249).
   Risk tiers (below) stay NOT BUILT - Ian's call whether they join the 15 issues. History of the step:
   [13 Dec mend: this step's history is under '## HISTORY OF IAN'S PLAN' below, moved word for word; the plan keeps only its status lines.]
2. Board triage - DONE 20 Nov (280 of 280 judged; docs/board-triage-2026-11-20/). 233 rows still open across all owners.
3. Noisy guards - DONE 22 Nov 16:14 (all named guards, Codex-reviewed, live). History: Marked done 19 Nov ~12:30 (look retired, absence log-only, bash rule 7;
   [13 Dec mend: this step's history is under '## HISTORY OF IAN'S PLAN' below, moved word for word; the plan keeps only its status lines.]
4. KOR.Drafter guards - DONE 22 Nov 16:40 (all proven live in KOR.Drafter). History: MOSTLY WIRED (read 21 Nov in KOR.Drafter .claude/settings.json): commit_scope_guard,
   board_time_guard, run_sample_guard present; content search before a brief not checked.
   [13 Dec mend: this step's history is under '## HISTORY OF IAN'S PLAN' below, moved word for word; the plan keeps only its status lines.]
6. C# port and dead-file cleanup - ON HOLD, and now AFTER the 15 issues (Ian asked 23 Nov 16:41:33, his prompt's time in
   capture event #65631; answer: the Drafter's
   port is the Drafter's car (row 1392, groups 2197-2205; port-merge-19nov last commit 20 Nov 06:20); the framework's part
   is the line - the no-new-Python gate (kor-drafter-python exists for the Drafter) to every app repo, and its own Python
   (Framework tools 20 + Operations guards 11, 17 one-off .py under docs/lanes) moved to kor. Ian 23 Nov 16:47:35 (event #65634): "Let's
   address the 15 issues - those directly affect the way the port and everything else going forward is done").

NOW: THE 15 ISSUES (docs/THE-PRIZE-AGENTIC-DEV-ISSUES-2026-11-19.md, map at its line 41). Ian 23 Nov, before `date` read 16:51:35: "Yes to
all three, go - although don't contrain the budget for codex. If you need it to do more - let it do it". Coordinator
framework-31; one worker; Codex builds every guard change (Ian 22 Nov, record #137842). Codex still gets a BOUNDED
ASSIGNMENT per item (scope, files, cases - #119315 stands); what Ian lifted is the effort/pass budget within it.
METHOD, every item: (1) a real failure case from a transcript, one held back from the builder; (2) extend or cut what the
map names, never a parallel build; (3) proven live on the held-back case; (4) measured: refusals judged right/wrong over
3 days, a mostly-wrong guard is narrowed or cut; (5) the issue's existing row closed with that evidence, then the next.
Budget per item: one fix round after Codex (Codex itself unbounded); over that, stop and ask Ian.
BASIS (`python -I tools/guard_log.py week` in Framework, run 23 Nov between 16:47:35 and 16:51:35): 22 guards, 899 refusals, 52 judged right, 149 wrong, 698 unjudged; kor-whole
199 (0 right), look 139 (0 right). Row 2248 had budget 1 KOR-210 run + 2 Codex passes and used 4 runs over 3 days; nothing
stopped it.
ORDER (Ian's yes 23 Nov):
 1. Issues 12 cost + 5 goal - enforce each board row's Budget: count runs / hours against it and refuse the next
    expensive step (KOR-210 send ...) when spent until Ian says go; extends run_sample_guard + the board. Row 2138.
    STATUS 23 Nov 21:04: SHIPPED + LIVE 19:03 (kor budget; Operations 7d759ec1). MEASURING to 26 Nov ~19:00. OWED: the
    KOR.Drafter send-set.ps1 -Row wiring (the Drafter's door) and the live Budget-raise proof. See STATE NOW 23 Nov 21:04.
 2. Issue 3 whole-view - kor whole round 5 (list in STATE NOW UPDATE 14:35); no refusal may block a session forever.
    STATUS 23 Nov 21:04: SHIPPED + LIVE 20:35 (round 5; Operations 206615f3, kor 1.0.0+206615f3). MEASURING to 26 Nov
    ~20:35. One false-refusal class left + 5 review MINORs = the round-6 list (STATE NOW 23 Nov 21:04).
    NEXT: item 3 - STARTED 24 Nov, see its STATUS line.
 3. Issue 15 coordination - a coordinator that edits project files or builds is refused (lesson #138344); a row's Owner
    checked against the repo the work is in. Rows 2240, 1933.
   [13 Dec mend: this step's history is under '## HISTORY OF IAN'S PLAN' below, moved word for word; the plan keeps only its status lines.]
 4. Issues 1 + 2 memory/context - STATE NOW cannot fall behind its UPDATEs; the handover carries reasons. Rows 1475, 1560, 1808.
 5. Issues 6 + 4 - result first (row 1646); judge look/absence, keep what catches, cut the rest.
 6. Issue 13 drift - the push-back hook (worked 23 Nov, surfaced #135746) to lessons with no check. Row 2047.
 7. Issue 9 reuse - the no-new-Python gate to every app repo + new-files-vs-reused count. Row 1392 (port runs after this).
 8. Issue 10 symptom - the hard-problem lane on kor stall. Row 2251.
 9. Issue 11 tests - the 9 red Framework.Tests (row 2196); held-back cases. Row 1989.
10. Issues 8 + 14 - age/stall check on Ian-approved rows; a check on share/folder changes. Rows 1311, 2072, 2138.
11. Issue 7 not an engineer - route a question to engineer / reviewer / Ian before it reaches Ian. Row 2318 (opened 23 Nov on Ian's yes, blocked on items 1-10).
   STATUS 13 Dec (from the plan page of 2 Dec, mended 13 Dec): items 1, 2, 4, 7, 9, 10 shipped; 3 and 6 shipped then partly reopened 4 Dec (below); 5 parked, its row-9657 part NEXT; 8 waiting (row 2251); 11 last (row 2318). 14 Dec 02:2x: item 5's row-9657 part DONE (wording gates judged and narrowed, absence on artifacts, all live); item 3's row 9648 DONE; item 6's start-docs part DONE (its 'order names no step' part still open). See STATE NOW 13 Dec.

4 DEC: "THE FRAMEWORK FIX" (Ian 4 Dec 11:2x, board row 9657) IS THE REST OF THIS PLAN, NOT A SECOND ONE (Ian "go" 4 Dec 11:5x,
after framework-9f wrote a parallel 7.1-7.9 list without reading this block). FRAMEWORK PAUSED 4 Dec 12:0x (#150965) until
Ian resumes it. Steps 3, 5 and 6 are REOPENED for the parts below only (their lines above still read DONE / ON HOLD for
everything else). Terms for all of it: row 9641 (cp1252) closes on the plan_review port; read the source-look WIP
plan_review_guard.py before that port; Codex reviews the finished system; installs only with no Revit run in flight (D12).
Row 9657's parts, placed on the steps above:
- Item 5 (issues 6+4) - NEXT. Judge the wording gates on oversight.GuardRefusal (inventory: lanes/2026-12-04/GATES-INVENTORY.md,
  14 wording + 16 plumbing + 55 work gates); keep what catches, cut the rest; absence claims (#150931) rebuilt on artifacts
  (a claim about a session needs a ListAgents that turn), replacing the LOG-only absence guard. Row 1646 (result first)
  stays parked until Ian gives a fresh design.
- Item 6 (issue 13 drift) - REOPENED (#150952/#150953): an order that names no step of THIS block is refused (plan_review);
  and kor start-docs must deliver THIS block whole at session start (Framework .claude/settings.json:362 lists only STATE
  NOW, Five questions, BUILD-PLAN - that is how 4 Dec's session skipped it).
- Item 3 (coordination) - helper briefs carry counted scope, minutes, a progress line per item (row 9648).
- Step 5's line (the assembly line) - deliverable gates (#150929): F4 mechanism, a module's expensive step refuses input
  with no gate PASS; each module wires its own.
- Step 3's review gates - kor_review's other-session skip must not depend on CLAUDE_CODE_BRIDGE_SESSION_ID (#150949).
- Step 6 (port, framework part) - one gate system in C# in kor enforce, listed by a new `kor gates`; Python guards ported,
  then deleted, their tests replayed against the C#; the no-build-before-look gate (uncommitted WIP in worktree
  Framework-source-look: blind_look_check +454, plan_review_guard +128 lines).
- DONE 4 Dec 11:49 (row 9657 Evidence): hole 1 (new .py via /c/ path after mkdir -p) NOT REAL, live kor refuses it; hole 2
  FIXED, brain.Check #3980/#3981 replaced by #6826/#6827 (reads of \\KOR-FS01\git allowed, writes refused; check-test 33 of
  33). Known miss: a pipe into Remove-Item - goes to step 6 as a C# guard.

WHAT ALREADY EXISTS - CHECK HERE BEFORE ANY BRIEF (read 21 Nov 11:3x)
- kor (Operations, C#, C:/KOR-Operations/kor/kor.exe; `kor --help` for all): start, start-docs, start-gate, start-proof,
  state, record, recheck, read, recall (+ --push-back, --job), repeat, enforce + check-add/check-retire/check-test/checks,
  issue/check/resolve, capture-start/-tool/-compact/-check/-end/-git, context, whole, stall, testdiff, spend, statusline,
  enroll-check, launch, fresh, migration-lint, secret-scan, events, memory, ping.
- Framework tools/ (20 Python): board_render, board_time_guard, claude_board_guard, claude_promise_guard,
  commit_proof_guard, commit_scope_guard, plan_review_guard, kor_review, kor_handover, kor_task, kor_brain(+_import),
  lane_row, guard_log, guard_locks, scorecard, stage_gate, blind_look_check, framework_selftest, add_g5_hooks.
- Operations tools/ guards (11 Python): absence, api, asked, bash, bash_sample, grep_sample, instrument, look,
  prior_art, run_sample, sql_schema (+ claude_prompt_recorder).
- Product side (KOR.Drafter): takeoff model-audit (--deliver), acceptance manifest (158 fixtures + 21 holdout, sha
  e0ca3b75), work/_runner/run-set.ps1 (KOR-210 runner).
- Store: KorStandards oversight.Commitment (board), oversight.Review, brain.Memory/Event/LaneState/Check.
- Wired in Framework: 57 hook lines (.claude/settings.json) - the full list is that file.


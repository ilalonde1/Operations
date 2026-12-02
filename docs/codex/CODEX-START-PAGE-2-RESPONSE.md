# CODEX-START-PAGE-2 response

Implemented in `C:\VIsual Studio Projects\Operations-start-page`, branch `start-page`.
Goal: give RESUME a whole start part, preserving the old record rendering until explicitly opted in.
Done when: red cases committed first, implementation green on touched classes, SELECT-only measurements, this response committed last.
Budget: one Codex run, about 30 minutes; this worktree and KorStandards reads.

Commit A: `ae2670ff` (cases and round-one fixture hashes). Commit B: `bd193499` (implementation).
This response is commit C. A was not amended. Every commit used plain `git commit`.
No push, installation, settings change or hook change. Wiring remains the worker's next step.

`--part resume` now reads the shared resume candidates and last session-end SELECT batch and calls the
same transcript-aware `ReadResume` / `ChooseResume` path as the record read. It renders level zero on
its own page. Over-budget hooks drop whole lines, keeping the module-specific full-text command and
near-full warning inside 9,900 characters. Text mode stays whole.

`--part record --resume-part --hook` prints one RESUME pointer and names the side part. The resume body,
last session end and other resume references are on the side part. Without the flag the old bytes are
preserved; with `--text` the flag is accepted and the unsplit renderer retains the resume.
For a compact summary not yet stored, the pointer says "not yet a LaneState", never a fictional LaneState #0.

RESUME cache identity includes module and session, hashed together, plus the existing hook/text split.
Names such as `a/b` and `a?b` cannot collide through filename sanitization. Without a session, a per-call
key prevents cross-session reuse. **The record cache has the same cross-session exposure described in
the brief:** it remains module-only, unchanged here. Its cached resume or pointer may belong to another
session; changing the flag also does not invalidate a previously cached record rendering.

Enrollment adds one finding for a missing resume hook on an opted-in record, or for duplicate resume
delivery when the record is not opted in. Pairing uses valid SessionStart hooks in the same module.

**Cases and targeted results**

The red run used unchanged production code on `8c12aefd`; `git diff c9e709ed 8c12aefd --stat`
shows only the 68-line brief, so the production code was exactly round one's `c9e709ed`.
The final red run was 14 failed / 2 passed / 0 skipped. Reflection makes missing new contracts assertion
failures rather than compilation failures. The pressure case first confirms the old 1,500-character cut,
then fails on the missing new renderer overload.

| StartResumeTests case | Cases | A red run | B final run |
|---|---:|---|---|
| Resume2775IsWholeWithEndAndOtherResumes | 1 | Fail | Pass |
| ResumeHookCapsWholeLinesWithModuleCommandAndWarns (9,950 and 8,800) | 2 | Fail | Pass |
| SplitRecordPointerKeepsEveryIdUnderTheReportedFloorPressure | 1 | Fail | Pass |
| NoChosenResumeExplainsWhyAndTextIgnoresResumePart | 1 | Fail | Pass |
| SharedReadChoosesTheSameResumeForRecordAndSide (startup; compact stored; compact transcript) | 3 | Fail | Pass |
| LateResumeCacheNeverCrossesSessions (A/B; sanitization collision) | 2 | Fail | Pass |
| ResumeOptionsAreScopedAndNotPaged | 1 | Fail | Pass |
| EnrollmentRequiresTheResumePair (flag only; side only; both) | 3 | Fail | Pass |
| EnrollmentRequiresTheResumePair (neither) | 1 | Pass | Pass |
| WithoutResumePartExistingFixturesAreByteIdenticalToRoundOne | 1 | Pass | Pass |

The compatibility case compares SHA-256 of UTF-8 output for **21 renderings of seven existing fixtures**
from `StartTests.BigState` and `StartSplitTests.State`: split hook, unsplit budgeted and unbudgeted text.
Only minute-resolution clock stamps are normalized. The snapshots were captured before any production edit.
The pressure fixture has 245 stale and 205 unverifiable IDs, plus a long fixed five-questions citation to
reproduce the floor pressure; those counts alone in a minimal synthetic header did not force a cut.

Final filtered run: **74 passed / 0 failed / 0 skipped**, about 5 seconds of test execution:

| Touched class | Passed |
|---|---:|
| StartResumeTests | 16 |
| StartTests | 40 |
| StartHookFailureTests | 6 |
| StartRetirementTests | 12 |

The last two classes and StartTests needed their exact supported-part error strings extended with
`resume`. The frozen old validator remains unchanged; its comparison explicitly allows that message extension.
One intermediate run caught a typo in that comparison's expected string; correcting it produced the final green run.
The initial pressure fixture was also adjusted before commit A so it actually reproduced the reported cut.
No full suite, live write tests or solution build ran. All builds were Debug and limited to the Framework test project
and its Framework/CLI references. The build had zero warnings and errors; `git diff --check` passed.

Commands run from this worktree:

```powershell
dotnet build Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.StartResumeTests' --logger 'trx;LogFileName=red.trx' --results-directory TestResults/start-page-2 -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.StartResumeTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartTests.|FullyQualifiedName~Kor.Operations.Framework.Tests.StartHookFailureTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartRetirementTests' --logger 'trx;LogFileName=final.trx' --results-directory TestResults/start-page-2 -nologo
pwsh -NoProfile -File TestResults/start-page-2/measure.ps1
```

The TRX files, baseline capture helper, measurement helper, decoded output and sizes JSON are in ignored
`TestResults/start-page-2/`. The complete measured outputs are also included below in this committed response.

**Measurements**

Measured 1 December 2026 at 22:26 local (-07:00), using this worktree's Debug assemblies/executable.
Confirmed the new renderer's UTF-16 literal exists in the built assembly before measuring it.
`BrainDb.OpenRead(Brain, snapshot: true)` -> `ModuleState.Read` with query-check cap zero ->
`StartRender.Record(..., budget: 9900, split: true, resumePart: true)` was the record proxy.
`Fresh.Written = false`, zero check lines and zero pending checks; the transaction was disposed without commit.
The side read used the same SNAPSHOT transaction for selection comparison. The separate real resume CLI hook
also returned live content. No record CLI invocation was used because its normal execution writes freshness.

| Output/property | Result |
|---|---:|
| Actual resume hook decoded additionalContext | 4,343 chars |
| Read-only resume renderer on the comparison snapshot | 4,343 chars |
| Chosen resume body | 3,275 chars, whole |
| Chosen LaneState, record and side startup reads | #32005 in both |
| Other recent resumes | 5 |
| Last session-end | event #84087 |
| Record proxy with resumePart | 7,765 chars |
| Record proxy without resumePart, same read | 9,317 chars; resume still cut |
| Stale / unverifiable IDs retained in new record output | 245 / 207 |
| Compact read, supplied local transcript | both chose id 0, identical summary text |

The brief's earlier 2,775-character live resume and 205 unverifiable rows have changed: the current
resume is 3,275 characters and this read had 207 unverifiable rows (freshness was partial at its five-second cap).
The synthetic case still pins the requested 2,775 / 245 / 205 scenario. Counts and output lengths here are
decoded .NET string lengths, not JSON byte counts. Record lengths use `exe: "kor"` in the read-only proxy.
The candidate fixture exercises several rows including an ineligible newer compaction, a working session,
the starting session's stored compaction, and a newer transcript. The live comparison additionally exercises
both actual SQL entry points with several candidates present.

**Rule 11 and boundaries**

The fault class is resume content being lost or misattributed across independently budgeted session-start parts.
Headers in StartResumeTests, StartRender, Program.Start, ModuleState/StartSide, StartCache, StartOptions,
CommandOptions and EnrollCheck describe their coverage and limits; the touched older test headers retain or
extend their existing coverage statements.

The checks cover full/cut rendering, pointer-only split output, old fixture bytes, shared source/session/transcript
selection, session-isolated fallback, option scopes and paired declarations. They do not prove installed hook
delivery, every possible database state, or synchronization between independent hook snapshots. A resume longer
than 9,900 is still cut, now with the whole page to itself; a hook absent from settings cannot warn. A LaneState
written between two independent reads may change the selection even though both run exactly the same chooser.
The shared-reader fixture does not test SQL candidate acquisition by itself; the read-only live comparison covers
that path for this snapshot. Text-ignore behavior is asserted at the renderer boundary and accepted by option validation.

Prior-art search covered `tools/`, `docs/codex/`, the existing start/render/cache/enrollment code and tests,
the prior response's read-only proxy, and matching start/measurement tooling under `../KOR.Drafter/db/tools/`.
The existing state part, shared chooser and prior proxy supplied the implementation and measurement patterns.
No replacement chooser or second database-access utility was introduced.

One constraint conflict in the brief: mandatory plain commits run the existing `.git/hooks/post-commit`, which
calls the installed `kor capture-git post-commit --hook`; that code records git events and checks freshness.
It was left intact and was not bypassed. The read-only guarantee above applies to task tests, measurements and
the new resume part, not to that existing automatic commit hook. No direct SQL mutation was issued.

Scorecard: one Codex run; zero full-suite reruns; zero requested user decisions; failures caught by checks were
the red contracts, the initially insufficient pressure fixture and the expected-message typo. Token/dollar cost
was not exposed. Review improvement: keep the round-one byte snapshots and the shared reader path as explicit
gates so future part splits cannot silently alter old installations or choose another session's resume.

**Complete measured resume output (4,343 characters)**

```text
KNOWN AT START - RESUME - module 'Framework' (a session-start part beside the record part 'KNOWN AT START' and THE BOARD; read 2026-12-01 22:26).
RESUME - LaneState #32005, written 2026-12-01 22:18 by ilalonde kor state (session 91f2ac3d-a1b3-4ca2-b6fa-2ac7d13b9788); chosen: source startup: the newest from a session that did work in this module (a state write):
Framework Worker 2 (session 91f2ac3d, no bridge id: commits carry NO Claude-Session trailer), worker for the Framework Coordinator, ORDER 1 (row 2092 plan, Ian's go #147049). 1 Dec 21:5x. Ian 21:4x via Coordinator: TWO Codex at once allowed (each own worktree), full suites ONE at a time on this PC.
Codex QUEUE (mine one at a time; 2 total on the PC): start-page RUNNING, then 2, 3, 6; job 1 check slots in when PID 39444 exits. Waiter bg task b2j25lpo0 on PIDs 36528/39444.
 1. START-PAGE: Operations-start-page branch start-page, brief docs/codex/CODEX-START-PAGE.md b5e6979c (GO+accepted). Held-back: scratchpad start-page-heldback.md. After ship: wire settings in 7 repos (Framework: records --newest 10 replaces records pages 1-4; board --page 1/2 --pages 2; memory re-measured; six others same + memory --index) and fix Framework/tools/framework_selftest.py hook_kind to skip board --page >1.
 2. MACHINE-LOCK: Operations-machine-lock branch machine-lock, brief CODEX-MACHINE-LOCK.md b1e8caed (GO+accepted). Migration 195 APPLIED by Coordinator 20:2x (KOR.Drafter 86655b1d). After ship: send-set.ps1/fetch-set.ps1 onto kor via kor-drafter-a8 (their repo), purpose string 'ETABS/SAFE run-on-210 set <Tag>'.
 3. LANES: Operations-lanes branch lanes-on-board, brief CODEX-LANES-ON-BOARD.md 42df040e (GO+accepted). After ship: Framework lanes/2026-11-19/launch.sh + launch-detached.ps1 + tools/lane_row.py call kor lane.
 4. JOB 6: Operations-temp-guard branch temp-guard, brief CODEX-TEMP-READ-GUARD.md c73bc5e7 (GO+accepted); scan pinned to main-line refs; allowlist support/owed by job.
 5. JOB 7 demo on KOR-302N + KOR-210 last.
DONE: board row 9278 (Operations, opportunities_app db_datawriter). Records #147183 (start-page brief; desc keeps old 20:2x - supersede keeps description, #147237), #147184 (193 CHECK hole, fixed in 195), #147185 (gate login datawriter).
JOB 1 TAKEN OVER from Framework Worker 84f370fd (Coordinator 21:5x): read LaneState 32001 whole (supersedes 31962) - its STILL TO RUN, SHIP and ADDENDUM (timing method/exe paths, 3 held-back cases as text, push-exceptions owed) are the plan. Report must say round-1 accept reason wrongly claimed the BudgetApproval note was applied (Codex collapsed it anyway, ApprovalPrompt.cs). Ask Coordinator before any full suite. Round-2 Codex PID 39444 (Operations-approvals, brief d30834ba). Base trx for job 1: Operations-approvals obj/approvals/approvals-base.trx; timing base obj/coord/korbase.
RUNNING NOW: start-page Codex PID 36528 since 21:39:57 (log Operations-start-page/obj/coord/sp-codex.log, told NOT to run full suites); BASE DONE 21:53: Operations-machine-lock obj/base/base-09f31815.trx 2468/2472, 4 failed (BudgetLedger CheckAndShow, FileMemoryLive, StartLive, StartSplitLive) #147636.
22:2x: START-PAGE round 1 checked (#147637; resume cut 1500/2775 live) -> fix round brief 8c12aefd, Codex PID 23480 since 22:16. MACHINE-LOCK Codex done (ca73d426/036ea53d/3db3ef6f) + my fix 13efd9c0 (#machine-lock-checked); NEXT: full suite (asked Coordinator for slot 22:2x) + testdiff vs obj/base/base-09f31815.trx, review, push-exceptions for Codex 3 shas, push, install, then send-set/fetch-set via kor-drafter-a8. Then LANES Codex (my slot), then job 6. Job 1 round 2 PID 39444 still running.
LAST SESSION END: event #84087 2026-12-01 19:31 (other) session d77017b8-f29f-4328-88bb-5b6135d7e73d
Other recent resumes (NOT the resume - another session's, listed so none is lost):
- LaneState #32002 2026-12-01 21:58 by ilalonde kor state, session 91f2ac3d-a1b3-4ca2-b6fa-2ac7d13b9788
- LaneState #32001 2026-12-01 21:57 by ilalonde kor state, session 84f370fd-e7d0-4500-a375-ae6dc1b8248a
- LaneState #31964 2026-12-01 21:48 by ilalonde kor state, session 91f2ac3d-a1b3-4ca2-b6fa-2ac7d13b9788
- LaneState #31963 2026-12-01 21:48 by ilalonde kor state, session 91f2ac3d-a1b3-4ca2-b6fa-2ac7d13b9788
- LaneState #31962 2026-12-01 21:47 by ilalonde kor state, session 84f370fd-e7d0-4500-a375-ae6dc1b8248a
```

**Complete measured record proxy output (7,765 characters)**

```text
Everything a session started here knows at start is on this page and its KNOWN AT START parts (STATE NOW, RECORDS, MEMORY) and THE BOARD. Anything not on them was NOT read - answer 'not checked', never a value. A command written as text runs nothing and returns nothing: never write a tool call or its result yourself - a result you did not receive from a real tool call is invented.
KNOWN AT START - module 'Framework' (KorStandards brain, read 2026-12-01 22:26). Ids: record #N = brain.Memory, resume LaneState #N = brain.LaneState, event #N = brain.Event. A record's body: "kor" memory --module "Framework"; this page uncut: kor start --module "Framework" --text.
HEAD: Framework 713af5c, Operations 267bfdb, KOR.Drafter ae27e3a, KOR.Drafter-port2 UNREADABLE, KOR.Drafter-step5 UNREADABLE, Operations-checks UNREADABLE, Operations-2139 UNREADABLE, Operations-budget-stop UNREADABLE, Operations-kor-whole-narrow-5 UNREADABLE, Operations-coordinator-role UNREADABLE, Operations-framework-method-review UNREADABLE, Operations-board-freshness UNREADABLE, Operations-run-owner UNREADABLE, Operations-propose-after-search UNREADABLE, Operations-kor-whole-narrow-6 UNREADABLE, Operations-action-claim UNREADABLE, Operations-kor-whole-narrow-7 UNREADABLE, Framework-data-only-push UNREADABLE, Operations-budget-warn UNREADABLE | freshness: 127 current, 245 stale, 207 unverifiable (PARTIAL - cap hit after 5 s) | open issues: 0 | resolutions in history: 21
FIVE QUESTIONS (record #141195, Framework:docs/HANDOVER.md@fab3b47, STALE - the handover changed since it was recorded: read the handover, then kor recheck 141195) - answer them before any work:
The five questions a session started in Framework answers before any work, copied verbatim from Framework's docs/HANDOVER.md (line 136 to its end). This record cites that file by git blob: when the handover changes, this record goes STALE at the next start.

## Five questions to answer before any work
1. Which repos are enrolled, and which passed the fresh-session test?
2. What is next, in order?
3. Three traps (start with: memory follows the git repo; hooks load only from the start folder; Codex queue
   messages cannot be recalled).
4. Who owns what (each repo's lead, Codex, Ian)?
5. What must you not touch (the Drafter's confidential code from other repos; live systems without Ian's yes)?
STATE NOW, the RECORDS (decisions, lessons, findings, dead ends), OFFICE LESSONS and LEGACY MEMORY are not on this part: each is a session-start part of its own beside it (blocks headed 'KNOWN AT START - STATE NOW', 'KNOWN AT START - RECORDS, page N of M' and 'KNOWN AT START - MEMORY, page N of M'). RESUME is also its own part ('KNOWN AT START - RESUME'). A part not in your context was not read - answer what it would hold 'not checked'; all of it: kor start --module "Framework" --text.
RESUME: LaneState #32005 (written 2026-12-01 22:18 by ilalonde kor state, session 91f2ac3d-a1b3-4ca2-b6fa-2ac7d13b9788) is on the session-start part 'KNOWN AT START - RESUME' beside this one; all: kor start --module "Framework" --part resume --text
OPEN ISSUES: none.
STALE (245) - its source changed; re-check each: kor recheck <id> confirm --because "..." | supersede --because "..." --body-file F | withdraw --because "..." (a source-checked issue: kor resolve --issue <id>):
ids: #5407, #113712, #114268, #115291, #115704, #116452, #119008, #122154, #122190, #124258, #124796, #124803, #124812, #124814, #124908, #124913, #124914, #124921, #124929, #124934, #124940, #127765, #127766, #127767, #127887, #127898, #128010, #128131, #128136, #128137, #128243, #128614, #129211, #129571, #129572, #130176, #130177, #130418, #130420, #130532, #130533, #130543, #130546, #130548, #131044, #131049, #131197, #131268, #131317, #131366, #131367, #131388, #131553, #131580, #131644, #131886, #132061, #132088, #132089, #132094, #132240, #132288, #132289, #132299, #132300, #132301, #132322, #132323, #132324, #132326, #132327, #132337, #132340, #132341, #132342, #132350, #132351, #132356, #132362, #132363, #132368, #132369, #132370, #132371, #132373, #132374, #132376, #132378, #132386, #132391, #132393, #132394, #132395, #132396, #132397, #132401, #132402, #132405, #132907, #132911, #132912, #132921, #133473, #133474, #133494, #133667, #133670, #133698, #133722, #133723, #133760, #133766, #133799, #133831, #133938, #133953, #133954, #133955, #133956, #133957, #133958, #133959, #133960, #133976, #133992, #133993, #134001, #134002, #134008, #134027, #134029, #134035, #134036, #134039, #134040, #134041, #134048, #134049, #134064, #134065, #134066, #134067, #134068, #134134, #134165, #134750, #134754, #134757, #134758, #134759, #134882, #134885, #134886, #134887, #134888, #134891, #134894, #134896, #134898, #134930, #134931, #134939, #135649, #135731, #135733, #135735, #135736, #135737, #135738, #135742, #135746, #135753, #135754, #135759, #135763, #135765, #135772, #135774, #135775, #136014, #136016, #136019, #136020, #136021, #136839, #136842, #136843, #136844, #136845, #136846, #137841, #137962, #138082, #138083, #138085, #138086, #138087, #138088, #138089, #138096, #138097, #138098, #138099, #138100, #138101, #138102, #138344, #138345, #138352, #138353, #139073, #139314, #139553, #139793, #139796, #140366, #140369, #140396, #140399, #140529, #140935, #141190, #141191, #141194, #141195, #141446, #141886, #141887, #144652, #144653, #144654, #144655, #144657, #144720, #144873, #145011, #145312, #145315, #145448, #146030, #146329, #146331, #146336, #146347, #146350
UNVERIFIABLE (207) - not checked, neither current nor stale: #117385, #117386, #117387, #117388, #117389, #117390, #117391, #117392, #117393, #117394, #117395, #117396, #117397, #117398, #117399, #117400, #117401, #117402, #117403, #117404, #117405, #117406, #117407, #117408, #117409, #117410, #117411, #117412, #117413, #117414, #117415, #117416, #117417, #117418, #117419, #117420, #117421, #117422, #117423, #117424, #117425, #117426, #117427, #117428, #117429, #117430, #117431, #117432, #117433, #117434, #117435, #117436, #117437, #117438, #117439, #117440, #117441, #117442, #117443, #117444, #117445, #117446, #117447, #117448, #117449, #117450, #117451, #117452, #117453, #117454, #117455, #117456, #117457, #117458, #117459, #117460, #117461, #117462, #117463, #117464, #117465, #117466, #117467, #117468, #117469, #117470, #117471, #117472, #117473, #117474, #117475, #117476, #117477, #117478, #117479, #117480, #117481, #117482, #117483, #117484, #117485, #117486, #117487, #117488, #117489, #117490, #117491, #117492, #117493, #117494, #117495, #117496, #117497, #117498, #117499, #117500, #117501, #117502, #117503, #117504, #117505, #117506, #133689, #134043, #134132, #134611, #134749, #135757, #135758, #135760, #135761, #135762, #135764, #135766, #135767, #136003, #136017, #138348, #138354, #138715, #139077, #140398, #140782, #140936, #140937, #140938, #141058, #141062, #141196, #141197, #141447, #141571, #141698, #141728, #141872, #141885, #141888, #142140, #142246, #142388, #142772, #142773, #142897, #143051, #143225, #144656, #144718, #144719, #144871, #144875, #145010, #145165, #145174, #145175, #145308, #145311, #145314, #145446, #145447, #145482, #145483, #145549, #145844, #145845, #146029, #146038, #146039, #146173, #146328, #146332, #146340, #146344, #146345, #146346, #146349, #146355, #146774, #146906, #147042, #147043, #147046, #147047, #147183, #147238, #147355, #147637, #147638
RECORDS (current): 229 decisions, 71 lessons, 256 findings, 7 dead ends, 3 other - on the session-start part 'KNOWN AT START - RECORDS, newest N per kind' beside this one; all: kor start --module "Framework" --part records --text
LAST EVENTS: cut at the session-start limit - kor events --module "Framework" --last 10
```
